using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Mcp;

using ModelContextProtocol.Server;

// An MCP server over stdio for this user's corpus, or the one --corpus names; --record says where
// requests are logged. Nothing opens the corpus at start-up: clients start this in every session,
// and most never call a tool.
string? corpus = null;
string? log = null;

for (var at = 0; at < args.Length; at += 2)
{
    var hasValue = at + 1 < args.Length && !string.IsNullOrWhiteSpace(args[at + 1]);

    if (hasValue && corpus is null && args[at] == "--corpus")
    {
        corpus = args[at + 1];
    }
    else if (hasValue && log is null && args[at] == "--record")
    {
        log = args[at + 1];
    }
    else
    {
        Console.Error.WriteLine("Usage: meeting-transcriber-mcp [--corpus <folder>] [--record <file>]");
        return 2;
    }
}

var where = corpus is null ? CorpusLocation.OfThisUser() : CorpusLocation.At(new DirectoryInfo(corpus));

// Stdout is the protocol: anything else printed to it breaks the client's parse.
Console.SetOut(Console.Error);

var options = new CorpusServer(where, log is null ? RequestLog.DefaultFile() : new FileInfo(log)).Options();

await using var server = McpServer.Create(new StdioServerTransport(options), options);
await server.RunAsync();

return 0;
