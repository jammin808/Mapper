# Roadmap

*A prioritised roadmap for PlayMap. Effort and impact are **estimates**. Evidence for each item is in docs/COMPETITIVE.md, docs/UX.md and docs/XR.md. Time targets live in one place: docs/UX.md §5.0.*

## 0. Where we are, and the rule that governs everything

**Round 3 is the round under way.** Its spine is on main, and its packages build on it in four waves: the installed,
Windows-native node on Direct3D 12 and the desk's guided workflows (Round 3, below; docs/round3/PLAN.md). Today PlayMap is one
exe, run from a folder or installed per machine under a supervising service, that draws through a rendering hardware interface
with OpenGL behind it.

**Round 2 is merged.** Every package of its plan (docs/round2/PLAN.md) is on main, built and tested on CI's Linux and Windows
jobs. What it does is below and in each item's **Built** note; what only real hardware or a real show can prove is under **Lab
only**; the fixes it leaves open are under **Open fixes**; its integrator's notes, with the owner's calls and their answers in one place, are in
docs/round2/CARRYOVER.md.

**Merged and tested:**
- The ten modules — assistant, calibration, network, mapping maths, media, scanning, projector control, render, vision and the desk.
- The engine host: `PlayMap engine [headless]` composes the real media, render, network and scan backends; the scan runner, projector control and the assistant run inside it. The desk starts and watches this machine's engine, or attaches to a node on the network over the line wire; its demo engine stays for offline use.
- The round-2 work, built on one spine (the model, the catalogue's rows, the engine's hooks, topics and STATE keys): show safety — Show Mode, locks, panic, the master, the GO fence and preflight, with blind edit (one draft per node, diffed in field words, landed as one undo step at a show boundary), sound on the air and fades and dips on a GO by hand (docs/SHOW.md); the sync group — the leader clock slewed, stepped and held, anchors and the group's air carried to followers with each member's receipt, the group's frame lock, vblank reports and the leader's board with its verdict, the group's air latency (`SYNC LATENCY`, stated or the largest display latency its nodes report) written through every member's outputs, and `SHOW ARM|DISARM ALL` and `PREFLIGHT ALL` across the group (docs/SYNC.md); outputs — the presenter seam, vblank truth and the frame lock, the Direct3D 11 flip-model path on Windows as an explicit, experimental choice (`PRESENT PATH DXGI`; AUTO is OpenGL) with its fuse, and per-output latency held to the slowest display with the node's air latency (docs/OUTPUT.md); the HAP family on the GPU, written straight into the render context's upload arena, and the decode-path ladder — every decoder saying the path its frames come by, VAAPI frames imported by dmabuf and D3D11VA on the renderer's own device under its one lock where the renderer can take them, else copy-back or software with the words why (docs/DECODE.md); OSC, MIDI, Art-Net and sACN input with bindings (docs/CONTROL.md) and timecode chase (docs/TIMECODE.md); Companion — the node's side and the Companion 5.1 module, its actions, feedbacks and presets built from the node's verbs, STATE and every section of its index over the paired line wire, a risky line's key held or pressed twice (docs/COMPANION.md); ISF effect chains (docs/EFFECTS.md); audio analysis, the beat clock and the modulation bus (docs/AUDIO.md); content — the GPU particle field, raymarched fractals, reactive scenes, stings and looks (docs/CONTENT.md); the wall — pixel quads, the edit overlay with each cursor's latency measured to the frame that draws it, the first map witnessed by the render host, the projector's view through its output's lens, the score, the calibration ledger, and re-solving only the projector that moved, from its pins or from a calibrated camera's look at its dots, its pins and pixel quads re-seated and an automatic blend solved again (docs/CALIBRATION.md); camera auto-align of flat screens, with each output's white and level matched, one output rescanned onto the canvas the others show, a verify pass and a score on every run, and a guard that names a projector whose own geometry or edge blend fights the measured correction (docs/ALIGN.md); fleet health and the board, and a hot backup that mirrors its primary's show, files, clock, transports and air to the frame, takes the air over by epoch with a press (`FAILOVER`), the old primary fencing itself, hands the show back (`FAILBACK CONFIRM`) and lets a group's follower take the lead (`FLEET PROMOTE`) (docs/FLEET.md); LED pixel mapping (docs/LED.md); video in and out over OMT, NDI and Spout (Windows) — live inputs received once, with tally, backups and a loss policy, and sends packed on the GPU that follow the air (docs/VIDEO.md); optimise on import — HAP versions of a clip made by the show's rules with PlayMap's own GPU encoder in a worker process, kept beside the source (docs/OPTIMISE.md); facades — a site frame that keeps millimetres in a survey's coordinate system, survey import of OBJ, PLY, glTF, LAS, E57 and XYZ off the control lane (decimated or thinned, one undo step), total-station control points that check the model and give pins their points, long-throw solves with lens and position priors that lock the zoom from the lens when the pins cannot carry it (only a lock the lens put there asked again), sites named by their EPSG system with geodesy from the published series, projector stacks aligned to their master's picture from one camera place and colour-matched through the ledger, blended as one projector, the rest of the building dimmed to a stack's remaining light when a member fails, the light plan and the facade guide (docs/FACADE.md, docs/MAPPING.md); and scans from many places — views added `INTO` a scan from a capture camera, a phone or a folder a tethered camera or a person shoots into, every view of every projector solved together (holding the projectors that did not move, dropping a view that disagrees, carried by a move of the site frame), a depth map per projector, one stage mesh and regions joined across projectors, the scan's views and solve kept on disk and read back after a restart, and its measured regions suggested as surfaces that only a person's `APPROVE` makes (docs/SCAN-MULTIVIEW.md, docs/PHONESCAN.md, docs/wire/multiscan.md); and the desk's controls for that work — a show strip (the Ready light, ARM with no password, PANIC that never opens a dialog, Blackout), every control greyed before the press with the node's own words, door by door (pairing, the fleet, the show's gate with the desk's own blind draft, the locks by what an edit changes), Lock for the show in every object's menu, an attention bar, four drawers, a card for every package's STATE from its descriptor, Add effect, Modulate, Bind, Optimise and Use input entries built from the node's own answers, and previews read from the ring the node names for each view, and from no other file (docs/DESK.md, docs/WIRE.md "Previews").

That work spans items from Rounds 1–4 and the mid term; a **Built** note on an item below says what main has of it, and a **Lab
only** note what waits for real hardware. Camera auto-align and the content package have no item of their own.

**On the desk:** views of its own for this work — the readiness light (the worst of the show's preflight, the fleet and the sync group, the group's part the node's own `sync.light`), the blind chip and its panel (diff, commit now or at the next item, discard, the draft drawn in MAP through the views' own path), Health ▸ Fleet (machine cards with stale and gone colours, the backup's FAILOVER held to confirm), Health ▸ Preflight (a Fix per row), Health ▸ Calibration (score cards with a Fix per term, the history strip's Recall), MAP's quad tool with corner nudges in wall pixels and the overlay on the wall, and the first-light guide (docs/DESK.md). A line a Companion key holds to confirm is held on every desk button that sends it and pressed twice in any menu (3 s of the desk's clock), the transport's Stop, the panic banner's Clear and the master excepted (sent at every press); the views' and the overlay's leases are renewed on the desk's clock.

**Not on the desk:** wire-only — the effects browser and inspector, modulation sockets, tempo, bindings and learn, timecode, LED fixture placement and patching, optimise jobs, live inputs and sends, the phone scan path, align, the facade guide, the sync and framelock tab, the present path chips (`PRESENT PATH`), the per-output panic plans (`PANIC SET`), Companion decks, the content library, the machine platform's claims, identity and driver lock (`MACHINE SET`, `MACHINE LOCK`) and the effect quarantine (`FX RELEASE`): their STATE shows on the desk's cards, their verbs run from the cards, the generated right-click entries and over the wire, HTTP, MCP and bindings. The blind draft's ON GO and AT commits run over the wire. The desk has no console yet, so the facade's lines that take the operator's values (`SITE ORIGIN`, `SITE POINTS`, `SURVEY IMPORT`, a `PROJECTOR PRIOR` with a value, `STACK NEW`, `STACK ALIGN`, `STACK MATCH`) and `PLAN LIGHT`, which have no desk control, go over the wire, HTTP, MCP, Companion and bindings; a stack's card holds its list, its failover and its REMOVE. A card's `APPROVE`, pressed twice on a Companion key, is pressed once on the desk (the owner's call). A Recall the node refuses because the target stands as that result already (just after it was recalled) is offered: CALIBRATION HISTORY does not say which result a target stands as. The desk has no PANIC pulse and no master level bar; Simple hides nothing; the PLAY bin is not a panel of its own; a drag the gate refuses still moves on screen while its steps are not sent. The direction is a typed console beside the menu bar and the right-click menus, with every command and feature reached from the menus and never only by typing (wp3-desk-shell, `MenuCoverageTests`).

**CI:** every push builds the whole solution in Release, the desk included, with the analyzers on and runs every test project to its end on Linux (Mesa llvmpipe under Xvfb, FFmpeg 9.0.2's LGPL shared build (`lgpl-shared`, the one the installer carries) pinned by its hash under every decode test, its GPL command-line build on the path only to encode test media, no libva and no system OpenAL, as on a bare machine) and on Windows (OpenGL 3.3 from a hash-pinned Mesa llvmpipe beside every test host, since the runner has no GPU; the same FFmpeg build; no audio endpoint; the Windows-only render and media code on WARP: the DXGI presenter, Spout's round trip, the D3D11VA device). The native test doubles — the fake NDI runtime and libvmx, which OMT loads — are compiled on all three test jobs (on Windows with the runner's LLVM clang), and a double that does not build fails its tests with the compiler's words instead of skipping them (`PLAYMAP_NATIVE_REQUIRED`). The Linux job installs Playwright's Chromium, at the version `tests/e2e/phonescan` locks, and runs the phone camera page's checks in it; a missing browser fails them (`PLAYMAP_BROWSER_REQUIRED`). A build ends with its compiler, never with the compiler's pipes, which a process it starts can hold, and one past 3 minutes is stopped with its words. A test host that hangs is stopped after 5 minutes with a mini dump the runtime writes, and a failed job prints every managed thread's stack from it (dotnet-dump, pinned by its hash), so a stall before the first test, in discovery or a fixture, is named as a hung test is; shown on Linux (a stalled discovery's dump read to the build under the attribute's constructor). On Windows the dump comes through `VSTEST_DUMP_FORCENETDUMP`: the dispatched `hangproof` run (481) showed blame ends a host that never ends at 60 s with it and without it, and dotnet-dump names the test from its dump, so it stays (run 479's 85-minute Windows test step stays unexplained). Whatever blame does, the Windows jobs end at 60 minutes (`windows`: every suite but the engine's) and 75 (`windows-engine`: the Engine suite, on a runner of its own beside it) and each project's `dotnet test` there at a deadline of its own (`tools/ci-tests.ps1`: 10 minutes, 60 for Engine), its process tree printed and stopped and the project failed as `<name>(deadline)`; and every test host on all three writes a scheduling probe's rows (wake overshoot, pool dispatch latency, pool counts and completions, the collector, the process's time and a second thread's beat every 50 ms), the node host test the child engine's start times, and the Windows step a machine sampler's rows (memory, paging, disks, processors), which the jobs upload: measurements no governor follows without a reading. The tests' media are made at test time with LGPL-compatible encoders (R0.7). A test whose subject exists on one platform only carries that platform's category (`Category=Linux`, `Category=Windows`) and is skipped on the other with the words (EGL, GLX, dmabufs and VA-API on Linux; DXGI, Spout and D3D11VA on Windows). After the .NET suites the Linux job runs the Companion module's type check, lint and tests — its end-to-end test against the job's own engine — and Companion's module check. Each project's result is counted on its own, so one failure hides no other; the Windows job also publishes the portable exe, as the artifact `PlayMap-<MAJOR.MINOR.PATCH>.<build>-win-x64-unsigned` with its notices and `SHA256SUMS`, held by `LicenceTests` to its licences. Another job, on `windows-2025` and elevated, builds the unsigned Inno Setup installer and the one numbered before it and proves its life cycle on the runner (`InstallerTests`: the licence page, install, upgrade from the build before, a downgrade refused, the armed and silent refusals, uninstall), uploaded as `PlayMap-<MAJOR.MINOR.PATCH>.<build>-win-x64-unsigned-installer` with its `SHA256SUMS` and `SHA256SUMS.payload`; it is a hard gate for every merge (docs/round3/PLAN.md §5.4 item 5). Every CI build is numbered from its run number, less `PlayMapRunBase`, and its commit (README, "Versions"); the Linux job and the two Windows test jobs each read the stamp back from what they built straight after the build (and the `windows` job again from the published exe's version resource), refuse one that is not this run's, and write it to their summaries (`tools/ci-stamp.ps1`).

**Lab only** (built in code and tested on CI, not yet proven on real hardware or a real show). No lab exists yet (the rule
below), so none of these has run; each is reported not run, never passed. The tests run on Mesa llvmpipe
(under Xvfb on Linux, through WGL on Windows), on the scan, align and stage simulators and on a scripted frame-lock board; OMT runs
for real over loopback, and NDI against a fake runtime the tests compile, on Linux and on Windows; the Companion module runs in
Companion's own host layer against a fake node and the real engine; the NVAPI tier, WASAPI, WinMM, the DXGI flip path, Spout and
D3D11VA are compiled on Linux and run by the Windows CI job, which has no GPU (WARP); VAAPI decode compiles here (no VA driver) and
its dmabuf import half runs on Mesa; a sync group's nodes run in one process on loopback, on a manual clock with synthetic vblanks.
The lab checks still to do:
- GPUs and Windows: a DXGI start, its frame statistics and independent flip on NVIDIA, AMD and Intel GPUs; D3D11VA and VAAPI decode
  imported on real GPUs (and the device lock under a decoder's load); Spout with Resolume and TouchDesigner; HAP layer counts per
  GPU; per-output latency on displays of different lag; a precise Windows thread time — the time-stamp counter's frequency from the
  platform, never a rate measured against the stopwatch, and a thread's cycles at it against its work — on bare metal and on a
  Windows 11 node with Memory Integrity on (Windows then runs as Hyper-V's root partition), under the machine platform's timer
  claims (L22; until it passes, a Windows thread time is its clock ticks, and the survey slice's budget there is proven by the
  stopwatch and shown, not proven, by the ticks, docs/FACADE.md); the machine platform's claims against frame time on NVIDIA, AMD
  and Intel nodes, a hybrid Intel CPU and a dual-CCD CPU (L10), and its edition rows and claims on a clean Home node (L23); the show
  machine's node figure: the priority probe's node legs (`tools/priority-probe`, kind `node`: PlayMap's own node playing HAP clips at
  its process class HIGH and at NORMAL, alone and beside a Normal burner on every logical processor) on the show laptop with its own
  GPU and the desk in the foreground, which a CI runner (no GPU, Mesa's llvmpipe drawing inside the node) cannot stand for; its pass
  mark is the probe's own, which sets none on a figure (every number it writes is a reading, never a pass mark: a leg is whole when
  the node came up, took the class asked, got to work and, on Windows, read that class back), so the line is its legs run whole
  and their readings kept for the owner's call on the node's class.
- The installed node: on IoT Enterprise LTSC 2024, auto-logon, the supervisor starting the engine in the show user's session after
  a cold boot (M9), Shell Launcher and an upgrade refused while armed (L11); the unsigned installer on clean Home and Pro as a
  person meets it — SmartScreen, UAC and Smart App Control (L18); ReadyToRun's first ten minutes (L21); the local show account,
  auto-logon and the supervisor on a clean Home node (L23's install part, docs/round3/lab/L23.md); whether the show account's right
  reaches the engine's token after its next sign-in (docs/INSTALL.md).
- Runtimes and SDKs loaded at run time: a real NDI runtime (the user's own install); the NVAPI tier on a sync board.
- Devices: a real projector, and a Panasonic's answers to the double-correction guard's reads; a real camera scan (from one place
  or many, through a capture camera, a phone or a tethered camera's folder), a camera re-solve and a colour match through a real
  camera; real phones; real LED nodes; the Companion module in a running Companion with a deck.
- Files from others: HAP R and HAP HDR files from other encoders; scanner E57 and LAS files and a total station's export.
- Shows: a projector solved at 100 m; a sync group across machines, and its air latency across nodes whose displays differ; a power
  cut just after a takeover (the epoch kept on disk); a second machine (the video checklist in docs/VIDEO.md among them).
- People: three operators at the desk in a dark room — whether they read the GO guard, the status shapes and the stale badge, reach
  PANIC under pressure, and find their place and a faulted output after a desk restart (L19, docs/round3/lab/L19.md).

**Open fixes** (the detail of each but the last seven is in docs/round2/CARRYOVER.md):
- An optimise pause whose knobs reach the worker before its encode thread has woken for the governor's let-go stays pending, with
  no "paused at frame" row, while STATE says held: the thread's hold waits on an event that a reset before it ran leaves unset. A
  worker that says every let-go it takes closes it.
- `PROJECT SAVE` to a new folder writes the project file alone: the alignment runs and scans kept beside the project stay in the
  old folder, and the next edit finds their files missing.
- `SCAN START` is not refused while an `ALIGN RUN` shows patterns (`ALIGN RUN` refuses a running scan).
- A sound input opens under the capture hub's lock, so a device whose open never returns holds every other open and the hub's
  stop; the open needs a bound.
- No verb accepts a changed fleet pin (preflight's row names `keys/fleet-pins.json`).
- A canvas's own effect chain is stored and not drawn, and STATE says so; its layers' chains draw.
- The desk's throttle sends what it coalesced to the link it holds when it flushes, so a line queued just before the desk attaches
  to another node goes to that node.
- CALIBRATION HISTORY names no `standsAs` per row, so the desk offers a Recall the node refuses.
- On Windows the survey import's lane slice is proven by the stopwatch alone: a tick read bounds a slice the lane thread ran in one
  stretch with no tick charged to an interrupt, so a slice the stopwatch reads over the budget passes on its ticks unproven, and
  the Perf twin's 10 ms fails on a stall inside a slice; the Windows job runs the tick measure and passes both slice tests. A
  precise Windows thread time (L22) closes it.
- A stage drawing (docs/DRAWING.md) is taken in with its zero at the stage's zero: a drawing read onto a stage that is already
  scanned or calibrated needs an `AT <x> <y> <z> TURN <deg>` on `DRAWING READ`, which is not built. Left out besides: projectors
  as objects (MVR says no direction, lens or raster), an MVR's fixtures (LED's), materials, a drop on MAP, replacing a piece whose
  shape has changed, MVR out and the live MVR exchange. No drawing with a video screen or a projector in it has been read, and on
  the show laptop none at all.
- Delivery packages (docs/PACKAGES.md), what stands open beside what that paper leaves out:
  - A place that shows a title itself is black from `PACKAGE USE … NOW` until the new title's first picture is decoded: 10 to 16 ms for a title
    of 64 × 36 on the build machine, not measured at a wall's size, on a cold disk or on a show machine. Opening the new title before the edit
    closes it.
  - On a second machine `MEDIA OPTIMISE` looks for a package's pictures where the show was made (`OptimiseService.SourcePath`) and finds none.
    Asking the media backend, as the player does, closes it.
  - `PREFLIGHT` has no line for the full depth, so nothing reads a package whole again but its import. A depth on the line closes it.
  - The restart reads an approval by the package it names and not the files again, so it says `unproved`.
  - A second machine is told "copy the folder" of a sequence where the words come from `SequenceHere`, a package's title among them.
- Pictures of the stage (`STAGE STILL`, docs/MAPPING.md) have a light of their own and show none of the projectors' light, and no shadows. Not run, for want of the
  hardware: a set made on the show laptop's graphics card while one output plays; its pass mark is no missed present at 60 Hz. A clip
  that is black inside a canvas an output drew in the same frame is not named among the missing.
- What a first set of pictures of a drawn stage showed, still open: in a still a see-through piece with no content is drawn as a dark
  solid, and the test card prints, under its screen's name, the size it was drawn at in the picture, which is not the screen's own
  (`TestCardPattern.cs`). In MAP's 3D view the card still says "EDITOR" and is stretched on a screen of another shape, and flat pieces
  whose faces share corners in the file shade as if they were round (a mesh without normals is given averaged ones, `GpuCaches.cs`). The
  crew's pictures are not smoothed: their lines are one pixel wide, and the joins of an LED wall's tiles can show in them. The stills'
  light on Direct3D 12 is seen by the online machines only. The picture from the side cuts away what stands before the stage at one
  distance from the eye, so a piece there can be drawn cut through; the crew's grid ends at a straight edge on a wide stage; and a
  scanned model, whose faces look every way, is grainy under the stills' light. Each test card on a screen is painted at the size of the
  picture, up to 8 MB on the graphics card a screen while a set is made (`GeneratorHost.cs` lets it go after 120 frames).
- A model reaches the graphics card in one piece, on the render thread: MAP's 3D view and the first frame of a projector's output hold
  the frame for a large one (2 million triangles: 0.05 to 0.1 s in a release build on the development machine, drawing in software;
  not measured on a graphics card). Pictures of the stage leave such a model out while a picture leaves the node. The mend is in
  `GpuCaches.cs`: its vertices laid out on a compute thread, and the upload in parts.
- A preview's ring (`PreviewRing.cs`) takes its room on the disk page by page as it is written, so on Linux a runtime folder that is
  full ends the process at the first picture of a new view. The pictures of the stage take their ring's room first and end in words;
  the desk's views do not yet.
- A right-click on an imported model in MAP's 3D view opens the menu of empty space: the desk's own pick knows the shapes PlayMap makes
  and no file's (`SceneCache.Pick`).
- `EXPORT CHECK` says nothing of a file that is not there: it reads the project alone, and the export then stops at the first frame that
  needs the file, by its name (`ExportJudge.cs`, `EngineCore.Export.cs`). `EXPORT SHOW` reads every library file first, and names one that is not
  there before it draws.
- Nothing compares the driver or the PlayMap that made a playlist's backup files with the ones here; `set.json` names both (`ExportSets.cs`).
- The room on the disk is not compared with the most a playlist's backup files can take before they are asked for: the desk says that size, and a job
  stops when the disk has 10 GB left (`BackupPanelViewModel.cs`, `ExportService.cs`).
- The sheet beside the backup files names each step as Patterns' desk and VLC 3 call it. Neither was walked with a set, and nothing here notices when
  Patterns renames one (`ExportSheet.cs`). VLC's are from general knowledge; what is still to be walked in Patterns: the black look on F12, a cue played from its start by F12 and its key, Loop ticked when a
  video is taken, and its fade of 0.4 s.
- A full preflight does not read a backup file again whose size and time are what they were when it was read: its green row says so (`ExportHashes.cs`).
- An export's frames are held to the air's on one show and on OpenGL 3.30 only (`ExportEngineTests.cs`). A second small show, with a still, a
  dip, a playlist inside a playlist and a tempo of 90, is not in that proof, and neither is the ES 3.00 leg.
- **Nothing reads what the graphics device says of its errors**, in a node or an export: a call the driver refuses leaves an old or a wrong
  picture with no row in the journal (`GlDevice.TakeErrors` has one reader, the HAP encoder). That hid a fault, now mended in
  `GlDevice.BindTextureId`, which left another unit active when the unit asked for held its texture already: a picture that went up again
  into its own texture was written to the one bound last, a mask, a lens or a blend. It took the pictures that are drawn from the very
  texture they go up to, RGB and grey ones: seen with image sequences, GIF, APNG, FFV1, and PNG and RLE in a MOV; by the code also with
  the timer, a live input that comes as RGB, and HAP on a card without its blocks. The output held an old picture, from the moment a mask
  landed on it, or from its first picture on where two outputs of the same file had a mask each; an export held its first frame. A picture
  no larger than that mask was written into it, so that the mask's output showed its old picture cut and shaded by the new ones; a larger
  one the driver refused. Any other texture filled again could meet it (a drawn pattern, the identify card, an LED map's tables).
  `GlTextureUnitTests.cs` and `StraightPicturesTests.cs` hold the mend; an export needs no way round it any more.
- **A copy of a texture leaves its swizzle behind** (`GlDevice.CopyTexture`): on ES 3.00 a copy of one filled from BGRA shows red and blue
  swapped, and a copy of a grey one shows red. Nothing in the engine copies a texture yet; the swizzle goes with the copy before anything does.
- An export asked for a sequence's frame that it jumped over, up to a tenth of a second before the one it has just drawn, says that frame is
  missing: the sequence's decoder skipped it and, playing, does not go back so short a way (`FrameQueue.SteppedIntoGap`, asked by
  `EngineSources.Await`). The export's worker asks for the frames in order and never meets it.
- **An APNG shown from the library stands at its first picture.** The file states no length, and an output that shows a library item of no
  length asks for its start at every instant (`EngineSources.MediaAt`), so the decoder never reaches the end that would give the length.
  From a playlist it plays.
- An export's HAP Q file carries no colour tags, so a player chooses its own matrix for it by its size; and the queue of exports is in memory, so
  a node that restarts has forgotten it (`ExportService.cs`).
- An export's worker that hangs, in a driver or on a lost disk, stays "drawing" at its last speed until a person cancels it or the show is
  armed: nothing looks at how long ago it last said something (`ExportService.cs`).
- What is left of the sound on the air (docs/SHOW.md):
  - An item's volume above 1 is heard as 1: OpenAL's own limit (`AudioOut.cs`). A file of the show (docs/EXPORT.md) has it up to 4 times, so it
    is louder there. The air holds master × volume to 1, so under a master below full such a volume is heard.
  - An optimised version copies its source's sound as it is: it plays what follows a hole in PCM sound early, refuses a source with Opus or FLAC sound that
    begins late, and one whose sound overlaps itself (`HapPieces.cs`). The air and an export read the source while it is there.
  - A WAV, W64, CAF, OGG, AVI, TS, MPEG, WMA, WMV or NUT file, bare AAC, AC-3, DTS or MP2, and a film in MKV, WebM or FLV that was cut short cannot
    be told from a whole one (a sound alone in MKV, WebM or FLV can): its end is silent and nothing is said.
  - A film whose times go back by a little over a second is taken for a recording that begins again, so the sound after it is late by that much. A
    film should ask for more than a second unless the times go back to its first (`FfmpegAudioDecoder.cs`).
  - A hole that begins within a second of a join or of another wrong time, or that has less than half a second of the file after it
    where the file states no length, is closed up: what follows is early by it
    (`FfmpegAudioDecoder.cs`, docs/SHOW.md says each case, with those after a join).
  - After a seek the sound of AC-3 in an MPEG file is one packet (32 ms) late, and that of FLAC in an OGG up to 0.9 s from its place:
    FFmpeg's own seek in such a file, as before (`FfmpegAudioDecoder.cs`).
  - Two films joined in one file, the second's clock a later one, have silence of the time between the two, as the picture's times are that far apart
    (`FfmpegAudioDecoder.cs` plays on in a sound alone of a TS, MPEG or OGG). A clock that falls is no hole in either: FFmpeg has it go on as one that
    ran over, a day later in a TS, and there the picture alone stands for that long. A film goes on after an advert whose clock is far ahead where its
    file states a length the advert lies past: an MKV written by a recorder states none, and is silent for as long as the clocks are apart. A TS that
    ends within its last quarter of a megabyte after an advert has that advert's times for its length, as FFmpeg states it: where the advert's clock
    is a later one a film is silent from it on then, and a sound alone after two adverts as long as their clocks are apart.
  - An OGG of several recordings (a web radio's, with one to each song) is heard whole from its beginning. After a seek to a place past its first
    moments it is heard to the end of the recording the place is in, and a place in a later one may not be found when the file was just opened, in
    which case it is silent: FFmpeg's own seek in such a file, as before (`FfmpegAudioDecoder.cs`).
  - An FLV states a length, and one that had another recording put after it states the first one's alone. What begins more than a second and less than
    a minute after that length is taken for a hole of the one recording, and is silence until then; a minute or more is another clock's and is closed up.
  - The clock of a TS or MPEG file runs over after 26.5 hours. A hole of more than an hour across that moment is closed up
    beside a picture; a sound alone plays on over one of a minute, there as anywhere.
  - Where two recordings joined in one file have the same clock for a while, a seek to a time both have may land in either, and in an MP4 written in
    fragments one to a time only the earlier has may land at the later one's end. One that lands in an advert plays to the advert's end, and is silent then
    until the time the programme's clock goes on from: nothing says there that it is one.
  - Where two recordings joined in one TS have the same clock and one with an earlier clock follows them, a seek into the later part of the first or into
    the second is silent, as before.
  - Where the last time of a TS or MPEG file's sound is a wrong one, a seek to a place after that time is silent: FFmpeg takes it for the file's
    end, as before.
  - Where the first time of a TS or MPEG file with sound alone is a wrong one by minutes, the file is heard from its beginning, but a seek may be silent
    to the end. A film is heard from any place then.
  - A film whose sound ends before its picture is asked for sound three times more when it has ended, and then no more while it only goes on. One that was entered
    in its middle is asked ever more rarely, each wait twice the one before, since recordings joined into one file may have more. Each ask, and each
    seek to a place past the end, costs a few megabytes read in a TS, but in an MPEG program stream (.mpg, .vob), and in a TS with a recording
    joined before it, as much as the rest of the file or more (`FfmpegAudioDecoder.cs`).
  - Joined recordings (.mpg, .vob) entered by a seek may be silent at a join for a quarter of a second or more, until the next ask. Where only a short
    stretch of places leads on to the rest, the asks may pass over it, and the rest is silent until a seek: one of 272 seeks into eight joined `.vob`
    files was so, and none of 272 into eight `.ts` (`AudioOut.cs`). After a join the sound of an `.mpg` may also stand one packet (24 ms) off its
    place until the next seek, since FFmpeg lands a packet beside where it was asked to: at 20 of 50 entries into one file, 16 of which the output
    before these asks had off too (`FfmpegAudioDecoder.cs`).
  - An Ogg film with Vorbis sound whose sound ends before its picture plays pieces of its own sound again from there on, until the picture ends: a seek
    past the end of the sound lands inside it (`FfmpegAudioDecoder.cs`; found by a test, as before). Opus is right.
  - On a share where each read takes longer than about 50 ms the sound comes as scraps: a sync stands at the instant before its read, so the next step
    finds it off and syncs again. At 60 ms a read two thirds of the time were heard, at 300 ms 7 % (`AudioOut.cs`; measured, as before).
  - A file still being written is heard as it grows, with a gap of about 50 ms where the player catches up with the writer, and of up to a quarter of a
    second where the file grows without a next piece of sound yet. A copy that has its whole size from its beginning shows only by the time it was
    written that it grew. On a share slow to answer that, each gap ends up to about 0.3 s after there is more, but the first may last twenty times as
    long as the answer takes, or more: the system is asked no more than a twentieth of the time. Of a film of 20 s copied second by second, one second
    ahead of the player, 53 to 64 % was heard at answers of 20 ms to 1.5 s, and 64 and 68 % by the output before these looks; the longest first gap was
    2.5 s. Where the copy came in steps of 2.5 s it was up to 6.6 s, and at 1.5 s an answer one film stayed silent to its end (`AudioOut.cs`).
  - On a share slow to say when a file was written, a loop or a seek that leaves the end of the sound about 0.35 s or more after it may find the first such
    question under way, and is silent until it is answered: once each time the file is opened, and again only after a wait of twenty times the answer.
  - An Ogg file that is sought backwards is opened again by its path, as before, so each loop round and each seek back waits for that: with 400 ms a call
    by path each round of a loop began 0.35 s late (`FfmpegAudioDecoder.cs`; measured). The mend is to read it again through the handle that is open.
  - A copy that has its whole size from its beginning is heard as it fills where the system tells when a file was written. Where it tells that late, as
    some shares may, a film heard to where the copy stood stays silent until a seek or the next time the item plays.
  - A seek into the last tenths of a second of the sound of an MPEG program stream plays what is before that place: at 1.97 s of a sound of 2 s three
    times what is left was heard. A TS and an MKV are right (`FfmpegAudioDecoder.cs`; found by a test, as before).
  - In a sound alone an advert a second or more longer or shorter than the time it was given is followed by silence for as long as the programme had run
    before it: its times are those of a hole.
  - The second read ahead where times jump, as a file is opened and after a seek costs up to 0.1 s of work at once in the heaviest sound there is
    (WavPack or ALAC of eight channels at 192 kHz), more than the 40 ms an output holds: such a hole may be heard as a drop. Every usual kind
    takes 3 ms or less.
  - A sound file that does not answer, on a share whose machine has gone, holds no line and no other item, but it keeps a thread, and its decoder's memory,
    until the system gives the read up; nothing in a program can end such a read sooner. Eight files at most are held so (`AirAudio.MostFiles`). While
    eight do not answer the next item is silent and STATE says so, and it is heard once one of them does.
  - A file that stops answering while it plays is not opened anew beside itself: its item is heard again when that read returns, or once another item has
    played and this one comes back. Only a file that has not opened yet is asked for anew (`AirAudio.Follow`).
  - Sound beyond a place that cannot be read, or at one that can be read again after a while, is heard up to a sixty-fourth of the silence late, a second
    at most. Where each ask reads tens of megabytes, as in a long FLAC whose way to the place is searched for anew, it is as late as fifty megabytes a
    second make it, up to an eighth of the silence: two seconds for an ask of 100 MB. A copy that goes on
    in a file already at its whole size, zeros so far, is found so too, for the file is not looked at where the reading broke off: 3.3 s after a minute in a
    FLAC of five minutes. On a machine with no sound device a file that broke off is not
    asked again until a seek; nothing is heard there, but STATE goes on naming the file after it was copied whole.
  - Behind a place that cannot be read, the rest of an `.mp3`, `.mp2`, `.aac`, `.ac3`, `.wv`, `.mkv` or `.flv` is silent, and it always was:
    the asks there read next to nothing and fail. What keeps them from getting past it was not looked into. A place that reads as zeros is got past in
    all of them but `.wv`.
- **What `PANIC CLEAR` forgets to take back** (`EngineCore.Panic.cs`). Effects stay bypassed, or a shutter stays closed, after a clear that says it
  cleared: `FX BYPASS ALL OFF` or `DEVICE SHUTTER <projector> OPEN` by hand brings them back.
  - After a second press: HARD makes every panicked output black, and the clear then finds no output that was FX-OFF or SHUTTER. Run for FX-OFF;
    the shutter's goes the same way and was read, not run. The clear should go by the lines that were sent, not by what the outputs are in now.
  - After `PANIC FX-OFF ON <one output>`, then the same `ON <another> AT +<ms>`, cleared before that instant: the second's line was dropped
    unsent, and with it what was known of the first's, which did go. Run. Two outputs of one projector under SHUTTER go the same way.
- A PANIC's line to a projector waits for what stands at that projector's one door before it, a poll or a hand's `DEVICE` command (`DeviceManager`):
  on a dead line up to 3 s to connect and 5 s for each answer. What comes to the door after the press goes behind it. A later PANIC's line, or the
  clear's, waits the same way, for the line before it too.
- **A device edited while a hand's command waits at its door loses that command** (`DeviceManager.SetLinksAsync`, whose `Entry.DisposeAsync` does
  away with the door, a semaphore, under whoever waits at it). Run: a hand's `DEVICE SHUTTER dv_1 OPEN` that the projector is slow to answer, a
  second hand's `CLOSE` behind it, then `SET dv_1 name "Box two"`: the `CLOSE` never reaches the projector and is never answered. The `OPEN`, which
  the projector does carry out, answers `the node faulted on this line (ObjectDisposedException)`. Any edit of the device does it. A PANIC's line,
  and the clear's, is not lost: it stands at the new door too (`EngineCore.StandAgain`). Where the projector carries such a line out as its door is done
  away with, the journal and the panic's stage say how it went, and the device's own `command` in STATE keeps the one before (read, not run). And the
  new door knows nothing of a hand's command or a poll still under way at the old one, so a PANIC's line may then reach the projector before that has
  ended (run), and one that serves a single controller would turn it away (read, not run). The other way about too: a hand's command given after the
  edit may pass a PANIC's or the clear's line that is still at the old door, which then lands last and stands (2 of 8830 random rounds, more often
  before the panics' lines had a way of their own). To mend: let whoever waits at the old door go to the new one, and let the new one open only as
  what is under way at the old has ended.
- A PANIC's or the clear's line that waits at a projector as the node stops may end with no row in the journal: the links close under it, and the
  engine may be gone before its next tick (9 of 441 random stops, 54 before). Each way should be ended once as the node stops. A driver that throws
  on a command while an edit takes its door away is journalled as `ObjectDisposedException`, not as its own fault (`DeviceManager.RunAsync`), and
  `DeviceService.SyncLinksAsync` may throw the same, unobserved, as the node stops.
- **Commands that come while an edit of any projector's link waits for a poll to end** (`DeviceService.SyncLinksAsync`) wait for it too, whichever
  projector they are for: a PANIC's line for a good projector behind an edit of a dead one, for as long as that one's poll takes. Older than the panics'
  lines and the same for a hand's commands; seen in a test with a poll that is held. They are let go in the order they came, but each leaves that queue
  a moment before it stands at its projector's door, and there two may change places: in test runs of a cold node a PANIC's line and the hand's command
  behind it did so in 1 of 80 and in none of 300 once the node was warm. To mend: an edit that waits outside that queue, and a place at the
  door taken before the queue is left.
- A projector link's name is journalled as it is in the rows that say how the projector does (`DeviceManager.Publish`, kind `device`), so a password
  written into the name can be read there. The rows of the `DEVICE` lines mask it, a panic's too. Older; seen in passing.
- A scan's own folder is read back as this node wrote it (`ScanArchive.Load` in `ScanOutcome.cs`): its `mesh.ply` is held to the
  bytes of its file but to no import's rules, and a scan's `dataPath` in a project is followed wherever it leads. A show folder or
  a backup from elsewhere brings both.
- A project whose text holds half a pair of UTF-16 (`"\ud800"`), in a name, a key or anywhere else, does not open: it is refused as a
  malformed text, with the place it stands at, on every road that reads one (`ProjectJson`). Only a drawing's record that holds one is
  read as none, and the show opens. No build writes one, and nothing mends one.
- `SURVEY IMPORT` brings its surface in visible and empty, and an empty visible surface is black: on a stage that is in use it can stand
  in front of a picture on the air. A drawing's pieces come in hidden there; the survey's should too.
- `SURVEY IMPORT` and `DRAWING READ` leave the disk to a worker. Two others still ask on the lane whether a file is there: `MEDIA IMPORT`, and
  a mesh's path (`ADD mesh`, `SET`) that does not read as another machine's (a mapped drive, a mounted share). On a share whose machine has
  gone each holds every other line, BLACKOUT too, until the system gives up.
- A node that closes waits for the mesh file its stage is loading: the stage's builder calls the load with no stop (`StageResources.cs`). A
  file at the most a stage takes is a minute of that (docs/FACADE.md).
- A node's first survey import holds the lane 12 to 22 ms in its slices in a Debug build (their first-call compilation), past the
  10 ms slice; Release is not measured cold.
- Whether the Windows job's Spout test takes the real WARP round trip or its fallback is not verified.
- With the fleet's part, which the exe composes, `MEDIA FETCH` pulls through the fleet's path (`BackupNode.FetchMedia`, with the
  peer's proof), which writes no `media.transfers` row, so the desk's Network drawer and PLAY show none of its pulls; says no failed
  try while it tries again; has a bandwidth bucket with no rate, so it is not throttled while a show plays; and lets a second
  `MEDIA FETCH` of a file pull it beside the first. The node's own pull has all four and runs only on a node without the fleet's
  part. Running the fleet's pulls through the same rows, journal rule, bucket and on-its-way check closes it.
- A backup's own pulls journal with no bound: each mirrored revision's pull of the show's media (`BackupNode.PullFilesAsync`)
  journals a refused row for each file the primary cannot serve, and the pull of the files the show names beside its folder
  (`PullShowFilesAsync`) one for each that does not land, every time the watch asks for them again (about every 2 s; a file whose
  body falls silent, about every 12 s when it is the only one), so they can fill the context's 20 recent rows; no flood test covers
  them. A bound per pass, with a flood test that reads the context, closes it.
- A backup pulls the files the show names beside its folder inline in its 100 ms watch (`WatchAsync` → `RepullAsync` →
  `RepullShowFilesAsync` → `PullShowFilesAsync` → `MirrorPuller.ShowFileAsync`), so a primary whose show file falls silent holds
  the watch (its fence, its follow of a group's new leader, the mirror state's publish) up to the quiet, 10 s, for each missing show
  file every time it asks for them again. Pulling them off the watch's own turn, with a test of the watch's pace while a show file
  is silent, closes it.
- The context's recent rows say "refused: " in front of every journal row that is not ok (`ContextBuilder.Build`), so a fault, a
  sync warning or a claim Windows refused (whose own words already say "was refused") reads there as a refusal of a line, to MCP's
  get_context, Patterns, Stagewatch and the assistant. Prefixing a row by what it is (its kind), with a test that reads the context,
  closes it.
- A fleet monitor takes no newer hello of a peer while it waits out its backoff after a subscription ended, so a peer heard again
  at another address, port or certificate is dialled up to about 9.6 s late; and STATE and the board leave out a machine the
  monitor never heard, so nothing a person reads says why a peer whose hello is heard has no health. Cutting the wait short when
  the dial changes, and a never-heard peer's words on the board, close it.
- The hello shares its listening port (SO_REUSEADDR, and SO_REUSEPORT on Linux) on the port a test asks the system for too, so a
  test node's hello socket can take another live test node's port (71 of 2000 live binds to port 0 here, none without the
  options), and the hot-backup and sync rigs share their nodes' ids, so a rig's node can hear another's under a peer's id. Sharing
  only the well-known port closes it.
- A part that sees a verb's change on a turn of its own journals what it sees then, which can be before the verb's own row: the
  dispatcher writes a lane verb's row once the lane's turn is over, on another thread, so a tick that runs first (a timecode chase's
  first step, a blind commit landing at its instant, the sound input the tick opens) and a part on a thread of its own (the video
  I/O hub's word of an input's first frame, the sync node's rows of a leader's feed, a backup's watch and its mirror link's lines, a
  Stagewatch operator's word on its link, a projector link set up again when the project moved, the optimise service's automatic
  queue, the frame lock's fall-out) can each write first. Work a line's handler or the show's gate starts itself begins behind the
  row (docs/WIRE.md "The door"); these parts are not measured and no test covers them. Writing a lane verb's row in the lane's own
  turn would order the ticks behind it; the other parts would need to hold a line's rows until its row.
- Watched, not reproduced or not explained (none is changed to pass): `ClockSlewTests`' 3 h 12 min step, round 2's one
  `FanoutTests` failure in a gate run (its test was not recorded; most likely the preflight runner's misread of a check that had
  returned, which is fixed), `OscServerTests`' one Windows wait for a sender forgotten (consistent with the control tick's order,
  which is fixed, not proven; its wait now names what it saw), `BackupPreflightTests`' one Windows read of the backup's mirror as
  lost (consistent with the mirror link's real-time silence — a stale spell, or its latch, both now on the node's clock or fixed —
  not proven: its message gave only `("red", "lost")`, which a dropped connection fits too; its reads now name what the backup
  saw), `LinkTests`' two loaded Linux failures of the Patterns link's stale test (one on fix-backup-preflight, its line not kept;
  one on fix-longpoll-win, its last send not answered ok once the link was live again; consistent with its polls racing the link's
  own stale-and-drop cycle in real time, which the test no longer counts on, not proven), `AnchorFeedLineTests`' one failure of its
  one-deadline test beside ten busy loops on Linux (twenty members silent where nineteen were due; consistent with its 100 ms
  real-time deadline passing before the test handed in the one answer it gives after the send, not proven; its deadlines now run
  on a clock the test moves once the receipts are in), `HostNetworkTests`' one Windows wait for a fetched file (its
  cause is not shown: the journal it printed shows that the pull had not ended through its catches, each of which journals a
  refused row, within the wait; it shows neither the stage the pull stood at nor whether it faulted outside those catches, which
  at 529b7d94 reached the node's log only; a busy thread pool stretching 64 KiB turns is one reading, unproven: on Linux, beside
  one synthetic load (48 CPU-bound pool items on four cores), the unchanged test failed 3 runs of 4 and, with 1 MiB blocks, passed 4
  of 4 (one-sided Fisher p about 0.07), while lighter loads, their runs not recorded, did not make it fail, and Windows completes
  socket reads its own way, so the Linux counts of pool turns are not Windows'; a pull's blocks are now 1 MiB and its wait names the
  transfer's row, so a recurrence names its stage),
  `HttpHostTests`' one Windows long-poll that had answered before its check (consistent with the check running more than 450 ms
  late on the loaded runner, not proven, a request that faulted not ruled out; on Linux, holding new threads' starts 700 ms,
  which holds the thread xunit starts for that check, made the unchanged test fail so; the poll's limit now runs on a clock the
  test moves, and the Net tests that raced real time beside it, a frame's hold, the anchor feed's deadlines, the Stagewatch
  countdown, the Patterns link's clip count and the hello test's grace, no longer do),
  `DeviceLockHostTests`' one Windows frame path that allocated 280 bytes across a sharer's hold (consistent with the render
  thread's first wait on a gate a preempted reader held, the frame-time gate's `Stats` reader or the health gate's, not proven: on
  Linux a reader held inside the frame-time gate made the unchanged test fail by exactly 280 bytes; every lock the air's threads
  share frame by frame is made with its wait event now, each of those threads has its wait record before its first frame, and a
  reader or writer holding the frame-time gate or the sting channel across a frame costs the frame path nothing),
  `BackupMirrorLinkTests`' one Windows read of a mirror quiet before its new connection subscribed with no stale move at all (its
  actual was the default tuple; consistent with the primary's STATE pushes, 200 ms after each move of the clock, landing before the
  link's 250 ms beat looked, not proven: on Linux the unchanged test, stopped 100 ms from 205 ms after the redial, failed so in six
  runs of eight; the test now holds the new connection's reader as well as its greeting, so nothing is heard while the clock moves),
  `FleetMonitorTests`' 10 s wait for the peer to read live (consistent with A's fleet monitor's first subscription to B ending
  unheard and its next dial waiting on A's fleet clock, which the test did not move before B read live, not proven; the wait now
  moves that clock while the monitor waits, and names what A holds of B), `HostNetworkTests`' wait for the Patterns link's first
  clip (consistent with the clip's 3 s of trust on the node's real clock running out before the test read it, not proven; the node
  now runs on a clock the test holds),
  `DeskIdentityTests.ANewTokenUnpairsAClientInTheTableAtOnce`, `NodeHostTests`' one Windows wait for a fresh node's first STATE
  (its PING answered; its cause is not shown, the job's log showing nothing of the node: STATE's first build as measured on Linux
  is 0.13 to 0.33 of the start's time, which for that node's start predicts about 1 to 2 s, not 10, a ratio not measured on
  Windows, so a wait only STATE meets there, a frozen or starved process or a starved test host is not ruled out; the node now
  writes STATE and CONTEXT before its doors open and says how long the first write took where it says it is up, journals a later
  STATE write of 1 s or more that is the longest since the first with the part it went in and whether its thread worked or
  waited, and the test's unanswered line says when it was answered, whether a second connection's PING and CONTEXT were, and the
  node's journal, log and output, so a recurrence names its stage; the Windows job passed it at fix-nodehost-win 39caa04c, its
  one run there since), `StageResourcesTests`' one Windows read of a solved blend just after
  the stage settled (consistent with the test's next step, or the stage builder between its signal to the blender and its tables,
  running later than the blend's 150 ms real-time quiet time, not proven; the quiet time now runs on a clock the test moves),
  `PanicTests.RewindCuesTheItemAtItsInPointAtTheFadesEnd`' two gate failures (consistent with its read of the panic's journal row
  racing the lane's step that writes it after the cue, not proven; it now reads the journal once the lane's tick that saw the fade's
  end has run), `ProjectorViewTests`' one loaded Linux failure (its message lost; consistent with its first read of the output
  racing the stage builder's first tables, not proven; it now waits for them),
  `ThreadTimeTests.AThreadsTimeCountsItsWorkNotItsWait`' loaded Linux failures (its 125 ms spin counted 61.49 ms of 127.56 ms by the
  stopwatch; consistent with the thread given under half a processor, not proven; its lower bound is now on the time the spin ran),
  the Engine test host's one Windows stall before its first test (run 435: no result and no sequence file before blame's 5 minutes;
  consistent with libvmx's build in the OMT tests' attribute, run while the suite is discovered, waiting for the end of its
  compiler's pipes, which a process the compiler starts can hold, not proven; the build now ends with its compiler, and a hung
  host's every managed stack is printed in the job's log),
  `PhoneBridgeTests.APhoneScanBridgesIntoTheModelAsItIsPlaced`' one Windows "stopped sending: nothing for 10 s" (run 436;
  consistent with the test host leaving the fake phone's pings unsent for the hub's 10 s of real time, not proven; the phone rig's
  hub and the test's scan now run on clocks the test holds, and a hello's limit on the hub's own clock tells the phone why),
  `PromoteTests`' one Windows read of a follower's journal before the row of its follow of the group's new leader (consistent with
  a slow settings write, or the watch's thread held, between the epoch's move, which STATE shows, and the row, not proven; the test
  now waits for the row, which says whether the epoch was kept, and the follow raises STATE's push before it; a step-down, a backup's
  kept epoch, a primary's role and a hand-back now say so too when the settings file could not keep them, and every change of the
  fleet's settings, a fence's and a takeover's too, pushes STATE before its row; the same read of a row
  before it is written, not seen failing, is gone from `ClockSlewTests` and `MemberCommitTests` (a blind commit's landing),
  `AnchorFeedTests` (a rejoin after a restart, and a follower now says it free-wheels in STATE before its row) and
  `BackupRestartTests` (a primary that goes out without hearing its backup)),
  `ScanEngineTests.AScanIsRefusedWithoutACameraAndCancelGivesTheOutputsBack`' one Windows wait for the scan's "scanning" stage
  (consistent with its 20 ms samples missing the few hundred milliseconds the simulated scan's patterns take, not proven; the scan is
  now held at its first pattern until the cancel is in), `BackupRenderTests`' one Windows wait for the backup's health (consistent
  with the primary's fleet monitor's first subscription ending unheard and its next dial waiting on a fleet clock the hot-backup
  tests never moved, not proven; the meeting now moves that clock while the monitor waits, and names what the node holds of its
  peer), `StagewatchSinkTests.ADeskThatDoesNotAnswerLeavesTheProposalOnTheNodesOwnList`' one Windows failure, its refused connect
  thrown from the approval desk's dispose after 2 s (consistent with the refusal, which Windows gives a closed loopback port about
  2 s late, landing as the pull's stop was taken, before the stop reached the request's own token, not proven; the pull now ends on
  its stop whatever it meets, letting the desk go throws nothing, and the services an engine built without the host owns are all
  let go when one of them fails to stop; the same shape is gone from the fleet monitor's health dial, a backup's pulls from its
  primary and a node's own `MEDIA FETCH`, which a late refusal no longer logs as a fault at a stop),
  and `SurveyImportPerfTests.TheImportNeverHoldsTheLaneMoreThanTenMillisecondsInASlice`' two loaded Linux failures (which assertion
  failed was not kept; an import refused for memory under the gate's 1.5 GB heap limit fails its ready check so, which 800 MB held
  live in the test host reproduces, but nothing found holds that much in the gate's host; its ready checks now say the import's
  words and the heap).
- Watched, short real-time windows a sweep of the tests found and none has failed on yet (each keeps its bar; the fix named is
  the one the batch's fixes used, a clock the test moves, a hold the test lets go, a wait for the writer's own count, or a
  measure of the work rather than the stopwatch): `OptimiseWorkerEndTests`' other tests on a 500 ms real stop grace (they
  wait for facts, not for the kill's order; `OptimiseOptions.Time` now lets them move it),
  `AnchorFeedTests.AGoOnTheLeaderPutsTheFollowerOnTheSameItemAndAnchorAndTheGroupsAirLandsOnBothAtOneInstant`
  (the follower's adoption within 800 ms by the stopwatch, a 4× ceiling on a lab bar; the facts kept and the time logged closes it),
  `ClockSyncTests`' best round trip within 20 ms over real loopback, the real-time throughput bars the Windows job runs at 1×
  (`PerformanceTests.A1080pH264DecodesFasterThanRealTimeInSoftware`,
  `SelfCalibrationTests.SelfCalibrationRecoversFocalAndRotationFromNoisyRoomPairsWithinASecond`,
  `FirstMapTests.TheFirstMapTakesUnderFiveSecondsOfMachineTime`, `LightPlanPerfTests.TwelveProjectorsPlanInThreeSeconds`; a reading
  of the same runner, or the bar kept as a lab line, closes them), the desk's hold button timed on the stopwatch
  (600 ms; its ring's timer runs in the headless tests only when a test yields to the dispatcher, which no test that holds a button
  does while it holds, so none races it now; the desk's clock closes it), `FolderCameraWriteTests` (the folder's 20 ms real settle against a file written in place) and
  `ArtNetInTests.ATimecodeConsumerOpensTheSocketArtTimeCodeRollsAndDmxFiresNoBinding` (dropout after 100 ms of the real clock; it
  heals within its wait).
- The NDI runtime's loader and OMT's libvmx loader end with a search of the system's loader by bare name, which on Windows takes
  in the current directory and `PATH` (`NdiRuntime.Candidates` and `Load`; `OmtSetup`'s resolver, in its `Load`). Loading every
  candidate by its absolute path, as FFmpeg's loader does, closes it.
- `HapSourceTests.NothingAllocatesPerFrameOnceWarm` failed once in Release and has not failed since; its cause is not
  named. Finding the cause and making the test deterministic closes it.
- A source with straight alpha that is scaled on the air has a dark edge: the texture filter mixes the colour under its clear texels, which
  is black in most drawings, into the drawn ones beside them. Stills, clips and sequences played from their pictures alike; a sequence's
  HAP version does not have it (docs/OPTIMISE.md). Measured on a lower third scaled by 1.37 over white: its edges are 2.8 levels of 255
  darker on average than the drawing at that size. Filtering in premultiplied alpha closes it, in the renderer.
- The desk's Import button opens files, not a folder: an image sequence is imported by dropping its folder on the bin, or by `MEDIA IMPORT`.
  A folder picker beside it closes it.
- Preflight's fix for a clip of 4K or more this node decodes on the CPU is `MEDIA OPTIMISE <md> TO hap-q` whether the clip has alpha or not
  (`OptimisePreflight.cs`, `DecodePathCheck.cs`): a clip with alpha sent that line loses it. The line without `TO`, where the rules would
  make a version, closes it.
- The desk keeps the last project revision it read when it attaches to another node (`DeskSession.Attach`), so a node whose project
  stands at that same revision number is not read until its project moves. Reading the new link's project whatever its revision
  closes it.
- A desk tooltip opens 400 ms after the pointer rests on its control, 20 px under the pointer (the toolkit's default placement),
  so it can stand over the control below: in the headless desk, a score card's Fix rested on that long has its tip over the next
  row's Fix (47 px down), and the next press lands on the tip. On the desktop a tip is a window of its own, and whether it takes a
  press there is not measured. Placing the desk's tips clear of the controls around them, with a test that rests on one Fix and
  presses the next, closes it; the headless tests open no tooltip on hover.
- A scan from one place cannot see everything it cannot know (docs/MAPPING.md, "What a scan from one place can and cannot know"). Measured on
  the pictures of `tests/fixtures/calibration-truth`, which PlayMap did not make, and, for the shifts, the knocked projector, the camera not as
  told and the 30 m wall, on pairs worked out over the same surfaces with 0.1 px of noise (`ComputedScan`); projector pixels, 95 % of the
  picture; half a pixel is the mark. "The grid" is 1,767 more worked-out scans of one camera: a box, a corner, a step and walls of 3.5, 8 and
  30 m radius and flat, the projector and the camera in chance places, 320 or 480 px pictures read to 0.05 to 0.5 px, half of them told the
  truth. Told the truth, 19 of 751 right answers were doubted and 23 of 133 wrong ones were not said; told one thing wrong, 182 of 329
  wrong answers went unsaid with no model and 170 of 366 into it, and 9 of 188 right ones were doubted:
  - *A camera or a projector knocked between the column and the row pictures* mostly leaves a perfect fit, so nothing in the patterns shows
    it, and a picture of marks shown before them and after them does (`ScanStillness`, docs/MAPPING.md). A camera lifted 40 mm was 5.0 px
    off on the box and 3.5 px on the curved wall into the stage's model, wherever it stood (photographed, above the projector: 3.39 px), and
    1.3 and 0.9 px lifted 10 mm. Solved alone the answer is often right as seen from one of the camera's two places, and not always: a
    camera beside the projector at its height, lifted 40 mm, 5.0 px on the box from either. *A projector knocked sideways* is the same from
    every camera place: 40 mm was 3.5 px off on the curved wall and 5.1 px on the box. Both are now said, over half a projector pixel and a
    third of a camera pixel: the two pictures are laid over each other as they are, and again with the wall taken out by the scan's own white
    and black, since bricks or paint stand still when the projector alone is knocked. That the wall stood still is never told as if the light
    had: only the second laying says "still", matched where the wall gives enough light back, and where too little of it does the scan says
    that nobody could judge. On brick and on a painted picture, in rooms from dark to four fifths as bright as the projector's white, all 448
    knocks of one and a half times the mark or more were said, all but one read no less than four fifths of the middle camera pixel's true
    shift and little over the largest, and none of 226 of half the mark was. On walls of near-black and near-white patches (3 % and 85 % of
    the light given back: 5 cm squares, blots, black with a small white square here and there), in rooms from a third to 3.3 times as bright
    as the projector's white, all 450 such knocks were said, read at 0.7 to 1.1 of the true shift, and with nobody near all 150 scans were
    still. It takes 0.3 to 0.4 s at 1920 × 1080 (a release build on four shared cores), on the scan's own task.
    What it costs was measured on fifteen kinds of wall on four stages, the camera 18° to 60° wide in chance places. On ordinary walls (plain,
    grey, plaster, wood, brick, stone, wallpaper, a poster), in rooms from dark to twice as bright as the projector's white, all 194 scans
    nobody touched were still, and so were all 280 where the room or the exposure changed between the two pictures: the house lights gone,
    halved, come up, or half as bright again. On the hard walls (black, near-black, checks, blots, stripes, a painted picture) nothing was
    read as a move or a change in 283 such scans; 42 of them, most on walls black all over, were told "not checked", for next to nothing is
    decoded there. Of 623 knocks of one and a half to six times the mark, 144 of them with the room changed as well, 566 were said to be a
    move and 7 a change, 49 were not checked, all on the hard walls, and one was called still: a projector knocked twice the mark on a
    near-black wall as the room went half dark, where seven tiles had light enough to ask. In a room 3.3 times as bright as the projector's
    white the camera's picture burns out: 3 of 20 changes of the light on ordinary walls read "changed" and one a move of 0.44 of a camera
    pixel.
    *On an object in front of a wall* the promise is smaller: one smooth shift is laid through everything the camera sees, so 8 of 114 knocks
    of one and a half times the mark and 3 of 114 of twice the mark went unsaid, none of 96 of three times it (a true 0.80 camera pixels read
    0.28), and one that is said can be told at under half its size (1.17 read 0.40).
    Still open, with nothing knocked: a lens that spreads edges by 3 camera pixels more after the columns than before reads 0.1 to 0.7 of a
    camera pixel (the mark is 0.33), one that zooms by a thousandth as it focuses 0.25 to 0.4, light in standing bands two fifths to half as
    deep as itself 0.16 to 0.46 (a third as deep, once 0.34), a stand that sways by 0.2 of a pixel or more up to 0.38, and a video as bright
    as the scan from an output that is not in it, which the scan does not darken, 0.4 to 1.5 (from one picture and not the mean of four, up
    to 26). Still open too: a projector knocked between two views of one scan, which is said to be unchecked (`docs/SCAN-MULTIVIEW.md`);
    a camera and a projector that move together, into the stage's model (5 to 9.5 px wrong for 10 mm or 0.1°, 8 of 72 said; the columns'
    mean picture laid over the rows' sees 35 of 36 of them on a brick wall and none on a plain one, and is not built); a move under the mark
    (0.7 px wrong as a rule, 1.4 at worst, at 1.9 projector pixels a camera pixel); a knock that springs back before the last picture; a
    folder's camera moved between two projectors' turns, which the scan says was not checked. A camera moved sideways into the model, or
    lifted when solved alone, is said though it may do no harm. No real camera, lamp or person has been in front of it: the marks were set
    on simulated pictures.
  - *A lens shift nobody typed along the line from the camera to the projector* fits as another depth. On the box, 5 % up with the camera
    above was 5.1 px off and 10 % sideways with the camera beside 7.5 px, no doubt in either; 5 % up with the camera beside was 0.56 px
    off, just past the mark, and not said. Into a flat wall's own model the shift is held and not found: with the projector straight below
    its picture, 5, 10 and 20 % up put the zoom 9.6, 18.2 and 33.7 % out, the picture right on the wall to 0.01 px and 1.45, 2.52 and 4.08
    px off half a metre nearer, with no doubt. The scan says which projectors have no shift typed. Finding the shift needs a second camera
    place or a model with depth, which the scan uses already when it has them.
  - *A camera that is not as told.* On the grid, into the model, wrong and unsaid of 37 scans each, with the worst of them: its zoom 2 % off
    21 (3.5 px), 5 % off 13 (8.1 px), 10 % off 3 (14.1 px); its place 20 mm off 31 (2.1 px), 40 mm off 26 (4.1 px), 100 mm off 22 (10.4
    px). No surface is safe, the box included: 2 of 6 there at 2 % and 2 of 6 at 5 % (6.7 px). With no model its zoom 2, 5 and 10 % off was
    up to 1.0, 2.0 and 5.2 px, mostly unsaid; its place is not used there but for the scale. That the leftovers run on from tile to tile
    (`ScanDoubt.RunsOn`) says 28 of the 198 wrong answers the half pixel alone left unsaid, for no sound scan doubted; a lower bar for all
    would doubt sound ones. The scan says it took these as given. The project keeps no error of a camera's calibration and no mark for a
    place nobody measured; both, and a camera re-solved from the scan's own pairs where the model has depth, would close it.
  - *Part of a lens typed wrong*, alone: p2 with its sign turned 0.82 px, p1 or p2 left out 0.4 px (0.61 px half a metre nearer), no doubt.
    A camera's bend of a tenth (k1) nobody typed: with no model 4 of 35 wrong answers on the grid went unsaid, into the model 17 of 36
    (up to 2.4 px).
  - *Several projectors with no model, one of whose pictures does not overlap the first projector's*, are in doubt of their distance (one of
    four stood 44 px off) and are not mended. `SelfCalibration.LinkScales` ties each to the first alone; tied to any already tied, a row
    whose neighbours overlap would hold together. Without an overlap each could be scaled by where its own project place and the camera's
    are typed, as the first is.
  - *The ± in a scan's words* counts the noise of the pairs and nothing else, so it is far too small where an answer is in doubt: "±2.84 %"
    beside a zoom 22 % off on a flat wall. The doubt now stands beside it. A ± worked out from the error the pairs share would close it.
  - *A scan of many views* is not judged: `doubt` is absent, or `camera` alone where the camera's zoom was a guess and the views did not
    measure it. Its answers are often wrong with a good fit. Of 471 worked out with a guessed camera, with nothing to 3 m between the views,
    one projector or two, and up to half a pixel of noise, 18 were right to half a pixel both on the surface and half a metre nearer; the
    projector's zoom came out 2 to 5 % off as a rule, without noise too, so the reading is not the cause. Not looked into yet:
    `MultiViewBundle` and what it starts from. From one place the camera's zoom was 4 % off in the middle and up to 10 % where the surface has
    relief, 8 % and up to 60 % of a flat wall. What clears the guess (docs/MAPPING.md) is therefore strict: 6 of the 471 did, and 39 of
    394 in a second set, all with the camera's zoom within 0.94 % (the rule asks for 1.5 %). It vouches for the zoom and not for the picture:
    12 of the 39 were more than half a pixel off half a metre nearer, the worst 1.0, with no doubt. Mending the solve comes before judging it.
    So a scan of one place that is in doubt, given a second view that is then left out, says `camera` at most: what else its one place was
    doubted of is lost.
  - *A wall that is not flat, alone, told the truth and read to a quarter of a pixel or worse*, has now and then a wrong answer that fits as
    well as the right one: 36 of 429 in two sets, the worst 38.6 px off on the surface and 56.9 half a metre nearer (docs/MAPPING.md).
    Solving once more from another zoom was tried, and is not used: where the two disagreed enough to win back 6 of 154 silent wrong answers
    it doubted 19 of 340 right ones.
  - *A flat wall, alone*, is known by the surface found or by the pairs, which one plane explains (docs/CALIBRATION.md). The surface alone
    let 6 of 1,110 by on the grid, wrong answers whose wall came out bent, the worst 288 px off. The pairs know every one, 33 met aslant
    among them, and called none of 362 walls that are not flat a plane: noise left a plane at most 0.86 of what the rule allows, and the
    nearest wall that is not flat, a small box on a wall, 1.9 times it. A box still smaller, or read more roughly, would be called flat, and
    in doubt.
  - *A scan of many views applied*: what its views say of the camera's zoom takes a good part of a second to work out. It is
    worked out once, where they are solved or read back, off the command lane, and `SCAN APPLY` reads it: with 8 views and 4 projectors that
    took 54 to 68 ms on a box and 18 to 36 on a curved wall, on a machine at other work, beside 21 to 54 and 12 to 14 on a quieter one
    before a scan said it. A `SCAN APPLY` that is the first to ask for a scan after a restart still reads the scan's folder on the command
    lane, and works it out there (`EngineCore.ApplyScan`).
  - *A flat or gently curved wall, into the model*, can be called in doubt while it is right. On the grid 6 of 60 right answers on a wall of
    30 m radius were and 2 of 49 on a flat one, all read to 0.25 px or worse; 2 of 117 on walls of 8 and 3.5 m; and none of 190 on the box,
    the corner and the step.
  - *The doubt's readers*: the assistant's `EXPLAIN` of a scan (`StateExplainer`), the outliner's camera row and its right-click menu
    (`MapViewModel`) say nothing of a doubt or of a guessed zoom, and `SCAN SUGGEST` puts its own message in the place of the scan's, whose
    doubt then stands only in `qualityWords`. `SET <camera> opticsGuessed` is refused as no field while the camera has no guess to clear.

**Next:** round 3's packages (below). On the spine they build the Windows-native node of docs/round3/PLAN.md, the desk's
guided workflows and capture-card pass-through. Every decision the plan put to the owner is answered (its §9), and the round
carries twenty-one packages.

**The rule:** real hardware is the proof, and nothing claims a hardware fact it has not measured. No lab exists this round
(docs/round3/PLAN.md D15), so round 3 goes ahead on what CI, WARP and the simulators prove. Every lab line keeps its script and
pass mark and is reported not run, never passed (the plan's §7). A lab, once it exists, runs those scripts as they stand.

| Effort | Duration |
|---|---|
| S | under 1 week |
| M | 1–4 weeks |
| L | 1–3 months |
| XL | over 3 months |

| Impact | Meaning |
|---|---|
| ★★★ | Blocks real shows, or is the headline differentiator |
| ★★ | Expected by pros |
| ★ | Nice to have |

## Round 3 — Windows-native (the round under way)

*The third build round (`docs/round3/`), numbered apart from this roadmap's Rounds 0–4 below, whose own Round 3 is "Plays with
others". Its plan of record is `docs/round3/PLAN.md`.*

**Decided** (docs/round3/PLAN.md §1.2 and §9, with the owner's answers of 18–20 October 2026; docs/round2/CARRYOVER.md keeps the
calls with their answers): Direct3D 12 becomes the primary renderer behind an RHI, OpenGL stays the reference backend until pixel
and timing parity, and Vulkan is not carried (D1–D3); a supervising service starts the engine in the show user's session, never as
administrator or in session 0 (D6); every Windows 11 edition from build 26100, Windows 11 Home included and supported unmanaged,
with IoT Enterprise LTSC 2024 recommended for permanent show nodes; the hardware lock where the hardware allows it (on NVIDIA's
professional GPUs with RTX PRO Sync, the present barrier on Direct3D 12 and the swap group on OpenGL) and the software lock
everywhere else; builds unsigned this round, each with a SHA-256 list; no paid WiX service; no lab yet, so every lab line is
reported not run and nothing claims a hardware fact it has not measured; and all sixteen packages. The owner's requirements of the
same day — the four-click quad that stays and drags, every corner and pin nudged by one pixel, what each screen shows, simple
workflows beside advanced and programming areas, one canvas across outputs, menus and right-click menus for every feature, draggable
and collapsible panels, colour for areas and stages, every mapping step by hand, the assistant in every step, and fast capture-card
pass-through — are designed in docs/round3/design/desk-workflows.md and docs/round3/design/capture.md and planned as small items
inside the sixteen packages and as five more packages, twenty-one packages and about 518 hours in all. The owner's choices of 19
October settle the installer and the Direct3D 12 runtime's terms (§9 decisions 3 and 23): a per-machine installer built with Inno
Setup this round, since M17 measured that the WiX toolset's pinned source does not build on the Windows runner, with an MSI
revisited next round; and the Agility SDK's runtime shipped in it under a licence page, the owner accepting Microsoft's distribution
terms, including indemnifying Microsoft. The owner's answer of 20 October, "Open-source DXC only", settles DXC's terms (§9 decision
24): DXC ships only as its LLVM-licensed compiler, dxcompiler, whose built-in validator signs DXIL, and no `dxil.dll` or
`libdxil.so` is used or shipped; DXC's licence asks for no agreement, so the installer's licence page carries no third party's terms
but `D3D12Core.dll`'s, and its copyright notice, conditions and disclaimer travel beside dxcompiler in `licenses/DXC/`. The answers
also load NVIDIA's Aftermath library from wherever the user puts it, never shipped; let a still of a view go to an assistant model
off the machine once a person turns it on; accept the DXGI path's amber with no hardware tier; and keep the typed console, with
every command and feature reachable from the menus and right-click menus (§9). The request to Patterns that its Eye keep at least
256 of a node's commands where it keeps a cap, and that the Show Bus contract state the cap, is in docs/round2/CARRYOVER.md
(call 11).

**Today.** PlayMap is one exe, run from a folder or installed per machine under its supervising service (below). It draws through
the rendering hardware interface (below) with OpenGL 3.3 core or ES 3.00 behind it, on GLFW windows, EGL or a surfaceless context;
on Windows the Direct3D 11 flip model through ANGLE is an explicit, experimental path (`PRESENT PATH DXGI`; AUTO is OpenGL) that
no evidence yet marks as in Independent Flip. The NVAPI frame-lock tier reads a sync board and joins no output. A lost device
stops the drawing after 30 faulting frames while the engine plays on. On Windows the engine claims what a real-time process needs
through its machine platform and reads each claim back into STATE (below). Previews reach the desk through four CPU copies. CI
publishes the portable folder and a per-machine installer that lays it down under the supervising service, both unsigned and named
so, each with its `SHA256SUMS`; every build carries its version, build number and commit from one source (`Version.props`; README,
Versions). On the desk a half-drawn quad stays as its projector's draft when the person looks away, and a quad's corners and a pin
are dragged, typed and nudged by one pixel (docs/DESK.md, MAP's quad tool); no output says what it shows, Simple hides nothing,
the panels are fixed columns and about a third of the catalogue's rows are sent by a desk control of their own; a capture card is
read through FFmpeg, outside the video I/O hub, with three CPU copies (docs/round3/research/desk-today.md and video-today.md).

**Built: the spine (W0, `wp3-spine`).** The spine holds the contracts every package of the round builds on. Every lab line
still waits: nothing in it claims a hardware fact.

- **Catalogue.** Round 3's 28 rows are in the catalogue, one block per package, and so are the new forms of earlier rows. Each
  answers "not available on this node yet" until its package routes it (docs/WIRE.md, Round 3). The Show Bus hello names the
  build the node runs.
- **Core.** The presentation types (`VblankClock`, `PresentLedger`, `PresentClock`, `LatencyPlan`, `PresentPath` with
  `D3D12Flip`) live in Core, so a Direct3D 12 presenter feeds them without Render. Core also holds `GpuApi.D3D12`, PMVB's path
  3, the node's identity and capability records, thread claims that do nothing until a platform takes them, and the one
  `capture:` URI grammar. A refused capture URI is never journalled.
- **Engine seams.** The air observer, the GPU's lifecycle, a shared preview, the machine platform and an arm hook each have a null
  implementation that says why it does nothing, and every node's services carry each of them, so a package's extension sets its
  own; the host points thread claims at the node's platform once at start.
- **Model.** Outputs carry colour bits, HDR and nit target, frames in flight, a watermark and pass-through. Canvases carry a
  span, viewpoints a fit, and the project its guides. A blend's γ above 0 is a person's or the current calibration result's (`Output.HandGamma` tells them apart); 0 draws the
  measured γ. Older files
  read unchanged but for γ, and the load note names each output moved.
- **Seams packages need.** `UNDO TO` with its store and gate, HEALTH's shown and observed frames and GPU phase (−1 and unknown
  until filled), the engine's pid record for the supervisor, and arm hooks with deadlines that `SHOW ARM` names in its answer.
- **Tree.** The spine makes the Direct3D 12, Windows platform and supervisor projects with their folders and placeholders, which
  their packages fill (wp3-shaders the Direct3D 12 backend's shaders folder, wp3-platform the Windows platform, wp3-installer the
  supervisor; below). Each hook word has its stubs. Round 3's STATE keys have their places, absent until written. Each package has
  a fixture and a wire page, placeholders until it fills them.
- **CI.** The Windows job runs on `windows-2025`. It has WARP and the Agility SDK pinned beside the test hosts. The
  `Backend=D3D12` tests are a leg listed apart, with a dispatch input that runs one filtered leg and uploads its evidence.
  The one Direct3D 12 test makes a WARP device through TerraFX and says its feature level. The runner's answers to M7 and M14
  are in the job's summary. The Linux job runs the Render suite whole in ES 3.00 too.
- **Bench.** `bench/r3-present`, the bench for M1 and M3, is built on the Windows job and waits for the lab (L1, L4). The lab
  kit (below) carries it.

**Built: the render hardware interface (W1, `wp3-rhi`).** Every frame draws through Core's contracts, and GL stands behind them
with its pixel goldens unedited and holding within their tolerances.

- **Contracts.** `Core/Gpu` holds the device, its resources, programs and their layouts (the program table as data,
  `programs.layout.json`), `DrawState` and `PipelineKey`, the frame's command list with its draw builder, fences as values on a
  queue's timeline, the upload, read-back, timer, import and transient contracts, user programs made at run time, and the platform
  and presenter seams (a presenter records the picture into the frame's list, then presents after the submit).
- **The GL backend.** `Render/Gl` holds GL whole: `GlBackend` behind `IGpuDevice` with one immediate list, fences over GL syncs,
  the pack and unpack rings, timer-query spans, the importers, user programs linked on the compile lane, transients from a pool.
  No source under `src/` outside `src/PlayMap.Render/Gl` names a GL type or a type of Silk.NET's GL side (in Render, of any of
  Silk.NET) but the platform factory, which names the GL platforms' maker (`RhiFenceTests`, `EngineFenceTests`); the lab's bench
  (`bench/r3-present`) drives the GL platforms directly and is outside the line.
- **The callers.** The render engine, passes, generators, video, LED sampling, sends, the overlay, HAP, effects and the projector
  pass each draw one `DrawState` a draw, their constants set through the program's layout (by name, or by generated id in the five
  passes below); a warm frame with no modulated layer, surface or effect slot allocates nothing, and after each draw of a scripted
  show the GL state read back is the recorded one, draw for draw (`DrawStateTests`).
- **Constant ids and pipeline lists.** Five passes (the particle step, the output stage, the canvas quad, the projector pass's
  surfaces and the raymarcher) set their constants by ids generated with the program table (`ProgramIds`), and each pass lists the
  pipelines it can draw, which the warm-up makes before the first frame within `RenderEngine.WarmUpBound` (20 s); past it the
  render host starts with a journalled fault and the first draws make what the warm-up had not, counted
  (`IPipelineCache.RenderThreadMakes`).
- **The tests.** Every GPU test of the Render suite but the GL backend's own runs on a backend fixture whose legs are the backends
  the job has (GL today) and draws through the device a leg hands it; the GL backend's own tests, each listed by name, name GL
  types and some open GL contexts of their own. Every pixel golden and STATE fixture is unedited: the goldens hold within their
  tolerances on llvmpipe in core 3.30 and ES 3.00, and the STATE fixtures are written again byte for byte.
- **Not proven.** L20, the GL backend behind the interface on NVIDIA, AMD and Intel Windows drivers, is not run: the GL backend
  runs on llvmpipe and, on the Windows job, Mesa WGL only.

**Built: one HLSL source and user ISF out of process (W1, `wp3-shaders`).** PlayMap's programs are written once more in HLSL for
the Direct3D 12 backend, and a user's ISF effect reaches validated, signed DXIL outside the engine; no device draws either yet.

- **The HLSL library.** `src/PlayMap.Render.D3D12/Shaders` holds the 40 programs, one file per family, listed in `programs.json`,
  with the render hardware interface's conventions (`Common.hlsli`: every vertex entry ends with `ClipSpace.ToDirect3D`, a
  `float4x4` read as `mul(v, M)` and the normal matrix as `mul(M, v)`, the present unflipped, one root signature with the binding
  block read through `ResourceDescriptorHeap`). The build writes each program's header from the program table and embeds the
  library and, on Windows, the DXIL DXC's executable compiles, with its reflection, started without `DXC_DXIL_DLL_PATH` so that
  dxcompiler's built-in validator signs it; the Windows job keeps every entry's PDB (`hlsl-symbols`).
- **The layout check.** DXC's Linux build signs its DXIL (M6), so every program compiles on both jobs, and `ShaderLayoutTests` hold
  each program's reflection to its `ProgramLayout` in the program table: constants, offsets, counts, block size and `row_major`
  matrices, texture slots sampled exactly where the table says, and the vertex entry's input signature as the table's inputs make
  it. `HlslConventionTests` hold the clip conversion, the matrices' order and the vertex inputs in the source.
- **The shader worker.** `PlayMap shader-worker`, started by the engine with the first source: ISF to GLSL 4.50 (Core's Vulkan
  target), glslang under relaxed rules, `spirv-val`, SPIRV-Cross to Shader Model 6.0 HLSL with user effects' registers and one
  sampler at `s0`, DXC to signed DXIL, each failure in its stage's words with the ISF line a compiler names. The compilers load only
  there, each held to its SHA-256. DXC is its LLVM-licensed compiler alone, dxcompiler, whose built-in validator signs each
  container with the retail hash: `dxcompiler.dll` from Microsoft.Direct3D.DXC on Windows, `libdxcompiler.so` from DXC v1.9.2609's
  Linux release (the folder `PLAYMAP_DXC_DIR` names) on Linux, each with its licence and DXC's third-party notices in
  `licenses/DXC/` beside it in every build and publish, and no `dxil.dll` or `libdxil.so` anywhere (docs/round3/PLAN.md §9
  decision 24; `DxcNativesTests`). The worker's hello and STATE name each native's file; the worker is restarted with backoff, and a
  source that stops it three times fails with words. `FX CHECK` and `FX IMPORT` report each stage; STATE carries
  `fx.compile.worker`.
- **The quarantine.** The kinds a node will not draw, kept in its home: their slots draw bypassed, reading "bypassed" with words at
  no GPU time; `fx.quarantine`, `fx.library.quarantined` and red preflight rows say so; `FX RELEASE <kind>|ALL` (Setup: refused
  armed, never drafted) lifts them. The exe composes the part on every node. Nothing adds a kind yet: wp3-shaders-2's GPU-time
  guard and wp3-stability-2's removal breadcrumbs are to.
- **Not proven.** Pixel parity of the HLSL with the GLSL is wp3-d3d12-core's, and user effects drawn on the device and the public
  ISF corpus counted to DXIL are wp3-shaders-2's.

**Built: the machine platform (W1, `wp3-platform`).** What a show node claims from Windows, what it is and the driver set its shows
run on, every claim read back into STATE with what Windows answered (docs/PLATFORM.md, docs/wire/machine.md); no claim's effect on a
show is measured yet.

- **The seam and the policy.** `src/PlayMap.Core/Machine` holds `IMachinePlatform` with what a platform reads back (`Use`,
  `AwakeClaim`, `TimerMode`, `Power`, answered by their defaults on Core's null platform), thread claims by role, each deadline
  thread's timer (`ThreadClaims.CreateTimer`) and the show doors, and the policy, pure and proven on both jobs: MACHINE SET's words
  and each default with its cause, CPU-set placement, the edition, servicing and GPU vendor tables, the machine preflight's rows and
  the text Windows hands back, parsed. `PlayMap.Platform.Windows`, an edge of Core alone, makes the Win32 calls and the DXGI and
  NVAPI probes through its own declarations, each structure pinned by a layout golden; the engine composes it on Windows and Core's
  null platform elsewhere ("the platform seam is Windows only").
- **The claims.** The process's, as the machine part composes the platform: HIGH process priority, HighQoS with every timer request
  honoured, the GPU scheduling class (NORMAL). Each thread that does show work by its role, through the platform once the host
  points `ThreadClaims` at it (before it starts the render host or any part; the render thread claims once the engine is attached):
  the render thread, decode workers, each audio feeder, the LTC reader, the control lane and the LED sender, each its priority,
  MMCSS (Games for render, Pro Audio for audio and timecode) and CPU sets (the critical pool on the highest efficiency class, never
  a hard affinity). The policy also holds the present, capture, network and background roles' claims (MMCSS's Capture task, EcoQoS
  for background pools), which `PlatformCallsTests` makes on the Windows runner; no node thread claims them yet. Keep-awake under
  `AWAKE ON` while the project has an enabled display output, and the GC's SustainedLowLatency while armed under `GC SHOW`. A
  default is on only where its cause is documented: the GPU scheduling class, the GC's show mode and ONE-CACHE are off until L10
  measures them. A refused claim is amber in STATE and preflight, with Windows' words.
- **Time.** Every deadline thread — the headless pacer, the LED sender, each audio output's feeder — waits on the platform's
  deadline timer made on its thread; on Windows under TIMER HIGH that is the high-resolution waitable timer, 550 µs late at p99 on
  the hosted runner against 15 233 µs for a wait handle's timeout. The p99 of the last 1 000 waits is in STATE, amber in preflight
  over 1 ms; the collector's pauses are counted from the runtime's own GC events into a histogram.
- **Identity and the driver lock.** `machine.identity`: the build, the edition with its support tier, the CPU by efficiency class,
  every GPU by LUID with its driver, vendor tier and support level (RTX PRO told from RTX by NVAPI's workstation probe, never by the
  name), and the runtimes; `machine.capabilities`: the platform's own probes. `MACHINE LOCK` keeps the driver set in the node's
  settings, never in the project, keyed by vendor, device and name, and preflight names every move from it.
- **Verbs and preflight.** `MACHINE [STATUS]`, `MACHINE SET` and `MACHINE LOCK [CLEAR]` are routed (both changes Setup lines; REALTIME
  high risk), with STATE's `machine` keys, the context's `machine:platform` item on a Windows node and INDEX's `machine` section.
  Preflight's `machine` section reads the build, the edition and the layers it lacks, Smart App Control, servicing, the primary
  display, the networks the show doors are on, power, sleep, the screen saver, a pending reboot, USB and PCIe power saving,
  notifications, Windows Update, HAGS, Memory Integrity and Game Mode, refused claims, the timer and drift, each row a fact with
  words.
- **As built, against the plan's words.** Keep-awake is a power request (`PowerCreateRequest`), not `SetThreadExecutionState`, whose
  state ends with the thread that set it; the Public-profile row knows the show adapter by the addresses the show doors are bound to
  (the line wire, the web port, the clock sync while leading, OSC, Art-Net, sACN), so a node bound to every interface, or with an
  NDI or OMT send open (a send listens on every interface), reads every connected network, and a network whose adapters could not be
  read is read as one show traffic can cross; the power plan is in STATE as `machine.platform.powerPlan`; the dual-CCD option is
  `MACHINE SET CPUSETS ONE-CACHE`, off; the GC's latency mode while armed is built and DEFAULT.
- **Not built.** REALTIME's `GLOBAL_REALTIME` direct queue (wp3-d3d12-core's, docs/round3/PLAN.md §5.5); the runtimes' fill: no
  owner fills one yet, so `machine.identity.runtimes` reads empty (the Agility runtime's is wp3-d3d12-core's, FFmpeg's build
  Media's, the sync board's firmware wp3-framelock's); each media volume's encryption as a preflight fact; a node thread's claim of
  the present, capture, network or background role (the plan thread's Background is wp3-d3d12-passes', the capture threads' Capture
  wp3-capture's; the presenter's helper and the network servers run unclaimed).
- **Not proven.** L10 (each claim's effect on frame time on NVIDIA, AMD and Intel nodes, a hybrid Intel CPU and a dual-CCD CPU), L22
  (a precise Windows thread time) and L23 (the edition's rows and the claims on a clean Home node) are not run; every number above
  is the shared runner's.

**Built: the consoles' safety patterns and the quad that stays (W1, `wp3-desk-ux`).** What the desk lacked of the lighting consoles'
safety patterns, the four-click quad that stays with its corners and a pin moved by one pixel, and Map anything (docs/DESK.md,
docs/wire/undo.md), each proven headless on both CI jobs; no operator has met them in a dark room yet.

- **The GO guard.** While the node's min-GO window after an accepted GO is open on a playlist, every GO control of that playlist draws
  a red border that goes when the window closes. The window runs on the desk's clock, opened by the reply to a GO this desk sent and
  by `STATE.show.lastGo` for a GO from any client, for what is left of it; the GO rows of the first push on a link, which may be the
  STATE the node wrote last, are taken as seen. A GO the node's fence refuses flashes once, its words in the controls' tooltips and
  the attention bar, and no flash starts within 500 ms of the last one's start.
- **Blind in grey.** While STATE.show.blind names this desk's session the whole desk is drawn in its theme's grey, every pane that
  edits the draft says BLIND, and the window's frame is violet; another desk's draft leaves this desk's colours and names its owner.
- **The Oops history.** `UNDO LIST [<n>]` answers the undo steps newest first in field words, with who and when, and `UNDO TO <step>`
  takes a step and every newer one back as one action (one root, one revision, one journal row), drafted for the blind owner and
  allowed for an operator while armed, as `UNDO` is; the desk's Oops panel lists them, each with Undo to here.
- **The look and the status rules.** Dark, the Dark room and Daylight, and a desk brightness from 20 to 100 %, kept in the user's
  desk.json. Every light carries its shape (✓ ok, △ warn, ✕ fault, ■ armed, ○ off, i information) beside its colour, and in the
  templates its word too, a preflight row of information and the Last GO card marked "i info"; each of ok, warn and fault 3:1 or more
  against every surface a light is drawn on in every theme; red marks the air and faults; nothing repeats faster than 2 Hz.
- **Preview age.** A picture's rate from its ring slots' stamps and its age on the desk's clock since the desk read it: past two
  frames of its rate a "stale" badge with the age, and greyed with the reason after a second with no new picture.
- **Closing while armed** asks first ("The show keeps playing on the node") and sends nothing either way.
- **The quad that stays.** An unfinished quad is its projector's draft in the user's desk.json, by node and projector, until Enter or
  Discard, through a tool change, another projector, PLAY and back, a menu entry, the first-light guide closed, a push, a desk restart
  and a reattach to the same node; its points drag and nudge before Enter. A quad's corners drag (`SURFACE CORNER … TO … RASTER`
  through the throttle), are typed in wall pixels and nudge by one pixel; a pin's pixel is typed in its row and nudged by the arrows;
  the first-light guide opens again from the view's right-click and the help.
- **Map anything** (the stretch). A touch on an outlined control sends `BIND LEARN` for its line instead of the line. A control is
  outlined only where its line is one the node's `BIND LEARN` learns (Core's `TargetLine`), never the air's or a panic's; arming ends
  the mode, and so does Esc.
- **The spine's part.** `STATE.show.lastGo` names each playlist's last accepted GO, its leader time, its wall time and its session
  (docs/wire/show.md), added through the spine amendment lane (docs/round3/PLAN.md §5.7) for the GO guard.
- **For the installer.** `ConnectionManager` takes the maker of its links, the maker of this machine's engine supervisor and the clock
  its waits run on (`ConnectOwnTests`), and `EngineSupervisor.Start` answers whether it began a watch, Connect saying "Waiting for
  this machine's engine…" when it did not, so wp3-installer's supervised machine can hand it a supervisor that starts no engine.
- **As built, against the plan's words** (docs/round3/PLAN.md §3.6 items 4 and 5, amended to the code). Three lights each 3:1 from the
  others cannot all be 3:1 from a panel as dark as `#191C20`, so each light is 3:1 or more against every surface it is drawn on in
  every theme, with a shape beside it and, in the templates, a word; a picture's age is read on the desk's clock, since the slots' stamps are on the node's, so a ring that delivers
  regularly but late is not called stale.
- **Not proven.** L19, the formative dark-room session with three operators (docs/round3/lab/L19.md), is not run.

**Built: the installer, the supervisor and the version rules (W1, `wp3-installer`).** A per-machine installer built with Inno Setup
this round, the owner's choice (an MSI is revisited next round), and the supervising service that keeps the engine running in the
show user's session (docs/INSTALL.md, docs/wire/install.md); proven elevated on the Windows runner and on no clean machine yet.

- **The installer.** `installer/PlayMap.iss`, an EXE built by Inno Setup 7.1, into `C:\Program Files\PlayMap` only: the ReadyToRun
  publish with the shader worker's natives (of DXC its compiler alone, `dxcompiler.dll`, with its licence and notices in
  `licenses\DXC\`), FFmpeg 9.0.2's LGPL shared libraries as replaceable files in `ffmpeg\` with their licence texts, the Agility
  SDK's `D3D12Core.dll` in `D3D12\`, libvmx, the supervisor, the notices beside the files (except the texts of the libraries linked
  into FFmpeg's DLLs and of glslang inside shaderc, named there by their licences and laid down at the integration pass, the "Not
  built" bullet below), and the `SHA256SUMS` of every file laid
  down. A Windows build below 26100, an older build over a newer one and the same build again are refused with words; while Smart
  App Control evaluates, one warning page says what Windows does once it enforces.
- **The licence page.** It shows `installer/licence.txt` before anything is laid down, and the install keeps it: a section for
  PlayMap's own terms, none named yet; the pinned Agility SDK package's `LICENSE.txt` verbatim as the terms a person agrees to for
  `D3D12Core.dll`, the owner accepting Microsoft's distribution terms, the indemnity included; and where the other components'
  notices are. A quiet install shows no page and lays nothing down without `/ACCEPTTERMS=yes`. `InstallerTermsTests` hold the page
  to the pinned package on both jobs.
- **Machine-level actions, by the supervisor's commands.** Once the files are laid, `PlayMap.Supervisor.exe install` (elevated) makes
  `%ProgramData%\PlayMap` owned by administrators with its own access (SYSTEM and administrators change it, every account reads it),
  the show user's write access on `dumps` and the engine's folder `supervisor\engine` alone (a folder that is a link, or one another
  account made before the install, refused), WER's LocalDumps, the event source, the firewall rules by `netsh` (TCP 9940 and 9941,
  UDP 9928, 9942, 9943, 6454, 5568 and 5353, on the private and domain profiles scoped to the local subnet, Public too with
  `/PUBLICFIREWALL=1`), `SeIncreaseBasePriorityPrivilege` for the account `/SHOWUSER=` names, and the service with its recovery
  actions, and marks the machine supervised last, once the service runs; the uninstall takes each back, the show user's write access
  among them, and leaves the folders. No URL reservation is made: a standard account serves 9940.
- **The armed check.** Before an install, before an upgrade replaces anything and before an uninstall, `preinstall-check` asks the
  engine and fails closed: an engine answering armed refuses with the node's words, and one that does not answer within 5 s, or
  answers with an error, refuses too; a program other than the supervised engine running from the folder refuses an upgrade or an
  uninstall.
- **The supervisor.** The `PlayMapSupervisor` service (LocalSystem) starts `PlayMap.exe engine --supervised` in the show user's
  console session, never session 0, suspended until its status file names it (or until that write has failed, which `supervisor.log`
  records, so a write that could not be made leaves the engine neither suspended nor without a trace), restarts it with backoff (1 s doubling to 30 s),
  stops trying after five restarts in ten minutes, adopts a running engine only by the identity rule
  (`Core/Machine/EngineIdentity.cs`) and only reads the engine's pid record, and writes its status file and log in a folder the show
  user cannot change, which STATE's `machine.install`, preflight's `install` section and the desk's Connect read; `status`, `stop`
  and `resume` ask it on its pipe. Every stop sets the engine's stop event, on which a supervised engine stops as any asked stop
  does, during its start or once up, journalling that the supervisor asked; the next engine journals the cause of the stop before
  it; an engine still running 5 s after the event is terminated. On a supervised machine the desk attaches to that engine and starts
  none, and says the supervisor's state, cause and resume line when that engine does not answer.
- **The version rules.** `Version.props` refuses a MAJOR or MINOR above 255; the installer's version is MAJOR.MINOR.BUILD
  (`BuildInfo.MsiVersion`), from numbered builds only; the installer job's release order refuses a version not above the last
  release's ("raise MINOR").
- **Unsigned.** The portable folder and the installer are named `-unsigned`, each with its `SHA256SUMS` (the installer's artifact
  with `SHA256SUMS.payload` too), and docs/INSTALL.md says, before the download, what SmartScreen, UAC and Smart App Control do with
  them.
- **The spine's part.** Through the amendment lane (docs/round3/PLAN.md §5.7), each a "Spine: " commit before the fill that uses it:
  the `Install` hook in the exe's composition, which carries preflight's `install` section; a supervised engine's wait on the stop
  event its `--stop-event` names (`SupervisorNames`: a name drawn for each start, opened with Synchronize and ReadPermissions and kept
  only when SYSTEM or administrators made it), journalled when it ends a start too; the supervisor's status
  record in Core (`SupervisorStatus`) in the supervisor's folder, and the engine's pid record in the engine's folder inside it; the
  identity rule in Core, which every reader of the engine's pid record and `EnginePidRecord.TryWrite` hold a record to; and the
  connection manager's seams for a supervised machine and the supervisor's status, with Connect's supervised sentence.
- **As built, against the plan's words.** An EXE, not the MSI of docs/round3/PLAN.md §3.5 items 3 and 4 (M17; §9 decision 3): it
  gives up the automatic undo of service and registry changes, repair and `msiexec`, the order docs/INSTALL.md gives an upgrade and
  an uninstall standing in for the undo; the account right is granted by `PlayMap.Supervisor.exe install --show-user` once the
  files are laid, not by a deferred custom action, and only to an account the install names; the installer goes into Program Files
  only, a `/DIR=` elsewhere refused; STATE's `machine.install` carries no `policies` block (the design's STATE example has one) and
  no edition of its own (the machine platform's `machine.identity.os` has it), and preflight's `install:policies` row says this build
  writes no update policy and names machine preflight's row that says what the edition honours and what holds updates back.
- **Not built.** `SupervisorRebuildTests`, with wp3-stability-2's merge (docs/round3/PLAN.md §5.5: no phase but `running` is written
  until a rebuild exists); the stretches — the show machine's update and notification policies, a manifest beside each dump, `DnsServiceRegister`, an SBOM; the rest of docs/round3/PLAN.md §5.6 item 4's
  `LicenceTests` (no NDI, Aftermath, WARP, AMD or capture-card binary, FFmpeg reporting no `--enable-gpl`, nothing of WiX, and every
  notice present: the notices of the libraries linked into the FFmpeg DLLs and of glslang inside shaderc), at the integration pass.
- **The heartbeat with no round trip.** The supervisor asks the engine nothing: the render thread writes one record a frame into a
  section made for each start, and the supervisor reads it each half second (docs/round3/design/installer.md §5, "The heartbeat").
  It took the place of answering HEALTH on a thread of its own, and with it the freeze rule is live on an installed node. Not
  measured: the rule on a real node with a display (the lab's supervised run), and the counter through a machine's sleep.
- **Not proven.** L11 (the installed node on IoT Enterprise LTSC: auto-logon, M9 after a cold boot, Shell Launcher, an upgrade
  refused while armed), L18 (the unsigned installer on clean Home and Pro), L21 (ReadyToRun's first ten minutes) and L23's install
  part (the show account and the supervisor on a clean Home node) are not run; that the show account's right reaches the engine's
  token from its next sign-in is Windows' documented rule, read by no test.

**Next** (the plan's packages build these in four waves on the spine — the fifteen of the Windows move and the five for the
owner's requirements; GL stays the reference backend through the round and retires once the pixel and timing evidence agrees; at
the round's end the integration pass updates the statuses of the items in the last column):

| Item | Package | Moves |
|---|---|---|
| A rendering hardware interface cut at `GlDevice`, GL behind it with unchanged pixels. **Built** (above), its pixel goldens unedited and holding within their tolerances; L20 not run | wp3-rhi | — |
| Direct3D 12 behind it: the device, queues, fences, memory, DRED and Aftermath, every pixel scene on WARP in CI | wp3-d3d12-core | — |
| The render graph compiled on show change; pipelines compiled at arm and keyed by driver; bindless records; zero allocation on a warm frame, modulated layers included | wp3-d3d12-passes, -2 | R2.8 |
| One HLSL source for PlayMap's programs; user ISF through SPIR-V in a shader worker, a crashing shader quarantined. **Built** (above): the library compiled to signed DXIL and held to the program table on both jobs, the worker's road to DXIL, the quarantine and `FX RELEASE`; no device draws the DXIL yet, and what quarantines a crashing shader is wp3-shaders-2's and wp3-stability-2's | wp3-shaders | — |
| User ISF effects drawn on the Direct3D 12 device; a GPU-time guard per effect slot; the public ISF corpus counted on the new road | wp3-shaders-2 | — |
| Flip-model presenters on Direct3D 12, Independent Flip proven per output, one queued frame, the frame drawn for its predicted display instant, HDR10 and 10-bit | wp3-present | R2.1, R2.5, M21 |
| The present barrier on Direct3D 12 and the swap group on OpenGL where the hardware allows them (RTX PRO Sync), each output locked by its own evidence; every other output in the software lock, reporting measured phase, never in a locked state | wp3-framelock | R4.2 |
| D3D12VA decode sampled in place, the copy-queue upload arena, Spout through a D3D11 side device | wp3-video | R2.2 |
| The Windows platform seam: QoS, timers, MMCSS, process and GPU priority, keep-awake, the GC's latency mode while armed; the node's identity and drivers in STATE; machine preflight with driver drift. **Built** (above): every claim read back into STATE, every deadline thread on the platform's timer, the identity, the driver lock and machine preflight; not the `GLOBAL_REALTIME` queue (wp3-d3d12-core's) or the runtimes' fill; L10, L22 and L23 not run | wp3-platform | R2.8, R2.9 |
| A watermark read back by an independent observer; the shown-frame heartbeat; `LATENCY STEP`; one rebuild path for a lost device, rehearsed in CI | wp3-stability, -2 | R1.11 |
| Shared-texture previews into the desk; the desk's UI-stall watchdog and push budget | wp3-desk-gpu | — |
| The GO guard, blind in grey, the Oops history, dark-room and daylight themes, status by shape and word, preview age. **Built** (above), with the closing question while armed and Map anything; L19 not run | wp3-desk-ux | M20 (the night theme) |
| A per-machine installer on every Windows 11 edition, built with Inno Setup this round (an MSI next round), unsigned with a SHA-256 list, the Direct3D 12 runtime inside it under a licence page, with a supervising service, the engine in an auto-logged-on show user's session (never as administrator, never in session 0, every machine-level action done once by the installer), the installer's version rules, an install refused while the show is armed. **Built** (above): the installer with its licence page, the supervisor, every machine-level action by its commands, the version rules, the armed check that fails closed and STATE `machine.install`, proven on the Windows runner; not the freeze rule's stop (it waits for wp3-stability's shown frames) or the stretches; L11, L18, L21 and L23's install part not run | wp3-installer | R0.7, R4.5 (boot to show), R4.6 (in part: never updating an armed node) |
| The four-click quad that stays when the person looks away, its corners dragged, typed and nudged, a pin typed and nudged. **Built** (above); L19 not run | wp3-desk-ux | — |
| Docked, floating and collapsible panes; a menu bar, a palette and a typed console, with every command and feature reached from the menu bar and right-click menus, never only by typing; right-click menus generated from the catalogue; colour for status, identity and stage, never the only cue; the assistant's pane | wp3-desk-shell | R3.11 (the palette) |
| Every corner, pin and warp handle dragged, typed and nudged by one pixel; what each screen shows; the advanced panes (effects chains, modulation and bindings, an area pane per STATE block) | wp3-desk-map | — |
| One canvas across outputs — side by side, stacked, or a double-stacked blend (`CANVAS SPAN`, a pattern drawn across it); every automatic result a layer under the hand's | wp3-canvas | — |
| Guided workflows — two projectors blended or stacked on a flat screen, a film mapped onto a wall so it reads undistorted from the audience, an object with one or two projectors — by hand, automatically or with the assistant; Simple that hides | wp3-workflows | R3.11 (Simple/Pro) |
| Capture cards in the video I/O hub (Media Foundation, DeckLink), no CPU copy where the card and Direct3D 12 allow, the pass-through output with its late sample, the input's phase and its latency measured | wp3-capture | M13 (in part: DeckLink) |

What only real hardware can show — Direct3D 12 against GL on the present ledger, Independent Flip with PresentMon beside STATE, a
Sync wall, real TDRs, a Home node, two projectors on a screen, a capture card's loop-through — is the plan's lab checklist
(`docs/round3/PLAN.md` §7). No lab exists yet, so every line will be reported not run, and AUTO will stay OpenGL on every machine; it
becomes Direct3D 12 on a GPU tier only with that tier's parity record.

**Built beside the round: the lab kit (E4).** `tools/lab-kit` is one command for one Windows laptop on no show: what PlayMap costs at process
class HIGH and at NORMAL, alone, beside a full load and with the desk in front (K1, K2), how its OpenGL picture gets to a display (K3), the
composition swapchain (L4), and the open project's own graphics time (K5). It gives every other line of §7 its reason, and the Windows job
builds it. **Not run on a real computer yet**: no figure exists, and L4 stays not run until a folder is in `docs/round3/lab/records/`. K4, a
made load at the display's own size, is not built; it is worth building only if K5 leaves the question open (`docs/round3/lab/KIT.md`).

## 1. How we chose the order

1. **First light, then smoothness, then interop, then show-floor discipline.** Nothing else matters if the wall stutters.
2. **Serve 3D mapping artists, corporate AV and installs first.** Serve VJs early through interop so PlayMap can be the mapper behind Resolume or TouchDesigner; build the instrument layer mid-term.
3. **Every feature ships as verbs:** a verb with typed parameters, a STATE key, a model field and a `DeskAction`, enforced in CI (`DeskVerbRuleTests`). Each is reached from the menu bar and, where it names an object, from that object's right-click menu, never only by typing (`MenuCoverageTests`, from wp3-desk-shell on).
4. **Measure before we claim.** Publish scan time, RMS, sync offset, layer counts and latency per release. Until then, every "better than" is a hypothesis.

Decisions where the lenses disagreed are in docs/COMPETITIVE.md §8. In short: first light on GL 3.3, then Direct3D 12 behind an RHI as the primary renderer, OpenGL the reference until parity, Vulkan not carried; no timeline engine; `PICK`/`HIGHLIGHT`/`CURSOR` in Round 1 and the phone in Round 3; risk gating depends on the caller; Spout and OMT always available, NDI as a plugin; 10-bit and a linear FP16 pipeline first, 10-bit and HDR10 on the Direct3D 12 presenters in round 3, HLG demand-driven; show nodes on Windows 11 only, a macOS desk driving a Windows node mid-term; no scope freeze.

## 2. Near term: Rounds 0–4

### Round 0: First light (gate)

| ID | Item | Impact | Effort | Depends on |
|---|---|---|---|---|
| R0.1 | Implement the engine seams with the real media, render, network and scan backends; `Program.Main` runs the desk and `engine [headless]`. **Built.** | ★★★ | L | — |
| R0.2 | Merge the desk; the desk talks to the real engine over `EngineLinkClient`; optimistic edits roll back with a reason chip when the engine refuses (docs/UX.md §3.5). **Built:** the desk, on the real engine over `EngineLinkClient`; not the reason-chip roll-back | ★★★ | M | R0.1 |
| R0.3 | One output window fullscreen, one corner-pinned quad, an H.264 clip and a generator, driven by verbs. **Built in code:** `LIGHT WALL`, `SURFACE QUAD`, FFmpeg clips and generators by verbs; not yet run on a projector | ★★★ | M | R0.1 |
| R0.4 | Self-hosted Windows CI runner with NVIDIA and AMD GPUs and FFmpeg; nightly soak counts missed vblanks. **Built in part:** the hosted Windows job runs every test project on WARP and Mesa llvmpipe with the pinned FFmpeg, and builds the native test doubles (the fake NDI runtime, libvmx) with the runner's clang, so the NDI and OMT suites run there as on Linux; no GPU runner and no soak | ★★★ | M | R0.1 |
| R0.5 | Hardware lab: three projectors from different makers (one DLP, one 3LCD or LCoS, one short-throw; at least one install model with internal warp); two nodes (RTX PRO with a sync card, GeForce); two UVC webcams (one with manual exposure, one without); an iPhone and an Android phone; a white box, a curved flat, a textured sculpture; material samples (scrim, glossy, black, glass). **Not yet:** no lab exists (docs/round3/PLAN.md D15; the rule in §0) | ★★★ | M + purchase | — |
| R0.6 | Missed vblanks, present mode and p95 frame time per output in STATE. **Built:** `outputs[].present` (missed vblanks, `missed60s`, the late share), `outputs[].frameMsP95`, `machine.present` (path and dialect), `OUTPUT STATS`, `PRESENT RESET` | ★★ | S | R0.3 |
| R0.7 | Release builds, unsigned this round and named `-unsigned`, each with a `SHA256SUMS` file; a SmartScreen and antivirus false-positive check; the firewall rules written once by the installer; FFmpeg as the LGPL build's replaceable libraries, with notices. Signing is next round's, with an identity the owner chooses (docs/round3/PLAN.md §9 decision 2). **Built in part:** the tests' media are made with LGPL-compatible encoders (OpenH264, Kvazaar, FFmpeg's own MPEG-4 part 2 and FFV1, ProRes, HAP, PCM, AAC), checked for any GPL encoder's mark; the one exception is a 10-bit HEVC clip made by libx265 at test time and never committed, kept by the owner's decision, since no LGPL-compatible encoder here writes 10-bit HEVC. Also built (wp3-installer): the unsigned Inno Setup installer with its `SHA256SUMS`, its licence page and a quiet install's `/ACCEPTTERMS=yes`, its firewall rules, the notices beside the files in it and in the portable folder (except the texts of the libraries linked into FFmpeg's DLLs and of glslang inside shaderc, named by their licences and laid down at the integration pass), and the LGPL FFmpeg under every decode test and inside the installer, with its licence texts; `LicenceTests` on the installer's payload and the portable folder (DXC's compiler alone with its licence and notices, and the notices naming every package and native library each carries), the rest of docs/round3/PLAN.md §5.6 item 4 at the round's integration pass. The SmartScreen and antivirus check waits for a lab (SmartScreen is the plan's L18) | ★★★ | S | R0.1 |

**Exit:** a fresh Windows PC plays a looped clip on a projector from the real desk for 24 hours with the missed-vblank count published (it need not be zero yet).

### Round 1: First real map

| ID | Item | Impact | Effort | Depends on |
|---|---|---|---|---|
| R1.1 | Scan runner (`IScanBackend`): patterns and capture together, frame-ID tags, settle detection, exposure as a multiple of the refresh period; `SCAN START/APPLY` work. **Built:** `SCAN START/APPLY/SURFACE` with frame tags, the settle detector, a shutter-closed black frame and a latency stage, on a capture camera or the simulator | ★★★ | L | R0 |
| R1.2 | `PROJECTOR SOLVE` and `BLEND SOLVE` on real input; results as named immutable snapshots with a fallback; per-projector re-solve that leaves masks and lattices untouched (projector-moved case). **Built in code:** the calibration ledger (immutable snapshots, a fallback) and `CALIBRATION RESOLVE`, from the pins as they stand or, with `CAMERA`, from a calibrated camera's look at only the named projectors: jittered dots matched against where the project says they land, a moved camera told from a moved projector, only the movers' poses solved again with their optics kept (the QUICK rung) and checked on the wall, applied within the gate or staged, their pins and pixel quads re-seated and an automatic blend solved again; masks, 3D surfaces and output warps untouched. In the stage simulator, of three projectors the one knocked 0.8° and 2 cm is found moved and re-solved alone, within 0.3 px p95 of the truth on the wall, in five frames (0.5 s of patterns) (docs/CALIBRATION.md). **Lab only:** a re-solve through a real camera. Next: the LENS, CODED and DENSE rungs (a mover whose pose alone does not fit), re-solving the camera when it moved, a stored reference look, the drift monitor, lens read-back triggers and before/after on the wall | ★★★ | M | R1.1 |
| R1.3 | Projector verbs: `PROJECTOR POWER/SHUTTER/INPUT/LENS/RESETGEOM`; model link Projector → device; geometry reset before every scan; read and set low-latency mode where exposed; verify NEC and Sony drivers. **Built** as `DEVICE POWER/SHUTTER/INPUT/FREEZE/LENS/RAW/PREPARE/IDENTIFY`, `DEVICE ADD … PROJECTOR`, the scan runner readying each projector, and `DEVICE NATIVE`, which reads a Panasonic's own geometry and edge blend (queries only) for the double-correction guard; not the low-latency mode, nor a snapshot, neutral and restore of a projector's own processing. **Lab only:** every protocol against a real projector, a Panasonic's answers to the guard's reads, and the NEC and Sony checks | ★★★ | M | R0.5 |
| R1.4 | Explainable calibration score: RMS plus penalties (decoded %, focus, coverage, overlap under 20%, lens-lock violation), each with a fix link; confidence map projectable onto the object. **Built:** one score with terms, fix lines and A/B/C/F grades in STATE (docs/CALIBRATION.md); the confidence map is a preview view, not projected | ★★★ | M | R1.2 |
| R1.5 | Edit overlay pass: video cursor, selected-surface outline, lattice and mask on the wall, surface names, flash grid; stripped when armed. **Built:** outlines, handles, lattices and cursors through the output's warp, nothing while armed (`OVERLAY`, `CURSOR`); not masks, surface names, pins or the flash grid | ★★★ | M | R0.3 |
| R1.6 | 2D quad path (4 clicks, arrow nudges, promote to lattice keeping its shape). **Built:** `SURFACE QUAD`, `HANDLE`, `SURFACE LATTICE` | ★★★ | S | R1.5 |
| R1.7 | Click-to-surface verbs (`SURFACE FROM-POINT`) on the classical segmenter plus a pinned SAM 2.1-tiny ONNX export (with the previous-mask input) and checksum; licence of the export checked. Text select (`FROM-TEXT`) is mid-term (M30). **Built in part:** `SCAN SURFACE <scan> x y` and `REGION` on the classical segmenter and an optional ONNX model, `ON <projector>` for what one projector lights of a region, and `SCAN SUGGEST`, which offers a scan's measured regions as surfaces, each a proposal only a person approves; no `SURFACE FROM-POINT` row | ★★★ | M | R1.1 |
| R1.8 | Verb-first contract and CI check; verbs for pin warp, masks and pen, coverage, output layout, live inputs, audio volume, vision (select, suggest). **Built in part:** typed parameters on every row, `VERBS` marking each available or not, the live inputs' verbs (`INPUT …`, docs/wire/videoio.md); every line the desk can send is checked against the catalogue in CI (`DeskVerbRuleTests`); no check that every verb has a `DeskAction` | ★★★ | M | R0.2 |
| R1.9 | Engine-served `/scan` phone camera page (JPEG over WebSocket, frame envelope with time, intrinsics and pose). **Built:** the node serves the page on its own certificate under `/scan`; a one-time `PHONE INVITE`; lock-step capture paced by what the phone has seen; the phone as an align camera; a phone's (or any camera's) further views `INTO` a scan, solved together with the rest, and a folder camera for a tethered camera or a person shooting into a folder; the closed browser loop runs the real page in Chromium against a node on Xvfb (docs/PHONESCAN.md). **Lab only:** real phones. Next: coverage shown on the wall (`SCAN COVERAGE … SHOW`), metric scale from a tape or a phone's depth, and the desk's phone path | ★★ | M | R1.1 |
| R1.10 | Render Fade and Dip transitions in linear light. **Built:** scheduled switches mix across the incoming item's window, and so does a `PLAYLIST GO`, `NEXT` or `PREV` by hand, its window opening at the GO's instant; a playlist in a sync group cuts at the GO. Next: the window carried in the leader's anchor, so a group fades together | ★★ | S | R0.3 |
| R1.11 | `LATENCY MEASURE` with the scan camera; per-output latency stored and fed into frame selection. **Built in part:** each output's input lag (`latencyMs`) gives the node's air latency, which frame selection draws for, and holds the faster outputs back whole frames in a delay ring (docs/OUTPUT.md), and a sync group raises every member's air latency to the group's (R2.7); not the camera's measure | ★★ | S | R1.1 |
| R1.12 | `PICK RAY`, `PICK PIXEL`, `HIGHLIGHT`, `CURSOR` verbs (desk on-wall cursor and hover; XR Phase 0). **Built:** `CURSOR`, put on the wall's cursor board as its line arrives (off the control lane), with its latency counted from that arrival to the frame that draws it and published as the p95 over the last 300 moves (`STATE.air.overlay.cursorP95Ms`; two cursors moving 300 times are drawn within two frames at p95 in the tests, with nothing allocated). Next: `PICK RAY`, `PICK PIXEL` and `HIGHLIGHT` | ★★★ | S | R1.5, R1.2 |
| R1.13 | Scan preflight: camera capability probe (manual exposure, focus and white-balance lock, MJPEG, banding risk) and projector-settings card (dynamic contrast, iris, eco, interpolation, auto keystone); a tested camera list published | ★★★ | M | R1.1, R1.3 |
| R1.14 | Per-material fallbacks: every low-confidence surface after a partial scan keeps a manual path (pins, quad, lattice on the frozen camera image); Robust and Difficult scan modes exposed | ★★ | S | R1.1 |

**Exit:** "map a box with one projector and a webcam" (docs/UX.md §5.0) is timed on a tested webcam in an office-lit room with the RMS published, and the §5.1 storyboard is filmed.

### Round 2: Smooth playback

| ID | Item | Impact | Effort | Depends on |
|---|---|---|---|---|
| R2.1 | Flip-model presenters: one swap chain per output, waitable object, frame statistics as vblank truth, verified independent flip, one present thread per adapter. Round 3 builds them on Direct3D 12 (wp3-present); the Direct3D 11 path through ANGLE below is their experimental forerunner and is deleted next round with GL's other paths. GL 3.3 stays the reference backend, with the Linux development loop, until the pixel and timing evidence agrees, then retires (docs/round3/PLAN.md D2). **Built in part:** the presenter seam, vblank truth per output (`VblankClock`, `PresentLedger`), the OpenGL ES 3.00 dialect and the flip-model path (experimental, `PRESENT PATH DXGI`; AUTO is GL): ANGLE on PlayMap's own device, one waitable FLIP_DISCARD swap chain per display output, frame statistics as vblank truth, the present fuse (a start that never reached its first frames runs OpenGL until `PRESENT RESET` or `PRESENT PATH DXGI`), per-output latency and the device's one lock shared with decoders (docs/OUTPUT.md), run on the Windows CI's WARP; not verified independent flip or a present thread per adapter. **Lab only:** a DXGI start, its frame statistics and independent flip on NVIDIA, AMD and Intel GPUs, and per-output latency on displays of different lag | ★★★ | L | R0 |
| R2.2 | Zero-copy decode: hardware-decoded frames sampled in place on the renderer's own device (D3D12VA on the Direct3D 12 device, NV12 and P010 planes through plane views); "zero-copy yes/no" per source in STATE. **Built in part** (docs/DECODE.md): the decode-path ladder with each source's path and why in STATE, the context and preflight; Linux VAAPI → GL by dmabuf (the import half proven on Mesa); D3D11VA on the renderer's device under its lock with one GPU copy a frame, imported through ANGLE (compile-only here; its device opens on the Windows CI's WARP or says why); `DECODE STATUS` and `DECODE POLICY`. **Lab only:** D3D11VA and VAAPI frames imported on real GPUs, and the device lock under a decoder's load. Next (wp3-video): D3D12VA decode sampled in place and the copy-queue upload arena | ★★★ | M | R2.1 |
| R2.3 | HAP family on the GPU: own parser, chunked Snappy, BC1/BC3/BC4/BC7/BC6H upload; HAP R and HAP HDR, which FFmpeg does not decode. **Built** on the GL path with a BPTC check, each frame's second stage written straight into the render context's persistently mapped upload arena (docs/DECODE.md). **Lab only:** HAP R and HAP HDR files from other encoders, and the layers each real GPU sustains | ★★★ | M | R2.1 (a GL path with a BPTC check can come earlier) |
| R2.4 | Optimise on import: background transcode to HAP Q / HAP R keyed by (hash, codec, params), synced like any asset, source kept; GPU BC7 encoder; runs on the desk or an idle node. **Built** for this node: HAP, HAP Alpha, HAP Q and HAP Q Alpha from PlayMap's own GPU encoder in a worker process, planned by the show's rules (`MEDIA OPTIMISE`; on import under `MEDIA RULE MODE AUTO`), keyed by source hash and recipe (an image sequence's by its rate too), verified by PSNR, kept as the item's versions beside the source and played from its next open (docs/OPTIMISE.md). **Lab only:** the encoder on a real GPU, and its trickle beside a show playing on one. Next: HAP R and HAP HDR (BC7, BC6H), each node fetching its own pick, the farm over idle peers, `ASK` with suggestions, the lossless rewriter, estimates and removing versions | ★★★ | M | R2.3, R2.11 |
| R2.5 | Linear FP16 pipeline; 10-bit outputs (R10G10B10A2). HDR signalling is separate (M21) | ★★ | M | R2.1 |
| R2.6 | `PREFLIGHT` verb: open every asset's decoder per node, disk and upload tests, 60 s presentation soak, EDID check, non-deterministic sources listed; per-node stream budget in STATE/MCP. **Built in part:** `PREFLIGHT [QUICK] [WAIT]` and `PREFLIGHT REPORT` with each package's section and a fix line per row, mapping read through the calibration ledger, the show clock, the links and the show's safety; `PREFLIGHT ALL` merges every member of a sync group, one section per node (docs/SHOW.md); not the soak, the upload tests, the EDID check or the stream budget. **Lab only:** `PREFLIGHT ALL` across machines on a show network | ★★★ | M | R2.3 |
| R2.7 | Measured sync: `pattern.syncmarks` plus a camera give inter-node offset p50/p99 and a "sync certificate" in the show report. **Built in part:** the software measure — each member reports its outputs' vblanks to the leader (PMVB on the clock-sync port), whose board gives each output's phase against a reference with its uncertainty, the next slip, the rate in ppm, mixed rates and one verdict, in STATE, the context, preflight and INDEX (docs/SYNC.md); and `SYNC LATENCY`, the group's air latency set by the leader — stated, or AUTO the largest display latency the leader and its members report, a quiet member keeping its place and a new lead waiting for its members' reports — carried on the feed and written through each node's per-output latency rings (`IPresentBackend.SetGroupAirLatency`); and the frame code — `pattern.framecode`, read out of a recording of one or more outputs by `PlayMap.FrameRead`, which says what each repeated, missed or tore and how many frames two outputs in one camera's picture lie apart (docs/FRAMECODE.md); not the camera's sync marks, an offset under a frame, its p50/p99 or the certificate. **Lab only:** the board and the group's air latency across machines, on real vblanks from displays that differ; the frame code through a real capture card and a real camera. Next: succession lists and the sync certificate | ★★★ | M | R1.11, two nodes |
| R2.8 | .NET determinism: zero allocations per frame (test-enforced), GC latency mode during shows, ReadyToRun warm-up, GC pauses correlated with missed vblanks. **Built in part:** tests hold a warm frame to zero allocations; the control lane's per-tick and per-step methods make no closure at their entry (an IL audit in either build) and the air's sound step allocates nothing in Release; modulated layers, surfaces and effect slots still allocate a drawn project each frame, and per-edit checks and some inputs' steps (sACN, the timecode readers) allocate by their nature | ★★ | S | R0.6 |
| R2.9 | `HARDENING` report: power plan, updates, notifications, driver allow-list, HAGS/MPO, independent flip, TdrDelay, disk; offered after the first frame; a fix applied only on a person's approval. TdrDelay is reported, never changed: long GPU work is split instead (docs/round3/PLAN.md D10). On Home no Windows Update policy is written (D4). Round 3's machine preflight (wp3-platform) reads the power plan, a pending reboot, driver drift from `MACHINE LOCK`'s set and the edition's limits as facts with words, and each output's Independent Flip is named by wp3-present; the supervisor applying an approved fix (`MACHINE HARDEN`) is next round's | ★★ | M | R2.1 |
| R2.10 | Frame-rate handling: per-output refresh choice, cadence report for 23.976/25/29.97/50 fps content, VRR/G-Sync off, mixed refresh rates refused within a sync group. **Built in part:** `SYNC APPLY` refuses a node's outputs at mixed rates, and a sync group's board and preflight name a mixed rate across its nodes (red in preflight, with the `SET <output> refreshHz` line that fixes it, to run on the node that owns the output); no cadence report or VRR check. **Lab only:** a group's mixed rates read from real displays across machines | ★★ | M | R2.1 |
| R2.11 | GPU contention policy: inference, transcode and scan decoding prefer the desk or an idle node, run at low priority on a show node in rehearsal, and are refused on an armed node. **Built for transcode:** the optimise worker runs at a lowered CPU priority, trickles while a show plays (a rest after each frame keeps its work to 15 % of the time), pauses after a dropped frame and waits while armed, and `MEDIA OPTIMISE` is refused on an armed node. The node's CPU loops and its heaviest jobs run on Core's compute threads (`Compute`), one fewer than the processors beside a loop's calling thread, never on the shared thread pool the lanes, sockets and timers need: every data-parallel loop under `src/` (a source scan in the Core suite holds them to it, and holds every file's other pool work to a reviewed count); and, through `Compute.RunAsync`, the solves, scan decodes and simulators of the scan, align, resolve, blend, mapping, site and stack work, the stage's automatic blend, thumbnails' conversion and encode, `MEDIA INSPECT`'s and the decode measure's HAP decodes, the scan views' pictures, a probe's first frame, the site preflight check and ONNX inference. What the air waits for is never queued behind a solve that holds every compute thread: still decodes stay on the pool, and the stage's table builder runs on a thread of its own, its loops on it and the compute threads that are free. Not inference or scan decoding at a lowered priority, nor moving work to the desk or an idle node. **Lab only:** the trickle and the pause after a dropped frame beside a real show's load | ★★ | S | R0.1 |

**Exit:** published layer counts per GPU for HAP, HAP Q, H.264 and ProRes; a 72-hour soak across two outputs with zero missed vblanks; a measured two-node sync offset.

### Round 3: Plays with others

| ID | Item | Impact | Effort | Depends on |
|---|---|---|---|---|
| R3.1 | Bindings layer: input → verb or `SET` path with range, curve and soft takeover; right-click **Bind…** learn; feedback capped at 50 Hz; encoder support for fine geometry. **Built** (`BIND`, docs/CONTROL.md), with the desk's right-click **Bind ▸** (`BIND LEARN` on each of the object's own actions; Esc ends a learn) | ★★★ | M | R1.8 |
| R3.2 | OSC in/out with a verb-mirroring address space and OSCQuery; MIDI 1.0; Art-Net/sACN input. **Built:** OSC in and feedback out, MIDI 1.0 in, Art-Net and sACN in; not OSCQuery or MIDI out | ★★★ | M | R3.1 |
| R3.3 | Spout in/out; OMT in/out; NDI 6.3.x as an optional plugin through the user-installed runtime; NDI/OMT out per output plus multiview; NDI PTZ cameras as scan cameras. **Built** (docs/VIDEO.md): OMT and NDI in and out — live inputs received once with health, tally, a backup and a loss policy; sends of an output, a canvas or a source packed on the GPU on the show clock's grid, following the air; Spout in and out on Windows (receive in Spout's order, sends fed by the send stage; run on the Windows CI's WARP; docs/VIDEO.md); not multiview sends, prewarp taps, Spout's GPU send stage or PTZ scan cameras. **Lab only:** a real NDI runtime (the user's own install, loaded at run time; the tests compile a fake one), Spout with Resolume and TouchDesigner on a real GPU, and the video checklist on a second machine (docs/VIDEO.md) | ★★★ | M | R2.1 |
| R3.4 | Companion module generated from `/api/verbs` and STATE, with connection status. **Built** (docs/COMPANION.md): the node's side and the module (`integrations/companion-module-playmap`); not the typed recorder, or Live slots that press projectors, surfaces and faults. **Lab only:** the module in a running Companion with a deck (the tests run it in Companion's own host layer against a fake node and the real engine) | ★★ | S | R1.8 |
| R3.5 | Show Mode (`SHOW ARM`), blind edit with commit at a boundary, panic outcomes, locks, live actions out of undo, risk gating by caller, armed permission table (docs/UX.md §7.1). **Built** (docs/SHOW.md): blind edit is one draft per node, seen in the editor's draft view, diffed in field words with its conflicts named, and landed by `BLIND COMMIT NOW/AT/NEXT/ON GO` as one undo step at a show boundary; a sync group's leader carries `PANIC`, `PANIC CLEAR`, `BLACKOUT` and `MASTER` to every member, their fades running from the leader's instant, each member answering with a receipt, and `SHOW ARM/DISARM ALL` to the whole group. Next: a draft per session, soft edit leases, parked edits, `BLIND ON ALL`, a draft view at a chosen size, the draft's own stage meshes in its view and on the commit's frame, a commit that prerolls a clip the draft adds, a draft that survives a restart; a group lead for `BLACKOUT` so members switch on the leader's frame | ★★★ | M | R0.2 |
| R3.6 | Playlist ergonomics: per-item behaviours, on-start/on-end verb actions, load vs take, countdown colours, non-deterministic badge, optional grid view | ★★ | M | R1.10 |
| R3.7 | Timecode chase as a fitted anchor (LTC on audio in, MTC, Art-Net TC, Stagewatch LTC over the Show Bus), explicit freewheel and offset sign, TC-locked playlists, per-item keyframed `SET` tracks. **Built** (docs/TIMECODE.md) but Stagewatch LTC over the Show Bus and the keyframed tracks | ★★★ | M | R3.2 |
| R3.8 | `/remote` PWA: role pages, QR pairing, roles and armed permissions, dark-room show strip, object cards | ★★★ | M | R3.5 |
| R3.9 | `FIDUCIAL FLASH`, `REGISTER`, phone point-and-tap (iPhone freeze-frame, Android WebXR), beam guard | ★★★ | M | R3.8, R1.9, R1.11, R1.12 |
| R3.10 | Laser-pointer pick through the rig camera (XR Phase 0.5) | ★★ | S | R1.12, R1.11 |
| R3.11 | Ctrl+K palette (natural language falls through to a staged assistant proposal), last-action panel generated from verb parameters, universal micro-gestures, Simple/Pro switch. **Built in part:** Simple/Pro is a desk preference (Ctrl+Shift+P) that hides nothing yet | ★★ | M | R1.8 |
| R3.12 | "Bring my setup": import Resolume Advanced Output XML and MPCDI | ★★ | M | R1.8 |
| R3.13 | "Send to designer": per-surface UV templates (PNG/PSD/SVG) with names, sizes and safe areas; re-import by surface ID | ★★ | S | R1.7 |
| R3.14 | Network and AI security posture: pairing required for remote verbs, MCP off until enabled, firewall profile, assistant context treats names, metadata and web content as data. **Built in part:** pairing for every verb that changes something, foreign Origins and Hosts refused on the web port, secrets kept out of lines and the journal; MCP is on by default | ★★★ | S | R3.5 |

**Exit:** PlayMap maps a Resolume Spout feed onto scanned surfaces, is driven from an APC40 and a Stream Deck, chases LTC, and a phone and a laser pointer each select a surface by pointing at it.

### Round 4: Show-floor grade

| ID | Item | Impact | Effort | Depends on |
|---|---|---|---|---|
| R4.1 | Mirror redundancy **for deterministic sources**: the backup renders the identical frame; fenced leader election; frame-health auto-takeover with a timeout; `FAILOVER` verb; routing by projector input or router; no automatic switch-back mid-show; live editing continues after failover. Non-deterministic sources are flagged in preflight. **Built for a manual takeover** (docs/FLEET.md): the hot backup draws the primary's frame to the byte, `FAILOVER` takes the show by epoch (kept on disk, the rename flushed, before the backup serves) and the old primary fences itself (one that comes back after the takeover sends nothing before it does), routes switch a projector's input with its read-back, `FAILBACK CONFIRM` swaps the two, only the node with the show sends LED data, video and sound; automatic takeover on silence and a succession list are next round, and WARM and COLD backups, frame keys and a router step after them. **Lab only:** the drill on real projectors and a second machine, and a power cut just after a takeover | ★★★ | L | R2.7, R1.3 |
| R4.2 | Hardware frame lock where the hardware allows it; a per-output chip (house-locked, framelocked or grouped, else free with its tier "software" and its measured phase); counter-wrap handling; sync-card firmware caveats in preflight. **Built in part:** the per-output lock machine, `SYNC APPLY/LEAVE/REJOIN`, wrap-safe counters, a sync group's members joining and leaving the leader's lock with its counter anchor through the anchor feed; the NVAPI tier is compile-only and locks no output yet. Next (wp3-framelock): on professional GPUs with RTX PRO Sync, NVAPI's present barrier on Direct3D 12 and the `WGL_NV_swap_group` swap group on OpenGL, each output locked only by its own evidence. The DXGI path (`PRESENT PATH DXGI`) has no hardware tier: a node with a board there is to be amber, with `PRESENT PATH D3D12` or `GL` as the fix; every other output is to run the software lock and report its measured phase, never a locked state (docs/round3/PLAN.md D5). **Lab only:** a sync board | ★★★ | M | R2.1 |
| R4.3 | Fleet view in the Network drawer with 24 h history; `/metrics`, syslog, webhooks; one-click diagnostics bundle. **Built in part:** `HEALTH`, the fleet board (`FLEET`) and the `/health` and `/fleet` feeds on the web port (docs/FLEET.md); not the drawer, the history, `/metrics`, syslog, webhooks or the bundle | ★★ | M | R2.6 |
| R4.4 | Audio device seam (WASAPI exclusive, ASIO), per-playlist channel matrix, LTC out, audio clock as master. **Built in part:** the input side, one capture per input shared by the analyser and the LTC reader (docs/AUDIO.md); the air's sound — the on-air item through one OpenAL Soft output slaved to its anchor, its gain the master × the darkest panic × the item's volume, on the picture's show clock and beside its picture by the file's own times (docs/SHOW.md); not WASAPI exclusive, ASIO, the channel matrix, LTC out or the audio clock as master | ★★ | M | R3.7 |
| R4.5 | Scheduler (time of day, holidays, sunset-relative, evaluated by the leader), projector power sequencing with warm-up, boot-to-show service. **Built in part** (round 3's wp3-installer): the supervising service starts the engine in the auto-logged-on show user's session after a boot and restarts it after an exit; no scheduler and no projector power sequencing; L11 not run | ★★ | S | R1.3 |
| R4.6 | Versioned wire (capabilities in HELLO) and project format with migrations; N-1 interop in CI; LTS show-safe channel with pinned FFmpeg and a driver matrix; never auto-update an armed node. **Built in part** (round 3's wp3-installer): an install, an upgrade or an uninstall is refused while the node answers armed or while a live engine does not answer; there is no updater | ★★★ | M | — |
| R4.7 | Rescan retargeting when the mesh changes: NRICP mesh deform with crease stiffness; deviation and lattice-residual heat maps | ★★★ | L | R1.4 |
| R4.8 | Calibration as a service: `CALIB PLAN/CHECK/RESOLVE/ACCEPT/REVERT` on the Show Bus and MCP; reference gate; history of the last 100 results. **Built in large part** as `CALIBRATION` and `ALIGN` on the wire and MCP with a gate; the history keeps 20 results beyond the current, fallback, staged and pinned ones; `CALIBRATION RESOLVE … CAMERA` checks a re-solved pose on the wall, and `ALIGN SCORE` answers a run's score with every term, its seams measured by the run's verify pass. Next: `ALIGN PLAN` (the dry run) | ★★★ | M | R1.4, R4.7 |
| R4.9 | Reference hardware list (GPUs, capture cards, mini-PCs, cameras, projectors known to work) and a venue network guide (wired show network, multicast/IGMP, VLANs, Wi-Fi limits for phones and glasses); mDNS discovery. **Built:** the node announces itself as `_playmap._tcp`; not the list or the guide | ★★ | S | R2.6 |

**Exit:** a failover drill shows frame-identical output on the backup (deterministic sources, checked by camera) and a measured end-to-end switch time. On projectors with a seamless backup input the target is no visible gap; otherwise the target is the projector's own re-lock time, which we report rather than hide. A projector is knocked and re-aligned within the UX §5.0 target with no mask rework. A night-time unattended check runs.

## 3. Mid term (after Round 4)

| ID | Item | Group | Impact | Effort | Depends on |
|---|---|---|---|---|---|
| M1 | Offline planner: projector and lens library; lux, density, stretch, shadow and acuity heat maps; calibration simulation; PDF/CSV. **Built in part:** the light plan (`PLAN LIGHT`, docs/FACADE.md) — each surface's lux at p5/p50/p95, nits, contrast against an ambient, pixel pitch and the lumens short of a target from the projectors as placed, stacked members adding; not the library, the heat maps, the simulation or the exports | Differentiator | ★★★ | L | R4.8 |
| M2 | Content-based drift watch: render the predicted camera view, match it (permissively licensed extractor plus LightGlue-class matcher), per-projector residual, human-approved re-solve | Differentiator | ★★★ | L | R4.8 |
| M3 | Multi-camera capture and parallel multi-projector scanning (footprint probe, non-overlapping projectors at once), seam-aware bundle adjustment. **Built in part:** the joint solve of many views of many projectors, dense depth per projector, the merged mesh and regions across projectors, driven by `SCAN START … INTO`, `SCAN SOLVE [HOLD]`, `SCAN VIEWS` and `SCAN DROP` (docs/SCAN-MULTIVIEW.md); views are taken one after another through one camera, not by many cameras at once, and projectors are scanned one at a time. **Lab only:** a real camera's scan from many places | Parity with high end | ★★★ | L | R1.1 |
| M4 | Art-Net 4/sACN output and pixel mapping sampled in linear light. **Built:** fixtures on canvases, outputs, surfaces and sources sampled on the GPU in linear light and sent as Art-Net 4, sACN or DDP with the latch (docs/LED.md); not world sampling, GDTF/MVR import or `LED DISCOVER`. **Lab only:** real LED nodes | Parity | ★★ | L | R3.2 |
| M5 | LED pixels auto-located by camera (blink-coded, decoded like structured light) | Differentiator | ★★ | L | M4, R1.1 |
| M6 | Audio analysis (FFT, onset, BPM) as a modulation source broadcast with show time; Ableton Link; launch quantisation. **Built:** analysis, onsets, tempo detection, the beat clock and the modulation bus on one node (docs/AUDIO.md); not the broadcast, Link or quantisation | Parity (VJ) | ★★ | M | R4.4 |
| M7 | ISF 2.0 loader as generator and filter; per-surface effect stack; a curated shader library. **Built:** ISF filters in chains on outputs, layers, surfaces and playlist items, ten built in (docs/EFFECTS.md); not ISF generators | Parity (VJ) | ★★ | L | R3.1 |
| M8 | Geometry-aware effects as live instruments (outline chase, relight, sweep driven by beat and MIDI) | Differentiator | ★★ | M | M6, M7 |
| M9 | Export: mesh, UVs and projector cameras to glTF/FBX/USD; UV-stable re-import; finished MPCDI; deterministic `EXPORT OUTPUT`. **Built in part:** `EXPORT CHECK`, `EXPORT OUTPUT` and `EXPORT SHOW` (docs/EXPORT.md): one output, or every output for every GO of a playlist with the sheet that says how to play them, as HAP Q or AV1 files with the run's sound, each frame the air's to the byte before it is compressed, and whether they are still the show's; not the rest of this row. **Lab only:** a real card's picture and speed, and the files in real players | Parity (3D artists) | ★★★ | M | R4.7 |
| M10 | Quest 3/3S client (Passthrough Camera API), posed headset scan for scale; then Galaxy XR with gaze hover and pinch-the-dots | Differentiator | ★★★ | L | R3.9 |
| M11 | Spatial show-health overlay anchored to surfaces (observer mode, safe while armed) | Differentiator | ★★ | M | M10 |
| M12 | Voice input with deixis bound to the highlighted surface | Differentiator | ★★ | M | R3.9 |
| M13 | DeckLink via COM API, SRT/RIST inputs, WHEP previews, WHIP camera ingest | Parity | ★★ | M | R3.3 |
| M14 | Equirect, cubemap and domemaster sampler modes; Gaussian-splat import as previs | Differentiator | ★★ | M | R2.1 |
| M15 | Defocus-aware blend weights; winner-takes-pixel for low-confidence regions; radiometric bake and gamut overlay | Differentiator | ★★ | M | R1.2 |
| M16 | macOS desk driving a Windows node | Parity | ★★ | M | R4.6 |
| M17 | Multi-desk roles, per-entity soft locks, presence colours, "who changed this" in the journal | Parity | ★★ | L | R3.5 |
| M18 | OpenTrackIO and PSN inputs; tracked props late-latched and predicted to vblank | Differentiator | ★★ | M | R2.1 |
| M19 | Appliance node profile (fanless mini-PC, headless boot-to-show) | Parity | ★ | S | R4.5 |
| M20 | Onboarding: "Light a wall", three demo projects, embedded offline help, night-red theme. **Built in part:** `LIGHT WALL` and `STATE.onboarding`, whose first content is stamped when the render host draws a frame of a quad's content; the scripted first map — `LIGHT WALL`, `SURFACE QUAD`, eight nudges, a clip imported and set on the quad — runs on a headless node with its read-back showing the clip inside the quad, against a 5 s bar of machine time. Next: the demo projects, offline help and the night-red theme | Parity | ★★ | S | R1.6 |
| M21 | HDR signalling: PQ/HLG, scRGB, per-output nit target, HDR10 metadata | Parity | ★ | M | R2.5 |
| M22 | Colour matching across projectors: colorimeter or spectro support, white-point and gamut matching, OCIO. **Built in part:** the white match of camera auto-align (`ALIGN RUN … COLOR WHITE`): each output's primaries measured through the camera, a common white at the largest level every output reaches, and per-output gains in linear light (a camera that sets its own exposure refuses colour with words, and the run's geometry is staged without it); in the simulator a 6 500 K output at full level and a 7 500 K one at 0.8 land within Δu′v′ 0.003 and 3 % of each other (docs/ALIGN.md). **Lab only:** a match through a real camera. Next: FULL colour (the primaries matched, not only white), a colour step on its own, a colorimeter or spectro, and OCIO | Parity (install) | ★★ | L | R1.4 |
| M23 | Facade workflow: long-throw pins at 50–150 m, night scanning, projector stacking with sub-pixel alignment (docs/UX.md §5.6). **Built in part** (docs/FACADE.md, docs/MAPPING.md): the site frame (`SITE`, `SITE ORIGIN`, `SITE MAINS`), every reader rebasing in double, so an OBJ at E 512 345 / N 5 401 234 lands within a tenth of a millimetre; `SURVEY IMPORT` of OBJ, PLY, glTF, LAS (streamed in chunks) and E57 (read in managed code, its pages' CRCs checked) off the control lane, a 2 M-triangle model decimated to 300 k within its reported deviation in one undo step; control points (`SITE POINTS`) that pins and position priors bind to, checked against the model (`SITE CHECK`, preflight's `site` row); lens and position priors (`PROJECTOR PRIOR`) as residual rows, the zoom locked from the lens when the pins cannot carry it, and every solve's uncertainty on the wall in STATE and the score; scans bridged into the stage as placed, a scan's views carried by a move of the site frame, and a folder or tethered camera as the scan camera; geodesy (Krüger's transverse Mercator, UTM, ECEF and ENU within 0.5–1 mm of published points), sites named by their EPSG system from a LAS's GeoKeys or WKT; projector stacks (`STACK NEW`, `STACK ALIGN` p95 1.77 → 0.008 px on the simulator and 0.009 px under a corner pin on the master, a fit that would fold the picture refused, `STACK MATCH` Δu′v′ 0.0107 → < 0.0001, `STACK FAILOVER`), the light plan (`PLAN LIGHT`) and the facade guide (`SITE GUIDE`). **Lab only:** scanner E57 and LAS files, a total station's export and a projector solved at 100 m. Next: LAZ, the night capture profile, measured photometry, glass masks and a camera solved from its own pins | Parity (commercial) | ★★★ | L | R1.2, M1 |
| M24 | MadMapper project import (format undocumented) | Adoption | ★★ | L | R3.12 |
| M25 | FFGL plugin host | Parity (VJ) | ★★ | M | M7 |
| M26 | Laser/ILDA output; LED processors (Brompton, Novastar, Megapixel) in mixed rooms, including genlock with processors | Parity | ★ | L | R4.2 |
| M27 | Push warp and blend into projector internal engines (Panasonic, Epson, Christie, Barco) for no-PC playback and redundancy | Differentiator | ★★ | L | R1.3 |
| M28 | People-aware projection: mask presenters' faces in keynotes (camera/depth segmentation, a generalised beam guard); people tracking for museum interactives | Parity | ★★ | M | R1.7, M18 |
| M29 | Camera-glasses client: Ray-Ban/Oakley Meta via the Device Access Toolkit; head camera as pointer, temple tap, voice | Differentiator | ★★★ | M | R3.9 |
| M30 | Text-prompted click-to-surface (`SURFACE FROM-TEXT`) with a verified SAM 3-class export after licence review | Differentiator | ★★ | M | R1.7 |
| M31 | Localisation of the desk and help | Adoption | ★ | M | R0.2 |
| M32 | Public benchmark: lab scan datasets and simulator scenes so anyone can verify accuracy claims | Credibility | ★★ | M | R1.4 |

## 4. Long term and moonshots

| ID | Item | Impact | Effort | Depends on |
|---|---|---|---|---|
| L1 | **Looks-and-controls with glasses:** XREAL Aura, Vision Pro (pinch-the-dots; enterprise camera build), Android XR AI glasses; Ray-Ban Display HUD remote | ★★★ | XL | M10, M29 |
| L2 | Content-as-fiducial registration: worn cameras stay registered during shows with no flashes | ★★★ | XL | M2, M10 |
| L3 | Imperceptible continuous alignment from complementary-pair embeds at 120 Hz and above; research track | ★★ | XL | M2 |
| L4 | ST 2110 / IPMX via Rivermax or Deltacast, NMOS IS-04/05, PTP-disciplined show time | ★★ | XL | R4.2 |
| L5 | Multi-wearer crews with shared anchors; drift alerts routed to whoever is looking | ★★ | L | L1 |
| L7 | Render-engine integration: frame-numbered texture sharing with the sync anchor for Unreal, Notch and TouchDesigner; NotchLC GPU decode if the SDK terms allow | ★★ | L | R3.3 |
| L8 | Geometry-conditioned AI content: scan, depth and edge maps as conditioning to a pluggable generator, local by default | ★ | L | M9 |
| L9 | Live collaborative editing in a browser (Moonshine-class) | ★★ | L | M17 |
| L10 | Splats as playable content; web pages as a loose-sync source class with "capture to HAP" (never for YouTube) | ★ | L | M14 |

## 5. Non-technical track: sustainability and adoption

These are the biggest adoption risks and no code fixes them. Rental houses and integrators buy support, training and confidence, not just software.

| Item | Why | When |
|---|---|---|
| Second maintainer and a documented release process | A single-maintainer project has a bus factor of one; MapMap shows what unmaintained looks like | Before the first pro release |
| Documentation site with workflows, the hardware list and the network guide | Bring-your-own-hardware needs a buyer's guide | Round 4 |
| Support offer (paid SLA option), training and a certification path | What rental houses and integrators actually buy | After Round 4 |
| Funding model | Pays for the lab, signing certificates and support | Decide before Round 4 |
| Freedom-to-operate review of calibration patents (Christie, Scalable, VIOSO/domeprojection and others) and model licences | "Detect and propose" is a product choice, not a legal conclusion | Before a commercial release |
| Community: forum, example projects, public benchmark (M32) | Trust comes from reproducible numbers | Ongoing |

## 6. Skip or watch

- AV2, VVC, LCEVC, ProRes RAW and 4D splats: no hardware, or a camera/OTT concern (docs/COMPETITIVE.md §9).
- Dante AV video natively: ingest through capture cards instead.
- A full timeline engine: replaced by TC-locked playlists and per-item keyframes.
- L6, a macOS engine (Metal, VideoToolbox zero-copy, Syphon): show nodes run on Windows only (docs/round3/PLAN.md D4, §8.1). A
  macOS desk driving a Windows node stays (M16).
- Per-frame neural compensation on show nodes: lab-grade and single-projector ([CGF survey](https://onlinelibrary.wiley.com/doi/10.1111/cgf.70288)).
- Automatic content-based correction without human approval. Christie holds patents in this area, including drift correction from reduced pattern sets ([US20200092524](https://patents.justia.com/patent/20200092524)). We detect and propose, and a human approves; whether that is clear of any patent needs the review in §5.

## 7. Summary by group

**Parity gaps that block real shows (must-have):** R0 integration and the release build (R0.1–R0.7; unsigned this round, named so, each with its SHA-256 list); scan runner and solves (R1.1, R1.2); projector verbs (R1.3); scan preflight and fallbacks (R1.13, R1.14); flip-model presenters on Direct3D 12 (R2.1); GPU HAP (R2.3); preflight (R2.6); frame-rate handling (R2.10); Show Mode (R3.5); bindings and OSC/MIDI (R3.1, R3.2); Spout/OMT/NDI (R3.3); timecode chase (R3.7); security posture (R3.14); redundancy (R4.1); framelock (R4.2); format versioning (R4.6); multi-camera capture (M3) for large rigs; the facade workflow (M23) for commercial mapping. Main has R0.1, R1.1, R1.2, R1.3, R2.3, R3.1, R3.2, R3.3, R3.5 and R3.7 in code (each but what its row names), and R0.4 (the hosted Windows job, no GPU runner), R0.7 (the tests' media and the unsigned installer, not the SmartScreen and antivirus check), R2.1, R2.6, R2.10, R3.14, R4.1 (a manual takeover), R4.2 and M3 in part, and M23 in part (the site frame, survey import of PLY, OBJ, glTF, LAS and E57 with decimation and thinning, control points, long-throw priors, geodesy, stacks, the light plan and the facade guide; not LAZ, the night profile, photometry or glass masks); what they lack is proof on real hardware.

**Differentiators where PlayMap can lead:** commodity-camera calibration with an explainable score (R1.4, R4.8); the edit overlay drawn on the wall (R1.5); pick-and-highlight verbs (R1.12); click-to-surface (R1.7, M30); optimise to HAP R/HDR (R2.4); measured sync and latency (R2.7, R1.11); laser and phone pointing (R3.10, R3.9); importers and designer templates (R3.12, R3.13); live-mirror redundancy for deterministic content (R4.1); rework-free recalibration (R1.2, R4.7); drift watch (M2); LED auto-locate (M5); geometry-aware instruments (M8); staged AI on a live show (R3.5 + assistant); camera glasses and headsets (M29, M10). Main has R1.4, R1.5 and R4.8 in large part, R1.2's rework-free re-solve of a moved projector from a camera (its pixel quads re-seated; not R4.7's retargeting to a changed mesh), R2.4 in part (HAP and HAP Q, not HAP R or HDR), R2.7 in part (the vblank board and the group's air latency, not the camera's certificate), R1.11 in part (each output's input lag held to the slowest display, not the camera's measure), R4.1 for a manual takeover, and camera auto-align of flat screens, with its white match, beside them.

**Moonshots:** L1–L3. Glasses as the way to run a mapped show, and a show that keeps itself aligned.

## 8. Measures of done, per release

Each is measured against the canonical targets in docs/UX.md §5.0 and published:
- Time to first light; time to map a box with a tested webcam.
- RMS per solve on the lab objects; the public benchmark (M32) once it exists.
- Two-node sync offset p50/p99.
- Layer counts per GPU and codec.
- 72-hour soak missed vblanks.
- Failover: frame identity and end-to-end switch time.
- Bump-to-realigned time.
- Laser, phone and pinch-to-outline latency p50/p95.

Published numbers count as features. They are what a show programmer asks for first.
