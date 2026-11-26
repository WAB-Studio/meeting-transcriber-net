using System.ComponentModel;
using System.Text;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.Data.Sqlite;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MeetingTranscriber.Mcp;

// The eight tools of arquitectura.md §8.2 over one corpus, opened read-only per call. Tool and
// parameter names are Spanish because agents type them; they are part of the specified surface.
// The transport is the caller's, so tests drive the same options over a pair of streams.
public sealed class CorpusServer(CorpusLocation where, FileInfo log)
{
    private const string Buscar = "buscar_reuniones";
    private const string LeerResumen = "leer_resumen";
    private const string LeerTurnos = "leer_turnos";
    private const string ObtenerCita = "obtener_cita";
    private const string ListarDecisiones = "listar_decisiones";
    private const string ListarAcciones = "listar_acciones";
    private const string ListarNodos = "listar_nodos";
    private const string LeerNodo = "leer_nodo";

    private const string Saltar =
        "How many rows of this answer to skip, as the answer before it said. Starts at 0.";

    private const string LimitDescription = "How many at most. Above 200 is answered with 200.";
    private const string MeetingIdDescription = "The meeting's id, as another answer gave it.";

    private const string Instructions = """
        Answers questions about the meetings this Windows user has recorded: what was said, what
        was decided, what was left to do, and where in a recording each of those was said.

        It reads and never writes. The corpus is opened read-only, there is no way to run SQL
        through it, and nothing here edits a meeting, a transcript or an extraction — an edit by an
        agent is a thing a person has to confirm, and this server is not where that happens.

        Start with `buscar_reuniones`: it searches turns, summaries, titles, the tree a meeting is
        filed under, and the people on it, all at once, and answers with enough to decide which
        meeting to open. Then `leer_resumen` for what one meeting was about, `obtener_cita` for the
        transcript around one cited turn, and `leer_turnos` for a stretch of one. Opening only what
        you need is the point: a transcript is long and the answer to a good query is at the top.

        `listar_decisiones` and `listar_acciones` go the other way — across the corpus rather than
        into one meeting — for what was settled or left to do over a stretch of time.

        `listar_nodos` and `leer_nodo` go the third way: into a project, a client or a subject rather
        than into a meeting. `listar_nodos` is the whole tree — the organizations, the bodies of work
        inside them and the subjects inside those — and it is how a node gets an id. `leer_nodo` reads
        one node's history: everything the meetings filed under it settled, left to do and left open,
        in the order it was said, oldest first, and it includes everything hanging off that node's
        children — so asking an organization reads the whole of it.

        It orders and it shows where each thing came from. It does not say what still stands: every
        statement comes back with its meeting and its date, and judging them against each other is
        the reader's.

        Every answer carries the meeting's id and when it started. Where something was said at a
        moment, the turn's position and its offset in milliseconds come with it: refer to it by
        position and never by an id, because a rebuild mints new ids and positions survive it.

        `source_sha256` is what a quotation can be checked against, and it is two different facts
        under one name. On a transcript it is the paid response those turns were produced from. On
        a decision or an action it is the artifact that sentence was quoted out of, which is not
        the same thing once a meeting has been transcribed twice — the corpus keeps every response
        it ever paid for. A search hit carries none: a hit is a pointer to a meeting, and what is
        worth checking is whatever you then open.

        Every list comes back a page at a time. An answer that was cut says so on its first line and
        says what to pass as `saltar` to read on; nothing is skipped or repeated between two pages of
        one question over a corpus that did not change between them. No answer is larger than 64 KiB,
        whatever its row count: a page stops at the last row that fits, and a single row larger than
        that is refused naming the `saltar` that reads past it.

        Every call that reaches a tool is recorded on this machine, with what was asked and how much
        came back, or why nothing did.

        A corpus that is not there yet, one on a disk that is not plugged in, and one this build's
        schema has moved past are all answered in words. They are answers and not the end of the
        session: ask again once the thing they name has been dealt with.
        """;

    public McpServerOptions Options() => new()
    {
        ServerInfo = new Implementation
        {
            Name = "meeting-transcriber",
            Title = "Meeting Transcriber corpus",
            Version = "1.0.0",
        },
        ServerInstructions = Instructions,
        ToolCollection = Tools(),
    };

    private McpServerPrimitiveCollection<McpServerTool> Tools() =>
    [
        Tool(
            Buscar,
            "Searches every index at once — turns, summaries, titles and notes, the tree a meeting "
            + "is filed under, the people named on it and the voices recognised in it — and "
            + "answers with the best of each, ranked. The query is FTS5 syntax, so "
            + "`presupuesto AND cliente`, `\"exactamente esto\"` and `presu*` all mean what they "
            + "look like. Start here.",
            (
                [Description("What to look for, in FTS5 syntax.")] string query,
                [Description("How many hits at most. Above 200 is answered with 200.")]
                int limite = CorpusSearch.DefaultLimit,
                [Description(Saltar)] int saltar = 0) =>
                Answer(
                    Buscar,
                    Args(("query", query), ("limite", limite), ("saltar", saltar)),
                    corpus =>
                    {
                        var wanted = AnswerText.ClampLimit(limite);
                        var skipped = AnswerText.CheckSkip(saltar);

                        // CorpusSearch.Find treats an empty query as a programming error.
                        if (string.IsNullOrWhiteSpace(query))
                        {
                            throw new ToolRefusalException(
                                "query is empty, so there is nothing to look for. It is FTS5 syntax: a word, "
                                + "`presupuesto AND cliente`, \"exactamente esto\" or `presu*`.");
                        }

                        var hits = CorpusSearch.Find(corpus, query, skipped + wanted + 1);

                        return AnswerText.Paginate(null, "hits", [.. hits.Skip(skipped).Select(AnswerText.Hit)], skipped, wanted);
                    })),

        Tool(
            LeerResumen,
            "What one meeting was about, who transcribed and summarised it, and everything the "
            + "accepted extraction left: its decisions, what it left to do, and what it left open. "
            + "Only the extraction the meeting shows answers: the one accepted last, or the one "
            + "somebody put back since. To quote one of them, open the "
            + "turn it points at with `obtener_cita`.",
            (
                [Description(MeetingIdDescription)] string meeting_id,
                [Description(Saltar)] int saltar = 0) =>
                Answer(
                    LeerResumen,
                    Args(("meeting_id", meeting_id), ("saltar", saltar)),
                    corpus =>
                    {
                        var meeting = MeetingId(meeting_id);
                        var skipped = AnswerText.CheckSkip(saltar);
                        var reading = new MeetingRepository(corpus, TimeProvider.System);
                        var read = reading.Of(meeting);
                        var left = read.Insights;
                        var voices = new MeetingSpeakerRepository(corpus, TimeProvider.System).Heard(meeting);

                        return AnswerText.Paginate(
                            string.Join(
                                Environment.NewLine,
                                AnswerText.Meeting(read.Meeting, reading.TranscribedFrom(meeting)),
                                $"transcribed_by: {left.Wrote.Transcriber ?? AnswerText.Nothing}",
                                $"summarised_by: {left.Wrote.Summariser ?? AnswerText.Nothing}",
                                $"abstract: {left.Abstract ?? AnswerText.Nothing}"),
                            "things the extraction left",
                            [.. left.Things.Skip(skipped)
                                .Take(AnswerText.MostRows + 1)
                                .Select(thing => AnswerText.Insight(thing, voices.NameOf(thing.SpeakerLabel)))],
                            skipped,
                            AnswerText.MostRows);
                    })),

        Tool(
            LeerTurnos,
            "The turns said in one stretch of a meeting, which is how a transcript is opened a "
            + "piece at a time. The stretch takes the turns that began inside it, so two adjoining "
            + "calls answer exactly what one call over both would have and no turn is quoted twice.",
            (
                [Description(MeetingIdDescription)] string meeting_id,
                [Description("Where the stretch opens, in milliseconds from the meeting's start.")] long desde_ms,
                [Description("Where it closes. The first offset outside the stretch.")] long hasta_ms,
                [Description(Saltar)] int saltar = 0) =>
                Answer(
                    LeerTurnos,
                    Args(("meeting_id", meeting_id), ("desde_ms", desde_ms), ("hasta_ms", hasta_ms), ("saltar", saltar)),
                    corpus =>
                    {
                        var meeting = MeetingId(meeting_id);
                        var from = Offset(desde_ms, nameof(desde_ms));
                        var to = Offset(hasta_ms, nameof(hasta_ms));
                        var skipped = AnswerText.CheckSkip(saltar);

                        if (to < from)
                        {
                            throw new ToolRefusalException(
                                $"hasta_ms ({hasta_ms}) is before desde_ms ({desde_ms}), so the stretch "
                                + "asked for has nothing in it.");
                        }

                        // The row first, so an unknown meeting is refused rather than answered as silent.
                        var reading = new MeetingRepository(corpus, TimeProvider.System);
                        var about = reading.Row(meeting);
                        var voices = new MeetingSpeakerRepository(corpus, TimeProvider.System).Heard(meeting);

                        // One row past the page, limited in SQL, says whether there is more.
                        var turns = reading.Between(meeting, from, to, skipped + AnswerText.MostRows + 1);

                        return AnswerText.Paginate(
                            AnswerText.Meeting(about, reading.TranscribedFrom(meeting)),
                            "turns",
                            [.. turns.Skip(skipped).Select(turn => AnswerText.Turn(turn, voices.NameOf(turn.SpeakerLabel)))],
                            skipped,
                            AnswerText.MostRows);
                    })),

        Tool(
            ObtenerCita,
            "The transcript around one cited turn: the turn itself and the two either side, which "
            + "is what says whether a decision really follows from what was said. Anchored by the "
            + "turn's position and never by an id — a rebuild mints new ids and positions survive "
            + "it, so a citation written in March still finds its turn in April.",
            (
                [Description(MeetingIdDescription)] string meeting_id,
                [Description("The cited turn's position, as another answer gave it.")] int utterance_ordinal) =>
                Answer(
                    ObtenerCita,
                    Args(("meeting_id", meeting_id), ("utterance_ordinal", utterance_ordinal)),
                    corpus =>
                    {
                        var meeting = MeetingId(meeting_id);
                        if (utterance_ordinal < 0)
                        {
                            throw new ToolRefusalException(
                                $"utterance_ordinal is {utterance_ordinal}. A turn's position is counted from the start "
                                + "of the meeting, so it is never negative.");
                        }

                        var reading = new MeetingRepository(corpus, TimeProvider.System);
                        var about = reading.Row(meeting);
                        var turns = reading.Around(meeting, utterance_ordinal);
                        var voices = new MeetingSpeakerRepository(corpus, TimeProvider.System).Heard(meeting);

                        // At most five turns, so no saltar: whole or refused.
                        return AnswerText.Paginate(
                            AnswerText.Meeting(about, reading.TranscribedFrom(meeting)),
                            "turns",
                            [.. turns.Select(turn => AnswerText.Turn(turn, voices.NameOf(turn.SpeakerLabel)))],
                            skipped: null,
                            turns.Count);
                    })),

        Tool(
            ListarDecisiones,
            "Everything the meetings of a stretch of time settled, newest meeting first, out of "
            + "the one extraction of each that was accepted. Each carries the meeting it was "
            + "settled in and the turn it was settled at.",
            Listing(ListarDecisiones, InsightKind.Decision, "decisions")),

        Tool(
            ListarAcciones,
            "Everything the meetings of a stretch of time left for somebody to do, newest meeting "
            + "first, out of the one extraction of each that was accepted. Each carries the "
            + "meeting it was left in and the turn it was left at.",
            Listing(ListarAcciones, InsightKind.Action, "actions")),

        Tool(
            ListarNodos,
            "Every node of the tree a meeting can be filed under: the organizations, the bodies of "
            + "work inside them and the subjects inside those, root first. This is how a node gets "
            + "an id — nothing else answers with one. Small: the tree stops at three levels and "
            + "belongs to one person.",
            (
                [Description(LimitDescription)] int limite = CorpusSearch.DefaultLimit,
                [Description(Saltar)] int saltar = 0) =>
                Answer(
                    ListarNodos,
                    Args(("limite", limite), ("saltar", saltar)),
                    corpus =>
                    {
                        var wanted = AnswerText.ClampLimit(limite);
                        var skipped = AnswerText.CheckSkip(saltar);
                        var tree = CorpusNodes.All(corpus);

                        return AnswerText.Paginate(
                            null, "nodes", [.. tree.Skip(skipped).Take(wanted + 1).Select(AnswerText.Node)], skipped, wanted);
                    })),

        Tool(
            LeerNodo,
            "One node's history: everything the meetings filed under it settled, left to do and "
            + "left open, oldest first, each carrying the meeting it was said in and when that "
            + "meeting was. It includes everything hanging off the node's children, so an "
            + "organization reads the whole of it. It orders and shows where each thing came from, "
            + "and says nothing about what still stands.",
            (
                [Description("The node's id, as listar_nodos gave it.")] string nodo_id,
                [Description(LimitDescription)] int limite = CorpusSearch.DefaultLimit,
                [Description(Saltar)] int saltar = 0) =>
                Answer(
                    LeerNodo,
                    Args(("nodo_id", nodo_id), ("limite", limite), ("saltar", saltar)),
                    corpus =>
                    {
                        var wanted = AnswerText.ClampLimit(limite);
                        var skipped = AnswerText.CheckSkip(saltar);
                        var node = Guid.TryParse(nodo_id, out var parsed)
                            ? parsed
                            : throw new ToolRefusalException(
                                $"'{nodo_id}' is not a node id. They look like "
                                + "8d0c1d6a-6f0e-4a3d-9d1a-2c9f4b5e6a70 and come back from listar_nodos.");
                        var statements = CorpusStatements.Under(corpus, node, skipped + wanted + 1);

                        return AnswerText.Paginate(
                            null, "statements", [.. statements.Skip(skipped).Select(AnswerText.Statement)], skipped, wanted);
                    })),
    ];

    // listar_decisiones and listar_acciones differ by one word.
    private Delegate Listing(string tool, InsightKind kind, string what) => (
        [Description("The earliest meeting to answer about, as 2026-08-19T09:00:00.000Z. Optional.")]
        string? desde = null,
        [Description("The first meeting too late to answer about. Optional.")]
        string? hasta = null,
        [Description(LimitDescription)] int limite = CorpusSearch.DefaultLimit,
        [Description(Saltar)] int saltar = 0) =>
        Answer(
            tool,
            Args(("desde", desde), ("hasta", hasta), ("limite", limite), ("saltar", saltar)),
            corpus =>
            {
                var wanted = AnswerText.ClampLimit(limite);
                var skipped = AnswerText.CheckSkip(saltar);
                var statements = CorpusStatements.Of(
                    corpus, kind, Instant(desde, nameof(desde)), Instant(hasta, nameof(hasta)), skipped + wanted + 1);

                return AnswerText.Paginate(null, what, [.. statements.Skip(skipped).Select(AnswerText.Statement)], skipped, wanted);
            });

    private static IReadOnlyDictionary<string, object?> Args(params (string Name, object? Value)[] asked) =>
        asked.ToDictionary(one => one.Name, one => one.Value);

    private static McpServerTool Tool(string name, string description, Delegate handler) =>
        McpServerTool.Create(handler, new McpServerToolCreateOptions { Name = name, Description = description });

    private static Guid MeetingId(string meeting_id) => Guid.TryParse(meeting_id, out var meeting)
        ? meeting
        : throw new ToolRefusalException(
            $"'{meeting_id}' is not a meeting id. They look like "
            + "8d0c1d6a-6f0e-4a3d-9d1a-2c9f4b5e6a70 and come back on every answer.");

    private static Duration Offset(long milliseconds, string name) => milliseconds >= 0
        ? Duration.FromMilliseconds(milliseconds)
        : throw new ToolRefusalException(
            $"{name} is {milliseconds}. An offset into a meeting is counted from its start, so it "
            + "is never negative.");

    private static UtcTimestamp? Instant(string? written, string name)
    {
        if (string.IsNullOrWhiteSpace(written))
        {
            return null;
        }

        try
        {
            return UtcTimestamp.Parse(written.Trim());
        }
        catch (ArgumentException)
        {
            throw new ToolRefusalException(
                $"{name} is '{written}', which is not an instant. They are UTC to the "
                + "millisecond, written 2026-08-19T09:00:00.000Z.");
        }
    }

    // Opens the corpus, runs the tool, closes it, and logs the call before answering. The refusal
    // list is what these tools can reach on ordinary input; anything else is a defect, logged by
    // type and rethrown (the SDK turns it into an error result). A call that cannot be logged is
    // not answered, since a log with holes would be read as complete.
    private CallToolResult Answer(string tool, IReadOnlyDictionary<string, object?> asked, Func<CorpusDbContext, AnswerPage> work)
    {
        string? folder = null;
        AnswerPage? page = null;
        string? refusal = null;

        try
        {
            var corpus = ReadOnlyCorpus.Open(where);

            try
            {
                // Read before closing, when the root stops being derivable.
                folder = corpus.Root.FullName;
                page = work(corpus);
            }
            finally
            {
                ReadOnlyCorpus.Close(corpus);
            }
        }
        catch (Exception refused) when (
            refused is ToolRefusalException
                or MeetingStageException
                or CorpusSearchException
                or ClassificationException
                or SqliteException
                or IOException
                or UnauthorizedAccessException)
        {
            refusal = refused.Message;
        }
        catch (Exception defect)
        {
            try
            {
                Log(tool, asked, folder, answered: false, rows: 0, said: string.Empty, more: false, defect.GetType().Name);
            }
            catch (Exception failedToLog) when (failedToLog is not OutOfMemoryException)
            {
                // The defect is what has to arrive.
            }

            throw;
        }

        var said = page?.Text ?? refusal!;

        try
        {
            Log(tool, asked, folder, page is not null, page?.Rows ?? 0, said, page?.More ?? false, refusal);
        }
        catch (Exception failedToLog) when (failedToLog is IOException or UnauthorizedAccessException)
        {
            return Error($"This request could not be recorded in '{log.FullName}', so it was not answered: {failedToLog.Message}");
        }

        return page is null ? Error(said) : new() { Content = [new TextContentBlock { Text = said }] };
    }

    // Where no corpus opened, the log names the folder that was looked for, if even that resolves.
    private void Log(
        string tool, IReadOnlyDictionary<string, object?> asked, string? folder, bool answered, int rows, string said, bool more, string? refusal)
    {
        if (folder is null)
        {
            try
            {
                folder = where.Resolve().Path;
            }
            catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
            {
            }
        }

        RequestLog.Append(
            log,
            new LoggedRequest(
                UtcTimestamp.From(DateTimeOffset.UtcNow),
                folder,
                tool,
                asked,
                answered,
                rows,
                Encoding.UTF8.GetByteCount(said),
                more,
                refusal));
    }

    private static CallToolResult Error(string text) => new()
    {
        Content = [new TextContentBlock { Text = text }],
        IsError = true,
    };
}
