using System.Globalization;

using CommunityToolkit.Mvvm.Messaging;

using Microsoft.Windows.Globalization;

namespace MeetingTranscriber.App.Services;

public sealed class LanguageService(IMessenger messenger) : ILanguageService
{
    private static readonly string[] Tags = ["es-ES", "en-US"];

    public IReadOnlyList<string> Options { get; } = ["Common_SpanishName".GetLocalized(), "Common_EnglishName".GetLocalized()];

    public int CurrentIndex => Array.FindIndex(Tags, tag => ApplicationLanguages.Languages[0].StartsWith(tag[..2], StringComparison.OrdinalIgnoreCase));

    public static void Apply()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentCulture =
            CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(ApplicationLanguages.Languages[0]);
        ResourceExtensions.Reload();
    }

    // A picker set to the current language is not somebody choosing: taking it for a choice would
    // write an override on every open, and the app would never follow Windows' language again.
    public void Choose(int index)
    {
        if (index < 0 || index == CurrentIndex)
        {
            return;
        }

        ApplicationLanguages.PrimaryLanguageOverride = Tags[index];
        Apply();
        messenger.Send(new LanguageChosen());
    }
}
