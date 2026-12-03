using MeetingTranscriber.Processing.Summaries;

namespace MeetingTranscriber.Processing.Tests.Summaries;

public sealed class FakeSummaries : ISummaryProvider
{
    private readonly Queue<SummaryProviderAnswer> _answers = new();
    private readonly List<ExtractionRequest> _requests = [];
    private readonly Queue<SummaryProviderAnswer> _suggestions = new();
    private readonly List<Question> _questions = [];
    private bool _neverAnswers;

    public string Name => "fake";

    public IReadOnlyList<ExtractionRequest> Requests => _requests;

    public IReadOnlyList<Question> Questions => _questions;

    public FakeSummaries Answering(params SummaryProviderAnswer[] answers)
    {
        ArgumentNullException.ThrowIfNull(answers);

        foreach (var answer in answers)
        {
            _answers.Enqueue(answer);
        }

        return this;
    }

    public FakeSummaries Suggesting(string output)
    {
        _suggestions.Enqueue(new SummaryProviderAnswer.Extracted(System.Text.Encoding.UTF8.GetBytes(output), "fake 1", "haiku", null));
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

    public Task<SummaryProviderAnswer> AskAsync(Question question, CancellationToken stopping)
    {
        _questions.Add(question);
        return Task.FromResult(_suggestions.Count == 0
            ? throw new InvalidOperationException("FakeSummaries was asked a question it was given no answer for.")
            : _suggestions.Dequeue());
    }
}
