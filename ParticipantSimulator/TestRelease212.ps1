param(
    [string]$Helper = (Join-Path $PSScriptRoot '..\build\v2.12.0.0\Zoom-Phone-Helper.exe'),
    [switch]$TestInput,
    [switch]$IsolatedWindow
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, UIAutomationClient, UIAutomationTypes
$folder = Join-Path $PSScriptRoot '..\build\ParticipantSimulator'
$panel = Join-Path $folder 'Helper-2.12\Zoom.exe'
if ((Get-FileHash -LiteralPath $panel).Hash -ne (Get-FileHash -LiteralPath (Join-Path $folder 'ParticipantSimulator.exe')).Hash) {
    throw 'Rebuild the participant simulator before testing.'
}
if ($IsolatedWindow -and $TestInput) { throw 'The isolated window test is read-only for the release scanner.' }
if (!$IsolatedWindow -and (Get-Process -Name 'Zoom-Phone-Helper' -ErrorAction SilentlyContinue)) {
    throw 'Close the regular Helper before testing to avoid simultaneous Autopilot actions.'
}

# Invoke the exact release scanner without starting its profile picker, update check or Autopilot.
if ((Get-FileHash -LiteralPath $Helper).Hash -ne '7E98D20D2A5A98714A283F08ADAF43EAFA05ADD0BD1136C5951CA94A8FA5AAB9') {
    throw 'Expected the original Zoom Phone Helper v2.12.0.0 release executable.'
}
$launcher = [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($Helper))
$payload = [IO.Compression.GZipStream]::new($launcher.GetManifestResourceStream('ZoomHelper.Payload'),
    [IO.Compression.CompressionMode]::Decompress)
$buffer = [IO.MemoryStream]::new()
try {
    $payload.CopyTo($buffer)
    $core = [Reflection.Assembly]::Load($buffer.ToArray())
}
finally {
    $payload.Dispose()
    $buffer.Dispose()
}
$static = [Reflection.BindingFlags]'Static,NonPublic'
$instance = [Reflection.BindingFlags]'Instance,NonPublic'
$scanType = $core.GetType('ZoomHelper.ZoomParticipantScan', $true)
$read = $scanType.GetMethod('Read', $static)
$participant = $core.GetType('ZoomHelper.ZoomParticipant', $true)
if ($IsolatedWindow) {
    # Use the release's exact per-window reader without enumerating unrelated meetings.
    $panel = Join-Path $folder 'ParticipantSimulator.exe'
    $readWindow = $scanType.GetMethod('ReadWindow', $instance)
    $createScan = $scanType.GetConstructors($instance)[0]
    $visible = [Enum]::Parse($core.GetType('ZoomHelper.ZoomWindowPresence', $true), 'Visible')
}
elseif ($scanType.GetProperty('HasParticipantList', $instance).GetValue($read.Invoke($null, $null), $null)) {
    throw 'Another participant list is already open.'
}

function Wait-ReleaseScan([string]$suffixes, [bool]$complete, [int]$expectedRows = 0) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($IsolatedWindow) {
            if ($child.HasExited) { throw 'Simulator closed during the test.' }
            $scan = $createScan.Invoke(@($true, $visible))
            [void]$readWindow.Invoke($scan, @($window, $window, $false))
        }
        else { $scan = $read.Invoke($null, $null) }
        $panels = $scanType.GetField('panels', $instance).GetValue($scan)
        if ($panels.Count -gt 1 -or ($panels.Count -eq 1 -and !$panels.ContainsKey($window))) {
            throw 'Unexpected participant window.'
        }
        $rows = $scanType.GetField('Participants', $instance).GetValue($scan)
        $found = foreach ($row in $rows) {
            if ($participant.GetField('Owner', $instance).GetValue($row) -ne $child.Id) { throw 'Unexpected process.' }
            $participant.GetProperty('Suffix', $instance).GetValue($row, $null)
        }
        if ($panels.Count -eq 1 -and ($found -join ',') -eq $suffixes -and
            $scanType.GetProperty('AllowsRename', $instance).GetValue($scan, $null) -eq $complete) {
            # Inspect the same UIA snapshot the release used. A missing row and a skipped row are different failures.
            if (!$expectedRows -or $panels[$window][0].CachedChildren.Count -eq $expectedRows) { return $scan }
        }
        Start-Sleep -Milliseconds 180
    } while ($timer.ElapsedMilliseconds -lt 8000)
    throw "Expected suffixes [$suffixes] and AllowsRename=$complete with $expectedRows rows. Found [$($found -join ',')]."
}

function Invoke-Scenario([string]$id) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($window)
    if ($child.HasExited -or $root.Current.ProcessId -ne $child.Id) { throw 'Unexpected simulator owner.' }
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Confirm-MissedCallerAfterScroll($beforeScroll) {
    $items = $scanType.GetField('panels', $instance).GetValue($beforeScroll)[$window][0].CachedChildren
    $lastId = $identity.Invoke($null, @($items[100]))
    if (!$lastId -or $items[0].Cached.IsOffscreen -or !$items[100].Cached.IsOffscreen -or
        $items[100].Cached.Name -notlike '490000001001,*') {
        throw 'Expected a late caller at row 101 with the list still at the top.'
    }

    Invoke-Scenario 'Jump'
    # Check the actual position independently of the simulated stale IsOffscreen flag.
    # With no initial caller, an empty result alone would also pass before the scroll.
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $inView = $false
    do {
        if ($inView) { Start-Sleep -Seconds 1 }
        else { Start-Sleep -Milliseconds 100 }
        $bottom = Wait-ReleaseScan '' $false 101
        $list = $scanType.GetField('panels', $instance).GetValue($bottom)[$window][0]
        $last = $list.CachedChildren[100]
        $bounds = $last.Cached.BoundingRectangle
        if ($list.CachedChildren[0].Cached.IsOffscreen -and !$bounds.IsEmpty -and
            $bounds.Height -gt 0 -and $bounds.Width -gt 0 -and $list.Cached.BoundingRectangle.Contains($bounds)) {
            if ($identity.Invoke($null, @($last)) -ne $lastId -or $last.Cached.Name -notlike '490000001001,*' -or
                !$last.Cached.IsOffscreen) { throw 'The late row changed or lost its stale visibility flag.' }
            if ($inView) { return }
            $inView = $true
        }
        elseif ($inView) { throw 'The last row moved before the follow-up scan.' }
    } while ($timer.ElapsedMilliseconds -lt 5000)
    throw 'The last caller did not move into the list viewport.'
}

$arguments = if ($IsolatedWindow) { '--isolated' } else { '' }
$child = [Diagnostics.Process]::Start([IO.Path]::GetFullPath($panel), $arguments)
try {
    if (!$child.WaitForInputIdle(8000)) { throw 'Simulator did not start.' }
    $startup = [Diagnostics.Stopwatch]::StartNew()
    do {
        $child.Refresh()
        $window = $child.MainWindowHandle
        if ($window -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 50
    } while ($startup.ElapsedMilliseconds -lt 5000)
    if ($window -eq [IntPtr]::Zero) { throw 'Missing simulator window.' }
    $scan = Wait-ReleaseScan '9025' $true
    if ($IsolatedWindow) { Write-Output 'PASS  The 2.12 window reader recognizes the isolated list and its caller.' }
    else { Write-Output 'PASS  2.12 discovers the simulator and its visible caller.' }

    if ($TestInput) {
        $row = $scanType.GetField('Participants', $instance).GetValue($scan)[0]
        if ($participant.GetProperty('Phone', $instance).GetValue($row, $null) -ne '490000009025') {
            throw 'Unexpected caller.'
        }
        $contact = $core.GetType('ZoomHelper.Contact').GetConstructors($instance)[0].Invoke(@('9025', 'Testkontakt', $null))
        $apply = $core.GetType('ZoomHelper.ZoomParticipantRename').GetMethods($static) |
            Where-Object { $_.Name -eq 'Apply' -and $_.GetParameters().Length -eq 2 }
        $result = $apply.Invoke($null, @($row, $contact))
        $failure = $result.GetType().GetField('Error', $instance).GetValue($result)
        if ($failure) { throw $failure }
        $after = Wait-ReleaseScan '' $true
        $ids = $scanType.GetMethod('DisplayIds', $instance, $null, [type[]]@([IntPtr], [string]), $null)
        $element = $participant.GetField('Element', $instance).GetValue($row)
        $original = $core.GetType('ZoomHelper.ZoomAccessibility').GetMethod('Identity', $static).Invoke($null, @($element))
        if (!$ids.Invoke($after, @($window, 'Testkontakt')).Contains($original)) { throw 'The target row was not renamed.' }
        Write-Output 'PASS  2.12 renames the synthetic caller and the row identity is preserved.'
        Invoke-Scenario 'Reset'
        $null = Wait-ReleaseScan '9025' $true
    }

    Invoke-Scenario 'Late'
    $before = Wait-ReleaseScan '9025' $true 100
    $first = $scanType.GetField('Participants', $instance).GetValue($before)[0]
    $identity = $core.GetType('ZoomHelper.ZoomAccessibility').GetMethod('Identity', $static)
    $firstId = $identity.Invoke($null, @($participant.GetField('Element', $instance).GetValue($first)))
    $late = Wait-ReleaseScan '9025' $false 101
    $items = $scanType.GetField('panels', $instance).GetValue($late)[$window][0].CachedChildren
    if ($items[1].Cached.IsOffscreen -or $identity.Invoke($null, @($items[1])) -ne $firstId) {
        throw 'The original caller did not stay visible.'
    }
    Confirm-MissedCallerAfterScroll $late
    Write-Output 'REPRODUCED  2.12 sees 9025 at the top and misses 1001 both before and after scrolling to row 101.'

    Invoke-Scenario 'Reset'
    Invoke-Scenario 'Leave'
    Invoke-Scenario 'Long'
    $null = Wait-ReleaseScan '' $true 100
    Invoke-Scenario 'Add'
    $late = Wait-ReleaseScan '' $false 101
    Confirm-MissedCallerAfterScroll $late
    Write-Output 'REPRODUCED  With no initial caller, 2.12 reports zero callers even with row 101 in view.'
}
finally {
    if (!$child.HasExited) {
        [void]$child.CloseMainWindow()
        if (!$child.WaitForExit(3500)) { $child.Kill() }
    }
    $child.Dispose()
}
