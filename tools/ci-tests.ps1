#!/usr/bin/env pwsh
# The Windows jobs' test runs (.github/workflows/build.yml), each dotnet test under a deadline the step outlives. Two uses, one each:
#   -Suites       every test project (tests/*/*.csproj) but its Backend=D3D12 tests, one after another, each under its deadline;
#                 a project that ends inside it is judged as before (its exit code, its results file), the failed tests listed from
#                 the results at the end; one that runs out is listed '<name>(deadline)' after its process tree is printed and stopped.
#                 With -Of <job>, the projects that job runs and no other's: the Engine suite is the windows-engine job's, every
#                 other project the windows job's ($SuiteJobs below, the one place it is said).
#   -HangProof    the hang guard's proof, run only when the workflow is dispatched with the hangproof input: tools/hang-probe's one test,
#                 which never ends, under the blame collector (a one-minute hang timeout, a mini dump) twice, once with
#                 VSTEST_DUMP_FORCENETDUMP=1 as the windows job sets it and once without, each under a deadline of its own; for each leg,
#                 whether blame ended the host and when, the hang dumps written and their sizes, and whether the pinned dotnet-dump
#                 reads the test's managed stack from them, each dump said once (blame's copy beside the results names it twice).
#   -NodeHostAB   the node host measurement, run only when the workflow is dispatched with the nodehostab input: NodeHostTests' PING
#                 test alone (on the Engine tests' Release build, with Mesa beside their host and dotnet.exe and the scheduling probe
#                 on, as the nodehostab job prepares them), three times, each leg with the machine sampler running and its files in a folder of its own
#                 under tests/TestResults/nodehostab: A with the child drawing the default project's 1080p output, its home at
#                 process class high (a node drawing in software claims NORMAL by default), B the same with the child's home at process class normal, C as the suite runs it (the output not enabled);
#                 each held 5 s after it is seen up. Per leg, the child's priority
#                 class, renderer, first output enabled (the leg's project, from STATE), processors used over the hold, the probe's
#                 largest gap and beat gap in the hold and from the child's up stamp to the kill, the child's up to the test's seeing
#                 it, the sampler's longest sample, and the test host's own priority class as it started the child and before the
#                 kill, in the log and the summary. The readings are never a pass mark: it fails only
#                 when a leg's test failed for another reason than a wait the starvation ran out, ran past its deadline, wrote no
#                 files, or ran on another project than its leg's (STATE's first output enabled in A and B, not enabled in C).
#   -PriorityCost the priority cost's measurement, run only when the workflow is dispatched with the prioritycost input: tools/priority-probe
#                 built from a copy outside the checkout (as -HangProof builds its probe) with no build server (MSBuild's node reuse off,
#                 the shared compiler off), then any build server left shut down and every MSBuild, VBCSCompiler and dotnet process still
#                 alive recorded by name and pid; a quiet start (the machine's processor time under half a logical processor for 5 samples
#                 in a row, from the sampler's own counter, waited for at most 90 s, the bound never a failure); its frame's work
#                 calibrated once on the quiet runner (and the runner's scheduler read: Win32PrioritySeparation, the timer's resolution,
#                 the processors' layout), then the legs of the probe's own order (its `order` mode gives each place, leg and folder;
#                 Legs.Order is the one place it is written, and this script never repeats it), the warm-up first, one after another,
#                 each a process of the probe's own, one machine sampler running over them all from before the first (here listing every
#                 process each sample, not only the named ones, its rows cut to each leg by time in the reader), and its files in a folder of its own, by its place, under tests/TestResults/prioritycost: a victim (a
#                 desk's kind of work at Normal, set by its own hand) alone, beside a burner whose class the product's own platform
#                 claims, HIGH or NORMAL, on every logical processor, on the logical processors less one and pinned to every core but one,
#                 HIGH on every logical processor beside a victim left at the runner's own class, and the victim's own loops claiming
#                 HIGH or NORMAL beside a NORMAL burner on every logical processor (what HIGH buys), the burner HIGH pinned to the
#                 logical processors less one, and PlayMap's own node (tools/PlayMap.Node, built here with no build server, Mesa beside
#                 its exe) playing the job's HAP clips (made here by the pinned FFmpeg's hap encoder before the legs, never downloaded)
#                 at its process class HIGH or NORMAL (its own claim, or its own MACHINE SET PROCESS where it claims another), on a home its first start fills
#                 with its own defaults, beside the victim alone and beside a NORMAL burner on every logical
#                 processor; then the probe's reader makes the tables, in the log and the summary. The legs run inside a budget (34
#                 minutes, each leg 4 at most), so the job stays inside its 50; a leg the budget cannot hold is not started and is said.
#                 Whether the system's own kernel trace tools (wpr, logman, xperf) are on the runner is read and said, never used. A
#                 reading is never a pass mark: it fails only when a leg wrote no files, a process did not start or did not read back
#                 the class it was told, a node did not get to work, a leg ran past its deadline, or the budget left a leg unrun; a
#                 burner that burned only after its leg's window is a named outcome, warned and never counted.
#   -Sample <csv> -Parent <pid> -Counters <a|b> [-EveryProcess <csv>]
#                 the machine sampler -Suites starts as a process of its own (never run by hand): one row a second of the named
#                 performance counters to <csv> until its parent is gone or 75 minutes have passed; with -EveryProcess (the
#                 prioritycost job's alone) also one row per process per sample to that second file, the sampler then claiming High by
#                 its own hand and its loop's thread the highest thread priority. A measurement, never a gate.
# Dot-sourced with none of them (tools/ci-d3d12.ps1's leg), it only defines Invoke-DotnetTest and the deadlines.
# A process tree is printed by process id, parent id, name and start time, never by command line: the suites start node with a phone
# page's join ticket among its arguments (tests/PlayMap.Net.Tests/Phone/PageTests.cs, tests/PlayMap.Engine.Tests/Phone/PhoneScanE2ETests.cs).
# The suites run the Release build the job made. Dot-sourced, this script sets no variable its caller names but $Suites,
# $Of, $HangProof, $NodeHostAB, $PriorityCost, $Sample, $Parent, $Counters and $EveryProcess (its own parameters), $TestConfiguration,
# $MachineCounters, $SuiteJobs, $SuitesElsewhere and the two deadline variables.
param(
    [switch] $Suites,
    [string] $Of,
    [switch] $HangProof,
    [switch] $NodeHostAB,
    [switch] $PriorityCost,
    [string] $Sample,
    [int] $Parent,
    [string] $Counters,
    [string] $EveryProcess
)
$ErrorActionPreference = 'Stop'
# A native command's exit code is read on its own line, never thrown, whatever the runner's PowerShell defaults to.
$PSNativeCommandUseErrorActionPreference = $false
$TestConfiguration = 'Release'
$ProgressPreference = 'SilentlyContinue'
Set-StrictMode -Version Latest

# Each project's deadline: three times its longest normal run on windows-2025 (runs 478 and 479's second attempt: App 1 min 46 s at
# most; Core, Render and Net under 1 min 35 s; the rest under 30 s), rounded up to five minutes, and never under the floor: the blame
# collector's 5-minute hang timeout, then 5 minutes for its dump and the host's end, so blame always has its turn first. A project
# named nowhere here has the floor. Engine has twice its longest and a little over (runs 551 to 560: 20 min 17 s to 28 min 57 s; run
# 555, on a slower runner, was still at work at 30 min): blame ends a test that hangs long before, so this is for what blame cannot end.
$TestDeadlineFloor = [TimeSpan]::FromMinutes(10)
$TestDeadlines = @{
    'PlayMap.Engine.Tests' = [TimeSpan]::FromMinutes(60)
}

# The job that runs a project's suite where it is not $SuitesElsewhere, by name: a project nobody names here is $SuitesElsewhere's, so a
# new one is run without a word added. Each job of the workflow that runs suites asks for its own (-Suites -Of <job>).
$SuitesElsewhere = 'windows'
$SuiteJobs = @{
    'PlayMap.Engine.Tests' = 'windows-engine'
}

# The names of $Names that $Job runs; every one of them where $Job is empty. A job no suite is given to, a project named in $SuiteJobs
# that is not in the tree, and a job left with nothing to run are refused: each would leave a suite unrun and the job green.
function Select-SuiteNames([string[]] $Names, [string] $Job) {
    foreach ($named in $SuiteJobs.Keys) { if ($Names -cnotcontains $named) { throw "$named, which $($SuiteJobs[$named]) runs, is no test project of tests/*/*.csproj" } }
    if (-not $Job) { return $Names }
    $jobs = @($SuitesElsewhere) + @($SuiteJobs.Values)
    if ($jobs -cnotcontains $Job) { throw "no suite is given to '$Job': say one of $(($jobs | Sort-Object -Unique) -join ', ')" }
    $mine = @($Names | Where-Object { $(if ($SuiteJobs.ContainsKey($_)) { $SuiteJobs[$_] } else { $SuitesElsewhere }) -ceq $Job })
    if ($mine.Count -eq 0) { throw "$Job has no suite to run" }
    return $mine
}

function Get-TestDeadline([string] $Name) {
    if ($TestDeadlines.ContainsKey($Name)) { return $TestDeadlines[$Name] }
    return $TestDeadlineFloor
}

function Get-UtcStamp() { [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture) }

# The processes under $Root (itself included), each started no earlier than its parent so that a reused process id is never taken
# for a child: rows of a Win32_Process (Row) with their depth (Depth), depth first.
function Get-ProcessTree([int] $Root) {
    $all = @(Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId, Name, CreationDate)
    $byParent = @{}
    foreach ($p in $all) {
        $key = [int]$p.ParentProcessId
        if (-not $byParent.ContainsKey($key)) { $byParent[$key] = [Collections.Generic.List[object]]::new() }
        $byParent[$key].Add($p)
    }
    $rootRow = $all | Where-Object { [int]$_.ProcessId -eq $Root } | Select-Object -First 1
    $tree = [Collections.Generic.List[object]]::new()
    if (-not $rootRow) { return $tree }
    $stack = [Collections.Generic.Stack[object]]::new()
    $stack.Push([pscustomobject]@{ Row = $rootRow; Depth = 0 })
    while ($stack.Count -gt 0) {
        $at = $stack.Pop()
        $tree.Add($at)
        $id = [int]$at.Row.ProcessId
        if ($byParent.ContainsKey($id)) {
            foreach ($child in $byParent[$id]) {
                if ([int]$child.ProcessId -ne $id -and $child.CreationDate -ge $at.Row.CreationDate) {
                    $stack.Push([pscustomobject]@{ Row = $child; Depth = $at.Depth + 1 })
                }
            }
        }
    }
    return $tree
}

function Write-ProcessTree([string] $Name, [int] $Root) {
    try {
        $tree = @(Get-ProcessTree $Root)
        if ($tree.Count -eq 0) { Write-Host "  (process $Root is gone: no tree to print)"; return @() }
        foreach ($at in $tree) {
            $row = $at.Row
            $start = if ($row.CreationDate) { $row.CreationDate.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture) } else { '?' }
            Write-Host ("  {0}pid {1} parent {2} {3} started {4}" -f ('  ' * $at.Depth), $row.ProcessId, $row.ParentProcessId, $row.Name, $start)
        }
        return @($tree | ForEach-Object { [pscustomobject]@{ Id = [int]$_.Row.ProcessId; Start = $_.Row.CreationDate } })
    }
    catch {
        Write-Host "::warning::$Name's process tree could not be listed: $($_.Exception.Message)"
        return @()
    }
}

# Runs `dotnet test <Arguments>` as a process the caller outlives. It ends inside $Deadline: Ended, its ExitCode. It runs out: its
# process tree is printed and stopped, Ended is false. Its start and end are printed either way.
function Invoke-DotnetTest {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string[]] $Arguments,
        [Parameter(Mandatory)] [TimeSpan] $Deadline
    )
    return Invoke-WithDeadline -Name $Name -FileName (Get-Command dotnet).Source -Arguments (@('test') + $Arguments) -Deadline $Deadline
}

# Runs <FileName> <Arguments> as a process the caller outlives, as Invoke-DotnetTest runs dotnet test: it ends inside $Deadline (Ended,
# its ExitCode), or its process tree is printed and stopped (Ended false). Its start and end are printed either way.
function Invoke-WithDeadline {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $FileName,
        [Parameter(Mandatory)] [string[]] $Arguments,
        [Parameter(Mandatory)] [TimeSpan] $Deadline
    )
    $info = [Diagnostics.ProcessStartInfo]::new($FileName)
    $info.UseShellExecute = $false
    foreach ($a in $Arguments) { $info.ArgumentList.Add($a) }
    $minutes = $Deadline.TotalMinutes.ToString('0', [Globalization.CultureInfo]::InvariantCulture)
    Write-Host "$Name started at $(Get-UtcStamp) (deadline $minutes min)"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($info)
    try {
        $ended = $process.WaitForExit([int]$Deadline.TotalMilliseconds)
        if ($ended) {
            $process.WaitForExit()
            $code = $process.ExitCode
            $seconds = $clock.Elapsed.TotalSeconds.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture)
            Write-Host "$Name ended at $(Get-UtcStamp) after $seconds s (exit $code)"
            return [pscustomobject]@{ Ended = $true; ExitCode = $code; Seconds = $clock.Elapsed.TotalSeconds }
        }
        Write-Host "::error::$Name ran past its deadline of $minutes min (at $(Get-UtcStamp)); the process tree under it (pid $($process.Id)), then stopped:"
        $listed = @(Write-ProcessTree $Name $process.Id)
        try { $process.Kill($true) } catch { Write-Host "::warning::$Name's tree could not be stopped whole: $($_.Exception.Message)" }
        if (-not $process.WaitForExit(30000)) { Write-Host "::warning::$Name (pid $($process.Id)) still runs 30 s after it was stopped" }
        # A process of the printed tree still running (the same id and the same start, never a reused id) is stopped on its own.
        foreach ($item in $listed) {
            $left = Get-Process -Id $item.Id -ErrorAction SilentlyContinue
            $same = $false
            if ($left -and $item.Start) {
                try { $same = [math]::Abs(($left.StartTime.ToUniversalTime() - $item.Start.ToUniversalTime()).TotalSeconds) -lt 1 } catch { $same = $false }
            }
            if ($same) {
                Write-Host "  still running after the stop: pid $($item.Id) $($left.ProcessName); stopping it alone"
                Stop-Process -Id $item.Id -Force -ErrorAction SilentlyContinue
            }
        }
        Write-Host "$Name stopped at $(Get-UtcStamp) after its deadline"
        return [pscustomobject]@{ Ended = $false; ExitCode = $null; Seconds = $clock.Elapsed.TotalSeconds }
    }
    finally {
        $process.Dispose()
    }
}

if (@(@($Suites.IsPresent, $HangProof.IsPresent, $NodeHostAB.IsPresent, $PriorityCost.IsPresent, [bool]$Sample) | Where-Object { $_ }).Count -gt 1) {
    throw 'say one of -Suites, -HangProof, -NodeHostAB, -PriorityCost or -Sample'
}
if ($Of -and -not $Suites) { throw '-Of says whose suites -Suites runs, and goes with it alone' }

# The machine sampler's loop, in a process of its own: one row a second, each the counters one Get-Counter call read (it waits a
# second between its two collections, so the rates are over that second), the varying instances as name=value lists: every
# physical disk's queue length and seconds per transfer, and the processor time and process id of each process named testhost,
# dotnet, MsMpEng, pwsh (the step's own and this sampler's) or PlayMap* (a process's processor time is in one processor's percent,
# so up to 100 times the processor count); after the note, at the row's end, the base priority of the same processes (6 below
# normal class, 8 normal, 13 high) and the system's processor queue length (threads ready and waiting for a processor). A process
# is named as its counter path names it, with the counter's own index for a second of one name (dotnet, dotnet#1, ...), so the
# three process lists of one row pair by name; the lists' orders can differ (a sample that does not read is left out of its own
# list only), so they never pair by position. A name holds within one row only: the index is the counter's at that sample and
# moves when a process of the same name exits, so across rows a process is followed by its pid (the process_pid list).
# Get-Counter, not typeperf: each call expands \Process(*) afresh, so a test host started after the sampler is read (typeperf
# expands a wildcard once, at its start: recalled, not run here). A call that fails writes its words in the row's note and the
# loop goes on; sample_ms is how long the call took (about 1000: much more is the sampler itself held). It ends when its parent is
# gone or after 75 minutes, whichever is first, and its parent stops it after the last project in any case.
# With -EveryProcess (the prioritycost job's sampler alone; the default jobs' rows are as above), the same call's \Process(*) points
# are also written one row per process to that file, every process but _Total: the row's time and sample_ms (as the row above), the
# counter's name and pid, its processor share in the interval in machine percent (of every logical processor) and in processors, its
# base priority, its priority class where Get-Process can read it (read once per pid and base, then kept), and a note naming this
# sampler and its parent step; then, at the row's end, the process's processor time as the counter's raw value at that call
# (cpu_100ns, 100 ns units), the call's own time stamp (stamp_100ns) and its share joined by pid across this sampler's own calls
# (pid_processors: the processor time it gained since this pid's row in the call before, over the time between their stamps; empty
# for a pid's first row or where its time went back, a reused pid), so a process is never paired with another under one instance
# name, as the cooked share can be when the counter renumbers same-named instances between its two collections. With -EveryProcess
# the sampler claims High by its own hand (the minimum beside a HIGH busy process: a Normal or Below Normal sampler wrote no row in 11
# of run 502's 24 legs) and runs its loop at the highest thread priority (15 in a High process, above a HIGH process's normal (13) and
# AboveNormal (14) threads, but not above a thread MMCSS has raised into the realtime band for its share: a node's render and present
# threads join MMCSS by default, and the node's row records STATE's MMCSS claims); it is then above the Normal victim in every leg of
# the job, the synthetic ones too, where runs 493, 498 and 502 sampled from below it (base 6), so a leg's figures are read beside the
# sampler's own share before they are set beside those runs'; its own rows carry its share and base, so its cost is read beside every
# leg, and its first row's note says what it claimed and read back. About 150 processes on the runner at about 110 bytes is some 17 kB a sample, so the whole job's one
# file, some 20 to 35 MB for its 20 to 34 minutes of legs; at most 512 rows a sample, and past 48 MB the file takes no more rows and
# says so in a last row.
if ($Sample) {
    $ErrorActionPreference = 'Continue'
    $paths = @($Counters -split '\|' | Where-Object { $_ })
    $named = '^(testhost|dotnet|msmpeng|pwsh|playmap[^#]*)(#\d+)?$'
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $end = [DateTime]::UtcNow.AddMinutes(75)
    $stream = [IO.FileStream]::new($Sample, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    $writer = [IO.StreamWriter]::new($stream, [Text.UTF8Encoding]::new($false))
    $writer.AutoFlush = $true
    $writer.WriteLine('utc,available_mb,pages_input_per_s,processor_pct,disk_queue,disk_sec_per_transfer,process_pct,process_pid,sample_ms,note,process_priority_base,processor_queue_length')
    $everyWriter = $null
    $everyFull = $false
    $classes = @{}
    $logical = [Environment]::ProcessorCount
    $firstNote = ''
    $cpuBefore = @{}
    if ($EveryProcess) {
        $everyStream = [IO.FileStream]::new($EveryProcess, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        $everyWriter = [IO.StreamWriter]::new($everyStream, [Text.UTF8Encoding]::new($false))
        $everyWriter.AutoFlush = $true
        $everyWriter.WriteLine('utc,sample_ms,name,pid,machine_pct,processors,base_priority,priority_class,note,cpu_100ns,stamp_100ns,pid_processors')
        # A class the busy process cannot starve, claimed by the sampler's own hand (a measurement's class), and its loop's thread
        # above every thread of a HIGH process but one MMCSS has raised; what it read back is said in its first row's note.
        $firstNote = try {
            $self = Get-Process -Id $PID
            $self.PriorityClass = [Diagnostics.ProcessPriorityClass]::High
            "the sampler claimed High; read $((Get-Process -Id $PID).PriorityClass)"
        }
        catch { "the sampler's High refused: $($_.Exception.Message)" }
        try { [Threading.Thread]::CurrentThread.Priority = [Threading.ThreadPriority]::Highest; $firstNote += '; its loop thread Highest' }
        catch { $firstNote += "; its loop thread's Highest refused: $($_.Exception.Message)" }
    }
    try {
        while ([DateTime]::UtcNow -lt $end -and (Get-Process -Id $Parent -ErrorAction SilentlyContinue)) {
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $available = ''; $pages = ''; $processor = ''; $note = ''; $ready = ''
            $queue = [Collections.Generic.List[string]]::new(); $transfer = [Collections.Generic.List[string]]::new()
            $percent = [Collections.Generic.List[string]]::new(); $ids = [Collections.Generic.List[string]]::new()
            $bases = [Collections.Generic.List[string]]::new()
            $every = @{}
            try {
                $problems = $null
                $read = Get-Counter -Counter $paths -SampleInterval 1 -MaxSamples 1 -ErrorAction SilentlyContinue -ErrorVariable problems
                if ($problems) { $note = "$($problems[0].Exception.Message)" }
                $samples = if ($read) { @($read.CounterSamples) } else { @() }
                # Not $sample: names ignore case, and a loop variable named as -Sample would take its [string] type.
                foreach ($point in $samples) {
                    if ($point.Status -ne 0) { continue }
                    $path = "$($point.Path)".ToLowerInvariant()
                    $value = ([double]$point.CookedValue).ToString('G6', $invariant)
                    $instance = "$($point.InstanceName)"
                    # A process's name from its path keeps the index that tells two of one name apart (InstanceName drops it).
                    if ($path -match '\\process\(([^)]*)\)\\') { $instance = $Matches[1] }
                    if ($path.EndsWith('\memory\available mbytes')) { $available = $value }
                    elseif ($path.EndsWith('\memory\pages input/sec')) { $pages = $value }
                    elseif ($path.Contains('\processor(') -and $path.EndsWith('\% processor time')) { $processor = $value }
                    elseif ($path.EndsWith('\current disk queue length')) { $queue.Add("$instance=$value") }
                    elseif ($path.EndsWith('\avg. disk sec/transfer')) { $transfer.Add("$instance=$value") }
                    elseif ($path.EndsWith('\system\processor queue length')) { $ready = $value }
                    elseif ($path.Contains('\process(')) {
                        if ($everyWriter -and $instance -ne '_total') {
                            if (-not $every.ContainsKey($instance)) { $every[$instance] = @{ Pct = $null; Pid = ''; Base = ''; Raw = $null; Stamp = $null } }
                            if ($path.EndsWith('\% processor time')) {
                                $every[$instance].Pct = [double]$point.CookedValue
                                $every[$instance].Raw = [long]$point.RawValue
                                $every[$instance].Stamp = [long]$point.Timestamp100NSec
                            }
                            elseif ($path.EndsWith('\id process')) { $every[$instance].Pid = ([double]$point.CookedValue).ToString('0', $invariant) }
                            elseif ($path.EndsWith('\priority base')) { $every[$instance].Base = ([double]$point.CookedValue).ToString('0', $invariant) }
                        }
                        if ($instance -match $named) {
                            if ($path.EndsWith('\% processor time')) { $percent.Add("$instance=$value") }
                            elseif ($path.EndsWith('\id process')) { $ids.Add("$instance=$value") }
                            elseif ($path.EndsWith('\priority base')) { $bases.Add("$instance=$value") }
                        }
                    }
                }
            }
            catch { $note = $_.Exception.Message }
            if ($firstNote) { $note = ("$firstNote $note").Trim(); $firstNote = '' }
            $note = ($note -replace '[,\r\n]+', ' ').Trim()
            $took = $clock.Elapsed.TotalMilliseconds.ToString('0', $invariant)
            $utc = [DateTime]::UtcNow.ToString('o', $invariant)
            $writer.WriteLine((@($utc, $available, $pages, $processor, ($queue -join ';'),
                        ($transfer -join ';'), ($percent -join ';'), ($ids -join ';'), $took, $note, ($bases -join ';'), $ready) -join ','))
            if ($everyWriter -and -not $everyFull) {
                $written = 0
                foreach ($name in @($every.Keys | Sort-Object)) {
                    if ($written -ge 512) { break }
                    $one = $every[$name]
                    if ($null -eq $one.Pct) { continue }
                    # The class is read once per pid and base (a process's claim moves its base), so the sampler opens no handle a second
                    # for a process it has read; a process Windows does not open to it reads 'unread'.
                    $key = "$($one.Pid)/$($one.Base)"
                    if (-not $classes.ContainsKey($key)) {
                        if ($classes.Count -ge 4096) { $classes.Clear() }
                        $classes[$key] = try {
                            $classRead = "$((Get-Process -Id ([int]$one.Pid) -ErrorAction Stop).PriorityClass)"
                            if ($classRead) { $classRead } else { 'unread' }
                        } catch { 'unread' }
                    }
                    $whose = if ($one.Pid -eq "$PID") { 'the sampler' } elseif ($one.Pid -eq "$Parent") { 'the step' } else { '' }
                    # Joined by pid, never by the instance name: the time this pid gained since its row in the call before, over the
                    # time between the two calls' stamps.
                    $joined = ''
                    if ($null -ne $one.Raw -and $one.Pid) {
                        $was = $cpuBefore[$one.Pid]
                        if ($was -and $one.Stamp -gt $was.Stamp -and $one.Raw -ge $was.Raw) {
                            $joined = (($one.Raw - $was.Raw) / ($one.Stamp - $was.Stamp)).ToString('0.####', $invariant)
                        }
                        $cpuBefore[$one.Pid] = @{ Raw = $one.Raw; Stamp = $one.Stamp }
                    }
                    $everyWriter.WriteLine((@($utc, $took, ($name -replace '[,\r\n]+', ' '), $one.Pid, ($one.Pct / $logical).ToString('0.###', $invariant),
                                ($one.Pct / 100).ToString('0.####', $invariant), $one.Base, $classes[$key], $whose,
                                $(if ($null -ne $one.Raw) { "$($one.Raw)" } else { '' }), $(if ($null -ne $one.Stamp) { "$($one.Stamp)" } else { '' }), $joined) -join ','))
                    $written++
                }
                if ($cpuBefore.Count -ge 8192) { $cpuBefore.Clear() }
                if ($everyStream.Length -ge 48MB) {
                    $everyWriter.WriteLine("$utc,$took,,,,,,,the file holds 48 MB: no more process rows are written,,,")
                    $everyFull = $true
                }
            }
            $left = 1000 - $clock.ElapsedMilliseconds
            if ($left -gt 0) { Start-Sleep -Milliseconds $left }
        }
    }
    finally {
        $writer.Dispose()
        if ($everyWriter) { $everyWriter.Dispose() }
    }
    exit 0
}

# The counters the sampler reads, each checked against the sets this runner lists first, since one path Get-Counter does not know can
# make the whole call refuse: a set or a counter the runner lacks is left out with a warning, and the rest are read.
$MachineCounters = @(
    '\Memory\Available MBytes', '\Memory\Pages Input/sec',
    '\PhysicalDisk(*)\Current Disk Queue Length', '\PhysicalDisk(*)\Avg. Disk sec/Transfer',
    '\Processor(_Total)\% Processor Time',
    '\Process(*)\% Processor Time', '\Process(*)\ID Process',
    '\Process(*)\Priority Base', '\System\Processor Queue Length')

# Starts the machine sampler as a process of its own beside the suites, writing to $Csv (and, given $Every, every process's rows to
# that file too: the prioritycost job's alone): its parent is this script, never a test's dotnet test, so no deadline's tree stop
# (Get-ProcessTree from a dotnet test's id) takes it. It returns the process, or $null with a warning when it could not start; nothing
# here fails the step or waits on the sampler.
function Start-MachineSampler([string] $Csv, [string] $Every = '') {
    try {
        if (-not (Get-Command Get-Counter -ErrorAction SilentlyContinue)) {
            Write-Host '::warning::the machine sampler did not start: Get-Counter is not on this runner (a measurement, never a gate)'
            return $null
        }
        $sets = @{}
        $paths = [Collections.Generic.List[string]]::new()
        foreach ($path in $MachineCounters) {
            $parts = $path -split '\\'
            $set = $parts[1] -replace '\(.*\)$', ''
            if (-not $sets.ContainsKey($set)) {
                $sets[$set] = @()
                try {
                    $listed = Get-Counter -ListSet $set -ErrorAction Stop
                    foreach ($name in 'Paths', 'Counter') {
                        if ($listed.PSObject.Properties[$name]) { $sets[$set] = @($listed.$name); break }
                    }
                    if ($sets[$set].Count -eq 0) { Write-Host "::warning::the machine sampler leaves out the counter set $set`: the runner listed no counters for it" }
                }
                catch { Write-Host "::warning::the machine sampler leaves out the counter set $set ($($_.Exception.Message))" }
            }
            if (@($sets[$set] | Where-Object { "$_".EndsWith('\' + $parts[-1], [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0) { $paths.Add($path) }
            elseif ($sets[$set].Count -gt 0) { Write-Host "::warning::the machine sampler leaves out $path`: this runner lists no such counter" }
        }
        if ($paths.Count -eq 0) { Write-Host '::warning::the machine sampler did not start: none of its counters is listed on this runner'; return $null }
        New-Item -ItemType Directory -Path (Split-Path $Csv) -Force | Out-Null
        $info = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
        $info.UseShellExecute = $false
        # Its output and errors are its own pipes, drained and dropped (it writes nothing on its normal path), never the step's: a
        # sampler that outlived its stop could otherwise hold the step's output open until its own parent check ended it.
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        foreach ($a in @('-NoProfile', '-NonInteractive', '-File', $PSCommandPath, '-Sample', $Csv, '-Parent', "$PID", '-Counters', ($paths -join '|'))) {
            $info.ArgumentList.Add($a)
        }
        if ($Every) { $info.ArgumentList.Add('-EveryProcess'); $info.ArgumentList.Add($Every) }
        $sampler = [Diagnostics.Process]::Start($info)
        $sampler.BeginOutputReadLine()
        $sampler.BeginErrorReadLine()
        Write-Host "the machine sampler started at $(Get-UtcStamp) (pid $($sampler.Id)), one row a second to $Csv`: $($paths -join ', ')"
        return $sampler
    }
    catch {
        Write-Host "::warning::the machine sampler did not start: $($_.Exception.Message)"
        return $null
    }
}

# Stops the sampler by its own process (never a tree: it starts none) and says what it wrote; a sampler that ended early or wrote no
# row is said with a warning, never failed on.
function Stop-MachineSampler($Sampler, [string] $Csv) {
    if (-not $Sampler) { return }
    try {
        if ($Sampler.HasExited) { Write-Host "::warning::the machine sampler (pid $($Sampler.Id)) ended before the last project, exit $($Sampler.ExitCode)" }
        else {
            $Sampler.Kill()
            if (-not $Sampler.WaitForExit(5000)) { Write-Host "::warning::the machine sampler (pid $($Sampler.Id)) still runs 5 s after it was stopped" }
        }
        $rows = if (Test-Path $Csv) { [math]::Max(0, @(Get-Content $Csv).Count - 1) } else { 0 }
        if ($rows -eq 0) { Write-Host "::warning::the machine sampler wrote no row to $Csv" }
        else { Write-Host "the machine sampler stopped at $(Get-UtcStamp) after $rows rows in $Csv" }
    }
    catch { Write-Host "::warning::the machine sampler could not be stopped or read: $($_.Exception.Message)" }
    finally { $Sampler.Dispose() }
}

# The priority class of this step's own pwsh and of its parent, read once at the top of a run: a reading, nothing is set. A process
# started with no class named takes its creator's when that is below normal (Windows' rule, recalled), and the stall a saturating
# child makes needs its test host below the child's class, so where the runner's below-normal class comes from is read here. A read that fails is a warning, never a failure; the parent is named
# only when it started before this pwsh (a reused process id is never taken for it).
function Write-StepPriority {
    try {
        $self = Get-CimInstance Win32_Process -Filter "ProcessId=$PID" -ErrorAction Stop
        $rows = @([pscustomobject]@{ Who = "this step's pwsh"; Row = $self })
        $parent = Get-CimInstance Win32_Process -Filter "ProcessId=$([int]$self.ParentProcessId)" -ErrorAction SilentlyContinue
        if ($parent -and $parent.CreationDate -le $self.CreationDate) { $rows += [pscustomobject]@{ Who = 'its parent'; Row = $parent } }
        else { Write-Host "::warning::the parent of this step's pwsh (pid $($self.ParentProcessId)) is gone or not the one that started it" }
        $words = @()
        foreach ($at in $rows) {
            $id = [int]$at.Row.ProcessId
            $class = try { "$((Get-Process -Id $id -ErrorAction Stop).PriorityClass)" } catch { "(not read: $($_.Exception.Message))" }
            $words += "$($at.Who) $($at.Row.Name) (pid $id) class $class, base $($at.Row.Priority)"
        }
        Write-Host "Priority as this runner reports it (a reading; nothing is set): $($words -join '; ')"
    }
    catch { Write-Host "::warning::this step's priority could not be read: $($_.Exception.Message)" }
}

# Defender as the runner reports it, read once before the suites: a reading, nothing is changed.
function Write-DefenderReading {
    $words = @()
    foreach ($pair in @(
            @('Get-MpComputerStatus', @('AMServiceEnabled', 'AntivirusEnabled', 'RealTimeProtectionEnabled', 'OnAccessProtectionEnabled',
                    'IoavProtectionEnabled', 'BehaviorMonitorEnabled', 'NISEnabled', 'IsTamperProtected', 'AMRunningMode')),
            @('Get-MpPreference', @('DisableRealtimeMonitoring', 'MAPSReporting', 'SubmitSamplesConsent', 'CloudBlockLevel', 'CloudExtendedTimeout')))) {
        $command = $pair[0]
        $fields = $pair[1]
        if (-not (Get-Command $command -ErrorAction SilentlyContinue)) { $words += "$command is not on this runner"; continue }
        try {
            $read = & $command -ErrorAction Stop
            $words += "$command`: " + (($fields | ForEach-Object {
                        $field = $read.PSObject.Properties[$_]
                        "$_=$(if ($field) { $field.Value } else { '(not given)' })"
                    }) -join ' ')
        }
        catch { $words += "$command answered: $($_.Exception.Message)" }
    }
    Write-Host "Defender as this runner reports it (a reading; nothing is changed): $($words -join '; ')"
}

if ($Suites) {
    # No test project fails the step, and so does a suite that answers 0 but leaves no results file, or one that runs past its
    # deadline. The Backend=D3D12 tests run in the Direct3D 12 leg, so each result is counted once.
    $failed = @()
    $projects = @(Get-ChildItem tests/*/*.csproj)
    if ($projects.Count -eq 0) { Write-Host "::error::no test project matches tests/*/*.csproj"; exit 1 }
    $mine = @(Select-SuiteNames @($projects | ForEach-Object { $_.BaseName }) $Of)
    $projects = @($projects | Where-Object { $mine -ccontains $_.BaseName })
    Write-Host "The suites of $(if ($Of) { "the $Of job" } else { 'every job' }): $($mine -join ', ')"
    # The machine beside the tests, measured, never a gate: the step's priority and Defender's reading once, and the sampler from
    # before the first project to after the last, its rows uploaded with the probe's (tests/TestResults/*.sampler.csv).
    Write-StepPriority
    try { Write-DefenderReading } catch { Write-Host "::warning::Defender's reading failed: $($_.Exception.Message)" }
    $samplerCsv = Join-Path (Get-Location) "tests/TestResults/machine-$([DateTime]::UtcNow.ToString('yyyyMMddTHHmmss', [Globalization.CultureInfo]::InvariantCulture)).sampler.csv"
    $sampler = Start-MachineSampler $samplerCsv
    try {
        foreach ($project in $projects) {
            $name = $project.BaseName
            Write-Host "::group::$name"
            $run = Invoke-DotnetTest -Name $name -Deadline (Get-TestDeadline $name) -Arguments @(
                $project.FullName, '-c', $TestConfiguration, '--no-build', '--filter', 'Backend!=D3D12', '--logger', "trx;LogFileName=$name.trx",
                '--blame-hang', '--blame-hang-timeout', '5m', '--blame-hang-dump-type', 'mini')
            if (-not $run.Ended) { $failed += "$name(deadline)" }
            elseif ($run.ExitCode -ne 0) { $failed += $name }
            elseif (-not (Test-Path (Join-Path $project.DirectoryName "TestResults/$name.trx"))) { $failed += "$name(no results)" }
            Write-Host "::endgroup::"
        }
    }
    finally {
        Stop-MachineSampler $sampler $samplerCsv
    }
    # Every failed test with the first lines of its message, read from the results, so the whole list is at the log's end. Elements
    # and attributes are read by name, so a result without a message reads as empty under strict mode.
    $uri = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'
    foreach ($trx in Get-ChildItem tests/*/TestResults/*.trx -Exclude *.d3d12.trx) {
        foreach ($hit in Select-Xml -Path $trx.FullName -XPath "//t:UnitTestResult[@outcome='Failed']" -Namespace @{ t = $uri }) {
            $result = $hit.Node
            $names = [System.Xml.XmlNamespaceManager]::new($result.OwnerDocument.NameTable)
            $names.AddNamespace('t', $uri)
            $node = $result.SelectSingleNode('t:Output/t:ErrorInfo/t:Message', $names)
            $message = if ($node) { ($node.InnerText -split "`n" | Select-Object -First 4) -join ' | ' } else { '' }
            Write-Host "FAILED $($trx.BaseName): $($result.GetAttribute('testName')) :: $message"
        }
    }
    if ($failed.Count -gt 0) { Write-Host "::error::failed: $($failed -join ' ')"; exit 1 }
    exit 0
}

if ($HangProof) {
    if ($env:D3D12_FILTER) { throw 'the run was dispatched with both hangproof and d3d12: say one' }
    # The probe's project file is kept as PlayMap.HangProbe.csproj.in so no *.csproj search of the tree meets it; it is built from
    # a copy outside the checkout, where the tree's Directory.Build.props does not reach.
    $probeDir = Join-Path $env:RUNNER_TEMP 'hang-probe'
    if (Test-Path $probeDir) { Remove-Item $probeDir -Recurse -Force }
    New-Item -ItemType Directory -Path $probeDir | Out-Null
    Copy-Item tools/hang-probe/NeverEndsTests.cs -Destination $probeDir
    Copy-Item tools/hang-probe/PlayMap.HangProbe.csproj.in -Destination (Join-Path $probeDir 'PlayMap.HangProbe.csproj')
    $project = (Resolve-Path (Join-Path $probeDir 'PlayMap.HangProbe.csproj')).Path
    dotnet build $project -c $TestConfiguration
    if ($LASTEXITCODE -ne 0) { throw "the hang probe did not build ($LASTEXITCODE)" }

    # dotnet-dump 10.0.750501 from nuget.org, the .nupkg held to its SHA-256 as the windows job's stacks step holds it.
    $nupkg = Join-Path $env:RUNNER_TEMP 'dotnet-dump.zip'
    Invoke-WebRequest -Uri 'https://api.nuget.org/v3-flatcontainer/dotnet-dump/10.0.750501/dotnet-dump.10.0.750501.nupkg' -OutFile $nupkg
    $hash = (Get-FileHash $nupkg -Algorithm SHA256).Hash
    if ($hash -ne 'AE70C9F37548E1E006467893E21AE41A005FEFAF2270E29642B415DF053324A7') { throw "dotnet-dump.zip is not the pinned package ($hash)" }
    $toolDir = Join-Path $env:RUNNER_TEMP 'dotnet-dump'
    Expand-Archive $nupkg -DestinationPath $toolDir -Force
    $tool = (Resolve-Path (Join-Path $toolDir 'tools/net8.0/any/dotnet-dump.dll')).Path

    $legDeadline = [TimeSpan]::FromMinutes(6)
    $method = 'NeverEndsTests.WaitsOnAnEventNobodySets'
    $summary = @('### The hang guard on Windows (blame on a test that never ends)', '',
        '| Leg | Blame ended the host | dotnet test exit | Hang dumps | Managed stack read |', '|---|---|---|---|---|')
    $broken = @()
    foreach ($leg in @(
            [pscustomobject]@{ Label = 'with VSTEST_DUMP_FORCENETDUMP=1'; Folder = 'netdump'; Force = $true },
            [pscustomobject]@{ Label = 'without VSTEST_DUMP_FORCENETDUMP'; Folder = 'blamedump'; Force = $false })) {
        $results = Join-Path $env:RUNNER_TEMP "hangproof-$($leg.Folder)"
        if (Test-Path $results) { Remove-Item $results -Recurse -Force }
        if ($leg.Force) { $env:VSTEST_DUMP_FORCENETDUMP = '1' } else { Remove-Item env:VSTEST_DUMP_FORCENETDUMP -ErrorAction SilentlyContinue }
        Write-Host "::group::the hang probe $($leg.Label)"
        $run = Invoke-DotnetTest -Name "the hang probe $($leg.Label)" -Deadline $legDeadline -Arguments @(
            $project, '-c', $TestConfiguration, '--no-build', '--results-directory', $results, '--logger', 'trx;LogFileName=hangproof.trx',
            '--blame-hang', '--blame-hang-timeout', '1m', '--blame-hang-dump-type', 'mini')
        Write-Host '::endgroup::'
        $seconds = $run.Seconds.ToString('0', [Globalization.CultureInfo]::InvariantCulture)
        $ended = if ($run.Ended) { "yes, dotnet test returned after $seconds s" } else { "no: the step's $($legDeadline.TotalMinutes) min deadline ended it ($seconds s)" }
        if ($run.Ended -and $run.ExitCode -eq 0) { $broken += "$($leg.Label): the test that never ends passed" }
        if (-not $run.Ended) { $broken += "$($leg.Label): blame did not end the host within $($legDeadline.TotalMinutes) min" }
        # Blame writes each dump in a folder of its own and copies it beside the results as their attachment: one name, said once.
        $dumps = @(Get-ChildItem $results -Recurse -Filter '*_hangdump.dmp' -ErrorAction SilentlyContinue | Sort-Object Name -Unique)
        $dumpWords = if ($dumps.Count -eq 0) { 'none' } else { ($dumps | ForEach-Object { "$($_.Name) ($([math]::Round($_.Length / 1MB, 1)) MB)" }) -join '; ' }
        $read = @()
        foreach ($dump in $dumps) {
            $out = Join-Path $results "$($dump.BaseName).stacks.txt"
            Write-Host "::group::stacks of $($dump.Name) ($($leg.Label))"
            dotnet $tool analyze $dump.FullName -c 'clrstack -all' -c 'exit' *> $out
            $code = $LASTEXITCODE
            Get-Content $out | Write-Host
            Write-Host '::endgroup::'
            $named = Select-String -Path $out -Pattern $method -SimpleMatch -Quiet
            $missing = if ($named) { '' } else { ", no frame names $method" }
            # A tool that could not start (a runtime it lacks) says so in its first line, so it is never read as an unreadable dump.
            $said = if ($code -ne 0) { ", its first line: '$("$(Get-Content $out -TotalCount 1)".Replace('|', '/'))'" } else { '' }
            $word = if ($code -eq 0 -and $named) { "yes ($($dump.Name) names $method)" } else { "no ($($dump.Name): dotnet-dump answered $code$said$missing)" }
            $read += $word
        }
        $readWords = if ($read.Count -eq 0) { 'no dump to read' } else { $read -join '; ' }
        $exit = if ($run.Ended) { "$($run.ExitCode)" } else { '-' }
        $line = "| $($leg.Label) | $ended | $exit | $dumpWords | $readWords |"
        Write-Host $line
        $summary += $line
    }
    $summary += ''
    if ($env:GITHUB_STEP_SUMMARY) { $summary | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8NoBOM }
    if ($broken.Count -gt 0) { Write-Host "::error::$($broken -join '; ')"; exit 1 }
    exit 0
}

# Sets a leg's variable for the dotnet test it starts (its test host and the child engine inherit it), or removes it when the leg
# names no value, so an unset leg variable is unset as everywhere else, never empty.
function Set-LegVariable([string] $Name, [string] $Value) {
    if ($Value) { Set-Item -Path "env:$Name" -Value $Value } else { Remove-Item "env:$Name" -ErrorAction SilentlyContinue }
}

# The probe's rows inside a window (the hold, from the child seen up to the hold's end; or the whole, from the child's own up stamp to
# the kill asked) and the first row after it, so a gap that began in the window and ended after it is counted: the largest gap between two rows and the largest beat gap a row carries, in milliseconds, or $null
# each when no row falls there. A row that does not read (a torn last line) is left out.
function Read-HoldWindow([string] $Latency, [DateTime] $From, [DateTime] $To) {
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $lines = @(Get-Content $Latency | Where-Object { $_ -and -not $_.StartsWith('#') })
    if ($lines.Count -lt 2) { return [pscustomobject]@{ Gap = $null; Beat = $null; Rows = 0 } }
    $columns = $lines[0] -split ','
    $beatAt = [Array]::IndexOf($columns, 'beat_gap_ms')
    $previous = $null; $gap = $null; $beat = $null; $rows = 0
    foreach ($line in ($lines | Select-Object -Skip 1)) {
        $cells = $line -split ','
        if ($cells.Count -ne $columns.Count) { continue }
        $at = [DateTimeOffset]::MinValue
        if (-not [DateTimeOffset]::TryParse($cells[0], $invariant, [Globalization.DateTimeStyles]::AssumeUniversal, [ref] $at)) { continue }
        $utc = $at.UtcDateTime
        if ($utc -le $From) { $previous = $utc; continue }
        $rows++
        if ($null -ne $previous) { $gap = [math]::Max([double]$(if ($null -eq $gap) { 0 } else { $gap }), ($utc - $previous).TotalMilliseconds) }
        $value = 0.0
        if ($beatAt -ge 0 -and [double]::TryParse($cells[$beatAt], [Globalization.NumberStyles]::Float, $invariant, [ref] $value)) {
            $beat = [math]::Max([double]$(if ($null -eq $beat) { 0 } else { $beat }), $value)
        }
        $previous = $utc
        if ($utc -gt $To) { break }
    }
    return [pscustomobject]@{ Gap = $gap; Beat = $beat; Rows = $rows }
}

if ($NodeHostAB) {
    if ($env:D3D12_FILTER -or $env:HANGPROOF -eq 'true') { throw 'the run was dispatched with nodehostab and another input (d3d12 or hangproof): say one' }
    if ($env:PLAYMAP_SCHEDULING_PROBE -ne '1') { throw 'the node host legs run with the scheduling probe on: PLAYMAP_SCHEDULING_PROBE=1' }
    Write-StepPriority
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $project = (Resolve-Path tests/PlayMap.Engine.Tests/PlayMap.Engine.Tests.csproj).Path
    # The probe and the node host row are written to the project's own TestResults (tests/Shared/SchedulingProbe.cs), emptied before
    # each leg and moved into the leg's folder after it.
    $projectResults = Join-Path (Split-Path $project) 'TestResults'
    $test = 'PlayMap.Engine.Tests.Spine.NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing'
    $root = Join-Path (Get-Location) 'tests/TestResults/nodehostab'
    if (Test-Path $root) { Remove-Item $root -Recurse -Force }
    $holdMs = '5000'
    $uri = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'
    # A and B draw the default project's 1080p output (PLAYMAP_NODEHOST_OUTPUT=on), the saturating case the suite no longer runs;
    # C is the suite's own test, nothing set but the hold.
    $legs = @(
        [pscustomobject]@{ Name = 'A'; Label = 'its output drawn, the home''s process class high'; Process = 'high'; Output = 'on'; Enabled = 'true' },
        [pscustomobject]@{ Name = 'B'; Label = "its output drawn, the home's process class normal"; Process = 'normal'; Output = 'on'; Enabled = 'true' },
        [pscustomobject]@{ Name = 'C'; Label = 'as the suite runs it (its output not enabled)'; Process = ''; Output = ''; Enabled = 'false' })
    $summary = @('### The node host test held 5 s after its child is up, in three legs (a measurement, never a pass mark)', '',
        ('| Leg | Test | Priority class | Renderer | First output enabled | Processors over the hold | Probe''s largest gap in the hold | ' +
            'Largest beat gap in the hold | Probe''s largest gap, child up to kill | Largest beat gap, child up to kill | Child up to seen | ' +
            'Sampler''s longest sample | Test host''s class, child started / before the kill |'),
        '|---|---|---|---|---|---|---|---|---|---|---|---|---|')
    $broken = @()
    foreach ($leg in $legs) {
        $dir = Join-Path $root "leg-$($leg.Name)"
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        if (Test-Path $projectResults) { Remove-Item $projectResults -Recurse -Force }
        $csv = Join-Path $dir 'machine.sampler.csv'
        Set-LegVariable 'PLAYMAP_NODEHOST_HOLD_MS' $holdMs
        Set-LegVariable 'PLAYMAP_NODEHOST_PROCESS' $leg.Process
        Set-LegVariable 'PLAYMAP_NODEHOST_OUTPUT' $leg.Output
        $sampler = Start-MachineSampler $csv
        Write-Host "::group::leg $($leg.Name), $($leg.Label)"
        try {
            $run = Invoke-DotnetTest -Name "leg $($leg.Name)" -Deadline $TestDeadlineFloor -Arguments @(
                $project, '-c', $TestConfiguration, '--no-build', '--filter', "FullyQualifiedName=$test", '--results-directory', $dir,
                '--logger', 'trx;LogFileName=leg.trx', '--blame-hang', '--blame-hang-timeout', '5m', '--blame-hang-dump-type', 'mini')
        }
        finally {
            Stop-MachineSampler $sampler $csv
            foreach ($name in 'PLAYMAP_NODEHOST_HOLD_MS', 'PLAYMAP_NODEHOST_PROCESS', 'PLAYMAP_NODEHOST_OUTPUT') { Set-LegVariable $name '' }
        }
        Write-Host '::endgroup::'
        if (Test-Path $projectResults) {
            Get-ChildItem $projectResults -File | Where-Object { $_.Name -like '*.latency.csv' -or $_.Name -like '*.nodehost.csv' } |
                Move-Item -Destination $dir
        }

        # The test's outcome: a failure whose words are a wait that ran out (the starvation measured) is said, never failed on.
        $outcome = '-'
        $trx = Join-Path $dir 'leg.trx'
        if (-not $run.Ended) { $outcome = 'past its deadline'; $broken += "leg $($leg.Name) ran past its deadline" }
        elseif (-not (Test-Path $trx)) { $outcome = 'no results'; $broken += "leg $($leg.Name) left no results (exit $($run.ExitCode))" }
        else {
            $results = @(Select-Xml -Path $trx -XPath '//t:UnitTestResult' -Namespace @{ t = $uri })
            if ($results.Count -ne 1) { $outcome = "$($results.Count) tests"; $broken += "leg $($leg.Name) ran $($results.Count) tests, not the one" }
            else {
                $result = $results[0].Node
                $outcome = $result.GetAttribute('outcome')
                if ($outcome -eq 'Failed') {
                    $names = [System.Xml.XmlNamespaceManager]::new($result.OwnerDocument.NameTable)
                    $names.AddNamespace('t', $uri)
                    $node = $result.SelectSingleNode('t:Output/t:ErrorInfo/t:Message', $names)
                    $message = if ($node) { ($node.InnerText -split "`n" | Select-Object -First 3) -join ' | ' } else { '' }
                    if ($message -match 'TimeoutException|the node did not come up') {
                        $outcome = 'Failed: a wait ran out'
                        Write-Host "::warning::leg $($leg.Name)'s test failed as the starvation measured does (a wait ran out): $message"
                    }
                    else { $broken += "leg $($leg.Name)'s test failed: $message" }
                }
                elseif ($outcome -ne 'Passed') { $broken += "leg $($leg.Name)'s test ended $outcome" }
            }
        }

        # The readings: the node host row, the probe's rows inside the hold, the sampler's longest sample.
        $nodehost = @(Get-ChildItem $dir -Filter *.nodehost.csv)
        $latency = @(Get-ChildItem $dir -Filter *.latency.csv)
        if ($nodehost.Count -eq 0 -or $latency.Count -eq 0) {
            $broken += "leg $($leg.Name) wrote no files: node host rows $($nodehost.Count), probe files $($latency.Count)"
        }
        $class = '-'; $renderer = '-'; $enabled = '-'; $processors = '-'; $gapWords = '-'; $beatWords = '-'; $sampleWords = '-'
        $wholeGapWords = '-'; $wholeBeatWords = '-'; $seenWords = '-'; $hostWords = '-'
        if ($nodehost.Count -gt 0) {
            $row = @(Import-Csv $nodehost[0].FullName) | Select-Object -First 1
            if ($row) {
                $class = if ($row.child_priority_class) { $row.child_priority_class } else { '(not read)' }
                $renderer = if ($row.child_renderer) { $row.child_renderer } else { '(not named)' }
                # The test host's own class: the stall needs it below the child's (docs/round2/CARRYOVER.md, fix-ci-nodehost-mend).
                $hostWords = "$(if ($row.host_priority_class_start) { $row.host_priority_class_start } else { '(not read)' }) / " +
                    "$(if ($row.host_priority_class_kill) { $row.host_priority_class_kill } else { '(not read)' })"
                # The project the leg ran on, from the STATE the test read: a cell that is not the leg's means the leg did not run as
                # set (a project that would not open leaves the engine on its default, whose output is enabled), never a reading.
                $enabled = if ($row.state_output_enabled) { $row.state_output_enabled } else { '(not read)' }
                if ($row.state_output_enabled -and $row.state_output_enabled -ne $leg.Enabled) {
                    $broken += "leg $($leg.Name) ran with its first output enabled $($row.state_output_enabled), not $($leg.Enabled): not the leg it was set to be"
                }
                $from = [DateTimeOffset]::MinValue; $to = [DateTimeOffset]::MinValue
                $styles = [Globalization.DateTimeStyles]::AssumeUniversal
                # The whole window, from the child's own up stamp to the kill asked: a stall before the test saw the child up (run
                # 488's child was seen 17 s after it was up) falls outside the hold and inside this.
                $up = [DateTimeOffset]::MinValue; $kill = [DateTimeOffset]::MinValue; $seen = [DateTimeOffset]::MinValue
                if ([DateTimeOffset]::TryParse($row.child_up_utc, $invariant, $styles, [ref] $up)) {
                    if ([DateTimeOffset]::TryParse($row.test_saw_up_utc, $invariant, $styles, [ref] $seen)) {
                        $seenWords = "$(($seen - $up).TotalMilliseconds.ToString('0', $invariant)) ms"
                    }
                    if ($latency.Count -gt 0 -and [DateTimeOffset]::TryParse($row.kill_asked_utc, $invariant, $styles, [ref] $kill)) {
                        $whole = Read-HoldWindow $latency[0].FullName $up.UtcDateTime $kill.UtcDateTime
                        $wholeGapWords = if ($null -ne $whole.Gap) { "$($whole.Gap.ToString('0', $invariant)) ms ($($whole.Rows) rows)" } else { '(no row)' }
                        $wholeBeatWords = if ($null -ne $whole.Beat) { "$($whole.Beat.ToString('0', $invariant)) ms" } else { '(no row)' }
                    }
                }
                if ([DateTimeOffset]::TryParse($row.child_up_read_utc, $invariant, $styles, [ref] $from) -and
                    [DateTimeOffset]::TryParse($row.hold_end_utc, $invariant, $styles, [ref] $to)) {
                    $seconds = ($to - $from).TotalSeconds.ToString('0.0', $invariant)
                    $processors = if ($row.hold_processors) { "$($row.hold_processors) (over $seconds s)" } else { "(not read; hold $seconds s)" }
                    if ($latency.Count -gt 0) {
                        $window = Read-HoldWindow $latency[0].FullName $from.UtcDateTime $to.UtcDateTime
                        $gapWords = if ($null -ne $window.Gap) { "$($window.Gap.ToString('0', $invariant)) ms ($($window.Rows) rows)" } else { '(no row)' }
                        $beatWords = if ($null -ne $window.Beat) { "$($window.Beat.ToString('0', $invariant)) ms" } else { '(no row)' }
                    }
                }
            }
        }
        if (Test-Path $csv) {
            $longest = @(Import-Csv $csv | ForEach-Object { $v = 0.0; if ([double]::TryParse($_.sample_ms, [Globalization.NumberStyles]::Float, $invariant, [ref] $v)) { $v } }) |
                Measure-Object -Maximum
            if ($longest.Count -gt 0) { $sampleWords = "$($longest.Maximum.ToString('0', $invariant)) ms" }
        }
        $line = ("| $($leg.Name), $($leg.Label) | $outcome | $class | $($renderer.Replace('|', '/')) | $enabled | $processors | $gapWords | " +
            "$beatWords | $wholeGapWords | $wholeBeatWords | $seenWords | $sampleWords | $hostWords |")
        Write-Host $line
        $summary += $line
    }
    $summary += '', ('Read beside one another: A against C is what the drawn output demands (the processors over the hold); A against B ' +
        'is who loses at each class, never how much the child burns; the stall needs the test host below the child''s class (the last ' +
        'column). Processors over the hold near 4 is all four of the runner''s; a probe gap or beat gap of a second or more, or a ' +
        'sample far over 1,000 ms, is the starvation runs 487, 488 and 490 recorded; C quiet is the suite as it now runs ' +
        '(docs/round2/CARRYOVER.md, fix-ci-nodehost-measure and fix-ci-nodehost-mend).'), ''
    if ($env:GITHUB_STEP_SUMMARY) { $summary | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8NoBOM }
    if ($broken.Count -gt 0) { Write-Host "::error::$($broken -join '; ')"; exit 1 }
    exit 0
}

if ($PriorityCost) {
    if ($env:D3D12_FILTER -or $env:HANGPROOF -eq 'true' -or $env:NODEHOSTAB -eq 'true') {
        throw 'the run was dispatched with prioritycost and another input (d3d12, hangproof or nodehostab): say one'
    }
    Write-StepPriority
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $root = Join-Path (Get-Location) 'tests/TestResults/prioritycost'
    if (Test-Path $root) { Remove-Item $root -Recurse -Force }
    New-Item -ItemType Directory -Path $root | Out-Null
    # The probe's project file is kept as PlayMap.PriorityProbe.csproj.in so no *.csproj search of the tree meets it; it is built from a
    # copy outside the checkout, where the tree's Directory.Build.props does not reach, and references this checkout's Core and
    # Platform.Windows by PlayMapCheckout (ending in a separator: '/', which MSBuild reads on Windows too and which no quoting of the
    # argument can take for an escape), so the class the burner claims is the product's own claim. It is built with no server left to
    # outlive it into the legs: -nodeReuse:false (MSBuild's worker nodes end with the build), -p:UseSharedCompilation=false (the
    # compiler runs in the build, no VBCSCompiler), and the MSBuild server off for this step (DOTNET_CLI_USE_MSBUILD_SERVER=0; it is off by default, said here so a runner that turns it on does not).
    $probeDir = Join-Path $env:RUNNER_TEMP 'priority-probe'
    if (Test-Path $probeDir) { Remove-Item $probeDir -Recurse -Force }
    New-Item -ItemType Directory -Path $probeDir | Out-Null
    Copy-Item tools/priority-probe/*.cs -Destination $probeDir
    Copy-Item tools/priority-probe/PlayMap.PriorityProbe.csproj.in -Destination (Join-Path $probeDir 'PlayMap.PriorityProbe.csproj')
    $project = (Resolve-Path (Join-Path $probeDir 'PlayMap.PriorityProbe.csproj')).Path
    $checkout = (Get-Location).Path.TrimEnd('\', '/') + '/'
    $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
    dotnet build $project -c $TestConfiguration "-p:PlayMapCheckout=$checkout" -nodeReuse:false -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw "the priority probe did not build ($LASTEXITCODE)" }
    # Run as its own exe, so the machine sampler names its processes PlayMap.PriorityProbe (followed by pid, as every row is).
    $exe = Join-Path $probeDir "bin/$TestConfiguration/net10.0/PlayMap.PriorityProbe.exe"
    if (-not (Test-Path $exe)) { throw "the priority probe built no $exe" }

    # The node legs' node: tools/PlayMap.Node built from this checkout as the windows job builds it, with no build server (as the probe),
    # run as its own exe (the sampler names it PlayMap.Node, followed by pid as every row is), with Mesa's opengl32.dll and llvmpipe
    # beside the exe (the job's Mesa step unpacked them into mesa/): the runner has no GPU, so every draw the node makes is Mesa's on
    # the processors. FFmpeg's LGPL libraries are the node's media backend (PLAYMAP_FFMPEG_DIR, the job's env).
    $nodeProject = (Resolve-Path tools/PlayMap.Node/PlayMap.Node.csproj).Path
    dotnet build $nodeProject -c $TestConfiguration -nodeReuse:false -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw "the node did not build ($LASTEXITCODE)" }
    $nodeExe = Join-Path (Split-Path $nodeProject) "bin/$TestConfiguration/net10.0/PlayMap.Node.exe"
    if (-not (Test-Path $nodeExe)) { throw "the node's build made no $nodeExe" }
    foreach ($dll in 'opengl32.dll', 'libgallium_wgl.dll') {
        if (-not (Test-Path "mesa/$dll")) { throw "mesa/$dll is not there: the job's Mesa step unpacks it before this one" }
        Copy-Item "mesa/$dll" (Split-Path $nodeExe)
    }

    # The node legs' clips, made before the legs by the pinned FFmpeg's hap encoder as the suites make HAP media (the GPL ffmpeg.exe
    # of the job's FFmpeg step, .ffmpeg/bin; never a downloaded clip): four HAP Q clips of 3840 x 2160 at 60 fps, one second each
    # (each a loop of 60 frames), FFmpeg's testsrc2 with its hue turned by a quarter turn more for each, so no two are one file (the
    # node's library keeps one item per content hash), each frame in 16 chunks, the product's own recipe for a frame that wide
    # (Recipe.ChunksFor), so the node's HAP workers share each frame's second stage (FFmpeg's default of one chunk leaves them idle).
    # Four 4K sources, one 64 x 36 output each, is the heaviest set this job runs. Read on this tree's 4-processor Linux bench (Mesa
    # llvmpipe under Xvfb, no class claimed, 5 s windows): the node used about 3.1 processors, Mesa's llvmpipe threads about 2.2 of
    # them, the HAP workers and decode threads about 0.56, at 8 to 14 frames a second; one clip alone about 3.7 processors, llvmpipe
    # about 3.1 of them. So on a runner with no GPU the node's demand is mostly Mesa's draw, and the papers read the node's threads
    # by group from its own rows.
    $clips = Join-Path $env:RUNNER_TEMP 'priority-clips'
    if (Test-Path $clips) { Remove-Item $clips -Recurse -Force }
    New-Item -ItemType Directory -Path $clips | Out-Null
    $ffmpeg = (Resolve-Path '.ffmpeg/bin/ffmpeg.exe').Path
    for ($k = 0; $k -lt 4; $k++) {
        $hue = ($k * 90).ToString($invariant)
        & $ffmpeg -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=s=3840x2160:r=60:d=1' -vf "hue=h=$hue" -c:v hap -format hap_q -chunks 16 (Join-Path $clips "clip$k.mov")
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg did not make clip $k ($LASTEXITCODE)" }
    }
    Get-ChildItem $clips | ForEach-Object { Write-Host "clip $($_.Name): $($_.Length) bytes" }

    # The system's own kernel trace tools, read and said (a lighter sampler than this one would be a trace of the scheduler's context
    # switches): whether each is on the runner and where. None is used by this dispatch (readings.csv, which the probe's reader reads).
    $readingsCsv = Join-Path $root 'readings.csv'
    Set-Content -Path $readingsCsv -Value 'utc,what,read' -Encoding utf8NoBOM
    foreach ($tool in 'wpr.exe', 'logman.exe', 'xperf.exe', 'tracelog.exe') {
        $found = Get-Command $tool -ErrorAction SilentlyContinue
        $read = if ($found) { "on the runner at $($found.Source); not used by this dispatch" } else { 'not on the runner''s path' }
        Write-Host "kernel trace tool $tool`: $read"
        Add-Content -Path $readingsCsv -Value ((@([DateTime]::UtcNow.ToString('o', $invariant), "kernel trace tool $tool", $read) | ForEach-Object { "$_" -replace '[,\r\n]+', ' ' }) -join ',') -Encoding utf8NoBOM
    }

    # The build's servers: every MSBuild, VBCSCompiler and dotnet process alive after the build, then `dotnet build-server shutdown`
    # (MSBuild's nodes, the compiler's server and Razor's), then every one still alive, by name and pid, in the log and in the
    # summary (servers.csv, which the probe's reader reads); none is expected after either. A reading, never a failure.
    $serversCsv = Join-Path $root 'servers.csv'
    Set-Content -Path $serversCsv -Value 'utc,when,alive,words' -Encoding utf8NoBOM
    function Write-BuildServers([string] $When, [string] $Words) {
        $alive = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(msbuild.*|vbcscompiler|dotnet)$' } |
                Sort-Object Id | ForEach-Object { "$($_.ProcessName) (pid $($_.Id))" })
        $said = if ($alive.Count -eq 0) { 'none' } else { $alive -join '; ' }
        Write-Host "build servers $When`: $said$(if ($Words) { " ($Words)" })"
        Add-Content -Path $serversCsv -Value ((@([DateTime]::UtcNow.ToString('o', $invariant), $When, $said, $Words) | ForEach-Object { "$_" -replace '[,\r\n]+', ' ' }) -join ',') -Encoding utf8NoBOM
    }
    Write-BuildServers 'after the build' ''
    # The shutdown runs under a deadline of its own, so one that waits on a dead server's pipe ends in a row of words and the legs go on.
    $shutdown = Invoke-WithDeadline -Name 'dotnet build-server shutdown' -FileName (Get-Command dotnet).Source -Arguments @('build-server', 'shutdown') -Deadline ([TimeSpan]::FromMinutes(1))
    $shutdownWords = if ($shutdown.Ended) { "dotnet build-server shutdown answered $($shutdown.ExitCode)" } else { 'dotnet build-server shutdown ran past its deadline of 1 min and was stopped' }
    Write-BuildServers 'after the shutdown' $shutdownWords

    # The quiet start: before the calibration and the first leg, the machine's whole processor time (\Processor(_Total)\% Processor
    # Time, the sampler's own counter, over one second a reading) is waited on until it reads under half a logical processor (50 %
    # over the logical processors: 12.5 % on four) for 5 readings in a row, at most 90 s. Half a logical processor sits
    # above a quiet machine's unnamed load and below one logical processor of steady load; 5 s in a row is no one quiet second
    # between two busy ones; the job keeps inside its 30 minutes with the 90 s bound (docs/round2/CARRYOVER.md says what each was
    # chosen against). Each reading, with the three busiest processes then (outside _Total and Idle), goes to quiet.csv, which the probe's reader reads; the
    # bound reached is said and never fails the job. Get-Counter missing or failing is a row of words, and the legs go on.
    $quietCsv = Join-Path $root 'quiet.csv'
    $logical = [Environment]::ProcessorCount
    $threshold = 50.0 / $logical
    $needed = 5
    $bound = 90
    Set-Content -Path $quietCsv -Value 'utc,elapsed_s,processor_pct,threshold_pct,in_a_row,needed,bound_s,top_processes,outcome' -Encoding utf8NoBOM
    $quietClock = [Diagnostics.Stopwatch]::StartNew()
    $inARow = 0
    $outcome = ''
    while ($outcome -eq '') {
        $total = ''
        $top = ''
        $words = ''
        try {
            $problems = $null
            $read = Get-Counter -Counter @('\Processor(_Total)\% Processor Time', '\Process(*)\% Processor Time') -SampleInterval 1 -MaxSamples 1 -ErrorAction SilentlyContinue -ErrorVariable problems
            if ($problems) { $words = "$($problems[0].Exception.Message)" }
            $points = if ($read) { @($read.CounterSamples | Where-Object { $_.Status -eq 0 }) } else { @() }
            $whole = @($points | Where-Object { "$($_.Path)".ToLowerInvariant().Contains('\processor(_total)\') })
            if ($whole.Count -gt 0) { $total = [double]$whole[0].CookedValue }
            $top = (@($points | Where-Object { "$($_.Path)" -match '\\process\(([^)]*)\)\\' -and $Matches[1] -notin @('_total', 'idle') } |
                        Sort-Object CookedValue -Descending | Select-Object -First 3 | ForEach-Object {
                            $name = if ("$($_.Path)" -match '\\process\(([^)]*)\)\\') { $Matches[1] } else { '' }
                            $share = ([double]$_.CookedValue / $logical).ToString('0.0', $invariant)
                            "$name=$share%"
                        }) -join '; ')
        }
        catch { $words = $_.Exception.Message }
        if ($total -is [double] -and $total -lt $threshold) { $inARow++ } else { $inARow = 0 }
        $elapsed = $quietClock.Elapsed.TotalSeconds
        if ($inARow -ge $needed) { $outcome = 'quiet' }
        elseif ($elapsed -ge $bound) { $outcome = 'the bound reached, not quiet' }
        elseif (-not (Get-Command Get-Counter -ErrorAction SilentlyContinue)) { $outcome = 'not read: Get-Counter is not on this runner' }
        $pct = if ($total -is [double]) { $total.ToString('0.0', $invariant) } else { '' }
        Add-Content -Path $quietCsv -Value ((@([DateTime]::UtcNow.ToString('o', $invariant), $elapsed.ToString('0.0', $invariant), $pct,
                        $threshold.ToString('0.0', $invariant), "$inARow", "$needed", "$bound", $(if ($words) { "$top (words: $words)" } else { $top }), $outcome) |
                    ForEach-Object { "$_" -replace '[,\r\n]+', ' ' }) -join ',') -Encoding utf8NoBOM
        if ($outcome -eq '' -and $total -isnot [double]) { Start-Sleep -Milliseconds 1000 }
    }
    Write-Host "the quiet start: $outcome after $($quietClock.Elapsed.TotalSeconds.ToString('0.0', $invariant)) s (under $($threshold.ToString('0.0', $invariant)) % for $needed readings in a row, at most $bound s; each reading in $quietCsv)"

    $broken = @()
    # The legs' order is the probe's (one line each: its place, its leg and its folder), never written again here.
    $order = @(& $exe order)
    if ($LASTEXITCODE -ne 0 -or $order.Count -eq 0) { throw "the priority probe gave no order of legs ($LASTEXITCODE)" }
    $legs = @(foreach ($line in $order) {
        if ("$line" -notmatch '^(\d+) (\S+) (leg-\S+)$') { throw "the priority probe's order has a line that is not 'place leg folder': '$line'" }
        [pscustomobject]@{ Place = [int]$Matches[1]; Name = $Matches[2]; Folder = $Matches[3] }
    })
    # Each leg's window is 20 s after a 3 s lead (about 25 s a leg on the runner; a node leg about 50, its node's start, imports and
    # first decoders before the victim); the probe bounds a leg at 60 s for each ready file, 90 s for the node's up line and 60 s for
    # each of its steps to work, and 90 s after the window, so a leg the runner holds longer than that is stopped and said; each leg's
    # deadline (4 min) is past a synthetic leg's bounds, for a probe that hangs, but not past a node leg's (summed, about 9 minutes:
    # the up line 90 s, four imports and an open at 20 s an ask, 60 s for the imports and 60 s for the decoders, the ready file 60 s,
    # the lead and window 23 s, 90 s after it, 60 s for the stamps and 10 s for the node's exit): a node leg that slow is stopped here
    # as having run past its deadline, its node with it (the probe's tree), rather than broken with the probe's own words. The legs together are held to a budget of 34 minutes from the
    # calibration, with the reader's 2 after it: with the checkout and the SDK, FFmpeg and Mesa, the node's and the probe's builds
    # (with no shared compiler), the clips and the quiet start (at most 90 s), the job stays inside its 50. The order's 34 legs take
    # about 18 minutes, so the job about 28 in a normal run. A leg is started only while the budget still holds its deadline; the legs it
    # cannot hold are not run, and said.
    $budget = [TimeSpan]::FromMinutes(34)
    $legDeadline = [TimeSpan]::FromMinutes(4)
    $spent = [Diagnostics.Stopwatch]::StartNew()
    $nodeLegs = @($legs | Where-Object { $_.Name -like 'node-*' }).Count
    Write-Host "the legs: $($legs.Count) in the probe's order ($(($legs | ForEach-Object { "$($_.Place) $($_.Name)" }) -join ', ')), about $([math]::Ceiling((($legs.Count - $nodeLegs) * 25 + $nodeLegs * 50) / 60)) minutes expected, $($budget.TotalMinutes) at most"
    # One sampler for the whole job, up, raised and writing before the calibration and the first leg: started inside a leg it was itself
    # held while a HIGH process burned, so some legs had no row of their first seconds. The probe's reader cuts its rows to each leg by time.
    $csv = Join-Path $root 'machine.sampler.csv'
    $everyCsv = Join-Path $root 'machine.processes.csv'
    $sampler = Start-MachineSampler $csv $everyCsv
    $samplerClock = [Diagnostics.Stopwatch]::StartNew()
    # Its first row of processes is longer than the header alone; past the bound the legs run all the same and the job says so.
    while ($sampler -and -not $sampler.HasExited -and $samplerClock.Elapsed.TotalSeconds -lt 60 -and
        -not ((Test-Path $everyCsv) -and (Get-Item $everyCsv).Length -gt 512)) { Start-Sleep -Milliseconds 250 }
    if ((Test-Path $everyCsv) -and (Get-Item $everyCsv).Length -gt 512) { Write-Host "the sampler was writing $($samplerClock.Elapsed.TotalSeconds.ToString('0.0', $invariant)) s after its start, before the first leg" }
    else { Write-Host '::warning::the machine sampler had written no process row before the first leg: who else ran may not be read' }
    try {
        $run = Invoke-WithDeadline -Name 'the calibration' -FileName $exe -Arguments @('calibrate', '--out', $root) -Deadline ([TimeSpan]::FromMinutes(2))
        if (-not $run.Ended -or $run.ExitCode -ne 0) { $broken += "the calibration (exit $($run.ExitCode))" }
        else {
            foreach ($leg in $legs) {
                if ($budget - $spent.Elapsed -lt $legDeadline) {
                    $left = @($legs | Where-Object { $_.Place -ge $leg.Place } | ForEach-Object { "$($_.Place) $($_.Name)" })
                    $broken += "not run, the step's budget of $($budget.TotalMinutes) minutes spent after $($spent.Elapsed.TotalMinutes.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture)): legs $($left -join ', ')"
                    break
                }
                Write-Host "::group::leg $($leg.Place) $($leg.Name)"
                # Every leg is given the node and its clips; only a node leg starts it.
                $run = Invoke-WithDeadline -Name "leg $($leg.Place) $($leg.Name)" -FileName $exe -Deadline $legDeadline -Arguments @(
                    'leg', '--out', $root, '--run', "$($leg.Place)", '--seconds', '20', '--lead', '3', '--node', $nodeExe, '--clips', $clips)
                Write-Host '::endgroup::'
                # The leg's own row says why it is broken (no files, a process that did not start or did not read back its class, a
                # deadline); exit 1 is that, any other end is the probe's own failure. A burner that came only after the window is the leg's
                # named outcome, exit 0: a reading of what the machine held, said here and in the summary, and never what fails the job.
                $legCsv = Join-Path $root "$($leg.Folder)/leg.csv"
                $row = if (Test-Path $legCsv) { @(Import-Csv $legCsv) | Select-Object -First 1 } else { $null }
                if (-not $run.Ended) { $broken += "leg $($leg.Place) $($leg.Name) ran past its deadline" }
                elseif ($run.ExitCode -ne 0) {
                    $words = if ($row) { $row.words } else { "no leg row (exit $($run.ExitCode))" }
                    $broken += "leg $($leg.Place) $($leg.Name)`: $words"
                }
                elseif ($row -and $row.outcome -eq 'late burner') { Write-Host "::warning::leg $($leg.Place) $($leg.Name)`: $($row.outcome), $($row.words)" }
            }
        }
    }
    finally { Stop-MachineSampler $sampler $csv }
    $read = Invoke-WithDeadline -Name 'the reader' -FileName $exe -Arguments @('read', '--out', $root) -Deadline ([TimeSpan]::FromMinutes(2))
    if (-not $read.Ended -or $read.ExitCode -ne 0) { $broken += "the reader (exit $($read.ExitCode))" }
    $summary = Join-Path $root 'summary.md'
    if ($env:GITHUB_STEP_SUMMARY -and (Test-Path $summary)) {
        Get-Content $summary | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8NoBOM
    }
    if ($broken.Count -gt 0) { Write-Host "::error::$($broken -join '; ')"; exit 1 }
    exit 0
}
