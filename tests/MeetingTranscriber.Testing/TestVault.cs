using System.Globalization;
using System.Runtime.Versioning;

using Meziantou.Framework.Win32;

namespace MeetingTranscriber.Testing;

[SupportedOSPlatform("windows10.0.22000.0")]
public static class TestVault
{
    private const string Prefix = "MeetingTranscriber:test:";

    private const string Stamp = "yyyyMMdd'T'HHmmss";

    private static readonly TimeSpan OlderThanAnyRunOfThese = TimeSpan.FromHours(1);

    private static readonly Lock Swept = new();
    private static bool sweptAlready;

    public static string ATargetOfItsOwn()
    {
        SweepWhatEarlierRunsLeft();

        return $"{Prefix}{DateTime.UtcNow.ToString(Stamp, CultureInfo.InvariantCulture)}:{Guid.NewGuid():n}";
    }

    private static void SweepWhatEarlierRunsLeft()
    {
        lock (Swept)
        {
            if (sweptAlready)
            {
                return;
            }

            sweptAlready = true;
        }

        foreach (var stale in CredentialManager.EnumerateCredentials($"{Prefix}*"))
        {
            if (Dead(stale.ApplicationName))
            {
                CredentialManager.TryDeleteCredential(stale.ApplicationName);
            }
        }
    }

    private static bool Dead(string target)
    {
        if (!target.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var tail = target[Prefix.Length..];
        var cut = tail.IndexOf(':', StringComparison.Ordinal);

        return cut >= 0
            && DateTime.TryParseExact(
                tail[..cut],
                Stamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var minted)
            && DateTime.UtcNow - minted > OlderThanAnyRunOfThese;
    }
}
