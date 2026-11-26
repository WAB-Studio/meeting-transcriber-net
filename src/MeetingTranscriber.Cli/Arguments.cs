using System.Globalization;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Cli;

// A command line typed wrong: exit code Misused, and the usage is printed after it.
public sealed class UsageException(string message) : Exception(message);

// `--flag value` or `--flag`, never `=`; anything else is positional. Every read marks the option
// read and EnsureNothingLeftOver refuses the rest, so a misspelled flag stops the command.
public sealed class Arguments
{
    private readonly Dictionary<string, string?> options = new(StringComparer.Ordinal);
    private readonly HashSet<string> read = new(StringComparer.Ordinal);
    private readonly List<string> values = [];
    private readonly string? secretLineMessage;
    private bool valuesRead;

    private Arguments(string? secretLineMessage) => this.secretLineMessage = secretLineMessage;

    // secretLineMessage replaces every refusal that would echo a token, so a key typed on the line
    // (in any spelling, `--set=<key>` included) never reaches the error stream.
    public static Arguments Parse(IEnumerable<string> arguments, string? secretLineMessage = null)
    {
        var parsed = new Arguments(secretLineMessage);
        var tokens = arguments.ToArray();

        for (var index = 0; index < tokens.Length; index++)
        {
            var token = tokens[index];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                parsed.values.Add(token);
                continue;
            }

            if (parsed.options.ContainsKey(token))
            {
                throw parsed.Refusing($"'{token}' was given twice.");
            }

            var next = index + 1 < tokens.Length ? tokens[index + 1] : null;
            var value = next is not null && !next.StartsWith("--", StringComparison.Ordinal) ? next : null;
            parsed.options.Add(token, value);

            if (value is not null)
            {
                index++;
            }
        }

        return parsed;
    }

    public string Required(string name) =>
        Optional(name) ?? throw new UsageException($"{name} is needed, and it takes a value.");

    public string? Optional(string name)
    {
        read.Add(name);

        if (!options.TryGetValue(name, out var value))
        {
            return null;
        }

        return value ?? throw new UsageException($"{name} takes a value.");
    }

    public bool Flag(string name)
    {
        read.Add(name);

        if (!options.TryGetValue(name, out var value))
        {
            return false;
        }

        return value is null ? true : throw Refusing($"{name} takes no value, and got '{value}'.");
    }

    public int Number(string name, int fallback)
    {
        if (Optional(name) is not { } text)
        {
            return fallback;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : throw Refusing($"{name} takes a whole number above zero, and got '{text}'.");
    }

    // The single positional argument; `what` names it in the refusal.
    public string Only(string what)
    {
        valuesRead = true;

        if (values.Count == 0)
        {
            throw new UsageException($"{what} is needed.");
        }

        return values.Count == 1
            ? values[0]
            : throw Refusing(
                $"{what} is one thing, and {values.Count} were given: {string.Join(", ", values)}.");
    }

    public void EnsureNothingLeftOver(string? reason = null)
    {
        var suffix = reason is null ? string.Empty : $" {reason}";

        var unread = options.Keys.Where(name => !read.Contains(name)).Order(StringComparer.Ordinal).ToArray();
        if (unread.Length > 0)
        {
            throw Refusing($"This command takes no {string.Join(", ", unread)}.{suffix}");
        }

        if (!valuesRead && values.Count > 0)
        {
            throw Refusing(
                $"This command takes no arguments of its own, and got {string.Join(", ", values)}.{suffix}");
        }
    }

    public UtcTimestamp Instant(string name) =>
        OptionalInstant(name) ?? throw new UsageException($"{name} is needed, and it takes a value.");

    // Wider than UtcTimestamp.Parse: nobody types milliseconds, and no zone means this machine's.
    public UtcTimestamp? OptionalInstant(string name)
    {
        if (Optional(name) is not { } text)
        {
            return null;
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var value)
            ? UtcTimestamp.From(value)
            : throw Refusing(
                $"{name} takes an instant, and got '{text}'. '2026-03-04T14:00:00Z' or "
                + "'2026-03-04 14:00' both read.");
    }

    public string Language(string name, string fallback) => OptionalLanguage(name) ?? fallback;

    public string? OptionalLanguage(string name)
    {
        if (Optional(name) is not { } text)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(text)
            ? throw new UsageException($"{name} takes what the meeting is spoken in, and got nothing.")
            : text;
    }

    public SourceProfile Profile(string name)
    {
        var text = Required(name);
        try
        {
            return SourceProfileExtensions.FromWireName(text);
        }
        catch (AudioContractException)
        {
            var known = Enum.GetValues<SourceProfile>().Select(profile => profile.ToWireName());
            throw Refusing($"{name} is {string.Join(" or ", known)}, and got '{text}'.");
        }
    }

    // Static, so it quotes unconditionally; no command with a secret line reads a meeting id.
    public static Guid Meeting(string text) =>
        Guid.TryParse(text, out var meeting)
            ? meeting
            : throw new UsageException($"'{text}' is not a meeting id.");

    private UsageException Refusing(string message) => new(secretLineMessage ?? message);
}
