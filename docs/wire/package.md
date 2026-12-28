# Delivery packages on the wire

A delivery package is a folder of finished titles that Patterns wrote: pictures with alpha, a list with every file's hash, and an approval
beside it when somebody gave one (Patterns' `docs/PACKAGE.md`). A `<path>` is that folder on the node's machine: a drive, a stick, a share.

## Verbs

| Verb | Syntax | Answers | Risk | Changes the show |
|---|---|---|---|---|
| `PACKAGE IMPORT` | `PACKAGE IMPORT <path>` | accepted at once: JSON `{stage:"accepted", effect}`. A worker below the lane's priority reads the list, copies what it lists into the node's own `packages/`, checks the copy whole, picture by picture, and looks at one picture of each title; the lane then adds the titles to the library and the package to the project as one edit, which one UNDO takes back | review | yes |
| `PACKAGE IMPORT CANCEL` | | stops the import that runs, which then leaves nothing | low | yes |
| `PACKAGE LIST` | `PACKAGE LIST` | JSON, a row for each package of the show, those in use first, then those that are only in this node's folder (their `id` is empty): STATE's row, with `folder` (`packages/…` in the node's home) and `bytes` | low | no |

**What an import never does.** It shows nothing and changes no item that is there. A title whose pictures and rate are an item's already,
because no release changed it or somebody brought it in by hand, is that item. The rest are new items, named by the package, its release,
the person's number and the size: `Titles r4 id-1042 1920x1080`.

**The same line again.** The package here is read whole again and nothing is copied. After an UNDO its titles come back. An approval that came
since is taken to it. Otherwise it is refused: there is nothing to change.

**Approval.** A package that nobody approved goes in, and its words and its light say so while the show uses it. Taken with another package's
approval, or one that cannot be read, it is not approved either. After a restart an approval is `unproved`: it names this package, whose files
were read whole when it came in and not since.

**Show Mode, blind edit, the group.** `PACKAGE LIST` is a query. `PACKAGE IMPORT` is heavy work: refused while armed, never staged in a blind
draft, and one that runs as the show arms stops, up to the edit itself. A sync group shares neither.

**Refusals** leave the project unchanged, and no folder that was not there before: the show armed; a session that holds a blind draft; a lock
on the library, asked before a byte is copied and again by the edit; a second import while one runs. Told by the worker, after "accepted", in
STATE's words and a journal row: no package there, one not finished, a file missing, changed or not listed, a list that is refused, more
than 1,000 titles, too little disk (10 GB stay free), a path too long for Windows, the show arming, `CANCEL`, another project opened. The
approval that came with a package that is here stays with it whatever becomes of the edit, and the words say so.

`MEDIA IMPORT` of a package's folder is refused with this line. One person's folder inside it is an image sequence as any other.

**Another machine.** A project names its packages by hash. A node that has the package in its own `packages/` plays the show's titles with
nothing relinked, wherever the show was made; one that has not says which package to import. `MEDIA FETCH` brings files, and not these.

**Names.** A person is told by number, in the library, in STATE, in replies and in the journal. The list of people and who approved stay in the
package's folder. The path is in the journal's row of the line as it was typed, and nowhere else.

## STATE

`packages`, last at the top level, is written only while the show has a package or an import has something to say since the node started.

```json
"packages": {"state": "|importing|done|refused", "progress": 0.42, "words": "…",
             "rows": [{"id": "pk…", "name": "Titles", "release": 4, "digits": "1a2b3c4d5e6f", "approval": "approved|unproved|none|another|unreadable|",
                       "outputs": 72, "used": 40, "light": "green|amber|red|grey", "words": "…"}],
             "more": 3}
```

`state`, `progress` and `words` are the last import's. `rows` hold 16 at most; `more` counts the rest, which `PACKAGE LIST` has. `digits` are the
first twelve of the package's hash, by which two releases with one number are told apart. `used` counts the titles that a playlist, a layer, a
surface, an output, a safe look or a send shows. The light is grey for a package the show uses nothing of, red for one that is not on this
machine, amber for one that is not approved or is still looked for, and green else. `approval` is empty where the package is not here.

`tests/fixtures/state/packages.json` is the block from real imports, with its cards beside it.

## Measured

1,000 titles taken in and out of a show, five times a run, in four runs on the Linux build machine: the import held the lane for 1.7 to 3.2 ms,
inside a survey import's 10 ms, which a test holds it to. STATE of a show with those 1,000 items was built nine times a run: about 3 to 4 ms in
the middle, 10 to 12 ms the first time in the three runs that noted it, and 52 and 198 ms at the slowest. Not run on a show machine.

## The project file

`packages` holds `[{"id", "name", "release", "hash", "items": [{"person", "width", "height", "mediaId"}]}]`, one record for each package taken in.
An item removed from the library stays in its record. A project from before has none and reads as it did; the library's lock holds it.

## Context, preflight, hello

None of its own yet. `PACKAGE IMPORT` is in the context's command list as every verb that changes the show is.
