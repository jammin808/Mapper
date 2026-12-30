# Optimise on import

A clip or an image sequence the operator drops in becomes the version this node plays best, in the background, without touching the
show or the source.
PlayMap makes HAP, HAP Alpha, HAP Q and HAP Q Alpha versions with its own GPU encoder, keeps HDR sources as they are, and
plays a version from the item's next open. The wire is `docs/wire/optimise.md`.

## The parts

| Part | Where | What |
|---|---|---|
| Planner | `Core/Media/Optimise/OptimisePlanner.cs` | Pure: probe facts, tags, the project's settings and the target nodes → keep, encode, ask or never, with the recipe, the rule and its words |
| Recipe | `Core/Media/Optimise/Recipe.cs` | The target, quality, chunks, second stage, raw threshold and audio; canonical JSON (sorted keys, invariant numbers); key `ok:` + 32 hex of SHA-256 over source hash, recipe and the encoder algorithm (`hapenc/1`; for a sequence its rate too, `hapenc/1+seq/1@50/1`) |
| Version choice | `Core/Media/Optimise/VersionChoice.cs` | Pure: which file an item plays here (below) |
| Governor | `Core/Media/Optimise/Governor.cs` | Pure state machine: run, trickle, paused, waiting |
| Encoder | `Render/Gl/GlHapEncoder.cs`, programs `hapenc.bc1/.bc3/.ycocg/.bc4` | GL 3.3 core or ES 3.0 fragment programs, one texel per 4×4 block into an RGBA32UI target, in tiles of at most 256 × 256 blocks |
| Packer | `Core/Media/Optimise/HapEncoding.cs`, `SnappyCompressor.cs` | Chunks on block boundaries; each chunk Snappy-compressed (PlayMap's own compressor, written from the published format description) or stored raw when Snappy saves under 10 %; the frame through decode's `HapFrameWriter` |
| Transcode | `Media/Optimise/HapTranscode.cs` | Decode in order, RGBA through the frame's own matrix and range, encode, mux to `.mov` with the source's timestamps and its audio stream-copied; then read back |
| Sequence transcode | `Media/Optimise/SequenceTranscode.cs`, `HapPieces.cs`, `Core/Media/Optimise/AlphaEdge.cs` | The same encoder, muxer and read-back over a sequence's pictures, one at a time (*A version of a sequence*, below) |
| Service | `Engine/Optimise/OptimiseService.cs`, `JobStore.cs`, `OptimiseSupervisor.cs` | The queue, the worker's life, the governor loop, recording |
| Worker | `Engine/Optimise/OptimiseWorker.cs`, entry `optimise-worker` | Its own process and GL context |

## The rules

The show's own rules (`Project.Optimise.Rules`) are consulted first, then the built-in table in this order; the first that matches
decides. A rule that names a target encodes under the project's mode `auto`, waits for a person under `ask` (the default: imports
queue nothing; `MEDIA OPTIMISE` runs the rules by hand) and does nothing under `never`.

| Rule | When | Decision | Words |
|---|---|---|---|
| `hap-keep` | the codec is HAP-family | keep | already a GPU codec |
| `hdr` | PQ, HLG or linear transfer, pictures in floating point that name no transfer, or ≥ 10 bits in BT.2020 | keep | HDR source (PQ): kept as it is — a HAP HDR encoder arrives next round (the node's current words; no HAP HDR encoder is planned yet: *Not built yet*, below) |
| `stills` | an image | keep | a still uploads once |
| `alpha` | a video or an image sequence with alpha | HAP Q Alpha | prores with alpha: HAP Q Alpha keeps it on the GPU |
| `sequence` | an image sequence without alpha | HAP Q | an image sequence decodes on the CPU, a file a picture: HAP Q plays on the GPU |
| `long-gop-hw` | long-GOP, every target decodes it in hardware | keep | every target node decodes it on the GPU |
| `long-gop-small` | long-GOP below 1920 × 1080 | keep | 1280×720 h264 decodes on the CPU at little cost |
| `long-gop-cpu` | long-GOP, 1080p or larger, a target decodes it on the CPU | HAP Q | node a1b2c3d4 decodes this h264 on the CPU: HAP Q plays on the GPU |
| `cpu-intra` | ProRes, DNxHD, CineForm, MJPEG, QuickTime Animation, PNG, TIFF, FFV1, … | HAP Q | prores decodes on the CPU here: HAP Q plays on the GPU |
| `fallback` | anything else | keep | no rule asks for a change |

A sequence meets the HDR rule first (EXR and Radiance `.hdr` pictures are linear light, whose levels go on above white, and are kept as
they are), then `alpha`, then `sequence`; the still and the long-GOP rules never see one. A show's own rule that matches it comes before
all of them.

The target nodes are this node alone: the block families its renderer samples and no hardware decoder (proving those is
wp2-zerocopy's decode-path ladder), so long-GOP at 1080p and larger becomes HAP Q here.

## Image sequences

A folder of numbered pictures is one item of the library, `imagesequence`. `Core/Media/SequenceFrames.cs` reads its names,
purely; import, the hash, readiness, the open and the decode all take the pictures from that one reading.

**What is a sequence.** The pictures of the folder itself (PNG, JPEG, TIFF, EXR, DPX, WebP, BMP, TGA, JPEG XL, JPEG 2000 and
HDR), in the order of the last number that moves between their names: `s2_00010.png` follows `s2_00009.png`. Hidden files are
nobody's frames: a name that begins with a dot is left out, macOS' `._` files among them. A location can also be a pattern in
its folder, `titles/s_%05d.png` or `titles/s_#####.png`, which picks one run of pictures out of several; a file of exactly
that name is that file.

**What is refused.** Names that are two runs ("import one by its pattern", with both patterns said), two pictures with one
number, several pictures with no number, a number too long to be one, a folder with no picture, and a picture that cannot be
read ("s_3.png cannot be read"). A gap is not refused: the pictures play on without the missing ones, and the words count
them.

An import judges, counts and hashes one look at the folder, and looks again at its end: pictures that came, went or changed
in between refuse it ("the folder changed while it was imported (2 pictures, now 5) — import it again"). A copy that stands
still for the whole of an import looks like a finished one, and only Patterns' list beside the pictures can tell it from one.

**A refused import** keeps its place in the library with no hash and no facts, `MEDIA LIST` says `unplayable` with the words,
and it never opens, also once its folder is put right: the pictures were never hashed and their count is not known. Importing
the folder again is the way back, and the item then says so ("it was refused when it was imported; its pictures are whole now —
import it again"). A project's sequence with neither a hash nor one fact, whoever wrote it, is taken for a refused import; one
with facts and no hash, from an older project, plays if its pictures are one sequence.

**What a sequence's bytes are.** SHA-256 over each picture's name and hash, in order. The hash cache holds one entry for a
sequence, stamped with the names, sizes and times of its pictures, so a check of one that has not changed reads no picture.
A symbolic link counts as the file it leads to, in the stamp, the import's size and Patterns' list.

**A folder that changes after its check.** The node looks at each sequence's folder again every few seconds, by its listing alone:
names, sizes and times, no picture opened. It looks at the item's own pictures: what else lies in the folder, another sequence
too, is no change to one named by a pattern. A picture put in, taken away or changed has the sequence checked again, in the
background, once two looks in a row have found the same: a copy still under way is not read at each look, nor pictures that were away
and come back one after another when a check finds only some of them. A check of a folder that
changed reads every picture of it, so it waits while anything the node puts out moves, as the optimiser judges it (below; a sequence
straight on an output too), whichever way the folder changed, away and back again included: `MEDIA LIST`, the desk and preflight
(amber) say that the folder changed, and it is read once nothing moves. A reading under way gives way between two pictures when a show
starts, and is made again from the first picture. Only a sequence the node has not checked since it started, or since the item was
given another location, is read while a show plays. Pictures found in another folder than the one checked (a sequence named
relative to a show that was saved elsewhere) are read before they are called ready, however alike the two folders look. A folder
that is gone is said at once and one with none of the pictures left at the second look, moving or not; pictures that come back as
they were are ready again and not read. The looks take at most a fiftieth of the time (after folders that took 2 s to list, the
next look is 100 s on, by the shorter of the last two), whatever the drive and however many the pictures.

**A picture that cannot be read while it plays** is held over by the one before it, and the journal says it once, in a row of kind
`decode`: "Titles: s_0002.png cannot be read — the picture before it is held in its place"; not again as its turn comes round, nor
when the sequence is opened again, until its folder changes. One open source names four such pictures at most. A cue, a jump or a
loop's first picture that lands on one shows the nearest that can be read of the eight before it, never one before the loop's in
point; when none of them can, the next one after it that can.

**The rate.** Pictures carry none. A sequence plays at 25 pictures a second until its rate is given, and says so in
`MEDIA LIST`, on the desk's card and in preflight. It is given in one of two ways:

- **`MEDIA RATE <media> <rate>`** (the desk's right-click Rate ▸), from 1 to 240: `50`, `30000/1001`, or a decimal within a
  hundredth of 23.976, 29.97, 59.94 or 119.88.
- **Patterns' list.** `patterns-export.json`, versions 1 and 2, which Patterns writes last beside a set of lower thirds
  (`Core/Media/PatternsExportList.cs`). It is looked for in the pictures' folder and the two above. A file it names there that is
  not there, or has another size, refuses the import by name ("copy the set again, then import it again"), and so does a set
  Patterns has not finished (`patterns-export.part`). No path in it is opened, and a list that cannot be gone by is said and not
  used. Import, `MEDIA LIST` and preflight read it to its end, 256 MB at most, and keep what the folder's own pictures need, never the
  list's length; a name written twice is told only where the folder has that file.

**A show made before this.** Its sequences keep the rate they hold (25/1) and the order they play in, two runs in one folder
included; its item then says what is wrong with the folder, and only a new import is refused. A folder that held `._` files,
which could not play, now plays. One that held some other hidden picture loses that picture: its bytes are no longer the ones
the project names, which the item says, and it plays.

## A version of a sequence

`MEDIA OPTIMISE <media>` makes one HAP file of a sequence's pictures through the queue, the worker, the governor and the store a clip's
version goes through, and the item plays it from its next open. HAP Q Alpha is the default where the first picture has alpha, `TO
hap-alpha` makes a smaller file, and HAP Q is the default where it has none.

**It needs a rate.** Without one it is refused ("Titles has no rate — MEDIA RATE Titles 50 (it plays at 25 until then)"), and so is one
whose rate is not the one Patterns' list says. The rate is in the file's times and nowhere in its pictures, so it is part of the version's
key: after another `MEDIA RATE` the version is of the old rate, the pictures play again, and the next `MEDIA OPTIMISE` makes another. A
rate or a source that changes while a job waits or runs fails that job, and records nothing; so does a folder that cannot be listed. The jobs
behind it go on.

**The same picture at every instant.** Picture *i* stands at time *i* in a time base of the rate's own fraction. At 24000/1001, 25,
30000/1001, 50, 60000/1001 and 60, with 121 pictures, the version and the pictures were asked at the first and the last nanosecond of every
picture: 242 of 242 the same. The rate reads back exactly, and the duration to within 1 ns (the container rounds down).

**The pictures are the ones imported, or there is no version.** Their number and their bytes in all are compared when the job is asked for,
when it starts and when it ends; each picture is held open, hashed and decoded, and the hashes must come to the item's. "The pictures are
not the ones imported (120, now 134) — import the folder again." A folder with a gap is refused: a file would make the hole permanent. A
picture of another size, one that does not decode or one its decoder calls damaged fails the job by its name, and nothing is stretched.
16-bit pictures are made at 8, which the job's words say.

**Damage that was there before the import.** The hash catches a picture that changes after the import. One that was damaged before it is
refused only where its format or its decoder shows it. A picture cut short is refused in every format, unless what is missing is bytes no
pixel needs. One whose bytes are all there and some of them wrong is refused as a PNG, whose pixels carry a checksum, and was each time as
a JPEG XL. Any other can be decoded wrong without a word: one wrong byte in a 320 × 240 picture put 1 texel out in a BMP, a DPX and a plain
TIFF, 2 in a packed TGA, 54 in a JPEG 2000, and more than 40,000 in a JPEG, a WebP and an LZW TIFF. The version is as wrong as the picture
is, so look through pictures that came over a doubtful copy.

**A codec without alpha takes no picture with alpha.** `TO hap` and `TO hap-q` are refused when the first picture is not opaque, and fail by
name at a later one ("titles_00012.png is not opaque — optimise it TO hap-q-alpha"): such a version would put a black stage behind a title.

**The edge.** A drawing with alpha stands on clear black, and a block codec or a filter mixes that black into the drawn texels beside it. For
a codec with alpha the colour under clear texels is filled in first: the mean of what is drawn in the same 4 × 4 block, or in the blocks
round it. No alpha changes, and no texel that is drawn at all does. The pictures compared after the trailer are the filled ones, and are
taken among those with something drawn, for an empty picture is equal to anything. Measured on a 960 × 540 lower third of Patterns' with
soft edges, laid over the grounds on the CPU: at its own size over black, white and #0078FF, and scaled up by linear sampling over white,
where a dark edge shows most (levels of 255):

| Over the drawing at that size | Lowest PSNR | Largest error | 99.9 % of texels within | Mean signed error along the edges |
|---|---|---|---|---|
| HAP Q Alpha, own size | 58.6 dB | 23 | 4 | −0.07 |
| HAP Q Alpha, × 1.37 | 56.7 dB | 24 | 6 | −0.02 |
| HAP Q Alpha, × 1.37, colour not filled in | 55.1 dB | 24 | 7 | −2.84 |
| HAP Alpha, own size | 51.9 dB | 36 | 10 | +0.10 |
| HAP Alpha, × 1.37 | 53.9 dB | 31 | 8 | −0.03 |
| HAP Alpha, × 1.37, colour not filled in | 53.1 dB | 31 | 10 | −2.77 |
| The pictures themselves, × 1.37 | 56.3 dB | 21 | 7 | −2.84 |

The last column is the fringe: a dark edge moves it below nought and a light one above. Through the node's renderer the two versions stand
within 0.2 of a level there, at both sizes. The numbers are for a picture of this kind; the node's own 30 dB floor judges every version.

**What it costs.** At most every picture's blocks before the second stage, which the reply says before the work ("at most 7.5 GB") and the
disk is asked for, with 10 GB over: 2,400 pictures of 1080p in HAP Q Alpha are 7.5 GB, and a lower third takes about a twentieth of it.
On four cores with a GL in software a 1080p picture took 84 ms and 172 kB, and one of 7680 × 4320 took 1.3 s and 2.5 MB. Memory is a few
pictures' worth however many there are, 2,000 pictures peak where 200 do: 180 MB above the process's start at 1080p and 1.2 GB at
7680 × 4320, the software GL's textures among them.

**On another node.** The pictures do not travel; the version does, by `MEDIA FETCH <media> VERSION <version>` and with a hot backup's
mirror. A node that holds the version and not the pictures plays the item, and says "mv_1 plays: the pictures are not on this node".
The pictures of a delivery package's title are there once the package is taken in on that node (docs/PACKAGES.md). There `MEDIA OPTIMISE` still
looks for them where the show was made, and finds none: the version is made on the first node, or the title plays from its pictures.

**A show made before this.** Nothing is made by itself after an upgrade: a library's items are known when the show opens, and `MEDIA RULE
MODE AUTO` acts on imports, and for a sequence on its rate once it is given. Three things are new to such a show: `MEDIA OPTIMISE ALL`
takes its sequences in; its own rules match them, a rule on the codec `png` among them; and preflight has amber rows for a sequence with no
rate, and for one of 1920 × 1080 or more that plays from its pictures. An old sequence holds 25/1, which nobody can tell from a choice: the
reply says the rate it goes by ("120 pictures at 25/1, 4.80 s").

## Jobs

`NodeHome/optimise/jobs.json` holds the queue, written whole through a temporary file and a rename on every state change. A job is
`queued → encoding → verifying → done | failed | cancelled` (planning happens when the job is asked for, before it is queued); PAUSE holds a queued job back at once and asks a running one to hold between frames: the
worker says when it holds (and when it goes on), and only then is the job held (`held` in STATE) and the pause journalled; a
RESUME of a held job is a fact, journalled, when the worker goes on. One job
runs at a time, oldest first, through the worker:

- **The worker** is the same exe in a third role, `PlayMap optimise-worker` (the node host's `PlayMap.Node optimise-worker` in
  tests). It lowers its own CPU priority (below normal, `OptimiseOptions.WorkerPriority`, so the encode yields the CPU to the air; the
  test rig runs it at the suite's own priority), makes its GL context through the platform seam (hidden, or EGL surfaceless on Linux with no
  display), and speaks one JSON object a line on its standard input and output (run, knobs, cancel, stop; hello, progress, done,
  failed). It ends when its input closes, and after `IdleExitS` (120 s) with nothing to do.
- **A worker that will not end.** Asked to end, a worker has `StopGrace` (5 s) and is then killed; a killed worker has
  `KillWait` (5 s) to go. One that has not (a thread held in a GPU or codec driver, a disk that went away) is journalled — "the
  optimise worker (pid …) has not ended 5 s after it was killed (a driver or a disk holds it): the node goes on without it" —
  and the node goes on: its stop, the recovery record and the journal's flush never wait on it. A stop kills only the worker it
  asked to end; a job that comes while a worker is on its way out goes to a fresh worker at once.
- **A worker that stops** (a crash, a kill) is started again after a backoff (1 s, doubling with each crash in a row, at most 30 s; a version made resets it); its job starts again from
  its first frame. A clip that stops the worker `MaxAttempts` (3) times fails with "the worker stopped (exit code …) 3 times on
  this clip — it is not optimised". A node that restarts mid-job queues the job again with its words.
- **Verify.** After the trailer the worker reads its file back: every packet must parse as a HAP frame of the codec, and the first,
  middle and last frames, decoded by FFmpeg's own HAP decoder, are compared with the source's in PSNR over RGB (for HAP Alpha and HAP Q Alpha
  over the RGB of what is not clear, and over alpha: the lower counts; laid over something, the colour under a clear pixel adds
  nothing. A clip with alpha put straight on an output or a surface, with nothing under it, is drawn without its alpha and does show
  that colour, which the version keeps only roughly and the number says nothing of: put such a clip on a canvas). A read error is an error, never the end of
  the file, and a version shorter than the container's own frame count fails. The engine then
  refuses a version whose lowest PSNR is below `MinPsnr` (30 dB) with "lowest 28.4 dB at 1.2 s is below this node's floor of 30
  dB — the version is not kept", hashes the file, probes it, moves it into the node's media store by its hash and records the
  `MediaVersion` on its item as one edit ("optimised Clip → hap-q"). When a blind commit waiting for its boundary lands that
  item, its guard refuses the edit: the job stays verifying ("recorded when the blind commit lands: …") and the edit is made once
  no commit waits (it landed or was discarded); a lock the operator set still fails the job with its words.
- **Audio** is stream-copied into the `.mov` with its own timestamps when the muxer takes the codec (AAC, PCM, ALAC among them);
  otherwise the version is silent and its words say so (decoding to PCM is next round).
- **Cancel** kills a running job's worker and deletes its partial file; a cancelled or failed job leaves no file, and the work
  folder is swept of every partial whose job is not running — whenever a worker's end is reported, and when a worker replaced on its
  way out has gone (on Windows a killed worker's files can be deleted only then). A clean stop of the node leaves a running job
  queued for its next start.
- **The stop.** The service closes before it stops its worker: a worker's line or end, a sweep, a line or a step that comes later
  does nothing — a step under way hands out no job and starts no worker — and a request, CANCEL, PAUSE or RESUME is refused with
  "the node is stopping — its optimise queue takes no more changes". The work begun before the close (a write of the queue, a
  recording, a plan, a worker's end being heard) ends before the worker is stopped — a recording the stop cuts short leaves its
  job verifying, queued again at the next start. Once the stop is over nothing of the service's writes the queue or the work
  folder; only a killed worker that would not end (above) may still write its partial file there, swept at the next start.
- **The import hook.** When an import's probe lands (an item gains its content hash), the item is planned under the project's mode.

## The governor

(An export's file uses this encoder, muxer and governor too, in a worker of its own; it waits while a version is made: docs/EXPORT.md.)

Stepped once a second from what the engine already publishes (outputs' dropped frames, open decoders' late frames, the LED
sender's dropped and skipped frames and its late nodes); its thresholds are `NodeSettings.Optimise`.

| State | When | The worker | Words |
|---|---|---|---|
| waiting | the show is armed | holds between frames; nothing starts | optimise waits: the show is armed |
| paused | an output or the LED sender dropped a frame, or a source or an LED node was late, while a job ran, for `PauseAfterDropS` (60 s) after the last | holds | paused for 60 s: 1 frame dropped while it ran |
| trickle | something moves (below), and until 10 s after it stopped | a rest after each frame so the frame's whole cost (demux, decode, encode, mux) is `TrickleGpuDuty` (15 %) of the time; a job started at trickle also decodes in software on one thread | a show plays: one stream, GPU ≤ 15 % |
| run | idle | no rest; a job started at run decodes on every core but one, hardware decode allowed | |

What moves is judged from what the node puts out, not from its playlists alone: a playlist that plays, and on an output that is on, a
send that is on, a panic's safe look or the LEDs this machine sends, a live input, a clip, a sequence, a stream or a timer; a
generator that moves (one with `animate` when it is on), as a playlist's item while it is paused, cued or held at its end too, for it is
drawn from the show's time; an effect that reads the show's time, live sound or the frame before; and
a parameter an LFO or sound drives. Stills, colours and static patterns do not move, and what is hidden, transparent or on an
output that is off does not count.

A job's decoder threads and hardware decode are fixed when it starts; the rest, the hold and the pause apply to a running job from
its next frame, which the worker acknowledges with a `held` line (on, at the frame it held at; off, when it goes on). The read-back after the trailer decodes only the three sampled frames.

`Role: never` in the node's settings makes a node that never encodes.

## Playing versions

`MediaBackend.Open` asks `VersionChoice` which file to open, at each open. With `use: "auto"` it takes a version whose codec this
GPU samples, not marked for review, whose file is in this node's store — the highest measured quality, then the newest — else the
source. `"source"` plays the source; a version id plays that version when this node can (else the source, and `MEDIA VERSIONS` says
why). The air's sound reads the source; when the source does not resolve here and the version that plays has sound, it reads
the version's file. A change reaches the air at the item's next open: an open decoder keeps what it opened (the render host's source slots compare
an item without its versions and use).

## Measured here

On this machine (4 cores, Mesa llvmpipe, FFmpeg 9), testsrc2 at 960 × 540, both encoders' files decoded by FFmpeg's HAP decoder:

| | PlayMap (Show) | FFmpeg's `hap` encoder |
|---|---|---|
| HAP, clean | 39.25 dB | 38.94 dB |
| HAP Q, clean | 46.36 dB | 45.98 dB |
| HAP, noisy (`noise=alls=12:allf=t`) | 33.75 dB | 33.31 dB |
| HAP Q, noisy | 38.13 dB | 37.49 dB |

A 2 s 1080p MPEG-4 clip with AAC becomes HAP Q at 43.5 dB average through the real worker; ffprobe reads the version's audio start
and duration equal to the source's.

## Not built yet

The encoder stays on GL in the optimise worker through round 3. A GPU HAP encoder on Direct3D 12 compute is a stretch of round 3's
plan (docs/round3/PLAN.md §3.11 item 8): a new encoder version, with its PSNR evidence. Not in that plan:
`MEDIA RULE MODE ASK` with its suggestions (`STATE.media.optimise.suggested`, the accept line); the lossless rewriter (`rechunk`,
`strip`, `snappy`); `MEDIA ESTIMATE` and the rate table; `MEDIA VERSION REMOVE` and `MEDIA PRUNE`; rule editing (`MEDIA RULE ADD`,
`REMOVE`); keyframe-aligned segments and resume at a segment; `MEDIA FETCH` of each node's own pick with dedupe by key
(`MEDIA DERIVED`); the farm over idle peers; stale versions; posters and the scrub strip (`IPosterStore`); watch folders;
hardware long-GOP targets; VMAF; HAP Alpha-Only, HAP R and HAP HDR from our own encoder (BC7, BC6H);
audio decoded to PCM when the muxer refuses its codec; the disk token bucket and I/O priority.
