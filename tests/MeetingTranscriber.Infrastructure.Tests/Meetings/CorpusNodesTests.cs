using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public class CorpusNodesTests
{
    private static readonly UtcTimestamp August =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void The_whole_tree_comes_back_root_first()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);

        var second = human.Root(NodeKind.Organization, "zeta");
        var first = human.Root(NodeKind.Organization, "acme");

        var child = human.Under(second, NodeKind.Initiative, "aaa");

        CorpusNodes.All(context)
            .Select(node => node.Name)
            .ShouldBe(["acme", "zeta", "aaa"]);

        CorpusNodes.All(context).Select(node => node.Id).ShouldBe([first.Id, second.Id, child.Id]);
    }
}
