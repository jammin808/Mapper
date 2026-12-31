# An output as a file

`EXPORT OUTPUT` makes a video file of exactly what one output is sent: its warp, blend, masks, colour, rotation and effects are in the
picture. A player that plays the kind of file chosen, HAP Q or AV1, shows on that projector what PlayMap would have shown. On the desk it is
*Export to a file…* on an output's or a playlist's right-click, and *Make backup files…* on a playlist's. The verbs and STATE are in `docs/wire/export.md`.

`EXPORT SHOW` makes the show's backup files: every output, every run of a playlist, in one folder with a list of what is in it
(below).

It serves three things: a file for one projector on a player, a check of a blend away from the venue, and something to send to a
client. It is also what stands in when PlayMap itself cannot run and there is no second PlayMap machine. Where there is a second machine,
the hot backup (`docs/FLEET.md`) is better in every way: it follows the show live, takes over in place and stays in time.

## What is in the file

- Every frame at the show's frame rate, each once, at the output's own size. Frame *k* is the picture at *k* frames of that rate, to the
  byte the picture the air draws at that instant (before the file's own compression and, in an AV1 file, its change to YUV).
- Clips, image sequences and stills, canvases with their layers, playlists inside them, generators, particles, ISF effects, projector
  outputs with their surfaces, pins, lattices, masks, blends and measured maps.
- The run's sound (below).
- With a word, because it differs from the air: a clip, a generator or an effect whose clock does not start with the item starts with the run;
  a trail starts empty; what reacts to sound is drawn as in silence; an item played at twice its speed or more shows every frame, where the air drops some.

## What is not

- **The grand master on sound**, a panic's silence and a hand on a level: each item is at its own volume.
- **The sound of any other playlist**, on another output or beside the run's own.
- **What is live:** cameras, network streams, web pages, Stagewatch's timer. The file is black there. An output that shows nothing else has
  no file, and the reason is said.
- **A playlist that the run does not play**, another of its sync group too: one GO starts one playlist, on the air as in a file.
- **What a person does over the show:** a panic, a blackout, a freeze, the grand master, a test pattern, a sting, a hand on a control.
- **Timecode.** A playlist that follows it runs on its own in a file.
- **The output's own delay.**
- An effect that this node does not have, keeps in quarantine, that reads the time of day or that runs a plug-in's own code: it is passed over.

What PlayMap does not know is left out by name and never guessed (`Core/Export/ExportJudge.cs`). A frame that is not there, a file that
is missing, an effect that is broken: the export stops and names it. Nothing is written black or held in its place.

## One GO, one file

A show waits for people and a file cannot. So the unit is a **run**: from one GO to where the playlist next waits. Which it is depends on
its last item's end:

| The run | Its file |
|---|---|
| holds its last picture | ends there |
| stops | ends on one black picture |
| comes back to an item it has played | ends there: let the player repeat it. What came before that item is repeated too |
| ends on an item that plays until a person's next GO | needs its length said (`SECONDS`), counted from when that item is alone on the picture; ten seconds are made unasked of one on which nothing moves |

The items come in where the playlist puts them, with their fades and rates. The first one cuts in: a GO's own fade starts from what was on
the picture before, which is in no file. With no playlist the output is made as it stands, for 60 seconds unless `SECONDS` says other.

## The backup files of a playlist

`EXPORT SHOW <playlist>` is one job that makes a file of every run for every output that is on, in one folder, `exports/<show>-<playlist>-<time>`:

```
exports/Tour-Main-20261230-140205/
  01-Opening-Stage-left.mp4       the run, by its number and its first item, and the output
  01-Opening-Stage-right.mp4
  02-Interview-Stage-left.mp4
  …
  set.json                        what they are, and what they were made of
  READ ME FIRST.txt               how to play them, for the person who has to
```

- The kind is AV1 unless `TO hap-q` is said. An output that the kind has no file of, one with an odd side for AV1, is named before anything is drawn.
- An item that waits for a person while something moves on it is made 120 seconds long, or as long as `UNTIL-TOLD` says; a player that loops the file jumps
  at its end. One on which nothing moves is ten seconds.
- An output that is off, that shows only what is live, or that does not show the playlist has no file. It is named, with the reason, in the answer to the
  line, in the job's words and in `set.json`; `EXPORT CHECK <playlist>` says the same before the press. A run that no output has a picture of, a cue that is
  only a sound for one, has no file and keeps its number; `set.json` and the sheet name it.
- A long name is cut in the names of the files, so that one is at most 130 characters from the show's folder: a player on Windows takes 259 for a whole path. Where the folder
  itself is very deep, copy the set somewhere shorter.
- A set that is asked for, or being made, is not asked for twice: the second press is refused, and named with it is the line that ends the first.
- The sound of a run is in one file of it: that of the first output, by name, that has one. In every output's it would sound from every player at once.
- A run is drawn once for all its outputs, so they are of one instant, picture by picture.

**It takes its place whole or not at all.** The files are made in `exports/<job>-<node>.part`. Each is read back, then its hash is taken. When every one is there,
what the set was drawn from is looked at once more, `set.json` and the sheet are written, and the folder is renamed to its own name; only then is the set before it
taken away. A cancel, a failure, a full disk, a node that is killed at any step, or a rename that is refused leaves that one as it was, and the job says so. On Windows a folder does not
move while anything has a file of it open: PlayMap asks for its place ten times, a second apart, and an older set that somebody has open stays, whole, and is named. Of an older set PlayMap deletes the files its list names and
nothing else; a copy under another name is a person's and stays. A set is of one show file: another in the same folder, a show saved under a new name for one, has sets of its own,
though the two have one id. After the file itself is renamed its sets are still its own.

**A player that was made ready on a set has lost its files when the next set takes its place.** Make it ready from a copy of the folder, or again after each new set. The panel says so before
the press, and the sheet in its fourth step.

An arming ends the run that is being drawn and keeps those that are made. After it the set goes on from there, of the show as it was asked for.

**`set.json`** says PlayMap's version, the renderer, when, the show and the playlist, the rate and the kind; each run with its length and how it ends; each file with its size, its SHA-256, its output, run and
frames, and what is weak in it; every output, run and thing that is left out; each library file it was drawn from, by name and hash; and the show's own three hashes. No place on a machine is in it.

### The sheet

`READ ME FIRST.txt` is for whoever stands there when PlayMap cannot play the show: plain text that Notepad opens, a page and a half, then the list of
files. It is written with the set, of that show and that machine (`Core/Export/ExportSheet.cs`), and says in this order:

1. Whether there is a second PlayMap machine: use that one instead.
2. How to stop PlayMap here, or its windows cover the player. On an installed node the supervisor starts a PlayMap that was only closed, so the sheet gives
   its `stop` line for an administrator's Command Prompt; on a portable one, close it. Both say how to see that no PlayMap is left.
3. The screens: each output with its size, the display it was on by the name Windows gives it, and where that stands from the main display.
4. How to play the files in Patterns' full build, by the names on its desk (EDIT SAFE off, the screen's warp reset and its edge blend at 0, the file as that
   screen's OWN media with Loop unticked where the file does not loop, a Look on a key for each cue: F1 to F11 by the cue's own number, a black one on F12), or in VLC 3. The files are warped and
   blended already. The screens are black until the first cue, and a cue plays from its start by F12, then its key.
5. What will be different: the one screen whose files have the sound, and that PlayMap's master volume is not in it; the show's fades between cues are in no file, Patterns
   fades its own 0.4 s and VLC cuts; screens drift, so a moving
   picture doubles in a blend; the time after which a change is not in them; what was left out and what is in them with a difference, in the words
   `EXPORT CHECK` has for it; how many files are soft somewhere.
6. Going back.

Then every file, cue by cue, by its screen: the cue's key, which one has the SOUND, where it is soft, and whether the player holds it, loops it or lets it end. A cue that is in
no file keeps its number and its place there, with its name, the reason and what to do instead. No place on the machine, address or key is in it. It is not judged later: a set without one still counts as current.

### Whether they are still the show's

The three hashes are of what the set was made from: **the media** it plays, by content, and of an item that an optimised version plays for the version's too, for the picture is from that one and the sound from the first; **the calibration**, which is warp, masks, blend, colour, size, rotation, measured maps, meshes, projectors and stacks; and **the show**, which is
all the rest. Labels, guides, the calibration's history, the fleet, controls, timecode, LEDs and sends are in none of them, and a name only where a picture has it written in it: a test card
with its name on, and the identify pattern with the projector's colour. After any other rename the files are still the show's, and the row and the card say which of their names are old, and where the sound of a set made now would
be in another screen's files. A field of the show that nobody has placed counts as picture: a set called stale
for nothing costs an export, one called current that is not costs the show (`Core/Export/ExportStamp.cs`; a test walks the model's fields).

Preflight's section *export* has a row for each playlist's last set, green or amber and never red, for a show may open without a spare:

| It says | When |
|---|---|
| current, made 14:02, 3 outputs, 12 files | the files are there and the show is the one they were made of |
| stale: the calibration changed since it was made | and which: the media (by name), the calibration, the show |
| 3 of 12 files are missing | or are not the ones it was made with |
| 1 of 12 files was written since and not read yet | one of the set's own has another time and the size it had. A full preflight reads it |
| not known to be current: the show was edited while armed | and is looked at again once it is not |
| not known to be current: Opening.mov was written since and not read yet | a file's size or time is not what it was. A full preflight reads it |

A quick preflight looks at names, sizes and times and reads no file; a full one reads what is not known, off every lane, and one that is not through in eight seconds says so and goes on reading. A
file that was read once is not read again until its size or time changes, in a full one either: bytes that changed under both are not seen, and a green row says that it goes by those two. An edit
is judged once no other has come for a second and a half, or every fifteen seconds of steady editing, for to judge one is to write the whole show out; an edit while the show is armed is not judged until it is disarmed or somebody looks. Nothing is read while the show is armed. The fix is the line that makes the set again. PlayMap judges the set beside this show on this machine: a copy on
a stick or on another laptop is not seen, and the row says that too. A set whose `set.json` does not read any more is said to be so, amber, never what it was before.

## Its sound

What the air plays of the run: each item's own sound, at its own volume, its rate and its in and out points.
A volume above 1, up to 4, is in the file; with the master at full the air plays it as 1 (docs/ROADMAP.md, Open fixes), so there such an item is louder in the file.

- The air plays one item's sound at a time and mixes nothing: no crossfade and no ducking. An item's sound begins with its first picture, so
  one that fades in is heard from the fade's first instant, and the item before it is cut there. One that comes through black is heard from the middle of
  that transition, where it starts to play, with silence before it. A person who wants the sound to fade puts the fade in the clip.
- The pitch follows the rate, as on the air. At less than half speed or more than double, an item is silent, as on the air.
- An item without sound, a generator, a still and one whose volume is 0 are silent for their length. A run in which nothing sounds has no
  sound track, and so has an output made as it stands.
- A job's first file carries it. A line makes one output's file, so the files of two outputs made one after the other both sound: let one
  player play it, and mute the others.
- Of the show's backup files each run's first has it (above).
- It is written whole before the first picture, as a WAV file of 48 kHz, 24 bits, two channels in the job's own folder, where it counts
  against the disk the export leaves free: an hour is 1.0 GB. A HAP Q file carries it as it is, an AV1 file as AAC at 256 kbit/s, its start
  and its length to the sample. The WAV is gone when the job ends, however it ends.
- Each clip's sound is read through before the first picture, where the run plays it. A clip whose sound cannot be read there, a damaged
  file for one, stops the export and is named: nothing is silent in its place. Sound that begins after its picture begins
  there, with silence before it, as on the air. What the air plays in the same way is said and kept: a hole in a clip's sound, which is silent
  there (the longest within what the item plays is the one named, at its time in the file; what the file has after the item's end is not looked at);
  sound that begins before its picture, which is not heard until the picture begins; a sound file that now ends before its item does. A
  hole under a tenth of a second, and an end a quarter of a second short, are not spoken of.

## The file

| | HAP Q, the default | AV1 (`TO av1`) |
|---|---|---|
| The file | `.mov` | `.mp4` |
| The picture | eight bits, in blocks compressed one by one | ten bits, 4:2:0, tagged BT.709 in the limited range; a key frame each second |
| Its size and rate | any | both sides even, at most 16384 × 8704, at most 240 frames a second: any other output is refused before anything is drawn |
| Made by | PlayMap's own HAP encoder | SVT-AV1 inside FFmpeg (preset 9, quality 24): a node whose FFmpeg has not that encoder, the one for AAC or an AV1 decoder of its own refuses the kind and names what it has not |
| Memory while it is made | a frame or two | for one output, measured on four cores: 1.0 GB at 1920 × 1080, 2.3 GB at 3840 × 2160, 5.6 GB at 7680 × 4320, 8.3 GB at 8192 × 8192 |
| Good for | a media server, and a player on a slow disk with a fast machine | a player with an AV1 decoder in its graphics card, and sending: it is a small part of HAP Q's size |

Preset 9 is the slowest that is worth its time here: on moving test pictures it loses 0.4 to 0.7 dB to preset 8 and takes four fifths of its time,
where preset 10 loses another 2 dB, and more on its worst frames, to save a quarter. Above 4096 × 2304 the encoder is held to two frames at a time,
which halves its memory on a large picture, costs a tenth of its speed and changes no byte of the file.

Either is checked before it takes its name: every frame is counted and is the one that was given in its place (HAP Q by its bytes, AV1 decoded, by
the light of sixty-four parts of its picture), and sampled pictures are read back and compared with what was given to the
encoder: for HAP Q the picture drawn, for AV1 its luma and its two chroma planes, each on its own, because halving the colour's size is part of the format and
no fault of the file. Under 20 dB the file fails; under 30 dB it is kept, and the job says where it is soft. An AV1 file's key frames are also held to
one a second, and its colour tags to the ones it was made in. A file's sound has to begin with its first picture, be as long as the run, and be as loud as what
was given, side by side, all the way through.

HAP Q is large: up to one byte a pixel, for 1920 × 1080 at 50 frames a second about 104 MB a second at most and a twentieth of that for a
flat picture. The size cannot be promised, so the desk says a range, and for AV1 the most it can be. A blend that goes dark slowly can show steps in it; AV1's ten bits show fewer.

It lands in the folder `exports` beside the show, named by the output, the playlist, the item and the time, never over another file. A show
that was never saved has no such place and is refused. The content of the show is in the file in clear: it goes nowhere by itself.

## The show comes first

- The file is drawn by a process of its own (`PlayMap export-worker`) at below-normal priority, from a frozen copy of the show. It opens no
  port. If it crashes, the show does not notice; it is started again, three times in all.
- It pauses between two frames while a playlist plays; while an open window, an NDI output, a send or the LEDs show something that moves
  and the air is not blacked out; while a version of a clip is made; and for a minute after the node drops a frame.
- It ends when the show is armed. Its job stays first in the queue and starts over once the show is not, the backup files of a playlist from the
  first run that is not made. No new one is taken while armed.
- One job at a time, and fifty in the queue at most. The queue is in memory: a node that restarts has forgotten it, and removes what was unfinished.
- It leaves the disk 10 GB. At that the job fails and says how much there is, and nothing of it is left.

## On the desk

*Export to a file…* opens Outputs ▸ Export to a file on what was clicked. Before anything is pressed the panel says what will be in the file and what
will not, each line with its light (✓ as on the air, △ with a difference, ○ not in it), how long it is, how large it can be and where it goes.
*Kind of file* is HAP Q or AV1.
It is the node's own `EXPORT CHECK`, read while the panel is open and again when the show or the air changes. Where there can be no file, the panel says why and
the button is grey. While the show is armed the panel asks the node nothing.

Under it is a card for each file asked for, and one for the backup files of a playlist, over all of them, with a line for each that something is said of: how far it is, what it waits for, **Stop this one**, and **Make it again** for a failed one. A file
that ends is said once in a toast. The right-click of the panel has the same lines.

*Make backup files…* on a playlist's right-click, and on that panel's, opens Outputs ▸ Backup files on it. At the top is a card for each playlist's set, green ✓ when it is
current, else amber △ with what is wrong with it in preflight's words, its folder, and *Make them again*, grey while that is asked for already. Then what the next one would be: how many cues, screens and files and how long; which
screen has the sound; what waits for a person and how many seconds of it a file has, with a field to say other; everything that is left out or different; and the most and the least
the files can take together, for AV1 or HAP Q. The seconds and the kind change those at once and ask the node nothing. While the show is armed no line is sent from there either.

## Playing it

- Use Patterns' full build first and VLC second. Both play through the same library, whose Windows package carries decoders for HAP Q and for
  AV1. Neither was run with a file of PlayMap's, so try the file on the player before the show. Windows' own player may not play them as it comes: HAP is not among its formats, and AV1 can
  need an extension from its store.
- The file is warped already. Any warp in the player or in the projector would warp it twice: set both to none, and the player's output to the size
  of the file, full screen.
- Files on several players keep no common time. Two projectors that share a blend drift apart, by as much as their players do.
- On an installed node the supervisor starts a stopped PlayMap again, over the player: `PlayMap.Supervisor.exe stop` first
  (`docs/INSTALL.md`). It holds until `resume`, or until Windows is started again.
- Patterns loops a video it is given until Loop is unticked, and VLC writes a file's title over its first seconds until that is switched off: the sheet has a step for both.
- The sheet in a set's folder says all of this step by step, for that show.

## Limits, and what was not run

- The picture is drawn with OpenGL, whatever the show's outputs present with. The comparison with the air is byte for byte on one show and
  on a software renderer.
- HAP Q and AV1 only. H.264 is not offered. An AV1 file takes the processor longer to make than a HAP Q one.
- A HAP Q file carries no colour tags; a player takes it as it takes any untagged one.
- `EXPORT CHECK` reads the show alone: a media file that is not on the disk is found when the export comes to it.
- The disk is looked at as each run starts and while it is drawn. The desk says how large a set can be before it is asked for, and does not compare that with the room there is. The set
  before it stays until the end, so both have to fit.
- An effect that is changed on this node alone, a driver and a PlayMap of another version are not in the three hashes: `set.json` names the version and the renderer, and nothing compares them.
- Up to a second passes between arming and the export's end.
- Not run, for want of the hardware: a real graphics card's picture against the air's, the speed there, dropped frames of a show that plays
  beside a paused export, the files in Patterns and VLC on Windows, the sheet's steps by somebody who had not seen them, and how far two projectors' players drift.
