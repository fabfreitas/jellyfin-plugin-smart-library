// Runs the plugin's core outside the server, for the integration test.
using Jellyfin.Plugin.SmartLibrary.Classification;
using Jellyfin.Plugin.SmartLibrary.View;

if (args.Length < 3)
{
    Console.Error.WriteLine("Usage: ViewTool <source> <view> <manifest> [custom format...]");
    return 2;
}

var formats = new List<CustomFormat>();
foreach (var text in args[3..])
{
    if (!CustomFormat.TryCreate(text, out var format, out var error))
    {
        Console.Error.WriteLine(error);
        return 2;
    }

    formats.Add(format);
}

var report = new LibraryOrganizer(args[0], args[1], args[2], new Classifier(formats)).Run();
Console.WriteLine($"{report.Status}: {report.Sync}");
return report.Status == OrganizeStatus.Completed && report.Sync!.Conflicts.Count == 0 ? 0 : 1;
