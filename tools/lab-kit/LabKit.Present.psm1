# K3, K5 and L4: how Windows takes a picture to a display, read by PresentMon (Intel's, MIT, in the kit's folder). K3 and L4 show the present
# bench's flashing square on the display a person chose; K5 watches the PlayMap a person has open and shows nothing.
#
# PresentMon alone runs as administrator: started once for the lines of a group, asked for once, told to end by itself after a number of
# seconds, because a program that is not administrator cannot end one that is. Each line's frames are then cut out of its record by the
# program's number and the time. A line answers only from a whole record of measured values: a column that is not there, or that says
# nothing in any row, is a line that is BLOCKED and never a zero.
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'LabKit.psm1')
Import-Module (Join-Path $PSScriptRoot 'LabKit.Gate.psm1')
Import-Module (Join-Path $PSScriptRoot 'LabKit.Node.psm1')

# The one PresentMon the kit starts, by its hash. tools/lab-kit/build.ps1 fetches it from its own release page and holds it to the same.
$script:Pin = @{
    Version = '2.6.1'
    Url     = 'https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/PresentMon-2.6.1-x64.exe'
    Sha256  = '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a'
}
function Get-LabPresentMon { return $script:Pin }

# How long a picture is shown or a project watched, how much of the beginning is not judged, and what a bench may take to start.
$script:Seconds = 60
$script:Settle = 10
$script:Start = 15
# The share of the frames PresentMon must have read, the share that must have reached a display, and for L4 the share that must have been
# shown at their time.
$script:Whole = 0.95
# The two provisional targets of GPU time, by the frames a second a project runs at: the slower one up to 55, the faster above it.
$script:Targets = @{ 50 = 15.0; 60 = 12.5 }

$script:BenchPaths = @{ K3 = 'gl'; L4 = 'composition' }

# Every present mode PresentMon 2.6.1 names, with the figure it is.
$script:Modes = [ordered]@{
    'Hardware: Legacy Flip'                 = 'legacy_flip'
    'Hardware: Legacy Copy to front buffer' = 'legacy_copy'
    'Hardware: Independent Flip'            = 'independent_flip'
    'Composed: Flip'                        = 'composed_flip'
    'Composed: Copy with GPU GDI'           = 'composed_copy_gpu'
    'Composed: Copy with CPU GDI'           = 'composed_copy_cpu'
    'Hardware Composed: Independent Flip'   = 'hardware_composed_independent_flip'
    'Other'                                 = 'other'
}
$script:Straight = 'Hardware: Independent Flip', 'Hardware Composed: Independent Flip'
function Get-LabModes { return @($script:Modes.Keys) }

# The columns of PresentMon's record each line is read from.
$script:Columns = 'ProcessID', 'SwapChainAddress', 'PresentMode', 'TimeInQPC', 'MsBetweenPresents', 'MsUntilDisplayed', 'MsGPUTime'
function Get-LabCaptureColumns { return $script:Columns }

# ------------------------------------------------------------------------------------------------------------ which display to flash on

# The displays a person can choose: those with a rectangle no other has and that show no other's picture. A display is held by that
# rectangle, never by a number, which differs from one program's list to the next.
function Get-LabChoices($Displays) {
    $all = @($Displays['items'])
    return @(foreach ($d in $all) {
            $same = @($all | Where-Object { $_['x'] -eq $d['x'] -and $_['y'] -eq $d['y'] -and $_['width'] -eq $d['width'] -and $_['height'] -eq $d['height'] })
            if (-not $d['mirrored'] -and $same.Count -eq 1) { $d }
        })
}

# '' while the display <Wanted> is still one a person could choose from the reading <Displays>, at the place it had, or why it is not.
function Test-LabDisplay($Displays, $Wanted) {
    if (-not $Displays['read']) { return New-LabReason 'displays-not-read' }
    $same = @(Get-LabChoices $Displays | Where-Object { $_['x'] -eq $Wanted['x'] -and $_['y'] -eq $Wanted['y'] -and $_['width'] -eq $Wanted['width'] -and $_['height'] -eq $Wanted['height'] })
    if ($same.Count -eq 1) { return '' }
    return New-LabReason 'display-gone'
}

# A display as a person looks for it: its size, its plug and where it is beside the main one. Two on one side are told apart by their order
# from the main display outwards, among all the displays there are, so that no two are ever said in the same words.
function Format-LabDisplay($Display, $All) {
    $main = @($All | Where-Object { $_['primary'] })
    $edge = if ($main.Count) { $main[0]['width'] } else { 1 }
    $side = { param($d) if ($d['primary']) { 'the main display' } elseif ($d['x'] -lt 0) { 'on the left' } elseif ($d['x'] -ge $edge) { 'on the right' } elseif ($d['y'] -lt 0) { 'above' } else { 'below' } }
    $place = { param($d) "$($d['x']),$($d['y']),$($d['width']),$($d['height'])" }
    $where = & $side $Display
    $order = switch ($where) {
        'on the left' { { - $_['x'] - $_['width'] }, { $_['y'] } }
        'on the right' { { $_['x'] }, { $_['y'] } }
        'above' { { - $_['y'] - $_['height'] }, { $_['x'] } }
        default { { $_['y'] }, { $_['x'] } }
    }
    # Displays that show one picture have one place, and are one here.
    $there = @($All | Where-Object { (& $side $_) -ceq $where } | Sort-Object $order | ForEach-Object { & $place $_ } | Select-Object -Unique)
    if ($there.Count -gt 1) {
        $n = [array]::IndexOf($there, (& $place $Display))
        $where = "$(if ($n -lt 4) { @('first', 'second', 'third', 'fourth')[$n] } else { "number $($n + 1)" }) $where"
    }
    $rate = if ($null -ne $Display['hz']) { ", $(Format-LabCell ([Math]::Round([double] $Display['hz'], 2))) Hz" } else { '' }
    return "$($Display['width']) x $($Display['height'])$rate, $($Display['connector']), $where"
}

# How many frames apart the test picture's flashes are at <Hz> frames a second: a second, and more on a display slower than 30. More than
# three flashes a second are a risk to photosensitive people.
function Get-LabFlash([int] $Hz) { return [Math]::Max(30, $Hz) }

# The display of a typed answer, or $null: only the number of one that was listed is an answer.
function Select-LabDisplay($Choices, [string] $Answer) {
    $list = @($Choices)
    if ($Answer -notmatch '^\d{1,2}\z' -or [int] $Answer -lt 1 -or [int] $Answer -gt $list.Count) { return $null }
    return $list[[int] $Answer - 1]
}

# ------------------------------------------------------------------------------------------------------------- reading what was recorded

function ConvertTo-LabFloat([string] $Text) {
    $n = 0.0
    if ([double]::TryParse($Text, [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref] $n)) { return $n }
    return $null
}

# The frames of the program <Id> in PresentMon's record, in the order of time: @{ Why; Frames }, each frame its output (from 1, in the order
# they appear), Mode, At (QPC ticks), Between, Shown (ms from At to the display, $null for one that was not shown) and Gpu (ms, or $null).
# An output is known by the address of its swap chain. An OpenGL window can have none: PresentMon then writes 0, or the display source and
# layer the frame went to (source * 2^32 + layer), which changes from one moment to the next and which two windows can share. One such
# row and no output of the program is told from another: Output is 0 for every frame.
# Rows of any other program are left where they are. PresentMon writes 0.0000 for a GPU time it did not measure, so a zero is none.
function Read-LabFrames([string] $Path, [int] $Id) {
    $none = @()
    if (-not (Test-Path -LiteralPath $Path)) { return @{ Why = New-LabReason 'no-frames'; Frames = $none } }
    $frames = New-Object System.Collections.ArrayList
    $outputs = @{}
    $named = $true
    $reader = New-Object System.IO.StreamReader $Path
    try {
        $head = [string] $reader.ReadLine()
        $names = $head.Split(',')
        $at = @{}
        for ($i = 0; $i -lt $names.Count; $i++) { $at[$names[$i]] = $i }
        foreach ($c in $script:Columns) { if (-not $at.ContainsKey($c)) { return @{ Why = New-LabReason 'no-column' @{ column = $c }; Frames = $none } } }
        $pid_, $chain, $mode, $time, $between, $until, $gpu = @($script:Columns | ForEach-Object { $at[$_] })
        while ($null -ne ($line = $reader.ReadLine())) {
            if ($line -eq '') { continue }
            $cells = $line.Split(',')
            if ($cells.Count -ne $names.Count) { return @{ Why = New-LabReason 'capture-unread'; Frames = $none } }
            if ($cells[$pid_] -cne "$Id") { continue }
            $when = [long] 0
            if (-not [long]::TryParse($cells[$time], [System.Globalization.NumberStyles]::None, [System.Globalization.CultureInfo]::InvariantCulture, [ref] $when)) { return @{ Why = New-LabReason 'no-column' @{ column = 'TimeInQPC' }; Frames = $none } }
            if (-not $script:Modes.Contains($cells[$mode])) { return @{ Why = New-LabReason 'no-column' @{ column = 'PresentMode' }; Frames = $none } }
            $key = $cells[$chain]
            if ($key -notmatch '^0x[0-9A-Fa-f]{1,16}\z') { return @{ Why = New-LabReason 'no-column' @{ column = 'SwapChainAddress' }; Frames = $none } }
            # No swap chain lies in the first 256 bytes of 4 GB; every source and layer does.
            if ($key.Substring(2).PadLeft(16, '0').Substring(8) -match '^000000') { $named = $false }
            if (-not $outputs.ContainsKey($key)) { $outputs[$key] = $outputs.Count + 1 }
            $took = ConvertTo-LabFloat $cells[$gpu]
            if ($null -ne $took -and $took -le 0) { $took = $null }
            [void] $frames.Add(@{ Output = $outputs[$key]; Mode = $cells[$mode]; At = $when; Between = ConvertTo-LabFloat $cells[$between]; Shown = ConvertTo-LabFloat $cells[$until]; Gpu = $took })
        }
    }
    finally { $reader.Dispose() }
    if ($frames.Count -eq 0) { return @{ Why = New-LabReason 'no-frames'; Frames = $none } }
    if (-not $named) { foreach ($f in $frames) { $f.Output = 0 } }
    return @{ Why = ''; Frames = @($frames | Sort-Object { $_.At }) }
}

# The bench's own record: @{ Why; Frequency; Adapter; Renderer; Refused; Way; Rows }, Way the one of its two asks ('device', 'queue') that Windows
# took for the composition path, each row a present the call took, Before and After in QPC ticks and,
# of the composition path, Target in the 100 ns of Windows' interrupt clock.
function Read-LabBench([string] $Path) {
    $out = @{ Why = ''; Frequency = [long] 0; Adapter = ''; Renderer = ''; Refused = $false; Way = ''; Rows = @() }
    if (-not (Test-Path -LiteralPath $Path)) { $out.Why = New-LabReason 'no-record'; return $out }
    $rows = New-Object System.Collections.ArrayList
    foreach ($line in [System.IO.File]::ReadAllLines($Path)) {
        if ($line.StartsWith('#', [StringComparison]::Ordinal)) {
            $m = [regex]::Match($line, '; QPC frequency (\d+) Hz; .* at -?\d+,-?\d+\) on (.+); flash 1 in ')
            if ($m.Success) { $out.Frequency = [long] $m.Groups[1].Value; $out.Adapter = $m.Groups[2].Value }
            $m = [regex]::Match($line, '^# gl: (.+), \d+x\d+ on ')
            if ($m.Success) { $out.Renderer = $m.Groups[1].Value }
            if ($line -match '^# composition: CreatePresentationFactory\((the Direct3D 12 device|its direct queue)\) took it ') { $out.Way = if ($Matches[1] -eq 'its direct queue') { 'queue' } else { 'device' } }
            if ($line -match '^# composition: .+ refused it \(0x' -or $line -match '^# composition: IsPresentationSupported no') { $out.Refused = $true }
            continue
        }
        $cells = $line.Split(',')
        if ($cells.Count -ne 10 -or $cells[0] -eq 'path') { continue }
        $target = $null
        if ($cells[0] -eq 'composition') {
            # A present Windows refused has the top bit of its answer set.
            $m = [regex]::Match($cells[9], '^present 0x[0-7][0-9A-F]{7} target (\d+) ')
            if (-not $m.Success) { continue }
            $target = [long] $m.Groups[1].Value
        }
        elseif ($cells[9] -cne 'queued') { continue }
        [void] $rows.Add(@{ Before = [long] $cells[3]; After = [long] $cells[4]; Target = $target })
    }
    $out.Rows = $rows.ToArray()
    # The bench asks a second way where the first is refused: only a run with no present at all was refused.
    if ($rows.Count -gt 0) { $out.Refused = $false }
    if ($out.Frequency -le 0) { $out.Why = New-LabReason 'no-record' }
    return $out
}

# --------------------------------------------------------------------------------------------------------------------- the answers

# The value <Share> of <Values> are at or below, by the nearest rank.
function Get-LabRank($Values, [double] $Share) {
    $sorted = @($Values | Sort-Object)
    return [double] $sorted[[Math]::Max(0, [int] [Math]::Ceiling($Share * $sorted.Count) - 1)]
}
# A share of a hundred, cut and not rounded: 99.999 is never said as 100.
function Get-LabPercent([long] $Part, [long] $All) { return [Math]::Floor(10000.0 * $Part / $All) / 100 }

# How the frames went to the display: the rows of modes.csv, a figure for every way seen, and '' or why it is not Independent Flip throughout.
# PresentMon writes a frame that never reached a display too, with a way: it has no part in the shares, has its own, and more than 5 in 100
# of them are no pass. Where it says of no frame at all that it was shown, the ways are not known: Unseen.
function Get-LabModeAnswer($Frames) {
    $list = @($Frames | Where-Object { $null -ne $_.Shown -and $_.Shown -gt 0 })
    if ($list.Count -eq 0) { return @{ Rows = @(); Figures = @(); Unseen = $true; Why = New-LabReason 'no-column' @{ column = 'MsUntilDisplayed' } } }
    $reached = Get-LabPercent $list.Count @($Frames).Count
    $rows = foreach ($output in @($list | ForEach-Object { $_.Output } | Sort-Object -Unique)) {
        $own = @($list | Where-Object { $_.Output -eq $output })
        foreach ($mode in $script:Modes.Keys) {
            $n = @($own | Where-Object { $_.Mode -ceq $mode }).Count
            if ($n) { [ordered]@{ output = [int] $output; mode = $mode; frames = $n; percent = Get-LabPercent $n $own.Count } }
        }
    }
    $figures = foreach ($mode in $script:Modes.Keys) {
        $n = @($list | Where-Object { $_.Mode -ceq $mode }).Count
        if ($n) { [ordered]@{ name = "share.$($script:Modes[$mode])"; value = Get-LabPercent $n $list.Count; unit = 'percent' } }
    }
    $figures = @($figures) + @([ordered]@{ name = 'share.not_shown'; value = [Math]::Round(100 - $reached, 2); unit = 'percent' })
    $straight = @($list | Where-Object { $script:Straight -ccontains $_.Mode }).Count
    $legacy = @($list | Where-Object { $_.Mode -ceq 'Hardware: Legacy Flip' }).Count
    $why = if ($straight -eq $list.Count) { if ($reached -ge 100 * $script:Whole) { '' } else { New-LabReason 'not-shown' @{ percent = $reached } } }
    elseif ($straight + $legacy -eq $list.Count) { New-LabReason 'legacy-flip' @{ percent = Get-LabPercent $legacy $list.Count } }
    else { New-LabReason 'not-independent' @{ percent = Get-LabPercent $straight $list.Count } }
    return @{ Rows = @($rows); Figures = $figures; Unseen = $false; Why = $why }
}

function New-LabBlocked([string] $Id, [string] $Why) { return New-LabResult $Id 'BLOCKED' $Why }

# The part of the bench's record that is judged: all but the first seconds. '' in Why when the picture was up for its whole time.
function Get-LabWindow($Bench) {
    $rows = @($Bench.Rows)
    if ($Bench.Why) { return @{ Why = $Bench.Why } }
    if ($rows.Count -eq 0) { return @{ Why = New-LabReason 'no-record' } }
    $last = $rows[$rows.Count - 1].Before
    if (($last - $rows[0].Before) / $Bench.Frequency -lt $script:Whole * $script:Seconds) { return @{ Why = New-LabReason 'window-closed' } }
    $from = $rows[0].Before + $script:Settle * $Bench.Frequency
    return @{ Why = ''; From = $from; To = $rows[$rows.Count - 1].After; Rows = @($rows | Where-Object { $_.Before -ge $from }) }
}

# K3 from the bench's record, PresentMon's frames of it and the display's rate, $null where it was not read. A picture that did not wait for
# the display is not how a show runs, so what it got answers nothing.
function Get-LabGlAnswer($Bench, $Read, $Hz) {
    if ($Bench.Renderer -and (Test-LabSoftware $Bench.Renderer)) { return New-LabBlocked 'K3' (New-LabReason 'software-picture') }
    $window = Get-LabWindow $Bench
    if ($window.Why) { return New-LabBlocked 'K3' $window.Why }
    $fps = $window.Rows.Count * $Bench.Frequency / ($window.To - $window.From)
    if ($null -ne $Hz -and $fps -gt 1.5 * $Hz) { return New-LabBlocked 'K3' (New-LabReason 'did-not-wait' @{ fps = [int] $fps; hz = [int] $Hz }) }
    if ($Read.Why) { return New-LabBlocked 'K3' $Read.Why }
    $frames = @($Read.Frames | Where-Object { $_.At -ge $window.From -and $_.At -le $window.To })
    if ($frames.Count -lt $script:Whole * $window.Rows.Count) { return New-LabBlocked 'K3' (New-LabReason 'frames-missing' @{ read = $frames.Count; expected = $window.Rows.Count }) }
    $modes = Get-LabModeAnswer $frames
    if ($modes.Unseen) { return New-LabBlocked 'K3' $modes.Why }
    $answer = New-LabResult 'K3' $(if ($modes.Why) { 'FAIL' } else { 'PASS' }) $modes.Why
    $answer['figures'] = $modes.Figures
    $answer['rows'] = @{ 'modes.csv' = $modes.Rows }
    return $answer
}

# L4: whether each present was shown at the time it was given, to within half a refresh: Windows says it shows one "as close to the specified
# time as possible". The bench gives a target two refreshes after it reads the interrupt clock and presents at once, so the least distance
# between a present and its target is two refreshes: that is what puts the two clocks on one.
function Get-LabTimedAnswer($Bench, $Read, [int] $Hz) {
    if ($Bench.Refused) { $answer = New-LabResult 'L4' 'FAIL' (New-LabReason 'buffers-refused'); return $answer }
    if ($Bench.Adapter -and $Bench.Adapter -notmatch '\bRTX\b') { return New-LabBlocked 'L4' (New-LabReason 'not-on-rtx') }
    $window = Get-LabWindow $Bench
    if ($window.Why) { return New-LabBlocked 'L4' $window.Why }
    if ($Read.Why) { return New-LabBlocked 'L4' $Read.Why }
    $tick = 1000.0 / $Bench.Frequency
    $refresh = 1000.0 / $Hz
    # Whole numbers of 100 ns lose their last places in a double, so the clocks are taken from their first values.
    $before0 = [long] $Bench.Rows[0].Before
    $target0 = [long] $Bench.Rows[0].Target
    $least = [double]::MaxValue
    foreach ($r in $Bench.Rows) { $gap = ($r.Before - $before0) * $tick - ($r.Target - $target0) / 10000.0; if ($gap -lt $least) { $least = $gap } }
    $frames = @($Read.Frames)
    $n = 0
    $read_ = 0
    $kept = New-Object System.Collections.ArrayList
    $away = New-Object System.Collections.ArrayList
    foreach ($r in $window.Rows) {
        while ($n -lt $frames.Count -and $frames[$n].At -lt $r.Before) { $n++ }
        if ($n -ge $frames.Count -or $frames[$n].At -gt $r.After) { continue }
        $read_++
        $frame = $frames[$n]
        [void] $kept.Add($frame)
        if ($null -eq $frame.Shown -or $frame.Shown -le 0) { continue }
        $due = ($r.Target - $target0) / 10000.0 + $least + 2 * $refresh
        [void] $away.Add([Math]::Abs(($frame.At - $before0) * $tick + $frame.Shown - $due))
    }
    if ($read_ -lt $script:Whole * $window.Rows.Count) { return New-LabBlocked 'L4' (New-LabReason 'frames-missing' @{ read = $read_; expected = $window.Rows.Count }) }
    $modes = Get-LabModeAnswer $kept
    if ($modes.Unseen) { return New-LabBlocked 'L4' $modes.Why }
    $near = @($away | Where-Object { $_ -le $refresh / 2 }).Count
    $percent = Get-LabPercent $near $read_
    $answer = New-LabResult 'L4' $(if ($percent -ge 100 * $script:Whole) { 'PASS' } else { 'FAIL' }) $(if ($percent -ge 100 * $script:Whole) { '' } else { New-LabReason 'not-at-target' @{ percent = $percent } })
    $figures = New-Object System.Collections.ArrayList
    [void] $figures.Add([ordered]@{ name = 'shown_at_target'; value = $percent; unit = 'percent' })
    foreach ($share in 0.5, 0.99) { [void] $figures.Add([ordered]@{ name = "from_target_p$([int] (100 * $share))"; value = [Math]::Round((Get-LabRank $away $share), 3); unit = 'ms' }) }
    if ($Bench.Way) { $answer['notes'] = @(New-LabReason "taken-by-$($Bench.Way)") }
    $answer['figures'] = @($figures.ToArray()) + @($modes.Figures)
    $answer['rows'] = @{ 'modes.csv' = $modes.Rows }
    return $answer
}

# The middle time in ms between a present and the <Step>th after it.
function Get-LabPace($Frames, [int] $Step, [long] $Frequency) {
    $list = @($Frames)
    return Get-LabRank @(for ($i = $Step; $i -lt $list.Count; $i++) { ($list[$i].At - $list[$i - $Step].At) * 1000.0 / $Frequency }) 0.5
}

# Where the record of one output's frames <Rows> has a hole from <From> on: a row says how long before it the present before it was, and no row
# is there. A frame that took two refreshes leaves none. Each hole has At, the time of a present that has no row, and Missing, how many are taken
# to be: as many as go into the time without a row at <Apart> ms from one to the next.
function Get-LabHoles($Rows, [double] $Apart, [long] $From, [long] $Frequency) {
    $list = @($Rows)
    $tick = 1000.0 / $Frequency
    return @(for ($i = 1; $i -lt $list.Count; $i++) {
            $between = $list[$i].Between
            if ($null -eq $between -or $between -le 0) { continue }
            # PresentMon writes the time to a ten-thousandth of a millisecond, so a hundredth tells one present from another.
            for ($j = $i - 1; $j -ge 0; $j--) { $gap = ($list[$i].At - $list[$j].At) * $tick - $between; if ($gap -ge -0.01) { break } }
            if ($j -lt 0 -or $gap -le 0.01) { continue }
            $at = $list[$j].At + [long] ($gap / $tick)
            if ($at -lt $From) { continue }
            $gap = [Math]::Min($gap, ($at - $From) * $tick + $Apart)
            @{ At = $at; Missing = [Math]::Max(1, [int] [Math]::Round($gap / $Apart)) }
        })
}

# The graphics card's time of whole frames, each one present of every output, added up: no frame is counted twice, and none is made of the parts
# of two. PresentMon does not say which present begins a frame, and the time between them does not either, for PlayMap waits for the display
# inside a frame, after its first present. But it hands the graphics card a frame's whole drawing before that one, so the first is the output
# whose part is the largest, and Sure says that it is so in all but a few frames. Ways has the frames' times ($null where a part was not
# measured) for each present that could be the first, that one's before the others'. <Lost> has the times of presents with no row: no
# frame goes over one.
function Get-LabFrameTimes($Frames, [int] $Outputs, [bool] $Named, [long[]] $Lost) {
    $gone = @($Lost | Sort-Object)
    $n = 0
    $runs = New-Object System.Collections.ArrayList
    foreach ($f in $Frames) {
        $broken = $runs.Count -eq 0
        while ($n -lt $gone.Count -and $gone[$n] -lt $f.At) { $broken = $true; $n++ }
        if ($broken) { [void] $runs.Add((New-Object System.Collections.ArrayList)) }
        [void] $runs[$runs.Count - 1].Add($f)
    }
    $middle = { param($list) if (@($list).Count) { Get-LabRank $list 0.5 } else { 0.0 } }
    $parts = @(for ($k = 0; $k -lt $Outputs; $k++) { , (New-Object System.Collections.ArrayList) })
    # Which output each row of a run is of. Where PresentMon does not tell them apart they are counted from the largest, one after another.
    $places = @(foreach ($run in $runs) {
            $lead = 0
            $most = -1.0
            for ($k = 0; $k -lt $Outputs -and -not $Named; $k++) {
                $part = & $middle @(for ($i = $k; $i -lt $run.Count; $i += $Outputs) { if ($null -ne $run[$i].Gpu) { $run[$i].Gpu } })
                if ($part -gt $most) { $most = $part; $lead = $k }
            }
            , @(for ($i = 0; $i -lt $run.Count; $i++) {
                    $k = if ($Named) { $run[$i].Output - 1 } else { ($i - $lead + $Outputs) % $Outputs }
                    if ($null -ne $run[$i].Gpu) { [void] $parts[$k].Add($run[$i].Gpu) }
                    $k
                })
        })
    $order = @(0..($Outputs - 1) | Sort-Object { - (& $middle $parts[$_]) })
    $sure = $true
    foreach ($k in @($order | Select-Object -Skip 1)) { if ($parts[$order[0]].Count -and $parts[$k].Count -and (Get-LabRank $parts[$order[0]] 0.05) -le (Get-LabRank $parts[$k] 0.95)) { $sure = $false } }
    $ways = foreach ($first in $order) {
        $sums = New-Object System.Collections.ArrayList
        for ($r = 0; $r -lt $runs.Count; $r++) {
            $run = $runs[$r]
            $place = $places[$r]
            for ($i = 0; $i -le $run.Count - $Outputs; $i++) {
                if ($place[$i] -ne $first) { continue }
                $seen = @{}
                $sum = 0.0
                for ($k = $i; $k -lt $i + $Outputs; $k++) {
                    $seen[$place[$k]] = $true
                    $sum = if ($null -eq $sum -or $null -eq $run[$k].Gpu) { $null } else { $sum + $run[$k].Gpu }
                }
                if ($seen.Count -eq $Outputs) { [void] $sums.Add($sum) }
            }
        }
        @{ Sums = $sums }
    }
    return @{ Sure = $sure; Runs = $runs.Count; Ways = @($ways) }
}

# K5 from PresentMon's frames of the open project alone. PlayMap shows each of its frames on every output in turn, so <Outputs> presents one
# after another are one frame: as many as there are swap chains, or, where PresentMon tells no output from another, <Pictures>, the windows
# PlayMap had open ($null where that is not known). PresentMon counts the graphics card's time for the whole program and begins again at
# every present, so one frame's time is the sum over its presents. There is no record beside PresentMon's: what is missing is what its own rows
# point at, and an output's time without a row at either end. A pace that was not kept is said and is no missing row. <Hags> is the reading
# of hardware-accelerated GPU scheduling, with which GPU times read high.
function Get-LabWatchAnswer($Read, [long] $Frequency, $Hags, $Pictures) {
    if ($Read.Why) { return New-LabBlocked 'K5' $Read.Why }
    $all = @($Read.Frames)
    $last = $all[$all.Count - 1].At
    if (($last - $all[0].At) / $Frequency -lt 0.9 * $script:Seconds) { return New-LabBlocked 'K5' (New-LabReason 'watched-short') }
    $from = $all[0].At + $script:Settle * $Frequency
    $frames = @($all | Where-Object { $_.At -ge $from })
    $modes = Get-LabModeAnswer $frames
    if ($modes.Unseen) { return New-LabBlocked 'K5' $modes.Why }
    $told = @($all | ForEach-Object { $_.Output } | Sort-Object -Unique)
    $named = $told[0] -ne 0
    if (-not $named -and ($null -eq $Pictures -or $Pictures -lt 1)) {
        $answer = New-LabBlocked 'K5' (New-LabReason 'outputs-not-told')
        $answer['rows'] = @{ 'modes.csv' = $modes.Rows }
        return $answer
    }
    $outputs = if ($named) { $told.Count } else { [int] $Pictures }
    # How many presents of one row of outputs.csv make one frame.
    $step = if ($named) { 1 } else { $outputs }
    $rows = New-Object System.Collections.ArrayList
    $holes = New-Object System.Collections.ArrayList
    $missed = 0
    $slow = $null
    foreach ($output in $told) {
        $every = @($all | Where-Object { $_.Output -eq $output })
        $own = @($every | Where-Object { $_.At -ge $from })
        if ($step -eq 1) {
            # PresentMon's own time since the present before, so that rows its file lacks do not change it.
            $paces = @($own | Where-Object { $null -ne $_.Between -and $_.Between -gt 0 } | ForEach-Object { $_.Between })
            if ($paces.Count -eq 0) { return New-LabBlocked 'K5' (New-LabReason $(if ($own.Count) { 'no-column' } else { 'watched-short' }) @{ column = 'MsBetweenPresents' }) }
            $pace = Get-LabRank $paces 0.5
        }
        elseif ($own.Count -le $step) { return New-LabBlocked 'K5' (New-LabReason 'watched-short') }
        else { $pace = Get-LabPace $own $step $Frequency }
        $fit = { param([long] $Ticks) $step * [int] [Math]::Floor($Ticks * 1000.0 / $Frequency / $pace) }
        # An output that has a row before <from> has a hole wherever one is missing after it.
        $missing = $(if ($every[0].At -ge $from) { & $fit ($every[0].At - $from) } else { 0 }) + (& $fit ($last - $own[$own.Count - 1].At))
        foreach ($hole in @(Get-LabHoles $every ($pace / $step) $from $Frequency)) { $missing += $hole.Missing; [void] $holes.Add($hole.At) }
        if ($own.Count -lt $script:Whole * ($own.Count + $missing)) { return New-LabBlocked 'K5' (New-LabReason 'frames-missing' @{ read = $own.Count; expected = $own.Count + $missing }) }
        $missed += $missing
        $usual = & $fit ($last - $from)
        if ($own.Count -lt $script:Whole * $usual -and ($null -eq $slow -or $own.Count / $usual -lt $slow.read / $slow.usual)) { $slow = @{ read = $own.Count; usual = $usual } }
        $times = @($own | Where-Object { $null -ne $_.Gpu } | ForEach-Object { $_.Gpu })
        $row = [ordered]@{ output = [int] $output; frames = $own.Count; fps = [Math]::Round(1000.0 / $pace, 2); gpu_ms_p50 = $null; gpu_ms_p99 = $null }
        if ($times.Count) { $row['gpu_ms_p50'] = [Math]::Round((Get-LabRank $times 0.5), 3); $row['gpu_ms_p99'] = [Math]::Round((Get-LabRank $times 0.99), 3) }
        [void] $rows.Add($row)
    }
    $rate = if (@($rows | Where-Object { $_['fps'] -gt 55 }).Count) { 60 } else { 50 }
    $limit = $script:Targets[$rate]
    $times = Get-LabFrameTimes $frames $outputs $named $holes.ToArray()
    $whole = $times.Ways[0].Sums.Count
    # The 99th percentile for each present that could be a frame's first: the one that is, where that is sure.
    $each = @(foreach ($way in $times.Ways) {
            $sums = @($way.Sums | Where-Object { $null -ne $_ })
            if ($sums.Count -and $sums.Count -ge $script:Whole * $whole) { [Math]::Round((Get-LabRank $sums 0.99), 3) }
            if ($times.Sure) { break }
        })
    # A missing row costs the frame it was of, and the first and the last can be cut by the ends of the record.
    $loose = $frames.Count - $outputs * ($whole + $missed + 2)
    $why = ''
    if ($loose -gt (1 - $script:Whole) * $frames.Count) { $why = New-LabReason 'frames-not-told' }
    elseif ($each.Count -lt $(if ($times.Sure) { 1 } else { $outputs })) { $why = New-LabReason 'gpu-time-not-read' }
    # Where it is not sure, what is so whichever it is stands, and the largest of the figures is given. Rows that no output is told of
    # begin again after each hole, at any of them.
    elseif (-not $times.Sure -and -not $named -and $times.Runs -gt 1) { $why = New-LabReason 'frames-not-told' }
    else {
        $time = ($each | Measure-Object -Maximum).Maximum
        if (@($each | Where-Object { ($_ -le $limit) -ne ($time -le $limit) }).Count) { $why = New-LabReason 'frames-not-told' }
    }
    if ($why) {
        # What was seen of the ways to the display is kept in its file. A line without its GPU time gives no figure and no answer.
        foreach ($row in $rows) { $row['gpu_ms_p50'] = $null; $row['gpu_ms_p99'] = $null }
        $answer = New-LabBlocked 'K5' $why
        $answer['rows'] = @{ 'modes.csv' = $modes.Rows; 'outputs.csv' = $rows.ToArray() }
        return $answer
    }
    $answer = New-LabResult 'K5' $(if ($modes.Why) { 'FAIL' } else { 'PASS' }) $modes.Why
    $answer['target'] = if ($time -le $limit) { 'within' } else { 'over' }
    $answer['figures'] = @($modes.Figures) + @([ordered]@{ name = 'gpu_time_p99'; value = $time; unit = 'ms' }, [ordered]@{ name = 'gpu_time_target'; value = $limit; unit = 'ms' })
    $answer['rows'] = @{ 'modes.csv' = $modes.Rows; 'outputs.csv' = $rows.ToArray() }
    $notes = @(New-LabReason 'gpu-target' @{ value = $time; word = $answer['target']; ms = $limit; fps = $rate })
    if (-not $named -and $outputs -gt 1) { $notes += New-LabReason 'outputs-together' @{ outputs = $outputs } }
    if ($null -ne $slow) { $notes += New-LabReason 'pace-not-kept' $slow }
    if (-not $Hags['read']) { $notes += New-LabReason 'hags-not-read' } elseif ($Hags['value'] -eq 'on') { $notes += New-LabReason 'hags-on' }
    $answer['notes'] = $notes
    return $answer
}

# --------------------------------------------------------------------------------------------------------------------- PresentMon itself

# What PresentMon is told: the programs it may record, by name or by number and never all of them; a session of this run's own name, because
# one left behind by a crash keeps its name; a time after which it ends by itself; and to record nothing of the keyboard and the mouse.
function Get-LabCaptureArguments([string] $Run, [string] $File, [int] $Seconds, [string[]] $Of) {
    return @($Of) + @('--session_name', "PlayMapLab-$($Run.Substring($Run.Length - 6))", '--output_file', $File, '--timed', "$Seconds", '--terminate_after_timed',
        '--no_console_stats', '--no_track_input', '--qpc_time', '--write_display_metadata')
}

# The act itself, by itself so that a test can answer for Windows and for the person.
$script:Begin = { param($How) [System.Diagnostics.Process]::Start($How) }

# Starts PresentMon as administrator: Windows asks the person, once. @{ Process; Reason }. Its file is held open for reading from before its
# hash is read until it runs, so that the program that starts is the one that was read, and nothing but its licence may lie beside it.
# <Plain> starts it as any program: a test's made-up one, and never the real kit's.
function Start-LabCapture([string] $Exe, [string[]] $Arguments, [string] $Sha256, [bool] $Plain) {
    $held = [System.IO.File]::Open($Exe, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
        $beside = @(Get-ChildItem -LiteralPath (Split-Path -Parent $Exe) -Force | Where-Object { $_.Name -ne (Split-Path -Leaf $Exe) -and $_.Name -ne 'LICENSE.txt' })
        if ((Get-LabHash $Exe) -cne $Sha256 -or $beside.Count -gt 0) { return @{ Process = $null; Reason = New-LabReason 'other-presentmon' } }
        $how = New-Object System.Diagnostics.ProcessStartInfo
        $how.FileName = $Exe
        $how.Arguments = @($Arguments | ForEach-Object { Format-LabArgument $_ }) -join ' '
        $how.WorkingDirectory = Split-Path -Parent $Exe
        if ($Plain) { $how.UseShellExecute = $false; $how.CreateNoWindow = $true }
        else { $how.UseShellExecute = $true; $how.Verb = 'runas'; $how.WindowStyle = 'Hidden' }
        try { return @{ Process = (& $script:Begin $how); Reason = '' } }
        catch {
            $code = Get-LabWindowsCode $_
            if ($code -eq 1223) { return @{ Process = $null; Reason = New-LabReason 'presentmon-declined' } }
            if (4551, 1260, 225 -contains $code) { return @{ Process = $null; Reason = New-LabReason 'blocked' } }
            throw
        }
    }
    finally { $held.Dispose() }
}

# Waits until PresentMon has ended and its file can be read, <LimitMs> at most: Windows may not say of a program that is administrator whether
# it has ended, and the file is its alone until then. <Look> is asked every 2 seconds and stops the wait with its reason.
function Wait-LabCapture($Process, [string] $File, [int] $LimitMs, [scriptblock] $Look) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $next = 0
    while ($true) {
        if ($null -ne $Look -and $clock.ElapsedMilliseconds -ge $next) {
            $next = $clock.ElapsedMilliseconds + 2000
            $why = & $Look
            if ($why) { return $why }
        }
        $ended = $false
        if ($null -eq $Process) { Start-Sleep -Milliseconds 250 }
        else { try { $ended = $Process.WaitForExit(250) } catch [System.ComponentModel.Win32Exception] { Start-Sleep -Milliseconds 250 } catch [System.InvalidOperationException] { Start-Sleep -Milliseconds 250 } }
        $late = $clock.ElapsedMilliseconds -ge $LimitMs
        if ($ended -or $late) {
            if (-not (Test-Path -LiteralPath $File)) { return '' }
            try { [System.IO.File]::Open($File, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read).Dispose(); return '' }
            catch [System.IO.IOException] { if ($late) { return New-LabReason 'took-too-long' } }
        }
    }
}

# --------------------------------------------------------------------------------------------------------------------- running a group

# Runs the lines <Ids> of one group (K3 and L4, or K5) and gives each one's result by its id. <Run> has Kit, Parts, Raw (the run's raw folder),
# Name (the run's), Read (the open programs), Power (the power now), Hags, AnswerMs, Say, Display (the one chosen, for K3 and L4), Displays
# (their reading now), Pictures (how many windows a program's outputs have open now, or $null), Plain and Sha256. The gate, and for the picture
# lines the power and the chosen display, are asked before PresentMon is started, before each picture and every 2 seconds beside it.
function Invoke-LabPresentLines([string[]] $Ids, $Run) {
    $watch = $Ids -contains 'K5'
    $allow = if ($watch) { 'idle' } else { 'none' }
    $onWindows = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
    $fit = { $no = Test-LabMains (& $Run.Power); if ($no) { $no } else { Test-LabDisplay (& $Run.Displays) $Run.Display } }
    $done = @{}
    $shown = @{}
    $why = @{}
    $started = $null
    $rows = @{}
    $clear = {
        $gate = Get-LabGate $Run.Read $Run.Kit $Run.AnswerMs
        $no = Test-LabMayRun $gate $allow
        if (-not $no -and -not $watch) { $no = & $fit }
        $pictures = $null
        if (-not $no -and $watch) {
            # A project watched must still be the one PlayMap that was open, on as many outputs.
            $then = $rows['K5']
            $same = @($gate.Engines).Count -eq 1 -and ($null -eq $then -or $gate.Engines[0].Id -eq $then.Id)
            if ($same) { $pictures = & $Run.Pictures $gate.Engines[0].Id }
            if ($same -and $null -ne $then -and $null -ne $then.Pictures) { $same = $pictures -eq $then.Pictures }
            if (-not $same) { $no = New-LabReason $(if ($null -ne $then) { 'watched-short' } else { 'playmap-not-open' }) }
        }
        return @{ Why = $no; Gate = $gate; Pictures = $pictures }
    }
    $folder = Join-Path $Run.Raw 'presentmon'
    $file = Join-Path $folder 'presentmon.csv'
    $command = @()
    $capture = $null
    $clock = $null
    $timed = if ($watch) { $script:Seconds } else { 5 + $Ids.Count * ($script:Seconds + $script:Start) }
    try {
        [void] (New-Item -ItemType Directory -Path $folder)
        $now = & $clear
        if ($now.Why) { foreach ($id in $Ids) { $done[$id] = New-LabResult $id 'NOT RUN' $now.Why }; return $done }
        $of = if ($watch) { @('--process_id', "$($now.Gate.Engines[0].Id)") } else { @('--process_name', 'PlayMap.Bench.Present.exe') }
        $command = @(Get-LabCaptureArguments $Run.Name $file $timed $of)
        & $Run.Say '  Windows asks now whether PresentMon may make changes. It makes none: say yes and it only watches. Say no and nothing here is run.'
        $asked = [DateTime]::UtcNow
        $capture = Start-LabCapture $Run.Parts['presentmon'] $command $Run.Sha256 $Run.Plain
        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        if ($capture.Reason) {
            $blocked = $capture.Reason -ceq (New-LabReason 'blocked')
            foreach ($id in $Ids) {
                $done[$id] = New-LabResult $id $(if ($blocked) { 'BLOCKED' } else { 'NOT RUN' }) $capture.Reason
                if ($blocked) { $done[$id]['started_utc'] = Format-LabUtc $asked; $done[$id]['ended_utc'] = Format-LabUtc ([DateTime]::UtcNow) }
            }
            return $done
        }
        if ($onWindows) { Import-LabNative; [LabKit.Machine]::StayAwake($true) }

        if ($watch) {
            $started = [DateTime]::UtcNow
            $rows['K5'] = @{ Started = $started; Argv = @($Run.Parts['presentmon']) + $command; Id = $now.Gate.Engines[0].Id; Pictures = $now.Pictures }
            & $Run.Say "  It watches PlayMap for $($script:Seconds) seconds. Let your project play as it would in the show, and leave PlayMap alone."
        }
        else {
            foreach ($id in $Ids) {
                $now = & $clear
                if ($now.Why) { $done[$id] = New-LabResult $id 'NOT RUN' $now.Why; continue }
                $raw = Join-Path $Run.Raw $id
                [void] (New-Item -ItemType Directory -Path $raw)
                $d = $Run.Display
                $hz = if ($null -ne $d['hz']) { [Math]::Min(600, [Math]::Max(1, [int] [Math]::Round([double] $d['hz']))) } else { 60 }
                $arguments = @('--path', $script:BenchPaths[$id], '--at', "$($d['x']),$($d['y']),$($d['width']),$($d['height'])", '--seconds', "$($script:Seconds)",
                    '--flash', "$(Get-LabFlash $hz)", '--hz', "$hz", '--out', (Join-Path $raw 'bench.csv'))
                & $Run.Say "  ${id}: the display goes black and flashes white once a second, for $($script:Seconds) seconds, and comes back by itself. Leave the mouse and the keyboard alone."
                & $Run.Say '  If it is the wrong display, close this window: the picture ends with it.'
                $rows[$id] = @{ Started = [DateTime]::UtcNow; Argv = @($Run.Parts['bench']) + $arguments; Hz = $hz; Id = 0 }
                $process = Start-LabProgram $Run.Parts['bench'] $arguments $raw 'bench'
                $rows[$id].Id = $process.Id
                $end = Wait-LabProgram $process $Run.Read $Run.Kit 'none' (1000 * ($script:Seconds + 4 * $script:Start)) 2000 $Run.AnswerMs $null 250 $fit
                $rows[$id]['Ended'] = [DateTime]::UtcNow
                $why[$id] = if ($end.Reason) { $end.Reason } elseif ($process.ExitCode -eq 2) { New-LabReason 'display-gone' } elseif ($process.ExitCode -ne 0) { New-LabReason 'would-not-start' } else { & $fit }
            }
        }
        $open = @($rows.Keys | Where-Object { -not $why[$_] })
        if ($open.Count) {
            $left = [Math]::Max(0, $timed * 1000 - $clock.ElapsedMilliseconds)
            if (-not $watch) { & $Run.Say "  PresentMon finishes its record. That takes up to $([int] [Math]::Ceiling($left / 1000)) seconds more." }
            $look = if (-not $watch) { $null } else { {
                    $now = & $clear
                    if ($now.Gate.Verdict -ne 'refused') { return $now.Why }
                    New-LabReason 'armed-during' @{ app = $(if (@($now.Gate.Apps).Count) { $now.Gate.Apps[0] } else { 'A show program' }) }
                } }
            $stopped = Wait-LabCapture $capture.Process $file ($left + 30000) $look
            foreach ($id in $open) { $why[$id] = $stopped }
        }
    }
    catch {
        Write-LabRawFault $Run.Raw $_
        $fault = Get-LabFaultReason $_
        foreach ($id in $Ids) { if (-not $done.ContainsKey($id) -and -not $why[$id]) { $why[$id] = $fault }; if (-not $done.ContainsKey($id) -and -not $rows.ContainsKey($id)) { $rows[$id] = @{ Started = [DateTime]::UtcNow; Argv = @(); Id = 0 } } }
    }
    finally {
        Invoke-LabStep $Run.Raw { Stop-LabPrograms }
        if ($onWindows -and $null -ne $clock) { Invoke-LabStep $Run.Raw { [LabKit.Machine]::StayAwake($false) } }
        if ($null -ne $capture -and $null -ne $capture.Process) {
            $left = $timed - [int] $clock.Elapsed.TotalSeconds
            $runs = $true
            try { $runs = -not $capture.Process.HasExited } catch { $runs = $left -gt 0 }
            # Why there is no record, for a person who asks: 6 is a recording Windows did not let it begin.
            if (-not $runs) { Invoke-LabStep $Run.Raw { [System.IO.File]::WriteAllText((Join-Path $folder 'exit.txt'), "$($capture.Process.ExitCode)") } }
            if ($runs -and $left -gt 0) { & $Run.Say "  PresentMon still records. The kit cannot stop it, because it runs as administrator. It ends by itself in about $left seconds." }
        }
    }
    foreach ($id in $Ids) {
        if ($done.ContainsKey($id)) { continue }
        $own = $rows[$id]
        $answer = $null
        try {
            if (-not $why[$id]) {
                $read = Read-LabFrames $file $own.Id
                $answer = switch ($id) {
                    'K3' { Get-LabGlAnswer (Read-LabBench ([System.IO.Path]::Combine($Run.Raw, $id, 'bench.csv'))) $read $Run.Display['hz'] }
                    'L4' { Get-LabTimedAnswer (Read-LabBench ([System.IO.Path]::Combine($Run.Raw, $id, 'bench.csv'))) $read $own.Hz }
                    'K5' { Get-LabWatchAnswer $read ([System.Diagnostics.Stopwatch]::Frequency) $Run.Hags $own.Pictures }
                }
            }
        }
        catch { Write-LabRawFault $Run.Raw $_; $why[$id] = New-LabReason 'own-fault' }
        if ($null -eq $answer) { $answer = New-LabBlocked $id $why[$id] }
        $answer['started_utc'] = Format-LabUtc $own.Started
        $answer['ended_utc'] = Format-LabUtc $(if ($own['Ended']) { $own['Ended'] } else { [DateTime]::UtcNow })
        $hide = @{ Kit = $Run.Kit; Raw = (Join-Path $Run.Raw $id) }
        $answer['argv'] = @(foreach ($a in $own.Argv) { Hide-LabFolder $a $hide })
        $done[$id] = $answer
    }
    return $done
}

Export-ModuleMember -Function '*-Lab*'
