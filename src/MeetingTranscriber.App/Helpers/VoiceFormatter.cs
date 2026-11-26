
using MeetingTranscriber.Domain.Meetings.Voices;

namespace MeetingTranscriber.App.Helpers;

internal static class VoiceFormatter
{
    public static string Handle(Voice voice) => voice.IsTheMicrophonesOwn
        ? "SpeakerNames_YourMicrophone".GetLocalized()
        : "SpeakerNames_VoiceNumbered".GetLocalized(voice.Number);

    public static string ReadsAs(Voice voice) => voice.PersonName ?? Handle(voice);

    public static string TurnsSaid(int turns) => turns == 1
        ? "SpeakerNames_OneTurn".GetLocalized()
        : "SpeakerNames_TurnsSaid".GetLocalized(turns);
}
