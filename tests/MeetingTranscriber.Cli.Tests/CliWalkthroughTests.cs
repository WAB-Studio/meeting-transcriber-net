using System.Globalization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Cli.Tests;

/// <summary>
/// The whole path from a paid response to an answer, driven by nothing but command lines: make a
/// corpus, file the response, render it again, rebuild everything, and find what was said.
/// </summary>
/// <remarks>
/// <para>
/// Nothing here opens the corpus itself. Every fact the test acts on is read back out of what a
/// command printed, because a walkthrough that reached into the database to check its own work
/// would stop proving the thing it exists to prove — that somebody with this program and a corpus
/// can get from one to the other without the application.
/// </para>
/// <para>
/// The one file it opens is the <c>utterances.jsonl</c> the import produced, and only to pick a
/// word to search for. A query nobody said would prove nothing about search, and asking the corpus
/// for a word to ask it about would be the reach into the database this test does not make.
/// </para>
/// <para>
/// One of the walks below starts at <c>import-audio</c> rather than at a response, because the
/// meeting it is about is one the corpus already holds. <c>record</c> is what really produces one
/// and it cannot run here — it opens WASAPI endpoints, and <c>RecordingCommands</c>' own remarks
/// say nothing on a build agent can open one — so the stand-in is a meeting brought in from a file:
/// the same row, the same <c>audio.wav</c> under it, the same absence of a response. What that
/// leaves untested is the device ordering, which is deliberately not part of <c>dotnet test</c>.
/// </para>
/// </remarks>
public class CliWalkthroughTests
{
    /// <summary>
    /// Both channels and 34 minutes: long enough that the turns, the transcript and the index are
    /// doing real work, short enough not to be the reason the suite is slow.
    /// </summary>
    private const string Fixture = DeepgramFixtures.TwoChannelShort;

    private const string StartedAt = "2026-03-04T14:00:00Z";

    [Fact]
    public void A_response_becomes_a_meeting_that_renders_rebuilds_and_is_found_again()
    {
        using var corpus = new TemporaryCorpus();
        var root = corpus.Root.FullName;

        var made = CommandLine.Of("migrate", "--corpus", root);
        made.Code.ShouldBe(ExitCode.Ok, made.Error);
        made.Output.ShouldContain("(made)");
        File.Exists(corpus.DatabasePath).ShouldBeTrue();

        var imported = Import(root);
        imported.Code.ShouldBe(ExitCode.Ok, imported.Error);
        var meeting = imported.Value("meeting");
        Guid.TryParse(meeting, out _).ShouldBeTrue(meeting);
        var turns = int.Parse(imported.Value("turns"), CultureInfo.InvariantCulture);
        turns.ShouldBeGreaterThan(0);

        var utterances = new FileInfo(Path.Combine(root, imported.Value("utterances")));
        utterances.Exists.ShouldBeTrue(utterances.FullName);
        File.Exists(Path.Combine(root, imported.Value("transcript"))).ShouldBeTrue();

        // The card that names the meeting, opened as the flat file it is. Reading it back through
        // the corpus would be reading the thing it exists to survive the loss of.
        var card = new FileInfo(Path.Combine(root, imported.Value("manifest")));
        card.Exists.ShouldBeTrue(card.FullName);
        File.ReadAllText(card.FullName).ShouldContain(meeting);

        var status = CommandLine.Of("status", "--corpus", root);
        status.Code.ShouldBe(ExitCode.Ok, status.Error);
        status.Value("meetings").ShouldBe("1 active");
        status.Value("turns").ShouldBe($"{turns}");

        // Said in the meeting, so a hit is search answering rather than a query matching something
        // the index happened to keep.
        var spoken = Words.SaidIn(utterances);
        var found = CommandLine.Of("search", spoken, "--corpus", root);
        found.Code.ShouldBe(ExitCode.Ok, found.Error);
        found.Output.ShouldContain(meeting);
        found.Output.ShouldContain("turn #");

        var rendered = CommandLine.Of("render", meeting, "--corpus", root);
        rendered.Code.ShouldBe(ExitCode.Ok, rendered.Error);
        rendered.Value("turns").ShouldBe($"{turns}");

        var rebuilt = CommandLine.Of("rebuild", "--corpus", root);
        rebuilt.Code.ShouldBe(ExitCode.Ok, rebuilt.Error);
        rebuilt.Output.ShouldContain("1 meetings");

        // The same question after everything was produced again, which is the property a rebuild
        // has to have and the one nothing else would notice losing.
        CommandLine.Of("search", spoken, "--corpus", root).Output.ShouldBe(found.Output);

        var sound = CommandLine.Of("check", "--corpus", root, "--verify-contents");
        sound.Code.ShouldBe(ExitCode.Ok, sound.Error);
        sound.Output.ShouldContain("Sound");
    }

    /// <summary>
    /// The same response is the same meeting. A person retrying a command that half worked is the
    /// ordinary way this happens, and a second copy of something paid for once is the wrong answer
    /// to it.
    /// </summary>
    [Fact]
    public void The_same_response_imported_twice_is_one_meeting()
    {
        using var corpus = new TemporaryCorpus();
        var root = corpus.Root.FullName;
        CommandLine.Of("migrate", "--corpus", root);

        var first = Import(root);
        var second = Import(root);

        second.Code.ShouldBe(ExitCode.Ok, second.Error);
        second.Value("meeting").ShouldStartWith(first.Value("meeting"));
        second.Output.ShouldContain("already here");
        second.Value("turns").ShouldBe(first.Value("turns"));
        second.Values("put back").ShouldBeEmpty();
        CommandLine.Of("status", "--corpus", root).Value("meetings").ShouldBe("1 active");
    }

    /// <summary>
    /// And when the corpus had the row and had lost the paid file, handing it over again puts it
    /// back and the report names it — the same answer the audio door gives, because it is the same
    /// thing happening.
    /// </summary>
    /// <remarks>
    /// The two doors saying it the same way is what the test is for. One of them naming repairs
    /// teaches somebody that this tool names repairs, and the other one's silence would then read
    /// as "nothing was missing" over a corpus that had a hole in it a moment ago.
    /// </remarks>
    [Fact]
    public void A_response_that_puts_a_lost_file_back_says_which_file()
    {
        using var corpus = new TemporaryCorpus();
        var root = corpus.Root.FullName;
        CommandLine.Of("migrate", "--corpus", root);

        var first = Import(root);
        first.Code.ShouldBe(ExitCode.Ok, first.Error);

        var response = first.Value("response");
        File.Delete(Path.Combine(root, response));

        var again = Import(root);

        again.Code.ShouldBe(ExitCode.Ok, again.Error);
        again.Value("put back").ShouldBe(response);

        var sound = CommandLine.Of("check", "--corpus", root, "--verify-contents");
        sound.Code.ShouldBe(ExitCode.Ok, sound.Error);
    }

    /// <summary>
    /// A response filed under a profile that is not the shape of the audio it came from is refused
    /// with nothing written. It is the contract's own refusal arriving at the command line, and
    /// what it protects is the case where a meeting was billed as something other than what was
    /// sent — which a corpus that quietly accepted it would never be able to say again.
    /// </summary>
    [Fact]
    public void A_response_that_is_not_the_shape_its_profile_promises_is_refused_and_nothing_is_filed()
    {
        using var corpus = new TemporaryCorpus();
        var root = corpus.Root.FullName;
        CommandLine.Of("migrate", "--corpus", root);

        var refused = CommandLine.Of(
            "import-response",
            DeepgramFixtures.PathOf(Fixture),
            "--corpus",
            root,
            "--started-at",
            StartedAt,
            "--profile",
            SourceProfile.Diarize.ToWireName());

        refused.Code.ShouldBe(ExitCode.Refused);
        refused.Error.ShouldContain(SourceProfile.Diarize.ToWireName());
        CommandLine.Of("status", "--corpus", root).Value("meetings").ShouldBe("none");
        Directory.Exists(Path.Combine(root, "meetings")).ShouldBeFalse();
    }

    /// <summary>
    /// A meeting the corpus already holds gains a transcript in its own row, walked end to end from
    /// a prompt: bring the audio in, file a response onto that meeting, and find the words in it.
    /// </summary>
    /// <remarks>
    /// The response is <c>single-track-diarized</c> and it has to be. <c>import-audio</c> files
    /// everything it brings in as <c>diarize</c>, so a two-channel response onto that meeting is
    /// refused by the contract before anything is filed — which would make this walk prove the
    /// refusal instead of the card.
    /// </remarks>
    [Fact]
    public void A_meeting_the_corpus_already_holds_is_transcribed_into_that_row_and_not_a_second()
    {
        using var corpus = new TemporaryCorpus();
        var root = corpus.Root.FullName;

        var made = CommandLine.Of("migrate", "--corpus", root);
        made.Code.ShouldBe(ExitCode.Ok, made.Error);

        // Somebody else's WAV, in a folder of its own so nothing about the corpus vouches for it.
        var elsewhere = Directory.CreateTempSubdirectory("meeting-transcriber-tests-");
        try
        {
            var wav = ForeignWav.Steady(
                new FileInfo(Path.Combine(elsewhere.FullName, "meeting.wav")),
                44_100,
                44_100,
                0.2f,
                0.3f);

            var brought = CommandLine.Of(
                "import-audio", wav.FullName,
                "--corpus", root,
                "--started-at", StartedAt,
                "--title", "la del jueves");

            brought.Code.ShouldBe(ExitCode.Ok, brought.Error);
            var meeting = brought.Value("meeting");
            Guid.TryParse(meeting, out _).ShouldBeTrue(meeting);
            brought.Value("profile").ShouldBe("diarize (mixed down to one track)");
            brought.Value("length").ShouldBe("0:00:01");

            var filed = CommandLine.Of(
                "import-response",
                DeepgramFixtures.PathOf(DeepgramFixtures.SingleTrackDiarized),
                "--corpus", root,
                "--meeting", meeting);

            filed.Code.ShouldBe(ExitCode.Ok, filed.Error);

            // No "already here" suffix: these bytes are new, and the meeting is the one that has
            // the audio rather than one this filing minted.
            filed.Value("meeting").ShouldBe(meeting);
            filed.Value("response").ShouldBe($"meetings/{meeting}/{ResponseVersions.First}");
            filed.Value("transcript").ShouldStartWith($"meetings/{meeting}/");
            filed.Value("manifest").ShouldStartWith($"meetings/{meeting}/");
            filed.Value("past audio").ShouldStartWith("speech runs to ");
            var turns = int.Parse(filed.Value("turns"), CultureInfo.InvariantCulture);
            turns.ShouldBeGreaterThan(0);

            // The card: one meeting, not two, and its turns are the corpus's turns.
            var status = CommandLine.Of("status", "--corpus", root);
            status.Code.ShouldBe(ExitCode.Ok, status.Error);
            status.Value("meetings").ShouldBe("1 active");
            status.Value("turns").ShouldBe($"{turns}");

            // And the hit points at the meeting that has the audio, which is the second thing a
            // filing that minted its own would break.
            var spoken = Words.SaidIn(new FileInfo(Path.Combine(root, filed.Value("utterances"))));
            var found = CommandLine.Of("search", spoken, "--corpus", root);
            found.Code.ShouldBe(ExitCode.Ok, found.Error);
            found.Output.ShouldContain(meeting);
            found.Output.ShouldContain("turn #");

            var sound = CommandLine.Of("check", "--corpus", root, "--verify-contents");
            sound.Code.ShouldBe(ExitCode.Ok, sound.Error);
            sound.Output.ShouldContain("Sound");
        }
        finally
        {
            try
            {
                elsewhere.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A leftover temp folder is not worth failing a green test over.
            }
        }
    }

    private static Run Import(string root) => CommandLine.Of(
        "import-response",
        DeepgramFixtures.PathOf(Fixture),
        "--corpus",
        root,
        "--started-at",
        StartedAt,
        "--profile",
        DeepgramFixtures.ProfileOf(Fixture).ToWireName(),
        "--title",
        "la del presupuesto");
}
