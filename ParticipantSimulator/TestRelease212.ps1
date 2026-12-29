param(
    [string]$Helper = (Join-Path $PSScriptRoot '..\build\v2.12.0.0\Zoom-Phone-Helper.exe'),
    [switch]$TestInput,
    [switch]$IsolatedWindow
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, UIAutomationClient, UIAutomationTypes
$folder = Join-Path $PSScriptRoot '..\build\ParticipantSimulator'
$simulator = Join-Path $folder 'ParticipantSimulator.exe'
$panel = $simulator
if ($IsolatedWindow -and $TestInput) { throw 'The isolated window test is read-only for the release scanner.' }
if (!$IsolatedWindow) {
    if (Get-Process -Name 'Zoom-Phone-Helper' -ErrorAction SilentlyContinue) {
        throw 'Close the regular Helper before testing to avoid simultaneous Autopilot actions.'
    }
    $panel = Join-Path $folder 'Helper-2.12\Zoom.exe'
    if ((Get-FileHash -LiteralPath $panel).Hash -ne (Get-FileHash -LiteralPath $simulator).Hash) {
        throw 'Rebuild the participant simulator before testing.'
    }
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
$panelsField = $scanType.GetField('panels', $instance)
$participantsField = $scanType.GetField('Participants', $instance)
$allowsRename = $scanType.GetProperty('AllowsRename', $instance)
$ownerField = $participant.GetField('Owner', $instance)
$suffixProperty = $participant.GetProperty('Suffix', $instance)
$elementField = $participant.GetField('Element', $instance)
$identity = $core.GetType('ZoomHelper.ZoomAccessibility').GetMethod('Identity', $static)
if ($IsolatedWindow) {
    # Use the release's exact per-window reader without enumerating unrelated meetings.
    $readWindow = $scanType.GetMethod('ReadWindow', $instance)
    $createScan = $scanType.GetConstructors($instance)[0]
    $visible = [Enum]::Parse($core.GetType('ZoomHelper.ZoomWindowPresence', $true), 'Visible')
}
elseif ($scanType.GetProperty('HasParticipantList', $instance).GetValue($read.Invoke($null, $null), $null)) {
    throw 'Another participant list is already open.'
}

function Wait-ReleaseScan([string]$suffixes, [bool]$complete, [int]$expectedRows = 0, [switch]$AtBottom) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($IsolatedWindow) {
            if ($child.HasExited) { throw 'Simulator closed during the test.' }
            $scan = $createScan.Invoke(@($true, $visible))
            [void]$readWindow.Invoke($scan, @($window, $window, $false))
        }
        else { $scan = $read.Invoke($null, $null) }
        $panels = $panelsField.GetValue($scan)
        if ($panels.Count -gt 1 -or ($panels.Count -eq 1 -and !$panels.ContainsKey($window))) {
            throw 'Unexpected participant window.'
        }
        $rows = $participantsField.GetValue($scan)
        $found = foreach ($row in $rows) {
            if ($ownerField.GetValue($row) -ne $child.Id) { throw 'Unexpected process.' }
            $suffixProperty.GetValue($row, $null)
        }
        $allowed = $allowsRename.GetValue($scan, $null)
        $list = if ($panels.Count -eq 1 -and $panels[$window].Count -eq 1) { $panels[$window][0] }
        if ($list -and ($found -join ',') -eq $suffixes -and $allowed -eq $complete -and
            (!$expectedRows -or $list.CachedChildren.Count -eq $expectedRows)) {
            if (!$AtBottom) { return $scan }
            # Verify physical visibility independently of the stale offscreen flag.
            $bounds = $list.CachedChildren[$expectedRows - 1].Cached.BoundingRectangle
            if ($list.CachedChildren[0].Cached.IsOffscreen -and !$bounds.IsEmpty -and
                $bounds.Height -gt 0 -and $bounds.Width -gt 0 -and $list.Cached.BoundingRectangle.Contains($bounds)) {
                return $scan
            }
        }
        Start-Sleep -Milliseconds 180
    } while ($timer.ElapsedMilliseconds -lt 8000)
    $count = if ($list) { $list.CachedChildren.Count } else { 'no unique list' }
    throw "Expected [$suffixes], complete=$complete, rows=$expectedRows, bottom=$AtBottom. Got [$($found -join ',')], complete=$allowed, rows=$count."
}

function Invoke-Scenario([string]$id) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($window)
    if ($child.HasExited -or $root.Current.ProcessId -ne $child.Id) { throw 'Unexpected simulator owner.' }
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Confirm-MissedCallerAfterScroll($beforeScroll) {
    $items = $panelsField.GetValue($beforeScroll)[$window][0].CachedChildren
    $lastId = $identity.Invoke($null, @($items[100]))
    if (!$lastId -or $items[0].Cached.IsOffscreen -or !$items[100].Cached.IsOffscreen -or
        $items[100].Cached.Name -notlike '490000001001,*') {
        throw 'Expected a late caller at row 101 with the list still at the top.'
    }

    Invoke-Scenario 'Jump'
    foreach ($sample in 1, 2) {
        if ($sample -eq 2) { Start-Sleep -Milliseconds 250 }
        $bottom = Wait-ReleaseScan '' $false 101 -AtBottom
        $last = $panelsField.GetValue($bottom)[$window][0].CachedChildren[100]
        if ($identity.Invoke($null, @($last)) -ne $lastId -or $last.Cached.Name -notlike '490000001001,*' -or
            !$last.Cached.IsOffscreen) { throw "Row 101 changed or lost its stale visibility flag on sample $sample." }
    }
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
        $row = $participantsField.GetValue($scan)[0]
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
        $element = $elementField.GetValue($row)
        $original = $identity.Invoke($null, @($element))
        if (!$ids.Invoke($after, @($window, 'Testkontakt')).Contains($original)) { throw 'The target row was not renamed.' }
        Write-Output 'PASS  2.12 renames the synthetic caller and the row identity is preserved.'
        Invoke-Scenario 'Reset'
        $null = Wait-ReleaseScan '9025' $true
    }

    Invoke-Scenario 'Late'
    $before = Wait-ReleaseScan '9025' $true 100
    $first = $participantsField.GetValue($before)[0]
    $firstId = $identity.Invoke($null, @($elementField.GetValue($first)))
    $late = Wait-ReleaseScan '9025' $false 101
    $items = $panelsField.GetValue($late)[$window][0].CachedChildren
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
