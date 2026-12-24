# Makes the lab kit's folder, the one a person carries to a Windows computer: the scripts beside this file and, under app, PlayMap as
# published, the priority probe, the present bench, FFmpeg's LGPL libraries, four made clips and PresentMon. It runs no program it packs, and
# hands on no folder that LabKit.Folder.psm1 finds fault with. The Windows job builds it; a Linux checkout can too. It asks for PowerShell 7.4,
# as installer/notices.ps1 asks for 7; what it makes runs in the 5.1 every Windows has.
#   tools/lab-kit/build.ps1 -PlayMap publish/PlayMap -Ffmpeg <the LGPL build's folder> -Encoder <an ffmpeg program with the hap encoder>
#                           -Out publish/lab-kit [-Run 412] [-Commit <sha>] [-PresentMon <where its exe is kept>]
# -PlayMap is the app published for win-x64 with its own .NET. PresentMon is fetched from its own release when it is not kept
# where it is said to be, is kept there then, and is held to its pin either way.
param(
    [Parameter(Mandatory = $true)] [string] $PlayMap,
    [Parameter(Mandatory = $true)] [string] $Ffmpeg,
    [Parameter(Mandatory = $true)] [string] $Encoder,
    [Parameter(Mandatory = $true)] [string] $Out,
    [string] $Run = '',
    [string] $Commit = '',
    [string] $PresentMon = ''
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$here = $PSScriptRoot
$checkout = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($here, '..', '..'))
foreach ($module in 'LabKit', 'LabKit.Present', 'LabKit.Folder') { Import-Module (Join-Path $here "$module.psm1") -Force }
function In-Checkout([string] $Place) { return [System.IO.Path]::Combine([string[]] (@($checkout) + $Place.Split('/'))) }

$PlayMap = (Resolve-Path -LiteralPath $PlayMap).Path
$Ffmpeg = (Resolve-Path -LiteralPath $Ffmpeg).Path
if (Test-Path -LiteralPath $Out) { throw "$Out is there already: the kit is made in a folder of its own" }
if ($Commit -and $Commit -cnotmatch '^[0-9a-f]{40}$') { throw "'$Commit' is not a commit" }
$kit = (New-Item -ItemType Directory -Path $Out).FullName
$app = Join-Path $kit 'app'
foreach ($n in 'probe', 'bench', 'clips', 'presentmon') { [void] (New-Item -ItemType Directory -Path (Join-Path $app $n)) }
$work = Join-Path ([System.IO.Path]::GetTempPath()) ('lab-kit-build-' + [Guid]::NewGuid().ToString('N'))
[void] (New-Item -ItemType Directory -Path $work)
$stamp = @()
if ($Run) { $stamp += "-p:PlayMapRun=$Run" }
if ($Commit) { $stamp += "-p:PlayMapCommit=$Commit" }

try {
    foreach ($n in Get-LabScripts) { Copy-Item -LiteralPath (Join-Path $here $n) (Join-Path $kit $n) }
    Copy-Item -LiteralPath (In-Checkout 'docs/round3/lab/KIT.md') (Join-Path $kit 'KIT.md')
    Copy-Item -LiteralPath (In-Checkout 'THIRD-PARTY-NOTICES.md') (Join-Path $kit 'THIRD-PARTY-NOTICES.md')

    # PlayMap as it was published, with FFmpeg where its loader looks and the installer puts it. Its own sums do not cover that.
    $player = Join-Path $app 'PlayMap'
    Copy-Item -LiteralPath $PlayMap $player -Recurse
    Remove-Item -LiteralPath (Join-Path $player 'SHA256SUMS') -ErrorAction SilentlyContinue
    $libraries = Join-Path $player 'ffmpeg'
    [void] (New-Item -ItemType Directory -Path $libraries)
    Copy-Item -Path ([System.IO.Path]::Combine($Ffmpeg, 'bin', '*.dll')) $libraries
    Copy-Item -LiteralPath (Join-Path $Ffmpeg 'LICENSE.txt') (Join-Path $libraries 'LICENSE.txt')
    Copy-Item -LiteralPath (In-Checkout 'installer/licenses/GPL-3.0.txt') (Join-Path $libraries 'GPL-3.0.txt')

    # PresentMon from its own release, and never a byte of it in this repository.
    $pin = Get-LabPresentMon
    $got = Join-Path $work 'PresentMon.exe'
    $kept = $PresentMon -and (Test-Path -LiteralPath $PresentMon)
    if ($kept) { Copy-Item -LiteralPath $PresentMon $got }
    else { Invoke-LabTries { Invoke-WebRequest -Uri $pin.Url -OutFile $got -UseBasicParsing -ConnectionTimeoutSeconds 30 -OperationTimeoutSeconds 60 } 3 10 }
    $hash = Get-LabHash $got
    if ($hash -cne $pin.Sha256) { throw "$(if ($kept) { $PresentMon } else { $pin.Url }) is not PresentMon $($pin.Version) ($hash)" }
    if ($PresentMon -and -not $kept) {
        [void] [System.IO.Directory]::CreateDirectory((Split-Path -Parent ([System.IO.Path]::GetFullPath($PresentMon, (Get-Location).ProviderPath))))
        Copy-Item -LiteralPath $got $PresentMon
    }
    Copy-Item -LiteralPath $got ([System.IO.Path]::Combine($app, 'presentmon', 'PresentMon.exe'))
    Copy-Item -LiteralPath (Join-Path $here 'PresentMon-LICENSE.txt') ([System.IO.Path]::Combine($app, 'presentmon', 'LICENSE.txt'))

    # The probe is built from a copy outside the checkout, as its project file asks.
    $probe = Join-Path $work 'priority-probe'
    [void] (New-Item -ItemType Directory -Path $probe)
    Copy-Item -Path (In-Checkout 'tools/priority-probe/*.cs') $probe
    $project = Join-Path $probe 'PlayMap.PriorityProbe.csproj'
    Copy-Item -LiteralPath (In-Checkout 'tools/priority-probe/PlayMap.PriorityProbe.csproj.in') $project
    $bench = In-Checkout 'bench/r3-present/PlayMap.Bench.Present.csproj'
    foreach ($one in @(@($project, 'probe'), @($bench, 'bench'))) {
        $told = @('publish', $one[0], '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', (Join-Path $app $one[1]), '-nologo', '-v', 'q') + $stamp
        if ($one[1] -eq 'probe') { $told += "-p:PlayMapCheckout=$($checkout.TrimEnd('\', '/'))/" }
        & dotnet $told
        if ($LASTEXITCODE -ne 0) { throw "$($one[1]) did not publish ($LASTEXITCODE)" }
    }

    # The drawing libraries' own debug symbols, 100 MB a program, are no use to a person who measures.
    Get-ChildItem -LiteralPath $app -Recurse -File -Filter 'lib*.pdb' | Remove-Item

    # The licences and notices of every package the three programs carry, laid beside PlayMap as its own folder has them.
    $assets = @((Join-Path $probe 'obj'), (Join-Path (Split-Path -Parent $bench) 'obj') | ForEach-Object { Join-Path $_ 'project.assets.json' })
    & (In-Checkout 'installer/notices.ps1') -Folder $player -Assets $assets

    # The clips the priority probe's job plays: HAP Q, 3840 x 2160 at 60 fps, a second each, made here and never fetched. Each has its own hue,
    # since PlayMap keeps two like files as one, and 16 chunks a frame, which is PlayMap's own recipe for that width.
    for ($k = 0; $k -lt 4; $k++) {
        & $Encoder -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=s=3840x2160:r=60:d=1' -vf "hue=h=$($k * 90)" -c:v hap -format hap_q -chunks 16 ([System.IO.Path]::Combine($app, 'clips', "clip$k.mov"))
        if ($LASTEXITCODE -ne 0) { throw "clip $k was not made ($LASTEXITCODE)" }
    }

    $version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $player 'PlayMap.dll')).FileVersion
    [System.IO.File]::WriteAllText((Join-Path $kit 'kit.psd1'), "@{ Version = '$version'; Commit = '$(if ($Commit) { $Commit } else { 'not said' })' }`n")
    & (In-Checkout 'installer/sums.ps1') -Folder $kit

    $faults = @(Test-LabBuilt $kit $pin.Sha256)
    foreach ($f in $faults) { Write-Host "FAULT  $f" }
    if ($faults.Count) { throw "the folder is not one to hand on: $($faults.Count) faults" }
    $files = @(Get-ChildItem -LiteralPath $kit -Recurse -File)
    Write-Host "the lab kit $version, $($files.Count) files, $([Math]::Round(($files | Measure-Object -Property Length -Sum).Sum / 1MB)) MB, in $kit"
}
finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
