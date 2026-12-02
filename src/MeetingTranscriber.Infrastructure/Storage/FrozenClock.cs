using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class FrozenClock(UtcTimestamp at) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => at.Value;
}
