using System.Text;
using System.Text.Json;

using MeetingTranscriber.Infrastructure.Storage;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MeetingTranscriber.Processing.Nodex;

// Nodex through its MCP server: a connection per call, the key as a bearer token, never written anywhere
// else. Answers are read loosely, by field name and by the reason Nodex gives, since all that is known of
// them is its owner's description.
public sealed class NodexMcpNotes(NodexAccount account, HttpClient http) : INodexNotes
{
    // Past this Nodex pages a note's body.
    private const int FirstPage = 20_000;

    private const int MostPages = 50;

    private static readonly string[] MoreToCome = ["truncated", "hasMore", "has_more", "nextOffset", "next_offset", "nextCursor", "next_cursor"];

    private sealed record Answer(JsonElement? Payload, string Text, bool IsError);

    public async Task<NoteWritten> WriteAsync(string title, string body, string? folder, JsonElement? baseVersion, CancellationToken stopping)
    {
        var arguments = new Dictionary<string, object?> { ["title"] = title, ["body"] = body };
        if (folder is not null)
        {
            arguments["folder"] = folder;
        }

        if (baseVersion is { } version)
        {
            arguments["baseVersion"] = version;
        }

        await using var client = await ConnectAsync(stopping).ConfigureAwait(false);
        var answer = Read(await client.CallToolAsync("write_note", arguments, cancellationToken: stopping).ConfigureAwait(false));

        if (!answer.IsError)
        {
            return new NoteWritten.Saved(Text(answer.Payload, "id") ?? throw Unread(answer), Field(answer.Payload, "version") ?? throw Unread(answer));
        }

        var reason = Text(answer.Payload, "reason") ?? Text(answer.Payload, "error") ?? answer.Text;
        var said = reason.ToLowerInvariant();

        if (said.Contains("conflict", StringComparison.Ordinal))
        {
            var current = Object(answer.Payload, "current") ?? Object(answer.Payload, "note") ?? answer.Payload;
            var currentBody = Text(current, "body");
            var whole = currentBody is { Length: < FirstPage } && !MoreComes(current) && !MoreComes(answer.Payload);
            return new NoteWritten.Conflict(
                Text(current, "id") ?? throw Unread(answer),
                Field(current, "version") ?? throw Unread(answer),
                whole ? currentBody : null);
        }

        if (new[] { "not_found", "not found", "does not exist", "no existe" }.Any(said.Contains))
        {
            return new NoteWritten.NotFound();
        }

        return new[] { "exist", "taken", "duplicate" }.Any(said.Contains)
            ? new NoteWritten.TitleTaken()
            : new NoteWritten.Refused(reason);
    }

    // Read page by page when Nodex pages it; a body that cannot be read whole throws, so nothing is written over it.
    public async Task<string> ReadBodyAsync(string noteId, CancellationToken stopping)
    {
        await using var client = await ConnectAsync(stopping).ConfigureAwait(false);
        var schema = (await client.ListToolsAsync(cancellationToken: stopping).ConfigureAwait(false))
            .First(tool => tool.Name == "read_note").ProtocolTool.InputSchema;
        var takes = Object(schema, "properties") is { } properties ? properties.EnumerateObject().Select(property => property.Name).ToHashSet() : [];

        var body = new StringBuilder();
        object? next = null;

        for (var page = 0; page < MostPages; page++)
        {
            var arguments = new Dictionary<string, object?> { [takes.Contains("noteId") ? "noteId" : "id"] = noteId };
            if (next is not null)
            {
                arguments[takes.Contains("cursor") ? "cursor" : "offset"] = next;
            }

            var answer = Read(await client.CallToolAsync("read_note", arguments, cancellationToken: stopping).ConfigureAwait(false));
            if (answer.IsError)
            {
                throw new InvalidOperationException($"Nodex would not read the note: {answer.Text}");
            }

            var note = Object(answer.Payload, "note") ?? answer.Payload;
            body.Append(Text(note, "body") ?? throw Unread(answer));

            if (!MoreComes(note) && !MoreComes(answer.Payload))
            {
                return body.ToString();
            }

            if (!takes.Contains("offset") && !takes.Contains("cursor"))
            {
                throw new InvalidOperationException("Nodex sent the note in pages and read_note takes no offset, so it could not be read whole.");
            }

            // The next page starts where Nodex says, or where this one ended.
            next = Text(note, "nextCursor") ?? Text(note, "next_cursor")
                ?? (Field(note, "nextOffset") ?? Field(note, "next_offset"))?.GetInt32() as object
                ?? body.Length;
        }

        throw new InvalidOperationException($"The note ran past {MostPages} pages, so it could not be read whole.");
    }

    private async Task<McpClient> ConnectAsync(CancellationToken stopping) => await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = account.Url,
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {account.Key}" },
                },
                http),
            cancellationToken: stopping)
        .ConfigureAwait(false);

    private static Answer Read(CallToolResult result)
    {
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        JsonElement? payload = result.StructuredContent is { ValueKind: JsonValueKind.Object } structured ? structured : Parsed(text);
        return new Answer(payload, text, result.IsError == true);
    }

    private static JsonElement? Parsed(string text)
    {
        try
        {
            return JsonDocument.Parse(text).RootElement.Clone() is { ValueKind: JsonValueKind.Object } parsed ? parsed : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Field(JsonElement? owner, string name) =>
        owner is { ValueKind: JsonValueKind.Object } found && found.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null
            ? value
            : null;

    private static string? Text(JsonElement? owner, string name) =>
        Field(owner, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static JsonElement? Object(JsonElement? owner, string name) =>
        Field(owner, name) is { ValueKind: JsonValueKind.Object } value ? value : null;

    private static bool MoreComes(JsonElement? owner) =>
        MoreToCome.Any(name => Field(owner, name) is { } value && value.ValueKind != JsonValueKind.False);

    private static InvalidOperationException Unread(Answer answer) =>
        new($"Nodex answered in a shape this app does not read: {(answer.Text.Length > 300 ? answer.Text[..300] : answer.Text)}");
}
