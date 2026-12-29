# Titles from Patterns, taken in as a delivery package

Patterns makes a set of titles for many people and hands it on as a **delivery package**: a folder of pictures with alpha, a list that holds
every file's size and hash, a contact sheet and, once somebody has looked at it, an approval beside it. PlayMap takes the folder in, checks
it whole, and has every title in the library. The lines and STATE are in `docs/wire/package.md`; what the folder holds is Patterns' to say (its
`docs/PACKAGE.md`), and a test here reads packages that Patterns made.

## The workflow

1. In Patterns: export the set, package it, look at the contact sheet and approve it. Nothing is added to a package or changed in it: the next change
   is the next release.
2. Bring the whole folder to the node: a stick, a drive, a share.
3. Drop the folder on the media bin, or type `PACKAGE IMPORT <path>`. The node looks at it, copies it into `packages/` in its own folder and
   reads the copy back before it takes it. It says what it found, and an approval that is not there is amber. The stick can go.
4. The titles are in the library as `Titles r4 id-1042 1920x1080`: the package, its release, the person's number and the size. The contact sheet
   says who the number is.
5. `MEDIA OPTIMISE` each title, by the line that the import's words end with: HAP Q Alpha, which plays from the GPU. A title plays without it
   too, and then the node decodes a PNG for every picture.
6. Put the titles in a list, or in a layer over the show.
7. `PREFLIGHT` has a row for each package the show uses.

**A new release.** Take it in the same way. The show goes on with the old one, and a title that no release changed is the same item in both.
Then a title's right-click, "Titles in the whole show", or `PACKAGE USE <package>`: every place that shows a title of this set shows the
new release's title of the same person. The way back is the same line with the old release. A number of the sheet
means somebody only by a name that no other row has: give people an id in the sheet, or say `BY NUMBER` where the list kept its order. What a
list plays, goes on to its end. A title
that an output, a surface or a layer shows itself needs `NOW`, and is black until the new one's first picture is there, so titles that may change in
front of an audience belong in a list.

**A second machine.** Take the package in on it too. The project knows its titles by what is in the pictures and not by where they lie, so nothing is
relinked. A hot backup gets the versions from its main and not the pictures (`docs/FLEET.md`).

## Who sees the names

The package holds the names and faces of real people, those who are not to be known yet among them. The node copies them with the rest and shows
none: in the library, STATE, replies, the journal, on phones and on decks a person is a number. The path of the folder stands in the journal
as it was typed, so a name in the folder's own name does too.

## What it looks like on the air

A package that Patterns' own tool made (one person, 960 × 540, 60000/1001 pictures a second) goes in by the wire, is optimised by the real
worker and is drawn by the node's renderer as a layer over black, white and #0078FF, on both GL legs (`PackageOnTheAirTests`). Every picture is
compared with the package's own file, laid over the same colour:

| What plays | Lowest PSNR, own size | Largest error | Edges, mean signed error | × 1.37 over white: lowest PSNR | Largest error | Edges |
|---|---|---|---|---|---|---|
| The pictures | 68.5 dB | 1 | −0.05 | not measured here | | |
| HAP Q Alpha | 56.3 dB | 18 | −0.14 | 58.8 dB | 23 | −0.11 |
| HAP Alpha | 50.0 dB | 38 | −0.35 | 53.0 dB | 35 | −0.13 |

Levels are of 255, the worst over the nine pictures and the three colours (three pictures scaled), and both legs gave the same numbers, on
the Linux build machine with a GL in software. The test's floors are 2 levels for the pictures; 48 and 45 dB at the package's own size and 50
and 48 dB scaled for the two versions; and one level along the edges. The pictures themselves, scaled, have a dark edge, which is an open fix
(`docs/ROADMAP.md`): a title that is not shown at its own size is one to optimise.

## What is not here

- No folder is watched: a package goes in when somebody says so.
- No line deletes a package. Its folder in `packages/` can be deleted by hand once no show needs it; the node then says that it is missing.
- No package goes from node to node, and none is prepared in a blind draft: `PACKAGE USE` is refused in one.
- None goes in while the show is armed. The change to a release that is in already is the desk's to make during a show.
- No switch keeps out what nobody approved: it goes in with its amber words.
- An OGraf title in a package is copied with it and not played.
- PlayMap reads nothing of the live titles (`desk/`) and the contact sheet (`sheet/`) but that they are as listed.
- Control bindings that name an old release's title keep their line; `PACKAGE USE` counts them.

Not run, for want of the hardware: titles at their full rate on the show laptop, several at once, with frames counted; a package from a real stick
or share; a second real machine.
