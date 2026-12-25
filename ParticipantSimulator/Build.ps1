param(
    [switch]$Test,
    [switch]$TestInput
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'src'
$out = Join-Path $root 'build\ParticipantSimulator'
[IO.Directory]::CreateDirectory($out) | Out-Null
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$flags = @('/nologo', '/noconfig', '/nostdlib+', '/optimize+', '/warnaserror+')
$flags += '/win32manifest:' + (Join-Path $src 'app.manifest')
$flags += 'mscorlib', 'System', 'System.Core', 'System.Xaml', 'System.Xml', 'System.Runtime.Serialization',
          'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework',
          'WPF\UIAutomationClient', 'WPF\UIAutomationTypes', 'WPF\UIAutomationProvider' |
    ForEach-Object { '/reference:' + (Join-Path $framework "$_.dll") }

function Get-CatalogArguments([string]$folder) {
    'en.po', 'de.po', 'ru.po', 'uk.po', 'es.po' | ForEach-Object { '/resource:' + (Join-Path $folder $_) + ',' + $_ }
}

$simulator = Join-Path $out 'ParticipantSimulator.exe'
$panel = @('/target:winexe', "/out:$simulator", (Join-Path $src 'Localize.cs'))
$panel += '/resource:' + (Join-Path $src 'Theme.xaml') + ',Theme.xaml'
$panel += Get-CatalogArguments (Join-Path $PSScriptRoot 'locale')
$panel += 'Simulator.cs', 'NativeWindow.cs', 'Participant.cs', 'ParticipantList.cs', 'RenameWindows.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
& $compiler @flags @panel
if ($LASTEXITCODE -ne 0) { throw 'Participant simulator compilation failed.' }

# The released Helper enumerates processes by executable name before it queries UI Automation.
# Keep this test copy in its own folder, separate from the isolated test runner and installed Zoom.
$releasePanel = Join-Path $out 'Helper-2.12\Zoom.exe'
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($releasePanel)) | Out-Null
[IO.File]::Copy($simulator, $releasePanel, $true)

# Build the actual Helper against a filter that only accepts its own simulator child.
$client = @(Join-Path $PSScriptRoot 'SimulatorHelper.cs')
$client += Get-ChildItem -LiteralPath $src -Filter '*.cs' -File |
    Where-Object { $_.Name -notin 'ZoomProcessFilter.cs', 'Launcher.cs' } | ForEach-Object { $_.FullName }
$client += Get-ChildItem -LiteralPath $src -Filter '*.xaml' -File | ForEach-Object { '/resource:' + $_.FullName + ',' + $_.Name }
$client += Get-CatalogArguments $src
$client += '/resource:' + (Join-Path $root 'LICENSE') + ',LICENSE'
$helper = Join-Path $out 'SimulatorHelper.exe'
& $compiler @flags /target:winexe /main:ZoomHelper.SimulatorHelper "/out:$helper" @client
if ($LASTEXITCODE -ne 0) { throw 'Simulator helper compilation failed.' }
Get-Item -LiteralPath $simulator, $releasePanel, $helper | Select-Object Name, Length

if ($Test -or $TestInput) {
    $runner = Join-Path $out 'SimulatorTests.exe'
    $tests = Join-Path $PSScriptRoot 'SimulatorTests.cs'
    & $compiler @flags /target:exe /main:ZoomHelper.SimulatorTests "/out:$runner" @client $tests
    if ($LASTEXITCODE -ne 0) { throw 'Simulator test compilation failed.' }
    if ($TestInput) { & $runner --input } else { & $runner }
    if ($LASTEXITCODE -ne 0) { throw 'Simulator tests failed.' }
}
