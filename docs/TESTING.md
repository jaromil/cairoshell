# Test Plan-B Windows

From PowerShell 7 on Windows, run `./build.ps1 -Target Verify`. It rebuilds
the x64 application, runs both test suites on .NET 10, checks fresh TRX
reports and enforces [coverage policy](../coverage-policy.json). Use
`-Target Test` to skip the application build. See [Build and run](BUILDING.md)
for tools and output paths.

## New deterministic logic

Give each production change a named regression test. Cover failure cases too.
For example, profile import tests should check which menu the importer picks,
what it saves as a backup and whether a second import preserves local edits.

Add new or extracted deterministic C# files to `newLogic` in
`coverage-policy.json`. Use paths from the repository root with forward slashes.
Keep decisions about sorting, profiles, recovery, displays and shutdown in
small files so you can test them separately from WPF or native calls.

Each registered file must have at least 80% executed source lines on **each**
maintained target. Exactly 80% passes. Branch coverage remains visible in reports;
the initial threshold applies to lines. The checker unions line hits across
suites by source/line, rejects conflicting line inventories, and gives identical
duplicate suite/target reports no additional credit. Conflicting duplicates,
missing targets/reports/scoped files, malformed XML or line values, and empty
coverage fail. Synthetic fixture targets retain partial-failure checks. A passing report cannot
compensate for a failing report.

If `newLogic` is empty, the checker reports `no-new-deterministic-logic`.
It still requires valid coverage reports. Review the file list against the
diff and explain any removal or new exclusion.

WPF rendering and COM/native interop remain outside this initial deterministic
threshold. Generated obj/WPF code is excluded by collector settings. Authored
async and lambda code is included. Extracted decisions from these components
belong in the deterministic scope; exclusions do not excuse regression cases.
Visual, shell lifecycle, display and installer behavior require separate isolated
GitHub-hosted Windows guest scenarios and screenshots at 1366x768 with 100% display and text
scale, and 1920x1080 with 150% display and 125% text scale. Inspect clipping,
ordering, accessible controls, taskbar availability and recovery at both settings.
Unit coverage does not establish guest or desktop usability.

## Folder refresh and ingestion

Run the production-linked refresh benchmark on Windows AMD64 with PowerShell 7.

```powershell
./scripts/Measure-FolderView.ps1
```

The driver builds Release for net10.0-windows and win-x64 with locked dependencies.
Its default fixtures and fresh results live under `artifacts/benchmarks`. Reuse
`-FixtureDirectory` for paired runs and supply a new `-OutputDirectory` each time.
The harness verifies 1,000 and 10,000 real one-byte files with seed 314159 and
repeated UTC timestamps. It performs three warm-ups and 20 measured refreshes
per size. Only `FolderView.DisplayItems.Refresh()` is timed. Fixture creation,
shell enumeration and full reference-order assertions are outside that interval.
Every sample must match the complete newest-first order with its name tie-break.
Content, timestamps, inventory and source enumeration are checked before and after.

Results retain raw samples, median, nearest-rank p95, input and order hashes,
assembly hashes and metadata-reader calls. The p95 is the sorted sample at
one-based index `ceil(0.95*n)`. A completed filesystem refresh reads each distinct
path once through the actual single-query timestamp reader. Comparisons use
captured immutable keys and perform no filesystem or shell lookups. Logical
reader counts do not count the shell library's separate watcher activity.

These workloads answer different questions.

| Workload | Evidence | Limits |
| --- | --- | --- |
| Stable refresh | Twenty timed sorts per size with exact output and read counts | Local fixtures, warm metadata, watchers disabled |
| Async ingestion | Real incremental shell collection additions, allocations and input gaps | Includes enumeration and subscription setup, separate from refresh timing |
| Watcher and lifetime regression | Named tests for real writes, rename, deletion, aliases, reset, cancellation and teardown | Controlled local fixtures |
| Cold visible loading | Real controls attached during asynchronous enumeration, with the original 90-second watchdog | Includes repeated nonvirtualized layout and icon realization |
| Stable visible components | Real controls populated off-tree, then attached for screenshot bounds, order, wheel movement and dispatcher response | A separate workload that does not establish cold-load readiness |

Refresh remains synchronous on its owning dispatcher. Worker property events
coalesce into a dispatcher refresh, and invalidated work is discarded between
lookups. An operating-system metadata query already in progress cannot be
interrupted. A slow or unavailable network path can still block that dispatcher
until the query returns. Local benchmark gains do not establish network-path
latency or replace the component input-response checks.

An internally created asynchronous desktop folder preserves its first visible
item immediately and forwards subsequent initial additions in 33 ms batches.
The shell library's initial empty Reset is preserved. A 250 ms quiet interval
followed by a dispatcher idle barrier ends this policy. Other resets, explicit
refreshes and structural interruptions rebuild the current source and end it.
Ordinary public folder bindings and stacks keep synchronous collection updates.
An initially empty owned desktop holds no timer before its first file arrives.
Its first later addition starts the same one-time policy, so a second rapid
addition can wait for the next batch. Slow enumeration can still start this
policy after a long initial delay.

Run focused regressions and collect their coverage with the following command.
Choose fresh results and build directories for each verification.

```powershell
dotnet test 'Cairo Desktop/Tests/CairoDesktop.FolderView.Tests/CairoDesktop.FolderView.Tests.csproj' `
  -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 `
  --filter FullyQualifiedName~FolderView --collect 'XPlat Code Coverage' `
  --settings coverage.runsettings --logger trx `
  --results-directory artifacts/focused-folder/results `
  --artifacts-path artifacts/focused-folder/build
```

Pass the resulting Cobertura report to `.github/scripts/Test-CoveragePolicy.ps1`
with its project, framework and repository root. The registered snapshot,
timestamp reader, weak property relay and `FolderCollectionView` must each meet
the unchanged 80% floor.
The parent verification still runs `./build.ps1 -Target Verify`.

## Hosted component reproduction

The [regular build](CI.md) runs `.github/scripts/Test-HostedDesktop.ps1` with simulated job and
desktop observations. Its 68 cases make no desktop system calls. Real component
checks require a separately reviewed, same-repository draft job on `windows-2022`.
The helper requires the AMD64 process and runner architecture, the exact approved
PR and branch pair, a pinned reviewed checkout and explicit system-test consent.
It rejects operator desktops, self-hosted runners and unreviewed contexts.
Use read-only repository permission, no secrets and no persisted Git credentials.
See GitHub's [hosted runner description](https://docs.github.com/en/actions/concepts/runners/github-hosted-runners)
and [security guidance](https://docs.github.com/en/actions/reference/security/secure-use).

The operator supplies `CAIRO_BEFORE_BIN` and `CAIRO_AFTER_BIN` from reviewed
production builds. Select the pre-snapshot FolderView source and the candidate
explicitly. Build both with the same supported .NET 10 AMD64 configuration, SDK,
ManagedShell package and embedded `Cairo.xaml` theme. Keep source revisions, selected
Git blobs and per-version DLL hashes with the job evidence. Historical runtime
and architecture profiles must not be restored or built for this comparison.
The source pair must remain fixed throughout both scale jobs.

Build the candidate through `./build.ps1 -Target Build -Profile x64`, prepare the
reviewed reference build, and compile one portable host against the candidate.
The host resolves each supplied production directory in its own process.

```powershell
dotnet build 'Cairo Desktop/Tests/CairoDesktop.ComponentHost/CairoDesktop.ComponentHost.csproj' `
  -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 `
  -p:RestoreLockedMode=true "-p:CairoComponentBin=$env:CAIRO_AFTER_BIN" `
  --artifacts-path artifacts/component-host
$componentHost = Join-Path $env:GITHUB_WORKSPACE 'artifacts/component-host/bin/CairoDesktop.ComponentHost/release_net10.0-windows_win-x64/CairoDesktop.ComponentHost.dll'
pwsh -NoProfile -NonInteractive -STA -File scripts/HostedDesktop.ps1 `
  -Scale Low -Phase Create -ReviewedSystemTest `
  -TrustedRepository '<approved-owner/repository>' `
  -ReviewedHeadSha '<reviewed-40-character-head>' `
  -ApprovedPullRequest <approved-number> `
  -ApprovedHeadRef '<approved-head-branch>' `
  -ApprovedBaseRef '<approved-base-branch>' `
  -ComponentHost $componentHost `
  -BeforeBin $env:CAIRO_BEFORE_BIN -AfterBin $env:CAIRO_AFTER_BIN `
  -ComponentLoadMode stable -IncludeCandidateCold
```

A dependent fresh `windows-2022` job repeats the reviewed setup with `-Scale High
-Phase Verify`. Low requires 1366x768, taskbar DPI 96 and effective WinRT text
100%. High requires 1920x1080, DPI 144 and text 125%. A one-byte run marker created
by Low must be absent in the fresh High machine. The scale wrapper checks a real
unoccluded Explorer desktop before display changes and restores the display,
text scale and window state afterward.

An obstructed preflight provides no component UI evidence. Do not dismiss setup,
privacy or unrelated system dialogs. Retry the blocked job on a fresh runner
within the same GitHub run and keep its reviewed checkout and source pair fixed.
A successful Low/Create result from an earlier attempt of that run remains the
marker reference for High/Verify. Retain both attempt receipts and screenshots.
The marker ID uses the run ID across attempts, and High must verify its absence.
If the run ID or reviewed source changes, repeat Low/Create and High/Verify as a
new pair. An isolated numeric result or an earlier screenshot cannot replace a
missing scenario.

Each scale runs before and after processes for real `DesktopIcons` and
`StacksScroller`, using the embedded `Cairo.xaml` from the supplied application.
Synthetic files live in fresh `RUNNER_TEMP` directories. The host uses ordinary
component constructors, controlled collaborators and disabled commands. It does
not launch Plan-B Windows, register a shell, initialize an updater or use
production credentials. Do not execute this visible host locally.

`-ComponentLoadMode cold` attaches the controls during loading and retains the
full 90-second ready gate. Stable mode pumps the same owning STA until all
1,000 files are present off-tree, then attaches the real controls and applies
the same visible ready predicate with its own 90-second gate. Desktop already
owns its view during this preparation. Stack enumeration starts through the
actual folder getter, and the normal Loaded handler creates its view after
attachment. No Loaded event is synthesized. Record cold and stable outcomes
separately. A stable rendering pass does not convert a failed cold watchdog
into a pass.

`-IncludeCandidateCold` requires stable component mode and runs both candidate
controls visibly from their first additions after the four stable comparisons.
This produces six component receipts per scale in distinct mode directories.
Every receipt records its load mode and retains the same readiness deadline.
The marker identity uses the numeric GitHub run ID and remains unchanged across
attempts of that run. A retried High job checks absence of the exact Low marker.
Attempt numbers remain separate provenance fields.

Only sanitized JSON and real PNG evidence belongs under `artifacts/hosted-desktop`.
Component outputs are in `components/<mode>-<variant>-<component>/`. Metadata filenames
include component, variant and resolution. PNG names also include the scenario.
Captures use direct physical-pixel screen copies with no compositing or redaction.
Each capture waits for distinct composition frames, WPF idle and a successful
DWM flush. Ordered and scrolled images must have different hashes of the actual
control pixels. A stale image fails even when measured element coordinates moved.
They require the intended host window and taskbar to be unoccluded. Inspect both
scales for order, horizontal rows, wrapped desktop layout, labels, clipping and
taskbar access. Check the measured wheel displacement, input turns, refresh gaps
and reload results against the paired reference. Early failures report bounded
stage and exception information without account fields or raw desktop contents.
Never upload fixture directories, event payloads, environment dumps or raw logs.

## Task name surfaces

The guarded component host also accepts `-TaskbarNames` through
`scripts/HostedDesktop.ps1`. This mode requires candidate binaries, a compiled
component host and `-ReviewedSourceTree <reviewed-delivery-tree>`, in addition to
the existing explicit hosted Windows AMD64, draft PR, repository, branch and
pinned head checks. It rejects reference binaries and other scenario modes.
The host verifies a clean checkout and its Git tree after excluding only the
separate verification workflow `.github/workflows/taskbar-names-verify.yml`.
Keep that PR-specific workflow outside the delivery change and review its
independent source-tree pin before running it.

Use separate fresh Low/Create and High/Verify jobs with the existing marker,
effective display/text measurement and restoration checks. This scenario uses
the production task list, buttons, grouped navigation and thumbnail captions
with synthetic windows and aliases. The real asynchronous Windows metadata
service runs behind a controlled UI-publication barrier. A deliberately unsafe
binding must first be detected by both the WPF and real UI Automation probes;
its diagnostic retains only the canary kinds. Candidate checks cover grouping,
labels off, category transitions, duplicate applications, title churn, identity
refresh, monitor/orphan simulation, closure, rebinding, keyboard focus, disabled
actions, theme changes and native selection of the intended synthetic HWND.

Only contained, unobstructed synthetic task surfaces are captured as
`taskbar-names-Low.png` and `taskbar-names-High.png`, with corresponding `.uia.json`
files and per-scenario assertions. This mode does not produce the older full
Explorer desktop capture. Review both crops for clipping, order, localized
labels, keyboard focus and usable navigation. Live preview privacy is a separate
scenario; safe captions do not establish pixel redaction. No appbar, shell task
enumeration, updater, installation or production profile is started by this host.

## Build and coverage failure contracts

Run these checks locally and in CI to confirm that broken inputs fail the build.

```powershell
./.github/scripts/Test-Build.ps1
./.github/scripts/Test-CoveragePolicyFixtures.ps1
./.github/scripts/Test-RuntimeMatrix.ps1
```

The fixtures cover passing and exactly-80% files, uncovered logic, partial target
failure, empty/missing/malformed reports, duplicate reports, conflicting duplicates
and inventories, complementary suite hits with a shared line, missing scoped
sources, valid empty policy scope, and required nonempty merged outputs.
Shipping matrix fixtures also validate the x64 profile, native input selection
and every maintained SDK lock. Negative cases check missing and extra profiles,
wrong platform and RID, missing locks and retired target groups. Build fixtures
reject x86 and ARM64 profile parameters before any dotnet invocation.

## Display state regressions

Run `Cairo Desktop/Tests/Cairo Desktop.Tests/Cairo Desktop.Tests.csproj` in Release,
net10.0-windows, x64, win-x64 with `--filter FullyQualifiedName~WindowManager`
and the same coverage collector, settings, TRX and fresh artifacts directories
as the focused example above. Twelve named facts exercise throw/retry, nested
reasons, pending reasons after failure, repeated setup-state entry failure, partial multi-service retry, identical
and reordered topology, zero screens, primary swap, mixed DPI bounds and cache
compatibility. `DisplayChangeState.cs` is registered at the unchanged 80% floor.
DPI-only notifications still refresh windows when physical bounds are identical.
These synthetic checks do not prove monitor transitions or usable desktop bars;
the L9 hosted display scenarios remain a separate required gate. RDP is deferred.

## Hosted display transitions

Use the reviewed candidate application build with `scripts/HostedDesktop.ps1
-DisplayTransitions -AfterBin $env:CAIRO_AFTER_BIN` and all existing explicit
repository, pinned head, approved draft PR and branch arguments. Do not pass a
component host or reference binaries. Run Low/Create then High/Verify in separate
fresh `windows-2022` AMD64 jobs in the same run; the existing marker proves the
second job did not reuse the first machine. The opt-in is rejected before native
actions on operator desktops and non-hosted jobs. No shell registration, updater,
installation, production profile or RDP test is performed.

Each job starts the actual `CairoDesktop.exe --NoShell true` with a fresh disposable
development profile: first-run tour, desktop, notification tray and menu shadow
off; normal primary MenuBar and Taskbar enabled. A single process remains alive
through 1366x768 at 96 DPI / 100% text and 1920x1080 at 144 DPI / 125% text, then
returns to the job's initial pair. Scale is lowered before shrinking resolution.
The next scenario stops only the verified Windows Explorer process in the current
disposable session and checks replacement shell recovery with the same Plan-B Windows process ID.
Cleanup stops only the process started by the test, restores Explorer visibility, display and
text scale, and removes only the two profile directories created by this run.
Preexisting profile directories cause rejection. Failures retain bounded stage,
line, numeric window/command counts, HWND DPI, geometry and work-area diagnostics
in `display-transitions.json`; cleanup failures keep the result failed.

Paired direct physical screenshots are named `MenuBar-<scenario>-<resolution>-<dpi>.png`
and `Taskbar-<scenario>-<resolution>-<dpi>.png`, before and after DPI change and
Explorer restart, with an additional DPI-return pair. Metadata retains hashes,
process identity, enabled onscreen UI Automation commands, command-center
occlusion checks, exact bar counts, screen containment and reserved work area.
Inspect each pair for clipping, accessible menu/task-list controls, placement,
ordering and stranded windows. Automated numeric checks supplement that image
review; guard fixtures do not establish desktop behavior.

`GetDisplayConfigBufferSizes` records active/all-path buffer capacity estimates,
not an enumerated connector inventory. A one-screen guest cannot prove docking,
physical monitor disconnect/reconnect, mixed-DPI multi-monitor movement or primary
swap. Physical docking and monitor disconnect or reconnect remain
**unverified**. Live DPI changes and Explorer restart remain required at both
scale pairs. The automatic procedure records docking and reconnect as **unavailable**
without a controllable physical fixture; it never relabels resolution changes as
those scenarios. If a hosted environment exposes an actual controllable dock or
connector, retain its device/path inventory, perform a genuine disconnect and
reconnect in the same process, and collect the same paired component captures
at both scale pairs. Verify one expected bar per enabled screen, restored work
areas and no strays. That procedure requires a reviewed extension for that
fixture; do not install virtual display devices or claim simulated transitions.
RDP support and testing remain deferred. A `passed-with-unavailable-scenarios`
receipt covers only its listed live DPI and Explorer scenarios.

## Historical measured baseline

Local Release measurements on 2026-12-16, SDK 10.0.401, preserve 10 folder
cases and two parser cases per framework: 24 executed, zero failures or skips.
Coverage merges both suites by source within each framework. Those historical framework totals are independent. Running identical source on
two frameworks earned no extra lines.

| Production scope | Target | Lines | Branches |
| --- | --- | --- | --- |
| CairoDesktop.Common | net480 | 100/7166 (1.40%) | 71/671 (10.58%) |
| CairoDesktop.Common | net10.0-windows | 100/7166 (1.40%) | 71/671 (10.58%) |
| FolderView.cs | net480 | 61/78 (78.21%) | 45/60 (75.00%) |
| FolderView.cs | net10.0-windows | 61/78 (78.21%) | 45/60 (75.00%) |

These numbers cover only the listed code. Raw reports name
`CairoDesktop.Interop` but contain no classes for it. Tests load production Common rather than linked copies. HTML,
raw Cobertura, merged Cobertura, JSON and TRX remain under each unique run.
Failure runs retain generated reports and CI uploads them with `always()`.
