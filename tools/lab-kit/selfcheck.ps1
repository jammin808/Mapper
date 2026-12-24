# The lab kit's fence: its own parts held to made-up readings, made-up programs and hand-made files, on any machine. It touches no show
# program, starts nothing of PlayMap's and writes only in a temporary folder it takes away.
#   pwsh -NoProfile -File tools/lab-kit/selfcheck.ps1                 every check (the Linux job; the Windows job with 5.1 and with 7)
#   ... selfcheck.ps1 -Folder <a finished evidence folder>            the check of that folder alone
#   ... selfcheck.ps1 -WriteFixtures                                  writes fixture/evidence/expected afresh; read the difference
# Exits 0 when every check held and 1 when one did not, with the words of each.
param([string] $Folder = '', [switch] $WriteFixtures)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$checkout = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($here, '..', '..'))
Import-Module (Join-Path $here 'LabKit.psm1') -Force
Import-Module (Join-Path $here 'LabKit.Gate.psm1') -Force
Import-Module (Join-Path $here 'LabKit.Hardware.psm1') -Force
Import-Module (Join-Path $here 'LabKit.Node.psm1') -Force
$table = Read-LabLines (Join-Path $here 'lines.psd1')

if ($Folder) {
    $faults = @(Test-LabEvidence $Folder $table (Get-LabOwnNames))
    foreach ($f in $faults) { Write-Host "FAULT  $f" }
    if ($faults.Count -eq 0) { Write-Host 'the folder holds' ; exit 0 }
    exit 1
}

$script:held = 0
$script:elsewhere = New-Object System.Collections.ArrayList
$script:fakes = New-Object System.Collections.ArrayList
$windows = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
$script:broken = New-Object System.Collections.ArrayList
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('lab-kit-selfcheck-' + [Guid]::NewGuid().ToString('N'))
[void] (New-Item -ItemType Directory -Path $temp)

function Check([string] $Words, [scriptblock] $Body) {
    try { & $Body; $script:held++; Write-Host "ok     $Words" }
    catch {
        [void] $script:broken.Add($Words)
        Write-Host "FAULT  $Words"
        Write-Host "       $($_.Exception.Message)"
        Write-Host "       $((@($_.ScriptStackTrace -split "`n") | Select-Object -First 2) -join '; ')"
    }
}
# A check only Windows can make: elsewhere it is named as not run and never counted as held.
function OnWindows([string] $Words, [scriptblock] $Body) {
    if ($windows) { Check $Words $Body } else { [void] $script:elsewhere.Add($Words); Write-Host "not run, it needs Windows: $Words" }
}
function Assert($Held, [string] $Words) { if (-not $Held) { throw $Words } }
function Assert-Same($Is, $Should, [string] $What) { if ("$Is" -cne "$Should") { throw "$What is '$Is', not '$Should'" } }
function Get-Refusal([scriptblock] $Body) { try { [void] (& $Body) } catch { return $_.Exception.Message } return '' }
function Read-Text([string] $Path) { return [System.IO.File]::ReadAllText($Path).Replace("`r`n", "`n") }
$script:places = 0
function New-Place { $script:places++; return Join-Path $temp "place-$($script:places)" }

try {

# ------------------------------------------------------------------------------------------------------------ the scripts and the table

Check 'every script and table is plain ASCII (Windows PowerShell reads a file without a mark in the machine''s own code page)' {
    $files = @(Get-ChildItem -LiteralPath $here -Recurse -File | Where-Object { '.ps1', '.psm1', '.psd1', '.cmd', '.cs' -contains $_.Extension })
    Assert ($files.Count -ge 4) 'the scripts were not found'
    foreach ($f in $files) {
        $bytes = [System.IO.File]::ReadAllBytes($f.FullName)
        for ($i = 0; $i -lt $bytes.Length; $i++) { if ($bytes[$i] -gt 126) { throw "$($f.Name) has a character outside ASCII at byte $i" } }
    }
}

Check 'no script uses a word of PowerShell 7 that Windows PowerShell 5.1 cannot read' {
    foreach ($f in @(Get-ChildItem -LiteralPath $here -Recurse -File | Where-Object { '.ps1', '.psm1' -contains $_.Extension })) {
        $tokens = $null; $errors = $null
        $tree = [System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref] $tokens, [ref] $errors)
        Assert (@($errors).Count -eq 0) "$($f.Name) does not parse: $(@($errors | ForEach-Object { $_.Message }) -join '; ')"
        foreach ($t in $tokens) {
            if ('QuestionMark', 'QuestionQuestion', 'QuestionQuestionEquals', 'QuestionDot', 'QuestionLBracket', 'AndAnd', 'OrOr', 'Clean' -contains "$($t.Kind)") {
                throw "$($f.Name) line $($t.Extent.StartLineNumber): $($t.Text) is PowerShell 7's"
            }
        }
        $asked = $tree.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandParameterAst] }, $true)
        foreach ($p in $asked) {
            if ('AsHashtable', 'Parallel', 'DateKind', 'SkipLimitCheck', 'Depth' -contains $p.ParameterName) { throw "$($f.Name) line $($p.Extent.StartLineNumber): -$($p.ParameterName) is not in 5.1, or is not the same there" }
        }
    }
}

Check 'every line of the plan''s lab table is in lines.psd1 once, and no other L line' {
    $plan = Read-Text ([System.IO.Path]::Combine($checkout, 'docs', 'round3', 'PLAN.md'))
    $section = [regex]::Match($plan, '(?s)\n## 7\. The lab checklist\n(.*?)\n## 8\. ').Groups[1].Value
    $planned = @([regex]::Matches($section, '(?m)^\| (L\d+) \|') | ForEach-Object { $_.Groups[1].Value } | Sort-Object)
    Assert ($planned.Count -gt 20) 'section 7 was not found in the plan'
    $ours = @($table | Where-Object { $_.Id -clike 'L*' } | ForEach-Object { $_.Id } | Sort-Object)
    Assert-Same ($ours -join ' ') ($planned -join ' ') 'the L lines of the table'
}

Check 'a line that can run has minutes, needs and a group, and one that cannot has its reason' {
    foreach ($l in $table) {
        if ($l.Why) { Assert ($l.Minutes -eq 0 -and -not $l.Group -and -not $l.Built) "$($l.Id) never runs and has a group, minutes or code" }
        else { Assert ($l.Minutes -gt 0 -and @($l.Needs).Count -gt 0 -and $l.Group) "$($l.Id) could run and has no minutes, needs or group" }
    }
}

# --------------------------------------------------------------------------------------------------------- the evidence folder

$made = Import-PowerShellDataFile -LiteralPath ([System.IO.Path]::Combine($here, 'fixture', 'evidence', 'run.psd1'))
function Get-MadeResults($Legs = $made.Legs, $Change = @{}) {
    foreach ($l in $table) {
        if ($l.Id -eq 'K1') {
            $r = New-LabResult 'K1' 'PASS' ''
            foreach ($k in $made.K1.Keys) { $r[$k] = $made.K1[$k] }
            $r['rows'] = @{ 'legs.csv' = $Legs }
        }
        elseif ($l.Why) { $r = New-LabResult $l.Id 'NOT RUN' $l.Why }
        else { $r = New-LabResult $l.Id 'NOT RUN' (New-LabReason 'not-built') }
        if ($l.Id -eq 'K1') { foreach ($k in $Change.Keys) { $r[$k] = $Change[$k] } }
        , $r
    }
}
function Copy-Leg([int] $Index, [string] $Column, $Value) {
    $legs = foreach ($leg in $made.Legs) { $leg.Clone() }
    $legs[$Index][$Column] = $Value
    return $legs
}
function Read-Manifest([string] $At) { return ([System.IO.File]::ReadAllText((Join-Path $At 'manifest.json')) | ConvertFrom-Json) }

Check 'a made-up run writes the folder fixture/evidence/expected holds, byte for byte, and its check finds nothing' {
    $at = New-Place
    $faults = @(Save-LabEvidence $at $table $made.Run $made.Hardware @(Get-MadeResults) $made.Own)
    Assert ($faults.Count -eq 0) "the folder has faults: $($faults -join '; ')"
    $expected = [System.IO.Path]::Combine($here, 'fixture', 'evidence', 'expected')
    if ($WriteFixtures) {
        if (Test-Path -LiteralPath $expected) { Remove-Item -LiteralPath $expected -Recurse -Force }
        Copy-Item -LiteralPath $at -Destination $expected -Recurse
        Write-Host "       written: $expected"
    }
    $wrote = @(Get-ChildItem -LiteralPath $at -Recurse -File | ForEach-Object { $_.FullName.Substring($at.Length + 1).Replace('\', '/') } | Sort-Object)
    $should = @(Get-ChildItem -LiteralPath $expected -Recurse -File | ForEach-Object { $_.FullName.Substring($expected.Length + 1).Replace('\', '/') } | Sort-Object)
    Assert-Same ($wrote -join ' ') ($should -join ' ') 'the folder''s files'
    foreach ($name in $wrote) { Assert ((Read-Text (Join-Path $at $name)) -ceq (Read-Text (Join-Path $expected $name))) "$name is not the one expected" }
}

Check 'a column the kit does not name is never written' {
    $at = New-Place
    Assert (@(Save-LabEvidence $at $table $made.Run $made.Hardware @(Get-MadeResults) $made.Own).Count -eq 0) 'the folder has faults'
    $text = Read-Text ([System.IO.Path]::Combine($at, 'lines', 'K1', 'legs.csv'))
    Assert (-not $text.Contains('words')) 'the column words was copied through'
    Assert (-not $text.Contains('a column the kit does not keep')) 'a cell of an unnamed column was copied through'
}

Check 'a folder with a column, a file or a field added by hand is refused' {
    foreach ($how in 'column', 'file', 'field') {
        $at = New-Place
        Assert (@(Save-LabEvidence $at $table $made.Run $made.Hardware @(Get-MadeResults) $made.Own).Count -eq 0) 'the folder has faults'
        $csv = [System.IO.Path]::Combine($at, 'lines', 'K1', 'legs.csv')
        $json = Join-Path $at 'manifest.json'
        if ($how -eq 'column') { [System.IO.File]::WriteAllText($csv, ((Read-Text $csv) -replace '(?m)$(?<!\A)(?<=.)', ',more')) }
        if ($how -eq 'file') { [System.IO.File]::WriteAllText((Join-Path $at 'node.log'), 'a log') }
        if ($how -eq 'field') { [System.IO.File]::WriteAllText($json, (Read-Text $json).Replace('"practice": true,', '"practice": true, "by": "someone",')) }
        Assert (@(Test-LabEvidence $at $table $made.Own).Count -gt 0) "a $how added by hand was not seen"
    }
}

Check 'a line of the table that has no result, or two, is refused' {
    $all = @(Get-MadeResults)
    $without = @($all | Where-Object { $_['id'] -ne 'L2' })
    Assert ("$(@(Save-LabEvidence (New-Place) $table $made.Run $made.Hardware $without $made.Own))" -match 'L2 has no result') 'L2 went missing without a word'
    Assert (@(Save-LabEvidence (New-Place) $table $made.Run $made.Hardware ($all + @(, $all[3])) $made.Own).Count -gt 0) 'a line with two results was written'
    # The same read back from a folder: a row taken out of the manifest by hand.
    $at = New-Place
    Assert (@(Save-LabEvidence $at $table $made.Run $made.Hardware $all $made.Own).Count -eq 0) 'the folder has faults'
    $json = Join-Path $at 'manifest.json'
    $text = Read-Text $json
    [System.IO.File]::WriteAllText($json, ($text -replace '(?s)    \{\n      "id": "L2",.*?\n    \},\n', ''))
    Assert ("$(@(Test-LabEvidence $at $table $made.Own))" -match 'L2 is in manifest.json 0 times') 'a row taken out of the manifest was not missed'
}

Check 'a value that does not fit its type fails its line, keeps no file and no figure, and is said without the value' {
    foreach ($bad in @(@('renderer', 'C:\Users\canaryperson\driver'), @('renderer', 'GPU of canary@example.com'), @('renderer', 'GPU 192.168.7.20'), @('renderer', 'K7QM-3XWD-P9RA'),
            @('renderer', '00112233445566778899aabbccddeeff'), @('renderer', '00:11:22:33:44:55'), @('renderer', 'fe80::1ff:fe23:4567:890a'), @('renderer', 'GPU 2001:db8::1'), @('renderer', '2001:db8:0:0:1:2:3:4'), @('node_processors', 'lots'), @('class_at_work', 'Realtime'), @('fps_at_end', '59,9'))) {
        $at = New-Place
        $faults = @(Save-LabEvidence $at $table $made.Run $made.Hardware @(Get-MadeResults (Copy-Leg 1 $bad[0] $bad[1])) $made.Own)
        Assert ($faults.Count -eq 0) "the rest of the folder was not written: $($faults -join '; ')"
        $row = @((Read-Manifest $at).lines | Where-Object { $_.id -eq 'K1' })[0]
        Assert-Same $row.result 'BLOCKED' "K1 with $($bad[0]) $($bad[1])"
        Assert ($row.reason -match $bad[0] -and $row.reason -match 'legs.csv') "the reason does not name the column: $($row.reason)"
        Assert (@($row.files).Count -eq 0 -and @($row.figures).Count -eq 0) 'the line kept a file or a figure'
        foreach ($f in @(Get-ChildItem -LiteralPath $at -Recurse -File)) { Assert (-not (Read-Text $f.FullName).Contains($bad[1])) "$($f.Name) holds the refused value" }
    }
}

Check 'a name or an address of this machine in a column that allows its shape takes the folder away' {
    foreach ($leak in 'GPU of canaryperson', 'Canary-PC', 'GPU bo', 'GPU 001122334455') {
        $own = @{ Names = $made.Own.Names; Addresses = @($made.Own.Addresses) + '001122334455' }
        $at = New-Place
        $faults = @(Save-LabEvidence $at $table $made.Run $made.Hardware @(Get-MadeResults (Copy-Leg 1 'renderer' $leak)) $own)
        Assert ("$faults" -match 'lines/K1/legs.csv holds') "'$leak' was let through: $($faults -join '; ')"
        Assert (-not ("$faults".Contains($leak))) 'the words carry what they found'
        Assert (-not (Test-Path -LiteralPath $at)) 'the folder is still there'
    }
}

Check 'a user called by one of the kit''s own words does not take every folder away, and is still found in a path' {
    $words = Get-LabOwnWords $table
    foreach ($name in 'Screen', 'display', 'Desk') { Assert-Same (Find-LabLeak 'a screen, the desk; Display' @{ Names = @($name); Addresses = @() } $words) '' "the search for $name" }
    Assert (Find-LabLeak 'C:\Users\User\x' @{ Names = @('User'); Addresses = @() } $words) 'a path with the user in it was let through'
    Assert (Find-LabLeak 'the machine of bo here' @{ Names = @('bo'); Addresses = @() } $words) 'a short name was let through'
    Assert-Same (Find-LabLeak 'the boat' @{ Names = @('bo'); Addresses = @() } $words) '' 'a short name inside a word'
}

Check 'what no folder may hold is found anywhere in it, and a hash, a commit and a version are not taken for it' {
    $none = @{ Names = @(); Addresses = @() }
    foreach ($text in 'token K7QM-3XWD-P9RA', 'key 0123456789abcdef0123456789ABCDEF', '/home/someone/x', 'http://x', 'at 192.168.1.4', 'at fe80::1ff:fe23:4567:890a', 'at 2001:DB8::', '::ffff:10.0.0.1', '2001:db8:0:0:1:2:3:4', 'ff:ee:dd:cc:bb:aa', '"token": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"') {
        Assert (Find-LabLeak $text $none '') "'$text' was let through"
    }
    foreach ($text in ('"sha256": "' + ('ab' * 32) + '"'), ('"commit": "' + ('0a' * 20) + '"'), '"driver": "31.0.21.5"', '"version": "0.2.0.14"', 'Kit 0.2.0.14, 2026', '127.0.0.1:9941', '2026-12-24 10:00:00Z to 2026-12-24 10:09:30Z') {
        Assert-Same (Find-LabLeak $text $none '') '' "the search of $text"
    }
}

Check 'a NOT RUN or BLOCKED line has its reason, a line that never started has no figure, and a reason is one of the kit''s own' {
    foreach ($change in @{ result = 'BLOCKED'; reason = $null }, @{ result = 'NOT RUN'; reason = (New-LabReason 'not-agreed') }, @{ result = 'BLOCKED'; reason = 'System.IO.IOException: boom' }) {
        Assert (@(Save-LabEvidence (New-Place) $table $made.Run $made.Hardware @(Get-MadeResults $made.Legs $change) $made.Own).Count -gt 0) "$($change.result) with '$($change.reason)' was written"
    }
    Assert (Get-Refusal { New-LabReason 'value-not-allowed' @{ file = 'lines/K1/legs.csv'; column = 'C:\Users' } }) 'a slot took what is not of its type'
}

Check 'a reading that failed is written as not read, and an empty one as none' {
    $json = Read-Text ([System.IO.Path]::Combine($here, 'fixture', 'evidence', 'expected', 'SUMMARY.md'))
    Assert ($json.Contains('- Displays: not read')) 'a failed reading of the displays is not said'
    Assert ($json.Contains('- Restart waiting for: none')) 'a reading that found nothing is not said'
}

Check 'this machine''s own names are read' {
    $own = Get-LabOwnNames
    Assert (@($own.Names).Count -gt 0) 'no name was read'
    Assert ($own.Names -contains [Environment]::MachineName) 'the machine''s name is not among them'
}

# --------------------------------------------------------------------------------------------------------------------------- the gate

# A made-up show program: a listener on a port of its own that answers as <How> says when a question comes. How.Wire is a line wire (Lines
# holds what it writes), else HTTP (Code and Body). How.Mute answers nothing. How.Asked has every question it was asked.
function New-Fake([hashtable] $How) {
    $how = [hashtable]::Synchronized($How)
    $how['Asked'] = [System.Collections.ArrayList]::Synchronized((New-Object System.Collections.ArrayList))
    $listener = New-Object System.Net.Sockets.TcpListener ([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $how['Port'] = $listener.LocalEndpoint.Port
    $shell = [PowerShell]::Create()
    [void] $shell.AddScript({
            param($listener, $how)
            $open = New-Object System.Collections.ArrayList
            try {
                while ($true) {
                    $client = $listener.AcceptTcpClient()
                    [void] $open.Add($client)
                    $stream = $client.GetStream()
                    $text = ''
                    $buffer = New-Object byte[] 4096
                    $end = if ($how['Wire']) { "`n" } else { "`r`n`r`n" }
                    while (-not $text.Contains($end)) {
                        $n = $stream.Read($buffer, 0, $buffer.Length)
                        if ($n -eq 0) { break }
                        $text += [System.Text.Encoding]::ASCII.GetString($buffer, 0, $n)
                    }
                    [void] $how['Asked'].Add($text)
                    if ($how['Mute']) { continue }
                    if ($how['Wire']) { $reply = $how['Lines'] }
                    else { $reply = "HTTP/1.1 $($how['Code']) x`r`nContent-Type: application/json`r`nContent-Length: $($how['Body'].Length)`r`nConnection: close`r`n`r`n$($how['Body'])" }
                    $bytes = [System.Text.Encoding]::ASCII.GetBytes($reply)
                    $stream.Write($bytes, 0, $bytes.Length)
                    if (-not $how['Wire']) { $client.Close() }
                }
            }
            catch { $how['Ended'] = $_.Exception.Message }
            finally { foreach ($c in $open) { $c.Close() } }
        }).AddArgument($listener).AddArgument($how)
    [void] $shell.BeginInvoke()
    [void] $script:fakes.Add(@{ Listener = $listener; Shell = $shell })
    return $how
}
function New-Http([int] $Code, [string] $Body) { return New-Fake @{ Code = $Code; Body = $Body } }
function New-Wire([string] $Lines) { return New-Fake @{ Wire = $true; Lines = $Lines } }

$kitFolder = Join-Path $temp 'kit'
$otherFolder = Join-Path $temp 'programs'
$script:nextId = 100
function New-Program([string] $Name, $Ports, [string] $Words = '', [string] $In = $otherFolder) {
    $script:nextId++
    $path = Join-Path $In "$Name.exe"
    return @{ Name = $Name; Id = $script:nextId; ParentId = 1; Path = $path; CommandLine = "`"$path`" $Words".TrimEnd(); Ports = @($Ports) }
}
function New-Engine([string] $Lines, [string] $In = $otherFolder) { return New-Program 'PlayMap' (New-Wire $Lines)['Port'] 'engine --headless' $In }
function Get-Verdict($Programs) { return Get-LabVerdict @($Programs) $kitFolder 600 }
function Assert-Gate($Programs, [string] $Verdict, [string] $Words, [string] $What) {
    $gate = Get-Verdict $Programs
    Assert-Same $gate.Verdict $Verdict "$What ($($gate.Reasons -join ' '))"
    if ($Words) { Assert-Same ($gate.Reasons -join ' ') $Words $What }
    foreach ($r in $gate.Reasons) { Assert (Test-LabReason $r $table) "'$r' is not one of the kit's reasons" }
}
$disarmed = "NONCE 0123456789abcdef0123456789abcdef`nSTATE {`"armed`":true}`nOK @labkit {`"armed`":false,`"by`":`"canaryperson`",`"since`":0}`n"
$armed = "OK @labkit {`"armed`":true,`"by`":`"canaryperson`",`"since`":1}`n"
$atRest = '{"name":"x","cuestack":{"armed":false,"hold":false},"live":false,"screens":[]}'
$timerIdle = '{"state":"idle","output":"closed","network":"ok"}'

Check 'the gate is clear with no show program open, and PlayMap, Patterns and Stagewatch at rest are open and no more' {
    Assert-Gate @() 'clear' '' 'nothing open'
    Assert-Gate @(New-Engine $disarmed) 'open' '' 'PlayMap disarmed'
    Assert-Gate @(New-Program 'Patterns' (New-Http 200 $atRest)['Port']) 'open' '' 'Patterns at rest'
    Assert-Gate @(New-Program 'Stagewatch' (New-Http 200 $timerIdle)['Port']) 'open' '' 'Stagewatch at rest'
}

Check 'PlayMap is refused when it is armed, silent, refusing, unreadable, or has no wire on this computer' {
    Assert-Gate @(New-Engine $armed) 'refused' 'PlayMap is armed for a show.' 'armed'
    Assert-Gate @(New-Program 'PlayMap' (New-Fake @{ Wire = $true; Mute = $true })['Port'] 'engine') 'refused' 'PlayMap is open and did not answer when the kit asked whether a show runs.' 'silent'
    Assert-Gate @(New-Engine "ERR @labkit pair first: canaryperson`n") 'refused' 'PlayMap is open and would not say whether a show runs.' 'refused'
    Assert-Gate @(New-Engine "OK @labkit yes`n") 'refused' 'PlayMap is open and the kit could not read its answer.' 'not JSON'
    Assert-Gate @(New-Engine "OK @other {`"armed`":false}`n") 'refused' 'PlayMap is open and did not answer when the kit asked whether a show runs.' 'another''s answer'
    foreach ($body in '{"by":"x"}', '{"armed":"false"}', '{"armed":null}', '{"Armed":false}', '{"show":{"armed":false}}') {
        Assert-Gate @(New-Engine "OK @labkit $body`n") 'refused' 'PlayMap is open and its answer does not say whether a show runs (no armed).' $body
    }
    # Bound to the venue's network alone: its port is known and 127.0.0.1 has nothing there.
    Assert-Gate @(New-Program 'PlayMap' 1 'engine') 'refused' 'PlayMap is open and the kit has no way to ask it whether a show runs.' 'not on loopback'
    Assert-Gate @(New-Program 'PlayMap' @() 'engine') 'refused' 'PlayMap is open and the kit has no way to ask it whether a show runs.' 'no port'
    Assert-Gate @(New-Program 'PlayMap' @()) 'refused' 'PlayMap is open here with no player of its own to ask. Its show may run on another computer.' 'a desk alone'
    $hidden = New-Engine $disarmed; $hidden.CommandLine = $null
    Assert-Gate @($hidden) 'refused' 'PlayMap is open and Windows does not let the kit see how it runs.' 'no command line'
    $hidden = New-Engine $disarmed; $hidden.Ports = $null
    Assert-Gate @($hidden) 'refused' 'PlayMap is open and Windows does not let the kit see how it runs.' 'no ports read'
}

Check 'every PlayMap node is asked, a desk and its workers are answered for by their node, and a wire on another port is found' {
    $web = New-Http 400 'no'
    $engine = New-Program 'PlayMap' @($web['Port'], (New-Wire $disarmed)['Port']) 'engine'
    Assert-Gate @($engine, (New-Program 'PlayMap' @()), (New-Program 'PlayMap' @() 'shader-worker')) 'open' '' 'a desk, a node and a worker'
    Assert-Gate @($engine, (New-Program 'PlayMap.Node' (New-Wire $armed)['Port'] 'engine')) 'refused' 'PlayMap is armed for a show.' 'a second node, armed'
    Assert-Same (@((Get-Verdict @($engine)).Engines).Count) 1 'the nodes found'
}

Check 'Patterns is refused when its cue stack is armed, when it is live, and when either is not said' {
    foreach ($case in @(@('{"cuestack":{"armed":true},"live":false}', 'Patterns is armed for a show.'), @('{"cuestack":{"armed":false},"live":true}', 'Patterns is live.'),
            @('{"cuestack":{"armed":false}}', 'Patterns is open and its answer does not say whether a show runs (no live).'), @('{"live":false}', 'Patterns is open and its answer does not say whether a show runs (no armed).'),
            @('[1]', 'Patterns is open and the kit could not read its answer.'), @('<html>', 'Patterns is open and the kit could not read its answer.'))) {
        Assert-Gate @(New-Program 'Patterns' (New-Http 200 $case[0])['Port']) 'refused' $case[1] $case[0]
    }
    foreach ($code in 401, 403, 302, 500) {
        Assert-Gate @(New-Program 'Patterns' (New-Http $code $atRest)['Port']) 'refused' "Patterns is open and would not say whether a show runs (code $code)." "code $code"
    }
    Assert-Gate @(New-Program 'Patterns' (New-Fake @{ Mute = $true })['Port']) 'refused' 'Patterns is open and did not answer when the kit asked whether a show runs.' 'silent'
}

Check 'Patterns'' watchdog, which listens on nothing, is answered for by the desk it started and by nothing else' {
    $desk = New-Program 'Patterns' (New-Http 200 $atRest)['Port'] '--child'
    $watchdog = New-Program 'Patterns' @()
    $desk.ParentId = $watchdog.Id
    Assert-Gate @($watchdog, $desk) 'open' '' 'a watchdog and its desk'
    Assert-Gate @($watchdog) 'refused' 'Patterns is open and the kit has no way to ask it whether a show runs.' 'a watchdog alone'
    $desk.ParentId = 1
    Assert-Gate @($watchdog, $desk) 'refused' 'Patterns is open and the kit has no way to ask it whether a show runs.' 'a watchdog and another''s desk'
}

Check 'Stagewatch is refused unless its timer is idle and its output closed, and while it is stuck' {
    foreach ($case in @(@('{"state":"running","output":"closed"}', 'Stagewatch has a timer that is not idle.'), @('{"state":"paused","output":"closed"}', 'Stagewatch has a timer that is not idle.'),
            @('{"state":"idle","output":"full"}', 'Stagewatch has its output window open.'), @('{"state":"idle","output":"closed","stuck":true}', 'Stagewatch says it is stuck, so what it shows may be old.'),
            @('{"state":"idle"}', 'Stagewatch is open and its answer does not say whether a show runs (no output).'), @('{}', 'Stagewatch is open and its answer does not say whether a show runs (no state).'))) {
        Assert-Gate @(New-Program 'Stagewatch' (New-Http 200 $case[0])['Port']) 'refused' $case[1] $case[0]
    }
    Assert-Gate @(New-Program 'Stagewatch' (New-Http 401 '')['Port']) 'refused' 'Stagewatch is open and would not say whether a show runs (code 401).' 'a viewing code'
}

Check 'AGMessage has no armed state: open is what it is, and a node program on its port that does not say so is refused' {
    $answers = @{ '{"ok":true,"version":"0.5.1"}' = 'ok'; '{"ok":false}' = 'not ok'; '' = 'unread' }
    foreach ($body in $answers.Keys) {
        $server = New-Http 200 $body
        & (Get-Module LabKit.Gate) { param($p) $script:HealthPort = $p } $server['Port']
        try {
            if ($answers[$body] -eq 'ok') { Assert-Gate @((New-Program 'node' $server['Port']), (New-Program 'node' @())) 'open' '' $body }
            elseif ($answers[$body] -eq 'not ok') { Assert-Gate @(New-Program 'node' $server['Port']) 'refused' 'AGMessage is open and its answer does not say whether a show runs (no ok).' $body }
            else { Assert-Gate @(New-Program 'node' $server['Port']) 'refused' 'AGMessage is open and the kit could not read its answer.' 'an empty answer' }
        }
        finally { & (Get-Module LabKit.Gate) { $script:HealthPort = 3023 } }
        Assert (@($server['Asked'])[0] -clike 'GET /api/health *') 'the question was another'
    }
    Assert-Gate @(New-Program 'node' 8080) 'clear' '' 'a node program that is not AGMessage'
}

Check 'the kit''s own PlayMap is no show program, and one beside the kit''s folder, or whose file cannot be read, is' {
    Assert-Gate @(New-Engine $armed $kitFolder) 'clear' '' 'the kit''s own node'
    Assert-Gate @(New-Engine $armed (Join-Path $kitFolder 'app')) 'clear' '' 'the kit''s own node, in a folder of its folder'
    Assert-Gate @(New-Engine $armed "${kitFolder}2") 'refused' 'PlayMap is armed for a show.' 'a folder whose name only begins like the kit''s'
    Assert-Gate @(New-Engine $armed ([System.IO.Path]::Combine($kitFolder, '..', 'x'))) 'refused' 'PlayMap is armed for a show.' 'a way out of the kit''s folder'
    $hidden = New-Engine $disarmed; $hidden.Path = $null
    Assert-Gate @($hidden) 'open' '' 'a file that cannot be read'
    $hidden = New-Engine $armed; $hidden.Path = $null
    Assert-Gate @($hidden) 'refused' 'PlayMap is armed for a show.' 'a file that cannot be read, armed'
}

# A row of Windows' list of listening doors.
function New-Door([string] $Address, [int] $Port, [int] $Id) { return New-Object psobject -Property @{ LocalAddress = $Address; LocalPort = $Port; OwningProcess = $Id } }
Check 'a program is asked only where 127.0.0.1 reaches that program itself, never where another on the same port number would answer for it' {
    foreach ($case in @(@('its own door', @((New-Door '127.0.0.1' 9941 5)), '9941', ''), @('every address', @((New-Door '0.0.0.0' 9941 5)), '9941', ''), @('IPv4 and IPv6 alike', @((New-Door '::' 9941 5)), '9941', ''),
            @('a network address alone', @((New-Door '10.0.0.5' 9941 5)), '', '9941'), @('IPv6''s own loopback alone', @((New-Door '::1' 9941 5)), '', '9941'),
            @('another on 127.0.0.1', @((New-Door '10.0.0.5' 9941 5), (New-Door '127.0.0.1' 9941 6)), '', '9941'), @('another closer than every address', @((New-Door '0.0.0.0' 9941 5), (New-Door '127.0.0.1' 9941 6)), '', '9941'),
            @('another closer than IPv6', @((New-Door '::' 9941 5), (New-Door '0.0.0.0' 9941 6)), '', '9941'), @('it is the closer', @((New-Door '127.0.0.1' 9941 5), (New-Door '0.0.0.0' 9941 6)), '9941', ''),
            @('two on one door', @((New-Door '127.0.0.1' 9941 5), (New-Door '127.0.0.1' 9941 6)), '', '9941'),
            @('two ports, one of them reached', @((New-Door '0.0.0.0' 9941 5), (New-Door '::' 9941 5), (New-Door '10.0.0.5' 9942 5)), '9941', '9942'), @('nothing', @((New-Door '0.0.0.0' 9941 6)), '', ''))) {
        $doors = Get-LabDoors $case[1] 5
        Assert-Same "$($doors.Here -join ' ') | $($doors.Elsewhere -join ' ')" "$($case[2]) | $($case[3])" $case[0]
    }
    if (-not $windows) { Assert ($null -eq (Read-LabDoors)) 'a computer that cannot list its doors is read as one with none' }
    $far = New-Program 'node' @(); $far['Elsewhere'] = @(3023)
    Assert-Gate @($far) 'refused' 'AGMessage is open and the kit has no way to ask it whether a show runs.' 'AGMessage on a network address alone'
}

# A program with PlayMap's name in <In>, which does nothing for a minute.
function New-Sleeper([string] $In) {
    [void] (New-Item -ItemType Directory -Path $In -Force)
    $exe = if ($windows) { Join-Path $In 'PlayMap.exe' } else { Join-Path $In 'PlayMap' }
    Copy-Item -LiteralPath $(if ($windows) { Join-Path $env:SystemRoot 'System32\PING.EXE' } else { '/bin/bash' }) -Destination $exe
    return @{ Exe = $exe; Arguments = $(if ($windows) { '-n', '60', '127.0.0.1' } else { '-c', 'sleep 60; true' }) }
}
Check 'a PlayMap from the kit''s own folder is the kit''s only when this run started it: one a second kit or a person opened is refused' {
    $in = New-Place
    $sleeper = New-Sleeper (Join-Path $in 'app')
    $kits = 'A PlayMap or a measuring program from the kit''s own folder is open, and this run of the kit did not start it. Close it first.'
    $own = Start-LabProgram $sleeper.Exe $sleeper.Arguments $temp 'own-sleeper'
    $other = $null
    try {
        Assert-Same @(Read-LabPrograms $in | Where-Object { $_['Strange'] }).Count 0 'the kit''s own taken for a stranger'
        Assert-Same @(Read-LabPrograms $in | Where-Object { $_.Id -eq $own.Id }).Count 0 'the kit''s own taken for a show program'
        $other = Start-Process -FilePath $sleeper.Exe -ArgumentList @($sleeper.Arguments | ForEach-Object { Format-LabArgument $_ }) -PassThru
        $strange = @(Read-LabPrograms $in | Where-Object { $_['Strange'] })
        Assert-Same "$($strange.Count) $($strange[0].Id)" "1 $($other.Id)" 'the one this run did not start'
        $gate = Get-LabVerdict $strange $in 300
        Assert-Same "$($gate.Verdict) $($gate.Reasons -join ' ')" "refused $kits" 'the gate beside it'
        Assert (Test-LabReason $kits $table) 'the reason is not one of the kit''s'
    }
    finally { Stop-LabPrograms; if ($null -ne $other -and -not $other.HasExited) { $other.Kill(); [void] $other.WaitForExit(5000) } }
    Assert $own.HasExited 'the kit''s own still runs'
    Assert-Same @(Read-LabPrograms $in).Count 0 'the programs of its folder once they have ended'
}

Check 'the gate asks with no credential, on 127.0.0.1, and gives a program 5 seconds' {
    $server = New-Http 200 $atRest
    Assert-Gate @(New-Program 'Patterns' $server['Port']) 'open' '' 'Patterns'
    $asked = @($server['Asked'])[0]
    Assert ($asked -clike "GET /api/state HTTP/1.1*") 'the question was another'
    Assert ($asked -notmatch '(?i)authorization|cookie|token|key|pin') 'the question carries a credential'
    Assert ($asked -match "(?i)Host: 127\.0\.0\.1:$($server['Port'])") 'the question went to another address'
    foreach ($name in 'Get-LabVerdict', 'Get-LabGate', 'Wait-LabProgram') {
        $p = @((Get-Command $name).ScriptBlock.Ast.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Ms' })
        Assert-Same $p[0].DefaultValue.Extent.Text '5000' "$name's time for an answer"
    }
}

Check 'when the open programs cannot be read, the gate refuses' {
    $gate = Get-LabGate { throw 'no' } $kitFolder 300
    Assert-Same "$($gate.Verdict) $($gate.Reasons)" 'refused The kit could not read which programs are open.' 'the gate'
}

Check 'a load wants every show program closed, and the watch line lets one stay that says no show runs' {
    $open = Get-Verdict @(New-Engine $disarmed)
    Assert-Same (Test-LabMayRun $open 'none') 'PlayMap is open. Close it first.' 'a load beside PlayMap'
    Assert-Same (Test-LabMayRun $open 'idle') '' 'the watch line beside PlayMap'
    Assert-Same (Test-LabMayRun (Get-Verdict @(New-Engine $armed)) 'idle') 'PlayMap is armed for a show.' 'the watch line beside an armed PlayMap'
    Assert-Same (Test-LabMayRun (Get-Verdict @()) 'none') '' 'nothing open'
}

# A program that does nothing for a minute, in the PowerShell this runs in, with one of its own beside it: <Pids> has both ids.
$ownShell = (Get-Process -Id $PID).Path
function Start-Idle([string] $Pids) {
    $script = Join-Path $temp "idle-$([Guid]::NewGuid().ToString('N')).ps1"
    $inner = Join-Path $temp 'idle-inner.ps1'
    [System.IO.File]::WriteAllText($inner, "Start-Sleep -Seconds 60")
    [System.IO.File]::WriteAllText($script, "`$p = Start-Process -FilePath '$ownShell' -ArgumentList '-NoProfile','-File','`"$inner`"' -PassThru`n[System.IO.File]::WriteAllText('$Pids', `"`$PID `$(`$p.Id)`")`nStart-Sleep -Seconds 60")
    return Start-LabProgram $ownShell @('-NoProfile', '-File', $script) $temp ('idle-' + [Guid]::NewGuid().ToString('N'))
}
function Wait-Pids([string] $Pids) {
    for ($i = 0; $i -lt 200; $i++) { if ((Test-Path -LiteralPath $Pids) -and (Read-Text $Pids) -match '^\d+ \d+$') { return @((Read-Text $Pids) -split ' ' | ForEach-Object { [int] $_ }) }; Start-Sleep -Milliseconds 50 }
    throw 'the made-up program did not start'
}
function Test-Runs([int] $Id) {
    $p = Get-Process -Id $Id -ErrorAction SilentlyContinue
    return ($null -ne $p -and -not $p.HasExited)
}

Check 'a show program that opens or arms part-way through a line stops it: the kit''s programs end with what they started, and nothing else does' {
    foreach ($case in 'opens', 'arms') {
        $wire = New-Wire $disarmed
        $shown = New-Program 'PlayMap' $wire['Port'] 'engine'
        $looks = @{ Count = 0 }
        $read = { $looks.Count++; if ($case -eq 'opens') { if ($looks.Count -ge 4) { $shown } } else { if ($looks.Count -ge 4) { $wire['Lines'] = $armed }; $shown } }.GetNewClosure()
        $stranger = Start-Process -FilePath $ownShell -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 60' -PassThru
        try {
            $pids = Join-Path $temp "pids-$case"
            $mine = Start-Idle $pids
            $both = Wait-Pids $pids
            foreach ($id in $both) { Assert (Test-Runs $id) 'the made-up program is not running' }
            $end = Wait-LabProgram $mine $read $kitFolder $(if ($case -eq 'opens') { 'none' } else { 'idle' }) 30000 100 600 $null 50
            Assert (-not $end.Ended) "the line went on to its end after a show program $case"
            Assert-Same $end.Reason $(if ($case -eq 'opens') { 'PlayMap was opened while this ran, so the kit stopped it.' } else { 'The kit could no longer be sure that no show runs (PlayMap), so it stopped this.' }) $case
            Assert-Same $looks.Count 4 'the looks until it stopped'
            for ($i = 0; $i -lt 100 -and ((Test-Runs $both[0]) -or (Test-Runs $both[1])); $i++) { Start-Sleep -Milliseconds 50 }
            foreach ($id in $both) { Assert (-not (Test-Runs $id)) 'a program the kit started still runs' }
            Assert (Test-Runs $stranger.Id) 'a program the kit did not start was ended'
        }
        finally { if (-not $stranger.HasExited) { $stranger.Kill() } }
    }
}

Check 'a line that ends by itself says so, and one that takes far too long is stopped' {
    $quick = Start-LabProgram $ownShell @('-NoProfile', '-Command', 'exit 3') $temp 'quick'
    $end = Wait-LabProgram $quick { } $kitFolder 'none' 30000 100 300 $null 50
    Assert $end.Ended "it did not end: $($end.Reason)"
    Assert-Same $quick.ExitCode 3 'its exit code'
    $slow = Start-LabProgram $ownShell @('-NoProfile', '-Command', 'Start-Sleep -Seconds 60') $temp 'slow'
    $end = Wait-LabProgram $slow { } $kitFolder 'none' 400 100 300 $null 50
    Assert-Same "$($end.Ended) $($end.Reason)" 'False It took far longer than it should, so the kit stopped it.' 'a slow program'
}

Check 'what else a line needs is asked at every look, and stops it with that reason' {
    $looks = @{ Count = 0 }
    $slow = Start-LabProgram $ownShell @('-NoProfile', '-Command', 'Start-Sleep -Seconds 60') $temp 'needs'
    $end = Wait-LabProgram $slow { } $kitFolder 'none' 30000 100 300 $null 50 { $looks.Count++; if ($looks.Count -ge 3) { 'why' } else { '' } }
    Assert-Same "$($end.Ended) $($end.Reason) $($looks.Count)" 'False why 3' 'the line'
    Assert $slow.HasExited 'its program still runs'
}

Check 'the gate looks again every 2 seconds' {
    $p = @((Get-Command Wait-LabProgram).ScriptBlock.Ast.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'EveryMs' })
    Assert-Same $p[0].DefaultValue.Extent.Text '2000' 'the time between two looks'
}

Check 'an argument with a space or a backslash at its end reaches a program whole' {
    Assert-Same (Format-LabArgument 'a b\') '"a b\\"' 'a folder with a space'
    Assert-Same (Format-LabArgument 'leg') 'leg' 'a plain word'
}

Check 'the helper compiles as C# 5, which is what Windows PowerShell 5.1 has' {
    if ($PSVersionTable.PSVersion.Major -ge 6) {
        $source = Read-Text (Join-Path $here 'LabKit.Native.cs')
        Add-Type -TypeDefinition ($source -replace 'namespace LabKit', 'namespace LabKitAsFive') -CompilerOptions '/langversion:5'
        Assert ('LabKitAsFive.Job' -as [type]) 'the type is not there'
    }
    else { Import-LabNative; Assert ('LabKit.Job' -as [type]) 'the type is not there' }
}

OnWindows 'Windows'' own list of programs: a PlayMap outside the kit''s folder is found with its command line and ports, and the kit''s own is not' {
    $programs = Join-Path $temp 'shown'
    foreach ($folder in $kitFolder, $programs) { [void] (New-Sleeper $folder) }
    $own = Start-LabProgram (Join-Path $kitFolder 'PlayMap.exe') @('-n', '60', '127.0.0.1') $temp 'own-ping'
    $other = $null
    try {
        Assert-Same @(Read-LabPrograms $kitFolder | Where-Object { $_.Name -eq 'PlayMap' }).Count 0 'the PlayMaps found beside the kit''s own'
        $other = Start-Process -FilePath (Join-Path $programs 'PlayMap.exe') -ArgumentList '-n', '60', '127.0.0.1' -PassThru -WindowStyle Hidden
        $found = @(Read-LabPrograms $kitFolder | Where-Object { $_.Name -eq 'PlayMap' })
        Assert-Same $found.Count 1 'the PlayMaps found'
        Assert-Same $found[0].Id $other.Id 'its number'
        Assert ($found[0].CommandLine -match '-n\W+60') 'its command line was not read'
        Assert ($null -ne $found[0].Ports -and @($found[0].Ports).Count -eq 0) 'its ports were not read as none'
        $gate = Get-LabGate { Read-LabPrograms $kitFolder } $kitFolder 500
        Assert-Same $gate.Verdict 'refused' 'the gate beside it'
    }
    finally { Stop-LabPrograms; foreach ($p in $own, $other) { if ($null -ne $p -and -not $p.HasExited) { $p.Kill(); [void] $p.WaitForExit(5000) } } }
    # A program that listens is found with its port: this one, by its number.
    $listener = New-Object System.Net.Sockets.TcpListener ([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { Assert (@((Get-LabDoors (Read-LabDoors) $PID).Here) -contains $listener.LocalEndpoint.Port) 'a listening port was not read' }
    finally { $listener.Stop() }
}

# ---------------------------------------------------------------------------------------------------- the hardware list and the command

$machines = @(Get-ChildItem -LiteralPath ([System.IO.Path]::Combine($here, 'fixture', 'hardware')) -Filter '*.psd1' | Sort-Object Name)
function Read-Machine([string] $Name) { return Import-PowerShellDataFile -LiteralPath ([System.IO.Path]::Combine($here, 'fixture', 'hardware', "$Name.psd1")) }
# A line of the table as it is once the kit has its code: the plan is held to its needs, not to what this version can run.
function Get-AsBuilt([string] $Id) { $l = @($table | Where-Object { $_.Id -eq $Id })[0].Clone(); $l.Built = $true; return $l }
$allParts = @{ playmap = 'x'; probe = 'x'; clips = 'x'; bench = 'x'; presentmon = 'x' }
$clear = @{ Verdict = 'clear'; Reasons = @(); Apps = @(); Engines = @() }

Check 'each made-up machine is read for what it is: its graphics cards, its power, its edition, and what K1 and L4 say of it' {
    Assert-Same (($machines | ForEach-Object { $_.BaseName }) -join ' ') 'basic-render home no-gpu not-read on-battery one-display two-gpus' 'the machines'
    foreach ($m in $machines) {
        $machine = Read-Machine $m.BaseName
        $h = ConvertTo-LabHardware $machine.Hardware
        $gpus = if ($h['adapters']['read']) { @($h['adapters']['items'] | Where-Object { $_['kind'] -eq 'gpu' } | ForEach-Object { $_['name'] }) -join '; ' } else { 'not read' }
        Assert-Same $gpus $machine.Says.Gpus "$($m.BaseName): the graphics cards"
        Assert-Same $(if ($h['power']['read']) { $h['power']['source'] } else { 'not read' }) $machine.Says.Power "$($m.BaseName): the power"
        Assert-Same $h['chassis']['value'] $machine.Says.Chassis "$($m.BaseName): the machine"
        Assert-Same $h['windows']['home'] $machine.Says.Home "$($m.BaseName): Windows Home"
        foreach ($id in 'K1', 'L4') {
            $should = if ($machine.Says.$id) { New-LabReason $machine.Says.$id } else { '' }
            Assert-Same (Test-LabNeeds (Get-AsBuilt $id) $h $clear $allParts) $should "$($m.BaseName): $id"
        }
    }
}

Check 'every other reading of a machine is written as it means' {
    $h = ConvertTo-LabHardware (Read-Machine 'two-gpus').Hardware
    Assert-Same "$($h['cpu']['name']), $($h['cpu']['threads'])" '13th Gen Intel(R) Core(TM) i7-13700H, 20' 'the processor'
    Assert-Same (Format-LabCell $h['memory']['gigabytes']) '31.7' 'the memory'
    Assert-Same $h['windows']['build'] '26200.7462' 'the build'
    Assert-Same "$($h['hags']['value']) $($h['smart_app_control']['value']) $($h['power_plan']['value'])" 'on off balanced' 'the settings'
    Assert-Same (@($h['pending_restart']['items']) -join ' ') 'Windows Update' 'the restart'
    Assert-Same (@($h['displays']['items'] | ForEach-Object { "$($_['name']) $($_['x']) $($_['y']) $($_['width']) $($_['height']) $(Format-LabCell $_['hz']) $($_['connector']) $($_['primary']) $($_['mirrored'])" }) -join '; ') 'DISPLAY1 0 0 2560 1600 165.003 embedded True False; DISPLAY2 2560 -200 3840 2160 59.94 HDMI False False' 'the displays'
    $other = ConvertTo-LabHardware (Read-Machine 'one-display').Hardware
    Assert-Same "$($other['hags']['value']) $($other['smart_app_control']['value']) $($other['power_plan']['value']) $($other['power']['battery'])" 'off not set other False' 'the other settings'
}

Check 'a reading that failed is not read on every machine, and never none' {
    $h = ConvertTo-LabHardware (Read-Machine 'not-read').Hardware
    foreach ($name in 'adapters', 'displays', 'power', 'hags') { Assert (-not $h[$name]['read']) "$name was taken as read" }
    $none = ConvertTo-LabHardware (Read-Machine 'no-gpu').Hardware
    Assert ($none['adapters']['read'] -and @($none['adapters']['items']).Count -eq 0) 'a machine with no card was not read as one'
    $nothing = ConvertTo-LabHardware @{}
    foreach ($name in @($nothing.Keys)) { Assert (-not $nothing[$name]['read']) "$name was read out of nothing" }
    $at = New-Place
    $nothing['programs'] = @()
    Assert-Same (@(Save-LabEvidence $at $table $made.Run $nothing @(Get-MadeResults) $made.Own) -join '; ') '' 'a folder with nothing read'
    $page = Read-Text (Join-Path $at 'SUMMARY.md')
    Assert-Same ([regex]::Matches($page, '(?m)^- .*: not read').Count) 10 'the readings said as not read'
}

Check 'a name a person could have given an adapter, and a card''s own number, are not kept' {
    foreach ($m in $machines) {
        $h = ConvertTo-LabHardware (Read-Machine $m.BaseName).Hardware
        $h['programs'] = @()
        Assert (-not ((ConvertTo-LabJson $h) -match '(?i)canary|SUBSYS')) "$($m.BaseName): the list keeps one"
    }
}

Check 'the plan says what a line lacks: its programs, mains power, an RTX card, no show program open, a project to watch' {
    $h = ConvertTo-LabHardware (Read-Machine 'two-gpus').Hardware
    $open = @{ Verdict = 'open'; Reasons = @(); Apps = @('Stagewatch'); Engines = @() }
    $playmap = @{ Verdict = 'open'; Reasons = @(); Apps = @('PlayMap'); Engines = @(@{ Id = 1 }) }
    Assert-Same (Test-LabNeeds (Get-AsBuilt 'K1') $h $clear @{ playmap = 'x'; probe = 'x'; clips = $null }) 'This folder does not hold all it needs (clips is missing).' 'K1 with no clips'
    Assert-Same (Test-LabNeeds (Get-AsBuilt 'K1') $h $open $allParts) 'Stagewatch is open. Close it first.' 'K1 beside Stagewatch'
    Assert-Same (Test-LabNeeds (Get-AsBuilt 'K5') $h $clear $allParts) 'It watches your own project. Open it in PlayMap first, not armed.' 'K5 with nothing open'
    Assert-Same (Test-LabNeeds (Get-AsBuilt 'K5') $h $playmap $allParts) '' 'K5 with PlayMap open'
    Assert-Same (Test-LabNeeds (@($table | Where-Object { $_.Id -eq 'L9' })[0]) $h $clear $allParts) 'It breaks the graphics driver on purpose. It is never run on a show laptop.' 'L9'
    foreach ($p in @(Get-LabPlan $table $h $clear $allParts)) { if (-not $p.Line.Built) { Assert $p.Reason "$($p.Line.Id) would run with no code" } }
}

# The one command as a person starts it, with made-up readings: its words, its exit and its folder.
function Invoke-Command-Line([string[]] $Arguments) {
    $log = Join-Path $temp ('kit-' + [Guid]::NewGuid().ToString('N'))
    $all = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $here 'lab-kit.ps1')) + $Arguments
    $p = Start-Process -FilePath $ownShell -ArgumentList @($all | ForEach-Object { Format-LabArgument $_ }) -PassThru -Wait -RedirectStandardOutput "$log.out" -RedirectStandardError "$log.err"
    return @{ Code = $p.ExitCode; Said = (Read-Text "$log.out"); Fault = (Read-Text "$log.err") }
}
function Write-Seams([string] $Machine, [string] $Programs) {
    $text = Read-Text ([System.IO.Path]::Combine($here, 'fixture', 'hardware', "$Machine.psd1"))
    $at = Join-Path $temp ('seams-' + [Guid]::NewGuid().ToString('N') + '.psd1')
    [System.IO.File]::WriteAllText($at, ($text -replace '(?s)    Says     = @\{.*', "    AnswerMs = 600`n    Programs = @($Programs)`n}`n"))
    return $at
}
function Write-Answers([string] $Text) {
    $at = Join-Path $temp ('answers-' + [Guid]::NewGuid().ToString('N') + '.psd1')
    [System.IO.File]::WriteAllText($at, "@{ $Text }")
    return $at
}

Check 'only a typed no goes on: yes, silence or nobody there stops before a program is asked, and nothing is written' {
    $wire = New-Wire $disarmed
    $seams = Write-Seams 'home' "@{ Name = 'PlayMap'; Id = 7; ParentId = 1; Path = '/x/PlayMap.exe'; CommandLine = '/x/PlayMap.exe engine'; Ports = @($($wire['Port'])) }"
    foreach ($case in @((Write-Answers "show = 'yes'"), (Write-Answers ''), '')) {
        $place = New-Place
        $ran = Invoke-Command-Line (@('-Seams', $seams, '-Out', $place) + $(if ($case) { @('-Answers', $case) } else { @() }))
        Assert-Same $ran.Code 2 "the exit ($($ran.Said) $($ran.Fault))"
        Assert (-not (Test-Path -LiteralPath $place)) 'something was written'
        Assert (-not $ran.Said.Contains('This computer')) 'the computer was read'
    }
    Assert-Same $wire['Asked'].Count 0 'the questions PlayMap was asked'
}

Check 'a second start while the kit runs stops with a plain sentence and writes nothing, and the end of the first, however it ends, lets the next one run' {
    # The first asks a PlayMap that never answers, so it is still there when the second starts.
    $mute = New-Fake @{ Wire = $true; Mute = $true }
    $slow = Write-Seams 'home' "@{ Name = 'PlayMap'; Id = 7; ParentId = 1; Path = '/x/PlayMap.exe'; CommandLine = '/x/PlayMap.exe engine'; Ports = @($($mute['Port'])) }"
    [System.IO.File]::WriteAllText($slow, (Read-Text $slow).Replace('AnswerMs = 600', 'AnswerMs = 60000'))
    $no = Write-Answers "show = 'no'"
    $log = Join-Path $temp 'first-kit'
    $all = '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $here 'lab-kit.ps1'), '-List', '-Seams', $slow, '-Answers', $no
    $first = Start-Process -FilePath $ownShell -ArgumentList @($all | ForEach-Object { Format-LabArgument $_ }) -PassThru -RedirectStandardOutput "$log.out" -RedirectStandardError "$log.err"
    try {
        for ($i = 0; $i -lt 600 -and $mute['Asked'].Count -eq 0; $i++) { Start-Sleep -Milliseconds 50 }
        Assert ($mute['Asked'].Count -gt 0 -and -not $first.HasExited) 'the first run did not get to its question'
        $place = New-Place
        $ran = Invoke-Command-Line @('-Seams', (Write-Seams 'no-gpu' ''), '-Out', $place, '-Answers', $no)
        Assert-Same $ran.Code 2 "the exit of the second ($($ran.Said) $($ran.Fault))"
        Assert ($ran.Said.Contains('The lab kit is already running on this computer.')) 'it does not say why'
        Assert (-not (Test-Path -LiteralPath $place)) 'something was written'
    }
    finally { if (-not $first.HasExited) { $first.Kill() }; [void] $first.WaitForExit(10000) }
    $ran = Invoke-Command-Line @('-List', '-Seams', (Write-Seams 'no-gpu' ''), '-Answers', $no)
    Assert-Same $ran.Code 0 "the exit of the one after ($($ran.Said) $($ran.Fault))"
}

Check 'a word the kit does not know, or an answers file that is not there, is said for what it is and starts nothing' {
    foreach ($case in @(@('list'), 'The kit does not know ''list''.'), @(@('-Outt', 'x'), 'The kit does not know ''-Outt x''.'), @(@('-List', 'more', 'words'), 'The kit does not know ''more words''.'),
        @(@('-Answers', (Join-Path $temp 'nofile.psd1')), 'The answers file could not be read:')) {
        $ran = Invoke-Command-Line $case[0]
        Assert-Same $ran.Code 2 "the exit of '$($case[0] -join ' ')' ($($ran.Said) $($ran.Fault))"
        Assert ($ran.Said.Contains($case[1])) "it says: $($ran.Said)"
        Assert (-not $ran.Said.Contains('PlayMap lab kit')) 'it went on'
    }
}

Check 'a show that runs stops the kit before the hardware list, with the program and the fact and no name' {
    $wire = New-Wire $armed
    $seams = Write-Seams 'home' "@{ Name = 'PlayMap'; Id = 7; ParentId = 1; Path = '/x/PlayMap.exe'; CommandLine = '/x/PlayMap.exe engine'; Ports = @($($wire['Port'])) }"
    $place = New-Place
    $ran = Invoke-Command-Line @('-Seams', $seams, '-Out', $place, '-Answers', (Write-Answers "show = 'no'"))
    Assert-Same $ran.Code 2 "the exit ($($ran.Said) $($ran.Fault))"
    Assert ($ran.Said.Contains('PlayMap is armed for a show.')) 'the reason is not said'
    Assert (-not $ran.Said.Contains('This computer')) 'the computer was read'
    Assert (-not $ran.Said.Contains('canaryperson')) 'a name is said'
    Assert (-not (Test-Path -LiteralPath $place)) 'something was written'
}

Check '-List says what this computer is and what would run, and writes nothing' {
    $place = New-Place
    $ran = Invoke-Command-Line @('-List', '-Seams', (Write-Seams 'not-read' ''), '-Out', $place, '-Answers', (Write-Answers "show = 'no'"))
    Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
    foreach ($words in 'Graphics:   not read', 'Displays:   not read', 'Power:      not read', 'NOT RUN. It breaks the graphics driver on purpose.') { Assert ($ran.Said.Contains($words)) "it does not say '$words'" }
    foreach ($l in $table) { Assert ($ran.Said -match "(?m)^  $($l.Id) +(NOT RUN\.|will run)") "$($l.Id) is not in the list" }
    Assert (-not (Test-Path -LiteralPath $place)) 'something was written'
}

Check 'a run where nothing can be measured still writes a folder that holds, with the computer in it and every line''s reason' {
    $place = New-Place
    $ran = Invoke-Command-Line @('-Seams', (Write-Seams 'no-gpu' ''), '-Out', $place, '-Answers', (Write-Answers "show = 'no'"))
    Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
    $folders = @(Get-ChildItem -LiteralPath $place)
    Assert-Same $folders.Count 1 'the folders written'
    Assert-Same (@(Test-LabEvidence $folders[0].FullName $table (Get-LabOwnNames)) -join '; ') '' 'its check'
    $manifest = Read-Manifest $folders[0].FullName
    Assert-Same "$($manifest.practice) $($manifest.answered_by)" 'True a file' 'how it was made'
    foreach ($l in $manifest.lines) { Assert ($l.result -ceq 'NOT RUN' -and $l.reason) "$($l.id) is $($l.result)" }
}

# ---------------------------------------------------------------------------------------------------------------- K1 and K2

$legsFixture = [System.IO.Path]::Combine($here, 'fixture', 'node', 'legs')
$legFolders = @{}
foreach ($d in @(Get-ChildItem -LiteralPath $legsFixture -Directory)) { $legFolders[[int] ($d.Name -split '-')[1]] = $d.Name }
# A copy of the hand-made legs with cells changed: each change is a place, a file of its leg ('summary' for its row there), a column, a value.
function New-Legs($Changes = @()) {
    $at = New-Place
    Copy-Item -LiteralPath $legsFixture -Destination $at -Recurse
    foreach ($c in $Changes) {
        $file = if ($c[1] -eq 'summary') { Join-Path $at 'summary.csv' } else { [System.IO.Path]::Combine($at, $legFolders[$c[0]], "$($c[1]).csv") }
        $rows = @(Import-Csv -LiteralPath $file)
        foreach ($r in $rows) { if ($c[1] -ne 'summary' -or $r.folder -eq $legFolders[$c[0]]) { Assert ($null -ne $r.PSObject.Properties[$c[2]]) "$($c[2]) is no column"; $r.($c[2]) = $c[3] } }
        $rows | Export-Csv -LiteralPath $file -NoTypeInformation
    }
    return $at
}
function Read-Fixture-Answer([string] $Id, [string] $At, $Front = $null) {
    $rows = @(); $why = ''
    foreach ($place in (Get-LabPlaces $Id)) {
        $summary = @{}
        foreach ($s in @(Import-Csv -LiteralPath (Join-Path $At 'summary.csv'))) { if ($s.folder -eq $legFolders[$place]) { foreach ($p in $s.PSObject.Properties) { $summary[$p.Name] = $p.Value } } }
        $read = Read-LabLeg $At $place $legFolders[$place] $summary
        if ($Id -eq 'K2') {
            $away = if ($null -eq $Front) { '' } else { & $Front $read.Victim $place }
            $read.Row['desk_in_front'] = (-not $away)
            if (-not $why) { $why = $away }
        }
        if (-not $why) { $why = $read.Why }
        $rows += , $read.Row
    }
    $answer = Get-LabNodeAnswer $Id $rows $why
    $answer['started_utc'] = '2026-12-24 10:00:00Z'
    return $answer
}
function Get-Figure($Answer, [string] $Name) { return (@($Answer['figures'] | Where-Object { $_['name'] -eq $Name } | ForEach-Object { Format-LabCell $_['value'] }) -join ' and ') }
function Assert-Blocked($Answer, [string] $Reason, [string] $What) {
    Assert-Same "$($Answer['result']): $($Answer['reason'])" "BLOCKED: $Reason" $What
    Assert-Same (@($Answer['figures']).Count + @($Answer['notes']).Count) 0 "$What, its figures and notes"
    $said = 'place', 'kind', 'counted', 'started_utc', 'class_asked', 'class_at_work', 'class_at_end', 'renderer', 'processors', 'desk_in_front'
    foreach ($r in $Answer['rows']['legs.csv']) {
        Assert (-not $r['counted']) "$What, and reading $($r['place']) is counted"
        foreach ($name in $r.Keys) { if ($said -cnotcontains $name) { Assert ($null -eq $r[$name]) "$What, and reading $($r['place']) still says its $name" } }
    }
}

Check 'the kit''s places, the columns it reads and the hand-made legs are the probe''s own, and its list of software renderers has all of PlayMap''s' {
    $probe = [System.IO.Path]::Combine($checkout, 'tools', 'priority-probe')
    $program = Read-Text (Join-Path $probe 'Program.cs')
    $list = [regex]::Match($program, '(?s)IReadOnlyList<Placed> Order =\s*\[(.*?)\n    \];').Groups[1].Value
    $order = @([regex]::Matches($list, 'new\("([a-z0-9-]+)"(?:, "(\w+)")?') | ForEach-Object { $_.Groups[1].Value + $(if ($_.Groups[2].Success) { ':' + $_.Groups[2].Value }) })
    Assert ($order.Count -gt 30) 'the probe''s order was not found'
    $kinds = Get-LabPlaceKinds
    foreach ($place in $kinds.Keys) { Assert-Same $order[$place - 1] $kinds[$place] "place $place of the probe" }
    $headers = @{}
    foreach ($h in @(@('leg', 'Rows.cs', 'LegHeader'), @('node', 'Rows.cs', 'NodeHeader'), @('victim', 'Rows.cs', 'VictimHeader'), @('summary', 'Reader.cs', 'CsvHeader'))) {
        $text = [regex]::Match((Read-Text (Join-Path $probe $h[1])), "(?s)$($h[2]) =\s*\[(.*?)\];").Groups[1].Value
        $headers[$h[0]] = @([regex]::Matches($text, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
        $file = if ($h[0] -eq 'summary') { Join-Path $legsFixture 'summary.csv' } else { [System.IO.Path]::Combine($legsFixture, $legFolders[12], "$($h[0]).csv") }
        Assert-Same ((Read-Text $file) -split "`n")[0] ($headers[$h[0]] -join ',') "the columns of the hand-made $($h[0]).csv"
    }
    $reads = Read-Text (Join-Path $here 'LabKit.Node.psm1')
    foreach ($m in [regex]::Matches($reads, "\((?:ConvertTo-LabNumber|Get-LabCell) \`$(node|leg|victim|Summary) '([a-z0-9_]+)'\)|= (?:ConvertTo-LabNumber|Get-LabCell) \`$(node|leg|victim|Summary) '([a-z0-9_]+)'")) {
        $file = "$($m.Groups[1].Value)$($m.Groups[3].Value)".ToLowerInvariant(); $column = "$($m.Groups[2].Value)$($m.Groups[4].Value)"
        Assert ($headers[$file] -ccontains $column) "the kit reads $column, which the probe's $file.csv does not have"
    }
    foreach ($m in [regex]::Matches($reads, "Get-LabRise \`$node '([a-z_]+)'")) { foreach ($end in 'start', 'end') { Assert ($headers['node'] -ccontains "$($m.Groups[1].Value)_at_$end") "$($m.Groups[1].Value) is no count of the probe's" } }
    $names = [regex]::Match((Read-Text ([System.IO.Path]::Combine($checkout, 'src', 'PlayMap.Core', 'Gpu', 'GpuDevice.cs'))), '(?s)SoftwareNames =\s*\[(.*?)\];').Groups[1].Value
    $found = @([regex]::Matches($names, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    Assert ($found.Count -ge 7) 'PlayMap''s list was not found'
    foreach ($name in $found + 'GDI Generic') { Assert (Test-LabSoftware "X $name 1.0") "$name is taken for a graphics card" }
    Assert (-not (Test-LabSoftware 'NVIDIA GeForce RTX 4070 Laptop GPU/PCIe/SSE2 4.6.0')) 'a graphics card is taken for software'
}

Check 'eleven whole readings answer K1: the means, the warm-up never counted, and a difference two like readings swallow said as not shown' {
    $answer = Read-Fixture-Answer 'K1' (New-Legs)
    Assert-Same "$($answer['result'])$($answer['reason'])" 'PASS' 'K1'
    foreach ($f in @(@('high.alone.node_processors', '0.51'), @('normal.alone.node_processors', '0.45'), @('high.loaded.node_processors', '0.63'), @('normal.loaded.node_processors', '0.59'), @('high.loaded.fps_at_end', '59.6'),
            @('normal.loaded.fps_at_end', '42.1'), @('high.loaded.beside_missed_per_1000', '10'), @('normal.loaded.beside_missed_per_1000', '4.2'), @('without_playmap.beside_missed_per_1000', '0'), @('without_playmap.beside_late_p99_ms', '0.3'))) {
        Assert-Same (Get-Figure $answer $f[0]) $f[1] $f[0]
    }
    $rows = @($answer['rows']['legs.csv'])
    Assert-Same (@($rows | Where-Object { -not $_['counted'] } | ForEach-Object { $_['place'] }) -join ' ') '2' 'the readings not counted'
    Assert-Same "$($rows[4]['output_late_10s']) $($rows[4]['decode_late']) $($rows[4]['decoders'])" '14 2 4' 'the counts of a window'
    Assert ($null -eq $rows[4]['missed_vblanks']) 'a count the node did not carry was written as a number'
    $again = @((Read-Fixture-Answer 'K1' (New-Legs @(, @(12, 'node', 'decode_late_at_end', '0'))))['rows']['legs.csv'])
    Assert ($null -eq $again[4]['decode_late']) 'a count that began again in the window was written as a rise'
    Assert-Same (@($answer['notes']).Count) 0 "the notes ($($answer['notes'] -join ' '))"
    # HIGH's two readings 0.12 apart, the two classes 0.09: not shown.
    $answer = Read-Fixture-Answer 'K1' (New-Legs @(, @(24, 'node', 'cpu_ms_at_window_end', '13400.0')))
    Assert-Same ($answer['notes'] -join ' ') 'No difference between HIGH and NORMAL is shown in alone.node_processors: two readings of one kind differ by more than the two kinds do.' 'the note'
    $at = New-Place
    $all = @(Get-MadeResults | Where-Object { $_['id'] -ne 'K1' }) + @(, $answer)
    Assert-Same (@(Save-LabEvidence $at $table $made.Run $made.Hardware $all $made.Own) -join '; ') '' 'its folder'
    foreach ($word in 'canary', 'mov') { Assert (-not (Read-Text ([System.IO.Path]::Combine($at, 'lines', 'K1', 'legs.csv'))).Contains($word)) "the folder holds $word" }
}

Check 'a reading the processor drew is never a graphics card''s: the line is BLOCKED and gives no figure' {
    foreach ($renderer in 'llvmpipe (LLVM 20.1.8; 256 bits) 4.5', 'GDI Generic 1.1.0', 'ANGLE (Google; Vulkan 1.3.0 (SwiftShader Device)) ', 'D3D12 (Microsoft Basic Render Driver)') {
        Assert-Blocked (Read-Fixture-Answer 'K1' (New-Legs @(, @(22, 'node', 'renderer', $renderer)))) 'On reading 22 the processor drew the pictures, not a graphics card, so nothing here says what PlayMap costs on one.' $renderer
    }
}

Check 'a reading whose class was not read back, that broke, whose load came late, or that lacks a figure is not whole' {
    foreach ($case in @(@(@(24, 'node', 'class_at_end', ''), 'On reading 24 Windows did not say that PlayMap kept the priority it was given.'), @(@(11, 'node', 'class_at_work', 'High'), 'On reading 11 Windows did not say that PlayMap kept the priority it was given.'),
            @(@(10, 'node', 'class_at_end', 'Normal'), 'On reading 10 Windows did not say that PlayMap kept the priority it was given.'), @(@(13, 'leg', 'outcome', 'broken'), 'Reading 13 did not come to its end. The raw folder has why.'),
            @(@(12, 'node', 'at_work', 'no'), 'Reading 12 did not come to its end. The raw folder has why.'), @(@(2, 'leg', 'outcome', 'broken'), 'Reading 2 did not come to its end. The raw folder has why.'),
            @(@(12, 'leg', 'outcome', 'late burner'), 'On reading 12 the load came too late to be measured.'), @(@(23, 'node', 'cpu_stamp_end_mono_ns', ''), 'Reading 23 has no node_processors.'),
            @(@(34, 'summary', 'missed_per_1000', '-'), 'Reading 34 has no beside_missed_per_1000.'), @(@(12, 'node', 'renderer', ''), 'Reading 12 has no renderer.'),
            @(@(22, 'node', 'fps_at_end', ''), 'Reading 22 has no fps_at_end.'), @(@(10, 'node', 'decoders_at_end', '0'), 'On reading 10 PlayMap no longer played all of its films at the end.'),
            @(@(24, 'node', 'decoders_at_end', '3'), 'On reading 24 PlayMap no longer played all of its films at the end.'), @(@(24, 'node', 'decoders_at_end', ''), 'On reading 24 PlayMap no longer played all of its films at the end.'))) {
        Assert-Blocked (Read-Fixture-Answer 'K1' (New-Legs @(, $case[0]))) $case[1] "$($case[0][2]) of $($case[0][0]) as '$($case[0][3])'"
        Assert (Test-LabReason $case[1] $table) "'$($case[1])' is not one of the kit's reasons"
    }
    $gone = New-Legs
    Remove-Item -LiteralPath ([System.IO.Path]::Combine($gone, $legFolders[21], 'leg.csv'))
    Assert-Blocked (Read-Fixture-Answer 'K1' $gone) 'Reading 21 did not come to its end. The raw folder has why.' 'a leg with no row'
}

Check 'a mean is given only from every reading its kind has: one that is missing, or that lacks the figure, is said' {
    $rows = { @((Read-Fixture-Answer 'K1' (New-Legs))['rows']['legs.csv']) }
    Assert-Same (Get-LabNodeAnswer 'K1' (& $rows) '')['result'] 'PASS' 'the whole order'
    Assert-Blocked (Get-LabNodeAnswer 'K1' @(& $rows | Where-Object { $_['place'] -ne 22 }) '') 'Reading 22 did not come to its end. The raw folder has why.' 'a reading short'
    foreach ($case in @(12, 'fps_at_end'), @(34, 'beside_late_p99_ms')) {
        $lacks = & $rows
        foreach ($r in $lacks) { if ($r['place'] -eq $case[0]) { $r[$case[1]] = $null } }
        Assert-Blocked (Get-LabNodeAnswer 'K1' $lacks '') "Reading $($case[0]) has no $($case[1])." "no $($case[1])"
    }
}

# Looks at the front window from two seconds before a reading to one after it, four a second: the desk is process 9.
function New-Looks([long] $Start, [long] $End, [scriptblock] $Who) {
    for ($t = $Start - 2000000000; $t -lt $End + 1000000000; $t += 250000000) { $id = & $Who (($t - $Start) / 1e9); if ($null -ne $id) { @{ At = $t; Id = $id } } }
}
Check 'K2 answers only when the desk was in front for every second: another window for 3 seconds, one look away, or 3 seconds nobody looked are each said' {
    $judge = { param($who) { param($victim, $place)
            $start = [long] $victim['window_start_mono_ns']; $end = [long] $victim['window_end_mono_ns']
            Test-LabInFront @(New-Looks $start $end $(if ($place -eq 12) { $who } else { { 9 } })) 9 $start $end $place }.GetNewClosure() }
    $away = 'On reading 12 another window was in front of PlayMap''s for part of the time.'
    $answer = Read-Fixture-Answer 'K2' (New-Legs) (& $judge { param($s) if ($s -lt 0 -or $s -ge 20) { 7 } else { 9 } })
    Assert-Same "$($answer['result'])$($answer['reason'])" 'PASS' 'another window before and after the reading alone'
    Assert-Same (@($answer['rows']['legs.csv'] | Where-Object { $_['desk_in_front'] -and $_['counted'] }).Count) 8 'the readings with the desk in front'
    $blocked = Read-Fixture-Answer 'K2' (New-Legs) (& $judge { param($s) if ($s -ge 8 -and $s -lt 11) { 7 } else { 9 } })
    Assert-Blocked $blocked $away 'another window for 3 seconds'
    Assert-Same (@($blocked['rows']['legs.csv'] | Where-Object { -not $_['desk_in_front'] } | ForEach-Object { $_['place'] }) -join ' ') '12' 'the reading it is said of'
    Assert-Blocked (Read-Fixture-Answer 'K2' (New-Legs) (& $judge { param($s) if ($s -eq 19.75) { 7 } else { 9 } })) $away 'one look away'
    Assert-Blocked (Read-Fixture-Answer 'K2' (New-Legs) (& $judge { param($s) if ($s -eq 5) { 0 } else { 9 } })) $away 'a locked screen for one look'
    Assert-Blocked (Read-Fixture-Answer 'K2' (New-Legs) (& $judge { param($s) if ($s -ge 8 -and $s -lt 11) { $null } else { 9 } })) 'On reading 12 the kit could not see for part of the time which window was in front.' '3 seconds nobody looked'
}

Check 'the desk is opened once on the node''s wire, brought forward only until it has been in front once, and has to be connected before the reading' {
    $world = @{ Looks = @(); Now = [long] 0; Opened = 0; Raised = 0; Front = 7; Joins = $false }
    $do = @{ Now = { $world.Now }; Wire = { if ($world.Now -ge 2e9) { 29941 } else { 0 } }; Open = { param($w) $world.Opened++; Assert-Same $w.Wire 29941 'the wire'; 9 }
        Front = { $world.Front }; Raise = { $world.Raised++; if ($world.Raised -eq 2) { $world.Front = 9 } }; Joined = { $world.Joins }; Looks = { $world.Looks } }
    $watch = New-LabDeskWatch $do
    $run = { param($until) while ($world.Now -lt $until) { Step-LabDesk $watch; $world.Looks += @{ At = $world.Now; Id = $world.Front }; $world.Now += 250000000 } }
    & $run 8e9
    Assert-Same "$($world.Opened) $($world.Raised)" '1 2' 'the times it was opened and brought forward'
    $victim = @{ window_start_mono_ns = '10000000000'; window_end_mono_ns = '15000000000' }
    $world.Joins = $true
    & $run 11e9
    $world.Front = 7
    & $run 14e9
    Assert-Same $world.Raised 2 'a window that comes in front later is pushed away'
    Assert-Same (Test-LabDeskWatch $watch $victim 12) 'On reading 12 another window was in front of PlayMap''s for part of the time.' 'the reading'
    $watch.JoinedAt = [long] 10500000000
    Assert-Same (Test-LabDeskWatch $watch $victim 12) 'On reading 12 PlayMap''s window was not open and connected in time.' 'a desk that connected late'
    Assert-Same (Test-LabDeskWatch (New-LabDeskWatch $do) $victim 12) 'On reading 12 PlayMap''s window was not open and connected in time.' 'a desk that never opened'
}

Check 'a probe whose order is another is refused' {
    $said = foreach ($place in @((Get-LabPlaceKinds).Keys | Sort-Object)) { "$place $((Get-LabPlaceKinds)[$place]) $($legFolders[$place])" }
    Assert-Same (Read-LabOrder $said)[24] 'leg-24-node-high' 'the folder of a place'
    Assert ($null -eq (Read-LabOrder @($said -replace '^10 node-high', '10 node-normal'))) 'another kind at a place was taken'
    Assert ($null -eq (Read-LabOrder @($said | Select-Object -Skip 1))) 'a missing place was taken'
}

# A made-up probe: it answers order, calibrate, leg and read as the real one does, from the hand-made legs, and writes down where its
# temporary files would go. It starts no node, so K2 finds no wire to open the desk on. <InTheWay> has it leave a folder where K2's raw folder
# goes once it has read K1's legs; <Slow> has a leg take ten seconds.
function New-Probe([string] $Legs, [switch] $InTheWay, [switch] $Slow) {
    $at = New-Place
    [void] (New-Item -ItemType Directory -Path $at)
    $order = Join-Path $at 'order.txt'
    [System.IO.File]::WriteAllLines($order, [string[]] @(foreach ($place in @((Get-LabPlaceKinds).Keys | Sort-Object)) { "$place $((Get-LabPlaceKinds)[$place]) $($legFolders[$place])" }))
    if ($windows) {
        $probe = Join-Path $at 'probe.cmd'
        $lines = '@echo off', "echo %TEMP%> `"$at\temp.txt`"", "if `"%1`"==`"order`" type `"$order`"", "if `"%1`"==`"calibrate`" mkdir %3",
        "if `"%1`"==`"leg`" for /d %%d in (`"$Legs\leg-%5-*`" `"$Legs\leg-0%5-*`") do xcopy /e /i /q `"%%d`" %3\%%~nxd > nul", "if `"%1`"==`"read`" copy `"$Legs\summary.csv`" %3 > nul"
        if ($InTheWay) { $lines += "if `"%1`"==`"read`" mkdir %3\..\..\K2" }
        if ($Slow) { $lines += "if `"%1`"==`"leg`" ping -n 11 127.0.0.1 > nul" }
        $lines += 'exit /b 0'
        [System.IO.File]::WriteAllText($probe, ($lines -join "`r`n") + "`r`n")
    }
    else {
        $probe = Join-Path $at 'probe.sh'
        $more = ''
        if ($InTheWay) { $more += "[ `$1 = read ] && mkdir `"`$3/../../K2`"`n" }
        if ($Slow) { $more += "[ `$1 = leg ] && sleep 10`n" }
        [System.IO.File]::WriteAllText($probe, "#!/bin/sh`necho `"`$TMPDIR`" > '$at/temp.txt'`ncase `$1 in order) cat '$order' ;; calibrate) mkdir -p `"`$3`" ;; leg) cp -r '$Legs'/leg-`$(printf %02d `$5)-* `"`$3`" ;; read) cp '$Legs/summary.csv' `"`$3`" ;; esac`n${more}exit 0`n")
        [System.IO.File]::SetUnixFileMode($probe, [System.IO.UnixFileMode] 'UserRead,UserWrite,UserExecute')
    }
    return @{ Path = $probe; Temp = (Join-Path $at 'temp.txt') }
}

Check 'what a program wrote is whole in its file once the kit has waited for it' {
    $raw = New-Place
    [void] (New-Item -ItemType Directory -Path $raw)
    $long = Join-Path $raw 'long.txt'
    [System.IO.File]::WriteAllText($long, (("7`n" * 100000) -replace "`n", [Environment]::NewLine))
    $whole = (Get-Item -LiteralPath $long).Length
    $program, $arguments = if ($windows) { $env:ComSpec, @('/c', 'type', $long) } else { '/bin/cat', @(, $long) }
    foreach ($n in 1..3) {
        $wrote = Start-LabProgram $program $arguments $raw "long-$n"
        Assert (Wait-LabProgram $wrote { } $raw 'none' 60000).Ended 'it did not end'
        Assert-Same ([System.IO.FileInfo] (Join-Path $raw "long-$n.out.txt")).Length $whole 'the size of its file'
    }
}

Check 'the command runs K1 and K2 to a folder that holds, with K1''s answer, its command and what each program would have left deleted' {
    $probe = New-Probe $legsFixture
    $seams = Write-Seams 'two-gpus' ''
    [System.IO.File]::WriteAllText($seams, (Read-Text $seams).Replace('    AnswerMs = 600', "    AnswerMs = 600`n    Parts = @{ playmap = '$($probe.Path)'; probe = '$($probe.Path)'; clips = '$legsFixture' }"))
    $place = New-Place
    $ran = Invoke-Command-Line @('-Seams', $seams, '-Out', $place, '-Answers', (Write-Answers "show = 'no'; load = 'yes'"))
    Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
    $folder = @(Get-ChildItem -LiteralPath $place | Where-Object { $_.Name -notlike '*-raw-DO-NOT-COMMIT' })
    Assert-Same $folder.Count 1 'the evidence folders'
    Assert-Same (@(Test-LabEvidence $folder[0].FullName $table (Get-LabOwnNames)) -join '; ') '' 'its check'
    $lines = (Read-Manifest $folder[0].FullName).lines
    $k1 = @($lines | Where-Object { $_.id -eq 'K1' })[0]
    Assert-Same "$($k1.result) $($k1.reason)" 'PASS ' "K1 ($($ran.Said))"
    Assert-Same ($k1.argv[1..5] -join ' ') 'leg --out <raw>/K1/legs --run 34' 'its last command'
    $k2 = @($lines | Where-Object { $_.id -eq 'K2' })[0]
    Assert-Same "$($k2.result): $($k2.reason)" 'BLOCKED: On reading 10 PlayMap''s window was not open and connected in time.' 'K2'
    $used = (Read-Text $probe.Temp).Trim()
    Assert ($used -match 'lab-kit-[0-9a-f]{8}$') "the programs' temporary folder was '$used'"
    Assert (-not (Test-Path -LiteralPath $used)) 'the programs'' temporary folder is still there'
}

# A desk that Windows is already ending: it refuses to be ended again. A broken one cannot even be waited for.
Add-Type -TypeDefinition 'namespace LabKitCheck { public class EndingDesk { public int Kills; public bool Broken; public int Id { get { return 9; } } public bool HasExited { get { return false; } }
    public void Kill() { Kills++; throw new System.ComponentModel.Win32Exception(5); } public bool WaitForExit(int ms) { if (Broken) throw new System.SystemException("broken"); return true; } } }'
$mains = { @{ read = $true; source = 'mains' } }
function New-Raw { $at = New-Place; [void] (New-Item -ItemType Directory -Path $at); return $at }

Check 'a show that arms while the desk is open is the line''s reason though ending the desk is refused, and the node''s keys are deleted all the same' {
    $probe = New-Probe $legsFixture -Slow
    $stopped = 'The kit could no longer be sure that no show runs (PlayMap), so it stopped this.'
    # The last of them breaks as it opens, so that it is still there when the line cleans up after itself.
    foreach ($case in @(@($false, $true, $stopped), @($true, $true, $stopped), @($true, $false, 'The kit met a fault of its own in this line. The raw folder has it.'))) {
        $broken = $case[0]
        $desk = New-Object LabKitCheck.EndingDesk
        $desk.Broken = $broken
        $node = Get-Module LabKit.Node
        $kept = & $node { param($desk, $opens) $script:DeskActs; $script:Ending = $desk; $script:Opens = $opens
            $script:DeskActs = @{ Now = { Get-LabMono }; Wire = { 1 }; Open = { $script:Desk = $script:Ending; if (-not $script:Opens) { throw 'no window' }; 9 }; Front = { 9 }; Raise = { }; Joined = { $true }; Looks = { } } } $desk $case[1]
        try {
            $looks = @{ Count = 0 }
            $shown = New-Engine $armed
            $raw = New-Raw
            $before = [Environment]::GetEnvironmentVariable('TMPDIR')
            # Six looks bring the line to its first reading, at the head of it; the seventh is two seconds in.
            $answer = Invoke-LabNodeLine 'K2' @{ Kit = $kitFolder; Parts = @{ playmap = $probe.Path; probe = $probe.Path; clips = $legsFixture }; Raw = $raw; AnswerMs = 600; Say = { }; Power = $mains
                Read = { $looks.Count++; if ($looks.Count -ge 7) { $shown } } }
        }
        finally { & $node { param($kept) $script:DeskActs = $kept } $kept }
        Assert-Blocked $answer $case[2] "K2 ($($looks.Count) looks)"
        Assert ($desk.Kills -gt 0) 'the desk was not ended'
        Assert-Same ([Environment]::GetEnvironmentVariable('TMPDIR')) $before 'the temporary folder of this program'
        Assert (-not (Test-Path -LiteralPath (Read-Text $probe.Temp).Trim())) 'the programs'' temporary folder is still there'
        Assert-Same (Test-Path -LiteralPath (Join-Path $raw 'kit-fault.txt')) $broken 'whether a fault was written down'
    }
}

Check 'a computer that goes onto its battery during a line, or whose power can no longer be read, ends the line with no figure' {
    $probe = New-Probe $legsFixture
    # The first reading asks for the power before its program starts, at each look while it runs and once it has ended: whichever of the
    # three finds it gone, no second reading is begun.
    foreach ($case in @(@(1, $null, $false), @(2, 'battery', $true), @(3, 'battery', $true))) {
        $asks = @{ Count = 0; Reading = $false }
        $answer = Invoke-LabNodeLine 'K1' @{ Kit = $kitFolder; Parts = @{ playmap = $probe.Path; probe = $probe.Path; clips = $legsFixture }; Raw = (New-Raw); AnswerMs = 600; Read = { }
            Say = { param($text) $asks.Reading = $true }
            Power = { if ($asks.Reading) { $asks.Count++ }; if ($asks.Count -eq $case[0]) { @{ read = $case[2]; source = $case[1] } } else { @{ read = $true; source = 'mains' } } } }
        $should = if ($case[2]) { 'This computer went onto its battery while this ran, so the kit stopped it.' } else { 'The kit could no longer read whether this computer is plugged in, so it stopped this.' }
        Assert-Blocked $answer $should "the power at its question $($case[0])"
        Assert-Same @($answer['rows']['legs.csv']).Count 1 "the readings begun, the power gone at question $($case[0])"
        Assert (Test-LabReason $should $table) 'the reason is not one of the kit''s'
    }
}

Check 'a K2 that breaks before it can start keeps K1''s answer and its folder' {
    $probe = New-Probe $legsFixture -InTheWay
    $seams = Write-Seams 'two-gpus' ''
    [System.IO.File]::WriteAllText($seams, (Read-Text $seams).Replace('    AnswerMs = 600', "    AnswerMs = 600`n    Parts = @{ playmap = '$($probe.Path)'; probe = '$($probe.Path)'; clips = '$legsFixture' }"))
    $place = New-Place
    $ran = Invoke-Command-Line @('-Seams', $seams, '-Out', $place, '-Answers', (Write-Answers "show = 'no'; load = 'yes'"))
    Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
    $folder = @(Get-ChildItem -LiteralPath $place | Where-Object { $_.Name -notlike '*-raw-DO-NOT-COMMIT' })[0].FullName
    Assert-Same (@(Test-LabEvidence $folder $table (Get-LabOwnNames)) -join '; ') '' 'its check'
    $lines = (Read-Manifest $folder).lines
    Assert-Same (@($lines | Where-Object { $_.id -eq 'K1' })[0].result) 'PASS' 'K1'
    $k2 = @($lines | Where-Object { $_.id -eq 'K2' })[0]
    Assert-Same "$($k2.result): $($k2.reason)" 'BLOCKED: The kit met a fault of its own in this line. The raw folder has it.' 'K2'
}

Check 'no yes to the load means NOT RUN; a show program that opens between two readings, or a program that will not start, ends the line with no figure' {
    $probe = New-Probe $legsFixture
    $looks = @{ Count = 0 }
    $shown = New-Engine $disarmed
    $raw = New-Place
    [void] (New-Item -ItemType Directory -Path $raw)
    $answer = Invoke-LabNodeLine 'K1' @{ Kit = $kitFolder; Parts = @{ playmap = $probe.Path; probe = $probe.Path; clips = $legsFixture }; Raw = $raw; AnswerMs = 600; Say = { }; Power = $mains
        Read = { $looks.Count++; if ($looks.Count -gt 9) { $shown } } }
    Assert-Same $answer['result'] 'BLOCKED' 'K1'
    Assert ('PlayMap is open. Close it first.', 'PlayMap was opened while this ran, so the kit stopped it.' -contains $answer['reason']) "its reason: $($answer['reason'])"
    Assert-Same @($answer['figures']).Count 0 'its figures'
    $gone = Join-Path $raw 'gone'
    $answer = Invoke-LabNodeLine 'K1' @{ Kit = $kitFolder; Parts = @{ playmap = $gone; probe = $gone; clips = $legsFixture }; Raw = $raw; AnswerMs = 600; Say = { }; Read = { }; Power = $mains }
    Assert-Same "$($answer['result']): $($answer['reason'])" 'BLOCKED: The kit met a fault of its own in this line. The raw folder has it.' 'a program that is not there'
    Assert (Test-Path -LiteralPath (Join-Path $raw 'kit-fault.txt')) 'the raw folder does not have the fault'
    $seams = Write-Seams 'two-gpus' ''
    [System.IO.File]::WriteAllText($seams, (Read-Text $seams).Replace('    AnswerMs = 600', "    AnswerMs = 600`n    Parts = @{ playmap = '$($probe.Path)'; probe = '$($probe.Path)'; clips = '$legsFixture' }"))
    $place = New-Place
    $ran = Invoke-Command-Line @('-Seams', $seams, '-Out', $place, '-Answers', (Write-Answers "show = 'no'; load = 'no'"))
    Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
    $lines = (Read-Manifest @(Get-ChildItem -LiteralPath $place)[0].FullName).lines
    foreach ($id in 'K1', 'K2') { Assert-Same @($lines | Where-Object { $_.id -eq $id })[0].reason 'You did not say yes to it.' $id }
}

OnWindows 'this Windows computer''s own readings: each one asked for is read as its type, or is said as not read' {
    $h = ConvertTo-LabHardware (Read-LabHardware)
    foreach ($name in @($h.Keys)) { Write-Host "       ${name}: $(if ($h[$name]['read']) { ConvertTo-LabJson $h[$name] } else { 'not read' })".Replace("`n", '') }
    foreach ($name in 'windows', 'chassis', 'cpu', 'memory', 'power_plan', 'hags', 'smart_app_control', 'pending_restart', 'adapters') { Assert $h[$name]['read'] "$name was not read" }
}

OnWindows 'lab-kit.cmd starts the kit, hands on what it was given and gives its exit back' {
    $answers = Write-Answers "show = 'no'"
    $said = & cmd.exe /d /c (Join-Path $here 'lab-kit.cmd') -List -Answers $answers
    Assert-Same $LASTEXITCODE 0 "the exit ($($said -join ' '))"
    Assert ("$said".Contains('PlayMap lab kit')) 'it did not start'
    $said = & cmd.exe /d /c (Join-Path $here 'lab-kit.cmd') -Answers (Write-Answers "show = 'yes'")
    Assert-Same $LASTEXITCODE 2 "the exit of a stop ($($said -join ' '))"
    $said = & cmd.exe /d /c (Join-Path $here 'lab-kit.cmd') list
    Assert-Same $LASTEXITCODE 2 "the exit of a word it does not know ($($said -join ' '))"
    Assert (-not "$said".Contains('The kit did not start.')) 'a word it does not know is laid on Windows'
}

}
finally {
    foreach ($f in $script:fakes) { $f.Listener.Stop(); [void] $f.Shell.BeginStop($null, $null) }
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
if ($script:broken.Count -gt 0) { Write-Host "$($script:broken.Count) of $($script:held + $script:broken.Count) checks did not hold (PowerShell $($PSVersionTable.PSVersion))"; exit 1 }
Write-Host "$($script:held) checks held (PowerShell $($PSVersionTable.PSVersion))$(if ($script:elsewhere.Count) { "; $($script:elsewhere.Count) not run, they need Windows" })"
exit 0
