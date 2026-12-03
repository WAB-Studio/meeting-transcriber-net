using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

// The label writes that can lose what the owner filed: merging, moving and deleting.
public class LabelRepositoryTests
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-03-04T14:00:00.000Z");

    [Fact]
    public void Moving_a_label_beside_one_of_the_same_name_merges_them_and_loses_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, When);

        var techSed = human.Label("TechSed");
        var kept = human.Label("Corresur", techSed);
        var keptBilling = human.Label("Facturación", kept);
        var loose = human.Label("corresur");
        var looseBilling = human.Label("Facturación", loose);
        var looseOnly = human.Label("Soporte", loose);

        var onKept = Meeting(context);
        var onLoose = Meeting(context);
        var onBoth = Meeting(context);
        var onLooseBilling = Meeting(context);
        var onTechSedAndLoose = Meeting(context);
        human.LabelMeeting(onKept, kept);
        human.LabelMeeting(onLoose, loose);
        human.LabelMeeting(onBoth, kept);
        human.LabelMeeting(onBoth, loose);
        human.LabelMeeting(onLooseBilling, looseBilling);
        human.LabelMeeting(onTechSedAndLoose, techSed);
        human.LabelMeeting(onTechSedAndLoose, loose);

        var renata = human.Add("Renata");
        human.LabelPerson(renata, loose);
        var correction = human.Correct("corezur", "Corresur", under: loose);
        var billingCorrection = human.Correct("factura", "Facturación", under: looseBilling);

        var moved = new LabelRepository(context, TimeProvider.System).Move(loose.Id, techSed.Id);

        // onKept is rendered again too: the correction kept to loose now reaches it.
        moved.ShouldBe([onKept, onLoose, onBoth, onLooseBilling, onTechSedAndLoose], ignoreOrder: true);
        context.ChangeTracker.Clear();
        context.Labels.Select(label => label.Id).ShouldBe([techSed.Id, kept.Id, keptBilling.Id, looseOnly.Id], ignoreOrder: true);
        context.Labels.Single(label => label.Id == looseOnly.Id).ParentId.ShouldBe(kept.Id);
        LabelsOf(context, onKept).ShouldBe([kept.Id]);
        LabelsOf(context, onLoose).ShouldBe([kept.Id]);
        LabelsOf(context, onBoth).ShouldBe([kept.Id]);
        LabelsOf(context, onLooseBilling).ShouldBe([keptBilling.Id]);
        LabelsOf(context, onTechSedAndLoose).ShouldBe([kept.Id]);
        context.PersonLabels.Single().LabelId.ShouldBe(kept.Id);
        context.TerminologyCorrections.Single(row => row.Id == correction.Id).LabelId.ShouldBe(kept.Id);
        context.TerminologyCorrections.Single(row => row.Id == billingCorrection.Id).LabelId.ShouldBe(keptBilling.Id);
    }

    [Fact]
    public void A_move_that_would_go_past_three_levels_or_inside_itself_changes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, When);

        var unal = human.Label("UNAL");
        var sistemas = human.Label("Sistemas", unal);
        var techSed = human.Label("TechSed");
        var corresur = human.Label("Corresur", techSed);
        human.Label("Facturación", corresur);

        var labels = new LabelRepository(context, TimeProvider.System);

        Should.Throw<LabelException>(() => labels.Move(corresur.Id, sistemas.Id)).Refusal.ShouldBe(LabelRefusal.TooDeep);
        Should.Throw<ArgumentException>(() => labels.Move(techSed.Id, corresur.Id));
        Should.Throw<LabelException>(() => labels.Create(context.Labels.Single(label => label.Name == "Facturación").Id, "Lotes"))
            .Refusal.ShouldBe(LabelRefusal.TooDeep);

        context.ChangeTracker.Clear();
        context.Labels.Single(label => label.Id == corresur.Id).ParentId.ShouldBe(techSed.Id);
        context.Labels.Single(label => label.Id == techSed.Id).ParentId.ShouldBeNull();

        labels.Move(corresur.Id, unal.Id);
        context.ChangeTracker.Clear();
        context.Labels.Single(label => label.Id == corresur.Id).ParentId.ShouldBe(unal.Id);
    }

    [Fact]
    public void Deleting_a_label_says_first_what_it_takes_and_takes_only_that()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, When);

        var techSed = human.Label("TechSed");
        var corresur = human.Label("Corresur", techSed);
        var billing = human.Label("Facturación", corresur);
        var unal = human.Label("UNAL");
        var onCorresur = Meeting(context);
        var onBilling = Meeting(context);
        var onUnal = Meeting(context);
        human.LabelMeeting(onCorresur, corresur);
        human.LabelMeeting(onBilling, billing);
        human.LabelMeeting(onBilling, unal);
        human.LabelMeeting(onUnal, unal);
        human.Correct("factura", "Facturación", under: billing);
        var elsewhere = human.Correct("unal", "UNAL", under: unal);

        var labels = new LabelRepository(context, TimeProvider.System);
        labels.Reach(corresur.Id).ShouldBe(new LabelReach(Meetings: 2, Corrections: 1, Inside: 1));

        labels.Delete(corresur.Id).ShouldBe([onCorresur, onBilling], ignoreOrder: true);

        context.ChangeTracker.Clear();
        context.Labels.Select(label => label.Id).ShouldBe([techSed.Id, unal.Id], ignoreOrder: true);
        context.Meetings.Count().ShouldBe(3);
        LabelsOf(context, onCorresur).ShouldBeEmpty();
        LabelsOf(context, onBilling).ShouldBe([unal.Id]);
        LabelsOf(context, onUnal).ShouldBe([unal.Id]);
        context.TerminologyCorrections.Single().Id.ShouldBe(elsewhere.Id);
    }

    private static Guid Meeting(CorpusDbContext context) =>
        MeetingRows.Recorded(context, When, ["hola"]);

    private static Guid[] LabelsOf(CorpusDbContext context, Guid meeting) =>
        [.. context.MeetingLabels.Where(link => link.MeetingId == meeting).Select(link => link.LabelId)];
}
