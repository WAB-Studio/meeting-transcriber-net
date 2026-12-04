# meeting-transcriber-net

A native Windows app (WinUI 3, packaged as MSIX) that records a meeting from two sources at once,
what the machine plays (loopback, whole machine or one program) and the microphone, transcribes it
with Deepgram on the user's own key, and keeps everything in a local corpus: SQLite for what is
queryable, plain files for audio and artifacts. Summaries go through Claude Code when it is
installed; nothing else needs it. A command line and a read-only MCP server work over the same
corpus.

## Prerequisites

- Windows 11 x64 (build 22000 or later). WinUI, the Windows App SDK and WASAPI do not run on WSL.
- .NET 10 SDK.
- Visual Studio with the "WinUI application development" workload, to F5-deploy the packaged
  app. The Windows App SDK itself comes from NuGet (`Directory.Packages.props`).

## Build and run

```powershell
dotnet build MeetingTranscriber.slnx
dotnet test MeetingTranscriber.slnx
```

Run the app with F5 on `src/MeetingTranscriber.App` (x64). CI (`.github/workflows/ci.yml`) also runs
`dotnet format --verify-no-changes` and builds with `-warnaserror`. Tests never touch the network:
they read recorded Deepgram responses from [`tests/fixtures/deepgram/`](tests/fixtures/deepgram).

## Solution map

| Project | Holds |
| --- | --- |
| [`src/MeetingTranscriber.App`](src/MeetingTranscriber.App) | WinUI 3 front end: views, view models, UI services, DI composition |
| [`src/MeetingTranscriber.Domain`](src/MeetingTranscriber.Domain) | Entities, value types (`UtcTimestamp`, `Duration`), pure rules (`Turns`, `Speakers`, `JobStates`) |
| [`src/MeetingTranscriber.Infrastructure`](src/MeetingTranscriber.Infrastructure) | EF Core / SQLite (`Storage/CorpusDbContext.cs`, migrations), repositories, corpus files, credentials |
| [`src/MeetingTranscriber.Audio`](src/MeetingTranscriber.Audio) | WASAPI capture, the on-disk spool, the shared timeline, playback |
| [`src/MeetingTranscriber.Processing`](src/MeetingTranscriber.Processing) | Deepgram, intake, rendering, summaries, the job runner |
| [`src/MeetingTranscriber.Recording`](src/MeetingTranscriber.Recording) | Recording a meeting into the corpus, recovery after a crash, editing services |
| [`src/MeetingTranscriber.Cli`](src/MeetingTranscriber.Cli) | `meeting-transcriber` command line |
| [`src/MeetingTranscriber.Mcp`](src/MeetingTranscriber.Mcp) | `meeting-transcriber-mcp`, a read-only MCP server over stdio |
| `tests/*` | One xUnit project per source project, plus `Testing` (shared helpers) and `FakeClaudeCode` |
| `tools/*` | `UiProbe` (drives the running app through UI Automation), `Icons`, `CorpusFixtures` |

## App layout (MVVM, CommunityToolkit.Mvvm)

- [`App.xaml.cs`](src/MeetingTranscriber.App/App.xaml.cs): generic host, DI registrations, opening
  the corpus, starting the job runner (`Services/JobRunnerWorker.cs`, a hosted `BackgroundService`).
- `Views/`: XAML plus thin code-behind; `MainWindow` is the shell.
- `ViewModels/`: one per view (`<View>ViewModel`), constructor-injected, no WinUI types.
- `Services/`: UI services and the facades view models call, each behind an interface.
- `Messages/`: `IMessenger` messages between view models.
- `Controls/`, `Converters/`, `Helpers/`, `Styles/Theme.xaml`.
- `Strings/<lang>/Resources.resw`: `x:Uid` in XAML, `"Screen_Key".GetLocalized()` in code
  (en-US, es-ES).

## Main flows, where to start reading

1. **Record**: `RecorderViewModel` → `Services/RecordingService.cs` →
   [`Recording/Recorder/MeetingRecording.cs`](src/MeetingTranscriber.Recording/Recorder/MeetingRecording.cs),
   which opens an `Audio/Capture/CaptureSession`.
2. **Spool**: blocks are written as they arrive by
   [`Audio/Spool/SpoolWriter.cs`](src/MeetingTranscriber.Audio/Spool/SpoolWriter.cs), so a crash
   loses at most the last block; `Recording/Recovery/` finds and saves what a crash left.
3. **Finish**: [`Recording/Recorder/MeetingRecordings.cs`](src/MeetingTranscriber.Recording/Recorder/MeetingRecordings.cs)
   (`Finish`) writes the two-channel `audio.wav` into the corpus and queues the transcription if the user
   approved its cost beforehand.
4. **Deepgram job**: [`Processing/Jobs/JobRunner.cs`](src/MeetingTranscriber.Processing/Jobs/JobRunner.cs)
   → `TranscriptionJobHandler` → `Intake/TranscriptionService.cs` → `Deepgram/DeepgramTranscription.cs`; the response is kept as
   `deepgram.json` and taken in by `Intake/MeetingIntake.cs`.
5. **Render**: [`Processing/Rendering/MeetingRenderer.cs`](src/MeetingTranscriber.Processing/Rendering/MeetingRenderer.cs)
   groups words into turns (`Domain/Knowledge/Turns.cs`) and writes the transcript artifacts.
6. **Read**: `MeetingDetailViewModel` → `Services/MeetingDetailService.cs` → the repositories in
   `Infrastructure/Meetings/`.

## Command line and MCP

- `meeting-transcriber` ([`Cli/Program.cs`](src/MeetingTranscriber.Cli/Program.cs),
  [`Cli/Cli.cs`](src/MeetingTranscriber.Cli/Cli.cs), System.CommandLine): diagnosis, devices,
  capture, record, recovery, import, render, search, key management. `--help` lists the commands.
- `meeting-transcriber-mcp` ([`Mcp/Program.cs`](src/MeetingTranscriber.Mcp/Program.cs),
  [`Mcp/CorpusServer.cs`](src/MeetingTranscriber.Mcp/CorpusServer.cs)): search, summaries, turns,
  citations, decisions, action items and labels, opened read-only per call.

Both ship inside the MSIX as app execution aliases (`Package.appxmanifest`).

## Invariants worth knowing

- Channel 0 is the loopback, channel 1 the microphone: the channel index Deepgram returns. Two
  channels are sent as `multichannel`, one as `diarize`.
- Speakers are stored as labels (`ch1:speaker_0`, `Domain/Knowledge/SpeakerLabels.cs`), never as
  names; names are assignments on top.
- Instants are UTC milliseconds (`UtcTimestamp`), lengths whole milliseconds (`Duration`).
- `deepgram.json` is paid for: never overwritten or edited. Re-transcribing makes a new version and
  needs explicit cost approval. A job found running after a restart waits for the user
  (`Processing/Jobs/RestartRecovery.cs`) instead of being sent again.
- The corpus never lives in the MSIX package data folder: uninstalling would delete it.
- Stored names (enum values, CHECK constraints, file names) are part of the schema; changing one is
  a migration.

## Licence

Apache 2.0, see [`LICENSE`](LICENSE).
