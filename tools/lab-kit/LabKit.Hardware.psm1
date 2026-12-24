# What this computer is, and what the kit can do on it. The reading (Read-LabHardware) asks Windows and changes nothing; what it means
# (ConvertTo-LabHardware) and the plan (Get-LabPlan) are worked out from the readings handed in, so a made-up machine tests them.
#
# A reading that failed is not read, never none: a machine whose graphics card could not be read is not a machine without one.
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'LabKit.psm1')
Import-Module (Join-Path $PSScriptRoot 'LabKit.Gate.psm1')

# The makers whose cards the kit measures, by PCI vendor. A picture drawn by anything else is the processor's work or another machine's.
$script:Makers = @{ '10de' = 'NVIDIA'; '1002' = 'AMD'; '1022' = 'AMD'; '8086' = 'Intel' }
$script:Plugs = @{ '0' = 'VGA'; '4' = 'DVI'; '5' = 'HDMI'; '6' = 'embedded'; '10' = 'DisplayPort'; '11' = 'embedded'; '13' = 'embedded'; '15' = 'indirect'; '16' = 'indirect'; '17' = 'indirect'; '18' = 'DisplayPort'
    '2147483648' = 'embedded' }
$script:Plans = @{ '381b4222-f694-41f0-9685-ff5bb260df2e' = 'balanced'; '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c' = 'high performance'
    'a1841308-3541-4fab-bc81-f71556f20b4a' = 'power saver'; 'e9a42b02-d5df-448d-aa00-03f14749eb61' = 'ultimate performance' }
$script:Laptops = 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32
$script:Desktops = 3, 4, 5, 6, 7, 13, 15, 16, 17, 23, 24, 35, 36

# ------------------------------------------------------------------------------------------------------------- asking Windows

# A registry value, or $null where the key or the value is not there; a key that may not be read throws, so it is not read as absent.
function Read-LabRegistry([string] $Key, [string] $Name) {
    $path = "HKLM:\$Key"
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    return (Get-Item -LiteralPath $path -ErrorAction Stop).GetValue($Name, $null)
}

# Every reading of this computer as Windows gives it, or <Only> the ones named. One that fails is $null, and costs no other.
function Read-LabHardware([string[]] $Only = @()) {
    Import-LabNative
    $asks = [ordered]@{
        windows           = { $k = 'SOFTWARE\Microsoft\Windows NT\CurrentVersion'
            @{ edition = Read-LabRegistry $k 'EditionID'; release = Read-LabRegistry $k 'DisplayVersion'; build = Read-LabRegistry $k 'CurrentBuild'; update = Read-LabRegistry $k 'UBR' } }
        chassis           = { @{ types = @(Get-CimInstance -ClassName Win32_SystemEnclosure -ErrorAction Stop | ForEach-Object { $_.ChassisTypes }) } }
        cpu               = { @{ name = Read-LabRegistry 'HARDWARE\DESCRIPTION\System\CentralProcessor\0' 'ProcessorNameString'; threads = [Environment]::ProcessorCount } }
        memory            = { @{ bytes = (Get-CimInstance -ClassName Win32_ComputerSystem -Property TotalPhysicalMemory -ErrorAction Stop).TotalPhysicalMemory } }
        power             = { $p = [LabKit.Machine]::Power(); @{ line = $p[0]; battery = $p[1] } }
        power_plan        = { @{ id = [LabKit.Machine]::Plan() } }
        hags              = { @{ value = Read-LabRegistry 'SYSTEM\CurrentControlSet\Control\GraphicsDrivers' 'HwSchMode' } }
        smart_app_control = { @{ value = Read-LabRegistry 'SYSTEM\CurrentControlSet\Control\CI\Policy' 'VerifiedAndReputablePolicyState' } }
        pending_restart   = { @{ update = Test-Path -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'
                servicing = Test-Path -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending'
                files = @(Read-LabRegistry 'SYSTEM\CurrentControlSet\Control\Session Manager' 'PendingFileRenameOperations' | Where-Object { $_ }).Count -gt 0 } }
        adapters          = { @{ list = @(Get-CimInstance -ClassName Win32_VideoController -ErrorAction Stop | ForEach-Object {
                        @{ name = $_.Name; device = $_.PNPDeviceID; driver = $_.DriverVersion; error = [int] $_.ConfigManagerErrorCode } }) } }
        displays          = { @{ list = @([LabKit.Machine]::Displays() | ForEach-Object {
                        @{ name = $_.Name; x = $_.X; y = $_.Y; width = $_.Width; height = $_.Height; hz = $_.Hz; plug = [long] $_.Plug; mirrored = $_.Mirrored } }) } }
    }
    $raw = @{}
    foreach ($name in $asks.Keys) { if ($Only.Count -and $Only -notcontains $name) { continue }; try { $raw[$name] = & $asks[$name] } catch { $raw[$name] = $null } }
    return $raw
}

# The power as the hardware list has it, read now.
function Read-LabPower { return (ConvertTo-LabHardware (Read-LabHardware @('power')))['power'] }

# The displays as the hardware list has them, read now.
function Read-LabDisplays { return (ConvertTo-LabHardware (Read-LabHardware @('displays')))['displays'] }

# How many windows a PlayMap's outputs have open, or $null where Windows does not say.
function Read-LabPictures([int] $Id) { try { return [LabKit.Machine]::Pictures($Id) } catch [System.ComponentModel.Win32Exception] { return $null } }

# --------------------------------------------------------------------------------------------------------- what the readings mean

# A maker's text as the list keeps it: its two marks spelled out, its spaces single.
function Format-LabName([string] $Text) {
    return (($Text.Replace([string] [char] 0x2122, '(TM)').Replace([string] [char] 0xAE, '(R)')) -replace '\s+', ' ').Trim()
}

function ConvertTo-LabAdapter($Raw) {
    $pci = [regex]::Match([string] $Raw['device'], '(?i)^PCI\\VEN_([0-9a-f]{4})&DEV_([0-9a-f]{4})')
    $vendor = $pci.Groups[1].Value.ToLowerInvariant()
    $name = Format-LabName ([string] $Raw['name'])
    if ($vendor -eq '1414' -or $name -match '(?i)^Microsoft (Basic|Remote)') { return [ordered]@{ kind = 'software'; vendor = 'other'; name = 'A Microsoft software adapter'; vendor_id = $null; device_id = $null; driver = $null } }
    # A card Windows has stopped, or one with another maker's number, is there and is not one the kit can measure.
    if (-not $script:Makers.ContainsKey($vendor) -or [int] $Raw['error'] -ne 0) { return [ordered]@{ kind = 'other'; vendor = 'other'; name = 'Another display adapter'; vendor_id = $null; device_id = $null; driver = $null } }
    return [ordered]@{ kind = 'gpu'; vendor = $script:Makers[$vendor]; name = $name; vendor_id = $vendor; device_id = $pci.Groups[2].Value.ToLowerInvariant(); driver = [string] $Raw['driver'] }
}

# The hardware list from the readings. A reading that failed, or that holds what the list may not keep, is not read.
function ConvertTo-LabHardware($Raw) {
    $mean = [ordered]@{
        windows           = { param($r) if (-not $r['edition']) { throw 'no edition' }
            [ordered]@{ read = $true; edition = [string] $r['edition']; home = ([string] $r['edition']).StartsWith('Core', [StringComparison]::Ordinal); release = [string] $r['release']
                build = "$($r['build']).$($r['update'])".TrimEnd('.') } }
        chassis           = { param($r) $t = @($r['types'])
            if ($t.Count -eq 0) { throw 'no type' }
            $value = 'other'
            if (@($t | Where-Object { $script:Desktops -contains $_ }).Count) { $value = 'desktop' }
            if (@($t | Where-Object { $script:Laptops -contains $_ }).Count) { $value = 'laptop' }
            [ordered]@{ read = $true; value = $value } }
        cpu               = { param($r) if (-not $r['name']) { throw 'no name' }
            [ordered]@{ read = $true; name = Format-LabName ([string] $r['name']); threads = [int] $r['threads'] } }
        memory            = { param($r) if (-not $r['bytes']) { throw 'no size' }
            [ordered]@{ read = $true; gigabytes = [Math]::Round([double] $r['bytes'] / 1GB, 1) } }
        power             = { param($r) $source = switch ([int] $r['line']) { 0 { 'battery' } 1 { 'mains' } default { throw 'Windows does not know' } }
            [ordered]@{ read = $true; source = $source; battery = $(if ([int] $r['battery'] -eq 255) { $null } else { ([int] $r['battery'] -band 128) -eq 0 }) } }
        power_plan        = { param($r) $id = ([string] $r['id']).ToLowerInvariant()
            [ordered]@{ read = $true; value = $(if ($script:Plans.ContainsKey($id)) { $script:Plans[$id] } else { 'other' }) } }
        hags              = { param($r) $value = if ($null -eq $r['value']) { 'not set' } else { switch ([int] $r['value']) { 2 { 'on' } 1 { 'off' } default { throw 'another value' } } }
            [ordered]@{ read = $true; value = $value } }
        smart_app_control = { param($r) $value = if ($null -eq $r['value']) { 'not set' } else { switch ([int] $r['value']) { 0 { 'off' } 1 { 'on' } 2 { 'evaluating' } default { throw 'another value' } } }
            [ordered]@{ read = $true; value = $value } }
        pending_restart   = { param($r) $items = @()
            if ($r['update']) { $items += 'Windows Update' }
            if ($r['servicing']) { $items += 'component servicing' }
            if ($r['files']) { $items += 'files waiting to be replaced' }
            [ordered]@{ read = $true; items = $items } }
        adapters          = { param($r) [ordered]@{ read = $true; items = @($r['list'] | ForEach-Object { ConvertTo-LabAdapter $_ }) } }
        displays          = { param($r) [ordered]@{ read = $true; items = @($r['list'] | ForEach-Object {
                        [ordered]@{ name = [string] $_['name']; x = [int] $_['x']; y = [int] $_['y']; width = [int] $_['width']; height = [int] $_['height']
                            hz = $(if ([double] $_['hz'] -gt 0) { [Math]::Round([double] $_['hz'], 3) } else { $null })
                            connector = $(if ($script:Plugs.ContainsKey([string] $_['plug'])) { $script:Plugs[[string] $_['plug']] } else { 'other' })
                            primary = ([int] $_['x'] -eq 0 -and [int] $_['y'] -eq 0); mirrored = [bool] $_['mirrored'] } }) } }
    }
    $schemas = Get-LabReadingSchema
    $out = [ordered]@{}
    foreach ($name in @($schemas.Keys)) {
        $reading = $null
        if ($null -ne $Raw[$name]) {
            try { $reading = ConvertTo-LabRecord (& $mean[$name] $Raw[$name]) $schemas[$name] $name @() }
            catch { $reading = $null }
        }
        if ($null -eq $reading) {
            $reading = [ordered]@{ read = $false }
            foreach ($field in @($schemas[$name].Keys)) { if ($field -ne 'read') { $reading[$field] = $(if ($schemas[$name][$field] -is [array]) { , @() } else { $null }) } }
        }
        $out[$name] = $reading
    }
    return $out
}

# ------------------------------------------------------------------------------------------------------------------- the kit's folder

# What the kit's folder holds beside the scripts, by its name in the plan's words, and which lines need which. The build fills app/.
$script:Parts = [ordered]@{
    playmap    = 'app/PlayMap/PlayMap.exe'
    probe      = 'app/probe/PlayMap.PriorityProbe.exe'
    clips      = 'app/clips'
    bench      = 'app/bench/PlayMap.Bench.Present.exe'
    presentmon = 'app/presentmon/PresentMon.exe'
}
$script:LineParts = @{ K1 = 'playmap', 'probe', 'clips'; K2 = 'playmap', 'probe', 'clips'; K3 = 'bench', 'presentmon'; K4 = 'playmap', 'probe', 'clips', 'presentmon'; K5 = @('presentmon'); L4 = 'bench', 'presentmon' }

# Each part's whole path where it is there, else $null.
function Get-LabParts([string] $Kit) {
    $found = @{}
    foreach ($name in $script:Parts.Keys) {
        $path = $Kit
        foreach ($piece in $script:Parts[$name].Split('/')) { $path = Join-Path $path $piece }
        $there = Test-Path -LiteralPath $path
        if ($there -and $name -eq 'clips') { $there = @(Get-ChildItem -LiteralPath $path -Filter '*.mov').Count -gt 0 }
        $found[$name] = $(if ($there) { $path } else { $null })
    }
    return $found
}

# The programs of the folder with their hashes: which build made the figures.
function Get-LabPrograms($Parts) {
    $files = foreach ($name in @($script:Parts.Keys)) {
        if (-not $Parts[$name]) { continue }
        if ($name -eq 'clips') { Get-ChildItem -LiteralPath $Parts[$name] -Filter '*.mov' | Sort-Object Name } else { Get-Item -LiteralPath $Parts[$name] }
    }
    return @(foreach ($f in @($files)) { if ($null -ne $f) { [ordered]@{ name = $f.Name; sha256 = Get-LabHash $f.FullName } } })
}

# ------------------------------------------------------------------------------------------------------------------- the plan

# '' when this machine has what <Line> needs now, else the reason, the first that a person cannot change before those they can.
function Test-LabNeeds($Line, $Hardware, $Gate, $Parts) {
    if ($Line.Why) { return $Line.Why }
    if (-not $Line.Built) { return New-LabReason 'not-built' }
    $needs = @($Line.Needs)
    if ($needs -contains 'gpu' -or $needs -contains 'rtx') {
        if (-not $Hardware['adapters']['read']) { return New-LabReason 'gpu-not-read' }
        $gpus = @($Hardware['adapters']['items'] | Where-Object { $_['kind'] -eq 'gpu' })
        if ($gpus.Count -eq 0) { return New-LabReason 'no-gpu' }
        if ($needs -contains 'rtx' -and @($gpus | Where-Object { $_['vendor'] -eq 'NVIDIA' -and $_['name'] -match '\bRTX\b' }).Count -eq 0) { return New-LabReason 'no-rtx' }
    }
    if ($needs -contains 'programs') {
        foreach ($part in @($script:LineParts[$Line.Id])) { if (-not $Parts[$part]) { return New-LabReason 'no-program' @{ program = $part } } }
    }
    if ($needs -contains 'mains') {
        if (-not $Hardware['power']['read']) { return New-LabReason 'power-not-read' }
        if ($Hardware['power']['source'] -ne 'mains') { return New-LabReason 'on-battery' }
    }
    if ($needs -contains 'no-show-app') { return Test-LabMayRun $Gate 'none' }
    if ($needs -contains 'playmap-open') {
        $why = Test-LabMayRun $Gate 'idle'
        if ($why) { return $why }
        if (@($Gate.Engines).Count -ne 1) { return New-LabReason 'playmap-not-open' }
    }
    return ''
}

# Every line of the table with '' or the reason it will not run.
function Get-LabPlan($Table, $Hardware, $Gate, $Parts) {
    return @(foreach ($line in $Table) { @{ Line = $line; Reason = Test-LabNeeds $line $Hardware $Gate $Parts } })
}

Export-ModuleMember -Function '*-Lab*'
