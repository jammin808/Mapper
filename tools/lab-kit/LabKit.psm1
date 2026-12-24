# The lab kit's evidence: what may be kept, how it is written, and the check of the finished folder.
#
# Nothing is copied into the evidence folder. Every file in it is written afresh from the fields and columns named here, each with a type;
# a value that does not fit its type fails its line, and is never blanked and passed. The finished folder is then searched for this
# machine's own names and addresses and for what looks like a secret. A person still reads it before it is committed.
#
# Runs in Windows PowerShell 5.1 and in PowerShell 7, on Windows and (for selfcheck.ps1) on Linux. ASCII only: 5.1 reads a script
# without a byte-order mark in the machine's own code page.
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$script:Results = 'PASS', 'FAIL', 'BLOCKED', 'NOT RUN'
$script:Utf8 = New-Object System.Text.UTF8Encoding $false
$script:Invariant = [System.Globalization.CultureInfo]::InvariantCulture

# ---------------------------------------------------------------------------------------------------------------- the types of a value

# A text's pattern, by the name of its type. Each is matched whole, letter case kept.
$script:Patterns = @{
    'device-name'    = '[A-Za-z0-9][A-Za-z0-9 ()/.,;:+_@-]{0,119}'
    'driver-version' = '\d{1,5}(\.\d{1,5}){1,4}'
    'display'        = 'DISPLAY\d{1,2}'
    'windows-word'   = '[A-Za-z0-9 ]{1,40}'
    'build'          = '\d{4,6}(\.\d{1,6})?'
    'release'        = '\d\dH\d|\d{4}'
    'utc'            = '\d{4}-\d\d-\d\d \d\d:\d\d:\d\d(\.\d{1,3})?Z'
    'sha256'         = '[0-9a-f]{64}'
    'hex4'           = '[0-9a-f]{4}'
    'file'           = '(lines/[KL]\d{1,2}/)?[a-z0-9-]{1,40}\.(csv|json)'
    'program'        = '[A-Za-z0-9.-]{1,60}\.(exe|dll|mov)'
    'run'            = 'lab-\d{8}-[a-z0-9]{6}'
    'line'           = '[KL]\d{1,2}'
    'version'        = '\d{1,5}(\.\d{1,5}){0,3}|from a checkout'
    'commit'         = '[0-9a-f]{40}|not said'
    'figure'         = '[a-z0-9_]{1,40}(\.[a-z0-9_]{1,40}){0,4}'
    'word'           = '[a-z0-9_-]{1,40}'
    'heading'        = '[A-Za-z]{1,40}'
    'app'            = 'PlayMap|Patterns|Stagewatch|AGMessage|A show program'
    # A folder of the machine is written <kit>, <raw> or <temp>; any other path fails.
    'argument'       = '(<kit>|<raw>|<temp>)?[A-Za-z0-9_./:=,+-]{0,160}'
}

# What no text of the machine's may hold, whatever its type lets through: a path, a link, an address, a mail address, a pairing token
# (Show Bus 13.5.1: three fours of letters and digits; PlayMap's and Patterns' tokens are shown so), a long run of hexadecimal digits.
$script:Never = @(
    @{ What = 'a path'; Pattern = '\\|(?i)/(users|home)/|(?i)\b[a-z]:/' }
    @{ What = 'a link'; Pattern = '://' }
    @{ What = 'a mail address'; Pattern = '[A-Za-z0-9._-]+@[A-Za-z0-9-]+\.[A-Za-z]' }
    @{ What = 'a network address'; Pattern = '(?<![\d.])(?!127\.0\.0\.1(?!\d))(25[0-5]|2[0-4]\d|1?\d?\d)(\.(25[0-5]|2[0-4]\d|1?\d?\d)){3}(?![\d.])' }
    # Eight groups, or fewer round a '::'. Four is where it starts, so that a time of day (three) is not one.
    @{ What = 'a network address'; Pattern = '(?i)(?<![0-9a-f:])([0-9a-f]{1,4}:){3,7}[0-9a-f]{1,4}(?![0-9a-f])|[0-9a-f]::|::[0-9a-f]' }
    @{ What = 'a hardware address'; Pattern = '(?i)(?<![0-9a-f])[0-9a-f]{2}([:-][0-9a-f]{2}){5}(?![0-9a-f])' }
    @{ What = 'a pairing token'; Pattern = '(?<![A-Za-z0-9])[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}(?![A-Za-z0-9])' }
    @{ What = 'a long key'; Pattern = '(?i)[0-9a-f]{32}' }
)

# ------------------------------------------------------------------------------------------------------------------- the kit's own words

# Every reason a row can give, by its code. A slot is filled only by a value of its type, so no error text of a program and no name
# reaches the folder through a reason.
$script:Reasons = @{
    'table'             = @{ Text = ''; Slots = @{} }
    'not-built'         = @{ Text = 'This version of the kit cannot run this line yet.'; Slots = @{} }
    'not-agreed'        = @{ Text = 'You did not say yes to it.'; Slots = @{} }
    'value-not-allowed' = @{ Text = 'It ran, but the value of {column} in {file} is not one the kit may keep. The raw folder has it.'; Slots = @{ column = 'figure'; file = 'file' } }

    # The gate's. None says who armed a show: that can be a person's name.
    'gate-armed'        = @{ Text = '{app} is armed for a show.'; Slots = @{ app = 'app' } }
    'gate-live'         = @{ Text = '{app} is live.'; Slots = @{ app = 'app' } }
    'gate-timer'        = @{ Text = '{app} has a timer that is not idle.'; Slots = @{ app = 'app' } }
    'gate-output'       = @{ Text = '{app} has its output window open.'; Slots = @{ app = 'app' } }
    'gate-stuck'        = @{ Text = '{app} says it is stuck, so what it shows may be old.'; Slots = @{ app = 'app' } }
    'gate-silent'       = @{ Text = '{app} is open and did not answer when the kit asked whether a show runs.'; Slots = @{ app = 'app' } }
    'gate-code'         = @{ Text = '{app} is open and would not say whether a show runs (code {code}).'; Slots = @{ app = 'app'; code = 'integer' } }
    'gate-refused'      = @{ Text = '{app} is open and would not say whether a show runs.'; Slots = @{ app = 'app' } }
    'gate-unread'       = @{ Text = '{app} is open and the kit could not read its answer.'; Slots = @{ app = 'app' } }
    'gate-missing'      = @{ Text = '{app} is open and its answer does not say whether a show runs (no {field}).'; Slots = @{ app = 'app'; field = 'word' } }
    'gate-no-door'      = @{ Text = '{app} is open and the kit has no way to ask it whether a show runs.'; Slots = @{ app = 'app' } }
    'gate-hidden'       = @{ Text = '{app} is open and Windows does not let the kit see how it runs.'; Slots = @{ app = 'app' } }
    'gate-no-engine'    = @{ Text = '{app} is open here with no player of its own to ask. Its show may run on another computer.'; Slots = @{ app = 'app' } }
    'kit-open'          = @{ Text = 'A PlayMap or a measuring program from the kit''s own folder is open, and this run of the kit did not start it. Close it first.'; Slots = @{} }
    'gate-blind'        = @{ Text = 'The kit could not read which programs are open.'; Slots = @{} }
    'close-first'       = @{ Text = '{app} is open. Close it first.'; Slots = @{ app = 'app' } }
    'opened-during'     = @{ Text = '{app} was opened while this ran, so the kit stopped it.'; Slots = @{ app = 'app' } }
    'armed-during'      = @{ Text = 'The kit could no longer be sure that no show runs ({app}), so it stopped this.'; Slots = @{ app = 'app' } }

    # The plan's: what a line needs and this machine or this moment does not have. What was not read is never said as absent.
    'no-program'        = @{ Text = 'This folder does not hold all it needs ({program} is missing).'; Slots = @{ program = 'word' } }
    'no-gpu'            = @{ Text = 'This computer has no graphics card the kit can measure.'; Slots = @{} }
    'gpu-not-read'      = @{ Text = 'The kit could not read which graphics card this computer has.'; Slots = @{} }
    'no-rtx'            = @{ Text = 'It needs an NVIDIA RTX graphics card.'; Slots = @{} }
    'on-battery'        = @{ Text = 'This computer runs on its battery. Plug it in first.'; Slots = @{} }
    'power-not-read'    = @{ Text = 'The kit could not read whether this computer is plugged in.'; Slots = @{} }
    'playmap-not-open'  = @{ Text = 'It watches your own project. Open it in PlayMap first, not armed.'; Slots = @{} }

    # A line's that started.
    'other-probe'       = @{ Text = 'The measuring program in this folder is not the one this kit knows.'; Slots = @{} }
    'blocked'           = @{ Text = 'Windows did not let the kit start one of its programs. The kit does not work around that.'; Slots = @{} }
    'would-not-start'   = @{ Text = 'One of the kit''s programs did not start or did not come to its end. The raw folder has what it said.'; Slots = @{} }
    'own-fault'         = @{ Text = 'The kit met a fault of its own in this line. The raw folder has it.'; Slots = @{} }
    'leg-not-whole'     = @{ Text = 'Reading {place} did not come to its end. The raw folder has why.'; Slots = @{ place = 'integer' } }
    'leg-late'          = @{ Text = 'On reading {place} the load came too late to be measured.'; Slots = @{ place = 'integer' } }
    'software-drawn'    = @{ Text = 'On reading {place} the processor drew the pictures, not a graphics card, so nothing here says what PlayMap costs on one.'; Slots = @{ place = 'integer' } }
    'class-not-read'    = @{ Text = 'On reading {place} Windows did not say that PlayMap kept the priority it was given.'; Slots = @{ place = 'integer' } }
    'figure-missing'    = @{ Text = 'Reading {place} has no {column}.'; Slots = @{ place = 'integer'; column = 'figure' } }
    'desk-not-open'     = @{ Text = 'On reading {place} PlayMap''s window was not open and connected in time.'; Slots = @{ place = 'integer' } }
    'desk-not-in-front' = @{ Text = 'On reading {place} another window was in front of PlayMap''s for part of the time.'; Slots = @{ place = 'integer' } }
    'desk-not-watched'  = @{ Text = 'On reading {place} the kit could not see for part of the time which window was in front.'; Slots = @{ place = 'integer' } }
    'not-playing'       = @{ Text = 'On reading {place} PlayMap no longer played all of its films at the end.'; Slots = @{ place = 'integer' } }
    'mains-gone'        = @{ Text = 'This computer went onto its battery while this ran, so the kit stopped it.'; Slots = @{} }
    'mains-not-read'    = @{ Text = 'The kit could no longer read whether this computer is plugged in, so it stopped this.'; Slots = @{} }
    'took-too-long'     = @{ Text = 'It took far longer than it should, so the kit stopped it.'; Slots = @{} }

    # The picture lines' and the watch line's.
    'displays-not-read'   = @{ Text = 'The kit could not read which displays this computer has.'; Slots = @{} }
    'no-display'          = @{ Text = 'This computer has no display the kit can tell apart from the others.'; Slots = @{} }
    'no-display-chosen'   = @{ Text = 'You did not choose a display.'; Slots = @{} }
    'display-gone'        = @{ Text = 'The display you chose was no longer there, or another one has taken its place.'; Slots = @{} }
    'presentmon-declined' = @{ Text = 'PresentMon was not allowed to run, so this was not measured.'; Slots = @{} }
    'other-presentmon'    = @{ Text = 'The PresentMon in this folder is not the one this kit was made with, so the kit did not start it.'; Slots = @{} }
    'no-frames'           = @{ Text = 'PresentMon recorded no frame of it.'; Slots = @{} }
    'no-column'           = @{ Text = 'PresentMon did not say {column}.'; Slots = @{ column = 'heading' } }
    'capture-unread'      = @{ Text = 'The kit could not read what PresentMon wrote.'; Slots = @{} }
    'frames-missing'      = @{ Text = 'PresentMon recorded {read} of {expected} frames, too few to answer from.'; Slots = @{ read = 'integer'; expected = 'integer' } }
    'no-record'           = @{ Text = 'The test picture left no record of its frames.'; Slots = @{} }
    'window-closed'       = @{ Text = 'The test picture was closed before its time was up.'; Slots = @{} }
    'watched-short'       = @{ Text = 'PlayMap, or one of its outputs, was not open for the whole of it.'; Slots = @{} }
    'software-picture'    = @{ Text = 'The processor drew the picture, not a graphics card, so nothing here says what a graphics card gets.'; Slots = @{} }
    'not-on-rtx'          = @{ Text = 'Another graphics card than the RTX one drives the display you chose.'; Slots = @{} }
    'outputs-not-told'    = @{ Text = 'Neither PresentMon nor Windows said how many outputs PlayMap has open, so the time for one frame is not known. How the frames went to the display is in this line''s files.'; Slots = @{} }
    'frames-not-told'     = @{ Text = 'The record does not show which pictures of PlayMap''s outputs made one frame, so the time for one frame is not known. How the frames went to the display is in this line''s files.'; Slots = @{} }
    'did-not-wait'        = @{ Text = 'The test picture ran at {fps} frames a second on a display of {hz}: it did not wait for the display, as PlayMap does in a show. A setting of the graphics driver can do that.'; Slots = @{ fps = 'integer'; hz = 'integer' } }
    'gpu-time-not-read'   = @{ Text = 'PresentMon did not say how long the graphics card worked, so that is not known. How the frames went to the display is in this line''s files.'; Slots = @{} }
    'not-independent'     = @{ Text = 'Only {percent} percent of the frames went straight to the display (Independent Flip).'; Slots = @{ percent = 'number' } }
    'legacy-flip'         = @{ Text = 'Windows gave {percent} percent of the frames Hardware: Legacy Flip. Those skip the desktop too, but they are not the Independent Flip this line asks for.'; Slots = @{ percent = 'number' } }
    'not-shown'           = @{ Text = 'Only {percent} percent of the frames reached a display at all.'; Slots = @{ percent = 'number' } }
    'buffers-refused'     = @{ Text = 'Windows refused to show Direct3D 12 buffers this way.'; Slots = @{} }
    'not-at-target'       = @{ Text = 'Only {percent} percent of the frames were shown at the time they were meant for.'; Slots = @{ percent = 'number' } }

    # Notes beside the figures.
    'gpu-target'          = @{ Text = 'Of every 100 frames, 99 took {value} ms or less on the graphics card. That is {word} the provisional target of {ms} ms for {fps} frames a second.'
        Slots = @{ value = 'number'; word = 'set:within|over'; ms = 'number'; fps = 'integer' } }
    'outputs-together'    = @{ Text = 'PresentMon did not say which of the {outputs} outputs each frame was for, so the shares are of all of them together.'; Slots = @{ outputs = 'integer' } }
    'pace-not-kept'       = @{ Text = 'PresentMon recorded {read} frames in a time that holds {usual} at PlayMap''s usual pace. PlayMap was late with some, or PresentMon missed them: its record does not say which.'
        Slots = @{ read = 'integer'; usual = 'integer' } }
    'taken-by-device'     = @{ Text = 'Windows took the first of the two ways the test picture asks: the Direct3D 12 device itself.'; Slots = @{} }
    'taken-by-queue'      = @{ Text = 'Windows refused the first of the two ways the test picture asks, the Direct3D 12 device itself, and took the second, its command queue.'; Slots = @{} }
    'hags-on'             = @{ Text = 'Hardware-accelerated GPU scheduling is on. With it, times on the graphics card read higher than they are.'; Slots = @{} }
    'hags-not-read'       = @{ Text = 'The kit could not read whether hardware-accelerated GPU scheduling is on. With it, times on the graphics card read higher than they are.'; Slots = @{} }
    'gap-not-shown'     = @{ Text = 'No difference between HIGH and NORMAL is shown in {figure}: two readings of one kind differ by more than the two kinds do.'; Slots = @{ figure = 'figure' } }
}

$script:SummaryText = @{
    Head      = 'Lab kit run'
    Read      = 'Read every file in this folder before you commit it: the repository is public. The kit has sent nothing anywhere.'
    Practice  = 'PRACTICE: some readings here were made up by a test. It is evidence of nothing.'
    ByFile    = 'The questions were answered by a file, not by a person.'
    NotRead   = 'not read'
    None      = 'none'
    Machine   = 'The machine'
    Lines     = 'The lines'
    Figures   = 'Figures'
    Notes     = 'What to know about them'
    Line      = '| Line | Result | Question | Reason |'
    Figure    = '| Line | Figure | Value | Unit |'
    NoFigure  = 'No line gave a figure.'
    Meaning   = 'PASS and FAIL answer the question. BLOCKED: it started and could not answer. NOT RUN: it never started.'
}

# --------------------------------------------------------------------------------------------------------------- the allow-list's fields

# A type is one of the names above, or number, integer, truth, set:a|b|c, reason, note, question, environment, target; a ? at its end lets
# the value be null (a cell be empty): what was not read or not carried is never written as a zero. An array of one schema is a list.
$script:ReadingSchemas = [ordered]@{
    windows           = [ordered]@{ read = 'truth'; edition = 'windows-word?'; home = 'truth?'; release = 'release?'; build = 'build?' }
    chassis           = [ordered]@{ read = 'truth'; value = 'set:laptop|desktop|other?' }
    cpu               = [ordered]@{ read = 'truth'; name = 'device-name?'; threads = 'integer?' }
    memory            = [ordered]@{ read = 'truth'; gigabytes = 'number?' }
    power             = [ordered]@{ read = 'truth'; source = 'set:mains|battery?'; battery = 'truth?' }
    power_plan        = [ordered]@{ read = 'truth'; value = 'set:balanced|high performance|power saver|ultimate performance|other?' }
    hags              = [ordered]@{ read = 'truth'; value = 'set:on|off|not set?' }
    smart_app_control = [ordered]@{ read = 'truth'; value = 'set:on|off|evaluating|not set?' }
    pending_restart   = [ordered]@{ read = 'truth'; items = @('set:Windows Update|component servicing|files waiting to be replaced') }
    adapters          = [ordered]@{ read = 'truth'; items = @([ordered]@{ kind = 'set:gpu|software|other'; vendor = 'set:NVIDIA|AMD|Intel|other'
            name = 'device-name'; vendor_id = 'hex4?'; device_id = 'hex4?'; driver = 'driver-version?' }) }
    displays          = [ordered]@{ read = 'truth'; items = @([ordered]@{ name = 'display'; x = 'integer'; y = 'integer'; width = 'integer'; height = 'integer'
            hz = 'number?'; connector = 'set:HDMI|DisplayPort|embedded|DVI|VGA|indirect|other|not said'; primary = 'truth'; mirrored = 'truth' }) }
}

$script:HardwareSchema = [ordered]@{ kit = 'set:PlayMap lab kit'; run = 'run'; practice = 'truth' }
foreach ($name in $script:ReadingSchemas.Keys) { $script:HardwareSchema[$name] = $script:ReadingSchemas[$name] }
$script:HardwareSchema['programs'] = @([ordered]@{ name = 'program'; sha256 = 'sha256' })

$script:ManifestSchema = [ordered]@{
    kit = 'set:PlayMap lab kit'; version = 'version'; commit = 'commit'; run = 'run'; practice = 'truth'
    answered_by = 'set:a person|a file'; started_utc = 'utc'; ended_utc = 'utc'
    lines = @([ordered]@{
            id = 'line'; result = 'set:PASS|FAIL|BLOCKED|NOT RUN'; reason = 'reason?'; question = 'question'; environment = 'environment'
            argv = @('argument'); started_utc = 'utc?'; ended_utc = 'utc?'
            files = @([ordered]@{ name = 'file'; sha256 = 'sha256' })
            figures = @([ordered]@{ name = 'figure'; value = 'number'; unit = 'set:processors|fps|frames|ms|per 1000|percent' })
            notes = @('reason'); target = 'set:within|over?'
        })
}

# The CSV files a line may write, and their columns in order.
$script:LegColumns = [ordered]@{
    place = 'integer'; kind = 'set:baseline|high-n1|node-high|node-normal|node-high-load|node-normal-load'; counted = 'truth'
    started_utc = 'utc?'; class_asked = 'set:high|normal?'; class_at_work = 'set:High|Normal?'; class_at_end = 'set:High|Normal?'
    renderer = 'device-name?'; processors = 'integer?'; node_processors = 'number?'; fps_at_end = 'number?'; output_late_10s = 'integer?'
    frame_ms_p95 = 'number?'; missed_vblanks = 'integer?'; decoders = 'integer?'; decode_dropped = 'integer?'; decode_late = 'integer?'
    decode_ms_p95 = 'number?'; beside_missed_per_1000 = 'number?'; beside_late_p99_ms = 'number?'; beside_late_max_ms = 'number?'
    beside_tick_late_p99_ms = 'number?'
}
$script:DeskLegColumns = [ordered]@{}
foreach ($name in $script:LegColumns.Keys) { $script:DeskLegColumns[$name] = $script:LegColumns[$name] }
$script:DeskLegColumns['desk_in_front'] = 'truth'
# How many of each output's frames that were shown went to the display each way, and the part of the graphics card's time that PresentMon gave
# to its presents. Output 0 is all the outputs together, where PresentMon tells none from another.
$script:ModeColumns = [ordered]@{ output = 'integer'; frames = 'integer'; percent = 'number'
    mode = 'set:Hardware: Legacy Flip|Hardware: Legacy Copy to front buffer|Hardware: Independent Flip|Composed: Flip|Composed: Copy with GPU GDI|Composed: Copy with CPU GDI|Hardware Composed: Independent Flip|Other' }
$script:OutputColumns = [ordered]@{ output = 'integer'; frames = 'integer'; fps = 'number'; gpu_ms_p50 = 'number?'; gpu_ms_p99 = 'number?' }
$script:LineFiles = @{
    K1 = @{ 'legs.csv' = $script:LegColumns }
    K2 = @{ 'legs.csv' = $script:DeskLegColumns }
    K3 = @{ 'modes.csv' = $script:ModeColumns }
    K5 = @{ 'modes.csv' = $script:ModeColumns; 'outputs.csv' = $script:OutputColumns }
    L4 = @{ 'modes.csv' = $script:ModeColumns }
}

function Get-LabReadingSchema { $script:ReadingSchemas }

# The columns of <line>'s file <name>, or nothing where the line may write no such file.
function Get-LabColumns([string] $Line, [string] $Name) {
    if ($script:LineFiles.ContainsKey($Line) -and $script:LineFiles[$Line].ContainsKey($Name)) { return $script:LineFiles[$Line][$Name] }
    return $null
}

# ------------------------------------------------------------------------------------------------------------------- checking one value

# Why the text <Value> may not be kept, or '' when nothing in it is forbidden.
function Get-LabForbidden([string] $Value) {
    foreach ($n in $script:Never) { if ($Value -cmatch $n.Pattern) { return $n.What } }
    return ''
}

# A reason's text from its code, each slot's value held to its type.
function New-LabReason([string] $Code, [hashtable] $Slots = @{}) {
    if (-not $script:Reasons.ContainsKey($Code) -or $Code -eq 'table') { throw "there is no reason '$Code'" }
    $reason = $script:Reasons[$Code]
    $text = $reason.Text
    foreach ($slot in $reason.Slots.Keys) {
        if (-not $Slots.ContainsKey($slot)) { throw "the reason '$Code' needs $slot" }
        $why = Test-LabValue $reason.Slots[$slot] $Slots[$slot]
        if ($why) { throw "the reason '$Code' cannot say ${slot}: $why" }
        $text = $text.Replace("{$slot}", (Format-LabCell $Slots[$slot]))
    }
    return $text
}

# Whether <Text> is one of the kit's reasons as it writes them, or a line's own reason from the table.
function Test-LabReason([string] $Text, $Table) {
    foreach ($line in $Table) { if ($line.Why -and $Text -ceq $line.Why) { return $true } }
    foreach ($code in $script:Reasons.Keys) {
        $reason = $script:Reasons[$code]
        if (-not $reason.Text) { continue }
        $pattern = [regex]::Escape($reason.Text)
        foreach ($slot in $reason.Slots.Keys) {
            $type = [string] $reason.Slots[$slot]
            $one = switch -Regex ($type) {
                '^(number|integer)$' { '-?\d{1,15}(\.\d{1,6})?' }
                '^set:' { (($type.Substring(4) -split '\|') | ForEach-Object { [regex]::Escape($_) }) -join '|' }
                default { $script:Patterns[$type] }
            }
            $pattern = $pattern.Replace("\{$slot}", "($one)")
        }
        if ($Text -cmatch "^$pattern\z" -and -not (Get-LabForbidden $Text)) { return $true }
    }
    return $false
}

# '' when <Value> is of <Type>, else the words of why not. The words never carry the value: it may be what must not be kept.
function Test-LabValue([string] $Type, $Value, $Table = @(), $Row = $null) {
    if ($Type.EndsWith('?')) {
        if ($null -eq $Value) { return '' }
        $Type = $Type.Substring(0, $Type.Length - 1)
    }
    if ($null -eq $Value) { return 'it has no value' }
    if ($Type -eq 'truth') { if ($Value -is [bool]) { return '' } else { return 'it is not true or false' } }
    if ($Type -eq 'number' -or $Type -eq 'integer') {
        if ($Value -is [string] -or $Value -is [bool] -or -not ($Value -is [ValueType])) { return 'it is not a number' }
        $text = Format-LabCell $Value
        $pattern = if ($Type -eq 'integer') { '^-?\d{1,15}\z' } else { '^-?\d{1,15}(\.\d{1,6})?\z' }
        if ($text -notmatch $pattern) { return "it is not a plain $Type" }
        return ''
    }
    if (-not ($Value -is [string])) { return 'it is not a text' }
    if ($Type.StartsWith('set:')) {
        if (($Type.Substring(4) -split '\|') -ccontains $Value) { return '' }
        return 'it is not one of the words allowed there'
    }
    if ($Type -eq 'reason') { if (Test-LabReason $Value $Table) { return '' } else { return 'it is not one of the kit''s reasons' } }
    if ($Type -eq 'question' -or $Type -eq 'environment') {
        foreach ($line in $Table) {
            $own = if ($Type -eq 'question') { $line.Question } else { $line.Environment }
            if ($null -ne $Row -and $line.Id -ceq $Row['id'] -and $Value -ceq $own) { return '' }
        }
        return 'it is not the line''s own text'
    }
    if (-not $script:Patterns.ContainsKey($Type)) { throw "there is no type '$Type'" }
    if ($Value -cnotmatch "^($($script:Patterns[$Type]))\z") { return "it does not look like a $Type" }
    if ('sha256', 'commit', 'driver-version', 'version' -notcontains $Type) {
        $held = Get-LabForbidden $Value
        if ($held) { return "it looks like it holds $held" }
    }
    return ''
}

# A refusal of a value, carrying the file and the column but never the value.
function Stop-LabValue([string] $File, [string] $Column, [string] $Why) {
    $refused = New-Object System.FormatException "$File, ${Column}: $Why"
    $refused.Data['file'] = $File
    $refused.Data['column'] = $Column
    throw $refused
}

# ------------------------------------------------------------------------------------------------------------------- writing afresh

# A value as a cell or a JSON number: the machine's own language never reaches a file.
function Format-LabCell($Value) {
    if ($null -eq $Value) { return '' }
    if ($Value -is [bool]) { if ($Value) { return 'yes' } else { return 'no' } }
    if ($Value -is [double] -or $Value -is [single] -or $Value -is [decimal]) { return ([Math]::Round([double] $Value, 6)).ToString('0.######', $script:Invariant) }
    if ($Value -is [ValueType]) { return ([System.IFormattable] $Value).ToString($null, $script:Invariant) }
    return [string] $Value
}

function Get-LabMember($Record, [string] $Name) {
    if ($Record -is [System.Collections.IDictionary]) { if ($Record.Contains($Name)) { return , $Record[$Name] } else { return $null } }
    $p = $Record.PSObject.Properties[$Name]
    if ($null -eq $p) { return $null }
    return , $p.Value
}

function Get-LabNames($Record) {
    if ($Record -is [System.Collections.IDictionary]) { return @($Record.Keys) }
    return @($Record.PSObject.Properties | ForEach-Object { $_.Name })
}

# <Record> as <Schema> says it: its fields in the schema's order, each held to its type. A field the schema does not name is refused where
# <Strict> (a folder read back), and simply not taken otherwise (a record the kit made).
function ConvertTo-LabRecord($Record, $Schema, [string] $Where, $Table, [switch] $Strict) {
    if ($null -eq $Record -or $Record -is [string] -or $Record -is [ValueType]) { Stop-LabValue $Where 'record' 'it is not a record' }
    if ($Strict) {
        foreach ($name in (Get-LabNames $Record)) { if (-not $Schema.Contains($name)) { Stop-LabValue $Where 'field' 'it holds a field the kit does not write' } }
    }
    $out = [ordered]@{}
    foreach ($name in @($Schema.Keys)) {
        $type = $Schema[$name]
        $value = Get-LabMember $Record $name
        if ($type -is [array]) {
            $list = New-Object System.Collections.ArrayList
            foreach ($item in @($value)) {
                if ($null -eq $item) { continue }
                if ($type[0] -is [string]) {
                    $why = Test-LabValue $type[0] $item $Table $out
                    if ($why) { Stop-LabValue $Where $name $why }
                    [void] $list.Add($item)
                }
                else { [void] $list.Add((ConvertTo-LabRecord $item $type[0] "$Where $name" $Table -Strict:$Strict)) }
            }
            $out[$name] = $list.ToArray()
        }
        elseif ($type -is [System.Collections.IDictionary]) { $out[$name] = ConvertTo-LabRecord $value $type "$Where $name" $Table -Strict:$Strict }
        else {
            $why = Test-LabValue $type $value $Table $out
            if ($why) { Stop-LabValue $Where $name $why }
            $out[$name] = $value
        }
    }
    return $out
}

function ConvertTo-LabJsonText([string] $Text) {
    $b = New-Object System.Text.StringBuilder
    [void] $b.Append('"')
    foreach ($c in $Text.ToCharArray()) {
        if ($c -eq '"' -or $c -eq '\') { [void] $b.Append('\').Append($c) }
        elseif ([int] $c -lt 32 -or [int] $c -gt 126) { [void] $b.Append('\u').Append(([int] $c).ToString('x4', $script:Invariant)) }
        else { [void] $b.Append($c) }
    }
    return $b.Append('"').ToString()
}

# A record as JSON, written here so that Windows PowerShell and PowerShell 7 write the same bytes.
function ConvertTo-LabJson($Value, [int] $Depth = 0) {
    $in = '  ' * ($Depth + 1)
    $at = '  ' * $Depth
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { if ($Value) { return 'true' } else { return 'false' } }
    if ($Value -is [string]) { return ConvertTo-LabJsonText $Value }
    if ($Value -is [ValueType]) { return Format-LabCell $Value }
    if ($Value -is [System.Collections.IDictionary]) {
        $parts = foreach ($k in $Value.Keys) { $in + (ConvertTo-LabJsonText $k) + ': ' + (ConvertTo-LabJson $Value[$k] ($Depth + 1)) }
        return "{`n" + (@($parts) -join ",`n") + "`n$at}"
    }
    $items = @($Value)
    if ($items.Count -eq 0) { return '[]' }
    $parts = foreach ($i in $items) { $in + (ConvertTo-LabJson $i ($Depth + 1)) }
    return "[`n" + (@($parts) -join ",`n") + "`n$at]"
}

function Write-LabText([string] $Path, [string] $Text) { [System.IO.File]::WriteAllText($Path, $Text, $script:Utf8) }

function Get-LabHash([string] $Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($Path)
        try { return ([System.BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant() }
        finally { $stream.Dispose() }
    }
    finally { $sha.Dispose() }
}

# Rows as CSV: the named columns alone, in their order, each value held to its column's type.
function ConvertTo-LabCsv($Rows, $Columns, [string] $File) {
    $lines = New-Object System.Collections.ArrayList
    [void] $lines.Add((@($Columns.Keys) -join ','))
    foreach ($row in @($Rows)) {
        $cells = foreach ($c in @($Columns.Keys)) {
            $value = Get-LabMember $row $c
            $why = Test-LabValue $Columns[$c] $value
            if (-not $why -and (Format-LabCell $value) -match '[,"\r\n]') { $why = 'it holds a comma, a quote or a line break' }
            if ($why) { Stop-LabValue $File $c $why }
            Format-LabCell $value
        }
        [void] $lines.Add((@($cells) -join ','))
    }
    return ($lines -join "`n") + "`n"
}

# A CSV cell read back as its column's type, for the check of a finished folder.
function ConvertFrom-LabCell([string] $Type, [string] $Cell) {
    $may = $Type.EndsWith('?')
    $bare = $Type.TrimEnd('?')
    if ($Cell -eq '' -and $may) { return $null }
    if ($bare -eq 'truth') { if ($Cell -ceq 'yes') { return $true } elseif ($Cell -ceq 'no') { return $false } else { return $Cell } }
    if ($bare -eq 'number' -or $bare -eq 'integer') {
        $n = 0.0
        if ([double]::TryParse($Cell, [System.Globalization.NumberStyles]::Float, $script:Invariant, [ref] $n)) { return $n }
    }
    return $Cell
}

# ---------------------------------------------------------------------------------------------------------------- the run and its folder

# The line table, each line checked for what every reader needs.
function Read-LabLines([string] $Path) {
    $lines = @((Import-PowerShellDataFile -LiteralPath $Path).Lines)
    $seen = @{}
    foreach ($line in $lines) {
        foreach ($key in 'Id', 'Group', 'Built', 'Minutes', 'Needs', 'Why', 'Question', 'Environment') {
            if (-not $line.ContainsKey($key)) { throw "a line of $Path has no $key" }
        }
        if ($seen.ContainsKey($line.Id)) { throw "$($line.Id) is in $Path twice" }
        $seen[$line.Id] = $true
    }
    return $lines
}

# A run's name: the UTC date and six letters or digits by chance. No clock of the machine and no name is in it.
function New-LabRunName([DateTime] $Utc) {
    $alphabet = 'abcdefghjkmnpqrstuvwxyz23456789'
    $bytes = New-Object byte[] 6
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    $tail = -join ($bytes | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
    return 'lab-' + $Utc.ToString('yyyyMMdd', $script:Invariant) + '-' + $tail
}

function Format-LabUtc([DateTime] $When) { $When.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss'Z'", $script:Invariant) }

# One line's row before it has run: NOT RUN, with its reason.
function New-LabResult([string] $Id, [string] $Result, [string] $Reason) {
    return [ordered]@{ id = $Id; result = $Result; reason = $(if ($Reason) { $Reason } else { $null }); argv = @(); started_utc = $null; ended_utc = $null
        files = @(); figures = @(); notes = @(); target = $null; rows = @{} }
}

function Format-LabReading($Reading, [scriptblock] $Say) {
    if (-not $Reading['read']) { return $script:SummaryText.NotRead }
    return (& $Say $Reading)
}

# The one page: made from the manifest and the hardware list as they were written, so it can hold nothing they do not.
function New-LabSummary($Manifest, $Hardware) {
    $t = $script:SummaryText
    $l = New-Object System.Collections.ArrayList
    $add = { param($x) [void] $l.Add($x) }
    & $add "# $($t.Head) $($Manifest['run'])"
    & $add ''
    & $add $t.Read
    if ($Manifest['practice']) { & $add ''; & $add $t.Practice }
    if ($Manifest['answered_by'] -eq 'a file') { & $add ''; & $add $t.ByFile }
    & $add ''
    & $add "Kit $($Manifest['version']), $($Manifest['started_utc']) to $($Manifest['ended_utc'])."
    & $add ''
    & $add "## $($t.Machine)"
    & $add ''
    & $add ('- Windows: ' + (Format-LabReading $Hardware['windows'] { param($r) "$($r['edition'])$(if ($r['home']) { ' (Home)' }) $($r['release']), build $($r['build'])" }))
    & $add ('- Machine: ' + (Format-LabReading $Hardware['chassis'] { param($r) $r['value'] }))
    & $add ('- Processor: ' + (Format-LabReading $Hardware['cpu'] { param($r) "$($r['name']), $($r['threads']) logical processors" }))
    & $add ('- Memory: ' + (Format-LabReading $Hardware['memory'] { param($r) "$(Format-LabCell $r['gigabytes']) GB" }))
    & $add ('- Power: ' + (Format-LabReading $Hardware['power'] { param($r) $r['source'] }) + '; plan ' + (Format-LabReading $Hardware['power_plan'] { param($r) $r['value'] }))
    & $add ('- GPU: ' + (Format-LabReading $Hardware['adapters'] { param($r)
                $gpus = @($r['items'] | Where-Object { $_['kind'] -eq 'gpu' } | ForEach-Object { "$($_['name']), driver $($_['driver'])" })
                if ($gpus.Count) { $gpus -join '; ' } else { $script:SummaryText.None } }))
    & $add ('- Displays: ' + (Format-LabReading $Hardware['displays'] { param($r)
                $shown = @($r['items'] | ForEach-Object { "$($_['name']) $($_['width']) x $($_['height']) at $(Format-LabCell $_['hz']) Hz, $($_['connector'])" })
                if ($shown.Count) { $shown -join '; ' } else { $script:SummaryText.None } }))
    & $add ('- Hardware-accelerated GPU scheduling: ' + (Format-LabReading $Hardware['hags'] { param($r) $r['value'] }))
    & $add ('- Smart App Control: ' + (Format-LabReading $Hardware['smart_app_control'] { param($r) $r['value'] }))
    & $add ('- Restart waiting for: ' + (Format-LabReading $Hardware['pending_restart'] { param($r)
                if (@($r['items']).Count) { @($r['items']) -join ', ' } else { $script:SummaryText.None } }))
    & $add ''
    & $add "## $($t.Lines)"
    & $add ''
    & $add $t.Meaning
    & $add ''
    & $add $t.Line
    & $add '|---|---|---|---|'
    foreach ($line in $Manifest['lines']) { & $add "| $($line['id']) | $($line['result']) | $($line['question']) | $($line['reason']) |" }
    & $add ''
    & $add "## $($t.Figures)"
    & $add ''
    $any = @($Manifest['lines'] | Where-Object { @($_['figures']).Count -gt 0 })
    if ($any.Count -eq 0) { & $add $t.NoFigure }
    else {
        & $add $t.Figure
        & $add '|---|---|---:|---|'
        foreach ($line in $any) { foreach ($f in $line['figures']) { & $add "| $($line['id']) | $($f['name']) | $(Format-LabCell $f['value']) | $($f['unit']) |" } }
    }
    $noted = @($Manifest['lines'] | Where-Object { @($_['notes']).Count -gt 0 })
    if ($noted.Count -gt 0) {
        & $add ''
        & $add "## $($t.Notes)"
        & $add ''
        foreach ($line in $noted) { foreach ($n in $line['notes']) { & $add "- $($line['id']): $n" } }
    }
    return ($l -join "`n") + "`n"
}

# The evidence folder <Folder> (it must not be there yet) from a run's records: every line of the table exactly once. A line whose own
# value may not be kept becomes BLOCKED with that reason and keeps no file and no figure; anything else that does not fit stops here.
function Write-LabEvidence([string] $Folder, $Table, $Run, $Hardware, $Results) {
    if (Test-Path -LiteralPath $Folder) { throw "$Folder is there already: a run writes a folder of its own" }
    [void] (New-Item -ItemType Directory -Path $Folder)
    $byId = @{}
    foreach ($r in @($Results)) {
        if ($byId.ContainsKey($r['id'])) { throw "$($r['id']) has two results" }
        $byId[$r['id']] = $r
    }
    $rows = foreach ($line in $Table) {
        if (-not $byId.ContainsKey($line.Id)) { throw "$($line.Id) has no result: every line of the table is in the manifest" }
        $r = $byId[$line.Id]
        $row = [ordered]@{}
        foreach ($k in 'id', 'result', 'reason') { $row[$k] = $r[$k] }
        $row['question'] = $line.Question
        $row['environment'] = $line.Environment
        foreach ($k in 'argv', 'started_utc', 'ended_utc') { $row[$k] = $r[$k] }
        $row['files'] = @()
        foreach ($k in 'figures', 'notes', 'target') { $row[$k] = $r[$k] }
        $texts = [ordered]@{}
        try {
            foreach ($name in @($r['rows'].Keys | Sort-Object)) {
                $columns = Get-LabColumns $line.Id $name
                if ($null -eq $columns) { throw "$($line.Id) may write no file $name" }
                $texts[$name] = ConvertTo-LabCsv $r['rows'][$name] $columns "lines/$($line.Id)/$name"
            }
        }
        catch [System.FormatException] {
            $refused = $_.Exception
            $row['result'] = 'BLOCKED'
            $row['reason'] = New-LabReason 'value-not-allowed' @{ file = [string] $refused.Data['file']; column = [string] $refused.Data['column'] }
            $row['figures'] = @(); $row['notes'] = @(); $row['target'] = $null
            $texts = [ordered]@{}
        }
        if ($texts.Count -gt 0) {
            $at = [System.IO.Path]::Combine($Folder, 'lines', $line.Id)
            [void] (New-Item -ItemType Directory -Path $at -Force)
            $row['files'] = @(foreach ($name in @($texts.Keys)) {
                    $path = Join-Path $at $name
                    Write-LabText $path $texts[$name]
                    [ordered]@{ name = "lines/$($line.Id)/$name"; sha256 = Get-LabHash $path }
                })
        }
        , $row
    }
    if (@($rows).Count -ne $byId.Count) { throw 'a result names a line the table does not have' }
    $hardwareRecord = [ordered]@{ kit = 'PlayMap lab kit'; run = $Run['run']; practice = $Run['practice'] }
    foreach ($name in (Get-LabNames $Hardware)) { $hardwareRecord[$name] = Get-LabMember $Hardware $name }
    $hardwareOut = ConvertTo-LabRecord $hardwareRecord $script:HardwareSchema 'hardware.json' $Table
    $manifest = [ordered]@{ kit = 'PlayMap lab kit' }
    foreach ($k in 'version', 'commit', 'run', 'practice', 'answered_by', 'started_utc', 'ended_utc') { $manifest[$k] = $Run[$k] }
    $manifest['lines'] = @($rows)
    $manifestOut = ConvertTo-LabRecord $manifest $script:ManifestSchema 'manifest.json' $Table
    Assert-LabRows $manifestOut
    Write-LabText (Join-Path $Folder 'hardware.json') ((ConvertTo-LabJson $hardwareOut) + "`n")
    Write-LabText (Join-Path $Folder 'manifest.json') ((ConvertTo-LabJson $manifestOut) + "`n")
    Write-LabText (Join-Path $Folder 'SUMMARY.md') (New-LabSummary $manifestOut $hardwareOut)
}

# What a row's result asks of the rest of it: a reason wherever the question was not answered, and no figure from a line that never started.
function Assert-LabRows($Manifest) {
    foreach ($line in $Manifest['lines']) {
        $id = $line['id']
        if (($line['result'] -eq 'BLOCKED' -or $line['result'] -eq 'NOT RUN') -and -not $line['reason']) { throw "$id is $($line['result']) with no reason" }
        if ($line['result'] -eq 'NOT RUN' -and ($line['started_utc'] -or @($line['files']).Count -or @($line['figures']).Count)) { throw "$id is NOT RUN and has a start, a file or a figure" }
        if ($line['result'] -ne 'NOT RUN' -and -not $line['started_utc']) { throw "$id is $($line['result']) with no start" }
    }
}

# ---------------------------------------------------------------------------------------------------------------- the finished folder

# This machine's own names and addresses, for the search. The kit writes none of them; this is how it checks.
function Get-LabOwnNames {
    $names = New-Object System.Collections.ArrayList
    $add = { param($x) if ($x -and -not $names.Contains([string] $x)) { [void] $names.Add([string] $x) } }
    & $add ([Environment]::UserName)
    & $add ([Environment]::MachineName)
    & $add ([Environment]::UserDomainName)
    foreach ($variable in 'USERPROFILE', 'HOME', 'OneDrive') {
        $value = [Environment]::GetEnvironmentVariable($variable)
        if ($value) { & $add ([System.IO.Path]::GetFileName($value.TrimEnd('\', '/'))) }
    }
    foreach ($variable in 'USERDNSDOMAIN', 'USERDOMAIN', 'COMPUTERNAME') { & $add ([Environment]::GetEnvironmentVariable($variable)) }
    $addresses = New-Object System.Collections.ArrayList
    try {
        $ip = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties()
        & $add $ip.HostName
        & $add $ip.DomainName
        foreach ($nic in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            $mac = $nic.GetPhysicalAddress().ToString()
            if ($mac -match '^[0-9A-F]{12}$' -and $mac -ne '000000000000') {
                [void] $addresses.Add($mac)
                [void] $addresses.Add(($mac -replace '(..)(?=.)', '$1:'))
                [void] $addresses.Add(($mac -replace '(..)(?=.)', '$1-'))
            }
            foreach ($a in $nic.GetIPProperties().UnicastAddresses) {
                if ([System.Net.IPAddress]::IsLoopback($a.Address)) { continue }
                [void] $addresses.Add(($a.Address.ToString() -split '%')[0])
            }
        }
    }
    catch [System.Net.NetworkInformation.NetworkInformationException] { throw 'the kit could not read this machine''s addresses, so it cannot check the folder for them' }
    return @{ Names = $names.ToArray(); Addresses = $addresses.ToArray() }
}

# The kit's own fixed words, in lower case: the only words of its files that no reading of the machine put there.
function Get-LabOwnWords($Table) {
    $words = New-Object System.Collections.ArrayList
    foreach ($line in $Table) { foreach ($k in 'Id', 'Question', 'Environment', 'Why') { [void] $words.Add([string] $line[$k]) } }
    foreach ($r in $script:Reasons.Values) { [void] $words.Add($r.Text) }
    foreach ($s in $script:SummaryText.Values) { [void] $words.Add($s) }
    $walk = {
        param($schema)
        foreach ($k in @($schema.Keys)) {
            [void] $words.Add($k)
            $type = $schema[$k]
            if ($type -is [array]) { $type = $type[0] }
            if ($type -is [System.Collections.IDictionary]) { & $walk $type } else { [void] $words.Add(($type -replace '^set:', '').Replace('|', ' ')) }
        }
    }
    & $walk $script:HardwareSchema
    & $walk $script:ManifestSchema
    foreach ($files in $script:LineFiles.Values) { foreach ($columns in $files.Values) { & $walk $columns } }
    [void] $words.Add('windows machine processor memory power gpu displays hardware accelerated scheduling smart app control restart waiting for at logical processors gb hz driver plan build kit to')
    return ($words -join "`n").ToLowerInvariant()
}

# What the makers call this computer's parts, in lower case, as its hardware.json at <Path> has it: words that say nothing of a person, though a
# person or a computer can be called by one ("Ada", "Core"). None where the file cannot be read, which is a fault of its own.
function Get-LabMakersWords([string] $Path) {
    try {
        $h = ConvertFrom-LabJson $Path
        $words = @($h.windows.edition, $h.cpu.name) + @($h.adapters.items | Where-Object { $_.kind -ceq 'gpu' } | ForEach-Object { $_.name })
        return ($words -join "`n").ToLowerInvariant()
    }
    catch { return '' }
}

# What of this machine is in <Text>: '' or the words of what was found, never the thing itself. A name is looked for whole, and one of
# five letters or more inside a longer word too. A name that is one of <OwnWords> cannot be told from them and says nothing of
# anyone alone, so it is found only where it could: in a path, which no text may hold.
function Find-LabLeak([string] $Text, $Own, [string] $OwnWords) {
    # A hash is a long key by its shape and a version can be an address by its: each is taken out only where the kit writes one.
    $plain = $Text -replace '"(sha256|commit)": "[0-9a-f]{40,64}"', ''
    $bare = $plain -replace '("(driver|version)": "|\bdriver |(?m)^Kit )[\d.]+', ''
    foreach ($n in $script:Never) { if ($bare -cmatch $n.Pattern) { return $n.What } }
    foreach ($a in @($Own.Addresses)) {
        if ($a -and $plain -match "(?i)(?<![0-9a-f.:])$([regex]::Escape($a))(?![0-9a-f:]|\.\d)") { return 'one of this machine''s addresses' }
    }
    foreach ($name in @($Own.Names)) {
        if (-not $name -or $name -match '^\d+$') { continue }
        $e = [regex]::Escape($name.ToLowerInvariant())
        $pattern = if ($name.Length -ge 5) { $e } else { "(?<![a-z0-9])$e(?![a-z0-9])" }
        if ($OwnWords -match $pattern) { continue }
        if ($plain.ToLowerInvariant() -match $pattern) { return 'a name of this machine, its user or its network' }
    }
    return ''
}

function ConvertFrom-LabJson([string] $Path) {
    return ([System.IO.File]::ReadAllText($Path) | ConvertFrom-Json)
}

# The faults of a finished folder, as words; none where it holds. Every file is one the kit writes, every value fits its type, every line
# of the table is there once, every hash is the file's, the summary is the one these records make, and nothing of the machine is found.
# <Own> is null for a folder from another machine: then only what no folder may hold is searched for. Callers take it with @().
function Test-LabEvidence([string] $Folder, $Table, $Own) {
    $faults = New-Object System.Collections.ArrayList
    $add = { param($x) [void] $faults.Add($x) }
    $root = (Get-Item -LiteralPath $Folder).FullName.TrimEnd('\', '/')
    if ($null -eq $Own) { $Own = @{ Names = @(); Addresses = @() } }
    $words = "$(Get-LabOwnWords $Table)`n$(Get-LabMakersWords (Join-Path $root 'hardware.json'))"
    $found = @{}
    foreach ($file in @(Get-ChildItem -LiteralPath $root -Recurse -Force -File)) {
        $name = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        $found[$name] = $file.FullName
        $leak = Find-LabLeak ([System.IO.File]::ReadAllText($file.FullName)) $Own $words
        if ($leak) { & $add "$name holds $leak" }
    }
    foreach ($needed in 'manifest.json', 'hardware.json', 'SUMMARY.md') { if (-not $found.ContainsKey($needed)) { & $add "$needed is not there" } }
    if ($faults.Count -gt 0) { return $faults.ToArray() }
    $listed = @{ 'manifest.json' = $true; 'hardware.json' = $true; 'SUMMARY.md' = $true }
    try {
        $hardware = ConvertTo-LabRecord (ConvertFrom-LabJson $found['hardware.json']) $script:HardwareSchema 'hardware.json' $Table -Strict
        $manifest = ConvertTo-LabRecord (ConvertFrom-LabJson $found['manifest.json']) $script:ManifestSchema 'manifest.json' $Table -Strict
        Assert-LabRows $manifest
        if ($hardware['run'] -cne $manifest['run']) { & $add 'manifest.json and hardware.json are of two runs' }
        $ids = @($manifest['lines'] | ForEach-Object { $_['id'] })
        foreach ($line in $Table) {
            $count = @($ids | Where-Object { $_ -ceq $line.Id }).Count
            if ($count -ne 1) { & $add "$($line.Id) is in manifest.json $count times, not once" }
        }
        foreach ($line in $manifest['lines']) {
            foreach ($file in $line['files']) {
                $listed[$file['name']] = $true
                if (-not $found.ContainsKey($file['name'])) { & $add "$($file['name']) is listed and not there"; continue }
                if ((Get-LabHash $found[$file['name']]) -cne $file['sha256']) { & $add "$($file['name']) is not the file the manifest hashed" }
                $columns = Get-LabColumns $line['id'] ($file['name'] -replace '^lines/[^/]+/', '')
                if ($null -eq $columns -or -not $file['name'].StartsWith("lines/$($line['id'])/")) { & $add "$($file['name']) is not a file $($line['id']) may write"; continue }
                $text = @([System.IO.File]::ReadAllText($found[$file['name']]).TrimEnd("`n") -split "`n")
                if ($text[0] -cne (@($columns.Keys) -join ',')) { & $add "$($file['name']) has other columns than the kit writes"; continue }
                foreach ($row in @($text | Select-Object -Skip 1)) {
                    $cells = @($row -split ',')
                    if ($cells.Count -ne $columns.Count) { & $add "$($file['name']) has a row of $($cells.Count) cells"; break }
                    $i = 0
                    foreach ($c in @($columns.Keys)) {
                        $why = Test-LabValue $columns[$c] (ConvertFrom-LabCell $columns[$c] $cells[$i])
                        if ($why) { & $add "$($file['name']), ${c}: $why" }
                        $i++
                    }
                }
            }
        }
        if ([System.IO.File]::ReadAllText($found['SUMMARY.md']) -cne (New-LabSummary $manifest $hardware)) { & $add 'SUMMARY.md is not the one these records make' }
    }
    catch { & $add $_.Exception.Message }
    foreach ($name in $found.Keys) { if (-not $listed.ContainsKey($name)) { & $add "$name is not a file the kit writes" } }
    return $faults.ToArray()
}

# Writes the evidence, checks it and, on any fault, takes the folder away again: a folder that failed its check is never left to be
# committed by mistake. The raw folder stays. Gives the faults, none when the folder stands.
function Save-LabEvidence([string] $Folder, $Table, $Run, $Hardware, $Results, $Own) {
    $faults = @()
    try {
        Write-LabEvidence $Folder $Table $Run $Hardware $Results
        $faults = @(Test-LabEvidence $Folder $Table $Own)
    }
    catch { $faults = @("it could not be written: $($_.Exception.Message)") }
    if ($faults.Count -gt 0 -and (Test-Path -LiteralPath $Folder)) { Remove-Item -LiteralPath $Folder -Recurse -Force }
    return $faults
}

Export-ModuleMember -Function '*-Lab*'
