using System.Globalization;

using Microsoft.Windows.ApplicationModel.Resources;

namespace MeetingTranscriber.App.Helpers;

public static class ResourceExtensions
{
    private static ResourceLoader _loader = new();

    public static string GetLocalized(this string key) => _loader.GetString(key);

    public static string GetLocalized(this string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, _loader.GetString(key), values);

    public static void Reload() => _loader = new();
}
