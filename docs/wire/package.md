# Delivery packages on the wire

A delivery package is a folder of finished titles that Patterns wrote: pictures with alpha, a list with every file's hash, and an approval
beside it when somebody gave one (Patterns' `docs/PACKAGE.md`). A `<path>` is that folder on the node's machine: a drive, a stick, a share.

## Verbs

| Verb | Syntax | Answers | Risk | Changes the show |
|---|---|---|---|---|
| `PACKAGE IMPORT` | `PACKAGE IMPORT <path>` | accepted at once: JSON `{stage:"accepted", effect}`. A worker below the lane's priority reads the list, copies what it lists into the node's own `packages/`, checks the copy whole, picture by picture, and looks at one picture of each title; the lane then adds the titles to the library and the package to the project as one edit, which one UNDO takes back | review | yes |
| `PACKAGE IMPORT CANCEL` | | stops the import that runs, which then leaves nothing | low | yes |
| `PACKAGE LIST` | `PACKAGE LIST` | JSON, a row for each package of the show, those in use first, then those that are only in this node's folder (their `id` is empty): STATE's row, with `folder` (`packages/…` in the node's home) and `bytes` | low | no |
| `PACKAGE USE` | `PACKAGE USE <package> [NOW] [BY NUMBER]` | every place that shows a title of another release of the same package shows this release's title of the same person at the same size, in one edit that one UNDO takes back. The words count the places and name them, what goes on with what it has, the titles that have no version for the GPU yet, and how many control bindings name a title before in their own line | high | yes |

**What an import never does.** It shows nothing and changes no item that is there. A title whose pictures and rate are an item's already,
because no release changed it or somebody brought it in by hand, is that item. Two people's stills may be one picture: each has an item of
its own, for a release may mend one of them. The rest are new items, named by the package, its release,
the person's number and the size: `Titles r4 id-1042 1920x1080`.

**The same line again.** The package here is read whole again and nothing is copied. After an UNDO its titles come back. An approval that came
since is taken to it. Otherwise it is refused: there is nothing to change.

**Another release, and back.** `PACKAGE USE` knows the other releases by the package's name. The way back is the same line, with
the same words, and the older release: it gives a show that showed one release as it was. It is done whole or refused whole. A title that both
releases have for the same person is one item and stays.

- *A list* changes at once, and what it has loaded, playing, paused or cued, goes on to its end with the same decoder: the words name it, "Main
  stays on release 3 of id-1042 until it is loaded again". Refused within 2 s of the step that shows a title it would change ("press again when
  it is on"), for that title is being made ready, and while timecode drives the list.
- *A place that shows a title itself* (a surface, an output, a layer, a generator's input, an LED fixture, a send, a safe look, a live input's
  fallback) needs `NOW`. **It is black from the edit until the new title's first picture is decoded** (Measured, below). To change a title in
  front of an audience, show it from a list. A panic in force keeps the look it shows until the next one.
- *Who is who.* `id-1042` is the same person in every release. `p0007` is a row of the sheet, and is the same person where both packages' lists
  give it the same name, and that name to nobody else. Otherwise the line is refused: give people an id in the sheet, or say `BY NUMBER` if
  the list kept its order. Names are
  read on the node for this and said nowhere.
- *Refused, with what is missing named:* somebody the show shows is not in this release at that size, or was removed from the library; the
  package's files are not here, or not whole by names and sizes; nothing would change; a lock; a session that holds a blind draft.

**Approval.** A package that nobody approved goes in, and its words and its light say so while the show uses it. Taken with another package's
approval, or one that cannot be read, it is not approved either. After a restart an approval is `unproved`: it names this package, whose files
were read whole when it came in and not since.

**Show Mode, blind edit, the group.** `PACKAGE LIST` is a query. `PACKAGE IMPORT` is heavy work: refused while armed, never staged in a blind
draft, and one that runs as the show arms stops, up to the edit itself. `PACKAGE USE` changes what is shown, as `SURFACE SOURCE` does: the desk
may while armed, a remote may not, and Show Mode lets an assistant's line run
in rehearsal; while armed it waits as a proposal, and a person's approval of it is refused until the show is disarmed. A sync group shares none of them: each node's show is changed by
its own line.

**Refusals** leave the project unchanged, and no folder that was not there before: the show armed; a session that holds a blind draft; a lock
on the library, asked before a byte is copied and again by the edit; a second import while one runs. Told by the worker, after "accepted", in
STATE's words and a journal row: no folder there, no list in it, one not finished, a file missing, changed or not listed, a list
that is refused, more
than 1,000 titles, too little disk (10 GB stay free), a path too long for Windows, the show arming, `CANCEL`, another project opened. The
approval that came with a package that is here stays with it whatever becomes of the edit, and the words say so.

`MEDIA IMPORT` of a package's folder is refused with this line. One person's folder inside it is an image sequence as any other.

**Another machine.** A project names its packages by hash. A node that has the package in its own `packages/` plays the show's titles with
nothing relinked, wherever the show was made; one that has not says which package to import. `MEDIA FETCH` brings files, and not these: it is
refused with the package to import. A hot backup asks its main for no folder of pictures, and names the package in preflight's `backup:files`.
A mirror takes nothing in, so the package goes into a backup before it is joined, or between `FLEET SOLO` and `FLEET BACKUP`.
A title's optimised version travels, and a node that has it plays that.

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
first twelve of the package's hash, by which two releases with one number are told apart. `used` counts the titles that a place of the show names.
A title that no release changed is in several packages, and counts for one of them: one that is here before one that is not, then an approved one,
then the last taken in.
The light is grey for a package the show uses nothing of, red for one that is not on this machine while a title of it plays from its pictures,
amber for one that is not approved or is still looked for, and green else. `approval` is empty where the package is not here.

**On the desk.** A folder dropped on the media bin that holds `patterns-package.json` is sent as `PACKAGE IMPORT`, any other as `MEDIA IMPORT`. A
title's right-click, "Titles in the whole show", and a package's card send `PACKAGE USE <package>`, with `NOW` and `BY NUMBER` as entries of their
own; the right-click has no `BY NUMBER` where every person of the release has an id.

`tests/fixtures/state/packages.json` is the block from real imports, with its cards beside it.

## Measured

1,000 titles taken in and out of a show, five times a run, in four runs on the Linux build machine: the import held the lane for 1.7 to 3.2 ms,
inside a survey import's 10 ms, which a test holds it to. STATE of a show with those 1,000 items was built nine times a run: about 3 to 4 ms in
the middle, 10 to 12 ms the first time in the three runs that noted it, and 52 and 198 ms at the slowest. Not run on a show machine.

A list of 1,000 titles given the other release, nine times a run in two runs of the same test: `PACKAGE USE`'s edit took 3.5 to 5.5 ms at best, 3.8 and
5.6 ms in the middle, which the test holds to the same 10 ms, and 29 and 39 ms at the slowest, the first. STATE of that show took 12 ms in the middle
with neither package here and 20 ms with both.

An output that shows a title itself, given another release with `NOW` six times in each of two runs on the same machine: no picture for 10 to 16 ms.
The titles were 64 × 36 pixels and the machine's disk had read them before. A title at a wall's size, a cold disk and a show machine were not
measured, and each takes longer.

## The project file

`packages` holds `[{"id", "name", "release", "hash", "items": [{"person", "width", "height", "mediaId"}]}]`, one record for each package taken in.
An item removed from the library stays in its record. A project from before has none and reads as it did; the library's lock holds it.

## Context, preflight, hello

**Preflight**, section `packages`: a row for each package the show uses, counted as `used` is, and none for the rest but where
the pictures a shared title plays from its folder are not the ones listed.

| Light | When |
|---|---|
| green | here, as listed by names and sizes, and approved |
| amber | not approved; not finished; not as listed where the show plays nothing; its titles play from versions of them alone |
| red | not here, or the pictures of a title the show plays are not the ones listed, while the title plays from its pictures |

Names and sizes do not see a picture whose bytes were changed and whose size was not, and nor does a title's readiness, which reads its first
picture. The check at full depth reads every byte and names the file, within 10 s: past them it says that it did not finish. `PREFLIGHT` runs no
check at that depth on this version. What reads a package whole today is `PACKAGE IMPORT` of it again, which reads the one that is here.

**Context.** One item, `packages`, while a package the show uses is red or amber, with the worst one's words. `PACKAGE IMPORT` and `PACKAGE USE`
are in the context's command list as every verb that changes the show is. The hello says nothing of packages.
