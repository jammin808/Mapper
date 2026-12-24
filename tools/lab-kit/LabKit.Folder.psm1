# The kit's own folder, as build.ps1 makes it and a person carries it: what must be in it and what must never be. It is not in the folder:
# build.ps1 holds what it built to it, and run-in-ci.ps1 holds what the folder did on a computer with no graphics card.
Set-StrictMode -Version 2.0

# The kit's scripts and papers, copied from tools/lab-kit and docs/round3/lab.
$script:Scripts = 'lab-kit.cmd', 'lab-kit.ps1', 'lines.psd1', 'LabKit.psm1', 'LabKit.Gate.psm1', 'LabKit.Hardware.psm1', 'LabKit.Node.psm1', 'LabKit.Present.psm1', 'LabKit.Native.cs'
$script:Made = 'KIT.md', 'kit.psd1', 'THIRD-PARTY-NOTICES.md', 'SHA256SUMS', 'app'
# The programs, with the .NET each carries. createdump.exe is .NET's own.
$script:Programs = [ordered]@{ 'app/PlayMap' = 'PlayMap'; 'app/probe' = 'PlayMap.PriorityProbe'; 'app/bench' = 'PlayMap.Bench.Present' }
$script:Exes = @('PlayMap.exe', 'PlayMap.PriorityProbe.exe', 'PlayMap.Bench.Present.exe', 'PresentMon.exe', 'createdump.exe')
# Mesa draws in software: beside a program it would take the graphics card's place and a figure would be the processor's. The Agility SDK
# ships with the installer alone, whose licence page carries its terms.
$script:Barred = @('opengl32.dll', 'libgallium_wgl.dll', 'libglapi.dll', 'D3D12Core.dll', 'd3d12SDKLayers.dll')

function Get-LabScripts { return $script:Scripts }

function Join-LabPlace([string] $Kit, [string] $Place) { return [System.IO.Path]::Combine([string[]] (@($Kit) + $Place.Split('/'))) }

# Does <What>, and again after <Wait> seconds when it fails, <Times> times in all: a network that fails for a moment is no fault of a build.
function Invoke-LabTries([scriptblock] $What, [int] $Times, [int] $Wait) {
    for ($n = 1; ; $n++) {
        try { & $What; return }
        catch { if ($n -ge $Times) { throw } }
        Start-Sleep -Seconds $Wait
    }
}

# What is wrong with the built kit in <Kit>, one sentence each; none when it can be handed on. <Sha256> is the PresentMon it must carry.
function Test-LabBuilt([string] $Kit, [string] $Sha256) {
    $faults = New-Object System.Collections.ArrayList
    $root = (Get-Item -LiteralPath $Kit).FullName
    $files = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force)
    $name = { param($f) $f.FullName.Substring($root.Length + 1).Replace('\', '/') }

    $top = @(Get-ChildItem -LiteralPath $root -Force | ForEach-Object { $_.Name })
    foreach ($n in @($script:Scripts) + $script:Made) { if ($top -cnotcontains $n) { [void] $faults.Add("$n is not there") } }
    foreach ($n in $top) { if ((@($script:Scripts) + $script:Made) -cnotcontains $n) { [void] $faults.Add("$n is not one of the kit's files") } }

    foreach ($f in $files) {
        if ($script:Barred -contains $f.Name) { [void] $faults.Add("$(& $name $f) must not be in the kit") }
        # An exe the kit does not know is refused whatever it is called: FFmpeg's own is a GPL build here, and makes the clips and stays behind.
        elseif ($f.Extension -eq '.exe' -and $script:Exes -notcontains $f.Name) { [void] $faults.Add("$(& $name $f) is not one of the kit's programs") }
    }

    foreach ($place in $script:Programs.Keys) {
        $folder = Join-LabPlace $root $place
        $program = $script:Programs[$place]
        foreach ($n in "$program.exe", "$program.dll", "$program.runtimeconfig.json", 'hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll') {
            if (-not (Test-Path -LiteralPath (Join-Path $folder $n))) { [void] $faults.Add("$place/$n is not there") }
        }
        $config = Join-Path $folder "$program.runtimeconfig.json"
        if (-not (Test-Path -LiteralPath $config)) { continue }
        # A program that carries its .NET says includedFrameworks; one that says framework or frameworks looks for an installed one.
        $options = ([System.IO.File]::ReadAllText($config) | ConvertFrom-Json).runtimeOptions
        $said = @($options.PSObject.Properties | ForEach-Object { $_.Name })
        if ($said -notcontains 'includedFrameworks' -or $said -contains 'framework' -or $said -contains 'frameworks') { [void] $faults.Add("$program needs an installed .NET") }
    }

    $ffmpeg = Join-LabPlace $root 'app/PlayMap/ffmpeg'
    $core = @(if (Test-Path -LiteralPath $ffmpeg) { Get-ChildItem -LiteralPath $ffmpeg -Filter 'avutil-*.dll' })
    if ($core.Count -ne 1) { [void] $faults.Add('app/PlayMap/ffmpeg does not have the one avutil of FFmpeg''s libraries') }
    foreach ($n in 'avcodec', 'avformat', 'swresample') { if (-not (Test-Path -Path (Join-Path $ffmpeg "$n-*.dll"))) { [void] $faults.Add("app/PlayMap/ffmpeg has no $n") } }
    foreach ($f in $core) {
        # FFmpeg's libraries carry the words they were configured with.
        $words = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($f.FullName))
        if ($words.Contains('--enable-gpl') -or $words.Contains('--enable-nonfree')) { [void] $faults.Add('app/PlayMap/ffmpeg is not an LGPL build') }
    }
    foreach ($n in 'LICENSE.txt', 'GPL-3.0.txt') { if (-not (Test-Path -LiteralPath (Join-Path $ffmpeg $n))) { [void] $faults.Add("app/PlayMap/ffmpeg/$n is not there") } }
    if (-not (Test-Path -LiteralPath (Join-LabPlace $root 'app/PlayMap/THIRD-PARTY-NOTICES.md'))) { [void] $faults.Add('app/PlayMap/THIRD-PARTY-NOTICES.md is not there') }

    $clips = Join-LabPlace $root 'app/clips'
    $films = @(if (Test-Path -LiteralPath $clips) { Get-ChildItem -LiteralPath $clips -Force | ForEach-Object { $_.Name } | Sort-Object })
    if (($films -join ' ') -cne 'clip0.mov clip1.mov clip2.mov clip3.mov') { [void] $faults.Add("app/clips has '$($films -join ' ')', not the four clips") }

    $exe = Join-LabPlace $root 'app/presentmon/PresentMon.exe'
    if (-not (Test-Path -LiteralPath $exe)) { [void] $faults.Add('app/presentmon/PresentMon.exe is not there') }
    else {
        if ((Get-LabHash $exe) -cne $Sha256) { [void] $faults.Add('app/presentmon/PresentMon.exe is not the pinned PresentMon') }
        # Start-LabCapture starts it from a folder with nothing else in it, so a kit with more here could run none of its lines.
        $beside = @(Get-ChildItem -LiteralPath (Split-Path -Parent $exe) -Force | ForEach-Object { $_.Name } | Sort-Object) -join ' '
        if ($beside -cne 'LICENSE.txt PresentMon.exe') { [void] $faults.Add("app/presentmon has '$beside', not PresentMon.exe and its LICENSE.txt alone") }
    }
    return $faults.ToArray()
}

# What is wrong with the evidence folder <Folder> of a whole run on a computer with no graphics card, every question answered yes: no line
# may have started, and each line that needs a card says that there is none. <Table> is lines.psd1's.
function Test-LabNoCard([string] $Folder, $Table) {
    $faults = New-Object System.Collections.ArrayList
    $manifest = [System.IO.File]::ReadAllText((Join-Path $Folder 'manifest.json')) | ConvertFrom-Json
    $said = @{}
    foreach ($l in $manifest.lines) { $said[$l.id] = $l }
    foreach ($line in $Table) {
        if (-not $said.ContainsKey($line.Id)) { [void] $faults.Add("$($line.Id) is not in the manifest"); continue }
        $l = $said[$line.Id]
        if ($l.result -cne 'NOT RUN' -or $null -ne $l.started_utc) { [void] $faults.Add("$($line.Id) says $($l.result) on a computer with no graphics card") }
        elseif ($line.Built -and (@($line.Needs) -contains 'gpu' -or @($line.Needs) -contains 'rtx') -and $l.reason -cne (New-LabReason 'no-gpu')) {
            [void] $faults.Add("$($line.Id) says '$($l.reason)', not that there is no graphics card")
        }
    }
    # The programs' own files go in the raw folder, which the kit takes away when nothing wrote in it.
    if (Test-Path -LiteralPath "$Folder-raw-DO-NOT-COMMIT") { [void] $faults.Add('a program was started: there is a raw folder') }
    return $faults.ToArray()
}

# What the bench's flash was, by its own record <Path> of six seconds of a picture that is white once a second, and by its exit <Code>:
# @{ Why; Whites; Frames }, Why '' where it flashed no faster than it was told. A bench that failed, drew nothing or never flashed twice
# shows nothing of its pace, so it does not hold. The first frame can be slow to reach the present, so what is held is half a second.
function Read-LabFlash([string] $Path, [int] $Code) {
    $lines = @(if (Test-Path -LiteralPath $Path) { [System.IO.File]::ReadAllLines($Path) })
    $rows = @($lines | Where-Object { $_ -match '^(d3d12|gl|d3d11|composition),\d' } | ForEach-Object { , $_.Split(',') })
    $clock = [regex]::Match($lines -join "`n", '; QPC frequency ([1-9]\d*) Hz; ')
    $whites = @(if ($clock.Success) { $rows | Where-Object { $_[2] -eq '1' } | ForEach-Object { [long] $_[3] / [double] $clock.Groups[1].Value } })
    $gaps = @(for ($n = 1; $n -lt $whites.Count; $n++) { $whites[$n] - $whites[$n - 1] })
    $why = if ($Code -ne 0) { "the present bench ended with $Code, not 0" }
    elseif ($whites.Count -lt 2) { "the present bench flashed $($whites.Count) times in $($rows.Count) frames, so its pace was not seen" }
    elseif (($gaps | Measure-Object -Minimum).Minimum -lt 0.5) { 'the present bench flashed twice in half a second' }
    else { '' }
    return @{ Why = $why; Whites = $whites.Count; Frames = $rows.Count }
}

Export-ModuleMember -Function '*-Lab*'
