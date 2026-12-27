# Stage drawings on the wire

A stage drawing (MVR) read as a proposal and taken in by its mark (`docs/DRAWING.md`). A `<path>` is a file on the node's machine; a
`<mark>` is the eight hexadecimal digits the proposal is named by, from the file's SHA-256, so a line can only mean the drawing that was
read. Lengths are metres on the stage's axes.

## Verbs

| Verb | Syntax | Answers | Risk | Changes the show |
|---|---|---|---|---|
| `DRAWING READ` | `DRAWING READ <path>` | accepted at once: JSON `{stage:"accepted", file, effect}`. A worker below the lane's priority looks for the file, hashes it, reads its scene and measures each shape; the proposal lands in `STATE.stage.drawing`, in the place of the one before once the file is open. The project is not touched | review | yes |
| `DRAWING LIST` | `DRAWING LIST [LAYER <n>] [FROM <row>]` | JSON `{mark, file, words, total, layers:[…], rows:[…], gone?, next?}`, in STATE's shape: after the last of the `total` rows comes `gone`, what is on the stage from this drawing and has no row in it now (`gone`, or `changed` for a piece the drawing still has with nothing to take in), at most 100 of both on a page. `next` is the number to ask `FROM` for more, what is gone counted on from the rows; it is there while any row, gone surface or layer is left. `layers` are those of the page's own hundred numbers, or the one named by `LAYER` | low | no |
| `DRAWING ACCEPT` | `DRAWING ACCEPT <mark> ALL`, `… SCREENS`, `… LAYER <n>`, `… ROWS <row>…` | accepted at once: JSON `{stage:"accepted", file, surfaces, effect}`. A worker makes a mesh of each piece (`meshes/<mark>-<row>-<name>.ply`, a layer's `meshes/<mark>-layer-<first row>-<name>.ply`); the lane adds a mesh and a surface each as one edit, which one UNDO takes back. `ALL` is every new screen, every new layer as one surface, and each new object of a layer that is here by itself; `ROWS` each named row as its own. At most 200 surfaces | review | yes |
| `DRAWING DISCARD` | `DRAWING DISCARD` | drops the proposal, or stops the read or the taking in that runs, which then leaves nothing | low | yes |

**What ACCEPT never does.** It adds. A piece that is on the stage, by itself or in a layer taken as one, is refused by a row's or a layer's name
and left out of `ALL`, wherever the drawing has it now. A move that a later drawing asks for is a line on the row (`SET sf… transform.position {…}`), sent by whoever wants it.
The surfaces come in hidden when the stage shows any surface, and the words name the line that shows them.

**Show Mode, blind edit, the group.** `DRAWING LIST` is a query. `DRAWING READ` and `DRAWING ACCEPT` are heavy work: refused while armed but
for the node itself, never staged in a blind draft, and one that runs as the show arms stops there ("stopped: the show armed"), with what it
wrote removed. `DRAWING DISCARD` is a performance line: it runs while armed, and an unpaired client's is refused. A sync group shares none of
them.

**Refusals** leave the project unchanged: the node stopping; a session that holds a blind draft; the show armed; a file that is no `.mvr` by
its name; no project folder ("PROJECT SAVE it first"); a lock that holds the stage (the lock's words); a second read or taking in while one
runs. ACCEPT besides: no proposal; another proposal's mark ("the proposal is now 5c0e91ab"); nothing new; a row or a layer that is not
there, is not new or is named twice; more than 200 surfaces. While it runs, and before the edit: the drawing's file changed since it was
read; another project, folder or site by then; the piece already on the stage by then. Its state is then `ready` again, its words begin
"nothing was taken in:", and the proposal is as it was. A file that is not there, is empty or is no file is told by the worker, after
"accepted", in STATE's words and a journal row (the file named, never its folder): the lane asks the disk nothing, so that a share which
does not answer holds no other line. A proposal that was held stays through that: while the file is looked for it is still what STATE and
`DRAWING LIST` have, by its own mark and file, STATE's `state` is `reading` and its `words` begin "looking for hall.mvr", and ACCEPT is
refused, since a read runs. If the file cannot be opened, or the read ends before it is, the state is `ready` again, the words begin
"hall.mvr was not read:" with the reason, and the mark can be taken from. A `DRAWING DISCARD` meanwhile stops the read and leaves the
proposal. A read that waits in the system ends only when that answers: until then the `state` is still `reading`, the `words` begin
"stopping the read of hall.mvr", and ACCEPT, READ and a second DISCARD are refused with "the read of hall.mvr was stopped and has not ended
yet". The DISCARD after that drops the proposal. Once the file is open the proposal gives way to it, whether it turns out to be a drawing
or not.

`MEDIA IMPORT` of an `.mvr` and `LED IMPORT` of one, whatever its `AS` says, are refused before a byte is read, with the verb that reads the
stage in it and the file by its name alone. A path quoted with a single
backslash is refused as every path verb's is (`docs/WIRE.md`).

## STATE

`stage.drawing`, after `stacks` and before `unloaded`, is written only while a drawing is being read, is read, or was refused; a node that
reads none says nothing of it.

```json
"drawing": {"mark": "5c0e91ab"|null, "file": "venue.mvr", "state": "reading|ready|accepting|refused", "progress": 0.42, "words": "…",
            "counts": {"screens": 1, "pieces": 5, "projectors": 1, "new": 2, "here": 0, "differ": 2, "gone": 1, "notOffered": 1},
            "layers": [{"id": "layer 1", "number": 1, "name": "Set", "pieces": 2, "triangles": 24, "size": [10, 5, 3.6]|null, "state": "…",
                        "here": "sf…"|null, "words": "…", "take": "1"|null, "to": "{…}"|null, "line": "SET …"|null, "note": "…"|null}],
            "rows": [{"id": "row 1", "row": 1|null, "what": "screen|object|projector|surface", "name": "LED", "layer": 2|null, "group": "…"|null,
                      "size": [4, 2, 0.1]|null, "triangles": 12, "source": "…"|null, "state": "…", "here": "sf…"|null, "words": "…",
                      "take": "1"|null, "to": "{…}"|null, "line": "SET …"|null, "note": "…"|null}],
            "more": 3}
```

`words` begin with how the last taking in ended, for as long as the first surface it added is on the stage (an UNDO takes both away), or with
the file a read looks for or did not find, or with the work a DISCARD is stopping, and go on with what there is. `counts` is empty until
the drawing is read. `layers` and `rows` hold 64 at most, the rows the screens and projectors first, then what differs from the stage, what
is gone from the drawing and what is not offered; `more` counts the rows that are not shown, which `DRAWING LIST` has.
A row's or a layer's `state` is `new`, `here`, `changed`, `moved`, `byHand`, `copied`, `inLayer` (a row
that is here in a layer taken as one), `place` (a projector), `gone` (a surface no longer in the drawing; one that is still in it with no
shape, or as a truss, a fixture and the like, is `changed`, counted in `differ`) or `notOffered`. `take` is what ACCEPT takes it by, null
where ACCEPT would refuse it; `to` the place this drawing has for a surface it moved, as JSON text, and `line` the whole line; `note` why
there is neither, so each layer and row has exactly one of `take`, `line` and `note`, and one card that offers only what the node would do.
`file` is the file's name alone: no folder of the machine is in STATE, in a reply or in a row of the journal that these verbs write. (The
journal's row of the line as it was sent holds the path as typed, as `SURVEY IMPORT`'s does.)

Names in a drawing are its author's words. They are shown on one line of at most 80 characters, without control or format characters, and
reach an assistant as STATE's data only.

`tests/fixtures/state/drawing.json` is the block from a real read, with its cards beside it.

## The project file

A surface taken in carries `"drawing": {"uuid", "file", "triangles", "size", "areaM2", "middle", "drawn", "placed", "pieces"}`: the piece
it came from, what it measured, where the drawing had it, where that put it here, and for a layer taken as one the identifiers of the pieces
that went into it (about 40 bytes each). `DRAWING ACCEPT` writes it once; `SITE ORIGIN` moves `placed` with the stage. A record that is not
whole (no piece, no file, no `placed`, or a number that is none) is no record: a project that holds one opens
with `null` in its place, and the surface is then one that came from no drawing. A `SET` or `ADD` that would leave one is refused with the
reason; `SET <surface> drawing null` takes a record away. A surface that came from no drawing carries `null`, and a project
from before reads as it did.

`stage.drawings` holds where the zero of each drawing something was taken in from stands: `[{"file", "zero", "uuids", "files"}]`, `zero` as a
transform on the stage, `uuids` what the drawing is known by, its layers', its taken pieces' and the largest piece's of a layer taken whole,
and the other pieces' where no layer has one (64 at most, and none that is nil or malformed), `files` the other names its files had, of those that something on the stage came from
(64 at most, the newest last), and the one last taken from at the end, 32 at most. `DRAWING ACCEPT` writes it in the
edit that adds the surfaces, and `SITE ORIGIN` moves `zero`. The key is absent when there is none, so a project without a drawing is saved
as before; a record that is not whole is none, whatever stands in its place.

## Context, preflight, hello

None of its own: a proposal holds no show resource and is not in the project. The four verbs are in the context's command list as every
verb is.
