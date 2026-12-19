# Windows application identity lookup

`WindowIdentityLookup` is registered as a singleton in the existing Infrastructure
composition root. `ReadAsync` moves all optional Windows metadata work to a
worker and returns a snapshot. A consumer must check its own HWND lifetime and
current identity before publishing that snapshot. No live bindings change here.
File version metadata is supplied by the registered `FileMetadataLookup` singleton.
The bounded metadata cache remains follow-on work.

The source boundary belongs to the lookup, is internal, and is replaced by
controlled window/process/package sources in the application tests. Native calls
own their handles, COM references and property variants for one call. COM reads
initialize an MTA or respect an already initialized STA, balancing only their own
successful initialization. Snapshots and diagnostic strings contain no window
title, command line, shortcut text or exception message. The image path is an
internal metadata lookup target; only its leaf enters `AppNameInput`.

The pinned ManagedShell 0.0.379 source revision is
`da2dfa2af5e0d2b6f1b6e225785107bc93df5dce`. Its `ApplicationWindow.AppUserModelID`
caches a window property, `WinFileName` caches a process image path, and
`WinFileDescription` can fall back to the window title after an exception.
`StoreAppHelper.AppList` is an unsynchronized global cache; missing display names
can become package names and resource references can be remapped. These paths
remain available to existing icon behavior, but cannot supply fresh, exact,
privacy-safe naming snapshots. The lookup reads the underlying native metadata
without these caches or the title fallback.

The explicit HWND `System.AppUserModel.ID` wins over process
`GetApplicationUserModelId`, including packaged desktop applications. Process
creation time and a zero-time wait on an owned process handle are checked after
lookup so an exited or replaced process cannot publish the initial snapshot.
Only `WAIT_TIMEOUT` establishes a live process; the undefined live-process exit
time from `GetProcessTimes` is ignored. Failed access leaves metadata
optional; the L1 resolver decides the safe label, including shared-host suppression.

Packaged keys are validated before native lookup. Only the authoritative
Windows Runtime `AppInfo.GetFromAppUserModelId` result is accepted as packaged
metadata, after rechecking its exact ID and family. `DisplayInfo.DisplayName`
comes from the registered application entry and resolves its localized resources;
the AppsFolder display text is ignored. A shortcut's explicit ID alone never
authenticates its text. Unmapped IDs stay opaque. No file execution, custom
manifest parser or package-name fallback is used. The existing target lacks
public WinRT projections (ManagedShell embeds internal ones), so the adapter uses
the stable IInspectable ABI and owns each HSTRING/COM reference. This API was
introduced in Windows 10 2004 (19041); unsupported APIs or stale registrations
produce an optional miss, including on earlier supported Windows variants.

`WindowsIdentitySampleTests.HostedWindowsNativeIdentitySample` runs native
scenarios only in a GitHub-hosted Windows job. It enumerates two genuine registered
package entries, creates hidden windows owned by the test process, sets their
distinct exact IDs and validates metadata. It also checks classic/missing ID,
an insufficient-rights owned process handle, an owned process exiting during
lookup, and a missing registration. Before destroying each HWND it clears the
property to `VT_EMPTY`. TRX output retains stage counts and scenario markers,
without app names, IDs, paths or account data. A non-host invocation explicitly
records that native scenarios did not execute; it is not native evidence. The
hosted test fails if two suitable package entries are unavailable.

Native results are established only by the exact hosted candidate's TRX, not
by cross-compilation or deterministic Linux checks. No desktop shell is launched and no
operator desktop, installed profile or package registration is modified.
An owned hidden `cmd.exe` child exercises exit during lookup and is always reaped.

## Local image metadata

`FileMetadataLookup.ReadAsync` runs its reads on a worker; the window lookup calls
its synchronous worker implementation within its own worker operation. It passes
only the executable leaf, ProductName and FileDescription into L1, together with
the previously verified optional exact AUMID and packaged name. Versions and
paths never enter the naming policy. The returned volume/file ID, length and
last-write time form a revision for subsequent cache work. The window's process
identity is revalidated after the file read.

Pure checks reject relative, UNC, device, traversal, alternate-stream, malformed,
reserved DOS-device, document and shortcut paths before calling an adapter.
The Windows edge queries the DOS drive mapping and accepts only a local
HarddiskVolume device. Redirectors and SUBST aliases are rejected before any
filesystem operation. All later opens use that device root, so a drive-letter
remapping cannot redirect them. No network request, binary execution, shortcut
resolution or document-target resolution is part of this path.

Each directory and the image is first probed without following a reparse point
or recalling offline content. Reparse, offline and recall attributes are rejected.
The edge then acquires actual read-sharing handles, denying write and deletion,
and checks the probe/read file IDs match. Attribute-only access does not establish
this sharing protection. Ancestors stay held while `FileVersionInfo` reads the
held image's normalized volume-GUID path exactly once. File identity/revision is
checked around that query. Missing, locked, inaccessible, malformed or replaced
images yield optional metadata or no fields; they never become error text.
Every acquisition, including partial failure, is disposed in reverse order.

`IImageMetadataSource`/`IImageMetadataLease` are the lookup's internal replacement
boundary. `IImagePathAccess` is consumed only by the Windows adapter to test native
call ordering; it is stateless and holds no resources between calls. Leases live
for one worker read. Controlled tests prove mapped-drive rejection happens before
filesystem calls and held worker operations are released and settled on failure.
The registered `WindowsImageMetadataSource` orchestration also runs entirely
against non-owning synthetic handles in ordinary tests: partial acquisitions,
probe/read identity mismatches, bad canonical paths, resource failures and cleanup
are checked with the hosted native sample excluded. Only the thin P/Invoke and
`FileVersionInfo` edge lives in `WindowsImagePathAccess`; it retains the separate
hosted native gate and the same IL no-launch guard.

`WindowsImageMetadataSampleTests.HostedWindowsFileMetadataSample` creates only
temporary synthetic PE copies and writes their VERSIONINFO resources without
executing them. It requires successful ordinary nested-path reads with distinct
product/description and verified conflicting versions, missing fields, malformed
images, sharing denial, failed partial acquisition, replacement after disposal,
reparse and offline rejection, and cleanup. An IL reference guard scans production
methods and generated closures for process-launch/network calls and unexpected
native imports. A never-executed unsafe probe verifies that this guard detects a
launch reference. These assertions complement native behavior; no live operator
desktop, profile or user files are sampled.

API contracts: [window property store](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shgetpropertystoreforwindow),
[process AUMID](https://learn.microsoft.com/en-us/windows/win32/api/appmodel/nf-appmodel-getapplicationusermodelid),
[AppInfo](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.appinfo).

## Bounded work and publication

UI consumers use the registered `WindowMetadataService` singleton and an owned
`WindowLabelSession`. The low-level lookup APIs remain available for focused
native checks; no layout or binding should invoke or wait for them. The service
admits at most 256 requests/probes and holds at most 128 metadata entries,
including pending work. There is no unbounded queue. When every slot is busy, a
new distinct request receives no metadata and retains a safe placeholder until
the owner's next refresh. Completed entries are evicted in access order; pending
native calls retain their slots until they settle, even if all callers cancel.

Each worker captures current HWND/process identity, process creation time,
file ID/length/write revision and registered package revision before consulting
the cache. Metadata keys contain the exact AUMID, image path/revision, package
revision and UI culture; they contain no window objects or alias revision.
`GetPackagesByPackageFamily` supplies a bounded, sorted set of current-user
package full names as an opaque registration revision. Names are still obtained
only through exact AppInfo lookup. Registration/file/identity is checked again
after metadata work, including same-PID HWND AUMID changes. Culture is applied
within the worker and restored afterward. Missing or unusable metadata expires
after two seconds using L1's validator; a missing package name expires even when
file metadata is present. Unknown package revisions also force short expiration.

The caller owns `ApplicationNameState` and calls `Invalidate()` on its UI thread
before changing a window lifetime or identity. This immediately restores its
safe localized placeholder and advances the generation. The session holds this
state weakly, and queued posts hold a weak session reference. Each refresh,
alias update and final result reserves a new publication ticket; UI delivery
checks both the owner generation and ticket atomically. A reverse-delivered
placeholder cannot overwrite a final result. Property notifications run outside
service, session and state locks. Dispatcher shutdown may discard a post; it
never causes publication on a worker thread. Refresh completion means the
result was queued, not that WPF has painted it.

`UpdateAliases` accepts a newer immutable resolver/revision, resolves retained
metadata immediately without native I/O, and applies the latest resolver when
an outstanding identity request finishes. Equal or older alias revisions are
idempotent. Owners must pass their localized generic resolver at construction.
Actual taskbar bindings and lifetime notifications are wired in L3.

Host `ApplicationStopping` cancels outstanding requests even when shutdown
cannot dispose the host. Session/service disposal invalidates publication and
never waits for blocked native I/O. A native operation already in progress may
finish later, but its lease is released and its abandoned result cannot be
inserted or published. Caller cancellation does not cancel surviving callers
sharing the same key. No window is kept alive by native work or queued posts.

Deterministic tests hold real production request paths behind barriers, verify
all 100 joins before release, and cover reuse, revisions, culture, alias-only
refresh, out-of-order results, reverse UI delivery, weak target collection,
admission limits, missed metadata, cancellation, reentrancy and shutdown without
host disposal. The guarded native samples exercise registration revision lookup
for both genuine package entries, then 100 joined production requests per entry,
counting one native AppInfo read and one FileVersionInfo query with all leases
settled. The native revision adapter remains separate from deterministic cache
and publication files, which keep the ordinary 80% coverage floor.
