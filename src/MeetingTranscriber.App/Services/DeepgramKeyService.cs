using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.App.Services;

internal static class DeepgramKeyService
{
    public static bool IsThere => DeepgramKey.OfThisInstall().IsThere;

    public static void Keep(string key) => DeepgramKey.OfThisInstall().Keep(key);

    public static void Forget() => DeepgramKey.OfThisInstall().Forget();
}
