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
Import-Module (Join-Path $here 'LabKit.Present.psm1') -Force
Import-Module (Join-Path $here 'LabKit.Folder.psm1') -Force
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

Check 'the kit''s paper has a paragraph for each of its own lines, with the minutes the table gives a load, and for no other' {
    $paper = Read-Text ([System.IO.Path]::Combine($checkout, 'docs', 'round3', 'lab', 'KIT.md'))
    $told = @([regex]::Matches($paper, '(?m)^- \*\*(K\d+),') | ForEach-Object { $_.Groups[1].Value } | Sort-Object)
    $ours = @($table | Where-Object { $_.Id -clike 'K*' })
    Assert-Same ($told -join ' ') (@($ours | ForEach-Object { $_.Id } | Sort-Object) -join ' ') 'the K lines KIT.md explains'
    foreach ($l in @($ours | Where-Object { $_.Group -eq 'load' })) {
        Assert ($paper -cmatch "(?m)^- \*\*$($l.Id),[^\n]*\*\* About $($l.Minutes) minutes\.") "KIT.md does not give $($l.Id) its $($l.Minutes) minutes"
    }
}

Check 'a person who is told to commit the finished folder is told there, in the paper and in the folder, that the repository is public' {
    $paper = Read-Text ([System.IO.Path]::Combine($checkout, 'docs', 'round3', 'lab', 'KIT.md'))
    Assert ($paper -cmatch '(?m)^7\. \*\*Read every file (?:(?!^The kit never)[\s\S])*\*\*The repository is public\*\*') 'step 7 of KIT.md does not say it'
    Assert ((Read-Text ([System.IO.Path]::Combine($here, 'fixture', 'evidence', 'expected', 'SUMMARY.md'))) -cmatch 'before you commit it: the repository is public\.') 'SUMMARY.md does not say it'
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

Check 'a user or a computer called by a word of the hardware''s own name does not take the folder away, and any other name still does' {
    $card = 'NVIDIA RTX 4000 Ada Generation Laptop GPU'
    $hardware = @{} + $made.Hardware
    $hardware['adapters'] = @{ read = $true; items = @(@{ kind = 'gpu'; vendor = 'NVIDIA'; name = $card; vendor_id = '10de'; device_id = '27ba'; driver = '32.0.15.6094' }) }
    foreach ($name in 'Ada', 'Core', 'LAPTOP', 'NVIDIA', 'Generation') {
        $own = @{ Names = @($name); Addresses = @() }
        $at = New-Place
        $faults = @(Save-LabEvidence $at $table $made.Run $hardware @(Get-MadeResults (Copy-Leg 1 'renderer' "$card/PCIe/SSE2 4.6.0 NVIDIA 560.94")) $own)
        Assert-Same ($faults -join '; ') '' "a folder of someone called $name"
        Assert (Find-LabLeak "C:\Users\$name\x" $own (Get-LabMakersWords (Join-Path $at 'hardware.json'))) "a path with $name in it was let through"
    }
    foreach ($leak in 'GPU of canaryperson', 'Adam GPU') {
        $faults = @(Save-LabEvidence (New-Place) $table $made.Run $hardware @(Get-MadeResults (Copy-Leg 1 'renderer' $leak)) @{ Names = @('Ada', 'canaryperson', 'Adam'); Addresses = @() })
        Assert ("$faults" -match 'lines/K1/legs.csv holds a name') "'$leak' was let through: $($faults -join '; ')"
    }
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
function Get-Verdict($Programs, [int] $Ms = 600) { return Get-LabVerdict @($Programs) $kitFolder $Ms }
function Assert-Gate($Programs, [string] $Verdict, [string] $Words, [string] $What, [int] $Ms = 600) {
    $gate = Get-Verdict $Programs $Ms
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
    # Bound to the venue's network alone: its port is known and 127.0.0.1 has nothing there. Windows tries such a port again for about two
    # seconds before it says that nothing listens, so this question gets the wait the kit itself gives.
    Assert-Gate @(New-Program 'PlayMap' 1 'engine') 'refused' 'PlayMap is open and the kit has no way to ask it whether a show runs.' 'not on loopback' 5000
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

Check 'the kit''s own programs are started so that Windows'' number for a refusal is kept and no path is read as a pattern' {
    foreach ($f in @(Get-LabScripts | Where-Object { $_ -match '\.psm?1$' })) {
        $tree = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $here $f), [ref] $null, [ref] $null)
        foreach ($c in $tree.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
            Assert ($c.GetCommandName() -ne 'Start-Process') "$f line $($c.Extent.StartLineNumber): Start-Process keeps neither"
            Assert ($c.GetCommandName() -ne 'Add-Type' -or $c.Extent.Text -match '-LiteralPath') "$f line $($c.Extent.StartLineNumber): Add-Type without -LiteralPath reads its path as a pattern"
        }
    }
    $text = Join-Path $temp 'no-program.exe'
    [System.IO.File]::WriteAllText($text, 'no program')
    $code = 0
    try { [void] (Start-LabProgram $text @() $temp 'no-program') } catch { $code = Get-LabWindowsCode $_ }
    Assert ($code -ne 0) 'a program that cannot start says no number'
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
function Invoke-Command-Line([string[]] $Arguments, [string] $Kit = $here) {
    $log = Join-Path $temp ('kit-' + [Guid]::NewGuid().ToString('N'))
    $all = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $Kit 'lab-kit.ps1')) + $Arguments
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
# temporary files would go: a line for each start, added to what is there, so that one the kit stops as it writes takes no other's line.
# It starts no node, so K2 finds no wire to open the desk on. <InTheWay> has it leave a folder where K2's raw folder goes once it has read
# K1's legs; <Slow> has a leg take ten seconds.
function New-Probe([string] $Legs, [switch] $InTheWay, [switch] $Slow) {
    $at = New-Place
    [void] (New-Item -ItemType Directory -Path $at)
    $order = Join-Path $at 'order.txt'
    [System.IO.File]::WriteAllLines($order, [string[]] @(foreach ($place in @((Get-LabPlaceKinds).Keys | Sort-Object)) { "$place $((Get-LabPlaceKinds)[$place]) $($legFolders[$place])" }))
    if ($windows) {
        $probe = Join-Path $at 'probe.cmd'
        $lines = '@echo off', "echo %TEMP%>> `"$at\temp.txt`"", "if `"%1`"==`"order`" type `"$order`"", "if `"%1`"==`"calibrate`" mkdir %3",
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
        [System.IO.File]::WriteAllText($probe, "#!/bin/sh`necho `"`$TMPDIR`" >> '$at/temp.txt'`ncase `$1 in order) cat '$order' ;; calibrate) mkdir -p `"`$3`" ;; leg) cp -r '$Legs'/leg-`$(printf %02d `$5)-* `"`$3`" ;; read) cp '$Legs/summary.csv' `"`$3`" ;; esac`n${more}exit 0`n")
        [System.IO.File]::SetUnixFileMode($probe, [System.IO.UnixFileMode] 'UserRead,UserWrite,UserExecute')
    }
    return @{ Path = $probe; Temp = (Join-Path $at 'temp.txt') }
}
# Every temporary folder those programs were given is one of the kit's, and is gone.
function Assert-TempGone($Probe) {
    $used = @([System.IO.File]::ReadAllLines($Probe.Temp) | ForEach-Object { $_.Trim() } | Select-Object -Unique)
    Assert ($used.Count -gt 0) 'no program wrote down its temporary folder'
    foreach ($at in $used) {
        Assert ($at -match 'lab-kit-[0-9a-f]{8}$') "the programs' temporary folder was '$at'"
        Assert (-not (Test-Path -LiteralPath $at)) 'the programs'' temporary folder is still there'
    }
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

# A copy of the kit's scripts in a folder with a space, square brackets and a letter that is not ASCII in its name.
function New-OddKit {
    $at = Join-Path (New-Place) "kit copy [1] $([char] 0xFC)"
    [void] [System.IO.Directory]::CreateDirectory($at)
    foreach ($n in Get-LabScripts) { [System.IO.File]::Copy((Join-Path $here $n), (Join-Path $at $n)) }
    return $at
}

Check 'the command runs K1 and K2 to a folder that holds, with K1''s answer, its command and what each program would have left deleted, whatever its own folder is called' {
    $odd = New-OddKit
    $process = Start-Process -FilePath $ownShell -ArgumentList '-NoProfile', '-NonInteractive', '-Command', (Format-LabArgument "Import-Module ([Management.Automation.WildcardPattern]::Escape('$odd/LabKit.Gate.psm1')); Import-LabNative; if ('LabKit.Job' -as [type]) { exit 7 }") -PassThru -Wait
    Assert-Same $process.ExitCode 7 'the helper compiled from that folder'
    $probe = New-Probe $legsFixture
    $seams = Write-Seams 'two-gpus' ''
    [System.IO.File]::WriteAllText($seams, (Read-Text $seams).Replace('    AnswerMs = 600', "    AnswerMs = 600`n    Parts = @{ playmap = '$($probe.Path)'; probe = '$($probe.Path)'; clips = '$legsFixture' }"))
    $place = Join-Path $odd 'results'
    $ran = Invoke-Command-Line @('-Seams', $seams, '-Answers', (Write-Answers "show = 'no'; load = 'yes'")) $odd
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
    Assert-TempGone $probe
}

# A desk that Windows is already ending: it refuses to be ended again. A broken one cannot even be waited for.
Add-Type -TypeDefinition 'namespace LabKitCheck { public class EndingDesk { public int Kills; public bool Broken; public int Id { get { return 9; } } public bool HasExited { get { return false; } }
    public void Kill() { Kills++; throw new System.ComponentModel.Win32Exception(5); } public bool WaitForExit(int ms) { if (Broken) throw new System.SystemException("broken"); return true; } } }'
$mains = { @{ read = $true; source = 'mains' } }
function New-Raw { $at = New-Place; [void] (New-Item -ItemType Directory -Path $at); return $at }

Check 'a show that arms while the desk is open is the line''s reason though ending the desk is refused, and the node''s keys are deleted all the same' {
    $stopped = 'The kit could no longer be sure that no show runs (PlayMap), so it stopped this.'
    # The last of them breaks as it opens, so that it is still there when the line cleans up after itself.
    foreach ($case in @(@($false, $true, $stopped), @($true, $true, $stopped), @($true, $false, 'The kit met a fault of its own in this line. The raw folder has it.'))) {
        $broken = $case[0]
        $probe = New-Probe $legsFixture -Slow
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
        Assert-TempGone $probe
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

# ------------------------------------------------------------------------------------------------ the picture lines and the watch line

# PresentMon's header as its version 2.6.1 writes it for the arguments the kit gives (CsvOutput.cpp, WriteCsvHeader); the Windows job holds
# the real program to it.
$header = [System.IO.Path]::Combine($here, 'fixture', 'present', 'header.csv')
$headings = @((Read-Text $header).Trim() -split ',')
$tenth = 1000000
$frequency = 10 * $tenth

# A made-up record of PresentMon's: sixty seconds of a program's frames, ten a second, each shown 20 ms after its present. <Each> is handed a frame's
# number and its cells by their headings, and gives the cells back changed, or nothing for a frame that was lost. <Leave> is a column left out.
# Each output has a swap chain of its own, as a DXGI window has.
function New-Capture([scriptblock] $Each = $null, [int] $Id = 77, [string] $Leave = '', [int] $Outputs = 1, [long] $Ticks = $tenth, [string[]] $More = @(), [string] $At = '') {
    if (-not $At) { $At = (New-Place) + '.csv' }
    $kept = @($headings | Where-Object { $_ -ne $Leave })
    $lines = New-Object System.Collections.ArrayList
    [void] $lines.Add($kept -join ',')
    for ($i = 0; $i -lt 600; $i++) {
        for ($o = 0; $o -lt $Outputs; $o++) {
            $cells = @{}
            foreach ($h in $headings) { $cells[$h] = '0.0000' }
            $cells['Application'] = 'PlayMap.Bench.Present.exe'; $cells['ProcessID'] = "$Id"; $cells['SwapChainAddress'] = "0x1F0A2B3C${o}40"; $cells['PresentRuntime'] = 'Other'; $cells['VidPnSourceId'] = '0'
            $cells['PresentMode'] = 'Hardware: Independent Flip'; $cells['TimeInQPC'] = "$(5000 + $i * $Ticks + 40 + $o)"; $cells['MsBetweenPresents'] = '100.0000'; $cells['MsUntilDisplayed'] = '20.0000'; $cells['MsGPUTime'] = '4.0000'
            if ($null -ne $Each) { $cells = & $Each $i $cells $o }
            if ($null -ne $cells) { [void] $lines.Add((@($kept | ForEach-Object { $cells[$_] }) -join ',')) }
        }
    }
    foreach ($m in $More) { [void] $lines.Add($m) }
    # With the mark PresentMon begins its file with.
    [System.IO.File]::WriteAllLines($At, [string[]] $lines, (New-Object System.Text.UTF8Encoding $true))
    return $At
}
# The bench's own record of the same frames. Of the composition path each is meant for two refreshes after the clock is read, 10 ticks before its present.
function New-Bench([string] $Way = 'gl', [int] $Frames = 600, [string] $Adapter = 'NVIDIA GeForce RTX 4070 Laptop GPU', [string[]] $Notes = @(), [int] $Hz = 10, [string] $At = '') {
    if (-not $At) { $At = (New-Place) + '.csv' }
    $lines = New-Object System.Collections.ArrayList
    [void] $lines.Add("# PlayMap bench r3-present; QPC frequency $frequency Hz; display \\.\DISPLAY1 (1920x1080 at 0,0) on ${Adapter}; flash 1 in 60; 60 s per path")
    [void] $lines.Add('path,frame,white,before_qpc,after_qpc,present_count,present_refresh,sync_refresh,sync_qpc,answer')
    foreach ($n in $Notes) { [void] $lines.Add("# $n") }
    for ($i = 0; $i -lt $Frames; $i++) {
        $before = 5000 + $i * $tenth
        $target = 7000000000000 + $before - 10 + [int] (2 * $frequency / $Hz)
        $answer = if ($Way -eq 'gl') { 'queued' } else { "present 0x00000000 target $target (interrupt time; 100 ns)" }
        [void] $lines.Add("$Way,$i,0,$before,$($before + 100),$i,0,0,0,$answer")
    }
    [System.IO.File]::WriteAllLines($At, [string[]] $lines)
    return $At
}
function Get-Gl([scriptblock] $Each = $null, [hashtable] $How = @{}, [string] $Bench = (New-Bench), $Hz = 10) { return Get-LabGlAnswer (Read-LabBench $Bench) (Read-LabFrames (New-Capture $Each @How) 77) $Hz }
function Get-Watched([scriptblock] $Each = $null, [hashtable] $How = @{}, $Hags = @{ read = $true; value = 'off' }, $Pictures = $null) { return Get-LabWatchAnswer (Read-LabFrames (New-Capture $Each @How) 77) $frequency $Hags $Pictures }
function Get-Timed([scriptblock] $Each = $null, [string] $Bench = (New-Bench 'composition'), [hashtable] $How = @{}) { return Get-LabTimedAnswer (Read-LabBench $Bench) (Read-LabFrames (New-Capture $Each @How) 77) 10 }
function Assert-Answer($Answer, [string] $Result, [string] $Reason, [string] $What) {
    Assert-Same "$($Answer['result']): $($Answer['reason'])" "${Result}: $Reason" $What
    if ($Reason) { Assert (Test-LabReason $Reason $table) "$What gives '$Reason', which is not one of the kit's reasons" }
    if ($Result -ne 'PASS' -and $Result -ne 'FAIL') { Assert-Same @($Answer['figures']).Count 0 "the figures of $What" }
    foreach ($n in @($Answer['notes'])) { Assert (Test-LabReason $n $table) "$What notes '$n', which is not one of the kit's" }
}
function Get-Figure($Answer, [string] $Name) { return @($Answer['figures'] | Where-Object { $_['name'] -eq $Name } | ForEach-Object { Format-LabCell $_['value'] }) -join ' ' }

Check 'the columns the kit reads are in PresentMon''s header, and every way to a display it names is one the kit may keep' {
    foreach ($c in Get-LabCaptureColumns) { Assert ($headings -ccontains $c) "PresentMon has no column $c" }
    $may = (Get-LabColumns 'K3' 'modes.csv')['mode'].Substring(4) -split '\|'
    Assert-Same ((Get-LabModes | Sort-Object) -join '|') (($may | Sort-Object) -join '|') 'the ways'
}

Check 'K3 passes only when every frame after 10 seconds went straight to the display, and says the share of each way when it did not' {
    $all = Get-Gl
    Assert-Answer $all 'PASS' '' 'a picture all Independent Flip'
    Assert-Same "$(Get-Figure $all 'share.independent_flip') $(Get-Figure $all 'share.not_shown')" '100 0' 'its shares'
    Assert-Answer (Get-Gl { param($i, $c) if ($i % 2) { $c['PresentMode'] = 'Hardware Composed: Independent Flip' }; $c }) 'PASS' '' 'both ways of Independent Flip'
    Assert-Answer (Get-Gl { param($i, $c) if ($i -lt 99) { $c['PresentMode'] = 'Composed: Flip' }; $c }) 'PASS' '' 'a picture the desktop drew for its first 9.9 seconds'
    $one = Get-Gl { param($i, $c) if ($i -eq 300) { $c['PresentMode'] = 'Composed: Flip' }; $c }
    Assert-Answer $one 'FAIL' 'Only 99.8 percent of the frames went straight to the display (Independent Flip).' 'one frame the desktop drew'
    Assert-Same "$(Get-Figure $one 'share.composed_flip') $(Get-Figure $one 'share.independent_flip')" '0.2 99.8' 'its shares'
    Assert-Answer (Get-Gl { param($i, $c) $c['PresentMode'] = 'Composed: Flip'; $c }) 'FAIL' 'Only 0 percent of the frames went straight to the display (Independent Flip).' 'a picture the desktop drew'
    Assert-Answer (Get-Gl { param($i, $c) $c['PresentMode'] = 'Hardware: Legacy Flip'; $c }) 'FAIL' 'Windows gave 100 percent of the frames Hardware: Legacy Flip. Those skip the desktop too, but they are not the Independent Flip this line asks for.' 'a legacy flip'
}

Check 'a frame that never reached a display went no way: it has its own share, more than 5 in 100 of them is no pass, and none shown at all is not known' {
    $few = Get-Gl { param($i, $c) if ($i % 25 -eq 0) { $c['MsUntilDisplayed'] = 'NA'; $c['PresentMode'] = 'Composed: Flip' }; $c }
    Assert-Answer $few 'PASS' '' '4 in 100 not shown'
    Assert-Same "$(Get-Figure $few 'share.independent_flip') $(Get-Figure $few 'share.not_shown') $($few['rows']['modes.csv'][0]['frames'])" '100 4 480' 'its shares'
    $many = { param($i, $c) if ($i % 10 -eq 0) { $c['MsUntilDisplayed'] = 'NA' }; $c }
    $unseen = { param($i, $c) $c['MsUntilDisplayed'] = 'NA'; $c }
    foreach ($id in 'K3', 'K5') {
        $ask = if ($id -eq 'K3') { { param($each) Get-Gl $each } } else { { param($each) Get-Watched $each } }
        $answer = & $ask $many
        Assert-Answer $answer 'FAIL' 'Only 90 percent of the frames reached a display at all.' "$id with 10 in 100 not shown"
        Assert-Same (Get-Figure $answer 'share.not_shown') '10' "their share in $id"
        Assert-Answer (& $ask $unseen) 'BLOCKED' 'PresentMon did not say MsUntilDisplayed.' "$id with no frame shown"
    }
}

Check 'a test picture that did not wait for the display answers nothing, and a display whose rate was not read is not held to one' {
    Assert-Answer (Get-Gl $null @{} (New-Bench) 5) 'BLOCKED' 'The test picture ran at 10 frames a second on a display of 5: it did not wait for the display, as PlayMap does in a show. A setting of the graphics driver can do that.' 'twice the rate'
    Assert-Answer (Get-Gl $null @{} (New-Bench) $null) 'PASS' '' 'a rate that was not read'
}

Check 'frames that were lost, that are another program''s, or that say nothing are never an answer' {
    $half = 'PresentMon recorded 250 of 500 frames, too few to answer from.'
    Assert-Answer (Get-Gl { param($i, $c) if ($i % 2) { $c } }) 'BLOCKED' $half 'half the frames'
    Assert-Answer (Get-Gl { param($i, $c) if ($i % 2) { $c['ProcessID'] = '78' }; $c }) 'BLOCKED' $half 'half the frames, the rest another program''s'
    Assert-Answer (Get-Gl { param($i, $c) if ($i % 25) { $c } }) 'PASS' '' '96 of 100 frames'
    Assert-Answer (Get-Gl $null @{ Id = 78 }) 'BLOCKED' 'PresentMon recorded no frame of it.' 'only another program''s frames'
    Assert-Answer (Get-LabGlAnswer (Read-LabBench (New-Bench)) (Read-LabFrames (Join-Path $temp 'no-such.csv') 77)) 'BLOCKED' 'PresentMon recorded no frame of it.' 'no file'
    foreach ($c in Get-LabCaptureColumns) { Assert-Answer (Get-Gl $null @{ Leave = $c }) 'BLOCKED' "PresentMon did not say $c." "a record with no column $c" }
    foreach ($c in 'SwapChainAddress', 'PresentMode', 'TimeInQPC') { Assert-Answer (Get-Gl { param($i, $cells) $cells[$c] = 'NA'; $cells }) 'BLOCKED' "PresentMon did not say $c." "a record whose $c says nothing" }
    Assert-Answer (Get-Gl { param($i, $c) $c['PresentMode'] = 'Hardware: A New Flip'; $c }) 'BLOCKED' 'PresentMon did not say PresentMode.' 'a way the kit does not know'
    Assert-Answer (Get-Gl $null @{ More = 'PlayMap.Bench.Present.exe,77,0x0' }) 'BLOCKED' 'The kit could not read what PresentMon wrote.' 'a row cut short'
}

Check 'a picture that was closed early, that left no record, or that the processor drew is never an answer' {
    Assert-Answer (Get-Gl $null @{} (New-Bench 'gl' 400)) 'BLOCKED' 'The test picture was closed before its time was up.' 'a picture closed after 40 seconds'
    Assert-Answer (Get-Gl $null @{} (Join-Path $temp 'no-such.csv')) 'BLOCKED' 'The test picture left no record of its frames.' 'no record'
    Assert-Answer (Get-Gl $null @{} (New-Bench 'gl' 0)) 'BLOCKED' 'The test picture left no record of its frames.' 'a record with no frame'
    foreach ($soft in 'GDI Generic', 'llvmpipe (LLVM 20.1, 256 bits)') {
        Assert-Answer (Get-Gl $null @{} (New-Bench -Notes "gl: WGL on Gl45 $([char] 0xB7) $soft, 1920x1080 on \\.\DISPLAY1, swap interval 1")) 'BLOCKED' 'The processor drew the picture, not a graphics card, so nothing here says what a graphics card gets.' $soft
    }
    Assert-Answer (Get-Gl $null @{} (New-Bench -Notes "gl: WGL on Gl45 $([char] 0xB7) NVIDIA GeForce RTX 4070/PCIe/SSE2, 1920x1080 on \\.\DISPLAY1, swap interval 1")) 'PASS' '' 'a graphics card''s'
}

Check 'K5 gives the 99th percentile of a whole frame''s time, every output''s part added up, beside the target of its own rate and apart from its answer' {
    $within = 'Of every 100 frames, 99 took 14 ms or less on the graphics card. That is within the provisional target of 15 ms for 50 frames a second.'
    # The frame's drawing falls to the first present of a frame and the second output's own to the second: PresentMon begins again at each.
    $parts = { param($i, $c, $o) $c['MsGPUTime'] = if ($o) { '3.0000' } elseif ($i % 200 -eq 50) { '99.0000' } else { '11.0000' }; $c }
    $two = Get-Watched $parts @{ Outputs = 2 }
    Assert-Answer $two 'PASS' '' 'two outputs'
    Assert-Same "$($two['target']) $(Get-Figure $two 'gpu_time_p99') of $(Get-Figure $two 'gpu_time_target'); $($two['notes'] -join ' ')" "within 14 of 15; $within" 'the GPU time'
    Assert-Same (@($two['rows']['outputs.csv'] | ForEach-Object { "$($_['output']) $($_['frames']) $($_['gpu_ms_p50'])" }) -join '; ') '1 500 11; 2 500 3' 'the outputs'
    $over = Get-Watched { param($i, $c, $o) $c['MsGPUTime'] = if ($o) { '4.0000' } else { '12.0000' }; $c } @{ Outputs = 2 }
    Assert-Same "$($over['result']) $($over['target']) $(Get-Figure $over 'gpu_time_p99')" 'PASS over 16' 'two parts that are each within and together over'
    # The same 14 ms at 60 frames a second is over its target.
    $fast = Get-Watched { param($i, $c) $c['MsGPUTime'] = '14.0000'; $c['MsBetweenPresents'] = '100.0000'; $c }
    Assert-Same $fast['target'] 'within' 'at ten frames a second'
    $quick = New-Capture { param($i, $c) $c['MsGPUTime'] = '14.0000'; $c }
    $module = Get-Module LabKit.Present
    # Ten seconds of a made-up record are taken for one, so that its frames come a hundred a second.
    $frames = Read-LabFrames $quick 77
    foreach ($f in $frames.Frames) { $f.Between = 10.0 }
    & $module { $script:Seconds = 6; $script:Settle = 1 }
    try { $sixty = Get-LabWatchAnswer $frames ($frequency * 10) @{ read = $true; value = 'on' } $null } finally { & $module { $script:Seconds = 60; $script:Settle = 10 } }
    Assert-Answer $sixty 'PASS' '' 'a hundred frames a second'
    Assert-Same "$($sixty['target']) $(Get-Figure $sixty 'gpu_time_target')" 'over 12.5' 'its target'
    Assert-Same $sixty['notes'][1] 'Hardware-accelerated GPU scheduling is on. With it, times on the graphics card read higher than they are.' 'what is said of the scheduling'
    $drawn = Get-Watched { param($i, $c) $c['PresentMode'] = 'Composed: Flip'; $c } @{} @{ read = $false }
    Assert-Answer $drawn 'FAIL' 'Only 0 percent of the frames went straight to the display (Independent Flip).' 'a project the desktop drew'
    Assert-Same "$($drawn['target']) $($drawn['notes'].Count)" 'within 2' 'its GPU time'
}

Check 'a GPU time PresentMon did not measure is never zero: the column missing, empty, NA or 0.0000 in every row leaves K5 with no figure' {
    $why = 'PresentMon did not say how long the graphics card worked, so that is not known. How the frames went to the display is in this line''s files.'
    foreach ($empty in '', 'NA', '0.0000', '0') {
        $answer = Get-Watched { param($i, $c) $c['MsGPUTime'] = $empty; $c }
        Assert-Answer $answer 'BLOCKED' $why "a GPU time of '$empty'"
        Assert-Same "$($answer['target'])$($answer['rows']['outputs.csv'][0]['gpu_ms_p99'])" '' 'what is said of it'
        Assert-Same $answer['rows']['modes.csv'][0]['percent'] 100 'the ways it kept'
    }
    Assert-Answer (Get-Watched { param($i, $c) if ($i % 2) { $c['MsGPUTime'] = '0.0000' }; $c }) 'BLOCKED' $why 'a GPU time in half the rows'
    Assert-Answer (Get-Watched $null @{ Leave = 'MsGPUTime' }) 'BLOCKED' 'PresentMon did not say MsGPUTime.' 'no such column'
}

Check 'an output with no swap chain of its own is never told from another by the place its frames went: the shares are of all, and one frame is as many presents as PlayMap has windows' {
    # An OpenGL window's frames: address 0 while Windows composes them, the display source and layer (1, 0) while they go straight there.
    $native = { param($c, $composed) if ($composed) { $c['SwapChainAddress'] = '0x0'; $c['PresentMode'] = 'Composed: Copy with GPU GDI' } else { $c['SwapChainAddress'] = '0x100000000' }; $c }
    $moment = Get-Watched { param($i, $c) & $native $c (($i -ge 300 -and $i -lt 305) -or ($i -ge 450 -and $i -lt 455)) } @{} @{ read = $true; value = 'off' } 1
    Assert-Answer $moment 'FAIL' 'Only 98 percent of the frames went straight to the display (Independent Flip).' 'one output composed for two half seconds'
    Assert-Same (@($moment['rows']['modes.csv'] | ForEach-Object { "$($_['output']) $($_['frames'])" }) -join '; ') '0 490; 0 10' 'its rows'
    Assert-Answer (Get-Watched { param($i, $c) & $native $c ($i -lt 10) } @{} @{ read = $true; value = 'off' } 1) 'PASS' '' 'one output composed in its first second, which is not judged'
    Assert-Answer (Get-Gl { param($i, $c) & $native $c ($i -ge 300 -and $i -lt 305) }) 'FAIL' 'Only 99 percent of the frames went straight to the display (Independent Flip).' 'the test picture composed for half a second'

    # Two outputs that share address 0, one right after the other and half a frame apart. PresentMon's time since the present before is then
    # the other output's.
    foreach ($after in 3000, 500000) {
        $shared = { param($i, $c, $o) $c['SwapChainAddress'] = '0x0'; $ms = $after / 10000.0; $c['TimeInQPC'] = "$(5000 + $i * $tenth + $o * $after)"
            $c['MsBetweenPresents'] = $(if ($o) { $ms } else { 100 - $ms }).ToString('0.0000', [cultureinfo]::InvariantCulture); $c['MsGPUTime'] = if ($o) { '2.0000' } else { '11.0000' }; $c }.GetNewClosure()
        $two = Get-Watched $shared @{ Outputs = 2 } @{ read = $true; value = 'off' } 2
        Assert-Answer $two 'PASS' '' "two outputs $after ticks apart"
        Assert-Same (@($two['rows']['outputs.csv'] | ForEach-Object { "$($_['output']) $($_['frames']) $($_['fps']) $($_['gpu_ms_p99'])" }) -join '; ') '0 1000 10 11' 'their row'
        Assert-Same "$($two['target']) $(Get-Figure $two 'gpu_time_p99')" 'within 13' 'their time'
        Assert-Same $two['notes'][1] 'PresentMon did not say which of the 2 outputs each frame was for, so the shares are of all of them together.' 'what is said of them'
        $lost = Get-Watched { param($i, $c, $o) if ($i % 10) { & $shared $i $c $o } } @{ Outputs = 2 } @{ read = $true; value = 'off' } 2
        Assert-Answer $lost 'BLOCKED' 'PresentMon recorded 900 of 998 frames, too few to answer from.' 'a tenth of their frames lost'
        foreach ($none in $null, 0) {
            $answer = Get-Watched $shared @{ Outputs = 2 } @{ read = $true; value = 'off' } $none
            Assert-Answer $answer 'BLOCKED' 'Neither PresentMon nor Windows said how many outputs PlayMap has open, so the time for one frame is not known. How the frames went to the display is in this line''s files.' 'as many outputs as nobody said'
            Assert-Same $answer['rows']['modes.csv'][0]['percent'] 100 'the ways it kept'
        }
    }
}

# A made-up project's record of one minute at 60 Hz, whole: <Frame> is handed a frame's number and gives how many refreshes it took and the graphics card's
# time of each output's part. As PlayMap does, a frame waits for the display after its first present and shows the others at once. Without
# <Named> its outputs share address 0, and PresentMon's time since the present before is then any output's. A <Lost> row is not written.
function Get-Project([scriptblock] $Frame, [int] $Outputs = 1, [bool] $Named = $true, [scriptblock] $Lost = { $false }) {
    $refresh = [long] ($frequency / 60)
    $culture = [cultureinfo]::InvariantCulture
    $lines = New-Object System.Collections.ArrayList
    [void] $lines.Add($headings -join ',')
    $vblank = [long] 5000
    $was = @{}
    for ($i = 0; $vblank -lt 60 * $frequency; $i++) {
        $refreshes, $parts = & $Frame $i
        for ($o = 0; $o -lt $Outputs; $o++) {
            # The first present is ready 0.3 ms before the vertical blank it waits for; the others follow it.
            $at = if ($o) { $vblank + 500 * $o } elseif ($Outputs -gt 1) { $vblank - 3000 } else { $vblank }
            $chain = if ($Named) { "0x1F0A2B3C${o}40" } else { '0x0' }
            $before = if ($was.ContainsKey($chain)) { $was[$chain] } else { $at }
            $was[$chain] = $at
            if (& $Lost $i $o) { continue }
            $cells = @{}
            foreach ($h in $headings) { $cells[$h] = '0.0000' }
            $cells['ProcessID'] = '77'; $cells['SwapChainAddress'] = $chain; $cells['PresentMode'] = 'Hardware: Independent Flip'; $cells['MsUntilDisplayed'] = '20.0000'
            $cells['TimeInQPC'] = "$at"; $cells['MsBetweenPresents'] = (($at - $before) * 1000.0 / $frequency).ToString('0.0000', $culture); $cells['MsGPUTime'] = ([double] @($parts)[$o]).ToString('0.0000', $culture)
            [void] $lines.Add((@($headings | ForEach-Object { $cells[$_] }) -join ','))
        }
        $vblank += $refreshes * $refresh
    }
    $file = (New-Place) + '.csv'
    [System.IO.File]::WriteAllLines($file, [string[]] $lines)
    return Get-LabWatchAnswer (Read-LabFrames $file 77) $frequency @{ read = $true; value = 'off' } $(if ($Named) { $null } else { $Outputs })
}

Check 'a project too heavy for its rate is over its target with a whole record, and is never said to be missing frames' {
    foreach ($many in 8, 30) {
        # A light frame takes 9 ms of the graphics card; a heavy one 20, and so two refreshes.
        $late = { param($i) $heavy = $i * $many % 100 -lt $many; if ($heavy) { 2 } else { 1 }; , @(if ($heavy) { 19, 1 } else { 8, 1 }) }.GetNewClosure()
        $one = { param($i) $refreshes, $parts = & $late $i; $refreshes; , @(($parts[0] + $parts[1])) }.GetNewClosure()
        foreach ($case in @(@($one, 1, $true, 'one output'), @($late, 2, $true, 'two outputs'), @($late, 2, $false, 'two outputs with address 0'))) {
            $answer = Get-Project $case[0] $case[1] $case[2]
            Assert-Answer $answer 'PASS' '' "$($case[3]), $many in 100 late"
            Assert-Same "$($answer['target']) $(Get-Figure $answer 'gpu_time_p99') of $(Get-Figure $answer 'gpu_time_target')" 'over 20 of 12.5' "$($case[3]), $many in 100 late"
            Assert (($answer['notes'] -join ' ') -match 'PresentMon recorded \d+ frames in a time that holds \d+ at PlayMap''s usual pace\.') "$($case[3]), $many in 100 late: nothing is said of the pace"
        }
    }
    $steady = Get-Project { 1; , @(8, 1) } 2
    Assert-Same "$($steady['result']) $($steady['target']) $($steady['notes'].Count)" 'PASS within 1' 'a project that kept its pace'
}

Check 'a frame''s time on the graphics card is the parts of that one frame, never the parts of two' {
    # Every frame 11 ms; what the second output's part costs changes from one frame to the next.
    foreach ($named in $true, $false) {
        $steady = Get-Project { param($i) 1; , @(if ([Math]::Floor($i / 20) % 2) { 10.5, 0.5 } else { 6, 5 }) } 2 $named
        Assert-Same "$($steady['result']) $($steady['target']) $(Get-Figure $steady 'gpu_time_p99')" 'PASS within 11' "every frame 11 ms, outputs told apart: $named"
        # A row that was lost costs its own frame, not the frames after it.
        $gap = Get-Project { param($i) 1; , @(if ([Math]::Floor($i / 20) % 2) { 10.5, 0.5 } else { 6, 5 }) } 2 $named { param($i, $o) $i % 100 -eq 50 -and $o -eq [Math]::Floor($i / 100) % 2 }
        Assert-Same "$($gap['result']) $($gap['target']) $(Get-Figure $gap 'gpu_time_p99')" 'PASS within 11' "the same with a row in 200 lost, outputs told apart: $named"
    }
    # No output's part stands out as the one that has the frame's drawing. What differs by where a frame begins is not told: 14 or 11, 11 or 20.
    $why = 'The record does not show which pictures of PlayMap''s outputs made one frame, so the time for one frame is not known. How the frames went to the display is in this line''s files.'
    foreach ($named in $true, $false) {
        $even = Get-Project { param($i) 1; , @(if ($i % 67) { 4, 4 } else { 7, 7 }) } 2 $named
        Assert-Answer $even 'BLOCKED' $why "one frame in 67 of 14 ms, split evenly, outputs told apart: $named"
        Assert-Same "$($even['rows']['modes.csv'][0]['percent']) $($even['rows']['outputs.csv'][0]['gpu_ms_p99'])" '100 ' 'what is kept of it'
        Assert-Answer (Get-Project { param($i) 1; , @(if ([Math]::Floor($i / 20) % 2) { 10, 1 } else { 1, 10 }) } 2 $named) 'BLOCKED' $why "the heavy part changes its output, outputs told apart: $named"
        # What is so wherever a frame begins is an answer.
        $same = Get-Project { param($i) 1; , @(if ($i % 67) { 4, 4 } else { 6, 6 }) } 2 $named
        Assert-Same "$($same['result']) $($same['target']) $(Get-Figure $same 'gpu_time_p99')" 'PASS within 12' "both within, outputs told apart: $named"
    }
}

Check 'K5 is whole only when every output was there and read for the whole of it' {
    Assert-Answer (Get-Watched { param($i, $c) if ($i % 2 -or $i -eq 0) { $c } }) 'BLOCKED' 'PresentMon recorded 250 of 500 frames, too few to answer from.' 'half the frames'
    $late = Get-Watched { param($i, $c, $o) if (-not $o -or $i -gt 300) { $c } } @{ Outputs = 2 }
    Assert-Answer $late 'BLOCKED' 'PresentMon recorded 299 of 500 frames, too few to answer from.' 'an output opened half-way'
    Assert-Answer (Get-Watched { param($i, $c, $o) if (-not $o -or $i -lt 50) { $c } } @{ Outputs = 2 }) 'BLOCKED' 'PlayMap, or one of its outputs, was not open for the whole of it.' 'an output closed after 5 seconds'
    Assert-Answer (Get-Watched { param($i, $c) if ($i -lt 400) { $c } }) 'BLOCKED' 'PlayMap, or one of its outputs, was not open for the whole of it.' 'PlayMap closed after 40 seconds'
}

Check 'L4 passes only when the frames were shown at the time they were given, and a refusal of Windows'' is its answer' {
    # Shown 200 ms after the clock was read: the made-up display has ten refreshes a second and each frame is meant for the second one.
    $timely = { param($i, $c) $c['MsUntilDisplayed'] = '199.9950'; $c }
    $good = Get-Timed $timely
    Assert-Answer $good 'PASS' '' 'frames at their time'
    Assert-Same "$(Get-Figure $good 'shown_at_target') $([double] (Get-Figure $good 'from_target_p99') -lt 0.01)" '100 True' 'how near'
    Assert-Answer (Get-Timed { param($i, $c) $c['MsUntilDisplayed'] = '240.0000'; $c }) 'PASS' '' 'frames less than half a refresh late'
    foreach ($ms in '260.0000', '100.0000') { Assert-Answer (Get-Timed { param($i, $c) $c['MsUntilDisplayed'] = $ms; $c }) 'FAIL' 'Only 0 percent of the frames were shown at the time they were meant for.' "frames shown after $ms ms" }
    Assert-Answer (Get-Timed { param($i, $c) $c['MsUntilDisplayed'] = if ($i % 2) { 'NA' } else { '199.9950' }; $c }) 'FAIL' 'Only 50 percent of the frames were shown at the time they were meant for.' 'half the frames never shown'
    Assert-Answer (Get-Timed { param($i, $c) $c['MsUntilDisplayed'] = 'NA'; $c }) 'BLOCKED' 'PresentMon did not say MsUntilDisplayed.' 'no frame said to be shown'
    Assert-Answer (Get-Timed { param($i, $c) $c['TimeInQPC'] = "$([long] $c['TimeInQPC'] + 500)"; $c['MsUntilDisplayed'] = '200.0000'; $c }) 'BLOCKED' 'PresentMon recorded 0 of 500 frames, too few to answer from.' 'frames that are none of the picture''s presents'
    $refused = New-Bench 'composition' 0 -Notes 'composition: CreatePresentationFactory(the Direct3D 12 device) refused it (0x80070057)', 'composition: AddBufferFromResource(Direct3D 12 texture 0) refused it (0x80070057)'
    Assert-Answer (Get-Timed $timely $refused) 'FAIL' 'Windows refused to show Direct3D 12 buffers this way.' 'buffers Windows refused'
    foreach ($way in @(@(@('composition: CreatePresentationFactory(the Direct3D 12 device) refused it (0x80004002)', 'composition: CreatePresentationFactory(its direct queue) took it (0x00000000)'),
                'Windows refused the first of the two ways the test picture asks, the Direct3D 12 device itself, and took the second, its command queue.'),
            @(@('composition: CreatePresentationFactory(the Direct3D 12 device) took it (0x00000000)'), 'Windows took the first of the two ways the test picture asks: the Direct3D 12 device itself.'))) {
        $taken = Get-Timed $timely (New-Bench 'composition' -Notes $way[0])
        Assert-Answer $taken 'PASS' '' 'a way that Windows took'
        Assert-Same ($taken['notes'] -join ' ') $way[1] 'which way it was'
    }
    Assert-Answer (Get-Timed $timely (New-Bench 'composition' -Adapter 'Intel(R) Iris(R) Xe Graphics')) 'BLOCKED' 'Another graphics card than the RTX one drives the display you chose.' 'a display the other card drives'
    Assert-Answer (Get-Timed $timely (New-Bench 'composition' 0)) 'BLOCKED' 'The test picture left no record of its frames.' 'no frame and no refusal'
}

Check 'a display is chosen by its place on the desktop: one that mirrors another, or two at one place, are not offered, and the bench takes neither' {
    $show = { param([int] $x, [int] $y, [int] $w, $mirrored = $false, $primary = $false) @{ name = 'DISPLAY1'; x = $x; y = $y; width = $w; height = 1080; hz = 59.94; connector = 'HDMI'; primary = $primary; mirrored = $mirrored } }
    $main = & $show 0 0 1920 $false $true
    $left = & $show -1920 0 1920
    $right = & $show 1920 0 1280
    $offered = @(Get-LabChoices @{ items = @($main, $right, $left) })
    Assert-Same (@($offered | ForEach-Object { Format-LabDisplay $_ $offered }) -join '; ') '1920 x 1080, 59.94 Hz, HDMI, the main display; 1280 x 1080, 59.94 Hz, HDMI, on the right; 1920 x 1080, 59.94 Hz, HDMI, on the left' 'the displays offered'
    # Projectors alike on one side: each is said by its place among all that are there, one that is not offered too, and none like another.
    $wall = @($main, (& $show 5760 0 1920), (& $show 1920 0 1920), (& $show 3840 0 1920 $true), (& $show 3840 0 1920 $true), (& $show -3840 0 1920), $left, (& $show 0 -1080 1920), (& $show 0 1080 1920), (& $show 0 2160 1920))
    $words = @(Get-LabChoices @{ items = $wall } | ForEach-Object { (Format-LabDisplay $_ $wall) -replace '^.*HDMI, ', '' })
    Assert-Same ($words -join '; ') 'the main display; third on the right; first on the right; second on the left; first on the left; above; first below; second below' 'displays alike'
    # A display that is unplugged, mirrored or moved is no longer the one that was chosen.
    $was = @{ read = $true; items = @($main, $right, $left) }
    Assert-Same (Test-LabDisplay $was $right) '' 'a display still there'
    foreach ($now in @($main, $left), @($main, $left, (& $show 1920 0 1280 $true)), @($main, $left, (& $show 1920 100 1280)), @($main, $left, $right, (& $show 1920 0 1280))) {
        Assert-Same (Test-LabDisplay @{ read = $true; items = $now } $right) 'The display you chose was no longer there, or another one has taken its place.' 'one that is not'
    }
    Assert-Same (Test-LabDisplay @{ read = $false; items = @() } $right) 'The kit could not read which displays this computer has.' 'displays that were not read'
    Assert-Same @(Get-LabChoices @{ items = @($main, $right, (& $show 1920 0 1280)) }).Count 1 'the displays offered when two have one place'
    Assert-Same @(Get-LabChoices @{ items = @($main, (& $show 1920 0 1280 $true)) }).Count 1 'the displays offered when one is mirrored'
    Assert-Same (Select-LabDisplay $offered '3')['x'] -1920 'the third'
    foreach ($no in '', '0', '4', 'yes', '1.5', '-1', '1 2') { Assert ($null -eq (Select-LabDisplay $offered $no)) "'$no' chose a display" }

    $source = (Read-Text ([System.IO.Path]::Combine($checkout, 'bench', 'r3-present', 'DisplayMatch.cs'))) -replace 'int\[\]\?', 'int[]' -replace 'string\?', 'string' -replace 'internal static class', 'public static class'
    $five = @{}
    if ($PSVersionTable.PSVersion.Major -ge 6) { $five['CompilerOptions'] = '/langversion:5' }
    Add-Type -TypeDefinition $source @five
    $match = [PlayMap.Bench.Present.DisplayMatch]
    $all = [int[][]] @([int[]] (0, 0, 1920, 1080), [int[]] (1920, 0, 1920, 1080), [int[]] (1920, 0, 1920, 1080), [int[]] (-1280, 0, 1280, 1024))
    foreach ($case in @(@('0,0,1920,1080', 0), @('-1280,0,1280,1024', 3), @('1920,0,1920,1080', -2), @('0,0,1920,1200', -1), @('1,0,1920,1080', -1))) { Assert-Same $match::Find($all, $match::Read($case[0])) $case[1] "the bench's display at $($case[0])" }
    foreach ($no in '', '0,0,1920', '0,0,0,1080', '0,0,1920,1080,1', '0,0,1920,x', '0 0 1920 1080') { Assert ($null -eq $match::Read($no)) "'$no' was read as a place" }
}

Check 'the test picture flashes by the clock: never twice in a second however fast its frames come, and once a second at the display''s own rate' {
    $five = @{}
    if ($PSVersionTable.PSVersion.Major -ge 6) { $five['CompilerOptions'] = '/langversion:5' }
    Add-Type -TypeDefinition ((Read-Text ([System.IO.Path]::Combine($checkout, 'bench', 'r3-present', 'FlashPace.cs'))) -replace 'internal sealed class', 'public sealed class') @five
    # The frames a second that come, and what the bench is told of the display: its rate, 60 where it was not read.
    foreach ($case in @(@(60, 60, 59, 60), @(600, 60, 59, 60), @(240, 60, 59, 60), @(59.94, 60, 59, 60), @(165, 165, 59, 60), @(30, 60, 30, 30), @(24, 24, 47, 49))) {
        $told = Get-LabFlash $case[1]
        $pace = New-Object PlayMap.Bench.Present.FlashPace $told, $case[1]
        $whites = @(for ($n = 0; $n / $case[0] -lt 60; $n++) { if ($pace.White($n, $n / $case[0])) { $n / $case[0] } })
        Assert ($whites.Count -ge $case[2] -and $whites.Count -le $case[3]) "$($whites.Count) flashes in 60 seconds at $($case[0]) frames a second"
        for ($n = 1; $n -lt $whites.Count; $n++) { Assert ($whites[$n] - $whites[$n - 1] -ge 1) "two flashes $($whites[$n] - $whites[$n - 1]) seconds apart at $($case[0]) frames a second" }
    }
}

# Made-up programs of the kit's: a bench that writes a whole record and its own number, and a PresentMon that waits for the benches it is told of
# and writes their frames, or, told of a program by its number, that program's. Each writes down what it was given.
function New-PresentParts([int] $Benches = 1, [string] $Each = '', [int] $Exit = 0, [long] $Ticks = $tenth) {
    $at = New-Place
    foreach ($name in 'bench', 'presentmon') { [void] (New-Item -ItemType Directory -Path (Join-Path $at $name) -Force) }
    [void] (New-Bench 'gl' -At (Join-Path $at 'gl.csv'))
    [void] (New-Bench 'composition' -At (Join-Path $at 'composition.csv'))
    [void] (New-Capture ([scriptblock]::Create("param(`$i, `$c) $Each; `$c")) -Ticks $Ticks -At (Join-Path $at 'frames.csv'))
    [System.IO.File]::WriteAllText((Join-Path $at 'bench.ps1'), @"
`$given = @(`$args); [System.IO.File]::AppendAllText('$at/bench.txt', (`$given -join ' ') + [char] 10)
`$way = `$given[[array]::IndexOf(`$given, '--path') + 1]; `$out = `$given[[array]::IndexOf(`$given, '--out') + 1]
if ($Exit) { exit $Exit }
[System.IO.File]::Copy("$at/`$way.csv", `$out)
`$id = if ([Environment]::OSVersion.Platform -eq 'Win32NT') { (Get-CimInstance Win32_Process -Filter "ProcessId = `$PID").ParentProcessId } else { `$PID }
[System.IO.File]::WriteAllText("$at/id-`$way.part", "`$id"); [System.IO.File]::Move("$at/id-`$way.part", "$at/id-`$way.txt")
"@)
    [System.IO.File]::WriteAllText((Join-Path $at 'presentmon.ps1'), @"
`$given = @(`$args); [System.IO.File]::AppendAllText('$at/presentmon.txt', (`$given -join ' ') + [char] 10)
`$out = `$given[[array]::IndexOf(`$given, '--output_file') + 1]; `$of = [array]::IndexOf(`$given, '--process_id')
for (`$i = 0; `$of -lt 0 -and `$i -lt 400 -and @(Get-ChildItem -LiteralPath '$at' -Filter 'id-*.txt').Count -lt $Benches; `$i++) { Start-Sleep -Milliseconds 50 }
`$ids = if (`$of -ge 0) { @(`$given[`$of + 1]) } else { @(Get-ChildItem -LiteralPath '$at' -Filter 'id-*.txt' | ForEach-Object { [System.IO.File]::ReadAllText(`$_.FullName) }) }
`$text = [System.IO.File]::ReadAllLines('$at/frames.csv')
if (`$ids.Count) { [System.IO.File]::WriteAllLines(`$out, [string[]] (@(`$text[0]) + @(foreach (`$id in `$ids) { `$text[1..(`$text.Count - 1)] -replace ',77,0x', ",`$id,0x" }))) }
"@)
    $parts = @{ Folder = $at }
    foreach ($name in 'bench', 'presentmon') {
        $parts[$name] = [System.IO.Path]::Combine($at, $name, $(if ($windows) { "$name.cmd" } else { $name }))
        if ($windows) { [System.IO.File]::WriteAllText($parts[$name], "@`"$ownShell`" -NoProfile -ExecutionPolicy Bypass -File `"$at\$name.ps1`" %*`r`n@exit /b %ERRORLEVEL%`r`n") }
        else {
            [System.IO.File]::WriteAllText($parts[$name], "#!/bin/sh`nexec '$ownShell' -NoProfile -File '$at/$name.ps1' `"`$@`"`n")
            [System.IO.File]::SetUnixFileMode($parts[$name], [System.IO.UnixFileMode] 'UserRead,UserWrite,UserExecute')
        }
    }
    return $parts
}
function New-PresentRun($Parts, [hashtable] $Change = @{}) {
    $said = New-Object System.Collections.ArrayList
    $shown = [ordered]@{ x = -1920; y = 0; width = 1920; height = 1080; hz = 59.94; mirrored = $false }
    $run = @{ Kit = $kitFolder; Parts = $Parts; Raw = (New-Raw); Name = 'lab-20270101-abc234'; Read = { }; Power = $mains; Hags = @{ read = $true; value = 'off' }; AnswerMs = 600; Plain = $true; Said = $said
        Sha256 = (Get-LabHash $Parts['presentmon']); Display = $shown; Displays = { @{ read = $true; items = @($shown) } }.GetNewClosure(); Pictures = { param($id) 1 }; Say = { param($text) [void] $said.Add($text) }.GetNewClosure() }
    foreach ($k in $Change.Keys) { $run[$k] = $Change[$k] }
    return $run
}
function Read-Given($Parts, [string] $Name) { $at = Join-Path $Parts['Folder'] "$Name.txt"; if (Test-Path -LiteralPath $at) { return @((Read-Text $at).Trim() -split "`n") }; return @() }

Check 'the command runs K3 and L4 behind one start of PresentMon, on the display that was chosen, to a folder that holds' {
    $parts = New-PresentParts 2 '$c[''MsUntilDisplayed''] = ''20.0000'''
    $seams = Write-Seams 'two-gpus' ''
    [System.IO.File]::WriteAllText($seams, (Read-Text $seams).Replace('    AnswerMs = 600', "    AnswerMs = 600`n    Sha256 = '$(Get-LabHash $parts['presentmon'])'`n    Parts = @{ bench = '$($parts['bench'])'; presentmon = '$($parts['presentmon'])' }"))
    $place = Join-Path (New-Place) 'out [2]'
    $ran = Invoke-Command-Line @('-Seams', $seams, '-Out', $place, '-Answers', (Write-Answers "show = 'no'; present = 'yes'; display = '1'"))
    Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
    $folder = @(Get-ChildItem -LiteralPath $place | Where-Object { $_.Name -notlike '*-raw-DO-NOT-COMMIT' })
    Assert-Same $folder.Count 1 "the evidence folders ($($ran.Said))"
    Assert-Same (@(Test-LabEvidence $folder[0].FullName $table (Get-LabOwnNames)) -join '; ') '' 'its check'
    $lines = (Read-Manifest $folder[0].FullName).lines
    $k3 = @($lines | Where-Object { $_.id -eq 'K3' })[0]
    Assert-Same "$($k3.result) $($k3.reason)" 'PASS ' "K3 ($($ran.Said))"
    $l4 = @($lines | Where-Object { $_.id -eq 'L4' })[0]
    Assert ('PASS', 'FAIL' -contains $l4.result) "L4 is $($l4.result): $($l4.reason)"
    Assert-Same @(Read-Given $parts 'presentmon').Count 1 'the starts of PresentMon'
    Assert-Same @(Read-Given $parts 'bench').Count 2 'the pictures'
    foreach ($l in @($lines | Where-Object { $_.id -eq 'L2' })) { Assert-Same $l.result 'NOT RUN' 'L2 beside K3' }
}

# <Begin> answers for Windows while <Body> runs: when a program is started as administrator, or, in LabKit.Gate, any other of the kit's.
function With-Begin([scriptblock] $Begin, [scriptblock] $Body, [string] $In = 'LabKit.Present') {
    $module = Get-Module $In
    $kept = & $module { param($b) $script:Begin; $script:Begin = $b } $Begin
    try { & $Body } finally { & $module { param($b) $script:Begin = $b } $kept }
}

Check 'PresentMon is told one run''s session, a time to end and the kit''s own picture or one PlayMap by its number, and never to record everything' {
    foreach ($of in @(@('--process_name', 'PlayMap.Bench.Present.exe'), @('--process_id', '4242'))) {
        $told = Get-LabCaptureArguments 'lab-20270101-abc234' 'x.csv' 155 $of
        Assert-Same ($told -join ' ') "$($of -join ' ') --session_name PlayMapLab-abc234 --output_file x.csv --timed 155 --terminate_after_timed --no_console_stats --no_track_input --qpc_time --write_display_metadata" 'what it is told'
    }
    Assert (-not ((Read-Text (Join-Path $here 'LabKit.Present.psm1')) -match 'stop_existing_session|restart_as_admin|captureall')) 'the kit names a word of PresentMon''s it never uses'
}

Check 'a person who does not let PresentMon run gets NOT RUN and no picture; one Windows will not start is BLOCKED; it alone is started as administrator' {
    $parts = New-PresentParts
    foreach ($case in @(@(1223, 'NOT RUN', 'PresentMon was not allowed to run, so this was not measured.'), @(4551, 'BLOCKED', 'Windows did not let the kit start one of its programs. The kit does not work around that.'))) {
        $asked = New-Object System.Collections.ArrayList
        $results = With-Begin { param($how) [void] $asked.Add($how); throw (New-Object System.ComponentModel.Win32Exception $case[0]) }.GetNewClosure() { Invoke-LabPresentLines @('K3', 'L4') (New-PresentRun $parts @{ Plain = $false }) }
        Assert-Same "$($asked.Count) $($asked[0].Verb) $($asked[0].UseShellExecute)" '1 runas True' 'how it was started'
        foreach ($id in 'K3', 'L4') { Assert-Answer $results[$id] $case[1] $case[2] "$id at $($case[0])"; Assert-Same ($null -ne $results[$id]['started_utc']) ($case[1] -eq 'BLOCKED') "whether $id began" }
    }
    Assert-Same @(Read-Given $parts 'bench').Count 0 'the pictures shown'
}

Check 'a probe or a present bench that Windows will not start is BLOCKED with that reason, never a fault of the kit''s' {
    $probe = New-Probe $legsFixture
    foreach ($code in 4551, 1260, 225) {
        $refuse = { param($how) throw (New-Object System.ComponentModel.Win32Exception $code) }.GetNewClosure()
        $answers = With-Begin $refuse {
            Invoke-LabNodeLine 'K1' @{ Kit = $kitFolder; Parts = @{ playmap = $probe.Path; probe = $probe.Path; clips = $legsFixture }; Raw = (New-Raw); AnswerMs = 600; Say = { }; Read = { }; Power = $mains }
            (Invoke-LabPresentLines @('K3') (New-PresentRun (New-PresentParts 0)))['K3']
        } 'LabKit.Gate'
        foreach ($i in 0, 1) { Assert-Same "$($answers[$i]['result']): $($answers[$i]['reason'])" 'BLOCKED: Windows did not let the kit start one of its programs. The kit does not work around that.' "$(@('K1', 'K3')[$i]) at $code" }
    }
}

Check 'a PresentMon that is not the kit''s own, or that has a file beside it, is never started' {
    $parts = New-PresentParts
    $why = 'The PresentMon in this folder is not the one this kit was made with, so the kit did not start it.'
    $results = Invoke-LabPresentLines @('K3') (New-PresentRun $parts @{ Sha256 = (Get-LabPresentMon).Sha256 })
    Assert-Answer $results['K3'] 'NOT RUN' $why 'another program'
    [System.IO.File]::WriteAllText((Join-Path (Split-Path -Parent $parts['presentmon']) 'version.dll'), 'x')
    Assert-Answer (Invoke-LabPresentLines @('K3') (New-PresentRun $parts))['K3'] 'NOT RUN' $why 'a file beside it'
    Assert-Same (@(Read-Given $parts 'presentmon') + @(Read-Given $parts 'bench')).Count 0 'the programs started'
}

Check 'the picture is told the display''s place and a flash a second, and one whose display has gone, or that a battery or a show stops, is no answer' {
    $parts = New-PresentParts
    $results = Invoke-LabPresentLines @('K3') (New-PresentRun $parts)
    Assert-Answer $results['K3'] 'PASS' '' 'K3'
    Assert (@(Read-Given $parts 'bench')[0].StartsWith('--path gl --at -1920,0,1920,1080 --seconds 60 --flash 60 --hz 60 --out ')) "the picture was told $(@(Read-Given $parts 'bench')[0])"
    Assert-Same ($results['K3']['argv'][1..4] -join ' ') '--path gl --at -1920,0,1920,1080' 'the command that is kept'
    Assert-Same $results['K3']['argv'][-1] '<raw>/K3/bench.csv' 'its last word'
    Assert-Answer (Invoke-LabPresentLines @('K3') (New-PresentRun (New-PresentParts 0 -Exit 2)))['K3'] 'BLOCKED' 'The display you chose was no longer there, or another one has taken its place.' 'a display that has gone'
    Assert-Answer (Invoke-LabPresentLines @('K3') (New-PresentRun (New-PresentParts 0 -Exit 1)))['K3'] 'BLOCKED' 'One of the kit''s programs did not start or did not come to its end. The raw folder has what it said.' 'a picture that could not start'
    $parts = New-PresentParts 0
    $asks = @{ Count = 0 }
    $results = Invoke-LabPresentLines @('K3', 'L4') (New-PresentRun $parts @{ Power = { $asks.Count++; @{ read = $true; source = $(if ($asks.Count -gt 2) { 'battery' } else { 'mains' }) } } })
    $gone = 'This computer went onto its battery while this ran, so the kit stopped it.'
    Assert-Answer $results['K3'] 'BLOCKED' $gone 'K3 on the battery'
    Assert-Answer $results['L4'] 'NOT RUN' $gone 'L4 after it'
    $asks.Count = 0
    $there = @{ x = -1920; y = 0; width = 1920; height = 1080; hz = 59.94; mirrored = $false }
    $results = Invoke-LabPresentLines @('K3', 'L4') (New-PresentRun (New-PresentParts 0) @{ Displays = { $asks.Count++; @{ read = $true; items = @(if ($asks.Count -le 2) { $there }) } } })
    $gone = 'The display you chose was no longer there, or another one has taken its place.'
    Assert-Answer $results['K3'] 'BLOCKED' $gone 'K3 when its display is unplugged'
    Assert-Answer $results['L4'] 'NOT RUN' $gone 'L4 after it'
    $looks = @{ Count = 0 }
    $shown = New-Engine $disarmed
    $results = Invoke-LabPresentLines @('K3', 'L4') (New-PresentRun (New-PresentParts 0) @{ Read = { $looks.Count++; if ($looks.Count -gt 2) { $shown } } })
    Assert-Answer $results['K3'] 'BLOCKED' 'PlayMap was opened while this ran, so the kit stopped it.' 'K3 when PlayMap is opened'
    Assert-Answer $results['L4'] 'NOT RUN' 'PlayMap is open. Close it first.' 'L4 after it'
}

Check 'K5 watches the one open PlayMap by its number, starts no picture and asks it only whether a show runs; arming it ends the line and leaves PresentMon to end by itself' {
    $parts = New-PresentParts 0 -Ticks ([System.Diagnostics.Stopwatch]::Frequency / 10)
    $wire = New-Wire $disarmed
    $engine = New-Program 'PlayMap' $wire['Port'] 'engine'
    $run = New-PresentRun $parts @{ Read = { $engine }; Power = { throw 'K5 needs no mains power' } }
    $results = Invoke-LabPresentLines @('K5') $run
    Assert-Answer $results['K5'] 'PASS' '' 'K5'
    Assert (@(Read-Given $parts 'presentmon')[0].StartsWith("--process_id $($engine.Id) --session_name PlayMapLab-abc234 --output_file ")) 'it watches another program'
    Assert-Same @(Read-Given $parts 'bench').Count 0 'the pictures shown'
    foreach ($q in $wire['Asked']) { Assert-Same $q.Trim() '@labkit SHOW STATUS' 'what PlayMap was asked' }

    $looks = @{ Count = 0 }
    $other = New-Program 'PlayMap' $wire['Port'] 'engine'
    $shows = @{ Count = 0 }
    $stopped = @(@((New-Engine $armed), 'The kit could no longer be sure that no show runs (PlayMap), so it stopped this.'), @($other, 'PlayMap, or one of its outputs, was not open for the whole of it.'), @($null, 'PlayMap, or one of its outputs, was not open for the whole of it.'),
        @($engine, 'PlayMap, or one of its outputs, was not open for the whole of it.', 'a second output opens'))
    foreach ($case in $stopped) {
        $looks.Count = 0
        $shows.Count = 0
        $still = New-Object System.Collections.ArrayList
        $run = New-PresentRun $parts @{ Read = { $looks.Count++; if ($looks.Count -le 2) { $engine } else { $case[0] } }; Pictures = { param($id) $shows.Count++; if ($case.Count -gt 2 -and $shows.Count -gt 1) { 2 } else { 1 } } }
        try {
            $results = With-Begin { param($how) $p = Start-Process -FilePath $ownShell -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 60' -PassThru; [void] $still.Add($p); $p } { Invoke-LabPresentLines @('K5') $run }
            Assert-Answer $results['K5'] 'BLOCKED' $case[1] 'K5 when PlayMap changes'
            Assert (-not $still[0].HasExited) 'the kit ended PresentMon'
            Assert ("$($run.Said)" -match 'PresentMon still records\. The kit cannot stop it, because it runs as administrator\. It ends by itself in about \d+ seconds\.') "it was not said that it still records: $($run.Said)"
        }
        finally { foreach ($p in $still) { if (-not $p.HasExited) { $p.Kill(); [void] $p.WaitForExit(5000) } } }
    }
}

Check 'no yes, no display or a display that is not listed is NOT RUN and starts nothing' {
    $parts = New-PresentParts
    foreach ($case in @(@("present = 'no'; display = '1'", 'You did not say yes to it.'), @("present = 'yes'", 'You did not choose a display.'), @("present = 'yes'; display = '9'", 'You did not choose a display.'))) {
        $seams = Write-Seams 'two-gpus' ''
        [System.IO.File]::WriteAllText($seams, (Read-Text $seams).Replace('    AnswerMs = 600', "    AnswerMs = 600`n    Sha256 = '$(Get-LabHash $parts['presentmon'])'`n    Parts = @{ bench = '$($parts['bench'])'; presentmon = '$($parts['presentmon'])' }"))
        $place = New-Place
        $ran = Invoke-Command-Line @('-Seams', $seams, '-Out', $place, '-Answers', (Write-Answers "show = 'no'; $($case[0])"))
        Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
        $lines = (Read-Manifest @(Get-ChildItem -LiteralPath $place)[0].FullName).lines
        foreach ($id in 'K3', 'L4') { $l = @($lines | Where-Object { $_.id -eq $id })[0]; Assert-Same "$($l.result): $($l.reason)" "NOT RUN: $($case[1])" "$id with $($case[0])" }
    }
    Assert-Same (@(Read-Given $parts 'presentmon') + @(Read-Given $parts 'bench')).Count 0 'the programs started'
}

# A made-up built kit, whole: every file by its name, a program's settings as a publish with its own .NET writes them, and a PresentMon
# whose hash is <Sha256>. <Break> spoils it.
function New-Built([scriptblock] $Break) {
    $kit = Join-Path $temp ('kit-' + [Guid]::NewGuid().ToString('N'))
    $put = { param($place, $text) $at = [System.IO.Path]::Combine([string[]] (@($kit) + $place.Split('/'))); [void] [System.IO.Directory]::CreateDirectory((Split-Path -Parent $at)); [System.IO.File]::WriteAllText($at, $text) }
    foreach ($n in @(Get-LabScripts) + 'KIT.md', 'kit.psd1', 'THIRD-PARTY-NOTICES.md', 'SHA256SUMS', 'app/PlayMap/THIRD-PARTY-NOTICES.md', 'app/PlayMap/ffmpeg/LICENSE.txt', 'app/PlayMap/ffmpeg/GPL-3.0.txt',
        'app/PlayMap/ffmpeg/avcodec-63.dll', 'app/PlayMap/ffmpeg/avformat-63.dll', 'app/PlayMap/ffmpeg/swresample-7.dll', 'app/presentmon/PresentMon.exe', 'app/presentmon/LICENSE.txt') { & $put $n 'x' }
    & $put 'app/PlayMap/ffmpeg/avutil-61.dll' 'MZ --enable-version3 --disable-static'
    foreach ($k in 0..3) { & $put "app/clips/clip$k.mov" "$k" }
    foreach ($of in @(@('app/PlayMap', 'PlayMap'), @('app/probe', 'PlayMap.PriorityProbe'), @('app/bench', 'PlayMap.Bench.Present'))) {
        foreach ($n in "$($of[1]).exe", "$($of[1]).dll", 'hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll', 'createdump.exe') { & $put "$($of[0])/$n" 'x' }
        & $put "$($of[0])/$($of[1]).runtimeconfig.json" '{ "runtimeOptions": { "tfm": "net10.0", "includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "10.0.1" } ] } }'
    }
    if ($Break) { & $Break $put $kit }
    return @(Test-LabBuilt $kit '2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881') -join '; '
}

Check 'a built kit has its files and no others: no Mesa, no GPL FFmpeg under any name, the pinned PresentMon alone in its folder, and no program that needs an installed .NET' {
    Assert-Same (New-Built $null) '' 'a whole kit'
    $needs = '{ "runtimeOptions": { "tfm": "net10.0", "framework": { "name": "Microsoft.NETCore.App", "version": "10.0.0" } } }'
    foreach ($case in @(
            @({ param($put) & $put 'app/PlayMap/opengl32.dll' 'x' }, 'app/PlayMap/opengl32.dll must not be in the kit'),
            @({ param($put) & $put 'app/bench/libgallium_wgl.dll' 'x' }, 'app/bench/libgallium_wgl.dll must not be in the kit'),
            @({ param($put) & $put 'app/PlayMap/ffmpeg/ffmpeg.exe' 'x' }, 'app/PlayMap/ffmpeg/ffmpeg.exe is not one of the kit''s programs'),
            @({ param($put) & $put 'app/clips/make.exe' 'x' }, 'app/clips/make.exe is not one of the kit''s programs; app/clips has ''clip0.mov clip1.mov clip2.mov clip3.mov make.exe'', not the four clips'),
            @({ param($put) & $put 'app/PlayMap/ffmpeg/avutil-61.dll' 'MZ --enable-gpl --enable-version3' }, 'app/PlayMap/ffmpeg is not an LGPL build'),
            @({ param($put) & $put 'app/presentmon/PresentMon.exe' 'y' }, 'app/presentmon/PresentMon.exe is not the pinned PresentMon'),
            @({ param($put) & $put 'app/presentmon/version.dll' 'x' }, 'app/presentmon has ''LICENSE.txt PresentMon.exe version.dll'', not PresentMon.exe and its LICENSE.txt alone'),
            @({ param($put) & $put 'app/probe/PlayMap.PriorityProbe.runtimeconfig.json' $needs }.GetNewClosure(), 'PlayMap.PriorityProbe needs an installed .NET'),
            @({ param($put, $kit) Remove-Item -LiteralPath ([System.IO.Path]::Combine($kit, 'app', 'bench', 'coreclr.dll')) }, 'app/bench/coreclr.dll is not there'),
            @({ param($put, $kit) Remove-Item -LiteralPath (Join-Path $kit 'LabKit.Native.cs') }, 'LabKit.Native.cs is not there'),
            @({ param($put) & $put 'results/lab-20270101-abc234/manifest.json' 'x' }, 'results is not one of the kit''s files'))) {
        Assert-Same (New-Built $case[0]) $case[1] 'what is wrong with it'
    }
    # Each module that the command loads, and the C# the modules read, is in the folder.
    $command = Read-Text (Join-Path $here 'lab-kit.ps1')
    $loads = [regex]::Match($command, "foreach \(\`$module in ([^)]+)\) \{ Import-Module").Groups[1].Value -split ', ' | ForEach-Object { "$($_.Trim("'")).psm1" }
    Assert ($loads.Count -ge 5) 'the modules the command loads were not found'
    foreach ($n in $loads) { Assert (@(Get-LabScripts) -ccontains $n) "$n is loaded and not carried" }
    foreach ($n in Get-LabScripts) { Assert (Test-Path -LiteralPath (Join-Path $here $n)) "$n is carried and not here" }
}

Check 'the build keeps the PresentMon it fetched by its hash, and asks again for one that did not come' {
    $pin = Get-LabPresentMon
    Assert ((Read-Text ([System.IO.Path]::Combine($checkout, '.github', 'workflows', 'build.yml'))).Contains("key: presentmon-$($pin.Sha256)")) 'the job''s cache of PresentMon has not its hash'
    $asked = @{ Count = 0 }
    Invoke-LabTries { $asked.Count++; if ($asked.Count -lt 3) { throw 'reset' } } 3 0
    Assert-Same $asked.Count 3 'the asks until it came'
    $asked.Count = 0
    Assert-Same (Get-Refusal { Invoke-LabTries { $asked.Count++; throw 'reset' } 3 0 }) 'reset' 'one that never comes'
    Assert-Same $asked.Count 3 'the asks for it'
}

Check 'the Windows job''s script ends with 0 of its own when everything held, not with the 2 the bench gives a display that is not there' {
    # The job's shell hands on the last program's exit, whichever program that was.
    $errors = $null; $tokens = $null
    $tree = [System.Management.Automation.Language.Parser]::ParseInput((Read-Text (Join-Path $here 'run-in-ci.ps1')), [ref] $tokens, [ref] $errors)
    Assert-Same "$(@($tree.EndBlock.Statements)[-1])" 'exit 0' 'its last statement'
}

Check 'where there is no graphics card a whole run answers nothing: a line that says it passed, or that something started, is found' {
    $seams = Write-Seams 'no-gpu' ''
    $place = New-Place
    $ran = Invoke-Command-Line @('-Seams', $seams, '-Out', $place, '-Answers', (Write-Answers "show = 'no'; load = 'yes'; present = 'yes'; display = '1'; watch = 'yes'"))
    Assert-Same $ran.Code 0 "the exit ($($ran.Said) $($ran.Fault))"
    $folder = @(Get-ChildItem -LiteralPath $place)[0].FullName
    Assert-Same (@(Test-LabNoCard $folder $table) -join '; ') '' 'an honest run'
    $file = Join-Path $folder 'manifest.json'
    $whole = [System.IO.File]::ReadAllText($file)
    foreach ($case in @(@('NOT RUN', 'PASS', 'K1 says PASS on a computer with no graphics card'), @('NOT RUN', 'BLOCKED', 'K1 says BLOCKED on a computer with no graphics card'),
            @('This computer has no graphics card the kit can measure.', 'It needs mains power.', 'K1 says ''It needs mains power.'', not that there is no graphics card'))) {
        $at = $whole.IndexOf($case[0], $whole.IndexOf('"id": "K1"', [StringComparison]::Ordinal), [StringComparison]::Ordinal)
        [System.IO.File]::WriteAllText($file, $whole.Remove($at, $case[0].Length).Insert($at, $case[1]))
        Assert-Same (@(Test-LabNoCard $folder $table) -join '; ') $case[2] "K1 as $($case[1])"
    }
    [System.IO.File]::WriteAllText($file, $whole)
    [void] (New-Item -ItemType Directory -Path "$folder-raw-DO-NOT-COMMIT")
    Assert-Same (@(Test-LabNoCard $folder $table) -join '; ') 'a program was started: there is a raw folder' 'a program that ran'
}

Check 'the bench''s flash holds only where its pace was seen: a bench that failed, drew nothing or flashed once does not pass for one that is slow enough' {
    $file = Join-Path $temp 'flash.csv'
    foreach ($case in @(@(0, 60, 360, ''), @(1, 60, 360, 'the present bench ended with 1, not 0'), @(0, 60, 0, 'the present bench flashed 0 times in 0 frames, so its pace was not seen'),
            @(0, 60, 50, 'the present bench flashed 1 times in 50 frames, so its pace was not seen'), @(0, 20, 360, 'the present bench flashed twice in half a second'))) {
        $lines = @("# PlayMap bench r3-present; QPC frequency $frequency Hz; display 1; flash 1 in 60; 6 s per path; WARP", 'path,frame,white,before_qpc,after_qpc,present_count,present_refresh,sync_refresh,sync_qpc,answer')
        $lines += @(for ($i = 0; $i -lt $case[2]; $i++) { "d3d12,$i,$(if ($i % $case[1]) { 0 } else { 1 }),$([long] ($i * $frequency / 60)),0,0,0,0,0,queued" })
        [System.IO.File]::WriteAllLines($file, [string[]] $lines)
        Assert-Same (Read-LabFlash $file $case[0]).Why $case[3] "exit $($case[0]), $($case[2]) frames, one white in $($case[1])"
    }
    Assert-Same (Read-LabFlash (Join-Path $temp 'no-such.csv') 0).Why 'the present bench flashed 0 times in 0 frames, so its pace was not seen' 'no record'
}

Check 'a fault of the kit keeps nobody from the exe: every step of the Windows job that runs the kit''s scripts stands after its upload, and has a time' {
    $job = [regex]::Match((Read-Text ([System.IO.Path]::Combine($checkout, '.github', 'workflows', 'build.yml'))), '(?ms)^  windows:\n.*?(?=^  [a-z0-9-]+:\n)').Value
    $steps = @($job -split '(?m)^      - (?=name: |uses: )')
    $ours = @(for ($i = 0; $i -lt $steps.Count; $i++) { if ($steps[$i] -match '(?m)^[^#\n]*tools[\\/]lab-kit[\\/]') { $i } })
    $exe = @(for ($i = 0; $i -lt $steps.Count; $i++) { if ($steps[$i].StartsWith("name: Upload the exe`n")) { $i } })
    Assert-Same "$($exe.Count) $($ours.Count)" '1 3' 'the steps'
    foreach ($i in $ours) {
        $name = ($steps[$i] -split "`n")[0]
        Assert ($i -gt $exe[0]) "'$name' stands before the exe is uploaded"
        Assert ($steps[$i] -match '(?m)^        timeout-minutes: \d+$') "'$name' has no time"
    }
}

OnWindows 'this Windows computer''s own readings: each one asked for is read as its type, or is said as not read' {
    $h = ConvertTo-LabHardware (Read-LabHardware)
    foreach ($name in @($h.Keys)) { Write-Host "       ${name}: $(if ($h[$name]['read']) { ConvertTo-LabJson $h[$name] } else { 'not read' })".Replace("`n", '') }
    Assert-Same (Read-LabPictures $PID) 0 'the windows of an output that this program has'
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
