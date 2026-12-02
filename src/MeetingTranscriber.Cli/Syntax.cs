using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Cli;

// The options more than one command reads, each spelled and checked in one place.
internal static class Syntax
{
    public static Command Does(this Command command, Func<ParseResult, TextWriter, ExitCode> run)
    {
        command.SetAction(parsed => (int)run(parsed, parsed.InvocationConfiguration.Output));
        return command;
    }

    public static Option<int> Positive(string name, string description) => new(name)
    {
        Description = description,
        CustomParser = result =>
        {
            var text = result.Tokens[0].Value;
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0)
            {
                return value;
            }

            result.AddError($"{name} takes a whole number above zero, and got '{text}'.");
            return 0;
        },
    };

    // Wider than UtcTimestamp.Parse: nobody types milliseconds, and no zone means this machine's.
    public static Option<UtcTimestamp?> Instant(string name, string description) => new(name)
    {
        Description = description,
        CustomParser = result =>
        {
            var text = result.Tokens[0].Value;
            if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var value))
            {
                return UtcTimestamp.From(value);
            }

            result.AddError(
                $"{name} takes an instant, and got '{text}'. '2026-03-04T14:00:00Z' or '2026-03-04 14:00' both read.");
            return null;
        },
    };

    public static Option<string?> Language(string name, string description) => new(name)
    {
        Description = description,
        CustomParser = result =>
        {
            var text = result.Tokens[0].Value;
            if (string.IsNullOrWhiteSpace(text))
            {
                result.AddError($"{name} takes what the meeting is spoken in, and got nothing.");
            }

            return text;
        },
    };

    public static Option<SourceProfile?> Profile(string name, string description) => new(name)
    {
        Description = description,
        CustomParser = result =>
        {
            var text = result.Tokens[0].Value;
            try
            {
                return SourceProfileExtensions.FromWireName(text);
            }
            catch (AudioContractException)
            {
                var known = Enum.GetValues<SourceProfile>().Select(profile => profile.ToWireName());
                result.AddError($"{name} is {string.Join(" or ", known)}, and got '{text}'.");
                return null;
            }
        },
    };
}
