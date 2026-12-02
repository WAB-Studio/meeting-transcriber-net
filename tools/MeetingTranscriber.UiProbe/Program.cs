using System.CommandLine;

namespace MeetingTranscriber.UiProbe;

// Starts the application, drives its windows and reports what they said: as a script
// (CommandLine) or as an MCP server holding one application open (McpHost). Needs an interactive
// desktop, so it is run by hand and never by a build; docs/ui-probe.md is how to use it.
// UseWPF is for UI Automation, PngBitmapEncoder and Dispatcher, not for any UI. The App project is
// never referenced: touching it fires the Windows App SDK initializer, which throws unpackaged.
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // Process-wide and settled once, before either host, so both run under the same
        // conditions. Without it every picture is cropped on a display not at 100%.
        if (!Native.SetProcessDpiAwarenessContext(Native.PerMonitorAwareV2))
        {
            Console.Error.WriteLine(
                "Windows would not let this process see real pixels, so every picture it took "
                + "would be the wrong size on any display that is not at 100%.");

            return (int)ExitCode.BadProbe;
        }

        using var windows = UiThread.Start();

        // An instruction's words are the script's, never a response file.
        var parsed = CommandLine.Root(windows).Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        if (parsed.Errors.Count > 0)
        {
            foreach (var wrong in parsed.Errors)
            {
                Console.Error.WriteLine(wrong.Message);
            }

            return (int)ExitCode.BadScript;
        }

        return await parsed.InvokeAsync();
    }
}
