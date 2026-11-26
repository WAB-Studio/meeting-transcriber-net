using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording.Recorder;

namespace MeetingTranscriber.Recording.Recovery;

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
    public override string ToString() =>
        Says.Count == 0 ? Why.ToString() : $"{Why}: {string.Join(", ", Says)}";
}

// A spool folder under the corpus whose meeting has no length yet: what a crash, a closed window
// or a failed finish left. It can be kept into its meeting only when the folder names a meeting
// this corpus holds and both sources are there.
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
                return new NotAMeeting(WhyNotAMeeting.ItIsInAnotherMeetingsFolder, []);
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
            sources.Count == 0 ? Duration.Zero : sources.Max(source => source.Covers),
            sources);
    }
}

public sealed record WhatSurvived(Duration Length, IReadOnlyList<SurvivingSource> Sources);

public static class WaitingRecordings
{
    // The meeting a folder belongs to is the one its card names, or else the folder's own name.
    public static IReadOnlyList<WaitingRecording> In(CorpusDbContext corpus)
    {
        var spooled = UnfinishedRecordings.In(CorpusFiles.SpoolRootIn(corpus.Root));
        if (spooled.Count == 0)
        {
            return [];
        }

        var named = spooled
            .Select(recording => (Recording: recording, Id: recording.Card?.MeetingId
                ?? (Guid.TryParse(recording.Folder.Name, out var folder) ? folder : (Guid?)null)))
            .ToArray();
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
                .Where(recording => recording.Meeting?.Duration is null),
        ];
    }

    // Keeping a crash-cut recording: the run row is written again from the card when the crash came
    // before it, then the spools are finished like a stop, and the run is marked recovered.
    public static FinishedRecording Recover(CorpusDbContext corpus, WaitingRecording recording, UtcTimestamp now)
    {
        recording.Spooled.EnsureDecidable();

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

        if (MeetingRecordings.Ran(corpus, meetingId, card) is { } run)
        {
            run.Recovered = true;
            corpus.SaveChanges();
        }

        return finished;
    }
}
