using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.SmartLibrary.Classification;
using Jellyfin.Plugin.SmartLibrary.Configuration;
using Jellyfin.Plugin.SmartLibrary.Metadata;
using Jellyfin.Plugin.SmartLibrary.View;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLibrary.Server;

/// <summary>Keeps the view and the libraries up to date while the server runs.</summary>
public sealed class SmartLibraryService(
    ILibraryManager libraries,
    ILibraryMonitor monitor,
    IApplicationPaths paths,
    IHostApplicationLifetime lifetime,
    TmdbCatalog catalog,
    MetadataAssistant assistant,
    ILogger<SmartLibraryService> logger) : BackgroundService
{
    private const int FullScanThreshold = 100;

    // Increase it when existing titles should go through the metadata rules again.
    private const int CurrentReview = 1;

    private static readonly TimeSpan _settleTime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _interval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan _retryInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _debounce = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly LibrarySetup _setup = new(libraries);
    private FileSystemWatcher? _watcher;
    private SettleTracker _tracker = new(_settleTime, TimeProvider.System);
    private string _source = string.Empty;
    private DateTime _nextReview;

    public SyncStatus Status { get; private set; } = new(true, "Aguardando o Jellyfin iniciar.");

    public override void Dispose()
    {
        StopWatching();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The libraries are only loaded once the server has started.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var onStarted = lifetime.ApplicationStarted.Register(started.SetResult).ConfigureAwait(false);
        await started.Task.WaitAsync(stoppingToken).ConfigureAwait(false);

        var plugin = Plugin.Instance ?? throw new InvalidOperationException("The plugin was not loaded.");
        plugin.ConfigurationChanged += OnConfigurationChanged;
        try
        {
            while (true)
            {
                var next = await RunSafelyAsync(plugin, stoppingToken).ConfigureAwait(false);
                if (await _wake.WaitAsync(next, stoppingToken).ConfigureAwait(false))
                {
                    // Copying a folder raises many events; one run covers them all.
                    await Task.Delay(_debounce, stoppingToken).ConfigureAwait(false);
                    _wake.Wait(0, CancellationToken.None);
                }
            }
        }
        finally
        {
            plugin.ConfigurationChanged -= OnConfigurationChanged;
            StopWatching();
        }
    }

    private async Task<TimeSpan> RunSafelyAsync(Plugin plugin, CancellationToken stoppingToken)
    {
        try
        {
            return await RunAsync(plugin, stoppingToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // One failed run must not stop the following ones.
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Smart Library could not synchronize");
            Status = new SyncStatus(false, "Não foi possível sincronizar: " + ex.Message) { LastRun = DateTime.UtcNow };
            return _retryInterval;
        }
    }

    private async Task<TimeSpan> RunAsync(Plugin plugin, CancellationToken stoppingToken)
    {
        var configuration = plugin.Configuration;
        if (string.IsNullOrWhiteSpace(configuration.SourcePath))
        {
            StopWatching();
            Status = new SyncStatus(true, "Informe a pasta de mídia e salve.");
            return _interval;
        }

        if (!ViewLocation.TryResolve(configuration.SourcePath, GetMountPoints(), out var view, out var error))
        {
            StopWatching();
            Status = new SyncStatus(false, error) { LastRun = DateTime.UtcNow };
            return _interval;
        }

        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configuration.SourcePath.Trim()));
        if (source != _source)
        {
            _tracker = new SettleTracker(_settleTime, TimeProvider.System);
            _source = source;
        }

        // A watcher can go silent after a folder is moved or a drive returns, so every run starts a new one.
        // It starts before reading, so nothing that arrives in between is missed.
        StopWatching();
        Watch(source);
        var formats = ParseFormats(configuration.CustomFormats, out var warnings);
        var report = new LibraryOrganizer(source, view, GetManifestPath(view), new Classifier(formats), _tracker).Run();
        if (report.Status != OrganizeStatus.Completed)
        {
            // Keeping a watcher on a drive could prevent it from being ejected.
            StopWatching();
            Status = new SyncStatus(false, report.Status == OrganizeStatus.SourceUnavailable
                ? "A pasta de mídia não está acessível. O disco está conectado? Nada foi alterado."
                : "A pasta de mídia ficou sem nenhum vídeo de repente. Por segurança, nada foi alterado.")
            {
                LastRun = DateTime.UtcNow
            };
            return _retryInterval;
        }

        if (configuration.PreparedViewPath != view)
        {
            await _setup.EnsureAsync(configuration, view).ConfigureAwait(false);
            configuration.PreparedViewPath = view;
            plugin.SaveConfiguration();
            libraries.QueueLibraryScan();
        }
        else
        {
            Notify(report, view);
        }

        warnings.AddRange(report.Sync!.Conflicts.Select(link => "Há um arquivo no lugar de um atalho: " + link));
        if (!catalog.IsAvailable)
        {
            warnings.Add("Esta versão do Jellyfin não permite comparar durações nem buscar sinopses no idioma original.");
        }

        Status = CreateStatus(report, warnings);
        if (configuration.MetadataReview < CurrentReview && DateTime.UtcNow >= _nextReview)
        {
            // Without internet each attempt is slow, so it must not delay every synchronization.
            _nextReview = DateTime.UtcNow + _interval;
            if (await assistant.ReviewAsync(stoppingToken).ConfigureAwait(false))
            {
                configuration.MetadataReview = CurrentReview;
                plugin.SaveConfiguration();
            }
        }

        return report.Waiting > 0 ? _settleTime + _debounce : _interval;
    }

    private void Notify(OrganizeReport report, string view)
    {
        var changed = report.Sync!.Changed.Concat(report.Updated).ToList();
        if (changed.Count == 0)
        {
            return;
        }

        logger.LogInformation("Smart Library: {Created} links created, {Removed} removed, {Updated} videos updated", report.Sync.Created, report.Sync.Removed, report.Updated.Count);
        // The server drops a change inside a library folder it has not read yet.
        var isKnown = new[] { ViewPlanner.MoviesFolder, ViewPlanner.ShowsFolder }
            .Select(library => Path.Combine(view, library))
            .Where(library => changed.Any(path => path.StartsWith(library + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            .All(library => libraries.FindByPath(library, true) is not null);
        if (!isKnown || changed.Count > FullScanThreshold)
        {
            libraries.QueueLibraryScan();
            return;
        }

        foreach (var path in changed)
        {
            monitor.ReportFileSystemChanged(path);
        }
    }

    internal static IEnumerable<string> GetMountPoints() => DriveInfo.GetDrives().Select(drive => drive.Name);

    internal static List<CustomFormat> ParseFormats(IEnumerable<string>? texts, out List<string> errors)
    {
        var formats = new List<CustomFormat>();
        errors = [];
        foreach (var text in (texts ?? []).Where(text => !string.IsNullOrWhiteSpace(text)))
        {
            if (CustomFormat.TryCreate(text, out var format, out var error))
            {
                formats.Add(format);
            }
            else
            {
                errors.Add($"{text.Trim()}: {error}");
            }
        }

        return formats;
    }

    private static SyncStatus CreateStatus(OrganizeReport report, List<string> warnings)
    {
        int CountFolders(string root) => report.Links
            .Where(link => link.StartsWith(root + "/", StringComparison.Ordinal))
            .Select(link => link.Split('/')[1])
            .Distinct(StringComparer.Ordinal)
            .Count();

        return new SyncStatus(warnings.Count == 0, warnings.Count == 0 ? "Tudo certo." : "Sincronizado, com avisos.")
        {
            LastRun = DateTime.UtcNow,
            Movies = CountFolders(ViewPlanner.MoviesFolder),
            Shows = CountFolders(ViewPlanner.ShowsFolder),
            Episodes = report.Links
                .Where(link => link.StartsWith(ViewPlanner.ShowsFolder + "/", StringComparison.Ordinal))
                .Select(link => link[..link.LastIndexOf(" - [", StringComparison.Ordinal)])
                .Distinct(StringComparer.Ordinal)
                .Count(),
            Waiting = report.Waiting,
            Incomplete = report.Incomplete,
            Warnings = warnings,
            Ignored = report.Files
                .Where(file => file.Kind == MediaKind.Ignored && file.Reason != IgnoreReason.NotVideo)
                .Take(200)
                .Select(file => new IgnoredFile(file.File.RelativePath, Describe(file.Reason)))
                .ToList()
        };
    }

    private static string Describe(IgnoreReason reason) => reason switch
    {
        IgnoreReason.DiscImage => "imagem de disco, formato não suportado",
        IgnoreReason.DiscFolder => "disco completo, formato não suportado",
        IgnoreReason.Sample => "amostra",
        IgnoreReason.Extra => "trailer ou extra",
        _ => "não é vídeo"
    };

    private string GetManifestPath(string view)
    {
        // One record per view: links listed for another folder must never be confused with these.
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(view)))[..16];
        return Path.Combine(paths.DataPath, "smart-library", $"links-{id}.json");
    }

    private void Watch(string source)
    {
        if (!Directory.Exists(source))
        {
            return;
        }

        try
        {
            // Only names: a download writes all the time, and its end is noticed by the settle check.
            _watcher = new FileSystemWatcher(source)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
            };
            _watcher.Created += OnSourceChanged;
            _watcher.Deleted += OnSourceChanged;
            _watcher.Renamed += OnSourceChanged;
            _watcher.Error += OnWatcherError;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogWarning(ex, "Cannot watch {Source}; it will only be checked periodically", source);
            StopWatching();
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnConfigurationChanged(object? sender, BasePluginConfiguration configuration) => Wake();

    private void OnSourceChanged(object sender, FileSystemEventArgs e) => Wake();

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        logger.LogWarning(e.GetException(), "Watching the media folder failed; checking it again");
        Wake();
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // A run is already due.
        }
    }
}
