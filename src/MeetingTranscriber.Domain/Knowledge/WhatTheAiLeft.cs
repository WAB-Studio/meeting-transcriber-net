using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public enum LeftKind
{
    Decision = 1,

    Action = 2,

    Question = 3,
}

public sealed record LeftThing(
    LeftKind Kind,
    string Says,
    Duration At,
    int TurnOrdinal,
    string Quoted,
    string SpeakerLabel);

public sealed record WhoWroteThis(
    string? Transcriber,
    UtcTimestamp? TranscribedAt,
    string? Summariser,
    UtcTimestamp? SummarisedAt)
{
    public static WhoWroteThis Nobody { get; } = new(null, null, null, null);
}

public sealed record GivenSummary(Guid RunId, string WrittenBy, UtcTimestamp AcceptedAt, bool IsShown);

public sealed record WhatTheAiLeft(
    string? Abstract,
    IReadOnlyList<LeftThing> Things,
    WhoWroteThis Wrote)
{
    public string? Body { get; init; }

    public static WhatTheAiLeft Nothing { get; } = new(null, [], WhoWroteThis.Nobody);

    public static IReadOnlyList<LeftThing> InTheOrderTheyWereSaid(IEnumerable<LeftThing> things)
    {
        ArgumentNullException.ThrowIfNull(things);

        return [.. things
            .OrderBy(thing => thing.At.Milliseconds)
            .ThenBy(thing => thing.Kind)
            .ThenBy(thing => thing.TurnOrdinal)
            .ThenBy(thing => thing.Says, StringComparer.Ordinal)];
    }

    public IReadOnlyList<LeftThing> Of(LeftKind kind) =>
        [.. Things.Where(thing => thing.Kind == kind)];

    public IReadOnlyList<Duration> MarkedAlongTheMeeting =>
        [.. Things.Select(thing => thing.At)];
}
