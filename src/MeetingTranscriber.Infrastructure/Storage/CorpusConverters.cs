using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class UtcTimestampConverter : ValueConverter<UtcTimestamp, string>
{
    public UtcTimestampConverter()
        : base(value => value.ToStorage(), text => UtcTimestamp.Parse(text))
    {
    }
}

public sealed class DurationConverter : ValueConverter<Duration, long>
{
    public DurationConverter()
        : base(value => value.Milliseconds, milliseconds => Duration.FromMilliseconds(milliseconds))
    {
    }
}

public sealed class AudioChannelConverter : ValueConverter<AudioChannel, int>
{
    public AudioChannelConverter()
        : base(value => (int)value, index => (AudioChannel)index)
    {
    }
}

public sealed class EnumWireConverter<TEnum> : ValueConverter<TEnum, string>
    where TEnum : struct, Enum
{
    public EnumWireConverter()
        : base(value => WireNames<TEnum>.Of(value), name => WireNames<TEnum>.Parse(name))
    {
    }
}
