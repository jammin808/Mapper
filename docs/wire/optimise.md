# wp2-optimise on the wire

Optimise on import (`docs/OPTIMISE.md`). A `<media>` is a library item's id or name; a `<job>` is an `oj…` id (node-local, never in
the project); a `<version>` is an `mv…` id (in the project, on its item).

## Verbs

| Verb | Syntax | Answers | Risk | Changes the show |
|---|---|---|---|---|
| `MEDIA OPTIMISE` | `MEDIA OPTIMISE <media>…\|ALL [TO hap\|hap-alpha\|hap-q\|hap-q-alpha] [QUALITY FAST\|SHOW] \| MEDIA OPTIMISE CANCEL\|PAUSE\|RESUME [<job>\|ALL]` | `{"stage":"accepted","jobs":[…],"skipped":[…]}`, off the control lane; CANCEL/PAUSE/RESUME `{"cancelled"\|"paused"\|"resumed":[…]}` (PAUSE and RESUME add `"pending":[…]`, the running job they only asked, the reply then accepted) | review (CANCEL, PAUSE, RESUME low) | yes (jobs; the version when one is made) |
| `MEDIA JOBS` | `MEDIA JOBS` | the STATE shape below with every job | low | no |
| `MEDIA VERSIONS` | `MEDIA VERSIONS <media>` | `{"media","use","playsHere","why","versions":[…]}` | low | no |
| `MEDIA USE` | `MEDIA USE <media> AUTO\|SOURCE\|<version>` | `{"stage":"applied","media","use","effect"}` | review | yes (project) |
| `MEDIA RULES` | `MEDIA RULES` | `{"mode","quality","rules":[…],"builtIn":[…]}` | low | no |
| `MEDIA RULE` | `MEDIA RULE MODE AUTO\|NEVER` | `{"mode","effect"}` | review | yes (project) |
| `MEDIA RATE` | `MEDIA RATE <media> <rate>` | `{"stage":"applied","media","rate","frames","durationMs","effect"}` | review | yes (project) |

**MEDIA OPTIMISE.** Without `TO` each item is planned by the rules as though the mode were auto (a person asked); with `TO` the named
target is made. The reply is an attempt, not a fact: `"stage":"accepted"`, one row per job queued
(`{"id":"oj…","media":"md…","to":"hap-q","key":"ok:…"}`) and one per item skipped (`{"media":"md…","why":"…"}` — "already has HAP Q
(mv…)", "already queued (oj…)", "every target node decodes it on the GPU", "a still uploads once", "not on this node", the HDR words). An
image sequence's row in `jobs` ends with `words`, how many pictures at which rate and the most the file can take: "120 pictures at 50/1,
2.40 s, at most 0.4 GB". The version is the fact: it lands on the item (`MEDIA VERSIONS`) as one edit when the job is done.

A sequence is refused, or skipped beside others, when it has no rate ("Titles has no rate — MEDIA RATE Titles 50 (it plays at 25 until
then)"), when Patterns' list says another ("Patterns' list says 50/1, Titles has 25/1 — MEDIA RATE Titles 50/1"), when its pictures are not
the ones imported or lack some, when `TO hap` or `TO hap-q` is asked of pictures that are not opaque ("titles_00000.png is not opaque —
optimise it TO hap-q-alpha"), and when the disk is short of the most the file can take.

**Refusals**, with words: the node is armed ("optimise runs in rehearsal, not on an armed node — disarm first"; the show's gate
refuses it first as a Heavy line); no such media; `TO rechunk|strip|snappy|hap-r|hap-hdr|hap-alpha-only` ("… arrives next round");
`QUALITY ARCHIVE`; nothing to do (every item's reason, joined); no service on the node. CANCEL, PAUSE and RESUME without a job mean
ALL and refuse when nothing changes ("no job is queued or running", "no job is paused"). Once the node has begun to stop, CANCEL, PAUSE
and RESUME are refused with "the node is stopping — its optimise queue takes no more changes", and a request gives every item
that reason.

**MEDIA USE** refuses an unchanged use ("Clip already uses source") and a word that is none of AUTO, SOURCE or a version of the item.
Its `effect` says it takes effect at the item's next open, and how many open decoders keep playing what they opened (for an image
sequence, which plays from its pictures and not from a clip's decoder: "an open picture keeps what it plays"). The generic
`SET md… use "…"` is checked the same way (auto, source or one of its versions).

**MEDIA RATE** says how many pictures a second an image sequence has; pictures carry no rate, and a sequence plays at 25 until one is
said. It takes a fraction, a whole number, or a decimal within a hundredth of 23.976, 29.97, 59.94 or 119.88 (kept as n × 1000/1001),
from 1 to 240, and writes the fraction in lowest terms ("50/1") and the duration together, as one edit: the pictures it counts are the
same at every rate. Its `effect` is "120 pictures at 50/1, 2.40 s", and when the show plays the item "its picture opens again now".
Refused, with words: any other decimal ("47.952 is not exact — write 48000/1001"), a rate outside the bound, the rate it has, an item
that is not a sequence, one whose import has not landed or was refused. While the show is armed nobody sends it. `SET md…
info.frameRate` is refused for a sequence ("use MEDIA RATE"): it would move the rate and leave the duration.

**MEDIA LIST** (`docs/WIRE.md`) ends an image sequence's row with `frames` and `rate` (`""` while it is not given), and its `words` say
the pictures the folder lacks, or why it was refused as a sequence, and then "rate not given: plays at 25".

**MEDIA RULE MODE** refuses ASK ("ASK, with its suggestions, arrives next round") and an unchanged mode.

## STATE

At the end of `media`, `null` on a node without the optimise part:

```json
"media":{ …, "optimise":{"mode":"auto","governor":"run|trickle|paused|waiting","words":"a show plays: one stream, GPU ≤ 15 %",
  "running":1,"queued":0,"failed":0,
  "worker":{"pid":4242,"gl":"4.5 (Core Profile) Mesa … · llvmpipe …","encoder":"gl-frag/1 · llvmpipe …","restarts":0},
  "jobs":[{"id":"oj…","media":"md…","name":"Clip","to":"hap-q","state":"queued|encoding|verifying|done|failed|cancelled",
           "framesDone":1200,"frames":1800,"fps":31.5,"etaS":19.0,"attempts":0,"paused":false,"held":false,"version":"","psnrAvg":0,"words":""}]}}
```

`paused` is the hold asked; `held` is the fact: the worker says it holds the running job between frames (a pause, or the
governor's wait). A PAUSE of the running job is accepted (`pending`, "pause asked of oj…: it holds at its next frame") until then — it
is applied at once only when the worker holds the job and the knobs last sent hold it too (the governor's wait), at the frame it held
at — and a RESUME of the job the worker holds, or of one whose holding knobs are on their way to it, is accepted ("resume asked of
oj…: it goes on when its worker does") until it goes on; the journal says "paused at frame n" and "resumed at frame n" when they are
facts, and STATE shows `held` once the journal has the row.
`jobs` holds at most 16 rows: the running ones, the queue in order, then the latest finished. `MEDIA JOBS` has them all. A done
job's `version` is its `mv…` and its `words` say the audio's fate and the quality ("aac copied; 44.1 dB average, 43.9 dB lowest").

## Context

The item `optimise`: red when a job of an item the show plays failed (its words); green while jobs run or wait ("optimising 2 clips —
a show plays: one stream, GPU ≤ 15 %"); absent otherwise.

## Preflight

Section `optimise`: amber for each video the show plays at 4K or more (what outputs and surfaces show, through playlists, canvases
and generators' inputs, what enabled LED fixtures sample, what enabled sends tap, and the fallback of a live input the show plays)
that this node decodes on the CPU, with the fix `MEDIA OPTIMISE <media> TO hap-q`; one green row when there is none. The clips and
their path are the decode section's (`decode.cpu-4k:<media>`): the version played here is not a HAP codec, it is of the 4K class
(3840 × 2000 pixels or more: a DCI or cropped UHD frame counts), and its frames come through system memory (a clip the decoder
serves zero-copy is not one), so both sections name the same clips. An image sequence the show plays that has no rate is amber in a
row of its own, `optimise.sequence-rate:<media>`, with no fix, for only a person knows the number, unless Patterns' list stands by
the pictures: then the fix is the whole line, `MEDIA RATE <media> 50/1`. One that has a rate, is of 1920 × 1080 or more and plays from
its pictures is amber in `optimise.sequence:<media>`, where the rules would make a version: the fix is `MEDIA OPTIMISE <media>`, with no
`TO`, so that the rules keep its alpha. Where a version was made and is not what plays, the row says why and has no fix.

## Not in the catalogue

`MEDIA ESTIMATE` (estimates and the rate table) and `MEDIA VERSION` (removing a version, with the lossless rewriter) have
no row: they are next (`docs/OPTIMISE.md`). The worker is the same exe's third role, `PlayMap optimise-worker` (docs/ARCHITECTURE.md §1).
The governor reads dropped and late LED frames as it reads the outputs' drops, and "what the show plays" (preflight, the
context's red) follows generator inputs, LED fixtures, sends and live inputs' fallbacks as well as outputs and surfaces; a live
input itself is a stream, never a clip to optimise.
