using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

/// <summary>
/// The write path for the part of the corpus nothing can produce again. Until this existed the
/// human layer had tables, constraints and a backup policy, and nothing in the application that put
/// a row in any of them — so every rule about it was a rule about a shape nobody filled.
/// </summary>
/// <remarks>
/// Most of what is asserted here the database would refuse on its own, and those assertions are
/// still worth having: they say the service reaches the constraint rather than failing earlier for
/// its own reasons. The ones that matter most are the two the schema cannot state at all — one
/// person is the user of this install, and a label somebody resolved outranks one the recording
/// guessed — because for those this class is the only thing standing between the rule and a corpus
/// that quietly breaks it.
/// </remarks>
public class HumanLayerTests
{
    /// <summary>
    /// One pass over every table <c>docs/corpus.md</c> calls the human layer. It is deliberately one
    /// test rather than nine: what is being asserted is that there is a way in for all of them, and
    /// nine passing tests with a tenth table nobody can write is the state this replaced.
    /// </summary>
    [Fact]
    public void Every_table_of_the_human_layer_has_a_way_in()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var organization = human.Root(NodeKind.Organization, "TechSed");
        var initiative = human.Under(organization, NodeKind.Initiative, "Coati");
        var ada = human.Add("Ada");
        var meeting = fixture.Meeting("la daily");

        human.ThisIsMe(ada);
        human.Join(ada, organization);
        human.Link(meeting.Id, initiative, MeetingNodeRole.WorkOf);
        human.Name(meeting.Id, ada, MeetingPersonRole.Attended);
        human.Assign(meeting.Id, "ch1:speaker_0", ada);
        human.Correct("quati", "Coati", under: initiative);
        human.Describe(meeting, "la daily del equipo", "arranca el sprint");
        human.Keep(
            "trabajo",
            new MeetingFiling(
                null,
                [new ChosenPath([organization.Id, initiative.Id])],
                [],
                [],
                [new ChosenPerson(ada.Id, Attended: true, Subject: false)]));
        human.Mark(fixture.ExtractionRunId(meeting), ordinal: 0, ActionItemState.Done, ada);

        context.Nodes.Count().ShouldBe(2);
        context.Templates.Count().ShouldBe(1);
        context.TemplateNodes.Count().ShouldBe(1);
        context.TemplatePeople.Count().ShouldBe(1);
        context.People.Count().ShouldBe(1);
        context.Affiliations.Count().ShouldBe(1);
        context.MeetingNodes.Count().ShouldBe(1);
        context.MeetingPeople.Count().ShouldBe(1);
        context.SpeakerAssignments.Count().ShouldBe(1);
        context.TerminologyCorrections.Count().ShouldBe(1);
        context.ActionItemProgress.Count().ShouldBe(1);

        var stored = context.Meetings.Single();
        stored.Title.ShouldBe("la daily del equipo");
        stored.Context.ShouldBe("arranca el sprint");
    }

    /// <summary>
    /// The title is on the recovery card, and it is the one of that card's five fields a person
    /// moves after the meeting was filed. So renaming writes the card, and the probe is the
    /// situation the card exists for: the corpus is closed and the file is all that is left to
    /// answer from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The meeting is given its card first, the way filing one leaves it, so what is being probed
    /// is a card going stale rather than one never written. Those are different failures and only
    /// the first is what a rename does.
    /// </para>
    /// <para>
    /// Read back through <c>MeetingManifest.Read</c> rather than by looking for the new title in
    /// the text. A file holding the right characters in the wrong shape is not a card anybody
    /// recovers from, and a substring check would call it one.
    /// </para>
    /// </remarks>
    [Fact]
    public void Renaming_a_meeting_leaves_its_card_saying_the_new_title()
    {
        using var corpus = new TemporaryCorpus();
        Guid meetingId;
        string card;

        using (var context = corpus.OpenMigrated())
        {
            var fixture = new HumanLayerFixture(context, corpus.Root);
            var meeting = fixture.Meeting("la daily");
            meetingId = meeting.Id;
            var filed = MeetingManifest.Write(context, meeting.Id, HumanLayerFixture.Now);
            MeetingManifest.Read(CorpusFiles.Locate(corpus.Root, filed.RelativePath)).Title.ShouldBe("la daily");

            fixture.HumanLayer.Describe(meeting, "la daily del equipo", "arranca el sprint");

            // Still the one card and the one row: the file is replaced where it stands, which is
            // what keeps a rename out of the artifacts table as a second entry for the same path.
            var manifest = context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.Manifest);
            manifest.Id.ShouldBe(filed.Id);
            manifest.Origin.ShouldBe(ArtifactOrigin.Source);
            card = CorpusFiles.Locate(corpus.Root, manifest.RelativePath).FullName;
        }

        var recovered = MeetingManifest.Read(new FileInfo(card));

        recovered.MeetingId.ShouldBe(meetingId);
        recovered.Title.ShouldBe("la daily del equipo");
    }

    /// <summary>
    /// The other half of the same promise: a rename whose card cannot be written does not happen.
    /// Saving the row on its own and letting the card write throw afterwards would leave exactly
    /// the folder this is about — a meeting renamed in the database and named the old way on disk
    /// — in a narrower window and with nobody told which of the two it got.
    /// </summary>
    /// <remarks>
    /// A directory standing where the card goes is how the write is made to fail. It is the
    /// nearest thing this suite can arrange to a full disk, and what matters is that the failure
    /// arrives from the filesystem at the moment of replacing, which is where a real one would —
    /// Windows calls that one access denied rather than an I/O error, which is why the type
    /// asserted is the one it actually throws and not the family it looks like it belongs to.
    /// The title is then read past the tracked entity: a rolled-back transaction does not undo
    /// what EF holds in memory, and what is being asserted is what the corpus kept.
    /// </remarks>
    [Fact]
    public void A_rename_whose_card_cannot_be_written_does_not_happen_at_all()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var meeting = fixture.Meeting("la daily");
        var filed = MeetingManifest.Write(context, meeting.Id, HumanLayerFixture.Now);

        var card = CorpusFiles.Locate(corpus.Root, filed.RelativePath);
        card.Delete();
        Directory.CreateDirectory(card.FullName);

        Should.Throw<UnauthorizedAccessException>(() =>
            fixture.HumanLayer.Describe(meeting, "la daily del equipo", "arranca el sprint"));

        context.Meetings.AsNoTracking().Single().Title.ShouldBe("la daily");
    }

    /// <summary>
    /// The flag is on one row and moves whole. Two of them would leave <c>Speakers.Resolve</c>
    /// settling a voice onto whichever the query happened to return first, which is a wrong name on
    /// somebody's words and nothing failing.
    /// </summary>
    [Fact]
    public void Exactly_one_person_is_the_user_of_this_install()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var first = human.Add("Ada");
        var second = human.Add("Renata");
        human.ThisIsMe(first);
        human.ThisIsMe(second);

        context.People.Where(person => person.IsMe).Select(person => person.DisplayName)
            .ToArray()
            .ShouldBe(["Renata"]);
    }

    /// <summary>Saying it twice about the same person leaves them the one, not nobody.</summary>
    [Fact]
    public void Saying_it_again_about_the_same_person_changes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var ada = human.Add("Ada");
        human.ThisIsMe(ada);
        human.ThisIsMe(ada);

        context.People.Single(person => person.IsMe).Id.ShouldBe(ada.Id);
    }

    /// <summary>
    /// Nobody is a first-class answer and the one every corpus starts on. It is what the screen
    /// that asks reads to know it still has to, so an install where this came back with somebody
    /// would never ask and the microphone's voice would settle onto a row nobody named.
    /// </summary>
    [Fact]
    public void Nobody_is_using_this_install_until_somebody_says()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        human.Add("Ada");

        human.Me().ShouldBeNull();
    }

    [Fact]
    public void Answering_who_is_using_this_install_names_them_and_keeps_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        human.ThisIsMe("Ada");

        human.Me()!.DisplayName.ShouldBe("Ada");
        context.People.Single().IsMe.ShouldBeTrue();
    }

    /// <summary>
    /// It is rendered into the heading of every turn this person spoke, so the trim is the
    /// writer's rather than a screen's — a second caller would otherwise put the spaces back.
    /// </summary>
    [Fact]
    public void The_answer_is_kept_without_the_spaces_around_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        human.ThisIsMe("  Ada Lovelace  ").DisplayName.ShouldBe("Ada Lovelace");
    }

    /// <summary>
    /// Two rows carrying the flag is a corpus that cannot say who is using it, and the honest
    /// answer to that is the one this already has for a corpus nobody has answered in. Reading
    /// either row would put one person's name on the other's words; throwing would take the window
    /// that asks the question down over a row, on every start, with no way back.
    /// </summary>
    [Fact]
    public void A_corpus_naming_two_users_names_nobody()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        Both(context, human);

        human.Me().ShouldBeNull();
    }

    /// <summary>
    /// And it repairs itself by being answered. That is what makes the answer above safe to give:
    /// the screen goes back to asking, and the next answer leaves exactly one row flagged whatever
    /// it walked in on.
    /// </summary>
    [Fact]
    public void Answering_a_corpus_that_names_two_users_leaves_one()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        Both(context, human);
        human.ThisIsMe("Ada Lovelace");

        context.People.Count(person => person.IsMe).ShouldBe(1);
        human.Me()!.DisplayName.ShouldBe("Ada Lovelace");
    }

    /// <summary>
    /// A corpus in the state nothing in this application produces. It is written straight onto the
    /// rows rather than through <c>ThisIsMe</c>, which is what refuses it — the schema cannot,
    /// for the reason that method gives.
    /// </summary>
    private static void Both(CorpusDbContext context, HumanLayer human)
    {
        foreach (var person in new[] { human.Add("Ada"), human.Add("Jo") })
        {
            person.IsMe = true;
        }

        context.SaveChanges();
    }

    /// <summary>
    /// The whole of what makes the answer editable. A second row would leave the first standing on
    /// every meeting that already cites it, so a corpus with one user would grow a person per
    /// correction and the old citations would keep the misspelling.
    /// </summary>
    [Fact]
    public void Answering_again_corrects_the_same_person_rather_than_naming_a_second()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("la daily");
        var first = human.ThisIsMe("Adam");
        human.Assign(meeting.Id, "ch1:speaker_0", first, SpeakerAssignmentSource.Channel);

        var corrected = human.ThisIsMe("Ada");

        corrected.Id.ShouldBe(first.Id);
        context.People.Count().ShouldBe(1);
        context.SpeakerAssignments.Single().PersonId.ShouldBe(first.Id);
        human.Me()!.DisplayName.ShouldBe("Ada");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_answer_is_not_one(string blank)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        Should.Throw<ArgumentException>(() => human.ThisIsMe(blank));
        context.People.ShouldBeEmpty();
    }

    /// <summary>
    /// The one assignment the system is allowed to make without being asked, and the whole of what
    /// answering the question buys: from here on the microphone's own voice reads as a name.
    /// </summary>
    [Fact]
    public void The_microphone_catching_one_voice_settles_it_on_whoever_is_using_this_install()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("la daily");
        var ada = human.ThisIsMe("Ada");

        var settled = human.SettleTheMicrophone(meeting.Id, SourceProfile.Multichannel, Heard);

        settled!.SpeakerLabel.ShouldBe("ch1:speaker_0");
        settled.PersonId.ShouldBe(ada.Id);
        settled.AssignedBy.ShouldBe(SpeakerAssignmentSource.Channel);

        // The other side of the meeting is somebody else's and stays unresolved: a channel names a
        // source and never a person, and nobody has said who was on the loopback.
        context.SpeakerAssignments.Select(assignment => assignment.SpeakerLabel)
            .ToArray()
            .ShouldBe(["ch1:speaker_0"]);
    }

    /// <summary>
    /// The half the card is named after. Until somebody says who is using this install there is no
    /// row to settle a voice onto, and inventing one would put a name nobody gave on somebody's
    /// own words.
    /// </summary>
    [Fact]
    public void The_microphone_settles_nothing_while_nobody_has_said_who_is_using_this_install()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("la daily");
        human.Add("Ada");

        human.SettleTheMicrophone(meeting.Id, SourceProfile.Multichannel, Heard).ShouldBeNull();
        context.SpeakerAssignments.ShouldBeEmpty();
    }

    /// <summary>
    /// Two people sharing the microphone is an ordinary meeting and not a fault. Which of them is
    /// the user is exactly what the recording cannot know, so both wait for a person.
    /// </summary>
    [Fact]
    public void The_microphone_catching_two_voices_settles_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("la de a tres");
        human.ThisIsMe("Ada");

        var shared = Heard.Append(Said(AudioChannel.Microphone, "ch1:speaker_1", "y yo tambien"));

        human.SettleTheMicrophone(meeting.Id, SourceProfile.Multichannel, shared).ShouldBeNull();
        context.SpeakerAssignments.ShouldBeEmpty();
    }

    /// <summary>
    /// One track has no microphone channel to be deterministic about, so nothing on it is settled
    /// by the recording however few voices it caught.
    /// </summary>
    [Fact]
    public void A_meeting_recorded_as_one_track_settles_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una importada");
        human.ThisIsMe("Ada");

        var track = new[] { Said(channel: null, "speaker_0", "hola") };

        human.SettleTheMicrophone(meeting.Id, SourceProfile.Diarize, track).ShouldBeNull();
        context.SpeakerAssignments.ShouldBeEmpty();
    }

    /// <summary>
    /// Through this door as well as through <c>Assign</c>'s own. Somebody who said which voice is
    /// whose answered a question the recording was only guessing at, and a later filing of the same
    /// response arriving at the same conclusion by default does not get to take it back.
    /// </summary>
    [Fact]
    public void What_the_microphone_settles_never_overwrites_what_a_person_resolved()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("la daily");
        human.ThisIsMe("Ada");
        var jo = human.Add("Jo");
        human.Assign(meeting.Id, "ch1:speaker_0", jo);

        human.SettleTheMicrophone(meeting.Id, SourceProfile.Multichannel, Heard);

        var assignment = context.SpeakerAssignments.Single();
        assignment.PersonId.ShouldBe(jo.Id);
        assignment.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
    }

    /// <summary>
    /// A meeting with one voice on the microphone and one on the loopback, which is the only shape
    /// in which the recording settles anybody by itself.
    /// </summary>
    private static IEnumerable<SpeechSegment> Heard =>
    [
        Said(AudioChannel.Microphone, "ch1:speaker_0", "arranco yo"),
        Said(AudioChannel.Loopback, "ch0:speaker_0", "dale"),
    ];

    private static SpeechSegment Said(AudioChannel? channel, string label, string text) =>
        new(Duration.Zero, Duration.FromMilliseconds(1_000), channel, label, text);

    /// <summary>
    /// The recording only ever guessed: the microphone came back with one speaker, so there was
    /// nobody else it could be. Somebody who said which voice is whose answered a question, and the
    /// answer is not overwritten by a later capture arriving at the same conclusion by default.
    /// </summary>
    [Fact]
    public void A_label_the_recording_settled_does_not_overwrite_one_a_person_resolved()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var ada = human.Add("Ada");
        var jo = human.Add("Jo");

        human.Assign(meeting.Id, "ch1:speaker_0", ada);
        human.Assign(meeting.Id, "ch1:speaker_0", jo, SpeakerAssignmentSource.Channel);

        var assignment = context.SpeakerAssignments.Single();
        assignment.PersonId.ShouldBe(ada.Id);
        assignment.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
    }

    /// <summary>The other direction, which is a person correcting the guess and has to land.</summary>
    [Fact]
    public void A_person_resolving_a_label_overwrites_what_the_recording_settled()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var ada = human.Add("Ada");
        var jo = human.Add("Jo");

        human.Assign(meeting.Id, "ch1:speaker_0", ada, SpeakerAssignmentSource.Channel);
        human.Assign(meeting.Id, "ch1:speaker_0", jo);

        var assignment = context.SpeakerAssignments.Single();
        assignment.PersonId.ShouldBe(jo.Id);
        assignment.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
    }

    /// <summary>
    /// A meeting transcribed again into a different set of labels leaves rows saying somebody spoke
    /// where, as this corpus now reads it, they did not. The row is the lie an agent reading
    /// <c>speaker_assignments</c> straight gets, and search's <c>EXISTS</c> only hides it.
    /// </summary>
    /// <remarks>
    /// The voice a turn still carries is the other half of one fact and not a second one: without
    /// it the delete could have been written as <i>take every assignment off and let the render put
    /// them back</i>, and nothing puts back a name somebody typed. So the row that stays is checked
    /// down to who and how and when, which is everything a re-write would have lost.
    /// </remarks>
    [Fact]
    public void A_voice_no_turn_carries_is_forgotten_and_one_a_turn_carries_is_left_alone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("la daily");
        fixture.Spoke(meeting, ordinal: 0, AudioChannel.Microphone);
        var settled = human.Assign(meeting.Id, fixture.LabelOf(AudioChannel.Microphone), human.Add("Ada"));
        human.Assign(meeting.Id, fixture.LabelOf(AudioChannel.Loopback), human.Add("Jo"));

        human.ForgetVoicesNoTurnHas(meeting.Id).ShouldBe(1);

        var kept = context.SpeakerAssignments.AsNoTracking().ShouldHaveSingleItem();
        kept.SpeakerLabel.ShouldBe(fixture.LabelOf(AudioChannel.Microphone));
        kept.PersonId.ShouldBe(settled.PersonId);
        kept.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
        kept.AssignedAt.ShouldBe(settled.AssignedAt);
    }

    /// <summary>
    /// Another meeting's rows are another meeting's. A label is only unique inside one meeting —
    /// <c>ch1:speaker_0</c> is every meeting's first microphone voice — so a delete that read the
    /// label and not the meeting would take somebody's name off a meeting nothing re-rendered, and
    /// a turn of the wrong meeting would keep one that should have gone.
    /// </summary>
    [Fact]
    public void Forgetting_a_voice_reaches_no_other_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var rendered = fixture.Meeting("la que se re-renderiza");
        var untouched = fixture.Meeting("la otra");
        var label = fixture.LabelOf(AudioChannel.Microphone);
        var ada = human.Add("Ada");

        // The turn is the other meeting's, so the label is carried in this corpus and not by the
        // meeting being re-derived. A subquery that forgot which meeting it was reading would keep
        // the row this asserts went.
        fixture.Spoke(untouched, ordinal: 0, AudioChannel.Microphone);
        human.Assign(rendered.Id, label, ada);
        human.Assign(untouched.Id, label, ada);

        human.ForgetVoicesNoTurnHas(rendered.Id).ShouldBe(1);

        context.SpeakerAssignments.AsNoTracking().ShouldHaveSingleItem().MeetingId.ShouldBe(untouched.Id);
    }

    /// <summary>
    /// Somebody's own one to one is a meeting they attended and are the subject of, so the two roles
    /// are two rows — and taking one off has to leave the other, which is what a single row per
    /// person could not do.
    /// </summary>
    [Fact]
    public void Naming_somebody_under_both_roles_keeps_the_other_when_one_comes_off()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("un 1:1");
        var jo = human.Add("Jo");

        human.Name(meeting.Id, jo, MeetingPersonRole.Attended);
        human.Name(meeting.Id, jo, MeetingPersonRole.Subject);
        // Twice under one role is one row: the caller asked for them to be on it, and they are.
        human.Name(meeting.Id, jo, MeetingPersonRole.Subject);
        context.MeetingPeople.Count().ShouldBe(2);

        human.Unname(meeting.Id, jo, MeetingPersonRole.Attended);

        context.MeetingPeople.Single().Role.ShouldBe(MeetingPersonRole.Subject);
    }

    /// <summary>The same shape one level over: a meeting is work of two projects, and loses one.</summary>
    [Fact]
    public void Unlinking_one_node_leaves_the_others()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("dos proyectos");
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");
        var huemul = human.Under(techsed, NodeKind.Initiative, "Huemul");

        human.Link(meeting.Id, coati, MeetingNodeRole.WorkOf);
        human.Link(meeting.Id, huemul, MeetingNodeRole.WorkOf);
        human.Link(meeting.Id, huemul, MeetingNodeRole.WorkOf);
        context.MeetingNodes.Count().ShouldBe(2);

        human.Unlink(meeting.Id, coati, MeetingNodeRole.WorkOf);
        // And one that was never there, which is not a failure: it is not linked, as asked.
        human.Unlink(meeting.Id, coati, MeetingNodeRole.About);

        context.MeetingNodes.Single().NodeId.ShouldBe(huemul.Id);
    }

    /// <summary>
    /// Leaving closes the spell instead of deleting it, which is what makes the interview still
    /// readable as an interview after the candidate was hired.
    /// </summary>
    [Fact]
    public void Leaving_an_organization_closes_the_spell_and_keeps_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var northwind = human.Root(NodeKind.Organization, "Northwind");
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var vikram = human.Add("Vikram");

        var was = human.Join(vikram, northwind);
        human.Leave(was, HumanLayerFixture.Hired);
        human.Join(vikram, techsed, from: HumanLayerFixture.Hired);

        context.Affiliations.Count().ShouldBe(2);
        var spells = context.Affiliations.ToArray();
        spells.Single(spell => spell.Held(HumanLayerFixture.Interviewed)).OrganizationId.ShouldBe(northwind.Id);
        spells.Single(spell => spell.Held(HumanLayerFixture.Now)).OrganizationId.ShouldBe(techsed.Id);
    }

    /// <summary>
    /// A correction applies inside a node, inside one meeting, or everywhere. Both scopes at once is
    /// a caller that has not decided which, and it is refused before it reaches the CHECK that says
    /// the same thing — so the message names the two scopes rather than the constraint.
    /// </summary>
    [Fact]
    public void A_correction_is_scoped_to_a_node_or_a_meeting_or_to_neither()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var node = human.Root(NodeKind.Organization, "TechSed");

        human.Correct("quati", "Coati", under: node);
        human.Correct("huemul", "Huemul", meetingId: meeting.Id);
        human.Correct("deepgran", "Deepgram");

        Should.Throw<ArgumentException>(() => human.Correct("x", "y", under: node, meetingId: meeting.Id));

        context.TerminologyCorrections.Count().ShouldBe(3);
    }

    /// <summary>Editing one changes what it writes, and leaves what it matches on.</summary>
    [Fact]
    public void A_correction_is_edited_without_becoming_a_second_one()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var correction = human.Correct("quati", "Coaty");
        human.Recorrect(correction, "Coati", TerminologyMatchMode.IgnoreCase);

        var stored = context.TerminologyCorrections.Single();
        stored.Id.ShouldBe(correction.Id);
        stored.WrongText.ShouldBe("quati");
        stored.CorrectText.ShouldBe("Coati");
        stored.MatchMode.ShouldBe(TerminologyMatchMode.IgnoreCase);

        human.Drop(stored);
        context.TerminologyCorrections.ShouldBeEmpty();
    }

    /// <summary>
    /// Renaming somebody leaves them the same person, which is the whole reason a name is a column
    /// and not the key: every meeting that named them still does.
    /// </summary>
    [Fact]
    public void Renaming_somebody_leaves_them_on_the_meetings_that_named_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var person = human.Add("Ada L.");
        human.Name(meeting.Id, person, MeetingPersonRole.Attended);
        var before = person.UpdatedAt;

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        human.Rename(person, "Ada Lovelace");

        var stored = context.People.Single();
        stored.Id.ShouldBe(person.Id);
        stored.DisplayName.ShouldBe("Ada Lovelace");
        stored.CreatedAt.ShouldBe(before);
        stored.UpdatedAt.ShouldBeGreaterThan(before);
        context.MeetingPeople.Single().PersonId.ShouldBe(person.Id);
    }

    /// <summary>
    /// A node keeps its identity through a rename, which is what makes every meeting filed under it
    /// stay filed and read the new name without anything being filed again.
    /// </summary>
    [Fact]
    public void Renaming_a_node_leaves_every_meeting_filed_under_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var techsed = human.Root(NodeKind.Organization, "Techsedd");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coaty");
        var topic = human.Under(coati, NodeKind.Topic, "difusion");
        var first = fixture.Meeting("la daily");
        var second = fixture.Meeting("la otra");

        human.Link(first.Id, topic, MeetingNodeRole.WorkOf);
        human.Link(second.Id, topic, MeetingNodeRole.WorkOf);

        human.Rename(techsed, "TechSed").ShouldNotBeNull();
        human.Rename(coati, "Coati").ShouldNotBeNull();
        human.Rename(topic, "Difusión").ShouldNotBeNull();

        context.MeetingNodes.Count().ShouldBe(2);
        context.Nodes.Single(node => node.Id == techsed.Id).Name.ShouldBe("TechSed");
        context.Nodes.Single(node => node.Id == coati.Id).Name.ShouldBe("Coati");
        context.Nodes.Single(node => node.Id == topic.Id).Name.ShouldBe("Difusión");

        var classifying = new MeetingClassificationRepository(context, fixture.Clock);

        foreach (var meeting in new[] { first, second })
        {
            var read = classifying.Of(meeting.Id);
            read.Chosen.WorkOf.Single().Nodes.ShouldBe([techsed.Id, coati.Id, topic.Id]);
            read.Tree.Single(node => node.Id == topic.Id).Name.ShouldBe("Difusión");
        }
    }

    /// <summary>
    /// An organization is a node at depth zero, so renaming one is the same act — and everybody at
    /// it is still at it, because an affiliation points at an id and never at a name.
    /// </summary>
    [Fact]
    public void Renaming_an_organization_leaves_every_affiliation_to_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var techsed = human.Root(NodeKind.Organization, "Techsedd");
        var ada = human.Add("Ada");
        var jo = human.Add("Jo");

        human.Join(ada, techsed);
        human.Join(jo, techsed);

        human.Rename(techsed, "TechSed").ShouldNotBeNull();

        context.Affiliations.Count().ShouldBe(2);
        context.Affiliations.ToArray().ShouldAllBe(spell => spell.OrganizationId == techsed.Id);
        context.Nodes.Single().Name.ShouldBe("TechSed");
    }

    /// <summary>
    /// The reason a rename finds its own row. A screen reads the tree through a context it closes,
    /// so the node it hands over is detached — and a method that assigned to it would save nothing,
    /// report nothing, and let the redraw put the old name back over the correction.
    /// </summary>
    [Fact]
    public void Renaming_something_this_corpus_no_longer_holds_answers_with_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var ada = human.Add("Ada");

        context.Nodes.Remove(context.Nodes.Single(node => node.Id == techsed.Id));
        context.People.Remove(context.People.Single(person => person.Id == ada.Id));
        context.SaveChanges();

        human.Rename(techsed, "otro").ShouldBeNull();
        human.Rename(ada, "otra").ShouldBeNull();

        context.Nodes.ShouldBeEmpty();
        context.People.ShouldBeEmpty();
    }

    /// <summary>
    /// The commonest correction anybody makes on the screen is the second half of a name typed
    /// twice, and it is the one that collides. The tree refuses it in words rather than letting
    /// SQLite refuse it as <em>an error occurred while saving the entity changes</em>, which is what
    /// the screen would otherwise put in front of somebody.
    /// </summary>
    /// <remarks>
    /// Over every way a name reaches the tree, not only the rename: the same clash is a new root, a
    /// new child, and a rename, and three green cases with a fourth way in that nothing asks is the
    /// shape this exists to avoid. Renaming something to what it already says is not a clash with
    /// itself, which is the arithmetic that goes wrong if the row is not excluded.
    /// </remarks>
    [Fact]
    public void A_name_something_beside_it_already_carries_is_refused_in_words()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var mistyped = human.Root(NodeKind.Organization, "Techsedd");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");

        Should.Throw<ClassificationException>(() => human.Rename(mistyped, "TechSed"))
            .Message.ShouldContain("TechSed");

        Should.Throw<ClassificationException>(() => human.Root(NodeKind.Organization, "TechSed"));
        Should.Throw<ClassificationException>(() => human.Under(techsed, NodeKind.Initiative, "Coati"));

        // Beside it and not anywhere: the same word under another parent is a different name.
        human.Under(mistyped, NodeKind.Initiative, "Coati").ShouldNotBeNull();

        // And a node renamed to what it already says is not in its own way.
        human.Rename(coati, "Coati").ShouldNotBeNull();

        context.Nodes.Count().ShouldBe(4);
        context.Nodes.Single(node => node.Id == mistyped.Id).Name.ShouldBe("Techsedd");
    }

    /// <summary>
    /// Every way of pointing at a node, in one test for the reason
    /// <see cref="Every_table_of_the_human_layer_has_a_way_in"/> is one: what is being asserted is
    /// that <em>every</em> pointer counts, and three green cases with a fourth pointer nothing looks
    /// at is the state this replaced.
    /// </summary>
    [Fact]
    public void A_node_something_points_at_is_not_removed_and_the_refusal_says_what()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");
        var ada = human.Add("Ada");

        Should.Throw<ClassificationException>(() => human.Remove(techsed))
            .Message.ShouldContain("1 thing under it");

        human.Link(meeting.Id, coati, MeetingNodeRole.WorkOf);
        Should.Throw<ClassificationException>(() => human.Remove(coati))
            .Message.ShouldContain("1 meeting filed under it");

        human.Join(ada, techsed);
        Should.Throw<ClassificationException>(() => human.Remove(techsed))
            .Message.ShouldContain("1 person at it");

        human.Correct("quati", "Coati", under: coati);
        Should.Throw<ClassificationException>(() => human.Remove(coati))
            .Message.ShouldContain("1 correction scoped to it");

        // And nothing at all was deleted along the way, which is the half a refusal that half
        // happened would pass.
        context.Nodes.Count().ShouldBe(2);
        context.MeetingNodes.Count().ShouldBe(1);
        context.Affiliations.Count().ShouldBe(1);
        context.TerminologyCorrections.Count().ShouldBe(1);
    }

    /// <summary>
    /// A classification put by points at the node it files under, so removing that node is refused
    /// and says so — and the cascade the schema keeps behind the refusal has not been reached.
    /// </summary>
    [Fact]
    public void A_node_a_classification_put_by_files_under_is_not_removed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var techsed = human.Root(NodeKind.Organization, "TechSed");
        human.Keep("soporte", new MeetingFiling(null, [new ChosenPath([techsed.Id])], [], [], []));

        Should.Throw<ClassificationException>(() => human.Remove(techsed))
            .Message.ShouldContain("1 classification put by that files under it");

        context.Nodes.Count().ShouldBe(1);
        context.TemplateNodes.Count().ShouldBe(1);
    }

    /// <summary>The same refusal for somebody a classification put by names.</summary>
    [Fact]
    public void Somebody_a_classification_put_by_names_is_not_removed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var ada = human.Add("Ada");
        human.Keep("con ada", new MeetingFiling(null, [], [], [], [new ChosenPerson(ada.Id, true, false)]));

        Should.Throw<ClassificationException>(() => human.Remove(ada))
            .Message.ShouldContain("1 classification put by that names them");

        context.People.Count().ShouldBe(1);
        context.TemplatePeople.Count().ShouldBe(1);
    }

    /// <summary>The act this method exists for: a name nobody used, taken back off the tree.</summary>
    [Fact]
    public void A_node_nothing_points_at_is_removed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new HumanLayerFixture(context, corpus.Root).HumanLayer;

        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var mistyped = human.Root(NodeKind.Organization, "Techsedd");

        human.Remove(mistyped);

        context.Nodes.Single().Id.ShouldBe(techsed.Id);
    }

    /// <summary>
    /// Every way of naming somebody, and the last two are the point of it: a decision they made and
    /// an action they own point at them exactly as a meeting does, though the schema would only have
    /// set those two to null.
    /// </summary>
    [Fact]
    public void A_person_something_points_at_is_not_removed_and_the_refusal_says_what()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var run = fixture.ExtractionRunId(meeting);
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var ada = human.Add("Ada");

        human.Name(meeting.Id, ada, MeetingPersonRole.Attended);
        Should.Throw<ClassificationException>(() => human.Remove(ada))
            .Message.ShouldContain("1 meeting that names them");

        human.Assign(meeting.Id, "ch1:speaker_0", ada);
        Should.Throw<ClassificationException>(() => human.Remove(ada))
            .Message.ShouldContain("1 voice resolved onto them");

        human.Join(ada, techsed);
        Should.Throw<ClassificationException>(() => human.Remove(ada))
            .Message.ShouldContain("1 organization they are at");

        // The two the schema would have set to null rather than cascaded, and they are refusals all
        // the same: a decision somebody made points at them exactly as a meeting does.
        fixture.Decided(meeting, run, by: ada);
        Should.Throw<ClassificationException>(() => human.Remove(ada))
            .Message.ShouldContain("1 decision they made");

        human.Mark(run, ordinal: 0, ActionItemState.Done, ada);
        Should.Throw<ClassificationException>(() => human.Remove(ada))
            .Message.ShouldContain("1 action they own");

        context.People.Single().Id.ShouldBe(ada.Id);
    }

    /// <summary>Somebody named nowhere, forgotten, and everybody else left where they were.</summary>
    [Fact]
    public void A_person_nobody_points_at_is_removed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var ada = human.Add("Ada");
        var jo = human.Add("Jo");

        human.Name(meeting.Id, ada, MeetingPersonRole.Attended);
        human.Remove(jo);

        context.People.Single().Id.ShouldBe(ada.Id);
    }

    /// <summary>
    /// Where an action stands is written against the extraction and the position inside it, so
    /// marking the same one twice moves it rather than writing a second row.
    /// </summary>
    [Fact]
    public void Marking_an_action_again_moves_it_rather_than_writing_a_second_row()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new HumanLayerFixture(context, corpus.Root);
        var human = fixture.HumanLayer;

        var meeting = fixture.Meeting("una reunion");
        var run = fixture.ExtractionRunId(meeting);
        var ada = human.Add("Ada");

        human.Mark(run, ordinal: 0, ActionItemState.Open, ada);
        human.Mark(run, ordinal: 0, ActionItemState.Done, ada);
        human.Mark(run, ordinal: 1, ActionItemState.Dropped);

        var stored = context.ActionItemProgress.OrderBy(progress => progress.Ordinal).ToArray();
        stored.Length.ShouldBe(2);
        stored[0].State.ShouldBe(ActionItemState.Done);
        stored[0].OwnerPersonId.ShouldBe(ada.Id);
        stored[1].State.ShouldBe(ActionItemState.Dropped);
        stored[1].OwnerPersonId.ShouldBeNull();
    }

    [Fact]
    public void Putting_back_a_summary_the_meeting_was_never_given_is_refused_and_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var recorded = HumanLayerFixture.Interviewed;
        var meeting = MeetingRows.Recorded(context, recorded, ["turn 0"], root: corpus.Root);
        var elsewhere = MeetingRows.Recorded(context, recorded, ["turn 0"], root: corpus.Root);

        var neverAccepted = MeetingRows.Extracted(context, meeting, recorded, accepted: null, "never accepted");
        var ofAnother = MeetingRows.Extracted(context, elsewhere, recorded, accepted: recorded, "another meeting's");
        var human = new HumanLayer(context, HumanLayerFixture.Now);

        foreach (var run in new[] { neverAccepted, ofAnother, Guid.NewGuid() })
        {
            Should.Throw<MeetingStageException>(() => human.ShowSummary(meeting, run));
        }

        context.ExtractionRuns.AsNoTracking().Select(run => run.ChosenAt).ShouldAllBe(chosen => chosen == null);
    }
}

/// <summary>
/// The rows a human layer hangs off — a meeting, and the extraction run an action's state is keyed
/// on. Neither is the human layer's to create, so neither goes through the service.
/// </summary>
internal sealed class HumanLayerFixture
{
    public static readonly UtcTimestamp Interviewed = On(2025, 3, 4);

    public static readonly UtcTimestamp Hired = On(2025, 4, 1);

    public static readonly UtcTimestamp Now = On(2026, 8, 7);

    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly CorpusDbContext _context;

    public HumanLayerFixture(CorpusDbContext context, DirectoryInfo root)
    {
        _context = context;
        Clock = new SteppedClock(Now.Value);
        HumanLayer = new HumanLayer(context, Clock);
    }

    public SteppedClock Clock { get; }

    public HumanLayer HumanLayer { get; }

    public Meeting Meeting(string title)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            Title = title,
            StartedAt = Now,
            SourceProfile = SourceProfile.Multichannel,
            Language = "es",
            CreatedAt = Now,
            UpdatedAt = Now,
        };

        _context.Meetings.Add(meeting);
        _context.SaveChanges();
        return meeting;
    }

    /// <summary>
    /// The label the corpus would store for the first voice a provider numbered on that channel.
    /// </summary>
    /// <remarks>
    /// Built by <see cref="SpeakerLabels.For"/> and never spelled out, which is the criterion
    /// <c>ISA.md</c> records against the importer: a writer or a deleter of
    /// <c>speaker_assignments</c> is right only if both sides of the comparison come from the same
    /// function. A literal here would stay green through a change to that function while every
    /// assignment of every meeting was deleted on every render.
    /// </remarks>
    public string LabelOf(AudioChannel channel) => SpeakerLabels.For(channel, speaker: 0);

    /// <summary>A turn of that meeting on that channel, as a render would have written it.</summary>
    public Utterance Spoke(Meeting meeting, int ordinal, AudioChannel channel)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        var turn = new Utterance
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting.Id,
            Ordinal = ordinal,
            Start = Duration.FromMilliseconds(ordinal * 1_000),
            End = Duration.FromMilliseconds((ordinal * 1_000) + 500),
            Channel = channel,
            SpeakerLabel = LabelOf(channel),
            Text = "algo dicho",
        };

        _context.Utterances.Add(turn);
        _context.SaveChanges();
        return turn;
    }

    /// <summary>
    /// An accepted extraction of that meeting, and the job that ran it. Written as SQL because
    /// neither is what is under test and both carry required columns of their own.
    /// </summary>
    public Guid ExtractionRunId(Meeting meeting)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        var job = Text(Guid.NewGuid());
        var run = Guid.NewGuid();
        var owner = Text(meeting.Id);

        Sql.Execute(_context, $"""
            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{job}', '{owner}', 'extract', 'succeeded', 'extract/{owner}', '{Now}', 1);
            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{Text(run)}', '{owner}', '{job}', 'claude_code', '1', '1', '{Sha256}', '{Now}', '{Now}');
            """);

        return run;
    }

    /// <summary>
    /// A decision of that meeting, made by that person, with the turn its citation anchors on. The
    /// turn is not optional: the corpus refuses a claim whose citation lands nowhere.
    /// </summary>
    public Decision Decided(Meeting meeting, Guid runId, Person by)
    {
        ArgumentNullException.ThrowIfNull(meeting);
        ArgumentNullException.ThrowIfNull(by);

        _context.Utterances.Add(new Utterance
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting.Id,
            Ordinal = 0,
            Start = Duration.FromMilliseconds(1_000),
            End = Duration.FromMilliseconds(1_500),
            Channel = AudioChannel.Microphone,
            SpeakerLabel = "ch1:speaker_0",
            Text = "lo hacemos asi",
        });

        var decision = new Decision
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting.Id,
            ExtractionRunId = runId,
            Ordinal = 0,
            Statement = "se hace asi",
            DecidedByPersonId = by.Id,
            Evidence = new Citation
            {
                MeetingId = meeting.Id,
                UtteranceOrdinal = 0,
                Start = Duration.FromMilliseconds(1_000),
                End = Duration.FromMilliseconds(1_500),
                SpeakerLabel = "ch1:speaker_0",
                QuotedText = "lo hacemos asi",
                SourceArtifactSha256 = Sha256,
            },
            CreatedAt = Now,
        };

        _context.Decisions.Add(decision);
        _context.SaveChanges();
        return decision;
    }

    /// <summary>
    /// A GUID as the corpus holds it. EF writes them upper case, so a SQL literal spelled the way
    /// <see cref="Guid.ToString()"/> spells it points at nothing — and a foreign key onto a row EF
    /// wrote fails for a reason that looks nothing like a case difference.
    /// </summary>
    private static string Text(Guid id) => id.ToString().ToUpperInvariant();

    private static UtcTimestamp On(int year, int month, int day) =>
        UtcTimestamp.From(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero));
}

/// <summary>
/// A clock that only moves when a test moves it. The real one would make two edits in the same
/// millisecond indistinguishable, which is exactly what an assertion about a timestamp being newer
/// needs to tell apart.
/// </summary>
internal sealed class SteppedClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);
}
