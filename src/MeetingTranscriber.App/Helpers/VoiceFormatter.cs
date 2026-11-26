using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Presentation;

namespace MeetingTranscriber.App.Helpers;

internal static class VoiceFormatter
{
    public static string Handle(Voice voice, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(voice);

        return voice.IsTheMicrophonesOwn
            ? UiTexts.YourMicrophone.In(language)
            : UiTexts.VoiceNumbered.In(language, voice.Number);
    }

    public static string ReadsAs(Voice voice, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(voice);

        return voice.PersonName ?? Handle(voice, language);
    }

    public static string TurnsSaid(int turns, UiLanguage language) => turns == 1
        ? UiTexts.OneTurn.In(language)
        : UiTexts.TurnsSaid.In(language, turns);
}
