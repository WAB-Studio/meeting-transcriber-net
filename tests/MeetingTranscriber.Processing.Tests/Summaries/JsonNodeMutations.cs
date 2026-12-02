using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace MeetingTranscriber.Processing.Tests.Summaries;

internal static class JsonNodeMutations
{
    public static byte[] Utf8(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString());

    public static void Remove(JsonNode root, string path)
    {
        var parent = ParentOf(root, path, out var leaf);
        parent.AsObject().Remove(leaf);
    }

    public static void Set(JsonNode root, string path, JsonNode? value)
    {
        var parent = ParentOf(root, path, out var leaf);
        parent[leaf] = value;
    }

    private static JsonNode ParentOf(JsonNode root, string path, out string leaf)
    {
        var parts = path.Split('.');
        var current = root;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            current = Step(current, parts[index]);
        }

        leaf = parts[^1];
        return current;
    }

    private static JsonNode Step(JsonNode node, string part)
    {
        var bracket = part.IndexOf('[', StringComparison.Ordinal);
        if (bracket < 0)
        {
            return node[part]!;
        }

        var name = part[..bracket];
        var index = int.Parse(part[(bracket + 1)..^1], CultureInfo.InvariantCulture);
        return node[name]![index]!;
    }
}
