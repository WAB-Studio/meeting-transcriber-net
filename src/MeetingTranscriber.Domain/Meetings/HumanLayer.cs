namespace MeetingTranscriber.Domain.Meetings;

public enum SpeakerAssignmentSource
{
    Channel = 1,

    Person = 2,
}

public enum TerminologyMatchMode
{
    Exact = 1,
    IgnoreCase = 2,
}

public enum ActionItemState
{
    Open = 1,
    Done = 2,
    Dropped = 3,
}

public enum AuditActor
{
    User = 1,
    App = 2,

    Agent = 3,
}
