using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

// The type writes that can lose what the owner filed: merging two types into one.
public class MeetingTypeRepositoryTests
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-03-04T14:00:00.000Z");

    [Fact]
    public void Renaming_a_type_to_the_name_of_another_merges_them_and_loses_no_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var types = new MeetingTypeRepository(context, TimeProvider.System);

        var demo = types.Create("Demo").Id;
        var demos = types.Create("Demos").Id;
        var onDemo = Meeting(context);
        var onDemos = Meeting(context);
        var onBoth = Meeting(context);
        types.TypeMeeting(onDemo, [demo]);
        types.TypeMeeting(onDemos, [demos]);
        types.TypeMeeting(onBoth, [demo, demos]);

        types.Rename(demos, "demo");

        context.ChangeTracker.Clear();
        context.MeetingTypes.Select(type => type.Name).ShouldBe(["Demo"]);
        TypesOf(context, onDemo).ShouldBe([demo]);
        TypesOf(context, onDemos).ShouldBe([demo]);
        TypesOf(context, onBoth).ShouldBe([demo]);
    }

    [Fact]
    public void A_type_is_not_made_twice_whatever_the_case()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var types = new MeetingTypeRepository(context, TimeProvider.System);
        types.Create("Organización");

        Should.Throw<LabelException>(() => types.Create(" ORGANIZACIÓN ")).Refusal.ShouldBe(LabelRefusal.NameTaken);
    }

    private static Guid Meeting(CorpusDbContext context) =>
        MeetingRows.Recorded(context, When, ["hola"]);

    private static Guid[] TypesOf(CorpusDbContext context, Guid meeting) =>
        [.. context.MeetingTypeLinks.Where(link => link.MeetingId == meeting).Select(link => link.MeetingTypeId)];
}
