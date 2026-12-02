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

        return await CallAsync("write_note", arguments, stopping).ConfigureAwait(false);
    }

    public Task<NoteWritten> RenameAsync(string noteId, string title, JsonElement baseVersion, CancellationToken stopping) =>
        CallAsync("rename_note", new Dictionary<string, object?> { ["note"] = noteId, ["title"] = title, ["baseVersion"] = baseVersion }, stopping);

    private async Task<NoteWritten> CallAsync(string tool, Dictionary<string, object?> arguments, CancellationToken stopping)
    {
        await using var client = await ConnectAsync(stopping).ConfigureAwait(false);
        var answer = Read(await client.CallToolAsync(tool, arguments, cancellationToken: stopping).ConfigureAwait(false));

        if (!answer.IsError)
        {
            return new NoteWritten.Saved(Text(answer.Payload, "id") ?? throw Unread(answer), Field(answer.Payload, "version") ?? throw Unread(answer));
        }

        var reason = Text(answer.Payload, "reason") ?? Text(answer.Payload, "error") ?? answer.Text;
        var said = reason.ToLowerInvariant();

        if (said.Contains("conflict", StringComparison.Ordinal))
        {
            var current = Object(answer.Payload, "current") ?? Object(answer.Payload, "note") ?? answer.Payload;
            return new NoteWritten.Conflict(Field(current, "version") ?? throw Unread(answer));
        }

        if (new[] { "not_found", "not found", "does not exist", "no existe" }.Any(said.Contains))
        {
            return new NoteWritten.NotFound();
        }

        return new[] { "exist", "taken", "duplicate" }.Any(said.Contains)
            ? new NoteWritten.TitleTaken()
            : new NoteWritten.Refused(reason);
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

    private static InvalidOperationException Unread(Answer answer) =>
        new($"Nodex answered in a shape this app does not read: {(answer.Text.Length > 300 ? answer.Text[..300] : answer.Text)}");
}
