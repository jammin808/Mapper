# The lab kit's gate: is a show program open on this computer, and does it say that no show runs? It fails closed. A program that is
# silent, refuses to answer or answers what the kit cannot read counts as a show, and so does one whose file or ports cannot be read.
#
# Every question goes to 127.0.0.1, to a port the found program itself listens on (never one from a settings file: Patterns' holds its
# pairing token), and carries no credential. No word here carries a person's name: PlayMap's "by" is never read.
#
# The kit starts PlayMap itself, as the probe's node and as the desk beside it. A program whose file lies inside the kit's own folder and that
# this run of the kit started is the kit's, and no show program. One from that folder that this run did not start (a second kit's, one a
# person opened) is neither: it would be measured with the kit's own, so it is refused.
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'LabKit.psm1')

$script:GateNames = 'PlayMap', 'PlayMap.Node', 'Patterns', 'Stagewatch', 'node'
# The kit's other programs, which matter only from its own folder.
$script:KitNames = 'PlayMap.PriorityProbe', 'PlayMap.Bench.Present'
$script:HealthPort = 3023
$script:MaxAnswer = 4 * 1024 * 1024
$script:OnWindows = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
$script:Job = $null
$script:Started = New-Object System.Collections.ArrayList
$script:Copies = New-Object System.Collections.ArrayList
$script:OnlyRun = $null
[void] [System.Reflection.Assembly]::LoadWithPartialName('System.Net.Http')

# ---------------------------------------------------------------------------------------------------------- the programs that are open

# Whether <Path> lies inside <Folder>. A path that could not be read lies nowhere.
function Test-LabInside([string] $Path, [string] $Folder) {
    if (-not $Path -or -not $Folder) { return $false }
    try {
        $in = [System.IO.Path]::GetFullPath($Folder).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
        return [System.IO.Path]::GetFullPath($Path).StartsWith($in, [StringComparison]::OrdinalIgnoreCase)
    }
    catch [System.ArgumentException] { return $false }
    catch [System.NotSupportedException] { return $false }
}

# The ports of this computer something listens on, by any program. It costs little, so it is asked at every look.
function Get-LabListening {
    return @([System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object { $_.Port } | Sort-Object -Unique)
}

# The ports of process <Id> where a question to 127.0.0.1 reaches that process (Here) and its others (Elsewhere), out of <Doors>, everything
# that listens on this computer. Two programs can listen on one port number at two addresses, and Windows hands a connection to the
# closest one: 127.0.0.1's own, then every IPv4 address's, then a door on every IPv6 address, which can take IPv4 too. Where two programs
# hold the closest door together, nobody can say which answers, so it is neither's.
function Get-LabDoors($Doors, [int] $Id) {
    $near = '127.0.0.1', '0.0.0.0', '::'
    $here = New-Object System.Collections.ArrayList
    $elsewhere = New-Object System.Collections.ArrayList
    foreach ($port in @($Doors | Where-Object { $_.OwningProcess -eq $Id } | ForEach-Object { [int] $_.LocalPort } | Sort-Object -Unique)) {
        $answers = @()
        foreach ($address in $near) {
            if ($answers.Count -eq 0) { $answers = @($Doors | Where-Object { $_.LocalPort -eq $port -and $_.LocalAddress -eq $address } | ForEach-Object { [int] $_.OwningProcess } | Sort-Object -Unique) }
        }
        if ($answers.Count -eq 1 -and $answers[0] -eq $Id) { [void] $here.Add($port) } else { [void] $elsewhere.Add($port) }
    }
    return @{ Here = $here.ToArray(); Elsewhere = $elsewhere.ToArray() }
}

# Every listening door of this computer, or $null when Windows does not say. "Nothing found" is an answer; a computer without the command that
# would say is not, though PowerShell files the two alike.
function Read-LabDoors {
    try { return , @(Get-NetTCPConnection -State Listen -ErrorAction Stop) }
    catch { if ("$($_.CategoryInfo.Category)" -eq 'ObjectNotFound' -and -not ($_.Exception -is [System.Management.Automation.CommandNotFoundException])) { return , @() } }
    return $null
}

# The programs the gate knows that are open now, the ones this run of the kit started left out, each as Name, Id, ParentId, Path,
# CommandLine, Ports (where 127.0.0.1 reaches it) and Elsewhere (its other ports). What could not be read is $null and never a guess: the
# gate reads a $null as a show. Strange marks one from the kit's own folder that this run did not start.
function Read-LabPrograms([string] $Kit) {
    $listening = $null
    $doors = $null
    foreach ($p in @(Get-Process -ErrorAction SilentlyContinue | Where-Object { ($script:GateNames + $script:KitNames) -contains $_.ProcessName })) {
        $path = $null
        try { $path = $p.Path } catch [System.ComponentModel.Win32Exception] { $path = $null } catch [System.InvalidOperationException] { $path = $null }
        if (Test-LabInside $path $Kit) {
            if (-not (Test-LabStarted $p) -and -not (Test-LabEnded $p)) { @{ Name = $p.ProcessName; Id = $p.Id; Path = $path; Strange = $true } }
            continue
        }
        if ($script:GateNames -notcontains $p.ProcessName) { continue }
        if ($p.ProcessName -eq 'node') {
            if ($null -eq $listening) { $listening = @(Get-LabListening) }
            if ($listening -notcontains $script:HealthPort) { continue }
        }
        $row = Get-CimInstance -ClassName Win32_Process -Filter "ProcessId = $($p.Id)" -ErrorAction SilentlyContinue
        if ($null -eq $row -and $null -eq (Get-Process -Id $p.Id -ErrorAction SilentlyContinue)) { continue }
        if ($null -eq $doors) { $doors = Read-LabDoors }
        $own = if ($null -eq $doors) { @{ Here = $null; Elsewhere = $null } } else { Get-LabDoors $doors $p.Id }
        @{ Name = $p.ProcessName; Id = $p.Id; Path = $path; Ports = $own.Here; Elsewhere = $own.Elsewhere
            ParentId = $(if ($row) { [int] $row.ParentProcessId } else { $null }); CommandLine = $(if ($row) { $row.CommandLine } else { $null }) }
    }
}

# The first word after the program in a command line: "engine" is PlayMap's node, a worker names itself, none is the desk.
function Get-LabFirstWord([string] $CommandLine) {
    $m = [regex]::Match($CommandLine, '^\s*(?:"[^"]*"|\S+)\s+(\S+)')
    if ($m.Success) { return $m.Groups[1].Value.Trim('"').ToLowerInvariant() }
    return ''
}

# ------------------------------------------------------------------------------------------------------------------- one question

# A field of an answer by its exact name, or $null: ConvertFrom-Json's own reading takes any letter case for the same name.
function Get-LabField($Record, [string] $Name) {
    if ($null -eq $Record -or -not ($Record -is [System.Management.Automation.PSCustomObject])) { return $null }
    foreach ($p in $Record.PSObject.Properties) { if ($p.Name -ceq $Name) { return $p.Value } }
    return $null
}

# An answer: Kind is json (Body has it), code (Code), unread, refused, silent or closed (nothing listens there).
function New-LabAnswer([string] $Kind, $Body = $null, [int] $Code = 0) { return @{ Kind = $Kind; Body = $Body; Code = $Code } }

function ConvertTo-LabAnswer([string] $Text) {
    try { $body = ConvertFrom-Json -InputObject $Text } catch { return New-LabAnswer 'unread' }
    if (-not ($body -is [System.Management.Automation.PSCustomObject])) { return New-LabAnswer 'unread' }
    return New-LabAnswer 'json' $body
}

# GET <Path> on 127.0.0.1:<Port>, the whole of it inside <Ms>: no proxy, no redirect followed, no credential of any kind.
function Read-LabHttp([int] $Port, [string] $Path, [int] $Ms) {
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.UseProxy = $false
    $handler.AllowAutoRedirect = $false
    $handler.UseCookies = $false
    $client = New-Object System.Net.Http.HttpClient $handler
    try {
        $client.Timeout = [TimeSpan]::FromMilliseconds($Ms)
        $client.MaxResponseContentBufferSize = $script:MaxAnswer
        try {
            $reply = $client.GetAsync("http://127.0.0.1:$Port$Path").GetAwaiter().GetResult()
            if ([int] $reply.StatusCode -ne 200) { return New-LabAnswer 'code' $null ([int] $reply.StatusCode) }
            return ConvertTo-LabAnswer ($reply.Content.ReadAsStringAsync().GetAwaiter().GetResult())
        }
        catch {
            for ($e = $_.Exception; $null -ne $e; $e = $e.InnerException) {
                if ($e -is [System.OperationCanceledException]) { return New-LabAnswer 'silent' }
                if ($e -is [System.Net.Sockets.SocketException] -and $e.SocketErrorCode -eq [System.Net.Sockets.SocketError]::ConnectionRefused) { return New-LabAnswer 'closed' }
            }
            return New-LabAnswer 'unread'
        }
    }
    finally { $client.Dispose() }
}

# PlayMap's own question on its line wire, "@id SHOW STATUS", and the answer that carries the id: lines the node pushes are passed over.
function Read-LabShow([int] $Port, [int] $Ms) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $client = New-Object System.Net.Sockets.TcpClient ([System.Net.Sockets.AddressFamily]::InterNetwork)
    try {
        try {
            $dial = $client.BeginConnect([System.Net.IPAddress]::Loopback, $Port, $null, $null)
            if (-not $dial.AsyncWaitHandle.WaitOne($Ms)) { return New-LabAnswer 'silent' }
            $client.EndConnect($dial)
        }
        catch { return New-LabAnswer 'closed' }
        try {
            $stream = $client.GetStream()
            $ask = [System.Text.Encoding]::ASCII.GetBytes("@labkit SHOW STATUS`n")
            $stream.Write($ask, 0, $ask.Length)
            $text = New-Object System.Text.StringBuilder
            $bytes = New-Object byte[] 65536
            $utf8 = [System.Text.Encoding]::UTF8.GetDecoder()
            $chars = New-Object char[] 65540
            while ($true) {
                $left = $Ms - [int] $clock.ElapsedMilliseconds
                if ($left -le 0) { return New-LabAnswer 'silent' }
                $stream.ReadTimeout = $left
                $n = $stream.Read($bytes, 0, $bytes.Length)
                if ($n -eq 0) { return New-LabAnswer 'silent' }
                [void] $text.Append($chars, 0, $utf8.GetChars($bytes, 0, $n, $chars, 0))
                while ($true) {
                    $all = $text.ToString()
                    $end = $all.IndexOf("`n", [StringComparison]::Ordinal)
                    if ($end -lt 0) { break }
                    [void] $text.Remove(0, $end + 1)
                    $line = $all.Substring(0, $end).TrimEnd("`r")
                    if ($line.StartsWith('OK @labkit ', [StringComparison]::Ordinal)) { return ConvertTo-LabAnswer ($line.Substring(11)) }
                    if ($line -ceq 'OK @labkit') { return New-LabAnswer 'unread' }
                    if ($line -clike 'ERR @labkit*') { return New-LabAnswer 'refused' }
                }
                if ($text.Length -gt $script:MaxAnswer) { return New-LabAnswer 'unread' }
            }
        }
        catch {
            if ($clock.ElapsedMilliseconds -ge $Ms - 50) { return New-LabAnswer 'silent' }
            return New-LabAnswer 'unread'
        }
    }
    finally { $client.Close() }
}

# ------------------------------------------------------------------------------------------------------------------- what an answer says

# '' when the answer says no show runs, else the reason. Only the exact field with the exact type is an answer; anything else refuses.
function Test-LabIdle([string] $App, $Answer) {
    switch ($Answer.Kind) {
        'silent' { return New-LabReason 'gate-silent' @{ app = $App } }
        'closed' { return New-LabReason 'gate-no-door' @{ app = $App } }
        'refused' { return New-LabReason 'gate-refused' @{ app = $App } }
        'code' { return New-LabReason 'gate-code' @{ app = $App; code = $Answer.Code } }
        'unread' { return New-LabReason 'gate-unread' @{ app = $App } }
    }
    $body = $Answer.Body
    if ($App -eq 'PlayMap') {
        $armed = Get-LabField $body 'armed'
        if (-not ($armed -is [bool])) { return New-LabReason 'gate-missing' @{ app = $App; field = 'armed' } }
        if ($armed) { return New-LabReason 'gate-armed' @{ app = $App } }
        return ''
    }
    if ($App -eq 'Patterns') {
        $armed = Get-LabField (Get-LabField $body 'cuestack') 'armed'
        $live = Get-LabField $body 'live'
        if (-not ($armed -is [bool])) { return New-LabReason 'gate-missing' @{ app = $App; field = 'armed' } }
        if (-not ($live -is [bool])) { return New-LabReason 'gate-missing' @{ app = $App; field = 'live' } }
        if ($live) { return New-LabReason 'gate-live' @{ app = $App } }
        if ($armed) { return New-LabReason 'gate-armed' @{ app = $App } }
        return ''
    }
    if ($App -eq 'Stagewatch') {
        # Stagewatch has no armed state. An idle timer and a closed output window are its nearest facts. While its show thread stands
        # still it answers with the last frame it made, marked stuck, which says nothing of now.
        $state = Get-LabField $body 'state'
        $output = Get-LabField $body 'output'
        if (-not ($state -is [string])) { return New-LabReason 'gate-missing' @{ app = $App; field = 'state' } }
        if (-not ($output -is [string])) { return New-LabReason 'gate-missing' @{ app = $App; field = 'output' } }
        if ($null -ne (Get-LabField $body 'stuck')) { return New-LabReason 'gate-stuck' @{ app = $App } }
        if ($state -cne 'idle') { return New-LabReason 'gate-timer' @{ app = $App } }
        if ($output -cne 'closed') { return New-LabReason 'gate-output' @{ app = $App } }
        return ''
    }
    throw "the gate has no question for $App"
}

# A program's answer to <Ask>, from the ports it listens on itself: its usual port first, and where nothing there answers the question, the
# others. An answer that says something of the show stands wherever it came from; so does any word from the usual port.
function Get-LabWord([string] $App, $Ports, [int] $Usual, [scriptblock] $Ask, [int] $Ms) {
    $order = @(@($Ports) | Where-Object { $_ -eq $Usual }) + @(@($Ports) | Where-Object { $_ -ne $Usual } | Select-Object -First 5)
    if ($order.Count -eq 0) { return New-LabReason 'gate-no-door' @{ app = $App } }
    $first = $null
    foreach ($port in $order) {
        $answer = & $Ask $port $Ms
        $why = Test-LabIdle $App $answer
        if ($answer.Kind -eq 'json' -or ($port -eq $Usual -and $answer.Kind -ne 'closed')) { return $why }
        if ($null -eq $first) { $first = $why }
    }
    return $first
}

# ------------------------------------------------------------------------------------------------------------------- the gate

# What the open programs say together. Verdict: clear (no show program is open), open (at least one is, and each says that no show runs) or
# refused, with every reason. Apps names the open ones; Engines has PlayMap's node processes, for a line that watches one.
function Get-LabVerdict($Programs, [string] $Kit, [int] $Ms = 5000) {
    $strange = @($Programs | Where-Object { $null -ne $_ -and $_['Strange'] })
    $found = @($Programs | Where-Object { $null -ne $_ -and -not (Test-LabInside $_.Path $Kit) })
    $apps = New-Object System.Collections.ArrayList
    $why = New-Object System.Collections.ArrayList
    $engines = New-Object System.Collections.ArrayList
    $open = { param($a) if (-not $apps.Contains($a)) { [void] $apps.Add($a) } }
    $refuse = { param($w) if ($w -and -not $why.Contains($w)) { [void] $why.Add($w) } }
    $http = { param($port, $ms) Read-LabHttp $port '/api/state' $ms }

    if ($strange.Count -gt 0) { & $open 'PlayMap'; & $refuse (New-LabReason 'kit-open') }

    $playmaps = @($found | Where-Object { 'PlayMap', 'PlayMap.Node' -contains $_.Name })
    $hidden = $false
    foreach ($p in $playmaps) {
        & $open 'PlayMap'
        if (-not $p.CommandLine -or $null -eq $p.Ports) { $hidden = $true; & $refuse (New-LabReason 'gate-hidden' @{ app = 'PlayMap' }); continue }
        if ((Get-LabFirstWord $p.CommandLine) -ne 'engine') { continue }
        [void] $engines.Add($p)
        & $refuse (Get-LabWord 'PlayMap' $p.Ports 9941 { param($port, $ms) Read-LabShow $port $ms } $Ms)
    }
    # A desk or a worker with no node here to ask: its show may run on another computer.
    if ($playmaps.Count -gt 0 -and $engines.Count -eq 0 -and -not $hidden) { & $refuse (New-LabReason 'gate-no-engine' @{ app = 'PlayMap' }) }

    # Patterns is two processes: a watchdog that listens on nothing, and the desk it started. The first is answered for by the second.
    $patterns = @($found | Where-Object { $_.Name -eq 'Patterns' })
    foreach ($p in $patterns) {
        & $open 'Patterns'
        if ($null -eq $p.Ports) { & $refuse (New-LabReason 'gate-hidden' @{ app = 'Patterns' }); continue }
        if (@($p.Ports).Count -eq 0) {
            $kin = @($patterns | Where-Object { @($_.Ports).Count -gt 0 -and $_.ParentId -eq $p.Id })
            if ($kin.Count -gt 0) { continue }
        }
        & $refuse (Get-LabWord 'Patterns' $p.Ports 9696 $http $Ms)
    }

    foreach ($p in @($found | Where-Object { $_.Name -eq 'Stagewatch' })) {
        & $open 'Stagewatch'
        if ($null -eq $p.Ports) { & $refuse (New-LabReason 'gate-hidden' @{ app = 'Stagewatch' }); continue }
        & $refuse (Get-LabWord 'Stagewatch' $p.Ports 9924 $http $Ms)
    }

    # AGMessage has no armed state: open is all that can be said of it. A node program on its port that does not say so is refused.
    foreach ($p in @($found | Where-Object { $_.Name -eq 'node' })) {
        if ($null -ne $p.Ports -and (@($p.Ports) + @($p['Elsewhere'])) -notcontains $script:HealthPort) { continue }
        & $open 'AGMessage'
        if ($null -eq $p.Ports) { & $refuse (New-LabReason 'gate-hidden' @{ app = 'AGMessage' }); continue }
        if (@($p.Ports) -notcontains $script:HealthPort) { & $refuse (New-LabReason 'gate-no-door' @{ app = 'AGMessage' }); continue }
        $answer = Read-LabHttp $script:HealthPort '/api/health' $Ms
        $ok = $null
        if ($answer.Kind -eq 'json') { $ok = Get-LabField $answer.Body 'ok' }
        if ($answer.Kind -ne 'json') { & $refuse (Test-LabIdle 'AGMessage' $answer) }
        elseif (-not ($ok -is [bool] -and $ok)) { & $refuse (New-LabReason 'gate-missing' @{ app = 'AGMessage'; field = 'ok' }) }
    }

    $verdict = if ($why.Count -gt 0) { 'refused' } elseif ($apps.Count -gt 0) { 'open' } else { 'clear' }
    return @{ Verdict = $verdict; Reasons = $why.ToArray(); Apps = $apps.ToArray(); Engines = $engines.ToArray() }
}

# The gate, asked now: <Read> gives the open programs. When they cannot be read, that refuses too.
function Get-LabGate([scriptblock] $Read, [string] $Kit, [int] $Ms = 5000) {
    try { $programs = @(& $Read) }
    catch { return @{ Verdict = 'refused'; Reasons = @(New-LabReason 'gate-blind'); Apps = @(); Engines = @() } }
    return Get-LabVerdict $programs $Kit $Ms
}

# Whether a line may go on under <Allow>: 'none' wants no show program open at all (a load, a full screen), 'idle' lets one stay open that
# says no show runs (the watch line). '' or the reason.
function Test-LabMayRun($Gate, [string] $Allow) {
    if ($Gate.Verdict -eq 'refused') { return $Gate.Reasons[0] }
    if ($Gate.Verdict -eq 'open' -and $Allow -ne 'idle') { return New-LabReason 'close-first' @{ app = $Gate.Apps[0] } }
    return ''
}

# ------------------------------------------------------------------------------------------------------------------- the kit's own programs

# Whether this is the only run of the kit on this computer; it stays so until this process ends, however it ends. Two runs at once would
# each measure the other. One that belongs to another person signed in here may not be opened, which says that it is there.
function Enter-LabRun {
    $new = $false
    try { $held = New-Object System.Threading.Mutex($false, 'Global\PlayMapLabKit', [ref] $new) }
    catch [System.UnauthorizedAccessException] { return $false }
    if (-not $new) { $held.Dispose(); return $false }
    $script:OnlyRun = $held
    return $true
}

# Whether this run of the kit started <Process>, itself or through a program it started. Where Windows does not say, it did not.
function Test-LabStarted($Process) {
    if ($script:OnWindows) {
        if ($null -eq $script:Job) { return $false }
        try { return $script:Job.Holds($Process.Handle) } catch { return $false }
    }
    $ids = @($script:Started | ForEach-Object { $_.Id })
    for ($p = $Process; $null -ne $p; $p = $p.Parent) { if ($ids -contains $p.Id) { return $true } }
    return $false
}

# Whether <Process> has ended since it was listed. Where Windows does not say, it has not.
function Test-LabEnded($Process) {
    try { return $Process.HasExited } catch { return $false }
}

# One argument as Windows splits a command line back: quoted where it has a space.
function Format-LabArgument([string] $Text) {
    if ($Text -match '"') { throw 'an argument of the kit''s holds a quote' }
    if ($Text -match '\s' -or $Text -eq '') { return '"' + ($Text -replace '(\\+)$', '$1$1') + '"' }
    return $Text
}

# The act itself, by itself so that a test can answer for Windows.
$script:Begin = { param($How) [System.Diagnostics.Process]::Start($How) }

# Starts one of the kit's programs, in the kit's own window, its two outputs written to files in the raw folder. It and whatever it starts
# are held in one Windows job, so that they end with the kit however the kit ends. A start that Windows refuses keeps Windows' own number,
# and a path is a path: Start-Process hands on neither, for it says the refusal in words alone and reads a folder's square brackets as a pattern.
function Start-LabProgram([string] $Exe, [string[]] $Arguments, [string] $Out, [string] $Name) {
    if ($script:OnWindows -and $null -eq $script:Job) { Import-LabNative; $script:Job = New-Object LabKit.Job }
    $how = New-Object System.Diagnostics.ProcessStartInfo
    $how.FileName = $Exe
    $how.Arguments = @($Arguments | ForEach-Object { Format-LabArgument $_ }) -join ' '
    $how.UseShellExecute = $false
    $how.RedirectStandardOutput = $true
    $how.RedirectStandardError = $true
    $files = @()
    try {
        # Unbuffered, so that what a program said is in its file when the kit's window is closed.
        foreach ($end in 'out', 'err') { $files += New-Object System.IO.FileStream (Join-Path $Out "$Name.$end.txt"), 'Create', 'Write', 'Read', 1 }
        $process = & $script:Begin $how
    }
    catch { foreach ($f in $files) { $f.Dispose() }; throw }
    [void] $script:Started.Add($process)
    [void] $script:Copies.Add(@{ Of = $process; File = $files[0]; Task = $process.StandardOutput.BaseStream.CopyToAsync($files[0]) })
    [void] $script:Copies.Add(@{ Of = $process; File = $files[1]; Task = $process.StandardError.BaseStream.CopyToAsync($files[1]) })
    if ($script:OnWindows -and -not $process.HasExited) {
        try { $script:Job.Add($process.Handle) }
        catch { if (-not $process.HasExited) { $process.Kill(); throw } }
    }
    return $process
}

# Waits until all that the ended <Process> wrote, or every program of the kit's where it is $null, is in its files, and closes them. Ten seconds
# at most: a program it started and left behind can hold its output open. Output that could not be written is a fault.
function Close-LabOutput($Process) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $fault = $null
    foreach ($copy in @($script:Copies | Where-Object { $null -eq $Process -or $_.Of -eq $Process })) {
        while (-not $copy.Task.IsCompleted -and $clock.ElapsedMilliseconds -lt 10000) { Start-Sleep -Milliseconds 5 }
        if ($copy.Task.IsFaulted) { $fault = $copy.Task.Exception.InnerException }
        $copy.File.Dispose()
        $script:Copies.Remove($copy)
    }
    if ($null -ne $fault) { throw $fault }
}

# Windows' own number for a fault, or 0: what a program that would not start is told apart by.
function Get-LabWindowsCode($Fault) {
    $code = 0
    for ($e = $Fault.Exception; $null -ne $e; $e = $e.InnerException) { if ($e -is [System.ComponentModel.Win32Exception]) { $code = $e.NativeErrorCode } }
    return $code
}

# The reason of a line that <Fault> ended. Windows' own numbers for a program it will not start: an application control policy (4551), a rule
# set for the computer (1260), a file its virus check refuses (225), and a start a person declined (1223).
function Get-LabFaultReason($Fault) {
    return New-LabReason $(if (4551, 1260, 225, 1223 -contains (Get-LabWindowsCode $Fault)) { 'blocked' } else { 'own-fault' })
}

function Import-LabNative {
    if (-not ('LabKit.Job' -as [type])) { Add-Type -LiteralPath (Join-Path $PSScriptRoot 'LabKit.Native.cs') }
}

# Ends the programs the kit started that still run, with whatever they started, and waits until they are gone. No other process is ended, by
# name or by number.
function Stop-LabPrograms {
    if ($script:OnWindows) {
        $job = $script:Job
        $script:Job = $null
        # Where Windows refuses to stop the job, closing it ends its programs too.
        if ($null -ne $job) { try { $job.Stop() } catch [System.ComponentModel.Win32Exception] { $null = $_ } finally { $job.Dispose() } }
    }
    else { foreach ($p in $script:Started) { if (-not $p.HasExited) { $p.Kill($true) } } }
    foreach ($p in $script:Started) { [void] $p.WaitForExit(10000) }
    $script:Started.Clear()
    Close-LabOutput $null
}

# Waits for a program the kit started, the gate asked again every <EveryMs> until it ends. A show program that starts, or arms, ends the
# line: the kit's own programs are stopped and the reason comes back. <Also> is asked with it, for what else the line needs: '' or the reason
# to stop. <OnLook> runs between, for a line that samples something of its own.
function Wait-LabProgram($Process, [scriptblock] $Read, [string] $Kit, [string] $Allow, [int] $LimitMs, [int] $EveryMs = 2000, [int] $Ms = 5000, [scriptblock] $OnLook = $null, [int] $LookMs = 250, [scriptblock] $Also = $null) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $next = 0
    while ($true) {
        if ($clock.ElapsedMilliseconds -ge $next) {
            $next = $clock.ElapsedMilliseconds + $EveryMs
            $gate = Get-LabGate $Read $Kit $Ms
            $why = Test-LabMayRun $gate $Allow
            if ($why) {
                Stop-LabPrograms
                $app = if (@($gate.Apps).Count -gt 0) { $gate.Apps[0] } else { 'A show program' }
                return @{ Ended = $false; Reason = (New-LabReason $(if ($gate.Verdict -eq 'open') { 'opened-during' } else { 'armed-during' }) @{ app = $app }) }
            }
            if ($null -ne $Also) { $why = & $Also }
            if ($why) { Stop-LabPrograms; return @{ Ended = $false; Reason = $why } }
        }
        if ($null -ne $OnLook) { & $OnLook }
        if ($Process.WaitForExit([Math]::Min($LookMs, $EveryMs))) {
            Close-LabOutput $Process
            return @{ Ended = $true; Reason = '' }
        }
        if ($clock.ElapsedMilliseconds -ge $LimitMs) {
            Stop-LabPrograms
            return @{ Ended = $false; Reason = (New-LabReason 'took-too-long') }
        }
    }
}

Export-ModuleMember -Function '*-Lab*'
