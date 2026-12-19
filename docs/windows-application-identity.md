# Windows application identity lookup

`WindowIdentityLookup` is registered as a singleton in the existing Infrastructure
composition root. `ReadAsync` moves all optional Windows metadata work to a
worker and returns a snapshot. A consumer must check its own HWND lifetime and
current identity before publishing that snapshot. No live bindings change here.
File version metadata and the bounded metadata cache are separate follow-on work.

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

API contracts: [window property store](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shgetpropertystoreforwindow),
[process AUMID](https://learn.microsoft.com/en-us/windows/win32/api/appmodel/nf-appmodel-getapplicationusermodelid),
[AppInfo](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.appinfo).
