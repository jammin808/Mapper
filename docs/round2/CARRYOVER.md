# Round 2: carry-over and the integrator's notes

**Round 2 is merged:** every package of [`PLAN.md`](PLAN.md) is on main. Round 3 builds on it, toward the installed,
Windows-native node on Direct3D 12 and the desk's guided workflows, with no lab this round
([`docs/round3/PLAN.md`](../round3/PLAN.md)). This file keeps what each integration found, from the round-1 integration's
carry-overs to the last fix batch's notes, oldest first. What stays open of it is in
[`docs/ROADMAP.md`](../ROADMAP.md) ("Open fixes", with "Lab only" for what only real hardware proves); the owner's calls and their
answers are here, in one place.

## The owner's calls, answered

Calls 1–11 are answered, each in the owner's words of 18 October 2026, call 4 also with their choice of 19 October 2026; call 11's
answer is a figure that follows round 3's reply to the owner's question (its §9 decision 18). The plan
([`docs/round3/PLAN.md`](../round3/PLAN.md)) records each answer as a decision taken (its §1.2 and §9) and what it changes.

1. **The show nodes' Windows edition** (the plan's D4). *Answered:* "PlayMap also needs to run on Windows 11 Home as well." Every
   Windows 11 edition from build 26100 is supported — Home, Pro, Pro for Workstations, Enterprise, Education, IoT Enterprise — with IoT
   Enterprise LTSC 2024 recommended for permanent show nodes; on Home the supervisor starts the engine in an auto-logged-on local show
   account in place of a kiosk, and preflight names each layer Home lacks.
2. **The hardware lock's hardware** (D5). *Answered:* "Use hardware lock where possible, fall back to software lock." On NVIDIA's
   professional GPUs with RTX PRO Sync, the present barrier locks outputs on Direct3D 12 and the swap group on OpenGL (AUTO's path this
   round), each output locked only by its own evidence; a capture input's phase is measured, never called locked; and every other
   output is in the software lock: the same frame, its phase measured, never a locked state.
3. **The signing identity** (§9 decision 2). *Answered:* "Leave unsigned for now." Builds and installers are unsigned and named so,
   each with a SHA-256 list; signing is next round's.
4. **The WiX maintenance fee** (§9 decision 3). *Answered:* "Do not use WIX paid services." No official WiX binary, package, fee
   or paid service is used. *Then:* "Use WIX if no cheaper alternative. Are there no other free installer packages?" There are —
   Inno Setup and NSIS — and both build EXEs; none is cheaper than WiX built from its source, which costs nothing. M17 measured that
   WiX's pinned source (v7.0.0) does not build on the Windows runner: it needs Visual Studio's v143 C++ tools, and the runner's
   Visual Studio 2026 has v145 only. That source checks the fee's EULA gesture in three places; PlayMap never passes it, and no patch
   to the source was made. *Then, on 19 October 2026:* "Keep Inno Setup (Recommended)." Inno Setup builds this round's installer, an
   EXE with no automatic undo of service and registry changes, no repair and no `msiexec` for IT, and an MSI is revisited next
   round. Inno Setup's author asks commercial users to buy a licence, a request the owner may meet.
5. **The lab: its machines and who runs it** (§9 decision 11, §7). *Answered:* "Full physical hardware testing is not available yet."
   Every lab line keeps its script and pass mark and is reported not run; every question only the lab answers stands on its "if no"
   branch, said in STATE.
6. **The round's size** (§9 decision 1). *Answered:* "All 16." The sixteen packages stay in their waves, and five more for the owner's
   requirements of the same day are in the round (*Answered:* "Yes"): twenty-one packages, about 518 hours.

The desk's held-line exemptions (the desk-2 notes, below):

7. The desk sends `VIDEO STOP` (the transport's Stop), `PANIC CLEAR` (the panic banner's Clear and its fade menu) and `MASTER` at
   every press, though a Companion key holds each to confirm (`DeskAction.SentAtOnce`). *Answered:* "Keep." The desk's menu bar,
   palette and console keep the rule.
8. A card's `APPROVE`, pressed twice on a Companion key, is pressed once on the desk. *Answered:* "Approve." It stays one press, on the
   cards and in the assistant's pane.

The other calls the notes below leave with the owner:

9. The controllers preflight rows carry no fix line: no verb pairs a client or restarts the network announcement (wp2-companion,
   in the fx merge's notes). *Answered:* "Leave rows as information for now." The rows stay as they are, with their lights (amber
   "not paired", red "not announced", grey "none") and their words, and no fix line.
10. `/api/context` sits behind the token, so Patterns reads PlayMap's context over the wire (`SUBSCRIBE CONTEXT`); opening it is
    the owner's call (wp2-fleet). *Answered:* "Keep it closed."
11. Which commands Patterns' Eye sees: the context lists the verbs that move a panic, the air, a transport or Show Mode first,
    the rest in catalogue order, and the Eye keeps the first 64 (wp2-control). *The owner asked:* "If PlayMap uses up to 128 commands,
    shouldn't Patterns use 128 too?" *The plan's answer, back to the owner* (round 3's §9 decision 18): PlayMap's context lists every
    mutating verb the node answers — 195 in the busy golden (`tests/PlayMap.Engine.Tests/Fleet/Golden/context-busy.json`), the 65th of
    them `MOVE <id> <index>`, and about 215 once round 3's rows are routed — so a cap of 128 would still drop about 87. The Show Bus
    contract (Patterns' `docs/SHOWBUS.md` §6) names no command cap; the 64 lives only in the two readers' code, Patterns'
    `src/Patterns.Core/Services/ShowContext.cs:99` (`.Take(64)`) and PlayMap's own `src/PlayMap.Core/Bus/ShowContext.cs` (`Parse`).
    *The owner answered:* "Use at least 256, but only where necessary." A cap lives only where a reader needs one: PlayMap's context lists
    every command, as today, and PlayMap's own reader needs none (its 512 KB bound already bounds it, and its commands feed no
    prompt), so round 3's integration pass makes it read every command within that bound. Changing Patterns' reader is Patterns' to do, so it is **a request to Patterns' maintainers**: where the Eye keeps a
    cap, at least 256 — which holds every command PlayMap lists — and the cap stated in `SHOWBUS.md` §6, knowing PlayMap's commands are ordered most-useful first (the panic,
    air, transport and Show Mode rows lead). Round 3's integration pass adds `ContextOrderTests`, which keep the air's verbs first
    whatever rows the round adds; until Patterns' Eye keeps at least 256 commands, or no cap, it proposes the air's verbs and not the guides', canvases' or
    capture's rows, which sort after them.

## Carry-over from the round-1 integration

From the host integration (merged 0dd62d2):
- Sync-group anchors are not carried to followers: AnchorPublished has no verb/push to followers. → fleet/framelock package must add an anchor push (Show Bus or wire SUBSCRIBE) so followers adopt the leader's playlist anchors.
- Starting to FOLLOW steps the node's single leader clock; playing playlists outside a sync group jump. → slew the clock (rate-limited offset adoption) or rebase non-group anchors on adoption.
- Lead/follow role and follow-blackout switch are not persisted across restarts. → NodeSettings.
- FETCH sends no token and pulls over plain HTTP; a token-protected peer must trust this node's address. → authenticated pulls (token header or HMAC) and HTTPS with pinning.
- STATE.sync.offsetMs now means leader-time uncertainty (half RTT); document in WIRE.md (done?) and the desk.
- MCP client count approximate (sessionless clients).
- Render host starts on a pool thread; fine for our own render thread; macOS main-thread GL would need another hook.
- Desk reads STATE air.pattern as a string; it is an object. → desk fix.

From the stage integration (merged):
- Fade and dip transitions play as cuts → implement in render (two sources crossfaded by the transport's transition window).
- A playlist nested in a playlist shows black.
- BLEND SOLVE runs on the control lane and blocks it → move off-lane with progress, apply as one edit at the end.
- Shown VIEWs never expire → view leases with heartbeat from the desk (expire after N s without renewal).
- No stings exposed by the engine → RenderHostOptions.Impulses hook exists; wire STING/IMPULSE verbs (content package).
- Display latency is one option, not per output → per-output latency (framelock/present package).
- Headless 'dropped' measured against project fps → amber on slow machines; measure against the output's own refresh target.
- Projector view: no lens distortion, grey background.

From the ops integration (merged c836c6b):
- Real capture path untested on hardware; Phone and Folder cameras refused → phonescan package adds Phone; Folder (image set) camera for offline scans.
- A capture camera that fails to open leaves its view blank with no words → words in the view/STATE.
- Scan pictures held in memory only → a scan from before a restart is refused → persist scan captures (decoded maps) in the project folder.
- Regions and smart scan refer to the first projector only → per-projector.
- Real scan without a known distance is not metric → scale from a known distance, a measured baseline, a tape measure pin, or a phone LiDAR/ARCore depth.
- No verb for assistant settings; ASK waits for the whole model turn → ASSISTANT SET …; streamed ASK replies over WS.
- StagewatchProposalSink not switched on (StagewatchLink already collects approved lines; must set CollectApproved=false) → fleet/showsafety decides.
- Risk is per verb: power-on and shutter-open are High too → per-argument risk (RiskOf(line)).
- Credentials accepted only from this machine.
- Devices extension binds UDP 4352; conflict degrades notifications only.
- Headless camera readback lands ~8 ms before the frame's present stamp → render: stamp present time after GPU finish consistently.
- FIXED on main: LINK PATTERNS/STAGEWATCH tokens and CREDENTIAL SET secrets journalled (VerbSpec.SecretFrom + VerbCatalog.Redacted).
- MCP approval shows line.Raw in proposals (a token an AI proposes would show on the approval desk) → redact display, keep the real line for execution.

From the polish pass (merged into main):
- Transitions on a manual GO/NEXT/PREV still cut (the lane would need to keep the outgoing item and sync followers agree on the window) → showsafety/framelock or playback follow-up.
- Desk has no screens for STATE solve, cameras, ai.assistant; FakeEngineLink doesn't answer ASSISTANT verbs → desk packages.
- Gate change: AI-proposed lines with secret words (LINK … token) now pass the gate marked, always wait for a person, are high-risk on MCP, and are shown redacted (was: refused outright).

Round 2 W1 notes:
- wp2-fx: chains on playlist items, layers and surfaces draw through the spine's pass hooks (IFramePass.Item, Layer,
  Surface; an item's chain starts at the item's leader start; PassFrame.Covered/Held say per output whether a pattern, safe
  look or hold is up — SPINE.md). Open: a canvas's own chain is stored but not drawn (needs a canvas call point after the
  canvas is composed).
- wp2-fx edited Assistant.Tests/CatalogueTests to read a named list of trimmed rows (TrimmedRows) — every package that trims rows must add to it.
- wp2-fx needs audio's MOD BIND route for effect bindings (stretch, next round).
- wp2-show: McpTools and AssistantTools should ask IShowDecisions (new Core seam, implemented by the engine) before running/queueing a line (companion owns McpTools). WireSession infers transport "desk" from HELLO name PlayMapDesk — any paired client claiming that name is treated as the operator (companion to harden). A backup mirroring mapping while armed (W3 backup) needs a way past the armed lock for fleet sessions. STATE.show refusal count and panic levels only update when STATE's revision moves (stale between). Pinned-count tests break as packages extend: OpsHostTests (extension count 3), CatalogueTests (209 round-2 rows; fx changed it to a TrimmedRows list; show kept BLIND rows unrouted to keep 209), VerbSyntaxTests (SHOW SET forms), EngineRouterTests (show/fx/output changed key list to a prefix check) — reconcile at merge.
- wp2-decode spine amendments: VideoFrameLease needs a virtual white level/HDR scale (today via IHapPicture in Core/Media/Hap); a clip-source interface (SetLoop, Opened) that EngineSources uses instead of type-checking FfmpegVideoSource (HAP sources don't loop natively — they wrap by seeking, holding the pre-loop frame a few ms; a failed HAP open is not retried); a shared GLSL include for PQ/HLG/tone map (hap program carries its own copy). SnappyBlock (own allocation-free decoder) is 2x slower than Snappier in Debug — measure in Release. Upload arena (stretch) not built.
- wp2-output spine amendments: headless outputs show red because their window is not open — their light should come from present.light (StateWriter/ContextBuilder); ShaderConventionTests and GlCapsTests should read GlFixture.Dialect and build.yml needs an ES-leg step (PLAYMAP_GL_DIALECT=es300, 2 spine tests filtered today); decide companion's base INDEX 'outputs' section vs output's 'present'. OML sync control not built. outputs[].dropped now = late presents in last 10 s past 0.5% budget.

## Integrator notes from the fx merge (facts for every later package)

- Every GLFW window (output windows, the effects compile lane's shared context, any future second context such as a Spout/NDI
  reader thread or a D3D11 interop window) is made through `RenderContext.MakeWindow(options, primary.EglWindows)`: it holds
  the process-wide hint gate and asks for the primary's API. A window asked across APIs, or made while another thread holds the
  EGL hint, makes `glfwCreateWindow` return NULL, and Silk.NET then calls `glfwSetWindowPos` on it, which aborts the whole
  process (Ubuntu's GLFW asserts). Regression test: `tests/PlayMap.Render.Tests/Effects/FxLaneContextTests.cs`.
- Never run `--blame-crash` with dumps on this box (a mini dump is ~3 GB and starves the disk gate); read stacks with
  `dotnet-dump analyze <dmp> -c "clrstack -all"` and delete the dump at once.
- PlayMap's own code names no licence (the owner deleted LICENSE and asked that MIT be named nowhere for PlayMap). Never
  write MIT or any licence for PlayMap's own code, built-in content or modules; never add a LICENSE file or licence metadata
  for it. Third-party notices stay. The one exception is the Companion module (decided by the owner): its source
  `package.json` "MIT" (Bitfocus requires it), its manifest "GPL-3.0-only", LICENSE with the MIT text ("Copyright (c) 2026
  jammin808") and the GPL-3.0 text for the packaged module (design/companion.md, research/companion-licence.md).
- wp2-companion (merged d3f8e9c): spine amendments wanted — SessionInfo.Channel (worked around via the client table),
  JournalRow.Transport/Session (RECORD next round), ExtensionSetup carrying the TLS identity (mDNS TXT tls/fp), a dispose hook
  for engine modules. Open for others: AssistantTools does not ask IShowDecisions (McpTools does) → assistant owner;
  ShowPolicy.RoleOf makes any client whose HELLO name is in Operators an operator (claim-based, like the old desk rule) →
  show/blind owner, harden like the desk (proof + address); the controllers preflight has no row with a fix line (no verb pairs
  a client or restarts the announcement) → the owner's call 9, answered: the rows stay information. A remote desk now needs
  Companion.DeskAddresses.
- Integrator (after companion): the web port refuses foreign Origins on /api, /ws, /mcp and, for tokenless admission, hosts
  that are not the node's (WebSettings.Hosts lists venue names). Render-thread facts go through FactsSignal (its own thread and
  a semaphore; never the thread pool from the render thread — queueing there can add a worker and allocate). Preflight runner
  reports each finished check (EngineCore.PreflightCheckFinished) for tests that move the clock.
- wp2-audio: open — ComposeAudio runs after ComposeFx (the fx pass sees Modulation null; integrator to order audio first);
  generators draw bound numbers at their base until content's renderers evaluate Generator.Bindings through the frame's
  Modulation (then change the "drawn at its base" words in EngineCore.Audio.cs and Audio/EngineCore.Mod.cs, regenerate
  audio.json; ReactiveRealBusTests audio×content); with bindings the drawn project is rebuilt every frame (allocates; content's
  zero-allocation overlay replaces it); TEMPO METER applies at once (meter into TempoAnchor when anchors are shared);
  AudioInputHub.Open holds its lock while a device opens (control calls Open/Dispose off its lane); the fallback AudioRuntime
  needs the spine dispose hook. LtcThroughCaptureHubTests: written by whichever of control/audio merges second (control).
  Source names: beat = phase in the beat, bar = bar phase (fx binds bar). WASAPI only compiled: watch the Windows CI job.
- wp2-wall: open — PROJECTOR SOLVE's "who" is the verb name (round-one router gives no session); the overlay follows corner
  pin and lattice but not the lens pre-distortion (needs the warp mesh and lens lookup in frame passes, or an Over mode in
  OutputStage); onboarding.contentAt is stamped on the lane (needs a first-content callback from the render host);
  air.overlay.cursorP95Ms not measured; wall.json rounds solver numbers to 3 decimals (watch Windows CI);
  OpsHostTests.ARealNodeWithTheOperationsPartsScansTheSimulatedCameraEndToEnd failed once under load (watch it).
- wp2-fleet: reads at /health and /fleet (web modules, Open, GET/HEAD only, nothing secret; HttpHost refuses modules under
  /api). The hello carries caps eye and show; the context's command list puts panic, air, transport and Show Mode verbs first
  (the Eye keeps the first 64). /api/context sits behind the token, so Patterns reads PlayMap's context over the wire (SUBSCRIBE
  CONTEXT); the owner's call 10 keeps it closed. No verb accepts a changed fleet pin (the preflight row
  names keys/fleet-pins.json). The Patterns-side Eye patch is prepared for Patterns' maintainers and not applied (kept outside
  this tree).
- wp2-control (merged): LTC readers open and close off the control loop through audio's capture hub ("<device>@<channel>");
  PANIC BLACK, HARD, REWIND and NEXT disengage a chase (receipt `released`), CLEAR does not re-engage. Open: after a restart
  the recovery record keeps which chases are disengaged but not that a panic did it (the words fall back to "plays by hand");
  a device whose open never returns holds the hub's lock, so ControlService.DisposeAsync and the hub's Dispose wait on it
  (needs a bounded open in audio's hub); an engine built without the audio part (tests only) has no hub, so LTC and TIMECODE
  DEVICES say so. The context's command list sorts TIMECODE CHASE, ENGAGE and INTERNAL with the transport verbs, which moves
  SYNC LEAD, SYNC FOLLOW and LINK PATTERNS out of the Eye's first 64 — which commands the Eye sees is the owner's call 11, now a
  request to Patterns (above).
- wp2-align (merged): ALIGN NEW/RUN/STATUS/CANCEL/ACCEPT/REVERT/CORNERS/CLEAR, run folders, STATE.align and outputs[].measured,
  the measured warp, blend and pedestal drawn by the output stage; AlignLedgerRoundTripTests is the wall × align test. Open: the
  phone camera hooks in at AlignRunnerOptions.OpenCamera (set in AlignExtension) once phonescan merges; SCAN START does not
  refuse while an ALIGN RUN shows patterns (align refuses the other way round); a real-camera run does not take the camera from
  the previews as a scan does (lab); PROJECT SAVE to a new folder copies neither align/<run> nor scans/, so the next edit finds
  the measured files missing; the ledger records one result per edit, so ALIGN ACCEPT calls wall's ledger directly to apply
  every output in one edit (a multi-result record would close it); ACCEPT writes the measured γ into the blend γ and a revert to
  a fallback without a correction does not restore it; wall's ScoreVocabulary still offers next-round fix lines (ALIGN RUN …
  STEPS COLOR, … COLOR WHITE); align.devices is not written (DEVICE NATIVE is next round); fx's IsfTranslatorTests leaves GL
  errors queued in the shared context (a later test that checks for none must clear them first).

## Integrator notes from the round-2 fix batch (fix-product3)

- Done: the desk opens each preview at the ring the `VIEW … SHOW` reply names (`{"view","ring","seq"}`) or STATE
  `machine.views[].ring`, the newer of the two (a STATE below the reply's `seq` changes nothing of the view), when it is the linked
  node's ring for the view in this machine's preview folder; it opens it again when that name changes, the old reader disposed
  first (also off screen), reads no other file, maps no file that is not a whole ring, and shows the stand-in with the words why
  while no ring is named, the name is not the node's ring here, or the named one does not open; a new link is asked for every view
  at once (`PreviewNames`, `RingPreviewSource`, `PreviewRing.IsGenerationOf`; `DeskPreviewTests`). The demo engine lists
  `machine.views` with no ring.
- `hevc10.mp4` is the one test clip a GPL encoder makes (libx265 at test time, never committed): no LGPL-compatible encoder in
  this FFmpeg writes 10-bit HEVC. The owner decided to keep it. No LGPL-compatible encoder here writes H.264 with B-frames
  either (OpenH264 makes none); the reordered-stream tests play MPEG-4 part 2 and Kvazaar's HEVC.
- Done: the node's settings file has one writer, the network host. Every read-modify-write of it — `PersistSettings`,
  `KeepSettings` (present's `SavePresent` and decode's policy write, all or nothing), the pairing token, the links — reads the file
  fresh and writes it durably under the host's one lock, so two edits of different sections landing together both stay; no other
  code calls `NodeHome.SaveSettings`, only the node's start and the host call `LoadSettings` (which may make or put right the file),
  and every other reader calls `ReadSettings`, which never writes (`SettingsGateTests`). A write that landed without its folder's
  flush is kept, with a `settings-flush` fault.
- PROJECT SAVE flushes on the control lane: 0.7–3.7 ms median (20 KB–2 MB, ext4 on virtio here), p95 under 5 ms. Measured,
  not governed; a disk under heavy writes (a media pull) may stall it longer. The chunk map of a pull is not flushed (a hint the
  file's hash checks).
- Seen once each: `DeskIdentityTests.ANewTokenUnpairsAClientInTheTableAtOnce` (Net, local; code this batch did not touch; five
  reruns pass) and `HostNetworkTests.ThePatternsLinkDrivesTheBlackoutAndKeepsItsTokenOffEveryLine` (Windows CI run 259: the
  Patterns host read back from the settings file empty — most likely a read of the file beside the write's rename, which Windows
  refuses; the settings gate above closes that race in the process), and
  `PromoteTests.AFollowerPromotedLeadsOnTheSameTimeLineAndTheOtherFollowsIt` (Linux CI runs 252 and 265: the other follower stays
  free-wheeling with the anchor feed lost; it passes in every other run and locally). The second and third are settled in
  fix-tests4 (its notes, below); the first stays a watch.

## Integrator notes from the desk-2 merge (int-desk2)

- Done: the blind chip's draft view (`VIEW editor-draft SHOW editor DRAFT`) is asked through the views' SHOW path, its reply's ring
  and seq taken as every view's; hidden, its ring is let go. MAP draws it only while the node names the draft as this desk's: on a
  new link, until WHOAMI says which session is the desk's, MAP draws the air's view and the desk keeps its wish; the draft view is
  asked once the node names the draft the desk's, and the wish goes once it says the draft is another's or there is none
  (`DeskPreviewTests`). The demo engine shows a draft view as a node that draws does — with no draft (the air), the
  desk's or another session's — and refuses one on a view id that has drawn the air in the node's words (`BlindChipTests`).
- Done: STATE.sync carries `light`, its last key: the light the node reads with its verdict (the context item's); the readiness
  light's sync part is it, so the board's two ambers its other keys do not carry (a locked pair off one vblank among free-running
  outputs, a join over 5 s) light the strip too; INDEX's sync row reads the same light; a node with no `sync.light` is still read
  from its keys (`SyncLightTests`, `PreflightBoardTests`). sync.json and sync.cards.json moved; main.json and the Companion module's fixtures and lines did not (their
  nodes run no sync part).
- Done: a held action's menu entry is pressed twice (3 s of the desk's clock, `HeldPress`), armed with the line its label names (a
  line a push moved in between arms it afresh); every line whose catalogue row presses hold is held wherever the desk sends it from a
  button or a menu — its own controls, a card's line, a generated entry — except `VIDEO STOP`, `PANIC CLEAR` and `MASTER`, which the
  desk sends at every press with the air's controls (`DeskAction.SentAtOnce`; `HeldMenuTests`, over every action the desk offers);
  a menu entry shows its words as they are (no access keys).
- Done: the views' leases (`VIEW <view> KEEP`) are renewed on the desk's clock, as the overlay's are (`KeepViewsEveryMs`).
- Decided (the owner's calls 7 and 8): the transport's Stop, the panic banner's Clear and fade menu and the master are sent at every
  press though a Companion key holds them; a card's `APPROVE` (pressed twice on a key) is pressed once.
- Open: the throttle (drags, fields, a view's camera) sends what it coalesced in its last 16 ms to the link the desk holds when it
  flushes, so a line queued just before the desk attaches to another node goes to that node (seen as a `VIEW editor-draft CAMERA` in
  `DeskPreviewTests`); it should let go of what it held for the link it was queued on.
- Open (next round): CALIBRATION HISTORY marks a row `current` by its id, while RECALL and FALLBACK refuse by the target's geometry
  ("<target> stands as <name> (<cs>) already", `CalibrationLedger.Matches`): just after a Recall the target stands as the kept result
  it came from too, and the desk offers Recall on that row and the node refuses it. The history should name the rows the target
  stands as (a `standsAs` per row) so the desk greys them with the node's words; the desk does not repeat the node's comparison over
  its own mirror.
- The HoldButton's ring times its hold on the machine's stopwatch; the menus' second press and the leases run on the desk's injected
  clock. In the desk's headless tests the ring's timer runs only when a test yields to the dispatcher (a pump runs the dispatcher's
  jobs, not its timers), and no test that holds a button yields while it holds, so none races the hold's 600 ms now: with the press
  pumped 650 ms late (a delay in a scratch copy) `DeskSpineTests`' hold test and the tests that hold through `DeskHarness.Hold`
  (`BlindChipTests`, `OnWallTests`) passed 3 of 3, and a scratch test that then yielded 100 ms saw the press complete on its own. A
  test that awaits while a press is held would race it; the desk's clock for the ring closes that.

## Integrator notes from the round-2 fix batch (fix-tests3)

- Every `Parallel.For` and `Parallel.ForEach` under `src/` passes `Compute.Options` or `Compute.With`, and the solves, scan
  decodes and simulators of the scan, align, resolve, blend, mapping, site and stack work run through `Compute.RunAsync`: Core's
  compute threads, one fewer than the processors beside a loop's calling thread, never the shared thread pool the lanes, sockets
  and timers need. `ComputeTests` scans `src/` and refuses a loop on the pool, PLINQ and `Parallel.Invoke`, and holds every file's
  pool work to a reviewed count (`EveryJobHandedToThePoolWasReviewedAsNoCpuJob`, below). Awaited I/O stays on the pool.
- Every test that measures allocation does it through `tests/Shared/Allocations.cs` (`Start`/`Since` for the measuring thread's own
  window, `Begin` before reading a counter another thread keeps), linked into the Core, Render, Media, Net and Engine suites; the
  allocation tests run in Release as well as Debug, since a closure an optimised build makes at a method's entry shows only there.
- The waits a test reads are on clocks it owns: a cued camera's patience on `ScanRunnerOptions.Time`, a live receiver's state on
  its provider's clock (`NdiFakeRuntimeTests` steps it a 60 Hz period a frame, so the default stale and lost times hold), a
  source's opens on the queue `EngineSources` is given. The optimise worker's priority is `OptimiseOptions.WorkerPriority` (the test
  rig runs it at normal); latency flashes are paced by `FlashPhases`, each held until the camera has sent the pictures that measure
  it; a leader's anchor is adopted in the lane action that applies it; the mDNS responder under test binds a port of its own.
- Fixed at this merge: the null sound output's lost frames (Windows CI run 286, Media
  `AudioTests.TheNullOutputConsumesOnTheClock`, "the null output stalled at 19958333 ns"; run 282, 249958333 ns), a clock step
  between two reads of one service step. A service step reads the output's clock once and asks the timeline about that instant
  (`IAudioTimeline.At`); the null output's playhead is a function of its clock and carries the part of a frame a step leaves, so
  no step loses or invents a frame (`AudioTests.AClockStepInsideAServiceStepLosesNoFrame`,
  `AStepBetweenFramesCarriesThePartOfAFrame`). A device's thread runs the same step and reads its position right before the step's
  instant (`ADeviceThatPlaysOnWhileAStepAsksTheTimelineIsComparedAtItsOwnInstant`, on the loopback);
  `TheMachinesOutputReadsItsClockOncePerServiceStep` runs on the machine's device where OpenAL Soft opens one and on the null
  output elsewhere, as on both CI jobs. The air's sound runs on the local clock of the node's network clock; `StartAirAudio`
  refuses an output on another.
- The sound output's further rules, each held by a test: a device's audio clock is read with its context current; a paused null
  output holds at the paused media time; a clock read before the last step never runs the null playhead back; a step whose frames
  span more than the hard-resync window seeks past them; sound plays 0.5× to 2× with the correction's room beyond either end and
  holds silent at any other rate, `STATE.show.sound.problem` saying so (`AudioTests`,
  `AirAudioTests.AnItemAtARateSoundDoesNotPlayIsSilentAndSaysWhy`).
- Its open list and the CPU jobs it left on the shared pool are taken up in fix-tests4: what that batch closes and what stays
  open are in its notes (below).

## Integrator notes from the round-2 fix batch (fix-tests4)

- Done: a reader never makes the replace of a file that holds the node's state fail. Every reader of one opens it through
  `DurableFile.OpenRead`, `ReadAllText` or `ReadAllBytes` (shared for write and delete), and so do the tests that read a node's files
  and the STATE fixtures' writers and readers
  (`MainStateFixtureTests.EveryFixtureWriterReplacesItsFileWhole` finds a fixture writer that writes in place). The media, versions,
  models and meshes moved in through `MoveIntoPlace` are read shared for reading only (the hashers, a pull's verify, `MeshIO`): on
  Windows a reader holding one open can make its replace fail, which then says so. Windows replaces with
  a POSIX-semantics rename (`FileRenameInfoEx`) flushed through the same handle, the same rename without the read-only flag where the
  system does not know it (before 1809), and `MoveFileEx` where the file system takes no POSIX rename (`DurableFileTests`,
  `SettingsReaderTests.AReaderHoldingTheSettingsOpenNeverLosesTheWritersChange`, Category=Windows). That closes the read of the
  settings beside their rename that the Patterns link's Windows failure (run 259) points at; `HostNetworkTests`' Patterns link
  asserts that no settings write failed.
- Done: stopping the render host waits, 5 s at most (`EngineSources.DefaultCloseWait`), for every source's open and close and
  journals each that did not close (`EngineSourcesTests.WhenDisposeReturnsEverySourceHasClosed`,
  `ACloseThatHangsIsSaidAndTheStopGoesOn`, `SourceReleaseTests`). The Spout test reads a frame once its staging copy's event query
  says the copy is done (`SpoutReceiver.PendingCopied`), never after a count of tries; the provider's read never waits (a copy not
  done yet is read at a later step). The stage's tables say which blend inputs their blend answers
  (`StageResources.BlendInUseFor`; `ReseatTests` waits for the landed draft's). A line session joins the session table before it
  runs, its registrations one at a time, and it reads whether it said hello under its register lock
  (`LineWebSocketTests.ANewTokenReachesASessionStillInItsFirstStretch`). `PromoteTests` waits until each follower knows the other in
  the group before it stops the leader (the follower left free-wheeling in Linux CI runs 252 and 265).
- Done, off fix-tests3's open list: a leader's receipt and report waits run on the sync part's clock (`SyncNodeOptions.Time`;
  `AnchorFeed.Heard` says when a member's receipt is taken), so `GroupAirTests` and `ArmAllTests` move a manual clock only once the
  answer and its deadline exist; route deadlines run on the fleet's clock (`FleetTime`, `RouteTests`); a scan's end is published
  once its runner has let go of its slot, and only while it is the latest run started
  (`ScanEngineTests.TheNextScanStartedTheMomentOneEndsIsNotRefusedAsRunning`); the phone camera's 5 s and 10 s waits run on the
  hub's clock (`PhoneAlignTests`, `ResolveCameraTests`); the survey import's lane slice is the work the lane thread did in it, its
  own processor time on Linux and macOS, read in the step the CPU clock states (`ThreadTime`, `ThreadTimeTests`); Windows is
  open below.
- Done, off the CPU jobs fix-tests3 left on the pool: the stage's automatic blend, thumbnails' conversion and
  encode, `MEDIA INSPECT`'s and the decode measure's HAP decodes, the scan views' still and scan pictures, a probe's first-frame
  decode, the site preflight check and ONNX inference with its pixel work run on the compute threads (`Compute.RunAsync`;
  `await Compute.Hop()` moves an async method's CPU part there). What the air waits for is never queued there, behind a solve that
  holds every compute thread: the still decode stays on the pool (`StillBesideComputeTests`), and the stage's table builder runs on a
  thread of its own, its loops on it and the compute threads that are free (`StageTablesBesideComputeTests`). `ComputeTests.EveryJobHandedToThePoolWasReviewedAsNoCpuJob`
  holds every product file's pool work to a reviewed count, so pool work a file adds fails it until it is reviewed.
- Done: an optimise job's pause is a fact when its worker holds it. The worker says when it holds the running job between frames
  and when it goes on (its `held` lines); STATE `media.optimise.jobs[].held` is that fact (`paused` is the hold asked), and the
  journal says "paused at frame n" and "resumed at frame n" then. `MEDIA OPTIMISE PAUSE` of the running job, and `RESUME` of the job
  its worker holds, answer accepted with the job in `pending` until the worker acts; a queued job's change, and a pause of a job its
  worker holds already, is applied at once (`OptimiseJobTests.APauseIsAppliedOnlyOnceTheWorkerHolds`; the test seam
  `OptimiseOptions.HoldFirstWorkerAt` holds the first worker mid-job). A job's partial file is gone before the job reads as over.
  The chain: the catalogue's `MEDIA OPTIMISE` row says a running job's pause or resume is accepted, pending, until its worker holds
  or goes on (VERBS, HELP, MCP's `list_verbs`, the assistant's prompt, the context's commands and the Companion module's `verbs.json`
  read it); docs/WIRE.md names it among the accepted receipts and docs/wire/optimise.md gives the reply and the keys; `optimise.json`
  carries `held`, and `main.json` and `output.json` hold `"optimise": null` (their nodes run no optimise part). The desk shows a job
  through the generic card (`optimise.cards.json`: clip, target, state, frames, ETA, PSNR — neither `paused` nor `held`), whose Pause,
  Resume and Cancel send their lines and show only a refusal; the context counts running and queued jobs. A Companion key that sends
  a running job's pause or resume (the generated `v_media_optimise` action or `raw`) stays pending until STATE says each job in the
  reply's `pending` is held (a pause, or the job no longer encodes) or no longer held (a resume), never on `paused` or a progress
  line alone (`test/optimise-pending.test.ts`; docs/COMPANION.md). A pause is applied at once only while the worker holds the job and
  the knobs last sent hold it too, and is journalled at the frame the worker held at; one that comes while knobs that let the job go
  are on their way, or a resume while knobs that hold are, waits for the worker's next held line; STATE shows a hold once the
  journal has its row (`OptimiseHoldTests`).
- Done: a preflight check that returned is its own rows, however its return meets the runner's look. The runner read a running
  check's task twice, once for "finished well" and once for "finished", so a check that returned between the two reads was a grey
  "could not check: cancelled" row and its report incomplete; a member's incomplete report made its `fleet:<node>` row grey in the
  group's report. That was `FanoutTests.PreflightAllListsOneSectionPerNodeAndASilentMemberIsRed`'s failure at line 165 (`fleet:nb`
  not green), twice on the Windows job (wp3-shaders c8b993e3, wp3-desk-ux b3fea9c9). A loop of the test on four cores hit it 10
  times in 17 000 runs on Linux, each time with a grey `<section>:check` row of the member's, and holding the runner between its
  two reads hit it every time. The runner now reads how a check ended only once it has seen it end, and reads the clock before it
  looks, so a check it cuts had not finished when its budget ran out.
  `PreflightTests.ACheckThatReturnsIsItsOwnRowsHoweverItsReturnMeetsTheRunnersLook` failed all six of its runs against the old
  runner (three in Debug, three in Release) and passes against the new;
  `PreflightTests.ACheckThatReturnsIsItsOwnRowsAndOneThatThrowsOrCancelsItselfIsAGreyRowWithItsWords` holds the rows of a check
  that throws or cancels itself. The fan-out test names a member's unfinished rows before it reads the member's fleet row.
- Done: the control loop's tick that forgets an OSC sender not heard for 10 minutes moves STATE once it has. The tick published
  its counts first and forgot the sender after, and the counts' pace (four times a second of the node's clock) held the drop back
  until that clock moved; STATE reads the count when it is written, so a STATE written between the two counted the sender under
  the key that held it. On a manual clock frozen after one jump, nothing moved the key again.
  `OscServerTests.ASenderNotHeardForTenMinutesNoLongerCounts`' one Windows failure at its line 94 ("the sender forgotten", at
  wp3-desk-ux b083d74e) is consistent with that order: its poll landing while the loop thread was off the processor between the
  publish and the forgetting. A 20 ms stall of the loop there failed the test at that line in two of three warm runs on Linux, and
  a STATE written there failed it in every warm run; no run of the old order failed it unforced, so that failure stays watched
  (below). The tick now forgets quiet senders before it reads the counts, and a tick that forgot one publishes whatever the pace.
  `OscServerTests.TheTickThatForgetsASenderMovesStateAfterForgettingIt` (a reader writing STATE the moment it moves, and a count
  the pace holds at the jump) failed all six of its runs against the old order (three in Debug, three in Release) and passes
  against the new; a wait on the senders fails with STATE's counts, the service's own senders and when each was last heard, the
  node's clocks and the loop's ticks.
- Done: a backup's mirror whose primary has said nothing past the stale mark is followed again with the primary's next line on the
  same connection. The backup cleared its subscription on every move of the mirror's link but to live, the stale one included, and
  only a new connection's `SUBSCRIBE MIRROR` set it again; a quiet spell ends with the next line on the same connection (the link
  is live again and does not dial), so the mirror read `lost` ("FOH-A's mirror is not subscribed") for as long as that connection
  lasted, and the watch's follow and repulls stopped with it, while the primary's lines kept landing. Now a subscription lives as
  long as its connection: a link that goes down or dials again takes it, a stale one keeps it, and the mirror reads `lost` while
  its link is quiet ("FOH-A has said nothing on its mirror for over 6 s"), down or unsubscribed. Preflight's mirror row offers
  `FLEET BACKUP <primary>` only while no subscription stands; a quiet link's stands, the verb refuses it ("already a hot backup of
  FOH-A"), and the row offers no line then
  (`BackupMirrorLinkTests.AQuietMirrorIsOfferedNoLineInPreflightAndADroppedOneTheLineThatJoinsItAnew`). A link quiet before its
  connection's subscription is taken holds none: the mirror reads `lost` "FOH-A's mirror is not subscribed" then and is offered
  the line, and the node's log says it is not subscribed
  (`BackupMirrorLinkTests.AMirrorQuietBeforeItsNewConnectionIsSubscribedSaysItIsNotSubscribedAndIsOfferedTheLineThatJoinsItAnew`
  holds the new connection's reader on the primary's answer to its proof and its greeting before it subscribes, so nothing more is
  heard on it while the clock passes the stale mark; against the old words it failed three runs of three with the quiet words).
  The mirror's state, words and line are read from one look at the link, and a link
  that reads down or dialling holds no subscription whether or not the node's listener has cleared it yet: a preflight run between
  the link's move to down and that listener read `lost` "down" with no line (a listener ahead of the node's holding the link's
  thread 300 ms on that move failed the dropped row's assertion three runs of three; it passes now). FLEET BACKUP's refusal, the
  row's line and the watch's follow and repulls read that one predicate. A primary lights a backup whose mirror is lost red alike
  in STATE, on INDEX's key for it and in preflight's row for it; the key and the row were amber
  (`BackupMirrorLinkTests.APrimaryLightsABackupWhoseMirrorIsLostRedInStateOnItsKeyAndInPreflightAlike`). The link counted that
  silence (stale at 6 s, dropped at 12 s) on the process's clock, while the rig counts on hand-moved clocks the fleet monitor's,
  the pulls' and the sync part's watch of its leader's clock; it counts it on the node's clock now (`WireClientOptions.Clock`,
  which `MirrorLink` takes from the node). Every other link keeps the process's clock, the sync part's anchor follower among them
  (`AnchorFollower`, on `WireClient`'s default options): it counts its leader's silence in real time, its feed reads `connecting`
  while that link is stale, and an otherwise identical mirror reads `joining` then.
  `BackupPreflightTests.TheBackupsFilesAndTheRoutesAreCheckedWithTheLineThatFixesThem`' one Windows failure at its line 95
  (wp3-installer c92e3c2a, run 39653186869, the test 22 s: INDEX's `FAILOVER` red `lost` where it waited amber `different`, after
  the backup's preflight had read the mirror `different`) is consistent with the mirror link's real-time silence, not proven: its
  message gave only `("red", "lost")`, which fits the link still stale at INDEX's read (which only the count on the node's clock
  covers), a subscription cleared by a stale spell that had ended (the latch, fixed), and a dropped connection not yet subscribed
  again alike. Between the two reads the test runs
  two route reads to a closed loopback port, whose 2 s bound is on the rig's fleet clock, which does not move, so each ends only
  when the refused connect does, which on Linux takes under a millisecond here; that the Windows run stalled 6 s or more there is
  not shown. On Linux (Debug), the test process stopped by a signal for 8 s at that point failed the unchanged test at that line,
  `("red", "lost")` with "FOH-A's mirror is not subscribed", in three runs of three, as did the thread pool held 8 s (256 blocking
  items on its global queue) followed by 3 s of real time, three of three; held 3 s, it passed twice. The stopped process passes
  three of three now, and three of three with the subscription's fix alone and the link on the process's clock.
  `BackupMirrorLinkTests.AMirrorQuietPastTheStaleMarkIsFollowedAgainWithItsNextLineAndADroppedOneSubscribesAnew` holds the
  backup's reader on a mirror line while the backup's clock moves past the stale mark, lets it go, then drops the connection; it
  failed three runs of three against the old handler (`lost`, "not subscribed", the link live on its first connection) and passes
  against the new. `LinkTests.ALinkCountsItsPeersSilenceOnItsClockAndIsLiveAgainWithTheNextLineOnTheSameConnection` shows that
  real time is not counted and the link's clock is. The preflight test's two reads of the mirror name what the backup saw: the
  mirror's state and words, the link's status, connection and silence on the node's clock, and when the fleet monitor last heard
  the primary.
- Done: `LinkTests.ThePatternsLinkGoesStaleOnSilenceDropsAndRedialsAndQueuesNothingWhileDown` counts the desk's silence on a
  hand-moved clock (`PatternsLinkOptions.Clock`, which `PatternsLink` hands its link; the engine's Patterns link keeps the
  process's clock). Stale at 400 ms and dropped at 900 ms of real time, with a ping every 2 s, its link went stale and dropped on its
  own about a second into every connection whether the desk answered or not (live at 25 ms, stale at 499 ms, down at 1014 ms, live
  again at 1935 ms), and each of the test's polls raced a window of a few hundred milliseconds. Its one failure in 18 loaded Linux
  Net-suite runs on fix-backup-preflight (about 5 s, its line not kept), and its one in 9 full Net runs on fix-longpoll-win at a
  load of about 7 to 9 on four cores (its last send, after the redial, not answered ok), are consistent with that, not proven.
  With the default clock
  the link counts as it did before `WireClient` took a clock (`MonoClock` is `Stopwatch`'s counter in nanoseconds), so the hazard
  is older than that change. Beside a thread pool held for 9 s in the same test process, the unchanged test failed three runs of
  five with 8 items of 500 ms every 600 ms and three of the four that finished with 16 of 250 ms every 300 ms, at its waits for live
  and paired and for stale and at its last send. The new test (stale and dropped as the clock moves, a line sent at the move to down
  refused at once, the moves recorded) passed eight of eight beside the first hold, eight of eight beside the second held for 4 s,
  and five of six held for 9 s, the sixth's first 5 s wait ending live and paired before the first ping's answer was read (the pool
  held longer than the wait, not a window missed). Held harder (64 items of 400 ms every 700 ms) both fail, the new one because the
  link does not connect within its first wait. The same pattern (a short real-time stale or drop mark and a poll for a passing status) is not used elsewhere
  in the Net and Engine suites: `LinkTests.TheEngineLinkPairsMirrorsStateAndProjectAndRedials` waits for down with no server
  listening, which stays; `LinkTests.ALinkCountsItsPeersSilenceOnItsClockAndIsLiveAgainWithTheNextLineOnTheSameConnection` now
  waits for its first ping's answer before its peer falls silent, so no answer read after its clock moves starts the silence
  again; `BackupMirrorLinkTests`' wait for its dropped row read one look at the link apart from another, settled above.
- Done: a media pull is served and written in 1 MiB blocks, a chunk's body that falls silent is named, a pull says where it
  stands, and a fetch's journal rows are bounded. What was seen: the Windows failure (build 400 at fix-fanout-win 529b7d94, run
  39578502602, job 119149948163) is `HostNetworkTests.FetchPullsAFileByItsHashFromAPeerAndVerifiesIt` waiting 20 s for the pulled
  file (line 76 at 529b7d94) in a 45 s test of a 10 min 10 s Engine suite. Its message was the fetcher's journal, four rows: the
  node up, the item added, the `MEDIA FETCH` reply ("verb: fetching 1 file") and "media: fetching 1 file from Stage left", which is
  `NetworkHost.FetchAsync`'s answer, journaled by the verb's continuation as the pull starts, before the peer's list is answered.
  At 529b7d94 every end the pull's catches give (a list that could not be read, which there ended "no heard node holds it"; a
  chunk's tries run out; a request refused) journals a refused row, so the rows show that the pull had not ended that way within
  the 20 s. They do not show where it stood (the list, the body, the hashing and landing) or whether it had faulted outside its
  catches; the cause is not shown. Against the Windows job at wp3-desk-ux b1ac137 that morning (job 119007771945), suite by suite:
  build 2 min 35 s against 2 min 52 s, App 1 min 40 s against 1 min 50 s (241 tests against 235), Core 58 s against 1 min 7 s,
  Engine 10 min 10 s against 8 min 10 s (1 167 tests against 1 164), Net 14 s against 10 s (the same 194 tests), Render 1 min 29 s
  against 1 min 27 s, and Assistant, Devices, Media, Platform.Windows, Render.D3D12, Supervisor and Vision the same to the second.
  That job itself ended failed: its App suite failed one test (`CalibrationDeskTests.TheScoreCardsFixSendsEachTermsLine`, "Failed:
  1, Passed: 234"), so its 1 min 50 s holds a failing test. So the Engine suite was longer by two minutes, Net by 4 s (40 %) and
  Render by 2 s, while the build, App and Core were shorter; one pair of runs says nothing of the runners' spread, and where the
  Engine suite's two minutes went is not known.
  What was measured, on Linux only: the holder wrote a file to the socket 64 KiB at a time (the framework's file copy) and the
  fetcher read and wrote 64 KiB at a time, and across that test's 3 MiB body, in an otherwise idle process, the thread pool's
  completed count rose by 454, 461 and 488 in three probe runs (not kept in the tree). 5aaec503's message gives about 70 with 1 MiB
  blocks; no record of that run was kept. A socket read returns what has arrived and Windows completes socket reads its own way,
  so these counts are not Windows', and nothing here shows that the pool's queue is where the Windows run's time went. Beside one
  synthetic load in the test process (48 CPU-bound pool items of 50 ms each, each queued again as it ended, on four cores) the
  unchanged test failed at that wait in 3 of 4 runs and, with 1 MiB blocks, passed 4 of 4 (8 runs in all; one-sided Fisher p about
  0.07), and one probe of each timed the body at 19.7 s and 3.6 s. Lighter loads are reported tried before 5aaec503 (CPU hogs
  pinned to the cores, 8 to 24 spinning threads, 16 blocked pool threads, beside the preflight flood test) without making it
  fail; how many runs each had was not recorded, and they were not run again. The blocks are kept, as fewer pool turns for a body
  on Linux; that they answer the Windows failure is not shown.
  The holder answers `/api/media/<hash>` and the backup's `/mirror/media/<hash>` through `MediaFileResponse` (one byte range, the
  hash its strong ETag, 416 past the end, the whole file for anything else), and the fetcher gathers each chunk's body into 1 MiB
  blocks, each written at once (`MediaFileResponseTests`,
  `HttpHostTests.AMediaFileAnswersOneRangeItsHashAsItsTagAndTheWholeFileForAnythingElse`).
  The pull also said nothing until it ended: its bytes moved only when a whole 8 MiB chunk was in; a chunk's body had no deadline
  once its headers came, so a peer that sent 64 KiB and then nothing held the pull (`pulling` at 0 bytes, the journal silent)
  until the node stopped, and every later `MEDIA FETCH` of the file was refused "already on its way"; a failed try was logged at
  Debug only; a list that named a file twice faulted the pull outside its catches, leaving it `queued`; and a list that could not
  be read made its peer offer nothing, so its files ended "no heard node holds it". Now a chunk's body that sends nothing for
  `MediaTransferOptions.Quiet` (10 s, a chosen bound, not a measured one) on the node's clock fails that try with words ("sent
  nothing for 10 s, 65536 of 3145745 bytes in"). Only the time a read of the body waits is counted: the bandwidth bucket's waits
  and the disk's writes come between reads (a test moves the clock while the bucket holds the pull; none moves it while the disk
  writes). The list and each answer's headers wait the HTTP client's own 60 s, as before, and a list that never comes is a
  `TimeoutException` that says so. A pull says its bytes as it starts (the chunks a resume keeps), as each block lands with bytes
  no try of its chunk had, at each chunk's end and once every byte is in, with no pace: the 250 ms pace 6729107e kept had no
  measured cause and no test, and is gone. Its bytes step back only when it moves on to another peer, whose pull starts from the
  chunks the part file keeps whole. A chunk has three tries; a pull journals its first failed try at each peer ("clip from Stage
  left: chunk 1 of 1 from <addr>: … — trying again (2 of 3)") and its end, and the tries between are its row's `note` and the
  log's. A fetch journals at most 4 of its pulls' rows (`FetchJournal`) and, when it had more, one row at its end that counts how it
  ended; the rest go to the node's log. Those five rows are a quarter of the context's recent rows (`ContextBuilder.RecentRows`,
  20), the only window of the journal a reader outside the node takes (MCP's `get_context`, Patterns, Stagewatch and the
  assistant; no desk code reads the journal's rows). f9758fa3 left about two rows a file (one a file when the list failed), so a
  fetch of about ten files from a peer that refuses every chunk, or about twenty whose list fails, pushed every other row out of
  the context's window; its message presented that as fixed, and its 48-file test read the journal's 200 rows kept in memory,
  which no reader outside the node takes. 970fbe79's bound, 20 rows and one that counts the rest ("a tenth of the journal's 200
  recent rows, the ones the context and the desk read"), still let one fetch fill the context's whole window, and its flood tests
  read the 200 too. A peer's list is asked once a fetch, its rows taken first-wins, and when it could not
  be read each file no other peer gives ends with its words; a pull that fails any way but the stop's own cancelling ends "failed:
  <words>" with its refused row. STATE's transfer row carries `at`, `stage` (`asking`, `receiving`, `verifying`), `since` and `note`
  (docs/WIRE.md); the desk's Network drawer shows each row's stage and, beneath it, the last failed try's words; PLAY, the
  assistant's account of STATE and the Companion module count only the rows on their way as running copies (each counted a failed
  row as running, and PLAY marked its item fetching), and PLAY says how many could not be copied.
  All of this is the node's own pull, which `MEDIA FETCH` runs only on a node without the fleet's part, such as the bare node
  `HostRig` starts unless told otherwise. The exe composes the fleet's part, and there `MEDIA FETCH` runs `BackupNode.FetchMedia`
  (the peer's proof, `/mirror/media`), which writes no transfer row, says no failed try, has a bucket with no rate (no throttle
  while a show plays) and lets a second fetch of a file pull it beside the first; the papers had said the node's own pull's rules as
  the product's. Now they say which pull each rule is, the fleet's pull counts a body's silence on the node's clock (its transfer
  counted it on the process's own clock before) and takes the node's pull options, and its journal rows are bounded the same way;
  the rest is an open fix (below and docs/ROADMAP.md). A backup's pull of the show's own files beside its folder
  (`MirrorPuller.ShowFileAsync`) reads its body through the same quiet on the node's clock (`BodySilence`), and a file that falls
  silent is refused with its words and asked for again by the watch; an answer other than success is said by its status alone
  ("FOH-A answered 404"), its body never read. 74cf79f2's message said a mirror pull's silent body was counted on the node's clock;
  that held for content-addressed files only: the show's own files were read with no bound, so a primary that fell silent mid-file
  held that mirror run, and the show-files gate with it, with nothing in the read to end it but the node's stop
  (`MirrorPullerTests.AShowFilesSilenceIsCountedOnTheNodesClock` still waited after 30 s against 36de2773 in Debug). When the watch
  asked for the files again, that run was the watch's own turn, so it held the watch too, which a55c36a0's message and this entry
  left out; and a55c36a0 still read a refusal's body with no bound, so a primary that answered a show file with an error's headers
  and then sent nothing held the pull the same way
  (`MirrorPullerTests.AShowFilesRefusalIsSaidByItsStatusAloneAndItsSilentBodyHoldsNothing`, with `tests/Shared/FakeMediaPeer.cs`
  as committed beside it, waited its 30 s against 5a67a5b8's src in Debug, two runs of two). The watch still waits up to the quiet
  for each missing show file (open, below).
  Tests: `tests/Shared/FakeMediaPeer.cs` is a peer's two media routes with the faults a real node does not make on purpose. A
  body's silence is counted on a hand-moved clock in
  `MediaTransferTests.AChunkWhosePeerFallsSilentIsTriedAgainAndEachTryIsSaidWithItsWords`,
  `HostNetworkTests.AFetchFromAPeerThatFallsSilentSaysSoAndEndsWithItsWords` and
  `MirrorPullerTests.AFilesSilenceIsCountedOnTheNodesClock`, so their outcomes do not hang on the machine's speed;
  `MediaTransferTests.APeerSilentLongerThanTheQuietInRealTimeIsNotCutWhileTheTransfersClockStandsStill` (named
  `APeersSilenceIsCountedOnTheTransfersClockAndOnlyWhileABodyIsRead` in the commits that report it, a name that claimed the list
  and the headers too) never moves the clock, so it shows only that real time is not counted;
  `AListAndAnAnswersHeadersAreNotCountedSilentHoweverFarTheTransfersClockMoves` moves the clock ten quiets while the peer holds the
  list's answer and then the file's, and the list comes and the file lands with no try cut (a variant that counts the list's wait
  on the transfer's clock under the quiet fails it, two runs of two, as does one that counts an answer's headers' wait, two of two,
  and the never-moving test passes both);
  `APullHeldByTheBandwidthBucketIsNotCountedSilentHoweverFarTheClockMoves` moves the clock ten quiets while the bucket holds the
  pull, and a variant that counts the bucket's wait fails it. `APullsBytesNeverStepBackWhenATryStartsItsChunkAgain` ends each
  body in order after 1 MiB and a byte, with no clock, so each try lands its block whatever the load (its clock-driven form
  could cut a try before its block landed); a variant that starts a chunk's bytes again at each try fails it.
  `APullsBytesReachItsListenerInTheOrderTheyLandedHoweverLongTheListenerTakes` holds the listener on the first word that carries
  bytes until another word comes or 2 s pass. From 74cf79f2 it held the pull's first word, which the pull now says as it starts,
  before any chunk is asked for, so its wait always ran out with no word beside it and a variant that raises a block's word outside
  the pull's gate passed it (three runs of three); that variant fails it now (three of three). Their commits report
  these failing against the tree before them and they pass now: `MediaTransferTests`'
  `APeerSilentLongerThanTheQuietInRealTimeIsNotCutWhileTheTransfersClockStandsStill`,
  `APeerThatNeverAnswersItsListIsGivenUpOnTheClientsTimeoutWithWordsThatSaySo` and
  `APullsBytesReachItsListenerInTheOrderTheyLandedHoweverLongTheListenerTakes`; `HostNetworkTests`'
  `AFetchFromAPeerThatFallsSilentSaysSoAndEndsWithItsWords` (two try rows before) and
  `AFetchOfSeveralFilesFromAPeerWhoseListFailsEndsEachWithTheListsWords`; and
  `DrawerTests.TheNetworkDrawerSaysWhereEachTransferStandsAndItsLastTrysWords`. Their commits report these failing against
  1e1567e9 and they pass now: `MediaTransferTests.APullSaysHowFarItIsAsItsBlocksLandAndThatItVerifiesOnceEveryByteIsIn` (only its
  first block said there) and `AnInterruptedPullResumesFromItsChunkMapAndVerifies` (its first word came once a chunk's bytes had
  landed); `HostNetworkTests.AFetchThatMovesOnToAnotherPeerKeepsTheChunksItHasAndSaysThemAtOnce` (0 bytes at the second peer);
  `DrawerTests.PlayCountsAPullOnItsWayAsACopyAndOneThatFailedAsNone`; and
  `ExplainAndRecipeTests.ExplainCountsOnlyTheTransfersOnTheirWayAndSaysOnesThatFailed`. The same commits (74cf79f2, 970fbe79,
  85d2c1bb) report more runs against 1e1567e9 of tests that, as committed, cannot compile there; the runs were of variants
  neither kept nor described, so how those tests fare against 1e1567e9 is not shown, only that they pass now:
  `MirrorPullerTests.AFilesSilenceIsCountedOnTheNodesClock` passes `pulls:`, which 1e1567e9's `MirrorPuller` does not take
  ("still waiting after 30 s" reported); `HostNetworkTests`'
  `AFetchOfManyFilesFromAPeerThatRefusesEveryChunkJournalsEachPullsFirstFailedTryAndItsEndUpToItsBound` and
  `AFetchOfMoreFilesThanTheJournalHoldsFromAPeerWhoseListFailsLeavesTheNodesOwnRows` and
  `BackupTests.AFetchOfMoreFilesThanTheJournalHoldsWithTheFleetsPartLeavesTheNodesOwnRows` read `FetchJournal.Most`, and
  `FetchJournal` is new in 970fbe79 ("no row counting the rest", "the recent rows starting at the 51st file's" reported); the
  Companion module's variables test imports `movingTransfers`, new in 85d2c1bb, so against the module before it the file fails at
  its import and cannot give the "3 transfers and 0.17" reported; and
  `MediaTransferTests.APullHeldByTheBandwidthBucketIsNotCountedSilentHoweverFarTheClockMoves` reads `TokenBucket.Waiting`, new in
  74cf79f2, whose message says it passes against 1e1567e9 too. The context reads e969871d added to the 250-file tests, written
  with members 404e605c has, failed against 404e605c as committed, in Debug (the context's 20 rows began at the second file's
  refused row, the opening verb gone). Of the five fault tests 5aaec503 named as failing against the pull before it, four use
  members that pull lacks (`Quiet`, `Trouble`, `BlockBytes`, the stage, the rig's pulls), so as committed they could not run
  against it, and the variants its message reports are not kept; the fifth,
  `HostNetworkTests.AFetchFromAPeerThatListsTheFileTwiceStillLandsIt`, uses none of them and runs against that pull as kept. Run
  so (the test, its two helpers and `tests/Shared/FakeMediaPeer.cs` as at a55c36a0, against 529b7d94's src, in Debug), it failed
  two runs of two: after 20 s the transfer was `queued` at 0 bytes with no peer, and the journal ended at "media: fetching 1 file
  from Twice". 5aaec503's message reports it failing there, its transfer "queued" for good. The test 5aaec503 committed is the one
  kept (lines 130 to 143 of its `HostNetworkTests.cs` are the same text), so what is unrecorded is 5aaec503's run, not the test, and
  the run above, two of two failing with the transfer `queued` at 0 bytes, is consistent with its report. The progress variant it
  names, written without the pace's option, met 5aaec503's default 250 ms pace against the new pull, which said a block only when
  it landed 250 ms or more after the last word, so whether it could pass there hung on how far apart the blocks landed (the pace is
  gone now). The fetch test's wait fails with the transfer's row, the time since the fetch, the thread pool's counts and both
  nodes' journals and log tails, so a recurrence names its stage.
- Done: a node writes STATE and CONTEXT before its doors open and says how long that took, a slow STATE names the part it went in,
  and a line the node host test is not answered names its stage; the cause of
  `NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing`' one Windows failure is open. What the job shows (fix-backup-preflight
  5ae2c481, run 39676825957, job 119488748563; the test 16 s, 91 s into an 8 min 22 s Engine suite of 1 175 tests): its line 44,
  the `@s STATE` ask, timed out, "no line within 10000 ms" from `LineClient.ReadAsync` (`HostRig.cs` 216, through 228 and 243),
  and its `PING` at line 43 was answered; nothing of the node (its log is not printed, and the job's test results were not
  fetched). So the node answered `PING` and wrote no STATE line within 10 s, and why is not shown. The branch's changes
  (`WireClient`'s clock, `MirrorLink`, `BackupNode`'s mirror) are not on that path: a solo node dials no link and
  `BackupNode.Mirror` answers null off a backup.
  5f6436d8 read it as STATE's first build (every package's writer run for the first time) paid on the reader's line, and its
  papers called that cause fixed; as measured, that build does not reach 10 s. On Linux (Debug, the node tool, llvmpipe) the first
  write took 253 to 268 ms, its thread working 248 to 260 ms of it (work, not a wait), 609 to 629 ms with the node on one core, and
  2 031 ms on one core beside four spinning loops (its thread working about 300 ms of it, the rest waiting for the processor), the
  node then up at 11.5 s; runs at d205f792 (unloaded, and pinned to one core beside 4 and 12 spinning loops: up at 11.0 and 23.3 s,
  the first STATE 2 074 and 4 607 ms) put the first STATE at 0.13 to 0.33 of the start's time. The CI node
  answered `PING` within about 6 s of its launch (16 s less the 10 s wait), which predicts a first build of 1 to 2 s. A wait of
  10 s or more that only STATE meets on that runner (a lock; a native or Windows-only call on STATE's path, such as Spout's memory
  share read from the registry on every write there, `StateVideoIo` → `WriteSpout` → `SpoutProvider.Status` →
  `Win32SpoutKernel.MemoryShare`, which no Linux forcing reaches), the node's process frozen or starved, or the test host's own read
  starved are not ruled out. 5f6436d8's forced runs stand: the first build held 12 s failed the unchanged test at line 44 with those
  words and that stack, its `PING` answered; the control lane, the render thread's first frame and every machine reading held
  (under the reader's lock, as the Windows reader holds its lock around PDH's collect) left STATE under 2 s.
  The host now writes STATE and CONTEXT on its start's own thread after the render host and the extensions start and before the
  network host opens the wire, the web port and the rest (`EngineHost.WriteFactsOnce`). 5f6436d8 wrote them after the doors and
  before the "is up" row, so a reader that dialled the moment the wire listened (the supervisor adopting from the pid record, a desk
  that redials) still paid the build under STATE's gate: probed as the log said the wire listened, that STATE took 284 to 349 ms
  then and 15 to 17 ms now, five runs each. A review's re-run (eight starts of the node tool, llvmpipe on one thread) put the first
  write at 268 to 323 ms, and a client of its own that sent `@s STATE` the moment the log said the wire listened was answered in 37
  to 46 ms (three runs): some hundreds of milliseconds and some tens, the spread the machine's. The "is up" row and log line say how
  long the write took, its slowest part and how much of it its thread worked (`EngineHost.FirstFacts`); every STATE write is timed
  part by part on the engine's clock (`StateParts`: STATE's top-level parts, each package by its hook word) beside its thread's own
  processor time, and a write after the first of 1 s or more that is the longest since the first is journalled as an ok row
  ("STATE took … ms (… ms in videoio, its thread working … ms) to write, the longest since its first"). Journalled first as not ok,
  that row reached the context's recent rows as "refused: STATE took …" (`ContextBuilder` prefixes every row not ok so), a refusal
  that never happened, and the first write, which the "is up" row already says, was journalled too whenever it took a second (the
  review's start pinned to one core beside eight spinning loops: 2 713 ms) and was the measure every later write had to pass, so a
  slow reader's STATE after a slower first build went unjournalled. A writer
  that faults there is journalled and logged once under its own name (STATE or CONTEXT); 5f6436d8 kept it as a standing host fault,
  which STATE's faults and the context's red items went on claiming after STATE wrote cleanly, and named a CONTEXT fault STATE's.
  The test reads the node's output and errors as they come (a redirected pipe nobody reads fills, on Windows at the system's
  default of a few KiB, and holds a node thread that writes to it; the headless node writes about 0.7 KiB there on Linux, ALSA's
  lines, and what it writes on the runner is not shown), asserts STATE's id and name are those its fresh folder's settings hold
  (the `PING`'s stamp is a constant other tests share, so its echo shows no node in particular; the port, read from that node's
  own log in its fresh temp folder, does), and when a line is not answered within 10 s says whether it was answered within 50 s
  more and when, whether a second connection's `PING` (with the node's read and write stamps) and `CONTEXT` were answered, whether
  the process lives, and the ends of its journal, log and output. Forced on Linux (a hook kept out of the tree holding each STATE
  after the first in its videoio part): held 12 s, it said "answered 12.0 s after it was asked", the second `PING` in 0 ms and
  `CONTEXT` in 2 ms, and the journal's "STATE took 12010 ms (12001 ms in videoio, its thread working 10 ms) to write, the longest
  yet" (the row's words then); held 120 s, "not answered within 60 s" with that `PING` and `CONTEXT` answered and no such row (a
  write stuck in STATE in a live node, its part not named: the node's thread stacks would name it); the node stopped (SIGSTOP) at
  that write, "a second connection's PING not answered within 10 s; the node runs" (a frozen process). `HostLifecycleTests`'
  `TheHostWritesStateBeforeItsWireListensAndSaysHowLongItTook` (the write after the doors: the wire had listened on 44363 at
  STATE's first write), `ANodeWhoseStateFaultsAsItStartsIsUpAndSaysWhy` (the fault kept standing: the host's faults not empty)
  and `ASlowStateWriteIsJournalledWithThePartItWentIn` (a part's proposal count moves the node's clock inside STATE's "ai" part:
  the start's write two minutes, said in the "is up" row and journalled nowhere else, then a minute, half a minute and two minutes,
  the minute and the two minutes journalled, ok, each naming "ai", the minute in the context's recent rows as written; it failed
  with no slow row before 4e18f961, on the start's row under 4e18f961's rule, and with the row journalled not ok on its ok) each
  fail with only its behaviour reverted and pass now, the last also three runs of three pinned to one core beside eight spinning
  loops;
  `AStateWriteAfterTheFirstIsJournalledFromASecondWhenItIsTheLongestSince` runs the rule on a manual clock only STATE's writes move
  (a first of 5 s not journalled, 999 ms not, 1 000 ms journalled, 1 000 and 999 ms again not, 1 500 ms journalled), so the bound is
  pinned at a second exactly (with it set to 0 the 999 ms write is journalled and the test fails);
  `ANodeWhoseContextFaultsAsItStartsIsUpAndSaysWhy` holds the CONTEXT half (a part whose faults fault once, on the thread that has
  just written STATE's "ai" part, so only the start's CONTEXT faults: its row is CONTEXT's, before "is up", which says STATE's time
  and "CONTEXT not written"; no fault stays; it fails with that fault named STATE's); 5f6436d8's
  `TheHostSaysItIsUpOnlyOnceItsStateHasBeenWritten` passes as before. The Windows job passed the node host test at 39caa04c (run
  39727116245), its one run there since; one pass shows nothing of the cause.
  In the same review, `MachineSampler`'s 1 Hz timer took a reading on every tick with no guard while the Windows reader holds its
  lock around PDH's collect, so a stalled reading parked one more pool thread each second without bound; a tick now takes none while
  a reading is in flight (`MachineSamplerTests.TicksWhileAReadingStallsTakeNoneOfTheirOwn`: without the guard its second advance
  parked in the reader and its 10 s wait ran out; now one reading in all until the held one returns). It is not on STATE's path.
- Open: the context's recent rows put "refused: " in front of every journal row that is not ok (`ContextBuilder.Build`: `r.Ok ?
  r.Text : "refused: " + r.Text`), and not ok is how a fault, a sync warning ("… went quiet: free-wheeling …"), a decode or media
  word and a claim Windows refused ("… was refused: …", so "refused: " twice) are journalled, so each reads there as a refusal of a
  line to MCP's get_context, Patterns, Stagewatch and the assistant (`BackupTests` asserts the prefix as it is). Prefixing a row by
  its kind (a refusal's "refused: ", a fault's its own), with a test that reads the context's recent rows, closes it.
- Done: a verb's own journal row comes before every row of the work its handler leaves running. The dispatcher writes a verb's row
  once its handler has answered, on the thread that awaited the answer (for a lane verb, a pool thread after the lane's turn), and
  work the handler had begun ran beside that write. `MEDIA FETCH`'s handler began `NetworkHost.FetchAsync`, which yields to the pool
  and starts the pulls, so a peer whose list is refused at once could end the whole fetch (its first four refused rows and the row
  that counts the rest) before the verb's row was written: the journal and the context said the fetch ended before the verb that
  began it. That is `HostNetworkTests.AFetchOfMoreFilesThanTheJournalHoldsFromAPeerWhoseListFailsLeavesTheNodesOwnRows`' one Windows
  failure, at its line 231 (run 420, job 119506902541, at fix-backup-preflight 93f05df9, which touches none of this code; run 419,
  green on both jobs, passed it on Windows, and it passes on Linux): the context's last row was "fetching 250 files", the verb's own
  row, where the test reads the fetch's end row, which it had waited for and found. So the log shows the verb's row written after the
  end of every pull, 1 min 34 s into an Engine suite of 8 min 19 s (1 172 passed, 1 failed), the test itself taking 1 s. It does not
  show why the dispatcher's write came so late: a busy thread pool on the runner is consistent with it, not proven. On Linux, holding
  the verb's row 3 s before the dispatcher writes it (a local edit, not kept) failed the unchanged test at line 231 with the same
  words; holds of 0, 5, 15, 40, 55, 70 and 85 ms passed it three runs of three each and 100 ms failed it three of three (Debug, one
  machine), so there the pulls ended between 85 and 100 ms after the handler answered. Now a handler hands the work it leaves running
  to `EngineCore.AfterRow` on the lane (`VerbCall.AfterRow` off it, `ForLine` for a lane part of a line answered off it), and the
  dispatcher begins it once it has written the line's row, whatever that row says, or at once when the line writes none, before the
  line is answered; with the same 3 s hold the test passes three runs of three. The fetch's own accepted row was the same order one
  level down: `NetworkHost.FetchAsync` began the pulls and only then answered what it had queued, which `MEDIA FETCH` journalled as
  the `media` row "fetching 250 files from Dead list" once the call had answered, so a stall of that one thread between the two
  statements put that row after the fetch's end row. The Windows run's last row was the verb's own ("fetching 250 files"), so there
  it was the dispatcher's write that came late, not this one. The review that found it held the thread there 80 to 140 ms on Linux
  and failed the unchanged test at line 231 with "fetching 250 files from Dead list" as the last row (reported, not rerun here);
  `HostNetworkTests.AFetchsRowsFollowTheVerbAndWhatWasQueuedWhenItsPeerEndsEveryPullInsideTheFetch` ends every pull inside the call
  and, with that order put back, finds the edge's row after the end row three runs of three. Now the edge journals what it queued
  before it begins the pulls (`INetworkControl.FetchAsync`'s contract), and `MEDIA FETCH` journals only a fetch that could not
  start. The sweep of the work a line leaves running that journals, each now begun, or journalled, behind the line's row: `MEDIA
  FETCH` (the node's own pull and the fleet's, `BackupNode.Fetch`), `LINK PATTERNS`, `LINK STAGEWATCH` and a node's own `SYNC
  LEAD|FOLLOW` without the sync part (the change's end row, journalled inside the handler when the edge answered at once), `LINK
  PATTERNS FOLLOW-BLACKOUT` with the sync part (the switch's write beside the lane, a fault row when it fails), `SCAN START` (the
  runner's run and the scan's end), `SURVEY IMPORT` (the worker: a file that cannot be read ends the import with a refusal at its
  first read, so the worker begins behind the row and a stop waits for it from the answer on), `MEDIA IMPORT` (the import itself,
  whose own row says a file will not play here or FFmpeg is missing, and how it ends), `BLEND SOLVE` and the blend solved again by
  `CALIBRATION ACCEPT|FALLBACK|RESOLVE`, `PANIC` (its shutter and effect lines, each a line of its own with its own row, sent from
  the panic's dispatcher with no further hop, and from a pool thread when begun on the lane; so the panic is answered once its
  dispatcher has begun each line, one after another, up to that line's first wait: the show's gate, the projector link's lookup
  and as much of its command as runs before it waits, or an effect line's post to the lane. That is work in the panic's answer
  that a pool hop per line would take out of it, at the cost of a hop before each shutter; the air change is made before it, in
  the panic's own turn, and the group's fan-out goes with the panic's row), `PREFLIGHT` without `WAIT` (its run),
  `MEDIA OPTIMISE` (its jobs stay queued, handed to no worker, until the row: a job whose item is not on the node ends failed at its
  first step, which the service's loop could take before the row), `BIND LEARN` (the learnt and stopped rows wait for its row; the
  learn is armed before the answer), `SHOW ARM|DISARM` (the hooks the sync leader's line runs behind its answer, and a hook any arm
  leaves running past its deadline, whose fault is journalled when it ends), `MIRROR PROJECT` (the pulls of the files the mirrored
  show names that are not here), `MIRROR HANDBACK` (the takeover) and an assistant's line the armed show holds for a person (its
  offer to an approval desk, whose refusal names the proposal the line's own refusal gave its id: `ProposalQueue.Add`, then
  `OfferAsync` behind the row). `PROJECTOR SOLVE` and `SCAN SURFACE` leave nothing running (their solves and edits are awaited
  inside the handler); the operations dispatcher hands each its own `VerbCall` and takes it after the row, as the other dispatchers
  do. Rows a handler writes while it answers (a panic's playlists, a reconnect's words, `FAILBACK`'s, a `PREFLIGHT WAIT`'s run, the
  lines a `CONTROL INJECT` fires, the keep-awake hold Windows refuses, which `MACHINE SET AWAKE ON`'s save and an edit that
  enables a display output each journal as they ask for it) come before its row, as they always did, in a fixed order.
  Every dispatcher begins the held work
  in a `finally` after the row, so a row that throws, or a test's hold on it, loses none of it. Parts that see a verb's change on a
  turn of their own are an open fix (below). Tests: each makes the work end as early as it can, inside the edge's own call or with
  the line's row held back (`EngineCore.RowHeldForTests`, which each dispatcher but a member's air line's awaits just before the
  row, inside the `try` of that `finally`, told whether the line holds work behind it) until
  the work's first row is in, and each of these failed three runs of three with the order before it put back (a local edit, not
  kept) and passes now: `VerbRowTests`' `AFetchsRowComesBeforeEveryRowOfItsPullsWhenTheyAllEndBeforeTheFetchIsAnswered` (its edge
  journals what it queued, as the contract now says), `AnImportsOwnRowsComeAfterTheRowOfTheVerbThatBeganIt`,
  `ASurveyThatCannotBeReadIsRefusedAfterTheRowOfTheImportThatBeganIt`, `APreflightsRunIsJournalledAfterTheRowOfTheVerbThatStartedIt`
  (unforced at first, it failed 3 of 13 runs against the product before the fix; held, it fails every run),
  `ABlendSolveIsJournalledAfterTheRowOfTheLineThatAskedForIt`, `AHookLeftRunningPastItsDeadlineFaultsAfterTheRowOfTheArmThatLeftIt`,
  `TheSyncLeadersArmRunsItsHooksBehindItsRow`, `APanicsOwnLinesAreJournalledAfterThePanicsRow` and
  `AProposalADeskDoesNotTakeIsSaidAfterTheRefusalThatNamesIt`; the `HostNetworkTests` test above;
  `BackupTests.AMirroredShowsFilePullsAreJournalledAfterTheRowOfTheMirrorLineThatBeganThem`;
  `SettingsWriterTests.AFollowSwitchTheFileCannotKeepIsSaidAfterTheRowOfTheLineThatSetIt`.
  `VerbRowTests.ALinksRowComesBeforeTheRowThatSaysHowTheChangeEndedWhenItEndsAtOnce` failed three runs of three against the product
  before the fix and passes now; `WorkHandedToALineIsHeldUntilItsDispatcherTakesItAndBegunAtOnceAfter` holds `VerbCall`'s hand-over.
  A package's lane handler's `VerbCall` goes to the line's dispatcher with the lane's turn, and the dispatcher takes what was
  handed over through it once it has written the row, so work the handler left running that hands its row over through the call
  after the handler has answered still follows the row: `WorkALaneHandlerLeftRunningHandsOverThroughItsCallAfterTheAnswerStillFollowsTheLinesRow`
  failed three runs of three when the router took the call's work at the handler's answer (the work's row first) and passes now.
  No handler does that today. `VerbCall` is a class, one per line, so no copy of it holds work its dispatcher never takes.
  `WorkALaneHandlerHandsOverThroughItsCallFollowsTheLinesRowOnEveryLaneDispatcher` runs such a line from the wire, from a binding
  and as a member's air line, each with a start its handler hands over through the call while it answers and one handed over after
  the answer, at the last moment before the dispatcher takes the call (in the row's hold; on an air line, which has no hold, as its
  row is written): both follow the row, in that order. With the binding's or the air line's dispatcher not taking the call (its
  line's own held work begun in place of `TakeWork()`) those legs lose the call's work; with `HoldsWork` blind to the call the row's
  hold is told the wire's and the binding's lines hold none; with the router's old take every leg puts the late start before the
  row or before the earlier one. Each leg named failed with its order put back (a local edit, not kept: one run for each dropped
  part, three of three for the old take), and all three legs pass three runs of three.
  These failed three runs of three with the order before them put back (a local edit, not kept) and pass now, each with the line's
  row held until the work's first row is in: `VerbRowTests.AScansEndIsJournalledAfterTheRowOfTheStartThatBeganIt` (a scan backend
  whose scan has ended when it answers), `AnOptimiseJobThatCannotRunIsJournalledAfterTheRowOfTheVerbThatQueuedIt` (a margin of free
  disk no disk holds: the job fails at its first step, before any worker starts) and
  `ALearnsRowIsJournalledAfterTheRowOfTheBindLearnThatArmedIt` (the control moves just before the row is written: the binding is
  made then, its row after); `BackupTests.AFleetFetchsRowsFollowTheRowOfTheVerbThatBeganThem` and
  `AHandBacksTakeoverIsJournalledAfterTheRowOfTheMirrorLineThatAskedForIt` (the takeover's `SYNC LEAD` and its own row);
  `ResolveTests.AReSolvesBlendIsJournalledAfterTheRowOfTheResolveThatSolvedIt` (the blend a `CALIBRATION RESOLVE` solves again, its
  lane part through `ForLine`). `LINK STAGEWATCH`, and `SYNC LEAD|FOLLOW` on a node without the sync part, take the link test's
  path (with the sync part, which the exe composes, `SYNC LEAD|FOLLOW` await their change inside the handler and say it in their
  own row; the leader's feed a follow then reads is open, below); `CALIBRATION ACCEPT|FALLBACK`
  solve the blend in their line's own turn on the lane, as `BLEND SOLVE` does; the scan runner's own row (a camera latency below
  zero, journalled by its run, which begins behind the row) has no forcing test. The 250-file tests, the node's own and the fleet's
  (`BackupTests.AFetchOfMoreFilesThanTheJournalHoldsWithTheFleetsPartLeavesTheNodesOwnRows`), read the fetch's end row as the last.
  The runs first reported as three of three kept a log of one run, cut off at its last test, for the first twelve forcing tests
  above and none for the six after them. Run again at b93f06ff with every one of those orders put back at once (each start begun
  at once where it is handed over, the seams kept) and the link change's too, the eighteen forcing tests and
  `ALinksRowComesBeforeTheRowThatSaysHowTheChangeEndedWhenItEndsAtOnce` failed three runs of three, each with the work's row ahead
  of the line's (the mirrored show's pull and the hand-back's takeover before their `MIRROR` rows), and all nineteen passed three
  runs of three as committed.
- Open: a part that sees a verb's change on a turn of its own journals what it sees then, which can be before the verb's own row,
  since the dispatcher writes a lane verb's row once the lane's turn is over, on another thread. A lane tick that runs first (a
  timecode chase's first step, a blind commit landing at its instant, the sound input the tick opens) and a part on a thread of its
  own (the video I/O hub's word of a reconnected input's first frame, the sync node's rows of a leader's feed after `SYNC FOLLOW`, a
  backup's watch and its mirror link's own lines after `FLEET BACKUP`, a Stagewatch operator's word on the link after `LINK
  STAGEWATCH`, a projector link set up again when an edit moved the project, the optimise service's automatic queue when an edit
  lands a hashed item, the render host's frame lock falling out after `SYNC APPLY`) can
  each write first. None is measured and no test covers them. Writing a lane verb's row in the lane's own turn would order the ticks
  behind it; the other parts would need to hold a line's rows until its row.
- Done: a long-poll counts its limit on the web port's clock (`HttpHostOptions.Time`, the system's in a node), so
  `HttpHostTests.TheLongPollWaitsForTheNextChangeAndGivesUpAtItsLimit` moves that clock by hand and no longer races its own pace.
  What was seen: its one failure on the Windows job (run 417, job 119488722915, wp3-installer e03befea, which touches neither
  `src/PlayMap.Net` nor its tests; the test passed there in run 418 and on Linux in both) was "Assert.False() Failure, Expected:
  False, Actual: True" at line 163, `Assert.False(waiting.IsCompleted)` after `await Task.Delay(150)` against a 600 ms
  `LongPollMax`, then line 170 (the method's end, where the host is disposed), in 756 ms, 7 s into a 14 s Net run of 194 tests.
  That is all the log gives: it does not say whether the poll had answered or faulted, or when. Read against the code, the handler
  answers a `since` poll only with a newer STATE or, once the limit has passed since it took the request, the one it holds. It
  takes the change signal's next task before it reads STATE, so a change between the two ends the wait; a wake that brings
  nothing newer, or a timer that fires early, waits on for what is left; the signal swaps its task before completing the old one,
  so no waiter holds a task no later change completes; its clock is the process's own monotonic one. Nothing there ends a poll
  early, and the tests below hold it. So the poll could have answered before the check only if the check ran 600 ms or more
  after the handler took the request, over 450 ms after its 150 ms delay was due. On Linux, where the host's start completes at
  once, the check runs on a thread xunit starts for it when the delay's timer fires (the test's first await that does not
  complete at once resumes through xunit's context, which runs it on a long-running thread of its own); the poll's limit, its
  answer and the client's read of it run on the thread pool. The log does not tell a late check from a request that faulted
  inside the 150 ms: either fails at line 163 with these words and frames. Nor does the 756 ms, which ends at the check and holds
  the host's start and stop beside the test's own waits: it fits a late check only if start and stop took about 150 ms or less
  together on the runner, and a faulted request whenever they took up to about 0.6 s. The log measures neither (it times no
  passing Net test). On Linux they have taken from about 20 ms (a warm run inside the Net suite) to about 0.4 s (a host's first
  start in a test run, at a load of 5 to 9 on four cores), and a runner loaded enough to hold the check that long could slow them
  too. Consistent with the check's thread running late on the loaded runner, not proven, and a request that faulted is not ruled
  out. This reading replaces a step in 300b36ad's message, which brought the fix: that message read the 756 ms on Linux's start
  and stop, and so put the check about 0.7 s in.
  Forced on Linux, the test unchanged: with every new thread's start held 700 ms (strace's delay injection on `clone`) under the
  default algorithm, it failed at line 163 with the same words and the same second frame in 3 of 15 runs and at line 165 in 4
  (the poll had answered seq 1 at its limit just after the check passed and before the publish: the same race a step later),
  and passed 8; a copy of its steps traced under the same hold saw the handler give up 605 ms after it began to wait and the
  client hold that answer 538 ms before the check ran, on xunit's thread. With xunit's aggressive algorithm on one thread and a
  test beside it that holds that thread 900 ms at a time, it failed at line 163 with the same words in 6 of 6 runs (holds of
  700 ms did not: the request reached the handler about 120 ms after it was sent, so the check still came first). Those runs show
  that a held thread makes the unchanged test fail this way, not that one did on the runner: under the holds a run took seconds.
  Now the test asks with a `since` older than STATE (answered at once, no wait made), then with STATE's own seq: it holds that
  the poll waits on the clock (`ManualTime.Made` and `Waiting`), that a wake with nothing newer (`FakeEndpoint.Touch`) leaves it
  waiting, that the next change answers it, and, with nothing newer, that it answers the one it holds when the clock has moved
  the limit since it took the request, a wake on the way counting toward the limit, and not a tick before. It passed 6 of 6 runs
  under each hold above. Two local mutations of the handler, not kept, fail it: a wake that restarts the limit (at its last
  answer) and a wake that answers whatever it holds (at the first wake).
  A wake that brought nothing newer with less than a millisecond of the limit left did not wait out that part: the runtime's timed
  wait counts whole milliseconds, dropping a part of one, and ends at once on less than one, so the handler threw, caught and read
  STATE again on its pool thread until the limit had passed (under a millisecond on the system's clock; without end on a clock the
  test moves, its first wait's timer still standing, as the loop ran inside that wait's completion). It never answered early, so
  it is not this failure's cause. `ChangeSignal.WaitAsync` now waits a part of a millisecond as a whole one, so its wait is never
  shorter than asked; `ALongPollWithUnderAMillisecondOfItsLimitLeftWaitsThatOutOnTheClock` (no second wait was made: "1 waits
  made, 1 standing") and `AWaitForAChangeEndsNoSoonerThanItsTimeThoughThatIsNotWholeMilliseconds` (a 0.5 ms wait had ended at its
  call) failed before it and pass with it. `OnTheSystemClockALongPollWithNothingNewerAnswersNoSoonerThanItsLimit` runs a poll on
  the clock a node counts on (`HttpHostOptions.Time` unset, `TimeProvider.System`), with a 50 ms limit, and reads only that it
  answered no sooner than that after it was asked, which no pace of the threads can break. A poll the web port's own stop cut
  (the host's dispose cancels it before Kestrel stops) left its handler without a word, so its client had a 200 with an empty body,
  no STATE in it; it is answered 503 with the reason now, and a poll its client gave up on is answered nothing
  (`ALongPollTheWebPortsStopCutsIsAnsweredThatItStopsNotWithAnEmptyState`: `(OK, null)` before, `ServiceUnavailable` and JSON
  after). The hand-moved clock is one file the Engine, App and Net suites share (`tests/Shared/ManualTime.cs`) instead of three
  copies.
  The same race, the test's own pace against a short real limit, was in three more Net tests and is gone from them, the first two
  not forced: `AFrameMayOvertakeTheReceiptOfTheCommandThatMovedIt` made the frame come first by holding the line's answer 300 ms
  of real time, so a sender that woke later than that let the receipt come first; the answer is now held until the test has the
  frame (`FakeEndpoint.HoldReplyUntil`). `AnchorFeedLineTests` waited 100 and 200 ms of real time for receipts the test hands in
  its next statements, so a test thread held that long read them silent (the one-deadline test's one failure beside ten busy loops,
  open below, fits that); their waits now run on a manual clock (`SendAirAsync`'s
  `time`) moved once the receipts are in, and the one-deadline test holds that twenty members make one timer and end at its one
  move instead of reading 1.5 s of real time. `StagewatchLinkTests.AStuckBeatShowsAQuestionMarkAndARedirectIsRaised` read the
  countdown's words 1.1 s of real time after the frame, and "12:29" holds only from 1 s to 2 s after it, so a test thread resumed
  0.9 s late read "12:28". It failed so here at line 171 (`Expected: "12:29"`, `Actual: "12:28"`) in 2 of 9 full Net runs at a
  load of about 7 to 9 on four cores, and in 5 of 5 runs with its process stopped 2.5 s and run 0.3 s in turn; the link now counts
  on a `ManualClock` the test moves 1.1 s, and the test passed 6 of 6 under the same stops. `LinkTests.ThePatternsLinkPairsTracksTheClipAndFollowsTheBlackout`
  read the link's counted clip 300 ms of real time after its first frame and asked for 62250 to 64000 ms, then 10000 to 11000 ms
  after a new seq landed, so a test thread held 1.7 s at the first read, or 1 s at the second, failed it, and one held past the
  link's 3 s `VideoStaleAfter` read no clip at all. With its process stopped 2.5 s and run 0.3 s in turn it failed 3 of 3 at its
  first read (twice `link.Video` null, once `Actual: 64572.55`). The link counts its clip and the desk's silence on a
  `ManualClock` the test moves now (the `PatternsLink` constructor's clock and `PatternsLinkOptions.Clock`): 62000 ms at the first
  frame, 62300 after a 300 ms move, the same 62300 after a frame 120 ms behind it, 10000 at the new seq; it passed 6 of 6 under
  the same stops. `HelloTests.TwoNodesHearEachOtherAndAgeOutOnTheClock`
  gave the hellos its stopped node had already sent 150 ms of real time to land before it moved the peer table's clock, so a
  listener held longer would take one in after the move as a fresh hello and the sweep would read the peer live, not stale. It now
  waits until the listener has counted every hello that node sent (`HelloService.Heard` at least the peer's `Sent`), and `Heard`
  counts a hello once the peer table has taken it in and told its listeners, where it had counted it before the table saw it
  (`AHelloIsCountedHeardOnlyOnceThePeerTableHasTakenItIn` read `(1, 1)` with the table's listener held before the change, `(1, 0)`
  after). The old wait was not seen failing; every receive held 250 ms did not make it fail, as the stopped node had sent a
  single hello by then.
  On a node's own clock (`TimeProvider.System`) the fix changes three things a client or a reader sees. Every wait for a change,
  the long-poll's and the WebSocket sender's, is whole milliseconds rounded up, so a poll with nothing newer ends its wait up to a
  millisecond later than it did and never spins through the last part of one; the sender's waits are its `BeatEvery` (2 s in a
  node) or 1 s, whole milliseconds, so its beats are as they were. A poll the web port's own stop cuts is answered 503, not an
  empty 200. `HelloService.Heard`, which only tests read, counts a hello after the peer table has taken it in.
- Done: the stage's automatic blend counts its quiet time on the clock its options give (`StageResourceOptions.Time`; the render
  host keeps the system's), and its tests move that clock.
  `StageResourcesTests.TheAutomaticBlendWaitsForAQuietStageAndKeepsItsLastGoodMaps` read the tables for no blend just after its
  first settle, and for the last good map just after its second, while the blender counted its 150 ms of real time from the
  builder's signal on threads of its own, so a solve could reach those tables in two ways: the test's next step running later than
  the quiet time and a solve, or the builder running late between its signal to the blender and the tables it then builds, whose
  last assembly takes in whatever the blender has solved by then. It failed so on the Windows job (run 425, at fix-nodehost-win
  39caa04c, which does not touch the stage) at its line 75 (`Assert.Null()`, `BlendMap { OutputId = op_left, Width = 480,
  Height = 270 … }`), consistent with either on the loaded runner, not proven, and its words do not tell the two apart. Each,
  forced, failed the unchanged test 3 of 3 at that line with those words: the test's own continuations held 3 s each (a context of
  one thread that runs what is posted to it no sooner than 3 s later, the stage's threads free; held 0 s it passed 3 of 3), and the
  builder held 5 s just after its signal to the blender (the test's continuations free).
  `ABlendTheVerbSolvedIsTakenAsItIsWithoutSolvingAgain`'s count of no solves held only while the test outran its 30 s quiet time,
  and held 31 s it failed 3 of 3 at its line 107 (`Expected: 0`, `Actual: 1`). The first test now moves the clock once the blender
  waits on it, a tick short of the quiet time (the wait stands, nothing is solved) and then the last tick (the wait ends); it passed
  3 of 3 under each hold above, and fails 2 of 2, timed out waiting for the blender's wait, against a blender that counts on the
  system's clock. The second moves the clock through its quiet time once the offered blend is in use and, when the blender has
  ended that pass (`StageResources.BlendPasses`, counted once what a quiet time led to is done), asks for no solve and the offered
  map still up: the blender's taking inputs already solved or offered as solved was not run by the test before, whose quiet time
  never ran out. With that check taken out of the blender it fails 3 of 3 at its line 134 (`Expected: 0`, `Actual: 1`), where the
  test before the change and a form of it that never moved its clock passed 3 of 3; it passed 3 of 3 with its continuations held
  31 s and 3 of 3 with the builder held 5 s.
- Done, off the open list: `PanicTests.RewindCuesTheItemAtItsInPointAtTheFadesEnd` reads the panic's journal row once a tick of the
  lane has seen the fade's end (`ShowRig.Ticked`: the show's tick instant is written after its panic steps have run), not at its
  first sight of the cue. `PANIC REWIND` cues its item through `PlaybackLanes.Cue`, which publishes the lane as Cued and runs its
  listeners before `RunStep` journals the row ("panic … cued A"), so a reader that saw Cued could read the journal without it; the
  row says the cue happened, so it is written after it. Holding the lane 300 ms in a last listener of the playback once it shows the
  cue failed the unchanged test 3 of 3 at its line 102 (the journal holding only the two verb rows); the test now asserts Cued after
  that tick, not at some point, and passed 3 of 3 under the same hold (and with it 3 s). Its failures, in one Engine run of
  int-tests4's gate and once in a loaded Linux gate whose message was lost, are consistent with that order, not proven. The same
  read was in `ViewVerbTests.AViewNotRenewedForFifteenSecondsIsHiddenAndItsRingLetGo`, which read the expiry's journal row the
  moment the view's ring file was gone: the views delete it and run their listeners before the lane's tick journals the row. A
  300 ms hold there failed it 3 of 3 at its line 213; it now takes a lane turn after the file goes (the tick is a lane item, so a
  later one runs after it), and passed 3 of 3 under the hold.
- Done: `ProjectorViewTests.TheProjectorViewIsTheOutputsPictureBeforeItsTrimAndBlackAround` reads the output, and shows the view,
  only once the stage's tables for the project are published with every mesh tried (`StageResources.WhenSettledAsync`, as
  `RenderHostTests` and `FxHostTests` wait). The wall's mesh and the output's lens lookup are built on the stage builder's own
  thread, which the render thread's first frame wakes and never waits for, so a picture drawn before the tables land lights nothing;
  the test read the output two frames after the host started, which on a loaded machine can come before them. Holding the builder
  1.5 s at its first wake failed the unchanged test 3 of 3 at its line 61 (`middle (0, 0, 0)`: the output and the view both black),
  and holding it until the output's first read failed it 2 of 2, once at its line 55 (`Actual: 68448` pixels more than one code off,
  worst 192 codes: the view drawn with the wall, the output without) and once at line 61; with the wait it passed 3 of 3 held 1.5 s
  and 1 of 1 held 3 s, every read made with the settled tables in use. Its one failure in a loaded Linux gate (its message lost) is
  consistent with that race, not proven.
- Done: `ThreadTimeTests.AThreadsTimeCountsItsWorkNotItsWait` asks the thread's measure for half of the time its spins ran, not half
  of their stopwatch span. A spin bounded by the stopwatch holds every turn the machine gives other threads and every stop of the
  process, which a thread's CPU clock rightly leaves out, so a thread given under half a processor read under half its span: in a
  loaded Linux gate (load 29 to 32 on four cores) "the 125 ms spin: spun 127.56 ms of the stopwatch, counted 61.49 ms", and once
  more in three reruns there, consistent with that, not proven. With its test host stopped 15 ms in every 25 the unchanged test
  failed 3 of 3 at its first 10 ms (counted 0.93 to 5.77 ms of 16.12 to 20.83 ms; its 125 ms spins counted 43.71 to 48.80 ms), and
  pinned to one processor beside one busy loop 3 of 3 (its 125 ms spins counted 43.98 to 52.52 ms of 127.96 to 130.00 ms). A spin
  now runs until it has run its span, summed from the stopwatch's steps between its reads under 20 µs (a longer step is time it was
  kept from running), within 10 s, and the lower bound is half of that; the upper bound stays 1.1 times the stopwatch span, which a
  stall only lengthens (on Windows a tick wider: clock interrupts come a tick apart). Under the same stops and pin it passed 6 of 6
  ("spun 319.57 ms, ran 125.00 ms, counted 130.16 ms"), and a measure that counts two fifths of the CPU clock fails it 2 of 2 ("the
  first 10 ms: ran 10.00 ms of 11.15 ms of the stopwatch, counted 4.46 ms").
- Done, its cause not found: the survey import tests' ready checks fail with the import's own words and the test host's heap against
  its limit (`SurveyImportTests.AssertReady`; `SurveyJobViewTests.AnImportThatIsNotReadyFailsWithItsWordsAndTheHeap`).
  `SurveyImportPerfTests.TheImportNeverHoldsTheLaneMoreThanTenMillisecondsInASlice` failed once in a loaded Linux gate (load up to
  about 23) and once earlier under the full suite; the gate keeps only a test's [FAIL] line, so which assertion failed is not known.
  Its slice check reads the lane thread's CPU clock on Linux, which a preemption or a stop does not move: with the test host stopped
  10 ms in every 13 for the whole run it passed (the longest slice 1.88 ms of the lane thread's time, 25.79 ms by the stopwatch).
  Its ready check fails when the import is refused for memory: under the gate's 1.5 GB heap limit (`DOTNET_GCHeapHardLimit`) the
  2 M-triangle import needs some 0.75 to 1 GB beside what the host holds, and with 800 MB held live in the test host by a startup
  hook the unchanged test failed 2 of 2 at its line 485 with no reason (`Expected: "ready"`, `Actual: "failed"`), as the full-suite
  failure kept from 2026-10-19 reads (600 MB held, it passes); it now fails 2 of 2 with "the import … is failed, not ready: North
  front was not imported: the file is too large for this machine's memory — thin or split it first; the managed heap 1456 MB
  allocated now, 1456 MB and 1494 MB committed at its last collection, of the 1536 MB this process may use" (what is allocated is
  read at the check, the heap's size and commit as the last collection left them). A full Engine run here had 31 MB live when the
  test began, so what would hold some 0.7 GB in the gate's host is not found, and its failure stays watched (below). `ThreadTime`'s
  summary says what its reads count: never a stop the thread waited out (another thread's collection, a page read in from disk), but
  a collection the thread runs itself and the kernel's work on its own page faults, which a slice's 10 ms therefore holds.
- Done: every lock the air's threads take beside another thread frame by frame makes its wait event as it is made, and each of
  those threads has its own wait record before its first frame, so no first wait allocates on a show path. A `Lock` makes its wait
  event (an `AutoResetEvent` and its `SafeWaitHandle`, 56 bytes, or 280 when a collection has dropped the runtime's cache of the
  handle's type) on the first thread that has to wait for it, and a thread makes its wait record (160 bytes on Linux) on its own
  first wait. The render host's gates were made bare, so the frame that first met a reader holding one paid for it, at whatever
  frame that came. Two gates every frame takes inside its counted span are read from other threads: the frame-time gate, under which
  `Stats` and the present view copied and sorted the frame-time rings, and the health gate, under which `Health`, `Present` and
  `Machine` build their lists for the fleet sampler and STATE while each frame writes every output's numbers.
  `DeviceLockHostTests.TheLoopDrawsInsideTheDeviceLockAndNeverWaitsPastItsBound`' one Windows failure at its line 234 (main
  2724ccd1, run 427, job 119670930217: `Expected: 212744`, `Actual: 213024`, 280 bytes on the warm frame path across its 100 ms
  hold and 30 frames; the same commit passed in runs 424 and 430 and on Linux) is consistent with either, not proven: the hold's
  sharer reads `Stats` as it starts and ends, STATE reads the health gate meanwhile, and a reader preempted inside either makes the
  frame's write its first wait. On Linux a scratch build that kept the window's sharer read inside the frame-time gate for 20 ms
  failed the unchanged test at that line by exactly 280 bytes in four runs of four, and a dump of the render thread stopped just
  after that write held the event, its handle and the two cache objects (24 + 32 + 168 + 56 bytes); the device lock's own timed-out
  takes allocate nothing after its first.
  Core's `LockWaits` (moved from Media, whose decode threads' queue, pool and counters already used it) prepares, as each is made:
  the render host's five gates (frame times, health, frame waiters, views, draft views), the frame lock host's, the sources' busy
  gate and lease pool's, the device lock, the upload arena's ranges and the GL arena's own lock, the sting channel every frame reads
  its sting from, the LED frame pool and the LED sender's gate, a sound output's gate and the process-wide OpenAL context gate, a
  capture input's lock, frame pool, lease pool and counters, a still's lock and lease pool, a live input's lease pool, a sender's
  offer and stats gates, a HAP clip's packet ring and arena gate and the shared HAP workers' job ring, the composed platform's
  record of every deadline wait's lateness and of the claims (`RecordedPlatform`, on every platform), and on Windows the platform's
  own lateness window. A thread that claims its role (render, decode, sound, LED, control) makes its wait record with the claim
  (`ThreadClaims.Claim`); HAP's read and decode threads, an image sequence's and a capture input's make theirs as they start, and a
  send worker's first act is a wait. `Stats` and the present view hold the frame-time gate only for the copy and sort on their own
  stack. Preparing waits, where the lock is made, for one timed take of each lock (a millisecond, up to a timer tick on Windows): off
  the frame for every lock but the GL upload arena's two, which the render thread makes with the context's first frame with an
  engine (and again after a lost context), never on a warm frame.
  `RenderHostLockTests.AReaderHoldingTheFrameGateAcrossAFrameCostsTheFramePathNothing` takes that gate between two frames and holds
  it until the next frame waits on it: against the old host it failed six runs of six by 280 bytes (`Expected: 213360`, `Actual:
  213640`). `AWriterHoldingTheStingChannelAcrossAFrameCostsTheFramePathNothing` does the same with the sting channel, which the frame
  reaches as it composes, once its sources have begun it: against the old channel it failed three runs of three by 280 bytes
  (`Expected: 213872`, `Actual: 214152`). `EveryLockTheRenderThreadTakesBesideOtherThreadsHasItsWaitEventBeforeItsFirstFrame` reads
  each such lock's first wait, the sting channel's among them, through `tests/Shared/LockWaitProbe.cs` (a prepared waiter thread,
  the lock held by the test): nine runs of nine failed against the old host, 280 bytes on six to eight of its eight locks, and one
  run of three against the old channel; a lock the render thread takes every frame can read 0 on old code, as the render thread can
  be the one that waits first during the probe's hold. `LockWaitsTests` (the device lock, its first timed-out take behind a sharer,
  the arena's ranges, the LED pool, the sting channel), `LedSenderTests`, Media's `PerformanceTests` (a sound output; the capture
  input's, still's, live input's and HAP locks, 280 bytes on each of ten), `SendSinkTests.ASendersLocksAreMadeWithTheirWaitEvents`,
  `DeadlineThreadTests.TheLatenessRecordEveryDeadlineWaitWritesIsMadeWithItsWaitEvent` and `GlUploadArenaTests` failed three runs
  of three each against the old code at 280 bytes a lock; `LockWaitsTests.AClaimedThreadsFirstWaitOnAPreparedLockAllocatesNothing`
  failed three runs of three at 160 bytes, the thread's record; on Windows `LatenessTests` reads the lateness window (not run here).
  All pass now. Read and left: the stage resources', stage meshes' and timer view's locks, which the frame path does not take (the
  timer view's only as its poller starts); the runtime deadline timer's, which only its own thread takes; a preview sink's, which
  the render thread takes drawing a draft view between frames, outside the counted span; the GL share's and the dmabuf importer's
  books of import failures, which a frame writes only when an import has failed; the NVIDIA frame lock driver's, which only its
  once-a-second read of the board and its dispose take; and a live input's tally, set by the video hub's thread. The render thread can still wait a moment
  behind a reader holding the health gate or the frame lock host's: that wait allocates nothing.
- Done: the mirror test that moves the backup's clock before a new connection subscribes hears nothing on that connection meanwhile.
  `BackupMirrorLinkTests.AMirrorQuietBeforeItsNewConnectionIsSubscribedSaysItIsNotSubscribedAndIsOfferedTheLineThatJoinsItAnew`
  holds the new connection's reader on the primary's answer to its proof (`MirrorLink.PairingChanged`, which hands on the link's
  pairing moves) as well as its greeting before it subscribes, and moves the clock past the stale mark once. Holding the greeting
  alone left the reader free: the mirror link says HELLO, which makes it a STATE listener on the primary, and the primary pushes
  STATE to every listener 200 ms of real time after any change (`WireServerOptions.PushThrottle`): after the new connection's own
  HELLO, and after each move of the clock, which moves the primary's peer table and fleet monitor on the same hand-moved clock. The
  link drops those pushes but its reader counts each as heard (rightly: the primary spoke), and its beat looks every 250 ms of real
  time, so a move went stale only if a look fell between it and the next push. The test moved the clock at most twice, and when both
  moves were absorbed it read no stale move and line 172 compared against `FirstOrDefault`'s default, `(Connecting, null, null,
  null)`; the link had neither read Connecting nor dropped. That is the test's one Windows failure (branch fix-fetchrow-win
  d3df7fb5, run 431, job 119794922607, after 7 s, on a branch that touches neither the backup nor its links), whose actual is
  exactly that default: consistent with a push landing before the beat's look on the loaded runner, not proven. On Linux the
  unchanged test, its process stopped for 100 ms from 205 ms after the redial, failed at line 172 with that tuple in six runs of
  eight, and passed three of three with the same stop from 400 ms; a traced copy made while diagnosing it, not run again since, saw
  the pushes land 222 ms after the first move and 209 ms after the second, each before the beat's next look. The test now passes
  eight runs of eight under the 205 ms stop, four of four with it pinned to one CPU as well, and one each under stops of 150 ms from
  0, 40, 120, 250 and 300 ms; the class passes. It keeps every assertion, its wait for the stale move now for `Stale` alone. No
  product behaviour changes; that the mirror link and the anchor follower are STATE listeners that drop every STATE line is an
  efficiency question, open below.
- Done: a follower that takes its clock from its group's new leader (`BackupNode.RetargetAsync`) raises STATE's push once the epoch
  is the node's and writes the row of the follow after that, with `Persist`'s words when the settings file could not keep the
  epoch, as the fleet's other changes carry them; `PromoteTests` waits for that row before it reads it.
  `PromoteTests.AFollowerPromotedLeadsOnTheSameTimeLineAndTheOtherFollowsIt` waited for follower 2's STATE to show the new leader,
  a live feed, no hold and epoch 1, then read its journal once for "leads show now (epoch 1)". The follow publishes the epoch
  (which `STATE.sync.epoch` reads), then writes the settings file durably (read fresh, flushed, renamed into place), and only then
  writes the row, which says whether the epoch was kept: a reader can see the epoch while the file is still being written, and read
  the journal before the row. It failed so on the Windows job (run 439, job 120079075197, fix-win-batch2 4f38560e, which does not
  touch the fleet) at its line 113 (`Assert.Contains()`, `Not found: "leads show now (epoch 1)"`), every assertion before it
  passing, consistent with a slow settings write or the watch's thread held between the epoch and the row on the loaded runner, not
  proven: the log times neither. With the row held 1 s before it is written (the test unchanged, the hold in a copy of the journal)
  the unchanged test failed 5 of 5 at that line with those words, and passed 2 of 2 unheld; every settings write held 250 ms did not
  make it fail in 4 runs (the test's own steps then wait longer). The test now waits for the row, as `BackupTests` waits for the
  fence's, and keeps every assertion; it passed 3 of 3 under the same hold against the old product and against the new.
  The follow also dropped `Persist`'s words, so a follower whose settings file refused the write said nothing of it, and it raised
  no push, so STATE showed the old epoch until another fact moved (0.3 to 0.96 s in traces while the test read it every 20 ms).
  `AFollowerWhoseSettingsCannotKeepItsNewLeadersEpochSaysSoInTheRowOfItsFollow`, its settings refusing every write, asks the row for
  " — not kept for the next start (the node's settings could not be written: disk full)" and not ok, STATE read as the row is
  written for the new leader and epoch 1, a push raised between the epoch's move and the row, and the file still at epoch 0. It
  failed 3 of 3 on the words against the old product; with the words carried and no push, 2 of 5 on the push (in the other three
  another fact's push fell in that window; the watch now counts only the push of the row's own writer, below, and so fails every
  run without it); with both, it passed 3 of 3 under the hold and 3 of 3 without.
- Done: a step-down, a backup's kept epoch, a primary's role and a hand-back say when the settings file could not keep them, once
  STATE holds them. A leader that steps down to a member leading its group under a higher epoch (`StepDownAsync`) did as the follow
  above did: it dropped `Persist`'s words and raised no push; it now pushes STATE, then writes its row with the words, not ok when
  the epoch was not kept. A backup that takes the higher epoch its primary is heard to hold (`KeepPrimaryEpoch`), a node a backup
  joins becoming its primary with that backup (`OnMembersChanged`) and a node that handed its show back taking the epoch it was taken
  back under (the hand-back in `LookAsync`) dropped the words too, so a node whose file could not keep them would, after a restart,
  take over under an epoch that fences no one, go out without waiting to hear its backups, or be fenced by none of them, having said
  nothing. The first two now say so in a fault row and the hand-back in its own row, each after STATE moved and was pushed (the
  epoch's move raised none before). With the settings refusing every write,
  `ALeaderWhoseSettingsCannotKeepTheEpochItStepsDownUnderSaysSoInTheRowOfItsStepDown`,
  `ABackupWhoseSettingsCannotKeepItsPrimarysEpochSaysSo`, `APrimaryWhoseSettingsCannotKeepItsRoleSaysSo` and
  `ANodeWhoseSettingsCannotKeepTheEpochOfItsHandBackSaysSoInItsRow` ask each row for its words, not ok, STATE read as it is written
  for what it reports, a push raised before it, and the file as it was; against the product before this change each failed 2 of 2
  (the step-down's and the hand-back's rows without the words, no row at all for the other two), and with it each passed 3 of 3.
  Their watch (`RowWatch`, as the follow's above) counts only a push the row's own writer raised: the fact moves and its row is
  written on one thread with no wait between, and a push another thread raised in that span, for a fact of its own, let a missing
  push pass. Counting any push, the product built without the follow's, the step-down's, the kept epoch's and the hand-back's pushes
  failed their push assertions 3, 2, 2 and 1 of 3 runs; counting the writer's, each failed 3 of 3, and with the pushes each passed 3
  of 3.
- Done: `BackupNode.Persist` pushes STATE once the fleet's settings are the node's, before it answers, so every change of them writes
  its row, or answers its verb, beside a STATE that holds it (the follow's, the step-down's and the kept epoch's own pushes, above,
  are now that one). FLEET FENCE and the takeover wrote theirs before any push of the role and epoch they set: a new role's only push
  was the network air's (`MoveAir`), which moves before the settings are the node's so that STATE never names a role whose air has
  not moved, and STATE is cached on its revision, so a reader holding the fence's row, or the takeover's fault row for an epoch the
  file could not keep, could read the role and epoch from before (the fence's next push came after `LeadsHeardAsync` and a
  `SYNC FOLLOW`, the takeover's after its routes). `AFailoverWhoseSettingsCannotBeKeptOnEitherNodeSaysSoInEachRowOnceStateHoldsIt`,
  both nodes' files refusing every write, asks the backup's fault row and the old primary's fence row for their words, not ok, STATE
  read as each is written for the role, the node it names and epoch 1, a push by the row's writer before it, and each file as it was;
  against the product before this change it failed 3 of 3 at the takeover's push, and with it it passed 3 of 3.
- Done, not seen failing: a backup that hears its primary's epoch in the hello of its mirror and in the primary's HEALTH at once
  (`KeepPrimaryEpoch`, from the mirror's line and from the watch) takes it once and says once that its settings file could not keep
  it. The epoch was read outside the settings' lock and taken inside it, so both callers could pass the read and both write the fault
  row (before the fleet-words change above, only a second write of the same epoch). It is now read and taken in one step under the
  lock. `ABackupThatHearsItsPrimarysEpochOnItsMirrorAndInItsHealthSaysOnceThatItCannotKeepIt`, a backup restarted under epoch 2 whose
  primary holds 5, its file refusing every write, waits for the row and for its mirror to be identical (its hello read; the watch has
  read the primary's HEALTH many times by then) and asks for one row, STATE at epoch 5 and the file at 2. With the first caller past
  the read held until a second passed it (in a scratch copy) it failed 3 of 3 against the two steps, with two rows, and passed
  unheld; with one step it passed 3 of 3 under the same hold (the second caller waits on the lock, then finds the epoch taken).
- Done, not seen failing: `ClockSlewTests.AWaitingBlindCommitMovesWithTheStepSoItLandsNeitherEarlyNorLate` reads the landing's
  journal row once the lane's tick that landed the commit is over (`Ticked`, as `BlindTests` reads it), not at its first sight of
  the landed show. A commit lands on the lane's tick: the store publishes the show and runs its listeners, and then the row ("blind
  commit: 1 change landed (at) by Desk") says it landed, so it rightly follows; a reader that saw the show could read the journal
  before the row. With the row held 1 s before the journal took it (in a copy of the journal), the unchanged test failed 3 of 3 at
  its line 102 with the row not found, and passed unheld; it passed 3 of 3 under the hold now.
- Done, not seen failing: `MemberCommitTests.AMembersCommitWaitingForAGoLandsWithTheLeadersGoAndANextCommitWithItsEarlyNext` reads
  its landing row ("blind commit: 1 change landed (on go) by Desk") once the member's lane tick that landed the commit is over, for
  the reason above. Held 1 s before the journal took the row, the unchanged test failed 3 of 3 at its line 40, and passed unheld; it
  passed 3 of 3 under the hold now.
- Done, not seen failing: a follower whose leader goes quiet says it free-wheels in STATE (its words, pushed) before its row and its
  `sync.leader.lost` event, and that it follows again before the row that its leader is heard again (`SyncNode.WatchLeader`). It
  wrote the row and raised the event first, so `AnchorFeedTests.AFollowerWhoseLeaderDiesFreeWheelsAndSwitchesItsNextItemAtTheAnchoredInstant`,
  which waits for the row and then reads STATE's words, could read the follow's words: with the lane held 1 s just after the row,
  the unchanged test failed 3 of 3 at its line 107 (`"following FOH (0badc0de) for show — …"`), and passed unheld. The test now also
  reads STATE's words as the row is written; against the old order that failed 3 of 3 with no hold (the words were set after the
  row, on the same thread), and with the new order it passed 3 of 3 held and 3 of 3 unheld.
- Done, not seen failing: `AnchorFeedTests.ARestartedFollowerFollowsItsLeaderAgainRejoinsTheShowWhereItIsAndKeepsItsSwitch` waits
  for the rejoin's row ("… (kept from before the restart)") before it reads it. The rejoin (`SyncNode.RestoreAsync`) follows through
  the network host, which names the role STATE reads, starts its feed, and then writes the row; the role, the clock and the live
  feed the test waited for come first. Held 1 s before the journal took the row, the unchanged test failed 3 of 3 at its line 156,
  and passed unheld; it passed 3 of 3 under the hold now.
- Done, not seen failing: `BackupRestartTests.APrimaryWhoseBackupIsNotHeardGoesOutOnceItsClockHasWaitedForIt` waits for the row
  ("… did not hear its hot backup …") before it reads it. `BackupNode.Hear` moves the node's network air under the settings' lock
  (live, the LED sender's master, the sends reconciled, a push) and writes the row after the lock; the air and the LED, which the
  test waited for, come first. Held 1 s before the journal took the row, the unchanged test failed 3 of 3 at its line 128, and
  passed unheld; it passed 3 of 3 under the hold now.
- Done: `ScanEngineTests.AScanIsRefusedWithoutACameraAndCancelGivesTheOutputsBack` holds the simulated scan at its first pattern
  until its cancel is in. A simulated scan reads "scanning" only while its patterns render, the FAST plan's 34 back to back in one
  work item on a compute thread (`ScanRunner.CaptureSimulated`; 0.3 to 0.7 s here in Debug), and goes on to its decode, its solve
  and "done" with no wait; the test sampled the stage every 20 ms of `Task.Delay`, which needs the runtime's timer thread and then a
  pool thread, so a sampler not run in that window never saw the stage and read "decoding" to "done" until its 30 s ran out. It
  failed so on the Windows job (run 432, at fix-fetchrow-win ae9ca8d9, which does not touch the scan) at its line 420
  (`Assert.True() Failure`, after 30 s), consistent with that, not proven: the assertion names no stage. With the test host's
  ".NET Timer" thread alone stopped 5 s once the rig was built (the scan's threads running on; the whole scan ran in that time) the
  unchanged test failed 3 of 3 at that line. It now hears the stage on the scan's own thread (`Progressed`, raised once the step is
  stored) and holds the scan there until `SCAN CANCEL` is answered, every assertion kept; it passed 3 of 3 under the same stop
  (the scan held at its first pattern) and 3 of 3 without it.
- Done: the hot-backup tests' meeting (`BackupRig.MeetAsync`) hears each peer at the web port it serves, and moves the fleet's
  clock while a node lacks a peer's health and its fleet monitor waits to dial again. A fleet monitor whose subscription to a peer
  ends without a record (refused, cut, or answered by another machine under the peer's id) dials again once its backoff (0.5 s
  doubling to 8 s, spread by up to a fifth) has run out on the fleet's clock, and until then takes no newer hello of that peer, one
  at another port included (`FleetMonitor.Consider` returns while the peer's feed runs, its wait included); the rigs' nodes run
  the fleet on a `ManualTime` that no hot-backup test moves, so one such end left the peer unheard for good and the meeting's wait
  for its health ran out with "0badc0de has no health of 9f8e7d6c"; the meeting's first wait took any hello under the peer's id
  that named a web port. `BackupRenderTests.TheBackupPlaysTheSameVersionAndItsPictureIsTheSameBytesAtTheSameInstants` failed so
  on the Windows job (run 433, at fix-fetchrow-win ae9ca8d9, which does not touch the backup), from its line 141 after 22 s,
  consistent with that, not proven: no node log or monitor words survive in the job's output, so what ended the first subscription
  there is not known (a stray hello under the peer's id, which the rigs' shared ids and hello sockets allow, below, or a dial
  refused or cut). With a hello under the backup's id that names a closed web port sent to the test host's UDP ports in their first
  3 s (before the meeting), the unchanged test failed 3 of 3 with those words, as did, 3 of 3 against the meeting as it was, two
  new tests (`BackupRigTests`: the same stray hello sent in the process, and a first subscription that ends unheard). The monitor
  now counts the subscriptions waiting out their backoff (`FleetMonitor.Redialling`, each counted once its wait's timer stands) and
  says what it last said of a machine it keeps, heard or not (`WordsOf`); the meeting moves every node's fleet clock 50 ms at each
  20 ms look while the node lacks the peer's health and its monitor waits to dial any machine again (`FleetWait.UntilAsync`; no look
  moves it once the health is held or while that monitor waits to dial none, but a step moves every node's clock, so it also moves a
  dial another node has under way, whose connect timeout runs on that clock, and ages the records the nodes hold), and a meeting
  that fails names the hello's address and port, the peer's own port and the monitor's counts and words. The new tests passed 3 of
  3, the render test 3 of 3 with the stray hello, and the 54 Fleet tests all passed.
- Done: `FleetMonitorTests.APeerAppearsWhenItsHealthArrivesAndGoesStaleThenGoneOnTheMonitorsClock` moves A's fleet clock while A
  lacks B live and A's fleet monitor waits to dial again, through the hot-backup meeting's wait (`FleetWait.UntilAsync`). Its nodes
  run the fleet on a `ManualTime` the test did not move before B read live, so a first subscription to B that ended without a
  record (refused or cut) left A's monitor waiting out its backoff for good, and the 10 s wait for B live ran out at its line 52
  with only the journal in its message. With a hello under B's id (read from B's settings file as B started) naming a closed web
  port, sent to the test host's UDP ports for 0.4 s before the two met, the unchanged test failed 3 of 3 at that line after 11 s.
  The wait's steps are the monitor's sweep (250 ms): the sweep ages liveness every 250 ms from the clock's zero, so a record heard
  between two sweeps would be read stale or gone up to 250 ms after the test's advances cross 3 s and 6 s (with 50 ms steps the
  test failed 2 runs of 3 so, at its stale read); heard at a sweep's instant, as on the unmoved clock, it is read at them. Every
  assertion is kept: A's clock reads exactly what the wait moved it (zero when the first subscription is heard), and a wait that
  fails names what A's hello and monitor hold of B. Under the same stray hello it passed 3 of 3 (A's clock moved 8 s on a probed
  run), and 3 of 3 without it (0 s); the 54 Fleet tests all passed. The watched "peer not live" below is consistent with this, not
  proven: the failing runs kept only the journal, and in this rig, whose node ids are random, a stray hello under B's id is not the
  likely way in; a dial refused or cut is.
- Done: a fleet monitor's subscription that carries no record ends, and the same test's wait gives a dial under way its deadline.
  The test failed again on the Windows job (run 544, attempt 1, at a change of the scan alone) after 14 s: "A does not hear B live",
  B's hello live, one subscription running, not waiting to dial again and with no words. Three things stand so, each reproduced here:
  a dial never answered while nothing moves the monitor's clock (its 5 s deadline runs on it), a peer that upgrades and says
  nothing, and a host whose thread pool runs nothing for seconds (the unchanged wait gave that message after 12 looks in 16 s of
  its 10 s of wall clock, B's hub with no watcher).
  - The product's fault was the second: a connected subscription had no deadline on any clock, and the monitor never dials a peer
    whose subscription runs, so a peer that answered and said nothing was unheard until a restart. A subscription that reads no
    record for 12 s of the fleet's clock (`PeerLink.DropMs`, as every other link; counted from its connect, then from each record) is
    dropped and dialled again after the backoff. Two tests in `HealthFeedsTests` failed on the code before (125 s of that clock moved
    and no second dial) and pass. The count takes at most a second between two looks and none while a record is handed on: counted as
    a plain 12 s, a node stopped for 14 s dropped a peer whose records lay unread in 4 of 6 stops, and in none of 6 as it counts now.
  - The wait (`FleetWait.UntilAsync`) counts its patience in looks (500, of 20 ms), which a stalled pool does not spend, and moves the
    clock at a show's pace while the monitor dials a machine that is none of the test's (a stray hello's), so that dial meets its
    deadline: `BackupRigTests.NodesMeetThoughOnesFirstDialWentToAMachineThatNeverAnswers` fails without it. While one of the test's
    nodes dials another at the port it serves no clock moves, so a dial a live node never answers, which is what run 544 most likely
    met, still fails the wait (`ADialTheHealthyPeerNeverAnswersFailsTheWaitWhichNamesIt`). The message says where the subscription
    stands (`FleetMonitor.StandsOf`: dialling which address, connected with no record, hearing, waiting), which dials are under way
    between the nodes, and how many watchers the peer feeds.
  - What held run 544's subscription is not proven. Its scheduling probe shows the pool dispatching nothing for about 1.8 s and
    0.8 s inside the wait and some 4 s of collections; between those it dispatched at once for some 3 s in all, in pieces of 1.3 s
    and less, and still no record came. The test took 14.2 s, its wait 10 s of them, and a B with a feed open takes 5 s to stop, so
    the subscription most likely stood in its dial, never upgraded. What kept that dial is not known: a dial lost the same way fails
    the test again, its stage named.
  - Open: `HealthHub` counts its watchers under its lock and raises the count outside it, so one that joins as the last one leaves
    can have the publisher read 0 last and stop its clock (13 of 20 000 raced pairs). The fleet now dials again after 12 s of
    that; a `SUBSCRIBE HEALTH` line has no such deadline.
  - Found by the review and mended: one message with half a surrogate pair in a string (`"\ud800"`) threw out of `HealthJson.Parse`, and
    the monitor never dialled that peer again. The feed reads such a message as no record, and a subscription that ends on any fault is
    said, waited out and dialled again (`HealthFeedsTests`). `HealthJson.Parse` itself still throws on it; the feed is its only caller in
    `src/`. A hot-backup meeting that had to dial a node again returns what ended the first subscription, and says it when it fails.
  - Accepted: a node whose thread pool is behind by more than the 12 s, while it still runs, may drop a healthy peer (seen on Linux with
    12 800 queued items of 5 ms, the pool 15 s behind); it dials the peer again. Counting in the pool's own queue would cost every look a
    second hop for a node that has larger troubles by then.
- Done: `OptimiseJobTests.CancelStopsTheRunningJobAndLeavesNoPartialFile` holds its worker after the first frame
  (`OptimiseRig.HeldAtFirstFrame`), so its cancel lands mid-job. The job's partial file is on disk only while the clip encodes and
  until the service takes the end in (a few seconds here), and the test looked for it every 50 ms before it cancelled, so a test
  that looked only after that waited out its 4 minutes and failed. With the test's continuation 15 s late once the job had begun
  (a delay in a scratch copy) the unchanged test failed 3 of 3 ("the partial file never came", the version made); held, it passed
  3 of 3 under the same delay and 3 of 3 without it. No failure of it has been seen.
- Done: an optimise stop counts its grace on the clock its options give (`OptimiseOptions.Time`; a node keeps the system's), and
  `OptimiseWorkerEndTests.AStopKillsTheWorkerItAskedToEndNotTheOneThatTookAJobMeanwhile` moves that clock once it has seen the kill a
  job's arrival makes. Its stop waited 500 ms of real time before killing the worker it asked to end, while the test started a
  fresh worker (a process start, much slower on Windows) and asked for that arrival's kill alone; a start slower than the grace
  put the stop's kill first. With 700 ms between the stop and the fresh start (a delay in a scratch copy) the unchanged test
  failed 3 of 3 at its line 159 (both kills already in); it passed 3 of 3 under the same delay and 3 of 3 without it. No failure
  of it has been seen.
- Done: the line wire's STATE and PROJECT push throttle counts its 200 ms window on the clock the wire's options give
  (`WireServerOptions.Time`, through `TrailingThrottle`; a node's wire and its web port's line sessions keep the system's), and
  `WireServerTests.PushesAreThrottledLatestWinsAndNeverRepeated` moves that clock once the window stands. Its fifty changes had to
  fall inside two real-time windows, and the skip it counted was read 600 ms after the touches without waiting for the throttle
  that writes it. With the publishing loop held 250 ms twice (a delay in a scratch copy) the unchanged test failed 3 of 3 at its
  line 247 (three pushes); it now reads the one push the window makes, and waits for the skip, and passed 3 of 3 under the same
  delays and 3 of 3 without them. No failure of it has been seen.
- Done: `ClockSyncTests`' convergence waits for the leader's count of its answers (`ClockSyncResponder.Answered`) rather than reading
  it once the follower holds eight samples: the responder counts an answer once its send has returned, which can be after the
  follower has taken that answer in. With the count landing 300 ms after each send (a scratch copy of the responder) the unchanged
  tests failed 3 of 3 at its line 36; waiting, they passed 3 of 3 under it and 3 of 3 without it. No failure of them has been seen.
- Done: `HostNetworkTests.ThePatternsLinkDrivesTheBlackoutAndKeepsItsTokenOffEveryLine` runs its node on a clock the test holds
  (`HostRig`'s mono a `ManualClock`). The link trusts a running clip for 3 s of the node's clock after the desk's last STATE
  (`PatternsLinkOptions.VideoStaleAfter`, counted on the node's own clock) and the fake desk sends its STATE once, at connect, so a
  test that read STATE more than 3 s after that read no clip. With the test's read held 3.5 s once the link was live and paired (a
  delay in a scratch copy) the unchanged test failed 3 of 3 at its line 346; on the held clock it passed 3 of 3 under the same delay
  and 3 of 3 without it.
- Done: the Stagewatch approval desk's pull ends on its stop whatever the call it has in flight then ends on, and letting the desk
  go throws nothing. The sink's pull (`StagewatchProposalSink`) took a refused, reset or unreadable desk in only while its stop was
  not taken (`… && !ct.IsCancellationRequested`) and ended only on a cancel, so a failure raised once the stop was taken faulted the
  pull, and its dispose threw that failure at whoever let the desk go: the assistant's change of desk or its own dispose, and with
  them the operations services' dispose (`OpsServices`); the sink's client and stop were then never disposed, and a second dispose
  threw. The stop is taken with `CancelAsync`, which marks it at once and runs its callbacks on the pool after it returns; a
  request's client sees the stop only through the token it linked to it, one of those callbacks, and hands a failure raised before
  then on as itself (an `HttpRequestException`), not as a cancel. `StagewatchSinkTests.ADeskThatDoesNotAnswerLeavesTheProposalOnTheNodesOwnList`
  failed so on the Windows job (run 442, job 120200285298, at fix-win-batch4 b52c28f4, which touches neither the assistant nor the
  sink) after 2 s, its refused connect thrown from the sink's collect (its line 139) through the sink's, the assistant's, the
  operations services' and the rig's dispose to the test's `finally`, no assertion failed: consistent with the connect to the
  closed port the test names, refused only after about 2 s on Windows (at once on Linux), landing as the stop was taken, not proven.
  The exception shows only that the client handed the refusal on before the stop reached the request's token and that the pull's
  filter ran once the stop was marked: the refusal raised just after the stop was marked, or just before it with the stop marked
  before the filter ran. The held refusal below forces the first; the pull now ends quietly on either.
  With the sink's third collect held by a handler the test gives it and refused in a callback on the pull's stop, registered after
  the client linked the request's token so it runs before the stop reaches that token (a token's callbacks run newest first), the
  new `ARefusalThatLandsAsTheStopIsTakenEndsThePullAndIsNotThrownAtWhoeverLetsTheDeskGo` failed 6 of 6 against the sink as it was,
  with the Windows job's exception and its stack from the sink's collect to the test; and with a client that fails as no pull
  expects, `APullThatFailsAsNoPullExpectsEndsSaidAndIsNotThrownAtWhoeverLetsTheDeskGo` failed 3 of 3 (the pull faulted unsaid, and
  the dispose threw it). The pull now ends quietly on whatever it meets once the stop is taken; a refusal before the stop is said on
  the sink as before; a failure no pull expects ends the pull, said at once on the sink and in the journal and written with its
  trace to the engine's log (`AssistantServiceOptions.Log`, which the host's assistant part fills; with only its words kept, the
  same test's new log assertions failed 3 of 3); and the sink's dispose runs once and lets its client and stop go whatever it
  meets. The two new tests and the three before them, every assertion kept,
  passed 8 runs of 8. The unchanged test still cannot be made to fail on Linux on its own, where the refusal is immediate. A
  change of desk while the old desk's call was refused so (`AssistantService.UseApprovalDeskAsync`) threw the refusal at whoever
  changed the desk once the change was made, and skipped telling STATE; with the same held refusal,
  `AChangeOfDeskWhileTheOldDesksCallIsRefusedAsItsStopIsTakenCompletes` failed 3 of 3 against the sink as it was, the refusal thrown
  from the change, and passes now (5 runs of 5, with the sink's other tests): the new desk is the one read, the old names nothing new.
  A callback on the pull's stop that threw (its registrant's fault, which the stop's `CancelAsync` carries once every callback has
  run) still made the sink's dispose throw before it waited for the pull, letting the client go under a pull still running: with the
  old desk's collect held past its stop and a callback on the request's token throwing,
  `AChangeOfDeskWhoseOldStopMeetsAThrowingCallbackCompletesOnceTheOldPullHasEnded` failed 3 of 3 (the change thrown at once, with
  the callback's exception). The dispose now writes that fault with its trace to the engine's log and waits for the pull, and the
  test passes (5 runs of 5, with the sink's other tests and `OpsServicesTests`). The node as shipped does not switch the approval
  desk on (nothing outside the tests calls `UseApprovalDeskAsync` with a desk; round 2 §9, decision 7), so every path in this entry
  is reached from the tests today, and from a node once the desk is switched on.
- Done: the operations services an engine built without the host owns (`OpsServices.Attach`: the scan runner, projector control
  and the assistant, each with its attachment) are all let go when one of them fails to stop, and what failed is thrown once they
  are (itself when one part failed, together when several did). Their dispose stopped at the first part that threw and runs once,
  so the parts attached before it were never let go: with the approval desk's dispose throwing as above, the assistant's failure
  kept projector control and the scan runner, and the test rig (`OpsRig`) then skipped its engine's dispose, leaving the engine
  running in the test host. With a part that throws, `OpsServicesTests` failed 3 of 3 against the dispose as it was (only the
  failing part and the one after it went; several failures came out as the first alone); they passed 5 runs of 5, and the rig now lets
  its engine go whatever its services' dispose meets. A node's host lets each part go on its own (`EngineHost`'s quiet stop).
- Done: a fleet monitor's dial to a peer's health ends as the monitor's stop whatever it meets once the stop is taken. The dial
  (`HealthFeedClient`) took a refused or reset dial in only while the stop was not taken (`… && !ct.IsCancellationRequested`), so a
  failure raised once it was, before the stop reached the dial's own token (the stop is taken with `CancelAsync`, as the approval
  desk's above), came out of the dial as a `WebSocketException`, which the monitor (`FleetMonitor`) writes to the engine's log as a
  feed that faulted, with its trace, on a plain stop; on Windows a dial to a peer that went away is refused about 2 s late. With the
  peer resetting the dial in a callback on the stop registered after the dial linked its token, the new
  `HealthFeedsTests.ADialThePeerFailsAsTheStopIsTakenEndsAsTheStop` failed 3 of 3 against the dial as it was (the
  `WebSocketException` over the reset); it now ends as the stop's cancel, and a dial failed before the stop still ends with its
  words. It passed 5 runs of 5 with the fleet's Net tests. No failure of it has been seen.
- Done: a backup's pulls from its primary end as the node's stop whatever they meet once the stop is taken. A file's pull
  (`BackupNode.PullOneAsync`, behind the mirror's run of pulls and `MEDIA FETCH`) and the watch's second ask for the show's files
  took a refused, reset or cut-short pull in only while the stop was not taken (`… && !ct.IsCancellationRequested`), so a failure
  raised once it was, before the stop reached the request's own token (as the approval desk's above), came out as itself: the
  mirror's run of pulls faulted ("A backup task faulted." in the engine's log, with its trace) and the watch logged "The backup watch
  faulted." on a plain stop. With the primary resetting the pull's first ask in a callback on the stop registered after the client
  linked the request's token, the new `BackupPullTests.APullThePrimaryFailsAsTheStopIsTakenEndsAsTheStop` failed 3 of 3 against the
  pull as it was (the `HttpRequestException` over the reset); it now ends as the stop's cancel, and a pull failed before the stop
  still ends with its row's words. It passed 5 runs of 5, and the 28 backup tests passed. The watch's ask has the same two lines
  and is not forced: its token is the node's own stop, which no test reaches. No failure of either has been seen.
- Done: a node's own `MEDIA FETCH` ends as the node's stop whatever its pull meets once the stop is taken. Its chain
  (`NetworkHost.PullAllAsync`, and in it the ask for a peer's media list and a file's pull) took a refused, reset or unreadable peer
  in only while the stop was not taken (`… && !ct.IsCancellationRequested` on each), so a failure raised once it was, before the stop
  reached the request's own token (as the approval desk's above), faulted the fetch, which the host writes to the engine's log as "A
  network task faulted." with its trace, on a plain stop. With the peer resetting the ask for its list in a callback on the stop
  registered after the client linked the request's token, the new `HostFetchStopTests.AFetchThePeerFailsAsTheStopIsTakenEndsAsTheStop`
  failed 3 of 3 against the fetch as it was (the `HttpRequestException` over the reset); it now ends as the stop's cancel, as the
  stop's own cancelling always did (no row, the node going), and a fetch failed before the stop still ends with the file's row and
  its words. It passed 5 runs of 5, and `HostNetworkTests` passed. No failure of it has been seen.
- Open: whether a lane's failure raised once its stop is taken is the stop's, as the done entries above make it for the
  approval desk, the fleet monitor's health dial, a backup's pulls and a node's own `MEDIA FETCH`, is the owner's to make the house
  rule. Settled once, it decides the sites the sweep behind those fixes judged low and left as they are: the Patterns link's context
  loop (`PatternsLink.ContextAsync`, its line 279: a line's write that fails as the link's stop is taken passes
  `WireClient.WriteAsync`'s filter, its line 187, and the link's dispose takes in only a cancel), `MediaTransfer.ChunkAsync` (its
  line 330: an `ObjectDisposedException` when the puller is let go mid-pull), `HelloService.SayAsync` (its line 189: a send that
  fails as the stop is taken is logged as a hello that could not be made), `PhoneSession.OnTextAsync`'s catch (its line 591),
  `OptimiseService.RecordAsync` (its line 880: a failure other than the cancel as the node stops fails the job rather than leaving
  it to be queued again) and `BackupNode.MirrorProjectAsync`'s "could not pull" words during a stop. The same filter
  (`… && !ct.IsCancellationRequested`) also stands where the sweep named nothing: `WireClient.WriteAsync` (above; inside the link,
  the connection's own catches take its escape in), `StagewatchLink.PostContextAsync` (its line 515: the beat's catch takes its
  escape in, as it takes in `ApprovalsAsync`'s at its line 555), and the model store's download (`ModelStore`, its line 460) and
  `CuedCapture.PictureOrNullAsync` (its line 349), not read for where an escape goes.
- Done: a native double's build ends with its compiler, never with the compiler's pipes (`NativeBuild.Run`), and a hung test host's
  stacks reach the CI log. The OMT tests' attribute builds libvmx with clang++ while the suite is discovered (`OmtFactAttribute`,
  `VmxBuild.Ensure`; the fake NDI runtime's attribute the same way), and the build read the compiler's output to its end and then
  waited for its exit, neither bounded; the end of a pipe comes only once every process holding its write end has let go, and a
  process the compiler starts inherits it (on Windows clang++ links through Visual Studio's link.exe, whose helpers are known to
  linger on build machines), so one that held on stalled the whole test host in discovery, where blame has no test to name. The
  Engine test host on the Windows job stalled so (run 435, at main cf9699d8, which passed on Windows in run 434 and on Linux): "A total
  of 1 test files matched" and nothing more until blame's 5 minutes ran out, no test result and no sequence file; consistent with
  that, not proven: blame's dump was off and the runner's processes cannot be seen from here. With clang++ wrapped so a helper it
  starts holds its stdout and stderr, and a fresh temp folder, the unchanged Engine host failed 3 of 3 with run 435's lines word for
  word under a 1-minute blame limit (the library built, never moved into place); the dump of one such run, read with dotnet-dump,
  stood in `NativeBuild.Run`'s read under `OmtFactAttribute`'s constructor in xunit's discovery. A build now reads the compiler's
  words while it waits for the compiler alone, up to 3 minutes (then it and every process it started are stopped, with the words
  "did not finish … and was stopped"), reads the words for 5 s more, and says a failed build's exit code; it passed 3 of 3 under the
  same wrapper. `NativeBuildTests` runs a "compiler" whose helper holds its pipes until the test lets it go (`PipeHolder`): the
  unchanged build failed 3 of 3 ("the build was still waiting for the end of the compiler's pipes", after 60 s), the new one passed
  3 of 3, with a compiler stopped at its deadline and one that fails with its words. The probe of npm's global root that the phone
  tests' attributes run in discovery, the Net suite's node facts and the Engine suite's browser facts alike (`ToolProbe`, shared by
  both), read its tool's output to its end before its 30 s bound could apply (the Engine suite's with no bound at all, once per
  test); it now ends with the tool, asked once per suite (its test failed 3 of 3 against the old probe's logic, passed 3 of 3). With
  npm standing in for one whose helper holds its output 10 minutes and `PLAYMAP_E2E=1`, the Engine host with the old browser fact
  stalled in discovery 3 of 3 until a 1-minute blame limit stopped it ("The active test run was aborted"), and with the shared probe
  skipped its two browser tests in 8 s 3 of 3. CI now stops a hung test host with a
  mini dump the runtime writes (`--blame-hang-dump-type mini`; on Windows `VSTEST_DUMP_FORCENETDUMP`, since the collector's own
  Windows dumper writes thread information alone, which no managed stack walk reads), and on a failed job prints every managed
  thread's stack from each dump (dotnet-dump 10.0.750501, the package held to its SHA-256), so a stall before the first test is
  named as a test's is. Shown on Linux only: the Linux step's reading of a stalled discovery's dump stood in the build under the
  attribute's constructor. On Windows the dump through `VSTEST_DUMP_FORCENETDUMP`, the Windows stacks step and the Windows forms of
  `NativeBuildTests` and `ToolProbeTests` (a batch file whose helper is started with `start /b`, `ping.exe`) have not yet run (no
  Windows runner was at hand): the Windows job's next run is their first.
- Done: the phone scan rig's hub runs on a clock the test holds (`PhoneScanRig.PhoneTime`), the phone bridge test's scan waits for
  each answer on a held clock too, and the hub counts a hello's wait on its own clock, its words going before the socket is let go.
  A session ends "stopped sending: nothing for 10 s" when the node has read nothing from the phone for `QuietTimeout` on the hub's
  clock (`PhoneSession.ReceiveLoopAsync`), and the rig left that clock the system's while the fake phone in the same process pings
  every second of real time: a test host that ran neither the phone's ping nor the node's read of it for 10 s ended the session, and
  the scan's next cue failed. `PhoneBridgeTests.APhoneScanBridgesIntoTheModelAsItIsPlaced` failed so on the Windows job (run 436, at
  fix-nodehost-win f7d3645b, which does not touch the phone hub or the bridge) at its line 45 after 1 m 12 s, consistent with that,
  not proven. With the test host stopped 11 s mid-scan the unchanged test failed 4 of 5 with the same words at the same line, and
  passed 2 of 2 stopped 8 s; with the host stopped 2.6 s of every 2.75 s it failed 3 of 3 the second way the rig raced real time,
  "could not take locate frame N: it said nothing for 2 s" (the scan's `PatternTimeout`, `MaxRetakes` 2). Both clocks held, it
  passed 3 of 3 under each, and the 74 Engine tests of the phone, the folder camera and the camera resolve passed. The hello's wait (`HelloTimeout`) was a `CancelAfter` of real
  time, and a cancelled read aborts a web socket before any close can go, so a phone that said no hello never heard "no hello":
  with a 300 ms limit on the system's clock the unchanged hub closed nothing (status null) 3 of 3. The limit now runs on the hub's
  clock and, once it has run out, sends the close with its words while the read stands, letting the socket go 2 s later if the phone
  never answers (`PhoneHubOptions.Time`); the new Net tests (the held clock moved through the limit, and the system's clock) failed
  3 of 3 against the old hub and passed 3 of 3. The rig's invite test reads the invite's expiry against the hub's clock. No assertion
  of the old tests is changed; scans in the rig that keep the default real-time patience still count it so (`PhoneCameraTests`).
- Done: `GpuDeviceLockTests.ASharerWaitsForTheHolderAndABoundedTakeGivesUpWithinItsBound` lets the holder go only once the sharer's
  own wait is counted. It let go 100 ms after the sharer's thread said it had started, and its last count held from the bounded take
  before it alone (`TryEnter` counts a wait), so a sharer that reached its take after the holder had let go took the lock unopposed
  and the test passed without showing the sharer waited. With the sharer's thread 150 ms late to its take (a delay in a scratch
  copy) the unchanged test passed 3 of 3 with the lock's waits at 1, the bounded take's alone; it now waits for the sharer's wait to
  be counted, asserts the sharer took nothing while the holder held, and that the waits rose by exactly that one, and passed 3 of 3
  under the same delay. No failure of it has been seen.
- Done: `MediaTransferTests.TheBandwidthBucketHoldsItsRateAndCanBeLoweredAndLifted` asks that a bucket with no limit answer each of
  its hundred takes as it is asked (each take complete as it returns, none waiting in the bucket), not that the hundred fit in 200 ms
  of the stopwatch, which measured only the machine's pace around the loop. With the loop's thread stopped 250 ms half way (a delay
  in a scratch copy) the unchanged test failed 3 of 3 at its range; it passed 3 of 3 under it. The rate half is unchanged. No
  failure of it has been seen.
- Done: a PJLink search counts its window on the clock its socket is given (`PjLinkUdp`'s `time`; a node's is the system's), and
  `PjLinkDriverTests.ASearchFindsAClass2ProjectorOnLoopbackUdp` and `DeviceManagerTests.DiscoveryFindsAProjectorIdentifiesItAndSuggestsItsNativeDriver`
  move that clock through the window once the simulator's answer has been heard and the window's wait stands. The search collected
  answers for 400 ms of real time across two receive loops (the simulator's and its own), so an answer later than that was dropped.
  With the simulator's answer 500 ms late (a delay in a scratch copy) both unchanged tests failed 3 of 3 ("The collection was
  empty"); both passed 3 of 3 under it, and the 112 Devices tests passed. No failure of them has been seen.
- Done: the desk's toasts are aged on the session's clock (`DeskSession`'s `time`, which its throttle already ran on; the desk's is
  the system's), and `DeskLogicTests.ARefusalBecomesAToastInPlainWordsWithTheVerbThatCausedIt` moves it. A repeated refusal folds into
  the toast already up when the same words come within two seconds, which `Notify` read on the stopwatch, so a repeat the test sent
  more than 2 s after the first stacked a second toast. With the test's repeat 2.1 s late (a delay in a scratch copy) the unchanged
  test failed 3 of 3 ("The collection contained 2 items"); on the moved clock it passed 3 of 3 under the same delay, and now also
  shows a repeat past the two seconds stacking and a refusal's toast going at twice the window's age. No failure of it has been seen.
- Done: PROJECTOR SOLVE's lane tests (`ProjectorSolveLaneTests.ASolveHoldsTheLaneWithinFourTimesItsSlice` and its Perf twin) read how
  long the lane keeps a line waiting on the lane itself, from the line's post to its start (`LaneProbe`), not by the test's
  stopwatch around the whole round trip, which held the test's own continuation after the lane had answered. With that
  continuation 45 ms late each time (a delay in a scratch copy) both unchanged tests failed 3 of 3 (a median of 45.3 ms against 40
  and 10); read on the lane they passed 3 of 3 under the same delay, and the probe still reads the solve's slices (a median of about
  1 ms, a worst of 2 to 6 ms, here). A wait inside a slice and a stop of the lane thread are still in the reading. No failure of
  them has been seen.
- Done: the survey import's lane tests (`SurveyImportPerfTests.TwoMillionTrianglesInFifteenSecondsWithPingUnderFiftyMilliseconds` and
  the regular `SurveyImportTests.ATwoMillionTrianglePlyComesInAsOneEditWithinItsDeviationAndNeverHoldsTheLane`) read how long the
  lane takes to answer each SITE on the lane itself (`LaneProbe.AnsweredAsync`: how long an empty line posted just before SITE
  waited, and the lane's turn from that line's end to the start of one posted just behind SITE, the line before holding the lane until
  both are posted), not by the test's stopwatch around SITE's whole round trip, which held the test's own continuation. With that
  continuation 210 ms late once (a delay in a scratch copy) both unchanged tests failed 3 of 3 (a worst of 210.2 to 210.5 ms against
  the Debug build's 200 ms ceiling); read on the lane they passed 3 of 3 under the same delay (a worst of 1 to 10 ms). SITE's own turn
  is in the reading: with SITE held 300 ms on the lane (a scratch copy), a reading of the lane's wait before each SITE alone passed
  3 of 3 (a worst of 4.3 ms), and this one failed 3 of 3 (306 to 342 ms); with the test's thread stopped 210 ms between posting SITE
  and the line behind it once, and 210 ms after an answer once, it passed 3 of 3 (a worst of 5 to 20 ms). The
  regular test then failed once, at the end of a whole suite on a loaded machine (207.9 ms against 200). The large readings are the
  import's own garbage collections, which stop the whole process while the lane is idle; that the one failure was such a pause is
  inferred, its log does not record it. An answer now leaves a pause out where the lane's own part of it is 40 ms or less, and is
  judged whole where it is more; the limits are as they were. A hold can still pass with all but 40 ms of it under pauses and no
  more than 40 ms of work of its own. The pauses themselves (175 to 252 ms on a quiet machine, in a Debug test host) have not been
  measured in the engine.
- Done: `DeviceLockHostTests.TheLoopDrawsInsideTheDeviceLockAndNeverWaitsPastItsBound` holds the device until the loop has drawn its
  five frames inside the hold (`HoldUntilDrawn`, within the rig's patience), not for 400 ms of real time, and its decoder takes its
  brackets until the loop has drawn a frame among them, not for sixty brackets' few hundred milliseconds. Both asked a number of
  frames of a span of real time, so a render thread the machine left unrun for that span failed them. With the test host's render
  threads alone frozen 1.5 s (a cgroup freezer of their own) just before the hold the unchanged test failed 3 of 3 ("the loop drew 0
  frames while a sharer held the device for 400 ms"), and frozen as the hold began it failed 3 of 3 at the decoder's ("the loop drew
  nothing while a decoder took the device bracket by bracket"); it passed 3 of 3 under the first. The loop's take is still held to
  its bound, read on the render thread: the lock says how long its latest bounded take that gave up waited
  (`GpuDeviceLock.LastTimedOutWaitNs`, written before `TimedOut` counts it), the sharer reads it each time the count moves, and the
  shortest of the hold's takes must be within 80 ms (twenty times the 4 ms bound; a render thread left unrun only lengthens a wait,
  so the shortest is the bound's measure however the machine is paced). With the loop's take given 125 times its bound a hold
  that asks for its frames alone passed 3 of 3, and this one failed 3 of 3 (its shortest take 500.1 to 500.2 ms), as it did 3 of 3
  with `FrameBoundMs` itself 500; with the render threads frozen 1.5 s inside a take (the longest take read 1504 to 1505 ms, the
  hold 1.57 s) it passed 3 of 3, its shortest take 4.1 to 4.3 ms. No failure of it has been seen.
- Open: with the fleet's part, which the exe composes, `MEDIA FETCH` runs `BackupNode.FetchMedia`, which writes no `media.transfers`
  row (so the desk's Network drawer and PLAY show none of its pulls), says no failed try while it tries again (its words reach the
  journal only as a file's end), makes its own unlimited bandwidth bucket for each pull (`MirrorPuller`), so it is not throttled
  while a show plays, and checks only that a file is not here, so a second `MEDIA FETCH` of a file pulls it beside the first. Running
  the fleet's pulls through the node's own pull's rows, try rule, bucket and on-its-way check closes it.
- Open: a backup's own pulls journal with no bound. Each mirrored revision's pull of the show's media and their versions
  (`BackupNode.PullFilesAsync`, run once per revision) journals a row per file it pulls, a refused one for each the primary cannot
  serve. The pull of the files the show names beside its folder (`PullShowFilesAsync`) journals a refused row for each that does
  not land, every time the watch asks for them again: about every 2 s for a file the primary refuses (a show that names a file the
  primary does not hold, say), and, for files whose bodies fall silent, once a pass that waits the quiet for each such file and
  then the watch's 2 s (about every 12 s when one file is silent). The context's window is the journal's 20 recent rows
  (`ContextBuilder.RecentRows`), so at the watch's pace one refused show file fills it in about 40 s and pushes every other row
  out; the journal coalesces no rows. No flood test covers these rows (a fetch's are bounded by `FetchJournal`, with flood tests
  that read the context). A bound per pass, as a fetch's, with a flood test that reads the context, closes it.
- Open: a backup pulls the files the show names beside its folder inline in its 100 ms watch (`WatchAsync` → `RepullAsync` →
  `RepullShowFilesAsync` → `PullShowFilesAsync` → `MirrorPuller.ShowFileAsync`), and a repull of the show from the watch
  (`MIRROR PROJECT`, which pulls those files before it applies the show) runs in the same turn. So a primary whose show file falls
  silent holds the watch, and with it the fence of a node that took the show, the follow of a group's new leader and the mirror
  state's publish, up to the quiet (10 s) for each missing show file every time it asks for them again, and an answer whose headers
  never come for the client's 60 s. Pulling the show files off the watch's own turn, with a test of the watch's pace while a show
  file is silent, closes it.
- Open (efficiency, not measured as the cause of anything): a backup's mirror link (`MirrorLink`) and a follower's anchor link
  (`AnchorFollower`) say HELLO, which makes each a STATE listener on its primary or leader (`WireSession`'s HELLO), and each drops
  every STATE line it is sent: every change there (coalesced to one push per 200 ms, and at least one a second while anything
  plays; about 7.5 KB in the backup rig) crosses to every backup and follower, which reads and discards it. The pushes count as the
  peer speaking on those links, which is right. Saying `SUBSCRIBE OFF` before their own subscription (OFF also ends topics, so it
  goes first), or a HELLO that is no listener, closes it; either is a wire change with its catalogue row and papers.
- Open: a fleet monitor takes no newer hello of a peer while it waits out its backoff after a subscription ended
  (`FleetMonitor.Consider` returns while the peer's feed runs), so a peer heard again at another address, port or certificate is
  dialled up to about 9.6 s late; and the monitor's peers (`Peers()`, which STATE and the board read) leave out a machine never
  heard, so nothing a person reads says why a peer whose hello is heard has no health (`WordsOf` says it, to tests). Cutting the
  wait short when the dial changes, and a never-heard peer's words on the board, close it.
- Open: the hello shares the port it listens on with every other socket on the machine (SO_REUSEADDR, and SO_REUSEPORT on Linux)
  on the port a test asks the system for too (`HelloOptions.ListenPort` 0), so a test node's hello socket can take a port another
  live test node's hello socket holds (here, 71 of 2000 live binds to port 0 with those options, none without them; Windows not
  measured), and the hot-backup and sync rigs give their nodes the same constant ids (`BackupRig.PrimaryId` is
  `SyncRig.LeaderId`), so a rig's node can hear another rig's node under a peer's id. Sharing only the well-known port closes it;
  the hot-backup meeting now waits for the peer at the web port it serves, and names what it holds when it does not hear it.
- Open, not reproduced or not explained (none is changed to pass): `ClockSlewTests`' 3 h 12 min step (its 597.5 s matches
  `pl_local`'s clamped anchor, so the failure is probably read wrongly; not reproduced); the one `FanoutTests` failure in a gate
  run (its test and line were not recorded, so the runner's misread above is its most likely cause, not a proven one);
  `FleetMonitorTests`' 10 s wait for the peer to read live (the test now waits until the headline and the context match the record
  the monitor holds; the 10 s "peer not live" is consistent with A's monitor's first subscription to B ending unheard and its next
  dial waiting on A's fleet clock, which the test did not move before B read live, not proven; the wait now moves that clock while
  the monitor waits, and names what A holds of B, above); `OscServerTests.ASenderNotHeardForTenMinutesNoLongerCounts`' one
  Windows failure (consistent with the control tick's order fixed above, not proven; its wait now names what it saw);
  `BackupPreflightTests.TheBackupsFilesAndTheRoutesAreCheckedWithTheLineThatFixesThem`' one Windows read of the mirror as lost
  (consistent with the mirror link's real-time silence above — a stale spell, or its latch, both now on the node's clock or fixed
  — not proven: its `("red", "lost")` fits a dropped connection too; its reads now name what the backup saw);
  `LinkTests.ThePatternsLinkGoesStaleOnSilenceDropsAndRedialsAndQueuesNothingWhileDown`' two loaded Linux failures (one on
  fix-backup-preflight; one on fix-longpoll-win, its send at its line 231 then not answered ok once the link was live again, which
  of the link's refusals it was the assertion did not say; consistent with its polls racing the link's own stale-and-drop cycle in
  real time, which the test no longer counts on, not proven);
  `AnchorFeedLineTests.EveryMemberHasTheSameOneDeadlineHoweverManyThereAre`' one failure beside ten busy loops on Linux (twenty
  members silent where nineteen were due; consistent with its 100 ms real-time deadline passing before the test handed in its one
  member's answer after the send, not proven; its deadlines now run on a manual clock moved once the receipts are in, above);
  `HostNetworkTests.FetchPullsAFileByItsHashFromAPeerAndVerifiesIt`' one Windows wait for the pulled file (its cause not shown,
  above; its wait now names the transfer's stage); `HostNetworkTests.ThePatternsLinkDrivesTheBlackoutAndKeepsItsTokenOffEveryLine`'s
  wait for the link's first clip in STATE (one failure on the batch's baseline; consistent with the clip's 3 s of trust on the
  node's real clock running out before the test read it, not proven; the node now runs on a clock the test holds, above);
  `HttpHostTests.TheLongPollWaitsForTheNextChangeAndGivesUpAtItsLimit`' one Windows long-poll answered before its check
  (consistent with the check's thread running late, above, not proven, a request that faulted not ruled out; the poll's limit now
  runs on a clock the test moves);
  `NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing`' one Windows wait for its first STATE (its `PING` answered; its cause
  open, above: STATE's first build as measured does not reach 10 s, and a wait only STATE meets, a frozen or starved process, or a starved test host is not ruled out; an unanswered line now
  names its stage: when it came, a second connection's `PING` and `CONTEXT`, a STATE write's slowest part, the node's output; the
  Windows job passed it at 39caa04c, its one run there since). On that runner the fresh node also draws its default project's
  display output (1920 × 1080 at 60 Hz, offscreen, on Mesa's llvmpipe) in a process the machine part claims HIGH, beside a test
  host at normal priority on four cores; whether a node with no display draws an output nobody sees is the owner's call;
  `StageResourcesTests.TheAutomaticBlendWaitsForAQuietStageAndKeepsItsLastGoodMaps`' one Windows
  read of a solved blend just after its first settle (consistent with its continuation, or the stage builder between its signal to
  the blender and its tables, running later than the blend's real-time quiet time, above, not proven; the quiet time now runs on a
  clock the test moves);
  `PanicTests.RewindCuesTheItemAtItsInPointAtTheFadesEnd`' two gate failures (int-tests4's, and a loaded Linux gate's whose message
  was lost; consistent with its read of the journal racing the panic step, above, which the test now waits out, not proven);
  `ProjectorViewTests.TheProjectorViewIsTheOutputsPictureBeforeItsTrimAndBlackAround`' one loaded Linux failure (its message lost;
  consistent with its read racing the stage's builder, above, which the test now waits for, not proven);
  `ThreadTimeTests.AThreadsTimeCountsItsWorkNotItsWait`' loaded Linux failures (consistent with a thread given under half a
  processor, above, which its lower bound no longer asks of the machine, not proven);
  `PromoteTests.AFollowerPromotedLeadsOnTheSameTimeLineAndTheOtherFollowsIt`' one Windows read of the follow's row before it was
  written (consistent with a slow settings write, or the watch's thread held, between the epoch's move and the row, above, which
  the test now waits for, not proven);
  `SurveyImportPerfTests.TheImportNeverHoldsTheLaneMoreThanTenMillisecondsInASlice`' two loaded Linux failures (which assertion
  failed was not kept; an import refused for memory under the gate's heap limit fails its ready check, above, but what would hold
  that much of the heap in the gate's host is not found; its ready checks now say the import's words and the heap);
  `ScanEngineTests.AScanIsRefusedWithoutACameraAndCancelGivesTheOutputsBack`' one Windows failure at its line 420 (consistent with
  its 20 ms samples missing the scan's few hundred milliseconds of "scanning", not proven; the scan is now held there until the
  cancel is in, above); `BackupRenderTests.TheBackupPlaysTheSameVersionAndItsPictureIsTheSameBytesAtTheSameInstants`' one Windows
  wait for the backup's health from its line 141 (consistent with the primary's fleet monitor's first subscription ending unheard
  and its next dial waiting on a fleet clock the hot-backup tests never moved, not proven; the meeting now moves that clock while
  the monitor waits, and names what the node holds of its peer, above); the Engine test host's one Windows stall before its first
  test (run 435: no result and no sequence file before blame's 5 minutes; consistent with libvmx's build in the OMT tests' attribute
  waiting, while the suite was discovered, for the end of its compiler's pipes, not proven; the build now ends with its compiler,
  and the next hang prints every managed thread's stack in the job's log, above);
  `PhoneBridgeTests.APhoneScanBridgesIntoTheModelAsItIsPlaced`' one Windows "stopped sending: nothing for 10 s" at its line 45 (run
  436; consistent with the test host leaving the fake phone's pings unsent for the hub's 10 s of real time, not proven; the rig's hub
  now runs on a clock the test holds, above);
  `StagewatchSinkTests.ADeskThatDoesNotAnswerLeavesTheProposalOnTheNodesOwnList`' one Windows failure from the sink's dispose after
  2 s (consistent with its refused connect landing as the pull's stop was taken, above, not proven; the pull now ends on its stop
  whatever it meets, and its dispose throws nothing).
- Open: a pause asked while the governor's let-go of the job is on its way waits, as it should, for the worker's next held line; but
  when the pause's knobs reach the worker before its encode thread has woken for the let-go, that thread never wakes (its hold waits
  on a `ManualResetEventSlim`, and a reset before the waiter runs leaves it waiting), so it says neither that it goes on nor that it
  holds, and the pause stays pending with no "paused at frame" row while STATE says held (the fact). A worker that says every let-go
  it takes, even one taken back before its thread ran, closes it.
- Open on Windows: the survey slice's budget is proven there only by the stopwatch. `ThreadTime` reads the lane thread's kernel and
  user time (`GetThreadTimes`), which Windows charges in whole clock ticks (`ResolutionNs` the system's clock increment from
  `GetSystemTimeAdjustment`, 15.625 ms by default); it is never precise there, and `Basis` says so and why the thread's cycles are
  not converted. Each slice is timed by the stopwatch too, and the survey view carries `LaneMaxMs` (the longest slice by the lane
  thread's time), `LaneResolutionMs` (that clock's step), `LaneMaxWallMs` (the longest by the stopwatch, which never reads below the
  work done in it), `LaneMaxBoundMs` (the longest by each slice's lesser reading, its thread time plus the step or its stopwatch
  time), `LaneMaxPauseMs` (the most the collections paused the process within a slice) and `LaneSlices` (`SurveyJobViewTests`).
  `SurveyImportTests` (4 × 10 ms) and `SurveyImportPerfTests` (10 ms) hold `LaneMaxBoundMs` to their budgets and fail with every
  reading, the step, the pause and `Basis`, and log what a pass stands on. On Linux the CPU clock proves both. On Windows the
  stopwatch proves a slice it reads within the budget, and a tick read bounds only a slice the lane thread ran in one stretch with
  no tick charged to an interrupt or a DPC: a slice broken into k stretches reads within k ticks of its work, and a tick that finds
  the processor in an interrupt handler or a DPC is charged to the processor. So a slice the stopwatch reads over 40 ms that passes
  the regular test on its ticks plus a tick is shown, not proven, and the twin's 10 ms, shorter than a tick, rests on the stopwatch
  alone: a stall inside a slice (a collection, a page brought in, another thread's turn) fails it, with its readings and the
  collections' pause. Both tests run in `SurveyPerfCollection` (`DisableParallelization`), so both run alone, after the parallel
  tests; the twin differs from the regular test in asking no SITE and holding no 2 M-triangle original. Here (Linux, Debug, warm),
  a slice holds 0.4 to 1.4 ms of the lane thread's time and 0.6 to 1.8 ms by the stopwatch, and, where measured, no collection
  paused the process inside one.
  `ThreadTimeTests` take the measure from their own reading of the platform: on Windows the ticks, not precise, each read allowed
  the tick it states; a thread blocked 50 ms counts at most one tick, so the stopwatch is refused; a spinning thread counts at most
  1.1 times its stopwatch span plus a tick, and a spin that ran eight ticks (125 ms) at least half of what it ran less a tick (three
  ticks), so a measure that charges a spin nothing, or only its kernel time, is refused; a spin runs until it has run its span,
  summed from the stopwatch's steps between its reads under 20 µs, so a turn the machine gave another thread, or a stop of the
  process, is in neither what it ran nor the lower bound (above). The node converts no thread's cycles. The Windows job runs
  the tick measure and passes `ThreadTimeTests` and both slice tests (CI run 312, 8ef15a2); a passing test's readings and `Basis`
  are in that run's test-results-windows trx, which this machine's proxy does not fetch, so what each slice read there is not yet
  recorded. The tick half proves a slice when the lab item below gives a precise clock. The evidence so far, from the
  windows-latest runner (a Hyper-V guest, Windows 10.0.26100 x64, 4 vCPUs, the invariant-TSC bit visible): run 306, which timed
  the slice by the stopwatch, failed the regular test at 42.62 ms against its 40 ms ceiling while the twin passed, in the same
  serial collection; fdef0b3's tick read then passed the regular test, but a tick read cannot verify the twin's 10 ms (it passed run
  307 only because no slice was charged a tick). The thread's cycles (`QueryThreadCycleTime`) converted at a rate measured once,
  from 16 spins of about a millisecond against the stopwatch, failed in turn: in run 308 the freshness rule refused the clock in
  Core's process (an equal back-to-back pair now and then) while the Engine's process used it; a probe (run 309, alone) found
  back-to-back reads about 260 cycles apart, the count current at each read, 1 ms spins at 2.57 to 2.596 cycles a nanosecond, and 0
  to 77 of 2000 pairs equal by thread; in run 310 the agreement gate ("only 2 of 16 spins … within 1% of the fastest") refused it
  in both processes; and in run 311, without that gate, `ThreadTimeTests.AThreadsTimeCountsItsWorkNotItsWait` failed: the
  calibration's fastest spin counted 2.153 cycles a nanosecond (0.46455 ns a cycle, 8 of 16 spins agreeing), and a later spin in
  the same process counted 2.439 ("spun 10.00 ms of the stopwatch, counted 11.33 ms"; blocked 50.0 ms, counted 37.7 µs). On that
  guest a thread's cycles a stopwatch nanosecond moved by 13% within one process (2.153 to 2.439) with the machine's load (Windows
  leaves interrupt time out of a thread's cycles, and a guest's interrupt and host load vary), so no rate measured once converts
  them to within the 10% the tests and a 10 ms budget need. Counting a slice's stretches would not close it: a thread's context
  switches are read from the system's process list (`NtQuerySystemInformation`), which lists every thread on the machine, too heavy
  a read for the lane, and a tick an interrupt or a DPC takes is lost inside one stretch.
- Open, lab: a precise Windows thread time needs the time-stamp counter's frequency from the platform, not a rate measured against
  the stopwatch. It is measured in the lab, with a thread's cycles at that frequency against its work, on bare metal and on a
  Windows 11 node with Memory Integrity on (Windows then runs as Hyper-V's root partition), and the ticks' step checked under the
  node's own timer claims: round 3's platform package (wp3-platform, L22 in docs/round3/PLAN.md §7; docs/ROADMAP.md).
- Open: a node's first survey import holds the lane longer than the 10 ms slice. Its slices compile the lane's import path: in a
  Debug build here they hold 12 to 22 ms of the lane thread's time (12.48 ms, and 14.49 ms by the stopwatch, run alone in a fresh
  process; 22.22 ms on a loaded machine), and an import after it about 1 ms. `SurveyImportPerfTests` measures an import after a
  small one has compiled the path, and logs the small one's slices; the regular test holds a first import to its 40 ms ceiling.
  Release is not measured cold; ReadyToRun or a pre-roll (round 3's M13) bears on it.
- Open on Windows: whether the Windows job's Spout test takes the real WARP round trip or its fallback is not verified.
- Of the desk-2 notes: the desk sends `VIDEO STOP`, `PANIC CLEAR` and `MASTER` at every press and presses a card's `APPROVE` once,
  as the owner decided (calls 7 and 8); still open, the throttle sends what it coalesced to the link it holds when it flushes, across
  a link change, and CALIBRATION HISTORY names no `standsAs` per row.
- Commit 00477fa carries the line sessions' change (the table joined before the session runs, the registrations one at a time)
  under the reseat test's subject; 085deb3, with the same subject, holds the reseat test alone and does not compile without 00477fa
  (`StageResources.BlendInUseFor`), so a bisect skips it.

## Integrator notes from the round-2 fix batch (fix-showbus-identify)

- Done: Stagewatch's screen command `identify` is one journal row on the node (`network`, ok: "Stagewatch's operator asked this
  screen to identify itself — PlayMap flashes no output for a screen command (OUTPUT IDENTIFY on this node does)") and never a line.
  The network host ran `OUTPUT IDENTIFY ALL 5` for every identify from the Stagewatch it follows (G06), and a Stagewatch operator's
  "identify all" reaches every screen it holds: a rehearsing node flashed every output's name over its picture, and an armed one
  journalled the line refused under Stagewatch's name. `PlayMap.Net.Links.StagewatchScreenCommands` is the pure plan for all four
  commands: each one's row and, for a redirect, the view the timer shows; a plan carries no line for the engine, so no screen
  command reaches the air. Redirect, reload and disconnect keep their words; the disconnect's names the hold its link takes
  (`StagewatchLinkOptions.DisconnectHold`, 30 s) instead of a written number. Each of the four rows names `Stagewatch` as who asked
  (`StagewatchScreenCommands.Who`, a constant, never the name or id the peer sends), as the identify's verb row did under the old
  session's name; the redirect, reload and disconnect rows named no one before. The link's `link-stagewatch` session is gone with
  the line it ran; Stagewatch's VT link on the wire (a client whose HELLO says Stagewatch) still reads as the `stagewatch` transport.
- Tests: `StagewatchScreenCommandsTests` (Net: each command's row and view, the identify's row the same whatever name or id
  Stagewatch gives the screen and its asker the constant `Stagewatch`, a type that is none of the four no plan) and `StagewatchIdentifyTests` (Engine: a node following a
  Stagewatch as a screen, rehearsing and armed; after an identify and a reload, and a desk line's turn on the control lane, the
  journal holds the identify's one row, naming Stagewatch and no line, and no `OUTPUT IDENTIFY` row, verb or refusal, the reload's
  row names Stagewatch too, the air's `identify` is off, the show is as it was and the link is live on its first connection; the
  test's Stagewatch reads each message whole before it parses it). Against a network host that journalled the row and still ran the
  line, both cases failed at the no-line assertion.
- Files: `src/PlayMap.Engine/Host/NetworkHost.cs` and the new `src/PlayMap.Net/Links/StagewatchScreenCommands.cs` with their tests,
  under the owner's leave for the Show Bus fix batches during round 3; no round-3 package owns either, and neither is a spine file.
- Papers notes for the integrator:
  - `docs/SHOWBUS-NODE.md` §2's Stagewatch Screens row says `redirect` / `identify` / `reload` "pick which Stagewatch view PlayMap
    renders as its timer source"; only a redirect picks the view, an identify is a journal row and a reload is noted (the
    fix-showbus-1.3 batch takes that file).
  - `docs/WIRE.md`'s "Who sent a line" table: the row `` `patterns`, `stagewatch` `` ("the links this node dials itself: the
    Patterns desk's blackout fact, a Stagewatch operator's screen command") loses its Stagewatch half and reads `patterns`, the
    link this node dials itself: the Patterns desk's blackout fact. `stagewatch` is then only the line-wire session that said
    `HELLO Stagewatch` (the table's own `stagewatch` row); a Stagewatch operator's screen command is a journal row, or for a redirect the
    timer's view, and never a line.
  - `src/PlayMap.Net/Links/StagewatchTimer.cs`: `StagewatchScreenCommand`'s summary still calls identify "show this screen's
    name"; it should read as Stagewatch's ask to show the screen's name, which this node journals and does not show. The file is
    outside this batch; the next batch that edits it takes the words.
  - No verb, STATE key, fixture, context item or desk control moves, so `README.md` and `docs/ROADMAP.md` have nothing from this
    batch.
- Open:
  - That Stagewatch sends a show app no screen command at all is Stagewatch's own change (its node links, 2.18); until a node's
    Stagewatch has it, each identify pressed there is one row here.
  - The disconnect's row names the hold the link keeps when its connection ends as it should. If `CloseOutputAsync` throws after
    the disconnect is taken (`StagewatchLink.ReceiveAsync`), `RunAsync` takes its exception path with no hold and dials again on
    the backoff, sooner than the row says. This batch did not cause it; the fix-showbus-node-link batch, whose redial waits for
    the hold on every exit path, closes it and should name this row as what it makes true.

## Integrator notes from the round-2 fix batch (fix-showbus-keys)

- Done: the Stagewatch key and the Patterns token never cross the network in clear, nothing a Patterns desk says is taken before it
  pairs, and this node's own token arriving in clear is marked (gaps G08, G31's TLS half; the safety subset of the PeerLink profile's
  PM-PL0).
  - The Stagewatch link tries TLS first on every dial, the certificate checked against the pin (never a name or an authority). A
    Stagewatch whose certificate is pinned (by its id, or by the typed address) or whose hello names one is TLS or nothing: a plain
    answer is refused with words ("… answered without its pinned certificate — refused, nothing sent") and nothing is sent. Any other
    falls back to plain ws only when it answers without TLS: the socket reached it and no certificate came, either by the link's own
    deadline (`StagewatchLinkOptions.TlsAnswerWithin`, 2 s from the socket's connect, well under the 5 s a Stagewatch with HTTPS off
    waits for a request's head after reading the TLS greeting as one, saying nothing) or because the handshake failed on what came
    instead (a server that answers the greeting as a bad request). A cancel of the link's own is never an answer. Each dial tries TLS
    first, so a Stagewatch with HTTPS off costs each dial up to that deadline before its plain upgrade. A typed address therefore tries
    TLS first (patterns-playmap-side D20) and is pinned by the address after the key's first answered side call; with no key it is
    never pinned (no answer is authenticated, PeerLink profile connector hygiene). A certificate a hello names is pinned at the
    WebSocket's answer when no key is set, as it was.
  - The host is resolved once per dial, within 4 s (a resolver that stalls ends the dial with words naming the name), and that address
    is what every socket of the dial reaches (the handler's connect callback), so whether the Stagewatch is this machine is decided by
    the address dialled (`StagewatchLinkOptions.IsLocal`, loopback by default), never by a name. Over plain ws the key goes only to
    this machine. Off it the timer is read without the key: no Authorization on the upgrade, no context posted, no approval collected,
    `StagewatchLink.KeyHeldBack`, the words "Stagewatch at … offers no TLS — the key stays on this machine, so its timer is read
    without it (no context posted, no approvals collected)", STATE's `links.stagewatch.paired` false and preflight's
    `links:stagewatch` row amber with those words.
  - The key left the plain settings file (`playmap.node.json`'s `StagewatchKey`) for `NodeCredentialStore`, in a file of its own in
    the keys folder (`NodeCredentialStore.LinkKeysFileName`, `playmap-link-keys.bin`; reference `link.stagewatch`), protected at rest
    as the node's other secrets are (DPAPI on Windows, mode 600 elsewhere). The network host is its one writer: the devices' and the
    assistant's store, one per node and writing its whole file, never writes over it, and no device, `CREDENTIAL` line or proposal
    can name a link's key. An older settings file's key is moved at start, taken out of the settings file only once the store holds
    it, and journalled with one row ("the Stagewatch key moved from the node's settings file into its credential store …") only once
    the settings file is written without it. A store that cannot be written leaves the key where it was; a settings file that cannot
    be written keeps it in the clear beside the store's copy until the next start or `LINK STAGEWATCH` writes it out. Each raises the
    fault `stagewatch-key` with words saying where the key is, and the fault clears only once the store is written and the settings
    file is known to hold no key. `LINK STAGEWATCH` keeps a key there (the settings file gets ""), `OFF` forgets it.
    `NodeSettings.StagewatchKey` stays a field so an older file still reads.
  - `WireClient` proves only a NONCE of exactly 32 lowercase hex (`Pairing.IsNonce`). Any other shape is the new
    `PairState.Unprovable`: no proof, and no plain AUTH on that connection; a later NONCE of the right shape gets the one proof. Plain
    AUTH goes only to a socket whose remote address is this machine (`WireClientOptions.IsLocal` of the socket's remote address);
    before, the host's name `localhost` was trusted by its spelling.
  - `PatternsLink` takes nothing before `OK paired`. `Paired` is the desk's "OK paired" on the connection up now, or a desk that asks
    no proof while this link holds no token. A STATE before that (the desk's greeting among them) is set aside and counted
    (`SetAsideBeforePairing`); once paired the link asks `STATUS` once and takes the answer as a push. Video, blackout, context and
    the clock offset read null or nothing while unpaired, the clock estimate is the connection's own
    (`WireClientOptions.ClockPerConnection`: a new connection starts it empty, so an earlier, unproved answer at the desk's address
    counts for nothing once a later connection pairs), and `SendAsync` refuses with words and writes nothing. The network host's
    Patterns detail names each pairing state (a NONCE that is not 32 hex, a token asked and none held, a desk that asks no proof while
    a token is held, pairing). One behaviour change follows: a desk on another machine that sends no NONCE, with a token typed here,
    is no longer followed. That is a Patterns older than Show Bus 1.1, and also an open Patterns desk (one that asks for no token
    sends no NONCE): the detail says so and names the fix, `LINK PATTERNS <host>` with no token, which follows it open. On this
    machine either pairs by plain AUTH as it did.
  - The receiver backstop, refusing nothing new: this node's own token in clear from another machine — plain AUTH on TCP 9941 (refused
    as before) or a token header on plain HTTP (its verdict as before, Require HTTPS's 403 included) — is reported by the gate
    (`ClearSighting`, through `WireServerOptions.SeenInClear` and `HttpHostOptions.SeenInClear`). The network host journals it once
    per address and carrier for the token in force (`network`, not ok, words naming the address and the carrier, never the token),
    and preflight's links section shows one more row, `links:token`, amber "seen in clear" with `PAIRING NEW`, until a new token is
    made. No STATE field: `StateWriter` is a spine file.
- Tests (all on loopback, another machine played through the `IsLocal` seams and `PlainAuthOnLoopback = false`). An absence is
  asserted only after a positive marker says the loop that could have broken it ran (pings the fake Stagewatch read, the context
  loop's turns, the connection's ended nonce wait, the pings the fake desk heard), and a link watched for an absence counts its
  silence on Core's `ManualClock`, so a slow runner neither passes the check early nor drops the link. The links take an `IMonoClock`,
  not a `TimeProvider`, so `tests/Shared/ManualTime.cs` does not fit their seam; Core's `ManualClock` is that seam's hand-moved clock.
  - `StagewatchLinkTests` (Net): a typed address answering TLS carries the key inside TLS and is pinned by the address after the
    context post's answer; a typed address with no key answering TLS is never pinned; a plain Stagewatch off this machine is read
    without the key (the upgrade's Authorization empty, the timer read and counted, no context posted and no approvals asked by the
    third ping of the beat they share, nothing pinned); a Stagewatch that reads the TLS greeting as a request's head and never
    answers or closes (`SilentTlsFront`, Stagewatch's own reader with HTTPS off, minus its 5 s timeout) is dialled plain once the
    link's own deadline passes, with the key on this machine and without it off this machine, after exactly one TLS greeting; a
    pinned Stagewatch silent to TLS is refused at the deadline with nothing reaching `/ws`; a pinned certificate with a plain answer
    is refused with nothing reaching `/ws`; a hello that names a certificate is TLS or nothing; a pinned id whose hello names no TLS
    dials TLS through `FromPeer` and is `Pinned`. The tests from before pass unchanged; the plain ones now reach their Stagewatch
    after the TLS probe is answered without TLS. Against the dial before the deadline (the attempt cancelled only by the upgrade's
    5 s, and a cancel never an answer), the silent-front cases never go live.
  - `LinkTests` (Net): the greeting STATE's blackout set aside and the STATUS asked after the proof taken; a desk that asks no proof
    off this machine hears no AUTH, no command, no STATUS and no CONTEXT, blacks nothing out and its lines are counted aside, and a
    command sent to it is refused with nothing written; the same desk on this machine pairs by plain AUTH and is followed; an open
    desk is followed when no token is held; four NONCE shapes (upper case, 31 and 33 characters, a non-hex letter) get no proof and no
    plain AUTH, and a later 32-hex NONCE gets the one proof; a clock estimate kept per connection holds the paired connection's
    exchange and is empty on the next connection, whose desk answers nothing. The fake desk answers STATUS and plain AUTH as Patterns
    does; the stale and redial test waits for the desk to pair on the third connection before its last command (a command is now
    refused until the desk pairs), and before it silences the desk waits for the STATE the link asks once paired (an answer still in
    flight would land after its clock moves and keep it from going stale).
  - `WireServerTests` (Net): a wrong token in plain AUTH is not reported; the node's own (any spelling) is refused as before and
    reported once as `wire`; on this machine plain AUTH pairs and nothing is reported; the web's gate keeps each verdict (wrong, HTTPS,
    loopback, plain, trusted by address, Require HTTPS, an open node) and reports exactly the three plain-HTTP sightings of the node's
    token from other machines.
  - `NodeCredentialStoreTests` (Engine, new): the link keys' file read back by a new store, untouched by the devices' store writing
    and removing beside it, mode 600 (or not the key's text, under DPAPI); an older settings file's key moved at start (one journal
    row, the settings file without it, the store with it, a Stagewatch on this machine hearing it) and read from the store after a
    restart with no second row; a key typed with `LINK STAGEWATCH` kept in the store, kept again by the same address with no key,
    forgotten by `OFF`, never in the settings file; a link keys' file that cannot be written (a folder where its next copy goes,
    which refuses root too) leaves the key in the settings file, journals no move and raises `stagewatch-key` with words that say so,
    the link still carrying the key; a settings file that cannot be written (the same, beside it) leaves the key in both, journals
    no move, raises `stagewatch-key` saying so, and the next start with the file writable takes it out with the one row and no fault.
  - `PreflightBreadthTests` (Engine): `links:token` amber with `PAIRING NEW` (a catalogue line) while a sighting stands, the links'
    own rows unchanged, no row without one; on a running node, a client that sends the token on every request journals one row per
    address and carrier, and `PAIRING NEW` clears the mark and the next sighting is the new token's own row.
- Files: those the owner's leave names for this batch — `src/PlayMap.Net/Links/{StagewatchLink,PatternsLink,WireClient}.cs` (the leave
  writes `Net/Wire/WireClient.cs`; the file lives in `Net/Links/`), `src/PlayMap.Net/Wire/WireSession.cs`,
  `src/PlayMap.Net/Http/HttpParts.cs`, `src/PlayMap.Engine/Host/NetworkHost.cs`, `src/PlayMap.Core/Bus/Pairing.cs`,
  `src/PlayMap.Engine/Devices/NodeCredentialStore.cs`, `src/PlayMap.Engine/Show/PreflightBreadth.cs` — plus one option each in
  `src/PlayMap.Net/Wire/WireServer.cs` (`WireServerOptions.SeenInClear`) and `src/PlayMap.Net/Http/HttpHost.cs`
  (`HttpHostOptions.SeenInClear`, the gate built with the report). Those two lie outside the leave's list: the report starts in
  `WireSession` and `TokenGate`, whose owners build them from those options, and no file in the list builds either. Both sit beside
  listed files in folders round 3 names for no wave, neither is a spine file, and each gains one nullable option and nothing else. The
  leave names files; the owner extended it to these two on 2026-10-25. No catalogue row, STATE key or fixture
  moves. `tests/PlayMap.Engine.Tests/Host/StagewatchIdentifyTests.cs`' small Stagewatch now keeps each screen's Authorization header
  for the new tests, and `tests/PlayMap.Engine.Tests/Host/HostRig.cs`' fake Patterns desk answers `STATUS` with its STATE as Patterns
  does (`HostNetworkTests`' Patterns link reads its clip from that answer now that the desk's greeting is set aside; its assertions
  are unchanged).
- Papers notes for the integrator:
  - `docs/WIRE.md`, `LINK STAGEWATCH`: "the link is kept in the node's settings, its token or key with it" — the Stagewatch key is
    kept in the node's credential store (the link keys' file), never in the settings file; `OFF` forgets it there.
  - `docs/WIRE.md`, STATE `links`: `stagewatch.paired` is false while the link holds its key back (no TLS off this machine), and
    `patterns.paired` false until the desk pairs on the connection (a desk that asks no proof while a token is held never does).
  - `docs/WIRE.md`, "A connection's life" item 3 (`AUTH <token>` only from loopback): the node's own token sent so from another
    machine is refused as before, journalled and marked in preflight (`links:token`, `PAIRING NEW`); a token header on plain HTTP
    from another machine is marked the same way.
  - `docs/SHOWBUS-NODE.md` §3: the Patterns bullet gains "nothing it says is taken before `OK paired`; its STATE is asked once
    paired; a proof only for a 32-hex NONCE; plain AUTH only to this machine"; the Stagewatch bullet gains "TLS first, pinned; a
    pinned or hello-named certificate TLS or nothing; the key over plain ws only to this machine, the timer read without it
    otherwise". The fix-showbus-1.3 batch takes that file.
  - No verb, STATE key, fixture, context item or desk control moves, so `README.md` and `docs/ROADMAP.md` have nothing from this
    batch.
- Open:
  - The legacy-bearer confirm rule (PeerLink profile 13.6.8: the key over TLS only to a certificate already pinned, or one a person
    confirmed on this desk with one press) is not in this batch. Over TLS at first use the key still goes to whatever certificate
    answers and is pinned after the authenticated answer, as a heard Stagewatch's was before; the press needs a desk control and a
    catalogue row, which the PeerLink batches (fix-peerlink-core, then wp4-peerlink) carry.
  - A typed address re-resolved against a later hello, the desk probed once a minute, and a 403 named as Require HTTPS rather than
    the key stay with the typed-address batch after round 3 (patterns-playmap-side PM-P1, G31's rest).
  - Plain AUTH on the web port's line channel (`/ws`, `playmap.lines.v1`) from another machine is refused as before but not marked:
    the channel does not know whether its upgrade came over TLS. The acceptor batch that sniffs TLS on 9941 (wp4-peerlink) gives
    both doors one rule.
  - The exact-secret lists of the journal's redactor (`EngineCore.Ops.cs` `KnownSecrets`) and the assistant's
    (`AssistantService.KnownSecrets`) read `Services.Settings.StagewatchKey`, which is "" from the run after the move; the key's
    `swk_` shape still masks it there, but `LINK STAGEWATCH` takes any word as a key, so a key of another shape is masked by neither
    list. The next batch that edits those files adds the link keys' store's `Secrets()` to both.
  - A Stagewatch link does not remember that its Stagewatch answered plain: each dial pays the TLS answer deadline first. Keeping the
    answer for the link's life (until a pin or a hello raises the guard) is left for the fix-showbus-node-link batch, which reworks
    the dial.

## Integrator notes from the round-2 fix batch (fix-media-page-import)

- Done: a page, an embed, an address that carries a pass and an https stream are refused at import, a pass a project kept is
  scrubbed when the project is read, and LIST, readiness, FETCH and `MEDIA STATUS` say a page is not drawn (gap G47;
  patterns-playmap-side PM-F1 and PM-F2, which is windows-for-peers PM-W1). PlayMap imported an http(s) page as "added", named after
  the full address, kept that address in the project, the reply and the journal (the refusal's row too), and called the item ready
  while the surface showed nothing; a pasted Stagewatch window address (`/w/<token>`) or a page with `?pin=`/`?view=` was a published
  pass.
  - `PlayMap.Core.Media.PrivateAddress` is the private rule Patterns reads (its `WindowAddresses.LooksPrivate` and `LooksPrivateBare`),
    word for word, in `Looks` and `LooksBare`: a Stagewatch window's path (`/w/` and 26 of its window alphabet), a query or fragment
    word that names a pass (`win`, `pin`, `token`, `key`, `view`, `code`, `secret`, `password`, `pass`, `apikey`, `api_key`,
    `access_token`, `auth`, `sig`, `signature`), or a user in the authority. Patterns' two tables are held row for row in
    `ShownLineTests`. A word, a name or a phrase is read for one the way Patterns reads free text (`RewriteText`, `RewriteBareText`):
    cut into tokens at white space, a quote, an angle bracket or a backtick; from each `://` the scheme is read back and the address
    runs to the token's end with its trailing punctuation dropped (`Looks`); the token's text before its first scheme is read bare
    from past its leading punctuation and from the host before its first path or query mark (`LooksBare`). So `(https://h/w/…)`,
    `<https://h/w/…>`, `Stage:https://…`, `(10.0.0.5:9924/w/…)`, `Stage:10.0.0.5:9924/w/…` and a return address in a query
    (`?next=https://user:pw@h/`) are read as the bare address is, and a name such as `ops@venue` or `19:30@foyer` stays a name. A
    rooted path (`/shows/w/…`) stays a file. Each scheme's address runs to its token's end, so a token is read for at most 16 schemes
    (`PrivateAddress.MaxSchemesInToken`); past that, one bearing a pass's mark (an `@`, a window's `/w/`, a pass word before an `=`)
    is private whole, unread, and the longest word the wire reads is read in time. The texts it reads are words and strings the grammar
    or a JSON reader has already read, so it undoes no escape, which Patterns' log reader does.
  - The spine lane (§5.7): `VerbCatalog.Redacted` shows every word that holds a private address as `‹private address›`
    (`PrivateAddress.Marker`) wherever it rides — a line's own word, a word of a line it carries, a word of a phrase, a string of its
    JSON, a word that opens as JSON but holds one outside its strings (a bare IPv6 host's `[fe80::1]:9924/w/…`), a line no verb names,
    the words before a secret, and a phrase the grammar cannot read as a line, whole — beside the refused capture URI's marker, so a
    journal row, a log, a proposal, the MCP tool's line and a refusal's row never hold the pass. The marker holds a space, so a shown
    line carries it quoted (`MEDIA IMPORT "‹private address›" Stage`), as the grammar reads it back. `VerbSyntax.DroppedBackslash`
    repeats no phrase of a line that carries one, as for a secret. This hunk is the batch's only spine-file change; the batch lands
    as one commit whose body names it as the lane's amendment, rather than as a `Spine:` commit of its own ahead of it, so the
    integrator reviews it at merge as the lane's change.
  - `MEDIA IMPORT` checks its words before anything reads the location: a Stagewatch window's address is refused with "that is a
    Stagewatch window's private address: PlayMap keeps no pass in its project, its journal or a reply, so nothing was added; PlayMap
    draws no Stagewatch window yet — to show a Stagewatch's timer as a timer source, LINK STAGEWATCH <its host>[:<port>], the host
    alone, never the window's address"; any other private address (`rtsp://user:pass@…` included) with "that address carries a pass
    (…)"; a name holding one with "the name holds an address that carries a pass (…)". None repeats the address, and the survey
    refusal and "no file <location>", which echo the path, come after. Then by kind: an http(s) page is refused ("PlayMap has no
    browser source for pages (ROADMAP L10) — nothing was added; send the page as NDI from a browser, or import a media file by its
    path on this machine"), a YouTube address as an embed, an https `.m3u8`/`.mpd` with "this node's FFmpeg is not known to open
    https streams — nothing was added; use an http://, rtsp:// or srt:// address, or NDI"; an http:// `.m3u8`/`.mpd` is filed as a
    Stream (it was filed as a page), and rtsp:// and srt:// as before.
  - `ADD media` and `SET` of a media item (the content module's Validate hook) refuse what the import refuses, with its words: a
    location or a name that brings a private address in; a page or an embed made; and a location given anew, or a kind changed, that
    the import refuses by kind (an https HLS or DASH address, an http(s) address that is a page), whatever kind the edit files it as
    (a page filed as a stream or a video is refused as a page). A page or an https stream an older project kept is still renamed and
    removed: an unchanged location is not read again. A `capture:` location stays the capture grammar's to refuse, with its own words.
    `INPUT ADD` is the one road that still takes an address with a user (Open).
  - A project that holds a kept pass is scrubbed within the content tick (10 ms, on the lane) whatever road brought it: the node's own
    project at start, `PROJECT OPEN`, the recovery record, a mirrored show, or a default name `INPUT ADD` gave. The tick reads the
    media list again only when it is another list. An address that carries a pass is cleared from every location but a stream's whose
    only pass is a user in its authority (`rtsp://user:pass@…`, which it plays from): a page's, a file item's, and a stream's that names
    a window or a pass word (`PrivateAddress.PassBeyondUser`; no player reads a window's token or a viewing code). Each address in a
    name reads as its host and the marker, the rest of the name kept ("Lobby (10.0.0.5 ‹private address›)"). One unrecorded edit
    ("cleared addresses that carry a pass") does it; its keep scrubs every undo and redo root too, so no `UNDO` brings a pass back, and
    it is no undo step. One journal row (`media`, ok) names the items as they now read and never the pass: "6 media items held an
    address that carries a pass, which PlayMap keeps nowhere: … — such an address is cleared where the item kept it (a stream whose
    only pass is a user keeps it to play from), and one in a name reads as its host". The project is dirty after it, so the next save
    writes no pass.
  - LIST, readiness, FETCH and STATUS: a Web or Embed item reads `present` (while it has an address), `ready:false`,
    `state:"unplayable"`, words "a web page — PlayMap has no browser source for pages and embeds (ROADMAP L10)" (or "an embed — …"; a
    scrubbed one "… whose address carried a pass and was cleared — …"), and a stream with no address `present:false`, `ready:false`,
    `unplayable`, "a stream with no address (one that carried a pass is cleared) — import it again by an address that carries none",
    the same with a media edge and without one: `MEDIA LIST` answers for them before it asks the edge (it read `ready:true`, "a URL",
    before). `MEDIA FETCH` of a page says "<name> is a web page, not a file, and PlayMap has no browser source for it (ROADMAP L10):
    never fetched" (it said "rendered from its address"). `MEDIA STATUS` gains `unplayable` at the end of its object, the items the
    show uses (preflight's `MediaCheck.UsedMedia`) that never play here, and is `ready` only when that and `missing` are both 0. A
    stream with an address reads as before.
- Tests:
  - `ShownLineTests` (Core): Patterns' private-rule table and bare-token table, row for row, on `PrivateAddress.Looks` and `LooksBare`;
    a window address, a bare one, a viewing code, a camera's user, an address carried in a binding, a phrase, a JSON string, a line
    no verb names, one before a secret, and the same glued to brackets, angle brackets, a label and its colon, inside a phrase, as a
    bare IPv6 host and as a return address in a query, each written down as the marker with nothing of its pass and read back by the
    grammar; words that carry no pass (a YouTube address, a page with a `w` folder, `ops@venue`, `19:30@foyer`, a source's name, a file
    in a folder named `w`) written down as they came; names with a wrapped address shown as their host and the marker with the
    punctuation kept, and names, a bracketed page, a rooted path and a Windows path with none kept as the same instance; the window
    and the pass beyond a user read inside a word; the bound of 16 schemes (16 read, the 17th private whole only with a pass's mark)
    and the longest word of schemes written down in time with and without one; the longest line of bindings carrying a window address
    written down in time.
  - `MediaImportRefusalTests` (Engine, new): twelve lines carrying a pass (a window address with a scheme, bare, with a survey's
    extension, in brackets, in angle brackets and bare in brackets; a viewing code, also after a label; an HLS address with a token; a
    camera's user; a name holding a window address, also in brackets) refused with their words, nothing of the pass in the reply, the
    media edge never asked, the project the same instance, the refusal's row the shown line with the marker, and no journal row holding
    any pass; pages, embeds and https HLS/DASH refused with their words and no item; http HLS and DASH, rtsp and srt added as streams;
    `ADD media` and `SET` bringing a pass, a page, an https stream, a page filed as a stream or a video, or a kind change the import
    refuses, each refused with the import's words, the revision unmoved, an older page and an older https stream still renamed, the
    page removed, an http HLS stream added; a node started with a project holding kept passes scrubbed within a tick by one row with
    those words, the window page and the viewing-code page cleared, the camera renamed with its location kept, a window and a token
    filed as streams cleared and reading unplayable, a name with a window address in brackets shown as its host, the embed and the
    file the same instances, no undo step (`UNDO` refused, an edit's undo leaving the pass out), and MEDIA LIST, STATE, the context
    and the project's JSON holding no pass but the camera's own location; a project file with kept passes opened, scrubbed and saved
    with none; a page, an embed, a cleared page and a stream with no address reading `unplayable` in MEDIA LIST with the media edge
    and without one, never fetched, the stream `ready`, and `MEDIA STATUS` ready with nothing the show uses unplayable and not ready,
    `unplayable` 1, once a SAFE panic's look is the page.
- Files: `src/PlayMap.Engine/EngineCore.Content.cs` (round 2's until desk-map takes it in W3; W3 has not begun) and
  `src/PlayMap.Core/Wire/VerbCatalog.cs` (`Redacted` and its helpers, outside every block: the spine lane), which the owner's leave
  names for this batch, plus the new `src/PlayMap.Core/Media/PrivateAddress.cs`, with `tests/PlayMap.Core.Tests/Wire/ShownLineTests.cs`
  and the new `tests/PlayMap.Engine.Tests/Content/MediaImportRefusalTests.cs`. `PrivateAddress.cs` lies outside the leave's list
  (M-PMX names `Engine/EngineCore.Content.cs` and `VerbCatalog.Redacted` through §5.7 for this batch): the source design's exception
  request (patterns-playmap-side PM-X) named it with `Engine/Host/MediaBackend.cs`, and `Redacted` needs the rule, so it rides with
  the spine lane's hunk; it is a new pure file in Core's `Media` folder, which round 3 names for no wave. The leave names files; the
  owner extended it to `PrivateAddress.cs` on 2026-10-25. `MediaBackend.cs` is not touched: `MEDIA LIST` is the
  only reader that asks the edge for a page's readiness, and it now answers for a page itself. No catalogue row, STATE key, fixture
  or context item moves; `MEDIA STATUS`'s reply gains `unplayable` at the end of its object.
- Papers notes for the integrator:
  - The `MEDIA IMPORT` catalogue row (`VerbCatalog.cs`, `<path|url>`, "Adds a file or URL") should say "a file or a stream URL (rtsp://,
    srt://, an http:// HLS or DASH address); pages, embeds and addresses carrying a pass are refused". The row lies outside every
    block, so its words go through the spine lane with the catalogue's next change (the Companion module's fixtures follow the row).
  - The desk's fake engine (`src/PlayMap.App/Link/FakeEngineLink.cs`, its `MEDIA IMPORT` filing) still files an http(s) address as a
    page; it should file as the engine does and refuse what the engine refuses. The desk's Play page groups Web and Embed with
    streams as "network" (`PlayViewModel.cs`); MEDIA LIST's `unplayable` is what it should show. Both are wave-owned App files.
  - `docs/wire/content.md` (or `docs/WIRE.md`'s MEDIA rows): MEDIA IMPORT's refusals and what is a stream; `ready:false` and
    `unplayable` for a page and a stream with no address; `MEDIA STATUS`'s `unplayable`; the marker in a shown line.
    `docs/SHOWBUS-NODE.md`: a Stagewatch window address given to PlayMap is refused, never kept (the fix-showbus-1.3 batch takes that
    file). `docs/ROADMAP.md` L10: until a browser source exists a page is refused at import and an older one reads unplayable; an
    https stream waits for a probe of the shipped FFmpeg's protocols.
- Open:
  - The scrub runs on the content tick, not where a project is read: for up to one tick (10 ms) after a load the project with its
    passes is published — `OnProjectChanged` pushes STATE (`video.file` may name a playing item), and `MIRROR PROJECT` lets a backup
    pull the unscrubbed show. A backup that follows a primary older than this batch scrubs again after every mirrored revision, one
    journal row per primary edit, and its show stays different from its primary's until the primary runs this batch. The scrub
    belongs in the load paths themselves — `Store.Replace` in `PROJECT OPEN` (`EngineCore.Edits.cs`) and in the recovery record
    (`EngineCore.Sync.cs`), and `MirrorEditAsync` (`Show/EngineCore.ShowMode.cs`, `Fleet/BackupNode.cs`) — which are spine or other
    packages' files: the integration pass moves it there.
  - `NetworkHost.LinkStagewatchAsync` (`Engine/Host/NetworkHost.cs:467`) refuses a typed host it cannot parse with "'<host>' is not an
    address — …", which becomes the reply and the refused row's text (only the row's line is redacted); an operator who pastes the
    window address `MEDIA IMPORT` just refused into `LINK STAGEWATCH` hears the token back. `LINK PATTERNS` (`:422`) and the settings
    fault (`:868`) echo the same way. The batch that next owns that file (fix-peerlink-core) should repeat no typed host that
    `PrivateAddress.IsWord` reads as private; this batch's refusal words name the host alone to keep the operator from it.
  - An https HLS or DASH address is refused because no paper or code shows the shipped LGPL FFmpeg opens TLS; a probe of the build's
    protocols (`avio_enum_protocols`) would let the import file it as a stream where it does.
  - `INPUT ADD` (the video I/O hub, `EngineCore.VideoIo.cs`: round 2's, the capture package's in W4) still takes an address with a
    user (`rtsp://user:pass@…`): the item keeps it as its location, STATE's `videoio.inputs[].uri` publishes it, and the reply's
    effect, "added <name> (<address>) — …", which the journal's row keeps as its text, repeats it (the shown line itself carries the
    marker now, and the tick renames an item named by it). A stream credential kept in the node's credential store and written into the
    address only where FFmpeg opens it closes it; until then `MEDIA IMPORT` refuses such an address and `INPUT ADD` is the road that
    keeps one.
  - A stream an older project kept with a user as its only pass keeps playing from it, so its location stays in the project file.
  - STATE's `media.ready` (`StateWriter.cs:125`, a spine file), the context's media item (`ContextBuilder.cs`, a spine file) and
    preflight's media rows (`PreflightChecks.cs`) read files only: a surface or output showing a page, or a stream with no address,
    is not flagged there; `MEDIA LIST` and `MEDIA STATUS` say it. The integration pass gives them `MEDIA STATUS`'s rule.
  - `MediaBackend.Readiness` still answers a Web or Embed item with "a URL — read from the network when it plays" (present, not
    decodable); no reader asks it for one now. Its owner may give it the page's words.
  - A window's token with no host before it (a rooted path's `/w/<token>`) is read as a file, as Patterns' rule reads it; Patterns'
    log reader also masks such a token (`BareWindowToken`), which a line PlayMap writes down does not.

## Integrator notes from the round-2 fix batch (fix-showbus-node-link)

- Done: PlayMap dials Stagewatch as a show app on a node link and is paired only by Stagewatch's own answer for its key (gaps G06's
  PlayMap half, G43, G31's honest `paired`; peers-not-screens PM-2).
  - The link asks for `/ws?node=<its id>&t=playmap&cid=<its cid>&page=/playmap&detail=1` (`StagewatchLink.SocketPath`) when its id
    is a Show Bus id as Stagewatch reads one (1–40 letters, digits, `-` or `_`, `StagewatchLink.DialsAsNode`); the `cid` and `page` are
    what a Stagewatch older than 2.18 reads (it ignores `node`), the `cid` kept as it was (`playmap-<id>` for an id Stagewatch would not
    keep as a screen's). Any other id dials today's screen query alone. A 2.18 Stagewatch therefore lists the node as a show app, never
    as a screen, and sends it no screen command (its `identify all` no longer reaches the node at all; fix-showbus-identify made one a
    journal row).
  - `StagewatchLink.Pairing` (`PairState`) is what Stagewatch made of the key on the connection up now, set before the link does
    anything else. A new connection starts it `Unknown`; with no key set, the connection's first message settles it `NotNeeded` unless
    that message refused it, so a keyless link is never called paired before Stagewatch has said anything. Stagewatch's verdict
    (`{"type":"auth","ok":true,…,"node":{"t","id","verified"}}`, the first message of a 2.18 node link, sent again when the key, its
    binding or the PIN changes) pairs the link when `verified` is `key` or `operator`, and refuses the key with Stagewatch's `words`
    when it is `none` on a link that carried the key; a verdict on a link with no key set leaves `NotNeeded`, and one naming another
    node is not this link's. `{"type":"auth","ok":false,"error",…,"retry"}` refuses the key and holds it for its `retry`, at least
    `StagewatchLink.RefusedHold` (60 s, Show Bus 1.3 §13.15's `peerlink.hold.refused.ms`) and at most `MaxRefusedHold` (1 h); the
    socket stays for the public frame. A keyless link that hears a viewing-code refusal (`"view":true`) is refused with those words, no
    key named, and held as every refused admission is (Stagewatch closes the socket after it; unheld, the link dialled, was let in,
    read green and was shut again at the backoff, about twice a second). From a Stagewatch that sends no verdict, a keyed context post
    answered 2xx pairs the link, unless its body says `"verified":"none"` (the key speaks for no node: refused with words). A side
    call's answer settles the pairing only when no verdict or refusal came after the call left (`_verdicts`), so a late 2xx never undoes
    a newer refusal. `PairingNow` reads the pairing, the refusal and its hold as one, under the link's lock.
  - Nothing keyed is sent before the connection's first message is read (a 2.18 verdict is the first thing Stagewatch sends), and no
    keyed call (context post, approval collect) goes while a refusal or a rate limit holds the key. Approved lines run as a paired
    session's, so the queue is collected only while `Pairing` is `Paired` (the context post, which goes first in a beat, pairs a
    Stagewatch that sends no verdict). A 401 or 403 on the context post or the collect refuses the key with the body's `error`
    verbatim (bounded to 240 characters), held for its `Retry-After` (at least 60 s): a Stagewatch older than 2.18, which counts an
    unknown key toward its address lockout, hears one keyed call a minute from a refused PlayMap, under its five. A 429 is Stagewatch's
    rate limit on a good key (Show Bus 1.3 §13.14 takes its `Retry-After` as a hold, class `busy`): keyed calls and the next dial wait
    its `Retry-After` (60 s without one, 1 h at most, `StagewatchLink.BusyFor`), the pairing stands, and the words say "Stagewatch at …
    rate-limits this node's key — next try in N s (<its words>)". The old "the Stagewatch key may not post this node's context — make
    a node key on the Stagewatch" gives way to Stagewatch's own words ("this key speaks for patterns 9f8e7d6c — make a key for playmap
    a1b2c3d4"). Any other refused collect or context post is said ("Stagewatch at … refused this node's collect — <its words>") and
    changes no pairing. A fresh `ok` verdict on the open socket (the operator lets the key speak for this node) lifts the refusal and
    its hold at once.
  - The redial waits max(the backoff, the operator's disconnect hold, a refused key's hold, a rate limit's) on every exit path: each
    hold is recorded in the link's fields as the message that brings it is read, before the close or anything else, so a connection
    that ends in an exception (a close that races the far end's abort) waits as a clean end does. The wait reads the holds again on the
    link's clock every 250 ms (the clock that recorded them), so a hold ends the wait when it ends on that clock. This makes true
    fix-showbus-identify's open row: the disconnect's journal row names the hold the link now keeps, however the connection ends.
  - A refusal's hold ends: once the wait it caused is over with no connection up, the holds are spent, the refusal stands no longer
    (`Pairing` returns to `Unknown`, `Refusal` to "", `PairingChanged` raised), and the next dial asks again. Its words stand while its
    hold runs; a dial that fails after it says what it met ("Stagewatch at …: <the failure>"), never the old refusal, and so does a
    connection that drops while a refusal with no hold stands. A Stagewatch that refused the key and then went away reads `down` or
    `connecting` with the dial's words and preflight's not-heard row with its `LINK STAGEWATCH` line, not a key to fix on a machine that
    does not answer. While a connection is up, a refusal on it is retried after its hold by one keyed call, as Show Bus 1.3 §13.15 has
    a key proved again when its hold ends.
  - `StagewatchLink.Refusal` is the refusal as people read it (`key refused — <Stagewatch's words>`, `StagewatchLink.KeyRefused`), and
    `PairingChanged` is raised on each move, which the network host turns into a facts push, so every reader hears it with the link's
    status. The side calls' answers are buffered whole and bounded as a message is (1 MiB).
  - The network host (`NetworkHost.Stagewatch`): `paired` is the link live, its key not held back, and `Pairing` `Paired` or
    `NotNeeded`; `state` is `held` (Show Bus 1.3 §13.16's word for a refused key whose hold runs) while a refused key's hold runs and
    no connection is up, else the link's status; `detail` is the refusal while one stands on a connection up or holds the link, else
    the link's words. The plan's "refused state" is published as `held`: §13.16 (Stagewatch's SHOWBUS.md, landed with SW19.1a) keeps
    `refused` for what a person must act on (a changed certificate, a floor, another id, an id conflict), which fix-peerlink-core
    brings, so no reader learns a word for this case that must be renamed. `LINK STAGEWATCH`'s ended row says "following Stagewatch at
    <host>:<port> on a node link", or "as a screen" for an id that dials as one (it said "as a screen" for both).
  - Preflight (`LinksCheck`): a `held` link is red, as a link not heard is (preflight takes every link a node follows as one its show
    needs), value `held`, "Stagewatch at <host> refused this node's key — <Stagewatch's words> — dialled again when its hold ends" (a
    refusal naming no key: "refused this node: <its words>"), with no fix line (the fix — a node key for this node, or the key let speak
    for it — is on Stagewatch). A live link whose key is refused stays the amber "heard … but not paired — key refused — <words>".
  - The spine lane (§5.7), this batch's two spine-file hunks, one line each: `ContextBuilder.cs`'s Stagewatch item is amber while the
    link is live and not paired (as the Patterns item is; it was green whenever live, so a held-back or refused key read as fine to
    the Eye, Stagewatch's show network and the assistant); its text was already `state, detail` ("held, key refused — …"), and `held`
    is red there as `down` is. `Seams.cs`' `LinkView` summary names the states (`held` among them) and what `Paired` and `Detail`
    mean; the record is unchanged. The batch lands as one commit whose body names both as the lane's amendment, as
    fix-media-page-import's did, rather than a "Spine:" commit of their own.
  - The desk's status bar (`MainViewModel.LinkLight`, the Patterns and Stagewatch lights) draws live and paired green, live and not
    paired amber (heard, its pairing not proved: not yet answered, its key held back or refused), and down, failed or `held` red, as
    preflight and the context draw them; stale or connecting amber, the desk's own (below); not linked grey; each light with its shape
    beside it (`StatusMark`, compact: ✓ ok, △ warn, ✕ fault, ○ off) and its word as the mark's tooltip. This closes the regression
    the batch brought to the desk, which this entry kept open until the owner extended the leave to that arm on 2026-10-26 and "Desk:
    a held Stagewatch link draws red and a live unpaired one amber" landed it: the arm read `state` alone, so a `held` link (a refused
    key, its hold running, no connection up, which read `down` and red before this batch) was drawn grey (off) for its hold (60 s, or
    Stagewatch's `retry`), and a live link whose key was refused green. The Patterns light reads its pairing by the same arm (a live
    Patterns link not paired was green; preflight and the context draw it amber). The Links drawer (`DrawerViewModels.cs`) shows the
    state word as given.
- Tests:
  - `StagewatchLinkTests` (Net): the asked line is the node link's (`ws /ws?node=a1b2c3d4&t=playmap&cid=a1b2c3d4&page=/playmap&detail=1
    auth=Bearer swk_test0123456789`) in every test that asserts it; `SocketPath` for an 8-hex id, a short id, a 35-character id, an id
    with a space and a 41-character id (the last two dial as a screen); a verdict of the key pairs the link and the context goes after
    it; a keyless link stays `NotNeeded` whatever the verdict says, sends no Authorization and posts nothing; a refused key (`ok:false`,
    `retry 60`) is `Refused` with `key refused — unknown or revoked API key`, held exactly 60 s on the test's clock, posts no context and
    asks no queue while the frame keeps coming, and — with the socket dropped by the test once the refusal is read, no close — dials
    once in 3 s with its words kept; a refusal's `retry` held as given between 60 s and 1 h (none and 30 hold 60 s, 90 holds 90 s, 99999
    holds an hour); a 401 with `Retry-After: 120` held 120 s; a fresh verdict of the key lifts the refusal and the hold, restores the
    connection's words, lets the context go, and raises `PairingChanged` exactly twice (refused, paired); a verdict of `none` with
    words refuses the key verbatim and the context's 403 then holds it, one post in four pings; a Stagewatch with no verdict pairs on
    the keyed 204; a context 2xx held back by the fake and landing after a fresh `ok:false` leaves the link refused; a 403 on the
    context says Stagewatch's words, holds 60 s, and neither the context nor the queue is asked again in four pings; a 429 with
    `Retry-After: 30` holds keyed calls 30 s with the link still paired and nothing refused; with a Stagewatch whose context post fails
    (500) no queue is asked until a 2xx pairs the link; a refused collect (400) is said and changes no pairing, and a 403 on the collect
    refuses the key and holds every keyed call; a keyless link refused for the viewing code is `Refused` with "viewing code asked — …",
    held 60 s, its only move, and dials once in 3 s; a refusal with no hold whose connection drops goes down saying the drop; the
    operator's disconnect, the far end dropping as the command is told, is held 30 s as the command is read and the link dials once in
    3 s; past a refused key's hold on the link's clock, with Stagewatch gone, the pairing is `Unknown` with no refusal (moves: refused,
    unknown), the words are the failed dial's, and one connection was made. The fake Stagewatch gains a per-connection verdict, a clean
    close after it, a drop on the test's cue (only connections still served), a held context answer with a status, body and
    `Retry-After`, the queue's status and body, and an idempotent stop. Every drop is the test's own cue, after the link has read what
    it was to read: no fake drops on a timer.
  - `PreflightBreadthTests` (Engine): a `held` link is red with Stagewatch's words and no line, and the context's item red; a held
    refusal naming no key is said as the far end's; a live link with its key refused amber in preflight and the context; paired green
    in both. On a running node on a test clock, a Stagewatch on this machine that refuses the key leaves the link live, unpaired, with
    `key refused — unknown or revoked API key` as its detail (STATE `links.stagewatch` live, `paired` false); dropped, the link is
    `held` in STATE and red in preflight with no line, with one connection; then, Stagewatch stopped and the clock moved past the hold,
    the link reads `down` or `connecting` with the failed dial's words, red in preflight with `LINK STAGEWATCH <address>`, and STATE no
    longer says `held`. A node with no Stagewatch key is paired once live, green, with no Authorization sent. `ScreensStagewatch` (the
    Engine tests' small Stagewatch, `StagewatchIdentifyTests.cs`) gains a per-connection verdict, `Drop` (only connections still
    served) and an idempotent stop. `NodeCredentialStoreTests`' ended row reads "on a node link".
  - `StatusRuleTests` (App, the desk's lights): on the demo engine with the desk's window open, for each state STATE gives the
    Stagewatch link, its light and the compact mark beside it: live and paired green ✓ ok, live and not paired amber △ warn, `held`
    red ✕ fault, down red ✕ fault, stale and connecting amber △ warn, off grey ○ off, the mark in the light's own brush; the Patterns
    light live and not paired amber △, paired green ✓. Against the arm before it fails at live and not paired (green ✓ ok), and with
    only the `paired` arm in, at `held` (grey ○ off).
- Files: `src/PlayMap.Net/Links/StagewatchLink.cs` and `src/PlayMap.Engine/Show/PreflightBreadth.cs`, which the owner's leave names for
  this batch; `src/PlayMap.Engine/ContextBuilder.cs` and `src/PlayMap.Engine/Seams.cs` (one line each, the spine lane); and
  `src/PlayMap.Engine/Host/NetworkHost.cs` (`Stagewatch()`'s view, the `PairingChanged` subscription, and the two `LINK STAGEWATCH`
  replies); and the `LinkLight` arm of `src/PlayMap.App/ViewModels/MainViewModel.cs` (with its two callers' arguments, which hand it
  the link whole so it reads `paired`), with the tests above. `NetworkHost.cs` lies outside the leave's list for this batch: `paired`
  and the `held` state are computed there and nowhere else, and the source design (peers-not-screens PM-2) names those lines; the leave
  names the file for fix-showbus-identify, fix-showbus-keys and fix-peerlink-core, and no round-3 package owns it. The leave names
  files; the owner extended it on 2026-10-26 to `NetworkHost.cs`, for the change as 616922a made it, and to the `LinkLight` arm alone
  of `src/PlayMap.App/ViewModels/MainViewModel.cs` (the desk's link lights, the regression this entry names). No verb, catalogue row,
  STATE key or fixture moves (`tests/fixtures/state/main.json`'s `links.stagewatch` is `{"state":"off"}`); `links.stagewatch.state`
  gains the value `held`.
- Papers notes for the integrator:
  - `docs/WIRE.md`, STATE `links`: `stagewatch.state` is live, stale, connecting, down or `held` (Stagewatch refused this node's key, its
    hold runs and no connection is up; Show Bus 1.3 §13.16's word); `stagewatch.paired` is Stagewatch's answer for the key — its
    node-link verdict, or a keyed 2xx from a Stagewatch that sends none — and true for a live link with no key set once its first
    message is read; `stagewatch.detail` is `key refused — <Stagewatch's words>` while a refusal stands. `LINK STAGEWATCH`'s ended row
    says "on a node link" (or "as a screen").
  - `docs/SHOWBUS-NODE.md` §2 and §3: the Stagewatch link dials `/ws?node=<id>&t=playmap&cid=<cid>&page=/playmap&detail=1`, is a show
    app (never a screen) to a 2.18 Stagewatch, reads its verdict first, sends nothing keyed before it, collects approvals only once
    paired, holds a refused key 60 s (or its `retry`, at most an hour) before any keyed call or dial, and waits a 429's `Retry-After`.
    The fix-showbus-1.3 batch takes that file.
  - `docs/ARCHITECTURE.md` (the Stagewatch link, "as a screen (`cid`, `page=/playmap`)"): as a show app on a node link (`node`,
    `t=playmap`), with the `cid` and `page` an older Stagewatch reads.
  - The Companion module's `stagewatch_link` variable passes `held` through as it is; no fixture moves.
  - No verb or desk control moves, so `README.md` and `docs/ROADMAP.md` have nothing from this batch.
- Open:
  - The demo engine (`src/PlayMap.App/Link/FakeEngineLink.State.cs`, the desk package's) writes a Stagewatch it is told to follow as
    live with no `paired`, so on the demo node that light is amber, where a real node, whose STATE says `paired`, draws it green once
    Stagewatch answers. The field there (`paired` while linked, as its Patterns link writes it) is the desk package's, outside the
    leave.
  - Beside the amber light of a live link that is not paired, the network pill's tooltip (`MainViewModel.NetworkTip`) and the Links
    drawer say the state word alone ("Stagewatch: live"): the desk's `LinkState` does not read the link's `detail` (`key refused —
    <Stagewatch's words>`), which preflight's row and the context's item carry. Words for it are the desk package's; the leave is the
    arm alone.
  - The three readers draw a link that is not heard apart: the desk's status bar draws stale and connecting amber, preflight
    (`LinksCheck`) draws both red ("not heard"), and the context draws stale amber and connecting red. This batch moved none of those
    arms: the owner's leave gives it the desk's arm for `held` red and a live link not paired amber, the desk's other words are the
    desk package's, and which light a link not heard takes in every reader belongs with fix-peerlink-core's state set and its lights.
  - A refused key's hold lives in the link: a restart, a `LINK STAGEWATCH` or a hello that moves the link starts a new link that
    dials at once and proves the key again. Show Bus 1.3 §13.15 keeps the hold with its end in wall time across a restart, and returns
    the redial's count to 0 only after a verified link stayed up `peerlink.stable.ms`; here the count returns to 0 at every clean
    end. Both are the PeerLink core's (fix-peerlink-core), with the operator's *Link again now* and §13.16's `refused` for what a
    person must act on.
  - `held` is red in preflight, the context and the desk's status bar (`MainViewModel.LinkLight`) whenever it stands; §13.16 draws
    it red only when the show needs the link, else amber. PlayMap has no rule yet for which links a show needs (every link it follows
    is taken as needed, as `down` is); fix-peerlink-core brings the state set and its lights whole, and its words reach the desk's arm
    too, where a word the arm does not know (§13.16's `refused` among them) is drawn grey (off).
  - fix-showbus-keys left "a Stagewatch link does not remember that its Stagewatch answered plain" for this batch; it moves to
    fix-peerlink-core, whose redial hygiene decides when a remembered plain answer is forgotten. Each dial still pays the TLS answer
    deadline first.
  - A node link Stagewatch refuses before the upgrade (HTTP 400: this Stagewatch's own id, a bad id or kind) ends the dial with the
    status alone: the client's WebSocket does not read a refused upgrade's body. A 403 named as Require HTTPS stays with the
    typed-address batch after round 3 (G31's rest).
  - A keyless link to a 2.18 Stagewatch with a viewing code set is refused, held a minute and dialled again: a node link gives the
    viewing code only with a key, so such a node reads no timer until it is given one.

## Integrator notes from the round-2 fix batch (fix-showbus-1.3)

- Done: PlayMap carries Show Bus 1.3 and its kit, says the 1.3 hello and hears by 1.3 §2, and its node page and fleet paper say
  what is true (gaps G38, G40, G35's papers, G30's words, G22's words — never paste a window's address; spec-1-3 M1,
  patterns-playmap-side PM-F5, peers-not-screens PM-3 and playout-links' doc rows).
  - `docs/SHOWBUS.md` is Stagewatch's master byte for byte, header included, as its last change left it (Stagewatch's ec8ad25,
    Show Bus 1.3 final): the body hashes to 9ca83889a3735eba9dd948a53be3045b9cd1855c68a3682d5e734adf8f901fd5, which the header's
    Body line prints, and `tools/showbus/peerlink-peer.mjs`, the scripted peer, byte for byte, hashes to §14's
    `peerlink.peer.sha256`, f36847cfebeee05e9e76fa4f2071a4c205a544fddb0231c247c6975893dabc28. The header is the master's, so it
    reads as the master does today ("Landed (§14): Stagewatch", PlayMap keeping no copy until its copy lands and the Landed line
    names it). `tools/showbus/.gitattributes` keeps the peer LF on every checkout: its hash is byte for byte, and a Windows checkout
    that converts line ends would change it (the body is read with CRLF as LF, as §14.5 and the master's script read it).
  - The hello is 1.3's (§2, §14): `proto` 3 (`ShowBusConstants.Proto`); at most 1200 bytes as sent (`HelloMaxBytes`, which was
    2048, the reader's bound, used as the sender's); its name and host by §2's rule (`ShowBusHello.NameOf`: no control characters,
    at most 64 UTF-16 units, never ending inside a surrogate pair), and cut to 32, 16, 8 and then no characters until it fits
    (`ShowBusHello.Fitted`, the sender's last step after it sets its `inst`). It is written as UTF-8
    (`JavaScriptEncoder.UnsafeRelaxedJsonEscaping`), so a name in any script costs its own bytes rather than six a character, and
    `build`'s `+` rides as itself (the default encoder wrote `\u002B`). The doors and caps are as before: open doors only, 16 caps,
    each a §14 `cap` row that names `playmap` (neither `peerlink` nor `window-draw`, which PlayMap does not offer yet).
  - The reader (`ShowBusHello.Parse`) takes a datagram up to 4096 bytes (`HelloReadBytes`, at least §14's `hello.read.bytes`) and
    keeps its first 32 caps of §2's shape (it kept 16 of any 1–32 characters), at most 8 doors with token names, its name and host
    whole up to 64 characters with control characters dropped, and an `inst` only of 8 lowercase hex. A datagram the JSON reader
    takes but no hello reader can read out is no hello, and `Parse` never throws on one: a `v` that is a number but not a whole one
    (`GetInt32` threw `FormatException`), and a string or a property name that escapes a lone surrogate or holds bytes that are not
    UTF-8 (`GetString` and `JsonProperty.Name` threw `InvalidOperationException`: `t`, `id`, `name`, `host`, `inst`, `tls`, `build`,
    a cap or a door's name). The listener reads every datagram through a guard (`HelloService.Read`) that drops one the reader
    faults on, counted with the others dropped, so no datagram ends its loop. Before, one such datagram of 60 bytes from any host on
    the LAN ended the hello's listen loop, nothing restarted it, and the node heard no hello until it restarted: no Stagewatch
    followed, no fleet, sync or backup peer found, no conflict marked.
  - The table (`PeerTable`) keeps at most 128 ids (`PeersMax`); a hello from a new id past that, none past the forget time, is
    dropped, `Hear` says so and the hello counts it with the dropped datagrams. Per id it keeps every address heard within 6 s, at
    most 4 (`PeerAddresses`), a new one past that taking the place of the one heard longest ago, never of the one dialled
    (`ShowBusPeer.Addresses`, newest first). `ShowBusPeer.Address`, the address to dial, stays while it is still heard and moves
    only once it goes stale; an address change alone is not `Changed` but the new `PeerChangeKind.Moved`, raised only when the
    address to dial moves (the fleet monitor, which takes every change but `Forgotten`, re-reads its dial from it). A node heard on
    the network and on this machine raised `Changed` on every other hello before (the address flipped), and with it a facts push.
    The peer's `Hello` is the one last heard at the address dialled, so the certificate a link pins from it (`StagewatchLinkOptions.
    FromPeer`) is that address's own.
  - Two nodes, one id: an `inst` heard within 6 s that comes back after another (A, B, A; A, B, C, A), or, from nodes that send no
    `inst`, a second host within 6 s, marks the id in conflict (`ShowBusPeer.Conflict`, `PeerConflict.Words`: "two machines say they
    are 3f9c2a1b7d0e: FOH-PC at 10.0.0.5 and FOH-PC2 at 10.0.0.7"); 60 s without an alternation clears it (`ConflictClearMs`, in
    `Sweep` or the next hello). A restart (A, then only B) and a run of restarts are never one. A hello of this node's own id from
    another process (the hello's own `inst` is still how its own hellos are known) is marked at once, "… this node and RACK-2 at
    10.0.0.7". The mark is the two senders (`PeerConflict.SenderA` and `SenderB`: each one's `inst`, or its host when it sends none;
    none for this node), never their addresses (§2: one `inst` from two addresses is one node): while both are heard within 6 s it
    keeps the words it first said, so the same two machines taking turns from another of their addresses (a second engine on this
    machine heard on 127.0.0.1 and on the LAN broadcast), or a third copy taking turns among them, change nothing a reader is told.
    It raises `Changed` when it stands, when one of its two goes unheard and another pair takes its place, and when it clears;
    compared by address, as the mark first was, an id heard at two addresses raised `Changed` and a facts push at every hello.
    `Live(kind)` leaves out an id in conflict, and the network host's Stagewatch follow reads `Live` alone: it follows no Stagewatch
    so marked, and matches no typed address to its hello (the typed address is then met as itself, pinned by the address); a link
    it already has keeps running. The readers that find a PlayMap peer by `Snapshot()` still find one in conflict (Open, below).
  - The network host shows the mark: STATE's `peers` draws a peer in conflict amber with the mark's words as its headline
    (`NetworkHost.Peers`, which sets `PeerView.Conflict`). The context lists no peer row for an id in conflict, nor for this node's
    own id, and at most `context.peers` rows (`ShowBusConstants.ContextPeers`, 32; it listed every peer the table held, as many as
    128 now) — Show Bus 1.3 §6; another process saying this node's id is the context's amber `bus:hello` item with the mark's words
    instead, as Stagewatch shows its own clash. A Stagewatch whose mark clears is followed if no Stagewatch is (`OnPeer` takes
    `Changed` as well as `Added`).
  - `docs/SHOWBUS-NODE.md` is rewritten for 1.3: the hello example is what the builder says for its inputs (it had no `sync` door and
    `proto` 1, and now a test holds it); the hearing rules; §2's rows — Stagewatch's Patterns integration pairing by proof (2.18), the
    node link (a show app, never a screen; the verdict read first; a 2.18 Stagewatch sends it no screen command, an older one's
    `identify` and `reload` are journal rows and only `redirect` picks the timer's view), triggers needing `X-PlayMap-Token` over
    https or a trusted address (G30), approvals only once paired, Patterns' Lines devices taken by address only because they do not
    pair by proof (G35: the page said they did), 9941's `STATE` and `CONTEXT` before pairing as §8.3's named exemption, and never
    pasting a window's address; §3's links as fix-showbus-keys and fix-showbus-node-link left them; §5 answered item by item.
    `docs/FLEET.md`'s P1–P3: P1 is the contract's (§14's kind row), P2 and P3 Patterns' own, planned with its Show Bus node devices
    and not built; the 64-command cap is answered by §6's 256, which Patterns' reader keeps since its round 91.
- Tests:
  - `ShowBusSpecTests` (Core, new, `tests/PlayMap.Core.Tests/Bus`), reading this tree alone: the copy has no BOM, its body (from
    `## 1. Rules every node follows`, CRLF as LF) ends in one line end and hashes to the pinned `BodySha256`; the header prints that
    hash once in the master's exact Body line and has one Landed line, and neither line is in the body; §14 pins `PeerSha256` once
    and the scripted peer's bytes hash to it (each failure says to copy the master byte for byte and pin its numbers); the
    ```showbus block is ASCII rows of one-space words, every name once but the five rows that take one a word, every value a whole
    number but the four word rows, revision 1.3; Core's constants are the block's rows (`proto`, the hello's ten, the hearing's six,
    the link's beat and redial, the clock's window and apart time, `context.peers`, the redial's jitter by `Liveness.RedialMs`); the
    kind rows name
    PlayMap, Patterns and Stagewatch; every one of `PlayMapCaps` is a `cap` row for `playmap` of the cap shape, and none is `peerlink`
    or `window-draw`; `Parse` keeps 32 of 42 caps (two of the wrong shape left out), 8 of 10 doors, a 64-character name of emoji
    pairs whole and a 65-character host cut to 64, an `inst` only of its shape (four wrong ones dropped), no control character, and
    takes a datagram of exactly `hello.read.bytes`; a fitted hello of five worst names (three-byte, emoji, quotes, unassigned and line
    separator characters, 80 each) is within `hello.bytes` and reads back, an ordinary one is sent whole with its `ü` as UTF-8; the
    ```peerlink vectors Core answers hold (7 redial waits by `Liveness.RedialMs`, 3 legacy proofs by `Pairing.Proof`, 2 nonces of
    another shape refused by `Pairing.IsNonce`), every case is one of the twelve §13.19 names, and the two legacy codes whose
    canonical form refuses them are counted as the PeerLink core's.
  - `HelloTests` (Net): PlayMap's hello against the copy's block — `proto` the row's, kind `playmap` a row, every cap a `cap` row for
    `playmap` and every door a `port` row, within `hello.caps` and `hello.ports`; four worst names within `hello.bytes` once fitted,
    names within `hello.name.chars`; 64-character name and host sent whole; the sender's `inst` of `hello.inst.chars` hex.
    `docs/SHOWBUS-NODE.md` §1's example equals what the builder makes for its inputs (as JSON). The table: an address flip raises
    only `Added`, the dial stays while heard and `Moved` (never `Changed`) once it is stale; a fifth address takes the oldest's
    place, never the dialled one's, and the peer's certificate is the dialled address's; A, B, A marks the id with both machines named,
    takes it out of `Live`, raises one `Changed` over four more alternations, stands at 58 s and clears past 60 s with a `Changed`;
    a restart and a run of restarts are no conflict, A, B, C, A is; no `inst` and two hosts is one, one host from two addresses is
    not; another process saying this node's id is marked at once; A heard at 127.0.0.1 and 10.0.0.5 taking turns with B at 10.0.0.7
    for five rounds is one `Changed` with the first words kept, a third copy among them raises nothing, and another process saying
    this node's id from two addresses is one `Added`; 128 ids are taken, the 129th refused until the others are forgotten. Eleven
    datagrams no reader can read out (`v` 1.5 and 1e40; a lone surrogate escaped in `name`, `t`, `inst`, `host`, a cap, a door's
    name and `build`; a raw 0xFF and an encoded surrogate in `name`), sent one by one through the live socket, are each counted
    dropped, the next hello is heard (heard 1), and `Parse` says null for each.
  - `PeerConflictTests` (Engine, new): on a running node, real datagrams on its hello port. A, B, A turn the peer amber in STATE with
    the mark's words, live, and out of `Live`, and the context has no peer row for it nor its words; a hello of the node's own id
    from another process is amber in STATE, "this node and RACK-2 at 127.0.0.1", no peer row of the context, and the context's amber
    `bus:hello` item with those words; a Stagewatch heard A, B, A on the node's own clock is not followed (`LINK STAGEWATCH ""` ends
    "none is heard yet" and no link starts), stands with only A heard every 2 s to 58 s, and is followed once its mark clears past
    60 s; forty peers are forty rows of STATE's `peers` and 32 of the context's.
  - Each fix was reverted in turn with the rest kept and the tests above failed: `Parse` without its `InvalidOperationException`
    arm (the datagram test, at `Parse`), and with the listener's guard gone too (the listener dies at the third datagram); `Live`
    with conflicts in (both Stagewatch and table tests); the mark replaced at every alternation (the two-address test); `OnPeer` on
    `Added` alone (the Stagewatch is never followed); the context's peers unfiltered (the three context tests).
  - `EyeContextTests` (16 caps sent, within the bytes) and `WireAndBusTests` (the hello read back) pass unchanged against the new
    bounds; `HelloMaxBytes` is now 1200, so both hold the hello to the sender's 1.3 limit.
- Files: the owner's leave for this batch names `docs/SHOWBUS.md` and `tools/showbus/` (new), `src/PlayMap.Net/Bus/HelloService.cs`,
  `docs/SHOWBUS-NODE.md`, `docs/FLEET.md` and this file, with the tests (`tests/PlayMap.Core.Tests/Bus/ShowBusSpecTests.cs` new,
  `tests/PlayMap.Net.Tests/HelloTests.cs`, `tests/PlayMap.Engine.Tests/Host/PeerConflictTests.cs` new). Three source files lie outside
  the leave's list: `src/PlayMap.Core/Bus/ShowBus.cs` (the reader's caps, doors, names and `inst`, its fail-closed read, the hello's
  encoding and fit, and the 1.3 numbers with `ContextPeers`: the reader the leave calls `HelloService` parses there),
  `src/PlayMap.Net/Bus/PeerTable.cs` (the 128 ids, the addresses, the sticky dial and the conflict mark live in the table
  `HelloService` fills), and `src/PlayMap.Engine/Host/NetworkHost.cs`, two hunks only: `Peers()`'s conflict arm (the amber row and
  `PeerView.Conflict`) and `OnPeer`'s `Changed`. The plan's own words for this batch ("the reader keeps 32 caps and 128 peers,
  speaks proto 3, follows the address rule and shows conflicts") are code in those files, not in `HelloService.cs`; spec-1-3 M1,
  this batch's source, names the first two; the leave names `ShowBus.cs` for fix-peerlink-core and `NetworkHost.cs` for
  fix-showbus-identify, fix-showbus-keys, fix-showbus-node-link and fix-peerlink-core; no round-3 package owns any of the three and
  none is a spine file. The leave names files, so this batch asked the owner to extend it to these three — `NetworkHost.cs` for those
  two hunks alone — before it merges; the owner extended it so on 2026-10-26. Two spine files change through the spine lane (§5.7),
  as fix-media-page-import and fix-showbus-node-link changed theirs, named in the batch's commit as the lane's amendment rather than a
  "Spine:" commit of their own: `src/PlayMap.Engine/Seams.cs` (`PeerView` gains the init-only `Conflict`; its positional shape and every caller are unchanged)
  and `src/PlayMap.Engine/ContextBuilder.cs` (the context's peers line: no row for an id in conflict or this node's own id, at most
  `ContextPeers`, and this node's own clash as the `bus:hello` item; five lines where one was). No verb, catalogue row, STATE key or
  fixture moves (STATE's `peers` fields are unchanged; a peer in conflict is a value of them; the context gains a row-less peer and
  an item kind, `bus`, only while a clash stands).
- Papers notes for the integrator:
  - `docs/WIRE.md`, STATE `peers`: a peer two running nodes say (or another process saying this node's id) is `"light":"amber"` with
    its `headline` "two machines say they are <id>: <host> at <address> and <host> at <address>" ("this node and …" for this node's
    own id), the words first said while the same two machines are heard. `CONTEXT`'s `peers`: no row for an id in conflict or for
    this node's own id, at most 32 rows; another process saying this node's id is an amber item `bus:hello` (kind `bus`, label "Show
    Bus hello") with the same words. The plan's "WIRE adds `refused` to `links.stagewatch.state`": fix-showbus-node-link published a
    refused key as `held` (Show Bus 1.3 §13.16's word) and its notes give WIRE that row; `refused` stays §13.16's word for what a
    person must act on, which fix-peerlink-core brings. Nothing more from this batch on that row.
  - `docs/ARCHITECTURE.md` §7, the hello: `proto` 3, at most 1200 bytes, names and hosts at most 64 characters; the reader keeps 32
    caps, 128 ids, every address of an id with the dialled one sticky, and marks two nodes saying one id.
  - `README.md`, "Talking to Patterns and Stagewatch": Patterns draws PlayMap lit once its Show Bus node devices read PlayMap's
    context (P1 is now the contract's; P2 and P3 are planned on Patterns' side, `docs/FLEET.md`), not "once it takes a patch"; its
    Lines devices drive PlayMap from a trusted address, since they do not pair by proof; Stagewatch's Patterns link pairs with
    PlayMap's token by proof.
  - `docs/ROADMAP.md`: nothing moves; the Show Bus 1.3 copy is in this tree from this batch.
- Open:
  - The master's §8.3 still lists "`proto` 1, and its hello reader's limits (§2) — ends with its 1.3 copy" among what PlayMap does not
    keep yet; this batch ends it. The words are the master's: Stagewatch's next release takes them and names Mapper on its Landed line
    (SW20.14), and this copy follows it byte for byte with both hashes. §8.3 also does not say that PlayMap's own context reader
    (`Core/Bus/ShowContext.Parse`) keeps 64 commands where §6 asks a reader that keeps commands to keep 256 — the integration pass's
    file (round 3 §5.6 item 7); a note for the master's next release too. Stagewatch's `tools/showbus-copies.sh`, run read-only, says
    "Mapper not landed: not compared" today; run from a scratch copy of the master whose Landed line names Mapper (its body
    unchanged), it says "Mapper holds the master".
  - The fleet board's view (`Engine/Fleet/FleetNetworkView.cs`) gives a PlayMap peer whose HEALTH it reads that health's light and
    headline, over the network host's: a PlayMap id in conflict that the fleet also reads shows its health in STATE's `peers`, not the
    mark (its `with` keeps `PeerView.Conflict`, so the context still lists no row for it). The file is
    outside this batch; the next batch that edits it keeps the mark's amber and words (the fleet monitor keeps its subscription to the
    address dialled, a door that is not a PeerLink, §8.3).
  - A link's own state for an id in conflict (§13.15.3: `held`, refusal `conflict`, dialled again when the mark clears) is the PeerLink
    core's (fix-peerlink-core); here the network host's Stagewatch follow dials no new link to an id in conflict and follows again once
    the mark clears.
  - The readers that find a PlayMap peer by the table's `Snapshot()` still find, and dial, an id in conflict: the network host's
    `FindPeer` (`SYNC FOLLOW`'s leader and the clock it asks, `ClockOf`) and `FetchAsync` (`MEDIA FETCH`), `SyncNode.FindPeer` (the
    follow's rejoin of its leader by id, `Engine/Sync/SyncNode.cs`), so a cloned id is followed as a sync leader, which takes the clock,
    the transport and the air from whichever machine's hello the table holds at the dialled address; the fleet monitor
    (`Net/Fleet/FleetMonitor.cs`, through `Engine/Fleet/FleetExtension.cs`'s table), which subscribes to a PlayMap peer's HEALTH
    whatever its mark; and `BackupNode`'s peer lookups and its fetch (`Engine/Fleet/BackupNode.cs`). §2 asks that no new link is
    dialled to an id in conflict while the mark stands. Each is outside this batch's leave and its narrowed `NetworkHost.cs`
    ask; the batch that next owns each file gates its lookup on `ShowBusPeer.Conflict is null` with words naming the mark
    (fix-peerlink-core for `NetworkHost.cs`), with a test that hears A, B, A and is refused.
  - The ```peerlink vectors Core does not answer yet — `canon`, `key`, `proof`, `refuse`, `parse`, `liveness`, `errms`, `clock`,
    `outcome` and `machine`, and the two legacy codes whose canonical form refuses them (`Pairing.Normalise` reads a no-break space as
    a space and keeps a byte order mark, so the 1.1 proof would answer both) — and §13.20's scenarios against the scripted peer are
    fix-peerlink-core's, which brings the PeerLink core they run against.
  - A peer heard from 127.0.0.1 or from one of this machine's own addresses is not yet dialled at 127.0.0.1 first (§2 says a reader
    may); every link dials the address its hello came from.

## Integrator notes from the round-2 fix batch (fix-proposal-sink-deadline)

- Done: the approval desk's request limit is a deadline on the sink's own clock, and an offer that ends without the desk's answer
  is never said as one the desk did not take. Windows CI run 466 failed
  `StagewatchSinkTests.TheDeskSeesALinkWithoutItsTokenAndTheNodeRunsItsOwnRecordOnce` (Forwarded expected, Pending found): the
  sink's client had a fixed 10 s limit on the machine's clock (`HttpClient.Timeout`), and `ProposalQueue.OfferAsync` makes one offer
  and takes any exception as "did not take … it stays on this node's list", leaving the proposal Pending; a loaded runner held one
  loopback POST past 10 s. A scratch reproduction against the sink as it was (a Kestrel desk that records the offer at once and
  answers after 10.5 s) gave Pending and "did not take ap1 (The request was canceled due to the configured HttpClient.Timeout of 10
  seconds elapsing.)" while the desk held p1, on the machine's clock and on a clock that does not move alike. The product does the
  same once the sink is switched on (no host does so yet: the ops integration's "StagewatchProposalSink not switched on" item above
  stands): a desk that records a proposal and answers late holds it while the node lists it Pending as not taken.
  - `StagewatchSinkOptions.Time` (a `TimeProvider`, the machine's when none is given) is the clock every request's deadline runs on;
    `StagewatchProposalSink.RequestDeadline` is the 10 s, named, and `NoAnswer` its words ("no answer within 10 s"). The client
    keeps no limit of its own (`Timeout.InfiniteTimeSpan`): each request (the offer's POST, the pull's collect GET and result POST,
    and its read of this node's proposals) runs under a `CancellationTokenSource(RequestDeadline, Time)` linked to its own token,
    from its send to the last byte of its answer (`AskAsync`). Once the deadline has passed and the caller's token has not stopped
    the request, whatever the request ends on is the deadline's, thrown as a `TimeoutException` in those words; a stop ends the
    request as its own. So a pull the sink's stop ends is said by nobody, as before, and a pull cut at the deadline says
    "Stagewatch at … could not be read: no answer within 10 s" and asks again at the next pull.
  - An offer that ends without an answer the node can use throws words that leave open whether the desk holds it: cut at the
    deadline, "no answer within 10 s; the desk may hold it" (`TimeoutException`); failed once sent, "no answer (<the failure>); the
    desk may hold it" (`HttpRequestException`); stopped, by its caller or by the sink let go with it in flight, "stopped before the
    desk answered; the desk may hold it" (`OperationCanceledException`, with the caller's token), and so is one whose stop lands
    after its deadline has reached the request but before the request has ended (the stop is the caller's). In a pull the two end
    alike: `PollOnceAsync` leaves whatever a stopped pull ends on to the loop, which ends it silently, so only an offer's words tell
    them apart. Nothing in the product gives the sink a clock (only tests switch it on), so a node that switches it on has its
    requests cut at 10 s on the machine's clock, as before, in the new words.
  - Only a refusal is said as one the desk did not take: a 4xx, as before ("… did not take apN: <status> <error>", the sink's own
    `Problem` and journal row, null to the queue): the desk said so. Any other status that is not success (a 5xx, a redirect not
    followed) throws "the desk answered <status>[: <error>]; the desk may hold it", and a success without an id the node can read
    (none, one past 64 characters, an answer that is not JSON) throws "the desk answered <status> without an id the node can read;
    the desk may hold it" (both `HttpRequestException`, with the status). Before, the first was said as a refusal, and the second
    left the proposal Pending with no word (no id, or one too long) or reached the queue's frame as the JSON reader's own words.
    Stagewatch's `POST /api/proposals` answers 201, 400, 403 or 404, so a 5xx is a fault at the desk or on the way to it, which does
    not say the desk did not record the offer, and a 201 says it did.
- Tests:
  - `StagewatchSinkTests` (Engine): every sink in the file runs its deadlines on a `ManualTime` (`tests/Shared`) that only a test
    moves. The two Kestrel-backed tests (`ProposalsGoToTheDeskAndItsDecisionsComeBack`,
    `TheDeskSeesALinkWithoutItsTokenAndTheNodeRunsItsOwnRecordOnce`) and the in-memory desks' tests (the late refusal as the stop is
    taken, the throwing callback on the stop, the two changes of desk, the client that fails as no pull expects, the closed port)
    never move it, so no request of theirs is cut however slowly the runner answers; before, the in-memory desks' held requests ran
    under 10 s on the machine's clock, as under the client's limit before this batch. What they assert is unchanged.
  - Every wait on the runner in the file (`OpsRig.Eventually`, through the class's own `Eventually`) is given `Patience`, 30 s, the
    budget the file's waits on a task already had; it was the 10 s default, the size of wait a loaded runner overran in run 466. A
    passing run never waits it out.
  - New `AnOfferCutAtItsDeadlineMayBeOnTheDeskAndALateAnswerBeforeItForwards`: the fake desk can hold its answer to each proposal it
    records (`FakeApprovalDesk.HoldAnswers`, `Held`). With the clock moved to a tick before the deadline the offer still waits and
    its deadline is the only timer on the clock; one tick more and the proposal is Pending, on the node's list, with a journal row
    that carries "(no answer within 10 s; the desk may hold it)" while the desk holds p1. A second offer whose answer comes 10.5 s
    later on the runner, the clock not moved, is Forwarded as p2.
  - New `APullCutAtItsDeadlineSaysTheDeskCouldNotBeReadAndAStopSaysNothing`, against a desk that never answers (`SilentDesk`): a
    tick before the deadline the sink says nothing; at it, "… could not be read: no answer within 10 s"; the next pull asks again,
    and letting the desk go while that one waits keeps the words and throws nothing.
  - New `AnOfferItsCallerStopsIsSaidAsStoppedThoughItsDeadlineCameFirst`, against a desk that holds an offer's end past its cancel
    (`HeldOfferDesk`): the deadline reaches the first offer's request, the caller's stop lands, then the request ends, and its row
    says "(stopped before the desk answered; the desk may hold it)"; a second offer stopped while its deadline waits says the same,
    and no deadline is left on the clock.
  - New `OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk` (six cases, `AnsweringDesk`): a 403 is the sink's
    "… did not take apN: 403 <error>" with no "may hold it"; a 503 with an error, a 502 without one, and a 201 with no id, with an id
    of 65 characters or with an answer that is not JSON each leave the proposal Pending with the sink's words in the queue's row and
    no refusal said by the sink. `ADeskThatDoesNotAnswerLeavesTheProposalOnTheNodesOwnList` now also holds the closed port's row to
    "(no answer (<the failure>); the desk may hold it)".
  - Both of the implementer's new tests failed against the sink as it was (the option and the named deadline added, unused): the
    offer test at its first look at the clock, the pull test after its wait for a deadline on the clock. With the fix, each part
    reverted in turn with the rest kept made a test fail: the client's 10 s limit back (the offer test's second offer Pending), the
    deadline unlinked (both), the pull's catch without `TimeoutException` (the pull test: the pull ended as one no pull expects), the
    offer's cut thrown in the deadline's words alone (the offer test's journal row), the cut told apart without the caller's stop
    (`when (deadline.IsCancellationRequested)`: the stop test's first offer said "no answer within 10 s"), every status that is not
    success said as a refusal again (the 503 and 502 cases) and a success without an id answered as null again (the three 201
    cases); the 403 case passes under each.
  - The real-time waits left, and why. The offer test's fixed wait of about 10.5 s (`RequestDeadline` + 500 ms) is deliberate: it is
    the only test that catches the client's own 10 s limit coming back (with it back, the second offer is cut at 10 s on the machine's
    clock), and it adds about 10.5 s to each Engine run. Loopback round trips to the Kestrel desk and the pulls' turns are bounded by
    `Patience` or a 30 s wait on a task. The closed port's refusal is the system's own (about 2 s on Windows loopback). The short
    waits that something does not happen (200 ms that a line is answered once, 200 ms that a failing client was asked once, 500 ms
    that a change of desk waits for the old pull) can pass when the runner is slow but never fail because of it.
- Files: the leave's two, `src/PlayMap.Engine/Assistant/StagewatchProposalSink.cs` and
  `tests/PlayMap.Engine.Tests/StagewatchSinkTests.cs`, and this entry. No verb, catalogue row, STATE key, fixture or other paper
  moves: the sink's `Problem` reaches no STATE reader, and the queue's journal row is the only reader of an offer's words.
- Open:
  - The queue's frame words. `ProposalQueue.OfferAsync` (`src/PlayMap.Assistant/Proposals.cs`, outside this leave) wraps every
    exception an offer throws as "the approval desk <name> did not take <id> (<the sink's words>); it stays on this node's list", so
    the journal row still opens with "did not take" around "no answer within 10 s; the desk may hold it". An ask for the batch that
    next owns `Proposals.cs`: a frame that does not say the desk did not take the offer (e.g. "the approval desk <name> gave no
    answer for <id> (…); it stays on this node's list"), held by a test whose desk holds its answer and that asserts the row does
    not say "did not take".
  - A proposal the desk may hold. Pending on the node after a cut, it can be approved on the node while the desk still shows it,
    and the desk's approval of it is collected by the pull as another app's line (the desk's shown copy, a line with secret words
    refused): a line without secret words can run twice. The correlation id a pull could match a late offer to the node's own record
    by (to complete or withdraw it) is Show Bus §11's to name, not this batch's; until it is, the words say the desk may hold it.
  - A connection never made (`HttpRequestError.ConnectionError`, the closed port) is said as "the desk may hold it" too, though such
    a request never reached the desk. Saying it as one the desk does not hold is a stronger claim than the owner's words for a failed
    offer allow, and it rests on how a handler classes its failure (a host's pinning handler, a proxy on the way); the owner's call.
  - A result whose POST is cut or fails leaves the node's record Forwarded although the line ran, and the result is not sent again:
    the record is completed after the desk's answer, and the collect does not hand the item over twice. §11 owes a result until the
    desk takes it (13.12.9); pre-existing for any failure of that POST, the deadline adds the cut to it.
  - A collect the desk refuses sets "… would not hand over this node's approvals: <status>", which the same pull's end clears, and a
    pull that asks the desk nothing (no collect, nothing forwarded) clears an offer's refusal words: `Problem` reads "" with no
    answer from the desk behind it. It reaches no STATE reader yet. Answered, not taken, by fix-small-test-items: read to a product
    defect (the pull's `Problem = ""` clears an offer's refusal); put to the owner there, the test left as it is; see that entry.
    Taken by fix-sink-refusal-words (the owner's answers of 2026-11-17, item 1): the offer's refusal and the pull's own problem are
    kept apart, a pull that asks nothing changes neither, and a refused collect stands until a pull has its approvals handed over;
    see that entry.

## Integrator notes from the round-2 fix batch (fix-peerlink-core)

- Done: PlayMap carries Show Bus 1.3 §13's PeerLink core, and its two dialled links (the line wire's `WireClient`, which the Patterns
  link, the desk's engine link, the mirror link and the sync anchor follower run on, and the Stagewatch link) keep §13's hygiene at
  level 0 — none of them speaks LINK yet (owner answer M-PMX; the train's PM-6).
  - The core: `src/PlayMap.Core/Bus/PeerLink.cs` (new, the runtime only) is Stagewatch's `src/Timer.Core/PeerLink.cs` as its 6f5f71c
    (SW19.2c) left it, alike in behaviour so one ```peerlink block holds both: the canonical code form, K, kid, the transcript, both
    proofs, the lid, S and an enrolled K, the level-0 proof (13.6.8: `LegacyKey`, `LegacyProof`), the parsers, liveness, the redial
    wait, the clock's admission and quality, request ids (13.12.1), 13.12.3's table, the connector machine (13.16,
    `PeerLinkConnector`), `PeerClock` and `PeerReceipts`. What differs from the master: the numbers both keep have one home
    (`RedialFirstMs`, `RedialMaxMs`, `ClockWindow`, `ClockApartMs`, `PeerStaleMs`, `ConflictClearMs` read `ShowBusConstants`); j's
    generator is `Pcg32` seeded from the CSPRNG (`System.Random` is fenced here); `RequestId` checks its id with its own `IsLineId`
    (Stagewatch's `CommandReceipt.CleanId` has no PlayMap twin); and three things PlayMap's links read: 13.12.9's owed reports
    (`ReportRetryFirstMs` 3000, `ReportRetryMaxMs` 30 000, `ReportRetryForMs` 1 800 000 as rows `report.retry.first.ms`,
    `report.retry.max.ms`, `report.retry.for.ms`; `ReportRetryWait(n, j)`, the redial's shape on those numbers; `ReportStillOwed`),
    `ProcessInst` (8 lowercase hex from the CSPRNG, made once per process) and `CanonRemoves`, internal, so `Pairing` reads 13.5.1's
    set from one place. The connector machine and the receipts store run in no link yet: the vectors hold them until wp4-peerlink
    wires LINK.
  - `Liveness.Of` is inclusive (13.10.3): a peer silent 6000 ms is live, 6001 through 12 000 stale, 12 001 gone (it was stale at
    6000 and gone at 12 000); `Liveness.RedialMs(n, j)` is `PeerLink.RedialWait` (n held to 0–16, j held into [0, 1)). Its readers —
    the hello table (`PeerTable`), and through it the fleet monitor, `BackupNode`, `SyncNode` and the network host — move by one
    millisecond at each edge; `Jitter.Redial` (`Net/Common/Timing.cs`) reads the core's wait (the same numbers as before, rounded
    as 13.15.1 writes it).
  - `ClockOffsetEstimator.ForShowBus()` is 13.11.2's admission on a link's Unix-millisecond stamps: the window of 8, any stamp at or
    before 0 refused, a round trip over 60 000 ms refused (60 000 kept), and t4 before t1 or t3 before t2 refused as before. Both links
    take it (every `WireClient` keeps one, so each link on the line wire). The other estimators
    (`ClockSync`'s, the phone session's, any made by the default constructor) admit as they did (`MaxRoundTrip` `long.MaxValue`,
    `RefusesUnstamped` false): their stamps are nanoseconds from their own origins.
  - `Pairing` follows 13.5.1 and 13.6.8. `Normalise` is the canonical form: it drops `-` and every space and invisible 13.5.1 lists
    (tab through CR, space, NEL, NBSP, U+1680, U+2000–U+200A, U+2028, U+2029, U+202F, U+205F, U+3000, U+FEFF) and upper-cases a–z
    only (it read a no-break space as a space, kept a byte order mark and upper-cased every letter). `Canon` is the core's (null
    unless the form is 1–64 letters and digits). `Proof` and `Verify` key a token as §7's 1.1 desks do (`PeerLink.LegacyKey`: drop
    `-`, space, tab, CR and LF, upper-case each character), so a machine-made token (A–Z, 2–9, dashes) proves the same bytes as
    before and PlayMap's own wire (`WireSession`, `HttpParts`, `Backup`) answers as it did. `Refusal(token)` says why a typed token is
    not kept: `InvisibleCharacter`, "this token holds an invisible character — retype it", for one a 1.1 desk reads apart (a
    no-break space, a byte order mark: 13.6.8 proves nothing for it); `NotLettersAndDigits`, "PeerLink pairs a token of letters and
    digits — this one reaches only an older build", for one whose canonical form is not letters and digits ("Bühne-7_a!", a
    non-breaking hyphen); null otherwise, empty included. The words never carry the token.
  - The line wire's client (`src/PlayMap.Net/Links/WireClient.cs`):
    - Request ids are `<prefix><n>-<inst>` (13.12.1): the link's prefix (`d` the desk's engine link, `pm` the Patterns link, `m` the
      mirror link, `s` the anchor follower), a counter from 1, and `WireClientOptions.Inst`, `PeerLink.ProcessInst` unless a test
      gives one, so no later process repeats an id (`pm7-3fa29c01`; at most 32 characters, which Patterns' and PlayMap's wires take).
      The counter is the process's for the prefix and inst (a static table of counters), never the link's: a Patterns link made
      again by `LINK PATTERNS` or a settings reload, a desk's engine link or anchor follower made again, and two mirror links up side
      by side never repeat an id, so an acceptor that keeps receipts (13.12.6) never answers a new command from an old record.
      A prefix or inst of another shape fails in the constructor. Pings keep `k<n>` and the proof `pair`, which no command id takes.
    - `CommandAsync(line)` returns a `WireOutcome` (id, `PeerOutcome`, words, the reply): a command never written is `NotSent` ("the
      link to <address> is down — nothing is queued; …", or "… dropped before the line was written — nothing was sent"); an answer
      is read by 13.12.3's table (`PeerLink.ReadLine`, `OK` applied and `ERR` refused when it carries no receipt); a command written
      that no answer settles is `Unconfirmed`, never failed: no answer within `ReplyTimeout` ("no answer from <address> in 30 s — it
      may have run; look at its state"), its connection ended first ("the link to <address> dropped before it answered — it may have
      run; …"), the link closed ("the link was closed before it answered — …"), or the connection broke during the write ("… dropped
      as the line was written — it may have run; …"). A command's lock orders its write against the connection's end, so one is never
      written after it was said not-sent and never said not-sent once its write began. `ReplyTimeout` is `receipt.final.ms`, 30 s
      (it was 10 s), counted on the link's clock from the write, an answer at the limit still counting — on every line-wire link,
      the doors 13.18 exempts too, so the desk now waits 30 s for its engine before a command is said unconfirmed (Papers notes).
      Nothing is sent again. `SendAsync` keeps its shape for its readers: the reply as it came, or Ok false with the outcome's words,
      an unconfirmed one's opening "unconfirmed: " (`WireOutcome.UnconfirmedWord`). A reply's Ok says the outcome: a refusal an `OK`
      carries (`OK @id {"ok":false,…}`, a refused command's repeat) comes back Ok false with the refusal's words, so a reader of the
      reply and a reader of the outcome never disagree; an answer that applied or accepted keeps its line.
    - A pong is a clock sample only when it answers one of the last 8 pings written on this connection by its id and its t1
      (13.10.2), and only one the Show Bus estimator admits; any other is counted (`UnmatchedPongs`) and taken as no sample.
    - The redial (13.15.1): n counts the dials that failed since the link was last stable, and only a connection whose pairing
      settled (OK paired, or a peer that asks no proof of a link that holds no token) and that stayed up `StableAfter`
      (`peerlink.stable.ms`, 10 s, on the link's clock) starts it over; a dial clears the last connection's stability before any
      I/O, so every dial that fails after a stable one counts. A peer that answers a line and closes is backed off to 5 s; before,
      any line heard reset the wait. A peer that asks no proof of a link holding a token settles nothing (the Patterns link does
      not follow it either: anything at its address could answer so). At level 0 a settled pairing is the nearest a link comes to
      13.15.2's verified. `Redialling` (internal) raises each wait as the link computes it, n and the wait, for the tests.
    - Stale past 6 s and dropped past 12 s (`PeerLink.StaleMs`, `DropMs`), the connect deadline `link.connect.timeout.ms` (5 s).
    - A token the peer asks a proof for that 13.6.8 does not prove (`LegacyProof` null) sends nothing and sets
      `PairState.TokenUnprovable` (new, the enum's last), logged once per run of it: "… holds an invisible character: none is sent —
      retype it."
  - The Stagewatch link (`src/PlayMap.Net/Links/StagewatchLink.cs`):
    - Only a state frame clears a stuck show (13.10.5): a beat that says the show is not live makes it stuck; a plain beat or a pong
      never clears it.
    - The side calls run apart from the beat (13.7.2): the beat task pings and checks liveness and nothing else; the side-call task
      posts the context every 5 s, collects approvals every 2 s and posts the results owed, one call at a time, each within
      `SideCallWithin` (4 s, the HTTP client's limit). A side call Stagewatch holds never holds a ping or the drop. A side call's
      fault that none of its own answers names (a reader of the node's that throws, a bug) is its own: counted on its item
      (`SideCallFaults(StagewatchSideCall.Context | Results | Approvals)`, public), logged once a connection (Warning, then Debug),
      and the lane goes on with the next call — before, it ended the lane for the connection while the beat kept the link green.
      A connection's helper that faults some other way ends with the connection and the link dials again (logged), never stops for
      good.
    - The redial is the line wire's rule: only a connection on which Stagewatch settled the pairing (its verdict for the key, or
      nothing asked of a link with none) and that stayed up 10 s starts it over; a refused connection is never stable, however long
      it stays up as a public viewer; a dial clears the last connection's stability before any I/O, so a dial that fails anywhere
      (the name, the socket, TLS, the pin, the upgrade) after a stable connection counts — before, one stable connection left every
      later failed dial at the first wait. `Redialling` (internal) raises each backoff as the link computes it.
    - A pong is a sample only when its t1 is one of the last 8 pings', and only one the Show Bus estimator admits.
    - An approved proposal runs once and its result is owed until Stagewatch takes it (13.12.9): it is remembered by the key's pin
      (or the address), its id and its `created` before it runs (`RanKept`, the last 1024 kept, never one still owed), and its result
      is posted at once, then again from 3 s doubling to 30 s (±20 %) for 30 min. A 2xx or a 409 (already reported) delivers it
      (`ResultsDelivered`); a 401, 403 or 429 starts the key's hold as the other side calls do and keeps it owed for when keyed calls
      open again; another 4xx lets it go with a log line; a 408 (a timeout, read with the 5xx by 13.12.3), a 5xx, or no answer
      tries again. A line whose command path faults as it runs, or whose connection ends as it runs, is owed as `{"ok":false}` with
      "this node's command path faulted as the line ran — it may have run; look at this node's state" (or "the link to Stagewatch
      ended as the line ran — …"), posted as any other result; before, its result stayed empty and was never posted. One owed past
      30 min is let go with a log line and stays remembered, so it never runs again. `ResultsOwed` counts what waits.
  - The network host (`src/PlayMap.Engine/Host/NetworkHost.cs`):
    - A blackout taken from the desk on a live, paired link is held once the link is no longer live and paired (13.17), and every
      reader of the link says so with its age: `links.patterns.detail` (and `clip`) read "holding Patterns' blackout since 20:14:03
      (37 s) — link lost; the desk's own word releases it, or LINK PATTERNS FOLLOW-BLACKOUT OFF" (local time; the age in s, or
      min and s), from the moment the link left live, and on a link back that is live and has not paired yet "… — the desk has not
      paired on the link back; …", the hold still counted from the loss. The desk's own word on a live link releases or keeps it as
      it says, the link live and paired again ends the hold (its word stands behind the blackout once more), and `LINK PATTERNS OFF`
      lets it go; silence never does. While the follow switch is off the air holds nothing and nothing is said held; the fact and
      the hold's start are kept, so switching it on blacks out with the words at once. The hold's start is kept by `HoldMoved`, run
      on the link's status and on the network watch (every 500 ms; the Patterns link raises nothing when its pairing settles); the
      words only read it.
    - `LINK PATTERNS <host> <token>` refuses a token `Pairing.Refusal` refuses where it is typed: "the pairing token is not kept:
      <words>"; nothing is dialled, kept or stopped, and the token is in no reply, row or STATE. A held token that cannot be proved
      reads "this token holds an invisible character — retype it — LINK PATTERNS with the desk's pairing token as it shows it; no
      proof is sent" (a 1.1 node's settings may hold one).
    - The gates PM-4 handed this batch (§2: no new link to an id in conflict while its mark stands): `SYNC FOLLOW` refuses a
      leader in conflict ("<the mark's words> — no new link to it until that clears"), `ClockOf` asks no clock of one, and
      `MEDIA FETCH` leaves conflicted peers out, refusing with "… — no new link to it until that clears, so nothing is fetched
      from it" when only conflicted ones match.
    - fix-media-page-import's ask for this file: a host `LINK PATTERNS` or `LINK STAGEWATCH` refuses as no address, and a Patterns
      or Stagewatch address in the settings that does not parse, is repeated only through `PrivateAddress.Shown`, so a window's
      address pasted there is refused as "'‹private address›' is not an address — …" and its token reaches no reply, row or log.
  - The desk's engine link stays level 0 on loopback: `EngineLinkClient` dials through `WireClient` with HELLO and §7's proof (or
    plain AUTH to this machine only, as before), speaks no LINK, and takes the ids, the unconfirmed outcome and the redial rule
    above with every other line-wire link.
- Tests:
  - New `tests/PlayMap.Core.Tests/Bus/PeerLinkVectorsTests.cs`, the master's `PeerLinkVectors` group as xunit facts against
    PlayMap's core: every row of `docs/SHOWBUS.md`'s ```peerlink block holds on it (canon, key, proof, transcript, refuse, parse,
    liveness, errms, clock, outcome, machine and the rest; at least 160 checks); the core's numbers, features and label are §14's,
    every row it keeps is read by its code beyond its declaration, and every §13 row is placed — in `PeerLink.Rows`, or named in
    `NotInCore` (22 rows a link, a desk or wp4-peerlink keeps: `peerlink.hold.disconnect.ms`, `link.sidecall.timeout.ms`,
    `receipt.late.ms` and the like, each with its keeper); and the master's checks beyond the block's proof rows (`Beyond`, at least
    60).
  - `ShowBusSpecTests`: the vectors the links' own code answers are held to it as before, and the two legacy codes a 1.1 desk reads
    apart are now refused where they are typed (`Pairing.Refusal` is `InvisibleCharacter`, `LegacyProof` null) rather than named
    for this batch. `WireAndBusTests`: liveness at 6000, 6001, 12 000 and 12 001 ms and the redial against the core's wait; new
    `ATokenIsComparedInItsCanonicalFormAndOneTypedIsTakenOnlyAsLettersAndDigits`. `NetworkClockTests`: new
    `AShowBusLinksEstimatorRefusesWhat13_11_2RefusesAndTheFineClocksAdmitsAsBefore`. `ComputeTests`' reviewed pool jobs:
    `StagewatchLink.cs` 3 (the side-call task, a wait on the wire like the other two).
  - Net (`LinkTests`, with the fake desk able to read and answer nothing, forge pongs and close on its greeting):
    `ACommandCarriesARunUniqueIdAndOneWrittenWithNoAnswerIsUnconfirmedNeverFailed` (the id's shape and inst, unconfirmed a tick past
    30 s on the link's clock and not at it, the dropped connection's unconfirmed, not-sent while down),
    `ARedialWaitsLongerForEachFailedDialUntilASettledConnectionStaysUpTenSeconds` (n 0, 1, 2 for a desk that greets and closes, the
    stable mark at 10 s on the link's clock, then 0, 1, 2 again after the stable connection, each wait inside 13.15.1's), the theory
    `APeerThatAsksNoProofSettlesOnlyALinkThatHoldsNoToken`, `LinksWithOnePrefixAndInstNeverWriteOneIdTwice` (one after another and
    two side by side: pm1–pm4), `AnOkThatCarriesARefusalIsARefusedReply`, `APongIsAClockSampleOnlyWhenItAnswersOneOfTheLastPings`
    and the theory `ATokenADeskReadsApartIsNeverProved`. `StagewatchLinkTests` (the fake Stagewatch able to answer results with
    given statuses, forge pongs and refuse every upgrade; `FakeEndpoint` able to fault on its context):
    `OnlyAStateFrameClearsAStuckShowAPlainBeatOrAPongNever`, `ASideCallStagewatchHoldsNeverHoldsTheBeat`,
    `AResultIsPostedAgainUntilStagewatchTakesItAndTheLineRunsOnce` (a 503 and a 408 tried again on the schedule, the 409 delivered),
    `ASideCallsFaultIsItsOwnAndALineThatFaultsAsItRunsIsSaidAsOneThatMayHaveRun`,
    `APongIsAClockSampleOnlyWhenItAnswersOneOfTheLastPings`, `ARedialWaitsLongerForEachDialThatDidNotStayUpUntilOneStaysTenSeconds`
    (n 0, 1, 2 for sockets closed after the verdict, stable at 10 s, then n 0, 1, 2 for upgrades refused after it) and
    `TheLinksOwnNumbersAreSection14s`. Each runs on a hand-moved clock where it counts time, and the redial tests read each wait as
    the link computes it (`Redialling`), never the time between sockets. A forged pong carries a t1 a second before the ping's,
    which the clock's admission alone would take, so only the matching withholds it.
  - Engine (`HostRig`'s fake desk can fall silent — it reads every line and answers none — and cut its connection):
    `HostNetworkTests` `ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt` (the hold's words and age past the
    stale mark — the Patterns link counts its silence on the runtime's clock in the host — the follow switch off and on, the
    connection cut two seconds on and the link back unpaired with the hold's start and age kept, then back paired with the desk's
    word standing), the theory `ATokenTypedForTheDeskIsKeptOnlyAsLettersAndDigits` (both refusals, nothing kept or dialled, the
    token in no row) and the theory `ALinksRefusedHostNeverRepeatsAWindowsAddress`; `PeerConflictTests`
    `APlayMapInConflictIsNeitherFollowedForItsClockNorFetchedFrom`.
  - Each rule undone alone, the rest kept, made one of these tests fail (each built and run): liveness exclusive again; a plain beat
    clearing a stuck show; the line wire's backoff reset by any connection; the reply limit exclusive; an unmatched pong taken as a
    sample (on either link, the forged t1 one the admission takes); a written command said not-sent at its connection's end; a 409
    not taken as delivered; the hold said while the follow switch is off; no hold words at all; the link back unpaired said as lost;
    the hold's start restarted by a link back that has not paired; a refused host repeated as typed; a typed token kept unrefused; a
    leader in conflict asked its clock; unstamped samples admitted by the Show Bus estimator; a stable mark kept across a failed
    dial (either link); a counter per link; the side-call lane without its catch-all; a line's fault leaving no result; a 408 let
    go; a peer asking no proof settling a link that holds a token; a reply's Ok left as its line said.
- Files: the leave's (M-PMX for this batch: `src/PlayMap.Core/Bus/{PeerLink,ShowBus,Pairing}.cs`,
  `src/PlayMap.Core/Time/ClockOffsetEstimator.cs`, the line wire's client — `src/PlayMap.Net/Links/WireClient.cs`, which the leave
  writes as `Net/Wire/WireClient.cs` — `src/PlayMap.Net/Links/StagewatchLink.cs` and `src/PlayMap.Engine/Host/NetworkHost.cs`), the
  tests above (`tests/PlayMap.Core.Tests/Bus/PeerLinkVectorsTests.cs` new; `Bus/ShowBusSpecTests.cs`, `WireAndBusTests.cs`,
  `Time/NetworkClockTests.cs`, `Threading/ComputeTests.cs`; `tests/PlayMap.Net.Tests/LinkTests.cs`, `StagewatchLinkTests.cs`,
  `Fakes.cs`; `tests/PlayMap.Engine.Tests/Host/HostRig.cs`, `HostNetworkTests.cs`, `PeerConflictTests.cs`) and this entry. No verb,
  catalogue row, STATE key, fixture or context item moves: `links.patterns.detail` and `clip` gain words, and `LINK PATTERNS` a
  refusal.
- Papers notes for the integrator:
  - `docs/WIRE.md`: by `links.patterns.clip`, the held blackout's words and age (link lost, or the link back unpaired) and that only
    the desk's word or a person releases it; by `LINK PATTERNS`, the typed token's two refusals ("the pairing token is not kept: …");
    in the grammar's paragraph, that PlayMap's own dialled links number their requests `<prefix><n>-<inst>` (one counter per process)
    and that a reply PlayMap did not get is "unconfirmed: …" (it may have run), never a failure.
  - `docs/DESK.md`: a command the desk sends its engine now waits 30 s (was 10 s) for an answer before it is said "unconfirmed: no
    answer from … in 30 s — it may have run; look at its state"; the desk toasts it as a refusal today (Open).
  - `docs/SHOWBUS-NODE.md` and `docs/ROADMAP.md`: PlayMap's PeerLink core has landed (level 0 links: liveness, the redial rule, the
    clock's admission, matched pongs, ids, unconfirmed, owed results, stuck by frame, held safety facts); LINK, `PEERLINK` verbs and
    the desk's controls stay wp4-peerlink's. The master's header ("Landed (§14): Stagewatch") is Stagewatch's to move once this
    merges; PlayMap's copy stays byte for byte.
- Open:
  - An ask for the owner before merge: `WireReply` (`src/PlayMap.Core/Wire/Endpoints.cs`, outside the leave) has no outcome, so
    the desk (`EngineLinkClient` and its readers, `DeskSession`'s toast, the GO guard's Replied) reads an unconfirmed command as Ok
    false and toasts it as refused, though its words open "unconfirmed: … it may have run" — an operator may send again a command
    that may have run, which 13.12.7 leaves to a person with the outcome in view. The batch that owns `Endpoints.cs` and the desk's
    toast carries `PeerOutcome` on the reply and draws unconfirmed amber. Within the leave, a reply's Ok now matches the outcome for
    every answer (a refusal an OK carries is Ok false). Taken by the round-2 fix batch fix-desk-unconfirmed (owner answer M-PMX,
    2026-10-27; its entry below): the reply carries the outcome, and the desk's toast and GO guard draw an unconfirmed command amber
    (△ warn), as one that may have run, never as a refusal.
  - The desk's engine link (a door 13.18 exempts) takes `receipt.final.ms` (30 s) as every line-wire link does; 10 s, as before, is
    one line in `EngineLinkClient.cs` (`ReplyTimeout`), outside the leave: an ask for its owner if the desk should keep 10 s. Answered
    by the owner (M-PMX, 2026-10-27, fix-desk-unconfirmed's line): the desk's 30 s reply wait stays.
  - The exempt doors' proof (desk↔engine, mirror, anchor follower: PlayMap at both ends) follows 13.6.8 too: a token the desk holds
    with a no-break space or a byte order mark — which both ends' old `Normalise` dropped, so it paired — now proves nothing and the
    link reads `PairState.TokenUnprovable`, logged once ("… holds an invisible character: none is sent — retype it"); a node that
    asks a proof then refuses the desk's paired-only commands as unpaired (one that trusts this machine asks none on loopback). The
    desk reads no `PairState`, so the reason is only in that log line. Either fix needs
    a file outside the leave: the desk shows `TokenUnprovable`'s words (`src/PlayMap.App`), or the exempt doors prove a token in
    the canonical form their engine's `Pairing.Verify` keys it by (a `WireClientOptions` switch set in `EngineLinkClient.cs`,
    `MirrorLink.cs` and `AnchorFollower.cs`). An ask for the owner of those files; a token the machine makes is unaffected.
  - The ids' inst is `PeerLink.ProcessInst`, not the hello's `inst` (`HelloService.Instance`, `src/PlayMap.Net/Bus/HelloService.cs`,
    outside the leave); 13.12.1 asks for the sender's process inst, which both are, but one inst per process is cleaner: the batch
    that owns `HelloService.cs` makes it read `PeerLink.ProcessInst`.
  - §13.20's scenarios against the scripted peer (S11–S14, S19, S22 name the level-0 rules this batch brings) are not run here: the
    CI's .NET test step has no pinned Node 22 to start `tools/showbus/peerlink-peer.mjs` (`.github/workflows/build.yml`, outside the
    leave). The rules are held by the in-process fakes on hand-moved clocks above; wp4-peerlink, which brings LINK, brings the
    harness and the step.
  - Owed results live in the link's memory: a restart forgets them (and the proposals that ran), so a result owed at a restart is
    not posted again; 13.12.9 keeps them for 30 min across one. The node's credential store or a file of its own is the place; the
    batch that next owns `StagewatchLink.cs` with a store to write.
  - 13.12.2's `waiting` (no answer at `receipt.deadline.ms`, 3 s) is not surfaced: a command waits silently until it is answered or
    unconfirmed at 30 s. 13.12.4's in-flight bound (`link.inflight.max`) is not enforced on `WireClient`; the desk sends one command
    at a time today. `StagewatchLink.SideCallFaults` reaches no STATE reader yet (13.7.2 counts a call's faults on its item; the
    readers are wp4-peerlink's state set).
  - The redial's "verified" is read at level 0 as a settled pairing; 13.15.2's verified (a LINK proof, a pinned certificate) and the
    hold kept in wall time across a restart, the operator's *Link again now*, §13.16's `refused` and the state set and its lights in
    every reader stay wp4-peerlink's, as fix-showbus-node-link's notes left them. The remembered plain answer of a Stagewatch
    (fix-showbus-keys' item) is still not kept: each dial pays the TLS deadline first.
  - The legacy-bearer confirm rule (13.6.8: a key over TLS only to a pinned certificate or one a person confirmed) still needs the
    desk's control and a catalogue row; wp4-peerlink's.
  - Seen while validating, not this batch's: `StagewatchSinkTests.OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk`
    (the 403 case) fails now and then because a pull clears `sink.Problem` before the test reads it (fix-proposal-sink-deadline's
    open item on a pull that asks the desk nothing); it failed 1 run in 10 on this tree's base commit as well, untouched by this
    batch. The batch that next owns the sink or that test holds the read to the journal row, or stops the pull before it. Answered,
    not taken, by fix-small-test-items: read to a product defect (the pull's `Problem = ""` clears an offer's refusal); put to the
    owner there, the test left as it is; see that entry. Taken by fix-sink-refusal-words, in the product (the test unchanged and now
    deterministic); see that entry.

## Integrator notes from the round-2 fix batch (fix-stagewatch-timer-air)

- Done: Stagewatch's blackout and its watermark reach STATE's `links.stagewatch.timer` and the timer surface (G12's air half;
  owner answer M-PMX; the train's PM-7). The timer object carried state, text, seconds, phase, colour, title, message, trusted and
  why, and `TimerView` drew the time whatever Stagewatch said: a Stagewatch that blacked out its speaker screens left every PlayMap
  surface drawing `timer:stagewatch` showing the time, and a Free-mode Stagewatch's mark ("StageWatch by Ben Rohleder", which
  Stagewatch's own screens and outputs always carry) was on none of PlayMap's. The link already parsed both
  (`StagewatchTimer.Blackout`, `.Watermark`); nothing read them. Stagewatch's watermark is its licence mark, not the output
  watermark wp3-stability draws for its observer.
  - The timer object (`src/PlayMap.Net/Links/StagewatchTimer.cs`): `StagewatchReading.ToStateJson()` writes it, keys in
    `StagewatchReading.StateKeys`' order: the nine as before, byte for byte (the writer the network host had, on the same writer
    settings), then `blackout` (a bool) and `watermark` (a string). `StagewatchReading.Blackout` and `.Watermark` are the last
    frame's; while the time is not a fact (the link stale or down, or Stagewatch's show stuck) both are held, by Show Bus 1.3
    §13.17: a blackout is released by Stagewatch's live word (its next state frame) or by a person (`LINK STAGEWATCH OFF`, or
    another source on the surface), never by silence, and the watermark stays, so a link going quiet never takes the mark off the
    air. Before the first frame both are off (`false`, `""`). The reading already carries the last frame (`StagewatchLink.Reading`),
    so the link keeps nothing new. Stagewatch's blackout blacks out its timer's picture only, never the node's other sources or
    outputs: it is Stagewatch's screens' blackout, not the air's (Patterns' blackout keeps its own path).
  - The hold said with its age (§13.17: "holding … since 20:14:03 — link lost"): while the reading holds a blackout, the network
    host's `links.stagewatch.detail` begins "holding Stagewatch's blackout (its timer drawn black) since HH:mm:ss (age) — link lost"
    (the link stale or down) or "— Stagewatch says its show is stuck" (live, its show stuck), then "; Stagewatch's next frame
    releases it, or LINK STAGEWATCH OFF", before the link's own words and the view it shows; a refusal's words still lead (preflight's
    held row reads them by their start). The hold's start (`_swBlackoutHeldSince`, wall ms) is kept by `StagewatchHoldMoved`, run on
    the link's status and frames and on the host's watch (which sees a beat make the show stuck; the link raises nothing for it),
    cleared once the reading is a fact again or says no blackout, and when the link is stopped. It mirrors PM-6's hold of Patterns'
    blackout (`HeldBlackout`), whose age words (`HeldFor`) the two now share. The detail reaches STATE, the context item
    `link:stagewatch` (which carries the detail) and preflight's live rows; the readers it does not reach are below.
  - The order for wp4-showbus-windows (PM-14): what windows-for-peers §2.11 appends to `links.stagewatch.timer` comes after
    `watermark`, in §2.11's order less these two: `next`, `urgency`, `flash`, `flashTimer`, `holding`, `holdingName`,
    `holdingFill`, `timeOfDay`, `show{}`. `blackout` and `watermark` keep the places they landed in (§2.11 lists them among the
    others).
  - The surface (`src/PlayMap.Engine/Rendering/TimerView.cs`): `Read` returns a `TimerFace` (the time, its colour, the title, the
    message, the blackout, the watermark) from that object; `Paint` clears black and, under a blackout, draws nothing but the
    watermark, otherwise the time, the title and the message as before. The watermark is drawn last in every state (a blackout, a
    time that is not a fact, any phase) as Stagewatch's own viewer draws it (its `viewer.html`: right edge 2 % of the width in,
    bottom 1.2 % of the height up, 3.2 % of the height and 14 px at least, SemiBold, white at 70 % over a dark halo); one wider than
    the picture is drawn smaller to fit between the side insets. Every word the picture draws is bounded in characters, so no
    redraw costs more than its bound whatever the link carries: the time, the title and the message at 500 (Stagewatch's own bound on
    a message), the watermark at 120 (Stagewatch's own mark is 26); a longer one is drawn to its bound, never half a surrogate pair,
    and STATE keeps what Stagewatch sent. A picture is still drawn on the poller and only when the object changes; `Refresh` (one
    look, the poller's tick) and `TakePicture` (the newest picture, the render thread's take) are its two halves, named so a test
    draws through them without the poller's clock.
  - The network host (`src/PlayMap.Engine/Host/NetworkHost.cs`): `StagewatchTimerJson()` is `link.Reading.ToStateJson()`; its own
    writer of the nine keys is the Net file's now; and the hold above. Outside the leave (Open). `StateWriter` writes the object and
    the detail as given, so no spine line moves.
  - fix-showbus-identify's note on this file is taken: `StagewatchScreenCommand`'s summary says an identify is Stagewatch's ask to
    show the screen's name, which this node journals and does not show.
- Tests:
  - New `tests/PlayMap.Net.Tests/StagewatchTimerTests.cs`: `TheTimerObjectsKeysAreFixedInOrderAndBytesAndEndWithTheBlackoutAndTheWatermark`
    (the exact bytes for a trusted reading of a Stagewatch frame, the keys in `StateKeys`' order with `blackout` at the tenth
    place, a live blackout with no mark), `ABlackoutAndTheWatermarkAreHeldWhileTheTimeIsNotAFactAndNoneIsSaidBeforeTheFirstFrame`
    (the quiet, down and stuck readings: state `unknown`, text `?`, seconds null, blackout and mark held; `Unknown` with neither)
    and `TheLinksReadingHoldsStagewatchsBlackoutThroughAStuckShowAndALostLinkUntilItsLiveWord` (the link against `FakeStagewatch`:
    a blackout followed, held through a stuck beat, released by the next frame, held again once the socket is dropped and every
    dial refused, the mark kept throughout).
  - New `tests/PlayMap.Render.Tests/Content/TimerViewRenderTests.cs` (the `gpu` collection): the engine's own `TimerView` draws the
    picture for STATE's object, and each `BackendFixture` leg's device uploads it (`VideoTextureSet`) and reads it back; no GL type
    is named. `UnderABlackoutOnlyTheWatermarkIsDrawnBottomRight` (every pixel outside the bottom right corner black, the mark in
    it), `WithoutABlackoutTheTimeIsDrawnAndTheWatermarkStillSitsInItsCorner`,
    `TheWatermarkStaysWhileTheTimeIsNotAFactAndAHeldBlackoutStaysBlack`, `NoWatermarkLeavesTheCornerBlack`,
    `AWatermarkWiderThanThePictureIsDrawnSmallerWithinItsInsets` (a 232-character mark: cut to 120, no ink past either side inset,
    ink on both halves of the bottom band, nothing else drawn), `OnASmallPictureTheWatermarkKeepsItsFloor` (640 × 200, where 3.2 %
    would be 6.4 px: the mark's ink spans 10 rows or more), `NoLinkAndAnUnreadableObjectDrawNoMark` (no link and `{not json`:
    "--:--" in grey, the corner black) and `APictureIsDrawnAgainOnlyWhenTheTimersObjectChanges`. The suite compiles
    `src/PlayMap.Engine/Rendering/TimerView.cs` and `SourceLeases.cs` as they are (its project's `fix-stagewatch-timer-air` item
    group; Open), with CA1812 suppressed for `RemappedLeasePool` alone, which is compiled there and made only in the engine.
  - New `tests/PlayMap.Engine.Tests/Host/StagewatchTimerAirTests.cs` (beyond the two tests the plan names; it covers the network
    host's ask): a host on the test's clock following a `ScreensStagewatch` — STATE's object with its keys in order, the blackout and
    the mark, no hold said; `TimerView.Read` of the host's own JSON blacked out with the mark; both held through a stuck beat (state
    `unknown`, text `?`) with `links.stagewatch.detail` saying the hold, "Stagewatch says its show is stuck", and its age running
    from one start as the clock moves 2 s; the blackout lifted by the next frame, the mark kept, no hold said; blacked out again and
    the link lost: the hold said "link lost", the surface's face black under the mark with `?`; `LINK STAGEWATCH OFF`: the link off,
    no timer object, no blackout to draw.
  - Each rule undone alone, the rest kept, made these fail (each built and run): the time drawn under a blackout; the watermark not
    drawn; the blackout let go while the time is not a fact; the watermark let go while it is not; the watermark written before the
    blackout; the surface's reader blind to the blackout; the watermark's 14 px floor (6 rows of ink); the shrink to fit (ink past
    the left inset); the watermark's bound; the hold's start not kept (the age's start moves with the clock).
  - The fixture tests (`FixtureTest` in the Engine suite) pass unchanged: no fixture under `tests/fixtures/state` holds
    `links.stagewatch.timer`. The Companion module's `test/fixtures/state.json` does, from `CompanionModuleFixtureTests`'
    hand-written `OnePeer` (its nine keys); it stays as it is until PM-14 regenerates the fixtures with its fields (the module
    reads `timer.text` and `timer.phase`, both unchanged).
- Files: the leave's (M-PMX for this batch: `src/PlayMap.Net/Links/StagewatchTimer.cs`, `src/PlayMap.Engine/Rendering/TimerView.cs`,
  and the plan's two tests, `tests/PlayMap.Net.Tests/StagewatchTimerTests.cs` and
  `tests/PlayMap.Render.Tests/Content/TimerViewRenderTests.cs`), this entry, and three asks (Open):
  `src/PlayMap.Engine/Host/NetworkHost.cs`, `tests/PlayMap.Render.Tests/PlayMap.Render.Tests.csproj` and the third test file
  `tests/PlayMap.Engine.Tests/Host/StagewatchTimerAirTests.cs`. No verb, catalogue row, card, fixture or context item moves:
  `links.stagewatch.timer` gains two keys at its end, and `links.stagewatch.detail` says a hold it did not say.
- Papers notes for the integrator:
  - `docs/WIRE.md`, by `links.stagewatch.timer.text`: `blackout` is Stagewatch's, held while the time is not a fact, and a surface
    drawing the timer is black under it but for the watermark; `watermark` is Stagewatch's mark ("" for none), kept while the time
    is not a fact and drawn bottom right on every timer surface in every state. Both come after `why`. By `links.stagewatch.detail`:
    a held blackout leads it, "holding Stagewatch's blackout (its timer drawn black) since … (age) — link lost|Stagewatch says its
    show is stuck; Stagewatch's next frame releases it, or LINK STAGEWATCH OFF".
  - `docs/SHOWBUS-NODE.md` §2's Stagewatch row ("countdown, colour by phase, messages with urgency and flash, holding images,
    watermark") says more than is built: today the countdown, its colour by phase, the title and the message, Stagewatch's blackout
    (held through silence, said with its age) and its watermark; urgency, flash, holding images and next are PM-14's
    (wp4-showbus-windows).
  - `docs/ROADMAP.md`: G12's air half (blackout and watermark in STATE and on the surface) has landed; the rest is PM-14's.
  - Every reader (the readers neither key nor the hold reaches yet, each with its home):
    - the desk: `StateSnapshot.ReadLink`/`TimerState` (`src/PlayMap.App/State/StateSnapshot.cs`) reads the timer's first seven keys
      and no `detail` for the Stagewatch link, so the desk shows neither the blackout nor its hold, and `FakeEngineLink.State.cs`
      writes the nine keys — PM-14 or the integration pass;
    - the assistant: `StateExplainer` (`src/PlayMap.Assistant/StateExplainer.cs`) never says the timer is blacked out or held
      (the context it reads does, through `link:stagewatch`'s detail) — PM-14 or the integration pass;
    - the Companion module (`integrations/companion-module-playmap`): it reads `links.stagewatch.state`, `.timer.text` and
      `.timer.phase` (`src/state/paths.ts`, `test/state-paths.txt`, `src/state/variables.ts`), not `blackout`, `watermark` or
      `detail`, so no variable or feedback says the blackout or its hold — the module's next version, with PM-14's fixtures;
    - preflight: `LinksCheck` (`src/PlayMap.Engine/Show/PreflightBreadth.cs`) carries the detail on its live rows (a stuck show's
      hold is said there) but not on its not-heard row, so a hold after a lost link is said in STATE and the context, not in
      preflight — the batch that next owns `PreflightBreadth.cs` (wp4-peerlink's state set).
- Open:
  - Asked of the owner before merge, each the least a file outside the leave could take; the owner extended the leave to all three
    on 2026-10-27:
    - `src/PlayMap.Engine/Host/NetworkHost.cs`: `StagewatchTimerJson()` is one line calling the reading's writer, and the host's own
      22-line writer of the nine keys is gone (the Net file writes them, byte for byte); and the hold said with its age
      (`_swBlackoutHeldSince`, `StagewatchHoldMoved` on the link's status and frames, the watch and the stop, `HeldStagewatchBlackout`,
      the detail's order, `HeldFor` lifted out of `HeldBlackout` to be shared). Without the first neither STATE nor the surface sees
      the two keys: the surface reads the host's JSON (`RenderHost.cs`, `new TimerView(...StagewatchTimerJson)`), and the plan
      placed the object's writer in the Net file so its own suite holds it. Without the second the batch adds a held fact no reader
      says, against §13.17; the host already words Patterns' hold the same way, and the link's file (where a start could also live)
      is PM-8's.
    - `tests/PlayMap.Render.Tests/PlayMap.Render.Tests.csproj`: the `fix-stagewatch-timer-air` item group, which compiles the
      engine's `TimerView.cs` and `SourceLeases.cs` into the Render suite so `TimerViewRenderTests` draws the engine's own picture
      through `BackendFixture`'s legs (the suite references only `PlayMap.Render`, and `TimerView` and `PinnedLease` are the
      engine's internals). The other ways are the owner's call: the Render suite references the engine and the engine names it in
      `InternalsVisibleTo` (`PlayMap.Engine.csproj`), the picture moves into `PlayMap.Render` (a new file), or the pixel test moves to
      the Engine suite (which has no `BackendFixture`).
    - `tests/PlayMap.Engine.Tests/Host/StagewatchTimerAirTests.cs`: a third new test file, beyond the plan's two; the only test that
      proves the network host's ask end to end (the host's JSON reaching STATE and `TimerView.Read`, and the hold's words and age).
  - A person releases a held Stagewatch blackout on this node only by `LINK STAGEWATCH OFF` or by giving the surface another source;
    §13.16's *Release held fact* control is wp4-peerlink's.
  - A redialled link reads as a fact before its first frame (found in review, before this batch; `StagewatchLink.cs`, PM-8's file):
    a new connection is marked live right after the upgrade and resets `_lastSeq` but neither `_timer` nor `_frameAtNs`, so until
    its first state frame the reading is trusted and counts the previous connection's last frame on from its old arrival, against
    §13.10.6 and §13.17 (a counting value is never held). A held blackout stays on the surface through it (the safe side), but the
    hold's words go and the time shows. The batch that next owns `StagewatchLink.cs` (PM-8 or wp4-peerlink): the reading "?" until
    the connection's first state frame, the last frame kept for its held facts.
  - The watermark, like the title and the message, is written to STATE as Stagewatch sends it, bounded only by the link's 1 MiB
    message, and the network host writes the object again for each look (the surface's poller, four a second; the watch, two);
    the picture's drawing cost is bounded here, STATE's size and the object's writing are fix-stagewatch-context-size's (PM-8)
    fence.

## Integrator notes from the round-2 fix batch (fix-stagewatch-context-size)

- Done: the context this node posts to Stagewatch fits Stagewatch's 64 KB by bytes, trimmed at the poster and said when it is
  (G25), and a `HELLO Stagewatch` session's STATE is fenced within what Stagewatch's reader takes, on one clock (G26's fence; owner
  answer M-PMX; the train's PM-8). The link posted `_endpoint.Context()` as built: Stagewatch drops a declared body over 64 KB before
  any route (and, before its 413, closed the connection unanswered), and the link debug-logged the failure only, so the node stayed
  "following Stagewatch" while its things went stale on Stagewatch's Show network. Measured here: the busy golden
  (`tests/PlayMap.Engine.Tests/Fleet/Golden/context-busy.json`) is 43,639 bytes; a stress show (64 outputs, 32 projectors each with
  its control device, 24 playlists, the hello table full) builds 79,277 bytes with three rows in its journal, so every post of a show
  that size failed before this batch; with its journal's last twenty rows each a 64 KB line, 1,390,629 bytes.
  - The fit (`src/PlayMap.Net/Links/ContextFit.cs`, new, pure): `ContextFit.ForPost(json, 65536)` returns a `ContextPost` (the body,
    or null; its bytes; the context's own bytes; what was left out, `ContextLeftOut`; how many recent lines and item states it cut;
    `What`, those as words). A context within the bytes, counted in UTF-8 as sent, is posted byte for byte (the same string). One over
    them is first brought within §6's size for a recent line (`context.recent.chars`, 200, the most Stagewatch's reader keeps of one),
    then trimmed in Show Bus 1.3 §6's order, each step only until it fits, with room kept for the item it adds: the oldest recent
    lines; grey links, then the other links; commands other than panic, air and transport, from the end (a command is one of those by
    its catalogue row's `ShowClass`, the row whose `Syntax` the command is); grey items, then green items, from the end; only while it
    is still over, each amber item's state cut to 40 characters ending "…", then each red item's; then amber items, red items and the
    panic, air and transport commands, each from the end. When anything was left out, one grey item ends the items, in §6's words:
    `{"id":"context:trimmed","kind":"health","label":"Context","light":"grey","state":"left out: 20 recent, 131 links, 17 commands"}`;
    a fit that only cut recent lines to their size left nothing out and carries none (`ContextPost.OnlyRecentCut`, below). Every
    element kept is the given one byte for byte but a cut one, and every other field (node, at, light, headline, peers) is kept
    as given, in its order. When even the context's own fields and that item are over, or the context is not an object with §6's
    four arrays, nothing is posted. Only bytes are governed: §6's counts and field sizes stay the builder's (below).
  - Why §6's order and not the design's: decision 11 (recent lines cut to 200, then command words dropped, then green and grey
    items; a "Context trimmed" item with its own words) predates Show Bus 1.3 final, whose §6 *Trimming* paragraph fixes the order
    and the item's words, and whose §8.3 PlayMap row says this not-kept rule "ends when it trims at the poster, in §6's order". The
    contract wins; decision 11's first step stays as §6's *Sizes* rule for a recent line (a reader keeps no more of one, so nothing it
    reads is lost), applied only to a context over the bytes so a context within them is never touched. The last resort's 40
    characters (`LastResortChars`) are §6's sender's choice; Stagewatch's own sender chose 40 (`ShowContext.LastResortChars`), and
    so does this one, so the two senders cut alike.
  - The plan's "publishes context:trimmed" is read as §6 writes it: the item says what was left out, and is there when anything was.
    A post whose only change is its recent lines cut to §6's size for one (`context.recent.chars`, 200; Stagewatch's reader keeps no
    more of one, `PeerContexts` reading `Str(text, 200)`) is §6's *Sizes* rule, not its *Trimming*: it leaves nothing out and carries
    no item, as Stagewatch's own sender, which sizes its recent lines as it builds them, never carries one for that. So the link says
    it as fitted, not trimmed, and STATE and Stagewatch's Show network never disagree on whether anything was trimmed (the design's
    golden-plus-twenty-rows case expected the item; the test holds it absent). The last resort's state cuts with nothing left out
    would carry no item either, and say "trimmed" on the link; a context this node builds never comes to them, since its commands
    always list rows that are not panic, air or transport, and those are left out before any state is cut.
  - The link (`src/PlayMap.Net/Links/StagewatchLink.cs`): `PostContextAsync` posts the fitted body, never in `ContextBuilder` (the
    context as built is unchanged: STATE's light and headline, `CONTEXT`, MCP and the assistant read it whole). What the connection's
    last post did, when it was not the context as built, is `ContextWords` and follows the link's own words in `Words` (" · " between):
    "context fitted to Stagewatch's 64 KB: 20 recent lines cut to Show Bus §6's 200 characters, all its reader keeps of one; nothing
    left out" (`OnlyRecentCut`); "context trimmed for Stagewatch (left out: …; cut short: …)" (something left out, or a state cut);
    "this node's context is 69 KB after trimming — over Stagewatch's 64 KB; not posted" (KB rounded up, so a body a byte over never
    reads as 64); "this node's context is N KB and not one Show Bus §6 reads, so it cannot be trimmed to Stagewatch's 64 KB; not
    posted"; and Stagewatch's 413 read: "Stagewatch at <address> refused this node's context as too large (413) — a request body is at
    most 65536 bytes; this one declares 70000" (Stagewatch's words, SW20.9, bounded as a refusal's). A 413 refuses neither the key
    nor the pairing and holds nothing: the next post goes on its turn.
    The words say what this node sent whatever Stagewatch answered but a 413: a 429's or a 5xx's words are the link's own, ahead of
    these in `Words`, and a refused key's (401, 403) stand alone in the network host's detail. A post that carries the context as built
    clears the words; so does the connection's end. A change of what a post did (as built, fitted, trimmed, not posted, refused 413) is
    logged once (information for a fit or a trim, a warning when nothing reached Stagewatch), and again on the next connection; a change
    of its counts alone is not, so a show trimmed at every post, whose counts follow its journal and its links, logs it once, never
    every five seconds. The context's own text is in no log line. `ContextBytes` is the last post's body in bytes. A post not sent
    (nothing fits) is no keyed answer, so a Stagewatch that sends no verdict is not paired by it.
  - The fence, in two halves. The wire's (`WireServerTests`): a `HELLO Stagewatch` session's greeting and pushes are the node's STATE
    whole, one line, never cut, split or reordered by the wire, at §14's `link.read.min.bytes` (262,144) to the byte and past it; and
    every whole STATE the node's own tests wrote (`tests/fixtures/state/main.json`, `output.json`, compact as the engine writes them)
    is one such line within a quarter of the bound, `video` and `playlists` in its first 16 KB, which a reader that keeps only a
    line's head still reaches (Stagewatch's `PlayoutStateReader`, SW20.3); the PONG's t2 and t3 are the wire's own show clock. The
    engine's (`ContextLinkTests`, the plan's Engine test for this batch: the Net suite cannot build an engine's STATE): the stress show
    above, the hello table at §14's `peers.max` (128 peers, names and headlines at their most), both links live with words, and a
    Stagewatch frame with a 200-character title, a 500-character message (Stagewatch's own bound on one) and its watermark, served by
    the node's own `WireServer` on the engine's wall as the host does: the `HELLO Stagewatch` greeting is about 114,560 bytes of the
    reader's 262,144 (44 %; it moves by a few bytes run to run with the machine's own figures), `video` and `playlists` in its first
    16 KB; STATE's `at`, the PONG's t2 and t3 are one instant on a clock that does not move, and an `AT` a sender works out from that
    PONG is judged on it (59 s back is now; 60 s and a millisecond back is refused). Measured, then governed: no real show measured reaches the bound, so the video-shaped STATE for a Stagewatch session
    (G26's fix) is not due; the fence fails first, with the size in its words, if a show grows past it.
- Tests:
  - New `tests/PlayMap.Net.Tests/ContextFitTests.cs` (the design's `Links/ContextFitTests`, beside the suite's other link tests):
    `TheBytesAndARecentLinesSizeAreSection14s` (`MaxBytes` and `RecentChars` are §14's rows as the contract's copy has them; §6's
    "left out" words, singular and plural); `AContextWithinTheBytesIsPostedByteForByte` (the busy golden, and a context at 65,536
    bytes exactly, are the same string; one byte over is trimmed); `LongRecentLinesAreCutToWhatAReaderKeepsAndNothingElseMoves` (the
    golden with twenty 64 KB rows: every row kept, cut to 200 ending "…", every item, link and all 199 commands byte for byte, no
    trimmed item, `OnlyRecentCut`); `OverTheBytesTheContextIsTrimmedInSection6sOrderOnlyUntilItFits` (a context of every element kind
    swept down from its size in 613-byte steps: at each, the body within the bound and its bytes the context's own fields and its
    arrays' elements, kept elements the given ones in order, the counts and the trimmed item's words, each §6 step only once every
    earlier one is spent, its own fields as given; only until it fits: what it keeps is within the bytes the item leaves, and the last
    change of the last step it took undone — the last element left out with its comma, or the last state cut put back whole — would be
    over them again; just over, only the oldest recent lines go); `EachStepOfSection6sOrderTakesOnlyWhatBringsTheContextWithin` (for
    each of §6's nine leave-out steps a context whose earlier steps have nothing to take, a byte over what its arrays may have and 1,
    57 and 301 bytes further: exactly the fewest of that step's elements, in its order, that bring it within, and nothing of any other
    step; for the amber and the red state cuts, exactly the fewest states from the first);
    `TheLastResortCutsAmberStatesThenRedThenLeavesThemOutAndThePanicAirAndTransportCommandsLast`;
    `NothingIsPostedWhenTheContextsOwnFieldsAreOver` (a 70 KB headline); `AContextSection6DoesNotReadIsPostedOnlyWithinTheBytes`;
    `ACutNeverSplitsASurrogatePair`.
  - `tests/PlayMap.Net.Tests/StagewatchLinkTests.cs`: the fake Stagewatch answers a body that declares more than `MaxContextBytes`
    (64 KB by default) 413 with Stagewatch's words before reading it, as Stagewatch's web server does, and records the declared length;
    `ShapedEndpoint` serves a STATE and a context a test makes. New: `AContextOverStagewatchsBytesOnlyByItsLongRowsIsPostedFittedAndSaidSo`
    (160 KB built: Stagewatch takes the fitted body, which carries no trimmed item; `ContextWords`, `Words` and `ContextBytes` say it
    fitted; the post pairs the link), `AContextTrimmedAtEveryPostSaysItsCountsEachTimeAndLogsOnlyAChangeOfWhatThePostDid` (a context
    one link larger at each post: each post's trimmed item and the link's words carry its counts, the log says it once; taken as built,
    the words go and nothing is logged; trimmed again, logged once more; no warning),
    `AContextNothingOfWhichFitsIsNotPostedAndSaidSo`, `AStagewatchThatAnswers413SaysItsWordsAndHoldsNothing` (a Stagewatch taking 1 KB:
    its words kept, no refusal, no hold, the posts go on, and once it takes the body the words go),
    `AContextOfTheNodesOwnSizeIsPostedByteForByteAndSaysNothing`.
  - `tests/PlayMap.Net.Tests/WireServerTests.cs`: `AStagewatchSessionHearsTheWholeStateAsOneLineWithinTheReadersBound` (its sized
    STATE is JSON a reader parses, its seq the node's and its pad taking up the seq's digits),
    `AStagewatchSessionsPongReadsTheWiresOneClock`; its `StartAsync` takes any endpoint and a wall.
  - `tests/PlayMap.Engine.Tests/ContextLinkTests.cs`: `ABusyNodesPostKeepsEveryRowCutToWhatStagewatchReadsAndEverythingElseAsBuilt`
    (the golden's show with twenty 64 KB journal rows: the post fits, every row kept and cut, every item, link and command as built,
    the context as built unchanged), `AStressShowsPostLeavesOutInSection6sOrderAndEveryLinkItKeepsNamesAnItemItKeeps` (posted 65,289
    bytes: left out 20 recent, 131 links, 17 commands; every kept link names a kept item),
    `AStressShowsStateReachesAStagewatchSessionWithinTheReadersBoundOnOneClock`; the two measures are written to the test's output;
    `WhatAPostDidWithTheContextReachesStateTheContextAndPreflight` (a node on the host rig following `ContextStagewatch`, a Stagewatch
    played in the same file whose context door answers 413 over a bound the test sets: its 413 words in STATE's
    `links.stagewatch.detail`, the context's `link:stagewatch` item and preflight's `links:stagewatch` row; then, with twenty 64 KB
    journal rows and a 64 KB bound, the fitted words in all three and the 413 gone from them).
  - Each rule undone alone, the rest kept, made a test fail (each built and run): commands trimmed before links; green items before
    grey; recent lines not cut first; no trimmed item; the link posting the context as built; the 413 not read; the context's words
    not in `Words` (the Engine test fails too: no reader hears them); grey links, or the commands that are not panic, air or transport,
    all left out once their step starts (the sweep and the step test); the log said on every change of the words (the log test); a
    post that only cut recent lines said as a trim (the fitted test).
- Files: the leave's (M-PMX for this batch: `src/PlayMap.Net/Links/ContextFit.cs` (new), `src/PlayMap.Net/Links/StagewatchLink.cs`,
  the test fake in `tests/PlayMap.Net.Tests/StagewatchLinkTests.cs`, `tests/PlayMap.Net.Tests/WireServerTests.cs`,
  `tests/PlayMap.Engine.Tests/ContextLinkTests.cs`, and the design's `ContextFitTests`), and this entry. `ContextLinkTests.cs` is
  taken as the leave's by the plan's validate line (its Engine filter names it), `ContextFitTests.cs` by the design's file list (at
  the Net suite's root, beside `StagewatchTimerTests`, not in a `Links/` folder). No file outside the leave and no spine line:
  `ContextBuilder`, `ShowContext`, `NetworkHost` and `StateWriter` are as they were (the words reach STATE through the link's
  `Words`, which the network host already writes into `links.stagewatch.detail`). No verb, catalogue row, card, fixture, STATE key or
  context item of the node's own moves.
- Papers notes for the integrator:
  - `docs/SHOWBUS-NODE.md` §2's Stagewatch row: the post fits Stagewatch's 64 KB by bytes, trimmed at the poster in §6's order with
    a `context:trimmed` item when anything is left out (fitted, with none, when only its recent lines were cut to their size), said
    in the link's words; a 413 is read and said; a context nothing of which fits is not posted, said.
  - `docs/WIRE.md`, by `links.stagewatch.detail`: the context words above may follow the link's own words.
  - Show Bus §8.3's PlayMap row "its posted context is not trimmed to `context.bytes` (§6) — ends when it trims at the poster, in §6's
    order" has ended with this batch; the copy here is byte for byte, so the row goes from the contract's next text (its owner's
    master, Stagewatch's).
  - `docs/ROADMAP.md`: G25 closed; G26's fence in place with its measure (a stress show's STATE 44 % of the reader's bound), its fix not
    due.
- Every reader (where the words reach, and where they do not):
  - reached through `links.stagewatch.detail`: STATE, the context item `link:stagewatch` (its state carries the detail), preflight's
    live rows (`LinksCheck`) — held end to end by `ContextLinkTests.WhatAPostDidWithTheContextReachesStateTheContextAndPreflight`;
    the words move, the light does not (Open);
  - not reached: the desk's `StateSnapshot` reads no Stagewatch detail, the assistant's `StateExplainer` says nothing of it, and the
    Companion module reads `links.stagewatch.state`, `timer.text` and `timer.phase` only — each the integration pass's or PM-14's,
    with PM-7's same notes; no journal row says it (a log line does, once per change of what a post did).
- Open:
  - A context not posted, or refused 413, moves no light: the link stays ✓ green, live and paired (or △ amber, not paired, as its
    pairing says) in STATE's `links.stagewatch`, the context's `link:stagewatch` item and preflight's `LinksCheck` row; only the
    detail's words say it. §13.16 names no flag for it, so this is within the contract, but this node's things go stale on
    Stagewatch's Show network while every reader here shows green. Whether it is an amber △ flag is for the integration pass or
    wp4-peerlink to decide (`NetworkHost`, `ContextBuilder` and `LinksCheck` are outside this leave).
  - `ContextLinkTests.cs` is one of the tests round 3 §5.4's gate runs at every merge. The gate runs it and owns no file, so no ask
    is open; should the integrator read §5.4's gate tests as its own, this batch's four new tests in it and its `ContextStagewatch`
    fake are the ask.
  - §6's counts (`context.items` 200, `links` 400, `recent` 20, `commands` 256, `peers` 32) and field sizes (an item's state 160,
    label 80, the headline 200, a recent line 200, a command's verb and words 512) are kept by the builder or by nothing: they go into
    `ShowContext.ToJson`/`ContextBuilder` at the integration pass (spine files), as decision 11 left them. Today a context within the
    bytes is posted as built, so a recent line or a fault's state past its size reaches Stagewatch whole (its reader keeps the first
    200 and 160 characters).
  - §8.3's other not-kept row, a context posted every 5 s rather than on change, is not scheduled.
  - A redialled link reads as a fact before its first frame (PM-7's Open, `StagewatchLink.cs`): not taken by this batch, whose plan
    names no change to the reading; it stands for wp4-peerlink.
  - The timer object's title, message and watermark reach STATE as Stagewatch sends them, bounded only by the link's 1 MiB message
    (PM-7's Open): the fence measures them at Stagewatch's own sizes; a Stagewatch sending a far longer one would grow STATE past the
    fence's measure. Bounding what the link keeps of a frame's words is the batch that next owns `StagewatchTimer.cs`'s, or
    wp4-peerlink's.
  - Seen while validating this batch, in a test it does not touch: `HostNetworkTests.ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt`
    (PM-6's) failed once in a whole Engine run, at its 10 s wait for the desk to pair again after its second cut (likely the jittered
    redial under the suite's load); it passed in the other whole runs and five of five alone. Red only sometimes is a defect for that
    test's owner (round 3 §5.4), the Patterns link's next batch or wp4-peerlink.

## Integrator notes from the round-2 fix batch (fix-desk-unconfirmed)

- Done: a command the desk sends its engine that the engine never answered — written, and no answer within the desk's 30 s reply wait,
  or its connection ended first: the line wire's unconfirmed (Show Bus 1.3 §13.12.2) — is said on the desk as one that may have run,
  amber with △ warn, never as a refusal, and nothing sends it again (owner answer M-PMX, 2026-10-27; PM-6's Open item, marked taken
  in fix-peerlink-core's entry). Before, `WireReply` carried only Ok and the text, so the desk read it as Ok false and toasted it as
  refused — "unconfirmed: … it may have run" under a refusal's toast — and an operator could send again a command that may have run,
  which 13.12.7 leaves to a person with the outcome in view.
  - The reply (`src/PlayMap.Core/Wire/Endpoints.cs`): `WireReply(bool Ok, string Text, PeerOutcome Outcome)`, the core's
    `PeerOutcome` (`PlayMap.Core.Bus`). `new WireReply(ok, text)` and `Parse` keep their shape and read applied or refused, as every
    reply did, so every other caller and every test that builds one is unchanged. Ok and the outcome never disagree: only applied or
    accepted is Ok, a reply built otherwise throws, and both are get-only, so no copy (`with`) can move one without the other.
    `WireReply.Unconfirmed(words)` (Ok false, its text opening `UnconfirmedWord`,
    "unconfirmed: ", which moved here; `WireOutcome.UnconfirmedWord` reads it) and `WireReply.NotSent(words)` make the two a link
    says; `IsUnconfirmed` reads one; `MayHaveRunWords`, "it may have run; look at its state", is the ending every unconfirmed reason
    the line wire's client gives has. `IEngineLink.SendAsync` says its reply carries the outcome.
  - The line wire's client (`src/PlayMap.Net/Links/WireClient.cs`, `WireOutcome` and `SendAsync`'s comment only): each outcome's
    reply carries it — `NotSent`, `Unconfirmed`, and `Answered`, read by 13.12.3's table (an accepted answer is Ok with `Accepted`, a
    refusal an OK carries is Ok false with `Refused`) — so `SendAsync`'s reply and `CommandAsync`'s outcome never disagree. No word,
    wait or rule of the link moved: the reply wait stays `receipt.final.ms`, 30 s, on every line-wire link, the desk's included
    (M-PMX: the desk's 30 s reply wait stays, which answers PM-6's second Open item).
  - The desk's engine link (`src/PlayMap.Net/Links/EngineLinkClient.cs`): its replies carry the outcome to the desk; its own reader, the
    project subscription on connect, logs an unconfirmed `SUBSCRIBE PROJECT` as not answered rather than refused.
  - The desk (`src/PlayMap.App`):
    - `DeskSession.SendAsync` (and so `Fire` and every `DeskAction.Send`) toasts an unconfirmed reply as `ToastKind.Unconfirmed`
      (appended), never `Refused`: "Unconfirmed — no answer from 127.0.0.1:9700 in 30 s — it may have run; look at its state"
      (`DeskSession.Unconfirmed` and `UnconfirmedReason`: the link's reason without its "unconfirmed: ", `MayHaveRunWords` added when
      a link's words lack them). The toast (`Views/MainWindow.axaml`) draws the amber border (`Border.toast.unconfirmed`,
      `Theme/DeskStyles.axaml`) and its light and `StatusMark` (△ warn) beside the words (`Toast.Light`, "amber"; `IsUnconfirmed`);
      the status strip says the same words with the same light and compact △ beside them (`StatusLineMark`, shown only while the
      last toast is unconfirmed); it stays as long as a refusal does (twice the window's age). A refusal's toast is as it was. The
      desk's own "not connected to an engine — nothing was sent" is not-sent.
    - The drag throttle (`DeskSession`'s `ThrottledSender` send): a drag's line the engine never answered counts as taken, as an
      applied one does, so the commit at the drag's end never sends that same line again (before, it read as refused and the commit
      sent it again); its toast says it may have run.
    - The GO guard (`ViewModels/Ux/GoGuard.cs`, wired in `UxModule.cs`): `Replied(line, WireReply, minGo)` reads the outcome. An
      unconfirmed GO is neither done nor refused: it opens no window, flashes nothing, and a refusal's words give way to its own,
      kept per playlist and naming it ("GO unconfirmed on Show — no answer from … in 30 s — it may have run; look at its state"; the
      playlist's name from STATE, its id when unknown, none for a line naming none). The attention bar's `go-guard` banner (amber,
      its light and △ warn, as every banner's) says the latest and how many more stand (`UnconfirmedWords`, "… · 1 more GO
      unconfirmed"); each GO control's tooltip (`DeskAction`) says its own playlist's (`UnconfirmedWordsFor`), or else a line's that
      named none, which may have been it. Each stands, however long, until the node's STATE shows a GO on its playlist made since it
      was sent — read before its reply settled (an answer lost after the node pushed) or after — or a later GO of this desk's on that
      playlist is answered (applied, accepted, or refused by the fence); an answer settles only the playlist its line names (a line
      naming none only a line's that named none), and another refusal, the window's end or time leaves them, since only an answer or
      the node's state settles an unconfirmed command (13.12.2). A GO seen in STATE is dated when it was made, the desk's time it was
      read less its age at the node's push (`agoMs`), so a GO made before the send and read after it is no answer. `DeskSession.Sending`
      (new, raised as a line is handed to a live link, before anything the node does with it can be pushed) dates a GO's send, read on
      the desk's clock as it is raised and handed to the guard on the UI thread (`GoGuard.Sending(line, atMs)`). Nothing is sent again.
    - The demo node (`Link/FakeEngineLink.cs`): `LosesAnswer` (the line runs and its answer is lost) and `LosesLine` (the line never
      reaches the node) answer as the wire client does, unconfirmed, with its words; its "the link is down — nothing was sent" is
      not-sent.
- Every reader:
  - reached: the toast and the status strip, each with its light and △ (every line the desk sends through `DeskSession.SendAsync`),
    the drag throttle (`ThrottledSender`, through `DeskSession`'s send), the GO guard's banner and the GO controls' tooltips; the
    engine link's subscription log line.
  - read as before, through `Ok` (an unconfirmed reply is not Ok there, and none of them says refused): the quiet readers
    (`SendQuietAsync`: `BLIND DIFF`, `UNDO LIST`, `PREFLIGHT REPORT`, `CALIBRATION HISTORY`, `VIEW … SHOW`, `VERBS`, `WHOAMI`), which
    show the link's words plain ("Unconfirmed: …") where they show any and read again on their next turn; `MapViewModel`'s quad keeps
    its four points as the projector's draft after an unconfirmed quad as after a refused one (the toast says it may have run; the
    draft sends nothing by itself).
  - not reached, outside the leave (Open): the line wire's other readers.
- Tests:
  - New `tests/PlayMap.Core.Tests/Wire/WireReplyTests.cs`: `AReplyCarriesItsOutcomeAndItsOkNeverDisagreesWithIt` (Parse and the
    two-word reply read applied or refused; an accepted one is Ok; `Unconfirmed` and `NotSent` say theirs, the unconfirmed text
    opening "unconfirmed: " and differing from the same words read from ERR; for every outcome Ok is applied or accepted, and a reply
    built against that throws; Ok and `Outcome` have no setter, and a copy that moves the text keeps both).
  - `tests/PlayMap.Net.Tests/LinkTests.cs`: new `TheReplyCarriesItsOutcomeToTheDesksEngineLinkAndAnUnansweredCommandIsUnconfirmedNeverRefused`
    (the desk's `EngineLinkClient` against the fake desk: `STATUS` applied, `BOGUS` refused, a `VIDEO PLAY` read and never answered,
    its connection cut, unconfirmed — Ok false, never refused, "unconfirmed: the link to … dropped before it answered — it may have
    run; look at its state" — a line never written not-sent, the `VIDEO PLAY` heard once; and every outcome `WireOutcome` makes, the
    five of 13.12.2, accepted and a refusal an OK carries among them, is its reply's, with Ok applied or accepted).
  - `tests/PlayMap.App.Tests/Ux/StatusRuleTests.cs`: new `AnUnconfirmedCommandIsToastedAmberWithItsShapeAndNeverAsARefusal` (a
    `BLACKOUT ON` the demo node never reads: `ToastKind.Unconfirmed`, not a refusal, light amber, the words above, the status strip
    the same, its `StatusLineMark` shown with "△" and "warn" in the amber brush; drawn with the `unconfirmed` border and not the
    `refused` one, its `StatusMark` visible, "△ warn" with "warn" its tooltip, in the amber brush; a refusal after it keeps the
    `refused` border and no mark, and the strip says its words with no mark; the unconfirmed toast still up at 11.9 s of the
    session's clock and gone at 12.1 s; the line sent once).
  - `tests/PlayMap.App.Tests/DeskLogicTests.cs`: new `ADragLineTheEngineNeverAnsweredIsNeverSentAgainByTheCommit` (a drag's `CURSOR`
    line the demo node never reads, through the session's throttle on a manual clock: toasted unconfirmed; the release posts the same
    position with the link answering again; the commit sends nothing, the line sent once).
  - `tests/PlayMap.App.Tests/Ux/GoGuardTests.cs`: new `AnUnconfirmedGoIsNeitherDoneNorRefusedAndIsNeverSentAgain` (with MinGo
    500 ms: an accepted GO, a fence refusal, then a GO the node never reads — its toast unconfirmed, no second flash, the refusal's
    words gone, "GO unconfirmed on" the focused playlist's name "— …" in the `go-guard` banner, amber, and on the NEXT and PREV
    tooltips, the window still the first GO's, closing at 500 ms; the words a minute on, the GO sent once; the next GO answered
    settles them and opens its window; a GO that ran and whose answer was lost leaves none, its window opened from STATE),
    `AGoSeenInStateSinceItWasSentAnswersItsUnconfirmedReplyInEitherOrder` (the guard alone: a GO seen in STATE before its unconfirmed
    reply settled, or after, leaves no words; one seen only before it was sent, or on another playlist, leaves them; one made 30 ms
    before the send and read 20 ms after it, before the reply or after, leaves them, and one made since settles them; a refusal not
    the fence's leaves them, the fence's settles them; a line naming no playlist is answered by a GO seen on any) and
    `EachPlaylistsUnconfirmedGoStandsApartUntilItsOwnPlaylistAnswers` (two playlists' GOs unanswered: the bar says the latest, named,
    "· 1 more GO unconfirmed", each playlist's controls their own, a third playlist's none; a fence refusal of a GO naming none
    settles neither; one playlist's answer settles its own only; a GO naming none unanswered stands on the controls of a playlist with
    none of its own and is settled by a GO seen on any). The three `Replied` calls of
    `RefusalsFasterThanTwoHertzFlashNoFasterThanTwoHertz` pass a `WireReply`.
  - Each rule undone alone, the rest kept, made one of these tests fail (each built and run): the unconfirmed `WireOutcome`'s reply
    built from Ok and words alone (the Net test); the desk toasting an unconfirmed reply as refused (the toast and the GO tests); the
    guard reading an unconfirmed GO as a plain refusal (both GO tests); a GO seen in STATE never read as since its send (the guard's
    order test); the toast's light and mark not drawn (the toast test); the throttle reading an unconfirmed line as refused (the
    drag test); a GO seen in STATE dated when it was read, not made (the guard's order test, at the GO made before the send); an
    answer settling every playlist's words (the per-playlist test); `Ok` with an init setter (the reply test); the strip's mark not
    drawn (the toast test, and `EveryLightInEveryTemplateHasItsShapeAndWord`).
- Files: the leave's (M-PMX for this batch: `src/PlayMap.Core/Wire/Endpoints.cs` and the desk's lines this needs —
  `src/PlayMap.Net/Links/EngineLinkClient.cs`, `src/PlayMap.App/Link/DeskSession.cs`, `src/PlayMap.App/Link/FakeEngineLink.cs`,
  `src/PlayMap.App/ViewModels/Ux/GoGuard.cs`, `src/PlayMap.App/ViewModels/Ux/UxModule.cs`, `src/PlayMap.App/ViewModels/DeskAction.cs`,
  `src/PlayMap.App/Views/MainWindow.axaml`, `src/PlayMap.App/Theme/DeskStyles.axaml`; and `WireOutcome`'s three factories and
  `SendAsync`'s comment in `src/PlayMap.Net/Links/WireClient.cs`, which make the reply the desk reads), the tests above
  (`tests/PlayMap.Core.Tests/Wire/WireReplyTests.cs` new; `tests/PlayMap.Net.Tests/LinkTests.cs`,
  `tests/PlayMap.App.Tests/Ux/StatusRuleTests.cs`, `tests/PlayMap.App.Tests/Ux/GoGuardTests.cs`,
  `tests/PlayMap.App.Tests/DeskLogicTests.cs`) and this entry. No verb, catalogue
  row, STATE key, fixture, context item or wire word moves: the outcome is the reading side's, and every line on the wire is as it
  was.
- Papers notes for the integrator:
  - `docs/DESK.md`: a command the desk sends its engine waits 30 s for an answer; one written and not answered in that time, or whose
    connection ended first, is toasted "Unconfirmed — … — it may have run; look at its state", amber with △ warn, never as a refusal,
    and nothing sends it again, a drag's commit included; a GO not answered says "GO unconfirmed on <playlist> — …" in the attention
    bar (the latest, and how many more) and on that playlist's GO controls' tooltips, opens no window and flashes nothing, until the
    node's STATE shows a GO on its playlist made since it was sent or a later GO on it is answered. PM-6's note "(the desk toasts it as a refusal today (Open))" ends with this batch.
  - `docs/UX.md` (the status lights): the unconfirmed toast, and the status strip while it is the last, is a light with its shape
    (△ warn, amber); a refusal's toast keeps its amber border.
  - `docs/WIRE.md`: nothing on the wire moves; by the grammar's paragraph PM-6 asked for, a reply PlayMap did not get is "unconfirmed:
    …" (it may have run), and PlayMap's readers carry that outcome, never a refusal.
- Open:
  - The line wire's other readers read only Ok, outside the leave: `MirrorLink` (`src/PlayMap.Net/Fleet/MirrorLink.cs`) raises
    `Refused` with the link's words for an unconfirmed `SUBSCRIBE MIRROR`, and logs "refused the mirror"; `AnchorFollower`
    (`src/PlayMap.Net/Sync/AnchorFollower.cs`) logs an unconfirmed `SUBSCRIBE ANCHORS` as refused, and its `ReceiptAsync` returns
    false (read by its leader as silent) for a receipt that may have been delivered; `PatternsLink`'s not-paired reply
    (`NotPairedWords`, `src/PlayMap.Net/Links/PatternsLink.cs`) is built from Ok alone and so reads refused, though nothing was sent
    (`WireReply.NotSent` says it). Each is one line for the batch that next owns the file: read `IsUnconfirmed`/`Outcome` beside Ok.
  - A refusal's and a fault's toast keep their amber border with no shape beside it (as before this batch: only the unconfirmed toast
    draws a light). Whether every toast carries its light and mark — a refusal △ warn, a fault ✕ red — is the desk package's call
    with `StatusRuleTests`.
  - The GO guard settles an unconfirmed GO's words by any GO the node's STATE shows made on its playlist since it was sent, which
    another client's GO also is: STATE's `lastGo` row names its session, but a desk's session id changes with its connection (the
    common unconfirmed case is a dropped one), so the desk cannot tell its own GO apart; a receipt's `frame` (13.12.2) or 13.12.6's
    `RECEIPTS` would, and are wp4-peerlink's. A GO whose words stand and that the operator has looked into is cleared by the next GO
    on its playlist the node answers; no control clears them by hand (a desk action for that is the desk package's call).
  - The guard keeps one send time per playlist, the latest: a GO still in flight when a later one on its playlist is sent is dated
    from the later send, so its words stand longer, never shorter. Dating each request apart needs `DeskSession`'s `Sending` and
    `Replied` to carry a request of their own, the desk package's call.
  - After the link was down, the first push's `lastGo` rows are taken as seen (`UxModule.OnLastGo`: that push may be the STATE the
    node wrote last, so its `at` does not date them), so a GO whose connection dropped — the common unconfirmed case — is not settled
    by the row its own run left; its words stand until a later GO on that playlist is answered or seen made since. Reading those
    rows needs a date the node's push does not give, wp4-peerlink's receipts or the desk package's.
  - The quiet readers above show an unconfirmed reply's words plain where they show a refusal's, with no light; none of them says
    refused, and each reads again on its next turn.
  - Seen while validating, not this batch's: the Net suite's three Chromium page tests (`Phone/PageTests.InChromium…`) fail on this
    machine before any PlayMap code runs, at `tests/e2e/phonescan/page.mjs:12` (`chromium` undefined). The folder has no
    `node_modules`, so `load.mjs` falls back to the machine's global Playwright (1.63, installed 2026-10-22), whose CommonJS
    namespace under Node 22.22 lists fourteen named exports beside `default` with `chromium` only on `default`; `load.mjs` unwraps
    `default` only when it is the namespace's one key. The batch that next owns `tests/e2e/phonescan/load.mjs` takes `default` when the
    asked export is missing (or `npm ci` there keeps it moot). With the folder's `node_modules/playwright` linked to the global
    package for one run (and removed after), `PageTests` passed on this batch's tree (5 passed, 1 skipped); the rest of the Net suite
    passes as it is.

## Integrator notes from the round-2 fix batch (fix-context-peer-rows)

- Done: the context names the nodes this node's links reach and the timer it draws, as Show Bus 1.3 §6's P2 and P3 say them, and
  says which playlist is on which output (G24's PlayMap half; owner answer M-eye-spine; the train's PM-11, the Eye design's PM-EYE.1
  less what the plan took out). It is the spine lane's amendment "Spine: the context names its peers and the timer it draws" (round 3
  §5.7): `ContextBuilder.cs` is a spine file. Before it, `link:patterns` had one row, to `air`; `link:stagewatch` had none; an output
  that drew a `timer:` source named no Stagewatch thing; and no row said what a playlist was on. An Eye therefore drew PlayMap's card
  with no edge to the desk it follows or to the Stagewatch whose timer it puts on the wall.
  - P2, one row a link (`ContextBuilder.Build`): `{"from":"link:patterns","to":"@<the desk's id>","kind":"follows"}` and
    `{"from":"link:stagewatch","to":"@<Stagewatch's id>","kind":"follows"}`, each in its link item's own light, whatever the link's
    state (green live and paired, amber not paired or stale, red down or held). K is `follows` by §6's order: this node runs none of
    the far end's show verbs on either link; it reads the desk's state (its blackout, its clip) and Stagewatch's frames. It also posts
    its context to Stagewatch and collects approved lines there, which a link's one row does not say (reading comes before sending in
    K's order). `link:patterns -controls-> air` stays, a row between two of this node's own things (the show package still moves its
    end to `show`).
  - "not proved": both links are level 0 (§8.3's "its links to Stagewatch and Patterns prove at level 0"), so the id a row names is
    the one a hello gave, and the item that carries the row says so, as §6 P2 asks of a link not yet proved: `live · not proved`,
    `not paired · not proved`, `live · not proved, <the link's words>` (the words lead the detail, so a reader that keeps an item's
    first 160 characters keeps them). An item with no row says nothing new.
  - No row, and the item's words as they were, while a reader could not place the end (`ContextBuilder.PeerEnd`): no hello named the
    far end; the id is no §2 id (`PeerLink.IsId`: 6 to 40 letters, digits, `-` and `_`); it is this node's own; or two machines say it
    (§2's mark: §6 gives such an id no peers row, so a row to it would point at whichever of the two a reader shows — Patterns' own
    builder leaves it out for the same reason). Unknown stays unknown: nothing is guessed from the kind of a peer heard.
  - P3, the timer: `{"from":"@<Stagewatch's id>/timer","to":"output:<id>","kind":"feeds"}` for every listed output (enabled, not
    virtual) that draws a `timer:` source, in the Stagewatch link's light — the time on the wall is only as good as the link — and
    only while the link names Stagewatch's id. `timer` is the id Stagewatch's own context gives its timer
    (`ContextBuilder.StagewatchTimerItem`). It is this node's claim about its own output: no item of this node's is Stagewatch's
    thing (P1).
  - Which playlist is on which output: `{"from":"playlist:<id>","to":"output:<id>","kind":"feeds"}`, in the playlist item's own light
    (grey while idle, green playing, red with its file missing), in the project's order of playlists.
  - What an output draws (`ContextBuilder.Drawn`) is read as the render reads the project (`SourceResolver`, `EngineSources.Route`,
    `StageRenderer`), so a row is claimed only for what the render draws of the project as the builder sees it (what the walk does
    not see is under Open): a source output its source; a canvas output the canvas its source's id names, layer by layer; a
    projector output, when its projector exists, the stage's surfaces. A layer is followed while it is visible, has some opacity
    and a rectangle, on a canvas with a size; a surface while it is visible, has some opacity and lies on a mesh the project holds
    (`StageRenderer.DrawSurfaces` skips a surface with no mesh) or, pixel-mapped, sits on that output's projector, where it is
    drawn as its quad with or without a mesh. A playlist on the way is on the output, idle or not; past it only its item on the air
    is followed, and only where the render routes a playlist to its item — a canvas or another playlist — both items while one
    mixes into the next. Canvases nest four deep and playlists eight, never inside themselves (`CanvasDepth`, `PlaylistDepth`: the
    render's own `MaxCanvasDepth` and `MaxPlaylistDepth`, held equal by a test). A canvas is read once, where the output first
    reaches it, as the render composes it once a frame (`SourceResolver.Canvas` hands back the frame's picture before it looks at
    the depth): reached again it is that same picture, whatever was too deep to draw in it the first time; one reached too deep is
    black there, is not composed, and is read where it is next reached within the depth. The air's blackout, a test pattern and a
    panic's safe look stand over all of it and are said by the `air` and `show` items; the rows are what is drawn under them, and
    a timer's row stays in its link's light while one of them covers the output.
  - The rows with an end on another node lead `links`, ahead of every other row: a reader that keeps the first of a long list
    (Stagewatch's keeps the first 400 valid ones, Patterns' the first 400), this node's own bound and a post trimmed from its end
    (fix-stagewatch-context-size) leave them out last. Last is not never: `ContextFit` leaves out every link before it leaves out a
    command, so a post that has to leave out commands carries no link at all (measured below).
  - §6's size for links is kept (`ContextBuilder.MaxLinks`, 400, §14 `context.links`, held to the contract's copy by a test): these
    rows are one per playlist on an output and one per output that draws the timer, so a wall of 16 canvas outputs showing 30
    playlists says 480 by itself. Past 400 the builder leaves links out as §6 orders its trimming — the last grey rows first, then
    the last of the others — after every hook has added its rows (`AddOpsContext`, `AddModuleContext` and `ContextShape`'s
    `show → outputs`), so the rows between nodes, which lead the list and are never grey (a link item's light is green, amber or
    red), go last; and one grey item says how many: `{"id":"context:links","kind":"health","label":"Context","light":"grey",
    "state":"left out: 80 links (a context lists at most 400)"}` (`LinksLeftOutId`; its own id, since a post `ContextFit` trims
    further adds §6's `context:trimmed` beside it, and the two say different things). A context at or under the bound is whole and
    carries no such item.
  - Taken out by the plan, and not here: the rows for drawn Stagewatch windows (PlayMap draws none until wp4-showbus-windows; the
    train's PM-15c), and the held blackout's age (said by the link's words since fix-peerlink-core and fix-stagewatch-timer-air).
- Tests (`tests/PlayMap.Engine.Tests/ContextLinkTests.cs`, the plan's validate class; ten new beside its five, 23 cases with the
  two theories' ten rows):
  - `EachLinkIsOneRowToTheNodeItsHelloNamedAndItsItemSaysNotProved`: the two rows, leading the list, the items' words, the
    `controls` row kept, no item that is another node's, every other end §6's link end within §14's sizes
    (`context.link.end.chars`, `hello.id.min`/`max`, `context.item.id.chars` read from the contract's copy), the row as sent and as
    this tree's reader reads it back, and the row's light in each state of the link.
  - `ALinkWhoseFarEndNoReaderCouldPlaceNamesNoNode` (eight rows: no id, this node's id, an id in conflict, five that are no §2 id): no
    row with an `@` end, the items' words as before; the id in conflict is named once its mark is gone.
  - `EveryOutputThatDrawsTheTimerIsFedByStagewatchsTimer`: a source output, a canvas output through a layer and a projector output
    through a surface each have their row; an output that draws none, a disabled one and a virtual one have none; the rows amber
    with the link not paired and red with it down; none with no Stagewatch named or followed; the desk's id never stands for
    Stagewatch's.
  - `WhatTheRenderDoesNotDrawIsNotClaimed`: a hidden layer, a transparent one, one with no rectangle, a canvas with no width or no
    height; a hidden surface, a transparent one, one whose mesh the project does not hold (none listed, or another id), a
    pixel-mapped one on another projector (and its row on its own, with or without a mesh); a projector output whose projector is
    gone; a canvas output whose source is no canvas; a source output set to none; a timer left on a projector output's source. The
    tests' stage holds the mesh its surfaces lie on (`WallMesh`).
  - `APlaylistFeedsTheOutputsItIsOnAndOnlyItsItemOnTheAirIsFollowedPastIt`: playlists as a source, on a layer and on a surface, grey
    idle and green playing; a GO into a fading canvas item that carries the timer (both pictures on the air) and a cut to it; the
    timer as a playlist's own item (no row); an item that plays another playlist, idle and playing; a playlist on no output.
  - `TheWalkOfWhatAnOutputDrawsStopsWhereTheRenderDoes`: the two depths equal the render's; the timer four canvases deep is claimed
    and five deep is not; a canvas that holds itself; sixteen layers of sixteen layers three deep; a canvas first reached where its
    timer is too deep and shown again by a nearer layer (no row: it is the one picture, black where the timer would be), the same
    two layers the other way round (a row), and a canvas reached too deep and then within the depth (a row: it was not composed
    the first time); eight playlists playing one another all on the output with the last one's timer, the ninth of nine with no
    row and no timer; two playlists that play each other, each on the output once.
  - `AContextListsAtMostSection14sLinksTheRowsBetweenNodesKeptAndWhatWasLeftOutSaid`: `MaxLinks` is §14's `context.links`; a show
    under the bound and one exactly at it are whole with no `context:links` item; one row past it lists 400, the same 400, and
    says "left out: 1 link"; 21 outputs each showing twenty idle playlists and the timer (420 grey rows) list 400 with the two
    links' rows and the 21 timer rows whole and first, the grey rows gone from the end and their number said; one playlist
    playing keeps its 21 green rows, the last output's among them; every playlist playing (no grey row) loses the last rows and
    keeps the rows between nodes whole and first; every kept link names an item the context lists or another node.
  - `AStressShowsFittedPostLeavesTheRowsBetweenNodesUntilLast` (two rows; the stress show with both links naming their far ends,
    sixteen outputs drawing the timer, eight showing a playlist that plays and eight an idle one, 165 links, twenty 64 KB journal
    rows): the 18 rows between nodes lead the built list; the post is within 65,536 bytes; a row between nodes is left out only
    once every other link is. With the hello table full (128 peers heard) the post is 65,325 bytes and leaves out 20 recent, all
    165 links and 17 commands — no link is posted, the rows between nodes with the rest. With 8 peers heard it is 65,428 bytes,
    leaves out 20 recent and 112 links, no command and no grey link kept, and all 18 rows between nodes are in it, first, byte for
    byte.
  - `TheBusyNodesContextClaimsNothingItsOutputsDoNotDraw`: the busy show's canvas outputs name a playlist's id, which is no canvas,
    and its projector outputs see no surface, so its golden (`Fleet/Golden/context-busy.json`) has no new row and is unchanged.
  - `TheIdALinkNamesIsTheOneAHelloGaveFromItsAddressAndDoor` (a node on the host rig, a Stagewatch and a Patterns desk played beside
    it): with no hello neither live link names a node, nor with a hello of another kind from the link's address and door or a
    Stagewatch's from another machine; a Stagewatch hello from the link's address with the link's port among its doors gives the
    link's row and the timer's, in `CONTEXT` on the wire and in the context the played Stagewatch takes at
    `/api/peers/context`; a hello from another machine that says the link's address as its host name names nothing and takes no
    name away; a Patterns hello on another door names nothing and one from the link's address on the link's door does; STATE's
    `links` rows keep their keys; a second Stagewatch hello that fits takes the name away again; the Patterns link dialled again by
    name (`localhost`) is named only by a hello that says that host name, whatever address it came from, still while that hello is
    stale and no longer once it is gone.
  - Each rule undone alone, the rest kept, made a test of the class fail (41 changes on the tree as committed, each built and run):
    the rows not leading; "not proved" not said; an id in conflict, this node's own, or any text taken as an id; the timer's row
    always green; the link's row `controls`; a hidden layer, a transparent one, one with no rectangle, a canvas with no size, one
    with no height; a hidden surface, a transparent one, one with no mesh, a pixel-mapped one needing a mesh, one on any
    projector; a projector that is gone; a canvas output's source followed whatever its kind; every kind of item followed past a
    playlist; the mix not followed; five canvases deep and nine playlists deep, by the constants and by the walk's own
    comparisons; a canvas reached too deep remembered; a canvas read again where it is reached again; a playlist's row always
    green; an idle playlist given no row; no bound on the links; grey rows not left out first; grey rows left out from the front;
    the left-out item not added; the bound one late; and in the host, a hello on any door, the first hello that fits, a hello
    of any kind, a hello that is gone, a live hello alone, a claimed host name taken for a link to an address, and a link to a
    name never named. A playlist played again inside itself was not run this time (the walk does not end); following an idle
    playlist's item moves nothing, since an idle lane holds no source, so that check is the render's own rule said twice.
- Files: the leave's — `src/PlayMap.Engine/ContextBuilder.cs` through the spine lane, `tests/PlayMap.Engine.Tests/ContextLinkTests.cs`
  and this entry — and two files outside it, asked of the owner before the push; the owner extended the leave to both on 2026-11-11:
  - `src/PlayMap.Engine/Seams.cs` (a spine file, through the same lane): `LinkView` gains the init-only `PeerId`, "" by default; its
    positional shape and every caller are unchanged, as `PeerView.Conflict` was added by fix-showbus-1.3. Six lines in, two out.
  - `src/PlayMap.Engine/Host/NetworkHost.cs` (no round-3 package's and no spine file; in the leave of six batches before this
    one): `Patterns()` and `Stagewatch()` fill `PeerId` from `HeardId`, new, which reads the hello table: the id of the one peer of
    the link's kind, still heard (live or stale, not gone), whose hello names the link's port among its doors, or names no door,
    and that came from the link's address — or, where the link's host is a name and not an address, says that host name; ""
    when none fits or more than one does. A link to an address is never named by what a hello says of itself: a machine elsewhere
    on the show network that says the address as its host name names nothing and takes no name away. The link's address is read
    as its host, a colon and its port, split at the last colon, and an address is compared as an address, so an IPv6 host is read
    whole. Nineteen lines in, two out. It is more than a line: it is the one rule that says which hello a link's far end is,
    and it has no smaller form the leave could hold (below).
  - Why they are needed: the seam gave the context a link's state, host, pairing and words, and no id; a peers row has no address
    (`PeerView`), so the builder could not tell which Patterns or Stagewatch heard is the one a link dials without guessing by kind.
    Carrying the hello's address and doors on `PeerView` instead, with the rule in `ContextBuilder`, edits the same two files and
    puts addresses on a seam the context reads. Without the two hunks every row of this batch but the playlists' stays unsaid:
    `ContextBuilder` reads `PeerId` and names nobody while it is "", so the leave's own lines stand with or without them.
  - No verb, catalogue row, card, STATE key or fixture moves: STATE's `links` rows are as they were (the id is not written there),
    and the golden context is byte for byte the same.
- Papers notes for the integrator:
  - `docs/SHOWBUS-NODE.md` (what PlayMap publishes; the train's PM-12 writes it with the posted context): the two P2 rows and
    their "not proved" words, the P3 timer rows, the playlist rows, what counts as drawn and what the walk does not see (Open's
    list: a live input's fallback, what covers or hides a picture), that a timer's row keeps its link's light under the air's
    blackout, that the rows lead `links`, the 400 bound with its `context:links` item, and that a post which leaves out commands
    carries no link.
  - `docs/WIRE.md`, by `CONTEXT`: a link's end may be `@<node id>` or `@<node id>/<item id>` (§6); at most 400 links, and the
    `context:links` item when some were left out.
  - `docs/FLEET.md`'s P1–P3 notes on what Patterns draws of PlayMap: with Patterns' Round 98 an Eye places these ends; the copy of
    Patterns' reader this tree's `PatternsEyeContractTests` holds (`PatternsEyeCopy`, patterns-svc bcdbf28) leaves a link out
    whose end it cannot place, as §6 says a reader that predates P1–P8 does.
  - `docs/ROADMAP.md`: G24's PlayMap half done but for P7 and the windows rows (Open).
  - Stagewatch's copy of `context-busy.json` and Patterns' need no refresh: the golden did not move.
- Every reader (where the rows reach, and where they do not):
  - reached, since each takes the context as built: `CONTEXT` on the wire and `/ws`, `GET /api/context`, MCP's `get_context`, the
    context posted to Stagewatch (fitted by `ContextFit`, which leaves links out the last first, grey ones before the rest, so
    the rows between nodes are the last links to go — and go with the rest once a post has to leave out commands), and Patterns
    once it reads this node's context;
  - a link's view moving (a hello first heard from its address) is seen by the network host's watch, which compares the views, so
    the node's facts move and a subscribed `CONTEXT` is pushed;
  - not reached, by design: STATE (`links.patterns`, `links.stagewatch` carry no peer id; the 13.16.3 record with its `peer` is
    wp4-peerlink's), the desk, the Companion module, preflight's `LinksCheck` and the assistant's `StateExplainer` (none reads the
    context's links; the assistant reads the context whole through MCP).
- Open:
  - The ask above (`Seams.cs`' property; `NetworkHost.cs`' `HeardId` and its two call sites) is answered: the owner extended the
    leave to both on 2026-11-11.
  - The id is a hello's alone. A link to a typed address no hello is heard from — another subnet, or one machine with no network,
    where §2 has no hello — names no node, so on a one-laptop rig neither row appears. The desk's `CONTEXT` answer names its id too
    (`PatternsLink.ContextJson`'s `node.id`, read only once paired); taking it costs a parse of the desk's context at every read or a
    cache in the host, and nothing a Stagewatch says at level 0 names its own id (its verdict names this node). Both end with
    wp4-peerlink: LINK's verdict carries the far end's id and the 13.16.3 record its `peer`, which then fills `PeerId`.
  - A link to a name is named by the hello that says that host name, and a hello says what it likes: at level 0 any machine on
    the show network can have its id named as such a link's far end, or say the name too so that none is. §6 P2 lets a link not
    yet proved name the id a hello gave, and the item says "not proved"; it ends with LINK's verdict (wp4-peerlink).
  - The hello's address is the one the table dials for that id (`ShowBusPeer.Address`), not every address it was heard from: a
    link that keeps an address the table has moved off names no node until they agree again.
  - What the walk does not see, each a place the rows and the wall can differ:
    - a live input's loss fallback (`LiveSettings.Fallback`, routed by `EngineSources.LossOf`) may be a canvas, a playlist or the
      timer; while the feed is lost the output draws it and no row says so (the builder has no seam that says a feed is lost);
    - the air's blackout, a test pattern and a panic's safe look cover an output while its timer and playlist rows keep their
      lights. Greying the timer's row under a blackout was weighed and left: a playing playlist's row stays green under the same
      blackout, a pattern or a safe look would need the same and is not one flag, and a grey row is the first a trimmed post and
      this node's own bound leave out, so the edges between nodes would go first exactly while the air is covered. The `air` and
      `show` items say the cover; a reader words the row as this node's claim;
    - a layer or surface wholly behind an opaque one, and a surface outside its projector's picture or masked away, are claimed
      as drawn;
    - a mesh asset the project lists whose file failed to load on this node is taken as there (the render skips its surface);
    - past four canvases deep the claim follows each output alone, in its own order: the render's canvas pictures are one a
      frame for the whole node (`SourceResolver`'s cache), so which output composes a canvas first — and a surface with no mesh,
      whose source the render still resolves — can decide what a later one shows of it; a playlist's mix is likewise one a
      frame, where the walk reads the playlist again from each place.
  - P7 is not kept: `ContextShape` puts `link:*` tenth of its twelve buckets and folds green outputs into `outputs`, so a link
    item or an output the timer feeds can fall outside the first twelve. The owner left `ContextShape.cs` and `EyeContextTests` out
    of this round (M-eye-spine: they are not spine files); Patterns' Round 98 forces link items and chain ends whatever their place.
    §8.3 has no "not kept" row for it yet: one for the contract's next text.
  - The item's words carry no scope ("scope post") and no 13.16.3 state words, and the lights are today's (a live, paired level-0
    link is green, where 13.16.2's `legacy` flag is amber): the record and its lights are wp4-peerlink's.
  - §6's other counts and field sizes (`context.items` 200, `recent`, `commands`, an item's state and label) are as
    fix-stagewatch-context-size's Open left them; only `context.links` is kept here. The `context:links` item is one more item
    of a context that may already list 200.
  - Seen while reading the render for `Drawn`, not this batch's: a `timer:` source as a playlist's own item is given a length
    (`EngineCore.Transport.cs`, with generators and colours) and draws black — `EngineSources.Route` routes a playlist only to a
    drawn picture or another playlist, and `ItemFrame` reads only media and live inputs — so `PLAYLIST ADD <list> timer:stagewatch`
    is taken and shows nothing. The context claims no row for it. For the package that owns `Rendering/EngineSources.cs`.
  - `EngineCore.PlaylistsShownBy` (the panic's, `Show/EngineCore.Panic.cs`) answers a nearby question more widely — every playlist
    an output's picture could come from, any item, an output's source whatever its mode — which is right for a panic's release and
    too wide for a claim. `ShowingWords` (wp3-desk-map's hook, empty in this tree) will say what each output shows; when it lands
    the integrator may want one walk behind both it and `Drawn`.

## Integrator notes from the round-2 fix batch (fix-wire-state-after-proof)

- Done: on the TCP line wire a connection that has not paired when it says HELLO hears its greeting STATE only right after
  "OK paired", never before (the owner's answer of 2026-11-14: "PlayMap changes: hold the STATE until the proof"; Stagewatch's
  WHATS_NEXT finding "PlayMap's early STATE counted malformed"). Before, the HELLO case greeted every TCP session at once, paired or
  not; only the web port's line channel waited. A PeerLink dialler discards and counts what it hears before its proof (Show Bus 1.3
  §13.6.3), so every level-0 line-wire link to PlayMap that pairs by proof carried the malformed flag from its first moment though
  it read every line whole, and a client that never proved heard the node's STATE and every later push of it. A link paired at
  HELLO keeps its greeting there (Open says what that leaves).
  - `src/PlayMap.Net/Wire/WireSession.cs`: the HELLO case asks `Paired` alone, no longer `_strict && Paired`: an unpaired session
    sets `_greetOnPairing`, and `Greet()` — the one path the strict channel already had — says the greeting STATE right after
    "OK paired" (a proof, or plain AUTH from this machine) and only then makes the session a STATE listener (`_wantsState`). A
    session paired at HELLO (no token asked, an address the settings trust, loopback when the settings trust it, or a proof before
    HELLO) is greeted right after HELLO's OK as before; the desk's NONCE after a trusted HELLO still follows the greeting. The
    class comment states the rule for every channel.
  - Later pushes: an unpaired TCP session was a STATE listener from HELLO on, so the push fan-out (`LineSessions.PushState`, which
    pushes to every session whose `WantsState` holds) sent it every change before it paired — the same finding, held by the same
    line: `_wantsState` stays false until `Greet()`. A wrong proof pairs nothing and greets nothing.
  - Nothing else moves: no verb, word, catalogue row, STATE key or order of other replies. An unpaired TCP session's own `STATE`
    query and `SUBSCRIBE STATE` are reads it asks for (WIRE.md's "queries are open") and are answered as before.
- Every reader of the TCP wire in this tree still gets its STATE: the desk's `EngineLinkClient` (on this machine trusted, so greeted
  at HELLO; elsewhere greeted after its proof's "OK paired", which `WireClient` takes beside the STATE line as any line); the
  backup's `MirrorLink` and the sync member's `AnchorFollower` (each reads only the feed it subscribes to, `MIRROR …` or `ANCHOR …`
  lines, and no STATE line, so when its greeting comes changes nothing it reads); the Companion module (it opens `/ws`, which already held the greeting; on its TCP fallback it holds anything heard
  before the pairing, and its own fake node, `integrations/companion-module-playmap/test/fake-node.ts`, already greets an unpaired
  session only after "OK paired", so its tests model the rule now kept). `PatternsLink` and the Stagewatch links read peers, not a
  PlayMap. The assistant runs in the engine and reads no wire.
- Tests (`tests/PlayMap.Net.Tests/WireServerTests.cs`, on the real TCP wire; helper `NextAfterAsync` reads the very next line):
  - new `AnUnpairedTcpConnectionHearsItsGreetingStateOnlyRightAfterOkPaired`: NONCE, HELLO → OK and nothing within 600 ms; a change
    pushed to a paired witness beside it (seq 2) reaches it not at all (its next line is its PING's PONG); AUTH-PROOF → "OK paired"
    then exactly one greeting STATE, the node's STATE now (seq 2), then its PING's PONG and nothing more; from then a change is
    pushed to it (seq 3).
  - new `AWrongProofOnTcpHearsNoState`: HELLO, a wrong AUTH-PROOF → the refusal and its fresh NONCE, then its PING's PONG, no STATE.
  - new `AConnectionPairedWhenItSaysHelloHearsStateRightAfterHello`: trusted loopback, a node with no token, a proof before HELLO:
    STATE right after HELLO's OK; plain AUTH from this machine after an unpaired HELLO: "OK @a paired" then STATE.
  - Existing tests unchanged and green: the TCP transcripts (`ThePatternsTranscriptReplaysExactly` reads STATE among the pushes
    after pairing, as it always could), the strict channel's `Companion/LineWebSocketTests`, and the Engine suite's Fleet, Companion,
    Host and Sync tests, `ContextLinkTests` and `StagewatchSinkTests`. No test elsewhere asserted the old order.
  - With the HELLO case's `_strict &&` put back alone, all three new tests fail (built and run).
- Files: the leave's — `src/PlayMap.Net/Wire/WireSession.cs`, `tests/PlayMap.Net.Tests/WireServerTests.cs`, the papers that word a
  connection's life (`docs/WIRE.md` "A connection's life", steps 2 and 3; `docs/COMPANION.md`, the door and the link;
  `docs/wire/companion.md`, the module's reads; `docs/round2/design/companion.md`, the handshake's step 4; `docs/SHOWBUS-NODE.md`,
  §2's AI row and §5 item 2, which said 9941 sends STATE on HELLO) and this entry. `docs/round2/research/companion.md` ("`HELLO`
  makes the session a STATE listener") is a dated research record, not the wire's description, and is left as it was.
- Open:
  - A session unpaired at HELLO that becomes paired without a proof — its address added to the trusted list, or the node's token
    cleared, while it is connected — is never greeted (it was before, on TCP, from HELLO on), as the web port's channel never was:
    it hears STATE when it asks (`STATE`, `SUBSCRIBE STATE`) or on its next connection. Greeting it from `Refresh` was weighed and
    left: such a dialler is still in its handshake (no "OK paired" came), so §13.6.3 has it discard what it would hear.
    Moved by fix-wire-greeting-after-handshake: it is now greeted right before the answer to its next line that is no handshake
    word, once it is paired (its handshake is over by then); still never from `Refresh`.
  - A desk on another machine whose token is missing or wrong (pairing NeedsToken or Refused) now draws no STATE from the node
    until it pairs, where before it showed the node's state read-only from the greeting; its pairing light says why. Whether the
    desk asks `STATE` while it waits for a token is the desk package's call.
  - An unpaired TCP session's explicit `SUBSCRIBE STATE` still makes it a listener before it pairs (step 4's open queries). Whether
    a subscription also waits for the proof on TCP, as on the web port, moves a verb's answer and is the owner's call.
  - A dialler paired at HELLO — its address trusted, loopback when the settings trust it, or a node that asks no token — still
    hears its greeting STATE right after HELLO's OK, as the batch keeps. A level-0 PeerLink dialler that says HELLO and then LINK
    hears that STATE between HELLO's OK and LINK's ERR, while its handshake is still open, and may still discard and count it
    (Stagewatch's PlayoutLink on the one-laptop topology over loopback). Holding that greeting too moves the paired-at-HELLO
    order the desk and Patterns' Lines devices read, and is the owner's call. Taken by fix-wire-greeting-after-handshake (the
    owner's "Yes" of 2026-11-14): see that entry.
  - A session that paired and was greeted, then unpaired by a new token (`WireServer.UpdateSettings` → `Refresh`), keeps
    `_wantsState` and goes on hearing STATE's pushes while unpaired, on TCP and on the web port alike; it predates this batch.
    Holding it means dropping the listener when `Paired` turns false unless the client asked with `SUBSCRIBE STATE`, and re-arming
    the greeting for a new proof; `Refresh` runs off the session's thread, so it is a change of its own, left for the wire's owner.
  - Ask for the owner — comments outside this leave that now state the old order, each true only for a session paired at HELLO:
    `src/PlayMap.Net/Wire/WireServer.cs` (the class summary, "HELLO makes a STATE listener"), `src/PlayMap.Net/Links/EngineLinkClient.cs`
    (the class summary, "HELLO PlayMapDesk (which makes it a STATE listener)") and
    `integrations/companion-module-playmap/src/link/session.ts` (the pending HELLO's comment, "its OK is read in the same tick as
    the greeting STATE that follows it"). Suggested words: "HELLO makes a session that is paired a STATE listener; one that is not
    becomes one at OK paired". Behaviour is right either way; left unedited for whoever owns each file. Taken by
    fix-wire-greeting-after-handshake (the owner's "Yes" of 2026-11-14): the three comments reworded, comment lines only.
  - Seen while validating, not this batch's: the Net suite's three Chromium page tests fail on this machine before any PlayMap code
    runs, as fix-desk-unconfirmed's entry says (`tests/e2e/phonescan/load.mjs`); the rest of the Net suite passes.

## Integrator notes from the round-2 fix batch (fix-wire-greeting-after-handshake)

- Done: a connection paired when it says HELLO no longer hears its greeting STATE inside a dialler's open handshake (the owner's
  second answer of 2026-11-14 in Stagewatch's `docs/ecosystem/owner-answers.md`: "should PlayMap hold the greeting there too?" —
  "Yes"). Before, such a connection heard STATE right after HELLO's OK, so a PeerLink dialler that says HELLO and then LINK — or,
  as Stagewatch's PlayoutLink at level 0 does on one machine, HELLO and then its probe `@hi PING`, then plain AUTH or, with no
  token asked, `@st STATUS` — heard a STATE before its handshake ended and discarded and counted it (Show Bus 1.3 §13.6.3).
  - The rule, one sentence in `WireSession`'s class comment and in `docs/WIRE.md` step 2: the greeting STATE is owed from the
    first HELLO, said once a connection and only to a paired one, at the first of — at once when the connection is paired and no
    line of it waits behind its HELLO (a listener); right after "OK paired" or "OK open"; or right before the answer to its first
    line, once paired, that is not a handshake word (HELLO, NONCE, AUTH, AUTH-PROOF, PING, and LINK in 13.6.4's two forms,
    `LINK <offer> …` and `LINK PROOF …`, never the node's own `LINK STAGEWATCH|PATTERNS`). Until it is said the connection is no
    STATE listener, so no push reaches it either.
  - The bytes it rests on (Stagewatch at a12fb02, read-only): `PlayoutLink` sets `OffersLink = false`, so its core's `Greet`
    (`src/Timer.Core/PeerLink.cs`) writes HELLO alone and goes to level 0; the link then writes its probe `@hi PING <t>`, each line
    its own `Stream.WriteAsync` on a socket with `NoDelay`, so HELLO and the probe leave as separate segments; then plain AUTH (one
    machine, with a token) or, when no proof is asked, `@st STATUS` and `@ctx CONTEXT` once its pairing settles (`Settle`). The
    connector discards every line while its phase is the handshake, which at level 0 ends only when its carrier settles the
    pairing (`OK paired` to its AUTH or AUTH-PROOF, or `AsksNoProof` after the probe's answer). A connector that offers LINK
    (13.6.4: HELLO, then LINK) is a future one; the tests model its order, and LINK's ERR is not the end of its handshake
    either. So the greeting waits for "OK paired" or for the dialler's first other line.
  - No timer and nothing waited on: whether a line waits behind HELLO is read as the session asks its next read (the channel's
    `ReadLineAsync` is already complete when a line is in), never waited for. No verb, word or catalogue row; no line any other
    client reads moves but the greeting. The proof path (cb9be004) and the strict channel's rules are as they were; a greeting
    that faults is the HELLO's fault, said with its id, and the line being read goes on. A second HELLO greets nothing (before,
    a paired connection's second HELLO greeted again).
  - `src/PlayMap.Net/Wire/WireSession.cs`: `_greetOnPairing` gives way to a `Greeting` state (none, owed, dialling, said), the
    HELLO case owes it instead of saying it, `RunAsync` greets a listener when nothing waits behind its HELLO, `HandleAsync` greets
    before a paired line that is no handshake word (`IsHandshake`) and marks a dialler at its first handshake word behind HELLO,
    `Greet()` is said once (as before after OK paired / OK open), `GreetFor` says it with the HELLO's fault handling. A line the
    session skips unanswered right behind HELLO (blank, a peer's own answer, an `OK`/`ERR` verb) is no line: `Skipped` leaves
    the listener question open for the next read, so `HELLO x\n\n` then silence is still greeted.
- Every reader of the paired-at-HELLO order still hears its STATE, traced: the desk's `EngineLinkClient` (HELLO PlayMapDesk, its
  first PING and SUBSCRIBE PROJECT race behind it: greeted at once if nothing is in yet, else right before SUBSCRIBE's answer; the
  NONCE that asks a trusted desk to prove now comes before the greeting when the greeting is deferred); `WireClient`'s other
  readers, `MirrorLink` and `AnchorFollower` (they read their own feed, not STATE, and subscribe at once); `PatternsLink` and the
  Stagewatch links read peers, not a PlayMap; the Companion module on `/ws` and on its TCP fallback (it says nothing after HELLO
  until its OK, so it is greeted right behind the OK as before, and its fake node, `test/fake-node.ts`, greets a paired session
  right after HELLO's OK, the same order); Patterns' Lines devices never say HELLO (no greeting, as before) and its Show Bus node
  devices do not read PlayMap at Patterns' HEAD c265352 (its 97.2 work in progress does: see Open); Stagewatch's PlayoutLink at
  level 0, which offers no LINK (HELLO, `@hi PING`, then plain AUTH on one machine, or with no token `@st STATUS` once settled):
  when its probe is already in behind HELLO as the node next reads, it is greeted right after its "OK paired" or right before
  `@st STATUS`'s answer, both after its pairing settles, so its greeting is taken; when the probe is not in yet, it is greeted
  at HELLO as before, discards and counts that STATE, and loses nothing, because it asks `@st STATUS` once it settles (no
  measurement this round of which way the race goes on one laptop). A future connector that offers LINK is greeted after
  LINK's ERR the same way when its lines are in behind HELLO; AGMessage's
  `peerlinks.js` reads PlayMap over HTTP, not the line wire; Stagewatch's interop lane (`tests/interop/lib/wire.cjs`) pairs by
  proof and asks STATE.
- Tests (`tests/PlayMap.Net.Tests/WireServerTests.cs`, on the real TCP wire; each new one fails with the HEAD session, built and
  run):
  - new `ATrustedDiallerThatSaysHelloThenLinkHearsItsGreetingOnlyOnceItsHandshakeEnds`: trusted loopback, HELLO + LINK + the probe
    in one write → OK, LINK's ERR (whose words do not begin with LINK, so a 13.6.8 connector reads level 0), the PONG, no STATE and
    no push of a change; plain AUTH → "OK @pa paired" then exactly one greeting STATE (the node's now, seq 2), then pushes. On a
    node that asks no token: HELLO + LINK → OK, ERR, nothing; its next line `@st STATE` → the greeting, then the answer.
  - new `ATrustedConnectionWithALineBehindHelloHearsItsGreetingBeforeThatLinesAnswer`: the desk's order (HELLO PlayMapDesk,
    `@d1 PING`, `@d2 SUBSCRIBE PROJECT`) → OK, NONCE, PONG, STATE, "OK @d2 subscribed project", PROJECT; HELLO + a CONTEXT query →
    OK, STATE, the query's answer (that half is a guard of the order, which the greeting at HELLO kept too).
  - new `AListenerIsGreetedAtHelloAndASecondHelloGreetsNoSecondTime`: trusted, and paired by proof: one greeting, then a change
    held in the push throttle (the test's clock), a second HELLO → OK and nothing, then the push once the window ends.
  - new `ATrustedDiallerThatSaysLinkProofHearsNoStateUntilItsFirstOtherLine`: HELLO + `@l2 LINK PROOF …` + `@p PING 1` in one
    write → OK, ERR, PONG, no STATE and no push; `@st STATE` → the greeting (seq 2), then the answer.
  - new `ATrustedDiallerThatAsksNonceBehindHelloIsGreetedRightAfterOkPaired`: HELLO + `@n NONCE` in one write → OK, the nonce,
    nothing; AUTH-PROOF over it → "OK paired", then one greeting.
  - new `AConnectionPairedBySettingsAfterHelloIsGreetedBeforeItsNextLinesAnswer`: unpaired HELLO → OK and nothing; the token
    cleared by `UpdateSettings` → nothing; `@c CONTEXT` → the greeting, then the answer (the "Moved" line above).
  - new `ASkippedLineBehindHelloLeavesAListenerGreeted`: HELLO followed in one write by a blank line, a bare `OK`, or `@x OK 1`,
    then silence → OK, then the greeting (fails with `Skipped` disabled, built and run).
  - Unchanged and green: cb9be004's three (`AnUnpairedTcpConnectionHearsItsGreetingStateOnlyRightAfterOkPaired`,
    `AWrongProofOnTcpHearsNoState`, `AConnectionPairedWhenItSaysHelloHearsStateRightAfterHello` — a listener, nothing behind its
    HELLO), the strict channel's `Companion/LineWebSocketTests` (`OnATrustedAddressItIsPairedAtOnce…` is a listener too),
    `DeskIdentityTests`, the Stagewatch-style transcripts, and the Engine suite's ContextLinkTests, Companion, Fleet, Sync and
    StagewatchSink tests. No test elsewhere asserted the old order; none was edited. The module: eslint, prettier and typecheck of
    `session.ts` and its 176 tests pass.
- Files: the leave's — `src/PlayMap.Net/Wire/WireSession.cs`, `tests/PlayMap.Net.Tests/WireServerTests.cs`, `docs/WIRE.md` ("A
  connection's life", steps 2 and 3), `docs/SHOWBUS-NODE.md` (§2's AI row), `docs/round2/design/companion.md` (the handshake's
  step 4), the comment lines of `src/PlayMap.Net/Wire/WireServer.cs` (class summary), `src/PlayMap.Net/Links/EngineLinkClient.cs`
  (class summary) and `integrations/companion-module-playmap/src/link/session.ts` (the pending HELLO's comment), and this entry.
  `docs/COMPANION.md` and `docs/wire/companion.md` word only the unpaired order, which holds.
- Open:
  - A dialler whose next line is not in when the node next reads after its HELLO — one that waits for HELLO's OK before it says
    LINK (the order 13.6.4's transcript draws), or whose lines cross a network in segments far apart — is taken for a listener and
    greeted at HELLO, inside its handshake, as every paired connection was before. The session cannot tell it from a listener
    without waiting, which the batch does not do. Stagewatch's PlayoutLink writes HELLO and its probe as two writes back to back
    on a NoDelay socket, so whether the probe is in when the node next reads on one machine is a race, unmeasured (no
    measurement this round); when the race is lost PlayoutLink loses only a counted discard, because it asks `@st STATUS` after
    it settles. Closing it fully needs a listener to say so (a word the wire has not got) or the node to wait (a clock): the
    owner's call.
  - A dialler that waits for HELLO's OK before NONCE or AUTH-PROOF, on a trusted address, is greeted at HELLO, inside its
    handshake, and (the greeting said once) hears no STATE after its "OK paired". The first such reader is Patterns' Show Bus
    node session of its 97.2 work in progress (`src/Patterns.Core/Services/ShowBusNodeSession.cs`, untracked at Patterns'
    c265352): `@dh HELLO …`, its OK, then `@dn NONCE` and the proof when it holds a Secret; it discards and counts that STATE with
    words (`DiscardedWords`) that would call a current PlayMap "an older build". The owner's options, with their costs: (a)
    Patterns writes HELLO and its NONCE ask in one write — a Patterns-side change, and still a race; (b) PlayMap greets once
    more right after "OK paired" for a connection it greeted at HELLO that then proves — no clock, but STATE is no longer said
    exactly once a connection; (c) accept the counted discard — once paired Patterns sends `SUBSCRIBE OFF` and `SUBSCRIBE CONTEXT`, so
    it loses nothing it reads, but its discard words are then wrong about PlayMap and want rewording on Patterns' side.
  - A connection that says HELLO and then only handshake words (a PING loop) and listens is greeted at its first other line, or at
    "OK paired", and never otherwise; `SUBSCRIBE STATE` or `STATE` greets it at once.
  - When the greeting is deferred for the desk, the NONCE that asks a trusted desk to prove comes before the greeting rather than
    after it; `WireClient` reads them apart, so nothing it does changes.
  - What the engine itself answers to `LINK 1 …` was read, not run: `EngineCore.Router` refuses a line the catalogue does not match
    with `unknown verb '<word>' — HELP lists the vocabulary`, and no catalogue row is LINK alone, so a connector reads it as level 0
    (13.6.8: an ERR to LINK whose words do not begin with LINK); the tests' fake answers "unknown word". An Engine test of it is
    worth having when PlayMap's LINK acceptor is built.

## Integrator notes from the round-2 fix batch (fix-devicelock-test-thread)

- Done: `GpuDeviceLockTests.ASharerWaitsForTheHolderAndABoundedTakeGivesUpWithinItsBound` runs its sharer on a thread of its own,
  so its start waits on no thread-pool worker (the owner's third answer of 2026-11-14 in Stagewatch's
  `docs/ecosystem/owner-answers.md`: the test may be mended so that taker runs on its own thread — "Yes"; test-only, no product
  line). CI's run 473 (on cb9be004) was red on the Windows job there with "the sharer never waited for the holder (waits 1)"
  after the test's ten-second Patience; neither the test nor `src/PlayMap.Core/Media/GpuDeviceLock.cs` had changed since the
  green run 472, and it passed unchanged on run 474 (on 031c9a3d).
  - The cause, read: `Waits` moves only in `Enter` and `TryEnter`, each counting before it blocks, and only when the lock's
    `TryEnter()` finds it held by another thread. The holder is a dedicated thread that holds from before the bounded take until
    `Release`, which the test calls only after the spin, and the sharer cannot be the holder's thread; the bounded take counted
    the one wait the message shows. So `Waits` stays at 1 only if the sharer's delegate never reached its `Enter` within the ten
    seconds. No product path leaves it there.
  - The cause, reproduced without CI: a scratch xunit project (outside the tree, referencing the built `PlayMap.Core.dll`) held
    lines 14-118 of the test file at HEAD byte for byte, run once as they are and once in a subclass whose constructor starved the
    pool before the test body began — 4,000 work items queued, each blocking on one gate until the test's end, and a probe item
    queued behind them — on this four-core machine. Unstarved, the test passed (28 ms). Starved, it failed after 10 s with the
    same words, `the sharer never waited for the holder (waits 1)`; the pool had grown from 5 to 15 threads in those ten seconds,
    every one holding a gate item, and the probe had not run. The same test with the mend, copied from the working file into the
    same scratch project, passed under the same starvation (about 0.7 s, the probe again not run), ten runs out of ten. So the
    failure matches, with the same words, the sharer's delegate not being given a pool thread within the Patience (reproduced);
    the code reading proves only that the delegate never reached `Enter` in ten seconds, and CI's own starvation (on Windows,
    1,668 tests, four cores) was not measured, so a pool thread picked up but not run by the system for ten seconds is not ruled
    out, only unlikely; the mend removes the pool from the sharer's start whatever CI's cause was.
  - The mend, in the file's own form (as `Holder` and `OnOtherThread` are written): a `Sharer` helper starts a background thread
    named "device lock unbounded sharer" that takes the lock with `Enter`, marks that it took it, and lets go; what it throws is captured and
    thrown on the test's thread (`ThrowIfFaulted`; `Join` joins under the Patience, then throws it). The spin, still a
    `SpinWait.SpinUntil` under the Patience, also ends when the sharer has thrown, so a sharer that throws before it waits fails at
    once with its own exception rather than after ten seconds as a missing wait. Every assertion stays: the sharer is seen to wait
    while the holder holds (`Waits` grows), it has not taken the lock while the holder holds (now `Took`, set the moment it holds
    the lock, where before `IsCompleted` was read after its exit), it has taken it once the holder let go (new, asserted after the
    join), `Waits` grows by exactly one and `TimedOut` stays 1. The test no longer awaits (it is `void`), and no wait became a sleep.
  - Swept: in this file the test was the only one whose deadline counted a pool delegate's start (the others use `Holder` and
    `OnOtherThread`, dedicated threads, and `LockWaits.Prepare` in the lock's constructor uses one too). Elsewhere in the Core
    suite, `Media/UploadArenaTests` awaits `Task.Run` work with no deadline (a starved pool slows it, never fails it) and
    `Threading/ComputeTests` hands its holds to `Compute.Scheduler`, the compute threads of its own, with unbounded waits: neither
    depends on the pool under a deadline. The ones that do are in Open.
- Tests: `tests/PlayMap.Core.Tests/Media/GpuDeviceLockTests.cs` (the class's five tests): 50 runs of the class in a loop, green;
  the whole Core suite green (1,668 passed). Scratch checks, outside the tree and removed: the unmended copy failed under the
  starvation with CI's words; the mended copy passed under it ten times; a fault planted in the scratch copy's sharer, before its
  take and after it, failed the test at once with the planted exception, not with a timeout.
- Files: `tests/PlayMap.Core.Tests/Media/GpuDeviceLockTests.cs` and this entry. No file under `src/`.
- Open:
  - The same dependency outside this leave, each a `Task.Run` whose `WaitAsync(TimeSpan.FromSeconds(30))` counts the delegate's
    start as well as its work, so a pool starved for 30 s fails it however fast the work is: in
    `tests/PlayMap.Core.Tests/Wire/ShownLineTests.cs`, `ALineOfBindingsCarryingBindingsIsWrittenDownInOnePassOverItsWords`,
    `ALinesRiskIsReadInWorkTheLongestLineCannotRunAwayWith`, `AWordOfManySchemesIsReadInTimeAndPrivateWholePastTheBoundOnlyWithAPasssMark`
    and `ALineOfBindingsCarryingAPrivateAddressIsWrittenDownInTime`. Not mended here (outside the leave); the same mend — the
    work on a thread of its own, joined under the bound — is the file owner's. Taken by fix-shownline-test-threads (the owner's
    "Yes, mend the four ShownLineTests" of 2026-11-15): see that entry.
  - Not swept: the Net, Engine, App and other suites' thread tests; this batch read only the Core suite. Swept by
    fix-shownline-test-threads: what it found is that entry's Open list.

## Integrator notes from the round-2 fix batch (fix-shownline-test-threads)

- Done: the four tests of `tests/PlayMap.Core.Tests/Wire/ShownLineTests.cs` that bound the longest line's work run that work on a
  thread of its own, so their bound counts the work alone and never a wait for a thread-pool worker to start it (the owner's
  answer M-PMX of 2026-11-15 in Stagewatch's `docs/ecosystem/owner-answers.md`: "Yes, mend the four ShownLineTests"; test-only,
  no product line). The four: `ALineOfBindingsCarryingBindingsIsWrittenDownInOnePassOverItsWords`,
  `ALinesRiskIsReadInWorkTheLongestLineCannotRunAwayWith`, `AWordOfManySchemesIsReadInTimeAndPrivateWholePastTheBoundOnlyWithAPasssMark`
  and `ALineOfBindingsCarryingAPrivateAddressIsWrittenDownInTime`.
  - What each bound is for: each reads a line as long as the wire reads (`WireGrammar.MaxLineBytes`, built by `Longest`) — bindings
    carrying bindings, a line's risk, a word of many schemes, bindings carrying a private address — and the 30 s bound is the
    test's point: a writing-down or a risk read that runs away on such a line is the defect they guard (the work takes 12 to 46 ms
    here). Each started that work with `Task.Run` and bounded it with `.WaitAsync(TimeSpan.FromSeconds(30))`, so the bound counted
    the delegate's wait for a pool worker as well as the work.
  - The cause, reproduced without CI: a scratch xunit project (outside the tree, under tmpfs, referencing the built
    `PlayMap.Core.dll`, xunit 2.9.3 and its VSTest adapter 2.8.2 as the suite uses) held the test file at HEAD byte for byte but
    for `sealed`, run once as it is and once in a subclass whose constructor starved the pool before each test's body — 4,000 work
    items queued, each blocking on one gate that a thread of its own opens 45 s after the test's start (or the test's end opens),
    and a probe item queued behind them — on this four-core machine. Unstarved, the four passed (12 to 46 ms). Starved, under the
    suite's own setting (no `xunit.runner.json`: xunit's default, conservative, algorithm), three of the four failed with
    `System.TimeoutException : The operation has timed out.` after 30 s (one ended at 45 s, when the gate opened: its timeout's
    own callback had waited for a pool thread too), the pool grown from 4 to 37, 83 and 113 threads with the probe not run; the
    fourth, the first to run, passed in 77 ms. With `parallelAlgorithm` set to aggressive, all four failed the same way. A
    thread probe this batch ran says a test body starts on a pool worker under the conservative algorithm and on one of xunit's
    own threads under the aggressive one; why one of the four escaped under the conservative algorithm and three did not is not
    established (a `Task.Run` from a pool worker going to that worker's own queue would have all four pass there, which the runs
    do not bear out). What is measured: a starved pool fails these tests on their bound though their work takes milliseconds.
    Whether CI's runs met such a pool has not been measured, and no CI run is on record as failing one of the four.
  - The mend, in the file's own style: one private helper, `InTime`, runs the work on a background thread named "shown line
    work", joins it within `Bound` (the 30 s the tests had, one constant now), fails with "the work ran past its bound of 30 s"
    if it has not ended, and throws on the test's thread what the work threw (`ExceptionDispatchInfo`, read after the join). The
    four tests call it where they awaited `Task.Run(...).WaitAsync(...)` and are `void` now; the work in each is the same
    expression it was, and every assertion each test made stays. No wait became a sleep, and nothing reaches into
    `GpuDeviceLockTests`' `Sharer` or a shared test utility.
  - Swept: in this file the four were the only tests that bound pool work (the others are synchronous). The other suites are in
    Open.
- Tests: `tests/PlayMap.Core.Tests/Wire/ShownLineTests.cs` (the class's 101 tests): 30 runs of the class in a loop, green; the
  whole Core suite green (1,668 passed). Scratch checks, outside the tree and removed: the unmended copy failed under the
  starvation as above; the mended copy (the working file, `sealed` dropped) passed under the same starvation under both
  algorithms, each of the four in 15 to 68 ms with the probe not run; a slow path planted in the mended copy's `Parsed` (a 40 s
  spin for a line past half the wire's length, so only the four's long lines) failed each of the four on its bound at 30 s with
  "the work ran past its bound of 30 s"; a fault planted at the same place failed each at once (1 to 11 ms) with the planted
  `InvalidOperationException`, not with a timeout.
- Files: `tests/PlayMap.Core.Tests/Wire/ShownLineTests.cs` and this entry. No file under `src/`.
- Open:
  - The same shape outside this leave — a test that hands work to the thread pool and bounds its start or its end with a deadline
    a starved pool's recovery outruns. Seven are the plain shape, mended the same way (the work on a thread of its own, joined
    under the bound): `tests/PlayMap.Engine.Tests/Fleet/MachineSamplerTests.cs` `TicksWhileAReadingStallsTakeNoneOfTheirOwn`
    (two `Task.Run`s, bounded at 30 s and at 10 s); `tests/PlayMap.Engine.Tests/Optimise/OptimiseWorkerEndTests.cs`
    `AStopWaitsForAWorkersEndBeingHeardBeforeItStopsTheWorker` (`heard`, 60 s); `tests/PlayMap.Engine.Tests/Rendering/FactsSignalTests.cs`
    `StoppingWhileARunHoldsAndARaiseIsPendingEndsTheThread` (`stopping`: its start under `OpsRig.Eventually`'s 10 s, its end 30 s);
    `tests/PlayMap.Engine.Tests/Rendering/EngineSourcesTests.cs` `WhenDisposeReturnsEverySourceHasClosed` (`disposing`, its start
    under `Host.Eventually.TrueAsync`'s 10 s); `tests/PlayMap.Media.Tests/Video/NativeBuildTests.cs`
    `ABuildEndsWithItsCompilerWhileAProcessItStartedHoldsItsPipes` and `tests/PlayMap.Net.Tests/Phone/ToolProbeTests.cs`
    `AProbeEndsWithItsToolWhileAProcessItStartedHoldsItsOutput` (each `Task.WhenAny` with a 60 s `Task.Delay`);
    `tests/PlayMap.Net.Tests/Companion/LineWebSocketTests.cs` `ANewTokenReachesASessionStillInItsFirstStretch` (`serve`, its start
    under `Holding.Wait` of one minute). Three more start an async delegate on the pool whose own awaits continue on the pool, so a
    thread of its own mends only their start: `tests/PlayMap.Engine.Tests/Phone/FolderCameraTests.cs`
    `ATetheredFolderScansAProjectorAndAPhotoOfTheWrongPatternIsRefusedWithWords` (the re-shot photo the scan waits for under its
    5 s pattern timeout) and `AManualFolderTakesTheNewestPictureOnScanNext` (each SCAN NEXT the scan waits for), and
    `tests/PlayMap.Engine.Tests/Control/DmxPersonalityTests.cs`
    `ASixteenChannelPersonalityInstalledByOneLineDrivesSurfaceOpacityThroughTheGate` (the console's refresh loop under
    `ControlRig.Until`). Ten tests in nine files of three suites: the owner's call whether one batch mends them file by file or a
    shared helper in `tests/Shared` (beside `Allocations.cs` and `LockWaitProbe.cs`) serves them all; the seven alike are each a
    few lines. Taken by fix-pool-bound-tests (the owner's "mend those ten too" of 2026-11-15), one shared helper for all ten: see
    that entry.
  - Read and not counted: the fakes' accept, serve and send loops started with `Task.Run` (`tests/PlayMap.Devices.Tests/Simulators`,
    `Engine.Tests/Host/HostRig.cs`, `Net.Tests/LinkTests.cs`, `Net.Tests/StagewatchLinkTests.cs`,
    `Engine.Tests/Host/StagewatchIdentifyTests.cs`, `Engine.Tests/Phone/PhoneScanKit.cs` and `PhoneScanE2ETests.cs`,
    `Engine.Tests/Wall/ResolveCameraTests.cs`' phone, `Vision.Tests/ModelStoreTests.cs`' server), whose socket awaits continue on
    the pool whatever thread starts them; awaits with no deadline (`Core.Tests/Media/UploadArenaTests`,
    `Engine.Tests/Spine/IndexContributorTests`, `Engine.Tests/Show/PreflightTests`, `Engine.Tests/Fleet/PromoteTests`' sampler,
    `Supervisor.Tests/Windows/SupervisorStopTests`); work on threads of its own (`Engine.Tests/Rendering/DeviceLockHostTests`' and
    `Engine.Tests/Host/SettingsGateTests`' `LongRunning` tasks, `Core.Tests/Threading/ComputeTests`' `Compute.Scheduler`); and
    `Supervisor.Tests/Windows/SupervisorPipeTests`, whose answer is the client's reading of the server's identity at connect, not
    the squatter's delegate. The App, Render, Assistant and Platform suites have no `Task.Run`, `Task.Factory.StartNew`,
    `ThreadPool` queueing or `Parallel` loop in a test.

## Integrator notes from the round-2 fix batch (fix-pool-bound-tests)

- Done: the ten tests in nine files that fix-shownline-test-threads' Open list named, in the Engine, Media and Net suites, start the
  work their deadlines wait on on a thread of their own, never a thread-pool worker (the owner's second answer of 2026-11-15 in
  Stagewatch's `docs/ecosystem/owner-answers.md`: "mend those ten too"; test-only, no product line). One shared helper serves all
  ten, as the Open list offered: `tests/Shared/OwnThread.cs` (`PlayMap.Tests.OwnThread`), named in the three suites' csprojs, each
  of which names its shared files one by one (no wildcard), under the label `fix-pool-bound-tests`.
  - The helper, in the form `Sharer` and `InTime` proved: `Start(what, work)` runs a piece of work on a background thread named
    `what` and hands back the thread for the test to `Join(bound)`, which fails with "the {what} ran past its bound of {n} s" when
    it has not ended and throws on the test's thread what the work threw (`ExceptionDispatchInfo`, read after the join); `Running`
    says it has not ended. `Run(what, bound, work)` and `Run<T>` start and join at once, answering the work's result. For the
    start-only cases, `StartAsync(what, work)` invokes an async delegate on a thread of its own and hands back the task it returns
    (completed on that thread, never queued to the pool), for the test to wait on under its own deadline. Its comment states the
    invariant, including that only the work's own thread is its own: an async delegate runs there up to its first await that has not
    finished and continues where that await continues. No wait in it is a sleep; it owns no disposable. A thread that runs past its
    bound is left to end with the test process, as `InTime`'s was. `GpuDeviceLockTests`' `Sharer` and `ShownLineTests`' `InTime`
    keep their own helpers (outside this leave).
  - What each bound is for, and what moved:
    - `Fleet/MachineSamplerTests` `TicksWhileAReadingStallsTakeNoneOfTheirOwn`: the 10 s bound on the five ticks made while a
      reading is held is the test's point (each such tick returns at once); the 30 s on the first tick's reading beginning and on
      its end is patience. Both ticks run on threads of their own (`OwnThread.Run` under the 10 s, `OwnThread.Start` joined under
      the 30 s), and the reader's `Entered` is a `ManualResetEventSlim` waited on under the 30 s where it was a
      `TaskCompletionSource` whose asynchronous continuation (and `WaitAsync`'s) waited for a pool worker of its own. The test is
      `void` now; every assertion stays (the reading began, one read while held, the latest sample, two reads after, never two at
      once), and the reader is disposed with its event.
    - `Optimise/OptimiseWorkerEndTests` `AStopWaitsForAWorkersEndBeingHeardBeforeItStopsTheWorker`: the 60 s Patience on the
      worker's end being under way and on its end is patience (the test's point is the order: waits, heard, killed, stopped). The
      reader's report (`OnExited`) runs on a thread of its own, joined under the Patience where it was awaited.
    - `Rendering/FactsSignalTests` `StoppingWhileARunHoldsAndARaiseIsPendingEndsTheThread`: the stop's start (under
      `OpsRig.Eventually`'s 10 s) is patience; its end within the 30 s Patience is the test's point (the stop must not wait on a
      wake that never comes, so a stop that hangs is what the test exists to catch). The stop runs on a thread of its own, joined
      under the Patience, so the bound stays on the stop's own work.
    - `Rendering/EngineSourcesTests` `WhenDisposeReturnsEverySourceHasClosed`: the dispose's start under
      `Host.Eventually.TrueAsync`'s 10 s is patience; the point is that every source has closed when dispose returns. The dispose
      runs on a thread of its own; `Assert.False(disposing.IsCompleted)` reads `Assert.True(disposing.Running)`, and the end, an
      unbounded await before, is joined under a 30 s Patience the class names now.
    - `Video/NativeBuildTests` `ABuildEndsWithItsCompilerWhileAProcessItStartedHoldsItsPipes` and `Phone/ToolProbeTests`
      `AProbeEndsWithItsToolWhileAProcessItStartedHoldsItsOutput`: the 60 s Patience is the test's point (the run ends with the
      compiler or tool, never with the pipes its helper holds). The build and the probe run on a thread of their own under the
      Patience (`OwnThread.Run`), where a `Task.Run` raced a `Task.Delay`; the words name the bound ("the build, still waiting for
      the end of the compiler's pipes, ran past its bound of 60 s"), and the answer is asserted as before.
    - `Companion/LineWebSocketTests.cs` `DeskIdentityTests.ANewTokenReachesASessionStillInItsFirstStretch`: the minute on
      `Holding.Wait` is patience for the session's first stretch. `ServeAsync` starts on a thread of its own (`StartAsync`), whose
      first stretch runs there up to the held read, which keeps that thread until it is released; `await serve` stays unbounded.
    - The three async starts, `Phone/FolderCameraTests` `ATetheredFolderScansAProjectorAndAPhotoOfTheWrongPatternIsRefusedWithWords`
      and `AManualFolderTakesTheNewestPictureOnScanNext`, and `Control/DmxPersonalityTests`
      `ASixteenChannelPersonalityInstalledByOneLineDrivesSurfaceOpacityThroughTheGate`: each delegate starts on a thread of its own
      (`StartAsync`), and what each proves is unchanged (the photographer and the person at the camera are the same delegates; the
      console the same loop). What a thread of its own mends is only the start, which is exactly this much: the photographer's and
      the person's first check of their condition in `OpsRig.Eventually`, and the console's first frame. Everything after a
      delegate's first unfinished await still waits for a pool worker: in the tethered scan, `Eventually`'s 20 ms delays and so the
      re-shot photo the scan waits for under its 5 s pattern timeout; in the manual scan, the delays, the dropped picture and each
      SCAN NEXT (`rig.Run`) the scan waits for; at the console, every frame after the first, each behind its 50 ms delay, which
      `ControlRig.Until` (10 s) waits on. No private scheduler or blocking wrapper hides it.
  - The cause, reproduced without CI, once or more per suite: a scratch xunit project under tmpfs (outside the tree, removed) held a
    test that invoked each of the ten by reflection from the suite's built assembly, copied from the unmended build at 46129380,
    once as it is and once after starving the pool — 4,000 work items queued, each blocking on one gate that the test's end, or a
    thread of its own 100 s after the start, opens, and a probe item queued behind them — on this four-core machine. Unstarved, all
    ten passed. Starved, under the suites' own setting (xunit's conservative algorithm, the test body on a pool worker): Net's
    `ANewTokenReachesASessionStillInItsFirstStretch` failed after 60 s with its own words, "the session never read past its first
    lines" (its body blocks the worker whose own queue held the `Task.Run`), and `AProbeEndsWithItsTool…` with "the probe was still
    waiting for the end of the tool's output" when the gate opened at 100 s (the 60 s delay's own continuation had waited for a pool
    thread too); Media's `ABuildEndsWithItsCompiler…` passed in 0.6 s (a `Task.Run` from a pool worker goes to that worker's own
    queue, which it runs once the body awaits). Starved under xunit's aggressive algorithm (the body on one of xunit's own threads,
    so a `Task.Run` from it goes to the pool's global queue behind the 4,000): Media's failed at the gate's 100 s with "the build
    was still waiting for the end of the compiler's pipes"; Engine's `StoppingWhileARunHolds…` after 10.6 s (`Eventually` never saw
    the stop begin), `TicksWhileAReadingStalls…` after 30.9 s with `TimeoutException` (the first tick's reading never began) and
    `WhenDisposeReturns…` after 11 s ("1 1": the dispose never began). The same three Engine tests starved under the conservative
    algorithm, in a second scratch harness (an xunit 2.9.3 test under tmpfs that loads the suite's assembly through its own
    dependency file, its body on a pool worker under xunit's `AsyncTestSyncContext`, the same 4,000 items and 100 s gate; the
    unmended assembly built from an export of 46129380 under tmpfs): `TicksWhileAReadingStalls…` failed after 30.6 s with
    `TimeoutException` (the first tick's `Task.Run` and its reader's asynchronous `Entered` continuation queue to the local queue of
    the worker the body or the held read keeps), while `StoppingWhileARunHolds…` and `WhenDisposeReturns…` passed in 0.67 s (their
    `Task.Run` goes to the body's worker's own queue, which it runs once the body awaits). Unstarved, all three passed in that
    harness. Not reproduced that way, and said plainly: the two
    FolderCamera tests (FFmpeg), `DmxPersonalityTests`' and `OptimiseWorkerEndTests`' do not fail on their bound under this
    starvation (aggressive algorithm); each stalls until the gate opens and then passes (100 to 105 s; Optimise's at 240 s with the
    gate held to 240 s), because the engine's own work in them — its rig, scan runner, control receivers and stop — runs on the pool
    too, as do the waits on their deadlines. Whether CI met such a pool is not measured; no CI run is on record as failing one of
    the ten.
  - The mend, proved under the same starvation (the mended build copied the same way): five of the seven plain tests passed starved
    under both algorithms — MachineSampler's in 0 to 1 ms, FactsSignal's in 4 to 14 ms, EngineSources' in 12 to 983 ms,
    NativeBuild's in 0.5 to 0.6 s and ToolProbe's in 5.6 to 5.9 s (its tool takes 5 s unstarved) — the probe item not run; the Net
    session test (aggressive algorithm) passed its minute and then waited in its unbounded `await serve` until the gate opened at
    100 s (the session's end, after the held read is released, continues on the pool); in the second harness, under the
    conservative algorithm that failed it unmended, the mended session test passed its minute the same way (the test passed, its
    unbounded `await serve` ending when the gate opened at 100 s), and the mended `TicksWhileAReadingStalls…`,
    `StoppingWhileARunHolds…` and `WhenDisposeReturns…` passed starved in 16 ms, 7 ms and 0.65 s, the probe item not run;
    Optimise's and the three async ones stalled
    the same way mended (aggressive algorithm). A slow path planted in a scratch copy of the mended tests, inside the bounded work
    (a spin of 15 s after the five ticks; of 70 s after the build and after the probe), failed each on its bound with the helper's
    words, "the five ticks while a reading is held ran past its bound of 10 s" at 10 s, "the build, still waiting for the end of the
    compiler's pipes, ran past its bound of 60 s" and "the probe, still waiting for the end of the tool's output, ran past its bound
    of 60 s" at 60 s; a fault planted at the same place failed each at once with the planted `InvalidOperationException`, not with a
    timeout. A hang planted in a scratch copy of the mended `StoppingWhileARunHolds…` (the stop's own thread held 35 s after
    `Dispose` returns), run unstarved in the second harness, failed after 30.0 s with "the stop ran past its bound of 30 s".
  - Swept again in the three suites: no other test of the nine files hands its bounded work to the pool; one wait in them still
    takes a pool worker for a continuation, `OptimiseWorkerEndTests` `AStepUnderWayAsTheStopBeginsHandsOutNoJobAndStartsNoWorker`
    (in Open, with why it is left). Elsewhere,
    `tests/PlayMap.Engine.Tests/VerbRowTests.cs` has one the earlier sweep missed (in Open); the rest are the fakes' loops, awaits
    with no deadline and threads of their own the earlier entry listed, and product tasks the tests await (`BackupPullTests`,
    `HostFetchStopTests`, `HealthFeedsTests`, the `Task.WhenAny` reads), whose awaits are the product's.
- Tests: the touched classes 20 runs each in a loop, green — Engine's `MachineSamplerTests`, `OptimiseWorkerEndTests`,
  `FactsSignalTests`, `EngineSourcesTests`, `FolderCameraTests` and `DmxPersonalityTests` (26 tests a run), Media's
  `NativeBuildTests` (3), Net's `ToolProbeTests` and `DeskIdentityTests` (9). The whole Engine suite green in five parts that name
  its 1,355 tests once (the folders Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 204 and 2 skipped, the phone
  scan's two `BrowserFact`s that need `PLAYMAP_E2E=1`; Rendering to Wall, 498 and 4 skipped, `SupervisorStopTests`; and the root
  namespace, 167; in the closing validate the root part failed once, on
  `StagewatchSinkTests.OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk`'s 403 case (`sink.Problem` read empty),
  and passed whole on its rerun: the cause is the one fix-peerlink-core's entry records, the sink's own pull, every 50 ms on a real delay,
  ending with `Problem = ""` between the offer's refusal and the test's read; it failed 1 run in 30 alone here, it is untouched by
  this batch, and it stays that entry's open item), on a build made with `PLAYMAP_DXC_DIR` set (a first run of the shader tests on a build made without it failed for
  want of `libdxcompiler.so` beside the worker, as the loop in `CLAUDE.md` says it would); the whole Media suite green (236, 4
  skipped: the Direct3D 11, Spout and NDI runtime tests); the Net suite 328 passed and 1 skipped, and its three Chromium page tests
  (`Phone/PageTests.InChromiumThePageJoinsWithTheTicket…`, `InChromiumTheNextProjectorsFirstLocateFrame…`,
  `InChromiumACameraWithoutExposureControls…`) failed before any PlayMap code ran, at `tests/e2e/phonescan/page.mjs:12` (`chromium`
  undefined), as fix-desk-unconfirmed's entry records — not counted green. The build carries no warning; the Core suite does not
  compile the helper and was not run.
- Files: `tests/Shared/OwnThread.cs` (new); `tests/PlayMap.Engine.Tests/PlayMap.Engine.Tests.csproj`,
  `tests/PlayMap.Media.Tests/PlayMap.Media.Tests.csproj`, `tests/PlayMap.Net.Tests/PlayMap.Net.Tests.csproj` (the helper named);
  `tests/PlayMap.Engine.Tests/Fleet/MachineSamplerTests.cs`, `Optimise/OptimiseWorkerEndTests.cs`, `Rendering/FactsSignalTests.cs`,
  `Rendering/EngineSourcesTests.cs`, `Phone/FolderCameraTests.cs`, `Control/DmxPersonalityTests.cs`;
  `tests/PlayMap.Media.Tests/Video/NativeBuildTests.cs`; `tests/PlayMap.Net.Tests/Phone/ToolProbeTests.cs`,
  `Companion/LineWebSocketTests.cs`; this entry and the taken mark in fix-shownline-test-threads' Open list. No file under `src/`.
- Open:
  - `tests/PlayMap.Engine.Tests/VerbRowTests.cs`
    `WorkALaneHandlerLeftRunningHandsOverThroughItsCallAfterTheAnswerStillFollowsTheLinesRow` (outside this leave): its `answered`
    completion source runs its continuations asynchronously, so the `ContinueWith` that hands the work's row over through the call
    is queued to the pool when the row is held, and the hold waits for it under `handed.Task.WaitAsync(TimeSpan.FromSeconds(30))`: a
    pool starved for 30 s fails it however fast the work is. The mend is the file owner's (the hand-over run where the hold
    completes `answered`, or on a thread of its own); not reproduced here. Taken by fix-hold-tests (the owner's second answer of
    2026-11-16, "The six open calls", item 2): the hand-over runs on a thread of its own, let go by an event the hold sets; see that
    entry.
  - `tests/PlayMap.Engine.Tests/Optimise/OptimiseWorkerEndTests.cs`
    `AStepUnderWayAsTheStopBeginsHandsOutNoJobAndStartsNoWorker` (the Theory, both legs): `await led.HoldNext().WaitAsync(Patience)`
    waits on `HeldLed.HoldNext`'s completion source, made with `RunContinuationsAsynchronously`, so its completion queues the
    test's continuation to the pool, the shape mended in `MachineSamplerTests`' `Entered`. Left as it is: the hold is set from the
    optimise step's read of the view, and that step runs on the service's loop, itself started with `Task.Run`
    (`src/PlayMap.Engine/Optimise/OptimiseService.cs`), so under a starved pool the step never reaches the hold and a waited event
    in its place would mend nothing; the test stalls on the product's pool work, like the stop test of the same class. Taken by
    fix-small-test-items (the owner's second answer of 2026-11-16, "PlayMap's Windows job and what it showed", item 3): under a pool
    that never goes idle, unlike a starved one, the step does reach the hold, and the unmended test then fails at this wait; the hold
    sets an event and the test sees it on a thread of its own; see that entry.
  - What still waits for the pool in the ten, by design of what they test: the three async delegates after their first unfinished
    await, as above; the session's end in `ANewTokenReachesASessionStillInItsFirstStretch`; and in the four that stall
    (`FolderCameraTests`' two, `DmxPersonalityTests`', `OptimiseWorkerEndTests`'), the engine's own pool work and the test's own
    awaits. None of these is a deadline counting a test's pool start any more; a pool starved past their patience still fails them,
    as it would any test of the engine's own async work.
  - Whether `GpuDeviceLockTests`' `Sharer` and `ShownLineTests`' `InTime` move onto `OwnThread` (the Core suite would then name the
    file) is the owner's call; this batch left them, outside its leave.

## Integrator notes from the round-2 fix batch (fix-link-first-ping)

- Done: the Stagewatch link writes no ping before the connection's first message is read (a refusal, a verdict or a frame), so a
  Stagewatch that sends one refusal and closes without reading has nothing of the link's unread to answer with a reset (the owner's
  first answer of 2026-11-16, "The six open calls", item 1, in Stagewatch's `docs/ecosystem/owner-answers.md`: the batch
  fix-link-first-ping; a product line, low severity). CI's run 476 (on 46129380) was red on the Windows job at
  `StagewatchLinkTests.AKeylessLinkAskedForTheViewingCodeIsRefusedInThoseWordsAndHeld` (two sockets and two connections where the
  held refusal allows one).
  - What the code showed, at 2ae7ac7b (`src/PlayMap.Net/Links/StagewatchLink.cs`): `ConnectionAsync` starts `BeatAsync` on
    `Task.Run` beside `ReceiveAsync`, once the upgrade is up; the beat's first turn finds `lastPing` at `long.MinValue`, so `Due`
    answers true at once and the ping (`{"cmd":"ping","t":…}`) is the connection's first write, made before any delay and with no
    regard to whether anything was read; the side calls write nothing before the first message (`KeyedCallsOpen` needs `_heard`), so
    the ping is the only write that can come before it. `ReceiveAsync`'s first read is the first message, and only `Take` → `Verdict`
    → `Refuse` records the refusal's hold. Stagewatch (`WebServer.cs`, a socket its viewing code shuts out) sends that one refusal,
    then its close, and returns without reading, so the link's ping lies unread at a socket being closed, and its close is a reset.
    Read, not measured on Windows: Windows drops the data a socket has not yet read when a reset arrives, so the link's first read
    fails, `Refuse` never runs, no hold is recorded, and `RunAsync` dials again on its backoff (the second socket and connection);
    Linux keeps queued data readable past a reset, which is why the red test stayed green there. Measured here (Linux): against a
    Stagewatch that waits 600 ms before it writes, the link at the parent wrote 114 bytes in that time — three masked ping frames
    of 38 bytes, one each 200 ms beat the tests set.
  - The mend, the smallest of the two forms: the beat still starts beside the receive loop, and its first turn still runs at once;
    only its ping waits, `if (_heard && Due(…))`. `_heard` is the field `ReceiveAsync`'s `Heard` sets once the connection's first
    message is read whole (a JSON message after `Take` has recorded what it says, a refusal's hold included; a message that is not
    JSON too), reset as each connection comes up and as it ends. Starting the beat only once the first message is in was the other
    form, refused: the beat holds the silence rule, so a Stagewatch that never spoke would then never be dropped. Nothing else of
    the link moved: no word, no hold time, no redial rule; the beat's period (`BeatEvery`, 2 s), its step and the liveness rule are
    as they were. The first ping goes on the beat's first step after the first message (within `Step`, 250 ms at the default
    stale mark), and every 2 s after.
  - Show Bus 1.3 §13.10, the rows the link keeps, and why the mend breaks none: 13.10.1's "the connector pings every
    `ping.min.ms`–`ping.max.ms`" holds from the first message on (a conforming `ws` acceptor speaks first and then at least every
    `link.beat.ms`, and Stagewatch sends its verdict, refusal or current frame as a socket comes up); 13.10.2's "any complete message
    counts as heard" and the matched pongs are unchanged (no ping before the first message means no pong to match before it; one that
    comes is unmatched, as before); 13.10.3's live, stale and down by the silence since the last complete message are unchanged,
    the silence counted from the connection's start (`_lastHeardNs`, set as it comes up) until a message is read. A peer that never
    sends a first message is dropped by the rule that drops it today: `BeatAsync`'s silence check, stale past `StaleAfter`
    (`link.stale.ms`, 6000) and, past `DropAfter` (`link.drop.ms`, 12000), the socket aborted and the link dialling again; its test
    is the new `AStagewatchThatNeverSpeaksIsWrittenNothingAndIsDroppedByItsSilence` (no `StagewatchLink` test held that rule
    before; `LinkTests` holds the Patterns link's own). What did change for such a peer: one that sends nothing of its own but answers
    pings was kept live by its pongs and is now dropped at 12 s; no Stagewatch is that peer.
  - Followed down the chains, read: STATE's links block (`StateWriter.WriteLink` through `NetworkHost.Stagewatch()` and
    `StagewatchTimerJson()`), preflight's `LinksCheck` (`PreflightBreadth`, the same `LinkView`), the context
    (`ContextBuilder`, the same `LinkView`) and the desk's link light (STATE's links block) read the link's `Status`, `PairingNow`,
    `Words`, `KeyHeldBack` and `Reading`; none counts a ping, a pong, `Clock` or `UnmatchedPongs`, and no field of theirs moved
    (`Status` is live from the connection's start as before). No paper words the beat's order (docs/ searched for the link's ping:
    `SHOWBUS-NODE.md`'s Stagewatch row says the first message is read before anything keyed is sent, which stays true); the link's
    own comments say it now (its summary, the connection's start and `BeatAsync`'s).
- Tests (`tests/PlayMap.Net.Tests/StagewatchLinkTests.cs`):
  - New fake, `OneMessageStagewatch`: a raw TCP Stagewatch that answers a TLS greeting as a bad request (so the link dials plain),
    takes the upgrade by hand, waits its quiet (600 ms here) keeping every byte the link sends after its upgrade request, then sends
    one message and a close (1008) and reads nothing more; it counts its upgrades.
  - New `AStagewatchThatRefusesAndClosesUnreadIsWrittenNothingBeforeItsRefusalAndItIsHeld`: no byte from the link before the
    refusal, exactly one upgrade and one connection after 3 s, the hold recorded with the refusal's words
    (`viewing code asked — Enter the viewing code`, `RefusedHold`, the link's words), and the pairing moved once, to refused. It
    fails at the parent on Linux, deterministically: the `src` file at 2ae7ac7b put back, the Net tests built and the two new tests
    run, it failed with "the link wrote 114 bytes to Stagewatch before its first message" (and the silence test with "(3, 3)" pings
    and messages where none may go); with the mend both pass. The red test keeps its exact assertions and passes.
  - New `AStagewatchThatNeverSpeaksIsWrittenNothingAndIsDroppedByItsSilence`, on the link's clock: nothing written in three beats,
    nothing keyed, live at 6000 ms of silence, stale at 6001, stale at 12000, dropped at 12001 and dialled again (two sockets, the
    second live), still no ping and no message from the link.
  - `FakeStagewatch` follows Stagewatch: with no verdict set it says a plain beat first (`First`, null for a Stagewatch that never
    speaks), so the tests whose fake said nothing until a pong (the keyless pairing, the keyed side calls, the clock) read a first
    message as against a real Stagewatch. `AStagewatchThatSendsNoVerdictPairsTheLinkOnAKeyedAnswer` read a ping at once once the link
    paired, its positive marker that the first message (then the pong to the first ping) had come; the first ping now goes on the
    beat's step after the first message and can come after the keyed answer pairs the link (seen: one run in five of the class
    failed there), so the marker waits for it (`Eventually`), and the comment says the first message is the beat. `Options` takes a
    port as well as a fake.
  - Run: the build whole (no warning); the class with `StagewatchTimerTests`, green (56); the class alone six runs green after the
    marker above waited, and the new tests with the red one, the keyless one and the typed-address ones ten runs green; the whole
    Net suite, 330 passed and 1 skipped, its three Chromium page tests (`Phone/PageTests.InChromium…`) failing before any PlayMap
    code runs, as fix-desk-unconfirmed's entry records, not counted green; the Engine classes that drive or read the link
    (`StagewatchIdentifyTests`, `StagewatchTimerAirTests`, `NodeCredentialStoreTests`, `PreflightBreadthTests`, `ContextLinkTests`,
    `StagewatchSinkTests`, `HostNetworkTests`, `PeerConflictTests`, `HostStopTests`), green (87).
  - The review's fold-in: two test comments in the leave reworded to what their tests prove (the keyless test's pings follow the
    verdict, so the pairing read after them is the verdict's; the keyed-answer test points at the never-speaks test for "nothing
    keyed or pinged before a first message"); the review's third item, `ScreensStagewatch`, is outside the leave and stays Open below.
  - The closing validate, once after the fold-in: the build whole (no warning, `PLAYMAP_DXC_DIR` set); the whole Net suite, 330
    passed and 1 skipped, the same three Chromium page tests failing before any PlayMap code runs (`chromium` undefined in
    `tests/e2e/phonescan/page.mjs`), not counted green; the whole Engine suite green in five parts that name its 1,355 tests once
    (Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 204 and 2 skipped; Rendering to Wall, 498 and 4 skipped; the
    root namespace, 167). No Core file moved.
- Files: `src/PlayMap.Net/Links/StagewatchLink.cs`, `tests/PlayMap.Net.Tests/StagewatchLinkTests.cs` and this entry.
- Open:
  - `tests/PlayMap.Engine.Tests/Host/StagewatchIdentifyTests.cs`' `ScreensStagewatch` (outside this leave) says nothing first when no
    verdict is set, as `FakeStagewatch` did: against it the link now writes no ping, so nothing keeps it live past 6 s of silence
    on the link's clock, and on a real clock it would go stale at 6 s and redial at 12 s. `StagewatchIdentifyTests`' theory and the
    four `NodeCredentialStoreTests` that use it with no verdict (`Assert.Single(sw.Authorizations)`, `Screens == 1`) read only "live",
    the screen count and the Authorization within a second or two, and pass (above); a run slowed past 12 s between the connect and
    those reads would see a second screen, which before the mend the pongs kept from happening. The mend is the file owner's, the
    same as here: in `ServeAsync`, `else await ws.SendAsync("{\"type\":\"beat\"}"…)` after the verdict's `if`, its summary saying so.
    `ContextLinkTests`' `ContextStagewatch` sends a frame first and needs nothing. Taken by fix-small-test-items (the owner's second
    answer of 2026-11-16, "PlayMap's Windows job and what it showed", item 3): the fake says a plain beat first when no verdict is
    set, and the class's theory holds the link past its drop mark on a clock it moves; see that entry.

## Integrator notes from the round-2 fix batch (fix-hold-tests)

- Done: every test hold of `BackupMirrorLinkTests`, `HelloTests` and `VerbRowTests` is seen without a pool worker: the hold sets an
  event where it is entered (no continuation queued) and the test waits for it on a thread of its own under a named patience; in
  `VerbRowTests` the work left running hands over on a thread of its own, let go by an event the hold sets (the owner's second answer of 2026-11-16,
  "The six open calls", item 2, in Stagewatch's `docs/ecosystem/owner-answers.md`: the batch fix-hold-tests; test-only, no product
  line, no file under `src/`). CI's run 477 (on 2ae7ac7b) was red on the Windows job at
  `BackupMirrorLinkTests.AMirrorQuietBeforeItsNewConnectionIsSubscribedSaysItIsNotSubscribedAndIsOfferedTheLineThatJoinsItAnew`
  (the ten-second wait for the greeting's hold ran out).
  - What the code showed, at 9b7d1fca, each hold read for the thread that completes its source, where its continuation is queued
    and who must run it:
    - `BackupMirrorLinkTests.HoldNextLine` (three tests) and `HoldNextPairing`: `MirrorLink.Line` and `PairingChanged` are raised on
      `WireClient.ConnectionAsync`'s read loop (`Line` through `Raise` after `await reader.ReadLineAsync`; `PairingChanged` from
      `SetPairing(Paired)` in `TakeReply`), on the pool worker that runs the read's continuation. The handler's `TrySetResult` on a
      source made with `RunContinuationsAsynchronously` queues the test's wake-up (`WaitAsync`'s completion) to that worker's own
      local queue; the handler then blocks that worker in `release.Wait()`. The wake-up runs only if another worker steals it, and
      a worker steals only when its own queue and the pool's global queue are empty, which a pool that never goes idle never is.
    - `HoldNextSubscribe`: `Subscribing` is raised in `MirrorLink`'s greeting (`OnConnected`), started with `Task.Run` and continued
      after `Waits.DelayAsync`'s 50 ms polls for the pairing, on a pool worker: the same shape, the greeting's worker blocked.
    - `HelloTests.AHelloIsCountedHeardOnlyOnceThePeerTableHasTakenItIn`: `PeerTable.Changed` is raised in `Peers.Hear` from
      `HelloService.ListenAsync` (started with `Task.Run`, continued after `ReceiveFromAsync`) on a pool worker; `telling` is set
      there and the worker blocks in `told.Wait(20 s)`: the same shape. Its 20 s wait for `telling` runs out just before the
      listener's own 20 s, so it fails on its wait.
    - `VerbRowTests.WorkALaneHandlerLeftRunningHandsOverThroughItsCallAfterTheAnswerStillFollowsTheLinesRow`: `answered` is set in
      `RowHeldForTests`, which `EngineCore.HandleOnLaneAsync` runs after `await _lane.RunAsync(...)` (the lane's source continues on
      the pool); `answered` runs its continuations asynchronously, so the `ContinueWith` that hands over (its `ExecuteSynchronously`
      overruled) is queued to that worker's local queue. That worker does not block: the hold awaits `handed`, so it runs its own
      queue as soon as it unwinds. Not the blocked-worker shape; its 30 s counts one pool start, the shape fix-pool-bound-tests
      mended elsewhere.
    - Read and left, not this shape: `VerbRowTests.HoldRowUntil` (its source is set from `Journal.Written` on whichever thread writes
      the matched row, and that thread goes on; the engine's hold and the test await it), `LateHook.Started`, `done` and `learnt`
      (set by threads that go on). `HelloTests` and `BackupMirrorLinkTests` hold nothing else.
    - Read in other files and not this shape (each held thread is not a pool worker, or the waiter is not bounded), so nothing of
      them is open: `FanoutTests`' and `HostStopTests`' lane holds and `ResolveTests`' (the control lane's own thread),
      `SettingsGateTests` (a thread of its own), `BlindRenderTests` (the render thread), the scan holds in `ScanEngineTests`,
      `ScanSuggestRaceTests` and `ScanCancelIntoTests` (the simulated capture runs on `Compute`'s threads), and
      `LineWebSocketTests`' `HeldChannel` (an event already).
  - The shape, reproduced without CI (not run 477's own pool, which nothing here can show), once or more per suite: a scratch console harness under tmpfs (outside the tree, removed)
    loaded the suite's test assembly, copied from the unmended build at 9b7d1fca, from a folder of its own, resolved the rest
    through the suite's own dependency file, and invoked the test by reflection, its body on a thread of its own (as xunit's
    aggressive algorithm) or on a pool worker (as its conservative one). The pool was kept from ever going idle without being
    starved: 64 work items, each spinning 1 ms and queuing itself again to the global queue, so the product's own work items still
    ran in turn behind at most 64 others. On this four-core machine:
    - Unflooded, all passed (the red test in 8.1 s, the Hello test in 0.14 s).
    - Flooded, `AMirrorQuietBeforeItsNewConnection…` failed with `TimeoutException` at its 10 s wait for the pairing hold (line 166)
      after 19.2 s (body on its own thread) and 18.6 s (on a pool worker): one wait before the one CI's run failed at, the greeting
      hold's (line 167), which the flood never reached. The greeting hold's shape (a `Task.Run` greeting continued on a pool worker
      after `Waits.DelayAsync`, then blocked) is established by reading the code, not by a run that failed there, and it is mended
      the same way; the other three Backup tests each at their 10 s wait for
      the line hold (lines 58, 109, 209) after 18.8 to 20.3 s; the Hello test with `TimeoutException` at its 20 s wait (line 97)
      after 20.1 s and 20.2 s.
    - The control: with two spinning items (the pool's other workers go idle and steal), `AMirrorQuietBeforeItsNewConnection…`
      passed flooded in 8.0 s.
    - The `VerbRowTests` case was not reproduced, said plainly: it passed flooded (0.33 s), and under the earlier batches'
      starvation (4,000 work items blocked on one gate opened at 45 s) it stalled on the product's own pool work, the lane's answer
      continuing on the pool, and passed when the gate opened (45.0 s and 45.3 s), both body placements.
  - The mend:
    - `tests/Shared/OwnThread.cs` gains `WaitAsync(what, signal, patience, then)`: it waits on a thread of its own for an event
      within the patience, failing with "{what} was not seen within its patience of {n} s", then does `then` on that thread and
      hands back a task that ends there. Its comment states the invariant: an event set queues nothing to the held thread's pool
      queue and no pool worker is needed to see it or to do `then`, so the patience counts the product's way to the hold alone,
      and what `then` reads is read while the hold stands.
    - `BackupMirrorLinkTests`: the three helpers take a `held` event beside `release` and set it where the hold is entered, then
      block as before; each test declares its events beside `release` (so they outlive the nodes) and waits with
      `OwnThread.WaitAsync` under the class's `HoldPatience` (10 s, as before). A comment above the helpers says why an event and
      not a task source.
    - `HelloTests`: `telling` is an event set where the listener is held; the test sees it and reads the table (`Peers.Count`,
      `Heard`) on a thread of its own (`then`), so the read is made while the listener is held however late the test's own
      continuation runs; the listener's own wait and the test's are one named `HoldPatience` (20 s, as before).
    - `VerbRowTests`: the work the lane handler leaves running is an `OwnThread` it starts, which waits for `answered` (an event
      the hold sets, declared before the engine so it outlives its close) within the class's named `HandOverPatience` (30 s, as
      before) and then hands its row over through the call; the hold sets `answered` and joins that thread within the same
      patience. No pool worker stands between the hold and the hand-over, and the hand-over still comes from a thread other than
      the dispatcher's, the test's own point (the neighbouring Theory hands over on the hold's thread). The review's first form,
      `answered` without `RunContinuationsAsynchronously` so the `ContinueWith` ran inline where the hold completed it, was
      dropped in the fold-in: it put the hand-over on the hold's thread, and `ExecuteSynchronously` may still queue when the
      runtime declines to inline.
    - Every assertion is kept; no sleep, no scheduler of the test's own, no change under `src/`.
  - Proved: the mended assembly, copied the same way, passed under the same flood: the four Backup tests in 10.2 to 12.0 s with
    either body placement, the Hello test in 0.21 to 0.42 s, the `VerbRowTests` case in its first form in 0.56 to 0.68 s (its
    final form, a thread of its own, was not run under the flood: the harness was gone by then; it holds no pool step between the
    hold and the hand-over by construction). Faults planted in a scratch
    copy of `src` (built there and loaded ahead of the tree's assembly; none in the tree) each failed the mended tests that exist to
    catch them, unflooded and flooded alike:
    - A line heard on a stale connection no longer moving the link live again (`WireClient`'s read loop) failed
      `AMirrorQuietPastTheStaleMark…`, `AQuietMirrorIsOfferedNoLine…` and `APrimaryLightsABackup…` at their wait for the mirror to
      be identical again ("the mirror link is Stale on connection 1"). To plant it again: in
      `src/PlayMap.Net/Links/WireClient.cs` `ConnectionAsync`, remove `if (Status == LinkStatus.Stale) SetStatus(LinkStatus.Live);`
      after `Interlocked.Exchange(ref _lastHeard, …)`.
    - `MirrorLink` saying `Subscribed` before it subscribes failed `AMirrorQuietBeforeItsNewConnection…` at its assertion of the
      not-subscribed words and the line that joins it anew. To plant it again: in `src/PlayMap.Net/Fleet/MirrorLink.cs`'s greeting,
      raise `Subscribed?.Invoke();` before `Subscribing?.Invoke();` instead of after the `SUBSCRIBE MIRROR` reply.
    - A hello counted heard before the table took it in (`HelloService.ListenAsync`) failed the Hello test at its
      `Assert.Equal((1, 0L), …)`. To plant it again: in `src/PlayMap.Net/Bus/HelloService.cs` `ListenAsync`, do
      `Interlocked.Increment(ref _heard);` before `taken = Peers.Hear(hello, from);`.
    - The lane's dispatcher beginning the line's held work before it writes the line's row (`EngineCore.HandleOnLaneAsync`) failed
      the `VerbRowTests` case at its row order ("Collections differ"), in its first form and, planted again in the fold-in on its
      final form (built in the tree with the file saved outside it, then put back and rebuilt), alike: the work's row came first.
      To plant it again: in `src/PlayMap.Engine/EngineCore.cs` `HandleOnLaneAsync`, call `BeginAfterRow(turn.TakeWork());` before
      the `RowHeldForTests` hold instead of in the `finally` after the row is written.
    - The first three are written from the implementer's report against the lines as they stand; only the fourth was planted
      again in the fold-in.
- Tests: the build whole on the 10.0.404 SDK (no warning, no error; its analysis reported nothing in any file); before the fold-in
  `BackupMirrorLinkTests` and `VerbRowTests` (22 tests, the FFmpeg one run with `PLAYMAP_FFMPEG_DIR` set) 20 runs in a loop,
  green (24 to 26 s a run), and `HelloTests` (16) 20 runs in a loop, green; after the fold-in moved `VerbRowTests`' hand-over onto
  a thread of its own, `VerbRowTests` (18) 20 runs in a loop, green.
  - The closing validate, once after the fold-in: the build whole (`PLAYMAP_DXC_DIR` set); the whole Engine suite green in five
    parts that name its tests once (Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 204 and 2 skipped; Rendering
    to Wall, 498 and 4 skipped; the root namespace, 167). The root part failed once, on
    `StagewatchSinkTests.OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk`'s 403 case (`sink.Problem` read empty
    at line 708), and passed whole on its rerun: the cause is the one fix-peerlink-core's and fix-pool-bound-tests' entries record,
    the sink's own pull every 50 ms ending with `Problem = ""` between the offer's refusal and the test's read; untouched by this
    batch, it stays that entry's open item. The whole Net suite, 330 passed and 1 skipped; its three Chromium page tests failed
    before any PlayMap code ran (`chromium` undefined at `tests/e2e/phonescan/page.mjs:12`), as fix-desk-unconfirmed's entry
    records, not counted green. The Media suite compiles the helper: its `NativeBuildTests` (3, the helper's users there) green.
    The Core suite does not compile the helper and was not run.
- Files: `tests/Shared/OwnThread.cs`; `tests/PlayMap.Engine.Tests/Fleet/BackupMirrorLinkTests.cs`; `tests/PlayMap.Net.Tests/HelloTests.cs`;
  `tests/PlayMap.Engine.Tests/VerbRowTests.cs`; this entry and the taken mark in fix-pool-bound-tests' Open list. No csproj moved
  (the helper's file is named in the three suites already); no file under `src/`.
- Open:
  - `OptimiseWorkerEndTests`' `HeldLed`: fix-pool-bound-tests' Open item for it stands (outside this leave); one reading to add
    to it. `View()` completes `HoldNext`'s source and then blocks in `_letGo.Wait(Patience)` on the optimise service's loop, a
    pool worker, so the test's wake-up is queued to the held worker's own queue: the shape mended here. That item left it because
    under a starved pool the step never reaches the hold; under a pool that never goes idle it does, so the same mend (an event
    set in `View()` before the wait, seen with `OwnThread.WaitAsync`) would answer that case. Read, not run here. Taken by
    fix-small-test-items, in that form, and reproduced under a pool that never goes idle; see that entry.

## Integrator notes from the round-2 fix batch (fix-ci-windows-bounds)

- Done: the Windows job is bounded, each test project's `dotnet test` on it runs under a deadline the step outlives, the hang
  guard's Windows dump path has a proof run on demand, and every test host on both jobs measures the machine it runs on (the
  owner's second answer of 2026-11-16, "PlayMap's Windows job and what it showed", item 1, in Stagewatch's
  `docs/ecosystem/owner-answers.md`: the batch fix-ci-windows-bounds; workflow, tools and test-only files, no file under `src/`).
  CI's run 479 (on cf576ffc) held its Windows test step open 85 minutes on its first attempt, cancelled with no log anywhere (the
  job's log answered 404); its re-run took the step's normal 14 minutes and was red on `FolderCameraTests` (fix-foldercamera-cue-words'
  item). PlayMap's Windows job has been red or hung on five of its last six runs, each on a different test.
  - The limit: `timeout-minutes: 60` on the windows job. Its whole run is under 25 minutes: 23 min 36 s in run 478 (the test step
    17 min 4 s), 19 min 24 s in run 475 (13 min 4 s), 19 min 50 s in run 479's second attempt (14 min 21 s, the publish steps
    skipped after its red).
  - The deadlines (`tools/ci-tests.ps1`): the Test step is now `./tools/ci-tests.ps1 -Suites`, the loop it held moved there whole.
    Each project's `dotnet test` is started as a process of its own (`Invoke-DotnetTest`); one that ends inside its deadline is
    judged as before (its exit code, then its `.trx`, `<name>(no results)` without one, the failed tests listed from the results at
    the log's end); one still running at its deadline has its process tree printed, is stopped whole (`Kill(entireProcessTree)`,
    then any process of the printed tree still running with the same start, never a reused id) and is failed as
    `<name>(deadline)`, and the next project runs. Each project's start and end (UTC, seconds, exit code) are printed. The deadline
    is three times the project's longest normal run on windows-2025, rounded up to five minutes, never under a 10-minute floor (the
    blame collector's 5-minute hang timeout, then 5 minutes for its dump and the host's end, so blame always has its turn first).
    The numbers read: Engine 10 min 10 s (run 478) and 8 min 30 s (run 479's second attempt), so 30 minutes; App 1 min 46 s at
    most, Core 1 min 31 s, Render 1 min 29 s, Net 55 s, Media 29 s, Platform.Windows 15 s, Supervisor 11 s, the rest under 5 s, so
    the floor. The Direct3D 12 leg (`tools/ci-d3d12.ps1 -Leg`, its projects 2 to 3 s each) dot-sources the script and runs each
    project's `dotnet test` under the floor the same way. A deadline run out on Engine still ends the job inside its limit
    (normal 24 minutes, less Engine's 10, plus 30); several projects run out together (Engine's 30 and two others' 10 on top of the
    normal run) end at the job's limit instead, before the failed list and the summary at the log's end, with each project's start
    and end and each deadline's error line already in the log and the `always()` uploads run on the cancellation.
  - The process tree is printed by process id, parent id, name and start time, never by command line: the suites start node with
    a phone page's join ticket among its arguments (`tests/PlayMap.Net.Tests/Phone/PageTests.cs`' `page.mjs`,
    `tests/PlayMap.Engine.Tests/Phone/PhoneScanE2ETests.cs`' `loop.mjs` with the page's address), so a command line in this job
    can carry a secret.
  - The proof (`hangproof`, a boolean `workflow_dispatch` input beside `d3d12`): a job of its own, `hangproof` on windows-2025
    with a 30-minute limit, in place of every other (the test, windows and installer jobs are skipped when it is given; given with
    `d3d12`, its step refuses with "say one"). It builds `tools/hang-probe` (`PlayMap.HangProbe`, in no solution and met by no `*.csproj` search
    of the tree: its project file is kept as `PlayMap.HangProbe.csproj.in`, which the step copies with `NeverEndsTests.cs` to
    `$RUNNER_TEMP/hang-probe` as `PlayMap.HangProbe.csproj` and builds there, where the tree's `Directory.Build.props` does not
    reach, so the file names `net10.0` and its settings itself; `ModuleRuleTests.TheSolutionBuildsEveryProjectAndNoInstallerProject`
    holds every `*.csproj` under `src/`, `tests/` and `tools/` to `PlayMap.sln`, and the probe in the solution would put a test
    that never ends into every build's test run), whose one test waits on an event nobody sets, and runs it under `--blame-hang --blame-hang-timeout 1m
    --blame-hang-dump-type mini` twice, with `VSTEST_DUMP_FORCENETDUMP=1` and without, each under a 6-minute deadline of its own.
    For each leg the log and the summary say whether blame ended the host and after how long, `dotnet test`'s exit code, each hang
    dump's name and size, and whether the pinned dotnet-dump (the stacks step's package and hash) reads a stack naming the test's
    method from it (each dump's `clrstack -all` is printed; when dotnet-dump answers non-zero its first line is in the summary's
    cell, so a tool that could not start is not read as an unreadable dump); a leg the deadline ended prints its process tree. The step fails when
    a leg's host outlived blame or the test that never ends passed. It was run on Linux here once, outside CI: blame ended the host
    at 60 s and wrote a 19 MB hang dump. The workflow's `VSTEST_DUMP_FORCENETDUMP=1` is unchanged: the proof decides it.
  - The measurement (`tests/Shared/SchedulingProbe.cs`, named in all twelve test projects): a module initializer starts it only when
    `PLAYMAP_SCHEDULING_PROBE` is `1` (absent or empty, nothing starts; any other word is refused and the host does not load). One
    background thread at normal priority writes a row every 50 ms to `tests/<project>/TestResults/<assembly>-<start>-<pid>.latency.csv`
    (the project found as the nearest folder above the host holding `<assembly>.csproj`; none refuses): the UTC time; the wake
    overshoot past a 10 ms timed wait on an event; the pool dispatch latency of the one work item it keeps queued (queued again only
    once it has started; while it has not, the time since it was queued, marked pending); `ThreadPool.ThreadCount` and
    `PendingWorkItemCount`. Each row is formatted culture-invariant into one reused buffer and written straight to the file at its
    offset (`RandomAccess.Write`), so a killed host keeps every row it wrote. The fences it could meet were read: every allocation
    fence counts the measuring thread's own bytes (`Allocations` and `EnginePidRecordTests` read `GetAllocatedBytesForCurrentThread`;
    `RenderHost`'s frame path its render thread's), so another thread's bytes cannot reach them, and the probe allocates nothing per
    row anyway (a scratch console run outside the tree: 1,000 bytes in the whole process across 61 rows and the same 1,000 across
    182, none per row); no test counts the process's threads or handles or the pool's (`HostNetworkTests` only prints the pool's
    counts in a failure's words). Both test jobs set the variable on their suites' step alone and upload the files as
    `scheduling-probe-linux` (the control) and `scheduling-probe-windows`; a suites step that ran and left none fails its upload.
  - What a reading would mean, read around the timestamps of the reds (GpuDeviceLock, run 473; StagewatchLink, 476; BackupMirror,
    477; FolderCamera, 479), each against its own job's floor (on Windows, where no process has raised the timer's resolution, a 10 ms wait ends on the
    next 15.6 ms tick, so its normal overshoot is anywhere up to one tick; on Linux it was 0.09 ms at the median on this bench):
    - Pool dispatch spiking to hundreds of milliseconds or more while the wake overshoot stays near its floor: a pool held or busy
      is the shared cause, the pool-free mends were the right family, and any pool-bound deadline left is next.
    - Wake overshoot spiking too, on Windows and not on Linux: the 4-vCPU runner is oversubscribed by parallel collections, a
      measured cause the owner may govern (xUnit's `maxParallelThreads`, say), which would also say why rare races surface there.
    - Both near their floors around the reds: the reds are separate test-logic defects, each read on its own, and no governor is
      warranted.
    - No governor, parallelism setting or pool setting follows without a reading.
- Tests: `SchedulingProbeTests` (Core, three): off without the variable (no folder asked for or made, this host's own probe
  follows the variable) and every other word refused; on, a header and rows whose UTC times rise and whose six columns parse
  invariantly; a host's rows go to the TestResults of the project that built it, and a host with no project above it is refused.
  The validate, after the review's fold-in, on the 10.0.404 SDK: the build whole (no warning, no error; its analysis reported
  nothing in any file); the probe project built as its step builds it (its two files copied to a folder outside the tree, the
  `.csproj.in` as `PlayMap.HangProbe.csproj`, then `dotnet build -c Release` there: no warning, no error). With the variable
  unset: Core whole (1,671 passed), Net whole (330 passed, 1 skipped; its three Chromium page tests failed before any PlayMap code
  ran, `chromium.launch` on an undefined module, as fix-desk-unconfirmed's entry records, not counted green), and Engine whole in
  four parts that together name every test once (Host, Spine and Phone: 256 passed, 6 skipped, `ModuleRuleTests` among them
  green with the probe's `.csproj.in`; Fleet, Facade, Rendering and Show: 309; Sync, Align, Wall, VideoIo, Machine, Control and
  Companion: 314; the rest: 470), and no file written. With it set: Core whole (1,671 passed; its host wrote 1,765 rows, times
  rising: wake overshoot p50 0.09 ms, p99 3.9 ms, max 36 ms; pool dispatch p50 0.85 ms, p99 2.7 s, max 3.5 s, 187 rows pending,
  up to 8 pool threads and 133 queued items: Core's own tests hold the pool, which the probe sees and does not cause), Net whole
  (the same 330 and 1 skipped, the same three Chromium tests not counted; 1,044 rows, overshoot p99 0.3 ms), the classes that
  fence allocations, threads or handles in Engine (with `HostNetworkTests`, 58), Media (52) and Render (114), all green, and the
  other seven projects whole, each host loading and writing its file: App (259; three files, two from hosts of under a second
  beside its test host), Assistant (102), Devices (112), Supervisor (95, 33 skipped), Vision (61), Platform.Windows (88, 8
  skipped) and Render.D3D12 (41, 1 skipped), green; every file's times rise, and no overshoot on this 4-core bench passed 228 ms
  (App's), most hosts' p99 under 5 ms. The workflow parsed as YAML; each job's `if` and each new step's read against them. There
  is no PowerShell and no actionlint on this bench: `tools/ci-tests.ps1` and the `tools/ci-d3d12.ps1` change were read line by
  line twice, not run; the push's own CI run is their proof, and the dispatched `hangproof` run the proof's.
- Files: `.github/workflows/build.yml`; `tools/ci-tests.ps1` (new); `tools/ci-d3d12.ps1` (the leg's `dotnet test` through the
  deadline); `tools/hang-probe/PlayMap.HangProbe.csproj.in` and `NeverEndsTests.cs` (new); `tests/Shared/SchedulingProbe.cs` (new);
  `tests/PlayMap.Core.Tests/Threading/SchedulingProbeTests.cs` (new); the twelve `tests/*/*.csproj`, each naming the shared file;
  `README.md` (Build: the Windows job's limit and deadlines, the `hangproof` run, the probe); `docs/ROADMAP.md` (the CI line on
  what stops a hung host); this entry. No file under `src/`.
- Open:
  - Run 479's first attempt (85 minutes) stays unexplained: no log was read (404). The best-supported suspect is the guard's own
    dump path on Windows (`VSTEST_DUMP_FORCENETDUMP=1`: blame fired and the dump or the kill after it never returned); a wait
    outside blame's reach (a child holding the host's output pipe, a host hung at exit) or a hang before any host started are not
    ruled out. The deadline ends a `dotnet test` that does not return, with its tree printed, and the next such run names where; a
    wait after `dotnet test` has returned (a child still holding the step's output pipe) is ended only by the job's 60-minute
    limit, with no tree printed.
  - What the dispatched proof will decide: blame ends the host and the dump reads with the variable, it stays; it ends the host
    only without it, or the dump with it is never written or never read, the variable goes (a change to the windows job's `env`,
    the papers' words with it, a batch of its own); neither leg ends, blame's Windows path is not a guard and the deadlines are.
    The orchestrator dispatches it once this batch's push is green. It runs as a job of its own on an idle runner, not after the
    windows job's build and suites and without that job's other `env` (only the variable under test is set or cleared per leg), so
    its reading is of blame's Windows path on a quiet machine; the decision says so.
  - What the probe's first files will be read for: the four reds' timestamps against both columns, Windows against the Linux
    control, each against its floor, as above; and whether any host's file stops early (a host that ended or hung).
  - The other jobs' limits, not named by the owner, left without one: the Linux `test` job (18 min in run 478, 17 min 50 s in run
    475) and the `installer` job (16 min 31 s in run 478, 16 min 12 s in run 475). A 60-minute limit on each would bound them the
    same way.
  - The Linux Test step's deadline per project: its loop still has only blame's guard (Engine there about 8 minutes); the same
    `Invoke-DotnetTest` cannot list a process tree on Linux (`Get-CimInstance Win32_Process` is Windows-only): a bash form with
    `timeout --kill-after` and a `ps -o pid,ppid,comm --ppid` walk would be its design.
  - Whether the runner waits for a step's output pipe after the step's own process ends (a grandchild holding it) is not read;
    the deadline waits for the `dotnet test` process alone, not its pipes.

## Integrator notes from the round-2 fix batch (fix-foldercamera-cue-words)

- Done: the simulated person in `FolderCameraTests.AManualFolderTakesTheNewestPictureOnScanNext` waits for its own cue's words,
  and a person's fault ends the test's wait for the scan at once with that person's own exception (the owner's second answer of
  2026-11-16, "PlayMap's Windows job and what it showed", item 2, in Stagewatch's `docs/ecosystem/owner-answers.md`: the batch
  fix-foldercamera-cue-words; test-only, no product line, no file under `src/`). CI's run 479 (on cf576ffc) was red on its re-run
  at this test, "the scan never ended", after `[2 m]`, which is `EndedAsync`'s 120 s bound; its first attempt is fix-ci-windows-bounds'
  item and is not this.
  - What the code showed, at f8e038a7, step by step:
    - The stale words. Before each locate frame the scan publishes a Step ("finding the tag places (k of 14)",
      `CuedCapture.cs` 204-205), so a locate cue's person never finds "then SCAN NEXT" on its first look. After the last locate frame
      is taken nothing publishes: the tag decode (224, a `Compute` hop), the notes and `SetSitesAsync` (226), then the pattern loop's
      first `SeenAsync` (247: `AskAsync` arms the camera, shows the pattern and calls `CueAsync`, 86-97); `track.Pattern` runs only
      after the picture (250). So while the first pattern is cued, STATE's scan message still reads "Night camera: shoot locate
      frame 14, then SCAN NEXT". It is the only such point in a passing run: the verify stage begins with a "checking" Step (257),
      the closing check comes after it, and the test asserts no retake.
    - Cued before the camera waits. `FolderCamera.CueAsync` invokes `Cued` (190) before it makes the completion source and sets
      `_next` under its gate (196-198), and only then says its own words through `Say` (200, `track.Step` at `ScanRunner.cs` 827,
      published synchronously). Its comment, "a SCAN NEXT answering these words always finds the camera waiting", holds for this
      cue's words, not for the cue before's.
    - The person's first look is synchronous on its own thread. `Shoot` starts the person with `OwnThread.StartAsync`, which runs the
      delegate on a new thread (`OwnThread.cs` 54-62) up to its first unfinished await; `OpsRig.Eventually` checks its condition once
      before any await (`OpsRig.cs` 115-120). The condition was any message ending "then SCAN NEXT" (`FolderCameraTests.cs` 168 at
      f8e038a7), true at once on the stale words. The person then drops its picture and sends SCAN NEXT through the engine to the
      control lane's own thread, no pool worker on the way.
    - The refusal. The SCAN NEXT route (`EngineCore.Phone.cs` 29-33) asks `TakeByHand` (`FolderCamera.TakeNow`, null `_next`:
      false), then `CameraByHand` (true) and answers "the folder camera is not waiting for a picture yet — SCAN NEXT once the
      pattern is up and shot". `Assert.True(next.Ok, next.Payload)` faults the person's task; nobody presses again.
    - The patience against the bound. The camera then waits under its `Patience`, 10 minutes by default (`FolderCamera.cs` 18,
      `CuedCapture.cs` 88), and `EndedAsync` gives up at 120 s with the bare words; the faulted task in `nexts` was awaited only after
      `EndedAsync`, so its words were never shown.
  - The cause, shown by a plant (not observed on the runner): in a scratch copy of the tree under tmpfs (outside the tree, removed),
    the test's `Shoot` held the scan's thread for the first pattern's cue (kind `pattern`, index 0), before the camera sets `_next`,
    until that person's task completed (3 s at most, a bound reached only when the person waits), and wrote what the view said and
    how the person ended. At f8e038a7, five runs of five failed (one run on the build of f8e038a7 with the plant; four more on that
    same build, run after the first rebuild for the mend failed at S1121 and so counted here, not as mend runs) with "the scan never ended" after `[2 m]`, each with the person
    refused: the view said "Night camera: shoot locate frame 14, then SCAN NEXT", the person was done within the hold, faulted,
    "the folder camera is not waiting for a picture yet — SCAN NEXT once the pattern is up and shot". With the old look and only the
    new wait for the end, the same plant failed in about 1 s with the person's own refusal (two runs of two). With the whole mend and
    the same plant, five runs of five passed in 7 s each: the person was still waiting when the hold's 3 s ran out, and pressed once
    the camera said "shoot pattern 1". Run 479's re-run is read as this race from the code and the timing (one test, its 120 s bound,
    nothing else red); the run printed neither the person's fault nor the view, so it is the cause as far as shown, now shown to
    produce exactly that failure.
  - The correction to fix-pool-bound-tests' entry: its line "in the manual scan, the delays, the dropped picture and each SCAN NEXT
    (`rig.Run`) the scan waits for" come after the first unfinished await is false for the first pattern: there the stale words let
    the first look pass synchronously, and the drop and SCAN NEXT run on the person's own thread at once. That move to a thread of its
    own (2ae7ac7b) is read as having made the race likelier (under `Task.Run` the person's first look usually waited for a pool
    dequeue, by which time `_next` was set); not measured.
  - The mend:
    - `FolderCameraTests`: the person waits for `View.Message` equal to its own cue's words, made as `FolderCamera`'s `Describe`
      makes them, invariant culture: "{rig name}: shoot pattern {index + 1}, then SCAN NEXT", or "locate frame {index + 1}" for a
      locate cue (the closing check's cue is a locate cue of index 0). The camera says them only after it waits, so the SCAN NEXT
      that answers them finds it waiting. The rig's name is the class's `RigName` constant, used where the rig is added. Every
      assertion stays, `Assert.True(next.Ok, next.Payload)` among them; the person's wait names the words it never saw.
    - `PhoneScanKit.EndedAsync` takes the people acting on the scan's cues (optional; the other eighteen callers unchanged): a
      faulted task among them ends the wait at once and is awaited, so the test fails with that person's own exception; a scan not
      ended within the bound fails with "the scan never ended: {state} at {stage}, \"{message}\"". Its 120 s bound stays.
    - Not done, as the check's list says: no wait lengthened or patience changed, no sleep before the first look, no retry of SCAN
      NEXT on the refusal, no return to `Task.Run`, no change to the product's refusal or words, no skip.
  - The same shape looked for elsewhere:
    - The class's tethered test (`ATetheredFolderScansAProjectorAndAPhotoOfTheWrongPatternIsRefusedWithWords`): not this shape, left
      as it is. Its camera takes new files (`FolderAdvance.NewFile`), so a picture dropped before the camera lists the folder is still
      a file it did not hold at `Arm`; and the photographer waits for "photo 17 shows pattern 16: re-shoot" in the queue of every
      published message, words said only once, after the wrong photo was read, never stale.
    - `DmxPersonalityTests`' console start: not this shape, left as it is. The console sends its frame every 50 ms from its first
      look on, without waiting for any word, and the test waits on the project's facts (`ControlRig.Until`), so a first frame the
      listener misses is followed by the next.
    - No other test waits on "then SCAN NEXT" or scans with a manual folder camera (searched under `tests/`);
      `FolderCameraWriteTests` drops its pictures in a new-file folder with no person.
- Tests: the mended test and its class, 20 runs of the class in a row, each green (3 passed, 7 s); every test that uses the kit
  (`Phone` and `Facade`: 146 passed, 2 skipped, the two `PhoneScanE2ETests` that need a browser; `Wall`, under the virtual display:
  43 passed). The build on the 10.0.404 SDK: no warning, no error (its analysis reported one finding in the batch's own first draft,
  S1121 on an assignment inside the wait's condition, mended, not silenced). The validate after the review's fold-in: the build,
  no warning, no error; the whole Engine suite in four parts that together name its 1355 tests once (`Phone`, `Facade`, `Wall`,
  `Align`: 220 passed, 2 skipped, the two browser `PhoneScanE2ETests`; `Fleet`, `Spine`, `Host`, `Rendering`: 320 passed, 4
  skipped; `Show`, `Sync`, `Tc`, `Control`, `Companion`, `Audio`, `Content`, `Decode`: 408 passed; the rest: 401 passed, after a
  first run of it failed six DXC tests because the build before it ran without `PLAYMAP_DXC_DIR`, so no `libdxcompiler.so` sat
  beside the outputs; rebuilt with it set, all green); the Net suite 330 passed, 1 skipped, and its three Chromium page tests
  failed before any PlayMap code ran, as fix-desk-unconfirmed's entry says (not counted green).
- Files: `tests/PlayMap.Engine.Tests/Phone/FolderCameraTests.cs`, `tests/PlayMap.Engine.Tests/Phone/PhoneScanKit.cs`, this entry.
  No file under `src/`.
- Open:
  - The product line, the owner's item 3 (fix-scan-cue-words): STATE's scan message still names the last locate frame's wait while
    the tags decode and the first pattern goes up. This test no longer depends on it either way.
  - The person answers only `Cued`. A camera that asks again without a new cue ("no new picture … then SCAN NEXT", "could not be
    read …: re-shoot", "photo N shows pattern M: re-shoot", `FolderCamera.cs` 209, 227, 236) would leave the scan waiting under its
    10-minute patience and the test failing at its 120 s, now with that message in its words; not seen in any run read.
  - The tethered test does not hand its photographers to `EndedAsync`: a photographer's fault there still shows as the scan's bound,
    now with the view's stage and message; `EndedAsync(people: tether)` is the one-word change.
  - Both tests delete their folder in `finally` before the rig (and its scan's watcher) is disposed; on Windows the delete could
    throw over a failure's own words while a scan still holds the folder. Not seen in run 479 (its assertion was reported).
  - Run 479's first attempt (85 minutes) stays unexplained, and fix-ci-windows-bounds' Open list keeps it. Read, not shown: this
    race fails the test at `EndedAsync`'s 120 s, and the rig's dispose is read to cancel the scan still inside the camera's 10-minute
    patience, so the suite goes on; that dispose was not measured on Windows (and the folder is deleted before it, above).
  - No fence in the tree holds the mend: the race needs the scan's thread to stall between `Cued` and `_next`, so a person's look
    put back to any "then SCAN NEXT" would pass in almost every run, here and on CI. The fence's design is the plant made a test-only
    hold: `Shoot` holds the scan's thread for cue (pattern, 0) until that person's task ends, under a bound of its own (the mended
    person waits through it, so the hold cannot be unbounded); the bound is the open choice, so it is not built in this batch.
  - A retake of the same index carries the words of the cue before it (the verify stage's round 1 and on, `CuedCapture.cs` 285;
    `SeenAsync`'s retake after patience, 360; `TakeAsync`'s ask again, 388): no Step comes between, so that cue's person passes on
    stale words and is refused. Such a run already fails on the test's zero-retake assertion; only its failure reads as the
    person's refusal, not the retake. No code change.

## Integrator notes from the round-2 fix batch (fix-small-test-items)

- Done: `StagewatchIdentifyTests`' fake Stagewatch speaks first as Stagewatch does, and the class's theory holds the link past its
  drop mark on a clock it moves; `OptimiseWorkerEndTests`' held view is seen on a thread of its own; `StagewatchSinkTests`' 403 case is
  read to a product defect, written below and put to the owner, not mended (the owner's second answer of 2026-11-16, "PlayMap's
  Windows job and what it showed", item 3, in Stagewatch's `docs/ecosystem/owner-answers.md`: the batch fix-small-test-items;
  test-only, no file under `src/`).
  - (a) The fake that said nothing first. What the code showed, at 1a6386db: `ScreensStagewatch.ServeAsync` sent its `Verdict` when
    one was set and nothing otherwise. The link (`src/PlayMap.Net/Links/StagewatchLink.cs`) counts its silence on the node's
    monotonic clock from the connection's start (`_lastHeardNs`, 825) and from each whole message after (890); its beat
    (`BeatAsync`, 1134-1174) marks it stale past 6 s (1147) and aborts and dials again past 12 s (1141), and pings only once the
    first message is read (`_heard && Due`, 1152; `Due` on the machine's `Stopwatch`, every 2 s). A `HostRig` hands its `mono` to
    the link (`NetworkHost.cs` 995). So against the fake with no verdict nothing is ever heard and nothing is pinged: the link's
    silence is the whole clock since it connected. The fake's users with no verdict: `StagewatchIdentifyTests`' theory (both
    legs), the four `NodeCredentialStoreTests` (lines 48, 81, 118, 142) and `StagewatchTimerAirTests` (its first message was the
    frame the test sends once the link is live); `PreflightBreadthTests`' two set a verdict.
  - The mend, fix-link-first-ping's design: the fake's first message is its verdict, else a plain beat (`{"type":"beat"}`, no
    `live`, so nothing is made stuck and no frame is taken), so the link is heard at once, pings every 2 s and hears its pongs. It
    counts the pings it reads (`Pings`, counted as each is read, before its pong is queued). Its summary says it speaks first. The
    four `NodeCredentialStoreTests` needed nothing: with a key and no verdict their keyed side calls now open on the beat; since
    9b7d1fca they never opened (no ping, so no pong and nothing heard, and the link was dropped at 12 s), and before it they opened on
    the first pong. The fake answers those posts 404, which sets only the link's words (`RefusedAsync`), which none of the four reads;
    `NodeCredentialStoreTests.cs` is unchanged. `StagewatchTimerAirTests` reads after its own frames as before.
  - The test, in the theory, not a new one: the class's summary already says the link stays live, and a test of link liveness alone
    would be `StagewatchLinkTests`' (Net), which holds the never-speaks rule. The rig runs on a `ManualClock`; once the link is live
    the theory moves the clock in steps of 3 s (`StepMs`, half the stale mark) to 15 s, past the 12 s drop mark, each step only once
    the fake has read a ping after it (its pong is heard at the step's time), then waits for one more ping (a beat period later, so
    the beat has looked at the silence after the last step and, pinging, dropped nothing), waits for the link to read live (a stale
    link is live again on the next message it hears) and asserts `Screens == 1`: on its first connection, since a dropped link
    dials a second screen. Everything after (the identify, the reload, the final `("live", "")` and `Screens == 1`) is as it was, every
    assertion kept. Each leg now takes 11 to 12 s here (six pings 2 s apart).
  - Shown to fail before and pass after (a temporary build in the tree, the files saved outside it and put back, the build redone):
    with the fake as it was (nothing first unless a verdict) and the mended theory, both legs failed at the first step, "no ping
    read once the node's clock had moved 3000 ms" (10 s each); with the hold's per-step waits replaced by 300 ms on the runner, both
    legs failed at the hold's end with `("live", 2)` where `("live", 1)` was asserted (the closing check as it was then, one read of
    both): the 12 s rule dropped the silent link and it dialled a second screen. With the mend, the theory, the four `NodeCredentialStoreTests`, `StagewatchTimerAirTests`,
    `PreflightBreadthTests` and `OptimiseWorkerEndTests` (27 tests) six runs in a row, green.
  - What the hold does not make deterministic, said: the link reading a pong is not awaited (nothing outside the link shows it; its
    clock samples reach no reader the rig has). A step can come before the last step's pong is read; one unread pong leaves the
    silence at 6 s, not past the stale mark; two in a row unread make it stale until the next is read (the closing wait for live
    waits that out, so a stale moment is not a failure); and the link drops only if it leaves four in a row unread across the steps
    (its reader stalled for about 8 s on the runner), which the closing `Screens == 1` fails.
  - (b) `OptimiseWorkerEndTests.AStepUnderWayAsTheStopBeginsHandsOutNoJobAndStartsNoWorker`. What the code showed: the step reads the
    LED view in `OptimiseService.Step` (`engine.Led.Output?.View()`, 504), from `StepOnce` on the service's loop (`LoopAsync`, 451,
    started with `Task.Run` at 188), a pool worker. `HeldLed.View()` completed `HoldNext`'s source (made with
    `RunContinuationsAsynchronously`), which queues the test's wake-up to that worker's own local queue, then blocked that worker in
    `_letGo.Wait(Patience)`: the shape fix-hold-tests mended. The wake-up runs only if another worker steals it, which a pool that
    never goes idle never does.
  - Reproduced without CI, as fix-hold-tests did (not CI's own pool, which nothing here can show): a scratch console harness under
    tmpfs (outside the tree, removed) loaded the Engine test assembly from a folder of its own, resolving the rest through the
    suite's own dependency file, and invoked the test by reflection, its body on a thread of its own or on a pool worker; the pool
    was kept from ever going idle without being starved (64 work items, each spinning 1 ms and queuing itself again to the global
    queue). The unmended assembly was the build of the tree before this batch's edit (the two files unchanged since 2026-11-15).
    On this four-core machine:
    - Unmended, unflooded: both legs passed (0.31 s, 0.33 s).
    - Unmended, flooded: all four (both legs, both body placements) failed with `TimeoutException` at the wait for the hold
      (`await led.HoldNext().WaitAsync(Patience)`, line 319) after 60.4 to 60.6 s, the class's `Patience`.
    - The control: unmended with two spinning items (the pool's other workers go idle and steal), both legs passed (0.40 s, 0.30 s).
    - Mended, flooded: all four passed, in 0.38 to 0.64 s; mended, unflooded, 0.32 and 0.33 s.
  - The mend: `HeldLed.HoldNext(held)` takes a `ManualResetEventSlim` that `View()` sets where the read is held, before it blocks;
    the test declares the event first (so it outlives the sender and the service), and waits for it with `OwnThread.WaitAsync`
    under the class's named `Patience` (60 s, as before). The summary says why an event and not a task source. Every assertion is
    kept; no sleep, no scheduler of the test's own. Not done: a fault planted in the product to show the mended test still catches
    a step that hands out a job after the stop began (the assertions are the same lines as before).
  - (c) `StagewatchSinkTests.OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk`, its 403 case (`sink.Problem` read
    empty, line 708). Read, at 1a6386db (`src/PlayMap.Engine/Assistant/StagewatchProposalSink.cs`):
    - Who writes `Problem` (an auto-property, 108, written with no lock from two threads): the offer, `OfferAsync`, on the thread that
      continues it after the desk's answer (`AskAsync` with `ConfigureAwait(false)`; with this test's desk, whose answers are made at
      once, read to be the caller's own, inside the test's `EnqueueAsync`, before it returns; not observed): a 4xx sets "… did not
      take apN: 403 not this node's key" (158) and journals it once (159); a taken offer clears it (173). And the pull, `LoopAsync`
      (315) on a pool worker, started by `UseApprovalDeskAsync` (`AssistantService.cs` 153) and then every `PollEvery` (50 ms here,
      2 s by default): `PollOnceAsync` collects when `CollectApproved` (here off), reads this node's forwarded proposals when there are
      any (`ReadOwnAsync` returns at once with none, 263-265; the refused proposal stays Pending, never Forwarded) and then sets
      `Problem = ""` (201) whether or not it asked the desk anything; a collect the desk refuses sets its own words (215), which the
      same pull's end clears; a pull's failure sets "could not be read" (205) or "is no longer read" (334).
    - When: the refusal is written once, as the offer's answer is taken; the first pull after it, at most `PollEvery` and a pool
      dispatch later, clears it with no request made. The test reads `sink.Problem` after `EnqueueAsync` has returned, three
      assertions and its read of the journal (`Rows`, 703); there is no earlier point at which it can read it (the refusal is
      written inside the offer). Whether it sees the words depends only on whether a pull fell in that window, which is why it failed
      1 run in 10 (fix-peerlink-core), 1 in 30 alone (fix-pool-bound-tests) and once in a whole Engine run (fix-hold-tests). Its next
      line (709) reads `Problem` again, and a cleared `""` passes `Contains` there vacuously.
    - Shown deterministic: with the read made 200 ms later (a temporary edit, put back), the 403 case failed three runs of three,
      `Actual: ""`, the other five cases green.
    - So the moment is one the product allows a reader to see: a product defect, not a read the test makes too early or too late. It
      is not mended here, and the test is left as it is (it shows the defect now and then; a test that waited on the journal row or
      stopped the pull first, as fix-peerlink-core's open line suggested, would hide it). Put to the owner, below.
- Tests: the build whole on the 10.0.404 SDK (`PLAYMAP_DXC_DIR` set): no warning, no error; its analysis reported nothing in any
  file. The touched classes and every user of the fake (`StagewatchIdentifyTests`, `NodeCredentialStoreTests`,
  `StagewatchTimerAirTests`, `PreflightBreadthTests`, `OptimiseWorkerEndTests`: 27 tests) six runs in a row, green, 21 to 24 s a run.
  The review's fold-in: this entry's history of the four `NodeCredentialStoreTests` corrected; the theory's closing check waits
  for live and asserts `Screens == 1` (a stale moment no longer fails it, a drop still does); fix-proposal-sink-deadline's and
  fix-peerlink-core's open lines on the 403 case marked answered, not taken; one comment's words in `OptimiseWorkerEndTests`.
  The closing validate, once after the fold-in: the build whole (10.0.404, `PLAYMAP_DXC_DIR` set), no warning, no error; the
  whole Engine suite green in five parts that name its tests once (Align to Facade, 309; Fleet to Hot, 171; Install to
  Presentation, 204 and 2 skipped; Rendering to Wall, 498 and 4 skipped; the root namespace, 167). The root part failed once, on
  `StagewatchSinkTests.OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk`'s 403 case (`Actual: ""` at line 708),
  and passed whole on its rerun: the cause is the product defect read in (c) and put to the owner below, the test left as it is.
  The whole Net suite, 330 passed and 1 skipped; its three Chromium page tests failed before any PlayMap code ran (`chromium`
  undefined at `tests/e2e/phonescan/page.mjs:12`), as fix-desk-unconfirmed's entry records, not counted green.
- Files: `tests/PlayMap.Engine.Tests/Host/StagewatchIdentifyTests.cs`, `tests/PlayMap.Engine.Tests/Optimise/OptimiseWorkerEndTests.cs`,
  this entry and the taken marks in fix-pool-bound-tests', fix-link-first-ping's and fix-hold-tests' Open lists. No csproj and no
  file under `src/` moved; `NodeCredentialStoreTests.cs`, `StagewatchSinkTests.cs` and `tests/Shared` are unchanged.
- Open:
  - For the owner, a product line, low severity: the approval desk's `Problem` reads "" beside a refusal that stands. Path:
    `src/PlayMap.Engine/Assistant/StagewatchProposalSink.cs`, `PollOnceAsync`'s `Problem = ""` (201) after a pull that asked the desk
    nothing, and any pull the desk answered, clears an offer's refusal (158) within one `PollEvery`. Its consequence for a reader:
    today none in the product (nothing under `src/` reads `Problem`; `AssistantService.ApprovalDesk` is read only by tests, and no
    host switches the sink on: the one call of `UseApprovalDeskAsync` under `src/` passes null); the journal row stays. A reader
    wired later (STATE, the desk, the context, the assistant's facts) would show the desk as answering within 2 s of a refusal while
    the proposal sits Pending on the node's list and the journal says the desk did not take it. The design of its mend: keep the
    offer's words apart from the pull's (an offer's refusal, set by a 4xx and cleared only when the desk takes an offer; the pull's
    own problem, set by its failures and cleared only by a pull that asked the desk and had its answer), `Problem` the pull's if any,
    else the offer's; a pull that asks nothing changes neither; both written under the sink's gate. Whether a pull the desk answers
    clears an offer's refusal ("" while it answers, as `Problem`'s summary says today) is the owner's choice; this entry's reading is
    that it should not. Its tests: this case unchanged, then deterministic (a read after several pulls keeps the words); a new one
    in which a pull that asks nothing leaves the refusal and a second offer the desk takes clears it. fix-proposal-sink-deadline's
    open item on a pull that asks the desk nothing is this one, now read to its threads. Taken by fix-sink-refusal-words (the
    owner's answers of 2026-11-17, item 1, "Mend it", with a pull the desk answers not clearing an offer's refusal); see that entry.
  - The identify theory's hold depends on the link reading its pongs within a few seconds of the runner's time (above); a stalled
    reader past four steps fails it as a drop, which is the rule it holds.

## Integrator notes from the round-2 fix batch (fix-ci-stall-measure)

- Done: measurement only, test-only and CI-only, no file under `src/`, no test's assertion or wait changed, no governor (the
  orchestrator's batch on the owner's standing answer, the scheduling probe of the second answer of 2026-11-16, "PlayMap's Windows
  job and what it showed", item 1, in Stagewatch's `docs/ecosystem/owner-answers.md`: "no governor follows without a reading"; the
  owner has not named this batch, so its leave is the list the orchestrator gave and nothing outside it was edited).
  - What run 480 showed (CI run 480 on f8e038a7, 2026-11-16 23:2x to 23:4x UTC; Linux and the installer green, Windows red in the
    Test step at two Engine tests, 2 of 1,355, every project to its end, no deadline hit), kept here because the files it was read
    from do not last:
    - `SettingsWriterTests.ASyncRoleAnEpochTheLinkAndANewTokenSurviveEachOther` failed at `BackupRig.MeetAsync` (`BackupRig.cs` 110,
      "0badc0de has no health of 9f8e7d6c …") after 52 s; its wait is `FleetWait.UntilAsync`, a 10 s wall-clock budget whose every
      step needs a pool dispatch (`FleetWait.cs` 29-40). It ran 23:34:16.635 to 23:35:09.013, wholly inside a 52 s window
      (23:34:15 to 23:35:09) in which the Windows Engine host's pool stopped serving its queue: the first item that waited was
      queued at 23:34:15.04 and the last released at 23:35:08.571; a queued item waited up to 12,659 ms (12.7 s); the pool's thread
      count rose from 8 to 16, about one every 5 to 6 s (threads that exist, not threads at work); the queue held 1 to 39 items;
      while the probe's wake overshoot stayed at its floor (the Windows tick, about 5.7 ms, at most 29 ms in the window's long
      episode). The probe's own dedicated thread stopped twice: no row for 7.75 s from 23:34:18.07, and for 7.27 s from
      23:34:54.17 (its row after carried a 7,261 ms overshoot). In the second stop, the pool item queued at 23:34:51.949 started
      at about 23:34:59.07 while the probe's thread was still stopped until about 23:35:01.43, so it was not one whole-process
      suspension. Four tests in the window each took 52 to 56 s, three of them normal at seconds elsewhere:
      `Spine.NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing` 54.3 s (23:34:14.450 to 23:35:08.749, the first to start),
      `Align.AlignRunTests.MissingFilesAreSaidInStateTheContextAndPreflight` 55.2 s, `Align.MeasuredWarpTests.AStackedPairConverges`
      56.1 s, and the failed `SettingsWriterTests` case 52.4 s; every co-victim started within 4 s after NodeHost's start, and the
      window ended as NodeHost's child was seen up. Run 465 has the same shape (NodeHost 18:50:29.54 to 18:51:14.51, the fleet
      monitor's test ending 2 ms after it). The Linux Engine host of run 480 had no episode (dispatch p99 39.7 ms, at most 252 ms).
    - `NodeLogTests.EveryFileTheLogStartsBeginsWithTheBuild` failed separately, "line 1 was not moved aside" at line 48 after its
      10 s deadline (23:36:20 to 23:36:32): the probe saw no stall there (no row over 100 ms, dispatch at most 15.7 ms).
    - What the adversarial check refuted: that the kill ended the stall (the probe's recovery row, 23:35:08.571, is 0.178 s before
      NodeHost ended at 23:35:08.749, and the kill runs in the test's `finally` after PING and STATE: recovery, then "is up" seen,
      then the kill); that the pool's thread count is a count of blocked workers (`ThreadPool.ThreadCount` counts existing threads,
      among them those hill climbing has stopped from working); that the release grid is the runtime's starvation injection (most
      releases were served by workers that already existed); that a pool minimum, a parallelism cap or a bigger runner would cure it
      (a higher minimum cannot bring a child process up sooner, restart a dedicated thread the OS stopped or speed a synchronous read
      stalled on the disk); and "the processors were idle" (the overshoot says only that the probe's own thread got a core).
    - What stays unknown: what held the Engine host's workers (blocked in synchronous I/O, parked, or waiting on dedicated threads
      that were themselves stalled: no stack, no completions, no goal count); whether the child engine came up about 53 s late or
      came up at once and was seen late (its "is up" line carries a UTC stamp, in a temporary home nobody kept); what stopped the
      probe's dedicated thread for 7.75 s and 7.26 s (paging, the disk, a scanner and the host's steal not told apart); what runs on
      a period of about 1.19 s and releases one worker during the stall; whether Defender's real-time or cloud protection is on in
      the image (windows-2025-vs2026 20261103.298.1); and whether the NodeLog move threw.
    - The hang guard's proof (the dispatched `hangproof` run, CI run 481): blame ended a test host that never ends at 60 s on Windows
      with `VSTEST_DUMP_FORCENETDUMP=1` and without it, `dotnet test` back at 63 s, a 4.2 MB dump from which dotnet-dump names the test.
      The setting stays; the workflow's comment on it now says so.
    - The second reading, CI run 482 on 1a6386db, green on all three jobs, the same stall in a run that passed: NodeHost's PING test
      took 56.3 s (00:27:36.813 to 00:28:33.096); queued pool work waited up to 11.9 s between 00:27:38 and 00:28:40; the probe's own
      thread wrote nothing for 9.31 s (from 00:27:40.90), 12.87 s (from 00:28:12.81) and 7.35 s (from 00:28:25.69); the episodes end
      as NodeHost ends; the tests beside it had long waits and passed (`MultiscanReconcileTests` 88.4 s, `AlignStateFixtureTest`
      67.0 s, a `LineWordTests` case 23.9 s). So the stall comes with NodeHostTests' child engine on Windows in runs 465, 480 and 482
      (not 466 or 467), and a run is red only when a test with a short wall-clock wait runs beside it. Runs 473, 477 and 479 had no
      probe; their shape is not credited to it. Run 483 (ab22f621, green on all three jobs) had no stall: NodeHost's PING test
      took 2.7 s, no gap in the probe's rows over 1 s, the longest wait of a queued pool item 2.4 s. Across the six Windows runs
      with a reading of NodeHost's duration the stall and a slow NodeHost child come together both ways: 465 (45 s), 480 (54 s)
      and 482 (56 s) with the stall; 466 (3.9 s), 467 (8.1 s) and 483 (2.7 s) without. A reading, not a cause.
    - The check's ruling, kept: measure next; no pool minimum, no parallelism cap, no wider wait, no runner tweak, until a reading
      names the cause.
  - (1) The probe says more (`tests/Shared/SchedulingProbe.cs`). The file's first line is now the machine's facts, after the mark
    `# PlayMap scheduling probe:` as `key=value` pairs (`processors`, `pool_min_workers`, `pool_min_io`, `pool_max_workers`,
    `pool_max_io`, `period_ms`, `wait_ms`, `beat_wait_ms`, `beat_priority`, `pid`, `os`, `runtime`); its second line the columns. The
    first six columns keep their order and meaning; twelve follow, at the end of the row: `pool_completed` (the pool's completed work
    items since the row before), `gc_pause_ms` (`GC.GetTotalPauseDuration` since the row before), `gc_gen2` (the count),
    `working_set_mb` (`Environment.WorkingSet` on Windows; on Linux, where that builds a `Process` and allocates about 3 KB a read, the
    resident pages of `/proc/self/statm` read into a reused buffer), `cpu_user_ms` and `cpu_kernel_ms` (`Environment.CpuUsage`, a
    struct, since the row before), `rest_overshoot_ms` (how far past the row's rest wait the probe woke; the rest is now asked in
    whole milliseconds so its overshoot is read against what was asked), `last_write_ms` (how long the row before's
    `RandomAccess.Write` took: a row cannot carry its own), `pool_read_ms` (how long this row's three pool reads took),
    `beat_age_ms` and `beat_gap_ms`: a second dedicated thread at `ThreadPriority.Highest`, the beat, does nothing but stamp the time
    after each 5 ms timed wait on the probe's stop event, keeping the longest gap between two stamps, which the probe takes and
    clears at each row; and `process_read_ms` (how long this row's process reads took: the collector's pause and count, the working
    set and the processor times, so a gap spent in them is told from one spent in the waits, the write or the pool reads). A row
    whose `beat_gap_ms` is as long as the probe's own gap says the whole process stood still; a beat that kept stamping while the
    probe's thread gapped says one thread was held. The probe stays what it was: off unless the variable is `1`, its write off the
    pool and under no lock a test takes, the beat's gap kept by a compare-and-swap. One read shares a lock with the pool it
    measures: `ThreadPool.CompletedWorkItemCount` takes the pool's own counter lock, as the pool's hill climbing does, held for a
    walk of the pool's per-thread counts, and `pool_read_ms` times it. Nothing is allocated per row (read in Tests below). On Linux the runtime
    is not read to raise a thread's priority (recalled, not read); the beat's priority is Windows' to honour, and the facts line
    says what was asked.
  - (2) The child's own times (`tests/PlayMap.Engine.Tests/Spine/NodeExe.cs`, `NodeUpTimes`; `NodeHostTests.cs`). On every run,
    pass or fail, `TheNodeHostRunsAnEngineThatAnswersPing` records: when it started the child (UTC, read just before the start); the
    child process's own start (`Process.StartTime`, empty when the system will not say); the stamp on the child log's first line
    (its heading, stamped by the log's own thread as it writes it); the stamp on its "is up: wire" line (`NodeLogProvider.Line`
    stamps a line with `DateTimeOffset.UtcNow` as the node makes it, before the log's thread writes it, so the stamp is the child's
    own); the log file's last write time at the moment the test first saw that line; and when the test saw it; beside them, how
    often the test's wait read the log, the longest it went between two reads and the longest one read took. They are said in the
    test's output (so in the `.trx` each job uploads, red or green) and, when the probe runs, kept as one row of
    `<assembly>-<start>-<pid>.nodehost.csv` beside the probe's file (a file that cannot be written is said, never failed on); both
    jobs' probe uploads take `tests/*/TestResults/*.nodehost.csv`. No assertion, wait or bound changed; the home folder's handling
    is as it was (the times are read before the `finally` kills the child and kept after it has exited, so a keep that throws
    cannot skip the kill). `TheNodesUpTimesReadTheStampsItsLogWrites` holds the times to the log's stamp: a heading and an "is up"
    line written through `NodeLogProvider` read back as times between the moments before and after they were logged, so a change
    to the log's stamp fails there, not as empty cells in CI's rows. The clocks: every time is UTC from the same machine's
    clock; the process start comes from the system and the log's last write from the file system, each at its own resolution (here
    the process start read 5 ms before the test's own stamp of the moment before it, and the file's write time 2 ms before the
    line's stamp).
  - (3) The machine beside the tests (`tools/ci-tests.ps1`, the Windows Test step only). Once before the first project, Defender's
    status as the runner reports it: `Get-MpComputerStatus`' `AMServiceEnabled`, `AntivirusEnabled`, `RealTimeProtectionEnabled`,
    `OnAccessProtectionEnabled`, `IoavProtectionEnabled`, `BehaviorMonitorEnabled`, `NISEnabled`, `IsTamperProtected` and
    `AMRunningMode`, and the cloud fields, which are `Get-MpPreference`'s (`DisableRealtimeMonitoring`, `MAPSReporting`,
    `SubmitSamplesConsent`, `CloudBlockLevel`, `CloudExtendedTimeout`), or the words that a command is not there or what it
    answered: a reading, nothing is changed. Then a machine sampler, started before the first project and stopped in a `finally`
    after the last: the script started again as a process of its own (`-Sample <csv> -Parent <pid> -Counters <a|b>`, the step's
    own pwsh), one row a second to `tests/TestResults/machine-<start>.sampler.csv`: `utc`, `available_mb`, `pages_input_per_s`,
    `processor_pct` (`_Total`), `disk_queue` and `disk_sec_per_transfer` (each physical disk as `instance=value;…`),
    `process_pct` and `process_pid` (each process whose counter instance is testhost, dotnet, MsMpEng or PlayMap*, with its `#n`;
    a process's percent is of one processor), `sample_ms` (how long the read took, about 1,000: much more is the sampler itself
    held, and a gap in its rows a stop of the whole machine) and `note` (a read's error words). `Get-Counter`, not `typeperf`: each
    call expands `\Process(*)` afresh, so a test host started after the sampler is read, where typeperf expands a wildcard once at
    its start (recalled, not read or run here); and it is in the image's PowerShell with nothing installed. The counter
    names are the image's English ones. A missing counter is handled before the first read: each counter set is listed
    (`Get-Counter -ListSet`) and a path whose set or counter the runner does not list is left out with a `::warning::`, so one bad
    path cannot make the whole call refuse; a read that still fails writes its words in the row's note and the loop goes on. The
    sampler never fails the step and never holds it open: it is started only after the Defender reading, by process id, as a child
    of the step's own script (never of a `dotnet test`, so no deadline's tree stop, which starts from a `dotnet test`'s id, takes
    it); it is stopped by its own process (`Kill()` without a tree, since it starts none) after the last project, and it ends by
    itself once its parent is gone or after 75 minutes; one that did not start, ended early, could not be stopped within 5 s or
    wrote no row is a `::warning::` line. A counter set the runner lists with no counters in it is
    left out with a `::warning::` too. The sampler's output and errors are pipes of its own, drained and dropped by the step's
    script (it writes nothing on its normal path), never the step's own, so a sampler that outlived its stop cannot hold the step's
    output open. The upload takes `tests/TestResults/*.sampler.csv` with the probe's files; the step's
    `if-no-files-found: error` counts every path together, and the probe's files are there whenever the step ran, so a missing
    sampler file fails nothing. The sampler's loop as first written named its loop variable `$sample`, which PowerShell's case-blind
    names make the `[string] $Sample` parameter, so every row would have been a strict-mode error in its note: read before any run
    and named `$point`, with a comment saying why.
  - (4) NodeLog's failure says what it saw (`tests/PlayMap.Engine.Tests/Host/NodeLogTests.cs`). When the wait gives up, its words
    now carry the provider's `Dropped` count and whether the live file and the `.1` file exist and their lengths (each read where it
    stands; a read that throws says so). The assertion and its 10 s bound are as they were (the words are made only on the failure).
    Shown on this bench with a temporary edit to the test alone (the wait's file name changed so it never matches, then put back
    and the build redone): "line 0 was not moved aside: the log has dropped 0; the live file is not there; '.1' holds 197 bytes".
    What the code does with a roll whose move fails (`src/PlayMap.Engine/Host/NodeLog.cs`, read, not edited): the writer thread
    writes a line (127-128), flushes when the queue is empty (129-130), and when the file is past the roll size (131) closes it
    (133) and calls `Roll()` (135); `Roll()` is `File.Move(Path, Path + ".1", overwrite: true)` (189), and an `IOException` or
    `UnauthorizedAccessException` from it is swallowed and counted in `Dropped` (191-195), though no line was lost (the line is in
    the live file, which stays where it is). The move is tried again only when the next line comes: `Open()` rolls a live file past
    the roll size before appending (173-174), and if that move fails too it appends the new line to the old file (175), which is
    rolled after that write (131-136). With no further line, as in this test, a failed move is never tried again. So
    `Dropped == 1` with the live file holding the heading and line 1 at the give-up is a swallowed move; `Dropped == 0` with the
    move done late, or not yet made, is a slow writer.
  - (5) Small. `tools/ci-tests.ps1 -HangProof` names each dump once (blame writes it in a folder of its own and copies it beside the
    results; the list is `Sort-Object Name -Unique`). `tools/probe-read.py`: the reader, standard-library Python, run as
    `python3 tools/probe-read.py [--threshold MS] [--gap MS] FILE...` with probe files, a project's `.trx` and node host files in any
    order; for each probe file it prints the facts line, the episodes where queued work waited or the probe's wake overshot by the
    threshold or more (500 ms unless said; rows under 3 s apart joined), each with the second probe's columns summed or at their
    most and the tests running in it when a `.trx` is given (a test's start is its `endTime` less its `duration`: the trx's
    `startTime` is not reliable), the gaps where the probe's own thread wrote nothing (with the row after's columns), and a summary
    line; for a node host file, the child's times as gaps from one another. Every `.trx` given is applied to every probe file given,
    so a run names one project's files. It reads the first probe's six-column files and the second's; a torn last line is counted,
    not read. It replaces the scratch reader the readings above were first made with, which skipped one line as the header and
    would read the second probe's files (a facts line, then the header) wrongly. Its output for run 480's Windows Engine host (the probe file
    `PlayMap.Engine.Tests-20261116T233134-7960.latency.csv` with the project's `.trx`), whole:

    ```
    == PlayMap.Engine.Tests-20261116T233134-7960.latency.csv
    episodes (dispatch or wake overshoot >= 500 ms, rows under 3 s apart joined): 9

    23:31:48-23:31:50 (2 s) max dispatch 1873 ms, max wake overshoot 59 ms, pool threads up to 5, queue up to 245
       classes running: Audio.TempoVerbTests x2, Spine.PushTopicTests x1, Facade.StackVerbTests x1, Phone.SteadyProfileTests x1
         long: Facade.StackVerbTests.AStacksLightAndWordsInStateAreItsContextRows Passed 10.1 s (23:31:47.899373-23:31:58.012625)
         long: Phone.SteadyProfileTests.AHuntingCameraWithoutWhiteOrBlackDecodesNinetyPercentOfTheLockedPixelsAndHoldsThePose Passed 9.7 s (23:31:47.830106-23:31:57.559811)
         long: Spine.PushTopicTests.AFakeTopicsLinesReachAWireSessionUntilItIsTurnedOff Passed 3.6 s (23:31:47.869787-23:31:51.430718)
         long: Audio.TempoVerbTests.TheClockFollowsAnUndoneTempo Passed 2.7 s (23:31:47.920121-23:31:50.577818)
         long: Audio.TempoVerbTests.ASetLandsOneLeadAheadAndTwoEnginesReadTheSameBeat Passed 1.6 s (23:31:50.609315-23:31:52.185606)

    23:32:15-23:32:17 (2 s) max dispatch 2383 ms, max wake overshoot 39 ms, pool threads up to 7, queue up to 5
       classes running: Phone.ScanPersistenceTests x1, Facade.StackVerbTests x1, Align.ColourMatchTests x1, Align.AlignTimingTests x1
         long: Phone.ScanPersistenceTests.AScanTakesAViewAfterARestartAndHoldsWhatItHolds Passed 48.2 s (23:31:57.870229-23:32:46.077242)
         long: Align.ColourMatchTests.ARunWithWhiteStagesTheGainsAndAnAutoExposingCameraRefusesColourWhileTheGeometryCompletes Passed 21.7 s (23:32:05.315834-23:32:26.986402)
         long: Align.AlignTimingTests.FourFlatProjectorsAlignInUnderNinetySecondsOfPatterns Passed 20.8 s (23:32:12.477337-23:32:33.255954)
         long: Facade.StackVerbTests.AMemberThatMovesSinceItWasAlignedUnalignsItsStackUntilItIsFittedAgain Passed 13.4 s (23:32:09.799265-23:32:23.193243)

    23:32:30-23:32:34 (4 s) max dispatch 1131 ms, max wake overshoot 35 ms, pool threads up to 7, queue up to 8
       classes running: Shaders.ShaderWorkerTests x4, Phone.ScanPersistenceTests x1, Facade.StackVerbTests x1, Align.ColourMatchTests x1, Align.AlignTimingTests x1
         long: Phone.ScanPersistenceTests.AScanTakesAViewAfterARestartAndHoldsWhatItHolds Passed 48.2 s (23:31:57.870229-23:32:46.077242)
         long: Align.AlignTimingTests.FourFlatProjectorsAlignInUnderNinetySecondsOfPatterns Passed 20.8 s (23:32:12.477337-23:32:33.255954)
         long: Facade.StackVerbTests.AMembersLatticeFromAnotherStackIsNeverTakenAsThisStacksAlignment Passed 12.8 s (23:32:23.194162-23:32:35.960970)
         long: Align.ColourMatchTests.AStackMatchesItsMembersWhites Passed 11.7 s (23:32:27.014208-23:32:38.722501)
         long: Shaders.ShaderWorkerTests.AWorkerWhoseNativesDidNotLoadSaysSoInStateAndEachSourceFailsAtTheFirstStageThatNeedsOne Passed 1.0 s (23:32:33.258713-23:32:34.247860)

    23:32:38-23:32:38 (0 s) max dispatch 793 ms, max wake overshoot 24 ms, pool threads up to 6, queue up to 5
       classes running: Shaders.ShaderWorkerTests x3, Phone.ScanPersistenceTests x1, Align.ColourMatchTests x1, Sync.SyncContextTests x1, Facade.StackVerbTests x1
         long: Phone.ScanPersistenceTests.AScanTakesAViewAfterARestartAndHoldsWhatItHolds Passed 48.2 s (23:31:57.870229-23:32:46.077242)
         long: Align.ColourMatchTests.AStackMatchesItsMembersWhites Passed 11.7 s (23:32:27.014208-23:32:38.722501)
         long: Facade.StackVerbTests.FromABlindDraftTheStackAndItsAlignmentAreStaged Passed 9.1 s (23:32:35.963576-23:32:45.066242)
         long: Shaders.ShaderWorkerTests.ChecksTheirBoundEndsOnAnArmedNodeReadTheHostsWordsAndQuarantineNothing Passed 2.2 s (23:32:39.599539-23:32:41.835655)
         long: Shaders.ShaderWorkerTests.AGoodSourceAnswersValidatedDxilAndItsLayout Passed 1.8 s (23:32:37.844674-23:32:39.598112)

    23:34:15-23:34:17 (2 s) max dispatch 869 ms, max wake overshoot 17 ms, pool threads up to 8, queue up to 34
       classes running: Align.AlignRunTests x3, Align.MeasuredWarpTests x2, Host.OpsHostTests x1, Spine.NodeHostTests x1, Fleet.SettingsWriterTests x1
         long: Align.MeasuredWarpTests.AStackedPairConverges Passed 56.1 s (23:34:16.482541-23:35:12.605539)
         long: Align.AlignRunTests.MissingFilesAreSaidInStateTheContextAndPreflight Passed 55.2 s (23:34:14.906556-23:35:10.076020)
         long: Spine.NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing Passed 54.3 s (23:34:14.449559-23:35:08.749297)
         long: Fleet.SettingsWriterTests.ASyncRoleAnEpochTheLinkAndANewTokenSurviveEachOther Failed 52.4 s (23:34:16.635348-23:35:09.013679)
         long: Align.MeasuredWarpTests.ThreeSideBySideLandTheCanvasGridWithinHalfAPixel Passed 5.3 s (23:34:11.210720-23:34:16.470105)

    23:34:25-23:34:54 (28 s) max dispatch 12659 ms, max wake overshoot 29 ms, pool threads up to 13, queue up to 39
       classes running: Align.MeasuredWarpTests x1, Spine.NodeHostTests x1, Align.AlignRunTests x1, Fleet.SettingsWriterTests x1
         long: Align.MeasuredWarpTests.AStackedPairConverges Passed 56.1 s (23:34:16.482541-23:35:12.605539)
         long: Align.AlignRunTests.MissingFilesAreSaidInStateTheContextAndPreflight Passed 55.2 s (23:34:14.906556-23:35:10.076020)
         long: Spine.NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing Passed 54.3 s (23:34:14.449559-23:35:08.749297)
         long: Fleet.SettingsWriterTests.ASyncRoleAnEpochTheLinkAndANewTokenSurviveEachOther Failed 52.4 s (23:34:16.635348-23:35:09.013679)

    23:35:01-23:35:08 (7 s) max dispatch 7120 ms, max wake overshoot 7261 ms, pool threads up to 16, queue up to 8
       classes running: Spine.NodeHostTests x3, Fleet.SettingsWriterTests x2, Align.MeasuredWarpTests x1, Align.AlignRunTests x1
         long: Align.MeasuredWarpTests.AStackedPairConverges Passed 56.1 s (23:34:16.482541-23:35:12.605539)
         long: Align.AlignRunTests.MissingFilesAreSaidInStateTheContextAndPreflight Passed 55.2 s (23:34:14.906556-23:35:10.076020)
         long: Spine.NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing Passed 54.3 s (23:34:14.449559-23:35:08.749297)
         long: Fleet.SettingsWriterTests.ASyncRoleAnEpochTheLinkAndANewTokenSurviveEachOther Failed 52.4 s (23:34:16.635348-23:35:09.013679)
         long: Fleet.SettingsWriterTests.AFollowSwitchTheFileCannotKeepIsSaidAfterTheRowOfTheLineThatSetIt Passed 0.9 s (23:35:09.005403-23:35:09.926024)

    23:36:04-23:36:09 (5 s) max dispatch 930 ms, max wake overshoot 15 ms, pool threads up to 9, queue up to 13
       classes running: Show.ShowModeTests x7, Optimise.OptimiseWorkerEndTests x6, Fleet.FleetPinFileTests x2, Align.AlignScoreTests x2, Rendering.FactsSignalTests x1, Align.AlignLedgerRoundTripTests x1, Fleet.RouteTests x1
         long: Rendering.FactsSignalTests.RaisingFromTheRenderThreadAllocatesNothingAndEveryRaiseIsHeard Passed 16.0 s (23:35:54.815186-23:36:10.767175)
         long: Fleet.RouteTests.RouteTestReadsTheInputAndFailoverSwitchesItObserved Passed 5.6 s (23:36:09.971610-23:36:15.593197)
         long: Align.AlignScoreTests.AStackMemberThatDriftsTripsTheStackTerm Passed 3.9 s (23:36:05.753360-23:36:09.669837)
         long: Align.AlignLedgerRoundTripTests.AcceptThenTheLedgersFallbackThenRecallComesBackExactly Passed 3.7 s (23:36:03.322428-23:36:07.041864)
         long: Align.AlignScoreTests.ACleanRunCarriesNoPenaltyAndItsVerifyPassSeesTheSeams Passed 2.9 s (23:36:02.838097-23:36:05.751629)

    23:37:15-23:37:18 (3 s) max dispatch 3056 ms, max wake overshoot 27 ms, pool threads up to 10, queue up to 3
       classes running: Machine.RenderThreadClaimTests x2
         long: Machine.RenderThreadClaimTests.ThePacersTimerIsMadeAndDisposedOnTheRenderThread Passed 6.4 s (23:37:11.728106-23:37:18.119356)
         long: Machine.RenderThreadClaimTests.TheRenderThreadClaimsItsRoleThroughTheComposedPlatformAndStateShowsIt Passed 1.5 s (23:37:18.120308-23:37:19.622728)

    gaps (rows more than 500 ms apart: the probe's own thread wrote nothing): 2
      23:34:18.066715 for 7.75 s; the row after: wake overshoot 29 ms, dispatch 7909 ms
      23:34:54.171883 for 7.27 s; the row after: wake overshoot 7261 ms, dispatch 7120 ms

    PlayMap.Engine.Tests-20261116T233134-7960.latency.csv: rows 9433 over 583 s; wake overshoot p50 5.80 p99 32.64 max 7260.8 ms; dispatch p50 0.08 p99 6441.0 max 12658.7 ms; pool threads max 16, queue max 44042; episodes 9 (53 s); gaps 2; first probe's columns
    ```

- Tests: `SchedulingProbeTests` (Core) follow: on, the first line is the facts (the processor count, the pool's four bounds and the
  process id each equal to this host's own), the second the columns, whose first six are the first probe's in order, eighteen in
  all; every row has eighteen cells parsed invariantly; times rise; both overshoots finite and above minus the wait; the counts and
  times since the row before never below 0; the gen2 count never falls; the working set above 0; the beat stamped between at least
  one pair of rows. `NodeHostTests.TheNodesUpTimesReadTheStampsItsLogWrites` (Engine, new) holds the node host's times to the log's
  own stamp (above). The validate, on the 10.0.404 SDK with the variables of `tools/setup-dev.sh start` (the display,
  `PLAYMAP_FFMPEG_DIR`, `PLAYMAP_DXC_DIR`, the test audio), after the review's items: the build whole, no warning, no error (its
  analysis reported nothing in any file; a first build made without `PLAYMAP_DXC_DIR` left `libdxcompiler.so` from beside the
  worker, so twelve `Render.D3D12` tests failed saying so, and the build made again with it set, as the loop says, put it there).
  With the probe off: Core whole, 1,671 passed, no file written. With it on: Core whole, 1,671 passed, its host's file 1,805 rows
  over 89 s (overshoot p50 0.08 ms, p99 3.7 ms; dispatch p99 3.9 s, at most 4.6 s, in three episodes of Core's own busy pool; GC
  paused 534 ms in all; the beat's longest gap 109 ms; the process reads at most 0.4 ms; no gap in the rows); the Engine classes
  that fence allocations, threads or handles with `NodeHostTests` and `NodeLogTests` (`AirAudioTests`, `AlignHostTests`,
  `ArtNetInTests`, `CursorTests`, `DeviceLockHostTests`, `FactsSignalTests`, `FxHostTests`, `HostNetworkTests`, `OmtLoopbackTests`,
  `RenderHostLockTests`, `RenderHostTests`: 66 passed), whose node host row read: the process started 0.013 s before the test's own
  stamp of the moment before it, its log began 0.121 s after, "is up" stamped 1.724 s after the process started, the file's last
  write 0.002 s after the line's stamp, the test saw it 0.005 s after, 84 reads at most 28.4 ms apart, the longest 2.9 ms (the same
  words in the test's output in the `.trx`); and, the file having changed shape, every other project whole once: App (259),
  Assistant (102), Devices (112), Media (236, 4 skipped), Render (419, 1 skipped), Render.D3D12 (41, 1 skipped), Supervisor (95, 33
  skipped), Vision (61) and Platform.Windows (88, 8 skipped), green; Net 330 passed, 1 skipped, and its three Chromium page tests
  (`PageTests.InChromium…`) failed before any PlayMap code ran (`chromium.launch` at `tests/e2e/phonescan/page.mjs:12`), as
  fix-desk-unconfirmed's entry records, not counted green. Every probe file those hosts wrote (14) was read by
  `tools/probe-read.py`: each parsed whole at eighteen cells, no torn row, no gap; `process_read_ms` at most 1.2 ms in any. The
  reader's output for run 480's Windows Engine host, run again after its change, is the block above line for line. No allocation
  per row, read on the probe as committed: a scratch console outside the tree (the probe's file compiled into it, `dotnet run -c
  Release`, removed) read `GC.GetTotalAllocatedBytes(precise: true)` at rows 20, 80 and 240: 76,704, 77,704 and 77,704 bytes, so
  1,000 bytes once between rows 20 and 80 and none over the next 160 rows (the first batch read the same 1,000 bytes once). The workflow parsed as YAML
  (python3), both upload steps' paths read back. There is no PowerShell and no actionlint on this bench: the `tools/ci-tests.ps1`
  change was read line by line twice, not run (the reading found the `$sample` name above); the push's own CI run is its proof.
- Files: `tests/Shared/SchedulingProbe.cs`; `tests/PlayMap.Core.Tests/Threading/SchedulingProbeTests.cs`;
  `tests/PlayMap.Engine.Tests/Spine/NodeHostTests.cs` and `NodeExe.cs`; `tests/PlayMap.Engine.Tests/Host/NodeLogTests.cs`;
  `tools/ci-tests.ps1`; `tools/probe-read.py` (new); `.github/workflows/build.yml` (the two probe uploads' paths, the Test step's
  and the dump setting's comments); `README.md` (Build: the hang guard's proof read, what the probe, the node host test and the
  sampler record, the reader, measurements never gates); `docs/ROADMAP.md` (the CI line: the dump setting proved and kept, the
  measurements named); this entry. No file under `src/`, no csproj.
- Open:
  - The owner's calls, each recommended no until a reading names the cause, none taken here: a dump taken when a stall is seen
    (when the probe's pending dispatch passes some seconds, one dump per host, read with `clrstack -all`: it would name each pool
    worker's frame, and it pauses the host for seconds, so it can turn a near miss into a failure); any pool minimum
    (`ThreadPoolMinThreads`, `DOTNET_ThreadPool_ForceMinWorkerThreads`, `SetMinThreads`) or parallelism cap (xUnit's
    `maxParallelThreads`) in test hosts, which would stop CI finding pool blocking a 4-core show laptop would meet; the runner's
    size (a billed larger Windows runner) or image; Defender's settings on the runner (an exclusion or any change: the reading
    above changes nothing); and NodeLog's roll on Windows: a replace with POSIX semantics as `DurableFile` makes, a failed roll
    tried again without waiting for a line, and whether a failed roll stays counted in `Dropped` (documented as lines refused)
    or in a count of its own. These are product behaviour under `src/`, as are the three other plain replaces the check names:
    `src/PlayMap.Supervisor/Status/SupervisorLog.cs` 20 (`File.Move(path, path + ".1", overwrite: true)`, the supervisor log's
    roll), `src/PlayMap.Net/Media/MediaTransfer.cs` 488 (`File.Move(temp, mapPath, overwrite: true)`) and
    `src/PlayMap.Net/Phone/PhoneKeys.cs` 128 (`File.Move(_path, _path + ".unreadable", overwrite: true)`).
  - NodeLog's deterministic Windows test, not added (it cannot run on this bench, and what it asserts depends on the call above).
    Its design: a `[Fact]` in the Windows category in `NodeLogTests`, a log with `rollBytes: 1`, the `.1` file made first and held
    open by the test without `FileShare.Delete` (so `MoveFileEx` with replace fails with a sharing violation), one line logged, and
    a wait until the writer has taken it (the live file holds the heading and the line); then, as the code is today: `Dropped == 1`,
    the live file holds both lines, `.1` unchanged; the handle released and a second line logged: `.1` holds the heading and the
    first line, the live file was rolled again after the second line's write, so `.1` ends holding the heading and the second line
    and the first line's generation is gone (one generation kept). What the product decision changes: a retry without a line would
    make the roll land with the handle's release; a count of its own would leave `Dropped` at 0.
  - What the next Windows runs are read for, with `tools/probe-read.py` on the Engine host's file and `.trx`, the node host row and
    the sampler's rows over the same seconds: whether the child's "is up" stamp is seconds after its process start (the host saw
    it late: the stall is in the test host) or about a minute after (the child came up late: the machine or the child's cold
    start); in the stall, flat `pool_completed` with spare processor time (blocked workers) or rising completions with the probe's
    item stuck (busy local queues or parking); a `gc_pause_ms` as long as a gap (the collector); the beat's gap as long as the
    probe's (the whole process stood still: paging, the disk or the host) or the beat stamping on (one thread held); and from the
    sampler, pages input, the disks' queues and seconds per transfer, available memory and MsMpEng's processor time across the
    window, and whether the sampler's own rows gap too (the whole machine stopped).
  - The Linux job has no sampler (not asked: Linux has shown no episode); its suites' step still has no deadline per project
    (fix-ci-windows-bounds' open line).
  - The sampler's cost on the 4-vCPU runner is not measured (one `Get-Counter` call a second over every process instance);
    `sample_ms` and the probe's columns in the same seconds will show it.
  - What the probe's beat reads on Linux, where the runtime is not read to apply a thread's priority: a stamp at normal priority.
  - The probe's Windows branch is not measured for allocation here: `Environment.WorkingSet` (Linux reads `/proc/self/statm`
    instead) and `Environment.CpuUsage` on Windows are recalled to read the process's counters into structs, allocating nothing;
    the allocation fences count the measuring thread's own bytes (fix-ci-windows-bounds' entry), so another thread's could not
    reach them either way.

## Integrator notes from the round-2 fix batch (fix-scan-cue-words)

- Done: STATE's scan block names a camera's wait only while that wait is in force (the owner's second answer of 2026-11-16,
  "PlayMap's Windows job and what it showed", item 4, in Stagewatch's `docs/ecosystem/owner-answers.md`: the batch
  fix-scan-cue-words, a product line; the defect read in the check of CI run 479's re-run, its "productOrTest" and "cause"). No
  word of an instruction changed, no stage added (`waiting` is the stage the camera's words always had), no verb, no STATE field.
  - What the code showed at dd4d82f5, every point where a cue's wait ends:
    - Only the Folder camera speaks into the view. `FolderCamera.Say` was wired to `track.Step("running", "waiting", words)`
      (`ScanRunner.cs` 827), which overwrote the scan's step and stayed until the next Step or Pattern. A phone says nothing into
      the view (its cue reaches the phone; `PhoneCamera` has no `Say`), so no other camera kind has a "then …" cue; the runner's
      own steps (`preparing`, `locating`, `checking`, …) name work, not a wait.
    - The cue's order (`FolderCamera.CueAsync`): `Cued` (190), then `_next` set under the camera's gate (198), then the words (200),
      then the wait (201); SCAN NEXT (`TakeNow`) clears `_next` and ends the wait, after which the camera settles (202), lists the
      folder and reads the picture (223).
    - Stale points, each a view saying "…, then SCAN NEXT" while nothing waits for SCAN NEXT (a press then is refused "the folder
      camera is not waiting for a picture yet …"):
      1. after each locate frame's SCAN NEXT, through the settle and the read, until the next locate Step (`CuedCapture.cs` 204);
      2. after the last locate frame: the tag decode (224, a `Compute` hop), the notes, `SetSitesAsync` (226), the first pattern
         shown and cued (`AskAsync`), until `track.Pattern` after its picture (250) — the batch's point;
      3. after each pattern's SCAN NEXT, through the settle and the read, until `track.Pattern`;
      4. a re-shoot: "no new picture in … — shoot it, then SCAN NEXT" was said with `_next` already cleared, before the camera waited
         again (an instruction shown before its wait); the refusals "… could not be read …: re-shoot …" and "photo N shows pattern
         M: re-shoot" were said while nothing waited and were overwritten at once by the cue's own words;
      5. the verify stage: after a re-asked pattern's picture (285) the words stood through `PictureOrNullAsync` (266), the tag
         read and the next re-ask's show, whose cue says the same words before its camera waits;
      6. the closing check (293): its words stood through the read and the move check, and `track.Pairing` (838) published them
         again after the projector's capture had ended; they went only with the next projector's or the decode's Step;
      7. a wait given up (`Patience`, `AskAsync` returning null and asking again): the words stood through the ask again's show,
         and `_next` was never cleared, so a SCAN NEXT after the wait was given up answered "taken: the newest picture in the folder
         is the pattern's on the glass" while it took nothing (an attempt reported as done);
      8. a cancelled scan: the words stood (and `_next` stayed set, so SCAN NEXT answered "taken") until `track.Ended` (325), after
         the runner let the outputs go (861);
      9. a failed scan (a picture of the wrong size, a moved camera): the words stood until `track.Ended`.
  - The mend:
    - `ScanRunner.Track` keeps the camera's words apart from the step (`_instruction`): a view shows them, as stage `waiting`,
      only while they stand, and the step the scan is at otherwise. `Instruct(words, waiting)` sets them only if the camera waits
      at that moment (read under the track's gate); `Take(take)` ends a hand-released wait and clears the words in one step,
      published before SCAN NEXT's reply; `Waited()` clears them as `AskAsync`'s wait ends (its `finally`, every exit: picture,
      patience, SCAN CANCEL, a failure); every Step, Pattern and ending clears them too. The form chosen is the step put back, not
      a new sentence: the tree's own words for the stage the scan is in ("Left: finding the tag places (14 of 14)", "Left:
      checking each picture's tag", the last pattern seen), so no word is made and none of the wire's vocabulary moves.
    - `TakeByHand` (`CuedCapture.cs`) goes through `Track.Take` while a scan's camera is cued; `_cueTrack` is set and cleared with
      `_cuedCamera`.
    - The runner shows a run's views in the order they were made (`Track` numbers each view under its gate; `ScanRunner.Publish`
      drops one older than the last shown): SCAN NEXT's thread and the scan's now both publish, and a view made before the take
      is never shown over the view the take made.
    - `FolderCamera.Waiting` (internal): a manual camera waits from `_next` set to SCAN NEXT or the wait given up; a camera taking
      each new file is waiting whenever it speaks (it speaks only inside a cue). A wait given up clears `_next`, so SCAN NEXT after
      it is refused with the words it always had. A manual camera's refusal is said once it waits for the picture that answers it,
      in place of the cue's own words (it no longer flashes and is overwritten); a new-file camera says it as before.
    - Nothing is shown before its camera waits: `Cued` (the tethering tool's trigger) runs before `_next`, and the words pass
      `Instruct`'s check only once `_next` is set; a SCAN NEXT that lands between `_next` and the words takes the picture and the
      words are never shown.
    - The words leave STATE before SCAN NEXT's reply, not atomically with the camera's take: `TakeNow` ends the wait under the
      track's gate and the cleared view is placed in `_view` once that gate is released, so a STATE read between the two can see the
      words for the length of one view build (and a second SCAN NEXT then is refused). No view is stale after the reply.
  - Followed down the chains: STATE's scan block reads the runner's view (`stage`, `message`), no field added; no STATE fixture,
    Companion fixture, context or MCP fixture carries a camera's words (searched: only `FolderCamera.cs`, its tests, this file and
    `docs/wire/multiscan.md` hold "then SCAN NEXT"); the Companion module's scan colours read `state`, not `stage`, and the
    INDEX "Next picture" key's `scan.waiting` feedback path is untouched; the desk draws the message as text and keys on no
    camera word; the journal's rows are the SCAN NEXT replies, unchanged. Papers: `docs/WIRE.md` (the stage list as the code has
    it, `waiting` only while a Folder camera waits), `docs/wire/multiscan.md` (SCAN NEXT's row), `docs/PHONESCAN.md` (the Folder
    camera). `docs/MAPPING.md` quotes no scan message.
- Tests: `tests/PlayMap.Engine.Tests/Phone/FolderCameraWordsTests.cs`, five tests on a manual Folder camera whose pictures are
  the simulator's, read by the test's own reader (no FFmpeg), every view the runner publishes kept in the order its `Progressed`
  handler ran, and the view read on the test's thread while the scan's thread is held at the point (in `Cued`, in the camera's
  read, in the display's release), never by timing. The take's view is placed on SCAN NEXT's thread, not the held one, so each
  held sample is read once every SCAN NEXT pressed so far has had its reply (the view comes before the reply), and a person at the
  camera presses only once its cue's words are kept, so the take's view is kept after them; the tests compare no two views kept
  in an order nothing else fixes. At each held point the view and STATE's scan block say the step, and SCAN NEXT is refused
  "the folder camera is not waiting for a picture yet — SCAN NEXT once the pattern is up and shot":
  - after a locate frame's picture (point 1), after the last locate frame with the first pattern cued (point 2), and every view
    published between the last locate frame's words and the first pattern's says neither a wait nor the stage `waiting`;
  - the check's re-ask of a photo with no tag and the closing check, each at its cue and at its read (points 3, 5, 6), and no view
    after the closing check's words names a wait;
  - a refusal's words stand while the camera waits for the picture that answers them: SCAN NEXT pressed in the very publication
    that says "no new picture in … — shoot it, then SCAN NEXT" or "photo 17 shows pattern 16: re-shoot" is taken (point 4);
  - a wait given up on the scan's clock (11 minutes on a manual clock) and then SCAN CANCEL: the step at the ask again, and the
    step as the outputs are let go (points 7, 8);
  - a scan that fails on a picture's size: the step as the outputs are let go (point 9). It proves the step at the release after
    a taken picture (the take already cleared the words before the picture was read), not a failure while words stand: the
    failure path's clearing is fenced by no test of its own (`Waited()` in `AskAsync`'s `finally` is, through the patience and
    SCAN CANCEL legs above).
  - At the check's re-ask cue the view says `checking` without the mend too (nothing has waited since that step); that test
    fails without the mend through its read holds.
  Without the mend (the three `src/` files put back, rebuilt) all five fail; with it, five runs of the class and
  `FolderCameraTests` in a row, 11 passed each. `FolderCameraTests` (the fix-foldercamera-cue-words mend) passes unchanged on both
  builds. With the samples ordered on the replies (the review's fold-in), the three `src/` files put back again and the Engine
  tests rebuilt: all five fail, each with the stale words where the step was expected (or, the refusal test, "found no camera
  waiting"). `PhoneScanKit.GlassDisplay` gains `Releasing` (called as the scan lets the outputs go).
  - `PhoneScanKit.FakePhone` started its receive loop and its pinger with `Task.Run(…, _stop.Token)`: a task the pool had not
    started when `DisposeAsync` cancelled `_stop` was cancelled without running its body, whose own catch ends it on the stop, and
    the dispose's `await _pinger` threw `TaskCanceledException` (`PhoneVerbTests.IndexListsEachPhoneCameraWithTheKeysThatDriveIt`,
    597 ms, failed once in the validate with exactly that at the dispose, on a machine another tree was building on). Both now
    start with no token, so each body always runs and ends itself on the stop. Cause read from the code and the exception; not
    reproduced on demand.
  - Validated after the fold-in, on the 10.0.404 SDK: the build, no warning, no error; Core, 1671 passed; Engine in four parts
    naming every test once (Phone, Facade, Wall, Align: 225 passed, 2 skipped, the browser `PhoneScanE2ETests`, after the
    `FakePhone` mend above; Fleet, Spine, Host, Show, Sync, Rendering: 504 passed, 4 skipped, the Windows `SupervisorStopTests`;
    the other folders: 485 passed; the root namespace: 141 passed on its rerun, its first run failing only
    `StagewatchSinkTests.OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk`'s 403 case, `Actual: ""` at line 708,
    the product defect fix-small-test-items' entry reads and puts to the owner, the test left as it is); Net, 330 passed and 1
    skipped, its three Chromium page tests failing before any PlayMap code runs (`chromium` undefined at
    `tests/e2e/phonescan/page.mjs:12`), as fix-desk-unconfirmed's entry records, not counted green. No desk file moved, so App
    was not run.
- Files: `src/PlayMap.Engine/Scanning/CuedCapture.cs`, `src/PlayMap.Engine/Scanning/FolderCamera.cs` (the camera's wait and where
  its refusal is said), `src/PlayMap.Engine/Scanning/ScanRunner.cs` (where the words are published and the views' order),
  `tests/PlayMap.Engine.Tests/Phone/FolderCameraWordsTests.cs`, `tests/PlayMap.Engine.Tests/Phone/PhoneScanKit.cs` (the display's
  `Releasing`; `FakePhone`'s two tasks started with no token),
  `docs/WIRE.md`, `docs/wire/multiscan.md`, `docs/PHONESCAN.md`, this entry.
- Open:
  - `FolderCameraTests.AManualFolderTakesTheNewestPictureOnScanNext`'s comment (its lines 165-167) still says the words of the cue
    before stand while this cue's pattern goes up; the batch leaves that test unchanged, so the comment waits for the next batch
    that touches the file. fix-foldercamera-cue-words' Open line on a retake carrying the cue before's words is answered by this
    mend (the words go as each wait ends; a retake's person waits for words said once its camera waits).
  - `ScanRunner.Publish` raises `FactsChanged` and `Progressed` outside the runner's gate, so two publishers' handlers can still run
    in either order; `_view` and STATE are ordered, a `Progressed` handler is not. No reader in the tree depends on the order of
    two handlers (the words tests order their samples on SCAN NEXT's replies instead); not measured.
  - Not fenced: the runner's order of a run's views (`Track` numbering each view, `ScanRunner.Publish` dropping one made before
    the last shown: removing the `built <= from.Placed` check leaves the five tests green) and `Instruct`'s waiting check (a SCAN
    NEXT landing between `_next` set and the words said). The design for each: a deterministic interleave on the scan's thread —
    hold the take's thread between the track's gate and `runner.Publish` (a hook in `Track.Take`) while the scan publishes a later
    view, then let the take publish and assert `_view` is the later one; and hold in `Cued`, release, and press SCAN NEXT from the
    first view after `_next` is set before the words are said (a hook between `_next` and `Say`). Each needs a seam in
    `ScanRunner.Track` or `FolderCamera` the batch did not add.
  - For the owner: a manual camera's refusal now stands as its words for the whole re-wait ("photo 17 shows pattern 16: re-shoot",
    "<file> could not be read (…): re-shoot pattern N"), in place of the cue's own "<camera>: shoot pattern N, then SCAN NEXT",
    where before it flashed and was overwritten at once. Two of the three refusals do not name SCAN NEXT; the stage `waiting` is
    what marks a press as welcome (`docs/wire/multiscan.md`'s SCAN NEXT row says so). A reader keyed on "then SCAN NEXT" as the go
    misses these waits. The other form, the smaller change to what an operator sees: in manual mode drop the refusal (`Instruct`
    already drops words said while nothing waits) and let the cue's own words stand at the re-wait, the reason then said nowhere.
    The owner picks.

## Integrator notes from the round-2 fix batch (fix-sink-refusal-words)

- Done: the approval desk sink keeps an offer's refusal apart from its pull's own problem (the owner's answers of 2026-11-17,
  "Three calls after PlayMap's batches", item 1, in Stagewatch's `docs/ecosystem/owner-answers.md`: "Mend it", the batch
  fix-sink-refusal-words, a product line; the design is fix-small-test-items' entry, item (c) and its first Open line, with the
  owner's choice that a pull the desk answers does not clear an offer's refusal). No verb, no STATE field, no journal row's shape.
  - What the code showed at 158d0b32 (`src/PlayMap.Engine/Assistant/StagewatchProposalSink.cs`), as that entry read it:
    - `Problem` was an auto-property (108) written with no lock; the sink's `_gate` guarded only `_ran` and `_loop`.
    - Its writers: the offer (`OfferAsync`, on the thread that continues it after the desk's answer, `ConfigureAwait(false)`): a 4xx
      set "<desk> did not take apN: <status> <error>" (158) and journalled it (159, reading `Problem` back); an offer the desk took
      set "" (173). The pull (`PollOnceAsync`, from `LoopAsync` on a pool worker, started by `Start` with `Task.Run` (114), which
      `AssistantService.UseApprovalDeskAsync` calls (153), then every `PollEvery`): "" at the end of every pull that did not throw
      (201), whether or not it asked the desk anything (`ReadOwnAsync` returned at once with nothing of this node's forwarded,
      263-265, and a refused proposal stays Pending, never Forwarded); "<desk> could not be read: …" on a request's failure (205);
      "<desk> would not hand over this node's approvals: <status>" on a refused collect (215), which the same pull's end cleared at
      201; and "<desk> is no longer read: …" when the pull faulted and ended (334, journalled at 336 reading `Problem` back).
    - Its readers: none under `src/` (searched: `Problem` of the sink, `ApprovalDesk`, `UseApprovalDeskAsync`); `AssistantService.ApprovalDesk`
      (113) is read only by tests; and no host switches the sink on (the one call of `UseApprovalDeskAsync` under `src/` is
      `AssistantService.DisposeAsync`'s, with null, 273). The tests' readers: `StagewatchSinkTests` only (the pull cut at its
      deadline, the theory's 403 case and the five 5xx and 201 cases, the refusal as the stop is taken, the pull that faults).
      `PollOnceAsync` has no caller outside the sink.
    So, as that entry said: within one `PollEvery` after a refusal a reader saw "" while the proposal stood Pending on the node's
    list and the journal said the desk did not take it; the theory's 403 case read it so now and then.
  - The mend (`StagewatchProposalSink.cs`):
    - Two fields under the sink's `_gate`: `_offerProblem`, set by a refused offer (a 4xx, as before, 179) and cleared only when the
      desk takes an offer (195); `_pullProblem`, set by the pull's failures and cleared only by a pull that asked the desk and had
      its answer (`SayPull`, 240). `Problem` (120) reads both under the gate: the pull's while one stands, else the offer's.
    - `PollOnceAsync` notes whether it asked the desk (a collect asks every pull when `CollectApproved`; `ReadOwnAsync` now answers
      whether it asked, false when nothing of this node's is forwarded) and changes the pull's problem only then (232). A pull that
      asks nothing changes neither; a pull the desk answers clears only the pull's own.
    - A refused collect is the pull's failure: `CollectAsync` answers its words, which stand until a later pull has its approvals
      handed over (before, the same pull's end cleared them at once). Its words are unchanged.
    - The journal's two rows (the refusal, the faulted pull) take the words from a local, not by reading `Problem` back, so each
      row is the words it journals whatever the other field holds. Their text is as before.
    - Nothing new per poll: two lock entries on the sink's `Lock` and two locals in the pull's state machine; `ReadOwnAsync`
      answers false synchronously from the runtime's cached `Task<bool>` when nothing of this node's is forwarded (the one call that
      can ask nothing), and `CollectAsync`, called only when `CollectApproved` is set and then always asking the desk, returns its
      `Task<string?>` from the box its async run already had. No wait added; the sink's `Task.Run` count (`ComputeTests`) is
      unchanged.
    - `Problem`'s summary, the two fields' and `PollOnceAsync`'s state the invariant as it now is; `Problem`'s names each of the
      pull's failures, the pull that faulted and ended (`LoopAsync`, "<desk> is no longer read: …", 374) among them, which stands
      for the sink's life since no pull follows it.
  - Followed down the chains: `Problem` reaches no reader under `src/` (above), so no STATE fixture, context, MCP, desk or menu
    words move; `AssistantService.ApprovalDesk` is unchanged. Papers: none says when the approval desk's problem clears (searched
    `docs/`, `README.md`: the desk's papers, `docs/SHOWBUS-NODE.md`, `docs/WIRE.md`, `docs/UX.md`, `docs/ROADMAP.md`, quote no
    `Problem` and name no clearing), so only this file moves.
- Tests (`tests/PlayMap.Engine.Tests/StagewatchSinkTests.cs`): the theory `OnlyARefusalIsSaidAsNotTakenAndAnAnswerWithoutAnIdMayBeOnTheDesk`
  is unchanged byte for byte; its 403 case is now deterministic, its loop's pulls asking nothing (nothing to collect, nothing
  forwarded). `AnsweringDesk` keeps its constructor and its answers to the theory, and lets a test change the offers' answer
  (`AnswerOffers`), refuse the pulls with a status (`RefusePulls`), fail them before any answer (`FailPulls`) or answer them again
  (`AnswerPulls`), and counts the pulls' requests (`Pulls`). Three new tests drive a sink that is never started (`SinkOn`: its own
  list, the engine as its endpoint, the class's `ManualTime` never moved, its journal words kept), each pull made by the test with
  `PollOnceAsync`, so no pull of the sink's own loop runs beside them; no sleep, no wall-time wait:
  - `APullThatAsksTheDeskNothingLeavesAnOffersRefusalStanding`: a 403 offer, then five pulls that ask the desk nothing (`Pulls` 0);
    the refusal is `Problem` after each, the proposal Pending, the journal's one row the refusal.
  - `APullTheDeskAnswersLeavesAnOffersRefusalStandingAndAnOfferTheDeskTakesClearsIt`: three pulls the desk answers (one collect
    each) leave the refusal; an offer the desk takes (201, `p7`) clears it; a pull then collects and reads `p7` back (`Pulls` 5)
    and says nothing; the refused proposal stays Pending.
  - `APullsOwnFailureIsSaidWhileItStandsAndItsRecoverySaysTheOffersRefusalAgain`: pulls that fail ("could not be read: the desk is
    down") are said over the refusal, twice, and the answered pull after them says the refusal again; so does a collect refused
    503 ("would not hand over this node's approvals: 503", twice) and its recovery; with an offer taken, a failure and its recovery
    leave "". The journal holds the refusal once.
  - Shown to fail without the mend, in a scratch copy of the tree under tmpfs (outside it, removed), the product file put back to
    158d0b32's and the Engine tests built there: the three new tests failed, each at its first pull after the refusal —
    `Expected: Tuple (1, "Stagewatch at 127.0.0.1:9 did not take ap1: 403 no"···) Actual: Tuple (1, "")`, `Expected: Tuple (1, 1,
    "Stagewatch at 127.0.0.1:9 did not take ap1: 403 no"···) Actual: Tuple (1, 1, "")`, and, the failure test at its first
    recovery, `Expected: "Stagewatch at 127.0.0.1:9 did not take ap"··· Actual: ""`; the other 16 passed. With the mend but a
    refused collect cleared by its own pull (the pull's words set to "" whatever the collect said), only the failure test failed, at
    the refused collect: `Expected: ···"would not hand over t"··· Actual: ···"did not take ap1: 403"···`.
  - The 200 ms variant fix-small-test-items ran (the theory with `await Task.Delay(200)` before its read of the journal and of
    `Problem`), in the scratch copy: against the mend, 30 runs of the theory, each of its six cases green 30 times; against the
    product file put back, three runs of three, the 403 case `Actual: ""` at its read, the other five green.
  - In the tree: the class (19 tests) ten runs in a row, green, 13 to 14 s a run; the build whole on the 10.0.404 SDK
    (`PLAYMAP_DXC_DIR` set), no warning, no error; its analysis reported nothing in any file. The whole Engine suite green in five
    parts that name its tests once (Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 209 and 2 skipped; Rendering to
    Wall, 499 and 4 skipped; the root namespace, 170), Xvfb, FFmpeg and DXC set as `tools/setup-dev.sh start` prints them. Net
    and Core reference nothing that moved (Net's projects reference Core only) and were not run by this stage.
  - After the review's fold-in (papers and comments only: `Problem`'s summary names the pull that faulted and ended; this entry's
    line numbers, its note on what is allocated per poll, and an Open line), the build whole on 10.0.404, no warning, no error;
    the class (19 tests) ten runs in a row, green, 13 s a run; the whole Engine suite green in five parts that name its 1364 tests
    once (Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 209 and 2 skipped; Rendering to Wall, 525 and 4
    skipped; the root namespace, 144); the Net suite whole, 330 passed, 1 skipped, and its three Chromium page tests failed before
    any PlayMap code ran (`chromium.launch` on an undefined browser in `tests/e2e/phonescan/page.mjs`, as fix-desk-unconfirmed's
    entry records), not counted green. Core: nothing in it moved, not run.
- Files: `src/PlayMap.Engine/Assistant/StagewatchProposalSink.cs`, `tests/PlayMap.Engine.Tests/StagewatchSinkTests.cs`, this entry and
  the taken marks in fix-proposal-sink-deadline's, fix-peerlink-core's and fix-small-test-items' Open lists. No paper outside this
  file, no csproj, no other `src/` file.
- Open:
  - A read-own answered with a status that is not success (`ReadOwnAsync`, `api/proposals?from=`) is still said by nobody, as before:
    it counts as a pull that had its answer and clears the pull's problem. Saying it as the pull's failure (its own words, as the
    refused collect has) would give the node words the wire has not had; not this batch's, and no reader shows `Problem` yet.
  - A pull's problem left by a pull that asked the desk stands through later pulls that ask nothing (with `CollectApproved` off and
    nothing forwarded any more); no test holds that case on its own (it needs a forwarded proposal completed between two pulls).
  - An offer's refusal outlives its proposal: a refused proposal stays Pending (`ProposalQueue.OfferAsync`, `Proposals.cs` 178-179),
    and when it then ends by another path (a person approves or rejects it on the node's list, `ExpireStale` marks it Expired,
    `Proposals.cs` 291-301), `Problem` still reads "<desk> did not take apN: …" until the desk takes some later offer, or for the
    sink's life if none is. And two offers in flight at once (`ProposalQueue.EnqueueAsync`, `Proposals.cs` 141, from two sessions)
    settle the offer's words by the order their answers arrive, not the order the desk decided them: a refusal answered after a take
    stands though the desk's last decision was the take. Both follow the owner's rule (cleared only when the desk takes an offer)
    and show nowhere today, `Problem` having no reader. When a reader shows it, the owner decides whether the refused proposal's own
    end clears its refusal (the design: the offer's words carry the proposal's id, and `ProposalQueue`'s end of that proposal clears
    them under the gate) and whether the words follow the desk's last decision rather than the last answer to arrive.
  - `Problem` still reaches no reader: when a host switches the sink on (round 2's decision 7, `docs/round2/PLAN.md` §9) and a reader
    (STATE, the desk, the context, the assistant's facts) shows it, that reader's fixture and words follow the rule above.

## Integrator notes from the round-2 fix batch (fix-ci-nodehost-measure)

- Done: measurement only, test-only and CI-only, no file under `src/`, no assertion, wait, bound or kill of any test changed, no
  governor (the orchestrator's batch on the owner's standing answer, "no governor follows without a reading", and the adversarial
  check's mends 1 and 2 on runs 487 and 488; the owner's second answer of 2026-11-16, "PlayMap's Windows job and what it showed", in
  Stagewatch's `docs/ecosystem/owner-answers.md`, did not name this batch, so its leave is the list the orchestrator gave:
  `tests/PlayMap.Engine.Tests/Spine/NodeHostTests.cs` and `NodeExe.cs`, `tools/ci-tests.ps1`, `.github/workflows/build.yml`,
  `tools/probe-read.py` only if a node host column it prints moved (none did: it reads the row by column name, and every new column
  is at the row's end, so it was not edited), README's Build section and this entry; nothing outside it was edited).
  - What runs 487 and 488 showed (kept here because the files they were read from do not last). Run 487 (dispatched on 158d0b32,
    2026-11-17 13:09Z; Windows red at `NodeCredentialStoreTests.AnOlderSettingsFilesStagewatchKeyMovesIntoTheStoreOnceAndTheLinkStillCarriesIt`,
    14.2 s): `NodeHostTests`' child engine was up 3.18 s after its process start (13:18:57.944) and seen 21 ms later; then the child
    (`dotnet[5844]` in the machine sampler) read 377 % of one processor (about all four of the runner's) over a sample that took
    8,749 ms where one takes about 1,000, while the Engine test host read 13 %; the probe's own thread wrote no row for 7.96 s from
    13:18:57.99, and from 13:19:05.96 to 13:19:11.92 every one of its rows read zero processor time and zero completed pool items for
    the test host while its Highest-priority beat thread went 1.09 to 2.09 s between runs; the sampler's next sample took 6,994 ms;
    memory stayed at 11.6 GB free or more, the disk queue at 0 and Defender at 0; the test host came back at 13:19:11.9 and the test
    ended at 13:19:11.983, a time that includes the kill, the wait for the exit, the row's keeping and the home's removal (the kill's
    own instant was not recorded). Run 488 (the push of
    f8282af0, 13:24Z; Windows red at `ClockSlewTests`, 48 s): the child was up 2.6 s after its start (13:33:30.401) but seen by the
    test 17.0 s later (one gap of 17,044 ms between two reads of its log); the sampler's three rows from 13:33:30.4 to 13:34:16.3
    took 18,044, 16,844 and 11,005 ms and read the child at 393, 390 and 395 % with the machine at 100 % and the test host at 0 %,
    about 46 s in all; the probe's episodes ran 13:33:39 to 13:33:57 and 13:34:04 to 13:34:16; `NodeHostTests`' PING test took 48.6 s;
    from 13:34:17.4 the child is gone and the test host back at 138 to 255 %.
  - The root cause as read, in the check's own standings (its ruling is the later word where a reader differed). Observed, across
    two instruments that agree: once up, the child held all four processors and nothing else on the runner was scheduled (the test
    host, its Highest beat, the sampler's own process); the test host came back at 13:19:11.9 and the test ended at 11.983. Read, at
    0.6, not observed: that the kill ended it (the kill's own instant was not recorded; `kill_asked_utc` records it from now on). Read from the code, NOT yet recorded
    on the runner: the child claims HIGH priority class by default (`src/PlayMap.Core/Machine/MachineSettings.cs` 23, the home's
    default through `NodeSettings.Machine`; claimed in `src/PlayMap.Engine/Machine/MachineParts.cs` `Configure` before the "is up"
    line; `WindowsMachinePlatform.cs` 76 calls SetPriorityClass), and it draws its default project's one enabled 1920 × 1080 60 Hz
    display output offscreen through Mesa llvmpipe, which the Windows job copies beside `dotnet.exe` (`GALLIUM_DRIVER=llvmpipe`), so
    llvmpipe's rasteriser threads run in a HIGH class process; on Linux the child claims nothing (`NullMachinePlatform`) and never
    stalls. Unknown: the child's actual class on the runner, its renderer, what burns its processors, when the saturation starts against
    up, PING and the kill, whether its frame sits at the period, why a Normal probe thread ran every 60 ms while the Highest beat did
    not, whether runs 480 and 482 had the same cause, and the ~1.18 s release lattice of 480 and 482. Refuted by the check: that the
    loop never waits on this runner; that the stall is a race against the loop's start; that the ~1.2 s cadence is the balance-set
    manager's pass; that the stall ended before the kill, or that the kill did not end it (the kill's instant was not recorded); pool
    sizing, paging, the disk or Defender as 487's cause; MMCSS alone; equal-priority competition; that a shipped node on a software
    adapter would hit the same thing (a shipped node carries no Mesa). Not to do, kept: no `DisableParallelization` or last-place for
    `NodeHostTests`, no `LP_NUM_THREADS` for the whole job, Mesa stays beside `dotnet.exe`, the test never lowers its child's class from
    outside, no wider bound or retry, no skip, no pool minimum, and no product default changed on CI's strength alone.
  - (1) The node host row says what the child was (`NodeExe.cs`: `NodeChildReadings`; `NodeHostTests.cs`). Twenty-three columns
    follow the existing nine, which keep their order: `child_priority_class` (`Process.PriorityClass` read once the test has seen the
    child up: a reading, never a set; on Linux the runtime maps the process's nice value, so this bench reads `Normal`),
    `child_renderer` (the name after `renderer ` in the "is up" line the test already matches, up to its `;`, kept to letters, digits,
    dots, spaces and brackets, at most 120 characters: never the line), `child_up_read_utc`, `child_cpu_up_ms` and
    `child_threads_up` (`TotalProcessorTime` and `Threads.Count` after a `Refresh`; each sample's time is taken just after its
    processor time is read, so a test host held before the read holds the stamp too, and a rise between two samples is over the span
    between their stamps), `hold_ms`, `hold_end_utc`,
    `child_cpu_hold_end_ms`, `child_threads_hold_end` and `hold_processors` (the processor time's rise over the hold divided by its
    length: near 4 is four processors), `connect_utc`, `ping_utc` and `state_utc` (when the connection opened and the PING and
    STATE were answered), `state_output_id`, `state_output_enabled`, `state_output_fps` and `state_output_frame_ms_p95` (STATE's
    first `outputs` entry: `id`, `enabled`, `fps`, `frameMsP95`, as `StateWriter.WriteOutput` writes them), `kill_asked_utc`,
    `child_cpu_kill_ms` and `child_threads_kill` (read just before the kill), `child_exited_utc` (`Process.ExitTime`), and
    `leg_process` and `leg_output` (the leg's words, empty unset). Every read is guarded: a process that is gone or will not say
    leaves an empty cell (`InvalidOperationException`, `Win32Exception`, `NotSupportedException`, `IOException`,
    `UnauthorizedAccessException`), never a throw into the test. The readings are said in the test's output too, pass or fail. The
    reads before the kill sit in the `finally` before `Kill`, the exit's after `WaitForExitAsync`, so the kill is as it was.
  - (2) The sampler says who was ready (`tools/ci-tests.ps1`). Two counters join the others and are checked against what the runner
    lists the same way (a missing set or counter is a `::warning::` and left out): `\Process(*)\Priority Base` for the processes
    already listed (testhost, dotnet, MsMpEng, PlayMap*), and `\System\Processor Queue Length`. Their columns are at the row's end,
    after `note`: `process_priority_base` (`instance=value;…`: 8 a normal class process's base, 13 a high class's) and
    `processor_queue_length`.
  - (3) One job that settles it (`.github/workflows/build.yml`, `tools/ci-tests.ps1 -NodeHostAB`). A boolean `workflow_dispatch` input
    `nodehostab` runs only the `nodehostab` job on `windows-2025`, 30 minutes at most; every other job's condition leaves it out, as
    `hangproof` does, and the `hangproof` job also stands aside when both are given. Given with `d3d12` or `hangproof`, its first step
    refuses with words (and the script refuses again on its own). It prepares what the windows job's Test step has for this test:
    `setup-dotnet` 10.0.x, the windows job's FFmpeg and Mesa steps themselves by YAML anchors (`&windows-ffmpeg`, `&windows-mesa`,
    one text for both jobs), `GALLIUM_DRIVER=llvmpipe`, `PLAYMAP_FFMPEG_DIR`, `VSTEST_DUMP_FORCENETDUMP=1`, the Engine tests' Release
    build (with the node host built beside them), and Mesa beside their host and `dotnet.exe` in a step of its own (the windows job's
    copy step fails on any test project with no Release output, and this job builds one). It is not the windows job's whole
    preparation, and the child is not byte for byte the suite's: it leaves out the Agility SDK and WARP (the Direct3D 12 leg's), the
    SPIRV-Tools copy (`PLAYMAP_SPIRV_TOOLS_DIR` unset, no `SPIRV-Tools-shared.dll` beside the engine) and the `DXC_DXIL_DLL_PATH`
    guard, none of which reaches this test because the shader worker starts only with a project's first effect source and the test's
    project (the default, or leg C's) has none; the native test doubles' compiler (the Media suite's); and the restore and
    whole-solution build (it builds the Engine tests' project alone). The script then runs
    `FullyQualifiedName=PlayMap.Engine.Tests.Spine.NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing` alone, with the suite's own
    blame settings, three times under the floor deadline, each with `PLAYMAP_SCHEDULING_PROBE=1` and a machine sampler of its own,
    each leg's trx, probe file, node host row and sampler rows in `tests/TestResults/nodehostab/leg-<A|B|C>`, all uploaded as
    `nodehostab`: A as the suite runs it; B the child's home saved with `Machine.Process` `normal` (the settings type's own field,
    through `MachineSettings with`); C the default class, the child started with `--project` on the default project with its one
    output not enabled, written through `ProjectJson.Serialize` (never hand-written JSON). In every leg the test holds the child 5 s
    after it is seen up and before its PING. The legs are chosen by three variables the test reads (`NodeHostLeg`), set only by this
    job: `PLAYMAP_NODEHOST_HOLD_MS` (whole milliseconds, 0 to 60,000), `PLAYMAP_NODEHOST_PROCESS` (MACHINE SET PROCESS's own words,
    `high` or `normal`, read from `PlatformPolicy.Defaults`) and `PLAYMAP_NODEHOST_OUTPUT` (`off`); unset or empty, the test is today's
    byte for byte (the same home object saved, the same child arguments, no hold, the same waits, assertions and kill); any other
    value fails the test with the variable, the value and the words it takes, never defaulted. The summary prints per leg the test's
    outcome, the child's priority class, renderer, whether STATE's first output was enabled, processors over the hold (with the
    hold's measured length), the probe's largest gap between two rows and largest beat gap inside the hold (the rows from the child
    seen up to the hold's end and the first row after it, read inline) and over the whole window from the child's own up stamp
    (`child_up_utc`) to the kill asked (`kill_asked_utc`), how long after it was up the test saw it (`test_saw_up_utc` less
    `child_up_utc`: run 488's child was seen 17 s late, and its stall fell before any hold would have begun), and the sampler's longest
    sample. The readings are never a pass mark. What each would mean: A starved and B not, the class is the amplifier; A starved and C
    quiet, the drawn output is the demand; all three quiet (quiet over the whole window from up to the kill, not only in the hold),
    the hold did not reproduce it and the next step is a longer hold. Each leg is shown to have run on its project: with a leg set,
    the test asserts from the STATE it reads that no output is enabled in C and the first is in A and B (a `--project` that will not
    open leaves the engine on its default project, whose output is enabled: `EngineHost.PutProjectBackAsync`), and the script counts a
    `state_output_enabled` cell that is not the leg's as broken. The job fails only when a leg's test failed for another reason than
    a wait running out (a failure whose words carry `TimeoutException` or "the node did not come up" is a `::warning::`, the
    starvation measured), ran other than the one test, left no results, ran past its deadline, wrote no node host row or probe file,
    or ran on another project than its leg's.
  - This bench's own reading of the three legs (Linux, four processors, Mesa llvmpipe under Xvfb, the child claiming nothing, so
    `Normal` in every leg; one run each, a reading, not the runner's): A 3.76 processors over the 5 s hold (the first output 54.1 fps,
    frame p95 20.50 ms), B 3.77 (55.2 fps, 19.97 ms), C 0.23 (the output not enabled, 0 fps); the test host was not starved in any
    (over each whole run no probe gap over 500 ms, no episode, the largest beat gap 10.4, 14.8 and 8.8 ms, the longest pool dispatch
    5.1, 5.8 and 3.1 ms). So on this bench the drawn output is the demand, and at equal priority it starves
    nothing; the runner's legs say whether the class turns it into the stall.
- Tests (`tests/PlayMap.Engine.Tests/Spine/NodeHostTests.cs`): `TheLegIsTodaysUnsetAndRefusesAWordItDoesNotTake` (unset and empty are
  `NodeHostLeg.Today`; the three words read; `5s`, `-1`, `60001`, ` 5000`, `realtime`, `Normal`, `on`, `OFF` each refused with the
  variable and the value; a leg with no process class saves the very settings object it was given, one with `normal` changes only
  `Machine.Process`); `ALegWithoutAnOutputWritesTheDefaultProjectWithItsOutputNotEnabled` (written and read back through
  `ProjectJson`, the same ids, every output not enabled); `TheRendererIsTheUpLinesNameAndNothingElse` (four lines: llvmpipe's name
  with its comma dropped, `none`, quotes, commas and a carriage return dropped, a line with no renderer); and
  `TheChildsReadingsOfAProcessThatHasGoneAreCellsNeverAThrow` (every read of an exited child is a cell, the row has a cell per column;
  the test host's own process reads a class, processor time and threads; STATE's first output read, and wrong-typed or absent fields
  left empty; and the kept file's header is the up times' columns then the child's, with a cell under each, through
  `NodeUpTimes.Lines`, the two lines `Keep` writes). The PING test, with a leg set, asserts from STATE that its child ran on the leg's
  project (no output enabled in C, the first enabled in A and B); unset it asserts nothing new. `TheNodesUpTimesReadTheStampsItsLogWrites` is as it was (its nine-column row still has no empty cell). Validated on
  this bench (SDK 10.0.404): the build whole, no warning; `NodeHostTests` (12 tests) green with the variables unset, and the PING test
  green in each leg's variables (A, B, C: rows above), its row read by `tools/probe-read.py`; the Engine classes that fence
  allocations, threads or handles (`EngineFenceTests`, `DeadlineThreadTests`, `RenderThreadClaimTests`, `AirAudioTests`,
  `AlignHostTests`, `ArtNetInTests`, `CursorTests`, `DeviceLockHostTests`, `FactsSignalTests`, `FxHostTests`, `HostNetworkTests`,
  `OmtLoopbackTests`, `RenderHostLockTests`, `RenderHostTests`: 65) green; the whole Engine suite with the variables unset in five
  parts that name its 1,371 tests once (Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 209 and 2 skipped;
  Rendering to Wall, 532 and 4 skipped; the root namespace, 144), green. On the way: a first run of the first part had
  `ContentHostTests.ARoutedGeneratorDrawsOnItsItemsTimeAndAStingReachesTheFrame` fail once ("no GPU time reached STATE", 30 s) with
  another tree building beside it; the class passed alone three times and the part passed whole when run again (a file this batch
  does not touch, said, not mended); and the Rendering to Wall part's six DXC tests failed in a build made without `PLAYMAP_DXC_DIR`
  (the loop says to set it before the build) and passed after the build was made with it (the ContentHostTests failure's cause is
  not named: not read, not believed; it did not recur in the run after the review's fold-in). After the fold-in, once, on the whole
  build with `PLAYMAP_DXC_DIR` set: the build whole, no warning; `NodeHostTests` (12) green unset; the PING test green in each leg's
  variables with the probe on (A 3.63, B 3.79, C 0.20 processors over the hold; STATE's first output enabled true, true, false; each
  row 32 columns under a 32-column header, read by `tools/probe-read.py`); a mutation that wrote leg C's project with its output
  enabled failed the PING test on the new assertion and was reverted; the whole Engine suite unset in five parts that name its 1,371
  tests once (Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 209 and 2 skipped; Rendering to Wall, 506 and 4
  skipped; every other namespace, 170), green at the first attempt. The YAML parsed with python3 (the jobs' conditions, the anchors
  resolving to the windows job's own two steps, the three inputs). There is no PowerShell and no actionlint on this bench:
  `tools/ci-tests.ps1`'s new lines were read line by line twice, not run.
- Files: `tests/PlayMap.Engine.Tests/Spine/NodeHostTests.cs`, `tests/PlayMap.Engine.Tests/Spine/NodeExe.cs`, `tools/ci-tests.ps1`,
  `.github/workflows/build.yml`, `README.md` (Build), this entry. No file under `src/`, no csproj, `tools/probe-read.py` unchanged.
- Open:
  - The dispatched run itself: the orchestrator dispatches `nodehostab` once this lands (the owner's "up to three runs" covers the
    normal build; a `nodehostab` run is a dispatch of its own and is put to that allowance or asked). Until it runs, every "read from
    the code" above stays read, not recorded; and the first push of this file is also the first time GitHub reads its YAML anchors
    (supported by GitHub Actions, not proven here: no actionlint on this bench).
  - The owner's calls from the check, none taken here: the default priority class (HIGH, NORMAL, or HIGH only under named conditions:
    an installed node, an armed show, a hardware adapter on the air; round 3 §9 decision 12, and `docs/PLATFORM.md` says a default
    changes only with L10's record); whether a headless node with no window draws display outputs nobody sees (already put to the
    owner in this file, the `NodeHostTests` paragraph of fix-tests4's integrator notes: "whether a node with no display draws an output
    nobody sees is the owner's call"); whether a render loop that misses its period keeps going back to back (`RenderHost.Pace`) or
    yields a bounded slice; whether a processor floor is kept for the rest of the machine (process-default CPU sets, or caps and lower
    priorities on Compute's cores-1 threads, FFmpeg's `thread_count 0` and HAP's cores-1 AboveNormal workers under a HIGH process);
    whether R13 (platform claims starve the desk or the system) gets a measurement of its own subject, the desk's and the
    supervisor's latency beside a saturating HIGH engine; whether the supervisor and the desk run above Normal; and whether
    `NodeHostTests` may start its child with no output (the check's mend 3) or at normal class (mend 4), either of which leaves the
    product behaviour seen in CI untested unless the hazard gets a test of its own (mend 5).
  - Still unknown after this batch until a run reads it: why the probe's Normal thread ran every 60 ms while the Highest beat did not
    (the probe and beat threads' current priority as probe columns would say; not needed to choose a mend); whether runs 480 and 482
    had the same cause; the ~1.18 s release lattice.

## Integrator notes from the round-2 fix batch (fix-ci-nodehost-mend)

- Done: test-only and CI-only, no file under `src/`, on the owner's answers 1 and 3 of 2026-11-18 ("PlayMap's Windows stall, after
  run 490's three legs", in Stagewatch's `docs/ecosystem/owner-answers.md`). The four answers, each the recommended one: (1)
  `NodeHostTests`' child, "Mend it": the test starts its child with the default project's one output not enabled, asserts from STATE
  that none is enabled and, on Windows, that the child reads High; the test host's own class is recorded each run; the papers say
  what CI stops seeing; no second real-child test with a small output was asked for. (2) `PreflightMachineTests`' leak of HIGH into
  the shared Engine test host, "Fix it after the mend": strictly after this mend has landed and run green, and not in this batch
  (`PreflightMachineTests.cs` and `PlatformCallsTests.cs` are untouched). (3) `FakeTcpServer`'s accept race, "Mend it", test-only,
  with a test that fails without the mend, in this batch. (4) The product questions, "No change; measure first": nothing in the
  product changes; a dispatched measurement of the hazard on its own subject is built in a later batch, not here. The leave:
  `tests/PlayMap.Engine.Tests/Spine/NodeHostTests.cs` and `NodeExe.cs`; `tests/PlayMap.Devices.Tests/Simulators/FakeTcpServer.cs`
  and one Devices test file (`FakeTcpServerTests.cs`, new); `tools/ci-tests.ps1`; `.github/workflows/build.yml` where the
  `nodehostab` leg words live (the input's description and the job's comment); `tools/probe-read.py` only if a node host column it
  prints moved (none did: it reads by name, and the two new columns are at the row's end, so it was not edited); README's Build
  section; this entry. Nothing outside it was edited.
  - What runs 489 and 490 showed (kept here because the files they were read from do not last). Run 490, the dispatched `nodehostab`
    job on eccb35a0 (windows-2025, four processors, each leg n=1, A first): A, the child on the default project (its 1080p output
    enabled) at the default class: High (base 13) on `OpenGL 4.5 llvmpipe (LLVM 21.1.4 256 bits)`, 3.98 processors over a 5.9 s hold,
    the test host's probe silent for 27.6, 30.4 and 32.0 s, its Highest-priority beat still for up to 50.4 s, the test 2 min 36 s;
    STATE's first output 60.0 fps, p95 16.89 ms. B, the same at class normal (base 8): 3.80 processors over a 7.4 s hold, probe gaps
    up to 9.6 s, the probe's pool item pending in 296 of 299 rows between them with waits up to 8.66 s, 14 pool items completed in the
    38.1 s from up to the kill (A 29 in 145.9 s, C 97 in 5.1 s), the sampler writing no row for at least 33 s, the beat at most 50 ms
    apart, the test 45.67 s; STATE's first output 55.2 fps, p95 19.88 ms. C, the default class with the one output not enabled: High,
    0.40 processors over a 5.0 s hold (the tail of its start: per sampler second 1.03, 0.62, 0.61, 0.42, then 0.03), no probe gap over
    64 ms, nothing held, the test 8.99 s. In every leg the test host and the `dotnet test` chain ran at base 6 (Below Normal), and the
    child read 6 before its claim (a child started with no class named takes a below-normal creator's class: Windows' rule, recalled).
    Run 489 (the push of eccb35a0): Windows red on ONE Devices test, `NecDriverTests.EveryCommandIsRefusedUntilTheLinkAllowsUnverifiedCommands`,
    `System.InvalidOperationException: Not listening. You must call the Start() method before calling this method.` thrown from
    `TcpListener.AcceptTcpClientAsync` in `FakeTcpServer.AcceptLoopAsync` and rethrown by `DisposeAsync` (item 4 below); no Engine test
    failed. Its Engine host did not stall: `NodeHostTests`' PING test took 9.8 s, inside it the probe's largest gap 0.08 s, its largest
    dispatch 151 ms and its beat 40 ms, though its child (High, llvmpipe, 60.0 fps, p95 17.03 ms) had used about 3.4 processors with
    the processor queue at 150 before it was up; and its sampler shows the Engine test host going from base 6 to base 13 in the row
    ending 15:32:39.969, as `PreflightMachineTests.OffWindowsStateAndPreflightSayThePlatformSeamIsWindowsOnly` ran (it ended
    15:32:40.387), and staying at 13 in every row after, so `NodeHostTests` met a host level with its child.
  - The adversarial check's findings on runs 489 and 490, in its standings (its word is the later one where a reader differed). What
    stands: the enabled output's draw is the demand (the same High class takes about 0.03 processors steady with it not enabled, about
    4 with it drawn: observed, n=1; that llvmpipe's rasteriser rather than the engine's own per-output work is the burner is read, not
    shown); the class decides who loses, it does not change the demand (A 3.98 and B 3.80 processors over the hold; at Normal the
    base-8 beat kept its cadence while base-6 pool work and a separate process were held for the child's whole life); and the SECOND
    CONDITION: a stall needs the test host below the child's class. In the Engine trx files of runs 480 and 482 to 489, every run in
    which `PreflightMachineTests.OffWindowsStateAndPreflightSayThePlatformSeamIsWindowsOnly` ended before `NodeHostTests` began (host at
    13: runs 484, 485, 486, 489) did not stall (probe gaps at most 0.09 s), and of the runs where `NodeHostTests` came first (host at 6:
    480, 482, 483, 487, 488) four stalled (probe gaps 7.8 to 12.9 s, `NodeHostTests` 17 to 56 s) and 483 escaped (2.7 s); one-sided
    Fisher p about 0.04. The host's class for 480 to 488 is inferred from that order, the unchanged claiming code and 489's observed
    transition; it was not recorded in those runs. Where the leaked HIGH comes from: `PreflightMachineTests.cs` 105 to 106 composes
    `new MachineParts(null)` and calls `Configure`, which on Windows composes the real platform and claims
    `MachineSettings.Default` (HIGH) for the shared Engine test host (`MachineParts.cs` 65 to 73, `WindowsMachinePlatform.cs` 76), and
    nothing restores it; `PlatformCallsTests` leaves its own Platform.Windows host at HIGH the same way (`PlatformCallsTests.cs` 89 to
    104 and later). xUnit runs collections in parallel, so which of the two tests comes first changes from run to run. Corrected by
    the check: "most runs escape by exposure" (the 487 check's guess, and the reading's point 5) is wrong: the trx order explains 8 of
    9 runs; STATE's `fps` and `frameMsP95` for a headless output are the loop's present cadence (`RenderHost.UpdateHealth`,
    `FramePacer.FrameMsP95`: the 95th percentile present interval), never the draw's cost, and nothing in these legs measures a draw
    time; the sampler's pct, pid and base lists pair by name within a row, never by position (a reading paired by position put 489's
    Engine host at base 8 at 15:35:11; by name it read 13 in all 306 rows from 15:32:39.969); B was not "far less" than A for pool work
    or a separate process, only for the probe thread's gaps and the beat; the 487 check's arithmetic assumed a Normal host (beat 10,
    probe 8) where the host was at 6 (beat 8, probe and pool 6); C's 0.40 processors is the hold's average with the start-up tail in
    it; `child_log_written` is not when the line reached the file; and run 489's "3.5 processors from up to kill" rests on CPU counted
    in 15.625 ms ticks over a 95 ms window and is not a measurement. Unknown: the host's class at `NodeHostTests` in runs 480 to 488;
    where base 6 comes from (the runner, its step shell or the `dotnet test` chain: this batch prints the step's own class and its
    parent's to read it); the sampler pwsh's own class (this batch samples pwsh); why start to up is about 9.7 s in A, 485 and 489 and
    1.9 to 3.8 s elsewhere; what released A's host at 30:04.61, 6 ms before the kill was asked; which threads inside the child burn;
    why B's loop ran at 55.2 fps; and everything about a show machine (Windows 11 client scheduling, a real GPU, a Normal desk doing
    real work, the supervisor's class, more cores).
  - Corrections to fix-ci-nodehost-measure's entry above (that entry is left as it was written): its "Read from the code, NOT yet
    recorded on the runner: the child claims HIGH" is now recorded (run 490, A and C: High, base 13); its reading key "A starved and B
    not, the class is the amplifier" is replaced by the check's: the class decides who loses, never how much the child burns; its
    unknown "why the probe's Normal thread ran every 60 ms while the Highest beat did not" rests on a Normal host, where the host was at
    Below Normal; and its Open line that the check's mend 3 "leaves the product behaviour seen in CI untested" is corrected: with no
    enabled output the child still claims the default machine claims before its loop and still runs and paces its render loop at the
    project's rate (`MachineParts.Configure`, `HeadlessPacing.LoopRateHz`, `RenderHost.Pace`); only the 1080p draw (`RenderEngine` skips
    a not-enabled output) and the keep-awake hold are left out.
  - (1) The mend (`NodeExe.cs`, `NodeHostTests.cs`). `NodeHostLeg` with its variables unset is the suite's own test: no hold, the home's
    default machine settings (`NodeSettings.CreateDefault`, so the child still claims HIGH on Windows and nothing on Linux), and the
    child started with `--project` on the default project with its one output not enabled, written by `NodeHostLeg.WithNoOutput`
    through `ProjectJson.Serialize` (the one maker leg C already used; never hand-written JSON). The test asserts, as fields, in every
    run: from the STATE reply it already reads, no output is enabled (and, with the dispatched job's `on`, that the first is), and on
    Windows (`OperatingSystem.IsWindows()`) that the child's priority class, read once it is seen up, is the class its home claims
    (`NodeChildReadings.ClaimedClass`: High for `high`, Normal for any other word, as `WindowsMachinePlatform.ClaimProcess` maps it), so
    the default claim stays asserted; on any other OS nothing about the class is asserted (the null platform claims nothing). An empty
    read (the reading is guarded: a process gone or one that will not say is no throw): on a child that has exited, the test fails
    there with words naming that exit (its exit code, the up times and the output's last lines), the first fault, so a fast exit after
    up is never reported as a class, nor as a confusing later failure at the connect; on a child that still runs, it fails as a class
    not read ("the system would not say"), never taken as High. Every other wait, bound, assertion and the kill are as they were.
  - (2) The dispatched legs keep measuring the draw. `PLAYMAP_NODEHOST_OUTPUT` takes `on` (the default project as it is, its output
    enabled, no `--project`) beside `off`; unset now means the suite's own (off); any other value (`ON`, `OFF`, `none`) still fails the
    test with the variable, the value and the words it takes. `tools/ci-tests.ps1 -NodeHostAB`'s legs are now A, output on at the
    default class; B, output on at class normal; C, as the suite runs it (nothing set but the 5 s hold). Each leg still asserts from
    STATE that it ran on its project, and the script still counts a `state_output_enabled` cell that is not the leg's as broken. The
    labels, the summary's reading key (A against C is what the draw demands; A against B is who loses at each class; a stall also needs
    the host below the child's class), the input's description and the job's comment in `build.yml`, and README follow.
  - (3) The condition is recorded every run. Two cells at the END of the node host row (`NodeChildReadings.Header`, now 34 columns with
    the nine before): `host_priority_class_start` and `host_priority_class_kill`, the test host's own `Process.PriorityClass`, read just
    before the child is started (what the child is started from) and again just before the kill, guarded like every other reading; the
    test's words say them too, and the `nodehostab` summary has a column for them. `tools/ci-tests.ps1`: `Write-StepPriority` prints
    once, at the top of a `-Suites` run and of a `-NodeHostAB` run, the step's own pwsh and its parent (`Win32_Process`, the parent named
    only when it started before the pwsh, so a reused id is never taken for it) with each one's priority class (`Get-Process`) and base
    (`Win32_Process.Priority`): a reading, nothing is set; a failed read is a `::warning::` or "(not read: ...)", never a failure. The
    machine sampler's process list takes in pwsh (the step's own and the sampler's own), so a held sampler can be read against its own
    class; and each process is now named as its counter path names it, with the counter's own index for a second of one name
    (`dotnet#1`), where `InstanceName` gave every `dotnet` the same bare name: the pct, pid and base lists of one row pair by that name,
    never by position (README says so where the columns are described). A name holds within one row only: the index is the counter's
    at that sample and moves when a process of the same name exits, so across rows a process is followed by its pid (README and the
    script's comment say so). The columns of the sampler's row are unchanged.
  - (4) The fake server's race (`FakeTcpServer.cs`). Run 489's order: a test that ends at once has `DisposeAsync` ask the stop and stop
    the listener while the accept loop stands between its look at the stop and its `AcceptTcpClientAsync`; that accept then throws
    `InvalidOperationException` ("Not listening") before it reads its token, which is none of the three ends the loop caught, so the
    loop's task faulted and `DisposeAsync` rethrew it into the test. The mend: `catch (InvalidOperationException) when
    (_stop.IsCancellationRequested)` around that accept alone, which returns as the other three do. It cannot hide a real fault: the
    try holds only the accept; `DisposeAsync` is the only place the listener is stopped and it asks the stop first, so a stopped
    listener under this loop always has the stop asked; an `InvalidOperationException` while the server is meant to run (the stop not
    asked) still escapes, faults the loop and fails the test through `DisposeAsync`; and one thrown anywhere else (a serving task, a
    test's own code) is not under this catch. The seam for the fence, the smallest the type allowed (it starts its loop in its
    constructor and offers no point between the look and the accept): `protected virtual ValueTask BeforeAcceptAsync()`, run between
    them each time round, nothing by default. The fence, `FakeTcpServerTests.AnAcceptMadeAfterTheStopEndsTheLoopQuietly`, makes the
    order instead of waiting for it: its server's seam, on its first round and once the test has it whole (the loop's task assigned),
    calls `DisposeAsync` itself (which asks the stop, stops the listener and then waits on the loop it was called from), observes the
    stop (a connect to the server's port is refused), and returns, so the loop's accept is made on the stopped listener; the test then
    awaits that `DisposeAsync` and asserts the stop was observed before the accept. With the mend reverted in a scratch edit, the fence
    failed with `System.InvalidOperationException : Not listening. You must call the Start() method before calling this method.`, the
    runner's own words; restored, it passed. No sleep and no loop on luck.
  - What CI stops seeing with this mend: a saturating 1920 × 1080 60 Hz draw through llvmpipe in a HIGH class child in the default
    suite (on Windows, and on Linux at Normal); the stall it made whenever the Engine test host was below the child's class. The
    dispatched `nodehostab` job keeps it measurable (legs A and B), and the owner's answer 4 keeps every product question open until a
    measurement on its own subject is read. The default claims, the render loop's pacing and the claim of HIGH on Windows stay
    exercised and asserted in every run.
  - This bench's own reading of the three legs (Linux, four processors, Mesa llvmpipe under Xvfb, the child claiming nothing, so
    `Normal` in every leg and the test host `Normal` at the start and at the kill; one run each, another tree building beside, a
    reading, not the runner's): A 3.71 processors over the 5 s hold (the first output enabled, 36.1 fps), B 3.77 (enabled, 40.1 fps),
    C 0.24 (not enabled, 0 fps); no probe gap over 500 ms and no episode in any; each row 34 cells under a 34-column header, read by
    `tools/probe-read.py`.
- Tests: `NodeHostTests.TheNodeHostRunsAnEngineThatAnswersPing` (the child on the no-output project unset; STATE's outputs asserted in
  every run; on Windows the child's class asserted High, or the leg's class, with an empty read said as the exit or as a refused read);
  `TheLegIsTodaysUnsetAndRefusesAWordItDoesNotTake` (`on` read and drawn, unset and `off` not drawn, `ON`, `OFF` and `none` refused
  with words, `on` writes no project file, `ClaimedClass` High for the default home and Normal for `normal`);
  `ALegWithoutAnOutputWritesTheDefaultProjectWithItsOutputNotEnabled` (now a theory over unset and `off`, and the default project has an
  enabled output for the mend to leave out); `TheChildsReadingsOfAProcessThatHasGoneAreCellsNeverAThrow` (the test host's class read at
  the start and before the kill whatever became of the child, each cell a class's name, never compared with a second read, since
  another test on the shared host may claim a class between the two; the row ending with them; the empty-row shape follows the two
  columns); `FakeTcpServerTests.AnAcceptMadeAfterTheStopEndsTheLoopQuietly` (new, the fence: the loop's seam disposes the server before
  its first accept and proves the stop by listening on the server's port again, which only a free port allows, so a stray result fails
  and never passes; a connect was not used, since a connect to a free loopback port can rarely meet itself). Mutations: the fence failed without the
  `FakeTcpServer` mend (the runner's words) and passed with it; a scratch edit that started the suite's child on the default project
  again (no `--project` when the output variable is unset) failed the PING test on the new STATE assertion ("started its child on a
  project whose output is not enabled, and STATE's outputs say one is"); both restored and rebuilt. Validated on this bench (SDK
  10.0.404): the build whole, no warning; `NodeHostTests` (13) green with the variables unset; the PING test alone green in each leg's
  variables with the probe on and a 5000 ms hold (A, B, C: readings above); the Devices suite whole three times, 113 green each; the
  Engine classes that fence allocations, threads or handles (`EngineFenceTests`, `DeadlineThreadTests`, `RenderThreadClaimTests`,
  `AirAudioTests`, `AlignHostTests`, `ArtNetInTests`, `CursorTests`, `DeviceLockHostTests`, `FactsSignalTests`, `FxHostTests`,
  `HostNetworkTests`, `OmtLoopbackTests`, `RenderHostLockTests`, `RenderHostTests`: 65) green twice after a first run in which
  `HostNetworkTests.ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt` failed once at its last wait (line 491,
  the blackout's release after the desk's push, 10 s) with another tree building beside; the class passed alone three times (a file
  this batch does not touch, said, not mended; its cause is not read); the whole Engine suite with the variables unset in six parts
  that name its 1,372 tests once (Align to Facade, 309; Fleet to Hot, 171; Install to Presentation, 209 and 2 skipped; Rendering to
  Spine, 324 and 4 skipped; Sync to Wall, 209; every other namespace, 144), green. The YAML parsed with python3 (the five jobs, the
  `nodehostab` job's condition and steps, the input's description). There is no PowerShell and no actionlint on this bench:
  `tools/ci-tests.ps1`'s new lines were read line by line twice, not run.

  After the review's fold-in, the committing stage ran the validate once on this bench:
  - The build: whole, no warning; rebuilt with `PLAYMAP_DXC_DIR` set before the Shaders part.
  - `NodeHostTests` (13): green with the variables unset.
  - The PING test alone in each leg (probe on, 5000 ms hold): A 3.75 processors over the hold (output enabled, 41.7 fps), B 3.78
    (enabled, 55.1 fps), C 0.26 (not enabled). The child, the host at the start and the host at the kill all read Normal. Each row
    had 34 cells and was read by `tools/probe-read.py`.
  - The fence's mutation: with the mend's filter made false, the fence failed with "Not listening"; restored.
  - The Devices suite three times: 113 green each.
  - The 14 fence classes: 65 green.
  - The Engine suite in six parts naming its 1,372 tests once:
    - Align to Facade: 308 of 309 (the content host test above).
    - Fleet to Hot: 171, green on its second run; its first run failed the blackout test above.
    - Install to Presentation: 209, 2 skipped.
    - Rendering to Spine: 324, 4 skipped.
    - Sync to Wall: 209.
    - The root namespace: 144.
  - The YAML parsed with python3.
- Files: `tests/PlayMap.Engine.Tests/Spine/NodeHostTests.cs`, `tests/PlayMap.Engine.Tests/Spine/NodeExe.cs`,
  `tests/PlayMap.Devices.Tests/Simulators/FakeTcpServer.cs`, `tests/PlayMap.Devices.Tests/FakeTcpServerTests.cs` (new),
  `tools/ci-tests.ps1`, `.github/workflows/build.yml` (the `nodehostab` input's description and the job's comment), `README.md`
  (Build), this entry. No file under `src/`, no csproj, `tools/probe-read.py` unchanged.
- Open:
  - `PreflightMachineTests`' leak of HIGH into the shared Engine test host (and `PlatformCallsTests`' on its own host): the next batch,
    strictly after this one has landed AND run green on CI's Windows job, never before and never in the same push (landed first, it
    would put `NodeHostTests`' host at 6 in every run, and 4 of 5 such runs stalled; with this mend the child draws nothing, but other
    timing-sensitive tests the leaked HIGH was hiding may surface, so the probe's episodes are watched over the Windows runs after it).
    The design the check names: restore the class the test found in a `finally`, or compose the test so it does not claim on the
    shared host.
  - The product questions, none taken (the owner's answer 4, "No change; measure first"): a node's default priority class (round 3 §9
    decision 12; `docs/PLATFORM.md` says a default changes only with L10's record); whether a headless node draws outputs nobody sees;
    whether a render loop that overruns its period yields; a processor floor under a HIGH process; the supervisor's and the desk's
    class. The dispatched measurement of the hazard on its own subject (what a saturating HIGH process costs a Normal-class process
    doing real work, at HIGH and at NORMAL, with that process's class set explicitly) is a batch of its own, not built here; the owner
    reads it, then decides.
  - The other accept loops of the same shape in tests, read, not edited (outside this leave; each would want the same narrow catch and,
    for a fence, the same seam): `FakePatternsDesk` in `tests/PlayMap.Engine.Tests/Host/HostRig.cs` (408 to 424, `Task.Run` loop,
    `DisposeAsync` 483 to 489 cancels, stops, awaits) and `FakePatternsDesk` in `tests/PlayMap.Net.Tests/LinkTests.cs` (88 to 104,
    `DisposeAsync` 179 to 185): both catch only `OperationCanceledException`, `ObjectDisposedException` and `SocketException`, so both
    can throw the same uncaught exception on the same order, from their first round on. `SilentTlsFront` and `OneMessageStagewatch` in
    `tests/PlayMap.Net.Tests/StagewatchLinkTests.cs` (277 to 291 and 376 to 390; disposed 332 to 336 and 469 to 473) and
    `FakeMediaPeer` in `tests/Shared/FakeMediaPeer.cs` (93 to 107, `while (true)` with no look at the stop; disposed 249 to 253): each
    starts its loop synchronously in its constructor, so its first accept is made before anything can stop it, but after an accepted
    connection the loop's next accept runs on a pool thread and can meet a listener `DisposeAsync` has stopped: the same exception,
    after a first connection only. `FakeEngine` in `tests/PlayMap.Supervisor.Tests/Install/FakeEngine.cs` (33 to 59; `DisposeAsync` 62
    to 75 cancels, disposes the listener and catches only `SocketException` around its await): the same exception between its look and
    its accept, after a served connection. `BackupPullTests` (77 to 80), `HostFetchStopTests` (72 to 75) and `HealthFeedsTests` (63 to
    66) accept once, inline, awaited by the test itself before the listener's `using` ends: no loop runs beside a stop, so not on that
    order.
  - The catch's filter is argued, not fenced: `catch (InvalidOperationException) when (_stop.IsCancellationRequested)` in
    `FakeTcpServer`'s accept loop. Removing the `when` would leave every test green. A fence wants a second test-only subclass whose
    `BeforeAcceptAsync` stops the listener without asking the stop, and then asserts that `DisposeAsync` rethrows
    `InvalidOperationException`; that needs a protected way to reach the listener, a wider seam inside `FakeTcpServer` than this batch
    took. Named here for a later batch.
  - `HostNetworkTests.ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt` failed once on this bench (above),
    green alone and in its group after, and failed once more at the same line in the committing stage's Fleet-to-Hot part, green when
    that part ran again. Outside this leave and not touched by it; its cause is read from the code, not observed. After the second
    pairing the test waits only for live, paired and no hold, and not for the answer to the STATUS the link asks once it pairs (the
    first pairing has that wait, through the clip). `FakePatternsDesk` (`tests/PlayMap.Engine.Tests/Host/HostRig.cs`, `ServeAsync`)
    composes that answer from `State` on its serve task, while `PushAsync` sets `State` and writes its push on the test's thread
    through the same writer. When the answer is composed before the push sets `State` but written after the push, the answer's
    blackout true lands last, nothing pushes again, and the last wait (line 491, 10 s) runs out. The mend belongs to the test's owner
    (HostRig.cs and HostNetworkTests.cs): wait for the second pairing's STATUS answer before the push, as the first pairing does, and
    put the fake desk's writes through one lane.
  - `ContentHostTests.ARoutedGeneratorDrawsOnItsItemsTimeAndAStingReachesTheFrame` failed, "no GPU time reached STATE" (30 s), in
    every run of the Engine suite's Align-to-Facade part on this bench in the committing stage. That is three of three: two with this
    batch, and one at eccb35a0 with this batch set aside (stashed, the tree rebuilt). So it does not come from this batch, which
    touches no file it reads. fix-ci-nodehost-measure's entry recorded it once before. It was green alone (3 of 3), under six busy
    loops on the four processors (3 of 3), with its own namespace (1), beside Audio, beside Companion, Control and Decode, beside
    Align, beside Facade (1 each), and beside `SurveyImportPerfTests` (2). The Facade pairing failed the perf test instead (its
    lane query 229 ms against 50 ms). Its cause is not named: it needs the whole part's company, and no pairing tried reproduces it.
    The code path it waits on: a generator's GPU time lands only when a span's timestamps are read back within `GlTimers.Depth` (4)
    frames, and only when the result is above 0 (`GeneratorHost`, `GpuSpanTimer.Collect`). Outside this leave; for the content
    host's owner.
  - Not proven until a Windows run reads it: the sampler's process names taken from the counter path (`dotnet#1`), which is how PDH
    names a second instance of one name (recalled, not run here); `Write-StepPriority`'s output; and the new `nodehostab` legs (a
    dispatch of its own, put to the owner's allowance for runs or asked).

## Integrator notes from the round-2 fix batch (fix-ci-priority-measure)

- Done: CI-only and tool-only, no file under `src/`, no test file, on the owner's answer 4 of 2026-11-18 ("PlayMap's Windows stall,
  after run 490's three legs", in Stagewatch's `docs/ecosystem/owner-answers.md`): "No change; measure first". Nothing in the product
  changes; a dispatched CI measurement of the hazard on its own subject is built (what a saturating HIGH process costs a
  normal-priority process doing real work, at HIGH and at NORMAL); the owner reads it, then decides. It is the 487 check's mend 5 and
  the 490 check's next step 6. Answer 2 (`PreflightMachineTests`' leak) is not in this chain: `PreflightMachineTests.cs` and
  `PlatformCallsTests.cs` are untouched. The leave: `tools/priority-probe/` (new), `tools/ci-tests.ps1`, `.github/workflows/build.yml`,
  README's Build section, this entry (a reader script beside `tools/probe-read.py` was not needed: the probe's own `read` mode is the
  reader, and a test file was not needed: no fence moved). Nothing outside it was edited.
  - (1) The probe, `tools/priority-probe/` (`PlayMap.PriorityProbe.csproj.in`, `Program.cs`, `Victim.cs`, `Burner.cs`, `Reader.cs`,
    `Rows.cs`, `Os.cs`). Its project file is named `.csproj.in`, as `tools/hang-probe`'s is, so no `*.csproj` search of the tree
    meets it and `ModuleRuleTests` (every project under `src`, `tests` and `tools` in `PlayMap.sln`; only the desk references
    Avalonia) stays as it was; `tools/ci-tests.ps1 -PriorityCost` copies it with the `.cs` files to `$RUNNER_TEMP/priority-probe` and
    builds the copy with `-p:PlayMapCheckout=<checkout>/`, through which it references the checkout's `PlayMap.Core` and
    `PlayMap.Platform.Windows` as they are (they build under the tree's own props and analyzers; the copy names its own framework and
    settings, and a build without the property fails with words). One console program, its modes: `calibrate` (the frame's fixed
    work, `Work.Run`'s iterations, made about 10 ms of wall time on the machine as it is, once before the legs: six rounds of five,
    then 31 samples, median and p10/p90 in `calibration.csv`), `leg --name <leg>` (one leg into `leg-<name>/`), `read` (the table, from
    the files alone, to `summary.md` and `summary.csv`), `legs` (all of them, for a local run), and the two processes a leg starts.
    - The victim (`Victim.cs`) stands for a desk or a supervisor: at its start it reads its class (`Process.PriorityClass` and base,
      through a fresh process object, since one object caches the class it read first), sets Normal by its own hand on Windows
      (`--class normal`) or keeps the class it was started at (`--class keep`, the runner's leg), reads back, then runs from its ready
      to its window's end (3 s lead, 20 s window on CI): a frame loop on one thread (the calibrated work every 16.667 ms, waiting on
      the timer `IMachinePlatform.CreateTimer` makes: on Windows `WindowsMachinePlatform`'s, the high-resolution waitable timer under
      the default `TIMER HIGH`, through the public seam, no `src/` change; elsewhere Core's null platform, the runtime's own wait);
      a light thread that waits 50 ms on `RuntimeDeadlineTimer` (the runtime's own wait, as a desk's UI timer is) and re-arms from its
      wake; and one `IThreadPoolWorkItem` queued at each tick once the one before has run. Every loop writes into arrays made before
      the first period: no allocation in a loop (each leg's `gen0_collections` in `victim.csv` reads 0 on this bench). Per frame:
      its due and start (monotonic ns), lateness, the work's wall time and the thread's processor time over it (`GetThreadTimes` on
      Windows, counted in clock ticks, 15.625 ms at the default resolution, so meaningful summed over a window only;
      `CLOCK_THREAD_CPUTIME_ID` on Linux, exact), and the periods missed after it (a whole period whose slot passed with no frame
      started; the loop never runs back to back to catch up). Per tick: due, wake, overshoot, and whether the item queued before was
      still pending. Per pool item: queued, started, dispatch wait. `victim.csv` carries its pid, the classes, the timer kind
      (`TimerMode`: high or default), the window's bounds and a monotonic/UTC anchor (each row's UTC is derived from it, to pair with
      the sampler). Exit 3 when told Normal on Windows and another class reads back.
    - The burner (`Burner.cs`) claims its class through the product's platform on Windows: `WindowsMachinePlatform.ClaimProcess`
      with `MachineSettings.Default with { Process = "high" | "normal" }`, every other setting its default (so QoS high and the GPU
      class normal are claimed too, as a node claims them), records every claim's asked, read back and applied, then reads the class
      again through a fresh process object; exit 3 unless the priority claim applied and Windows reads back High or Normal as told.
      Elsewhere it claims nothing and says so in its row ("the class claim is Windows only ... nothing is claimed"). It then starts N
      busy threads at a new thread's priority (normal relative, as the Compute pool's threads are; HAP's workers claim the Decode role,
      AboveNormal, which no leg emulates), writes its ready file once every thread runs, and stops itself at the instant the leg gave
      it (one second after the victim's window, on the machine's monotonic clock), its control thread waiting at Highest so the stop
      is on time; its row carries the processors it used from ready to stop. N is the processor count, or the processor count less
      one, at least one: the width of the product's Compute pool (`src/PlayMap.Core/Threading/Compute.cs` 102) and HAP workers
      (`src/PlayMap.Media/Hap/HapWorkers.cs` 92; the optimise worker's default is the same, `src/PlayMap.Engine/Optimise/OptimiseWorker.cs`
      87).
    - A leg (`Legs.RunAsync`): the victim is started first and waited for (its ready file, at most 60 s), then the burner into the
      victim's window; nothing waits on the controller, whose class is the runner's and which a HIGH burner can hold. Both processes'
      output goes to `victim.log` and `burner.log`. The leg is broken, with its words in `leg.csv` and exit 1, when the calibration is
      missing, a process did not start or wrote no ready file in 60 s, the burner was ready only after the window ended, a process did
      not read back the class it was told (exit 3) or ended otherwise than 0, a file is missing, or a process outlived the leg's bound
      (60 s per ready file, the lead, the window and 90 s after it) and was stopped. A leg writes into a folder of its own and refuses
      one that already holds a leg's files.
    - The reader (`Reader.cs`): a leg's window is the victim's own cut to its burner's ready-to-stop span (both monotonic stamps), so
      a late burner shortens the window and the quiet part is never counted; frames and ticks are in it by their due time, pool items
      by their queue time; percentiles nearest-rank. The first table: per leg the burner's class asked and read back (off Windows,
      "not claimed (Windows only)"), its threads and processors used, the victim's class at its start and as read (set Normal, kept,
      or not set off Windows), the window, the frame loop's lateness p50, p99 and max, missed periods of those the window holds, the
      frame work's wall over processor time with the frames and both sums it is made of (a frame's processor time is tick-counted on
    Windows, so the ratio is a window's sums, never a frame's), the tick's overshoot p99 and max, the pool's dispatch wait p99 and max, and the ticks at
      which the item was still pending. The second: the same as a ratio to the baseline leg (missed periods per thousand beside the
      baseline's; a baseline of 0 says so, never divides). Then the machine (the calibration row's OS, processors and work) and how to
      read the legs beside one another. A leg that is not ok carries its outcome and words beside its name in both tables, so a broken
      leg's numbers are never read as a whole leg's. `summary.csv` holds the same numbers bare, the two work sums at its row's end.
    - A leg lets go of its processes through `Child.Dispose`, which stops a process tree still running, so a controller that fails
      after starting the burner (any read or write failure, caught in `Main` with its words, exit 1) never leaves it burning into the
      next leg. The victim disposes what it owns (the tick's timer, the pool item's event once no item is pending).
  - (2) `tools/ci-tests.ps1 -PriorityCost`: refuses a run dispatched with another input; prints the step's priority
    (`Write-StepPriority`); builds the copy; runs the calibration, then the six legs in order (`baseline`, `high-n`, `normal-n`,
    `high-n1`, `normal-n1`, `high-n-runner`), each with the machine sampler's CSV in the leg's folder and under a 5-minute deadline
    (`Invoke-WithDeadline`, the deadline runner `Invoke-DotnetTest` now calls with `test` first: one text for both, its words "the
    process tree under it" in place of "under its dotnet test"); then the reader, whose `summary.md` goes to the step summary. It
    fails only on a broken leg, a leg past its deadline, the calibration or the reader failing; a reading never fails it. The probe
    runs as its own exe, so the sampler (whose list takes `playmap*`) names its processes `PlayMap.PriorityProbe`,
    `PlayMap.PriorityProbe#1`, ...: they pair by name within a row and, across rows and to a leg's victim and burner, by the pid
    `victim.csv` and `burner.csv` carry.
  - (3) `.github/workflows/build.yml`: the boolean input `prioritycost` (its description says the legs); the `prioritycost` job on
    `windows-2025`, 30 minutes, which refuses another input in its first step, checks out, sets up the SDK and runs the step, then
    uploads `tests/TestResults/prioritycost/**` as `prioritycost` (no file is an error); `test`, `windows` and `installer` are skipped
    when it is given, and so are `hangproof` and `nodehostab` (their conditions say so; given together, this job refuses for all).
    It needs no FFmpeg, Mesa or test build.
  - What the job CAN tell the owner, and what it cannot. It runs on Windows Server 2025 on the runner's four virtual processors,
    with synthetic busy threads, a victim of synthetic work and a controller at the runner's own class (run 490 recorded the test host
    and `dotnet test` at Below Normal, base 6; `Write-StepPriority` prints this step's own class, and `victim.csv` the class the
    victim was started at): not a show machine. It has no Windows 11 client quanta (Server's quanta are longer and fixed: recalled,
    not measured here) and no foreground boost (no window, no desk in front; that Server gives none is recalled, not measured here),
    no real adapter (nothing draws), no real decode, no MMCSS claim on the burner's threads and no CPU sets, one run of each leg in a
    fixed order. It can tell, on that machine and n=1: how late a Normal thread doing 10 ms of work on a 60 Hz period starts, how often
    it misses a period, how much its work's wall time stretches, how late a 50 ms tick wakes and how long a pool item waits, beside
    work that keeps every processor busy (or all but one), when that work's class is the product's HIGH claim, and when it is the
    product's NORMAL claim; and the same for a victim left Below Normal (the runner's condition that the node host stall met). It
    cannot tell what a show machine's desk or supervisor feels, what a real node's work costs (its render loop on a GPU, decode, HAP),
    or anything about more cores. While a burner holds the processors the machine sampler and the leg's controller, both at the
    runner's class, are held as the 490 test host was, so the sampler's rows thin out or stop in the burned legs: for those windows
    the burner's processors used and the victim's own rows are the readings. On Windows a frame's processor time
    (`GetThreadTimes`) is counted in clock ticks, so a frame cannot be told late from slow on its own: lateness is read from its start
    stamps, and the work's stretch only from a window's sums (the table prints the frames and both sums beside the ratio).
  - What each outcome would mean for each of the owner's calls (none is taken here):
    - The default class (round 3 §9 decision 12; `docs/PLATFORM.md` says a default changes only with L10's record). If `high-n` is far
      worse than `normal-n` for the Normal victim (lateness p99 and max, missed periods, dispatch waits in seconds, as the node host
      stall's were), HIGH is what starves a desk beside a saturating node: an argument for NORMAL by default or HIGH only under named
      conditions. If the two are close (the victim shares the processors at either class), HIGH costs a desk little more than the
      saturation itself does, and the class is not the lever: the saturation is (a processor floor, or the work's own size).
    - A processor floor (process-default CPU sets, or caps on the pools under HIGH). If `high-n1` stays near `baseline` while `high-n`
      does not, one free processor is enough for a Normal desk beside a HIGH node on this machine: an argument for a floor of one
      processor, and evidence that the product's cores-minus-one pools leave it, as long as nothing else of the node runs beside them
      (the render thread, decode, the GL driver's own threads). If `high-n1` is close to `high-n`, one processor is not enough at HIGH
      (Windows' scheduling does not leave the free one to the Normal thread), and a floor would need a lower class or more room.
    - Cores minus one. `normal-n1` against `high-n1` says whether the pools' width alone protects a desk at either class; against
      `normal-n` and `high-n`, what the one processor buys. The legs keep the pools' threads at normal relative priority (Compute's);
      HAP's AboveNormal workers would sit one level higher at either class and are not measured.
    - `high-n-runner` against `high-n` says how much of the starvation the runner's Below Normal processes showed (runs 480 to 490)
      came from their class rather than from HIGH: a reading about CI's own condition, not a desk's.
- Tests: no test file was added or changed (no fence needed one: the probe is outside the solution and the module rules hold it out
  by its `.csproj.in` name). Validated on this bench (Linux, four processors, SDK 10.0.404, another tree building beside; a reading,
  not the runner's): the solution built whole (`dotnet build PlayMap.sln -c Debug -v q`, no warning) and `ModuleRuleTests` (6) green,
  the solution unchanged; the probe built from a copy under a scratch folder with `-p:PlayMapCheckout=/home/user/Mapper/` (Release, no
  warning; the same copy without the property fails with its words); `legs` run whole (8 s legs, 2 s lead) and the CI order run as
  separate `calibrate`, six `leg` and one `read` invocations (3 s legs): every leg ok, every file written, every row's cells under
  its header, `gen0_collections` 0 in every victim, both logs empty; the burner's row saying the claim is Windows only and the
  victim's that Normal was not set, as they must off Windows; `read` run again over the same folder wrote the same `summary.md` byte
  for byte; a folder that held a leg's files refused (exit 2); a leg run before the calibration broken with its words (exit 1); a
  reader over a folder with a missing leg and a leg without its `burner.csv` said "(not run)" and "(no files: ...)". This bench's
  reading (8 s legs; Linux's scheduler, no class claimed, so every leg's burner and victim at the same class: a proof of the rows and
  the reader, not of the hazard): frame lateness p99 3.06 ms alone, 20.1 and 20.5 ms beside four busy threads, 2.2 ms beside three;
  missed periods 0, 80 and 74 of 480, 0 beside three; dispatch p99 0.40 ms alone, 4.0 to 5.9 ms in every burned leg. The YAML parsed
  with python3 (the four inputs, the six jobs' conditions, the new job's steps). There is no PowerShell and no actionlint on this
  bench: `tools/ci-tests.ps1`'s new and changed lines were read line by line twice, not run.
- Files: `tools/priority-probe/PlayMap.PriorityProbe.csproj.in`, `Program.cs`, `Victim.cs`, `Burner.cs`, `Reader.cs`, `Rows.cs`,
  `Os.cs` (all new); `tools/ci-tests.ps1`; `.github/workflows/build.yml`; `README.md` (Build); this entry. No file under `src/`, no
  csproj of the solution, no test file, `tools/probe-read.py` unchanged.
- The review's items, folded in: the work cell prints the frames and both sums (and README says a frame's processor time is
  tick-counted on Windows); `Child.Dispose` stops a live process tree and `Main` ends any read or write failure with its words, exit
  1; a broken leg's outcome is beside its name in both tables; the sampler's thinning is said in README and here; the `hangproof`
  and `nodehostab` inputs' descriptions say they stand down for `prioritycost`; the recalled scheduler facts are marked recalled and
  the base 6 is said as run 490's record; the victim disposes what it owns. Validated again on this bench: the solution built whole,
  `ModuleRuleTests` with `SettingsGateTests` (12), `HlslBuildTests` (6, `PLAYMAP_DXC_DIR` named before the build) and
  `InstallerTermsTests` (5) green; the probe's copy built without warning; `legs` (4 s legs) every leg ok, logs empty,
  `gen0_collections` 0; `read` again byte for byte the same; a leg's row marked broken read back as `high-n (broken: ...)` in both
  tables, the two sums at `summary.csv`'s end; `read` into a path that is a file ended `failed: ...`, exit 1; and a scratch copy
  made to fail after its burner was ready ended exit 1 with no victim or burner process left running.
- Open:
  - The probe is built only by the dispatched job: a change under `src/` to `MachineSettings`, `IMachinePlatform.ClaimProcess`,
    `CreateTimer` or `TimerMode`, `RuntimeDeadlineTimer` or `NullMachinePlatform`'s constructor breaks it unseen until the next
    `prioritycost` dispatch (as `tools/hang-probe` is exposed). A later batch could build the copy in the Linux test job, or a fence
    could compile it.
  - A frame's exact processor share on Windows: `QueryThreadCycleTime` per frame, with the calibration recording one frame's work in
    cycles, would tell a late frame from a slow one frame by frame; not built here (the window's sums stand in).
  - The dispatch itself: not run from this bench (a `workflow_dispatch` with `prioritycost` on the working branch, after the push;
    put to the owner's allowance for runs or asked). Not proven until it runs: the PowerShell (the copy, the build with
    `PlayMapCheckout` on Windows, `Invoke-WithDeadline`, the sampler per leg), the Windows class claim and read-back through
    `WindowsMachinePlatform.ClaimProcess` in the burner, the victim's Normal set from Below Normal, `GetThreadTimes` through
    `LibraryImport`, the high-resolution timer's kind (`TimerMode` reads `high` in `victim.csv`), and the sampler naming the probe's
    processes `PlayMap.PriorityProbe#n`.
  - The owner's calls, none taken: the node's default priority class; a processor floor under a HIGH process; cores minus one for
    the pools (and HAP's AboveNormal workers); whether a headless node draws outputs nobody sees; whether an overrunning render loop
    yields; the supervisor's and the desk's class. The job's table is read for them as above; one run is n=1 in a fixed order, so a
    second dispatch (or the legs repeated in another order in one job) is what tells run-to-run spread, also the owner's to allow.
  - Not measured by any leg: the GPU class claim's effect, MMCSS on the burner's threads, CPU sets, HAP's AboveNormal workers, a real
    render loop or decode as the burner, a desk with a window in the foreground, and Windows 11's client scheduling.

## Integrator notes from the round-2 fix batch (fix-preflight-priority-leak)

- Done: test-only, no file under `src/`, on the owner's answer 2 of 2026-11-18 ("PlayMap's Windows stall, after run 490's three
  legs", in Stagewatch's `docs/ecosystem/owner-answers.md`): `PreflightMachineTests`' leak of HIGH into the shared Engine test host,
  "Fix it after the mend": test-only, strictly after the NodeHost mend has landed and run green, watched over the next Windows runs.
  The condition is met: run 491 (the push of 7ffde5c6, fix-ci-nodehost-mend) ran the Windows job green, 1,369 Engine tests passed, in
  the order that used to stall (`NodeHostTests`' PING test ended at 19:16:13, before
  `PreflightMachineTests.OffWindowsStateAndPreflightSayThePlatformSeamIsWindowsOnly` ended at 19:17:02); its node host row recorded
  the test host BelowNormal at the start and at the kill, the child High on llvmpipe with its output not enabled, NodeHost 4.2 s, no
  probe gap; the step's pwsh and its parent `Runner.Worker.exe` both read BelowNormal, base 6 (where the test hosts' base 6 comes
  from). The leave: `tests/PlayMap.Engine.Tests/Machine/PreflightMachineTests.cs`, one helper beside it
  (`tests/PlayMap.Engine.Tests/Machine/HostProcessState.cs`, new), README's Build section only where it describes the host's class
  (nothing there is made untrue: it says a stall needs the test host below the child's class and that the node host row records
  the host's class, both still so; the line "put the Engine test host at base 8 when it was at 13" is about a past run's reading;
  README is not edited), and this entry. `NodeHostTests.cs` and `NodeExe.cs` were not needed (the fence sits in the claiming test).
  `PlatformCallsTests.cs` is read, not edited. Nothing outside the leave was edited.
  - (1) Every Engine test that makes a real process-wide claim on the shared test host on Windows. Read: every `MachineParts`
    construction, `ClaimProcess` call, `WindowsPlatformProject`/`WindowsMachinePlatform` use, `EngineParts.Standard()` use and
    in-process `EngineEntry` run in `tests/PlayMap.Engine.Tests` and `tests/Shared`. ONE test does:
    `PreflightMachineTests.OffWindowsStateAndPreflightSayThePlatformSeamIsWindowsOnly`, `new MachineParts(null)` then `Configure`,
    which on Windows composes `WindowsPlatformProject.Create` and calls `ClaimProcess(MachineSettings.Default)` on the process it runs
    in (`MachineParts.cs` 65 to 73). The others, each read: `DeadlineThreadTests` and `RenderThreadClaimTests` compose
    `new MachineParts(node, FakePlatform)`; `MachineRig` (every other `PreflightMachineTests` test, `MachineVerbTests`, including its
    `rig.Recorded.ClaimProcess` at 134) composes its fake platform; the `EngineParts.Standard()` users (`FenceStackGainsTests`,
    `OpsHostTests`, `InstallPartsTests`, `DeadlineThreadTests`, `QuarantineRenderTests`, `ShadersExtensionTests`, and the
    `Assert.Contains` readers) take other factories by reference and never `MachineParts.Factory`; `HostLifecycleTests` runs
    `EngineEntry.RunAsync` in process on `EngineParts.Bare` (no machine part); `OptimiseWorker.Run` and `ShaderWorkerMain.Run`, the
    only other writers of a process's class in `src/`, set their own class and run only in their child processes, never in the
    test host; `NodeHostTests` reads the host's class and sets nothing. Process-wide but not a platform claim: `GcShowHook`
    (`GCSettings.LatencyMode`) acts only on ARM and puts the mode back on disarm; this test never arms.
  - (2) What the claiming test's `Configure` and `StartAsync` leave on the host on Windows (`WindowsMachinePlatform.ClaimProcess`,
    `PriorityClass`, `Qos`, `GpuPriority`, `KeepAwake`, `ClaimThread`), and what is now put back:
    - The priority class, HIGH (`SetPriorityClass`). The product has no release of a process claim: `IMachinePlatform` has only
      `ClaimProcess`, and `WindowsMachinePlatform.Dispose` lets go of keep-awake alone. So the test reads the class before
      (`Process.PriorityClass`, through a fresh process object each time, since one object keeps the class it read first) and sets
      it back after with `Process.PriorityClass`. Put back.
    - QoS, HighQoS with every timer request honoured (`SetProcessInformation(ProcessPowerThrottling)`, control mask
      `ExecutionSpeed | IgnoreTimerResolution`, state 0). Read before with `GetProcessInformation` and set back to the state read
      (on a host nothing claimed: control 0, "auto", Windows' own throttling) through the same call the platform makes. Put back
      when the read before answered; where Windows does not answer that read the part is neither set nor compared, and STAYS as the
      claim left it (named in Open).
    - The GPU scheduling class, `normal` by default (`D3DKMTSetProcessSchedulingPriorityClass`, 2). Read before with
      `D3DKMTGetProcessSchedulingPriorityClass` and set back only where it reads otherwise after (with the default settings it
      normally reads the same). Put back where the read answers.
    - Keep-awake (a power request, display and system required): the default project's one output is an enabled display output and
      AWAKE is on by default, so on Windows `StartAsync` holds it. Released through the product's own door (`MachineParts.DisposeAsync`
      lets go of its hold and disposes the platform), which the test called only at its end; it is now in a `finally`, so a failing
      assertion no longer leaves the power request held for the rest of the host's life.
    - The render and decode thread claims (thread priority, MMCSS, CPU sets, thread throttling) on the test's own threads: disposed
      by their `using`, as before, inside the `try`. `WindowsThreadClaim`'s own comment says it reverts the priority, CPU sets and
      throttling through the thread handle it duplicated, whichever thread disposes it; that is the product's word, not observed on
      the runner, and Windows' answer to leaving the MMCSS task (`MmcssReverted`, internal to Platform.Windows) is not read by this
      test (named in Open).
    - Not claims, said so they are not mistaken for one: the identity and capability reads load system modules (DXGI, gdi32, NVAPI
      where an NVIDIA adapter is) and leave them loaded, and make and dispose one high-resolution timer; `SeIncreaseBasePriority` is
      enabled only for a `realtime` GPU class, never by the default settings. Nothing of these can or needs to be put back.
    - So from this batch on EVERY Engine test on the Windows runner runs at the runner's own class (Below Normal, base 6, as run 491
      recorded for the step's pwsh, its parent and the test host), with Windows' own throttling and the host's own GPU class,
      except while the claiming test itself runs (below). Before it, every Engine test that ran after this one in its host ran at
      HIGH with HighQoS, which depended on test order (runs 484, 485, 486 and 489 had it before `NodeHostTests`; 480, 482, 483,
      487 and 488 after). A timing-sensitive test that only ever passed at HIGH may now fail.
  - (3) The fence, in the claiming test itself (the smallest: no fixture, no collection, no order): it reads the host's state
    (`HostProcessState.Read`) before `Configure`, wraps the test's whole body in `try`, and in the `finally` disposes the part and
    then, in an inner `finally` so a throwing dispose cannot skip it, puts back the state it found (`HostProcessState.PutBack`, which
    returns what reads after). After the `finally`: on Windows it asserts the default claim moved the host to High while the body
    ran (read just after `Configure`), so the fence is never vacuous there; on every OS it asserts that what reads after equals what
    was found, part by part, every part read before ("the test host reads as it was found once the claiming test ends: found ...,
    after ..."). The test's own assertions are unchanged and in their order; it still claims through `MachineParts.Configure`; the
    engine is now disposed at the end of the `try`, before the part (it was after), which reads nothing of the part. Why a later
    test cannot see a half-restored host: the put back runs synchronously inside the test method's `finally`, before the test's task
    completes, and xUnit starts no later test of this class until it has; the class is one `SetPriorityClass`, and the three parts
    are set one after another in the same call. What the fence does NOT close: xUnit runs collections in parallel, so a test of
    another class running at the same moment sees the host at High while this test's body runs (run 489: 0.77 s); that window was
    there before and is not widened. If `NodeHostTests` overlaps it, its child is started from a High host (it starts at Normal,
    base 8, and claims High itself, as run 489 recorded) and the host then drops back below it while the child lives; with
    fix-ci-nodehost-mend's child drawing nothing (0.03 processors steady, run 490 leg C) that order is the one run 491 already ran.
    Off Windows the null platform claims nothing, so the fence holds there without proving the Windows path (its comment says so).
    Mutations on this bench (Linux, root, so the class can be raised by hand; each in a scratch edit, restored and rebuilt): M1, the
    class set to High by hand right after `Configure` with the put back in place: green; M2, the same with `PutBack`'s class set
    switched off: red, "the test host reads as it was found once the claiming test ends: found class Normal, QoS unread, GPU class
    unread, after class High, QoS unread, GPU class unread"; M3, no change by hand with the class set still off: green, which is
    the point: Linux cannot show the Windows claim. The Windows job, read after the push, is the proof of the Windows path (the
    held-at-High assertion and the fence, and the QoS and GPU reads and sets, none of which run here).
  - (4) `tests/PlayMap.Platform.Windows.Tests/PlatformCallsTests.cs`, read, not edited (outside the leave). Five `[WindowsFact]`
    tests claim through a `WindowsMachinePlatform` of their own on that suite's test host, each disposed with `using` (which lets go
    of keep-awake only): `EveryProcessClaimAnswersAndTheThrottlingStateReadsBackAsSet` (89 to 104: the default, then `normal` with
    QoS `auto`, then the default again), `EachRolesThreadClaimAnswersAndItsDisposeRevertsThePriority` (136),
    `ASecondClaimOnAClaimedThreadJoinsItAndTheLastHolderReverts` (195),
    `EveryWordHandedToThePlatformReachesTheNextHoldTimerAndThreadClaimAndTheFacts` (224: the default with AWAKE off, so HIGH and
    HighQoS still), `TheIdentityAndTheFactsAnswerOnThisMachine` (339). Each ends on the default claims, so once the first of them has
    run, whichever xUnit orders first (xUnit 2 orders a class's tests by their case id, not their place in the file: recalled, not read), that host is
    left at HIGH, HighQoS (execution speed and timer resolution controlled, none throttled) and GPU class normal for the rest of its
    life. Under it run: the PlatformCallsTests tests ordered after that one, among them
    `AThousandWaitsOfOneMillisecondOnEachWaitAreTimedAndRecordedWithNoCeiling` (297), whose two distributions go to the job's
    evidence and are then taken at HIGH rather than at the runner's class, and the thread-claim tests' "priority put back as it
    was" reads, made in a HIGH process; and every test of the suite's other classes that runs at the same time or after
    (`CapabilityTests`, `CpuSetTests`, `DeliveryClaimTests`, `EditionRowTests`, `IdentityTests`, `LatenessTests`, `NetworkRowTests`,
    `PlatformLayoutTests`, `PlatformPolicyTests`, `PlatformProjectTests`, `PreflightMachineRowTests`, `WindowsTextTests`), all of
    them pure tests of tables, fakes and readings with no timing bound (`LatenessTests`' one Windows test probes a lock's first
    wait, no time). No product behaviour is asserted under a borrowed class there, but the waits evidence is.
- Tests: `PreflightMachineTests.OffWindowsStateAndPreflightSayThePlatformSeamIsWindowsOnly` (the body in a `try`; the part disposed
  and the host's state put back in the `finally`; on Windows the claim seen at High; on every OS the host as found after);
  `HostProcessState` (new, test-only: the class on every OS; on Windows the throttling state and the GPU class through
  `LibraryImport` from the system directory, the same calls `WindowsMachinePlatform` makes, each null where Windows does not
  answer; `PutBack` sets back only what reads otherwise, the class last, and never throws on a refused set: the read after says
  so). Mutations M1 to M3 above. Validated on this bench (Linux, SDK 10.0.404, the variables `tools/setup-dev.sh start` prints, the
  scheduling probe and the node host variables unset): the build whole (`dotnet build PlayMap.sln -c Debug -v q`, the first a
  whole rebuild, no warning, nothing reported by 10.0.404's analysis); `PreflightMachineTests` (6) green; the Engine classes that
  fence allocations, threads or handles (`EngineFenceTests`, `DeadlineThreadTests`, `RenderThreadClaimTests`, `AirAudioTests`,
  `AlignHostTests`, `ArtNetInTests`, `CursorTests`, `DeviceLockHostTests`, `FactsSignalTests`, `FxHostTests`, `HostNetworkTests`,
  `OmtLoopbackTests`, `RenderHostLockTests`, `RenderHostTests`) with `PreflightMachineTests`: 71 green; the whole Engine suite in
  six parts naming its 1,372 tests once, green: Align to Facade (Align, Audio, Companion, Content, Control, Decode, Facade) 309;
  Fleet to Hot (Fleet, Fx, Host, Hot) 171; Install to Presentation (Install, Led, Machine, Optimise, Phone, Presentation) 209 and 2
  skipped; Rendering to Spine (Rendering, Shaders, Show, Spine) 324 and 4 skipped; Sync to Wall (Sync, Timecode, Undo, VideoIo,
  Wall) 183; every other namespace 170. `ContentHostTests.ARoutedGeneratorDrawsOnItsItemsTimeAndAStingReachesTheFrame` and
  `HostNetworkTests.ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt`, known to fail on this bench now and
  then, passed in these runs.
  - The review (three low items, all paper; no code changed in the fold-in): the watch items now say a High cell or a base-13 row
    read inside the claiming test's own body is the parallel window and is read against its times in the `.trx` first; the
    collection that would close that window is written under Open with its design and why it is not made here (the review offered
    it as optional; it also moves the claiming test to the end of the host's run); (2) no longer states the thread claims' revert
    as observed, and the render claim's crossing of an await, with the MMCSS answer unread, is a line under Open.
  - The committing stage, once after the fold-in (Linux, SDK 10.0.404, the variables `tools/setup-dev.sh start` prints, the
    scheduling probe and the node host variables unset): the build whole, no warning; `PreflightMachineTests` with the Engine fence
    classes above, 71 green; M2 again (the class raised to High by hand after `Configure`, `PutBack`'s class set switched off): red
    on the fence, "found class Normal, QoS unread, GPU class unread, after class High, QoS unread, GPU class unread"; M1 (the class
    set back on, the raise kept): the class's 6 green; both files then restored byte for byte and the tree rebuilt. The whole
    Engine suite in six parts naming its 1,372 tests once (the namespace is `Tc`, not `Timecode`, so it is counted in the fifth
    part here): Align to Facade 309; Fleet to Hot 171; Install to Presentation 209 and 2 skipped; Rendering to Spine 324 and 4
    skipped; Sync, Tc, Undo, VideoIo, Wall 209; the root namespace 144; all green but the first part, where
    `ContentHostTests.ARoutedGeneratorDrawsOnItsItemsTimeAndAStingReachesTheFrame` failed "no GPU time reached STATE" (30 s, at
    `ContentHostTests.cs` 44 from 64 and 71) in both runs with this batch, and in one of three runs with the batch stashed (the
    tree rebuilt at the branch's head, 15499771) in the same words at the same lines; the other 308 green
    each time. The part's filter names none of `Machine`, so no line of this batch runs in it; the failure is the one this file
    has recorded since fix-ci-nodehost-measure (cause not named, it needs the whole part's company), outside this leave, not
    touched. `HostNetworkTests`' known failure did not occur.
- Files: `tests/PlayMap.Engine.Tests/Machine/PreflightMachineTests.cs`, `tests/PlayMap.Engine.Tests/Machine/HostProcessState.cs`
  (new), this entry. No file under `src/`, no csproj, README unchanged.
- What to watch in the next Windows runs (each one read; a failure is read, never retried or widened, and no bound is moved to
  make it pass):
  - The fence in the Windows job: `OffWindowsStateAndPreflightSayThePlatformSeamIsWindowsOnly` green says the host went to High and
    came back to what it was found at, the class, the throttling state and the GPU class each; red names each part found and after.
  - The node host row's `host_priority_class_start` and `host_priority_class_kill` cells: BelowNormal in every run whichever test
    ran first, except a cell read while `OffWindowsStateAndPreflightSayThePlatformSeamIsWindowsOnly`'s own body runs (about 0.8 s,
    the parallel window in Open), which may read High (before this batch they read High whenever the claiming test had run first in
    that host).
  - The machine sampler's base for the Engine test host: 6 in every row of the run, except a row sampled while that test's own body
    runs, which may read 13 (before: 6 then 13 from the claiming test on, as run 489's sampler showed).
  - A High cell or a base-13 row is read first against that test's start and end times in the Engine `.trx`: inside its body it is
    the window, not the mend failing; outside it, it is a finding.
  - The scheduling probe's episodes and gaps (`tools/probe-read.py` over the Engine probe file with its `.trx`): a test that now
    runs at base 6 where it used to run at 13 may show waits it did not; any new red test, in the Engine suite or beside it, is
    read against the probe and the sampler before anything is changed, and said.
- Open:
  - `PlatformCallsTests` leaves its own Platform.Windows test host at HIGH, HighQoS and GPU class normal from its first claiming
    test on (4 above). Outside this leave; the same `HostProcessState` shape (a copy, since the two suites share no helper) with a
    `finally` in each of the five tests, or one class-level fixture, would put it back. The owner's to allow.
  - The product has no release of a process claim (`IMachinePlatform.ClaimProcess` has no inverse; `WindowsMachinePlatform.Dispose`
    lets go of keep-awake only), so a test that claims puts the class back itself. Whether a node, or a platform that is disposed,
    should hand back the class, QoS and GPU class it claimed is a product question, the owner's (with answer 4, "No change; measure
    first"); nothing is changed here.
  - The parallel window: while the claiming test's body runs (about 0.8 s), tests of other classes running at the same time see the
    host at High. That window was there before and is not widened. The smallest close, inside this leave and the project's own
    shape: `[Collection(Name)]` on `PreflightMachineTests` with `[CollectionDefinition(Name, DisableParallelization = true)]`, as
    `GcShowTests.cs` 136 and five other Engine collections do (xUnit 2 runs such collections after the parallel ones, so no test of
    another class would see the host at High; about four lines, no assertion changed, all six tests of the class serial). Not made
    here: it also moves the claiming test to the end of the host's run, a change of order in the run whose orders are being watched,
    and the review offered it as optional; the owner's or a later batch's to take. The other way, composing the test on a fake
    platform, would stop it proving the real platform's STATE and preflight rows on Windows.
  - The render claim crosses an await: it is made on an xUnit worker thread before `await parts.StartAsync(...)` and disposed after
    the test's last await, possibly on another worker, so until then the first worker may run other tests' work with the render
    claims (AboveNormal, MMCSS Games, the critical CPU set) on it. Behaviour from before this batch, not changed. Whether the MMCSS
    task is left when the dispose runs on another thread (`WindowsThreadClaim.MmcssReverted`, internal) is unread on the runner.
  - Where Windows does not answer `GetProcessInformation(ProcessPowerThrottling)` before the claim, the QoS part is not put back
    (it cannot say what it was) and stays at HighQoS for the rest of the host's life; where `D3DKMTGetProcessSchedulingPriorityClass`
    does not answer, the GPU class is left as claimed (`normal` by default). Whether either happens on the runner is not read here
    (no run's record of those reads was read for this batch). Not proven until a Windows run: the three reads and sets through `LibraryImport`, and that the fence is
    green there.
  - The installer job's libvmx build (run 491: a newer runner image whose standard library refuses the image's LLVM 20): the
    owner's, not touched here.

## Integrator notes from the round-2 fix batch (fix-ci-libvmx-clang)

- Done: CI only, no file under `src/` or `tests/`, on the owner's answer 1 of 2026-11-21 (Stagewatch's
  `docs/ecosystem/owner-answers.md`, its last entry: "libvmx's compiler on CI: prefer Visual Studio's own clang (the one its standard
  library is built for), print its version, and fail with words if the component is absent; no fallback to the runner's LLVM on the
  PATH"). The leave: `.github/workflows/build.yml`, the `tools/*.ps1` that choose a clang (none did; `tools/ci-clang.ps1` is new and
  is the one that does now), README's Build section where it names the Windows compiler, and this entry. Nothing outside it was
  edited (Open names what is left there).
  - The defect, run 491 (the push of 7ffde5c6): the installer job RED at its step `libvmx (OMT's codec, beside the exe)`,
    `error STL1000: Unexpected compiler version, expected Clang 22 or newer`, on runner image `windows-2025-vs2026` 20261116.315.1
    (Visual Studio Enterprise 2026 18.12.12405.243 at `C:\Program Files\Microsoft Visual Studio\18\Enterprise`, MSVC 14.52.37025,
    the image's own LLVM 20.1.8 at `C:\Program Files\LLVM\bin` first on the PATH; the image also lists Visual Studio's components
    `Microsoft.VisualStudio.Component.VC.Llvm.Clang` and `VC.Llvm.ClangToolset` and the side-by-side toolset VC.14.44.17.14.x86.x64).
    The same run's windows job drew the older image 20261103.298.1 and built its doubles with the PATH's `clang version 20.1.8`
    (`InstalledDir: C:\Program Files\LLVM\bin`, its log's lines 461 to 464), green. Both Windows steps that chose a clang took the
    first one on the PATH and fell back to Visual Studio's only when there was none, so on an image whose Visual Studio's standard
    library is newer than the image's own LLVM, the PATH's clang is the one taken and the one the STL refuses; the installer job
    ships the `libvmx.dll` that clang builds.
  - Why Visual Studio's own clang is the one its STL accepts: the STL checks the compiler itself (`STL1000`, "expected Clang 22 or
    newer" in the 14.52 toolset's words, as run 491 quoted it), and Visual Studio's C++ Clang component is the clang that Visual
    Studio release installs beside that toolset, so the STL names the clang that Visual Studio ships. Read from the STL's own check
    as the run quoted it and from what the component is; the STL's header is not on this bench, and the clang version Visual Studio
    18.12 installs is not read here (the next run prints it, below).
  - The mend, one text for both steps: `tools/ci-clang.ps1`, which the windows job's step (now `The native test doubles' compiler
    (Visual Studio's own clang)`) and the installer job's `libvmx` step each call. A script and not a YAML anchor because the two
    steps do different things with the compiler (one names it to the later steps through `PLAYMAP_CLANG`, `PLAYMAP_CLANGXX` and
    `PLAYMAP_NATIVE_REQUIRED`, the other compiles libvmx with it), so an anchor would have split each into two steps, and the tree's
    other CI helpers (`ci-stamp.ps1`, `ci-d3d12.ps1`, `ci-tests.ps1`) are scripts the steps call. The script: vswhere
    (`-latest -products * -requires Microsoft.VisualStudio.Component.VC.Llvm.Clang`, `installationPath` and `installationVersion`);
    `VC\Tools\Llvm\x64\bin\clang.exe` and `clang++.exe` there; prints `clang++ --version`; names the MSVC toolset the clang compiles
    against (a toolset `VCToolsInstallDir` names, else a `cl.exe` on the PATH, else the instance's default,
    `VC\Auxiliary\Build\Microsoft.VCToolsVersion.default.txt`, else the newest folder under `VC\Tools\MSVC`, each said with its
    source); writes one line to the job's step summary (`<label>: <clang version> (<path>), Visual Studio <version> (<path>), MSVC
    <toolset> (<source>), runner image <ImageOS> <ImageVersion>`), so every run records which compiler built the doubles and which
    built the shipped libvmx; and returns the two paths. Absent vswhere, the component, either binary or any MSVC toolset, it
    throws words naming the component and the image; it never looks at the PATH for a clang. Nothing else in either step changed:
    the same libvmx flags and output (`vmx/libvmx.dll`), the same three environment names, the same `$LASTEXITCODE` check.
  - Every other compiler chooser on Windows, read (`git grep -i` for clang, gcc, cl.exe, cmake, cc, vswhere, msbuild and nmake over
    `.github`, `tools`, `installer`, `bench`, `build`): none. The HLSL and Direct3D 12 steps compile with DXC from NuGet; Mesa,
    FFmpeg and SPIRV-Tools are pinned prebuilt binaries; the hang probe and the priority probe are C#; `dotnet msbuild` is only read
    for properties. The one remaining exposure is the tests' own fallback: `tests/PlayMap.Media.Tests/Video/NativeBuild.cs` takes
    `clang` / `clang++` from the PATH on Windows when `PLAYMAP_CLANG` / `PLAYMAP_CLANGXX` are unset. On CI they are always set by the
    windows job's step before its Test step and its Direct3D 12 leg (the step has no condition), and no other Windows job runs the
    Media suite (`nodehostab` builds the Engine tests alone; `installer` runs the installer's and the licence tests); on a person's
    Windows machine the fallback has the same exposure (outside this leave, Open). The Linux job's `cc` and `clang++` are untouched.
- Tests: no test names the two steps' text; the ones that read `build.yml` or the tools' scripts, run on this bench (Linux, SDK
  10.0.404, `PLAYMAP_DXC_DIR=/opt/dxc`, `PLAYMAP_FFMPEG_DIR=/opt/ffmpeg9/lib`): the build whole (`dotnet build PlayMap.sln -c Debug
  -v q`, the first a whole rebuild, no warning, nothing reported by 10.0.404's analysis); `HlslBuildTests.TheWindowsJob*` (2, which
  parse the windows job's steps) green; `ModuleRuleTests` with `DxcNativesTests` (22, the latter reading every `*.yml` and `*.ps1`
  of the tree for DXC's validator library) green. The YAML parsed with python3 (`yaml.safe_load`): every job's condition as before
  (test, windows, installer, hangproof, nodehostab, prioritycost), the two steps' text as written, `nodehostab`'s anchored steps
  resolved; no other job's script names a clang. There is no PowerShell and no actionlint on this bench: `tools/ci-clang.ps1` and
  the two steps were read line by line twice (the second read found `"$image:"`, which PowerShell reads as a drive-qualified
  variable and refuses, now `${image}:`, and a version filter `[version]` could not parse, now one to four parts); the script has
  never run, and the next push's two Windows jobs are its first run.
- Files: `.github/workflows/build.yml` (the two steps), `tools/ci-clang.ps1` (new), `README.md` (Build: the Windows job's doubles'
  compiler and the installer job's libvmx compiler), this entry.
- What to watch on the next push (each read; a failure is read, never retried or widened):
  - Both Windows jobs' summaries carry the line: the clang version, Visual Studio's version and the MSVC toolset, and the image. The
    installer job's line is the record of which compiler built the shipped `libvmx.dll`. The line names the compiler chosen and is
    written before libvmx is compiled; the step's green is what says the DLL was built by it. A summary that cannot be written is a
    `::warning::` in the log, never a red step (the log carries the line either way).
  - The installer job's libvmx step green on image 20261116.315.1 or later; red with `STL1000` from Visual Studio's own clang would
    say the reading above is wrong (the component's clang older than the STL asks), and is put to the owner, not mended by a
    fallback.
  - The windows job's doubles are now built by Visual Studio's clang where run 491's image built them with the PATH's LLVM 20.1.8:
    the Media suite's native-double tests (the fake NDI runtime, OMT through libvmx) are the ones to read if they change.
- Open:
  - Proven only on the image a job draws: the jobs print the version from the next push on, and the newer image is proven only once a
    job draws it (run 491 shows the two jobs of one run can draw different images). The owner's to watch.
  - The order in which the clang's MSVC driver picks a toolset (`VCToolsInstallDir`, a `cl.exe` on the PATH, the newest Visual Studio
    instance's default) is recalled from LLVM's driver, not read here; `VCINSTALLDIR` is not looked at. Where an image holds two
    Visual Studio instances, vswhere's `-latest` and the clang's own pick of an instance could differ; the `windows-2025-vs2026`
    image's list was not read for a second instance. The summary line says what the script found, not what the clang chose; in its
    `VCToolsInstallDir` and `cl.exe`-on-the-PATH branches the toolset it names can belong to another instance than the one vswhere
    chose (no folder under that instance is checked there). Neither is set on a hosted runner, so CI does not take those branches.
  - Outside this leave, now not quite true and not edited: `docs/ROADMAP.md` line 29 ("on Windows with the runner's LLVM clang") and
    line 594 ("with the runner's clang"), `docs/VIDEO.md` line 104 ("on the Windows CI job, the runner's LLVM with the upstream
    export list") and line 117 ("with the runner's clang on Windows"), the doc comment of
    `tests/PlayMap.Media.Tests/Video/NativeBuild.cs` lines 6 to 10 ("the LLVM clang the runner carries"), the summary of
    `tests/PlayMap.Media.Tests/Video/VmxBuild.cs` line 11 ("the Windows runner's LLVM") and the build line of
    `tests/native/fake_ndi.c` line 7 ("(Windows, the runner's LLVM)"); each would say Visual Studio's own clang
    (`tools/ci-clang.ps1` on CI). `NativeBuild.cs`'s fallback to the PATH's `clang` when the variables are unset (above) keeps
    the exposure on a person's Windows machine; making it fail closed there, or find Visual Studio's clang itself, is a test
    change for the owner or a later batch.
  - No test fences the mend: `HlslBuildTests.TheWindowsJob*`, `ModuleRuleTests` and `DxcNativesTests` read `build.yml` and the
    tools' scripts but not the clang steps, so they pass with the old PATH-first choosers too, and a later edit that put back a
    `Get-Command clang` or a second chooser would stay green. The design, for a later batch whose leave holds a test (tests are
    outside this one's): a workflow test in `HlslBuildTests`' style that parses `build.yml` and holds (1) the windows job's
    doubles step and the installer job's `libvmx` step each call `./tools/ci-clang.ps1`, and no other step names a clang; (2) no
    `*.yml` under `.github` and no `tools/*.ps1` names `Get-Command clang` (or `clang.exe` / `clang++.exe` outside
    `ci-clang.ps1`); (3) `ci-clang.ps1` calls vswhere with `-requires Microsoft.VisualStudio.Component.VC.Llvm.Clang` and has no
    `Get-Command clang`.

## Integrator notes from the round-2 fix batch (fix-test-isolation-leftovers)

- Done: test-only, no file under `src/`, on the owner's answer 3 of 2026-11-21 (Stagewatch's `docs/ecosystem/owner-answers.md`, its
  last entry: "the six other test fakes with the same accept race; `PlatformCallsTests` putting its test host back as found;
  `PreflightMachineTests` in a serial collection (the run order it changes no longer decides the host's class); and the race in
  `HostNetworkTests`' fake desk if a deterministic reading confirms it"). The product's default priority class and every other product
  call stay as they are. The leave as edited: `tests/PlayMap.Engine.Tests/Machine/PreflightMachineTests.cs`; `HostProcessState.cs`
  moved (git rename) to `tests/Shared/HostProcessState.cs`, linked into the Engine and Platform.Windows suites, no second copy;
  `tests/PlayMap.Platform.Windows.Tests/PlatformCallsTests.cs` and its csproj; the fake desk's file (below); `tests/PlayMap.Net.Tests/LinkTests.cs`;
  `tests/PlayMap.Net.Tests/StagewatchLinkTests.cs`; `tests/Shared/FakeMediaPeer.cs`; `tests/PlayMap.Supervisor.Tests/Install/FakeEngine.cs`;
  `tests/PlayMap.Engine.Tests/Host/HostNetworkTests.cs`; one shared helper (`tests/Shared/Accepts.cs`, new) with its one fence file
  (`tests/PlayMap.Net.Tests/AcceptsTests.cs`, new); this entry. Two readings of the leave, said so the review can check them: the leave
  names `tests/PlayMap.Engine.Tests/Rendering/HostRig.cs` for `FakePatternsDesk` "about 408-424", but that file (the render host's rig,
  224 lines) holds no accept loop and no fake desk; `FakePatternsDesk` is in `tests/PlayMap.Engine.Tests/Host/HostRig.cs` at those
  lines (as fix-ci-nodehost-mend's Open names it), and item 4's mend lives in the same class, so that file was edited and
  `Rendering/HostRig.cs` was not. And a shared file in `tests/Shared` reaches a suite only through a `<Compile Include ... Link>` in its
  csproj (the leave's own words for `HostProcessState`), so the Engine, Net and Supervisor test csproj files each gained one such
  ItemGroup (Engine: `HostProcessState.cs` and `Accepts.cs`; Net: `Accepts.cs`, for `FakeMediaPeer` and the fakes; Supervisor:
  `Accepts.cs` and `<Using Include="PlayMap.Tests" />`) and nothing else; the Platform.Windows csproj (in the leave) gained the
  `HostProcessState.cs` link and `AllowUnsafeBlocks`, which the generated `LibraryImport` marshalling needs (every other test project
  that compiles it sets it). Nothing else outside the leave was edited.
  - (1) `PreflightMachineTests` in a serial collection. `[Collection(PreflightMachineCollection.Name)]` on the class and
    `[CollectionDefinition(Name, DisableParallelization = true)]` beside it, as `GcShowTests.cs` 136 does; the claiming test's fence
    and every assertion are as they were. What it does to the run's order: xUnit 2 runs the collections that may run in parallel
    first and then each collection that disables parallelization, one at a time, alone (recalled from xUnit's assembly runner, not
    read in its source), so the six preflight tests now run after every parallel Engine collection, `NodeHostTests` included, among
    the other serial collections (`render host`, `GcShowCollection`, `SeamHostCollection`, the survey, anchor and stage-resource
    collections), and no test of another class runs while the claiming test holds the host at the default claims (the 0.8 s window
    fix-preflight-priority-leak left Open is closed). Why the new order no longer matters for the host's class: since d27c894c the
    claiming test puts the class, QoS and GPU class back in a `finally` before its task completes and fences it (run 494: all three
    jobs green, the node host row read the Engine test host BelowNormal at the start and at the kill, the sampler read it at base 6 in
    all 759 rows), so whichever test comes first, every other one meets the host at the runner's class.
  - (2) `PlatformCallsTests` puts its test host back. Read: five tests claim the process's claims through a `WindowsMachinePlatform`
    of their own (`EveryProcessClaimAnswersAndTheThrottlingStateReadsBackAsSet`, the default, then `normal` with QoS `auto`, then the
    default; `EachRolesThreadClaimAnswersAndItsDisposeRevertsThePriority`; `ASecondClaimOnAClaimedThreadJoinsItAndTheLastHolderReverts`;
    `EveryWordHandedToThePlatformReachesTheNextHoldTimerAndThreadClaimAndTheFacts`, the default with AWAKE off; and
    `TheIdentityAndTheFactsAnswerOnThisMachine`); `AThousandWaitsOfOneMillisecondOnEachWaitAreTimedAndRecordedWithNoCeiling` makes a
    platform and a high-resolution timer and claims nothing process-wide; `EachConnectedNetworkNamesTheAdaptersItsConnectionsGoThroughWithTheirAddresses`
    makes no platform; no other class of that suite makes a real platform. Each claiming test now runs its body through one helper,
    `Claiming(settings, body)`: it reads the host (`HostProcessState.Read`), makes the platform and its first claim, reads the host
    again, runs the body, disposes the platform (keep-awake let go) at the end of the `try`, and in the `finally` puts back what it
    found (`HostProcessState.PutBack`, the same type and calls the preflight test uses); after it, on Windows, it asserts the claim moved
    the host to High (every caller's first claim asks the default HIGH, so the fence is never vacuous), and that the host reads as
    found, part by part, every part read before. The class is in `PlatformCallsCollection` (`DisableParallelization = true`), so its
    seven tests run alone, after the suite's parallel classes. Their bodies and assertions are as they were, inside the lambda.
    - Which later tests ran at HIGH before, read from the Platform.Windows `.trx` of runs 491, 492 and 494 (the same order in all
      three; xUnit 2 orders a class's tests by their case id, which this batch does not change, recalled): `AThousandWaits...` ran
      FIRST (14.0, 13.7 and 13.8 s), before any claim, at the runner's class (BelowNormal, base 6) with Windows' own throttling, and
      overlapped only the last 0.05 s of the other classes; then `EachRolesThreadClaim...` (the first claim: from here the host was at
      HIGH, HighQoS and GPU class normal), `ASecondClaim...`, `EachConnectedNetwork...`, `TheIdentityAndTheFacts...`,
      `EveryProcessClaim...` and `EveryWordHandedToThePlatform...`; every other class of the suite had ended about 14 s before the
      first claim. So the brief's "AThousandWaits ran at HIGH" did not happen in those runs (it would have only in another order). What
      did run at HIGH: the thread-claim tests' "priority put back as it was" reads after the first (made in a HIGH process),
      `EachConnectedNetwork...` (a reading, no timing), and the three later claiming tests, whose first claim then went from High to
      High (their `high` read back held either way, so no run showed the claim move the class). From this batch every one of them
      starts at the runner's class, and the waits evidence runs alone.
    - What to watch in the next Windows runs: the seven `PlatformCallsTests` green, now after every other class of the suite in its
      `.trx`; a red one with "the claim moved this host to High: found ..., held ..." (a runner that refuses or does not keep High)
      or "the test host reads as it was found once the claiming test ends: found ..., after ..." (a part not put back, named); the
      evidence's two wait distributions against runs 491 to 494 (they were already taken at the runner's class; a change is read
      against the sampler before anything is moved); `EveryProcessClaim...`'s claims table now records a claim from BelowNormal.
  - (3) The six accept loops. Each read: `FakePatternsDesk` in `tests/PlayMap.Engine.Tests/Host/HostRig.cs` and in
    `tests/PlayMap.Net.Tests/LinkTests.cs` (a `Task.Run` loop that looks at the stop and then accepts: it can meet a listener its
    `DisposeAsync` has stopped from its first round); `SilentTlsFront` and `OneMessageStagewatch` (`StagewatchLinkTests.cs`) and
    `FakeMediaPeer` (`tests/Shared`, `while (true)` with no look at the stop), each started synchronously in its constructor, so from
    their second accept on; `FakeEngine` (Supervisor, serving each connection inline) after a served connection. Every one of their
    `DisposeAsync`s asks its token before it stops or disposes the listener, and nothing else stops it. All six now accept through one
    helper, `Accepts.NextAsync(listener, stop)`: the accept itself, `null` for the ends every loop already took (the cancel, the disposed
    listener, the socket's own end) and for `InvalidOperationException` ("Not listening") only when `stop` is asked, the rule
    `FakeTcpServer` holds since 7ffde5c6; the same throw while `stop` is not asked escapes to the fake's owner, as the listener threw
    it. Each loop ends on `null`; each loop's own catch of the three ends went (the helper holds them); `FakeEngine.DisposeAsync`'s
    catch of `SocketException` around its await went too (the only `SocketException` under that await was the accept's, which the
    helper ends), so a fault in it now fails the test. No fake's shape needed a mend in place. The fence, `AcceptsTests` (Net), makes
    the order instead of waiting for it, as `FakeTcpServer`'s fence does with its seam (the helper is the accept call itself, so the
    owner's stop is simply made before the call): the stop asked and the listener stopped, then the accept: `null`; the listener
    stopped with the stop not asked: `InvalidOperationException` escapes (this fences the filter, which `FakeTcpServer`'s own fence
    leaves unfenced); a connection is handed on and a waiting accept ends on the stop. Mutations, each in a scratch edit, rebuilt,
    restored: the filter made never true, the first fails with the runner's own words "Not listening. You must call the Start() method
    before calling this method."; the filter removed, the second fails ("Assert.Throws() Failure: No exception was thrown").
    `BackupPullTests`, `HostFetchStopTests` and `HealthFeedsTests` were not touched (they accept once inline, awaited by the test).
  - (4) `HostNetworkTests.ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt`. Read: after the last pairing the
    link asks STATUS once it pairs (`PatternsLink.AskStateOncePairedAsync`) and takes the answer as a push; the test waited only for live,
    paired and no hold, then pushed blackout false; `FakePatternsDesk` composed the STATUS answer from `State` on its serve task and
    wrote it through the same `StreamWriter` the push wrote through on the test's thread, with nothing ordering the two. An answer
    composed before the push set `State` and written after the push lands blackout true last, nothing pushes again, and the last wait
    (10 s) runs out. Confirmed by a deterministic reproduction (a scratch copy of the test, removed): a seam on the fake that holds the
    second pairing's STATUS, read, until the test has pushed, and the answer composed before the hold as the fake did: the node ended on
    blackout true after the desk's last word, false, in 2 of 2 runs ("the held answer's blackout true landed and stands"); with the
    mend below the same scratch passed. The mend, both halves: (a) the fake says every line through one lane (a `SemaphoreSlim`, taken
    by the serve task and by `PushAsync`), the STATUS answer composed inside it, so its wire order is the order of its `State` and an
    answer never says a STATE older than a push it follows; it keeps every line it said (`Said`), can hold its next STATUS between the
    read and the answer (`HoldNextStatus`, a `StatusHold` the test lets go; a hold left at the desk's stop ends with it), and
    `StateWith` takes the clip's tag; (b) the test, before the last cut, sets the desk's STATE with its clip tagged `ENCORE` and waits
    for STATE's clip to start with `ENCORE ` (live and paired), which only the STATUS answer can say (the greeting before the pairing
    is set aside, and nothing is pushed), so the answer is taken before the push: it can neither be overtaken on the wire nor be taken
    after the push by the link. The fence, `HostNetworkTests.APushSaidWhileTheStatusAnswerWaitsIsTheStateThatAnswerSays`: the desk holds
    the first STATUS, the test pushes blackout false tagged `ENCORE` while it is held, lets it go, and asserts from `Said` that the
    answer was said after the push and says the push's STATE, then that the node ends with no blackout on the `ENCORE` clip. Mutation
    (the answer composed before the hold, as before this batch): the fence fails, "the answer said after the push says the push's
    STATE: OK @pm4-... {"blackout":true,...,"tag":"VT",...}"; restored, green. No sleep and no loop of runs in the fence.
- Tests: `AcceptsTests` (3, new: `AnAcceptMadeAfterTheOwnersStopEndsTheLoopQuietly`, `AnAcceptOnAListenerStoppedWhileItsOwnerRunsIsAFaultThatEscapes`,
  `AWaitingAcceptEndsOnTheStopAndAConnectionIsHandedOn`); `HostNetworkTests.APushSaidWhileTheStatusAnswerWaitsIsTheStateThatAnswerSays`
  (new) and the mended `ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt`; `PreflightMachineTests` (6) in
  its serial collection; `PlatformCallsTests` (7, Windows only) through `Claiming` in theirs. Validated on this bench (Linux, SDK
  10.0.404, the variables `tools/setup-dev.sh start` prints, the scheduling probe and the node host variables unset):
  - The build: `dotnet build PlayMap.sln -c Debug -v q` whole, no warning (the first a whole rebuild; 10.0.404's analysis asked one
    change, S8949 on the fake desk's lane waits, made: they take the desk's stop).
  - The mutations above (two on the helper, one on the fake desk), each failing as said and restored byte for byte.
  - The Devices suite 113 green; Supervisor 95 green and 33 skipped (its Windows-only tests); Platform.Windows 96: 88 green and 8
    skipped as Windows only (the seven `PlatformCallsTests` and `LatenessTests.TheLatenessWindowsLockIsMadeWithItsWaitEvent`), so
    neither `Claiming` nor the Windows half of `HostProcessState` ran here: the Windows job is their proof; Net 337: 333 green, 1
    skipped, and the three Chromium page tests that fail on this machine before any PlayMap code runs
    (`PageTests.InChromiumThePageJoinsWithTheTicketOnlyInItsFirstMessageLocksExposureAndSaysItNeedsHttpsOverPlainHttp`,
    `InChromiumTheNextProjectorsFirstLocateFrameIsSeenWhereThePictureChanges`, `InChromiumACameraWithoutExposureControlsRunsTheSteadyProfileWithWords`),
    not counted green.
  - The Engine classes that fence allocations, threads or handles (`EngineFenceTests`, `DeadlineThreadTests`, `RenderThreadClaimTests`,
    `AirAudioTests`, `AlignHostTests`, `ArtNetInTests`, `CursorTests`, `DeviceLockHostTests`, `FactsSignalTests`, `FxHostTests`,
    `HostNetworkTests`, `OmtLoopbackTests`, `RenderHostLockTests`, `RenderHostTests`) with `PreflightMachineTests`: 72 green.
  - The whole Engine suite in six parts naming its 1,373 tests once: Align to Facade 309 (below); Fleet, Fx, Host, Hot 172; Install to
    Presentation 209 and 2 skipped; Rendering, Shaders, Show, Spine 324 and 4 skipped; Sync, Tc, Undo, VideoIo, Wall 209; the root
    namespace 144; green but the first part, where `ContentHostTests.ARoutedGeneratorDrawsOnItsItemsTimeAndAStingReachesTheFrame` failed
    "no GPU time reached STATE" (30 s) in 2 of 3 runs with this batch and passed in 3 of 3 with it stashed (the tree rebuilt each way;
    the other 308 green every time). That part's tests use none of the files this batch changed (the test runs on the render host's
    rig, `Rendering/HostRig.cs`, untouched; no class in it uses `FakeMediaPeer`, `FakePatternsDesk`, `Accepts` or `HostProcessState`),
    and the earlier entries recorded it failing with their batches stashed (fix-ci-nodehost-mend at eccb35a0, fix-preflight-priority-leak
    at 15499771, 1 of 3). Not read by this batch; named under Open.
  - The committing stage, after the review's fold-in (papers only: this entry's Open rows on item 4's fence, the fakes' stop order,
    the put-back's exception and the `ContentHostTests` split), once on the tree as committed: the build whole, no warning; the three
    mutations again, each failing as said (the filter never true: the first `AcceptsTests` test, "Not listening. You must call the
    Start() method before calling this method."; the filter removed: the second, "No exception was thrown"; the answer composed before
    the hold: the `HostNetworkTests` fence, the answer said after the push carrying blackout true, tag VT), each restored byte for byte
    and the tree rebuilt; Devices 113 green; Supervisor 95 green, 33 skipped (Windows only); Platform.Windows 88 green, 8 skipped
    (Windows only, the same eight); Net 333 green, 1 skipped, the same three Chromium page tests failing before any PlayMap code
    runs, not counted green; the whole Engine suite in six parts naming its 1,373 tests once (Align to Facade 309; Fleet, Fx, Host,
    Hot 172; Install to Presentation with the root `ModelCompatTests` 237, 2 skipped; Rendering, Shaders, Show, Spine 328, 4 skipped;
    Sync, Tc, Undo, VideoIo, Wall 209; the rest of the root namespace 118): 1,367 green, 6 skipped, none failed,
    `ContentHostTests.ARoutedGeneratorDrawsOnItsItemsTimeAndAStingReachesTheFrame` green in its part this time.
- Files: `tests/Shared/Accepts.cs` (new), `tests/Shared/HostProcessState.cs` (moved from `tests/PlayMap.Engine.Tests/Machine/`, namespace
  `PlayMap.Tests`, its summary naming both suites), `tests/Shared/FakeMediaPeer.cs`, `tests/PlayMap.Net.Tests/AcceptsTests.cs` (new),
  `tests/PlayMap.Net.Tests/LinkTests.cs`, `tests/PlayMap.Net.Tests/StagewatchLinkTests.cs`, `tests/PlayMap.Supervisor.Tests/Install/FakeEngine.cs`,
  `tests/PlayMap.Engine.Tests/Host/HostRig.cs`, `tests/PlayMap.Engine.Tests/Host/HostNetworkTests.cs`,
  `tests/PlayMap.Engine.Tests/Machine/PreflightMachineTests.cs`, `tests/PlayMap.Platform.Windows.Tests/PlatformCallsTests.cs`, the
  csproj files of the Engine, Net, Supervisor and Platform.Windows suites (the links above), this entry. No file under `src/`.
- Open:
  - `PatternsLink` (src, not in this leave; read, not reproduced): `AskStateOncePairedAsync` takes its STATUS answer on a pool
    continuation (`WireClient`'s pending reply settles a `TaskCompletionSource` made with `RunContinuationsAsynchronously`), while the
    read loop goes straight on to the next line and takes a pushed STATE synchronously (`OnLine`); so a desk that pushes right after it
    answers can have its older answer taken after its newer push, and the node follows the stale blackout (or clip) until the desk's
    next push. The test's `ENCORE` wait keeps the test clear of it; whether the link should order an asked STATE against pushes (take
    the answer in the read loop, or drop an answer older than a push taken since it was asked) is the product's and the owner's.
  - `FakePatternsDesk` in `tests/PlayMap.Net.Tests/LinkTests.cs` composes its STATUS answer the same unordered way and writes from two
    threads through one `StreamWriter`; only its accept was in this leave. The same lane (and, where a test pushes right after a
    pairing, the same wait for the answer) would close it there.
  - `FakeTcpServer` (Devices, not in this leave) keeps its own copy of the accept rule; it could call `Accepts.NextAsync` (a link in the
    Devices csproj) so the rule lives once, and its filter would then be fenced by `AcceptsTests`.
  - Not proven until a Windows run: `PlatformCallsTests` through `Claiming` (the held-at-High assertion and the put back, each part);
    `HostProcessState`'s `LibraryImport` calls compiled in the Platform.Windows suite; the order the serial collections give both
    suites' `.trx`. No fence holds the two `[Collection]` attributes themselves (removing one leaves every test green); a reflection
    test that each class carries a collection whose definition disables parallelization would.
  - Item 4's fence holds the fake desk's half only. `APushSaidWhileTheStatusAnswerWaitsIsTheStateThatAnswerSays` fails if the answer is
    composed before the hold, but the `ENCORE` wait in `ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt` has no
    fence of its own: removed, every test stays green, and with the lane alone the link's own order (the STATUS answer taken on a pool
    continuation, a pushed STATE at once; the first Open row) is left to the test's luck again. The reproduction that confirmed the race
    (a scratch copy of the test on the old fake shape, failing 2 of 2) was not kept. The shape that would keep it: the fake's
    `HoldNextStatus` seam plus an answer composed before the hold (a test-only switch on the fake), the test's own sequence driven
    through it, asserting the node ends on the push's STATE.
  - The six fakes' stop order is read, not fenced. `Accepts.NextAsync` swallows "Not listening" only once the token is asked, so each
    fake's `DisposeAsync` must ask its token before it stops or disposes its listener (all six do, read); a fake whose `DisposeAsync` were
    reordered would bring the race back with every test green. `AcceptsTests` fences the helper called directly, not any fake's own
    `DisposeAsync` (`FakeTcpServer`'s fence drives the fake's real `DisposeAsync` through its `BeforeAcceptAsync` seam; these fakes have
    no such seam). A per-fake seam, or a source check that each fake's `DisposeAsync` names its `Cancel` before its `Stop`/`Dispose`
    of the listener, would hold it.
  - Watch for the Windows runs, besides (2)'s list: in `PlatformCallsTests.Claiming` (as in `PreflightMachineTests`' put-back) a body
    that throws and a put-back that also throws (a runner that refuses the class set) shows the put-back's exception, not the body's;
    a red one whose words are the put-back's is read for the body's cause in the `.trx`'s output before anything is moved.
  - `ContentHostTests.ARoutedGeneratorDrawsOnItsItemsTimeAndAStingReachesTheFrame`: not read by this batch (above). Its 2 of 3 with the
    batch against 3 of 3 with it stashed is recorded, not explained: the batch's files do not reach it (it runs in the `render host`
    serial collection on `Rendering/HostRig.cs`, and no class of its part uses a changed file), and earlier entries record it failing
    with their batches stashed, so noise is plausible, but three runs against three do not show it.

## Integrator notes from the round-2 fix batch (fix-priority-probe-reader)

- Done: tools and CI only, no file under `src/`, no test project, on the owner's answer 2 of 2026-11-21 (Stagewatch's
  `docs/ecosystem/owner-answers.md`, "After PlayMap's runs 491 to 494 and the priority measurement's check": "Continue with your
  recommendations"): the priority probe's reader rebuilds every frame slot, reports the burning lead before each window, marks pool
  waits still pending at the window's end as lower bounds, the victim and the burner stamp their processor time at the window's
  bounds, the runner's scheduler settings are recorded, the papers say what the data supports, and the probe and its reader are built
  and checked on every push; the dispatched job runs the legs repeated and in another order (the one more dispatch the answer names
  follows once this is pushed: the owner's to start). The product's default priority class and the other product calls stay as they
  are. The leave: `tools/priority-probe/` (the project file stays `.csproj.in`), `tools/ci-tests.ps1`, `.github/workflows/build.yml`,
  README's Build section, this entry. Nothing outside it was edited.
- The corrections, each against fix-ci-priority-measure's entry above (that entry is left as it was written; read it with these):
  - (1) Missed slots. That entry said the reader puts a frame in the window "by its due time" and counts "the periods missed after it
    (a whole period whose slot passed with no frame started)". Both are wrong for a stall that straddles the window's start: the due
    rule charges a frame's `missed_after` to that frame's own due, so a frame due before the window whose work ran into it drops every
    slot it held inside the window, and the last frame's slots run past the window's end. And `Victim.cs` (the frame loop, lines
    137-143 at 15499771) counts a slot missed when the frame before it is still at work at the slot's end, even if that frame started
    inside it. The reader now rebuilds every slot (each frame's due, then due + k x 16.667 ms for k up to its `missed_after`; the
    slots are contiguous in every leg of run 493 and in every leg the reader has read, and a break would be said beside the count) and
    counts frames and missed from the slots inside the window; the due rule's figures stand beside, labelled. It also gives the
    longest stretch in the window with no frame finished (start + work wall), with the whole stretch it belongs to. The frame loop's
    comment in `Victim.cs` now says the rule as the code keeps it (the code is unchanged).
  - (2) Frames by start and ticks by wake. That entry put ticks in the window by their due; the tick due 48 ms after high-n's burner
    came up woke 5,965 ms late inside the window and was dropped. Frames are now counted by their start (with their lateness by start
    beside the lateness by due) and ticks by their wake (with the due rule's count and overshoot beside), and the longest stretch in
    the window with no tick woke is given: run 493's high-n reads 286 ticks by wake (285 by due), none in the window's first
    3,380.0 ms, one 5,965.5 ms late, as the check found.
  - (3) The burning lead. That entry and README said each leg's window "is the victim's 20 s cut to the time its burner was burning";
    the burner starts at the victim's ready (`Program.cs`, the leg), 2.63 to 2.76 s before the window in run 493, and those seconds
    were never counted. The lead is now a table of its own per leg (its length, its slots, frames and missed slots by the same
    rebuild, its longest stretch with no frame finished, its ticks by wake and longest stretch with none), and the papers say it is
    never in the window's figures.
  - (4) Pool waits. That entry printed the dispatch p99 and max of every item queued in the window, so high-n's one item, which ran
    3.9 ms after the burner stopped, read as a 17,626.7 ms wait. An item still waiting at the window's end is now pending: counted
    apart, its wait printed as `>= x ms` with when it ran (after the window's end, or after the burner stopped), and never among the
    completed waits. An item a tick queued that no pool row records (the victim's 5 s wait for it ran out) is pending too, its lower
    bound to the end of that wait (the new `pool_wait_end_mono_ns` in `victim.csv`; to the window's end where an older run has none).
    An item queued before the window (in the lead) and not yet run at its start held the window from its start, so it is the
    window's too: counted apart as pending at the window's start, with its whole wait and the part of it before the window, a lower
    bound while it had still not run at the window's end (a tick that queued one in the lead and has no pool row likewise); before the
    review it was in no table. The longest pool wait (the spread table, `pool_longest_wait`) is the larger of the longest completed
    wait and the largest lower bound, `>=` only when the bound is the larger, so neither hides the other.
  - (5) Processors at the window's bounds. That entry's "processors used" was the burner's ready to stop (23.6 to 23.8 s: about
    2.7 s before the window and 1.0 s after it) and the victim's whole life. The victim now has a fourth thread, at the highest thread
    priority, that only waits for the window's start and end and stamps the process's processor time and the timer's current
    resolution at each, with the instant it took them; the burner's control thread (already at the highest thread priority) does the
    same at the victim's window (`--from`, `--to`). The reader gives each process's processors over its own stamps' span, and says how
    late a stamp was when it was more than 1 ms late (a victim held by a HIGH burner stamps late, and its span is the one used). The
    ready-to-stop figure stays beside, labelled. On Windows a thread's processor time is counted in clock ticks (15.625 ms at the
    default resolution), so a 20 s window's figure is good to about a tick per thread: the reader's notes and README say so where it
    is read. The bounds thread adds two waits and two wakes to the victim: a victim of four threads, which the papers say.
  - (6) The runner's scheduler. That entry said Server's quanta "are longer and fixed" (recalled, not measured); the check found
    normal-n's starts no later than 29.3 ms, median 7.5 ms, which fits round-robin on a quantum of about two clock ticks, not twelve,
    and the value was not read. `calibrate` now writes `scheduler.csv` once for the job (the job's reading before any leg) and each
    victim once more into its leg's folder at its end: Win32PrioritySeparation
    (`HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl`, read with the registry opened for reading), the timer's resolution as
    `NtQueryTimerResolution` gives it to the process (minimum, maximum and current in 100 ns units, under the call's own names), and
    the processors' layout (on Windows from `GetLogicalProcessorInformationEx`'s core records: their count, each one's `LTP_PC_SMT`
    flag, the bits of their group masks; on Linux from `/sys/devices/system/cpu`). Each is a reading, guarded (a read that fails is an
    empty cell and words), never set; `Scheduler.Write` never throws (a failure its readers do not name leaves the row's cells empty
    with the failure in its words cell, and a row that cannot be written is said on the output), and the victim writes it after its
    own rows, so the reading never costs a leg its rows or its exit code. The summary gives the job's reading and any leg whose own
    differs; each victim also records the timer's current resolution at its window's start and end.
  - (7) Legs in another order and repeated. That entry ran six legs once in a fixed order. `Legs.Order` in `Program.cs` is now the one
    place the order is written: a baseline; `high-n1`, `normal-n1`, `normal-n1`, `high-n1`, `high-n1`, `normal-n1`; `normal-n`,
    `high-n`, `high-n`, `normal-n`, `normal-n`, `high-n`; `high-n-runner`; a baseline: 15 legs, three of each burned kind, each pair
    alternated (A B B A A B), the cores-less-one pairs before the every-processor pairs. `PlayMap.PriorityProbe order` prints it,
    `leg --run K` runs its K-th leg into `leg-KK-<name>` (a repeat never meets the files of the one before; `leg --name` is gone), and
    `tools/ci-tests.ps1 -PriorityCost` reads the order from the probe, never writing it again. A summary table gives, per leg kind,
    each repeat's missed slots, longest stretch with no frame finished, worst tick by wake, longest stretch with no tick woke (a tick
    frozen across the whole window has no wake, so the worst tick reads `-` there) and longest pool wait (`>=` a lower bound), with
    the lowest and highest beside: nothing is averaged. The order's shape is written out only in `Legs.Order`'s own comment; the
    input's description, the job's comment, `ci-tests.ps1`'s header and README point at it. The ratio-to-the-baseline table is gone: with two baselines there is no
    one baseline to divide by, and a ratio hid a stall's count behind a factor; each baseline's figures stand beside the burned legs'.
    Expected length: run 493's legs took about 24 s each, so 15 legs take about 6 minutes, and with the checkout, the SDK and the
    probe's build (about 2 minutes on run 493) the job about 9; the step holds the legs to a budget of 22 minutes (each leg's deadline
    4, down from 5; the probe's own bounds end a leg within about 3), starts a leg only while the budget still holds its deadline, and
    says the legs it did not run (the run fails then), so the job stays inside its 30.
  - (8) A fence on every push. That entry's Open said the probe "is built only by the dispatched job". The Linux test job now runs
    `tools/priority-probe/selfcheck.sh "$RUNNER_TEMP/priority-probe"` after the Companion module's step (whatever the suites said):
    the copy built outside the checkout as the dispatched job builds it, with the run's own `-p:PlayMapRun` and `-p:PlayMapCommit` so
    the projects it references build as the solution's build left them (on this bench a Release build of `PlayMap.Platform.Windows`
    stamped with a run number and commit, then the script with the same two, left `PlayMap.Core.dll` and
    `PlayMap.Platform.Windows.dll` byte for byte and time for time as they were), then `selfcheck --fixture
    tools/priority-probe/fixture`: the reader over a copy of five hand-made legs (32 kB: a baseline; a high-n with a frame stalled
    in the lead whose 23 missed slots straddle the window's start, a frame 30 ms late inside the window, a tick frozen from the lead
    into the window, a pool item queued inside the window that runs only after the burner stopped, a burning lead of 0.4 s, and both
    processes' window stamps, the burner's whole life (7524 ms over 1900 ms, 3.96) apart from its window (3.40); a second high-n run
    with no stall whose one pool item, queued in the lead 243 ms before the window, runs only after the burner stopped; a normal-n
    with no lead whose 300 ms completed wait stands over a 100 ms lower bound; a high-n1 whose item never ran, with no pool row),
    whose rows follow the victim's own loop rules, each of the 50 figures `fixture/expected.csv` names (folder, column of
    `summary.csv`, value, why) held to its value as text, and each of the 8 lines `fixture/expected-summary.tsv` names (a row's
    first cell, text the row must hold, why; tab-separated, the tables' cells carrying commas) looked for in `summary.md`: the high-n
    spread row with both repeats' figures and their lowest and highest, the `>=` of each lower bound. `selfcheck.sh` builds in a
    fresh folder it makes inside the one given (`mktemp -d`) and removes at its end, so it never deletes what it did not make. A
    figure that differs fails the step with its words, e.g.
    "selfcheck: leg-02-high-n missed_slots: expected 13, read 1: a stall that straddles the window's start counts its 12 slots inside
    the window (and a frame 30 ms late one more)". The expected figures were counted from the generated rows by an independent count
    (the check's method, in Python) before the reader was run over them; the generator and that count were scratch and are not
    kept (the fixture is data, and each figure's why in `expected.csv` says what it holds). The step is what the default jobs gain: the copy's build
    (27 s on this bench, the referenced projects already built) and a reader run under a second.
- Run 493's table, read again by the new reader from the run's raw files (a copy), as the check rebuilt it (one Windows Server 2025
  VM, 4 processors, n=1 per leg in a fixed order; the stamps (5) and the scheduler (6) not recorded in that run):
  | Leg | Frames / missed of 1200 slots (rebuilt) | Due rule | Longest with no frame finished in the window | Ticks by wake (due rule); worst | Pool: run / queued; pending | Lead: frames / missed of its slots |
  |---|---|---|---|---|---|---|
  | baseline | 1200 / 0 | 1200 / 0 | 18.1 ms | 371 (371); 15.3 ms | 371 / 371; none | no burner |
  | high-n | 2 / 1198 | 2 / 1055 | 16,600.8 ms (+3.399 s to the end; whole 17,615.8 ms) | 286 (285); 5,965.5 ms; none in the first 3,380.0 ms | 0 / 1; >= 17,626.7 ms, ran 3.9 ms after the burner stopped | 1 / 157 of 158 (2.633 s) |
  | normal-n | 1096 / 104 | 1096 / 104 | 72.8 ms | 306 (307); 36.0 ms | 306 / 306; none | 147 / 16 of 163 (2.721 s) |
  | high-n1 | 1157 / 43 | 1157 / 41 | 99.8 ms | 335 (334); 145.8 ms | 335 / 335; none | 152 / 12 of 164 (2.738 s) |
  | normal-n1 | 1195 / 5 | 1195 / 5 | 42.5 ms | 356 (356); 32.8 ms | 356 / 356; none | 164 / 1 of 165 (2.760 s) |
  | high-n-runner | 6 / 1194 | 6 / 1049 | 8,294.5 ms (+3.502 s to +11.797 s) | 281 (280); 6,210.4 ms; none in the first 3,477.6 ms | 1 / 2 (8,312.2 ms run); >= 9,283.2 ms, ran 81.5 ms after the burner stopped | 0 / 165 of 165 (2.760 s) |
  Burner processors, ready to stop (the only figure that run has): 3.96, 3.36, 2.99, 2.95, 3.97. Lateness percentiles and the work
  wall over processor ratio are not to be read in high-n and high-n-runner (they rest on 2 and 6 frames).
- The check's standings for the owner, in short (each one run per leg, fixed order, one 4-processor Server VM; none is a pass mark
  or a recommendation):
  - The default class (HIGH today): a HIGH spinner on all 4 processors left a Normal process doing 10 ms every 16.7 ms 2 of 1200 slots,
    every one of its threads frozen about 6 s from the spinner's start and a queued item not run after at least 17.6 s; the same at
    NORMAL left it 1096 of 1200 (8.7 % missed), no start later than 29 ms, no gap over 73 ms; the HIGH spinner used 3.96 processors,
    the NORMAL one 3.36; at either class the runner's Below Normal processes were held 11 to 20 s. Not said: what HIGH buys the node
    (nothing measured the node's own timing beside other load), whether a node keeps every processor busy in a show, whether it
    repeats, or how a Windows 11 client with a desk in front behaves.
  - A processor floor: with one of 4 processors unburned the one-thread victim kept working at either class (HIGH 43 missed, worst
    84 ms in the window and 125 ms at its edge; NORMAL 5, worst 26 ms; longest gaps 100 and 43 ms), though nothing imposed the floor
    (the spinner ran 3 threads), its own threads queued behind each other on the free processor, and the Below Normal controller still
    lagged about 4 s. Not said: whether one free processor is enough for a desk of several threads, a floor imposed by CPU sets, or
    whether the HIGH-against-NORMAL difference at N-1 is the class's (one run each; a disturbance about every 550 ms of unknown source
    carries most of the HIGH leg's misses).
  - Cores less one: only indirectly. Read from code, not run: Compute (`Compute.cs` 102) and HAP (`HapWorkers.cs` 92) each take N-1
    on their own; HAP's workers claim the Decode role at AboveNormal; software decode takes FFmpeg's own thread count per clip; the
    render thread is AboveNormal with MMCSS; nothing caps their sum. The N-1 legs describe a node whose total stays at N-1.
  - The supervisor's and the desk's class: beside HIGH on every processor a Normal and a Below Normal victim fared alike (2 and 6 of
    1200 slots; both froze about 6 s). No victim ran above Normal.
- The review's items, folded in (each in the corrections above where it belongs): an item pending at the window's start counted
  as the window's (4); the fixture's burner whole life made consistent with itself and apart from its window stamps, with
  `burner_processors_ready_to_stop` held beside (8); `summary.md` held by `expected-summary.tsv`, with a second high-n run so the
  spread is read with repeats (8); the spread's longest with no tick woke and the longest pool wait as the larger of the completed and
  the bound (4, 7); `selfcheck.sh` in a folder of its own making (8); the scheduler's reading after the victim's rows and never
  throwing (6); the never-run path in the fixture (8); the order's words pointing at `Legs.Order` (7). None rejected.
- Tests: no test project was touched; the fence is the Linux step above. Validated on this bench (Linux, four processors, SDK
  10.0.404, another tree building beside; a reading, not the runner's): the probe's copy built outside the checkout (Release, no
  warning) through `selfcheck.sh`; `selfcheck` green (28 of 28 before the review, 58 of 58 after it); the same copy changed in a
  scratch folder so the reader counted missed slots by the due rule, ticks by due and a pending item as run failed with 6 of 28
  figures and their words, and the window widened over the lead failed with 16 of 28; after the review, each of these changes
  failed it with its words: the burner's window read from its whole life (2 of 58), the items pending at the window's start dropped
  (4), the old longest wait (a pending bound whenever there is one: 2), the spread's repeats averaged (2), the spread's `>=`
  dropped (2), the never-run items dropped (6), the spread's longest with no tick woke dropped (1); the reader over a copy of run 493's raw files reproduced the check's rebuilt counts
  (above) and its lower bounds, the new columns said as not recorded; `order` printed the 15 legs; `legs` with 2 s legs and a 1 s
  lead ran all 15 in 60 s, every leg ok, every log empty, `scheduler.csv` at the root and in every leg (Linux: Win32PrioritySeparation
  and the timer said as not read, 4 logical processors on 4 cores, SMT no), both processes' window stamps read (stamped 0.2 to 4.5 ms
  late on this bench), each kind's spread table with its three repeats; the YAML parsed with python3 (the six jobs, the Linux job's
  new step after the Companion module's, the dispatched job's steps). There is no PowerShell and no actionlint on this bench:
  `tools/ci-tests.ps1`'s new lines were read line by line twice, not run. The solution built whole (`dotnet build PlayMap.sln -c Debug
  -v q`, no warning, nothing the solution picks up added: the probe's project file stays `.csproj.in` and the fixture is data) and
  `ModuleRuleTests` (6) green.
- Files: `tools/priority-probe/Program.cs`, `Victim.cs`, `Burner.cs`, `Reader.cs` (rewritten), `Rows.cs`, `Os.cs`; new
  `tools/priority-probe/SelfCheck.cs`, `selfcheck.sh`, `fixture/` (`expected.csv`, `expected-summary.tsv`, `scheduler.csv`,
  `leg-01-baseline/`, `leg-02-high-n/`, `leg-03-high-n/`, `leg-04-normal-n/` and `leg-05-high-n1/` with their `victim.csv`,
  `burner.csv` (each burned leg), `leg.csv`, `frames.csv`, `ticks.csv`, `pool.csv`);
  `tools/ci-tests.ps1` (`-PriorityCost` and its header); `.github/workflows/build.yml` (the Linux job's fence step, the
  `prioritycost` input's description, the job's comment and step name); `README.md` (Build: the Linux bullet and the `prioritycost`
  bullet); this entry. No file under `src/`, no csproj of the solution, no test file.
- Open:
  - The one more dispatch of `prioritycost` the owner's answer names, on this batch once pushed: not run from this bench. Not proven
    until it runs: the Windows readings (Win32PrioritySeparation through `Microsoft.Win32.Registry`, `NtQueryTimerResolution` through
    `LibraryImport`, `GetLogicalProcessorInformationEx`'s records as parsed here), the bounds thread's stamps on Windows, the
    PowerShell (the order read from the probe, the budget, the per-place folders), and the job's length against the 9 minutes
    expected.
  - Not built (the check's further steps, each the owner's): the N-1 legs with the machine sampler off; an ETW context-switch trace
    over one high-n and one high-n1 leg (the 6 s release and the 550 ms disturbance); a node-side leg measuring what HIGH buys; a
    victim of several busy threads, victims at AboveNormal and HIGH, burner threads at AboveNormal, a floor imposed by CPU sets; a
    real workload as the burner (render belongs to the lab).
  - A frame's exact processor share on Windows (`QueryThreadCycleTime` per frame): still not built; the window's sums and the
    processes' window stamps stand in.

## Integrator notes from the round-2 fix batch (fix-patterns-link-answer-order)

- Done: a product line, on the owner's answer 2 after run 498 (Stagewatch's `docs/ecosystem/owner-answers.md`, its last entry before
  "# Commit identity": "the link no longer takes its asked STATUS answer after a newer pushed STATE; the mend is in
  `src/PlayMap.Net/Links/PatternsLink.cs`, fenced by a test that fails without it on every platform; the Net suite's fake desk says its
  lines in one lane, as the Engine suite's already does"). The leave as edited: `src/PlayMap.Net/Links/PatternsLink.cs`;
  `tests/PlayMap.Net.Tests/LinkTests.cs` (its fake desk); one new test file, `tests/PlayMap.Net.Tests/PatternsLinkAnswerOrderTests.cs`
  (the fence reads better on its own: the seam, the hold and the two orders in one place); this entry. Nothing else under `src/`;
  `WireClient.cs` was not needed. The node's default priority class, the pools and the supervisor's and desk's class are as they were.
  - The defect, as fix-test-isolation-leftovers' Open list read it: `AskStateOncePairedAsync` sends STATUS once the desk pairs and took
    the answer with `TakeState` as if it were a push. `WireClient` settles the answer on a `TaskCompletionSource` made with
    `RunContinuationsAsynchronously`, so the take runs on a pool continuation, while the read loop goes straight on to the next line
    and takes a pushed STATE synchronously in `OnLine`. A desk that pushes right after it answers could have its older answer taken
    after its newer push, and the node followed the stale blackout (or clip) until the desk's next push. Read, and made to happen
    through the fence's seam (below); not reproduced on the product path without the seam.
  - The mend (the owner's words: "the link drops an answer that is older than a push it has already taken"): the link counts the
    pushed STATEs it takes (`_pushesTaken`, under `_gate`); the ask reads the count under the gate just before it sends STATUS; the
    answer is taken only if the count still reads so. `TakeState` keeps its parse outside the lock and now takes `pushesAtAsk` (null for
    a push); the test of the count and the take (STATE, the clip anchor and the blackout) are one step under the gate, so no push is
    taken between them, and a push's count moves in that same step. An answer set aside writes nothing and raises no event; the
    blackout and the clip anchor move by the one rule, since both are written only in that step. The invariant the comment states: a
    desk pushes STATE whenever it changes, so an answer set aside leaves the link on the desk's latest push, and whatever the answer said
    that the push did not is a change the desk pushes next. Pairing, the greeting set aside, the context loop and `SendAsync` are as
    they were. The class summary and the ask's summary (the two lines `git grep -n -i -E 'asked its STATE|taken as a push|answer is
    taken' -- docs src` finds under `src/`: `PatternsLink.cs` lines 101 and 263, the class summary and the ask's summary; 246 before
    the edit) say the new rule. That grep finds nothing else under `docs/` but this file's own records (4166, the sink's offer, another subject; 5679, fix-test-isolation-leftovers' item 4), which are history
    and were not edited; no paper under `docs/` words how the link takes the desk's STATE after pairing.
  - Ordering by the STATE itself, read in Patterns (read-only, at d7ef79a): its STATE does carry an ordering counter at its top, `rev`
    (`src/Patterns.App/Services/CommandRouter.cs` 610 `rev = Rev?.Invoke() ?? 0`, wired at `ControlService.cs` 71 and bumped at 66 on
    every snapshot published and runtime change, at 123 by the VT clock push, at 144 by the cue stack's changes; the node host's STATE
    carries it too, `NodeHost.cs` 371), and Show Bus 1.3 §4 names it the frame counter that rises with every published frame. The push
    count was chosen over it: (1) the race is between the link's own two delivery paths, and the count decides it inside the link's gate
    with nothing asked of the desk; (2) `rev` is 0 where `Rev` is not wired and absent from a desk that predates it and from both suites'
    fake desks, so a `rev` rule would still need this rule as its fallback, two rules where one does; (3) `rev` is read from its own
    counter apart from the state the body is composed from, so an answer and a push can carry one `rev` with different bodies, which a
    `rev` rule would need a tie rule for (read, not measured: on which thread each bump runs was not traced); (4) the contract gives
    `rev` the job of telling a restart apart (§4: a receiver that sees a smaller one after a reconnect knows the sender restarted), not
    of ordering an answer against a push. What the count costs: an answer composed after a push that the link took after the ask is
    set aside although it is newer; the desk pushes every change (Patterns' trailing 200 ms push, `ControlService.cs` 52-63, which skips
    only a word-for-word repeat), so that change reaches the link with the desk's next push. The clip's own `video.seq` orders the clip
    only, not the blackout, so it cannot order the STATE.
  - Counts: two, both `internal` and read only by the fence: `StatusAnswers` (the asked answers that reached the take, taken or set
    aside; counted last, under the gate, so a reader that sees it has seen the decision's writes) and `StatusAnswersSetAside` (of those,
    the ones a push overtook; counted before `StatusAnswers`). No STATE row, desk or context reads either, so neither is public.
    `SetAsideBeforePairing` is public and, read again, still read only by tests (`LinkTests`, the new fence); it is as it was.
  - The seam: `PatternsLink.BeforeStatusAnswerTaken` (`internal Func<CancellationToken, Task>?`, null in the product, set by a test
    before `Start`), awaited between the answer's arrival (Ok and paired) and its take; pairing is read again after the hold, so a link
    that lost its pairing while a test held the answer takes nothing, as the one check before the seam allowed. Why the fake desk alone cannot make the order
    deterministic: the desk decides the wire's order (its answer, then its push, which the lane below guarantees), but whether the
    answer's pool continuation runs before the read loop takes the next line is the link's scheduling, which no byte order from the desk
    decides; a fence driven from the desk alone would pass or fail by the pool's timing.
  - The Net suite's fake desk (`FakePatternsDesk` in `LinkTests.cs`) now says every line through one lane, the shape of the Engine
    suite's (`tests/PlayMap.Engine.Tests/Host/HostRig.cs`, read and reused, not merged): a `SemaphoreSlim` taken by the serve task, by
    `PushAsync` and by `SendNonceAsync`, each wait on the desk's stop; the STATUS answer composed inside the lane from `State`, so an
    answer never says a STATE older than a push it follows on the wire; `Said` keeps every line it said in order; `StateWith` takes the
    clip's tag (default `VT`, so every existing caller says the same bytes). Every existing behaviour (no NONCE, the first NONCE's word,
    a verb left unanswered, forged pongs, close on greeting, silence) is as it was; its serve task now also ends quietly on the stop
    (`OperationCanceledException`), and `DisposeAsync` disposes the lane last. No `HoldNextStatus` was added: the Net fence holds the
    link, not the desk.
  - `tests/PlayMap.Engine.Tests/Host/HostNetworkTests.cs`' `ENCORE` wait (`ADesksBlackoutIsHeldWithItsAgeWhileItsLinkIsLostAndOnlyItsWordReleasesIt`,
    482-489) stays: it waits for what the test goes on to depend on (the node following the desk's answer before the test pushes), and a
    wait for that is not the mend's dependency; with the mend an answer the push overtook would be set aside anyway.
  - Read, not edited (outside the leave): `src/PlayMap.App/Link/FakeEngineLink.Assistant.cs` answers `ASSISTANT STATUS` inside the demo
    link's own command handling, computed on the call with no push path beside it, so there is no answer to overtake: not the same
    shape. `src/PlayMap.Net/Bus/HelloService.cs` names `EYE STATUS` only in the summary of the round-2 capabilities; it asks nothing and
    takes no answer: not the same shape.
- Tests: `PatternsLinkAnswerOrderTests` (Net, 2, new). `AnAnswerOvertakenByAPushTheLinkHasTakenIsSetAsideAndTheLinkFollowsThePush`: the
  desk's STATE is blackout true on a clip tagged `ASKED` (seq 3); the seam holds the link's STATUS answer once it has arrived; the test
  asserts nothing is taken yet, pushes blackout false on a clip tagged `PUSHED` (seq 4), waits until the link follows the push, asserts
  from `Said` that the desk said its answer and then the push, releases the answer, waits until `StatusAnswers` is 1 and asserts the link
  reads blackout false, clip `PUSHED` seq 4 and the push's STATE, then that the answer was set aside.
  `AnAnswerWithNoPushSinceItsAskIsTheDesksStateAndIsTaken`: the same hold with no push; once released the answer is taken (blackout true,
  clip `ASKED` seq 3, its STATE, none set aside, the greeting set aside before pairing), so the rule cannot pass by dropping every answer.
  No sleep, no loop of runs, no reliance on the pool's timing (each wait is for a state the test made). Mutations, each a scratch edit
  of `PatternsLink.cs`, the Net test project rebuilt, restored byte for byte (`cmp` against the saved copy) and the solution rebuilt:
  - the test removed from the gate (the answer always taken, the take before the mend): the first fails, "Expected: Tuple (False,
    "PUSHED", 4, ...) Actual: Tuple (True, "ASKED", 3, ...)"; the second passes;
  - the rule inverted (taken only if a push came since): both fail, the first as above, the second "Expected: Tuple (True, "ASKED", 3,
    ...) Actual: Tuple (null, null, null, null)";
  - every answer set aside: the second fails as just said; the first passes;
  - the count compared outside the lock (read with `Interlocked.Read` before the gate, the take inside it): both pass. The window
    between such a test and the take lies inside `TakeState`, with no await, after the push has been taken; making it fail
    deterministically would need a second seam between the test and the gate, on the path every push takes too. Not built; under Open.
  Validated on this bench (Linux, SDK 10.0.404, the variables `tools/setup-dev.sh start` prints, the scheduling probe and the node
  host variables unset):
  - The build: `dotnet build PlayMap.sln -c Debug -v q` whole, no warning, no error (first without `PLAYMAP_DXC_DIR`, then again with it
    once the Shaders tests asked for it, below).
  - Net 339: 335 green, 1 skipped, and the three Chromium page tests that fail on this machine before any PlayMap code runs
    (`PageTests.InChromiumThePageJoinsWithTheTicketOnlyInItsFirstMessageLocksExposureAndSaysItNeedsHttpsOverPlainHttp`,
    `InChromiumTheNextProjectorsFirstLocateFrameIsSeenWhereThePictureChanges`, `InChromiumACameraWithoutExposureControlsRunsTheSteadyProfileWithWords`:
    "TypeError: Cannot read properties of undefined (reading 'launch')" at `tests/e2e/phonescan/page.mjs:12`), not counted green.
  - The Engine classes that start a Patterns link (`HostNetworkTests`, `ContextLinkTests`, `SettingsWriterTests`: every class using
    `HostRig`'s `FakePatternsDesk`, by `git grep`): 41 green.
  - The whole Engine suite in seven parts naming its 1,373 tests once (Align to Facade 309; Fleet, Fx, Host, Hot 172; Install to
    Presentation 209, 2 skipped; Rendering, Shaders, Show, Spine 324, 4 skipped; Sync, Timecode's folder, Undo, VideoIo, Wall 183; `Tc`
    26; the root namespace 144): 1,367 green, 6 skipped, none failed. The Rendering-to-Spine part first ran on the build made without
    `PLAYMAP_DXC_DIR` and six Shaders tests failed "libdxcompiler.so is not beside the worker" (the bench's own setup: the DXC folder is
    named before the build); rebuilt with it, the part was green.
  - Core's `ComputeTests` (its pool-work table names `PatternsLink.cs` with one pool start; the mend adds none): 14 green.
  - The App suite: no class reads `PatternsLink` (`git grep -l PatternsLink -- src tests`: `NetworkHost.cs`, the link, Core's
    `ComputeTests` table, `HostNetworkTests`, `LinkTests`), so none was run.
  - The review's fold-in: pairing is read again after the seam's hold (a test's held answer is not taken by a link that lost its
    pairing meanwhile; with the seam null nothing is awaited and the product path is as before), and the line numbers above corrected.
    Validated again after it, once: the build whole; Net 339 (335 green, 1 skipped, the three Chromium page tests above failing as
    before, not counted green); the Engine suite in six parts naming its 1,373 tests once (Align to Facade 309; Fleet, Fx, Host, Hot
    172; Install, Led, Machine, Optimise, Phone, Presentation 209, 2 skipped; Rendering, Shaders, Show, Spine 324, 4 skipped; Sync, Tc,
    Undo, VideoIo, Wall 209; the root namespace 144): 1,367 green, 6 skipped, none failed; Core's `ComputeTests` 14 green.
- Files: `src/PlayMap.Net/Links/PatternsLink.cs`, `tests/PlayMap.Net.Tests/LinkTests.cs`, `tests/PlayMap.Net.Tests/PatternsLinkAnswerOrderTests.cs`
  (new), this entry.
- Open:
  - Read, not reproduced: the race on the product path without the seam (the fence makes its order through the seam); and whether a
    real Patterns desk says a push right behind a STATUS answer often enough to be seen on a show (its push is a trailing 200 ms timer,
    its answer is composed when the verb runs).
  - The gate's half of the rule is read, not fenced: the count compared outside the lock passes both tests (above). A second internal
    seam inside `TakeState`, between the count's test and the gate, held by a test while a push is taken, would fence it; it was not
    built, since it sits on the path every push takes.
  - The rule sets aside an answer that is newer than a push the link took after the ask, trusting the desk to push its next change
    (Patterns does, read above). A desk that answered STATUS with a state it never pushes would leave the link one change behind until
    its next push; ordering by Patterns' `rev` would keep such an answer, and is the owner's call should a desk of that shape appear.
  - `FakePatternsDesk` now exists twice in one shape (the Net suite's and the Engine suite's); merging them into `tests/Shared` was not in
    this leave.

## Integrator notes from the round-2 fix batch (fix-priority-probe-third)

- Done: tools and CI only, no file under `src/`, no test project, on the owner's answer 3 after run 498 (Stagewatch's
  `docs/ecosystem/owner-answers.md`, its last entry before "# Commit identity": "a warm-up before the first leg and the 'HIGH, all
  but one' leg early and late; the build's servers stopped before the legs and the sampler listing every process with its base
  priority; a deadline loop on the busy side, at HIGH and at NORMAL beside a competing Normal load (what HIGH buys); a leg keeping a
  whole core free; the labels say logical processors where they count them"). It builds the third `prioritycost` dispatch, no more;
  the dispatch itself is the owner's to start once this is green on its push. The node's default priority class, the pools, the
  supervisor's and the desk's class are as they were, and nothing here recommends a product default. The leave as edited:
  `tools/priority-probe/` (the project file stays `.csproj.in`), `tools/ci-tests.ps1`, `.github/workflows/build.yml` (the
  `prioritycost` job's comment and its dispatch input's description, and the Linux self-check step's comment; no step of a default
  job changed), README's Build section, this entry. The dispatch input's description is read as part of the `prioritycost` job:
  only that job reads the input, and left alone it would still say "cores less one" and "about 9 minutes". The code comments state
  what holds; the runs each number was chosen against are said here and in README, not in the comments.
  - (1) The build's servers. Run 498's probe build left two MSBuild nodes and a VBCSCompiler alive through every leg (the runner
    ended them at 20:08:28), and the sampler's name list did not hold them. The job now builds the probe with `-nodeReuse:false`
    (MSBuild's worker nodes end with the build) and `-p:UseSharedCompilation=false` (the compiler runs inside the build, no
    VBCSCompiler), with `DOTNET_CLI_USE_MSBUILD_SERVER=0` for the step (the MSBuild server is off by default; said so a runner that
    turns it on does not); then names every `MSBuild*`, `VBCSCompiler` and `dotnet` process alive after the build, runs `dotnet
    build-server shutdown` under a deadline of its own (1 minute, through `Invoke-WithDeadline`: one that waits on a dead server's
    pipe is stopped and said in `servers.csv`'s words, and the legs go on), and names them again, by name and pid, in the log and in `servers.csv` at the root, which the reader puts
    in the summary's "Before the legs" table (none is expected after either; a reading, never a failure).
  - (2) A quiet start. Run 498's first baseline read one logical processor of steady unnamed load for 21 to 22 s after "Build
    succeeded", ending about 10 s before the first burned leg froze. Before the calibration and the first leg the job now reads
    `\Processor(_Total)\% Processor Time` (the sampler's own counter) once a second until it reads under half a logical processor
    (50 % over the logical processors: 12.5 % on run 498's four) for 5 readings in a row, at most 90 s. Why those: half a logical
    processor sits between that one-processor load (about 27 points on four) and the 0.4 to 4.2 unnamed points of runs 493's and
    498's last baselines; 5 in a row is not one quiet second between two busy ones; 90 s is four times the load those runs read and
    keeps the job inside its 30 minutes. Each reading, with the three busiest processes then (outside _Total and Idle, in machine
    percent), goes to `quiet.csv`; the summary says the outcome, how long it waited, the highest reading and the busiest then, and
    the last six; the bound reached is said and never fails the job, and Get-Counter missing is a row of words.
  - (2) The warm-up. It is the first burned leg, at place 2, after the first baseline (which reads the quiet machine): a `high-n1`
    (`leg-02-high-n1-warmup`, its `leg.csv` carrying `place_label` warmup), read
    as every leg is and never counted with its kind: the spread across repeats gives it a row of its own (`warmup high-n1`). Why
    `high-n1`: it is the kind run 498's first burned leg froze in, so if the job's first burned place freezes whatever runs there,
    the warm-up takes it and the counted `high-n1` at place 3 does not; if the freeze belongs to HIGH with one logical processor
    free, it can follow `high-n1` to its later places.
  - (3) The order (`Legs.Order`, still the one place it is written; each place now a record of its kind, an optional label and a note
    the summary prints beside it in a new "The places" table): 1 baseline; 2 the warm-up; 3 `high-n1` (the first counted burned
    place), 4 `normal-n1`; 5 `buy-high`, 6 `buy-normal`, 7 `high-core1`, 8 `normal-core1`, 9 `normal-core1`, 10 `high-core1`,
    11 `buy-normal`, 12 `normal-n1`, 13 `high-n1` (the middle), 14 `buy-high`; 15 `normal-n`, 16 `high-n`, 17 `high-n`, 18
    `normal-n`, 19 `normal-n`, 20 `high-n`; 21 `high-n-runner`; 22 `normal-n1`, 23 `high-n1` (the last burned place); 24 baseline.
    24 legs; run 498's took 24.3 s each, so about 10 minutes of legs, and with the checkout and SDK (about 15 s), the build (about 70 s
    in run 498, a little more with no shared compiler) and the quiet start (at most 90 s) the job about 13 minutes. The legs keep
    their budget of 22 minutes (each 4 at most) and the job its `timeout-minutes: 30`: the worst case, the quiet start's 90 s, the
    whole budget and the reader's 2 minutes, is about 28 minutes. `order` now prints each place's folder too ("2 high-n1:warmup
    leg-02-high-n1-warmup"), and `ci-tests.ps1` takes the folder from it.
  - (4) What HIGH buys. New kinds `buy-high` and `buy-normal`: the victim's own loops (the frame, the tick and the pool item:
    `Victim.cs`, unchanged) run in a process that claims HIGH or NORMAL through the product's own claim
    (`WindowsPlatform.Claim` → `WindowsMachinePlatform.ClaimProcess`, as `Burner.cs` claims; `victim --class claim-high|claim-normal`),
    records what it claimed and the class it reads back (`victim.csv`'s new `claim_applied` and `claim_read_back`, exit 3 when Windows
    reads back another class), beside a burner NORMAL on every logical processor. The reader reads these files exactly as a victim's
    (missed slots, the longest stretch with no frame finished, ticks by wake, pool waits) and labels the rows "(the busy side's own
    deadline)"; summary.csv's `deadline_side` says yes. Both buy legs carry the claim's other process settings at their defaults
    (`MachineSettings.Default`: QoS high, GPU priority normal and the rest `ClaimProcess` makes, each in `victim.csv`'s claim words),
    so the pair differs only in class. A buy leg whose class was not claimed (off Windows, or a claim Windows refused: exit 3, the
    leg broken but readable) is kept in a spread row of its own, "`<kind>`, not claimed (the busy side's own deadline)", never with
    the claimed; the fixture holds no such leg (that rule is not fenced by the self-check), and the Linux short legs show it. A
    synthetic deadline loop beside a synthetic competing load: not the node's
    render loop, not a real desk.
  - (5) A whole core free. New kinds `high-core1` and `normal-core1`: `Os.WholeCoreFree` reads each core's logical processors from
    `GetLogicalProcessorInformationEx` (each core record's group and mask; on Linux from `/sys/devices/system/cpu`) and plans the
    burner on the logical processors of every core but the last the OS lists, one thread pinned to each with `SetThreadAffinityMask`
    (the probe's own P/Invoke, Windows only, guarded; each thread pins itself before it counts itself started, so the ready file means
    every thread is where the plan put it); the victim is unpinned. Only the burner's busy threads are pinned: its stamping thread
    (Highest, base 15 at HIGH) and the runtime's own threads (tiering, the GC, the finalizer) are not, and run briefly, so the core
    is free of the burn, not of every thread of the burner's process. On run 498's VM (4 logical processors on 2 cores with SMT) that is
    2 threads on one core and the other core free. `burner.csv`'s new `pin`, `pinned_processors`, `free_processors`, `pin_words`
    record it; the process table says "pinned to 0;1, free 2;3 (...)", or "not pinned (the plan: ...): words". The plan is not made on
    one core or more than one processor group (the burner then runs unpinned on the logical processors less one, and says so); on a
    machine without SMT the words say it is the n1 legs' shape and the leg runs; off Windows nothing is pinned, the leg says so, and
    the spread keeps it in a row of its own (`high-core1, not pinned`), never with the pinned.
  - (6) The sampler for this job. `ci-tests.ps1 -Sample` takes `-EveryProcess <csv>` (passed only by `-PriorityCost`; the default
    jobs' sampler and its `machine.sampler.csv` are as they were): the same `Get-Counter` call's `\Process(*)` points, already read,
    are also written one row per process to `machine.processes.csv` beside the leg's sampler file: the row's time and `sample_ms`,
    the counter's name and pid, its processor share in machine percent and in processors, its base priority, its priority class
    where `Get-Process` reads it (once per pid and base, then kept; 'unread' otherwise), and a note naming the sampler and its parent
    step. About 150 processes at about 90 bytes is some 14 kB a sample and some 0.35 MB a leg of 25 samples; at most 512 rows a
    sample, and past 4 MB the file takes no more rows and says so. The reader joins it per leg ("Who else ran"): the three processes
    outside the probe's own (any `playmap.priorityprobe*`) and Idle with the most processor time in the window and in its longest
    stretch with no frame finished, each with its pid, its highest base priority read and the sampler's note (keyed by pid alone: a counter instance name such as
    `pwsh#1` is renumbered as same-named processes start and end, so one pid read under two names stays one entry, said under
    each name read), a sample counting its share times its overlap with the call's own span (its time less its `sample_ms`, to its time: a held sample spans long); a stretch
    no sample overlaps says "no sample covers it"; a leg with no such file says "not recorded".
  - The words: `Legs.CoresLessOne` is now `Legs.LogicalLessOne`, and the labels, doc comments, the reader's notes, `ci-tests.ps1`'s
    header, the job's comment and input and README say "logical processors less one" where the code counts
    `Environment.ProcessorCount` (`Compute.cs` 102 and `HapWorkers.cs` 92 were read, not edited). The timer resolution and the
    scheduler stay readings (`NtQueryTimerResolution`; nothing calls `NtSetTimerResolution` or `timeBeginPeriod`).
- Run 498's table, as the check rebuilt it and as this reader reads it again from a copy of the run's raw files (one Windows Server
  2025 VM, 4 logical processors on 2 cores with SMT, 15 legs of 20 s; each figure a repeat in run order; the new columns, the build
  servers, the quiet start, the places' notes and who else ran, said as not recorded for that run):
  | Kind | Repeats | Missed of 1200 | Longest with no frame finished (ms) | Longest pool wait (ms) |
  |---|---|---|---|---|
  | baseline | #01, #15 | 0, 0 | 24.0, 17.8 | 0.4, 0.1 |
  | high-n | #09, #10, #13 | 1194, 1193, 1194 | 14225.5, 13032.5, 13044.2 | 11875.7, 13062.3, 13062.6 (plus one each >= 4268.8 to 4810.8, ended by the burner's stop) |
  | normal-n | #08, #11, #12 | 98, 96, 116 | 64.8, 68.1, 66.0 | 30.3, 33.8, 32.2 |
  | high-n1 | #02, #05, #06 | 535, 43, 41 | 7840.2 (whole 8139.6), 72.4, 60.7 | 3050.6, 45.5, 77.0 |
  | normal-n1 | #03, #04, #07 | 7, 5, 5 | 55.2, 44.0, 50.1 | 30.1, 19.9, 20.2 |
  | high-n-runner | #14 | 1195 | 13055.5 | 10687.8 (plus >= 5396.3) |
  Every figure the old reader wrote for those legs (summary.csv's old columns, the frames, ticks and process tables) is the same.
- The check's standings this batch answers, and how (none is answered by this batch's own run: they wait for the dispatch):
  - "Only 'the first burned leg of the job' stays open, at n = 1" (#02's 8.1 s freeze): the warm-up at the first burned place and
    `high-n1` at the first counted, middle and last burned places (3, 13, 23) are built to separate it.
  - "Orphan MSBuild (two) and VBCSCompiler ... alive through every leg; the sampler only names dotnet, MsMpEng, pwsh and PlayMap*":
    the build makes no server, any left is shut down and named, and the every-process rows name whoever else runs.
  - "The reading leaves out ... something outside the probe held the one free logical processor ... No file names the process": the
    every-process rows and "Who else ran" name the processes in the window and in the longest stretch, with their base priority; a
    sampler held through the stretch still leaves it uncovered, and the row says so.
  - "No leg kept a whole core free": `high-core1` and `normal-core1`.
  - "What HIGH buys the node is unmeasured (the burner has no deadline loop)": `buy-high` and `buy-normal`, as a synthetic deadline.
  - "The probe's leg labels and README say 'cores less one' where the code takes logical processors less one": corrected.
- Tests: no test project was touched; the fence is the Linux step's `selfcheck.sh` as before, its fixture extended. Validated on
  this bench (Linux, 4 logical processors on 4 cores, no SMT, SDK 10.0.404, another tree building beside; a reading, not the
  runner's): the solution built whole (`dotnet build PlayMap.sln -c Debug -v q`, no warning; the probe's project file stays
  `.csproj.in`, the fixture is data) and `ModuleRuleTests` (6) green; `tools/priority-probe/selfcheck.sh` built the copy outside the
  checkout (Release, no warning) and passed 92 of 92 (58 before this batch). The fixture gains four hand-made legs (a warm-up
  `high-n1` with a 90 ms frame, a `buy-high` whose victim claimed HIGH with a 40 ms frame and every-process rows over two samples, a
  pinned `high-core1` with a 55 ms frame whose longest stretch no sample covers, a `normal-core1` not pinned with no every-process
  rows) and the root's `servers.csv` and `quiet.csv`, generated by the victim's own loop rules; their 16 figures in `expected.csv`
  and 18 lines in `expected-summary.tsv` were counted by an independent count (in Python, from the rows alone: slots rebuilt,
  missed 4, 1, 2, 0; longest stretches 96.7, 46.7, 61.7, 16.7 ms; the sampler's join 0.27, 0.06 and 0.01 processor-s in the
  window, 0.04 and 0.01 in the stretch, and none over the pinned leg's stretch) before the reader was run over them; the generator
  and that count were scratch and are not kept. Mutation-proved, each in a scratch copy, each failing the selfcheck with its words:
  the warm-up counted with its kind (3 of 92), the deadline label dropped (5), the pinned and free processors dropped (1), a leg
  not pinned counted as pinned (1), the probe's own processes named among the others (4), the no-sample words dropped (2), a
  sample counted whole instead of by its overlap (3), the build servers' rows dropped (2), the quiet start's outcome read from its
  first reading (1), the places' notes dropped (1), the deadline process's claim words dropped (1). The reader over a copy of run
  498's raw files gave the check's rebuilt table (above). `legs --seconds 2 --lead 1` ran all 24 legs in 96 s, every leg ok and
  every child log empty: on Linux the buy legs say their class not claimed (Windows only), the core1 legs say the plan (0;1;2 pinned,
  3 free: no SMT, the n1 shape) and not pinned, every other leg as before; what runs only on Windows (the claims, the pinning, the
  every-process sampler, the build servers, the quiet start) was not run here. The YAML parsed with python3 (the six jobs, the
  `prioritycost` job's steps and its 30 minutes). There is no PowerShell and no actionlint on this bench: `tools/ci-tests.ps1`'s new
  lines (the build switches, the servers, the quiet start, the order with folders, the sampler's every-process rows) were read line
  by line twice, not run. After the review's fold-in (the warm-up's words, the shutdown's deadline, "Who else ran" keyed by pid, a buy leg not claimed
  kept apart, the claims' and the pinning's words, the comments stating what holds) the whole was run again here: the solution
  built whole with no warning, `ModuleRuleTests` 6 of 6, `selfcheck.sh` 92 of 92, the reader over run 498's copy gave the same
  table, and the 24 short legs on Linux all ok, the buy legs read in rows "`buy-high`, not claimed (the busy side's own deadline)"
  and "`buy-normal`, not claimed (...)". Two reader rules have no fixture leg of their own and so are not fenced by the self-check:
  a buy leg not claimed kept apart (seen only in the Linux short legs) and one pid read under two names (the fixture's pids each
  carry one name).
- Files: `tools/priority-probe/Program.cs` (`Placed`, `Legs.Order` as places, `LogicalLessOne`, `CorePlan`, the new kinds, `order`
  with folders, the leg row's place label and note, `--pin`), `Burner.cs` (the pin), `Victim.cs` (the claim modes), `Os.cs`
  (`CoreSets`, `WholeCoreFree`, `PinCurrentThread`, `SetThreadAffinityMask`; `Topology` read from `CoreSets`), `Rows.cs` (the new
  columns, each at its row's end), `Reader.cs` (Before the legs, The places, Who else ran, the pin column, the warm-up, the
  deadline and the not-pinned spread rows, the new summary.csv columns at the end), `fixture/expected.csv`,
  `fixture/expected-summary.tsv`, new `fixture/servers.csv`, `fixture/quiet.csv`, `fixture/leg-06-high-n1-warmup/`,
  `fixture/leg-07-buy-high/`, `fixture/leg-08-high-core1/`, `fixture/leg-09-normal-core1/`; `tools/ci-tests.ps1` (`-PriorityCost`,
  `-Sample`'s `-EveryProcess`, `Start-MachineSampler`'s second file, the header); `.github/workflows/build.yml` (the `prioritycost`
  input's description and job comment, the Linux self-check step's comment); `README.md` (Build: the Linux bullet's fixture and the
  `prioritycost` bullet); this entry. No file under `src/`, no csproj of the solution, no test file.
- Open (what the next dispatch still cannot answer, each the owner's to take further or not):
  - Not proven until it runs on the runner: the build switches leave no server alive; `dotnet build-server shutdown`'s answer; the
    quiet start's counter and its threshold on the runner (it may reach its bound); `SetThreadAffinityMask` on the runner's VM and the
    core records as parsed here; the deadline process's claim at HIGH; the every-process sampler's cost and its file sizes against
    the 0.35 MB a leg expected; the PowerShell itself; the job's length against the 13 minutes expected.
  - The sampler is held with every other Normal or Below Normal process while a HIGH burner holds the processors, so a freeze like
    #02's may still have no sample over it; only a trace with thread priorities (ETW CSwitch and ReadyThread) would name what ran
    there. Not built.
  - One dispatch is one VM: a freeze in the warm-up or at one `high-n1` place is n = 1 for that place; mirrored orders over two
    dispatches would say more.
  - What a real node's load costs and what HIGH buys a real node (the render loop, decode, HAP's AboveNormal workers, the two pools
    of logical processors less one at once, the GPU driver's threads); a floor imposed with CPU sets; victims at AboveNormal or HIGH
    (the supervisor's and the desk's class); a desk-like victim of several busy threads; a Windows 11 client with a desk in the
    foreground (quanta and the foreground boost differ there, recalled): none is measured by any kind here, and the last is a lab
    line.
  - The source of the ~551 ms disturbance in every one-free leg, of the burner-start hiccup about 1.5 s after its ready, and the
    runner's quantum (read only through lateness): no leg here reads them directly.

## Integrator notes from the round-2 fix batch (fix-nodelog-roll)

- Done: a product line, on the owner's answer after run 499 (Stagewatch's `docs/ecosystem/owner-answers.md`, its last entry before
  "# Commit identity": "go with your recommendation"; NodeLog's roll on Windows replaces with POSIX semantics as `DurableFile` does, a
  failed roll is tried again without waiting for the next line and is counted on its own, never as a dropped line, the Windows test
  designed in this file is added, and the three replaces of the same shape are mended alongside). The leave as edited:
  `src/PlayMap.Engine/Host/NodeLog.cs`; `src/PlayMap.Supervisor/Status/SupervisorLog.cs`; `src/PlayMap.Net/Media/MediaTransfer.cs`
  (`SaveMap`'s replace only); `src/PlayMap.Net/Phone/PhoneKeys.cs` (the move aside of an unreadable record only);
  `src/PlayMap.Core/Storage/DurableFile.cs` (one public replace, below); their tests; `docs/ARCHITECTURE.md` §8 (one sentence); this
  entry. Nothing else under `src/`. `ShaderQuarantine.cs` 237 (`File.Move(path, aside)` to a fresh name) is not a replace and stays;
  after the batch `git grep -n -E '[^.]File\.Move\(' -- src` finds it and `DurableFile.cs`' own two (71 and 227, its classic paths)
  only.
  - The defect, as runs 480 and 499 showed it: `NodeLogTests.EveryFileTheLogStartsBeginsWithTheBuild` failed on the Windows job, run 480
    "line 1 was not moved aside" and run 499 (its log, the Engine group, 22:01:00) "line 3 was not moved aside: the log has dropped 1;
    the live file holds 194 bytes; '.1' holds 193 bytes" after its 10 s wait. Read from the code as it was: past `rollBytes` the writer
    closed the live file and called `Roll()`, `File.Move(Path, Path + ".1", overwrite: true)`, which .NET makes a classic `MoveFileEx`
    with `MOVEFILE_REPLACE_EXISTING` (and `COPY_ALLOWED`); an `IOException` or `UnauthorizedAccessException` from it was swallowed and
    counted in `Dropped` (documented as lines refused) though the line was in the live file; and the roll was tried again only from
    `Open()` when the next line came. Run 499's words fit that path alone: `.1` held the heading and line 2 (193 bytes), the live file
    the heading and line 3 (194 bytes, one more `x`), `Dropped` 1 (no other path counts while the line is in a file), and the test logs
    no further line, so nothing tried the roll again. A quiet node kept an oversize live file the same way.
  - What can hold either file on the Windows runner when the roll runs, read from the code and the test, not shown: the roll runs at
    once after the writer closed the live file (its own handle, opened `FileShare.Read`, is disposed first, and `StreamWriter.Dispose`
    closes the stream even when its flush throws), so the writer is not the holder; the test reads `.1` with `FileShare.ReadWrite |
    FileShare.Delete` and only while the writer waits for the next line, and its `File.Exists` and `FileInfo.Length` keep no handle.
    What is left is a process outside the test host that opens a file just closed or just renamed: on the image, Microsoft Defender's
    real-time scan is the one such reader the CI's records name (fix-ci-stall-measure left "whether Defender's real-time or cloud
    protection is on in the image" unknown, and it still is), or a search indexer if one runs there. Which of the two files it held,
    and whether its handle shares delete, is not recorded in any run. The classic replace fails over a target that any handle holds
    (the documented reason POSIX semantics exist, below), so a scanner's handle on `.1` that shares delete is enough to fail it; a
    holder of the live file that shares no delete fails either replace.
  - What a POSIX rename proceeds over and what still fails it, from Microsoft's documentation as `DurableFile`'s comments cite it and
    from the runner, without more: `FILE_RENAME_INFORMATION`'s `FILE_RENAME_POSIX_SEMANTICS` ("if FILE_RENAME_REPLACE_IF_EXISTS is
    also specified, allow replacing a file even if there are existing handles to it. Existing handles to the replaced file continue to
    be valid for operations such as read and write. Any subsequent opens of the target name will open the renamed file, not the
    replaced file"), set through `SetFileInformationByHandle(FileRenameInfoEx)` on a handle to the source opened for `DELETE`. So it
    proceeds over a target held open; the documentation does not name the share mode those handles need, and the Windows job's
    `DurableFileTests.AReaderThatSharesNoDeleteMakesTheReplaceFailAloudOnWindows` (green on every Windows run, run 499 among them)
    shows a target held with `FileShare.Read` (no delete) makes it fail, while `AReaderHeldOpenAcrossAReplaceNeitherFailsItNorSeesItHalfDone`
    shows one held with `FileShare.ReadWrite | FileShare.Delete` does not. For the source: the rename needs a handle opened for
    `DELETE`, and `CreateFile`'s documentation of `FILE_SHARE_DELETE` says an existing handle opened without it makes a later open that
    asks for delete access fail; so a source held by handles that share delete proceeds, and one held by a handle that does not fails
    at the open, before any rename. Also still failing: a target that is a folder; a read-only target before Windows 10 1809 (the
    flag that ignores it is retried without, as `DurableFile` already does); and, falling back to the classic move rather than
    failing, a file system that takes no POSIX rename or a target on another volume (`FallsBackToMove`).
  - The mend, part (1), one shared replace: `DurableFile.Replace(from, to)` (public, new) renames over a target or onto a missing name
    and flushes nothing: on Windows the POSIX-semantics rename `MoveIntoPlace` already makes, through the same code (`ReplaceThrough`
    is now `RenamePosix(from, to, flush: true)`; `Replace` calls `RenamePosix(from, to, flush: false)`, whose source handle asks for
    `DELETE | SYNCHRONIZE` alone, with no `GENERIC_WRITE`, since only a flush needs a handle that may write), falling back to the classic
    `File.Move(from, to, overwrite: true)` where `FallsBackToMove` says so; elsewhere `File.Move(from, to, overwrite: true)` (rename(2)),
    with no folder flush. `MoveIntoPlace`, `WriteAllText`, `WriteAllBytes` and `MoveFolderIntoPlace` make the same calls with the same
    access and flags as before (the diff: the flushed variant asks `DELETE | SYNCHRONIZE | GENERIC_WRITE`, as `ReplaceThrough` did, and
    flushes as it did), so no existing caller changed. The class summary names `Replace` beside the two it had.
  - Part (2), the retry without a line (`NodeLog.cs`): a failed move aside sets `RollOwed`, counts `RollsFailed`, and schedules the next
    try (`Environment.TickCount64`, writer-thread fields `_retryAt` and `_retryAfter`). The writer loop takes lines with
    `BlockingCollection.TryTake(out line, Wait())`: `Timeout.Infinite` while no roll is owed (as `GetConsumingEnumerable` waited
    before), else the milliseconds until the owed roll's try, so with the queue empty it wakes on its own, closes the live file if it
    holds it and tries the roll again; a line that comes first is appended to the live file as before and tries nothing (an owed roll
    keeps its own wait: no roll on every line, no reopen per line), and when the try's time has come it is made before the next line.
    The waits: 100 ms after the first failure (`FirstRetry`: a scanner that opens a file just closed lets go within it, as read, not
    measured), doubling each failure, at most 5 s (`LongestRetry`: a holder that keeps the file for hours costs one failed open every
    5 s, and the roll lands within 5 s of its letting go). The retry stops when the roll lands, when the live file is no longer there
    (it owes no roll), or when the log is disposed (`CompleteAdding` wakes the wait, `TryTake` reads the queue empty and completed, the
    loop ends). A retry only closes the writer's handle (flushing its lines) and renames; the file is opened `FileMode.Append` and never
    truncated, so no retry loses or cuts the live file. No thread, timer or sleep was added: the log's own writer thread does the
    waiting, on the queue it already waits on (a deadline thread is not this, and `Thread.Sleep` is banned). Pre-existing, mended in
    the same file: `Open()`'s failure counted `Dropped` and its caller counted the same line again; `Open()` now counts nothing and the
    caller counts the line once.
  - Part (3), the counts: `RollsFailed` (moves aside that failed) and `RollOwed` (true from a failed move aside until one lands, set
    before `RollsFailed` counts the failure) are public beside `Dropped`, which now counts only lines that did not reach a file (refused
    with the writer 8192 lines behind or after the log closed, or lost to a disk that refused the open, the write or the flush), its
    summary saying a failed roll is never counted there. `NodeLogProvider`'s counts are read by no reader outside tests today: `git grep
    NodeLogProvider -- src` finds `EngineEntry.cs` 121 (`using var file = NodeLogProvider.For(home)`) and the class itself only. No
    reader is added in this batch (Open, below).
  - The seam: `NodeLogProvider`'s internal constructor takes `rolling` (`Action<string>?`, null in the product; the public constructor
    and `For` pass none), called on the writer thread with the live path before each move aside; an `IOException` from it stands for the
    move refused.
  - The same shape, each mended with `DurableFile.Replace`:
    - `SupervisorLog.Append`: the roll was inside the append's own `try`, so a failed move threw past the append and the line went to
      `Trace` only. Now the roll has its own `try` (`Roll`), a failure is said to `Trace` and the line is appended to the file where it
      is; the next `Append` past 1 MB tries the move again. A retry without a line is not built there: `SupervisorLog` is a static with
      no state and no thread, `Append` is the log's only writer path (`SupervisorHost.Log`, `SupervisorHost.cs` 679), and a retry
      between two lines would need a timer or a thread of its own; the file is past its 1 MB only by the lines appended while a move is
      refused (one line per act). A test-only seam, `SupervisorLog.Rolling` (an internal static event raised with the log's path before
      each move, an `IOException` from a handler standing for the refusal, the shape of `DurableFile.FlushingFolder`). The summary says
      "past 1 MB" (the code's `> MaxBytes`) and the new rule.
    - `MediaTransfer.SaveMap`: `File.Move(temp, mapPath, overwrite: true)` is now `DurableFile.Replace(temp, mapPath)`: still unflushed
      by design (the map is a hint for the resume, its comment says why), and on Windows a reader of the old map that shares delete
      (`LoadMap` reads it through `DurableFile.ReadAllBytes`) no longer makes the classic replace fail. Nothing else in the file moved.
    - `PhoneKeys.Load`'s move aside of an unreadable record caught `IOException` only. Before: the move was `File.Move`, and
      `UnauthorizedAccessException` could reach the caller on Unix only (EACCES or EPERM from rename(2), a folder whose permissions
      refuse the rename); on Windows `File.Move` reports access denied as an `IOException` (as read from .NET's source, its "WinNT throws
      IOException" branch; not run here), which the old catch took. Now the move is `DurableFile.Replace(_path, _path + ".unreadable")`,
      whose `Refused` maps error 5 (a read-only or folder target on Windows) to `UnauthorizedAccessException`, so on Windows too it would
      leave the `PhoneKeys` constructor, `PhoneHub`'s, and reach the phones extension's composition
      (`src/PlayMap.Engine/Phone/PhoneParts.cs` 33; what the composition does with it was not traced). The catch now takes both: the
      record is left where it is (the next save replaces it) and the keys start with no phones, as the summary says. Read, not run.
- Tests:
  - `NodeLogTests` (Engine). `AFailedRollIsTriedAgainWithoutAnotherLineAndIsNeverCountedAsADroppedLine` (new, every platform): the seam
    refuses the first three moves; one line past the roll size (the heading's length plus 200 bytes) and no further line; the roll
    lands on its own; `RollsFailed` equals the tries less one (3 off Windows; on Windows at least 3, since the real move after the seam
    can be refused by a scanner too and is then counted and retried the same way), `Dropped` 0, `RollOwed` false; each try at least its
    doubled wait after the one before (less 32 ms, two ticks of Windows' coarsest clock); `.1` holds the heading and the line; the next
    line starts a new live file with its own heading and leaves `.1` as it was. The hook throws only the refusal it stands for (an
    assertion thrown on the writer thread would end the writer, not the test) and the paths it saw are asserted after. Mutation-proved
    on this bench, each against the test as committed, the source put back and rebuilt after: the retry removed (`Wait()` always
    infinite) fails it after its 10 s ("the roll did not land: tried 1 times; owed True; the log has dropped 0; 1 rolls failed; the live
    file holds 505 bytes; '.1' is not there"); the failure counted in `Dropped` again fails it at once (`Dropped` expected 0, actual 3).
    `ARollRefusedByAHeldFileLandsOnceTheHandleIsLetGoWithoutAnotherLine` (new, `[WindowsFact]`): the design this file wrote down under
    fix-ci-stall-measure's Open, asserting the new behaviour: `.1` made first and held open by the test with `FileShare.ReadWrite` (no
    delete), a log at `rollBytes: 1`, one line; the test waits until a roll was tried (`RollsFailed` at least 1, or `.1` by name no
    longer the test's bytes), reads `RollOwed`, the live file and `Dropped` before `.1` by name, and branches on `.1`: still the test's
    bytes (the expected way, as the Durable test above shows on the runner) asserts the roll owed, `Dropped` 0, and the live file the
    heading and the line; replaced (the POSIX rename landing over the held handle, which Microsoft's words do not rule out) writes so to
    the test's output and asserts `.1` the heading and the line and the held handle still reading `held` (the documented "existing
    handles ... continue to be valid"). Either way the handle is then let go and no further line is logged: within 15 s (three times the
    longest wait) the roll lands, `.1` holds the heading and the line, the live file is gone, `Dropped` 0. The order of the reads makes
    the first branch safe: a roll owed is cleared only when one lands, so `.1` still the test's after them means nothing landed before
    them. Read line by line twice against the behaviour cited here; it cannot run on this bench (skipped here with the attribute's
    words), and the next push's Windows job is its first run. `EveryFileTheLogStartsBeginsWithTheBuild` stays as it was, its 10 s wait
    not widened (only its shared failure words, `Found`, now also name `RollsFailed`): the failure runs 480 and 499 showed was a move
    refused once and never tried again; now a refused move is tried 0.1, 0.3, 0.7, 1.5, 3.1 and 6.3 s after it failed, so a holder that
    lets go within about 6 s of the failure no longer fails it, and over a held `.1` that shares delete the POSIX rename does not fail at
    all. A holder that keeps the file past that would still fail it, now with `RollsFailed` in its words rather than `Dropped`.
    `ALineTheFolderCannotTakeIsCountedDroppedOnce` (new, every platform): a file where the log's folder would be, two lines, the log
    disposed (the writer finishes what it was given): `Dropped` 2, `RollsFailed` 0, no roll owed; it holds the caller's single count of
    a line `Open` could not take (the double count this batch removed would read 4: read, not run).
  - `DurableFileTests` (Core, 2 new). `AReplaceLandsOntoANameThatIsNotThereAndOverAFileThatIsAndFlushesNothing`: onto a missing target,
    then over an existing one held by `DurableFile.OpenRead` (the held reader goes on reading the old bytes), nothing left at the old
    name, a missing source throws `FileNotFoundException`, and no `Flushed` event for any path of the test's folder (on Linux this is the
    classic path, rename(2); on Windows the POSIX rename). `AReplaceOverATargetHeldWithoutSharingDeleteFailsAloudOnWindowsAndLandsElsewhere`
    (`Category=Windows`): a target held with `FileShare.ReadWrite` makes `Replace` throw `IOException` or `UnauthorizedAccessException`
    on Windows with both files as they were, and lands elsewhere; its Windows branch's first run is the next push.
  - `SupervisorLogTests` (Supervisor, new file `tests/PlayMap.Supervisor.Tests/Status/SupervisorLogTests.cs`, 2):
    `ALogPastItsSizeMovesAsideBeforeTheNextLine` (over an existing `.1`); `ARefusedMoveCostsNoLineAndTheNextAppendMovesIt` (the
    `Rolling` seam refuses this folder's first move: the line is appended to the old file, `.1` not made; the next append moves the
    file, with that line at its end, and starts a live file of the new line alone).
  - `MediaTransferTests` (Net, 1 new). `AReaderOfTheChunkMapNeverMakesItsReplaceFailAndTheMapIsNeverFlushed`: a pull interrupted at four
    chunks, the map held open through `DurableFile.OpenRead` across the resumed pull, which verifies; the held reader reads the old
    map whole; `Flushed` names the finished file only, never the map.
  - `PhoneInviteTests` (Net, 2 new). `AnUnreadableRecordIsMovedAsideOverTheOneBeforeAndTheKeysStartEmpty`;
    `AMoveAsideThatIsRefusedLeavesTheRecordAndStartsEmpty` (a folder at `.unreadable`). On this bench the refused move throws
    `IOException` ("Is a directory"), shown by narrowing the catch to `UnauthorizedAccessException` alone, which fails the test with
    that exception; the access-denied path the mend adds is read, not run here (on Windows the same folder target is read to answer
    access denied).
  - Which new tests prove the mend where: `AReplaceLandsOntoANameThatIsNotThereAndOverAFileThatIsAndFlushesNothing`'s and
    `AReplaceOverATargetHeldWithoutSharingDeleteFailsAloudOnWindowsAndLandsElsewhere`'s Linux branches,
    `MediaTransferTests.AReaderOfTheChunkMapNeverMakesItsReplaceFailAndTheMapIsNeverFlushed` (rename(2) replaces over a held file, and
    the old `File.Move` raised no `Flushed` either), both new `PhoneInviteTests` (on Linux the refused move throws `IOException`, which
    the old catch already took) and `SupervisorLogTests.ALogPastItsSizeMovesAsideBeforeTheNextLine` (the old code rolled too) each
    pass on Linux with or without the mend: they prove it only on the Windows job (there the old classic replace over a held map threw
    out of `SaveMap`, which nothing in the worker catches, so the pull failed; and a refused `PhoneKeys` move would now raise
    `UnauthorizedAccessException` through `Replace`), and the next push is their first Windows run. The tests that prove the mend on
    every platform are `AFailedRollIsTriedAgainWithoutAnotherLineAndIsNeverCountedAsADroppedLine` and
    `SupervisorLogTests.ARefusedMoveCostsNoLineAndTheNextAppendMovesIt`.
  - The validate, on the 10.0.404 SDK with the variables of `tools/setup-dev.sh start`: the build whole, no warning, no error (its
    analysis reported nothing in any file; a build first made without `PLAYMAP_DXC_DIR` left `libdxcompiler.so` out, so six `Shaders`
    tests failed saying so, and the build made again with it set, as the loop says, put it there); Core's Storage classes 15 passed;
    the Engine suite whole in three parts with `PLAYMAP_SCHEDULING_PROBE` and `PLAYMAP_WRITE_FIXTURES` unset (by namespace: Align to
    Fx, 446; Host to Presentation, 347; the rest, by the two parts' filters negated, 582; 1,375 in all, 7 skipped, among them the new
    `[WindowsFact]`, which reports skipped, not run): green but for `Facade.SurveyImportPerfTests.TwoMillionTrianglesInFifteenSecondsWithPingUnderFiftyMilliseconds`
    in the first part (its ping 214.8 ms under the parallel load, beside another tree's build), green run alone (2 passed), no log or
    rename on its path; the third part was run again after the DXC rebuild, green; `NodeLogTests` run three times more, green; the
    Supervisor suite whole, 97 passed, 33 skipped; the Net suite whole, 338 passed, 1 skipped, and its three Chromium page tests
    (`PageTests.InChromium…`) failed before any PlayMap code ran (`chromium.launch` at `tests/e2e/phonescan/page.mjs:12`), as
    fix-desk-unconfirmed's entry records, not counted green. After the review's fold-in (the `PhoneKeys` reasoning and the Linux-only
    tests above corrected in this entry, and `ALineTheFolderCannotTakeIsCountedDroppedOnce` added), the validate run once more: the
    build whole, no warning, no error; Core's Storage classes 15 passed; the Engine suite in three parts by namespace (Align, Audio,
    Companion, Content, Control, Decode, Facade, Fleet and Fx, 393 passed; Host, Hot, Install, Led, Machine, Optimise, Phone and
    Presentation, 299 passed, 3 skipped; the rest by both parts' filters negated, 677 passed, 4 skipped: 1,376 in all, the new
    `[WindowsFact]` among the 7 skipped, not run), green at the first run; the Supervisor suite 97 passed, 33 skipped; the Net suite
    338 passed, 1 skipped, and the same three Chromium page tests failed at `chromium.launch`, not counted green.
- Files: `src/PlayMap.Core/Storage/DurableFile.cs`; `src/PlayMap.Engine/Host/NodeLog.cs`; `src/PlayMap.Supervisor/Status/SupervisorLog.cs`;
  `src/PlayMap.Net/Media/MediaTransfer.cs`; `src/PlayMap.Net/Phone/PhoneKeys.cs`; `tests/PlayMap.Core.Tests/Storage/DurableFileTests.cs`;
  `tests/PlayMap.Engine.Tests/Host/NodeLogTests.cs`; `tests/PlayMap.Supervisor.Tests/Status/SupervisorLogTests.cs` (new);
  `tests/PlayMap.Net.Tests/MediaTransferTests.cs`; `tests/PlayMap.Net.Tests/Phone/PhoneInviteTests.cs`; `docs/ARCHITECTURE.md` (§8, the
  replace rule: the logs' rolls, the chunk map and a record moved aside replaced unflushed through `DurableFile.Replace`, a failed roll
  losing no line and tried again); this entry. The doc grep `git grep -n -i -E 'supervisor.log.1|node.log.1|rolls|moved aside' -- docs
  README.md` finds, outside this file, no line on these files' rolls or replaces: `docs/RESEARCH.md` 147 (an MSI rolls back),
  `docs/ROADMAP.md` 217 and 648, `docs/SHOW.md` 140, `docs/TIMECODE.md` 106, `docs/round2/design/control.md` 228, `desk.md` 1008,
  `present.md` 270, `timecode.md` 475, `docs/round2/research/timecode.md` 196, `docs/round3/research/windows11_home.md` 545,
  `docs/wire/blind.md` 106 and `docs/wire/control.md` 111 (timecode rolling, scrolling, a window rolling), and `docs/wire/shaders.md` 70
  (the quarantine's move aside to a fresh name, which stays); `docs/INSTALL.md` 115, 140, 156 and `docs/wire/install.md` 64 name
  `supervisor.log` but not how it rolls. The one line that says how such files are replaced is `ARCHITECTURE.md` §8, edited.
- Open:
  - A reader for a stuck roll, the owner's call (not built): `RollsFailed` and `RollOwed` have no reader but the tests. A design: the
    engine host keeps its `NodeLogProvider` (`EngineEntry.cs` 121) where HEALTH or preflight can read it, and a preflight row (the
    machine section's) or a HEALTH field says amber "the engine's log could not move aside: owed since <time>, N tries", green once it
    lands; the supervisor's log would need a count of its own first (it keeps none, a static with no state). Its words, its place and
    whether a stuck roll is amber at all are the owner's.
  - Read, not reproduced: which process held which file in runs 480 and 499, and whether its handle shared delete (no run records it);
    the POSIX rename's treatment of a target held without share delete on the runner for `Replace`'s unflushed variant with
    `FileShare.ReadWrite` (the existing Durable test holds `FileShare.Read` through the flushed variant; the new Windows tests' first
    run is the next push); the access-denied path of `PhoneKeys`' move aside; `FirstRetry` and `LongestRetry` against a real scanner's
    hold (no measurement: the numbers are read, and the next Windows runs of `EveryFileTheLogStartsBeginsWithTheBuild` are what would
    say a 10 s wait is still short).
  - Outside the leave, read, not edited: `PhoneKeys.Load`'s outer catch (`JsonException`, `KeyNotFoundException`,
    `InvalidOperationException`, `FormatException`, `IOException`) does not take `UnauthorizedAccessException` either, so a record the
    node may not read (`DurableFile.ReadAllBytes`) still escapes the constructor the same way the move aside did; a mend is one catch
    clause in `src/PlayMap.Net/Phone/PhoneKeys.cs` `Load`, for a batch whose leave names it.

## Integrator notes from the round-2 fix batch (fix-phonekeys-load-access)

- Done: a product line, on the owner's answer 3 after run 502 (Stagewatch's `docs/ecosystem/owner-answers.md`, its last entry before
  "# Commit identity": "`PhoneKeys.Load`'s outer catch takes UnauthorizedAccessException (a product change, a leave of its own:
  fix-phonekeys-load-access), with a test"). The leave as edited: `src/PlayMap.Net/Phone/PhoneKeys.cs` (`Load`'s catch, the read
  seam it needs, and the one guard in `Save` the choice below needs, with the one test of a taken name aside both share); one new test
  file beside `PhoneInviteTests`; this entry.
  Nothing else under `src/`.
  - The defect, as fix-nodelog-roll's entry left it (its Open, "Outside the leave"): `Load` read `phones.json` through
    `DurableFile.ReadAllBytes` inside a catch of `JsonException`, `KeyNotFoundException`, `InvalidOperationException`,
    `FormatException` and `IOException`; an `UnauthorizedAccessException` from the read (a record this account may not read: an ACL, a
    file another account made; on Unix EACCES from open(2), on Windows access denied, which the runtime raises as that type) was not
    caught and left the `PhoneKeys` constructor.
  - Where it went, read from the code: `git grep -n 'new PhoneKeys' -- src` finds one caller, `PhoneHub`'s constructor
    (`src/PlayMap.Net/Phone/PhoneHub.cs` 101, before `Module` is made); `git grep -n 'new PhoneHub' -- src` finds one,
    `PhoneExtension`'s constructor (`src/PlayMap.Engine/Phone/PhoneParts.cs` 33, before `AddWebModule`), made by
    `PhoneExtension.Factory` in `EngineHost`'s extension loop (`src/PlayMap.Engine/Host/EngineHost.cs` 164-174), which catches any
    exception and says `Fault("extension", "an extension could not be made and the node runs without it: …")` (a fault row, a warning
    log line and, once the engine runs, a journal row). So the engine started, but without its phones: no `/scan` page or socket on the
    web port, `Services.Phones` null (`PHONE INVITE` answered "this node has no phone hub", `EngineCore.Phone.cs` 88; the other phone
    verbs alike at 139 and 218), no phone or scan-data preflight rows, and a phone camera rig unable to scan (`ScanCameras.cs` 14). The
    node did not fail to start; the whole phone part was lost for one unreadable file.
  - The mend: the outer catch takes `UnauthorizedAccessException` too, and the keys start with no phones, as they do for a record that
    does not parse.
  - Decided, from the code: a record this account may not read is moved aside like one that does not parse (`DurableFile.Replace(path,
    path + ".unreadable")`, the call already there). The brief's "a move of a file the node may not read is likely refused too" holds
    on Windows only in part and on Unix not at all, as read (not run): on Unix rename(2) asks for write and search on the folder (and,
    in a sticky folder, ownership of the file or folder), never read on the file, so a mode-000 file in the node's own folder moves; on
    Windows the POSIX rename opens the source for `DELETE`, which an ACL that refuses this account everything refuses too, but a
    folder that grants this account delete of its children (`FILE_DELETE_CHILD`) lets it move. A rename reads none of the file's bytes
    and keeps its owner and permissions, so the record another account made is kept whole beside the path, and the node writes its own
    `phones.json` at its next save without touching it; nothing is read that this account may not read.
  - Never moved over an earlier one: a move aside with replace would destroy an earlier `phones.json.unreadable`, and where two
    accounts take turns on one node folder that earlier file can be the other account's own record (B moves A's record aside; A starts
    with none, pairs a phone and writes a new one; B moves that one over the first, and every phone of A's first record is gone without
    a word). So a record this account may not read is moved aside only where `.unreadable` is free (no file or folder of that name):
    where it is taken, the record stays where it is, the keys start empty and the save guard below holds. A record that does not parse
    keeps the rule it had (it replaces an earlier `.unreadable`, fenced by
    `PhoneInviteTests.AnUnreadableRecordIsMovedAsideOverTheOneBeforeAndTheKeysStartEmpty`): it holds nothing to keep, and the earlier
    file it replaces is one this account moved there.
  - What the next save did to a record left where it is, and the choice: `Save` writes `phones.json.tmp` and renames it over the path
    (`DurableFile.MoveIntoPlace`, on Unix rename(2), on Windows the POSIX rename with replace). On Unix that replace needs the folder's
    rights only, so where the move aside was refused for another reason than the folder (a folder at `.unreadable`, the case the tests
    make), the first `Put` would have replaced a record this account could not read, and the paired phones another account's record
    held would have been lost silently. (Where the move was refused by the folder's rights, or on Windows by the record's own refusal of
    delete, the save's own replace is refused the same way and throws.) The behaviour chosen loses nothing silently: when the read was
    refused by access and the record was not moved aside (the name aside taken, or the move refused), `PhoneKeys` remembers it
    (`_unreadHere`), and the next save first moves the record aside; where the name aside is still taken it throws an `IOException`
    naming both files, and where the move is still refused that refusal leaves the save, either way before anything is written (no
    `.tmp`, nothing over the record or over the file aside).
    The reason: an unparsable record holds nothing to keep, so the existing rule (the next save replaces it) stays for it; a record
    this account cannot read may hold phones, and a save over it, or a move over an earlier one, is the act that would lose them. A save
    that cannot land already throws out of this class (any `IOException` from `Save` leaves `Put`, `Touch` or `Remove`), so no new kind
    of failure is made; what its caller does with it is Open, below.
    With no phones loaded, only `Put` saves (a phone joining with a new ticket: `Touch` and `Remove` answer false before saving).
  - The seam: `internal PhoneKeys(string path, Func<string, byte[]>? read)`, null in the product (the public constructor passes none:
    `DurableFile.ReadAllBytes`). No path the runtime maps to `UnauthorizedAccessException` on every platform reaches the read: chmod is
    no use as root on this bench (root reads any file), and a folder at `phones.json`, which open(2) and Windows both answer as access
    denied, is passed over by `Load`'s `File.Exists` before any read.
  - A reading of the load's outcome: `PhoneKeys` has none (no count, words or field says a record was moved aside or left), and none is
    added (Open, below).
- Tests: `tests/PlayMap.Net.Tests/Phone/PhoneKeysAccessTests.cs` (new, 4, every platform), the record a real one with another
  account's phone and the read refused through the seam:
  - `ARecordThisAccountMayNotReadIsMovedAsideWholeAndTheKeysStartEmpty`: nothing escapes the constructor, the read was asked once for
    the path, no phones, `phones.json` gone and `.unreadable` holding the record's bytes; a `Put` then writes this node's record with
    its one phone and leaves `.unreadable` as it was.
  - `ARecordThisAccountMayNotReadWhoseMoveIsRefusedIsNeverSavedOver`: a folder at `.unreadable` (the name aside taken); no phones, the
    record in place; a `Put` throws with the record's bytes unchanged and no `.tmp`; with the folder gone the next `Put` moves the
    record aside whole and writes this node's record, which holds the new phone and not the other account's.
  - `ARecordThisAccountMayNotReadIsNeverMovedOverAnEarlierOneAside`: an earlier `.unreadable` file holding other bytes; no phones, both
    files' bytes unchanged at the start and after a `Put`, which throws `IOException`, and no `.tmp`.
  - `ARecordThatDoesNotParseWhoseMoveIsRefusedIsReplacedByTheNextSave`: the other side of the rule, unchanged: an unparsable record whose
    move is refused is replaced by the next `Put`. It passes without the mend (it fences the mend reaching too far, not the mend).
  - Mutation-proved on this bench, each against the tests as written, the source put back and rebuilt after: the clause removed fails
    the first two with the seam's `UnauthorizedAccessException` out of the constructor; the save's guard removed fails the second ("the
    save was not refused"); the guard set for every refused move (`_unreadHere = true`) fails the third (`IOException`, "Is a
    directory", out of the save); the taken-name test removed from `Load` fails the fourth (the record moved over the earlier file:
    `phones.json` not found), and removed from `Save`'s guard fails the fourth (the `Put` not refused). The existing `PhoneInviteTests`
    (24, the two move-aside tests of fix-nodelog-roll among them) pass unchanged.
  - The validate, on the 10.0.404 SDK with the variables of `tools/setup-dev.sh start`, `PLAYMAP_SCHEDULING_PROBE` and
    `PLAYMAP_WRITE_FIXTURES` unset: the build whole, no warning, no error (its analysis reported nothing in any file); `PhoneKeysAccessTests`
    and `PhoneInviteTests` 28 passed; the Net suite whole, 342 passed, 1 skipped, and its three Chromium page tests
    (`PageTests.InChromium…`) failed before any PlayMap code ran (`chromium.launch` at `tests/e2e/phonescan/page.mjs:12`), as
    fix-desk-unconfirmed's entry records, not counted green; the Engine classes that compose the phone hub (`git grep -l -E
    'PhoneExtension|PhoneHub|PhoneKeys' -- tests/PlayMap.Engine.Tests`: the `Phone` namespace, `LineWordTests`,
    `Wall.ResolveCameraTests`) 81 passed, 2 skipped; the Engine suite whole in three parts by namespace (Align, Audio, Companion,
    Content, Control, Decode, Facade, Fleet and Fx, 393 passed; Host, Hot, Install, Led, Machine, Optimise, Phone and Presentation, 299
    passed, 3 skipped; the rest by both parts' filters negated, 677 passed, 4 skipped: 1,369 passed, 7 skipped), green at the first run;
    run once more whole after the review's fold-in (the taken name aside and its fourth test), with the same counts.
- Files: `src/PlayMap.Net/Phone/PhoneKeys.cs`; `tests/PlayMap.Net.Tests/Phone/PhoneKeysAccessTests.cs` (new); this entry. The papers
  that name `phones.json` (`docs/PHONESCAN.md` 19, `docs/round2/design/phonescan.md` 58, 110, 210, 874) say what it holds and how it
  is written, not what an unreadable one does; none is edited.
- Open:
  - A reader of the load's outcome, the owner's call (not built): nothing tells a person that `phones.json` was moved aside, or left in
    place unread with every new phone's save refused. A design: `PhoneKeys` keeps the outcome (read, moved aside because it did not
    parse, moved aside because this account may not read it, left unread) and `PhonePreflight` (`PhoneParts.cs`, section `scan`) shows
    amber "phones.json could not be read by this account: moved aside to phones.json.unreadable; phones paired before must be invited
    again", or, left unread, "phones.json could not be read by this account and could not be moved aside: no new phone can be saved";
    its words, place and colour are the owner's.
  - Outside the leave, read, not edited: a save refused in a join (`PhoneHub.HelloAsync`, `_keys.Put(phone)` at `PhoneHub.cs` 492,
    under the hub's gate, after the `Join` callback made or updated the camera rig and after the session was made) leaves the ticket
    spent (not given back), the session undisposed, and the phone's socket closed without words; `AcceptAsync`'s catch (292) takes an
    `IOException` and logs it at debug as "A phone's socket ended before its hello", and an `UnauthorizedAccessException` not at all
    (it reaches the web host). This is so for any save that fails (a disk that refuses the write) and the guard above adds one cause; a
    mend is in `src/PlayMap.Net/Phone/PhoneHub.cs`, for a batch whose leave names it. Before this mend that state (read refused) meant
    no phone part at all, with a fault row; now the hub runs and, while a record is held unread, every new phone's join fails with at
    most a debug line. A refused `Put` also leaves the phone in memory but not on disk (it is added before `Save`): `FindByKey` answers it
    until the process ends and a later `Touch` tries the save again; every failed save in this class does so already.
  - Not fenced on this bench, read: the branch where the name aside is free but the move itself is refused by access (an ACL that
    refuses delete, a handle that shares no delete) for a record this account may not read; as root on Linux no portable way makes that
    refusal without a new seam, and the taken-name branch the tests make sets the same flag. The name aside is tested and then renamed
    over in two steps, so a `.unreadable` made between the two by another process is replaced; a rename that refuses an existing target
    (`overwrite: false` through a seam of `DurableFile.Replace`, in `src/PlayMap.Core/Storage`) would close it, for a batch whose leave
    names that file.
  - A record moved aside is kept under the one name `.unreadable`; with this mend a second record this account may not read waits in
    place until that name is free (a person moves the first away). Keeping each under a name of its own (as `ShaderQuarantine`'s
    `…unreadable-<unix ms>`), so that none waits, is the owner's call.
  - Read, not run: the Windows paths of the move aside and of the save over a record whose ACL refuses this account (the seam stands
    for the read on every platform; the refused move is made by a folder in the way, which Windows is read to answer as access denied).

## Integrator notes from the round-2 fix batch (fix-priority-probe-node)

- Done: tools and CI only, no file under `src/`, no test project, on the owner's answer 1 after run 502 (Stagewatch's
  `docs/ecosystem/owner-answers.md`, its last entry before "# Commit identity": "the real node's demand is measured next (tools and CI
  only, a leave of its own: fix-priority-probe-node): the engine itself playing a HAP clip with its Compute and decode pools busy, at
  HIGH and at NORMAL, recording its processor use and what a Normal process beside it loses; the sampler made one the busy process
  cannot starve, and the reader refusing a sample whose processes sum past the machine and joining by pid"). It builds the next
  `prioritycost` dispatch, no more; the dispatch is the orchestrator's once this is green on its push. The node's default class, the
  pools, the CPU-sets rule, the supervisor's and the desk's class are as they were, and nothing here recommends a product default. The
  leave as edited: `tools/priority-probe/` (new `Node.cs`; the project file stays `.csproj.in`), `tools/ci-tests.ps1` (the sampler's
  every-process branch and `-PriorityCost`), `.github/workflows/build.yml` (the `prioritycost` job: its env, the windows job's FFmpeg
  and Mesa steps by their anchors, `timeout-minutes`, its comment and its input's description; the Linux self-check step's comment;
  no default job's step changed), README's Build section, this entry. `tools/PlayMap.Node` was read, not edited.
  - Run 502's corrected table in short (the check's, `wf2/ci502-findings.md`; missed slots of 1200, each repeat in run order):
    baseline 0, 0; the warm-up 44 (never counted with its kind); high-n1 42, 41, 41 (3.4-3.7 %; about 8-10 % in the burner's first
    ~2.7 s); normal-n1 2, 3, 65 (#22 met load from outside the probe); buy-high 0, 0 and buy-normal 79, 100 (6.6 and 8.3 %: a light
    synthetic loop in a process of its own, not the node's render loop); high-core1 7, 0 (6 of the 7 while Windows servicing ran) and
    normal-core1 0, 0 (confounded: a free whole core, one burner thread fewer and hard pinning changed at once); normal-n 106, 281,
    299 (#18 and #19 disturbed; the clean figure is #15 with runs 498's 96-116 and 493's 104); high-n 1199, 1194, 1196; high-n-runner
    1193. The sampler (base 6) wrote no row in 11 of 24 legs; #02 and #13 held samples summing to 16.25 and 4.85 processors on four,
    the counter having renumbered instances between its collections (svchost#57 became #56), and the fenced reader named their
    svchost figures as load.
  - The check's standings this batch answers: "it does not measure the real node" (the node legs, (1)); "give the sampler a source
    the burner cannot starve, and measure its own cost beside it" ((2)); "the reader should refuse a sample whose processes sum to
    more than the machine, and pair processes by pid, not by counter instance" ((3)); "core1 is confounded; a high-n1 leg with its 3
    threads pinned would separate (a) from (b) and (c)" (`high-n1-pinned`, (4)). Not answered here: the 8.1 s freeze of run 498, the
    ~551 ms rhythm's source and the intruder of #18, #19 and #22 (a kernel trace would name them; (2) reads whether one is on the
    runner and uses none), a CPU-sets leg, and anything on a Windows 11 client.
  - (1) The node as the busy process. What the code allows was read first and measured on this bench (4 logical processors, Mesa
    llvmpipe under Xvfb, `tools/PlayMap.Node` Debug, a 4K HAP Q clip): a node decodes only what an enabled output draws
    (`RenderEngine.cs` skips a disabled output at 400; `EngineSources.Acquire`, which opens and reads a source, is reached only from a
    draw): with the clip routed to a disabled output the node used 0.08 processors and opened no decoder. So the brief's "outputs NOT
    enabled" leaves nothing for the node's decode to do, and each node leg enables one output per clip, the smallest the bench showed
    to draw (64 x 36). On a runner with no GPU every draw is Mesa's on the processors, and most of the node's demand is Mesa's: one 4K
    clip on one 64 x 36 output, 3.65 processors (llvmpipe's threads 3.13, the HAP workers and decode thread 0.35); four, 3.1 (llvmpipe
    about 2.2, the HAP workers and decode threads about 0.56) at 8 to 14 fps; with `LP_NUM_THREADS=0` Mesa's work moves onto the
    render thread and the node falls to 1.37 processors at 3 to 5 fps (not used: it changes Mesa, not the node). The clips: four HAP
    Q clips of 3840 x 2160 at 60 fps, one second, FFmpeg's `testsrc2` with the hue a quarter turn more for each (no two one file:
    the library keeps one item per content hash), 16 chunks a frame (the product's recipe for that width, `Recipe.ChunksFor`; with
    FFmpeg's default of one chunk the HAP workers stayed idle on the bench), made by the pinned FFmpeg's hap encoder in the job before
    the legs (two encodings of one clip read the same SHA-256 on this bench's FFmpeg; the pinned Windows build's is not read) and kept
    in `RUNNER_TEMP` (about 170 MB, never uploaded). The node (`Node.cs`, `NodeRun`) is started per leg headless on a home made in the
    machine's temporary files (its settings hold a pairing token and its keys folder the node's keys: deleted after the node stops, its
    engine log copied into the leg's folder first), the settings the defaults (`NodeSettings.CreateDefault`) but for loopback, ports 0,
    no announce, loopback trusted and `machine.process` high or normal, written with `NodeHome`'s own JSON options, so the node claims
    its class itself (the product's setting; the probe never sets the node's class); then, over its line wire, `MEDIA IMPORT` of each
    clip, `PROJECT GET` until each is imported, `PROJECT OPEN` of that project with one output per clip (64 x 36, enabled, mode
    source), and STATE until every decoder is open; then the class read back from the OS (Windows: a leg whose node reads another
    class than its home asked is broken) and STATE's `process.priority` claim. Only then is the victim started; for the load kinds the
    NORMAL burner on every logical processor follows as in every leg. The controller claims High by its own hand (a measurement's
    class; children it starts after take Normal by Windows' rule, and the victim sets its own) and stamps, from a thread at the
    highest thread priority at the victim's window's bounds, the node's processor time, its every thread's (`Os.Threads`: on Windows
    each thread's description and times, on Linux `/proc/PID/task`) and STATE's figures; the node is stopped (its tree) once the victim
    has ended. Kinds (`Legs.All`): `node-high`, `node-normal` (the victim alone beside it), `node-high-load`, `node-normal-load` (beside
    a NORMAL burner on every logical processor), each twice, A B C D at places 10-13 and D C B A at 21-24. Rows: `node.csv` (class
    asked, read at work and at the window's end, STATE's claim, clips, output size, renderer, instants, processor time at both bounds,
    STATE's mean fps, dropped frames, missed vblanks and frame p95 of the enabled outputs, each decoder's dropped and late frames and
    decode p95, at both bounds, as STATE counts them: the bench saw them both stand still and grow within one window, so the reader
    prints start and end and never a difference; a figure STATE does not carry is an empty cell, never a zero: missed vblanks only
    from an enabled output whose `present` is an object, since an output with no present view writes `present: null`; then, at the
    row's end, STATE's `thread.render.mmcss` and `thread.present.mmcss` claims, read back and applied), `node.threads.csv` (each
    thread's id, name, group and processor time at both bounds). The node is stopped (its tree) and waited for, at most 10 s
    (`NodeRun.ExitBound`; on Windows a stop returns before the process's handles close, so a node not ended by then is said in its
    words and breaks the leg), before its engine log is copied and its home deleted (tried five times 0.5 s apart while a file in it
    is still held; one left behind is said in the row's words); the victim is started inside the try whose finally stops the node,
    so a fault at its start never leaves a HIGH node at work through the later legs. A node leg's own bounds sum to about 9 minutes
    (the up line 90 s, five asks at 20 s, 60 s for the imports and 60 s for the decoders, the ready file 60 s, lead and window 23 s,
    90 s after it, 60 s for the stamps, 10 s for the exit), past the step's 4-minute leg deadline: a node leg that slow is stopped by
    the step as having run past its deadline, its node with it (the probe's tree), not broken with the probe's own words.
  - (2) The sampler. With `-EveryProcess` (the `prioritycost` job's alone) the sampler claims High by its own hand and sets its loop's
    thread to the highest thread priority (15 in a High process, above a HIGH process's normal threads at 13 and its AboveNormal ones
    at 14: High is the minimum beside a HIGH busy process, and below Realtime nothing is above 15 at a process's own priorities); it
    is not above a thread MMCSS has raised into the realtime band for its share, and the node's render and present threads join
    MMCSS by default (`MachineSettings.Mmcss` on; `PlatformPolicy.For`: render and present join "Games"), so the sampler, like the
    controller's stamps, can still wait on a node's render thread (whether MMCSS runs on the Server 2025 image is not read; the
    node's row records STATE's MMCSS claims so a reader can tell); the sampler is also now above the Normal victim in every leg of
    this job, the synthetic ones too, where runs 493, 498 and 502 sampled from base 6, below it, so in high-n1 and normal-n1 the
    free logical processor is shared by the victim and the sampler and the sampler wins: this dispatch's figures are read beside the
    sampler's own share before they are set beside run 502's table above, never as like for like; its first row's note says what it
    claimed and read back; its own rows (noted "the sampler") give its processor share per leg, which the reader prints beside who
    else ran (run 502's sampler, at base 6, used 1.6 to 2.9 processor-seconds of each 20 s window it sampled: 0.08 to 0.15 of a
    processor). Whether `wpr.exe`, `logman.exe`, `xperf.exe` and `tracelog.exe` are on the runner's path is read into `readings.csv`
    and printed before the legs; none is used, and whether a kernel trace would be lighter is not measured. The default jobs' sampler
    is as it was.
  - (3) The reader. A sample of `machine.processes.csv` (its rows of one time and `sample_ms`) whose cooked shares, Idle among them,
    sum past the machine's logical processors (`victim.csv`'s count) by more than half a logical processor (`Reader.ImpossibleMargin`)
    is refused: counted over the window and over the leg, said beside who else ran, and read for nothing. The margin: run 502's
    samples that kept their names summed to 3.71-4.04 on four; the renumbered ones 4.85-57.90. Processes are joined by pid (the reader
    already keyed who else ran by pid; now the node's own pid is read apart and left out of it), and the sampler now writes, per row,
    the process's raw processor time and the call's stamp and its share joined by pid across its own calls (`pid_processors`), which
    the reader takes in place of the cooked share wherever the column is there (a pid's first row reads empty and counts nothing).
    Over a copy of run 502's raw files the reader reproduces the check's missed counts (baseline 0, 0; warm-up 44; high-n1 42, 41, 41;
    normal-n1 2, 3, 65; buy-high 0, 0; buy-normal 79, 100; high-core1 7, 0; normal-core1 0, 0; normal-n 106, 281, 299; high-n 1199,
    1194, 1196; high-n-runner 1193) and refuses #02's two samples and #13's two (and one each in #04, #07, #08, #09, #10 and #23, at
    leg ends where the probe's own processes exit: the check's list), so #02 and #13 now name pwsh (the sampler) and
    WindowsTerminal, never svchost 2452, 3540 or 4964.
  - (4) `high-n1-pinned`: high-n1's threads (the logical processors less one) pinned one to each of logical processors 0 to n-2, n-1
    left free (`Os.LessOnePinned`; on SMT the free one is a busy core's sibling, said so), at HIGH beside the Normal victim, twice
    (places 8 and 15, each beside a core1 leg). Beside high-n1 it differs in the pinning alone; beside high-core1 in the free core
    with the one thread fewer that freeing a core of two logical processors takes. The reader keeps a pinned kind's leg not pinned in
    a row of its own (any kind with a pin, not only core1's).
  - The order is now 34 legs (`Legs.Order`): 1 baseline; 2 the warm-up; 3 high-n1; 4 normal-n1; 5 buy-high; 6 buy-normal; 7
    high-core1; 8 high-n1-pinned; 9 normal-core1; 10-13 node-high, node-normal, node-high-load, node-normal-load; 14 normal-core1;
    15 high-n1-pinned; 16 high-core1; 17 buy-normal; 18 normal-n1; 19 high-n1 (the middle); 20 buy-high; 21-24 node-normal-load,
    node-high-load, node-normal, node-high; 25-30 the every-processor pairs as before; 31 high-n-runner; 32 normal-n1; 33 high-n1
    (the last burned place); 34 baseline. No repeat of an existing kind was trimmed. The time: 26 synthetic legs at about 25 s and 8
    node legs at about 50 s (the node's start, imports and first decoders before the victim) are about 18 minutes; with FFmpeg and
    Mesa (the windows job's steps), the node's and the probe's builds with no build server, the clips (about 5 s on this bench), the
    quiet start (at most 90 s) and the reader, about 28 minutes. The job's `timeout-minutes` is raised from 30 to 50 and the legs'
    budget from 22 to 34 minutes (each leg still 4 at most): needed, since the node's build and the downloads alone take the minutes
    the old 30 left, and the budget still says which legs it could not hold.
- Tests: the fixture (`tools/priority-probe/fixture`) gains `leg-10-high-n1-pinned` (a pinned one-free leg: pinned to 0;1;2, free 3,
  its spread row of its own kind) and `leg-11-node-high` (a node leg on the baseline's victim rows: `node.csv`, `node.threads.csv`
  with a thread born in the window and one gone by its end, and `machine.processes.csv` with three samples: one with the names as
  the counter gave them, one where pid 600 is renamed svchost#56 while pid 601 takes svchost#57 and pid 600's cooked share is wrong
  but its pid-joined share right, and one impossible sample summing to 13 on 4; then, after the window, a sample summing 4.40 on 4,
  kept, and one summing 4.60, refused, so the margin itself is fenced; the node's row in the second sample has no pid-joined share,
  so it is in neither the node's sum nor its divisor; its class read at the window's end, Normal (base 8), differs from the one at
  work; and STATE's MMCSS claims are in its row); 16 new figures in `expected.csv` and 6 lines in `expected-summary.tsv` (114 in all). `leg-07-buy-high`'s hand-made samples summed to 5.0 and 4.8 on four logical processors; its
  probe rows' shares are lowered (2.5 and 2.8) so its samples are possible and are read as before (the probe's own rows are never
  named, so its figures are unchanged). Mutation-proved, each against `selfcheck.sh`: the refusal removed fails 8 figures and lines;
  who else ran keyed by name fails 6; the cooked share read in place of the pid-joined one fails 2; the node's rows not read fail 8;
  a thread born in the window not counted fails 1; then, with the fold-in's fixture rows: the margin 0.5 made 5 fails 2 (the 4.60
  sample kept), made 0.3 fails 2 (the 4.40 sample refused); the class at the window's end read from the class at work fails 2; the
  node's share divided over every kept window sample, an empty share counted as zero, fails 2; the MMCSS words dropped fail 1; each
  restored, `selfcheck: ok, 114 figures and lines`. Run on this bench: the probe
  built from its copy (`selfcheck.sh`), the reader over a copy of run 502's raw files (above), and the node legs short (5 s windows,
  1 s leads, `PLAYMAP_FFMPEG_DIR=/opt/ffmpeg9/lib`, `DISPLAY=:99`): `node-high`, `node-normal`, `node-high-load` and
  `node-normal-load` and `high-n1-pinned` each ran `ok`; nothing is claimed off Windows (the node read Normal at both bounds, STATE
  named no claim, the controller raised nothing, the burner pinned nothing, each said so); the node's home was deleted after each leg
  and no node outlived its leg. Every `.ps1` parses with the bench's PowerShell 7.4 (`tools/ps-parse.ps1`); the workflow parses
  (`python3` `yaml.safe_load`); `dotnet build PlayMap.sln -c Debug` whole (with `PLAYMAP_DXC_DIR`); `ModuleRuleTests`,
  `DxcNativesTests` and `HlslBuildTests` (the two that read `build.yml`) green.
- Files: `tools/priority-probe/Node.cs` (new), `Program.cs`, `Burner.cs`, `Os.cs`, `Reader.cs`, `Rows.cs`, `fixture/` (two new
  legs, `leg-07-buy-high/machine.processes.csv`, `expected.csv`, `expected-summary.tsv`); `tools/ci-tests.ps1`;
  `.github/workflows/build.yml`; `README.md`; this entry.
- Open:
  - For the owner, before the dispatch (the review's high item; nothing built for it in the fold-in): the brief said the node's
    outputs are not enabled, so that its own decode (the HAP workers and the Compute pool) carries the load and Mesa is not what is
    measured; the code does not allow it (`RenderEngine.cs` 400 skips a disabled output; `EngineSources.Acquire` is reached only from
    a draw), so the node legs enable one 64 x 36 output per clip, and by this bench's figures they mostly measure Mesa's llvmpipe
    (about 2.2 of the node's 3.1 processors, against about 0.56 for the HAP workers and decode threads): the opposite of the subject
    the owner's answer after run 502 named. The call: dispatch with enabled 64 x 36 outputs (Mesa-dominated, the thread groups the
    only split; the summary's node table says its processors include Mesa's draw), or wait for the product seam in the next item.
    Read, not run: a lighter source set (more clips, smaller frames, or HAP rather than HAP Q) might shift the Mesa/decode split, and
    the 4K HAP Q sources may be what makes Mesa's share so large (a per-source pass at the source's full resolution rather than at
    the output's size would); that wants the GL texture path read first (`src/PlayMap.Render/Gl`, the HAP upload and its
    per-source passes) before a source set is changed.
  - Outside the leave, read, not built: the node's own decode without Mesa's draw needs a product seam: a consumer that opens and
    reads a source with no enabled output (a decode-only lane in `src/PlayMap.Engine/Rendering/EngineSources.cs`, or a preview
    reader that acquires without drawing in `src/PlayMap.Render/Engine/RenderEngine.cs`). Without it, on a runner with no GPU the node
    legs measure the node with Mesa's llvmpipe inside it, and their thread groups are the only split.
  - Read, not run: every Windows path of this batch: the sampler's High claim and its loop's thread, its raw-value and pid-joined
    columns (`Timestamp100NSec` and `RawValue` of `\Process(*)\% Processor Time`, read from the counter's documentation, not run), the
    node's class claims through its home, Mesa beside `PlayMap.Node.exe` (the windows job copies it beside test hosts and
    `dotnet.exe`; an apphost's own folder is read to come first), the clip recipe on the pinned FFmpeg, the controller's High, and the
    wire's behaviour under a HIGH node that holds the processors (each ask bounded at 20 s; a node that does not get to work breaks its
    leg with words).
  - Outside the leave, seen while building: a node home whose `playmap.node.json` lacks `patternsHost` (and the other link fields)
    stops the engine at start with a `NullReferenceException` at `src/PlayMap.Engine/Host/NetworkHost.cs` 290 (`s.PatternsHost.Length`);
    the node then logs "The engine stopped on a fault nothing else caught". This batch writes every field through
    `NodeSettings.CreateDefault`, so its legs never meet it; a mend (the settings' reader filling a missing string with "") is for a
    batch whose leave names `src/PlayMap.Engine/NodeHome.cs` or `NetworkHost.cs`.
  - What the dispatch cannot say: a GPU's draw, a display's present, a Windows 11 client with the desk in the foreground, the real
    desk and supervisor, or the source of run 498's freeze and the ~551 ms rhythm; the node legs are n = 2 per kind on one VM.
  - Read, not built (the review's nit): a sample is refused by its cooked shares' sum even where its pid-joined shares are there and
    sound, so a sample a renumbered instance spoiled is dropped whole (said in `Others`' doc comment); summing the pid-joined shares
    for the refusal where the column is there is a later choice. The fold-in did make the node's share divide only over the kept
    samples that carry one for it.

## Integrator notes from the round-2 fix batch (fix-supervisor-held)

- Done: a product line, on the owner's answer 2 after the read-only check of the supervisor (Stagewatch's
  `docs/ecosystem/owner-answers.md`, its last entry before "# Commit identity": "The supervisor sees its own lateness
  (fix-supervisor-held): each step records how late it ran and how long its ask took, and a lost ask from a late step is counted as
  the supervisor held, not as the engine silent; tested on the supervisor's manual clock (the check's test design); the words that
  promise a stop never comes while frames move corrected"), with its answers 1 and 4 in the papers. The leave as edited:
  `src/PlayMap.Supervisor/Policy/SupervisorCore.cs` (`SupervisorFacts`, the silence rule, its words and the core's summary),
  `src/PlayMap.Supervisor/Windows/SupervisorHost.cs` (the step's two clock readings, the ask's deadline taken from the core, one log
  line); `tests/PlayMap.Supervisor.Tests/Policy/SupervisorTests.cs`; `docs/INSTALL.md`, `docs/round3/design/installer.md`, one
  sentence in `docs/round3/PLAN.md` (wp3-stability item 3), one entry in `docs/ROADMAP.md`; this entry. `LoopbackWire.cs` is not
  edited: the ask's elapsed time is read around its call in the host, which also takes in the time the ask's own continuation waited
  to run, the part a held supervisor adds. Nothing else under `src/`. No verb, no STATE field and no status-file field is added (the
  status file's `freezeRule` words are unchanged; the engine's preflight reads their prefixes).
  - The finding, as the check read it (`wf2/supervisor-held-findings.md`): no risk at HEAD, since the engine fills neither HEALTH's
    shown frames nor its GPU phase, so `FreezeRuleActive` stays false and no rule fires. Once wp3-stability's heartbeat fills them,
    the "HEALTH silent" rule stopped the engine whenever 10 s passed on the supervisor's monotonic clock since its last answered
    step, and `SupervisorFacts` carried nothing that told "I was held" from "the engine did not answer"; its words claimed "no shown
    frames moving while the GPU ran", neither read during the silence.
  - The mend (the check's option 2). Each step's facts carry two readings on the supervisor's own monotonic clock (`Stopwatch`,
    `SupervisorHost.NowNs`): `LateNs`, how long after the step was due it reached its HEALTH ask (due one tick, 500 ms, after the step
    before began; the first step is due as it begins), and `AskNs`, how long the ask took to return (−1 when no ask was made). The
    core steps at the reading that ends the ask, so every moment from the step's due time to that reading falls in one of the two,
    and a hold after it is the next step's lateness. `SupervisorCore.WasHeld`: a lost ask is the supervisor held when `LateNs` is
    more than `HeldMargin` (500 ms) or `AskNs` more than `AskDeadline` (400 ms, the host's deadline, now the core's number) plus
    `HeldMargin`. How that is told, and why: the ask's deadline is armed only when the step runs, so a step that reached its ask late
    was not run when it was due, and whatever the engine did meanwhile was not asked; an ask cancelled at its deadline returns within
    a few milliseconds of it on a supervisor that runs (the cancel and the ask's continuation run on the supervisor's own pool:
    recalled of the runtime, not read), so one that returned more than the margin past it had its own continuation held, and the answer it missed may have come while it
    was held. An ask that fails at once (no listener) or ends at its deadline is the engine's silence. The margin is one tick of the
    loop, since a step more than a tick late missed a tick; for the ask the same number is a generous bound, since a cancelled ask
    returns within about one timer period of its deadline on a supervisor that runs. Set equal to a tick, not measured on a real
    node.
  - The rule now: on a lost answer the time since the step before (on the core's clock) is added to the engine's silence only when
    the step was not held; a held step's time is counted apart, as the supervisor's, and moves nothing toward a stop. An answered
    step clears both. The engine is stopped when 10 s of silence are counted while the freeze rule watches and the last answer said
    the GPU ran. The old second condition (`nowNs - _framesMovedNs >= 10 s`) is gone: frames are read only from answers, so it
    followed from the first (the check's reading) and named nothing observed. Its words: "HEALTH silent for 10 s of on-time steps[,
    beside N s the supervisor was held] (the last answer, M s before, said the GPU ran; no shown frames were read since)", which name
    frames and the GPU only as what the last answer said; "steps", not "asks", since a step that made no ask (no record, a port of 0,
    a pid that is not the engine's) and ran on time adds to the silence too. The core keeps `LastStepHeld`, `HeldAsks` and
    `LastHeld` (the words of the last held lost ask), all three and `WasHeld` internal (read by the host and, through
    `InternalsVisibleTo`, the tests); the host writes `LastHeld` to `supervisor.log` once at the start of each run of held lost
    asks, and only while the freeze rule watches.
  - The cost, said in the core's summary, INSTALL.md and the installer design: on a machine kept so busy that the supervisor is held
    at every step, a truly frozen engine is caught only once the supervisor has run on time for 10 s. What still reaches the silence:
    holds below the margin at both readings (each counted step's interval is at most about a tick plus the deadline plus the two
    margins, about 1.9 s, so 10 s counted is at least 10 s of real time in which no single hold at a reading passed 500 ms); and an
    engine whose own load keeps HEALTH unanswered while the supervisor runs on time (the check's engine-side path: the next batch's).
  - The other rules, unchanged, and whether a hold could fire each (the check's paths):
    - The stale frames (3 s): no. It runs only on an answered step and compares the answer's count with the last answered count,
      each made by the engine when asked, after the one before; a count that moved sets the stale clock to the late step's time.
      (It rests on the planned count moving with every present, docs/round3/PLAN.md wp3-stability item 3.)
    - The phase budget (30 s while starting or rebuilding): yes, narrowly, and not mended here (the brief's "unchanged"). The phase's
      age is the answer's `since` read against the wall clock when the step's facts are built, after the ask returns; an answer read
      just before a long hold carries a phase that may have ended since, and its age grows by the hold (the check's example: read 24 s
      into a 25 s rebuild, then an 8 s hold, reads 32 s). Open, below.
    - Restarts, the backoff and the five-in-ten-minutes stop: no. They run on the engine's exit (the process handle), which a hold
      only delays seeing; a delayed restart is later, never an extra one.
    - The stop's grace (5 s): only after a stop already decided, and only for a hold between the step's clock reading and the stop
      event's set; the engine, a process of its own, keeps its real grace for a hold after the set. That clock reading is now the
      ask's end, before the answer is parsed and the facts built, so the window also takes in the parse and the facts.
- Tests: `tests/PlayMap.Supervisor.Tests/Policy/SupervisorTests.cs`, on the existing manual clock (the check's test design), written
  first and run against the core with the two fields and no rule (the finding): 14 failed. With the mend all 54 of the class pass
  (53 before the review's added test, which was written after the mend and mutation-proved below).
  - `ALostAskFromAHeldStepIsTheSupervisorHeldNeverTheEngineSilent` (Theory, H = 9 400, 9 500, 12 000, 20 000 ms, the hold before the
    ask or inside it), after 10 s of answered moving frames: without the rule H = 9 500, 12 000 and 20 000 returned `RequestStop`
    both ways (H = 9 400 stopped nothing and failed only on the held reading); with it none stops, the step is counted held once,
    and answers after it are watched as before.
  - `AHeldStepWhoseAskWasAnsweredWithMovingFramesStopsNothing` (Theory, the check's control): passes without the rule and with it.
  - `HoldsThatAddUpAreNeverTheEngineSilentAndOnTimeSilenceAfterThemIsCountedFromThem`: two lost asks held 5 s each; without the
    rule the second stopped; with it neither, and on-time silence after them stops the engine exactly 10 s later, its words naming the
    10 s held beside it.
  - `AHoldBetweenOnTimeSilentStepsNeitherAddsToTheSilenceNorClearsWhatWasCounted` (the review's): 6 s of on-time silence, one lost
    ask held 5 s, then on-time silence: stopped exactly 4 s after the hold, "HEALTH silent for 10 s of on-time steps, beside 5 s the
    supervisor was held (the last answer, 15 s before, ...)": a hold neither adds to the counted silence nor clears it.
  - `ALostAskFromAHeldStepWithEveryOutputClosedStopsNothing`: without the rule a stop; with it none.
  - `AnEngineSilentWhileTheSupervisorRunsOnTimeIsStoppedAfterTenSecondsOfItsSilence`: the readings of a supervisor that runs (20 ms
    late, each lost ask 15 ms past its deadline): stopped at exactly 10 s, nothing counted held, in the new words.
  - `TheMarginDividesTheSupervisorOnTimeFromTheSupervisorHeld` (Theory): at the margin, on time (stopped after 10 s); a nanosecond
    past it, held (never stopped in 40 steps), for the lateness, the ask, and a step with no ask.
  - `TheMarginAndTheDeadlineAreTheCoresOwn`: 500 ms and 400 ms.
  - `HealthSilentTenSecondsWithNoFramesMovingWhileTheGpuRanStopsTheEngine` (the on-time silent steps) is unchanged and still a stop
    at exactly 10 s; `ASlowHealthWhileFramesMoveNeverStopsTheEngine` unchanged and green.
  - Mutation-proved on this bench, each built and the class run, the source put back after: `WasHeld` always false (the rule
    removed) fails 13 (every held case and the three held margins); `HeldMargin` zero fails 6 (the on-time engine silence, the
    adding-up test's on-time tail, the three on-time margins and the constant); the ask's half removed fails 6 (each hold inside the
    ask, the adding-up test and the ask's margin); the lateness half removed fails 8 (each hold before the ask, closed outputs, the
    adding-up test and the two lateness margins); the held branch clearing the counted silence (`_silentNs = 0`), which would let a
    periodic hold keep a frozen engine from ever being stopped, fails 1
    (`AHoldBetweenOnTimeSilentStepsNeitherAddsToTheSilenceNorClearsWhatWasCounted`; the other 53 pass under it, the review's
    finding).
  - The validate, on the 10.0.404 SDK, `PLAYMAP_SCHEDULING_PROBE` and `PLAYMAP_WRITE_FIXTURES` unset: the build whole, no warning, no
    error (its analysis reported nothing in any file); the Supervisor suite whole, 119 passed and 33 not run on Linux (every one a
    `[WindowsFact]` under `Windows/`: `EngineIdentityWindowsTests` 8, `MachineFoldersTests` 9, `SupervisorStopTests` 8,
    `SupervisorPipeTests` 4, `RunningFromInstallTests` 2, `GrownRecordTests` 1, `SessionProbeTests` 1), not counted green; the Engine
    classes that read the supervisor's status or load its assembly (`git grep -l 'SupervisorStatus\|PlayMap.Supervisor' --
    tests/PlayMap.Engine.Tests`: the `Install` namespace, `PidRecordHostTests`, `ModuleRuleTests`, `WindowsPlatformTests`) 28
    passed. No Engine class reads `SupervisorFacts`.
- Files: `src/PlayMap.Supervisor/Policy/SupervisorCore.cs`; `src/PlayMap.Supervisor/Windows/SupervisorHost.cs`;
  `tests/PlayMap.Supervisor.Tests/Policy/SupervisorTests.cs`; `docs/INSTALL.md`; `docs/round3/design/installer.md` (the freeze row,
  a held-supervisor row, the never row, the heartbeat row's second path, the `SupervisorTests` row); `docs/round3/PLAN.md` (one
  sentence); `docs/ROADMAP.md` (one entry); this entry.
- Open:
  - The engine-side path (the check's): the engine answers HEALTH on its pool threads below its own AboveNormal decode workers and
    render thread, so a saturated engine can leave HEALTH unanswered while its frames move, and a supervisor that runs on time then
    counts that as silence and stops it. fix-engine-health-thread (the owner's answer 3) answers HEALTH from a snapshot on a thread
    of its own above the pools; the heartbeat (wp3-stability item 3) lands only after both, by the plan's added sentence.
  - The heartbeat with no round trip, the better design at the root (the owner's answer 4): in docs/ROADMAP.md, not built.
  - The phase budget's narrow path above: an answer read before a hold carries an old phase. A design, not built: the host passes
    the step's `AskNs` with the phase's age and the core judges the phase's age at the earliest the answer could have been made
    (the age less the ask's elapsed time) whenever the step was held; or the heartbeat with no round trip, whose record carries the
    time it was written. The owner's call, since the rule was to stay unchanged.
  - The host's part is read, not run: the two readings in `SupervisorHost.StepAsync` and the log line run only on Windows, and no
    host test drives a held step. The check's host test (a `[WindowsFact]` with the clock and the ask through `SupervisorPlaces`, the
    ask advancing fake time inside itself and returning null) needs those seams in `SupervisorPlaces`, which this batch did not add
    since the core carries the rule; a batch that adds them can reuse `SupervisorStopTests`' place and fake engine.
  - The margin (500 ms) is set equal to the loop's tick, not measured. Whether a held supervisor's ask is
    lost, and how often a real node holds a Normal-class service past 500 ms at the two readings, is a rig line (the check's: a
    priority-probe leg running the supervisor's real ask loop beside a stub engine that logs when it wrote each answer), the owner's
    call; the probe's tools were not touched here.

## Integrator notes from the round-2 fix batch (fix-priority-probe-node, mended after run 505)

- Done: amends the fix-priority-probe-node entry above; tools and CI only, nothing under `src/` or `tests/`. Run 505 (the push of
  c11aa904) failed on the Linux and Windows jobs at `SettingsGateTests.NoCodeButTheNetworkHostWritesTheSettingsFile`: "tools/
  priority-probe/Node.cs names the settings file". `NodeRun.WriteSettings` built `NodeSettings.CreateDefault` and wrote it into the
  node's home itself, a second writer of a file whose one writer is the network host. The fence stands as it is; the probe now gives
  its node a home and a class only through the product's own paths, and nothing in `tools/` names the file, saves or loads settings.
  What each setting the probe had written is given by now:
  - The home, its pairing token and its keys out of every uploaded folder: `--home` on a fresh folder of the machine's temporary
    files, which the node's first start fills with its own defaults (`EngineHost.StartAsync` loading through `NodeHome`, a new node
    id and token); deleted after the node stops, its engine log copied first, as before.
  - Loopback trusted: the node's own default (`TrustLoopback` true), so the probe's line wire from 127.0.0.1 asks no pairing; the
    token the node made stays in its home, unread.
  - Ports 0: no product path takes 0 (`--http` and `--wire` take 1 to 65535, the sync port no option): the probe asks the machine for
    two free ports just before the start (`NodeRun.FreePorts`, each listener let go first) and passes them as `--http` and `--wire`
    (`EngineEntry.Usage`); the sync port (UDP) is the node's default, one node at a time (the legs run one after another, each node
    waited for before the next). The node binds only at the end of its start, seconds after the handout, so another process can take
    one of the two ports in that gap (ports 0 were atomic; these are not): the engine then ends `BindRefused` (exit 3, both
    refused) or comes up with its wire or web closed (its up line says `closed`). `NodeRun.LaunchAsync` meets either by stopping
    that start, keeping its logs as `node.refused.log` and `node.engine.refused.log`, and starting the node once more on the same
    home and two new free ports, said first in the row's words ("retried: …"); the up line is then read only from the engine
    log's lines past the first start's. A second refusal breaks the leg with its words; any other failure breaks it at once.
  - Bind loopback and no announce: no product path (no option, no verb). The node binds every interface and announces itself (Show
    Bus hello, mDNS) as a node on a show network does; on the runner its other listeners take only paired lines (the product's
    pairing; loopback alone is trusted), and its hello carries no secret. What announcing costs the node's figures is not measured.
  - `machine.process`: the node's own verb. STATE's `machine.platform.settings.process` is read once the wire is up; where it is the
    leg's class (high, the node's default) nothing is set; otherwise `MACHINE SET PROCESS NORMAL`, which the node keeps (the settings'
    one writer) and claims at once (`EngineCore.Machine.cs`: QOS, PROCESS and GPU-PRIORITY are claimed again when set;
    `docs/wire/machine.md`: "claimed again at once"), so no restart is needed and none is made; an answer other than `applies:
    "now"`, or a refusal, breaks the leg with its words (`the node did not take its class: …`). `applies:"now"` is answered even
    when Windows refuses the class ("… is kept, and Windows refused it now"), so on a platform that claims (STATE's
    `machine.platform.name` not `none`) the answer's `claim.applied` is read too: a claim missing or not applied breaks the leg
    with the node's words ("the node kept PROCESS NORMAL and windows did not apply it: …"), and "applied now (read back …)" is
    written only for an applied claim; on the platform `none` the words say "kept, not claimed on this node". The class is read
    back from the OS once the node is at work and at the window's end, and STATE's `process.priority` claim beside it, as before;
    the words of what was set go to the node row's words. A node leg at NORMAL runs its start at the node's default HIGH until the verb lands, before
    any clip is imported or the victim starts, so the window never holds it.
  - The name: `--name "Priority probe node"`.
  The leg kinds' labels, the summary's node words, `ci-tests.ps1`'s and `build.yml`'s comments and README's Build section say the
  class is the node's default or set by its own verb, no longer "its home's settings"; `expected.csv`'s why for `node_class_asked`
  says the same (its value unchanged).
  The review's items, answered: the class taken only on an applied claim (above); the free ports' gap met by one more start
  (above); README's Build section and the reader's node heading and summary say the node binds every interface and announces
  itself (the Show Bus hello, mDNS) as a node on a show network does, a cost in its figures not measured apart; the two rewrapped
  paragraphs (README, `build.yml`'s `prioritycost` description) wrapped to their neighbours' width.
- Tests: `dotnet build PlayMap.sln -c Debug` whole (with `PLAYMAP_DXC_DIR`), no warning, no error; the Engine suite's `Host`
  namespace with `ModuleRuleTests`, 86 passed, 1 not run on Linux (`NodeLogTests.ARollRefusedByAHeldFileLandsOnceTheHandleIsLetGo…`,
  a `[WindowsFact]`), `SettingsGateTests` among them with the fence unchanged; `DxcNativesTests` and `HlslBuildTests` (they read
  `build.yml`) green; `tools/priority-probe/selfcheck.sh`, `selfcheck: ok, 114 figures and lines`; every `.ps1` parses with the
  bench's PowerShell 7.4 (`tools/ps-parse.ps1`, 8 files); the workflow parses (`yaml.safe_load`). The node legs run short on this
  bench (the probe built from its copy, Release; `tools/PlayMap.Node` Debug; two 4K HAP Q clips of one second, 16 chunks; 5 s
  windows, 1 s leads; `DISPLAY=:99`, `PLAYMAP_FFMPEG_DIR=/opt/ffmpeg9/lib`): `node-high`, `node-normal`, `node-high-load` and
  `node-normal-load` each `ok`; the engine logs read "Priority probe node (…) is up: wire <the free port>, web <the free port>";
  the high legs' words "process high: the node's own setting at its start; not set", the normal legs' "process high to normal by
  MACHINE SET PROCESS: kept; not claimed on this node (… the platform seam is Windows only)"; every home deleted, no node outlived
  its leg; the reader read the four legs. The retry, on a scratch copy of the probe outside the tree whose first handout was forced
  onto ports another process held: the wire's port taken (the node up with "wire closed") and both taken (the engine ending 3) each
  retried once and ended `ok`, the row's words starting "retried: …", the refused start's two logs kept beside the leg's; every
  handout taken (a copy forcing it each time) broke the leg with "the node's start was refused a port twice …", no node left
  running. After the fold-in, the same checks again: the whole build, no warning, no error; the `Host` namespace with
  `ModuleRuleTests`, 86 passed, 1 not run (the same `[WindowsFact]`); `SettingsGateTests` and `DxcNativesTests` 22 passed;
  `HlslBuildTests` 6 passed; `selfcheck.sh` ok, 114; every `.ps1` parses; the workflow parses; the four node legs short, each `ok`.
  Not run off Windows: the class read back from Windows after the verb and the claim's `applied` from a real platform, the
  free-port handout on the runner, and the node bound to every interface under the runner's firewall.
- Files: `tools/priority-probe/Node.cs`, `Program.cs`, `Reader.cs`, `fixture/expected.csv`; `tools/ci-tests.ps1` (a comment);
  `.github/workflows/build.yml` (the `prioritycost` input's description and the job's comment); `README.md` (Build, the node legs);
  this entry.
- Open:
  - A bind address and announce-off for a node that should be heard only on loopback (a bench or a probe) have no product path; if
    the owner wants the probe's node quiet on the runner's network, the smallest seam is an engine option beside `--http`/`--wire`
    (`--bind <address>`, read into the running settings as the ports are, never saved), for a batch whose leave names
    `src/PlayMap.Engine/EngineOptions.cs` and `Host/EngineHost.cs`. Not needed for the legs to run.
  - The Windows paths above are read, not run, until the next `prioritycost` dispatch; how often the runner's other processes take
    a handed-out port before the node binds it is not measured (each retry is said in its row, so the next dispatch counts them).
  - What binding every interface and announcing costs a node's figures is not measured apart from the rest of its work.

## Integrator notes from the round-2 fix batch (fix-node-settings-missing-fields)

- Done: a product line, on the owner's answer 2 after fix-priority-probe-node (Stagewatch's `docs/ecosystem/owner-answers.md`, its
  last entry before "# Commit identity": "The engine's start-up fault on a node home whose settings lack the link fields
  (`NetworkHost.cs` 290, a NullReferenceException on `s.PatternsHost.Length`) is mended …: a missing field reads as its default, the
  node says so once in its log, a test fences it"), and its answer 1 for one line of `docs/ROADMAP.md`'s lab list. The leave as
  edited: `src/PlayMap.Engine/NodeHome.cs` (the reader); `src/PlayMap.Engine/Host/EngineHost.cs` (the one log line); one new test
  file under `tests/PlayMap.Engine.Tests/Host`; `docs/ROADMAP.md` (one lab-list line); this entry. Not edited: `Pairing.cs` (the
  record: the defaults are the reader's, `CreateDefault` already names a fresh node's), `ProjectJson.cs` (its `Sanitize` is
  generic over every model graph and holds no node-settings rule), `NetworkHost.cs` (the reader carries it). Nothing else under
  `src/`.
  - The cause, confirmed by reading and by the tests at HEAD: `NodeSettings` (`src/PlayMap.Core/Bus/Pairing.cs` 139-175) is a
    positional record; System.Text.Json fills a constructor parameter the file lacks with `default(T)` (NodeHome's options set no
    `RespectRequiredConstructorParameters`): null for a string, a default `ImmutableArray` for `TrustedAddresses`, 0 for a port,
    false for a bool. `NodeHome.Parse` (`WithoutNulls`, `Deserialize`, `Ids.IsValid` on the node id only, `ProjectJson.Sanitize`)
    passed it on; `Sanitize` mends the default list (to empty) and nothing else of the record (a `System` type, a string, keeps its
    null). A key written as null already read as missing (`WithoutNulls`). At HEAD the new start test failed exactly as the fault:
    `NullReferenceException` at `NetworkHost.StartAsync` (`NetworkHost.cs` 290), the node never up.
  - The packages' own settings (`NodeSettings.<Word>.cs`), read: every package's member on the record is an init property with an
    initializer (`… { get; init; } = <X>Settings.Default`), and every member of every package record is an init property with an
    initializer, so a package or a member the file lacks (or writes as null) reads its default: Align, Audio, Companion, Content,
    Control, Decode, Fleet, Fx, Led, Machine, Optimise, Output (`Present`), Phone, Show, Sync, VideoIo, Wall, Web; Capture, Gpu and
    Observe hold nothing yet. The one exception, read, not edited (outside the leave): `MachineSettings.Locked` is a
    `LockedDriverSet?` (`src/PlayMap.Core/Machine/MachineSettings.cs` 45), itself positional, as is its `LockedAdapter` (100): a
    `locked` object present in the file but lacking one of its strings reads that string null (a missing `locked` reads null, which
    the type allows). Open, below.
  - The rule, per field of the primary record, applied at the reader (`NodeHome.FillMissing`, before `Deserialize`: each key of the
    primary constructor the file's object lacks is filled from one template, `CreateDefault(<the load's default name>)` with
    TrustLoopback false, Announce false and RequireHttps true; the keys are taken from the constructor by reflection, so a field
    added later is filled from `CreateDefault` without a new rule, and the test below covers it):

    | field | a missing one reads as | why | today (HEAD) |
    |---|---|---|---|
    | `nodeId` | not filled: the damaged path (the file kept as `.damaged`, a fresh id, name and token kept by `KeepIdentity`) | today's path, as asked | the same |
    | `name` | the load's default name (`--name`, else the machine's name; a read-only read: the machine's name) | the name a first run and the damaged path give a file without one; today's path is a null `Name` (`Parse` checks only the node id, `Sanitize` leaves a string null), which the batch's goal of never null rules out, so a missing name takes the name a first run and the damaged path give | null |
    | `bind` | `""` (every interface) | `CreateDefault`'s; reachability, not authority: a fresh node's own bind; the listeners that parse it through `NetAddress.ParseBind` (the hello, the announcer) read a null bind so, while `NetworkHost` (about 207, `Bind.Trim()`) and `ControlService` (368, `Bind.Length`) fault on it; the token below gates what reaches it | null (the readers that call `Trim()` on it fault) |
    | `httpPort`, `wirePort`, `syncPort` | 9940, 9941, 9942 (`ShowBusConstants`) | `CreateDefault`'s | 0 (an ephemeral port nobody knows) |
    | `token` | never `""` (open): a fresh token (`Pairing.NewToken`), the file kept beside as `.damaged`, every other field kept as the file holds it, the file written; a read-only read takes no settings (null), as for a file that does not read | fail closed: `""` asks for no token. The damaged path's other fields would be reset (`KeepIdentity` keeps three); this keeps them all, since they read. Written because a fresh token not written would be another one at every load, and the desk's read would never match | null |
    | `trustLoopback` | false (no loopback trusted without a proof) | the value that does not widen access | false (the same) |
    | `trustedAddresses` | `[]` | `CreateDefault`'s, and the narrowest | `[]` (already, by `Sanitize`) |
    | `requireHttps` | true (plain HTTP refused off loopback) | the value that does not widen access; `CreateDefault` has false | false (wider) |
    | `announce` | false (no hello) | the value that does not widen access; `CreateDefault` has true | false (the same) |
    | `patternsHost`, `patternsToken`, `stagewatchHost`, `stagewatchKey` | `""` (no Patterns to follow, no token for it, the first Stagewatch heard, the key in the credential store) | `CreateDefault`'s; none widens access (`stagewatchHost` is only read while `stagewatchEnabled`) | null (`patternsHost`: the fault) |
    | `stagewatchEnabled` | false | `CreateDefault`'s; following nothing widens nothing | false (the same) |

  - Written back: no, for every field but the token. A load that filled fields writes nothing; the next save by the one writer (the
    network host's `PersistSettings`) writes every field. The fence (`SettingsGateTests.NoCodeButTheNetworkHostWritesTheSettingsFile`)
    holds unchanged: the token's write is NodeHome's own damaged path (its `SaveSettings` call has no receiver, as the first-run and
    damaged ones).
  - The one log line: at the node's start, the one load that may find them (`EngineHost.StartAsync`, after `LoadSettings`, where the
    engine's log is first made), a warning on `PlayMap.Engine.Host`: "The node's settings file lacked patternsHost, stagewatchHost,
    trustedAddresses, which read as their defaults; the next settings change writes every field." (the token among them adds that a
    fresh one was made, every paired peer pairs again, and the file is kept beside as `.damaged`). Names only, as the file spells
    them, never a value. `NodeHome.LoadSettings(string, out ImmutableArray<string> missing)` (internal) carries the names; the public
    `LoadSettings(string)` and `ReadSettings()` say nothing (the desk's read and the network host's later loads among them).
- Tests: `tests/PlayMap.Engine.Tests/Host/SettingsMissingFieldsTests.cs` (new, 21), written first and run at HEAD (the token's start test added at the review's fold-in):
  - `AFieldMissingFromTheFileReadsItsRule`, a Theory over every primary-constructor parameter of `NodeSettings` by reflection (16
    rows): a file whose every field differs from a fresh node's, that one key removed, read through `ReadSettings` and loaded through
    `LoadSettings`: no string null and no default list; the rule's value (above); every other field as the file held it; the read the
    same as the load but the name; nothing written and nothing beside, but for the node id (the damaged path) and the token (never
    `""`, not the file's, `.damaged` holding the file's bytes, the written file read back with that token by the read and the next
    load, every other field kept; the read-only read null). At HEAD 11 rows failed (name, bind, the three ports, the token,
    requireHttps and the four link fields) and 5 passed, as they should (nodeId, trustLoopback, trustedAddresses, announce,
    stagewatchEnabled already read their rule). Its default branch refuses a `bool` field it does not name ("decide what a missing
    <field> reads as"), so a security-relevant bool added later is not filled from `CreateDefault`'s possibly wide value without its
    author deciding its rule (`stagewatchEnabled` is named: false).
  - `ANodeWhoseFileLacksTheLinkFieldsStarts`: a real node (`HostRig`) on a home whose file lacks `patternsHost`, `patternsToken`,
    `stagewatchHost` and `stagewatchKey` starts, its network host's settings `""` for the four, STATE read, its wire taken. At HEAD:
    the fault, `NullReferenceException` at `NetworkHost.cs` 290.
  - `TheStartNamesTheMissingFieldsOnceAndNoValue`: a file lacking `patternsHost`, `stagewatchHost` and `trustedAddresses` with a
    recognisable token, Patterns token and Stagewatch key in it: once stopped, exactly one line of the node's log names the three
    (and not `bind`), and no line of the log nor the journal carries any of the three values. At HEAD: the fault.
  - `AWholeFileReadsAsItWasByteForByteThroughASave`: a file with every field: the load writes nothing (bytes and time), reads every
    field as written, and a save of what it read writes the same bytes. Passes at HEAD (it fences the mend reaching too far).
  - `TheDesksReadOfAFileThatLacksFieldsWritesNothing`: `ReadSettings` of a file lacking the four link fields reads them `""` and the
    file's token, the file unchanged (bytes and time); of a file lacking its token, null, unchanged, nothing beside. At HEAD: the four
    read null.
  - `TheStartOnAFileWithoutItsTokenMakesOneAndSaysSoWithNoValue`: a real node on a home whose file lacks `token` and `patternsHost`
    starts with a fresh token (not `""`, not the rig's), `.damaged` holding the file's bytes, the file read back with that token; one
    log line names `token, patternsHost` and says `.damaged`; neither the new token nor the Patterns token nor the Stagewatch key is in
    any log line or the journal.
  - Mutation-proved, each against the tests as written, the source put back and rebuilt after: the fill removed (the template's
    values not put in) fails 14 (the 11 rows, the start and the log tests with the fault, the desk's read); the token's rule set to
    `""` (with the token path off) fails the token row and the desk's read (a read-only read not null); the log line carrying the
    token and the Patterns token fails the log test (a line holds a value); the log line never written fails the log test.
  - The validate, on the 10.0.404 SDK, `PLAYMAP_SCHEDULING_PROBE` and `PLAYMAP_WRITE_FIXTURES` unset: the build whole, no warning, no
    error (its analysis reported nothing in any file); the Engine suite's `Host` namespace whole (`SettingsGateTests`,
    `SettingsReaderTests`, `NodeCredentialStoreTests` and the new tests among it), 100 passed, 1 skipped (a `[WindowsFact]`), and its
    `Spine` namespace whole (`NodeSettingsTests` among it), 121 passed, 4 skipped, both with the variables unset; the other classes
    that read a node home (`Fleet`, `Machine`, `MediaImportRefusalTests`, `SourceReleaseTests`), 130 passed with the variables of
    `tools/setup-dev.sh start` (four of them need the display: without it they fail before any settings are read, "no render host:
    no display"). Core and Net unchanged, not run.
  - The committing validate, after the review's fold-in (the token's start test, the Theory's refusal of an unnamed bool, words):
    the build whole on 10.0.404, no warning, no error; the Engine suite whole in three parts that name every test once: `Host`
    101 passed, 1 skipped, and `Spine` 121 passed, 4 skipped, with the variables unset; the rest 1,168 passed, 2 skipped with the
    variables of `tools/setup-dev.sh start` (its first run, on a build made without `PLAYMAP_DXC_DIR`, failed the six DXC tests of
    `Shaders` with "libdxcompiler.so is not beside the worker": the folder is read by the build, as the loop says; rebuilt with it
    set, `Shaders` 40 passed). Core and Net unchanged, not run.
- Files: `src/PlayMap.Engine/NodeHome.cs`; `src/PlayMap.Engine/Host/EngineHost.cs`;
  `tests/PlayMap.Engine.Tests/Host/SettingsMissingFieldsTests.cs` (new); `docs/ROADMAP.md` (the lab list: the show machine's node
  figure, the priority probe's node legs at HIGH and NORMAL on the show laptop with its GPU and the desk in the foreground; the probe
  sets no pass mark on a figure, so its mark is its own leg rule, and the line is reported not run); this entry.
- Open:
  - Outside the leave, read, not edited: a `locked` driver set present but lacking a string (`LockedDriverSet`, `LockedAdapter`,
    `src/PlayMap.Core/Machine/MachineSettings.cs` 45 and 100, positional) reads that string null; `DriftTo` would then compare a null.
    The mend is the same rule one level down (a missing string reads `""`), for a batch whose leave names that file or a fill of
    nested positional records in `NodeHome`.
  - Only the start says the names. A file edited while the node runs to lack fields is filled silently at the network host's next
    load (`NetworkHost.Fresh`, before a settings change) and then written whole; one edited to lack its token gets a fresh token
    there with no line (the node's token changes under its paired peers, as any hand edit of the token does). A line from that load
    is the owner's call.
  - Not run off Linux: the Windows paths are the same code (no platform branch); `File.Copy` over an earlier `.damaged` and the
    durable write are the damaged path's, already run by the Windows job.

## Integrator notes from a CI mend (the 413 test's port, after run 506)

- Done: tests only, nothing under `src/`. Run 506 (the push of 8e41259a) failed, beside the settings fence a54c3473 mended, at
  `StagewatchLinkTests.AStagewatchThatAnswers413SaysItsWordsAndHoldsNothing` on the Linux job: "Assert.DoesNotContain() Failure:
  Sub-string found … String: "following Stagewatch at 127.0.0.1:41307" Found: "413"". The test's last check asked that no "413"
  be left in the link's words once Stagewatch takes the context; the words it read were right (the refusal gone), but they name
  the fake Stagewatch's port, which the machine chooses, and port 41307 carries the three digits. The check now asks that the
  refusal's own words (read before Stagewatch's bound is raised) and "(413)" are gone, which no port can carry; what the test
  proves is unchanged. The other digit checks under `tests/` (`git grep -n -E 'DoesNotContain\("[^"]*[0-9]'`) were read: each
  reads words built from fixed inputs, none a port or an address the machine chooses.
- Tests: the class `StagewatchLinkTests` whole, run three times.
- Files: `tests/PlayMap.Net.Tests/StagewatchLinkTests.cs`; this entry.
- Open: none.

## Integrator notes from the round-2 fix batch (fix-software-class)

- Cause, measured: the fourth `prioritycost` dispatch (Actions run 44985717411 on 990847f3, "run 510": a hosted Windows Server VM, 4
  logical processors on 2 cores, no GPU, two legs a kind). A NORMAL process that alone misses 0 of 1200 frames finished 17 and 29 of
  1200 beside a node drawing in software at HIGH (the node on 3.83 and 3.84 processors), and missed 262 and 285 of 1200 beside the same
  node at NORMAL. The class HIGH is documented for a process whose threads are mostly blocked; a software renderer's are not.
- Done (the owner's yes to decision O2 of the cross-app plan; `MachineSettings.cs`, `PlatformPolicy.cs`, `MachineRows.cs`, `GpuDevice.cs`,
  `GlBackend.cs`, `Seams.cs` and `RenderHost.cs` are round 3 packages' files, so through the amendment lane, round 3 PLAN §5.7):
  - `GpuAdapterInfo.IsSoftwareName` is the one list of software renderers by name (it was the GL backend's own); a name it does not know
    is a GPU's and keeps today's class. `IOutputBackend.DrawsInSoftware` carries the device's answer to the engine.
  - `PlatformPolicy.ForRenderer`: the default HIGH is claimed as NORMAL while the node draws in software. `MachineSettings.ProcessChosen`
    says a person set the class by `MACHINE SET PROCESS`; that class is claimed as set. A settings file from before the field reads
    false: a HIGH in it was the default (setting HIGH was refused as "already high").
  - The class is claimed in Configure as before, when nothing has drawn, and once more under the renderer as the parts start: a node on
    software is at HIGH from its first claim until its render host is up.
  - Said in the `process.priority` claim's words (STATE, `MACHINE STATUS`, `MACHINE SET`'s receipt), a journal row, a warning in the
    node's log, and preflight's row `machine.process.software`: information at the default, amber with the fix `MACHINE SET PROCESS NORMAL`
    where a person set HIGH.
  - `tools/ci-tests.ps1`: the node host measurement's leg A asks for process class high by its home (the default is now NORMAL there).
  - `tools/setup-dev.sh`: the bench's FFmpeg came from a "latest" address that now answers 404; it takes the release the CI jobs pin,
    held to its published hash.
- Tests: `SoftwareRendererTests` (the table of names, an unknown one among them; a person's class; a GPU's refusal unchanged);
  `PreflightMachineTests` (a fake renderer's name through the claim, STATE, the row, the journal, `MACHINE STATUS`, `MACHINE SET PROCESS
  HIGH` and its fix; a GPU's name says nothing); `PlatformPolicyTests`; `NodeHostTests` reads the class the renderer calls for back from
  Windows on the Windows job. Run: the whole build, no warning; Core's suite whole (1687); Platform.Windows' whole (88, 8 Windows only);
  the Engine suite's `Machine`, `Spine` and `SettingsMissing` classes (179, 4 Windows only); Render's `Gl` classes (88). The other suites were left to the CI
  jobs this push starts.
- Files: the seven above; `src/PlayMap.Engine/EngineCore.Machine.cs`, `Machine/MachineNode.cs`, `Machine/MachineParts.cs`,
  `Machine/MachinePreflight.cs`; the tests named, `MachineRig.cs`, `NodeExe.cs`; `docs/PLATFORM.md`, `docs/wire/machine.md`,
  `docs/round3/design/platform.md`, `README.md`, `.github/workflows/build.yml` (two comments), the two tools; this entry.
- Open:
  - A node with a GPU that keeps every processor busy for another reason (decode past its budget) still claims HIGH: the show machine's
    figure decides that (the lab line in `docs/ROADMAP.md`).
  - `DmaBufImporter`'s own list of software renderers answers another question (which importers to try) and stays its own.

## Integrator notes from the round-2 fix batch (fix-priority-probe-sampler)

- Asked: the owner's yes to decision O3 of the cross-app plan, "fix the probe and run it again", after the fourth dispatch (run 510)
  lost its sampler's first seconds in some legs, failed on a burner that came up late beside a HIGH node, and could not say which of
  the node's threads were Mesa's. Tools and papers only: nothing in the product changes.
- Done:
  - One machine sampler for the whole job, up, raised to High and writing before the calibration and the first leg (waited for at most
    60 s, a warning past it), stopped after the last. Its every-process file is the root's (48 MB at most; it was one a leg of 4 MB); the
    reader cuts it to each leg by time, a line at a time, and still reads a leg's own file where an older run wrote one.
  - A node leg's burner is started, claims its class and parks its threads before the node is started (`burner.armed`), and is given the
    victim's window by file (`burner.window`). One that burned only after the window is the leg's outcome `late burner`: exit 0, warned by
    the job, named in the tables, counted with no kind.
  - The node's class is compared with the class it claimed (STATE's `process.priority` claim), no longer with its setting: since
    fix-software-class a node on this runner claims NORMAL while its setting reads high, so the HIGH legs now set it.
  - `node.threads.csv` gains each thread's base and current priority at both bounds and the module it was started in
    (NtQueryInformationThread, Windows). An unnamed thread is grouped by that module: Mesa's where it is one of Mesa's files, else
    `unnamed (<module>)`, since a library that starts threads through the C runtime reads as the runtime's.
  - STATE's output and decoder figures are headed as cached: what the node last published, not a reading taken at the bound.
- Tests: `tools/priority-probe/selfcheck.sh`, the first fixture unchanged (114 figures and lines) and a second, `fixture-job` (9: the
  job's one file cut to a leg, priorities and modules by group, a late burner's leg). On this Linux bench two live node legs of 5 s
  (node-high-load, node-normal), both whole, the burner parked before the node and burning 3 s before the window; a burner given a window
  already past still wrote its files and ended 0. `tools/ci-tests.ps1` parsed by PowerShell 7.5, not run: its Windows half (the sampler,
  the thread's module and priority) is first run by the dispatch.
- Files: `tools/priority-probe/*.cs`, `selfcheck.sh`, `fixture-job/`; `tools/ci-tests.ps1`; `.github/workflows/build.yml` (words);
  `README.md`; this entry.
- The dispatch's reading ("run 511", Actions run 51165848096 on 16aca4a1; the same kind of runner, 4 processors, Mesa's software renderer;
  a window is 1200 frames of the victim at 60 Hz):
  - The mends held. The sampler wrote 893 rows from before the first leg to after the last, at High, for 0.035 to 0.084 of a processor;
    no leg had a late burner, so node-high-load is measured for the first time. Every leg's class read as claimed.
  - No contention: both baselines missed 0 of 1200.
  - Node at HIGH: the victim finished 35 and 38 of 1200 frames, its longest gaps 1691 and 944 ms; the node held 3.83 and 3.85 of the 4
    processors. With the CPU burner beside it: 15 of 1118 and 14 of 1200 finished, gaps of 3.1 to 5.0 s.
  - Node at NORMAL: 326 and 229 of 1200 missed (27 % and 19 %), the node on 3.00 and 3.28 processors. With the burner: 378 of 710 and 476 of
    1013 missed (53 % and 47 %), the node on 1.36 and 1.76; the burner was ready 8.2 s and 3.1 s into those windows, so they are short.
  - The four unnamed threads were Mesa's, read by module: 3.32 to 3.40 processors at HIGH (about 88 % of the node), 2.48 to 2.61 at NORMAL.
  - What HIGH bought the node: 6.8 to 7.1 pictures a second against 5.3 to 6.0 by the end of a NORMAL window (8.0 to 8.1 at its start), and
    decode p95 of 9 to 15 ms against 22 to 71 ms (STATE's cached figures).
  - So on a software renderer HIGH takes the whole machine from everything else for about one picture a second, which is what
    fix-software-class stops. Not measured, and not decided by this: a node with a GPU, a full-rate decode, the desk in front on Windows 11.

## Integrator notes from the round-2 fix batch (fix-engine-beat)

- Asked: the owner's yes to decision O1 of the cross-app plan, "build the heartbeat in place of the engine-health batch" (its Annex A is
  the brief). fix-engine-health-thread is not built: the snapshot it would have answered from is posted by a pool timer, so it stops
  exactly when the pool is held.
- Done (`RenderEngine.cs`, `RenderHost.cs` and `EngineEntry.cs` are round 3 packages' files, so through the amendment lane, round 3 PLAN
  §5.7):
  - `EngineBeat` (Core): one 64-byte record of eight words under a sequence word, odd while it is written; a reader takes it whole in at
    most four tries or not at all. `EngineBeatWriter` is the render thread's pen; `EngineBeatMemory` the section, opened with its owner
    checked, or the process's own memory in a test.
  - The supervisor makes the section for each start, named as that start's stop event with `-beat` after it, by CreateFileMapping with
    its access list given at the call: the show user (INTERACTIVE where none is named) reads and writes, SYSTEM and administrators
    read, the owner may only read the list. One of that name that exists already is not used, and the engine starts without one.
  - The render thread writes at the end of every frame, a faulted one too, inside the frame path's allocation count, and once more with
    the phase `unknown` as its loop ends. `RenderEngine.ShownFrames` is a count that only grows of the pictures windows took;
    `ShowingWindows` the windows of the last frame that did not say they were covered.
  - The supervisor's HEALTH ask, its 400 ms deadline and the words that weighed a lost answer are gone. Each step reads memory. A step
    more than 500 ms late decides nothing and adds nothing to any count. With outputs open and the phase `running`: 3 s of the same
    shown count, or 10 s with no new record, stops the engine.
- What changes on an installed node: the freeze rule is live. It never was: no engine filled the counts it read.
- Not caught, and said in the papers: an engine that hangs before its first frame (it has written no record, and a start slower than the
  budget must not be ended); one frozen output beside a moving one (one sum, as designed); a render loop that ended (it says so, and the
  rule waits, as before). Any process of the show user can forge the record, the trust HEALTH had.
- A gap this closes for the supervisor: it asked 127.0.0.1, where a node bound to a LAN address does not listen. The pre-install armed
  check still asks there; it needs its own row (Open).
- Tests: `EngineBeatTests`, `HeartbeatHostTests` (every pool worker held for 2 s and the record still
  advances, judged by the supervisor's own 10 s so a loaded machine's slow frames are not a failure; with the write moved to the pool it
  stands still and fails; five runs beside twelve busy processes passed), `SupervisorTests`
  on the record, `SupervisorBeatTests` (Windows: the access list, another account's section refused, a frozen engine asked to stop and an
  11 s hold stopping nothing, through the real section), `SupervisorStopTests` (the engine without a section runs and says so),
  `PresenterSeamTests` (the counts). Every render-host test's thread now writes a heartbeat, so the allocation fences cover it.
  Run: the whole build, no warning; whole suites Core (1699), Supervisor (111, 38 Windows only), Engine (1396, 7 skipped), Render (420,
  1 skipped), App (259), Net (342; its three Chromium page tests could not start their page on this bench, see Open). The Windows halves are read from the two Windows jobs this push starts.
- Files: the above; `SupervisorNames.cs`, `SupervisorHost.cs`, `Native.cs`, `SupervisorCore.cs`, `SupervisorPolicy.cs`, `InstallFacts.cs`,
  `InstallPreflight.cs`; `PlayMap.Supervisor.csproj` (a comment); `docs/INSTALL.md`, `docs/ROADMAP.md`, `docs/ARCHITECTURE.md`,
  `docs/FLEET.md`, `docs/wire/install.md`, `docs/round3/PLAN.md`, `docs/round3/design/installer.md`, `docs/round3/design/stability.md`,
  `README.md`; this entry.
- Open:
  - The rule on a real installed node with a display: the lab's supervised run (L11).
  - The system counter through a machine's sleep is unmeasured; a step after a sleep is late by any clock that counted it.
  - The pre-install armed check on a node bound to a LAN address alone.
  - The epoch is written as 0 and the phases `starting` and `rebuilding` by nobody until wp3-stability-2's rebuild exists.
  - `tests/e2e/phonescan/load.mjs` takes a global Playwright's module object as it is when it shows more than one export; the one on
    this bench (1.63) shows fourteen, none of them `chromium`, so the three page tests of `PageTests` fail here before a page opens.
    Not this batch's. Where no Playwright is installed those tests are skipped.
- CI on this batch (67a07d01): Linux, Windows and the installer green, so the section's access list, the refusal of another account's
  section and the frozen engine stopped through the real section are proved on `windows-2025`; not on an installed node with a display (L11).

## Integrator notes from a mend (a make-safe line's hold, before its wait was up)

- Seen: `AirHoldTests.ALineThatDarkensHoldsTheRoomDarkAndChangesNothingElse` found the room held 99 ms after its line was heard; the
  wait is 100 ms (`MakeSafe.TurnWaitMs`). Unhelped, 2 of 60 runs beside others.
- Cause: the lane's tick took how long ago the line was heard off its own instant, read as the tick began, so what passed since then
  counted as waiting, and the hold came early by that much; how much that is on a show machine was not measured.
- Done (`EngineCore.Panic.cs`): a line waits from the instant it was heard, put on the show's time line by the clock's own mapping, with
  no second reading beside it; the holds are judged against the show clock once the lines are taken in, so a tick that stood still past
  the wait lays the hold itself; and a PANIC's `AT +ms` counts from when it was heard, whatever passes as its hold is laid (it came as
  much later as the tick had run).
- Tests: three in `AirHoldTests` that let time pass inside the very tick; each failed on the sources it mends.
- Not changed: `RenderHost.Led.cs` reads the machine's clock and then the show's as it dates an LED frame, so that date is off by the gap
  between the two; read, not measured.
- Seen after it, once in a run of 565 of the engine's tests: STATE asked for off the lane threw "Collection was modified" as the lane took a
  hold off.
- Cause: STATE and the context are written on whichever thread asks, and what they say of the holds was read from the lane's own lists while
  the lane laid, let go and brought back.
- What it did, each staged since with such a fault put into STATE or the context of a real engine behind its real doors: the web port's
  `/ws` screen that met it was cut with no close words, and had to dial again; `/api/state` and `/api/context` answered 500, once; a line of
  the wire was answered `ERR` and its connection lived, but a HELLO or a SUBSCRIBE STATE that met it was answered twice under its one id, OK
  and then ERR, so a client that takes the first answer believes it is greeted or subscribed, and it heard no STATE push until it subscribed
  or dialled again (a second HELLO does not bring them back); the wire's push to all was logged and the next change pushed. Read and not
  staged: the post to Stagewatch was counted and sent again in five seconds. The air and the holds were never touched.
- Done (`EngineCore.Panic.cs`, `EngineCore.ShowMode.cs`): the lane puts one picture of the holds, never changed after, where it builds the
  levels, before STATE is said to have moved for them; every reader off the lane takes that picture once. No lock, and nothing made on a
  tick that changed nothing. An output whose light is back now moves STATE as it leaves its line's hold: until now a STATE kept from before
  went on naming it while another output of the same line waited for its projector.
- Tests: three in `AirHoldTests`; the readers' and the light's failed on the old sources, the third holds the order of picture and word.
- Not changed: one STATE takes the picture for its Show item, its headline and `air.held` each, so the three may be of two pictures when a
  hold moves between them; the STATE after it agrees.
- A second cause of the same kind, found by racing readers against the lane: a panic's lines (its projectors, its effects) are in a table
  safe beside writers, but STATE ordered it with LINQ, which takes the count and then the rows. A line added between the two threw out of
  STATE as above; one dropped between them (a PANIC CLEAR before the panic's instant) left a `devices` row of nulls. The panic itself was
  never touched.
- Done (`EngineCore.Panic.cs`): the table copies itself in one step, and the copy is ordered. Test: one in `AirHoldTests`, two readers
  beside a panic called and cleared again; it failed on the old source in each of ten runs, five on each runtime, eight by the throw and two
  by a null row.
- Done (`SacnInput.cs`, `ArtNetInput.cs`, `ControlService.cs`): the same fault in STATE's `control.dmx.sacn`, on a node with sACN input on.
  The sources heard were in plain dictionaries the control loop changes as a console comes, goes or falls silent, and STATE walked them on
  the asker's thread. The loop publishes the list whole, replaced only when a source comes, goes or says another name, address or priority
  of itself. A source that comes or goes costs its own row and not the list: laying the whole list for each one, 1000 packets with 1000 new
  CIDs beside 2500 held took 850 ms and 254 MB, and now take about 200 ms and 2 MB. The list replaced moves STATE: until now a console that
  said it was going stayed in STATE until the other one on its universe sent a frame or was lost. When a source was last heard is no longer
  in the list: it moves with every packet and nobody read it. Art-Net's list, which nothing reads yet, is kept the same way.
- Done (`WebSocketSession.cs`): a STATE that faults no longer ends a `/ws` screen. The next asking comes 200 ms later, whatever changes
  meanwhile; with none written for a beat's time the screen hears `live:false`, since what it shows may no longer be so, and the pongs and
  receipts it is sent meanwhile do not put that off (every connector pings oftener than a beat); a fault of the probe that says whether
  anything moves on its own takes no frame with it; the fault is logged at once and then once a minute with its count. A line that faults (a
  bare STATE or CONTEXT, a topic as it opens) is answered with the fault's receipt.
- Done (`WireSession.cs`): STATE, the context and the project are read before `OK subscribed`, and the push is wanted before anything is
  said, with the door's pushes of that kind held for that moment (of that kind only: a STATE long in the writing for one client holds up
  whoever asks for STATE, and nobody's context or project): a fault is one `ERR` and changes nothing, no push comes before the OK, and no
  change between the first line and the pushes is lost (it was, when it came just there). HELLO's own answer stays where it is, before the
  handshake that may follow it, so a greeting that faults is no second answer: the client is greeted and its STATE comes as a push.
  `OK paired` and `OK open` are said before the greeting's STATE is read, so a slow one keeps no client waiting for them; `OK subscribed`
  waits for its first line.
- Done (`LineSessions.cs`): STATE, the context and the project pushed to all are read each by itself, a line is remembered as pushed once it
  has been, and one that faulted is asked for again every second. The door's pushes stay whole, one after another: a listener of all three
  hears the project before STATE and its context or after them, never between, as before (STATE's starts wait for the context pushed with
  it). The probe that says whether anything moves on
  its own is logged as the pushes' faults are, at once and then once a minute (it wrote a row a second for each door).
- Done (`EngineCore.Timecode.cs`): what is said of a chase is only what the lane publishes, and the lane publishes it wherever it makes,
  loads, lets go of or drops a run. Until now a chase that came back disengaged after a restart, or was set again after being let go of, was
  said wrongly until the lane's next tick, and one turned off stayed among the published ones when it was the last. A chase's words and its
  last jump move STATE with the rest: STATE read between a playlist's new name (or a jump under code that stands still) and the lane's word
  of it kept the old one until something else moved. A freewheeling chase's words count its milliseconds and move nothing. While a chase
  acquires, its words give the rate its line measures, which goes with the frames of code: STATE is written afresh for them and its
  revision stays, as for the code itself, so a chase with a tight `JUMP` whose code comes unevenly pushes no more than it did.
- Done (`MediaBackend.cs`): the sweep copies its index in one step.
- Tests: each failed on the old sources, on both runtimes: `SacnTests`, `ArtNetInTests`, `SacnInTests`, `WebSocketFaultTests`,
  `WebSocketTopicTests`, `WireFaultTests`, `WireServerTests`, `TimecodeStateTests`, `MediaIndexTests`. One in `TimecodeStateTests` holds
  what was so and has to stay: a freewheel's count moves no revision (it fails when those words are counted).
- Open (`LineWriter.cs`): a client that subscribes again to a kind it already has can hear the newer line first and an older one after it:
  the first line is queued with the replies while an older push still waits in its kind's slot, and the slots are written last. The next
  push puts it right. As before; seen only under load. The mend is `SayPush` emptying its kind's slot, since its line was read later.
- Open (`HttpHost.cs`, `CommandRunner.cs`): `/api/state`, `/api/context` and a bare `STATE` or `CONTEXT` in `/api/cmd` still answer 500 to a
  fault behind them, that request alone; the next one is answered. Read, not run here.
- Open (`CommandRunner.cs`): a line that faults writes one Error, its stack with it, for every line asked, on every transport and now on
  `/ws` too, where the first one used to end the connection: 500 such lines on one screen wrote 500. The bound belongs in the runner, which
  counts and logs in one step for all of them; the faults of the pushes and the frames are bounded already.
- Open (`SacnInput.cs`): the number of sources held on a universe has no cap, as before; a sender that gives a new CID with every packet is
  held to 2.5 s of them, each merged with the rest. A cap refuses a console, so which one and at how many is a decision of its own.
- Open (`WebSocketSession.cs`): a frame on its way as a `/ws` connection ends is cut, and a cut send resets the socket: the screen that is
  closing, or one that is closed for a message past 64 KiB, sees the connection drop instead of the close and its reason. As before; on a
  machine kept busy, 3 of 1500 closes made right behind a change, and none of 1500 made with nothing on its way.

## Integrator notes from a CI mend (the engine's suite on Windows ran out of time)

- Seen: run 555, on `main`, failed on Windows with no test failed: `PlayMap.Engine.Tests(deadline)`, stopped at 30 minutes. The same
  sources took 23 min 13 s in run 554.
- Cause, in part: four test classes were `IAsyncDisposable` alone, which xunit 2 never asks for, so the exports' tests left their
  services running to the suite's end. In the runs before the mend (554, 555) the scheduling probe counts about 3,400 pool items a second
  from those tests on; in the run after it (556) the pool stays at about a quarter of that or less. Which test was at work when 555 was
  stopped, the log does not say.
- Cause, the rest: the suite had grown to between 20 and 29 minutes, and run 555's runner was slower through its middle.
- Done: the four classes let go of what they make, and `TestClassTests` holds every class of the suite to it. The suite names a test that
  has run for a minute, and again each minute after (`xunit.runner.json`). On Windows it runs on a runner of its own, `windows-engine`,
  beside the rest, given what the `windows` job gives its suites by the same steps; its deadline is 60 minutes. `tools/ci-tests.ps1`
  says which job runs which project, refuses a job or a project it does not know, and gives a project nobody named to `windows`;
  `WindowsSuiteJobTests` hold the workflow to it.
- Not changed: every test runs on every push, as before; the Direct3D 12 leg stays in the `windows` job and still asks
  every project, the Engine's among them (it has no such test today).

## Integrator notes from a mend (three older faults of the air's sound)

- Seen: while an item faded in over another its sound was at the other's volume, and jumped to its own at the switch. A clip whose file
  only a delivery package has was silent. A film whose sound begins after its picture was heard early by that much, and so was all that
  follows a hole, for good.
- Done (`AirAudio.cs`): the item that sounds is at its own volume from its first block. The lane notes an incoming item's volume at each
  tick, so an edit while it fades in is heard; the one before is stopped before the new one's volume is set, or the output's thread put the
  old one back (207 of 1000 hand-overs under load). A clip's sound is looked for where its picture is, packages included, and a package's
  place counts only where the file is. `problem` says a file that stopped reading.
- Done (`FfmpegAudioDecoder.cs`): each frame's time is held against the place the sound has reached. A tenth of a second or more moves it at
  once, with silence, by what lasts of it over the next second; less is eased at 0.4 %, a second at a time, after each second it has stayed on one side.
  A first rule moved anything over 10 ms at once and cut healthy files: the times of Vorbis from other muxers swing by 11 ms, of WMA by 26, of recordings
  stamped as packets came in by 80. Over 418 whole files made here and 261 of FFmpeg's own samples no healthy one is cut, and nothing is
  said that is not so.
- Done, found on the way: a file whose drive or share comes back is heard again, MP4 and MOV too (after a seek to a file's very first byte
  FFmpeg 9's reader of them finds nothing more); a trimmed ALAC film keeps all its sound (FFmpeg's frame threads give nothing for a good
  packet beside one that the edit list leaves out, so sound is decoded on one thread); a damaged stretch of a transport stream is read past.
- Done (`SoundSurvey.cs`): an export's survey reads with that decoder, so what it says of a clip is what is heard. `SoundTrack.cs`: a written
  file whose sound begins 20 ms late is refused.
- Found by a second reading of that mend and mended (`FfmpegAudioDecoder.cs`): an easing once begun ran to its end though the times had come
  back, and a clock that stood still could ask for one so long that memory was written outside its bounds. An easing is now a second long,
  of 192 samples at most, and is measured again after it. One wrong time silenced the rest of a file: a time past the end the file states
  moves nothing, one that proves wrong is undone, and a seek always reads the file again. Which files have times is a list of those that do,
  and no longer of those that do not (a WAV with WMA in it and bare AC-3 and DTS were eased by times FFmpeg only counts). Vorbis in an AVI
  was 20 to 145 ms late, Opus of 8 kHz in an MKA lost its first 32 ms. A whole part cut from a recording was called cut short, and is not;
  the words for a file that ends early say what is known: where it ends, and what the file says. A hole is named to an export by the longest
  that its item plays.
- Found by a third reading and mended (`FfmpegAudioDecoder.cs`): one following frame was asked to bear a jump out, but in a transport stream one time
  stands for several frames, so a single damaged bit bore itself out: up to 46 s of silence, or the rest of the file late by as much where a packet
  was lost beside it. Up to a second is now decoded ahead (2048 frames at most) and the sound moves by the least the times are off by all through it; nothing
  is read ahead in a file whose times are in their place. The same rule fills holes followed by lone packets or by packets stamped in groups, which stayed early.
  A hole past the end a joined file states is filled: that length is one part's.
- Found by a fourth reading and mended (`FfmpegAudioDecoder.cs`, `SoundSurvey.cs`): what lasts of a jump over the next second was still believed
  where the times had only begun again or went on as no sound does, so files that played whole before the first of these mends lost sound: short Ogg
  parts joined end to end, films whose clock ran at another speed, sound alone that overlapped itself. The rule is turned round: the sound plays on
  unless the times that follow say one thing for a whole second, and it is passed by only beside a picture, or to take back silence that wrong times
  had put in. The place of a file's or a seek's first frame is weighed the same way. An export no longer refuses a clip for damage past the part it
  plays.
- Found by a fifth reading and mended (`FfmpegAudioDecoder.cs`, `SoundSurvey.cs`): a second is read ahead as a file is opened and after a seek too, or
  the first wrong time was believed by itself. A clock that began again at a join was up to a day of silence (MPEG's runs over after 26 hours); in a
  sound alone a minute or more is another clock, as where recordings of a running stream are joined. A recording that others were put into goes on after
  them, and an MKV or WebM cluster whose time reads as the file's first, or an OGG recorded from a running stream, no longer adds silence. A share or
  drive that comes back is opened anew, over HTTP too (FFmpeg answers a short seek from what it had buffered, on the dead connection). A recording in
  fragments that was joined from its middle is not called cut short, and one that was broken off is. An export stops where a clip's sound cannot be
  read to its end, also where the damage reaches that end.
- Found by a sixth reading and mended (`FfmpegAudioDecoder.cs`): a recording into which an advert was put was silent after it for as long as the
  recording had run by then, unless the advert's clock began within 10 ms of the recording's own first time, or where the recording's clock ran on
  under it. Every line left by times that go back by more than a second is kept now, and a tenth of a second for each join since is allowed for what
  the coders put in there. A seek to the end of a recording joined to one with an earlier clock skipped seconds of the other or played nothing to
  the end of the file: it is read from a second before its landing now, and a wrong time is told from a join by that. In a sound alone a seek into
  the first tenth of a recording whose clock begins a minute or more on played nothing.
- Found by a seventh reading and mended (`FfmpegAudioDecoder.cs`): an advert a few tenths longer or shorter than the time it was given was followed by
  silence for as long as the programme had run, and beside a picture the sound stayed late by that to the end of the file. The picture goes by the file's
  own times whatever was joined, so no jump puts the sound later than those beside one now; in a sound alone the programme's line is found within a
  second. Of more than 16 parts put in one after the other the recording's own line was the first forgotten: it is kept. The second read of a seek asked
  for a time before the file's first where a recording begins with a moment of another whose clock is far ahead, or found the time it asked for in a
  recording after the landing: it ran to the end of the file then, and nothing was heard. The landing itself is read where that happens.
- A seek to the place the decoder already stands at, with nothing taken from it, reads nothing.
- Tests, each failed on the old sources: `AirAudioTests`, `PackageSoundTests`, `SoundPlaceTests`, `SoundProblemTests`, `ExportSoundTests`.
- Open (`AudioOut.cs`): OpenAL holds a source's gain to 1, so with the master at full an item's volume above 1
  is heard as 1 and an export has it louder. The mend is
  `SourceFloat.MaxGain` set to 4 where the source is made, or both held to 1; what a show was mixed by ear with would change either way.
- Closed since (`AudioOut.cs`): the same item loaded again after its volume was edited began one step (10 ms) at the old one. A step sets the source's
  gain after it has asked the timeline now.
- Closed since (`PlaybackLanes.cs`): `Refresh` took an edited item's source and place but not its volume, so the item on the air was heard at its
  new volume from its next load on. The notes on two PANICs, an edited volume and LED output's first frame, below, say how it goes now.
- Open (`EngineCore.Export.cs`): `SoundFile` says over again what `AirAudio.PathOf` says, without its two checks: a package deleted by hand
  stops an export whose clip has a file of its own. One function for both closes it.
- Open (`MediaBackend.cs`): the picture looks for a clip's relative location in the project's own folder; the sound and an export look in the
  folder a mirror backup keeps for the show too (`ProjectFolderForFiles`), so there a clip can be heard and not seen.
- Open (`HapPieces.cs`): an optimised version's sound is its source's packets as they are. After a hole in PCM sound the rest is early in the
  version, a source with Opus or FLAC sound that begins late is refused, and so is one whose sound overlaps itself. It is heard only where
  the source is not here.
- Open (`FfmpegAudioDecoder.cs`): what the decoder's rules still miss is in docs/ROADMAP.md's open fixes. The PANIC lines' stage and order, and a
  file asked for on the lane, which stood there too, are closed since (below).
- Known: wrong times that go on for more than a second and land inside the file are silence up to them, however soon after that they come back; a
  seek past them is heard at once. A file that states no length has no end to hold them against. WMA in an
  AVI is up to 45 ms early, as it was before.
- Known: a sound file of WMA, without a picture, begins with 43 to 92 ms of silence, which is what its times say; a WMV film is exact.
  Recordings joined end to end play through, and a seek past a join lands by the file's own times. A share that dropped is asked
  for again by the output's next resync, and a handle the system has given up on needs the item loaded again.
- Not run: a real sound card, a real network share and a pulled drive.

## Integrator notes from a mend (LED output's OFF, said off from the moment it is asked)

- Seen: run 567 failed on `windows-engine` with `LedHostTests.WithOutputOffNothingIsSampled`, 6 frames sampled where 5 were.
- Cause, as old as the sender (`LedSender.cs`): its thread took the OFF, sent the rig its black frames, and wrote that it was off only after them.
  Whoever asked in between was told on: the render thread sampled a frame more, and STATE could say "sending" for that moment. A changed rig was
  said as the old one for as long in the same way. Nothing wrong was sent: the thread drops what comes after an OFF.
- Done: what was last asked is kept by itself, written as it is asked, and it is what every reader is told; what the thread does is its own.
  `LedSenderTests.WhatWasAskedIsSaidWhileTheSenderCarriesItOut` asks at each packet of a stop, and failed on the old source.
- Closed since (`RenderHost.Led.cs`, below): a frame that was being read back from the card as output went off was sent first as output came on
  again, a moment before the right one.

## Integrator notes from a mend (two PANICs, an edited volume, LED output's first frame)

Two PANICs and their lines (`EngineCore.Panic.cs`)
- Seen: `HeldTurnTests.ABurstEndsAsStrictOrderEndsItAndTheRoomIsSafeMeanwhile` failed now and then. A line that ended wrote its stage over that of the
  line a later press had begun since, so STATE could say a shutter was "applied" that had not been sent; and of two lines for one projector, or for
  the effects, the earlier could run last, so a cleared room stayed shut or bypassed.
- Cause: each line went its own way from the moment it was sent, and nothing but chance decided which came first to the projector's door or to the
  lane. The stage was kept by the projector's name, whoever wrote it.
- Done: each projector, and the effects, have one way (`PanicWay`) that a panic's lines go one behind the other. One is under way at most and is let
  end; the newest asked for since goes then; one that had not begun is never sent, and the journal says `gave way unsent`. The place on the way is
  taken in the panic's own turn on the lane, so the order is the presses'. A line that only waits for its instant takes its place as that comes.
- Nothing under way is cancelled: a projector moves its blades though the connection is cut, and one that serves one controller at a time drops the
  next connection meanwhile. So a clear pressed while a shutter closes waits for the answer, or until the driver's own time-outs give it up.
- Each line stands at the projector's door (`DeviceManager`'s gate) from the moment its PANIC's row is written, and asks its way only as the door
  lets it in whether it is still the newest. So a poll that falls due after the press, and a hand's command given after it, go behind it. The line
  runs by the same gate, row and words as a hand's `DEVICE SHUTTER`, with a handler of its own (`SendPanicLineAsync`); its row, and its stage where it is
  refused, mask the secrets the node holds as a hand's row does. On its way to the door it passes the queue in which commands wait for an edit's end
  (`DeviceService.SyncLinksAsync`) once, as a hand's does: twice put it behind a hand's given later.
- A device edited meanwhile gets another door. The line under way is still waited for, whichever door it went through; one that waits stands at the new
  door too, from the lane's tick on or as the line before it ends, and begins once however many doors it stands at. Let in at the old one it goes from
  there, ahead of what stands behind it, where that still leads to the same projector (a new name, output, projector or poll interval), and the new door
  stays shut until it has ended. Where the edit changed where or how the projector is reached, it goes by the new door alone.
- Done too: a line has its own stage, and STATE says the last one's; `waiting` is new. A line that says the same as the one before it still goes
  behind it, for a hand's `OPEN` may stand between the two. The effects' line is asked in the very turn on the lane that runs it whether a newer one
  was asked for. A line that finds the node stopping says it was not sent. Whatever goes wrong with a line, or with a listener to STATE, the next
  goes.
- `PanicLineTests`, twenty-nine cases, hold the order, the stages, the journal, and a device edited or taken out meanwhile. `PanicProjectorTests`,
  twenty-two, run the real driver against a PJLink projector on a socket, one that serves a single controller and one that serves several: a clear
  while the blades close, a PANIC while they open, four presses in a row, a line the driver gives up, a poll that falls due after the press, the
  device edited while the blades move, and a hand's command after the clear. These, `LedFirstFrameTests` and the burst test ran together
  twelve times, six of them beside six busy workers: no failure. The eight cases on an edit, the queue and the masked row, added after that, ran forty
  times in a process of their own, twenty of them beside six busy workers: no failure.
- Known: a panic's line still waits behind a poll or a hand's `DEVICE` command that stood at the projector before it. After an edit of the device one
  of those may still be under way at the old door as the line goes to the new one (docs/ROADMAP.md).
- Open, older than this (docs/ROADMAP.md): commands for every projector wait while an edit waits for one projector's poll, and two that waited there
  may, rarely, change places at the door. No test holds the order of those two; `PanicLineTests` holds that the line passes the queue once.
- Open, older than this and found on the way (docs/ROADMAP.md): what `PANIC CLEAR` forgets to take back after HARD, and after a second panic that was
  still waiting for its instant.

The volume of the item on the air (`PlaybackLanes.cs`)
- Seen: an edit of the playing item's volume was heard when the item was next loaded.
- Cause: `Refresh` gave the lane the edited item, and left the lane's own volume, which is the one the sound reads.
- Done: the lane takes the live list's volume with the item: for SET, the desk's slider and UNDO alike, held or playing, by GO or taken from another
  node. In a list a chase drives the volume alone is taken. A draft's volume, or that of a commit that waits, is not heard before it lands; an item
  that left the list keeps the one it had. Nothing else of the lane moves, and an edit that changes no volume still wakes no reader.
- `ListVolumeTests` and `AirAudioTests.AnEditOfTheSoundingItemsVolumeIsHeardAtOnce`: eight of the nine cases failed on the old source. The ninth
  (`BLIND COMMIT NEXT`) holds that a draft is not heard early.
- Cost: a volume edit of an item on the air publishes the lanes once more; the desk's slider sends its edits throttled, as before.

LED output's first frame after ON (`RenderHost.Led.cs`)
- Seen (by reading, now by test): a frame the card was still reading back as output went off stood in the pass's ring, and was sent first at the next ON.
- Cause: while output was off the pass was in no frame, so nobody took the read out; and an OFF and ON between two frames was not seen at all.
- Done: reads are counted as they are asked for and as they come back, so each is known to be from before the last OFF or after it, and the earlier
  ones are dropped. While off the pass stays in the frame, sampling nothing, only until the card has handed back what it held. The engine's own word
  that its state moved tells of an OFF that no frame saw; each OFF is noted once, so the state moving while output stays off costs the first frame of
  the return nothing. A node that never turned LED on has the pass in no frame, as before.
- Done too: an OFF and ON inside one frame, or inside each of several in a row. The frame under way as the output goes off samples nothing, and a read
  that is being copied for the sender is not handed over: its buffer goes back to the sender's pool of four, which would run dry without it.
- `LedFirstFrameTests`, twenty cases over a card that answers when told to: a verb, a hot backup's role and a rig emptied meanwhile; no frame between
  OFF and ON, frames and a card that answers, frames and one that does not; with a slot free and with none; and the two places within a
  frame. All failed on the old source. Three more: an OFF and ON in each of two and of three frames in a row, and that the first frame of an ordinary
  return is sampled.
- Open then, closed since (the entry on LED output's OFF and ON, below): OFF and ON that both come before the sender's thread wakes.
- Known: a read the card fails to give back is counted as still on its way until the context goes: the pass then stays in the frame while output is off,
  and for each such read one good frame more is dropped after an ON.
- Not run: a projector, a sound card, an LED node or a real card; the browser and desk were not driven by hand.

## Integrator notes from a mend (a sound file that does not answer, and a sound that has ended)

- Seen by reading, then in tests: a sound file on a share whose machine has gone held the show lane. The lane asked on its tick whether the file was
  there, and at the next hand-over it waited for the old decoder's read (`AirAudio.PathOf`, `AudioOut.Stop`). Every other line waited with it.
- Done (`AudioOut.cs`, `AirAudio.cs`, `FfmpegAudioDecoder.cs`, `MediaInput.cs`): a service step takes its one instant under the output's lock, reads the
  file with no lock held, and hands the samples over only if the same item still plays. `Play`, `Stop` and `Dispose` wait for no read: a feeder left in one is
  replaced by another, and ends by itself when the read does. A decoder is closed once, by `Dispose` or by the read that was under way then, so no
  memory is freed under a read. A file is looked for and opened on a thread of its own, and closed on one.
- The bound is eight files open, opening or closing (`AirAudio.MostFiles`). A system gives such a read up in about a minute, and eight is more items than a
  person tries in that time. Past it the next item is silent and STATE says why; the lane never waits. Going back to an item whose opening is two
  seconds old or less takes no second place.
- An opening that hangs may hang after the share is back, so the file is asked for anew beside it: after five seconds and ten more, three asks at most,
  while fewer than four files are held; and when a person goes back to the item. Why an item is silent is said only once no ask for it is left, and
  never of an item that is heard by another ask, from the tick that hands that one over on. The two seconds after which
  the sound before it is silenced, and STATE says that the file does not answer, are counted from when the item was last wanted anew, whatever older ask for it still hangs.
- The volume is applied after the timeline was asked and before anything is queued or begins, in the step itself and again at every block a read hands
  over, however long the read took. So a file that answers after a PANIC, or at MASTER 0, is not heard at the level from before, and one that answers
  while the item is paused does not begin. Where the gain does not move, the sound is the same sample for sample.
- The node's end: one second in all for a feeder's read and for files to close, and no wait for a read that has been held for a second already. Then they
  are left. Their memory stays theirs until the read answers or the process is gone.
- A sound that ended before its item was asked for sound, with a resync, again and again until the item ended: 544 MB were read in 14 s of a small
  `.mpg` whose sound is 2 s long, and 2 MB are now; over the files tried up to 233 resyncs were counted, and none are now. What tells an end from a
  stop inside the sound is one more ask, and only where the sound was heard from the file's first packet. Elsewhere a place that gave nothing is asked
  again after 0.25 s, 0.5 s, 1 s and so on, with no longest wait: one would read the rest of an `.mpg` again and again until the item ends. The length
  a file states settles nothing: joined recordings state the first one's or none that is right. A jump of the timeline forgets what was believed.
- A file that is written to is asked again. That is told by its size, asked for through the open file, and by the time it was written, which only its path
  gives: a share may take a tenth of a second for that though it reads quickly, and one such call before a seek puts every sync beyond its 50 ms, so the
  sound comes as scraps. So the output makes no call by path on the way to sound: not for a seek, a sync or a fill, nor at an end that a loop or a seek
  leaves within 0.3 s. One exception is the decoder's own, as before: an Ogg file sought backwards is opened again by its path. Only an output that waits
  in silence looks (`Voice.Look`), at the size 50 ms into the wait at the earliest and at the time 300 ms into it, or 50 ms once an ask has shown that
  the end was none. Each of the two then rests for 50 ms or for twenty times as long as its answer took, whichever is longer, counted anew from where the
  next silence begins; an ask within a silence that gives nothing begins none. A seek out of the wait has to let a look under way end.
- The rest makes the looks few on a slow share, so they alone would leave a copy with its whole size silent for seconds each time. Where the
  time's rest is longer than 250 ms (an answer of more than 12.5 ms), a place that gives nothing is asked every 250 ms once an ask has ended a silence
  or a look has found the file written to, until it has been silent for twice as long as then (`GapsLike`), and only after that with doubled waits or as
  an ended sound. On a quicker disk the looks tell it and cost no read. A film that is not written to has no such silence, and a silence that a
  seek ended is none. What the first silence costs is in docs/ROADMAP.md.
- A review of this found two ways in which an ended sound was asked every 250 ms again for minutes on such a share, with up to the rest of an `.mpg` read
  each time. An answer by path that failed, or that found no file for a moment, passed for a writing, and so did the next good one: now the system's last
  word stands until it says another. And the time the item stood paused in a silence counted as its length: now only the time sound could have been heard
  in does. `SoundEndTests.AnAnswerThatFailsIsNoWriting` and `APauseIsNoPartOfASilence` failed before.
- What was written between the last ask that gave nothing and the first look is told by no look, so the file is asked once more after the first at
  each of the two. A file seen to have changed is asked at once, and while such asks give nothing after 50, 100, 200 and then 250 ms. Of a 0.3 MB `.mkv`
  played twelve times while it was written 60 MB were read in all, and 526 MB by the output before these mends; beside the silences both had, it was
  silent for 90 ms in all, and that output for 60 ms. `.wmv` comes in scraps of 50 ms at each such place, as before.
- The sound heard is the same: of 2760 random runs (138 files, each played with 20 scripts of seeks, loops, pauses and rates) 2710 gave the same samples
  before and after. Most of the others were of joined recordings, or the old output was silent for a moment in them. In AAC, after a seek back from past
  the end, a few blocks differ, since that decoder's output depends on how often it was asked before: by 82 dB below full scale at most in a whole
  sound, by about 45 dB below it at the peak for some tens of milliseconds where the sound has a hole, and by 31 dB for 10 ms in one damaged file. In
  joined recordings one of 272 seeks into eight `.vob` files lost the rest of a sound that the old source found by asking at every step, and none of
  272 into eight `.ts`; and a join may be silent for up to about 0.2 s longer.
- Joined `.mpg` entered by a seek may stand one packet (24 ms) off its place after a join, as a later ask lands a packet beside the one before. Over 50
  entries into one file that was so at 4 where the old source was exact; at 16 both were off, and at none the old alone (at 18 the place could not be
  told from the sound). At which entries it happens depends on the moment of the ask.
- The tests' HTTP server (`HeldShare`) sends in pieces with a pause after each. At full speed the system's buffer for the line could grow past the way to
  the place a test goes to; FFmpeg then read on to it on the connection it had and asked for nothing, so a test that held the next ask waited 10 s in vain:
  13 of 1200 such waits on a loaded machine, in the base's sources too, and none of 800 since.
- Changed in existing tests: `AudioTests` waits for the last step's read, which now comes after its clock; `HotPathClosureTests` names the method's new
  parameter; `ComputeTests` has other words beside the same count. What each asserts is the same.
- `AirAudioTests`: an edited volume is at the output one step earlier, so its helper reads the block of the instant itself and one step fewer is waited
  for; the levels asserted are the same.
- Tests, failed on the old sources: `FrozenSoundTests`, `SoundEndTests` and `HandOverTests` (Media), `FrozenAirSoundTests` (Engine). The frozen reads
  are an HTTP server that holds its answer and, on Linux, a pipe nobody writes to, which the system holds as it does a dead share.
- Open (`FfmpegAudioDecoder.cs`, found here, as before): a seek into the last tenths of a second of an MPEG program stream's sound plays what is before
  that place, and an Ogg film with Vorbis sound plays pieces of its sound again past its end (docs/ROADMAP.md).
- Run with calls by path delayed by 80 and 1500 ms: the sound is heard all the time after one sync, as by the output before these mends. With each read
  delayed by 15 to 300 ms both sound alike, and both come as scraps from about 60 ms a read on (docs/ROADMAP.md): a sync stands at the instant
  before its read.
- Not run: a real share whose machine goes, a pulled drive, a real sound card, Windows.

## Integrator notes from a mend (what PANIC CLEAR takes back, and a projector that is edited while commands wait)

One door for each projector (`DeviceManager.cs`, `DeviceService.cs`)
- Seen: a hand's `DEVICE` command that waited at a projector was lost as the device was edited, and the one under way answered `ObjectDisposedException`
  though the projector had carried it out. Commands for every projector waited while an edit waited for one projector's poll, and two that waited
  there could change places. After an edit two commands could be under way at one projector, and the one given first could land last. A PANIC's line that
  waited as the node stopped ended now and then with no row, its stage `sent`.
- Cause: the door was the driver's, a semaphore that went with it under whoever waited, and the new driver's knew nothing of the old one's. The links
  were made the project's by a task that every command had to pass.
- Done: a door is the device's and outlives its drivers. A place at it is a number taken as the command is given (`DeviceManager.Stand`), before anything
  is awaited; the manager hands the door to the lowest under its one lock. An edit puts the new driver behind the door and waits for nothing. Who is
  inside ends with the driver it was let in to, which is closed once nobody uses it; who waits is given the new one.
- Same projector means same protocol, host and port. An edit that leads elsewhere opens a door of its own, so a corrected address waits for nothing of
  the dead one. A hand's command that still waited was given for the projector before, and is answered `not sent: the device was set to another
  projector while this waited for the one before`. A panic's line goes with the device. A door that is left is kept while somebody is at it: a device that
  comes back to that address, by UNDO or by hand, finds it with the command under way still inside, and waits for that.
- A device taken out answers what waits (`not sent: the device was taken out of the show while this waited`); what is under way ends and is answered. A
  poll of a projector the device left is let go of.
- As the node stops everyone who waits is told `not sent: the node is stopping`, a command under way is answered as sent without an answer, and the
  manager closes once every place has been left: a panic's line leaves its place after its row, so none goes without one.
- A place that is sent away stands at no door from then on, however late it is left: a panic's line that was refused as its device was taken out is left
  only once its row is written, and UNDO may have put the device back by then. While a place sent away still named its door, leaving it took the device that
  was back out of the manager: in the project, but without state or polls, and every command refused `No projector link`, until the next edit of a projector.
- The panic's own way (`PanicWay` in `EngineCore.Panic.cs`) is what was left of it: one line of a key under way at most, one waiting, a replaced one gives
  way with its row. That a line stood at two doors, and was tried again on each tick, is gone with the need for it.

What `PANIC CLEAR` takes back (`EngineCore.Panic.cs`)
- Seen: the effects stayed bypassed, or a shutter closed, after a clear that said it cleared: after a second press, and after a press on one output, a
  second `AT +<ms>` on another, and a clear before that instant.
- Cause: the clear asked which outputs were FX-OFF or SHUTTER by then. HARD had made them HARD. And a line dropped unsent took the line before it, of
  the same words, out of what was known.
- Done: for each projector and for the effects the engine keeps which outputs asked for the line, whether one went, and the last. A cleared output is
  taken off; where none is left and one went, the opposite line goes, and a line that only waits for its instant is dropped with nothing sent. So a
  shutter opens by the devices that were closed, also where the device belongs to another output, or its output is gone from the show, by then.
  `PANIC CLEAR` of every output clears one that is gone from the show too; it stood in the panic for good before.
- Changed in existing tests, all in `PanicLineTests`: `ALineWhoseDriverAnEditTookAwayGoesByTheNewOne` (was `ALineWhoseDoorAnEditTookAwayGoesToTheNewOne`)
  expected the panic's line to reach a projector beside a hand's command that had not been answered, which is the overlap mended here; it now expects it
  after that one. `AnEditedDevicesLineKeepsItsPlaceBeforeWhatCameLater`, with another host: the hand's command given for the address before went there and is
  now refused in words. `APanicsLineMakesTheLinksTheProjectsOnceAsAHandsDoes` has a new name, for the queue it was named after is gone; it asserts the same.
  `ComputeTests` (Core) counts a second job `DeviceManager.cs` hands the pool, read and found to be no CPU job: a driver nobody uses any more is closed.
- Tests: `DeviceDoorTests` and `DevicePlaceTests` (Devices), `PanicLineTests` with its part `TakeBack`, and `ProjectorOrderTests`, which runs random shows over
  two projectors against a model: presses, clears, hands' commands, polls, edits of name, interval and host, removal, UNDO, late rows and the node's stop.
  Forty in the suite, by seed; `PLAYMAP_ORDER_ROUNDS` asks for more. `DevicePlaceModelTests` (Devices) does the same to one device's doors a step at a time
  on one thread, so a seed is always the same run: places taken, asked for their turn and left in any order, the device renamed, moved, taken out and put back.
- Known: a panic's line still waits behind what stood at the projector before it, and behind the panic's line before it at the address of before.
- Open (docs/ROADMAP.md): a node started again in a panic after its second press knows no more what the first had sent, for the recovery record does not
  say it (`ShowRecoveryJson` in `EngineCore.ShowMode.cs`).
- Open, older (docs/ROADMAP.md): a hand's effects line given straight after a clear may run before the clear's own. It makes
  `HeldTurnTests.ABurstEndsAsStrictOrderEndsItAndTheRoomIsSafeMeanwhile` fail about once in 150 runs beside busy workers, in the base's sources too.
- Not run: a real projector, Windows.

## Integrator notes from a mend (a sound that breaks off is not read again without end)

- Seen in random runs: where a sound ended with a problem the output asked again at every resync, about 16 times a second, until the item ended
  (`AudioOut.Voice.Gave` forgot every wait there). In a copy whose second half is zeros each ask searches the file again: 50 MB an ask of an 11 MB FLAC,
  28 GB in two minutes of an 8 MB one, and 2.7 MB an ask of a 1.5 MB `.wma`. Cut files cost too where the way to a place is long (`.aiff`, 2.3 GB).
- Done (`AudioOut.cs`): such an end waits as one that gives nothing, doubled each time. Three things are its own. It is never the sound's end. The
  first wait is 50 ms, the time a playhead takes to be seen off the sound, so the second ask comes when it came before. And no wait is longer than the
  bytes of the last asks take at a megabyte a second. A share that is gone costs no byte, so it is asked up to 20 times a second and heard as soon as ever.
- Why by bytes and not by the problem's words: a read error is said both for a share that is gone and for a copy of zeros in `.nut`, `.ogv` or `.wv`. Of two
  asks one may read to the break and the next, which stands there already, nothing; so the cost goes by halves and not to nothing.
- Over two minutes beyond the break: at most a megabyte a second, and the first few asks. Of the 60 s files the FLAC of zeros read 0.9 GB in 125 s (0.76 GB
  in the first 30), `.nut` 0.8, `.aiff` cut 0.4, every other 0.16 GB or less. Waits for a jump, for a look that sees the file written to, and the
  problem's words in STATE are as they were. These asks are no longer counted as resyncs.
  The waits are shorter now: the notes on sound beyond a place that cannot be read.
- Beside the published source, 38 files of 25 kinds, each whole, with its second half zeros, cut, and with a tenth or three tenths of it damaged: 220 runs of up to
  30 s, and 760 of 20 s with five scripts of seeks and pauses over the smaller ones. All the sound was the same but in `.ogv` with a damaged middle, where a
  silence of 6 s lasted 1.1 s longer and one of 18 s 0.5 s: each ask there costs 2 MB. That is chosen: as often as before it would be 30 MB a second.
  These figures were too small: the review saw 2.9 s in an `.ogv`, and `.ogg`, `.oga` and `.opus` later too, and with a place no read gets past any kind
  whose asks read much. None of it is so any more (the notes on sound beyond a place that cannot be read).
- Over HTTP, ten kinds of file, the line gone for 0.3, 1 and 9 s: heard within 0.2 s of its return. Where the share still gives the file's beginning but
  not the place the sound is at, an ask costs 2 to 7 MB and the sound comes later by up to about as long as it was silent (0.4 s after 0.3 s, 3.7 s after 9 s).
- Tests: `SoundBreakTests`. Six cases failed on the old source (640 MB to 28 GB read where 122 to 466 MB are allowed); the others hold what stays: a share
  that comes back, a copy that goes on, a jump, a damaged middle.
- Known then: a file that was being copied at its whole size was asked at each look that saw it written, up to four times a second, whatever an ask cost.
  It is not any more, and the look this entry speaks of is gone where the reading broke off (the notes on a share that is slow to answer).
- Not run: a real share whose line drops, a drive with a bad place, a real sound card, Windows.

## Integrator notes from a mend (LED output's OFF and the ON that comes at once after it)

- Seen by reading, then in tests: the sender kept one waiting word for the master, the last. An OFF and an ON that both came before its thread woke
  were no change: no black frame, no sACN termination, and a frame handed in before the OFF went out after the ON. One node turned off and on so
  (`StopNode`, then two programs) was left stopped until the master was turned off and on.
- Done (`LedSender.cs`): what is asked, a program, the master, a node's stop, waits in one list and is carried out in its order. An OFF, a node's OFF and an
  ON drop the frames handed in so far, under the lock the thread takes a frame under, and it takes none while a request waits. What a node was sent before a
  `HOLD` is not sent again by the 900 ms repeat after the ON.
- One waking blacks a node once, however many OFFs it takes, since nothing goes to it in between. Of two programs in a row only the later waits, unless the
  two are not the same to the rig: one of them lets a node go, the first brings one back, or the second begins to refuse. While the output is off it is always
  the later. OFF and ON over and over are one of each, black if any was, behind the first two. Past 256 waiting requests the
  rig begins anew with what was asked last (the next entry). The ordinary pump allocates nothing.
- A master's word that changes nothing is none, and so is a node's stop while the output is off. So an OFF after an `OFF HOLD` blacks nothing, woken in
  between or not; before, that hung on the moment. A node let go with `HOLD` that comes back and is turned off before a frame of its own now goes dark.
- The end of the node carries out what still waits before it blacks the rest: an `OFF HOLD` just before it keeps its look.
- The engine needed no change: it drops what it was drawing or reading back across an OFF already.
- Tests: `LedSenderOrderTests`. As first written 18 of its 26 cases failed on the old source; those that compared the fold went with it.
- Not run: an LED node, a real network, Windows.

## Integrator notes from a mend (an LED node held dark is not lost in a long list of requests)

- Found in review: a node let go of with its look up (`LED OUTPUT OFF <node> HOLD`) is out of the program but still lit. Brought back and turned off
  before the sender's thread woke, among more than 64 requests, it stayed lit: a long list was folded to what it came to, and the fold knew nothing of it.
- That fold was found wrong three times in a row, the last time so that it ended the process: it blacked a node by the black frame of another program, which
  had fewer rows. It is gone. The list is a plain list, carried out in its order, and a node's black frame is read from the program its rows belong to.
- What bounds the list (`LedSender.cs`, `AddLocked`, `BeginAnew`): as a request is asked the sender keeps what is asked for in the end, which is the
  program, the master, and the nodes of that program that were turned off and stay so. Past 256 waiting requests the list becomes one: every look that is
  up goes dark, then the rig begins with those three. So after such a flood one thing differs from the list carried out whole: a look kept by `HOLD`,
  before the flood or in it, goes dark. What comes after it waits behind it as ever.
- Found with the random test and mended: a universe that held its look, was taken from its node and given back stayed lit at the node's OFF where the node
  had been blacked without it in the same waking. And after a plan was refused and then not, the look from before the refusal was sent once more until
  the next frame; it is dark until then now.
- Tests: `LedSenderListTests`. Lists of up to some 60 steps (programs that change universes, move nodes, are refused, drop a node and bring it back; stops
  with and without `HOLD`; the master; the thread woken at random, between a stop and its program too) beside a model of its own of what each universe
  shows: the same without overflow; with 1, 2, 4 or 9 that may wait the program, the master and the nodes that are off are the same, and nothing is lit
  that is not to be. 2500 lists for each of the nine cases gave no difference. On the source before, 21 of the 30 cases fail, four by that exception.
- Found in review after that: a sender gone silent with its looks up, as a hot backup does on its primary's universes, sent them one black frame where more than
  256 edits that take nodes out and put them back followed before its thread woke. While the output is off only the last program waits now, so edits cannot
  fill the list. It can still happen where more than 256 requests waited already as the role changed (`docs/LED.md`, the hot backup's row).
- And a node that held its look, came back in one program and was refused by the next, or lost a universe with it, stayed lit where the thread had not
  woken between the two. Such a pair is carried out one by one now.
- Known: a refusal, or a universe lost, that the very next program takes back before the thread wakes never happened: the look stays up, where a waking
  in between makes it dark. 18 of 20000 random lists, each program carried out at once beside many together, ended lit so, twelve of them
  read and all of this kind; none the other way round.
- Known: a look held by `HOLD` whose node an edit then moves, or takes the universe from, is nobody's: no OFF names it, as ever, and it stays lit. Where
  the node has the universe again its OFF blacks it, unless a flood came between.
- Not run: an LED node, a real network, Windows.

## Integrator notes from a mend (sound beyond a place that cannot be read is heard soon)

- Found in review of the mend that bounded the asks: its waits were capped by bytes alone, a megabyte a second, and an ask in a 5-minute file reads 10 to
  45 MB. So after 18 s that a drive could not read, a `.flac`, a `.ts` and an `.mpg` stayed silent for 48 s, and where a place could be read again after 15 s
  it was heard 11 s late. The source before asked sixteen times a second and was late by a twentieth, and read up to 750 MB a second for it.
- Done (`AudioOut.cs`, `Voice.MostAgainNs`): no wait is longer than a sixty-fourth of the silence so far, a second at most, whatever an ask costs; only asks of
  tens of megabytes wait for what they read at fifty megabytes a second, up to an eighth of the silence. The first wait, its doubling, and the megabyte a
  second for cheap asks are as they were, so a share that is gone altogether is asked as often as before.
- Why so often and not one ceiling of a second or two: an ask that lands close behind the damage may find no way into the file where the next does, and
  how many fail is the format's luck. With a ceiling of 2 s on every wait the FLAC was heard 7 s late behind 18 s, and with one of a second 1.2 s.
- Beside the source before both mends, 29 kinds of 5-minute files, by a read that fails: 18 s and 4.5 s unreadable, the sound is heard within 0.1 s of where
  it was but for `.wma` (0.3 s later), `.vob` and `.mpg` (0.2 s) after the long one, `.ts` (0.5 s) and `.flac` (0.2 s) after the short. A place gone for 15
  s with the beginning readable: within 0.25 s, `.flac` 0.7 s. The figures for `.flac` were those of one place each: at others it was heard 1.1, 1.8 and 6.8
  s late behind damage, and up to 1.6 s late at a place that came back (the notes on a share that is slow to answer). Gone for 2 s: within 0.1 s. 18 s and
  4.5 s of zeros, and 4.5 s of noise: no kind more than 0.1 s later. In `.mp3`, `.mp2`, `.aac`, `.ac3`, `.wv`, `.mkv` and `.flv` nothing is heard behind a
  place that cannot be read, and in `.wv` nothing behind zeros, with either source (`docs/ROADMAP.md`). The `.oga` was not read as far as its unreadable
  place in that run. Beside the same source, 29 kinds of short files whole, zeroed, cut and with a tenth or three tenths damaged, 672 runs over four seeds
  of seeks and pauses: the same sound but for a few hundredths of a second in `.ogv`, `.ogg` and `.opus` with a damaged middle.
- What it costs: two minutes and twenty seconds beyond a break in the middle of the 5-minute files, 26 kinds: 11 GB for the FLAC of zeros (94 asks), 14 GB for
  the `.nut` of zeros, 9 GB for a FLAC that cannot be read on, 4.7 GB or less for every other. The source before both mends read 149 GB of that
  FLAC in the first 78 s. So it is more than a megabyte a second by far, and a third of a core while the `.nut` is searched.
- Tests: eight cases in `SoundBreakTests`, over HTTP, five of which failed on the source before this. Two old expectations changed, for they held the rule
  this replaces: `ABreakIsNotReadToWithoutEnd` counted bytes at a megabyte a second and counts the instants the file is read at now (500 in two minutes at
  most; the first source had 2000), and the large file's may read 50 MB a second (the first source read 28 GB in the two minutes, 6 GB are allowed).
- Known: in a file of hours without an index one ask may read a gigabyte. It is made no more often than every 20 s then, and sound may be that late after
  a silence of minutes.
- Not run: a drive with a bad place, a real share whose line drops, a real sound card, Windows.

## Integrator notes from a mend (a share that is slow to answer does not hold the sound that is back)

- Found in review: in a silence longer than 300 ms the output asks when the file was written, by its path, in its own step. A share that was gone may hold
  that question for seconds after it reads again, and every ask for sound and every seek waited behind it: gone for 0.4 or 1 s, answered in 2 s, heard 2.35 s
  after the sound stopped; answered in 20 s, after 20.35 s. The published source asked nothing of the kind in a silence that began with a broken end.
- Done (`AudioOut.cs`, `Voice.MayLook`): while the last ask broke off the file is not looked at, neither for its size nor for its time. The asks find
  that the share is back or that a copy goes on. Where a later ask of the same silence gives nothing without breaking off, looks begin as in a silence that
  begins there: the size 50 ms after, the time 300 ms after.
- What that does to a copy that goes on, 300 s files of nine kinds beside the source before. Cut, all but `.aiff` are heard at the next 50 ms step as
  before; `.aiff` (23 MB an ask) up to 0.45 s after a minute's silence, where it was 0.04 s. At its whole size, zeros so far: `.flac` and `.nut` (184 MB an
  ask) 0.15 s late after 1 or 5 s, 0.8 s after 18 s, and the FLAC 3.3 s after a minute, which was 0.03 s; every other kind within 0.25 s after 18 s. A copy
  that writes on at half or nine tenths of the sound's speed for a minute is heard as much as before in all nine, and the dear ones are read less: of the FLAC of
  zeros 14 GB where it was 70, of the `.nut` 10 where it was 65. A `.wma` of zeros is read more, 10.5 GB where it was 5.4, and 12.5 s of it are heard
  where it was 8.9.
- Found in the same review: in a long FLAC the sound behind an unreadable place could come seconds late, since an ask that lands close behind the damage and
  finds no way in costs the whole wait once more. Done (`Voice.GetsOn`): after an ask that broke off but read on past every one before it in this silence,
  the next four are made 50 ms apart. That counts again only once the silence is twice as long, so a copy that goes on, where each ask gets further, adds
  four asks to each doubling of the silence and no more.
- At 18 places of a 300 s FLAC, 1.7 to 18 s unreadable: heard 0.14 to 0.65 s late, where it was 0.05 to 6.83 s, five of them more than 0.9; read, in
  sum, 5 % less. Seven other kinds at eight places each: no kind later than before by more than 0.15 s, `.ts` and `.mpg` at most 0.5 s late where it was
  0.7 s. An `.mka` was 4.7 s late at one place with every source, so `docs/SHOW.md` no longer says two seconds for it.
- A place gone for 0.4, 2 and 15 s, eleven kinds: within 0.25 s of its return, as before, but for the long FLAC with its beginning readable: 0.03 to 1.55 s
  after 12 to 18 s, which hangs on where in the wait it comes back and was the same before. Zeros inside a file: no difference in twelve kinds.
- Tests: twelve cases in `SoundBreakTests` that failed on the source before. `AFileCopiedOnIsHeardAtTheNextLook` is `AFileCopiedOnIsHeardSoon` now, its
  expectation as it was.
- Found in the next review: that a silence ends shows that it began at no end, and the first look at the time then comes 50 ms into the next one instead
  of 300 ms. A drop-out counted for that too. So a clip whose sound ended 0.15 or 0.25 s before its loop asked there when the file was written, and with a
  share that took 2 s to say so the loop was heard 2 s late. Done (`_breaks`): only a silence in which no ask broke off makes that look earlier. So after
  a break the first look at the time, one per file, may come a quarter of a second later than it did, in a copy that goes on too. Test:
  `ALoopAfterADropOutThatIsOverWaitsForNoAnswer`, four cases, all failed before.
- The tests' share (`SoundProblemTests.Share`) had a send buffer of 8 KB, and the line then waits for a timer at each piece: 2 to 4 MB/s, where the three
  places of `AnAskThatFailsCloseBehindTheDamageIsMadeAgainAtOnce` read a gigabyte. Online that is about five minutes, and the run was stopped there as one
  that stands still. It has the system's buffer now: nine seconds here, and the 83 tests of both classes under two minutes, where they took ten. The player's
  own buffer has one size in them, for over HTTP FFmpeg reads on through a break that lies within it, which it never does in a file; online a case of the
  loop's test was heard so. That test goes back to its second place now, so it always asks. Without the mend it is for, all four cases still fail.
- On the Windows runner that was not the whole of it: the Media suite was stopped there at its ten minutes with that share too (run 573), after 5 min 49 s in
  the one run that passed. It did not stand still: the process was nearly idle and its work went on evenly, at a third of the better run's pace, from where
  `SoundBreakTests` was the last class left. Its 46 cases make some seventy thousand connections, for over HTTP FFmpeg makes a new one at each place it looks
  at, and they ran one after another. Why a connection waits longer there in one run than in another is not known. The source before these mends asks more
  often and takes longer in the same tests, so it is not theirs. The cases are in three classes now that run beside one another (`SoundBreakTests`,
  `SoundPlaceBackTests`, `SoundShareBackTests`), and two of `AShareThatComesBackIsHeardAtOnce`, `.flac` and `.ts`, are gone for 4 s where it was 9: with the
  waits made longer in the source on purpose 4 s failed wherever 9 did. The `.mp3` keeps the 9 s. Here the 46 take 55 s, where they took about three minutes.
- Known: the same question in a silence that is no break, where a sound has ended or a place gives nothing, still holds the output's step for as long as
  the system takes, and a seek meanwhile with it. It is asked for a twentieth of the time at most.
- Not run: a real share that is slow to answer, a drive with a bad place, a real sound card, Windows.

## Integrator notes from a mend (an LED node whose stop the thread has carried out)

- Found in review: the fold of a long list took every node of the last program for one that still sends, also one whose stop the thread had carried out.
  There is no fold any more (the notes on an LED node held dark), and nobody but the thread says what the thread has done.
- What stays of it: a node told to stop that stays in the program stays off, and one that left the program while the output was off with its looks up
  (`OFF HOLD`) keeps its look, in a list of any length up to 256. `LedSenderOrderTests` holds both.
- Not run: an LED node, a real network, Windows.

## Integrator notes from a CI mend (a second freeze right behind the end of the first)

- Seen: `HeldAirRenderTests.ASecondFreezeThatWaitedKeepsThePictureOfItsOwnTurn` (`PANIC FREEZE` twice) failed in an online run on Windows, red where
  green was let go to. Beside eight busy loops it failed in 14 of 50 runs here, and on `main` as it stood in 12 of 49: the fault is older. With the mend, in
  none of 50.
- Cause: in the product, not in the test. An output holds its last picture from one frame to the next. Where a freeze was let go of and a waiting
  line's hold, or a `PANIC FREEZE AT`, began before the render thread had drawn a frame, it never saw the output let go, and kept the picture of the
  freeze that was over until the line's own turn (for `AT`, for as long as that panic stood). The LED strips bound to no output and the sends that
  follow the air did the same.
- Done (`EngineCore.Panic.cs`): what a freeze lets go of is owed one frame (`LetGoOf`, `_letGo`): the next frame is the live one, with those outputs,
  the rig and the sends drawn afresh whatever holds them by then. What a waiting line held still already is not let go of. `docs/WIRE.md` named the
  `AT` case as left; it is gone.
- Not chosen: taking the picture as the hold begins. A hold with an instant of its own would stand still and then jump, and an edit before the frame
  took the picture back.
- Tests: nine in `HeldAirRenderTests`, 31 cases, those of the race with the render thread held between the two lines, so none rests on load.
- Known, older: a hold that lay over the freeze's end and is itself given up, with another freeze behind it, all before one frame is drawn, still
  keeps the first freeze's picture.
- Not run: real screens, sends and LED nodes.

## Integrator notes from a CI mend (three checks that now and then failed by themselves)

- The product is as it was: each of these was in the check. Every one was red once online.
- FFmpeg's log (`LoaderTests`): the log's ring holds the process's last 64 lines, and a test beside it that read damaged files filled it before
  it was read. Those tests now run in a collection of their own, with none beside them.
- A playlist's backup files (`ExportSetTests`): a file is known by its size and time, and on Windows two writings within one tick of the file
  clock have one time, so the second counted as the first. The tests' writings now each have a time no other has. The same holds of the
  product: a file written over at the same length within one tick of its last reading counts as unchanged.
- The lab kit's self-check: a made-up program emptied the file it writes its temporary folder into at every start, and the kit could stop it in
  between. Each start now adds a line, and every line is judged, an empty one too.

## Integrator notes from a CI mend (two tests that kept the thread pool's threads)

- The product is as it was. `StagewatchIdentifyTests` was red once online: no ping of its link's was read for ten seconds, and that run's
  readings say the process's thread pool did nothing at all for 13.5 s then. Two tests of `AirHoldTests` each read STATE or the context without
  a pause on two of the pool's threads to their end, beside a heavy test of another class; on four processors that left the pool none, and under
  that load it adds one only every few seconds.
- Their readers now have threads of their own. With the pool held at four threads the old tests and the identify test were unfinished after six
  minutes; with this, the same seven cases pass in one.
- `AirHoldTests` counts what a read of the held levels allocates through `Allocations`, as the suites' other counts do: counted bare, the rest
  of a thread's allocation buffer reads as allocated when a background collection ends in the window (22 windows in 100 with one always under
  way, none through the helper).

## Integrator notes from fix N.22 (the workers' pipes, off the thread pool)

- Found in the readings above: the pool started nothing for up to 11 s while the export and optimise tests ran on Windows (2.2 s at most on
  Linux), the processors about half busy. .NET opens a child's redirected output there for reads that block, so a read awaited on it holds a
  pool thread as long as the child says nothing. `ExportSupervisor`, `OptimiseSupervisor` and `ShaderWorkerHost` each kept two such reads for a
  worker's life; a worker that says a line every quarter of a second frees a thread each time, and the pool adds one only after half a second
  in which it started nothing. Every socket and timer of the node waits with it.
- Measured on the Windows job (run 578, four processors), the engine's three workers and nothing else, one of them talking: an item handed to
  the pool did not start in the 12 s looked at. On Linux the same test reads no wait: there such a read holds no thread.
- Each pipe is now read on a thread of its own (`WorkerPipe`, in `OptimiseSupervisor.cs`): two for each worker, gone as its pipes close. The
  order of its lines, its end after them and what an error does are as they were.
- `WorkerPipeTests` fails where a line of any of the three is heard on the pool, and, on Windows, where a worker holds a thread of it.
- With the fix on the Windows job (run 580): no pool thread held and no wait for one in the 5 s looked at.

## Integrator notes from fix N.24 (a survey's import no longer stops the node's frames)

- Found by measuring an import beside a thread that wakes every millisecond, in a Release build on Linux, four processors: a PLY of 2 million
  triangles stopped the whole process for 338 ms at once, one of 10 million for 245 ms and seventeen times over a 60 Hz frame in 32 s. Each
  stop was a collection. `GC SHOW` (sustained low latency) changed nothing: these were not full ones.
- `MeshDecimator` kept a list for the faces about each vertex, two objects each, all held until it ended, and a collection that meets them
  copies them with every thread stopped. The links are now numbers in four arrays (`Fans`), each corner holding the next about its vertex.
- After: the longest stop 6.5 ms and 6.1 ms (7.3 ms under `GC SHOW`), none over a frame; an import of 2 million triangles as OBJ, glTF or
  points 5.3 ms at most. The thinning takes the same collapses in the same order: 600 meshes (flat, rough, with holes, seams, fans and faces
  no surface has) came out bit for bit as before, words and deviation too.
- `DecimatorMemoryTests.ADecimationHoldsNoObjectForEachVertex` fails on the lists (37 MB of small objects held for 491 401 vertices).
- Not run: Windows, and an import beside outputs on a graphics card.
