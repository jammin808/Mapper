# The built kit run whole on the Windows job's runner, which has no graphics card, and held to what it must do there: every question is
# answered yes from a file, no line may start, and the folder it writes must stand. Then what only a real Windows can say of its programs:
# the present bench refuses a display that is not there and flashes no faster than it is told, PlayMap's windows have the class the kit counts
# them by, and PresentMon's own columns are the ones the kit reads, where it can record.
#   tools/lab-kit/run-in-ci.ps1 -Kit publish/lab-kit -Into lab-kit-run
# It throws at what does not hold. A recording that Windows does not allow, or a runner with nothing to record, is said in the summary and is no
# failure: then PresentMon's columns are not proved.
param([Parameter(Mandatory = $true)] [string] $Kit, [Parameter(Mandatory = $true)] [string] $Into)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
foreach ($module in 'LabKit', 'LabKit.Present', 'LabKit.Folder') { Import-Module (Join-Path $here "$module.psm1") -Force }
$Kit = (Resolve-Path -LiteralPath $Kit).Path
$Into = (New-Item -ItemType Directory -Path $Into).FullName

function Say([string] $Words) {
    Write-Host $Words
    if ($env:GITHUB_STEP_SUMMARY) { [System.IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, "- $Words`n") }
}

# ------------------------------------------------------------------------------------------------------------- the command, whole

$answers = Join-Path $Into 'answers.psd1'
[System.IO.File]::WriteAllText($answers, "@{ show = 'no'; load = 'yes'; present = 'yes'; display = '1'; watch = 'yes' }")
$place = Join-Path $Into 'results'
# As a person starts it: cmd.exe, and in it the PowerShell every Windows has.
& cmd.exe /d /c (Join-Path $Kit 'lab-kit.cmd') -Answers $answers -Out $place
if ($LASTEXITCODE -ne 0) { throw "the lab kit ended with $LASTEXITCODE, not 0" }
$folders = @(Get-ChildItem -LiteralPath $place -Directory | Where-Object { $_.Name -notlike '*-raw-DO-NOT-COMMIT' })
if ($folders.Count -ne 1) { throw "the lab kit wrote $($folders.Count) folders, not one" }
$folder = $folders[0].FullName
$table = Read-LabLines (Join-Path $here 'lines.psd1')
$faults = @(Test-LabNoCard $folder $table)
if ($faults.Count) { throw "the lab kit on a computer with no graphics card: $($faults -join '; ')" }
$manifest = [System.IO.File]::ReadAllText((Join-Path $folder 'manifest.json')) | ConvertFrom-Json
if ($manifest.practice) { throw 'the run is marked practice: it did not read this computer' }

# The folder's own check, in the two PowerShells a Windows computer can have.
foreach ($shell in 'powershell.exe', 'pwsh.exe') {
    # Without this script's own module folders, which are PowerShell 7's: 5.1 cannot load them.
    $kept = $env:PSModulePath
    $env:PSModulePath = $null
    try { & $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $here 'selfcheck.ps1') -Folder $folder }
    finally { $env:PSModulePath = $kept }
    if ($LASTEXITCODE -ne 0) { throw "the finished folder does not stand ($shell)" }
}
Say "the lab kit ran whole with no graphics card: $($manifest.lines.Count) lines NOT RUN, each with its reason, no program started, and its folder stands"

# ------------------------------------------------------------------------------------------------------------------- the bench

$bench = [System.IO.Path]::Combine($Kit, 'app', 'bench', 'PlayMap.Bench.Present.exe')
& $bench --path gl --at 123456,123456,17,19 --seconds 1 --out (Join-Path $Into 'nowhere.csv')
if ($LASTEXITCODE -ne 2) { throw "the present bench ended with $LASTEXITCODE for a display that is not there, not 2" }
if (Test-Path -LiteralPath (Join-Path $Into 'nowhere.csv')) { throw 'the present bench began a record for a display that is not there' }
Say 'the present bench refuses a display that is not there'

# K5 counts PlayMap's outputs by the class of their windows, which this library names.
$glfw = [System.IO.File]::ReadAllBytes([System.IO.Path]::Combine($Kit, 'app', 'PlayMap', 'glfw3.dll'))
if (-not [System.Text.Encoding]::Latin1.GetString($glfw).Contains((@('GLFW30'.ToCharArray()) -join "`0") + "`0`0`0")) { throw 'PlayMap''s windows are not of the class GLFW30' }

# ------------------------------------------------------------------------------------------------------------------- PresentMon

$pin = Get-LabPresentMon
$file = Join-Path $Into 'presentmon.csv'
$told = Get-LabCaptureArguments $manifest.run $file 25 @('--process_name', 'PlayMap.Bench.Present.exe')
# The runner's own account is an administrator, so nobody is asked; and what starts is what was checked, as in a real run.
$capture = Start-LabCapture ([System.IO.Path]::Combine($Kit, 'app', 'presentmon', 'PresentMon.exe')) $told $pin.Sha256 $true
if ($capture.Reason) { throw "PresentMon did not start: $($capture.Reason)" }
try {
    # Its picture is the software renderer's: it only has to present. The display is the first one the kit read, by its place.
    Start-Sleep -Seconds 3
    $shown = @(([System.IO.File]::ReadAllText((Join-Path $folder 'hardware.json')) | ConvertFrom-Json).displays.items)
    $where = if ($shown.Count) { @('--at', "$($shown[0].x),$($shown[0].y),$($shown[0].width),$($shown[0].height)") } else { @('--display', '0') }
    $picture = Start-Process -FilePath $bench -ArgumentList (@('--path', 'd3d12', '--warp', '--seconds', '6', '--flash', '60', '--hz', '60', '--out', "`"$(Join-Path $Into 'picture.csv')`"") + $where) -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $Into 'picture.txt') -RedirectStandardError (Join-Path $Into 'picture-errors.txt')
    [void] $picture.Handle
    if (-not $picture.WaitForExit(60000)) { $picture.Kill(); throw 'the present bench did not end' }
    $picture.WaitForExit()
    if (-not $capture.Process.WaitForExit(60000)) { throw 'PresentMon did not end at its time' }
    $capture.Process.WaitForExit()
}
finally { if (-not $capture.Process.HasExited) { $capture.Process.Kill() } }

# The picture is white once a second, however fast this runner's frames come. Its first frame can be slow to reach the present, so what is
# held here is half a second.
$rows = @(if (Test-Path -LiteralPath (Join-Path $Into 'picture.csv')) { [System.IO.File]::ReadAllLines((Join-Path $Into 'picture.csv')) | Where-Object { $_ -like 'd3d12,*' } | ForEach-Object { , $_.Split(',') } })
$whites = @($rows | Where-Object { $_[2] -eq '1' } | ForEach-Object { [long] $_[3] / [System.Diagnostics.Stopwatch]::Frequency })
for ($n = 1; $n -lt $whites.Count; $n++) { if ($whites[$n] - $whites[$n - 1] -lt 0.5) { throw "the present bench flashed twice in $($whites[$n] - $whites[$n - 1]) seconds" } }
if ($rows.Count -gt 120 -and $whites.Count -lt 2) { throw "the present bench flashed $($whites.Count) times in $($rows.Count) frames" }
Say "the present bench flashed $($whites.Count) times in $($rows.Count) frames, never twice in half a second"

$drew = "the present bench ended with $($picture.ExitCode), PresentMon with $($capture.Process.ExitCode)"
if (-not (Test-Path -LiteralPath $file)) {
    Write-Host "::warning::PresentMon recorded nothing on this runner ($drew): its columns are not proved"
    Say "**not proved**: PresentMon $($pin.Version) recorded nothing on this runner ($drew), so its columns were not compared. The show laptop's first K3 reads them, and says a column that is not there"
}
else {
    $real = [string] @([System.IO.File]::ReadAllLines($file))[0]
    $read = [System.IO.File]::ReadAllText([System.IO.Path]::Combine($here, 'fixture', 'present', 'header.csv')).Trim()
    if ($real -cne $read) { throw "PresentMon $($pin.Version) writes other columns than fixture/present/header.csv has: $real" }
    $frames = Read-LabFrames $file $picture.Id
    if ($frames.Why) { throw "the kit cannot read PresentMon's own record: $($frames.Why)" }
    if (@($frames.Frames | Where-Object { $_.Output -ne 1 }).Count) { throw 'the kit does not know the bench''s one swap chain by its address' }
    Say "PresentMon $($pin.Version) recorded $($frames.Frames.Count) frames of the bench's picture, in the columns the kit reads ($(@($frames.Frames | ForEach-Object { $_.Mode } | Sort-Object -Unique) -join ', '))"
}

# The last program this ran is the bench, which had to end with 2: the step must not end with that.
exit 0
