# A stage taken in from a drawing

A lighting or stage designer's program can write its drawing as an MVR file: a zip that holds a scene (`GeneralSceneDescription.xml`) and
the shapes it names. PlayMap reads one as a **proposal**: the screens, the objects and the projectors' places it holds. A person then takes
in what they want of it. Reading changes nothing in the project, and taking in only ever adds: nothing that is on the stage is moved,
reshaped, shown, hidden or deleted by a drawing. The wire is in `docs/wire/drawing.md`.

## The workflow

1. **PROJECT SAVE** first: the meshes are written beside the project.
2. In MAP, the Surfaces group's add menu, **From a stage drawing (MVR)…**; or type `DRAWING READ <path>`. The file is read on its own
   thread below the control lane's priority, and `STATE.stage.drawing` and its card follow it.
3. The cards show the drawing, its layers and its rows. A row is a screen, an object or a projector, with its size in metres. Screens come
   first, then each layer's objects with the largest first, so the walls stand at the top of a drawing that names nothing. STATE carries up
   to 64 rows (the screens and projectors, then what differs from the stage); `DRAWING LIST` has all of them, 100 at a time,
   and every layer and every surface the drawing no longer has.
4. Take in what is wanted, by the card's press or the line: everything new, the screens, one layer as one surface, or rows by their number.
   Everything new is each new screen, each new layer as one surface, and each object drawn since into a layer that is here, by itself. A
   layer that cannot be one surface is left out and named, and its objects are taken by rows.
   A line makes at most 200 surfaces, as one edit that one UNDO takes back. (The mesh files stay on disk after an UNDO, as a survey's do.)
   Measured on a build machine: 200 boxes of a drawing of 2,000 in a quarter of a second, the control lane held twice, for 2.3 ms at most.
   A drawing of 10,000 rows, the most there may be, is told anew after an edit of the stage while the lane is held. In a Debug build on the
   build machine, with other work on it, that took 1 to 2 ms where the rows were projectors, 3 to 4 ms where they were objects, and 5 ms
   where all but two of them had gone into a layer that is here, 13 to 17 ms the first time after that. A collection of the runtime that
   falls into it comes on top: with a drawing of that size just read, up to 140 ms were seen.
5. Give the new surfaces their content, then show them.

`DRAWING DISCARD` drops the proposal, or stops the read or the taking in that runs. A new read takes the proposal's place once its file is
open: a path typed wrong is said, and the proposal stays and can still be taken from. The proposal is held in memory only: a restart, or
another project, drops it, and what was taken in stays.

## Why pieces can come in hidden

A surface with no content is drawn black. On a stage where a surface is visible, a new wall could stand in front of a picture that is on
the air, so the pieces come in hidden and the words say so, with the line that shows the first (`SURFACE SHOW sf… ON`, which is also the
outliner's eye). On a stage where nothing is visible they come in visible. The box a stage's cameras are framed by, a camera's rays and
the facade guide pass over hidden surfaces until they are shown.

## Where things stand

The drawing's zero is the stage's zero. An MVR file is in millimetres with z up; the stage is in metres with y up, so the drawing's x is
the stage's x, its z is the stage's y, and its y, which goes away from the audience, is the stage's −z. A glTF shape in the archive is
metres and y up, as glTF says, and a 3DS shape is the drawing's own millimetres and axes, as MVR says.

Every turn, stretch, mirror and lean of the drawing goes into the mesh itself, in double precision, and the mesh is kept about the middle
of its box. So a surface taken in has no turn of its own and scale 1, and its position is where the middle of the piece stands: its size on
its card is what a tape measure should read. A stage that has a site takes a drawing as it takes everything else, in the stage's own axes;
`SITE ORIGIN` moves the pieces with the rest of the stage, and a later drawing knows it did.

**The project remembers where the drawing's zero stands.** While pieces of a drawing are on the stage they say it. For when the last of them
is deleted, the project keeps a record of each drawing something was taken in from: its file's name, where its zero stands, and what it is
known by, the identifiers of its layers and of the pieces that were taken in, whatever its file is called. A layer taken whole is known by the
largest piece in it too, and of the 64 identifiers a record has room for, half are kept for pieces. A layer whose identifier is missing, nil
or malformed is not among them: another drawing can say the same. A drawing none of whose layers has one is known by the other pieces it
holds besides, as many as make 64 in all. `SITE ORIGIN` moves the zero with everything else, so what is taken in next
stands where the others would have stood. One UNDO takes the record back with the pieces. The project keeps the 32 drawings last taken from.

A project of an earlier build has no such record until something is taken in with this one. Where such a project has a site, and holds
nothing of the drawing but something of a taking in that no record speaks for, its proposal and the words that end a taking in say that the
zero is put at the stage's zero as it is now, which `SITE ORIGIN` may have moved since; so they do once 32 drawings are kept and this is
none of them, and where a record of a drawing of the same file name is kept that nothing in this one is known by. A drawing whose program
gives everything in it new identifiers, exported under another name and with nothing of it left here, reads as one never taken in, and
nothing says otherwise. A mesh left from a taking in with no record tells no more than the start of its file's hash. So where the project
keeps a record of another drawing, and all that is left of this one is the mesh of an earlier version of it, that is not said. Two drawings
made from one template can share their layers' identifiers. Each has a record of its own once something of it was taken in. Until then, one
whose layers only another's record names is put by that one's zero.

A blind draft carries where the zeros stand. A `SITE ORIGIN` staged and committed moves them with the pieces, a discard leaves both, and one
UNDO takes both back. If the stage kept a drawing's zero when such a draft began, and a drawing was taken in live or the site moved since, the
commit is refused with the drawings' zeros among what changed on both sides. Forced, the draft's zeros stand for the drawings it knew and the
live side's for any other, and a piece remembers the zero its drawing's record says, whichever side the piece came from. A record names at
most 64 identifiers. A piece past them is told by the zero it remembers, and where that zero is more than one drawing's by its file's name, the
newest or one that the record keeps besides; where two could still be its own and the commit moves only one of them, it remembers what it
did. The records of two drawings made from one template stay two here too, unless their files had the same name or a piece that the
template itself holds is what both are known by.

A piece, like anything else, that came onto the stage live after the draft began does not move with the draft's `SITE ORIGIN`: it stays where
the live side put it on the stage, which is another place of the grid once the site has moved, and its drawing's zero with it. The first
drawing on a stage, taken in live after a draft with a `SITE ORIGIN` began, is no conflict, so that commit goes through without a word of it.

**A drawing whose zero is not the stage's** lands beside what was scanned or calibrated here, and nothing in this version moves the drawing
as a whole onto it. UNDO takes the pieces away. Read the drawing first and scan after it, or place the pieces by hand.

## The picture on a piece

The shape's own UVs are used only when they are the whole picture's: one shape, not mirrored, whose UVs run from nought to one both ways.
Drawing programs put other things there (Vectorworks writes the drawing's millimetres), so on every other piece the picture is laid flat
over the piece as it stands: stretched over an object or a screen, and fitted whole inside a layer taken as one. The front is taken from
the side the shape's own faces look to. A closed box has no such side, so its front is taken toward the audience (the drawing's −y), an
object that lies flat has it upward, and one that stands edge-on has it toward +x; the words that end the taking in say when that was so.
`docs/MAPPING.md` has the other ways a surface takes its picture.

## A later drawing

Each surface remembers the piece it came from: the piece's identifier in the drawing, the file's name, and what it measured and where it
stood. A layer taken in as one also remembers which pieces went into it. So a later version of the drawing is told against the stage, row
by row:

| The row says | When | What can be done |
|---|---|---|
| new | nothing here came from it (one that was deleted here is new again) | take it in |
| here, as drawn | the same shape, standing where this drawing puts it | nothing |
| here, its shape or its turn has changed | it measures otherwise; both sizes are said | nothing is replaced: a person decides |
| here, moved in the drawing by 0.42 m | the same shape, moved in the drawing and not here | the row carries the line that moves it, for a person to send; a locked one carries none |
| here, moved by hand by 0.30 m | a person moved, turned or stretched it here | nothing: the hand's place stays |
| here more than once | it was copied here | nothing: which of them is the drawing's cannot be told |
| here with the whole of its layer, or of the layer it was in | it went into a layer's one surface, whatever layer the drawing has it in now, and as a screen too | nothing: it is not taken a second time |
| on the stage, and in this drawing as a truss (or with no shape, as a fixture, …) | the drawing still has it, and nothing of it that is taken in here | nothing is deleted |
| on the stage, and not in this drawing | the drawing no longer has it, whatever its versions were called; said while something else of the drawing is here and in it, a layer's identifier alone not being enough | nothing is deleted |

What can be told this way has limits:

- The shape is compared by its triangles, its size, its area and where the area's middle lies (within 1 mm and 0.1 %). It is a summary: a
  change that keeps all of them reads "as drawn".
- What a surface remembers is written once, when it is taken in. After a move's line is sent the surface stands where the new drawing has
  it, which reads "as drawn"; if a third drawing moves the piece again, that reads "moved by hand" and carries no line.
- A layer that is here is told by the pieces that went into it. An object drawn into it since, or one left out of it because it was here by
  itself and then deleted, is new by its own row, and the layer's words count such objects. One of its pieces that has moved, or is gone from
  the drawing, reads as another shape of the whole layer.
- Where the drawing's zero stands is what the pieces here remember of it, and the project's record when none is here. A layer
  taken whole from another drawing of the same template counts here only until this one has a record of its own. When two of them disagree
  by more than 1 mm, both are named, and nothing new of the drawing is offered or taken in while they do.
- Two drawings made from one template share its layers' identifiers, so what is gone is told by pieces: a surface is this drawing's to miss
  when it came from a file of the drawing's name, or of one its versions had, and a version is known by a piece it shares with what is here or
  was taken in before. One that shares only layers with it is another drawing, unless it has the same file name. So an object the template
  itself holds, taken in from one of the two, makes them one, and so does one file name for both. The project keeps up to 64 names besides
  the newest for a drawing, those that something on the stage came from; past them what came from the oldest is not said to be gone.
- A program that gives its objects new identifiers at each export makes every row new. When the stage holds pieces of a drawing and none of
  them is in the one read, the proposal says so first, before `ALL` could lay a second stage over the first. So it does when the layers
  keep their identifiers and a layer taken in as one holds new objects and none of those it was made of. `ALL` takes them in all the same.

## What is read, and what is not

Read: video screens, plain objects of the scene, groups, layers and symbols, and the projectors' names and places. A shape is glTF binary
(`.glb`), glTF or 3DS. A 3DS file is read to the end of its first main chunk.

Counted and not taken in: fixtures (`LED IMPORT AS CSV` brings pixels in; an MVR's fixtures are for a later version), trusses, supports,
focus points, and anything whose name is not known. A piece that hangs on a geometry inside a GDTF file is not offered, since that file is
not read. Materials and textures are not taken in. What a screen says it shows (an NDI name, a file) is told in words and never opened.

**Projectors are a name and a place.** MVR says neither which way a projector points, nor its lens, nor its raster. A projector's row gives
its place and the line that would use it, `PROJECTOR PRIOR <projector> AT <x> <y> <z>`, which a person finishes with the projector's name.

**What has been read.** Three real files, all from the test files of python-mvr (MIT, github.com/open-stage/python-mvr); none is kept in
this repository, whose tests write their own drawings byte by byte:

| Written by | What it held | How it reads here |
|---|---|---|
| Capture 2023.1.6 | 2,078 objects as 3DS, most of them nameless, 348 of its matrices mirrored and 719 scaled, no UVs, an empty layer called "Video" | all measured, 133,434 triangles, about 1.1 s |
| Vectorworks | 28 objects as `.glb`, their UVs in millimetres | all measured, 14,456 triangles, about 0.3 s |
| a file of one fixture | no object | read, with nothing to take in |

**None of the three held a video screen or a projector**, so how a drawing program writes either has not been seen. The standard's own
example leaves a screen without a shape; one like that is listed and not offered. If your program writes a screen in a way that is not
offered here, its shapes are still listed as objects when they are plain objects of the scene.

## What is refused

A fault in the archive or its scene refuses the drawing; a fault in one piece refuses that piece, with its reason on its row, and the rest
is read. Refused as a whole: a file that is not a zip or has no scene at its root; any entry whose name leads out of the archive, wherever
it stands in it; two scenes; a scene with a document type; and more than is taken: 512 MB on disk, 20,000 entries, 256 MB unpacked from one
entry, 2 GB from all of them, 64 MB of scene, 1,000,000 elements, 10,000 layers, screens, objects and projectors in all, 100,000 trusses,
supports, fixtures, projectors and other nodes that give nothing to take in, 50,000 shapes placed and symbols opened, 20,000,000 triangles
in the drawing. Sizes the archive declares are never trusted; what is unpacked is counted as it unpacks. Refused as a piece: an identifier
that is missing, malformed or used twice; a matrix that is flat or not twelve numbers; a shape's file that is missing, broken or names a
file that is not in the archive; over 5,000,000 triangles in one surface; a piece larger than 2 km or further than that from the drawing's
zero.

These bounds are guards against a hostile or damaged file. They make a read end; they do not make it short: a file built to spend them
can take tens of seconds before it is refused, on its own thread, and `DRAWING DISCARD` stops it at once. What nothing stops is a wait in
the system for a file that does not answer, as on a share whose machine has gone: the read hears the `DISCARD`, or the show arming, once
the system gives up, and no other drawing is read until then. No other line waits for it: a drawing's file is looked for by its own thread too,
so one that is not there is said in STATE and the journal and not in the line's reply. A node that closes waits ten seconds for it, says so
in the journal and goes on. A pipe or a device is no file and is not opened.

A surface of more than 400,000 triangles is reduced to about that many, moved by at most 5 mm, and the words say so. Nothing from the
archive is written to disk under its own name, and nothing it names outside itself is opened.

## Not run

- A drawing from the program the venue draws in, with a screen or a projector in it.
- What 200 more surfaces cost the desk and the renderer. A layer comes in as one surface, which is the cheaper way for both.
- A tape measure on a real stage against a card's numbers.
- The Windows file picker (the desk's tests stand in for it).

**The lab line, not run:** on the show laptop, read the venue's drawing from MAP's add menu, accept one screen by its row, and measure its
width and its height above the stage floor beside the numbers on its card.
