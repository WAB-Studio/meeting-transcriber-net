using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Mcp;

internal sealed record LoggedRequest(
    UtcTimestamp At,
    string? Corpus,
    string Tool,
    IReadOnlyDictionary<string, object?> Asked,
    bool Answered,
    int Rows,
    int Bytes,
    bool More,
    string? Refusal);

// One JSON line per tool call, kept under local app data and never inside the corpus: it is the
// only file this server writes.
internal static class RequestLog
{
    internal const string FileName = "agent-requests.jsonl";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    internal static FileInfo DefaultFile() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        CorpusLocation.ApplicationFolderName,
        FileName));

    internal static void Append(FileInfo log, LoggedRequest request)
    {
        log.Directory?.Create();

        var bytes = new UTF8Encoding(false).GetBytes(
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
                Json) + "\n");

        // Another server appending at the same moment holds the file briefly.
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var stream = new FileStream(log.FullName, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(bytes);
                return;
            }
            catch (IOException) when (waited.Elapsed < Patience && !Directory.Exists(log.FullName))
            {
                Thread.Sleep(20);
            }
        }
    }
}
