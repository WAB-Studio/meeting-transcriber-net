using System.Globalization;

namespace MeetingTranscriber.Domain.Artifacts;

public static class ResponseVersions
{
    public const string First = "deepgram.json";

    private const string Prefix = "deepgram.v";
    private const string Suffix = ".json";

    public static string Named(int version)
    {
        if (version < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(version), version, "There is no version below the first.");
        }

        return version == 1
            ? First
            : $"{Prefix}{version.ToString(CultureInfo.InvariantCulture)}{Suffix}";
    }

    public static int? VersionOf(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);

        if (string.Equals(fileName, First, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (fileName.Length <= Prefix.Length + Suffix.Length
            || !fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            || !fileName.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var digits = fileName[Prefix.Length..^Suffix.Length];

        if (digits.Length == 0 || digits[0] == '0')
        {
            return null;
        }

        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            && version >= 2
            ? version
            : null;
    }

    public static ResponseSeries Highest(IEnumerable<Artifact> responses)
    {
        Artifact? highest = null;
        var highestVersion = 0;
        Artifact? unplaced = null;

        foreach (var response in responses)
        {
            if (VersionOf(response) is not { } version)
            {
                if (unplaced is null
                    || string.CompareOrdinal(response.RelativePath, unplaced.RelativePath) < 0)
                {
                    unplaced = response;
                }

                continue;
            }

            if (version > highestVersion)
            {
                highest = response;
                highestVersion = version;
            }
        }

        return new ResponseSeries(highest, highestVersion, unplaced);
    }

    public static int? VersionOf(Artifact response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var path = response.RelativePath;
        var slash = path.LastIndexOf('/');
        return VersionOf(slash < 0 ? path : path[(slash + 1)..]);
    }
}

public sealed record ResponseSeries(Artifact? Highest, int HighestVersion, Artifact? Unplaced)
{
    public int Next => HighestVersion + 1;
}
