using MeetingTranscriber.Processing.Summaries;

namespace MeetingTranscriber.Processing.Tests.Summaries;

public sealed class FakeSummaries : ISummaryProvider
{
    private readonly Queue<SummaryProviderAnswer> _answers = new();
    private readonly List<ExtractionRequest> _requests = [];
    private bool _neverAnswers;

    public string Name => "fake";

    public IReadOnlyList<ExtractionRequest> Requests => _requests;

    public FakeSummaries Answering(params SummaryProviderAnswer[] answers)
    {
        ArgumentNullException.ThrowIfNull(answers);

        foreach (var answer in answers)
        {
            _answers.Enqueue(answer);
        }

        return this;
    }

    public FakeSummaries ThatNeverAnswers()
    {
        _neverAnswers = true;
        return this;
    }

    public Task<SummaryAvailability> IsAvailableAsync(CancellationToken stopping) =>
        Task.FromResult(new SummaryAvailability(Availability.Answers, "fake 1", null));

    public async Task<SummaryProviderAnswer> ExtractAsync(ExtractionRequest request, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(request);
        _requests.Add(request);

        if (_neverAnswers)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stopping).ConfigureAwait(false);
        }

        if (_answers.Count == 0)
        {
            throw new InvalidOperationException(
                "FakeSummaries was asked for one more answer than it was given. Queue one more "
                + "with Answering(...) before the call that needs it.");
        }

        return _answers.Dequeue();
    }
}
