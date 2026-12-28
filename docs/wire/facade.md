# wp2-facade on the wire

Sites, surveys, control points and long-throw solves (`docs/FACADE.md`). A `<projector>` is a projector's id (`pj…`) or name; a
`<control>` is a control point's id (`cp…`) or name; a `<survey>` is a survey's id (`sv…`) or name; a `<path>` is a file on the node's
machine. Grid coordinates are easting, northing, height in metres; stage coordinates are the stage's own (+X east turned by the site's
rotation, +Y up, +Z grid south).

## Verbs

| Verb | Syntax | Answers | Risk | Changes the show |
|---|---|---|---|---|
| `SITE` | `SITE` | JSON `{crs, crsName, origin:[e,n,h], rotationDeg, gridScale, mainsHz, set}` | low | no |
| `SITE ORIGIN` | `SITE ORIGIN <e> <n> <h> [CRS <code>\|LOCAL] [ROTATE <deg>]` | JSON `{origin, crs, rotationDeg, moved:[dx,dy,dz], staged, words}`. With no site set, the stage's coordinates are taken as relative to the new origin and nothing moves. With one set, the whole stage moves in one edit (surfaces' placements, where the zero of each stage drawing stands, projectors', cameras' and viewpoints' poses, pins, position priors, the calibration ledger's poses, LED fixtures placed in the world) so every grid position is kept and every pin's reprojection is unchanged; pins and priors bound to control points are re-derived in the same edit. `CRS` takes `EPSG:<code>` or `LOCAL` | review | yes |
| `SITE MAINS` | `SITE MAINS 50\|60` | JSON `{mainsHz, staged}` | low | yes |
| `SITE POINTS` | `SITE POINTS <path> [ORDER PENZD\|PNEZD\|ENH\|NEH] [CRS <code>] [UNITS m\|cm\|mm\|ft\|usft]` | JSON `{added, updated, ids:[…], skipped:[{line, why}], order, orderFrom, staged, words}`. Comma, semicolon, tab or space separated; the order from the argument, else a header ("Point, Northing, Easting, Elevation, Code"), else PENZD. A point already in the project under its name is moved (and what is bound to it follows). With no site set, the site is set at the points' centre rounded to 10 m. Off the lane; one undo step | review | yes |
| `SITE CHECK` | `SITE CHECK [<surface>\|<survey>]` | JSON `{points:[{id, name, distanceM, light, words}], fit:{shiftM, rotDeg, scalePpm}, light, words}`: each enabled point's distance to the model's surface (every visible surface by default; a survey without a mesh: its thinned cloud), green within max(2σ, 2 cm), amber within 5 cm, red beyond; the similarity that best moves the model onto the points. Off the lane | low | no |
| `SURVEY IMPORT` | `SURVEY IMPORT <path> [CRS <code>\|LOCAL] [UNITS m\|cm\|mm\|ft\|usft] [UP Z\|Y] [VOXEL <m>] [DECIMATE <triangles>\|OFF] [NAME <name>]` | accepted at once: JSON `{stage:"accepted", survey:"sv…", effect}`. A worker reads OBJ, PLY, glTF/GLB, LAS 1.0–1.4, E57, XYZ/PTS/CSV; the result lands as one edit (one UNDO takes it back): a mesh asset (`meshes/<sv>-<name>.ply`) with a surface over all of it, the survey with its provenance, and — with no site set — the site the import picked. Defaults: UP Z (glTF: Y), VOXEL 0.01, DECIMATE 400000 with a 5 mm deviation limit (the notes say when the measured deviation passes it, when the deviation was not measured to its end and is an upper bound only, and when the budget is not met). LAZ is refused with words. A glTF reads only the files in its own folder; one that requires an extension not read here is refused by name, unless the extension is of the look alone (textures, materials, lights): that and primitives that are not separate triangles are left out and said; a file that declares more than it holds, more than an import takes (10,000,000 triangles), or no survey at all is refused, but for an E57, whose stations are meshed from fewer of their points to come under it, and said, as is a station left with no mesh (docs/FACADE.md). A model's vertices that have no finite place are left out with their triangles, and said; one left with no triangle by it is refused. A failed job's words are one line of at most 400 characters and carry no folder of the node's. A failed import is shown failed with its words and its files removed. One import at a time; a stopping node starts none; refused at once, before the file is read, when a lock holds the stage (`LOCK AREA mapping`) and from a session that holds a blind draft (heavy work is never staged); the result lands on the live stage | review | yes |
| `SURVEY LIST` | `SURVEY LIST` | JSON `{surveys:[{id, name, format, state, points, triangles, mesh, path, hash, crs, cloud, voxelM, decimationErrorM, importedAt, notes}]}`. `decimationErrorM` is the most the mesh deviates by: measured, unless the notes say it was not measured to its end, when it is an upper bound only. Where they say that an E57's stations were meshed from one point in so many, it is measured from that mesh: what the points left out held, and thin parts lost with them, are not in it | low | no |
| `STAGE STILL` | `STAGE STILL FRONT\|OBLIQUE\|AUDIENCE\|ALL [FROM <viewpoint>] [CREW] [HIDDEN]` | accepted at once: JSON `{stage:"accepted", still:"st…", effect}`. A worker draws the stage by itself, 1920 × 1080, and writes one PNG file a view into `stills/` in the show's folder (`stage-<yyyyMMdd-HHmmss>-front\|oblique\|audience[-crew].png`, the machine's local time; a second set of one second is numbered; nothing is overwritten). The pictures hold the content MAP shows at that moment, a surface with none in its own colour under the pictures' own light, a screen with none in one dark blue-grey, on a floor under the stage; `CREW` leaves all content out, draws every screen blue, the projectors' lines and the floor's grid, and from the front and the side stands back far enough to hold the projectors; `HIDDEN` draws the hidden surfaces too, in the pictures alone; `FROM` (with `AUDIENCE` or `ALL`) names the viewpoint, else the project's first is taken, else the audience sits at the front. They do not show brightness, the projectors' light and blend, or shadows (docs/MAPPING.md). The end is one row in the journal and `stage.stills`: the files, which side is the front, whose eye the audience's is, the floor where it is far over 0, and what is missing or left out by name (a model too large to load while a picture leaves the node is left out). A set that ends failed leaves no file. The project does not move: no undo step | review | no, but it writes files, so it is journalled and refused while armed |
| `PROJECTOR PRIOR` | `PROJECTOR PRIOR <projector> THROW <ratio> [±<pct>]`, `… AT <control> [±<m>]`, `… AT <x> <y> <z> [±<m>]`, `… CLEAR` | JSON `{priors:{throw, throwSigmaPct, position, controlId, positionSigmaM}, staged, words}`. Defaults ±2 % and ±5 cm. A throw keeps the position and a position keeps the throw | review | yes |
| `PROJECTOR SOLVE` | unchanged grammar | adds `uncertainty:{wallPx, proudPx, focalPct, axisM, lateralM, condition, weak}` (with the priors' information), `locked:["focal"]` when the zoom was locked from the lens (the projector's `focalLock` is then `lens`: asked again at the next solve without a LOCK word), and `priorsUsed:["throw","position"]` (the priors that shaped the solve: under an operator's `LOCK FOCAL` the lens prior has nothing to weigh and is not named). A LOCK word makes the locks the operator's (`focalLock` `operator`), never asked again, wherever the focal sits. Solved and scored off the control lane from the projector as the session's store held it, its result landed in one edit; refused when a bound pin is not at its control point, with the `SET <pin> world …` line that puts it there, and when the projector changed while it was solved ("PROJECTOR SOLVE … again") | review | yes |

`CALIBRATION RESOLVE` (docs/wire/resolve.md) solves with the same priors: from pins as `PROJECTOR SOLVE` does with no LOCK word
(the zoom locked from the lens when the pins cannot carry it, the locks it answers kept with the result; a bound pin away from its
point refused with the `SET` line), and from a camera with a position prior as rows beside the dots (the optics are held). Each
row of its reply carries `priorsUsed` and `locked`.

**Show Mode, blind edit, the group.** `SITE`, `SITE CHECK` and `SURVEY LIST` are queries; `SITE ORIGIN`, `SITE MAINS`, `SITE POINTS`,
`PROJECTOR PRIOR` and a generic edit of a `cp…` or `sv…` are mapping (refused while armed for a person, proposed by an assistant);
`SURVEY IMPORT` and `STAGE STILL` are heavy work (refused while armed but for the node itself). From the session that holds the blind draft the mapping
lines run into the draft: `staged` is true and the words begin "staged in the blind draft:", while STATE, `PROJECT GET` and the air
keep the live site until `BLIND COMMIT` lands it; that session's `SITE` and `SITE CHECK` read the draft (the words of a draft's check
begin "in the blind draft:", and the `site` context item and preflight never take it). A sync group shares none of them: each node
keeps its own site.

`SITE GUIDE` and the `STACK` verbs are in `docs/wire/stacks.md`.

**Refusals** leave the project unchanged: a value that would change nothing ("the site is at … already", "the mains are 50 Hz already", "all
14 points are in the project as they are", "P1's priors are that already"); a coordinate system that is neither `EPSG:<code>` nor `LOCAL`; a
file in another EPSG system than the site's ("reproject it in your survey software"); a file wider than 2 km ("split the site"); a control
file naming a point twice (both lines named); no project folder ("PROJECT SAVE it first"); a survey import from a session holding a blind
draft, or under a lock that holds the stage (the lock's words); a second import while one runs; a file in another EPSG system than the
site's, or 2 km or more from its origin; SITE ORIGIN from one EPSG system to another; a pin bound to a control point that is not there or
not at it; a bound control point moved by SET. `STAGE STILL` refuses a word that is not its own or is said twice, `FROM` without the
audience's view, a session holding a blind draft, a project with no folder, a node with no renderer, an unknown viewpoint, a stage with
nothing to draw (`HIDDEN` named when only hidden surfaces are there), a second set while one is made, and any set while the show's disk has
not answered an earlier one. What a disk or the renderer has to be asked for is said by the set's end and not by the reply: it ends failed
when `stills/` holds 300 files (halves a stopped node left are not counted, and go after an hour), when the disk takes no file or does not
answer within 5 s, when the disk of the runtime folder has no room for the pictures' ring, when no model loads, and when the show arms,
another project is opened, the show is saved into another folder or the node stops. Its words name no folder of the machine. A model gets
the files' names, never a picture. A stage drawing (`.mvr`) is not a survey: `DRAWING READ` reads it (docs/wire/drawing.md). A survey's file
that is not there, is empty or is no file is told by the import's worker, after "accepted", in the survey's row and the journal: the lane
asks the disk nothing.

**Generic edits.** `ADD controlpoint <json>`, `SET <cp…> enabled false` (takes a point out of SITE CHECK and preflight), `SET <pin> controlId
"<cp…>"` (the control point must exist), `REMOVE`. `ADD survey` is refused: SURVEY IMPORT makes them.

## STATE

`stage` (after today's keys):

```json
"site": null | {"crs": "EPSG:25832", "name": "ETRS89 / UTM zone 32N", "origin": [512340, 5401230, 120], "rotationDeg": 0, "gridScale": 1,
         "mainsHz": 50, "next": {"step": "pins", "state": "waiting", "words": "…", "line": "ADD pin …"} | null},
"controls": 14,
"surveys": [{"id": "sv…", "name": "North front", "format": "ply", "state": "importing 42 %|ready|failed: …", "points": 1002001,
             "triangles": 2000000, "mesh": "ms…"|null}],
"stacks": [ … ]   (docs/wire/stacks.md),
"stills": {"id": "st1", "state": "making|done|failed", "words": "3 pictures in stills/: …", "files": ["stills/stage-20270114-153012-front.png", …]},
"unloaded": [{"mesh": "ms…", "name": "Statue", "words": "Statue's file statue.obj is missing"}]
```

`name` is the system's name as EPSG gives it ("ETRS89 / UTM zone 32N"; "" for LOCAL or a system PlayMap does not know); `next` is
the facade guide's next step (docs/wire/stacks.md). `unloaded` is each mesh this node could not load, and why, the file by its name
without its folder: its surfaces are not drawn, and preflight's `surfaces` rows are red. A file put back is read when the show is
opened again. `stills` is the set of pictures being made or the last one, absent before the first; `files` is empty but in a set that
is done.

`stage.projectors[]` (before the wall's keys): `"uncertainty": null | {"wallPx": 0.78, "axisM": 0.02, "focalPct": 0, "weak": ""}` (the
calibration score's, which is the solve's: the pins' information with the projector's priors, a locked zoom held),
`"priors": "TR 3.02 ±2 % · at CP7 ±5 cm" | ""`, `"stack": "sk…" | null`.

The project file's projector carries `"focalLock": "operator" | "lens"` beside its `locks`: who put the focal lock there (a file
without it holds the lock as the operator's); a `SET` of a projector's `locks` makes it the operator's, and the calibration ledger
puts it back with a result.

## Context

`site` (when a site is set, a survey is georeferenced or there are control points): amber when a georeferenced survey has no site,
the light of the last SITE CHECK while the project has not changed since, grey (unknown) once it has. `survey:<id>`: amber while importing, red when failed.

## Preflight

Section `site`: the model measured against the enabled control points now. Green within tolerance (or no control points, or no model
yet, each said); red or amber with the worst point; the fix is `SET <cp…> enabled false` when one point alone disagrees, else
`SITE CHECK`.
