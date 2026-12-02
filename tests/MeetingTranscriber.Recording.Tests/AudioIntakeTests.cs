using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording.Import;
using MeetingTranscriber.Recording.Recorder;

namespace MeetingTranscriber.Recording.Tests;

/// <summary>
/// Audio somebody brought becoming a meeting: what the file and the folder it arrived in decide it
/// is, and what the corpus holds afterwards.
/// </summary>
/// <remarks>
/// <para>
/// The one thing every test here is really about is that nothing anywhere in it is asked what a
/// channel carries. The only inputs that decide are the audio's own shape and the folder around
/// it, so a build that grew a way to declare a profile would have nowhere in these to be told one.
/// </para>
/// <para>
/// Every foreign fixture is written by <see cref="ForeignWav"/> at a rate and a width no recording
/// of this application has, because that is what a foreign file is. The one place a fixture is
/// built the other way is <see cref="Recorded"/>, which records a real meeting into a corpus of its
/// own and copies the folder out — a card built by hand there would only prove that this reads what
/// this test writes.
/// </para>
/// </remarks>
public sealed class AudioIntakeTests : IDisposable
{
    private readonly TemporaryCorpus corpus = new();
    private readonly DirectoryInfo elsewhere = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    private readonly UtcTimestamp now = UtcTimestamp.Parse("2026-08-20T11:00:00.000Z");
    private readonly BroughtDetails details = new(
        UtcTimestamp.Parse("2026-05-04T14:00:00.000Z"), "es", "Kickoff con el cliente");

    public AudioIntakeTests() => elsewhere.Create();

    [Fact]
    public void A_single_track_from_disk_becomes_a_meeting()
    {
        using var context = corpus.OpenMigrated();

        var brought = AudioIntake.Bring(context, Foreign("phone.wav", 44_100, 0.5f), details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeFalse();
        brought.WasAlreadyThere.ShouldBeFalse();
        brought.Length.Milliseconds.ShouldBe(1_000);
        brought.Audio.Kind.ShouldBe(ArtifactKind.Audio);
        brought.Audio.RelativePath.ShouldBe($"meetings/{brought.MeetingId}/{MeetingAudio.FileName}");

        // Read back through a second connection, so what is asserted is the database rather than
        // the objects still in this context's tracker.
        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();

        meeting.Id.ShouldBe(brought.MeetingId);
        meeting.StartedAt.ShouldBe(details.StartedAt!.Value);
        meeting.Title.ShouldBe("Kickoff con el cliente");
        meeting.Language.ShouldBe("es");
        meeting.SourceProfile.ShouldBe(SourceProfile.Diarize);
        meeting.Duration.ShouldBe(Duration.FromMilliseconds(1_000));
        meeting.LifecycleState.ShouldBe(LifecycleState.Active);

        // It lands on the rung a stopped recording lands on, so what happens to it next is a press
        // somebody makes rather than a charge this put in motion.
        var kinds = reopened.Artifacts.Where(row => row.MeetingId == meeting.Id)
            .Select(row => row.Kind).ToList();
        kinds.ShouldContain(ArtifactKind.Audio);
        kinds.ShouldContain(ArtifactKind.Manifest);
        MeetingStageExtensions.Of(kinds, Array.Empty<JobKind>()).ShouldBe(MeetingStage.Recorded);
    }

    [Fact]
    public void A_stereo_file_this_application_did_not_record_is_never_two_channels_of_one_meeting()
    {
        using var context = corpus.OpenMigrated();

        var brought = AudioIntake.Bring(
            context, Foreign("call.wav", 44_100, 0.5f, 0.25f), details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeTrue();
        brought.Length.Milliseconds.ShouldBe(1_000);

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();
        meeting.SourceProfile.ShouldBe(SourceProfile.Diarize);
        meeting.Duration.ShouldBe(Duration.FromMilliseconds(1_000));
        Filed(brought).Channels.ShouldBe(AudioFiles.OneTrack);
    }

    [Fact]
    public void How_long_the_meeting_is_comes_off_the_audio_and_never_off_a_header()
    {
        // A second of mono at 16 kHz is what this says it is, and 12.5 ms is what it holds.
        var file = ForeignWav.Truncated(
            new FileInfo(Path.Combine(elsewhere.FullName, "cut-off.wav")),
            rate: 16_000, channels: 1, declared: 32_000, present: 400);

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(context, file, details, now);

        brought.Length.Milliseconds.ShouldBe(13);

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Duration.ShouldBe(Duration.FromMilliseconds(13));
    }

    [Fact]
    public void A_card_beside_audio_this_application_could_not_have_made_decides_nothing()
    {
        var folder = Recorded();

        // A stereo export at 48 kHz, which no recording of this application is — dropped into the
        // folder under the name the card describes, so the card is about it and says multichannel.
        ForeignWav.Steady(MeetingAudio.In(folder), 48_000, 48_000, 0.5f, 0.25f);

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(context, MeetingAudio.In(folder), details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        Filed(brought).Channels.ShouldBe(AudioFiles.OneTrack);
    }

    [Fact]
    public void A_card_says_nothing_about_a_file_it_is_not_about()
    {
        var folder = Recorded();
        var alongside = new FileInfo(Path.Combine(folder.FullName, "from-the-phone.wav"));
        ForeignWav.Steady(alongside, 44_100, 16_000, 0.5f, 0.25f);

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(context, alongside, details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeTrue();
        Filed(brought).Channels.ShouldBe(AudioFiles.OneTrack);
    }

    /// <summary>
    /// The other side of the same rule: this application's own recording, arriving in the folder it
    /// was filed in, is its two sources — and it goes in byte for byte rather than being mixed
    /// down.
    /// </summary>
    /// <remarks>
    /// The folder is a real one this product wrote: a meeting recorded into a corpus of its own and
    /// finished, which is what a backup restored onto another machine holds.
    /// </remarks>
    [Fact]
    public void This_applications_own_recording_arrives_as_its_two_sources()
    {
        var folder = Recorded();
        var audio = MeetingAudio.In(folder);
        var arrived = CorpusFiles.Sha256Of(audio);

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(context, audio, new BroughtDetails(null, null), now);

        brought.Profile.ShouldBe(SourceProfile.Multichannel);
        brought.MixedDown.ShouldBeFalse();
        brought.Audio.Sha256.ShouldBe(arrived);
        Filed(brought).ShouldBe(MeetingAudio.Interchange);

        using var reopened = corpus.Open();
        reopened.Meetings.Single().SourceProfile.ShouldBe(SourceProfile.Multichannel);

        // A new meeting of this corpus, and never the id the card carries. The card is read for
        // what the audio is and what the meeting started, was spoken in and was called, and never for
        // its identity, so a folder handed over twice cannot land on top of a meeting already here.
        brought.MeetingId.ShouldNotBe(MeetingManifest.Read(
            new FileInfo(Path.Combine(folder.FullName, MeetingManifest.FileName)))!.MeetingId);
    }

    [Fact]
    public void A_folder_this_application_recorded_says_when_it_started_what_it_was_in_and_what_it_was_called()
    {
        var folder = Recorded(language: "en", title: "Kickoff con el cliente");
        var card = MeetingManifest.Read(new FileInfo(Path.Combine(folder.FullName, MeetingManifest.FileName)))!;

        using var context = corpus.OpenMigrated();
        AudioIntake.Bring(
            context, MeetingAudio.In(folder), new BroughtDetails(null, null, LanguageWhenNothingSays: "es"), now);

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();

        meeting.StartedAt.ShouldBe(card.StartedAt);
        meeting.Language.ShouldBe(card.Language);
        meeting.Language.ShouldBe("en");
        meeting.Title.ShouldBe(card.Title);
        meeting.Title.ShouldBe("Kickoff con el cliente");
    }

    [Theory]
    [InlineData("2026-05-04T14:00:00.000Z", null, null, "It says the meeting started at 2026-08-20T11:00:00.000Z and 2026-05-04T14:00:00.000Z was given.")]
    [InlineData(null, "en", null, "It says it was spoken in 'es' and 'en' was given.")]
    [InlineData(null, null, "Otra reunion", "It says it was called 'Kickoff con el cliente' and 'Otra reunion' was given.")]
    public void What_somebody_typed_that_the_folder_contradicts_is_refused_and_nothing_is_filed(
        string? started, string? language, string? title, string sentence)
    {
        var folder = Recorded(title: "Kickoff con el cliente");
        var typed = new BroughtDetails(
            started is null ? null : UtcTimestamp.Parse(started), language, title);

        using var context = corpus.OpenMigrated();
        var refused = Should.Throw<RecordingException>(
            () => AudioIntake.Bring(context, MeetingAudio.In(folder), typed, now));

        // The whole sentence the refusal builds for that field, so the card's value and the typed
        // one are each found where they are meant to be and not in the fixed words around them.
        refused.Message.ShouldContain(sentence);
        refused.Message.ShouldContain("Nothing was filed.");
        NothingWasFiled();
    }

    /// <summary>
    /// A typed value the folder agrees with is not a contradiction: the language is compared
    /// ignoring case and the name exactly, and the file goes in.
    /// </summary>
    [Fact]
    public void What_somebody_typed_that_the_folder_agrees_with_is_filed()
    {
        var folder = Recorded(title: "Kickoff con el cliente");

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(
            context,
            MeetingAudio.In(folder),
            new BroughtDetails(now, " ES ", " Kickoff con el cliente "),
            now);

        brought.Profile.ShouldBe(SourceProfile.Multichannel);

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Title.ShouldBe("Kickoff con el cliente");
    }

    /// <summary>
    /// A card with no name takes the one typed. It types no start and no language, which the
    /// shared <c>details</c> does, and which the card would contradict before the title was ever
    /// compared.
    /// </summary>
    [Fact]
    public void A_folder_with_no_name_takes_the_one_typed()
    {
        var folder = Recorded();

        using var context = corpus.OpenMigrated();
        AudioIntake.Bring(
            context, MeetingAudio.In(folder), new BroughtDetails(null, null, Title: "Semanal"), now);

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Title.ShouldBe("Semanal");
    }

    [Fact]
    public void A_single_track_this_application_filed_vouches_for_itself_too()
    {
        var folder = ImportedAsOneTrack(
            UtcTimestamp.Parse("2026-05-04T14:00:00.000Z"), "en", "Llamada con proveedor");

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(
            context, MeetingAudio.In(folder), new BroughtDetails(null, null), now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeFalse();

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();
        meeting.StartedAt.ShouldBe(UtcTimestamp.Parse("2026-05-04T14:00:00.000Z"));
        meeting.Language.ShouldBe("en");
        meeting.Title.ShouldBe("Llamada con proveedor");
    }

    /// <summary>Audio nothing vouches for has to be told when it started.</summary>
    [Fact]
    public void Audio_nothing_vouches_for_has_to_be_told_when_it_started()
    {
        using var context = corpus.OpenMigrated();

        Should.Throw<RecordingException>(
                () => AudioIntake.Bring(
                    context, Foreign("call.wav", 44_100, 0.5f, 0.25f), new BroughtDetails(null, "es"), now))
            .Message.ShouldContain("says when the meeting started");

        NothingWasFiled();
    }

    /// <summary>
    /// Audio nothing vouches for is filed in the language the caller falls back to, and has to be
    /// told one when the caller has none.
    /// </summary>
    [Fact]
    public void Audio_nothing_vouches_for_is_filed_in_the_language_the_caller_falls_back_to()
    {
        using var context = corpus.OpenMigrated();
        var file = Foreign("call.wav", 44_100, 0.5f, 0.25f);
        var started = UtcTimestamp.Parse("2026-05-04T14:00:00.000Z");

        Should.Throw<RecordingException>(
                () => AudioIntake.Bring(context, file, new BroughtDetails(started, null), now))
            .Message.ShouldContain("says what the meeting was spoken in");

        AudioIntake.Bring(context, file, new BroughtDetails(started, null, LanguageWhenNothingSays: "es"), now);

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Language.ShouldBe("es");
    }

    [Fact]
    public void Audio_shaped_like_this_applications_own_with_nothing_saying_so_is_one_track()
    {
        var orphan = new FileInfo(Path.Combine(elsewhere.FullName, MeetingAudio.FileName));
        ForeignWav.Steady(orphan, MeetingAudio.Interchange.SampleRate, 16_000, 0.5f, 0.25f);

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(context, orphan, details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeTrue();
        Filed(brought).Channels.ShouldBe(AudioFiles.OneTrack);

        // What landed is what the row says landed. The mix down is the one step on this path that
        // writes bytes the caller never saw, so a row describing a file the corpus does not hold
        // is the failure it could produce and nothing downstream would ever notice.
        CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, brought.Audio.RelativePath))
            .ShouldBe(brought.Audio.Sha256);

        using var reopened = corpus.Open();
        reopened.Meetings.Single().SourceProfile.ShouldBe(SourceProfile.Diarize);
    }

    [Fact]
    public void What_became_of_the_channels_is_still_in_the_corpus_afterwards()
    {
        using var context = corpus.OpenMigrated();

        var averaged = AudioIntake.Bring(
            context, Foreign("call.wav", 44_100, 0.5f, 0.25f), details, now);
        var untouched = AudioIntake.Bring(
            context, Foreign("phone.wav", 44_100, 0.5f), details, now);

        using var reopened = corpus.Open();

        // Everything else really does agree, so the audit line is carrying the whole difference.
        reopened.Meetings.Select(meeting => meeting.SourceProfile).Distinct()
            .ShouldBe([SourceProfile.Diarize]);

        Said(reopened, averaged.MeetingId).ShouldContain("2 channels averaged into one");
        Said(reopened, untouched.MeetingId).ShouldNotContain("averaged");
    }

    [Fact]
    public void A_folder_saying_two_sources_over_a_single_track_is_still_one_track()
    {
        var folder = Recorded();
        var audio = MeetingAudio.In(folder);

        // One channel at the rate and width a recording of this application has, so everything
        // about it but the channel count agrees with the card beside it.
        ForeignWav.Steady(audio, MeetingAudio.Interchange.SampleRate, 16_000, 0.5f);

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(context, audio, details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeFalse();
        Filed(brought).Channels.ShouldBe(AudioFiles.OneTrack);
    }

    [Fact]
    public void A_card_that_does_not_read_as_a_meetings_vouches_for_nothing()
    {
        var folder = new DirectoryInfo(Path.Combine(elsewhere.FullName, "downloads"));
        folder.Create();
        File.WriteAllText(
            Path.Combine(folder.FullName, MeetingManifest.FileName),
            "{\"name\": \"Some Extension\", \"version\": \"1.0\"}");

        var audio = new FileInfo(Path.Combine(folder.FullName, MeetingAudio.FileName));
        ForeignWav.Steady(audio, MeetingAudio.Interchange.SampleRate, 16_000, 0.5f, 0.25f);

        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(context, audio, details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeTrue();
        Filed(brought).Channels.ShouldBe(AudioFiles.OneTrack);
    }

    /// <summary>
    /// A recording this corpus has not stopped yet is not something to bring in, and what refuses
    /// it is where it is rather than anything read out of it.
    /// </summary>
    /// <remarks>
    /// Its blocks are spooled under the corpus's own folder and reach a meeting through recovery,
    /// so bringing their playback in here would be the same meeting twice. That is worth a probe
    /// because it is the one thing the card reader used to be relied on for — a spool's card is
    /// under the same name and answers a different set of questions, so it used to fail to parse
    /// and refuse by accident. The rule that really holds it runs first and does not depend on a
    /// file parsing.
    /// </remarks>
    [Fact]
    public void A_recording_this_corpus_has_not_stopped_yet_is_not_something_to_bring_in()
    {
        using var context = corpus.OpenMigrated();

        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 1);
        var playback = MeetingAudio.Materialise(prepared.Spool).File;

        // It really is the shape a recording comes out as, so nothing but where it sits is left to
        // refuse it on.
        AudioFiles.FormatOf(playback).ShouldBe(MeetingAudio.Interchange);

        Should.Throw<RecordingException>(() => AudioIntake.Bring(context, playback, details, now))
            .Message.ShouldContain("already a file of this corpus");
    }

    [Fact]
    public void More_channels_than_a_pair_still_become_a_meeting()
    {
        using var context = corpus.OpenMigrated();

        var brought = AudioIntake.Bring(
            context, Foreign("room.wav", 48_000, 0.6f, 0f, 0.6f, 0f, 0.6f, 0f), details, now);

        brought.Profile.ShouldBe(SourceProfile.Diarize);
        brought.MixedDown.ShouldBeTrue();
        Filed(brought).Channels.ShouldBe(AudioFiles.OneTrack);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_same_audio_brought_in_twice_is_one_meeting(int channels)
    {
        var levels = Enumerable.Range(0, channels).Select(index => 0.5f - (0.2f * index)).ToArray();
        var file = Foreign("call.wav", 44_100, levels);

        using var context = corpus.OpenMigrated();

        var first = AudioIntake.Bring(context, file, details, now);
        var again = AudioIntake.Bring(context, file, details, now);

        again.WasAlreadyThere.ShouldBeTrue();
        again.MeetingId.ShouldBe(first.MeetingId);

        again.PutBack.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.Meetings.Select(meeting => meeting.Id).ShouldBe([first.MeetingId]);
        reopened.Artifacts.Count(row => row.Kind == ArtifactKind.Audio).ShouldBe(1);
    }

    [Fact]
    public void The_same_audio_under_another_folder_name_is_still_one_meeting()
    {
        var arrived = Foreign("call.wav", 44_100, 0.5f, 0.25f);

        var renamed = new DirectoryInfo(Path.Combine(elsewhere.FullName, "restored-2026-09-16"));
        renamed.Create();
        var copied = new FileInfo(Path.Combine(renamed.FullName, "reunion con el cliente.wav"));
        arrived.CopyTo(copied.FullName);

        using var context = corpus.OpenMigrated();

        var first = AudioIntake.Bring(context, arrived, details, now);
        var again = AudioIntake.Bring(context, copied, details, now);

        again.WasAlreadyThere.ShouldBeTrue();
        again.MeetingId.ShouldBe(first.MeetingId);
        again.PutBack.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.Meetings.Select(meeting => meeting.Id).ShouldBe([first.MeetingId]);
        reopened.Artifacts.Count(row => row.Kind == ArtifactKind.Audio).ShouldBe(1);
    }

    /// <summary>
    /// And the same audio handed over to a corpus that has the row and has lost the file puts the
    /// file back — and says which one, rather than answering "already here" over a write.
    /// </summary>
    /// <remarks>
    /// Naming it is the whole point of the test. Somebody re-running this reads the answer as a
    /// command that did nothing, and a file having come back means their corpus had a hole in it a
    /// moment ago — which is worth going to look at, and is invisible if the only thing said is
    /// that the meeting was already there.
    /// </remarks>
    [Fact]
    public void Audio_a_row_is_missing_comes_back_and_the_answer_says_which_file()
    {
        var file = Foreign("call.wav", 44_100, 0.5f, 0.25f);

        using var context = corpus.OpenMigrated();
        var first = AudioIntake.Bring(context, file, details, now);

        var lost = CorpusFiles.Locate(corpus.Root, first.Audio.RelativePath);
        lost.Delete();

        var again = AudioIntake.Bring(context, file, details, now);

        again.WasAlreadyThere.ShouldBeTrue();
        again.PutBack.ShouldBe([first.Audio.RelativePath]);

        lost.Refresh();
        lost.Exists.ShouldBeTrue(lost.FullName);
        CorpusFiles.Sha256Of(lost).ShouldBe(first.Audio.Sha256);
    }

    /// <summary>
    /// A meeting's own audio is not something to bring in. It is already here, and bringing it in
    /// would be the same meeting a second time under an id of its own — with the first meeting's
    /// card read as the origin evidence for the copy.
    /// </summary>
    [Fact]
    public void A_file_already_in_this_corpus_is_refused()
    {
        using var context = corpus.OpenMigrated();
        var brought = AudioIntake.Bring(
            context, Foreign("call.wav", 44_100, 0.5f, 0.25f), details, now);

        var filed = CorpusFiles.Locate(corpus.Root, brought.Audio.RelativePath);

        Should.Throw<RecordingException>(() => AudioIntake.Bring(context, filed, details, now))
            .Message.ShouldContain("already a file of this corpus");

        using var reopened = corpus.Open();
        reopened.Meetings.Count().ShouldBe(1);
    }

    /// <summary>Audio that cannot be read at all leaves the corpus exactly as it was.</summary>
    [Fact]
    public void Audio_that_is_not_a_wav_leaves_the_corpus_untouched()
    {
        var file = new FileInfo(Path.Combine(elsewhere.FullName, "meeting.m4a"));
        File.WriteAllBytes(file.FullName, [0x00, 0x00, 0x00, 0x20, 0x66, 0x74, 0x79, 0x70]);

        using var context = corpus.OpenMigrated();

        Should.Throw<AudioCaptureException>(() => AudioIntake.Bring(context, file, details, now));

        NothingWasFiled();
    }

    /// <summary>
    /// A width this build has no reader for stops before anything is filed, rather than half way
    /// through a mix down with a meeting already in the corpus.
    /// </summary>
    [Fact]
    public void A_width_this_build_cannot_read_leaves_the_corpus_untouched()
    {
        var file = new FileInfo(Path.Combine(elsewhere.FullName, "studio.wav"));
        ForeignWav.Wide(file, rate: 48_000, channels: 2, frames: 16_000);

        using var context = corpus.OpenMigrated();

        Should.Throw<AudioCaptureException>(() => AudioIntake.Bring(context, file, details, now));

        NothingWasFiled();
    }

    /// <summary>
    /// Bringing audio in queues nothing, for the same reason stopping a recording does: what comes
    /// next spends the user's own Deepgram credit, and importing a file is not somebody agreeing to
    /// pay for it.
    /// </summary>
    [Fact]
    public void Bringing_audio_in_queues_no_work_on_the_meeting()
    {
        using var context = corpus.OpenMigrated();

        AudioIntake.Bring(context, Foreign("call.wav", 44_100, 0.5f, 0.25f), details, now);

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.ShouldBeEmpty();
    }

    /// <summary>
    /// Nothing is left beside the meeting's audio afterwards. The mix down is a working file, and a
    /// second copy of a meeting's audio under a name nothing looks for is exactly what the
    /// reconciler would later find and be unable to explain.
    /// </summary>
    [Fact]
    public void The_mix_down_is_not_left_in_the_meetings_folder()
    {
        using var context = corpus.OpenMigrated();

        var brought = AudioIntake.Bring(
            context, Foreign("call.wav", 44_100, 0.5f, 0.25f), details, now);

        Folder(brought.MeetingId).GetFiles().Select(file => file.Name)
            .ShouldBe([MeetingAudio.FileName, MeetingManifest.FileName], ignoreOrder: true);
    }

    /// <summary>
    /// And no folder is left behind by a filing that never happened, which the reconciler walks
    /// files rather than folders to find and so would never mention.
    /// </summary>
    [Fact]
    public void A_filing_that_did_not_happen_leaves_no_folder_behind()
    {
        var file = new FileInfo(Path.Combine(elsewhere.FullName, "studio.wav"));
        ForeignWav.Wide(file, rate: 48_000, channels: 2, frames: 16_000);

        using var context = corpus.OpenMigrated();

        Should.Throw<AudioCaptureException>(() => AudioIntake.Bring(context, file, details, now));

        var meetings = new DirectoryInfo(Path.Combine(corpus.Root.FullName, CorpusFiles.Meetings));
        meetings.Refresh();
        if (meetings.Exists)
        {
            meetings.GetDirectories().ShouldBeEmpty();
        }
    }

    public void Dispose()
    {
        corpus.Dispose();

        try
        {
            elsewhere.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder is not worth failing a green test over.
        }
    }

    /// <summary>
    /// A second of audio that arrived from somewhere else, in a folder with nothing else in it and
    /// at a rate no recording of this application has.
    /// </summary>
    private FileInfo Foreign(string name, int rate, params float[] levels) => ForeignWav.Steady(
        new FileInfo(Path.Combine(elsewhere.FullName, name)), rate, rate, levels);

    /// <summary>
    /// A meeting folder this product really wrote: recorded into a corpus of its own, finished, and
    /// left with its audio and the card beside it — which is what a backup holds.
    /// </summary>
    private DirectoryInfo Recorded(string language = "es", string? title = null)
    {
        using var other = new TemporaryCorpus();
        using var context = other.OpenMigrated();

        using var prepared = MeetingRecordings.Open(context, language, now);
        Fabricated.Spools(prepared.Spool, seconds: 1);

        // Named before it is finished, because finishing is what writes the card from the row.
        if (title is not null)
        {
            context.Meetings.Single(meeting => meeting.Id == prepared.MeetingId).Title = title;
            context.SaveChanges();
        }

        MeetingRecordings.Finish(context, prepared.MeetingId, now);

        return CopiedOut(other, prepared.MeetingId, "restored");
    }

    /// <summary>
    /// A meeting folder this application wrote for a file it brought in as one track, with a card
    /// that says what was typed then.
    /// </summary>
    private DirectoryInfo ImportedAsOneTrack(UtcTimestamp startedAt, string language, string title)
    {
        using var other = new TemporaryCorpus();
        using var context = other.OpenMigrated();

        var brought = AudioIntake.Bring(
            context,
            Foreign("phone.wav", 44_100, 0.5f),
            new BroughtDetails(startedAt, language, title),
            now);

        return CopiedOut(other, brought.MeetingId, "restored-one-track");
    }

    /// <summary>
    /// Copied out before the corpus it was made in goes away, because that is what somebody holding
    /// a restored folder actually has: the files, and no database behind them.
    /// </summary>
    private DirectoryInfo CopiedOut(TemporaryCorpus from, Guid meetingId, string name)
    {
        var filed = new DirectoryInfo(Path.Combine(
            from.Root.FullName, CorpusFiles.Meetings, meetingId.ToString()));

        var restored = new DirectoryInfo(Path.Combine(elsewhere.FullName, name));
        restored.Create();
        foreach (var file in filed.GetFiles())
        {
            file.CopyTo(Path.Combine(restored.FullName, file.Name), overwrite: true);
        }

        return restored;
    }

    private DirectoryInfo Folder(Guid meetingId) => new(Path.Combine(
        corpus.Root.FullName, CorpusFiles.Meetings, meetingId.ToString()));

    /// <summary>What the corpus ended up holding, read back off the disk.</summary>
    private StreamFormat Filed(BroughtMeeting brought) =>
        AudioFiles.Read(CorpusFiles.Locate(corpus.Root, brought.Audio.RelativePath)).Format;

    /// <summary>What the corpus recorded about this meeting having been brought in.</summary>
    private static string Said(CorpusDbContext corpus, Guid meetingId) => corpus.AuditEvents
        .Single(row => row.MeetingId == meetingId && row.Action == "audio imported")
        .Detail ?? string.Empty;

    /// <summary>The corpus as it was before anything was brought in: no meeting, and no file.</summary>
    private void NothingWasFiled()
    {
        using var reopened = corpus.Open();
        reopened.Meetings.ShouldBeEmpty();
        reopened.Artifacts.ShouldBeEmpty();

        var meetings = new DirectoryInfo(Path.Combine(corpus.Root.FullName, CorpusFiles.Meetings));
        meetings.Refresh();
        if (meetings.Exists)
        {
            meetings.GetFiles("*", SearchOption.AllDirectories).ShouldBeEmpty();
        }
    }
}
