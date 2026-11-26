using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording.Import;

// What somebody typed about audio they bring. There is no profile on it on purpose: a caller able
// to say "two channels are the two sources" would one day say it of a phone's stereo file, and put
// the user's name on a stranger's words. LanguageWhenNothingSays applies only after the card.
public sealed record BroughtDetails(
    UtcTimestamp? StartedAt,
    string? Language,
    string? Title = null,
    string? Context = null,
    string? LanguageWhenNothingSays = null);

public sealed record BroughtMeeting(
    Guid MeetingId,
    Artifact Audio,
    SourceProfile Profile,
    Duration Length,
    bool MixedDown,
    bool WasAlreadyThere,
    IReadOnlyList<string> PutBack);

// Audio brought from outside becomes a meeting at Recorded, with nothing queued. Two channels are
// taken as loopback and microphone only when the file is exactly the interchange format and the
// card beside it says this application recorded it; everything else is mixed down to one track and
// diarized. There is no third outcome and no override: a refusal aimed at our own recording would
// also turn away a stereo export that happens to match it.
public static class AudioIntake
{
    private const string Mixing = ".mixdown";

    // Everything is read and settled before a row exists, so a refusal leaves the corpus untouched.
    public static BroughtMeeting Bring(
        CorpusDbContext corpus,
        FileInfo audio,
        BroughtDetails details,
        UtcTimestamp now)
    {
        if (details.Language is { } typed && string.IsNullOrWhiteSpace(typed))
        {
            throw new ArgumentException("A language that is given cannot be blank.", nameof(details));
        }

        if (details.LanguageWhenNothingSays is { } fallback && string.IsNullOrWhiteSpace(fallback))
        {
            throw new ArgumentException("A language to fall back to that is given cannot be blank.", nameof(details));
        }

        // A meeting's own audio.wav brought in again would be that meeting a second time, and its
        // mixed-down copy would not even hash to the original.
        var relative = Path.GetRelativePath(corpus.Root.FullName, audio.FullName);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith("..", StringComparison.Ordinal))
        {
            throw new RecordingException(
                $"'{audio.FullName}' is already a file of this corpus. Audio is brought in from "
                + "outside it, and a meeting's own audio brought in again would be that meeting a "
                + "second time under an id of its own.");
        }

        var format = AudioFiles.FormatOf(audio);
        var card = Vouching(audio, format);
        var profile = card?.Profile ?? SourceProfile.Diarize;
        var settled = Settle(card, details, audio);

        var meetingId = Guid.NewGuid();
        var destination = CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(meetingId, MeetingAudio.FileName));

        // Beside the destination, on the corpus's own volume, under the suffix `sweep` removes.
        var mixed = new FileInfo($"{destination.FullName}{Mixing}{CorpusFiles.UnfinishedSuffix}");
        var mixDown = profile is SourceProfile.Diarize && format.Channels != AudioFiles.OneTrack;

        try
        {
            AudioOnDisk stored;
            FileInfo bytes;

            if (mixDown)
            {
                destination.Directory!.Create();
                stored = AudioFiles.MixDownToOneTrack(audio, mixed);
                bytes = mixed;
            }
            else
            {
                stored = AudioFiles.Read(audio);
                bytes = audio;
            }

            profile.EnsureChannelCount(stored.Format.Channels);

            // One handle for hashing and restoring: the person's own file may be replaced between opens.
            using var content = bytes.Open(new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.Read,
            });

            // The mix down is deterministic, so the same file brought twice hashes the same and is
            // the meeting already here.
            var sha256 = CorpusFiles.Sha256Of(content);
            var already = corpus.Artifacts
                .Where(row => row.Kind == ArtifactKind.Audio && row.Sha256 == sha256)
                .OrderBy(row => row.RelativePath)
                .FirstOrDefault();

            var filed = already ?? MeetingArchive.New(
                corpus,
                new NewMeeting(
                    meetingId,
                    settled.StartedAt,
                    stored.Length,
                    profile,
                    settled.Language,
                    settled.Title,
                    settled.Context),
                new SourceFile(
                    Kind: ArtifactKind.Audio,
                    FileName: MeetingAudio.FileName,
                    Contents: into =>
                    {
                        using var from = bytes.OpenRead();
                        from.CopyTo(into);
                    },
                    Verb: "audio imported",

                    // The only lasting account of a meeting having lost its two sources on the way in.
                    Detail: $"the audio at '{audio.FullName}', "
                        + (format.Channels == stored.Format.Channels
                            ? $"which arrived as {format} and went in as it was"
                            : $"which arrived as {format} and went in with its {format.Channels} channels averaged into one")),
                now).Source;
            IReadOnlyList<string> putBack = [];

            if (already is not null)
            {
                // The corpus knows this meeting: if its file went missing these bytes put it back,
                // and the card is written again so it says what the corpus says now.
                putBack = ArtifactRestore.Restore(corpus, content, now).PutBack;
                MeetingManifest.Write(corpus, already.MeetingId, now);
            }

            return new BroughtMeeting(
                filed.MeetingId, filed, profile, stored.Length, mixDown, already is not null, putBack);
        }
        finally
        {
            if (mixDown)
            {
                BlockSpool.Erase(mixed);

                // The meeting folder this method just made, only while it holds nothing; never a spool folder.
                try
                {
                    var folder = destination.Directory!;
                    folder.Refresh();
                    if (folder.Exists && !folder.EnumerateFileSystemInfos().Any())
                    {
                        Directory.Delete(folder.FullName);
                    }
                }
                catch (Exception left) when (left is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    // A card beside audio.wav vouches only for a file of the shape it claims: multichannel for the
    // exact interchange format, diarize for one track. A card that is missing, unreadable or of
    // another shape is no card: manifest.json is a name other software writes too.
    private static MeetingCard? Vouching(FileInfo audio, StreamFormat format)
    {
        if (!string.Equals(audio.Name, MeetingAudio.FileName, StringComparison.OrdinalIgnoreCase)
            || audio.Directory is not { } folder)
        {
            return null;
        }

        var file = new FileInfo(Path.Combine(folder.FullName, MeetingManifest.FileName));
        var card = file.Exists ? MeetingManifest.Read(file) : null;

        return card?.Profile switch
        {
            SourceProfile.Multichannel when format == MeetingAudio.Interchange => card,
            SourceProfile.Diarize when format.Channels == AudioFiles.OneTrack => card,
            _ => null,
        };
    }

    private sealed record Settled(UtcTimestamp StartedAt, string Language, string? Title, string? Context);

    // The vouching card's start, language and name rule; a typed value it contradicts is refused,
    // all contradictions in one message. Without a card the start and language must be typed:
    // a file's timestamp is when somebody copied it.
    private static Settled Settle(MeetingCard? card, BroughtDetails details, FileInfo audio)
    {
        if (card is null)
        {
            var started = details.StartedAt
                ?? throw new RecordingException(
                    $"Nothing beside '{audio.FullName}' says when the meeting started, so it has to be given. Nothing was filed.");
            var language = details.Language ?? details.LanguageWhenNothingSays
                ?? throw new RecordingException(
                    $"Nothing beside '{audio.FullName}' says what the meeting was spoken in, so it has to be given. Nothing was filed.");

            return new Settled(started, language, details.Title, details.Context);
        }

        var contradictions = new List<string>();

        if (details.StartedAt is { } typedStart && typedStart != card.StartedAt)
        {
            contradictions.Add(
                $"It says the meeting started at {card.StartedAt.ToString()} and {typedStart.ToString()} was given.");
        }

        if (details.Language?.Trim() is { } typedLanguage
            && !string.Equals(typedLanguage, card.Language, StringComparison.OrdinalIgnoreCase))
        {
            contradictions.Add($"It says it was spoken in '{card.Language}' and '{typedLanguage}' was given.");
        }

        if (card.Title is not null
            && details.Title?.Trim() is { } typedTitle
            && !string.Equals(typedTitle, card.Title, StringComparison.Ordinal))
        {
            contradictions.Add($"It says it was called '{card.Title}' and '{typedTitle}' was given.");
        }

        if (contradictions.Count > 0)
        {
            var cardPath = Path.Combine(audio.Directory!.FullName, MeetingManifest.FileName);

            throw new RecordingException(
                $"'{cardPath}' is the card this application wrote beside '{audio.FullName}', and a typed value does not replace what it says about the recording. "
                + string.Join(' ', contradictions)
                + " If this file is not the one the card is about, move it out of this folder. Nothing was filed.");
        }

        return new Settled(card.StartedAt, card.Language, card.Title ?? details.Title, details.Context);
    }
}
