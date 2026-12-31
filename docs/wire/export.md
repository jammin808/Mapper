# Exports on the wire

One output as a video file, or every output's for every run of a playlist, made in the background by a process of its own (`docs/EXPORT.md`). A *run* is what one GO plays until the
playlist next waits.

## Verbs

| Verb | Syntax | Answers | Risk | Changes the show |
|---|---|---|---|---|
| `EXPORT CHECK` | `EXPORT CHECK [<playlist>]` | JSON (below): the playlist's runs, or the outputs as they stand, and what each output's file holds with a difference or leaves out. Read from the published show off the control lane | low | no |
| `EXPORT OUTPUT` | `EXPORT OUTPUT <output> [PLAYLIST <playlist> [FROM <item>]] [SECONDS <n>] [TO hap-q\|av1]` | accepted at once: JSON `{stage:"accepted", job, frames, without, sound}`; `sound` is whether anything of the run sounds, and the job's first file carries it. The show as it is now is frozen, its job joins the queue, and STATE's `export` says how it goes. `FROM` is the item the GO is for, the playlist's first when not said. `TO` is the kind of file, `hap-q` (`.mov`) when not said, `av1` (`.mp4`) the other | review | yes |
| `EXPORT SHOW` | `EXPORT SHOW <playlist> [UNTIL-TOLD <seconds>] [TO av1\|hap-q]` | the show's backup files, one job: every output that is on, for every run of the playlist, in one folder with its `set.json` and `READ ME FIRST.txt`. Accepted at once: JSON `{stage:"accepted", job, runs, outputs, files, frames, seconds, without, sound}`; `without` names the outputs that have no file, each with why. `TO` is `av1` when not said. `UNTIL-TOLD` is how long an item is that plays until told while something moves, 120 when not said | review | yes |
| `EXPORT JOBS` | `EXPORT JOBS` | JSON as STATE's `export` | low | no |
| `EXPORT CANCEL` | `EXPORT CANCEL [<job>\|ALL]` | stops a job, or every one when none is named, and lets a failed one go; done once nothing of the file is left | low | yes |

An output, a playlist and an item are named by id or by name. `SECONDS` is 0.001 to 86400, and is for what plays until told: a run that ends
on such an item, where it counts from the instant that item is alone on the picture, or an output as it stands (60 when not said). An
output as it stands runs no playlist: one it shows is named with `PLAYLIST`.

**Show Mode, blind edit, the group.** `EXPORT OUTPUT` and `EXPORT SHOW` are heavy work: refused while armed but for the node itself, never staged in a blind draft,
and refused to the session that holds one. A job that runs as the show arms ends there and is first in the queue again; one of many runs keeps those that are made.
`EXPORT CANCEL` is a performance line: it runs while armed. `CHECK` and `JOBS` are queries. A sync group shares none of them.

**Refusals.** An unknown output, playlist or item; an output that is off, shows nothing, shows only what is left out, or does not show the
playlist (its name, then why); a show that was never saved ("save the show first: its files go to the exports folder beside it"); a run
that plays until told and moves, without `SECONDS`; `SECONDS` for a run that ends by itself; `TO` anything but `hap-q` and `av1` ("h264 files are not
made on this node: TO hap-q or TO av1"); `TO av1` on a node whose FFmpeg has no `libsvtav1` ("this node's FFmpeg has no libsvtav1, which makes AV1 files:
HAP Q needs none"), no AAC encoder or no AV1 decoder of its own, for an output with an odd side ("Narrow: AV1 needs even sides, and this picture is 1919 × 1080: make
it as HAP Q") or larger than 16384 × 8704, or for a show above 240 frames a second; a fifty-first export while fifty are open.

`EXPORT SHOW` is refused in the same words for the same things, with every output that the kind has no file of named in one answer; and when no output has a
file of the playlist, each with why; and while the same line of this show is open, whatever was edited since ("the backup files of Main are being made: 4500 of 90000 frames. EXPORT CANCEL ex5c0e91ab first, to make them of the show as
it is now"). It ends as failed, with the set before it as it was, for: a file of the library that is not there ("Opening.mov is not on this machine, or
could not be read", before anything is drawn); one that was written while the set was made ("Opening.mov was changed while its files were made"); a full disk; a place
that is refused ("its finished folder could not be moved into the show's exports folder: something has it open. The set before it is as it was"); and anything nobody foresaw, with that said and the
fault in the node's log, after which the queue goes on.

## EXPORT CHECK's answer

```json
{"playlist": "pl_main"|null, "rate": "25",
 "runs": [{"from": "it_open", "items": ["it_open", "it_logo"], "seconds": 15|null, "frames": 375|null,
           "ends": "holds|black|loops|told", "lead": 5, "sound": true, "words": "holds Logo's last picture", "without": [{"id": "op_right", "words": "…"}]}],
 "outputs": [{"id": "op_left", "name": "Stage left", "refused": "",
              "notes": [{"id": "clip", "name": "Opening.mov", "out": false, "words": "Opening.mov starts its clock with the run…", "runs": ["it_open"]}],
              "formats": [{"id": "av1", "refused": "AV1 needs even sides…"}]}],
 "notInFiles": ["the grand master on sound: a file has each item at its own volume"],
 "formats": [{"id": "hap-q", "refused": ""}, {"id": "av1", "refused": ""}],
 "set": {"line": "EXPORT SHOW pl_main", "refused": "", "runs": 2, "outputs": 3, "files": 6, "seconds": 75, "untilTold": 120,
         "without": [{"id": "op_cam", "name": "Camera wall", "out": true, "words": "all it shows is left out: Camera 1 is live", "runs": []}],
         "formats": [{"id": "hap-q", "refused": ""}, {"id": "av1", "refused": "Narrow: AV1 needs even sides…"}],
         "cues": [{"run": 1, "from": "it_open", "seconds": 15, "waits": false, "lead": 15, "outputs": ["op_left", "op_right", "op_side"], "sound": "op_left"}]}}
```

A run's name is its first item, `from`, which `EXPORT OUTPUT … FROM` takes. A GO starts its own playlist alone, so another of its sync group
is not in the run. `seconds` and `frames` are null where the run needs `SECONDS`. `sound` is whether anything of the run sounds. `lead` is there with `"ends": "told"`: the seconds before the last item is alone on the
picture, to which `SECONDS` are added. With no playlist there is one run without `from`, `items` and `without`: every output as it stands.

`refused` is why an output has no file at all, `""` when it has one; a run's `without` names an output that has none in that run
alone. A note is something its file leaves out (`out`) or holds with a difference; `runs` are the runs it is of, by their `from`,
and is empty where there is no playlist. What is held as the air shows it has no note. The answer's `formats` are the kinds `TO` takes, each with why this node
cannot make it, `""` when it can; an output's own `formats` are those its size or the show's rate has no file of, each with why. `notInFiles` is what no file of the show holds, what
a person has over the show now with it.

`set` is there with a playlist: what `line`, `EXPORT SHOW` as it stands, would make. `refused` is why it makes nothing. `without` is what has no file (`out`) or is in its files with
a difference, `runs` the numbers of the runs it is of, empty when it is of the whole set. Its `formats` say why a kind cannot be made of these outputs or on this node.
`cues` are the runs that have a file, by number: `outputs` those with one, `sound` the output whose file has the sound, `""` when nothing of the run sounds. Where `waits` is true the length is
`lead` and `UNTIL-TOLD`'s seconds after it, 120 of them in `seconds`; everywhere else no `UNTIL-TOLD` changes it.

## STATE

`export`, on a node that makes files:

```json
"export": {"state": "idle|waits|drawing|held", "words": "…", "job": "ex5c0e91ab", "name": "Stage left, Main from Opening",
           "frames": 4500, "of": 90000, "fps": 50, "leftS": 1710|null,
           "jobs": [{"id": "ex5c0e91ab", "name": "…", "line": "EXPORT OUTPUT op_left PLAYLIST pl_main FROM it_open",
                     "state": "queued|drawing|held|done|failed|cancelled", "words": "…", "frames": 4500, "of": 90000, "fps": 50,
                     "leftS": 1710|null, "file": "exports/….mov", "note": "…", "files": 1, "made": 0, "said": []}],
           "sets": [{"folder": "exports/Tour-Main-20261230-140205", "playlist": "pl_main", "name": "Main",
                     "state": "current|stale|missing|changed|unknown|unreadable", "words": "stale: the calibration changed since it was made",
                     "made": 1798639325000, "files": 12, "outputs": 3, "line": "EXPORT SHOW pl_main"}]}
```

`state` is that of the job being made, `waits` when jobs are queued and none is being made, `idle` when none is asked for; `words` say why
one waits ("waits: Main plays. Stop it, or export after the show"). `jobs` are the one being made, those that wait in their order, then the
latest 12 that ended. `line` asks for the same file again. `file` is its place in the show's folder once it is whole, never a path of the
machine; `note` is where the file is soft, and what of its sound is not heard, is silent in a hole or ends early. `fps` and `leftS` are the worker's own measured speed.

A job of `EXPORT SHOW` counts `frames`, `of` and `leftS` over the whole of it; `files` is how many it makes and `made` how many are whole, `words` say which run it is at
("run 2 of 6: 00:12 of 01:00"), and `said` has a line for each file that something is said of, by its name, twelve at most. `file` is then its folder.

`sets` are the backup files beside the show, the last of each playlist. `state` is `current` only when every file is there and the show is the one it was made of; `unknown` when a file was
written since anybody read it, one of the set's own or of the library's, or is not on this machine, and after an edit made while armed; `unreadable` for a `set.json` that is not one, or is one no more. `made` is in Unix milliseconds. An
edit of the show is judged once no other has come for 1.5 seconds, and at least every 15; while the show is armed none is, but for somebody who looks: a set that was `current` is `unknown` from the edit until the show is disarmed. The files are
looked at when the show is opened, when a set lands, on a preflight, and once a minute while the show is not armed. `words` of a `current` set name what was only renamed since. The sets are those of the open show's file, by its id and its name.

`tests/fixtures/state/export.json` is the block, with its cards beside it.

## Context, preflight, journal

- **Context:** one item, kind `export`: green with the job and its words while one is open, red for the latest failure until its line is made or it is let go; with neither, amber for a set that is not `current`, with its words.
- **Preflight:** an amber row for each such failure (`export.failed:<job>`); its fix is the line again. A row for each set (`export.set:<folder>`): green when it is `current`, else amber with its state and
  words, its fix the line that makes it again; never red. A green one says that it goes by the files' sizes and times. `QUICK` reads names, sizes and times; `FULL` has every file read that is not known, off every lane, and says when that is not through.
- **Journal:** the lines as sent, and held, goes on, ended by arming, done and failed, each with its reason; of a set also each file that something is said of.

## READ ME FIRST.txt

Beside `set.json`, UTF-8 with its mark, each line ended by CR LF: for a person, never read back. What is in it is in `docs/EXPORT.md`. A set without one is still a set.

## set.json

`{version: 1, playMap, renderer, folder, show, showFile, showName, playlist, playlistName, madeUnixMs, rate, format, untilToldSeconds, runs: [{number, from, name, seconds, frames, ends, words}], skipped: [{number, from, name}],
files: [{name, output, outputName, run, frames, sound, size, sha256, note}], without: [{output, outputName, words, out, runs}], notInFiles: ["…"], inputs: [{id, name, sha256}],
stamp: {media, calibration, show}}`. `showFile` is what the show's file was called, by its bare name; a list without one is of whichever file with that id is open. `skipped` are the runs that no output has a file of. `inputs` are the library's files, meshes and maps it was drawn from, an item that a version plays for twice, `<id>` its source and `<id> version` the version; `sha256` empty for a mesh or a map that was not there. A
name in `files` is a bare name: one with a folder in it makes the whole list unreadable. No place on a machine is in it.
