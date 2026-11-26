using System.Text.Encodings.Web;
using System.Text.Json;

using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Mcp;

internal sealed record RecordedRequest(
    UtcTimestamp At,
    string? Corpus,
    string Tool,
    IReadOnlyDictionary<string, object?> Asked,
    bool Answered,
    int Rows,
    int Bytes,
    bool More,
    string? Refusal);

internal static class RequestRecord
{
    internal const string FileName = "agent-requests.jsonl";

    private static readonly TimeSpan LongestToWaitForTheFile = TimeSpan.FromSeconds(1);

    private static readonly JsonSerializerOptions Line = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    internal static FileInfo OfThisUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        CorpusLocation.ApplicationFolderName,
        FileName));

    internal static void Append(FileInfo record, RecordedRequest request)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(request);

        record.Directory?.Create();

        var bytes = new System.Text.UTF8Encoding(false).GetBytes(
            JsonSerializer.Serialize(
                new
                {
                    at = request.At.ToString(),
                    corpus = request.Corpus,
                    tool = request.Tool,
                    asked = request.Asked,
                    answered = request.Answered,
                    rows = request.Rows,
                    bytes = request.Bytes,
                    more = request.More,
                    refusal = request.Refusal,
                },
                Line) + "\n");

        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var stream = new FileStream(
                    record.FullName, FileMode.Append, FileAccess.Write, FileShare.Read);

                stream.Write(bytes);
                return;
            }
            catch (IOException) when (
                waited.Elapsed < LongestToWaitForTheFile && !Directory.Exists(record.FullName))
            {
                Thread.Sleep(20);
            }
        }
    }
}
