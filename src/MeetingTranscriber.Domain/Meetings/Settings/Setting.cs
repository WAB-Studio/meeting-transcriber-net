using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Settings;

public class Setting
{
    public required string Key { get; set; }

    public required string Value { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}
