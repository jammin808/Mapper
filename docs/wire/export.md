# Exports on the wire

One output as a video file, made in the background by a process of its own (`docs/EXPORT.md`). A *run* is what one GO plays until the
playlist next waits.

## Verbs

| Verb | Syntax | Answers | Risk | Changes the show |
|---|---|---|---|---|
| `EXPORT CHECK` | `EXPORT CHECK [<playlist>]` | JSON (below): the playlist's runs, or the outputs as they stand, and what each output's file holds with a difference or leaves out. Read from the published show off the control lane | low | no |
| `EXPORT OUTPUT` | `EXPORT OUTPUT <output> [PLAYLIST <playlist> [FROM <item>]] [SECONDS <n>] [TO hap-q\|av1]` | accepted at once: JSON `{stage:"accepted", job, frames, without, sound}`; `sound` is whether anything of the run sounds, and the job's first file carries it. The show as it is now is frozen, its job joins the queue, and STATE's `export` says how it goes. `FROM` is the item the GO is for, the playlist's first when not said. `TO` is the kind of file, `hap-q` (`.mov`) when not said, `av1` (`.mp4`) the other | review | yes |
| `EXPORT JOBS` | `EXPORT JOBS` | JSON as STATE's `export` | low | no |
| `EXPORT CANCEL` | `EXPORT CANCEL [<job>\|ALL]` | stops a job, or every one when none is named, and lets a failed one go; done once nothing of the file is left | low | yes |

An output, a playlist and an item are named by id or by name. `SECONDS` is 0.001 to 86400, and is for what plays until told: a run that ends
on such an item, where it counts from the instant that item is alone on the picture, or an output as it stands (60 when not said). An
output as it stands runs no playlist: one it shows is named with `PLAYLIST`.

**Show Mode, blind edit, the group.** `EXPORT OUTPUT` is heavy work: refused while armed but for the node itself, never staged in a blind draft,
and refused to the session that holds one. A job that runs as the show arms ends there and is first in the queue again.
`EXPORT CANCEL` is a performance line: it runs while armed. `CHECK` and `JOBS` are queries. A sync group shares none of them.

**Refusals.** An unknown output, playlist or item; an output that is off, shows nothing, shows only what is left out, or does not show the
playlist (its name, then why); a show that was never saved ("save the show first: its files go to the exports folder beside it"); a run
that plays until told and moves, without `SECONDS`; `SECONDS` for a run that ends by itself; `TO` anything but `hap-q` and `av1` ("h264 files are not
made on this node: TO hap-q or TO av1"); `TO av1` on a node whose FFmpeg has no `libsvtav1` ("this node's FFmpeg has no libsvtav1, which makes AV1 files:
HAP Q needs none"), no AAC encoder or no AV1 decoder of its own, for an output with an odd side ("Narrow: AV1 needs even sides, and this picture is 1919 × 1080: make
it as HAP Q") or larger than 16384 × 8704, or for a show above 240 frames a second; a fifty-first export while fifty are open.

## EXPORT CHECK's answer

```json
{"playlist": "pl_main"|null, "rate": "25",
 "runs": [{"from": "it_open", "items": ["it_open", "it_logo"], "seconds": 15|null, "frames": 375|null,
           "ends": "holds|black|loops|told", "lead": 5, "sound": true, "words": "holds Logo's last picture", "without": [{"id": "op_right", "words": "…"}]}],
 "outputs": [{"id": "op_left", "name": "Stage left", "refused": "",
              "notes": [{"id": "clip", "name": "Opening.mov", "out": false, "words": "Opening.mov starts its clock with the run…", "runs": ["it_open"]}],
              "formats": [{"id": "av1", "refused": "AV1 needs even sides…"}]}],
 "notInFiles": ["the grand master on sound: a file has each item at its own volume"],
 "formats": [{"id": "hap-q", "refused": ""}, {"id": "av1", "refused": ""}]}
```

A run's name is its first item, `from`, which `EXPORT OUTPUT … FROM` takes. A GO starts its own playlist alone, so another of its sync group
is not in the run. `seconds` and `frames` are null where the run needs `SECONDS`. `sound` is whether anything of the run sounds. `lead` is there with `"ends": "told"`: the seconds before the last item is alone on the
picture, to which `SECONDS` are added. With no playlist there is one run without `from`, `items` and `without`: every output as it stands.

`refused` is why an output has no file at all, `""` when it has one; a run's `without` names an output that has none in that run
alone. A note is something its file leaves out (`out`) or holds with a difference; `runs` are the runs it is of, by their `from`,
and is empty where there is no playlist. What is held as the air shows it has no note. The answer's `formats` are the kinds `TO` takes, each with why this node
cannot make it, `""` when it can; an output's own `formats` are those its size or the show's rate has no file of, each with why. `notInFiles` is what no file of the show holds, what
a person has over the show now with it.

## STATE

`export`, on a node that makes files:

```json
"export": {"state": "idle|waits|drawing|held", "words": "…", "job": "ex5c0e91ab", "name": "Stage left, Main from Opening",
           "frames": 4500, "of": 90000, "fps": 50, "leftS": 1710|null,
           "jobs": [{"id": "ex5c0e91ab", "name": "…", "line": "EXPORT OUTPUT op_left PLAYLIST pl_main FROM it_open",
                     "state": "queued|drawing|held|done|failed|cancelled", "words": "…", "frames": 4500, "of": 90000, "fps": 50,
                     "leftS": 1710|null, "file": "exports/….mov", "note": "…"}]}
```

`state` is that of the job being made, `waits` when jobs are queued and none is being made, `idle` when none is asked for; `words` say why
one waits ("waits: Main plays. Stop it, or export after the show"). `jobs` are the one being made, those that wait in their order, then the
latest 12 that ended. `line` asks for the same file again. `file` is its place in the show's folder once it is whole, never a path of the
machine; `note` is where the file is soft, and what of its sound is not beside its picture or ends early. `fps` and `leftS` are the worker's own measured speed.

`tests/fixtures/state/export.json` is the block, with its cards beside it.

## Context, preflight, journal

- **Context:** one item, kind `export`: green with the job and its words while one is open, red for the latest failure until its line is made or it is let go.
- **Preflight:** an amber row for each such failure; its fix is the line again.
- **Journal:** the lines as sent, and held, goes on, ended by arming, done and failed, each with its reason.
