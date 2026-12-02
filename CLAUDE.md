# meeting-transcriber-net

Native Windows app (WinUI 3, MSIX) that records meetings (loopback + microphone), transcribes them
with Deepgram and keeps them as a local SQLite + files corpus.

## Build

`dotnet build MeetingTranscriber.slnx`

## Branches and releases

- `develop` is development, `main` is production. Work happens on a branch off `develop` and goes
  back through a PR into `develop`; CI (`.github/workflows/ci.yml`) builds and tests every PR.
- Never push to `main`. A release is a PR `develop` → `main`, made only through the `release`
  skill (`.claude/skills/release/SKILL.md`), which bumps the package version, merges, and publishes
  the signed MSIX and its `.appinstaller` on this machine.

## Projects

| Project | Holds |
| --- | --- |
| `App` | WinUI 3: views, view models, UI services, DI composition |
| `Domain` | Entities, value types, pure rules |
| `Infrastructure` | EF Core / SQLite, filesystem, credentials |
| `Processing` | Deepgram, transcript rendering, summaries, job runner |
| `Audio` | WASAPI capture and playback |
| `Recording` | Recording a meeting into the corpus; orchestration across Audio/Infrastructure/Processing |
| `Cli`, `Mcp` | Command-line and MCP front ends over the same services |

## App structure (MVVM, CommunityToolkit.Mvvm)

```
App/
  App.xaml(.cs)        Host + DI registration
  Views/               Windows, pages, user controls, dialogs (XAML + thin code-behind)
  ViewModels/          One per view, named <View>ViewModel; ObservableObject, [ObservableProperty], [RelayCommand]
  Controls/            Reusable custom controls (meters, drop-downs…)
  Services/            UI services behind interfaces (navigation, dialogs, dispatcher…)
  Converters/          XAML value converters
  Styles/              Resource dictionaries
  Strings/<lang>/      Resources.resw: x:Uid in XAML, "Screen_Key".GetLocalized() in code
```

- Views bind with `x:Bind ViewModel.X, Mode=OneWay`. Code-behind only does what cannot be bound
  (focus, animation, accessibility announcements, window interop).
- View models get dependencies by constructor injection and never reference WinUI types.
- Messages between view models go through `IMessenger`.
- Big screens are split into child view models.

## UI conventions

- Management screens are sections of Settings (`SettingsSection`, one item in its left index and one
  panel), opened from the gear in the title bar. Nothing else is added to the shell.
- A transient outcome (done, refused, failed) goes through `INotificationService` and shows in the
  top-right stack; never as a status line on a screen. A screen that could not be read says so where
  its content would be; inside a dialog, the dialog says it.
- A list row keeps its actions in one overflow menu in a fixed right-hand column, so rows line up.

## Code standards

- Shortest code that works. No defensive branches for cases that do not happen in the running app,
  no code reachable only from tests, no unused members, no speculative abstraction.
- Comments where they earn their place: on critical flows (anything that can spend money, lose or
  overwrite a recording, or recover after a crash: the paid `deepgram.json`, job recovery, spool
  recovery, channel mapping, timeline drift) and wherever a short note makes the code faster to
  read (a non-obvious why, a Windows/WASAPI/Deepgram quirk, what a block does when the name cannot
  say it). No comments that restate the code, narrate history or point at docs. No XML doc
  comments.
- Standard .NET naming: types are nouns (`MeetingRepository`, `TranscriptRenderer`), methods are
  verbs. Folders by feature.
- Everything in English.

## Invariants (behaviour, keep them)

- Channel 0 is the loopback, channel 1 is the microphone; that is the channel index Deepgram
  returns. Two channels → `multichannel`, one → `diarize`.
- Speakers are stored as labels (`ch1:speaker_0`), never as names; names are assignments on top.
- Instants are UTC milliseconds, durations whole milliseconds.
- `deepgram.json` is a paid artifact: never overwritten or edited. Re-transcribing creates a new
  version and needs explicit cost approval. A job found running after a restart waits for the user
  instead of being re-sent.
- The corpus never lives in the MSIX package data folder.
- Claude Code (summaries) is optional; nothing else depends on it.
- Tests never touch the network; they read `tests/fixtures/deepgram/`.
