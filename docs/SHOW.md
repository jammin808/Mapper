# Show Mode, locks, panic, blind edit and preflight

What keeps a running show safe from the people and the machines that drive it: one switch that turns a rehearsal into a show
(`SHOW ARM`), locks on what is finished, a panic that takes the air down on the show clock — picture and sound — and brings it
back, a grand master, a fence against the double GO, blind edits that land at a show boundary, and a preflight that says what is
not ready with the line that fixes it. The verbs, replies and STATE are in docs/wire/show.md (wp2-show) and docs/wire/blind.md
(wp2-blind, its continuation).

## Show Mode

In rehearsal, a node's ordinary state, every paired caller may change anything. `SHOW ARM [<why>]` arms the show, with no
password: from then on the table below decides every line, after pairing and before its handler, for every caller — the desk,
Patterns, Companion, OSC and MIDI bindings, the wire, MCP and the assistant. `SHOW DISARM` goes back to rehearsal. Neither is an
undo step.

**Armed is the safe side**, so it survives a restart: the recovery record keeps who armed it, when and why, and a node that comes
back comes back armed (a panic in force comes back too, at its outcome at once).

**The arm hooks.** Work a part of the node does as the show arms or disarms is an `IShowArmHook` the node is composed with
(`EngineServices.ArmHooks`). Every node the exe composes carries the machine part's hook `gc` (`docs/PLATFORM.md`): under
`GC DEFAULT`, the default, it changes nothing and says so ("the collector keeps its own mode (GC DEFAULT)"); under `GC SHOW` it holds
the collector's `SustainedLowLatency` while the show is armed and puts back the mode it found at disarm. The collector's show mode
stays off by default until a measured pause history gives it a cause (§3.3, §9 decision 12), its pauses counted in STATE meanwhile.
Round 3 adds two more: the render graph's plans compiled as the show arms, and its pipelines warmed (`docs/round3/PLAN.md` §3.8,
§3.13). `SHOW ARM` and `SHOW DISARM` change the mode first,
then run every hook together, each until it answers or its own deadline passes (at most five minutes, which an infinite deadline
means), and answer once each has: a hook past its deadline is cancelled and named ("pipelines: missed its 2000 ms deadline and was
cancelled: the show is armed without it"), one that fails — in its work, its name or its deadline — is named with its words, and the
show is armed either way. With `ALL` the group is sent the line as soon as this node's mode has changed, while its hooks run, and the
answer names them beside the members' receipts. A member answers its leader's line once its mode has changed: its hooks run behind
the answer, each outcome a journal row, so the leader's receipt and a PANIC behind the line never wait on a hook. A node that comes
back armed from its recovery record runs its arming hooks once its parts are up, each outcome a recovery row ("armed again: plans —
done: 12 plans compiled"). A node with no hook answers as before.

**Roles** come from the session's transport, never from words a client sends: the desk is the **operator**; any other paired
client (wire, HTTP, WebSocket, Companion, OSC, bindings, Patterns, Stagewatch) is a **remote** — an **operator** when the node's
settings list it (`show.operators`) *and* it proved the node's token on its own connection (a session paired only because its
address is trusted proved nothing; on a node that asks no token only this machine counts). The session carries no "proved" mark
of its own yet, so a session from a trusted address never counts as an operator even when it did send the token (the spine's
`SessionInfo.Proved` is asked for). An entry is an address
(`10.0.0.7`), a name at an address (`Companion: FOH deck@10.0.0.7`), or a bare name, which names a session from this machine
only — a HELLO name is a claim, never a role. MCP and the assistant are the **assistant**; a person's
approval of an assistant's line is **approved**; fleet and sync peers are **peers**; the node itself (recovery, a panic's own
lines) is the **system**; an unpaired client only observes.

**Classes** come from the catalogue (`VerbSpec.Show`); a generic edit (`SET`, `ADD`, `REMOVE`, `MOVE`, `NUDGE`) is classed by what
the object it names is in the show, however its id is spelled: an output or an LED fixture layout; a surface, projector, mesh, camera, scan, mask,
pin or viewpoint mapping; a canvas, layer, generator, effect or send content; a playlist or its item playlists; a library item media; a device
device. An id the show does not hold is classed by its first two letters as the node spells them (`op` layout, `cv ly gn fx sd` content, `pl it`
playlists, `md` media, `dv` device), any other as mapping, the cautious side.

**The armed table** (A runs, R refused with words, P waits for a person):

| Class | Operator | Remote | Assistant | Approved | Peer | System |
|---|---|---|---|---|---|---|
| Query | A | A | A | A | A | A |
| Transport, Perform | A (MinGo, EXPECT) | A | P | A | A | A |
| Air towards dark (BLACKOUT ON, FREEZE ON, MASTER 0) | A | A | P | A | A | A |
| Air towards light | A | A | P | R | A | A |
| Panic | A, never refused | A, never refused | P | A | A | A |
| Show: ARM, LOCK, PREFLIGHT | A | A | P | R | A | A |
| Show: DISARM, UNLOCK | A | A when DISARM-FROM PAIRED, else R | P | R | A unless DISARM-FROM DESK | A |
| Show: SET, PANIC SET | A | R | P | R | A | A |
| Content | A (live) | R | P | R | A | A |
| Playlists | PLAYLIST ADD only | R | P | R | A | A |
| Mapping, Layout | R | R | P | R | A | A |
| Media | IMPORT, FETCH | FETCH | P | R | A | A |
| Heavy, Setup | R | R | R | R | R | A |
| Device (shutter, input, freeze) | A | SHUTTER … CLOSE only | P | R | A | A |
| Device power | ON; OFF with CONFIRM | R | P | R | R | A |
| Project | SAVE, UNDO (and UNDO TO), REDO | R | P | R | R | A |
| Network | R | R | P | R | A | A |
| Fleet | FAILBACK with CONFIRM | FAILOVER only | P | R | A | A |
| Admin (credentials) | A | R | R | R | R | A |

`SHOW SET REMOTE-VIEW-ONLY ON` makes an armed remote read-only, and an approved assistant's line with it (PANIC still runs). PANIC is never refused for a paired person, armed
or not, under a lock or not; from an assistant it waits for a person.

**The words** say the rule and the way out: "Not while armed: WARP NODE moves the mapping on the air. SHOW DISARM on the desk
first." Refusals are journalled and counted in `STATE.show.refused` (last minute, and the last one in words).

**The blind draft's owner** (below) gets a fourth answer for content, playlists, mapping, layout, media and its own UNDO/REDO, armed
or not: the line runs *into its draft*, off the air. Every other class keeps the table's answer. `UNDO TO <step>` — a run of steps
taken back as one action — is decided exactly as `UNDO` for every role; `FX RELEASE` is set-up work, refused while armed and never
taken into a draft (an effect's quarantine is the node's, not the project's).

**An assistant asks first.** MCP's tools and the assistant's `propose_commands` ask this table (`IShowDecisions`) before they run or
queue a line: a refused line is neither run nor queued (and stops the lines after it), a held line waits for a person whatever the
assistant's settings say, and a line into the assistant's own blind draft runs.

**A fleet mirror** (a hot backup copying its primary's edits) applies them through `EngineCore.MirrorEditAsync`: one undo step past
the armed show's implicit mapping and layout locks (the primary's gate already decided the edit), never past the show's own locks
or a waiting blind commit, and never reachable from a client's line.

**An assistant's armed line** is queued on this node's own proposal list (it never runs on the assistant's word) and answered
"SET waits for a person while the show is armed … — queued for a person as proposal ap3". When a person approves it, it runs as
**approved**, which gets what a remote gets and never more: an approved mapping edit is still refused while armed.

## Locks

`LOCK <id> [<why>]` locks an entity; `LOCK AREA mapping|layout|content|playlists|media|devices|network [<why>]` an area. A lock is
kept in the project (it travels with the show) but is **not an undo step**, and no undo or redo takes it back. One guard checks
every edit, undo and redo before it is published (`ProjectStore.Guard`), so no verb, binding, assistant or undo changes what a lock
holds: "Wall (surface) is locked by Desk ('show night', 20:12) — UNLOCK sf1a2b3c4d first". An edit is judged by what it changes:
an entity it replaced is compared by value and its lists by their items, so a `SET` that renames a masked surface is not a moved
mapping. The network area, held at the gate, refuses in the same words ("network is locked by Desk ('doors open', 20:31) — UNLOCK
AREA network first"). The areas:

| Area | What it holds |
|---|---|
| mapping | the stage (meshes, projectors, cameras, viewpoints, scans, stacks, calibration) and where each surface is (mesh, faces, transform, masks, visibility, pixel quad); each output's warp, masks, blend, projector, measured correction and the calibration it uses — everything a surface or an output holds that no other area names (the cautious side) |
| layout | each output's display, raster, refresh, mode, plan, rotation, rectangle, latency and whether it is on; outputs added or removed |
| content | canvases, generators, sends, presets; what each surface and output shows (source, opacity, effects) |
| playlists | every playlist and item |
| media | the media library |
| devices | the projector links |
| network | the link verbs (`LINK …`, `SYNC …`), held by the gate since links are not in the document |

An armed show adds `mapping` and `layout` (shown in `LOCKS` as `implicit`). A surface's or projector's own `Locked` flag (the
desk's gizmo lock) counts as an entity lock. `UNLOCK ALL` lifts every lock.

## Panic and the master

`PANIC` takes each output to its planned outcome (`PANIC SET <output>|ALL <outcome> [FADE <ms>] [SAFE <source>]`; an output with
no plan uses the show's default, black over one second):

| Outcome | The picture | The transports | `PANIC CLEAR` |
|---|---|---|---|
| BLACK | fades to black, holds | the playlists it shows pause at the fade's end | fades up; transports stay paused |
| RUN | fades to black, holds | keep running | fades up into the show as it is now |
| REWIND | fades to black, holds | at the fade's end the item that was on is cued at its in-point | fades up on its first frame |
| NEXT | fades to black, holds | at the fade's end the next item is cued | fades up on its first frame |
| FREEZE | holds the frame at once | keep running | lets go at once |
| SAFE | dips to black over half the fade, shows the planned look, up over the other half | keep running | dips back to the show |
| SHUTTER | stays | keep running; every projector linked to the output closes its shutter | opens them |
| FX-OFF | stays | keep running; `FX BYPASS ALL ON` | `FX BYPASS ALL OFF` |
| HARD | black at once | pause at once | as BLACK; the shutters and effects of the press before it too |

When outputs showing one playlist disagree, the most conservative transport outcome wins (HARD, BLACK, REWIND, NEXT, RUN).
From an item taken out of its list, NEXT cues the one now in its place.

**A panic's transport outcome holds whatever drives the playlist.** A step that moves a playlist's transport (BLACK, HARD, REWIND,
NEXT) first disengages the playlist's timecode chase, at the step's instant, then runs: the code rolls on and the playlist stays
where the panic put it. It is journalled (`panic black: Show stops chasing FOH: …`), the receipt's `released` names it (`done:false`
while it waits for the fade's end), and `STATE.timecode` shows the chase `disengaged by PANIC BLACK — TIMECODE ENGAGE Show ON to
follow the code again`. `PANIC CLEAR` brings the air back, not the chase; `TIMECODE ENGAGE … ON` does. RUN, FREEZE, SAFE, SHUTTER and
FX-OFF leave transports — and chases — alone. The panic asks through one hook (`ReleaseForPanic`, declared beside the panic and
answered by the timecode package), so anything else that comes to drive a playlist answers there too. A step the playlist still
refuses is never dropped: it is journalled with the refusal's words (`ok:false`), and named in the PANIC's words when the step runs
inside it (HARD, the second press).
`PANIC <outcome>` overrides every plan; `ON <output>…` names outputs; `FADE <ms>` sets the fade; `AT +<ms>|<unix ms>` lands the
panic at an instant on the show clock (its transport outcome at that fade's end, its shutter and effects lines sent when the
instant comes); `SHOW SET PANIC-LEAD <ms>` lands every panic that far ahead so a group fades on the same frames: a group's
leader sends its lead in the panic's `AT` and a member adds none of its own, so every member lands on the leader's instant.

**The second press** while any fade of the first is running is the hard stop: every panicked output black at once, every transport
it shows paused, `hard:true`. A press after every fade has settled changes nothing and says so.

**A PANIC behind a slow line** runs in its turn, once, and until then the room is held as dark, or as still, as it would make it, 0.1 s
after it was heard (`docs/WIRE.md`, "The air is held…"). The desk says so in amber ("held dark, waiting for its turn: PANIC by …"), STATE in
`air.held`, the headline with `HELD DARK`; PANIC's own banner and light come with its turn. No line gives the light back sooner: end the slow
line. The playlists run on until the turn.

**Lab line, not run**: a projector's blades after its answer. A PJLink projector and a Barco or a Christie, each lit white with a photodiode on its
light; `PANIC SHUTTER` behind a slow line, ten times each. Pass: the light is gone within the 1 s (`MakeSafe.ShutterBladesMs`) the hold waits
after the projector's answer, on every try; the longest time is recorded, and the 1 s, which is a guess until then, is set by it.

**Pure functions of show time.** Every level is an `AirFade` of the leader instant — a dropped frame heals and every node agrees.
The render thread reads `AirLevels`, built on the lane once per change and allocation-free per frame: each output's gain is master
× panic level × degrade gain (`IOutputGains`), multiplied last in the output stage (`uAir`) so 0 is true black; the SAFE look rides
the pattern-override path; FREEZE holds the output's picture. The air's sound gain (`IAirLevels.AudioGain`) is master × the darkest
panic, from the same fades, so the air's sound fades on the same frames as the picture (a SAFE look has no show sound; Sound on
the air, below). STATE shows each level as it stands when read: it moves when a fade starts and once more when every fade has
settled, and never on its own while nothing fades (a node just started included, its degrade gains on the air from the start).

`MASTER <0-100> [FADE <ms>]` is the grand master over every output's picture (and the air's sound gain), faded on the show clock;
it is runtime, not an undo step.

SHUTTER and FX-OFF send their lines as the node itself (`system`), through the gate like any other line, and keep each line's stage
(`scheduled`, `waiting`, `sent`, `applied`, `refused: …`) in `STATE.air.panic.devices`; the projector's own report is the fact. The stage is always
the last line's for that projector or for the effects. To each projector, and to the effects, one such line goes at a time. A later press, or the
clear, waits until the line before it is answered, refused or given up by the driver, and goes then: a command that has left cannot be taken back, and
some projectors serve one controller at a time. So a shutter that is still closing opens once it has closed. A line that waits keeps its place at the
projector: a status poll or a hand's `DEVICE` command that comes after the press goes behind it, so the last command given stands, whoever gave it. Of
several presses meanwhile only the last goes, the same words as the line before it or not; each of the others is never sent, and the journal says
`gave way unsent`. A device that is edited keeps its door, and everyone at it their places, while it is the same projector (docs/PROJECTORS.md). Set to
another host, port or protocol, its line goes to the projector it is by then, once the line before it has ended. A panic that waits for its instant
takes its place only then.

`PANIC CLEAR` takes back the lines the panic sent, not what the outputs are in by then: so after the second press too, and from a device that was linked
to another output since. A line goes back once no output still in the panic asked for it; one that still waits at the projector is replaced; one that only
waited for its instant is dropped, and nothing is sent for it. Clearing every output clears one that was taken out of the show as well.

## Blind edit

`BLIND ON` gives the calling session a **draft**: a second store seeded with the live root (sharing every branch, so it costs
nothing). The show's gate sends that session's document edits there — lines on the lane through the line's store, off-lane verbs
through `EditAsync` — while the air, STATE's project and `PROJECT GET` keep the live root. One draft per node, held by a session
(its door and its id); a draft needs a lasting connection, so MCP and HTTP calls cannot open one. A desk that reconnects (a new
session, the same name) takes its draft back with `BLIND ON` once the old connection is gone — while that one is still open it
keeps the draft ("Desk holds the blind draft on another connection that is still open — it commits or discards it there"); the
takeover is journalled and raised (`show.blind` with `takenFrom`). The desk may land or drop a draft another session left. A line
the gate sent to the draft lands in the draft it was decided for or nowhere: if the draft ended or began landing meanwhile it is
refused, never applied live. While a draft is open, `PROJECT OPEN` and `PROJECT NEW` are refused (the draft is of this project).
A draft lives in the engine's memory: a restart loses it, as it loses an unsaved edit.
The show's explicit locks hold on the draft as they hold live; an armed show's implicit mapping and layout locks do not (staging
mapping while armed is what the draft is for).

**Seeing it.** `VIEW <v> SHOW editor DRAFT` is the editor's view of the draft: the render host draws it with a second renderer on
its context that is handed the draft with no outputs, so its canvases and generators are the draft's and the air's renderer never
sees the draft (the stage's meshes and warps are the live ones until the commit lands). With no draft open it shows the air. The
draft is drawn after the air's frame, between frames, into a ring of the view's own, so a draft view never moves the air's present
and a fault in it stops the draft views (journalled once), never the air. That ring is a file of its own generation: a draft view
hidden and shown again at once makes a new one while the last retires, so the draft renderer never writes a ring two views share. A draft view takes a view id of its own: an id that has
drawn the air is refused ("live has drawn the air — a draft view takes a view id of its own (VIEW live-draft SHOW editor DRAFT)").

**`BLIND DIFF`** lists the draft against the root it started from, entity by entity (`ProjectDiff`, Core): added, changed (each
field as the `SET` path that would make it, from and to, at most twelve and a count), removed; a field set back to what it was is
no change. A list whose kept entities stand in another order is one more change, `order:<kind>` ("playlists (order): order
["A","B"] → ["B","A"]"); landing it puts the draft's order in place and keeps an entity added live since `BLIND ON` after the one
it followed. An entity the draft adds lands after the one it follows in the draft. `conflicts` names every id the draft changed
that also changed live since `BLIND ON`.

**`BLIND COMMIT [NOW|AT …|NEXT [<pl>]|ON GO [<pl>]] [FORCE]`** lands the draft as **one undo step** at a show boundary:

| Boundary | Instant on the show clock |
|---|---|
| `NOW` (default) | now + the commit lead (`SHOW SET COMMIT-LEAD`, 34 ms) |
| `AT +<ms>` / `AT <unix ms>` | that instant (at least the commit lead ahead) |
| `NEXT [<pl>]` | the playlist's next switch (the focused playlist when none is named), read again until it lands: a GO on the playlist pins it to the GO's own switch, a clip verb moves it with the lane; refused "nothing ends on Show — use ON GO or AT" |
| `ON GO [<pl>]` | the next accepted GO, NEXT, PREV, VIDEO PLAY or RESTART (on that playlist): its own start instant |

**What a playing list shows next** is read from the list as it is now: an edit of the next item (its source, in and out,
transition), of the order, or of what an item's end does reaches the next step, and an item added after the last one is followed to
(a clip added in the last 2 s has 2 s to open, the last frame held). STATE's `playlists[].next` is that item, a fade a GO began
included. The item on the air stays as it was loaded; taken out of the list it still holds or stops if its end says so, else goes on
to the item it named, or to the one now in its place, by itself or by `NEXT`; its place is kept through what is edited after, and it
keeps its effects. An item whose end goes to one that has left the list goes on in the list's order. One
that looped and no longer does ends with the pass it is in, or with the next when less than 2 s are left, on its last frame. An item
that repeats, by its own loop or by the list's, shows its new picture when its next pass begins. A clip whose length is not known
yet ends where its media does as soon as it is. A step due within 2 s is already being made ready and stays too, as does the item a
GO chose and its instant, and a list a timecode drives. A draft waiting on `NEXT`, or on a GO already given, brings its version of
the next item, in its own order, at that very step, by the clock or by `NEXT`; a cut given for later holds the live version of its
item until the GO's instant, or what is on the air when only the draft has the item. A step for before that instant is made in the
live list, and one from it on in the draft's. `BLIND COMMIT NEXT` is refused when the draft
changes the next item less than 2 s before the step ("too late to change what Show plays next — it is made ready 2 s ahead and comes
in 1500 ms; the next one, ON GO or AT"). A clip that is only in the draft's library is opened as the commit lands, so its first
frame may be late.

On a sync group's member, the leader's GO on a playlist of the group reaches it as that playlist's anchor: an anchor that sets it
playing on another item than the one on the air here at its instant, or from a standstill, is a GO here — it lands an `ON GO`
commit on its instant and pins a `NEXT` commit to the switch it makes, as on the leader. An anchor says the picture the
leader shows (`source`), and a member shows that one, whatever its own list has by now; one whose library does not have it keeps its
own. An anchor names its item by id: one that left the list is followed while the member still has it on the air or next, and never
taken for the item now in its place. An id the member's list never had (the shows were made apart, or the title was added on each
node) is followed by its place in the list, with the member's own picture: keep such lists in the same order. A title followed so stays
that title for as long as it is on the air, through any edit of either list. What left a list is known for as long as the engine runs,
the last 256 of each list: on a member restarted since, a title that had left is an id it never had, followed by its place.

The commit is published as (root, leader instant) in the engine's snapshot, so the render thread draws the new root **from the
boundary's frame on** — the same frame on every node holding it — and the lane promotes it on the tick that reaches it. A step of
the show clock (SYNC.md) moves a waiting commit's instant with the air, so it lands neither early nor late. Exact to the frame
means the project's own fields (content, generators, canvases, outputs); the stage's tables (meshes, warps, masks, blends, lenses)
are built for the live root and follow when the lane makes the commit the document, a few ticks later. A live
change to an entity the draft also changed refuses the commit, naming it ("changed on the air since BLIND ON: Main canvas (canvas,
cv_main) — … FORCE lands the draft's version"); `FORCE` lands the draft's whole version of each such entity. While a commit waits,
the draft takes no more edits, a live edit to an entity it lands is refused ("a blind commit lands Main canvas (canvas) at
21:04:05.200 — wait for it, or BLIND DISCARD"), and any other live edit is carried into the root it publishes. A lock set after
the commit was scheduled refuses it when it lands: the draft stays, nothing staged is lost; a `LOCK` that would refuse a waiting
commit is itself refused ("a blind commit lands … — LOCK it once the commit has landed, or BLIND DISCARD first"). **An armed show
lands only an operator's commit**: a commit a remote asked is not published while the show is armed, and reaching its boundary
armed it is refused and journalled, the draft kept. An assistant's `BLIND COMMIT` is always refused: a person lands an assistant's
draft ("BLIND DIFF shows it, BLIND COMMIT on the desk lands it"). `BLIND DISCARD` drops the draft and a waiting commit, and is
refused within the commit lead of its instant ("the draft is landing now … — UNDO takes it back once it has landed");
`BLIND OFF` leaves an empty draft and refuses one that holds changes.

## Sound on the air

The on-air playlist's item (the focused playlist, the one the clip verbs drive) plays through one `AudioOut` slaved to the item's
own anchor (`AnchorTimeline`), so it follows GO, pause, seek, a rate and a panic's transport outcome as the picture does. Its gain
is the air's sound gain — master × the darkest panic level, from the same `AirFade`s as the picture — × the volume of the item
that sounds, read at each service step's leader instant and applied before anything that step hands over. A step that reads
the file reads it again as each block comes, however long that took, so a file that answers after a PANIC is not heard. An
item that comes in over another is at its own volume from its first instant, so the switch changes no level. An edit of the volume
of the item that sounds, an UNDO of one too, is heard as any other change of the gain is, and moves nothing else, also in a list a
chase drives; a blind draft's is heard when it lands, and an item that left the list keeps the volume it had. The gain is 0 while the
node's place in a hot-backup pair keeps what it puts out beside its outputs silent — a hot backup, a fenced node, a primary that has
just started and listens for its backups (docs/FLEET.md) — and the node with the show sounds from its next step. A decoder opens on
a thread of its own and is handed over on the lane's tick; it reads the item's own file, looked for as the picture's is — the node's store, a
delivery package, then the item's location — or, when none is here and the optimised version the picture plays has sound, the version's
file. An item that cannot sound says why in `STATE.show.sound.problem`: its file has no sound this node can play; it runs at a rate
sound does not play; or its file stopped reading before its end, with where ("cut.mp4's sound ends at 0:35, but the file says
1:10: it may be cut short, copy it again", or the system's own reason and "check the file, and the drive or network it is on"). What was
read plays, the rest is silent, and a file that reads again is heard again. Or its file does not answer at all (below). Sound plays 0.5× to
2× (its pitch, with the ±0.5 % correction's room beyond either end); at any other rate the item stays on the air silent, as when
paused, and from the first step back in range its sound resyncs onto the anchor. The exe's show part opens the machine's output
(`show.airSound`: `default`, `off` or an OpenAL device's name) on the node's own clock — the one the network clock maps to the
leader's, so an output on any other is refused; a node with no device plays the null output.

A file that does not answer holds nobody else. A share whose machine has gone may keep a read waiting for a minute, or for good, and nothing in a program
can end that wait. So no line, no tick and no reading of STATE waits for a sound file: it is looked for, opened, read and closed by threads that do
nothing else. What was decoded before the read stopped is heard (40 ms at most), then silence, and after two seconds `STATE.show.sound.problem` says
"clip.mp4's sound file does not answer: check the drive or network it is on". The next item is opened beside it and heard as if the first had answered.
If the read does answer while its item is still on the air, its sound goes on where the item is by then. A file that does not open is asked for anew
beside the first ask, since the share may be back while the old ask still hangs: after five seconds, and ten after that, three asks for an item at most,
and by itself only while fewer than four files are held. Going back to an item asks anew too, where its last ask is older than two seconds. The first
that answers is heard, and nothing another of them says after that is said of the item. What the item before it left sounding falls silent once the
next has not answered for two seconds. Those two seconds, and the ones after which STATE says it, are counted from when the item was last wanted
anew: an old ask for it that still hangs does not count. A file that is let go is
closed once, by whoever reads it last. Eight files at most are open, opening or closing at once. While eight do not answer the next item is silent,
with "the sound waits: 8 sound files before it have not answered; it is opened once one of them does: check the drive or network they are on". The
node's end waits for a read and for files to close for about one second in all, and leaves to the system what has not answered by then.

An item's sound is beside its picture by the file's own times. Media time 0 is the picture's first instant: a sound that begins later is silent
until then, one that begins earlier is heard from there on, and a hole of a tenth of a second or more is silence of its length. Under a tenth
nothing is cut or filled, because the times of whole files swing that far: a place that stays off on one side for a second is eased away at 0.4 %
and measured again each second, so a lost packet's 21 ms are made up for within seven seconds.

A tenth or more is weighed over the second that follows, read ahead (2048 frames at most), and so is the second after a file's beginning and after a
seek; nothing is read ahead while the times are in their place. The sound moves only where the times stay off all through that second and go on as
sound does, and then by the least they are off by. In every other case it plays on as if nothing had been said, so a damaged field that makes up to a
second of times wrong moves nothing. Times that go back begin again: recordings joined end to end are all heard, one after the other, and a recording
that others were put into, adverts for one, goes on after them with no silence for the time they took (docs/ROADMAP.md names the clocks nothing tells
from a hole). An advert need not be as long as the time it was given: beside a picture, times that jump on never put the sound later than the file has
them, which is where the picture is; in a sound alone the programme goes on after an advert that is less than a second longer or shorter than its
time, and what it falls short is silent.
In a sound alone in a TS, MPEG or OGG file times that jump on by
a minute or more are another recording's clock, and it plays on. Sound is passed by in two cases only: beside a picture, sound that overlaps what was
just heard by less than a second; and where wrong times had put silence in and come back to where they were, as much sound as that silence took. A
time more than a second past the end its file states moves nothing, unless the sound is itself past that end.

The first frame of a file, and the one a seek lands on, is weighed the same way: where its time is wrong, the sound goes where the times after it
have it. Where they go back after a seek's landing by more than a second it is read from a second before that place, which tells a wrong time from a
join (from the landing after all, where what has that time lies after it in the file): a seek to the end of a recording is heard on into the one after it, and a seek past that end plays the other from as far in. After more than a
second of wrong times that second may hold no right one: a seek onto the last of them plays from before them.

What it does not mend plays on, early or late by what is missing, until the next hole or seek: a hole that begins within a second of a join or of
another wrong time; one with less than half a second of the file after it where the file states no length (TS, MPEG, NUT, OGG, and a recording that
was never closed); one after a join, beside a picture as much of it as the sound was later than the file's times by then, in a sound alone one that ends within
a second of where the clock would be without the join; sound that loses every other packet. A clock up to about 6 % off its sound's speed is followed: under half a per
cent by easing, above it by silences of a tenth of a second and, beside a picture, by cuts of as much; one further off plays on. Wrong times that last
for longer than a second and lie within the file are silence until they come back. A sound file without a picture whose first packets alone say a time
too early has that much silence after them, as after a hole there. Where the file states no length that is only up to a second of it: over that they
are taken for wrong, and so is a true hole that long in the first half second. An OGG recorded from a running stream is heard from its first sample.

Only MKV, WebM, MOV, MP4, TS, MPEG, FLV, OGG, WMV and NUT files have times to go by: in every other kind (AVI, WAV, bare AC-3, DTS, AAC or MP3) they
are only counted, so the sound runs on from the file's beginning and a hole in it is not seen.

Every output runs one service step — on a device's own thread (OpenAL Soft over WASAPI on Windows, PulseAudio or ALSA on Linux),
on the loopback's pull, on the null output's thread — and each step plans by one reading of the output's clock, right after a device's position
and before anything else it does: the item's position, the gain and the null output's playhead are all taken at that one instant
(through the network clock, at its leader instant), and a device's position is compared with the item's there, so a step that
takes time asking (a slow lookup, a thread descheduled inside it) sees no error the device and the item do not have. The null
output's playhead is a function of its clock: the media time where its rate was last set plus the time since at that rate, never
run back by a clock read before its last step. A step consumes the whole frames before the playhead and carries the part of a
frame after them, so no step loses or invents a frame; while the item is paused the playhead holds at the paused media time, and a
step whose frames span more than the 50 ms hard-resync window (a thread that did not run for that long) passes them by a seek
rather than decoding them all at once. A step asks its instant first and reads the file after, holding nothing meanwhile: who stops the
output or gives it another item waits for no read.

Where a sound has ended and its item goes on, a film whose picture is the longer, the output is silent and waits, and no resync is counted. A sound
that was heard from the file's first packet to its end is asked for once more, which tells an end from a stop inside the sound, again after the
first look at the file's size and the first at its time (below), and then no more while the item only goes on. Anywhere else a place that gives nothing
may have sound after it: in recordings joined into one file, what a place gives depends
on where the file was entered. Such a place is asked again after a quarter of a second, then a half, one, two and so on, each wait twice the one before.
A seek, a loop or a jump of the leader's time asks at once, whatever was believed of that place. So does a file that is being written, a copy that is
still under way: when its size or the time it was written changes it is asked again at once, and while such asks give nothing at most four times a
second. The file is looked at for that only while the output waits in silence, for its size 50 ms into the wait at the earliest, for the time 300 ms into
it at first, and for a twentieth of the time at most, since a share may take long to say when a file was written though it reads quickly. Nothing asks
that before a seek or while sound is fetched. Where the time took so long to answer that it is asked for less than four times a second, a place that
gives nothing is itself asked four times a second once an ask has ended a silence, or a look has found the file written to, until it has been silent for
twice as long as then: so a copy is heard soon after it has more though the looks are far apart. The time the item stood paused
in a silence is no part of its length. Where the system does not say when the file was written, or finds no file by its path for a moment, that is no
sign of a writing: the last time it said stands.
A file that could not be read, or ends before it says, is never taken to have ended. It is asked again at once, then after a twentieth of a second, a
tenth and so on, each wait twice the one before, but none longer than what the last asks read takes at a megabyte a second, nor than a sixty-fourth of
the silence so far, a second at most. So a share that is gone, where an ask reads nothing, is asked up to twenty times a second for as long as it takes
and is heard as it comes back; a copy that stopped part way, where each ask may read the file to its break, is asked ever more seldom, down to once a
second. Where the last ask broke off so, the file is not looked at, neither for its size nor for its time: a share that was gone may take seconds to say
when a file was written though it reads again, and the asks find by themselves that it is back, or that a copy goes on. Such a copy is heard within a
second of having its sound, or, where each ask reads tens of megabytes of it, within an eighth of the silence.

Where a file can be read in part, a stretch of zeros or of noise, or a place the drive cannot read, is a silence about as long as itself. The sound after it
is heard within a few tenths of a second of its place in most kinds of file, and within two seconds in `.ogg`, `.opus`, `.ogv` and `.tta`. In an `.mka` it
was five seconds late at the most. Where an ask gets further into the file than every one before it, the next four come at once, since not every ask close
behind the damage finds a way in. The rest of an `.mp3`, `.mp2`, `.aac`, `.ac3`, `.wv`, `.mkv` or `.flv` stays silent behind a place that cannot be read,
and that of a `.wv` behind zeros too: put a whole copy in its place. A place that can be read again after it could not is heard soon in every kind: after
fifteen seconds of silence within a quarter of a second, and within two seconds in a long FLAC. An ask that reads tens of megabytes, as the way to a place
far into a long file without an index may, makes it later: such asks read no more than fifty megabytes a second, so one of 100 MB is made every two seconds,
though no wait is longer than an eighth of the silence.

## Transitions on a manual GO

A `PLAYLIST GO`, `NEXT` or `PREV` into an item that comes in with a fade or a dip keeps the item on the air through the incoming
item's window, which opens at the GO's own instant (its `AT`, else now): the outgoing item stays the lane's current one, the
incoming one is its next with the switch at the window's end, and the source provider mixes both in linear light exactly as
between scheduled items. Inside the window the incoming item is the one on the air: a further GO steps and mixes from it, and a
clip verb (`VIDEO PAUSE`, `SEEK`, …) lands on it, keeping the GO. An item that ends inside the window holds its last frame until
the switch. A playlist in a sync group cuts at the GO: its followers adopt the leader's item and anchor, which carry no window yet,
so the group cuts together.

## The GO fence

`SHOW SET MINGO <ms> [ARMED|REHEARSAL]` (300 ms armed, 0 in rehearsal by default): a `PLAYLIST GO|NEXT|PREV` or `VIDEO
PLAY|RESTART` on a playlist within that window of its last accepted GO (the lane's leader time) is refused "double GO protection:
0.20 s since the last GO on Show (0.30 s armed)". `EXPECT <item>|#<n>` on the same verbs refuses when the item that would play is
not the one the caller's key showed: "the next item on Show is now 'C', not 'B' — the key was out of date". `STATE.show.lastGo` names
each playlist's last accepted GO — its leader time, its wall time and the session it came from — so every client sees a GO any
other client made (the desk's GO guard draws it).

## Preflight

`PREFLIGHT [QUICK]` answers its id at once (accepted; `PREFLIGHT QUICK WAIT` answers with the finished report) and runs every check side by side off the lane, each under its own budget on
the node's monotonic clock — a check past its budget is a grey row "did not finish in 5 s", one that throws a grey row "could not
check: …" with its words, and the report is not complete. A check that returned within its budget is always its own rows, however
its return meets the runner's look at it, so a member that checked itself has a green `fleet:<node>` row in its group's report. The
report (`PREFLIGHT REPORT [<id>]`) has a row per thing checked, each with its light, value, note and, where a line fixes it, that
line; the last twenty are kept, and written beside the journal as `preflight/<id>.json`.

The node's own checks:

| Section | Row | Light | Fix |
|---|---|---|---|
| outputs | each enabled display output: its display present (or a free one when it names none) | red when absent | `SET <op> displayKey "<present>"`, or `OUTPUT ENABLE <op> OFF` |
| media | each file the show uses (the panic plans' safe looks, what an enabled send taps and a live input's fallback included): present, readable, verified | red missing or unreadable, amber unverified | `MEDIA FETCH <md>` |
| devices | each projector link: answers, on, shutter open | red unreachable or in standby, amber shutter closed | `DEVICE POWER <dv> ON`, `DEVICE SHUTTER <dv> OPEN` |
| disk | free space on the media volume | red under twice the largest file, amber under 10 GB | — |
| safety | armed; every SAFE plan's look in the show; the default plan; double-GO protection on; no panic in force; no plan for an output the show lost; no blind draft left open | grey in rehearsal (amber with EXPECT-ARMED), red a missing look or a panic in force, amber MinGo off, a stray plan or an open draft | `SHOW ARM`, `PANIC SET <op> BLACK`, `SHOW SET MINGO 300`, `PANIC CLEAR` |
| mapping | each projector an enabled output shows, through the calibration ledger: its grade and a fallback | red not solved or failed, amber C or no fallback | `PROJECTOR SOLVE <pj>`, `CALIBRATION FALLBACK <pj>`, `CALIBRATION ACCEPT <pj>` |
| surfaces | each surface an enabled projector output shows, on a mesh: the mesh is in the show and loads | red when it does not: the surface is not drawn, nor in the blend, and the note says which file | — |
| clock | the show clock: role and, following, the uncertainty of the leader's time (on a follower with the sync part, its own `sync` rows judge it: one light per report) | green < 1 ms, amber < 4 ms, red beyond; amber when a playlist names a sync group this node leads or follows none | `SYNC FOLLOW <group> <leader>`, `SYNC LEAD <group>` |
| links | Patterns and Stagewatch: heard and paired | grey not linked, red linked but not heard, amber heard but not paired (its token is a secret: no line) | `LINK PATTERNS <host>`, `LINK STAGEWATCH <host>` |

Every package adds its own checks (`EngineServices.PreflightChecks`). Every row of this node's checks names this node. When the
calibration ledger's own check runs (its `calibration` rows, one per projector) the mapping check yields to it, so a projector
never has two verdicts in one report; show-ready's mapping step reads either.

The installed machine's own rows are section `machine` (`docs/PLATFORM.md`, Machine preflight; `docs/round3/PLAN.md` D4, §3.3): an
OS build below 26100 (red); Smart App Control evaluating while builds are unsigned, a projector output that is the primary display,
a network show traffic can cross on the Public firewall profile with no rule letting PlayMap in, an OS past its end of servicing, a
power plan below High Performance (on a machine that offers only Balanced, its power mode instead, amber unless Best performance,
never "not High Performance"), a display or sleep timeout, a reboot pending, a claim Windows refused, deadline waits over 1 ms late
and drift from the driver set `MACHINE LOCK` kept, each amber; and each layer the edition lacks, a grey information row with an
**i**. Round 3 adds the rest (§3.5, §3.11 item 6; `docs/round3/design/installer.md` §8): section `install` — not installed on a
node that looks like a show node (amber), the supervisor stopped after too many restarts (red), auto-logon off on a supervised node
(amber), and the build unsigned (grey, with an **i**) — and in the `decode` section, show media held as an online-only cloud
placeholder is red, the file named.

**The group.** `SHOW ARM ALL`, `SHOW DISARM ALL` and `PREFLIGHT ALL` go to every member of the group this node leads through the
fleet's fan-out (`IFleetFanout`, wp2-sync): each member runs the line through its own gate as a peer. ARM and DISARM go out once,
at the leader instant this node's own half ran, and answer with this node and every member's receipt (applied with its leader
instant, refused with its words, silent); a node already in the asked
mode still brings the group to it. `SHOW DISARM ALL` is an operator's (the desk's) only: a remote that may disarm this node may not
disarm the group. `PREFLIGHT ALL` asks each member `PREFLIGHT QUICK WAIT` and merges the rows of the report each member's receipt
carries under that member's name, a member that does not answer being a red `fleet` row; a member's fix runs on the member, so it
is in the row's note (" — on FOH-B: SHOW SET MINGO 300") and never a line this node's report would run here. Every report lists
one section per node (`nodes`). The journal keeps one row per receipt, never the report it carries. Refused "no fleet fan-out on
this node" while the node fans out to none.

**Show-ready** counts five steps — outputs, media, mapping (mapping, calibration, surfaces, devices),
sync and backup (sync, clock, fleet, links), safety — a step done when none of its rows is red or amber and every check of it finished (a check past its
budget leaves its step open: what was not checked is not known to be ready); a step with no rows does not apply and counts as done.
`STATE.show.preflight` carries the sums and "4/5"; the context's `preflight` item its light and words.

## Threads

| Path | Thread | Cost |
|---|---|---|
| The gate (`ShowPolicy.Decide`) | the lane, or an off-lane verb's caller (published state only) | allocation-free when it allows |
| The lock guard | inside the store's edit | reference compares of the areas a lock holds |
| `AirLevels` | built on the lane per change; read on the render thread | one dictionary lookup per output per frame |
| Preflight | the pool, side by side | each check under its budget |
| The blind draft's diff | the lane, on each draft edit | JSON of the changed entities only |
| A commit's root | the lane, when the live root moves while it waits | one patch application |
| The pending root's choice | the render thread | one compare per frame |
| The draft view | the render thread, while one is shown | a second renderer's frame with no outputs, an editor pass ≤ 30 a second, one copy |
| The air's sound | the output's own thread (5 ms) | one gain read per service step, and one more per block read |
