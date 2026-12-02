using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Testing;

public static class MeetingRows
{
    public static Guid Recorded(
        CorpusDbContext context,
        UtcTimestamp startedAt,
        IReadOnlyList<string> said,
        string? title = null,
        string? responseSha256 = null,
        DirectoryInfo? root = null)
    {
        ArgumentNullException.ThrowIfNull(said);

        var meeting = Guid.NewGuid();

        Add(context, new Meeting
        {
            Id = meeting,
            Title = title,
            StartedAt = startedAt,
            Duration = Duration.FromMilliseconds(600_000),
            SourceProfile = SourceProfile.Multichannel,
            Language = "es",
            CreatedAt = startedAt,
            UpdatedAt = startedAt,
        });

        for (var ordinal = 0; ordinal < said.Count; ordinal++)
        {
            Add(context, new Utterance
            {
                Id = Guid.NewGuid(),
                MeetingId = meeting,
                Ordinal = ordinal,
                Start = At(ordinal),
                End = At(ordinal) + Duration.FromMilliseconds(500),
                Channel = AudioChannel.Microphone,
                SpeakerLabel = SpeakerLabel,
                Text = said[ordinal],
            });
        }

        if (root is not null)
        {
            var audio = CorpusFiles.Locate(root, CorpusFiles.PathFor(meeting, "audio.wav"));
            audio.Directory!.Create();
            File.WriteAllBytes(audio.FullName, [0x52, 0x49, 0x46, 0x46]);

            Add(context, new Artifact
            {
                Id = Guid.NewGuid(),
                MeetingId = meeting,
                Kind = ArtifactKind.Audio,
                Origin = ArtifactKind.Audio.OriginOf(),
                RelativePath = CorpusFiles.PathFor(meeting, "audio.wav"),
                ByteSize = 4,
                Sha256 = new string('a', 64),
                ConfirmedAt = startedAt,
            });
        }

        if (responseSha256 is not null)
        {
            Transcribed(context, meeting, startedAt, responseSha256);
        }

        return meeting;
    }

    public static Guid Extracted(
        CorpusDbContext context,
        Guid meeting,
        UtcTimestamp when,
        UtcTimestamp? accepted,
        string saying,
        int citedTurn = 0,
        int? actionAt = null,
        int? questionAt = null)
    {
        var job = ProcessingJob.Queue(
            Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/{Guid.NewGuid()}", when);

        Add(context, job);

        var run = new ExtractionRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            JobId = job.Id,
            Provider = "claude-code",
            PromptVersion = "1",
            SchemaVersion = "1",
            InputHash = new string('d', 64),
            CreatedAt = when,
            AcceptedAt = accepted,
        };

        Add(context, run);

        Add(context, new Summary
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run.Id,
            Abstract = saying,
            CreatedAt = when,
        });

        Add(context, new Decision
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run.Id,
            Ordinal = 0,
            Statement = saying,
            Evidence = Citing(context, meeting, citedTurn),
            CreatedAt = when,
        });

        Add(context, new ActionItem
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run.Id,
            Ordinal = 0,
            Statement = $"{saying}, to do",
            Evidence = Citing(context, meeting, actionAt ?? citedTurn),
            CreatedAt = when,
        });

        Add(context, new OpenQuestion
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run.Id,
            Ordinal = 0,
            Question = $"{saying}, unresolved",
            Evidence = Citing(context, meeting, questionAt ?? citedTurn),
            CreatedAt = when,
        });

        return run.Id;
    }

    public static Duration At(int ordinal) => Duration.FromMilliseconds((ordinal + 1) * 1_000);

    public const string SpeakerLabel = "ch1:speaker_0";

    public const string QuotedFromSha256 =
        "0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e";

    public static void Add(CorpusDbContext context, object row)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Add(row);
        context.SaveChanges();
    }

    public static void Transcribed(
        CorpusDbContext context,
        Guid meeting,
        UtcTimestamp when,
        string? responseSha256 = null,
        bool finished = true)
    {
        Artifact? response = null;

        if (responseSha256 is not null)
        {
            response = new Artifact
            {
                Id = Guid.NewGuid(),
                MeetingId = meeting,
                Kind = ArtifactKind.DeepgramResponse,
                Origin = ArtifactKind.DeepgramResponse.OriginOf(),
                RelativePath = CorpusFiles.PathFor(meeting, "deepgram.json"),
                ByteSize = 4,
                Sha256 = responseSha256,
                ConfirmedAt = when,
            };

            Add(context, response);
        }

        var job = ProcessingJob.Queue(
            Guid.NewGuid(), meeting, JobKind.Transcribe, $"{meeting}/{Guid.NewGuid()}", when);

        Add(context, job);

        Add(context, new TranscriptionRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            JobId = job.Id,
            Provider = "deepgram",
            Model = "nova-3",
            SourceProfile = SourceProfile.Multichannel,
            Language = "es",
            AudioSha256 = new string('b', 64),
            BillableConfigHash = new string('c', 64),
            ResponseArtifactId = response?.Id,
            CreatedAt = when,
            FinishedAt = finished ? when : null,
        });

        if (response is not null && finished)
        {
            var source = context.TurnSources.FirstOrDefault(row => row.MeetingId == meeting);
            if (source is null)
            {
                Add(context, new TurnSource
                {
                    MeetingId = meeting,
                    ResponseArtifactId = response.Id,
                    ProjectedAt = when,
                });
            }
            else
            {
                source.ResponseArtifactId = response.Id;
                source.ProjectedAt = when;
                context.SaveChanges();
            }
        }
    }

    public static Guid RefusedExtraction(
        CorpusDbContext context, Guid meeting, UtcTimestamp when, params ExtractionRefusal[] refusals)
    {
        ArgumentNullException.ThrowIfNull(refusals);

        var job = ProcessingJob.Queue(
            Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/{Guid.NewGuid()}", when);
        job.Start(when);

        Add(context, job);

        var run = new ExtractionRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            JobId = job.Id,
            Provider = "claude-code",
            PromptVersion = "1",
            SchemaVersion = "1",
            InputHash = new string('d', 64),
            RawOutputHash = new string('e', 64),
            CreatedAt = when,
        };

        Add(context, run);

        for (var ordinal = 0; ordinal < refusals.Length; ordinal++)
        {
            var refusal = refusals[ordinal];
            Add(context, new ExtractionRunRefusal
            {
                ExtractionRunId = run.Id,
                Ordinal = ordinal,
                Condition = refusal.Condition,
                Path = refusal.Path,
                Statement = refusal.Statement,
            });
        }

        job.FailPermanently(JobFailure.ExtractionRefused, "refused", when);
        context.SaveChanges();

        return run.Id;
    }

    public static Citation Citing(CorpusDbContext context, Guid meeting, int ordinal)
    {
        var turn = context.Utterances
            .FirstOrDefault(row => row.MeetingId == meeting && row.Ordinal == ordinal)
            ?? throw new InvalidOperationException(
                $"Meeting {meeting} has no turn at {ordinal} to cite. Record it with enough turns "
                + "first: a citation that lands nowhere is refused by the corpus.");

        return new Citation
        {
            MeetingId = meeting,
            UtteranceOrdinal = turn.Ordinal,
            Start = turn.Start,
            End = turn.End,
            SpeakerLabel = turn.SpeakerLabel,
            QuotedText = turn.Text,
            SourceArtifactSha256 = QuotedFromSha256,
        };
    }
}
