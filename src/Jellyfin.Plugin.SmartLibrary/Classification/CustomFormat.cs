using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SmartLibrary.Classification;

/// <summary>An episode name format written by the user, such as <c>{serie} Cap {episodio}</c>.</summary>
public sealed partial class CustomFormat
{
    private const int MaxLength = 200;
    private const string Separator = @"[ ._\-]+";

    private static readonly Dictionary<string, string> _fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["serie"] = "(?<serie>.+?)",
        ["ano"] = "(?<ano>(?:19|20)[0-9]{2})",
        ["temporada"] = "(?<temporada>[0-9]{1,2})",
        ["episodio"] = "(?<episodio>[0-9]{1,4})"
    };

    private readonly Regex _regex;

    private CustomFormat(string pattern, Regex regex)
    {
        Pattern = pattern;
        _regex = regex;
    }

    public string Pattern { get; }

    public static bool TryCreate(string? pattern, [NotNullWhen(true)] out CustomFormat? format, [NotNullWhen(false)] out string? error)
    {
        format = null;
        pattern = pattern?.Trim().Normalize(NormalizationForm.FormC) ?? string.Empty;
        error = pattern.Length switch
        {
            0 => "O formato está vazio.",
            > MaxLength => "O formato é longo demais.",
            _ => null
        };
        if (error is not null)
        {
            return false;
        }

        var regex = new StringBuilder("^");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasFixedText = false;
        var previousWasField = false;

        foreach (Match part in Parts().Matches(pattern))
        {
            if (part.Groups["field"].Success)
            {
                var name = part.Groups["field"].Value;
                if (!_fields.TryGetValue(name, out var expression))
                {
                    error = $"O campo {{{name}}} não existe. Use {{serie}}, {{ano}}, {{temporada}} ou {{episodio}}.";
                    return false;
                }

                if (!used.Add(name))
                {
                    error = $"O campo {{{name}}} aparece mais de uma vez.";
                    return false;
                }

                if (previousWasField)
                {
                    error = "Separe os campos com um espaço ou texto.";
                    return false;
                }

                regex.Append(expression);
                previousWasField = true;
                continue;
            }

            previousWasField = false;
            if (part.Groups["separator"].Success)
            {
                regex.Append(Separator);
            }
            else
            {
                hasFixedText = true;
                regex.Append(Regex.Escape(part.Value));
            }
        }

        if (!used.Contains("episodio"))
        {
            error = "O formato precisa do campo {episodio}.";
            return false;
        }

        if (!hasFixedText)
        {
            error = "O formato é genérico demais e confundiria filmes com séries. Inclua algo fixo, como Cap ou [ ].";
            return false;
        }

        regex.Append("(?![0-9])");
        format = new CustomFormat(
            pattern,
            new Regex(regex.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)));
        return true;
    }

    internal CustomMatch? Match(string fileName, int maxYear)
    {
        Match match;
        try
        {
            match = _regex.Match(fileName.Normalize(NormalizationForm.FormC));
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        if (!match.Success)
        {
            return null;
        }

        var episode = TitleParser.ToInt(match.Groups["episodio"].Value);
        if (TitleParser.LooksLikeYear(episode, maxYear))
        {
            // "Some Movie [2020]" is a movie, even with the format "{serie} [{episodio}]".
            return null;
        }

        return new CustomMatch(match.Groups["serie"].Value, Number("ano"), Number("temporada"), episode);

        int? Number(string group) => match.Groups[group].Success ? TitleParser.ToInt(match.Groups[group].Value) : null;
    }

    [GeneratedRegex(@"\{(?<field>[^{}]*)\}|(?<separator>[ ._\-]+)|[^ ._\-{]+|\{")]
    private static partial Regex Parts();

    internal sealed record CustomMatch(string Series, int? Year, int? Season, int Episode);
}
