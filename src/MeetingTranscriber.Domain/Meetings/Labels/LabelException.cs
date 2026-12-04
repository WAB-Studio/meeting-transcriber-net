namespace MeetingTranscriber.Domain.Meetings.Labels;

public enum LabelRefusal
{
    NoSuchLabel,
    NameTaken,
    TooDeep,
}

public sealed class LabelException(LabelRefusal refusal, string message) : InvalidOperationException(message)
{
    public LabelRefusal Refusal { get; } = refusal;
}
