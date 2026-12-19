# Application name fixtures and binding migration

The pure naming policy lives in `CairoDesktop.Common/AppNameResolution.cs` and
`AppNameText.cs`. It is available through Common to Taskbar and AppGrabber. The
live controls use the legacy bindings listed below. Use the policy and reusable
test inputs when migrating those consumers.

## Reuse the synthetic fixtures

`Cairo Desktop/Tests/Cairo Desktop.Tests/Fixtures/AppNamePrivacyFixtures.cs`
contains immutable synthetic window and shortcut descriptors. Later tests can
reuse the source in either maintained test project. The descriptors hold titles,
process observations, launch targets, arguments and categories outside
`AppNameInput`. Only the explicit naming request enters `AppNameResolver`.

- `SameApplicationWindows()` produces five windows of one process/application,
  with distinct unrelated titles, active and inactive states, and expected `Code`
  labels. Take one, two or all five to exercise grouping transitions.
- `MissingMetadataWindows()` supplies missing process identity, unavailable or
  unsafe metadata, and two exact AUMIDs under one shared host. Missing-process
  observations model input absence. Verify native access failures separately.
- `Shortcuts()` keeps arbitrary shortcut text, private launch targets, command
  arguments and explicit categories separate from expected application labels.
  Naming must preserve these launch actions and category values independently.
- `Canaries` contains distinct tab, path, document, title and version markers,
  including `tab-CANARY`, `C:\Private\Docs\`, `Budget-private-2026.xlsx` and
  `17.4.2`. All data is invented. No fixture reads a profile or captures a screen.
- `FindLeaks()` scans projected strings with ordinal case-insensitive matching
  and returns distinct canary kinds. Pass every relevant text property, including
  tooltips and accessibility names, rather than only visible button text.
  The matcher detects the known markers. Use production resolution to validate
  names and separate checks for preview images.

`AppNamePrivacyTests` verifies that each deliberately unsafe projection is
detected, numeric/localized brands are allowed, and actual resolver output stays
safe. Keep a negative control that projects raw window or shortcut text and
asserts that the matcher detects it. `AppNameResolutionTests`
covers precedence, invalid metadata, aliases, Unicode and fallback behavior.
`BarBehaviorTests` remains unchanged and protects existing layout contracts.

## Legacy consumers to migrate

Paths below are relative to `Cairo Desktop/`. Preserve theme resource names,
explicit category names, file browsing, shortcut launch actions and previews as
separate concepts. A display label must never become an identity/grouping key.

| Producer or consumer | Current source | Required later change |
| --- | --- | --- |
| Group and individual task labels | `CairoDesktop.Taskbar/SupportingClasses/TaskGroup.cs`: `setDisplayValuesApp`, `setDisplayValuesWindow`, title property-change handler | Use a resolved label for store metadata, file metadata and window contexts. Initialize with safe localized generic text. |
| Task button text and tooltip | `CairoDesktop.Taskbar/TaskButton.xaml`: `Title` bindings | Bind to the safe application presentation value in active, inactive, grouped and icon-only states. Hiding text does not protect its tooltip. |
| Overlay tooltip | `CairoDesktop.Taskbar/TaskButton.xaml`: `OverlayIconDescription` | Show text with reliable application provenance. Apply the same rule to accessibility properties. |
| Task-list group text and tooltip | `CairoDesktop.Taskbar/Converters/TaskGroupNameConverter.cs` and `Taskbar.xaml`: `groupNameConverter` | Retain explicit category names in category mode. Use the resolved application presentation value in other modes. |
| Thumbnail heading | `CairoDesktop.Taskbar/TaskThumbnail.xaml`: `Title` | Use safe heading text. Apply preview suppression before capture and verify it separately, because images may contain private content. |
| Packaged and shortcut application records | `CairoDesktop.AppGrabber/ApplicationInfo.cs`: `Name`, `FromStoreApp`, diagnostics | Separate display presentation from persisted launch target and explicitly selected shortcut action. Validate exact packaged metadata rather than exposing raw display strings. |
| Quick Launch tooltip | `CairoDesktop.Taskbar/QuickLaunchButton.xaml`: `Name` | Consume resolved application presentation while preserving the explicit launch action. |
| Programs and search results | `CairoDesktop.MenuBar/ProgramsMenu.xaml`: application `Name` bindings, `ProgramsMenu.xaml.cs`: search/sort | Use safe app presentation for app labels and search suggestions. Preserve user-authored non-app menu and category labels. |
| App Grabber rows and prompts | `CairoDesktop.AppGrabber/AppGrabberUIResources.xaml`: application `Name` rows, `AppGrabberService.cs`: app prompts | Use safe application presentation for app rows/prompts, keeping category `DisplayName` and explicit editing actions distinct. |
| Title-based matching | `CairoDesktop.AppGrabber/QuickLaunchManager.cs`, `AppGrabberTaskCategoryProvider.cs` | Review identity matching independently. A resolved label, or a substring of a live title, must not become authorization, grouping or deduplication identity. |

## Evidence still needed at the surface boundary

Use the fixtures to exercise naming policy. At integration, first demonstrate
that the canary guard catches an unsafe projection. Verify actual initial paint,
loading/error fallback values,
collapsed labels, icon-only layouts, missing/inaccessible metadata, group-size
changes, theme swaps, tooltips and UI Automation. Use synthetic windows at both
required scale pairs. Include live DPI changes and restarted Explorer. Retain
named PNGs and UI Automation output, and run the Windows Verify and hosted
desktop gates. Report preview behavior separately from text privacy.
