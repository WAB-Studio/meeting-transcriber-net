using System.Collections.Frozen;
using System.Text;

namespace MeetingTranscriber.Infrastructure.Storage;

public static class WireNames
{
    public static string ToSnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 8);
        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];
            if (char.IsUpper(character))
            {
                if (index > 0 && name[index - 1] != '_')
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(character));
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }
}

public static class WireNames<TEnum>
    where TEnum : struct, Enum
{
    public static FrozenDictionary<TEnum, string> ToWire { get; } =
        Enum.GetValues<TEnum>().ToFrozenDictionary(value => value, value => WireNames.ToSnakeCase(value.ToString()));

    public static FrozenDictionary<string, TEnum> FromWire { get; } =
        ToWire.ToFrozenDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    public static string AsSqlList() => string.Join(", ", ToWire.Values.Order(StringComparer.Ordinal).Select(name => $"'{name}'"));

    public static string Of(TEnum value) => ToWire[value];

    public static TEnum Parse(string name) => FromWire.TryGetValue(name, out var value)
        ? value
        : throw new InvalidOperationException($"'{name}' is not a stored {typeof(TEnum).Name}.");
}
