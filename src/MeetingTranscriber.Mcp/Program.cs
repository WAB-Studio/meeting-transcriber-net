using System.CommandLine;

using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Mcp;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// An MCP server over stdio for this user's corpus, or the one --corpus names; --record says where
// requests are logged. Nothing opens the corpus at start-up: clients start this in every session,
// and most never call a tool.
#if DEBUG
const string home = CorpusLocation.DevelopmentFolderName;
#else
const string home = CorpusLocation.ApplicationFolderName;
#endif

var corpus = new Option<string?>("--corpus") { Description = "the folder the corpus is in, if not this user's own" };
var record = new Option<string?>("--record") { Description = "the file every request is logged to" };
foreach (var option in new[] { corpus, record })
{
    option.Validators.Add(given =>
    {
        if (string.IsNullOrWhiteSpace(given.GetValueOrDefault<string?>()))
        {
            given.AddError($"{option.Name} takes a value.");
        }
    });
}

var root = new RootCommand("A read-only MCP server over stdio for this user's meetings.") { corpus, record };
root.SetAction(async (parsed, stopping) =>
{
    var where = parsed.GetValue(corpus) is { } folder ? CorpusLocation.At(new DirectoryInfo(folder)) : ApplicationHome.OfThisUser(home).Corpus;
    var log = parsed.GetValue(record) is { } file ? new FileInfo(file) : RequestLog.DefaultFile(home);

    // Stdout is the protocol: anything else printed to it breaks the client's parse.
    Console.SetOut(Console.Error);

    var builder = Host.CreateApplicationBuilder();
    builder.Logging.ClearProviders();
    CorpusServer.Serve(builder.Services, where, log).WithStdioServerTransport();

    await builder.Build().RunAsync(stopping);
    return 0;
});

// A path that begins with @ is a path, not a response file.
var parsed = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
if (parsed.Errors.Count == 0)
{
    return await parsed.InvokeAsync();
}

foreach (var wrong in parsed.Errors)
{
    Console.Error.WriteLine(wrong.Message);
}

root.Parse(["--help"]).Invoke(new InvocationConfiguration { Output = Console.Error });
return 2;
