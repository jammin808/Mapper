# The lab kit: one command that measures what PlayMap costs this Windows computer and writes one folder a person reads and commits.
#   lab-kit.cmd                       asks, measures, writes the folder (double-click it, or type it)
#   lab-kit.cmd -List                 shows this computer and what the kit can measure on it, and writes nothing
#   lab-kit.cmd -Answers <file>       takes its answers from a .psd1 file (show, load, present, display, watch); one it does not hold is a no
#   lab-kit.cmd -Out <folder>         puts the results there, not in the results folder beside this file
# Exits 0 when it finished, 2 when it stopped before it measured (a show, no answer, a second kit, a word or a file it cannot read) and
# 3 on a fault of its own.
#
# It installs nothing, changes no setting of this computer, never commits, uploads or sends, and ends only programs it started.
[CmdletBinding(PositionalBinding = $false)]
param([switch] $List, [string] $Answers = '', [string] $Out = '', [string] $Seams = '', [Parameter(ValueFromRemainingArguments = $true)] $Unknown)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Say([string] $Text = '') { Write-Host $Text }

if ("$($ExecutionContext.SessionState.LanguageMode)" -ne 'FullLanguage') {
    Say 'Windows runs scripts from this folder in a limited way (Smart App Control or a rule of your company). The kit cannot work like that,'
    Say 'and it does not work around it. Nothing was started.'
    exit 3
}

$kit = $PSScriptRoot
$seam = $null
$given = $null

# A person's answer, or the file's. No answer is no answer: only the word asked for goes on.
function Read-Answer([string] $Name, [string] $Question) {
    if ($null -ne $given) {
        $answer = if ($given.ContainsKey($Name)) { [string] $given[$Name] } else { '' }
        Say "$Question $answer   (from the answers file)"
        return $answer.Trim().ToLowerInvariant()
    }
    try { return ([string] (Read-Host $Question)).Trim().ToLowerInvariant() }
    catch [System.Management.Automation.PSInvalidOperationException] { Say 'There is nobody here to answer.'; return '' }
}

# What each group does to the computer, said before its question.
$groups = [ordered]@{
    load    = @('These measure the processor. For part of the time every processor is kept busy, and the computer will feel stuck. That passes.'
        'A PlayMap of the kit''s own runs with no window. For these minutes other PlayMaps on this network may list "Priority probe node".'
        'Leave the show network first if you can. If Windows Firewall asks, Cancel is fine.'
        'In K2 PlayMap''s own window opens in front eight times. The kit asks you then to leave the mouse and the keyboard alone.'
        'Closing this window stops everything the kit started.')
    present = @('A whole display goes black and flashes white once a second, for a minute each time. You choose which display.'
        'Anyone sensitive to flashing should look away. Tell anyone else who can see that display.'
        'PresentMon, a measuring program made by Intel, records how the picture gets to the display. It is in this folder.'
        'Windows asks once whether it may run as administrator. Say no there and nothing flashes.')
    watch   = @('This only watches the PlayMap you have open. It sends it nothing but the question whether a show runs.'
        'PresentMon, a measuring program made by Intel, records how its picture gets to the displays. It is in this folder.'
        'Windows asks once whether it may run as administrator. Say no there and nothing is recorded.')
}

function Show-Hardware($H) {
    $said = { param($r, $say) if ($r['read']) { & $say $r } else { 'not read' } }
    Say 'This computer'
    Say "  Windows:    $(& $said $H['windows'] { param($r) "$($r['edition']) $($r['release']), build $($r['build'])" })"
    Say "  Processor:  $(& $said $H['cpu'] { param($r) "$($r['name']), $($r['threads']) threads" })"
    Say "  Memory:     $(& $said $H['memory'] { param($r) "$(Format-LabCell $r['gigabytes']) GB" })"
    $gpus = & $said $H['adapters'] { param($r) $g = @($r['items'] | Where-Object { $_['kind'] -eq 'gpu' } | ForEach-Object { $_['name'] }); if ($g.Count) { $g -join ', ' } else { 'none the kit can measure' } }
    Say "  Graphics:   $gpus"
    $shown = & $said $H['displays'] { param($r) $d = @($r['items'] | ForEach-Object { "$($_['width']) x $($_['height'])$(if ($_['mirrored']) { ' (mirrored)' })" }); if ($d.Count) { $d -join ', ' } else { 'none' } }
    Say "  Displays:   $shown"
    Say "  Power:      $(& $said $H['power'] { param($r) $r['source'] })"
    if ($H['pending_restart']['read'] -and @($H['pending_restart']['items']).Count) { Say '  Windows is waiting for a restart. Figures taken before it can differ.' }
    Say
}

function Show-Refused($Gate) {
    Say
    Say 'The kit stops here:'
    foreach ($r in $Gate.Reasons) { Say "  $r" }
    Say 'When no show or rehearsal runs, close it and start the kit again. Nothing was started and nothing was written.'
}

# ------------------------------------------------------------------------------------------------------------------- the run

function Invoke-Kit {
    if (-not (Enter-LabRun)) {
        Say 'The lab kit is already running on this computer. Two at once would measure each other.'
        Say 'Go on in its window, or close that window and start the kit again. Nothing was started and nothing was written.'
        return 2
    }
    $table = Read-LabLines (Join-Path $kit 'lines.psd1')
    $started = [DateTime]::UtcNow

    Say 'PlayMap lab kit'
    Say
    Say 'It measures what PlayMap costs this computer and writes the figures to a folder here. This is what will happen:'
    Say '  1. It asks you, and any PlayMap, Patterns or Stagewatch that is open, whether a show runs. If one does, it stops.'
    Say '  2. It reads what this computer is: Windows, processor, memory, graphics, displays, power. No name and no serial number.'
    Say '  3. It lists what it can measure and how long each takes. Nothing is measured until you say yes.'
    Say 'It installs nothing, changes no setting, restarts nothing and sends nothing anywhere.'
    Say 'It does not know other makers'' show programs (Resolume, PowerPoint, vMix). Never run a show with the PlayMap in this folder.'
    Say
    if ((Read-Answer 'show' 'Is this computer on a show or a rehearsal now? Type yes or no:') -cne 'no') {
        Say 'The kit goes on only after a typed "no". Nothing was started and nothing was written.'
        return 2
    }

    $gate = Get-LabGate $readPrograms $kit $answerMs
    if ($gate.Verdict -eq 'refused') { Show-Refused $gate; return 2 }

    $raw = if ($seam) { $seam.Hardware } else { Read-LabHardware }
    $hardware = ConvertTo-LabHardware $raw
    $parts = Get-LabParts $kit
    $programs = @(Get-LabPrograms $parts)
    if ($seam -and $seam.ContainsKey('Parts')) { foreach ($name in $seam.Parts.Keys) { $parts[$name] = $seam.Parts[$name] } }
    Say
    Show-Hardware $hardware

    $plan = Get-LabPlan $table $hardware $gate $parts
    Say 'What it can measure here'
    $minutes = 0
    foreach ($p in $plan) {
        if ($p.Reason) { continue }
        Say "  $($p.Line.Id.PadRight(4)) will run, about $($p.Line.Minutes) minutes. $($p.Line.Question)"
        $minutes += $p.Line.Minutes
    }
    if ($minutes -eq 0) { Say '  Nothing.' }
    Say 'What it will not run here, and why'
    foreach ($p in $plan) { if ($p.Reason) { Say "  $($p.Line.Id.PadRight(4)) NOT RUN. $($p.Reason)" } }
    Say
    if ($minutes) { Say "In all about $minutes minutes." }
    if ($List) { Say 'That is the list. Nothing was started and nothing was written.'; return 0 }

    # One question for each group that has a line to run, and for the pictures which display they go on.
    $shown = $null
    foreach ($group in $groups.Keys) {
        $lines = @($plan | Where-Object { -not $_.Reason -and $_.Line.Group -eq $group })
        if ($lines.Count -eq 0) { continue }
        Say
        foreach ($text in $groups[$group]) { Say $text }
        $about = 0
        foreach ($p in $lines) { $about += $p.Line.Minutes }
        if ((Read-Answer $group "Run $(@($lines | ForEach-Object { $_.Line.Id }) -join ' and ') now, about $about minutes? Type yes or no:") -cne 'yes') {
            foreach ($p in $lines) { $p.Reason = New-LabReason 'not-agreed' }
        }
        elseif ($group -eq 'present') {
            $choices = @(Get-LabChoices $hardware['displays'])
            if ($choices.Count) {
                Say 'On which display?'
                for ($i = 0; $i -lt $choices.Count; $i++) { Say "  $($i + 1)  $(Format-LabDisplay $choices[$i] $hardware['displays']['items'])" }
                Say 'These numbers are this list''s own, not the ones Windows shows with Identify. The first on a side is the one nearest the main display'
                Say 'in Windows'' display settings.'
                $shown = Select-LabDisplay $choices (Read-Answer 'display' "Type its number (1$(if ($choices.Count -gt 1) { " to $($choices.Count)" })). Anything else leaves this out:")
            }
            if ($null -eq $shown) {
                $code = if ($choices.Count) { 'no-display-chosen' } elseif ($hardware['displays']['read']) { 'no-display' } else { 'displays-not-read' }
                foreach ($p in $lines) { $p.Reason = New-LabReason $code }
            }
        }
    }

    $place = if ($Out) { [System.IO.Path]::GetFullPath([System.IO.Path]::Combine((Get-Location).ProviderPath, $Out)) } else { Join-Path $kit 'results' }
    $run = New-LabRunName $started
    $folder = Join-Path $place $run
    $rawFolder = "$folder-raw-DO-NOT-COMMIT"
    [void] (New-Item -ItemType Directory -Path $rawFolder -Force)

    $together = @{}
    $results = foreach ($p in $plan) {
        $line = $p.Line
        if ($together.ContainsKey($line.Id)) { , $together[$line.Id]; continue }
        $why = $p.Reason
        if (-not $why) {
            # What was so when the plan was made can have changed since: the gate and the power are read again before each line.
            $gate = Get-LabGate $readPrograms $kit $answerMs
            if (-not $seam) { $hardware['power'] = Read-LabPower }
            $why = if ($gate.Verdict -eq 'refused') { $gate.Reasons[0] } else { Test-LabNeeds $line $hardware $gate $parts }
        }
        if ($why) { , (New-LabResult $line.Id 'NOT RUN' $why); continue }
        $began = [DateTime]::UtcNow
        $context = @{ Kit = $kit; Parts = $parts; Raw = $rawFolder; Read = $readPrograms; AnswerMs = $answerMs; Say = { param($text) Say $text }
            Power = $(if ($seam) { { $hardware['power'] } } else { { Read-LabPower } }) }
        Say
        Say "$($line.Id) $($line.Question)"
        if ('present', 'watch' -contains $line.Group) {
            # The lines PresentMon records go together, so that Windows asks for it once.
            $ids = @($plan | Where-Object { -not $_.Reason -and $_.Line.Group -eq $line.Group } | ForEach-Object { $_.Line.Id })
            foreach ($other in @($plan | Where-Object { $ids -contains $_.Line.Id -and $_.Line.Id -ne $line.Id })) { Say "$($other.Line.Id) $($other.Line.Question)" }
            $context['Name'] = $run
            $context['Hags'] = $hardware['hags']
            $context['Display'] = $shown
            $context['Displays'] = if ($seam) { { $hardware['displays'] } } else { { Read-LabDisplays } }
            $context['Pictures'] = if ($seam) { { param($id) 1 } } else { { param($id) Read-LabPictures $id } }
            $context['Plain'] = ($null -ne $seam)
            $context['Sha256'] = if ($seam -and $seam.ContainsKey('Sha256')) { $seam.Sha256 } else { (Get-LabPresentMon).Sha256 }
            $together = Invoke-LabPresentLines $ids $context
            foreach ($id in $ids) { Say "$id $($together[$id]['result'])$(if ($together[$id]['reason']) { ". $($together[$id]['reason'])" })" }
            , $together[$line.Id]
            continue
        }
        $own = Join-Path $rawFolder $line.Id
        $context['Raw'] = $own
        if ($line.Id -eq 'K2') {
            Say '  PlayMap''s window opens in front for each reading and closes after it. Leave the mouse and the keyboard alone until K2 is finished.'
            Say '  If its window opens behind another one, click on it once.'
        }
        # A line that breaks, however it breaks, is this line's own row, and the lines before it keep theirs.
        try {
            [void] (New-Item -ItemType Directory -Path $own)
            $answer = Invoke-LabNodeLine $line.Id $context
        }
        catch {
            Write-LabRawFault $rawFolder $_
            $answer = New-LabResult $line.Id 'BLOCKED' (New-LabReason 'own-fault')
            $answer['started_utc'] = Format-LabUtc $began
            $answer['ended_utc'] = Format-LabUtc ([DateTime]::UtcNow)
        }
        Say "$($line.Id) $($answer['result'])$(if ($answer['reason']) { ". $($answer['reason'])" })"
        , $answer
    }

    $about = @{ version = 'from a checkout'; commit = 'not said' }
    $build = Join-Path $kit 'kit.psd1'
    if (Test-Path -LiteralPath $build) { $said = Import-PowerShellDataFile -LiteralPath $build; $about = @{ version = $said.Version; commit = $said.Commit } }
    $hardware['programs'] = $programs
    $record = @{ version = $about.version; commit = $about.commit; run = $run; practice = ($null -ne $seam); answered_by = $(if ($null -ne $given) { 'a file' } else { 'a person' })
        started_utc = (Format-LabUtc $started); ended_utc = (Format-LabUtc ([DateTime]::UtcNow)) }
    $faults = @(Save-LabEvidence $folder $table $record $hardware @($results) (Get-LabOwnNames))
    Say
    if ($faults.Count) {
        Say 'The results were not kept: the check of the finished folder found something that must not be in it.'
        foreach ($f in $faults) { Say "  $f" }
        Say "What was measured is still in $rawFolder. Do not commit that folder."
        return 3
    }
    foreach ($r in $results) { if ($r['started_utc']) { Say "  $($r['id'].PadRight(4)) $($r['result'])$(if ($r['reason']) { ". $($r['reason'])" })" } }
    Say "Finished. The results are in $folder"
    Say 'Read every file in it before you commit it: the repository is public. The kit has sent nothing anywhere.'
    if (@(Get-ChildItem -LiteralPath $rawFolder).Count -eq 0) { Remove-Item -LiteralPath $rawFolder }
    else { Say "The programs' own files are in $rawFolder. Never commit that folder. You can delete it." }
    return 0
}

if ($null -ne $Unknown) {
    Say "The kit does not know '$(@($Unknown) -join ' ')'. After lab-kit.cmd it takes -List, -Answers <file> and -Out <folder>. Nothing was started."
    exit 2
}
if ($Answers) {
    try { $given = Import-PowerShellDataFile -LiteralPath $Answers }
    catch {
        Say "The answers file could not be read: $($_.Exception.Message)"
        Say 'Nothing was started and nothing was written.'
        exit 2
    }
}

try {
    $kit = (Get-Item -LiteralPath $PSScriptRoot).FullName
    foreach ($module in 'LabKit', 'LabKit.Gate', 'LabKit.Hardware', 'LabKit.Node', 'LabKit.Present') { Import-Module (Join-Path $kit "$module.psm1") -Force }

    # What a test hands in for this computer's own readings: the hardware as Windows would give it and the open programs. A run with them is
    # marked practice in every file it writes, and is evidence of nothing.
    if ($Seams) { $seam = Import-PowerShellDataFile -LiteralPath $Seams }
    $readPrograms = if ($seam) { { $seam.Programs } } else { { Read-LabPrograms $kit } }
    $answerMs = if ($seam -and $seam.ContainsKey('AnswerMs')) { $seam.AnswerMs } else { 5000 }
    $code = Invoke-Kit
}
catch {
    Say
    Say "The kit met a fault of its own and stopped: $($_.Exception.Message)"
    Say "$(@($_.ScriptStackTrace -split "`n")[0])"
    $code = 3
}
finally { if (Get-Command Stop-LabPrograms -ErrorAction SilentlyContinue) { Stop-LabPrograms } }
exit $code
