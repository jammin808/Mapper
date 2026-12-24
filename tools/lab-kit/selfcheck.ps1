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

}
finally {
    foreach ($f in $script:fakes) { $f.Listener.Stop(); [void] $f.Shell.BeginStop($null, $null) }
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
if ($script:broken.Count -gt 0) { Write-Host "$($script:broken.Count) of $($script:held + $script:broken.Count) checks did not hold (PowerShell $($PSVersionTable.PSVersion))"; exit 1 }
Write-Host "$($script:held) checks held (PowerShell $($PSVersionTable.PSVersion))$(if ($script:elsewhere.Count) { "; $($script:elsewhere.Count) not run, they need Windows" })"
exit 0
