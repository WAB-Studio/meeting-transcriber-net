using System.Text;
using System.Text.Json;

namespace MeetingTranscriber.Processing.Summaries.ClaudeCode;

public static class ClaudeCodeEnvelope
{
    private static readonly UTF8Encoding NoBom = new(false);

    public static SummaryProviderAnswer Read(
        byte[] standardOutput, string providerVersion, string? modelAsked = null)
    {
        ArgumentNullException.ThrowIfNull(standardOutput);
        ArgumentNullException.ThrowIfNull(providerVersion);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(standardOutput);
        }
        catch (JsonException)
        {
            return DidNotAnswer(null, "did not print one JSON object");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return DidNotAnswer(null, "did not print one JSON object");
            }

            if (!IsString(root, "type", "result"))
            {
                return DidNotAnswer(root, "\"type\" was not \"result\"");
            }

            if (!IsString(root, "subtype", "success"))
            {
                return DidNotAnswer(root, "\"subtype\" was not \"success\"");
            }

            if (!root.TryGetProperty("is_error", out var isError) || isError.ValueKind != JsonValueKind.False)
            {
                return DidNotAnswer(root, "\"is_error\" was not false");
            }

            if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.String)
            {
                return DidNotAnswer(root, "carried no \"result\" string");
            }

            var output = Unwrap(result.GetString() ?? string.Empty);
            var sessionId = root.TryGetProperty("session_id", out var session)
                && session.ValueKind == JsonValueKind.String
                ? session.GetString()
                : null;

            return new SummaryProviderAnswer.Extracted(
                NoBom.GetBytes(output), providerVersion, ChooseModel(root, modelAsked ?? ClaudeCodeSummaryProvider.Model), sessionId);
        }
    }

    private static string Unwrap(string result)
    {
        var trimmed = result.Trim();
        var lines = trimmed.Split('\n');
        if (lines.Length >= 2 && IsFenceLine(lines[0]) && IsFenceLine(lines[^1]))
        {
            return string.Join('\n', lines[1..^1]).Trim();
        }

        return trimmed;
    }

    private static bool IsFenceLine(string line) => line.Trim().StartsWith("```", StringComparison.Ordinal);

    private static string ChooseModel(JsonElement root, string asked)
    {
        if (!root.TryGetProperty("modelUsage", out var modelUsage) || modelUsage.ValueKind != JsonValueKind.Object)
        {
            return asked;
        }

        string? matching = null;
        string? mostTokens = null;
        var highestOutputTokens = -1L;

        foreach (var entry in modelUsage.EnumerateObject())
        {
            if (matching is null
                && entry.Name.Contains(asked, StringComparison.OrdinalIgnoreCase))
            {
                matching = entry.Name;
            }

            var tokens = entry.Value.ValueKind == JsonValueKind.Object
                && entry.Value.TryGetProperty("outputTokens", out var outputTokens)
                && outputTokens.ValueKind == JsonValueKind.Number
                && outputTokens.TryGetInt64(out var parsed)
                    ? parsed
                    : 0L;

            if (tokens > highestOutputTokens)
            {
                highestOutputTokens = tokens;
                mostTokens = entry.Name;
            }
        }

        return matching ?? mostTokens ?? asked;
    }

    private static bool IsString(JsonElement owner, string key, string expected) =>
        owner.TryGetProperty(key, out var value)
        && value.ValueKind == JsonValueKind.String
        && value.GetString() == expected;

    private static SummaryProviderAnswer DidNotAnswer(JsonElement? root, string missing)
    {
        if (root is { } element
            && element.TryGetProperty("result", out var result)
            && result.ValueKind == JsonValueKind.String)
        {
            var text = result.GetString() ?? string.Empty;
            var quoted = text.Length > 200 ? text[..200] : text;
            return new SummaryProviderAnswer.DidNotAnswer($"{missing}: \"{quoted}\"");
        }

        return new SummaryProviderAnswer.DidNotAnswer(missing);
    }
}
