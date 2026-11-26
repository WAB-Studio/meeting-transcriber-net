using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording;

public enum WhyNotAMeeting
{
    NothingSaysWhichMeetingItIs,

    WhatItSaysAboutItselfCannotBeRead,

    ItIsInAnotherMeetingsFolder,

    ThisCorpusHasNoSuchMeeting,

    NotAllOfItsSourcesAreHere,
}

public sealed record NotAMeeting(WhyNotAMeeting Why, IReadOnlyList<object?> Says)
{
    public IReadOnlyList<object?> Says { get; } = AsMany(Why, Says);

    public static int Values(WhyNotAMeeting why) => why switch
    {
        WhyNotAMeeting.NothingSaysWhichMeetingItIs => 0,
        WhyNotAMeeting.WhatItSaysAboutItselfCannotBeRead => 0,
        WhyNotAMeeting.ItIsInAnotherMeetingsFolder => 0,
        WhyNotAMeeting.ThisCorpusHasNoSuchMeeting => 1,
        WhyNotAMeeting.NotAllOfItsSourcesAreHere => 2,
        _ => throw new ArgumentOutOfRangeException(
            nameof(why), why, "There is no count of values for this reason."),
    };

    public override string ToString() =>
        Says.Count == 0 ? Why.ToString() : $"{Why}: {string.Join(", ", Says)}";

    private static IReadOnlyList<object?> AsMany(WhyNotAMeeting why, IReadOnlyList<object?> says)
    {
        ArgumentNullException.ThrowIfNull(says);

        var wanted = Values(why);

        return says.Count == wanted
            ? says
            : throw new ArgumentException(
                $"'{why}' leaves room for {wanted} values and was given {says.Count}.",
                nameof(says));
    }
}

public sealed record WaitingRecording(UnfinishedRecording Spooled, Guid? MeetingId, Meeting? Meeting)
{
    public DirectoryInfo Folder => Spooled.Folder;

    public bool Running => Spooled.Running;

    public bool BeingSaved => Spooled.BeingSaved;

    public long Bytes => Spooled.Sources.Sum(source => source.Bytes);

    public string? NothingToDecideYet => Spooled.NothingToDecideYet;

    public NotAMeeting? Unrecoverable
    {
        get
        {
            if (MeetingId is not Guid meeting)
            {
                return new NotAMeeting(WhyNotAMeeting.NothingSaysWhichMeetingItIs, []);
            }

            if (Spooled.Unreadable is not null)
            {
                return new NotAMeeting(WhyNotAMeeting.WhatItSaysAboutItselfCannotBeRead, []);
            }

            if (!string.Equals(Folder.Name, meeting.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return new NotAMeeting(
                    WhyNotAMeeting.ItIsInAnotherMeetingsFolder, []);
            }

            if (Meeting is null)
            {
                return new NotAMeeting(WhyNotAMeeting.ThisCorpusHasNoSuchMeeting, [meeting]);
            }

            return Spooled.Sources.Count == CapturedAudio.ChannelCount
                ? null
                : new NotAMeeting(
                    WhyNotAMeeting.NotAllOfItsSourcesAreHere,
                    [Spooled.Sources.Count, CapturedAudio.ChannelCount]);
        }
    }

    public WhatSurvived Read()
    {
        var sources = Spooled.Keep();

        return new WhatSurvived(
            sources.Count == 0
                ? Duration.Zero
                : sources.Max(source => source.Covers),
            sources);
    }
}

public sealed record WhatSurvived(Duration Length, IReadOnlyList<SurvivingSource> Sources);

public static class WaitingRecordings
{
    public static IReadOnlyList<WaitingRecording> In(CorpusDbContext corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        var spooled = UnfinishedRecordings.In(CorpusFiles.SpoolRootIn(corpus.Root));
        if (spooled.Count == 0)
        {
            return [];
        }

        var named = spooled.Select(recording => (Recording: recording, Id: Identified(recording))).ToArray();
        var wanted = named.Select(pair => pair.Id).OfType<Guid>().Distinct().ToArray();

        var meetings = corpus.Meetings
            .Where(meeting => wanted.Contains(meeting.Id))
            .ToDictionary(meeting => meeting.Id);

        return
        [
            .. named
                .Select(pair => new WaitingRecording(
                    pair.Recording,
                    pair.Id,
                    pair.Id is Guid meeting && meetings.TryGetValue(meeting, out var row) ? row : null))
                .Where(StillWaiting),
        ];
    }

    public static FinishedRecording Recover(
        CorpusDbContext corpus, WaitingRecording recording, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(recording);

        recording.Spooled.EnsureThereIsSomethingToDecide();

        if (recording.Unrecoverable is { } reason)
        {
            throw new RecordingException(
                $"'{recording.Folder.FullName}' cannot be made into a meeting: {reason}. Its "
                + "blocks are untouched, and taking them out to a folder or throwing them away "
                + "are still open.");
        }

        var card = recording.Spooled.Card;
        var meetingId = recording.MeetingId!.Value;

        if (card is not null && !corpus.CaptureRuns.Any(row => row.Id == card.CaptureRunId))
        {
            MeetingRecordings.Began(corpus, card);
        }

        var finished = MeetingRecordings.Finish(corpus, meetingId, now);

        var run = MeetingRecordings.Ran(corpus, meetingId, card);
        if (run is not null)
        {
            run.Recovered = true;
            corpus.SaveChanges();
        }

        return finished;
    }

    private static bool StillWaiting(WaitingRecording recording) =>
        recording.Meeting?.Duration is null;

    private static Guid? Identified(UnfinishedRecording recording) =>
        recording.Card?.MeetingId
        ?? (Guid.TryParse(recording.Folder.Name, out var named) ? named : null);
}
