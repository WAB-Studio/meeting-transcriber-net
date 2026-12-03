---
name: release
description: Publish a new production version of Meeting Transcriber. Use when the owner says "publish", "release" or "ship a version". Bumps the package version on develop, merges develop into main through a PR, builds the signed MSIX and its .appinstaller into C:\Users\pc\Releases\MeetingTranscriber, and verifies them; the installed app updates itself on its next launch.
user-invocable: true
---

# Release

Every merge to `main` is a release, and this skill is the only way one happens. Stop and tell the
owner at the first step that fails; never skip one, never push to `main`, never force-push.

## 1. Preconditions

```powershell
git fetch origin
git switch develop; git pull --ff-only
git status --porcelain        # must print nothing
git diff origin/main...origin/develop --stat   # must not be empty: something to release
dotnet test MeetingTranscriber.slnx            # must be green
```

## 2. Bump the version on develop

Versions are `Major.Minor.Build.0` in `<Identity Version>` of
`src/MeetingTranscriber.App/Package.appxmanifest`. Bump `Build` (1.0.1.0 → 1.0.2.0); bump
`Major`/`Minor` only when the owner asks. The revision stays 0. Windows only updates to a higher
version, so a bump is what makes the release installable.

Commit on develop as `Release <version>` with the changelog (below) as the body, and push develop.

Changelog: the PRs merged since the last release tag (the first release starts at `902bea5`, the
commit 1.0.1.0 was built from):

```powershell
git log --first-parent --merges --format='- %s: %b' <last tag>..origin/develop
```

## 3. PR develop → main, then merge

```powershell
gh pr create --base main --head develop --title "Release <version>" --body "<changelog>"
gh pr checks --watch           # CI must be green; if red, stop
gh pr merge --merge
git fetch origin
git push origin origin/main:develop   # fast-forward develop onto the merge commit so the two never diverge
git tag v<version> origin/main; git push origin v<version>
```

## 4. Build the signed release

From a clean checkout of the tag (`git switch --detach v<version>`):

```powershell
$dir = 'C:\Users\pc\Releases\MeetingTranscriber'
if (Test-Path "$dir\MeetingTranscriber.App_<version>_x64_Test") { throw 'This version was already published' }
dotnet restore MeetingTranscriber.slnx
dotnet publish src/MeetingTranscriber.App -c Release -p:PublishProfile=release
```

`Properties/PublishProfiles/release.pubxml` holds everything: signing with the CN=pc certificate
(thumbprint there), the timestamp, the output folder and the App Installer settings. Each version
gets its own `MeetingTranscriber.App_<version>_x64_Test` folder beside the earlier ones;
`MeetingTranscriber.App_x64.appinstaller` and `index.html` at the root are rewritten to point at
the newest.

## 5. Verify

```powershell
$signtool = (Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools" -Recurse -Filter signtool.exe |
  Where-Object FullName -match '\\x64\\' | Sort-Object FullName | Select-Object -Last 1).FullName
[xml]$ai = Get-Content "$dir\MeetingTranscriber.App_x64.appinstaller" -Raw
$msix = ([uri]$ai.AppInstaller.MainPackage.Uri).LocalPath
& $signtool verify /pa $msix                                   # "Successfully verified", timestamped
(Get-AuthenticodeSignature $msix).SignerCertificate.Thumbprint  # C9920406C3FA29DA06EB80002ECCDE4C1134DBDA
$ai.AppInstaller.Version                                         # <version>
@($ai.AppInstaller.MainPackage.Uri) + $ai.AppInstaller.Dependencies.Package.Uri |
  ForEach-Object { Test-Path ([uri]$_).LocalPath }               # all True
```

Any mismatch: stop and report; do not hand-edit the generated files.

## 6. Tell the owner

One line: "Version <version> is published; open Meeting Transcriber and it updates itself."
(It checks on every launch and installs a newer version before opening, so the launch that finds it
runs it; a running app is never closed.)

## One time only: the first release

The installed 1.0.1.0 was sideloaded by hand and has no update source yet. After the first release,
ask the owner to close the app and run, once:

```powershell
Add-AppxPackage -AppInstallerFile 'C:\Users\pc\Releases\MeetingTranscriber\MeetingTranscriber.App_x64.appinstaller'
```

(or double-click that file and press Update). Same identity and publisher with a higher version is
an in-place update: app data stays, and the corpus lives outside the package anyway. From then on
Windows follows the `.appinstaller` by itself.

## Rolling back

Downgrades are not enabled (`ForceUpdateFromAnyVersion` is off): the `.appinstaller` would put the
newer version straight back. A rollback is a release: revert the bad change on develop through a
PR, then run this skill; the higher version carries the old code. Earlier version folders stay in
the Releases folder; never delete the one the `.appinstaller` points at.

## Certificate

`CN=pc`, thumbprint `C9920406C3FA29DA06EB80002ECCDE4C1134DBDA` in `Cert:\CurrentUser\My`, expires
2027-09-11. Before then, make a new code-signing certificate with the same subject `CN=pc`, trust
it in `Cert:\LocalMachine\TrustedPeople`, and change the thumbprint in `release.pubxml`.
