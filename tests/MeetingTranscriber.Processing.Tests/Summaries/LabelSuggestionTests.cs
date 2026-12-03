using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Processing.Summaries.ClaudeCode;

namespace MeetingTranscriber.Processing.Tests.Summaries;

public sealed class LabelSuggestionTests : IDisposable
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-09-25T09:00:00.000Z");

    private readonly TemporaryCorpus _corpus = new();
    private readonly Guid _meeting;
    private readonly Guid _corresur;
    private readonly Guid _sistemas;

    public LabelSuggestionTests()
    {
        using var context = _corpus.OpenMigrated();
        _meeting = MeetingRows.Recorded(context, When, ["Hablamos de Corresur."]);

        var labels = new LabelRepository(context, TimeProvider.System);
        _corresur = labels.Create(labels.Create(null, "TechSed").Id, "Corresur").Id;
        _sistemas = labels.Create(labels.Create(null, "UNAL").Id, "Sistemas").Id;
    }

    public void Dispose() => _corpus.Dispose();

    [Fact]
    public async Task Nothing_is_asked_when_the_owner_turned_suggestions_off()
    {
        using (var context = _corpus.Open())
        {
            new CorpusSettings(context).SuggestsLabels(false, When);
        }

        var provider = new FakeSummaries();

        await SuggestAsync(provider);

        provider.Questions.ShouldBeEmpty();
        LabelsOfTheMeeting().ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_Claude_Code_nothing_is_suggested_and_nothing_fails()
    {
        using var workspaces = new TemporaryFolder();
        var absent = ClaudeCodeSummaryProvider.OnThisMachine(() => null, workspaces.Folder);

        await SuggestAsync(absent);

        LabelsOfTheMeeting().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_meeting_the_owner_labelled_is_not_asked_about_and_keeps_its_labels()
    {
        using (var context = _corpus.Open())
        {
            new LabelRepository(context, TimeProvider.System).LabelMeeting(_meeting, [_sistemas]);
        }

        var provider = new FakeSummaries();

        await SuggestAsync(provider);

        provider.Questions.ShouldBeEmpty();
        LabelsOfTheMeeting().ShouldBe([_sistemas]);
    }

    [Fact]
    public async Task Labels_the_owner_chose_while_Claude_Code_answered_are_kept()
    {
        var provider = new LabellingWhileAsked(_corpus, _meeting, _sistemas, $$"""{"labels": ["{{_corresur}}"]}""");

        await SuggestAsync(provider);

        LabelsOfTheMeeting().ShouldBe([_sistemas]);
    }

    [Fact]
    public async Task Only_labels_already_in_the_tree_are_applied()
    {
        var provider = new FakeSummaries().Suggesting(
            $$"""{"labels": ["{{_corresur}}", "{{Guid.NewGuid()}}", "UNAL › Sistemas", "UNAL › Exámenes", "Acme"]}""");

        await SuggestAsync(provider);

        LabelsOfTheMeeting().ShouldBe([_corresur, _sistemas], ignoreOrder: true);

        using var context = _corpus.Open();
        context.Labels.Count().ShouldBe(4);
    }

    private Task SuggestAsync(ISummaryProvider provider) => LabelSuggestion.SuggestAsync(
        _corpus.Root,
        _meeting,
        new ExtractionDocument("1", _meeting, "Se habló de Corresur.", string.Empty, [], [], [], [], "Corresur"),
        provider,
        TimeProvider.System,
        TestContext.Current.CancellationToken);

    private Guid[] LabelsOfTheMeeting()
    {
        using var context = _corpus.Open();
        return [.. context.MeetingLabels.Where(link => link.MeetingId == _meeting).Select(link => link.LabelId)];
    }

    // The owner labels the meeting by hand in the moment Claude Code is still answering.
    private sealed class LabellingWhileAsked(TemporaryCorpus corpus, Guid meeting, Guid label, string answer) : ISummaryProvider
    {
        public string Name => "fake";

        public Task<SummaryAvailability> IsAvailableAsync(CancellationToken stopping) =>
            Task.FromResult(new SummaryAvailability(Availability.Answers, "fake 1", null));

        public Task<SummaryProviderAnswer> ExtractAsync(ExtractionRequest request, CancellationToken stopping) =>
            throw new InvalidOperationException("Only a label suggestion is expected here.");

        public Task<SummaryProviderAnswer> AskAsync(Question question, CancellationToken stopping)
        {
            using (var context = corpus.Open())
            {
                new LabelRepository(context, TimeProvider.System).LabelMeeting(meeting, [label]);
            }

            return Task.FromResult<SummaryProviderAnswer>(
                new SummaryProviderAnswer.Extracted(System.Text.Encoding.UTF8.GetBytes(answer), "fake 1", "haiku", null));
        }
    }
}
