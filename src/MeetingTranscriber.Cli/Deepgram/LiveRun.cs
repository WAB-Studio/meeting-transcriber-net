using System.Globalization;

using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Processing.Deepgram;

namespace MeetingTranscriber.Cli.Deepgram;

// What one deepgram-live run would send and whether its ceiling allows it. Holds no client: the
// sending is DeepgramCommands', and only after this has been confirmed.
public sealed class LiveRun
{
    private const string ResponseExtension = ".json";

    // No colons, so Windows takes it as a file name. Read back by AlreadyAnswered.
    private const string StampFormat = "yyyyMMdd'T'HHmmss'Z'";

    private LiveRun(IReadOnlyList<LiveAudio> audio, IReadOnlyList<FileInfo> answered, int ceilingMinutes)
    {
        Audio = audio;
        Answered = answered;
        CeilingMinutes = ceilingMinutes;
    }

    public IReadOnlyList<LiveAudio> Audio { get; }

    // Left out because `into` already holds a response for them, which is what makes a run that
    // died part way resumable without buying the same files again.
    public IReadOnlyList<FileInfo> Answered { get; }

    public int CeilingMinutes { get; }

    public Duration Total => Audio.Aggregate(Duration.Zero, (sum, sent) => sum + sent.Length);

    public int Minutes => CostConfirmation.Minutes(Total);

    public bool UnderTheCeiling => Minutes <= CeilingMinutes;

    // Every file is read in full (frames counted, not the header believed), so a bad file refuses
    // before anything before it is paid for. `into` is a ledger only SendLock makes safe to act on.
    public static LiveRun Of(DirectoryInfo audio, DirectoryInfo into, int ceilingMinutes)
    {
        audio.Refresh();
        if (!audio.Exists)
        {
            throw new CommandException($"There is no folder '{audio.FullName}' to take audio from.");
        }

        var files = audio.EnumerateFiles("*.wav").OrderBy(file => file.Name, StringComparer.Ordinal).ToArray();
        if (files.Length == 0)
        {
            throw new CommandException($"'{audio.FullName}' holds no .wav file, so there is nothing to send.");
        }

        var responses = into.EnumerateFiles("*" + ResponseExtension).Select(file => file.Name).ToArray();
        var sending = new List<LiveAudio>();
        var answered = new List<FileInfo>();

        foreach (var file in files)
        {
            if (AlreadyAnswered(responses, Path.GetFileNameWithoutExtension(file.Name)))
            {
                answered.Add(file);
            }
            else
            {
                sending.Add(Read(file));
            }
        }

        return new LiveRun(sending, answered, ceilingMinutes);
    }

    // Said whether or not the run goes ahead; the profile is the one thing nobody typed.
    public void Say(TextWriter output)
    {
        foreach (var sent in Audio)
        {
            Report.Line(output, "will send", $"{sent.File.Name} ({Report.Offset(sent.Length)}, {sent.Profile.ToWireName()})");
        }

        foreach (var already in Answered)
        {
            Report.Line(
                output,
                "already",
                $"{already.Name} — the folder responses land in already holds one for it, so it is "
                + "not sent again.");
        }

        Report.Line(output, "files", $"{Audio.Count}");
        Report.Line(output, "audio", $"{Report.Offset(Total)} ({Minutes} minute(s))");
        Report.Line(output, "ceiling", $"{CeilingMinutes} minute(s)");
        Report.Line(output, "account", CostConfirmation.AccountNotice);
    }

    public bool Confirmed(TextWriter output, Func<string?> typed) => CostConfirmation.Ask(Minutes, output, typed);

    // One stamp per run, so its files sort and group together.
    public static string StampOf(UtcTimestamp when) => when.Value.ToString(StampFormat, CultureInfo.InvariantCulture);

    public static string ResponseNamed(FileInfo sent, string stamp) =>
        $"{Path.GetFileNameWithoutExtension(sent.Name)}-{stamp}{ResponseExtension}";

    // The stamp is parsed and not just the prefix matched: `a-b.wav`'s response starts with `a-`.
    private static bool AlreadyAnswered(IReadOnlyList<string> responses, string stem)
    {
        var prefix = stem + "-";

        return responses.Any(name =>
            name.Length > prefix.Length + ResponseExtension.Length
            && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && DateTime.TryParseExact(
                name[prefix.Length..^ResponseExtension.Length],
                StampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _));
    }

    private static LiveAudio Read(FileInfo file)
    {
        var read = AudioFiles.Read(file);

        var profile = read.Format.Channels switch
        {
            2 => SourceProfile.Multichannel,
            AudioFiles.OneTrack => SourceProfile.Diarize,
            var channels => throw new CommandException(
                $"'{file.Name}' has {channels} channels. This application transcribes two — the "
                + "loopback and the microphone — or a single track, and nothing else."),
        };

        return read.Length > Duration.Zero
            ? new LiveAudio(file, profile, read.Length)
            : throw new CommandException(
                $"'{file.Name}' holds no audio at all. Deepgram would refuse it after the files "
                + "before it had already been paid for.");
    }
}
