using System.ComponentModel;
using System.Windows.Automation;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MeetingTranscriber.UiProbe;

// The server host: one application held open across turns, every answer the tree of what the
// screen became, so an agent chooses its next step from the last one. Every tool runs on the
// UiThread, which is what makes _open safe without a lock.
internal sealed class McpHost : IDisposable
{
    private const string About = """
        Drives this repository's WinUI application: starts it, reads the UI Automation tree of the
        window it opens, presses what is on it, and answers with what the screen became.

        Call `start` first — nothing else works until an application is open — and `close` when you
        are done with it, because it stays open between calls.

        Every answer is the tree of the screen: one line per element, indented by depth, spelled
        `Type #x:Name "the words on it"`, with `value=`, `disabled` and `offscreen` where they
        apply. Name an element back by its `x:Name` or by the words on it. `see` also returns a
        picture of the window, which is far more expensive than the tree every other verb already
        gives you — reach for it to check a layout, not to read a string.

        A press does not wait for what it caused: `wait` for something on the screen you expect
        before you look at it. `wait` is also what says which window you are on when more than one
        is open.

        `type` leaves the text in a field with no key going down, so a control that commits on
        Enter is committed with `key` and never by typing into it.

        Every verb is refused once the application is older than the code on disk, because what
        Windows starts is the build it last registered rather than the one you last made. To pick
        up a change: `close`, build, `start` — in that order, because a running application holds
        its own assemblies open and the build fails on them.

        Every verb is also refused once the running copy of this tool is older than the sources it
        was built from: end the session, publish it, open a new one.

        While an application is open its window is in front of the desktop and topmost, and every
        verb brings it back first. `see` is a copy of the desktop over the screen and its popups, so
        an open list, a flyout and a tooltip are in the picture and their entries are in the tree
        under a `popup` line. `hover`, `drag` and `select` move the person's own mouse: do not use
        the machine while they run. `size` sets the window in physical pixels.

        It drives a home of its own, so Record may be pressed: the application is told on its
        launch line which folder holds its corpus and its pointers, and the line `start` prints says
        which. Nothing under %USERPROFILE%\MeetingTranscriber is read or written.

        Still shared with the person: the Deepgram key in Windows Credential Manager, which no walk
        saves or removes, and — on a checkout with no package suffix — the installed package's own
        language and theme files. Nothing a probe does may queue paid work: before a command-line
        `record` into the home its after-a-recording setting is Nada, before every `start` the
        corpus's `status` shows no job pending or running, and no walk presses Transcribir,
        Resumir, Resumir de nuevo or Reintentar.
        """;

    private readonly UiThread _ui;

    private Session? _open;

    private McpHost(UiThread ui) => _ui = ui;

    internal static async Task<int> RunAsync(UiThread ui)
    {
        // Stdout is the protocol: anything else printed to it breaks the client's parse.
        Console.SetOut(Console.Error);

        using var host = new McpHost(ui);

        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "ui-probe", Title = "UI probe", Version = "1.0.0" },
            ServerInstructions = About,
            ToolCollection = host.Tools(),
        };

        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        await server.RunAsync();

        return 0;
    }

    public void Dispose()
    {
        // On the UI thread, where the elements are valid, and bounded: past the budget the leash
        // closes the application once this process is gone.
        if (!_ui.RunWithin(UiThread.ToStop, CloseApp))
        {
            Console.Error.WriteLine(
                $"The application would not close within {UiThread.ToStop.TotalSeconds:0} seconds. "
                + "Ending anyway, which is what takes it with us.");
        }
    }

    private McpServerPrimitiveCollection<McpServerTool> Tools() =>
    [
        Tool(
            "start",
            "Starts the application and answers with the tree of the screen it opens. Replaces one "
            + "already open, so it is also how you pick up a rebuild — after `close` and a build.",
            () => Answer(() =>
            {
                var preflight = Preflight.Check();
                var corpus = ProbeCorpus.Create();

                // The new one before the old one closes: a start that fails on an unbuilt change
                // should not cost the agent the screen it had walked to.
                var opened = Session.Open(preflight, corpus);

                _open?.Dispose();
                _open = opened;

                return Text(
                    $"{opened.Description}{Environment.NewLine}{corpus.Description}"
                    + $"{Break}{opened.Tree()}");
            })),

        Tool(
            "see",
            "The tree of the screen and a picture of the window. Changes nothing. The picture is "
            + "large — every other verb already answers with the tree, so use this one when the "
            + "question is about how the screen looks rather than what is on it.",
            () => Answer(() =>
            {
                Screen screen;
                try
                {
                    screen = OpenSession().See();
                }
                catch (ScreenshotException noPicture)
                {
                    return Failure($"{noPicture.Message}{Break}{noPicture.Tree}");
                }

                return new CallToolResult
                {
                    Content =
                    [
                        new TextContentBlock { Text = $"{screen.Tree}{Break}picture: {screen.Size}" },
                        ImageContentBlock.FromBytes(screen.Picture, "image/png"),
                    ],
                };
            })),

        Tool(
            "press",
            "Invokes a control, and answers with the tree of the screen it became. Fails naming "
            + "what the control offers instead when it is not something that can be pressed.",
            ([Description("The x:Name of the control, or the words on it.")] string element) =>
                Turn(session =>
                {
                    session.Press(element);

                    return $"pressed {element}";
                })),

        Tool(
            "type",
            "Sets a field's value, and answers with the tree of the screen it became. Fails when "
            + "the field is disabled, read only, or takes no value.",
            (
                [Description("The x:Name of the field, or the words on it.")] string element,
                [Description("What to leave in it.")] string text) =>
                Turn(session =>
                {
                    session.Type(element, text);

                    return $"typed \"{text}\" into {element}";
                })),

        Tool(
            "key",
            "Sends one key to a control and answers with the tree of the screen it became. `type` "
            + "raises no key event, so this is what commits a field that commits on Enter, closes "
            + "a dialogue on Escape, or moves focus on Tab. Fails naming the six when the key is "
            + "anything else, and when the control is disabled.",
            (
                [Description("The x:Name of the control, or the words on it.")] string element,
                [Description("One of: enter, escape, tab, space, up, down.")] string key) =>
                Turn(session =>
                {
                    session.Key(element, key);

                    return $"sent {key} to {element}";
                })),

        Tool(
            "choose",
            "Opens a list, picks the named item out of it, shuts it again, and answers with the "
            + "tree of the screen it became. Fails listing what is in the list when the item is "
            + "not one thing in it.",
            (
                [Description("The x:Name of the list, or the words on it.")] string list,
                [Description("The words on the item to pick.")] string item) =>
                Turn(session =>
                {
                    session.Choose(list, item);

                    return $"chose \"{item}\" in {list}";
                })),

        Tool(
            "wait",
            "Blocks until something is on one of the application's windows, makes that window the "
            + "screen from then on, and answers with its tree. Use it after any press whose "
            + "effect you are about to read.",
            ([Description("The x:Name of something on the screen you expect, or the words on it.")] string element) =>
                Turn(session => $"on \"{session.Wait(element)}\"")),

        Tool(
            "hover",
            "Puts the pointer on a control, holds it there for two seconds and answers with the "
            + "cursor it showed as a sequence — `hand from 0.0 s; arrow at 0.85 s` — and the tree, "
            + "which has the words of a tooltip it opened. Moves the person's own mouse.",
            ([Description("The x:Name of the control, or the words on it.")] string element) =>
                Turn(session => session.Hover(element))),

        Tool(
            "drag",
            "Presses the left button on a control, moves by whole physical pixels in twelve steps "
            + "and lets go; `0,0` is a click. Answers with the window's rectangle and the control's "
            + "range value before and after, and the tree. Moves the person's own mouse.",
            (
                [Description("The x:Name of the control, or the words on it.")] string element,
                [Description("How far, as <dx>,<dy> each within 4000, like 120,0.")] string by) =>
                Turn(session =>
                {
                    var (dx, dy) = Instruction.Offset(by);

                    return session.Drag(element, dx, dy);
                })),

        Tool(
            "select",
            "Selects words in a control by dragging the mouse across them, and answers with what "
            + "was selected, refusing when it is not those words, and the tree. Moves the person's "
            + "own mouse.",
            (
                [Description("The x:Name of the control, or the words on it.")] string element,
                [Description("The words to select.")] string text) =>
                Turn(session => session.Select(element, text))),

        Tool(
            "size",
            "Sets the window's size in physical pixels, keeping its position, and answers with the "
            + "rectangle it now has and the tree.",
            ([Description("<width>x<height>, each between 200 and 8000, like 1100x700.")] string to) =>
                Turn(session =>
                {
                    var (width, height) = Instruction.Dimensions(to);

                    return session.Size(width, height);
                })),

        // No `kill`: a crash ends a session, so every walk needing one is a script.
        Tool(
            "close",
            "Closes the application. Nothing but `start` works afterwards, and a build of the "
            + "application needs this first.",
            () => Answer(() =>
            {
                if (_open is null)
                {
                    return Text("Nothing was open.");
                }

                CloseApp();

                return Text("Closed.");
            })),
    ];

    private void CloseApp()
    {
        _open?.Dispose();
        _open = null;
    }

    private static McpServerTool Tool(string name, string does, Delegate what) =>
        McpServerTool.Create(what, new McpServerToolCreateOptions { Name = name, Description = does });

    private static string Break => Environment.NewLine + Environment.NewLine;

    private static CallToolResult Text(string said) =>
        new() { Content = [new TextContentBlock { Text = said }] };

    // Every verb but start and close: answers with what the screen became.
    private Task<CallToolResult> Turn(Func<Session, string> act) => Answer(() =>
    {
        var session = OpenSession();
        var did = act(session);

        return Text($"{did}{Break}{TreeOrReason(session)}");
    });

    // Not an error when the tree cannot be read: the act worked (a second window opening, an
    // element vanishing mid-read), and the reason is what the agent needs.
    private static string TreeOrReason(Session session)
    {
        try
        {
            return session.Tree();
        }
        catch (Exception cannot) when (cannot is ProbeException or ElementNotAvailableException)
        {
            return cannot.Message;
        }
    }

    // Checked every turn, since a session outlives a build. A crashed application is dropped at
    // once; a stale one stays open, because its window still has to be closed.
    private Session OpenSession()
    {
        var session = _open ?? throw new ProbeException("No application is open. Call start first.");

        try
        {
            session.EnsureUsable();
        }
        catch
        {
            if (session.HasGone)
            {
                CloseApp();
            }

            throw;
        }

        return session;
    }

    // On the UI thread, and never lets an exception kill the server and the open application.
    private Task<CallToolResult> Answer(Func<CallToolResult> work) => _ui.RunAsync(() =>
    {
        try
        {
            return work();
        }
        catch (ProbeException failure)
        {
            return Failure(failure.Message);
        }
        catch (Exception broke) when (broke is not (OutOfMemoryException or StackOverflowException))
        {
            return Failure($"The probe broke rather than finding anything: {broke}");
        }
    });

    private static CallToolResult Failure(string why) =>
        new() { Content = [new TextContentBlock { Text = why }], IsError = true };
}
