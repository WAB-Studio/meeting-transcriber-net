# meeting-transcriber-net

Native Windows app that records meetings, transcribes them with Deepgram and turns them into a
local, queryable corpus. No Python, no WSL, no OBS, no FFmpeg, no backend, no remote database.

## Where the rest lives

| File | Open it when |
| --- | --- |
| `arquitectura.md` | The design as a whole and why it is shaped so; what is decided and not built says so where it stands. |
| `docs/layout.md` | Looking for where something lives, or what a project may reference. |
| `docs/shell.md` | A command by hand did something other than what it looks like it did. |
| `docs/migrations.md` | Adding or editing an EF migration. |
| `docs/packages.md` | Adding, bumping or choosing a NuGet package. |
| `docs/conventions.md` | Naming something the corpus stores, opening a context, or removing a file. |
| `docs/packaging.md` | Building, signing or handing out the MSIX. |
| `docs/corpus.md` | Deciding what gets backed up, what is deletable, what is rebuildable. |
| `docs/process-capture.md` | How channel 0 is captured either way: what Windows gives, and what was probed. |
| `docs/design.md` | Building a screen, or adding a control to one. Its keys are `Olivo.xaml`. |
| `docs/reference-behaviour.md` | Grouping turns, and where .NET departs from the Python system. |
| `docs/ui-probe.md` | Seeing a screen actually run: starting the app, reading its tree, pressing what is on it. |

## Nothing has shipped yet

Nothing has shipped — no build handed to anybody, no corpus anybody keeps — so nothing carries old
data forward: no compatibility path, no fallback, no version check. `docs/migrations.md` says when
this stops being true.

## Build and test

`dotnet restore`, then `dotnet format --verify-no-changes`, `dotnet build --no-restore -warnaserror`
and `dotnet test --no-build`, each on its own line so a failure stops the pass. CI runs those four.
Warnings fail the build in CI only. `dotnet format` has to pass clean.

## ISA

`ISA.md` says what done means, as falsifiable claims; the `isa` skill says how to write, split and
close one. A claim closes on a probe that ran, and `IsaStructureTests` fails if the count disagrees.

## The contract

These invariants are what the rest of the system assumes: breaking one corrupts meetings already
recorded and artifacts already paid for.

- Channel 0 is the loopback, channel 1 is the microphone. The number is the channel index Deepgram
  reports back, not an internal detail, so only `CapturedAudio` turns a channel into a position.
  A channel names a source and never a person: `Speakers.Resolve` settles the user only when the
  microphone caught exactly one speaker, and every other label waits for somebody to say who it is.
- `multichannel` is two channels, `diarize` is one. A profile that disagrees with its audio throws.
- Instants are UTC to the millisecond (`UtcTimestamp`); lengths and timeline offsets are whole
  milliseconds (`Duration`). A bare `DateTime` or `TimeSpan` does not cross into the domain.
- A job moves only through its own methods, and `JobStates` is the table saying where each state
  reaches. The runner starts what `IsDue` says is due, which is never `awaiting_user`: a job that
  a restart found running stops on a person, because a charge that may already have happened is
  not something the app gets to repeat on its own.
- A meeting is not filed under one thing, and neither is a person. It links to nodes of a
  three-level tree and the link carries which way; somebody is named on it as having attended, as
  what it was about, or both; and where they belong is an affiliation with a period, of which they
  have as many as they have. Every one of those names is closed and stored under a CHECK — renaming
  one is a migration — and what they were closed against is the thirteen meetings in
  `arquitectura.md` §5.3, which `ClassificationStoriesTests` stores and finds again.
- A turn, not a provider utterance, is what the `utterances` table stores and what a citation
  anchors on, and `Turns.Group` is the only thing that decides where one ends. What the Python system
  learned about that, and what .NET does differently on purpose, is in `docs/reference-behaviour.md`.
- A speaker is stored as the label `SpeakerLabels.For` builds and never as a person's name. A
  provider numbers speakers within a channel, so the channel is part of the label — `ch1:speaker_0`
  — and only a single track has labels without one. It is the key `speaker_assignments` hangs off,
  so two speakers sharing a label would put somebody's name on another person's words.

## Conventions

- Everything in the repo is English: branch names, commits, PR and issue titles and bodies, and
  every code comment.
- Sources versus rebuildable derivatives is the distinction the whole backup and deletion policy
  hangs off: `docs/corpus.md`, enforced by the `artifacts.origin` CHECK.

## Rules that are not preferences

- Tests never touch the network and never spend Deepgram credits or Claude Code quota. Live tests
  are separate opt-in commands and are not part of `dotnet test`.
- What they read instead is `tests/fixtures/deepgram/`: real responses with every word replaced
  from a closed vocabulary and every timing, confidence and channel number left as sent. A test
  needing a case the set lacks extends the set — never the user's corpus, which no test may depend
  on. `tests/fixtures/deepgram/README.md` says how.
- `deepgram.json` is a paid artifact: never overwritten, and corrections are never written into
  it. Re-transcribing creates a new version and needs explicit cost approval.
- The corpus never lives in the MSIX package data folder — uninstalling wipes it, and the corpus
  holds artifacts that cannot be obtained again.
- Claude Code is an optional dependency. Nothing about recording, transcription, rendering,
  search or recovery may depend on it being installed.
