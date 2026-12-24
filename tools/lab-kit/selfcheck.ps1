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
$table = Read-LabLines (Join-Path $here 'lines.psd1')

if ($Folder) {
    $faults = @(Test-LabEvidence $Folder $table (Get-LabOwnNames))
    foreach ($f in $faults) { Write-Host "FAULT  $f" }
    if ($faults.Count -eq 0) { Write-Host 'the folder holds' ; exit 0 }
    exit 1
}

$script:held = 0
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
function Assert($Held, [string] $Words) { if (-not $Held) { throw $Words } }
function Assert-Same($Is, $Should, [string] $What) { if ("$Is" -cne "$Should") { throw "$What is '$Is', not '$Should'" } }
function Get-Refusal([scriptblock] $Body) { try { [void] (& $Body) } catch { return $_.Exception.Message } return '' }
function Read-Text([string] $Path) { return [System.IO.File]::ReadAllText($Path).Replace("`r`n", "`n") }
$script:places = 0
function New-Place { $script:places++; return Join-Path $temp "place-$($script:places)" }

try {

# ------------------------------------------------------------------------------------------------------------ the scripts and the table

Check 'every script and table is plain ASCII (Windows PowerShell reads a file without a mark in the machine''s own code page)' {
    $files = @(Get-ChildItem -LiteralPath $here -Recurse -File | Where-Object { '.ps1', '.psm1', '.psd1', '.cmd' -contains $_.Extension })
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

}
finally { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host ''
if ($script:broken.Count -gt 0) { Write-Host "$($script:broken.Count) of $($script:held + $script:broken.Count) checks did not hold (PowerShell $($PSVersionTable.PSVersion))"; exit 1 }
Write-Host "$($script:held) checks held (PowerShell $($PSVersionTable.PSVersion))"
exit 0
