#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Low','High')][string]$Scale,
    [Parameter(Mandatory)][ValidateSet('Create','Verify')][string]$Phase,
    [Parameter(Mandatory)][string]$TrustedRepository,
    [Parameter(Mandatory)][string]$ReviewedHeadSha,
    [Parameter(Mandatory)][int]$ApprovedPullRequest,
    [Parameter(Mandatory)][string]$ApprovedHeadRef,
    [Parameter(Mandatory)][string]$ApprovedBaseRef,
    [switch]$ReviewedSystemTest,
    [string]$OutputDirectory,
    [string]$ComponentHost,
    [string]$BeforeBin,
    [string]$AfterBin,
    [ValidateSet('cold','stable')][string]$ComponentLoadMode = 'cold',
    [switch]$IncludeCandidateCold,
    [switch]$DisplayTransitions,
    [switch]$RecoveryScenarios,
    [string]$RecoveryFixture,
    [switch]$SettingsUpdates,
    [switch]$TaskbarNames,
    [string]$ReviewedSourceTree,
    [string]$Installer
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'HostedDesktop.Contract.psm1') -Force
$componentScenarios = @(Get-HostedComponentScenarios $ComponentLoadMode -IncludeCandidateCold:$IncludeCandidateCold -HasComponentHost:([bool]$ComponentHost))
# This check precedes native calls, Settings, markers, captures and profile changes.
if (-not $ReviewedSystemTest -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'System actions require explicit review and an ephemeral GitHub-hosted Windows job.'
}
if (-not (Get-Command git -ErrorAction SilentlyContinue) -or -not (Test-Path -LiteralPath $env:GITHUB_EVENT_PATH -PathType Leaf)) { throw 'Hosted job tools or event payload missing.' }
try { $event = Get-Content -LiteralPath $env:GITHUB_EVENT_PATH -Raw | ConvertFrom-Json } catch { throw 'Invalid hosted event payload.' }
$head = & git -C $env:GITHUB_WORKSPACE rev-parse HEAD
if ($LASTEXITCODE) { throw 'Cannot verify checked-out head.' }
$context = @{
    Windows = ([Environment]::OSVersion.Platform -eq 'Win32NT'); Actions = $env:GITHUB_ACTIONS
    RunnerEnvironment = $env:RUNNER_ENVIRONMENT; RunnerOS = $env:RUNNER_OS; Repository = $env:GITHUB_REPOSITORY
    HeadRepository = $event.pull_request.head.repo.full_name; BaseRepository = $event.pull_request.base.repo.full_name
    PullRequest = $event.pull_request.number; HeadRef = $event.pull_request.head.ref; BaseRef = $event.pull_request.base.ref
    EventName = $env:GITHUB_EVENT_NAME; Draft = $event.pull_request.draft; HeadSha = $event.pull_request.head.sha
    CheckoutSha = $head; RunId = $env:GITHUB_RUN_ID; RunAttempt = $env:GITHUB_RUN_ATTEMPT; Job = $env:GITHUB_JOB
    ImageOS = $env:ImageOS; ImageVersion = $env:ImageVersion
    RunnerArchitecture = $env:RUNNER_ARCH; ProcessArchitecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
    ToolsReady = $true
}
Assert-HostedDesktopContext -Context $context -TrustedRepository $TrustedRepository -ReviewedHeadSha $ReviewedHeadSha -ApprovedPullRequest $ApprovedPullRequest -ApprovedHeadRef $ApprovedHeadRef -ApprovedBaseRef $ApprovedBaseRef -ReviewedSystemTest:$ReviewedSystemTest
if ($TaskbarNames) {
    if ($ReviewedSourceTree -cnotmatch '^[a-f0-9]{40}$') { throw 'Task names mode requires an independently reviewed source tree.' }
    if ($Installer -or $RecoveryScenarios -or $DisplayTransitions -or $SettingsUpdates -or $BeforeBin -or $IncludeCandidateCold -or $ComponentLoadMode -ne 'cold' -or
        -not $ComponentHost -or -not $AfterBin -or -not (Test-Path -LiteralPath $ComponentHost -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $AfterBin 'CairoDesktop.dll') -PathType Leaf)) { throw 'Task names mode requires a compiled host and reviewed candidate binaries only.' }
} elseif ($Installer) {
    if ($RecoveryScenarios -or $DisplayTransitions -or $SettingsUpdates -or $ComponentHost -or $AfterBin -or $BeforeBin -or !(Test-Path -LiteralPath $Installer -PathType Leaf)) { throw 'Installer mode requires only a reviewed installer.' }
} elseif ($RecoveryScenarios) {
    if ($DisplayTransitions -or $SettingsUpdates -or $ComponentHost -or $BeforeBin -or $IncludeCandidateCold -or -not $AfterBin -or
        -not $RecoveryFixture -or -not (Test-Path -LiteralPath $RecoveryFixture -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $AfterBin 'CairoDesktop.exe') -PathType Leaf)) { throw 'Recovery mode requires candidate application and test-only extension only.' }
} elseif ($DisplayTransitions) {
    if ($SettingsUpdates -or $ComponentHost -or $BeforeBin -or $IncludeCandidateCold -or -not $AfterBin -or -not (Test-Path -LiteralPath (Join-Path $AfterBin 'CairoDesktop.exe') -PathType Leaf)) { throw 'Display mode requires candidate application binaries only.' }
} elseif ($SettingsUpdates) {
    if ($IncludeCandidateCold -or $ComponentLoadMode -ne 'cold') { throw 'Settings updates requires cold mode without supplementary scenarios.' }
    if (-not $ComponentHost -or -not $AfterBin -or $BeforeBin -or -not (Test-Path -LiteralPath $ComponentHost -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $AfterBin 'CairoDesktop.dll') -PathType Leaf)) { throw 'Settings mode requires a compiled host and reviewed candidate binaries only.' }
} elseif ($ComponentHost -or $BeforeBin -or $AfterBin) {
    if (-not $ComponentHost -or -not $BeforeBin -or -not $AfterBin -or -not (Test-Path -LiteralPath $ComponentHost -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $BeforeBin 'CairoDesktop.dll') -PathType Leaf) -or -not (Test-Path -LiteralPath (Join-Path $AfterBin 'CairoDesktop.dll') -PathType Leaf)) { throw 'Component mode requires a compiled host and both reviewed production binary directories.' }
}
$winPs = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
if (-not (Test-Path -LiteralPath $winPs -PathType Leaf)) { throw 'Windows PowerShell is required for effective WinRT text measurement.' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $env:GITHUB_WORKSPACE "artifacts/hosted-desktop/$Scale-$Phase" }
$OutputDirectory = Assert-HostedOutputPath -Workspace $env:GITHUB_WORKSPACE -OutputDirectory $OutputDirectory
if (-not ('HostedDesktopNative' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'HostedDesktop.Native.cs') }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms

function Get-DesktopObservation {
    $session = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $bar = [HostedDesktopNative]::FindWindow('Shell_TrayWnd', $null)
    $mode = [HostedDesktopNative]::Current()
    $text = & $winPs -NoProfile -NonInteractive -Command '$ErrorActionPreference="Stop";$ProgressPreference="SilentlyContinue";$ui=[Windows.UI.ViewManagement.UISettings,Windows.UI.ViewManagement,ContentType=WindowsRuntime]::new();[int]($ui.TextScaleFactor*100)'
    if ($LASTEXITCODE -ne 0 -or ($text -join '') -notmatch '^\d+$') { throw 'Effective Windows text scale unavailable.' }
    [pscustomobject]@{
        at = [DateTime]::UtcNow.ToString('o'); width = $mode.w; height = $mode.h
        displayDpi = [HostedDesktopNative]::GetDpiForWindow($bar); textPercent = [int]($text -join '')
        interactive = [Environment]::UserInteractive; nonzeroSession = ($session -gt 0)
        remoteSession = ([HostedDesktopNative]::GetSystemMetrics(0x1000) -ne 0)
        explorer = (@(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session).Count -gt 0)
        shell = ([HostedDesktopNative]::GetShellWindow() -ne [IntPtr]::Zero)
        taskbarVisible = [HostedDesktopNative]::IsWindowVisible($bar); taskbarUnoccluded = [HostedDesktopNative]::TaskbarUnoccluded(); desktopUnoccluded = [HostedDesktopNative]::DesktopUnoccluded(); monitors = [HostedDesktopNative]::GetSystemMetrics(80)
    }
}
function Find-SettingsWindow {
    $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children, [Windows.Automation.Condition]::TrueCondition)
    foreach ($window in $windows) {
        if ($window.Current.Name -ne 'Settings') { continue }
        try { $process = (Get-Process -Id $window.Current.ProcessId -ErrorAction Stop).ProcessName } catch { continue }
        if ($process -in @('SystemSettings','ApplicationFrameHost')) { return $window }
    }
}
function Wait-DesktopObservation([int]$Width, [int]$Height, [int]$Dpi, [int]$TextPercent, [switch]$AllowWindows) {
    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        $reading = Get-DesktopObservation
        try {
            Assert-HostedDesktopObservation $reading -Width $Width -Height $Height -Dpi $Dpi -TextPercent $TextPercent -RequireClearDesktop:(-not $AllowWindows)
            return $reading
        } catch { if ($attempt -eq 4) { throw }; Start-Sleep -Seconds 2 }
    }
}
function Open-SettingsControl([string]$Page, [string]$Id) {
    Start-Process ('ms-settings:' + $Page) -WindowStyle Hidden
    $key = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    for ($i = 0; $i -lt 25; $i++) {
        Start-Sleep -Seconds 1
        $window = Find-SettingsWindow
        if (-not $window) { continue }
        $control = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $key)
        if ($control -and $control.Current.IsEnabled) { return $control }
    }
    throw 'Required supported Windows Settings control unavailable.'
}
function Set-DesktopScale([int]$DisplayPercent, [int]$TextPercent) {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $box = Open-SettingsControl display 'SystemSettings_Display_Scaling_ItemSizeOverride_ComboBox'
    $box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 750
    $window = Find-SettingsWindow
    $choices = $window.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
    $target = @($choices | Where-Object { $_.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem -and $_.Current.Name -match ("^$DisplayPercent\s*%(?:\s*\(Recommended\))?$") })
    if ($target.Count -ne 1) { throw 'Requested supported display percentage is not uniquely available.' }
    $target[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Seconds 3
    $slider = Open-SettingsControl easeofaccess-display 'SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_Slider'
    $range = $slider.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
    if ($TextPercent -lt $range.Current.Minimum -or $TextPercent -gt $range.Current.Maximum) { throw 'Requested text scale outside supported range.' }
    if ($range.Current.Value -ne $TextPercent) {
        $range.SetValue($TextPercent)
        Start-Sleep -Seconds 1
        $key = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_ButtonRemove')
        $apply = (Find-SettingsWindow).FindFirst([Windows.Automation.TreeScope]::Descendants, $key)
        if (-not $apply -or -not $apply.Current.IsEnabled -or $apply.Current.Name -ne 'Apply') { throw 'Text scale Apply control unavailable.' }
        $apply.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    for ($i = 0; $i -lt 12; $i++) {
        Start-Sleep -Seconds 2
        $reading = Get-DesktopObservation
        if ($reading.displayDpi -eq (96 * $DisplayPercent / 100) -and $reading.textPercent -eq $TextPercent) {
            (Find-SettingsWindow).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
            return
        }
    }
    throw 'Effective display or WinRT text scale did not reach the requested values.'
}

$before = Get-DesktopObservation
$width = if ($Scale -eq 'Low') { 1366 } else { 1920 }
$height = if ($Scale -eq 'Low') { 768 } else { 1080 }
$preparedShell = $null
$ownedOutput = $false
try {
    Assert-HostedDesktopObservation $before
    $preparedShell = New-Object -ComObject Shell.Application
    $preparedShell.MinimizeAll()
    $before = Wait-DesktopObservation
    if ($before.displayDpi -ne 96 -or $before.textPercent -ne 100) { throw 'Fresh runner must begin at verified 100% display and text scale.' }
    if ([HostedDesktopNative]::Resolution($width, $height, $true) -ne 0) { throw 'Requested physical resolution is not supported.' }
    New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
    $ownedOutput = $true
}
catch {
    if ($preparedShell) { try { $preparedShell.UndoMinimizeAll() } catch { Write-Warning 'Window restoration failed during preflight cleanup.' } }
    if (-not $ownedOutput -and -not (Test-Path -LiteralPath $OutputDirectory)) { New-Item -ItemType Directory -Path $OutputDirectory | Out-Null; $ownedOutput = $true }
    if ($ownedOutput) { @{status='blocked';before=$before;failure=@{stage='initial-desktop';reason='No unoccluded normal local Explorer desktop or supported initial display'} } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'metadata.json') }
    throw 'Hosted desktop preflight blocked; no display change or screenshot was attempted.'
}
$report = [ordered]@{ status = 'failed'; phase = $Phase; scale = $Scale; before = $before; source = @{ repository = $TrustedRepository; head = $ReviewedHeadSha; run = $context.RunId; attempt = $context.RunAttempt; job = $context.Job }; os = [Environment]::OSVersion.Version.ToString(); architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() }
$resolutionChanged = $false; $scaleChanged = $false
$shell = $preparedShell; $stage = 'marker'
try {
    $marker = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) (Get-HostedMarkerName $context.RunId)
    $report.marker = Write-HostedMarker -Phase $Phase -Path $marker
    $stage = 'resolution'
    $resolutionChanged = $true
    $code = [HostedDesktopNative]::Resolution($width, $height, $false)
    if ($code -ne 0) { throw 'Physical display change failed.' }
    Start-Sleep -Seconds 2
    if ($Scale -eq 'High') { $stage = 'settings-scale'; $scaleChanged = $true; Set-DesktopScale 150 125 }
    $stage = 'effective-measurement'
    $dpi = if ($Scale -eq 'Low') { 96 } else { 144 }
    $textPercent = if ($Scale -eq 'Low') { 100 } else { 125 }
    $after = Wait-DesktopObservation $width $height $dpi $textPercent
    $report.after = $after
    if ($Installer) {
        $stage = 'installer'
        Import-Module (Join-Path $PSScriptRoot 'HostedInstaller.psm1') -Force
        $observeCallback = ${function:Get-DesktopObservation}.GetNewClosure()
        $report.installer = Invoke-HostedInstaller -Installer $Installer -OutputDirectory $OutputDirectory -Scale $Scale -Observe $observeCallback -HostContext $context -Approval @{ TrustedRepository=$TrustedRepository; ReviewedHeadSha=$ReviewedHeadSha; ApprovedPullRequest=$ApprovedPullRequest; ApprovedHeadRef=$ApprovedHeadRef; ApprovedBaseRef=$ApprovedBaseRef; ReviewedSystemTest=[bool]$ReviewedSystemTest }
    }
    if ($RecoveryScenarios) {
        $stage = 'recovery'
        Import-Module (Join-Path $PSScriptRoot 'HostedRecovery.psm1') -Force
        $observeCallback = ${function:Get-DesktopObservation}.GetNewClosure()
        $report.recovery = Invoke-HostedRecovery -AfterBin $AfterBin -Fixture $RecoveryFixture -OutputDirectory $OutputDirectory -Scale $Scale -Observe $observeCallback -HostContext $context -Approval @{ TrustedRepository=$TrustedRepository; ReviewedHeadSha=$ReviewedHeadSha; ApprovedPullRequest=$ApprovedPullRequest; ApprovedHeadRef=$ApprovedHeadRef; ApprovedBaseRef=$ApprovedBaseRef; ReviewedSystemTest=[bool]$ReviewedSystemTest }
    }
    if ($DisplayTransitions) {
        $stage = 'display-transitions'
        Import-Module (Join-Path $PSScriptRoot 'HostedDisplay.psm1') -Force
        $scaleImplementation = ${function:Set-DesktopScale}
        $findImplementation = ${function:Find-SettingsWindow}
        $openImplementation = ${function:Open-SettingsControl}
        $scaleCallback = {
            param($displayPercent,$textPercent)
            ${function:Find-SettingsWindow} = $findImplementation
            ${function:Open-SettingsControl} = $openImplementation
            & $scaleImplementation $displayPercent $textPercent
        }.GetNewClosure()
        $observeCallback = ${function:Get-DesktopObservation}.GetNewClosure()
        $report.display = Invoke-HostedDisplayTransitions -AfterBin $AfterBin -OutputDirectory $OutputDirectory -Scale $Scale -SetScale $scaleCallback -Observe $observeCallback -HostContext $context -Approval @{ TrustedRepository=$TrustedRepository; ReviewedHeadSha=$ReviewedHeadSha; ApprovedPullRequest=$ApprovedPullRequest; ApprovedHeadRef=$ApprovedHeadRef; ApprovedBaseRef=$ApprovedBaseRef; ReviewedSystemTest=[bool]$ReviewedSystemTest }
        # Explorer was restarted; retain a fresh automation object for cleanup.
        $shell = New-Object -ComObject Shell.Application
    }
    if ($ComponentHost) {
        $stage = 'components'
        $report.components = @()
        $selectedScenarios = if ($SettingsUpdates -or $TaskbarNames) { @(@{variant='after';mode='cold'}) } else { $componentScenarios }
        foreach ($scenario in $selectedScenarios) {
            $variant = $scenario.variant; $mode = $scenario.mode
            $binaries = if ($variant -eq 'before') { $BeforeBin } else { $AfterBin }
            $selectedComponents = if ($TaskbarNames) { @('TaskbarNames') } elseif ($SettingsUpdates) { @('SettingsUpdates') } else { @('DesktopIcons','StacksScroller') }
            foreach ($component in $selectedComponents) {
                $componentOutput = Join-Path $OutputDirectory "components/$mode-$variant-$component"
                $arguments = @($ComponentHost,'--reviewed','--trusted-repository',$TrustedRepository,'--reviewed-head',$ReviewedHeadSha,
                    '--approved-pr',"$ApprovedPullRequest",'--approved-head-ref',$ApprovedHeadRef,'--approved-base-ref',$ApprovedBaseRef,
                    '--component',$component,'--variant',$variant,'--binary-directory',$binaries,'--output-directory',$componentOutput,
                    '--expected-dpi',"$dpi",'--resolution',"$width`x$height",'--load-mode',$mode)
                if ($TaskbarNames) { $arguments += @('--reviewed-source-tree', $ReviewedSourceTree) }
                & dotnet @arguments
                if ($LASTEXITCODE -ne 0) { throw 'Controlled component host failed; inspect its bounded diagnostic JSON.' }
                $metadata = Join-Path $componentOutput "$component-$variant-$mode-$width`x$height.json"
                $componentReport = Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json
                if ($componentReport.status -ne 'passed') { throw 'Controlled component outcome failed.' }
                $report.components += @{ variant=$variant; component=$component; loadMode=$mode; metadata=[IO.Path]::GetRelativePath($OutputDirectory,$metadata).Replace('\','/'); sha256=(Get-FileHash -LiteralPath $metadata).Hash }
                Wait-DesktopObservation $width $height $dpi $textPercent | Out-Null
            }
        }
    }
    if (-not $TaskbarNames) {
    $stage = 'clean-appearance'
    Start-Sleep -Seconds 2
    $stage = 'capture'
    $report.captureObservation = Get-DesktopObservation
    Assert-HostedDesktopObservation -Observation $report.captureObservation -Width $width -Height $height -Dpi $dpi -TextPercent $textPercent -RequireClearDesktop
    $name = "explorer-clean-$width`x$height-$($dpi * 100 / 96)-$textPercent.png"
    $oldAwareness = [HostedDesktopNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
    if ($oldAwareness -eq [IntPtr]::Zero) { throw 'Physical-pixel capture awareness unavailable.' }
    try {
        $bitmap = [Drawing.Bitmap]::new($width, $height)
        try {
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            try { $graphics.CopyFromScreen(0, 0, 0, 0, [Drawing.Size]::new($width, $height), [Drawing.CopyPixelOperation]::SourceCopy) }
            finally { $graphics.Dispose() }
            $bitmap.Save((Join-Path $OutputDirectory $name), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $bitmap.Dispose() }
    } finally { [HostedDesktopNative]::SetThreadDpiAwarenessContext($oldAwareness) | Out-Null }
    $report.png = @{ path = $name; sha256 = (Get-FileHash -LiteralPath (Join-Path $OutputDirectory $name)).Hash; width = $width; height = $height; source = 'real CopyFromScreen, no compositing or redaction' }
    } else { $report.captureScope = 'Only verified synthetic task surfaces; no full desktop capture.' }
    $report.status = 'passed'
} catch {
    $report.failure = @{ stage = $stage; type = $_.Exception.GetType().FullName; hresult = $_.Exception.HResult }
} finally {
    $cleanupErrors = [Collections.Generic.List[string]]::new()
    try { if ($shell) { $shell.UndoMinimizeAll() } } catch { $cleanupErrors.Add('windows') }
    try { if ($scaleChanged) { Set-DesktopScale 100 100 } } catch { $cleanupErrors.Add('scale') }
    try {
        if ($resolutionChanged -and [HostedDesktopNative]::Resolution($before.width, $before.height, $false) -ne 0) { throw 'Original resolution restore failed.' }
    } catch { $cleanupErrors.Add('resolution') }
    try {
        $restored = Wait-DesktopObservation $before.width $before.height $before.displayDpi $before.textPercent -AllowWindows
        $report.cleanup = @{ resolution = ($restored.width -eq $before.width -and $restored.height -eq $before.height); display = ($restored.displayDpi -eq $before.displayDpi); text = ($restored.textPercent -eq $before.textPercent); taskbar = $restored.taskbarVisible; unoccluded = $restored.taskbarUnoccluded }
        if ($report.cleanup.Values -contains $false) { throw 'Effective desktop restoration failed.' }
    } catch { $cleanupErrors.Add('verification') }
    if ($cleanupErrors.Count) { $report.status = 'failed'; $report.cleanupFailure = @($cleanupErrors) }
    $report.completedAt = [DateTime]::UtcNow.ToString('o')
    $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'metadata.json')
}
Write-Output ('HostedDesktopEvidence ' + (@{ status = $report.status; phase = $Phase; scale = $Scale; metadata = 'metadata.json' } | ConvertTo-Json -Compress))
if ($report.status -ne 'passed') { throw 'Hosted desktop scenario failed; inspect sanitized metadata.json.' }
