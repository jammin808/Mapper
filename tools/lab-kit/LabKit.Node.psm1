# K1 and K2: what PlayMap's own node costs this computer at process class HIGH and at NORMAL, alone and beside a full load, drawing on its own
# graphics card; in K2 with PlayMap's desk attached to it and in front. The legs, the node and their reading are the priority probe's
# (tools/priority-probe), started here one place of its order at a time; this decides whether they answered the question.
#
# A line answers only when every reading of it is whole: it came to its end on mains power, PlayMap drew on a graphics card and still played
# every film at the end, Windows said at work and at the end that it kept the class it was given, and every figure the answer needs is there.
# One that is not whole ends the line, BLOCKED, with no figure from any of it: its rows say how far it came, and no number that was measured.
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'LabKit.psm1')
Import-Module (Join-Path $PSScriptRoot 'LabKit.Gate.psm1')

# The places of the probe's order the two lines take, and the kind each must be: the kit refuses a probe whose order is another. Every
# kind of node leg stands twice, the second time in mirrored order, so what drifts over the minutes falls on both classes. Place 2 is
# the probe's warm-up, which meets what a computer meets the first time it is loaded, and is never counted.
$script:Kinds = @{ 1 = 'baseline'; 2 = 'high-n1:warmup'; 10 = 'node-high'; 11 = 'node-normal'; 12 = 'node-high-load'; 13 = 'node-normal-load'
    21 = 'node-normal-load'; 22 = 'node-high-load'; 23 = 'node-normal'; 24 = 'node-high'; 34 = 'baseline' }
$script:Places = @{ K1 = 1, 2, 10, 11, 12, 13, 21, 22, 23, 24, 34; K2 = 10, 11, 12, 13, 21, 22, 23, 24 }
$script:Seconds = 20
# K2's lead is longer: the desk is opened once the node answers, and has to be connected and in front before the reading begins.
$script:Lead = @{ K1 = 3; K2 = 15 }

# A renderer that is the processor's own work. PlayMap's list (src/PlayMap.Core/Gpu/GpuDevice.cs), and GDI Generic, which it lacks: what
# Windows offers where no maker's OpenGL driver is.
$script:Software = 'llvmpipe', 'softpipe', 'swrast', 'SwiftShader', 'lavapipe', 'Microsoft Basic Render', 'WARP', 'GDI Generic'

function Get-LabPlaces([string] $Id) { return @($script:Places[$Id]) }
function Get-LabPlaceKinds { return $script:Kinds }
function Test-LabSoftware([string] $Renderer) {
    foreach ($name in $script:Software) { if ($Renderer.IndexOf($name, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true } }
    return $false
}

# --------------------------------------------------------------------------------------------------------- reading what the probe wrote

# The probe's own list of its order against the places the kit takes: each place's folder, or $null when one is another kind.
function Read-LabOrder([string[]] $Said) {
    $folders = @{}
    foreach ($line in $Said) {
        $m = [regex]::Match($line, '^(\d+) (\S+) (leg-\S+)\s*$')
        if (-not $m.Success) { continue }
        $place = [int] $m.Groups[1].Value
        if ($script:Kinds.ContainsKey($place)) { if ($m.Groups[2].Value -cne $script:Kinds[$place]) { return $null }; $folders[$place] = $m.Groups[3].Value }
    }
    if ($folders.Count -ne $script:Kinds.Count) { return $null }
    return $folders
}

# The one row of a CSV file as a table, or $null when there is none.
function Read-LabRow([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    $rows = @(Import-Csv -LiteralPath $Path)
    if ($rows.Count -ne 1) { return $null }
    $out = @{}
    foreach ($p in $rows[0].PSObject.Properties) { $out[$p.Name] = $p.Value }
    return $out
}

# A cell as a number, or $null where the cell is not there, is empty or is a dash: never zero for what was not read.
function ConvertTo-LabNumber($Row, [string] $Name) {
    if ($null -eq $Row -or -not $Row.ContainsKey($Name)) { return $null }
    $n = 0.0
    if ([double]::TryParse([string] $Row[$Name], [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref] $n)) { return $n }
    return $null
}

function Get-LabCell($Row, [string] $Name) {
    if ($null -eq $Row -or -not $Row.ContainsKey($Name) -or -not $Row[$Name]) { return $null }
    return [string] $Row[$Name]
}

# A count between the window's two ends, or $null where either was not carried or the count began again between them.
function Get-LabRise($Row, [string] $Name) {
    $from = ConvertTo-LabNumber $Row "${Name}_at_start"
    $to = ConvertTo-LabNumber $Row "${Name}_at_end"
    if ($null -eq $from -or $null -eq $to -or $to -lt $from) { return $null }
    return [long] ($to - $from)
}

# The measures a line's answer is made of. The first two are the node's, so a baseline has none.
$script:Measures = [ordered]@{ node_processors = 'processors'; fps_at_end = 'fps'; beside_missed_per_1000 = 'per 1000'; beside_late_p99_ms = 'ms' }
# What a row still says when its line gives no figure.
$script:Unmeasured = 'place', 'kind', 'counted', 'started_utc', 'class_asked', 'class_at_work', 'class_at_end', 'renderer', 'processors', 'desk_in_front'

# The first measure a row owes the answer and does not have, or ''. Before the probe has read its legs (<Read> false) only the node's are owed.
function Get-LabLack($Row, [bool] $Read) {
    foreach ($measure in $script:Measures.Keys) {
        $beside = $measure.StartsWith('beside_', [StringComparison]::Ordinal)
        $owed = if ($beside) { $Read } else { $Row['kind'] -clike 'node-*' }
        if (-not $owed) { continue }
        if ($null -eq $Row[$measure]) { return $measure }
    }
    return ''
}

# One reading: its row for the evidence and Why it is not whole ('' when it is). <Summary> is the probe's own reading of the leg, $null
# before the probe has read them all.
function Read-LabLeg([string] $Root, [int] $Place, [string] $Folder, $Summary = $null) {
    $kind = $script:Kinds[$Place]
    $warmup = $kind.EndsWith(':warmup', [StringComparison]::Ordinal)
    $at = Join-Path $Root $Folder
    $leg = Read-LabRow (Join-Path $at 'leg.csv')
    $node = Read-LabRow (Join-Path $at 'node.csv')
    $isNode = $kind.StartsWith('node-', [StringComparison]::Ordinal)
    $asked = if (-not $isNode) { $null } elseif ($kind -like 'node-high*') { 'high' } else { 'normal' }
    $row = [ordered]@{ place = $Place; kind = ($kind -split ':')[0]; counted = $false; started_utc = $null; class_asked = $asked }
    $started = Get-LabCell $leg 'started_utc'
    if ($started) { $row['started_utc'] = Format-LabUtc ([DateTime]::Parse($started, [System.Globalization.CultureInfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::RoundtripKind)) }
    foreach ($name in 'class_at_work', 'class_at_end', 'renderer') { $row[$name] = Get-LabCell $node $name }
    $victim = Read-LabRow (Join-Path $at 'victim.csv')
    $row['processors'] = ConvertTo-LabNumber $victim 'processors'
    if ($isNode) {
        $cpu = @((ConvertTo-LabNumber $node 'cpu_ms_at_window_start'), (ConvertTo-LabNumber $node 'cpu_ms_at_window_end'), (ConvertTo-LabNumber $node 'cpu_stamp_start_mono_ns'), (ConvertTo-LabNumber $node 'cpu_stamp_end_mono_ns'))
        if (@($cpu | Where-Object { $null -eq $_ }).Count -eq 0 -and $cpu[3] -gt $cpu[2]) { $row['node_processors'] = ($cpu[1] - $cpu[0]) * 1e6 / ($cpu[3] - $cpu[2]) }
        $row['fps_at_end'] = ConvertTo-LabNumber $node 'fps_at_end'
        # STATE's figure is not a count that grows: the presents that came late in the 10 s before it, so the end's is read by itself.
        $row['output_late_10s'] = ConvertTo-LabNumber $node 'output_dropped_at_end'
        $row['frame_ms_p95'] = ConvertTo-LabNumber $node 'frame_ms_p95_at_end'
        $row['missed_vblanks'] = Get-LabRise $node 'missed_vblanks'
        $row['decoders'] = ConvertTo-LabNumber $node 'decoders_at_end'
        $row['decode_dropped'] = Get-LabRise $node 'decode_dropped'
        $row['decode_late'] = Get-LabRise $node 'decode_late'
        $row['decode_ms_p95'] = ConvertTo-LabNumber $node 'decode_ms_p95_at_end'
    }
    $row['beside_missed_per_1000'] = ConvertTo-LabNumber $Summary 'missed_per_1000'
    $row['beside_late_p99_ms'] = ConvertTo-LabNumber $Summary 'lateness_by_due_p99_ms'
    $row['beside_late_max_ms'] = ConvertTo-LabNumber $Summary 'lateness_by_due_max_ms'
    $row['beside_tick_late_p99_ms'] = ConvertTo-LabNumber $Summary 'overshoot_by_due_p99_ms'

    $why = ''
    $outcome = Get-LabCell $leg 'outcome'
    if ($isNode -and $row['renderer'] -and (Test-LabSoftware $row['renderer'])) { $why = New-LabReason 'software-drawn' @{ place = $Place } }
    elseif ($outcome -ceq 'late burner') { $why = New-LabReason 'leg-late' @{ place = $Place } }
    elseif ($outcome -cne 'ok' -or $null -eq $victim) { $why = New-LabReason 'leg-not-whole' @{ place = $Place } }
    elseif ($isNode) {
        $should = if ($asked -eq 'high') { 'High' } else { 'Normal' }
        if ((Get-LabCell $node 'at_work') -cne 'yes') { $why = New-LabReason 'leg-not-whole' @{ place = $Place } }
        elseif ($row['class_at_work'] -cne $should -or $row['class_at_end'] -cne $should) { $why = New-LabReason 'class-not-read' @{ place = $Place } }
        elseif (-not $row['renderer']) { $why = New-LabReason 'figure-missing' @{ place = $Place; column = 'renderer' } }
    }
    if (-not $why) {
        $lack = Get-LabLack $row ($null -ne $Summary)
        $films = ConvertTo-LabNumber $node 'clips'
        if ($lack) { $why = New-LabReason 'figure-missing' @{ place = $Place; column = $lack } }
        elseif ($isNode -and ($null -eq $films -or $null -eq $row['decoders'] -or $row['decoders'] -lt $films)) { $why = New-LabReason 'not-playing' @{ place = $Place } }
    }
    $row['counted'] = (-not $why -and -not $warmup)
    return @{ Row = $row; Why = $why; Victim = $victim }
}

# --------------------------------------------------------------------------------------------------------------- was the desk in front

# '' when the desk (process <Desk>) was in front for the whole of a reading. <Samples> are the looks at the front window, each its monotonic
# nanoseconds (At) and the process it belongs to (Id). Every second of the reading needs a look, and every look in it must be the desk.
function Test-LabInFront($Samples, [int] $Desk, [long] $Start, [long] $End, [int] $Place) {
    $inside = @($Samples | Where-Object { $_.At -ge $Start -and $_.At -lt $End })
    if (@($inside | Where-Object { $_.Id -ne $Desk }).Count -gt 0) { return New-LabReason 'desk-not-in-front' @{ place = $Place } }
    for ($from = $Start; $from -lt $End; $from += 1000000000) {
        $to = [Math]::Min($End, $from + 1000000000)
        # The rest of a second too short to be sure of a look in is not asked for one.
        if ($to - $from -lt 500000000) { continue }
        if (@($inside | Where-Object { $_.At -ge $from -and $_.At -lt $to }).Count -eq 0) { return New-LabReason 'desk-not-watched' @{ place = $Place } }
    }
    return ''
}

# The machine's monotonic clock in nanoseconds, the probe's own (Stopwatch's), so its window and these looks are on one clock.
function Get-LabMono { return [long] ([System.Diagnostics.Stopwatch]::GetTimestamp() * (1e9 / [System.Diagnostics.Stopwatch]::Frequency)) }

# What a K2 leg does at each look: finds the node's wire, opens the desk on it, brings it to the front once, sees it connected, and from
# then on only looks. A window that comes in front later is a reading, and is never pushed away. Each act is in <Do>, so made-up ones test
# this: Wire (the node's wire port or 0), Open (starts the desk and the looking, gives the desk's process id), Front (the front window's
# process), Raise, Joined (whether the desk is connected to the wire), Looks (every look at the front window since the desk opened), Now. Each is handed the watch, whose Run and Name say which leg it is.
function New-LabDeskWatch($Do, $Run = $null, [string] $Name = '') {
    return @{ Do = $Do; Run = $Run; Name = $Name; Wire = 0; Desk = 0; WasInFront = $false; JoinedAt = $null; NextTry = [long] 0 }
}
function Step-LabDesk($Watch) {
    $do = $Watch.Do
    $now = [long] (& $do.Now $Watch)
    if ($Watch.Desk -eq 0) {
        if ($now -lt $Watch.NextTry) { return }
        $Watch.NextTry = $now + 500000000
        $Watch.Wire = [int] (& $do.Wire $Watch)
        if ($Watch.Wire -gt 0) { $Watch.Desk = [int] (& $do.Open $Watch) }
        return
    }
    if (-not $Watch.WasInFront -and [int] (& $do.Front $Watch) -eq $Watch.Desk) { $Watch.WasInFront = $true }
    if ($now -lt $Watch.NextTry) { return }
    if (-not $Watch.WasInFront) { $Watch.NextTry = $now + 1000000000; & $do.Raise $Watch }
    elseif ($null -eq $Watch.JoinedAt) { $Watch.NextTry = $now + 1000000000; if (& $do.Joined $Watch) { $Watch.JoinedAt = [long] (& $do.Now $Watch) } }
}

# '' when the watched desk was open, connected before the reading began, and in front for all of it.
function Test-LabDeskWatch($Watch, $Victim, [int] $Place) {
    $start = ConvertTo-LabNumber $Victim 'window_start_mono_ns'
    $end = ConvertTo-LabNumber $Victim 'window_end_mono_ns'
    if ($null -eq $start -or $null -eq $end) { return New-LabReason 'leg-not-whole' @{ place = $Place } }
    if ($Watch.Desk -eq 0 -or $null -eq $Watch.JoinedAt -or $Watch.JoinedAt -gt $start) { return New-LabReason 'desk-not-open' @{ place = $Place } }
    return Test-LabInFront @(& $Watch.Do.Looks $Watch) $Watch.Desk ([long] $start) ([long] $end) $Place
}

# --------------------------------------------------------------------------------------------------------------------- the line's answer

$script:Conditions = [ordered]@{ 'high.alone' = 'node-high'; 'normal.alone' = 'node-normal'; 'high.loaded' = 'node-high-load'; 'normal.loaded' = 'node-normal-load'; 'without_playmap' = 'baseline' }

# The line's result from its readings: <Why> the first that is not whole. The figures are the mean of a kind's counted readings, each of the
# line's places in it, and where two readings of one kind differ by more than HIGH and NORMAL do, the note says that the difference is
# not shown.
function Get-LabNodeAnswer([string] $Id, $Rows, [string] $Why) {
    $answer = New-LabResult $Id 'PASS' ''
    $answer['rows'] = @{ 'legs.csv' = @($Rows) }
    foreach ($place in $script:Places[$Id]) {
        if ($Why -or $script:Kinds[$place] -like '*:warmup') { continue }
        $row = @($Rows | Where-Object { $_['place'] -eq $place -and $_['counted'] })
        $lack = if ($row.Count -eq 1) { Get-LabLack $row[0] $true } else { '' }
        if ($row.Count -ne 1) { $Why = New-LabReason 'leg-not-whole' @{ place = $place } }
        elseif ($lack) { $Why = New-LabReason 'figure-missing' @{ place = $place; column = $lack } }
    }
    if ($Why) {
        foreach ($r in $Rows) {
            $r['counted'] = $false
            foreach ($name in @($r.Keys)) { if ($script:Unmeasured -cnotcontains $name) { $r[$name] = $null } }
        }
        $answer['result'] = 'BLOCKED'; $answer['reason'] = $Why
        return $answer
    }
    $mean = @{}; $apart = @{}
    $figures = New-Object System.Collections.ArrayList
    foreach ($condition in $script:Conditions.Keys) {
        foreach ($measure in $script:Measures.Keys) {
            $values = @($Rows | Where-Object { $_['counted'] -and $_['kind'] -ceq $script:Conditions[$condition] -and $null -ne $_[$measure] } | ForEach-Object { [double] $_[$measure] })
            if ($values.Count -eq 0) { continue }
            $stats = $values | Measure-Object -Average -Maximum -Minimum
            $key = "$condition.$measure"
            $mean[$key] = $stats.Average; $apart[$key] = $stats.Maximum - $stats.Minimum
            [void] $figures.Add([ordered]@{ name = $key; value = [Math]::Round($stats.Average, 3); unit = $script:Measures[$measure] })
        }
    }
    $answer['figures'] = $figures.ToArray()
    $notes = foreach ($beside in 'alone', 'loaded') {
        foreach ($measure in $script:Measures.Keys) {
            $high = "high.$beside.$measure"; $normal = "normal.$beside.$measure"
            if (-not $mean.ContainsKey($high) -or -not $mean.ContainsKey($normal)) { continue }
            if ([Math]::Max($apart[$high], $apart[$normal]) -gt [Math]::Abs($mean[$high] - $mean[$normal])) { New-LabReason 'gap-not-shown' @{ figure = "$beside.$measure" } }
        }
    }
    $answer['notes'] = @($notes)
    return $answer
}

# ------------------------------------------------------------------------------------------------------------------- running the line

# The wire of the node this run started that is up now, or 0: each port its processes listen on is asked, and the one that answers is it.
function Read-LabOwnWire([string] $Kit) {
    $doors = Read-LabDoors
    foreach ($p in @(Get-Process -Name 'PlayMap' -ErrorAction SilentlyContinue)) {
        if ($null -eq $doors -or -not (Test-LabInside $p.Path $Kit) -or -not (Test-LabStarted $p)) { continue }
        foreach ($port in (Get-LabDoors $doors $p.Id).Here) {
            if ((Read-LabShow $port 1000).Kind -eq 'json') { return $port }
        }
    }
    return 0
}

# The words of a program's file for a fault, never kept: they go to the raw folder by themselves.
function Write-LabRawFault([string] $Raw, $Fault) { [System.IO.File]::AppendAllText((Join-Path $Raw 'kit-fault.txt'), "$($Fault.Exception.Message)`r`n$($Fault.ScriptStackTrace)`r`n") }

# '' while the computer runs on mains power, by a reading made now, else why a line that has started cannot go on.
function Test-LabMains($Power) {
    if (-not $Power['read']) { return New-LabReason 'mains-not-read' }
    if ($Power['source'] -cne 'mains') { return New-LabReason 'mains-gone' }
    return ''
}

# One step of a line's clean-up. A step that fails is written down, and costs no other step and no answer.
function Invoke-LabStep([string] $Raw, [scriptblock] $Do) {
    try { & $Do } catch { try { Write-LabRawFault $Raw $_ } catch { $null = $_ } }
}

# Runs K1 or K2. <Run> has Kit, Parts, Raw (this line's raw folder), Read (the open programs), Power (the power now), AnswerMs and Say. The
# gate and the power are asked before each program is started, every 2 seconds while it runs and, the power, once it has ended.
function Invoke-LabNodeLine([string] $Id, $Run) {
    $started = [DateTime]::UtcNow
    $rows = New-Object System.Collections.ArrayList
    $argv = @()
    $why = ''
    $temp = Join-Path ([System.IO.Path]::GetTempPath()) ('lab-kit-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    $keep = @{}
    $self = [System.Diagnostics.Process]::GetCurrentProcess()
    $class = $self.PriorityClass
    $mains = { Test-LabMains (& $Run.Power) }
    $step = {
        param([string[]] $Arguments, [string] $Name, [int] $LimitMs, $OnLook)
        $first = Test-LabMayRun (Get-LabGate $Run.Read $Run.Kit $Run.AnswerMs) 'none'
        if (-not $first) { $first = & $mains }
        if ($first) { return @{ Reason = $first; Code = -1 } }
        $process = Start-LabProgram $Run.Parts['probe'] $Arguments $Run.Raw $Name
        $end = Wait-LabProgram $process $Run.Read $Run.Kit 'none' $LimitMs 2000 $Run.AnswerMs $OnLook 250 $mains
        return @{ Reason = $(if ($end.Reason) { $end.Reason } else { & $mains }); Code = $(if ($end.Ended) { $process.ExitCode } else { -1 }) }
    }
    try {
        if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) { Import-LabNative }
        # The node's home, which holds a token of its own, is made in a folder this run deletes, however its programs end.
        [void] (New-Item -ItemType Directory -Path $temp)
        foreach ($name in 'TEMP', 'TMP', 'TMPDIR') { $keep[$name] = [Environment]::GetEnvironmentVariable($name); [Environment]::SetEnvironmentVariable($name, $temp) }
        # Beside a load on every processor the kit still has to ask the gate every 2 seconds, and in K2 to see whose window is in front.
        if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) { $self.PriorityClass = 'AboveNormal'; [LabKit.Machine]::StayAwake($true) }

        $root = Join-Path $Run.Raw 'legs'
        $done = & $step @('order') 'order' 30000 $null
        $why = if ($done.Reason) { $done.Reason } elseif ($done.Code -ne 0) { New-LabReason 'would-not-start' } else { '' }
        $folders = $null
        if (-not $why) {
            $folders = Read-LabOrder ([System.IO.File]::ReadAllLines((Join-Path $Run.Raw 'order.out.txt')))
            if ($null -eq $folders) { $why = New-LabReason 'other-probe' }
        }
        if (-not $why) {
            $done = & $step @('calibrate', '--out', $root) 'calibrate' 120000 $null
            $why = if ($done.Reason) { $done.Reason } elseif ($done.Code -ne 0) { New-LabReason 'would-not-start' } else { '' }
        }
        $places = @($script:Places[$Id])
        $front = @{}
        $legs = New-Object System.Collections.ArrayList
        for ($i = 0; $i -lt $places.Count -and -not $why; $i++) {
            $place = $places[$i]
            & $Run.Say "  $Id, reading $($i + 1) of $($places.Count)$(if ($script:Kinds[$place] -like '*-load' -or $place -eq 2) { ', with every processor kept busy: the computer will feel stuck' })"
            $arguments = @('leg', '--out', $root, '--run', "$place", '--seconds', "$script:Seconds", '--lead', "$($script:Lead[$Id])")
            if ($script:Kinds[$place] -like 'node-*') { $arguments += @('--node', $Run.Parts['playmap'], '--clips', $Run.Parts['clips']) }
            $argv = $arguments
            $watch = $null
            $look = $null
            if ($Id -eq 'K2') {
                $watch = New-LabDeskWatch $script:DeskActs $Run "desk-$place"
                $look = { Step-LabDesk $watch }
            }
            $done = & $step $arguments ('leg-{0:00}' -f $place) 420000 $look
            # Why the kit stopped is the line's reason, whatever else ending its programs brings.
            $why = $done.Reason
            [void] $legs.Add($place)
            $read = Read-LabLeg $root $place $folders[$place]
            $away = if ($null -ne $watch) { Test-LabDeskWatch $watch $read.Victim $place } else { '' }
            if ($null -ne $watch) { Stop-LabDesk; $front[$place] = (-not $away) }
            if ($why) { break }
            $why = $read.Why
            if (-not $why -and $done.Code -ne 0) { $why = New-LabReason 'leg-not-whole' @{ place = $place } }
            if (-not $why) { $why = $away }
        }
        $summary = @{}
        if ($null -ne $folders -and $legs.Count -gt 0) {
            if (-not $why) {
                $done = & $step @('read', '--out', $root) 'read' 120000 $null
                $why = if ($done.Reason) { $done.Reason } elseif ($done.Code -ne 0) { New-LabReason 'would-not-start' } else { '' }
                if (-not $why) { foreach ($s in @(Import-Csv -LiteralPath (Join-Path $root 'summary.csv'))) { $one = @{}; foreach ($p in $s.PSObject.Properties) { $one[$p.Name] = $p.Value }; $summary[$s.folder] = $one } }
            }
            foreach ($place in $legs) {
                $own = $null
                if (-not $why) { $own = if ($summary.ContainsKey($folders[$place])) { $summary[$folders[$place]] } else { @{} } }
                $read = Read-LabLeg $root $place $folders[$place] $own
                if ($Id -eq 'K2') { $read.Row['desk_in_front'] = [bool] ($front.ContainsKey($place) -and $front[$place]) }
                if (-not $why) { $why = $read.Why }
                [void] $rows.Add($read.Row)
            }
        }
    }
    catch {
        Write-LabRawFault $Run.Raw $_
        $code = 0
        for ($e = $_.Exception; $null -ne $e; $e = $e.InnerException) { if ($e -is [System.ComponentModel.Win32Exception]) { $code = $e.NativeErrorCode } }
        # Windows' own words for a program it will not start: an application control policy (4551), a rule set for the computer (1260), a
        # file its virus check refuses (225), and a start a person declined (1223).
        if (-not $why) { $why = if (4551, 1260, 225, 1223 -contains $code) { New-LabReason 'blocked' } else { New-LabReason 'own-fault' } }
    }
    finally {
        Invoke-LabStep $Run.Raw { Stop-LabDesk }
        Invoke-LabStep $Run.Raw { Stop-LabPrograms }
        if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
            Invoke-LabStep $Run.Raw { [LabKit.Machine]::StayAwake($false) }
            Invoke-LabStep $Run.Raw { $self.PriorityClass = $class }
        }
        Invoke-LabStep $Run.Raw { foreach ($name in $keep.Keys) { [Environment]::SetEnvironmentVariable($name, $keep[$name]) } }
        # Windows can hold a file for a moment after its program has ended.
        Invoke-LabStep $Run.Raw {
            for ($try = 0; $try -lt 10 -and (Test-Path -LiteralPath $temp); $try++) {
                Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
                if (Test-Path -LiteralPath $temp) { [void] $self.WaitForExit(300) }
            }
        }
        if (Test-Path -LiteralPath $temp) { & $Run.Say "  This folder could not be deleted. It holds the keys of a PlayMap that no longer runs. Delete it: $temp" }
    }
    $answer = Get-LabNodeAnswer $Id $rows.ToArray() $why
    $answer['started_utc'] = Format-LabUtc $started
    $answer['ended_utc'] = Format-LabUtc ([DateTime]::UtcNow)
    # The command of the last reading; legs.csv has the place of each.
    $answer['argv'] = @(foreach ($a in @($Run.Parts['probe']) + $argv) { Hide-LabFolder $a $Run })
    return $answer
}

# A path of an argument with the machine's part of it replaced: <kit> or <raw>, and of any other path its last name alone.
function Hide-LabFolder([string] $Text, $Run) {
    if (-not [System.IO.Path]::IsPathRooted($Text)) { return $Text }
    foreach ($pair in @(@((Split-Path -Parent $Run.Raw), '<raw>'), @($Run.Kit, '<kit>'))) {
        if (Test-LabInside $Text $pair[0]) { return $pair[1] + [System.IO.Path]::GetFullPath($Text).Substring([System.IO.Path]::GetFullPath($pair[0]).TrimEnd('\', '/').Length).Replace('\', '/') }
    }
    return [System.IO.Path]::GetFileName($Text)
}

# The desk of K2 on this computer: the kit's own PlayMap, attached to the node the probe has just started.
$script:Desk = $null
$script:Front = $null
$script:DeskActs = @{
    Now    = { Get-LabMono }
    Wire   = { param($w) Read-LabOwnWire $w.Run.Kit }
    Open   = { param($w) $script:Desk = Start-LabProgram $w.Run.Parts['playmap'] @('--connect', "127.0.0.1:$($w.Wire)") $w.Run.Raw $w.Name; $script:Front = New-Object LabKit.FrontWatch; return $script:Desk.Id }
    Front  = { [LabKit.Machine]::InFront() }
    Looks  = { if ($null -ne $script:Front) { foreach ($look in $script:Front.Looks()) { @{ At = $look[0]; Id = [int] $look[1] } } } }
    Raise  = { param($w) $p = Get-Process -Id $w.Desk -ErrorAction SilentlyContinue; if ($null -ne $p -and $p.MainWindowHandle -ne [IntPtr]::Zero) { [LabKit.Machine]::BringForward($p.MainWindowHandle) } }
    Joined = { param($w) @(Get-NetTCPConnection -State Established -OwningProcess $w.Desk -RemotePort $w.Wire -ErrorAction SilentlyContinue).Count -gt 0 }
}
function Stop-LabDesk {
    $desk = $script:Desk
    $front = $script:Front
    $script:Desk = $null
    $script:Front = $null
    if ($null -ne $desk) {
        # One that has ended, or is ending, refuses to be ended. That is no fault, and its end is waited for all the same.
        try { $desk.Kill() } catch [System.ComponentModel.Win32Exception] { $null = $_ } catch [System.InvalidOperationException] { $null = $_ }
        [void] $desk.WaitForExit(10000)
    }
    if ($null -ne $front) { $front.Dispose() }
}

Export-ModuleMember -Function '*-Lab*'
