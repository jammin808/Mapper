# Frames that identify themselves

`pattern.framecode` draws, on every output, which frame of the show this is, which output drew it and which node. Record the output
with a capture card, or film the wall, and `PlayMap.FrameRead` says from the recording alone what each output showed: which frames were
sent twice, which never came, where a picture was torn, and whether two outputs in one camera's view kept step. It needs no node
running and no other clock than the recording's own.

It is a rehearsal pattern, for before the doors open. It takes the whole output, and it flickers: its fine detail changes every frame
and the flash guard is not applied, for it would break the code.

## Use it

1. Put the pattern on the output: `PATTERN pattern.framecode ON <output>`, a playlist item, or the desk's generators. One output at a
   time where projectors overlap: two codes on top of each other read as neither, or as the stronger alone.
2. Record it. A capture card: progressive, at the output's own rate, for a frame the card never took is one nobody can answer for. A
   camera: see *Filming a wall*, below.
3. Read the recording, saying which of the two it was, for a file cannot tell:

```
PlayMap.FrameRead read capture out1.mov rate=60
PlayMap.FrameRead read camera wall.mp4 rate=60000/1001 expect=3f2ac0de:1,3f2ac0de:2
PlayMap.FrameRead read camera stills/ rate=60 stills=240 --json
```

| Word | What it says |
|---|---|
| `capture` or `camera` | where the recording came from |
| `<file or folder>` | a video file, or a folder of stills numbered at the end of their names. A number left out is a gap in the recording. A name out of the count is refused by name; stills most of which have no number are taken in their order, and that is said, for one left out would then read as the output's |
| `rate=` | the show's frame rate: `25`, `59.94` or `60000/1001` |
| `refresh=` | the output's rate, when it is not the show's, and always for a made clip on such an output. Without it a show of 60 on an output of 50 reads as missing frames, which it is. Every rate is 1 to 1000 a second |
| `expect=` | the outputs it should hold, `<node>:<output>,…`: the node's id, its four-digit tag, or `none`. One that never shows is "never seen", not clean; one not named is told of and decides nothing |
| `turn=` | `0`, `90`, `180` or `270`: how far clockwise to turn a picture filmed on its side. Without it a video is turned as its file is marked, as a phone marks one filmed upright, and that is said; a still's own mark is not read |
| `stills=` | a folder's pictures a second, when that is not the output's rate |
| `--json` | the same report for a script |

It exits **0** clean, **2** faults found, **3** not enough read to say, **1** when it could not do what was asked. The report goes to the
standard output, everything else to the standard error. It reads through the FFmpeg installed for PlayMap (`PLAYMAP_FFMPEG_DIR` where that
is somewhere else), always with the software decoder. It is built from source and not shipped:
`dotnet run -c Release --project tools/PlayMap.FrameRead -- read …`.

`PlayMap.FrameRead make <W>x<H> <rate> <frames> <new folder>` writes the pattern as numbered 8-bit PNGs from frame 0, output 0 and node
none, to be played by whatever player is under test, or encoded and read back.

**Reading a made clip** on an output of another rate: say both, `rate=30 refresh=60`. A clip has whole frames and no quarters, so each of
its frames stands for several of the output's pictures and the same number again is no repeat by itself. What is judged is how evenly they
stand: a frame that stands longer than its share by a whole picture, one left out that the output's rate does not leave out, and a pattern
that falls a whole share out of its place. One that gives way too soon and makes it up in the next is not judged where the clip's own
pattern has both lengths (2 then 3 where 3 then 2 was due), and the answer is then "clean in what was read". It needs a file at the output's
own rate, or at twice that and more; at any other no step is judged. Without `refresh=` in a file of one and a half times the clip's rate or
more, the answer is no better than "clean in what was read".

## What it answers

```
capture: 120 pictures at 60 a second, 120 with a frame code read; the show at 60, the output at 60
node none output 0: faults found
  read 120 of 120; next 117, repeated 1, missed 1, went back 0, torn 0
picture 21 (0.333 s), node none output 0: frame 20 missed
picture 42 (0.683 s), node none output 0: frame 41 repeated once
```

| Seen | A capture | A camera |
|---|---|---|
| The very same number again | repeated, how many times | still showing; *held* when it stays longer than the output's refresh |
| A number too far on | missed, and which | the same |
| A number before the last | went back | went back |
| Two numbers at two heights | torn, both numbers and the rows it lies between | changed while being filmed: a rolling shutter and a tear look alike |
| Two outputs in one picture | – | the same frame, up to a frame apart, or further, which is a fault; *not compared* where they lie at different heights. Where the show runs faster than the output, up to a refresh apart, which is two frames for 60 on 30 |
| Alternate lines of two frames | interlaced: give a progressive recording | the same |

**Clean** is said only when every picture was read, in a capture with the same bars in each, the file's own clock has no gap, the recording
was read to the end its file states, and every step could be judged. Otherwise it is "clean in what was read", with how many pictures were
not and why, or "cannot say"; both exit 3. A picture not read is never filled in from its neighbours, and a gap in the file's clock is the
file's, never the output's. Two recordings share no clock, so the tool takes one at a time: to compare two outputs, film both in one
picture, side by side.

**A file at another rate than its output's.** One a little off (a card at 59.94 on an output at 60, or its own clock some millionths away)
must drop or double a picture now and then by itself: one in a thousand there. One such slip in each so many pictures, in the direction the
two rates make, is laid to the file: the step is not judged, which keeps the report from "clean", and the report says so. Any more, one the
other way, or a picture held with the next one left out are the output's. So one single picture sent again or missed may be laid to the
file, and a card at the output's own rate is the only one that hides none. A file at less than one and a half times the output's rate is
judged picture by picture in the same way: at 80 pictures a second for 60, one sent twice may be a step not judged, and never "clean". Times
rounded to a millisecond, as Matroska's are, hide a drift of up to a millisecond over the file: a slip that drift makes can then read as one
fault.

No step is judged, and the report says which of these it is:

- The show ran at another speed by the file's clock than `rate=` says: a wrong rate, or a slow-motion clip saved at 30 a second. The speed
  is the one three steps in four agree on, so a hitch of any length is a hitch and never another rate.
- The output changed its picture more often than its rate allows: `refresh=` is wrong, or was left out for an output faster than the show.
- The file has no clock, every picture having the same time.

"Cannot say" is also the answer to a capture that holds fewer pictures than the output sent (a card at 30 on an output at 60), with how many
it never held; to a recording too short to tell the show's rate; and to two outputs whose bars never lie at like heights. A fault that was read
is a fault all the same.

**A damaged file.** A picture decoded from broken bytes is not read, and nor is any built on it, up to the next key picture: that is the
file's fault, never a tear or a repeat of the output's. A decoder tells of most breaks, not all. Forty bytes overwritten at each of nineteen
places in a two-second clip were told of 19 times in Motion JPEG and MPEG-2, 18 in ProRes, 17 and 18 in H.264, and only 6 and 11 in H.265,
whose decoder follows broken bytes without noticing; VP9, AV1, DNxHD and uncompressed video say nothing at all. TIFF's says nothing either,
stills and video, for made to it fails on every tag it does not know as well. What is not told of can read as a fault. Record to H.264,
ProRes or Motion JPEG, and record again before believing a single fault beside a bad disc or a bad copy. A recording cut off says so where
its header states a length or counts its pictures (an MP4 whose index was never written does not open at all); so does a Windows Media file,
cut or without a length. A transport stream states neither, and one cut between two pictures looks whole. Where there is sound too, a file
may end up to a tenth of a second and two pictures before its stated length without a word, for sound stops within its blocks: a Matroska
file that states where its pictures end, as those FFmpeg writes do, is held to that, and an MP4 to its count.

**A picture too large** (over 67 million pixels, or 16 384 on a side) is refused by its size. In a container that names its streams only as
they come (FLV, an MPEG program stream) one picture is decoded before the size is known, which can take a gigabyte.

## What it cannot say

- **A camera** cannot say when within a frame the light changed, nor a tear from its own rolling shutter. Under 2.5 of its pictures for
  each of the output's it cannot say whether one was held or missed: film 60 at 150 or more. A phone's 240 does.
- **A capture card** cannot say when light left the display, what the projector did after the cable, or whether the card itself repeated
  or dropped a picture, unless the file's clock shows it.
- **Neither** sees a tear in the top or the bottom 4 % of the picture, or at a band that was not read. Two tears between two bands read
  as one. The report says in how many pictures all three bands were read.
- **An output over about 2.6 times the show's rate** (24 on 120, 25 on 120, 30 on 120 or 144) is never called clean, only "clean in what was
  read". The number counts quarters of a show frame, so there two new pictures can say the same one: a picture sent again, or one missed,
  may look like none. What stands longer than a number can, or goes further than one picture can take it, is still found. To test such an
  output fully, run the show at the output's own rate.
- The number wraps after 65 536 frames (18.2 minutes at 60). A gap longer than that is measured by the file's clock.

## Filming a wall

- Two outputs to be compared stand side by side, their bars within a tenth of the picture's height of each other: a shutter that rolls takes
  two heights at two moments, and so does a display. Further apart only a difference those two cannot make up is judged, which is more than
  two frames past one of the camera's pictures and one of the output's.
- Fill the picture. A module needs three of the camera's pixels, so an output must be at least about 715 pixels wide in the camera's
  picture where it is 1280 or wider itself: two side by side in 1920, five in 3840.
- Focus: a blur of half a module is the most. Lock the exposure, short enough that one picture holds one frame: an exposure that takes in
  two frames about evenly is refused.
- Within 12 degrees of level. A picture on its side is read with `turn=`; mirrored (rear projection) and upside down read as they are,
  and the report says so.
- A mask or a blend to black that crosses a bar costs that bar. The middle one normally survives.

Measured on pictures made in software, each row a fixed set, and none of them read wrong:

| Damage | Read; the rest refused |
|---|---|
| 2 to 8 pixels a module, blur up to 0.45 of one | all |
| Blur 0.5 · 0.55 · 0.6 of a module | 120 · 119 · 48 of 120 |
| Noise of 5 · 10 · 15 · 25 levels over a contrast of 120 | 200 · 183 · 71 · 1 of 200 |
| Perspective, up to half the scale along a bar | all |
| Brightness falling 60 % · 80 % along a bar | 120 · 80 of 120 |
| The other frame's share of one exposure: 0.2 · 0.3 · 0.35 · 0.4 and over | 150 · 146 · 35 · 0 of 150 |
| A curve | while its bow along a bar is no more than the bar is high |

**Time.** On one shared machine of four cores, a release build read 120 pictures of a level 1920 × 1080 H.264 recording in 2 s, 120 PNGs of
3072 × 3072 in 7 s, and 120 noisy 1920 × 1080 stills tilted by 4 and by 9 degrees in 33 and 35 s. Tilt costs because level lines no longer
read, so every sixteenth picture is searched along every slope and those between along the slopes it was read at: a strip that comes
into view at a new tilt is found within sixteen pictures. A picture with no code in it is always searched whole and costs the most
(about 2 s of one core at 1920 × 1080, 7 s at 3840 × 2160).

## The layout

A strip is 131 modules, left to right: 4 black, the start `1 1 1 1 0 0`, 56 pairs, the stop `0 0 0 1 1`, 4 black. A pair is one bit and its
inverse beside it: 1 is white then black, 0 is black then white. A level is so judged against its neighbour, and a bar's mean light
never moves with the number. Four whites occur nowhere else in a strip, and the start is no mirror image of the stop.

| Bits, most significant first | What |
|---|---|
| 16, Gray | the show's frame, modulo 65 536 |
| 2, Gray on its own | the quarter of that frame |
| 6 | the output, 1 to 63; 0 for a clip or a canvas |
| 16 | the node's tag: the last four hexadecimal digits of its id, or the low 16 bits of the id's CRC-32 where they are not hexadecimal; 0 for none |
| 16 | CRC-16 over the 40 before it, polynomial 0x3D65, start 0x504D |

- `T = floor((seconds × rate + 1e-6) × 4)`; the frame is `T >> 2`, the quarter `T & 3`. **The quarter** is there because an output samples
  the show's clock at its refresh: near a frame's boundary a few microseconds make plain frame numbers read a repeat and then a skip
  although every picture was new. With it, a picture sent again has the same `T`, the next one is 3 to 5 on, and a miss is 7 or more.
- The check catches every set of up to five wrong bits. Nothing is corrected: correcting is guessing. The start value names this layout,
  so a changed layout takes another and an old reader refuses it.
- Checked codes (frame, quarter, output, tag → payload, check): `0, 0, 0, 0000 → 0000000000, 04CE`; `12345, 2, 3, C0DE → 2825C3C0DE, 0C15`;
  `65535, 3, 63, FFFF → 8000BFFFFF, 83D6`.
- Three bars, each an eighteenth of the height: from 4 % down, in the middle, and ending at 96 %. A module is a whole number of pixels, 55 %
  of the width over 131 (5 at 1280, 8 at 1920, 16 at 3840), and wider in proportion on a raster too small for four. Under 292 × 54, or on an
  output past 63, the pattern says so in words.
- Every line of a bar says the same, so one line is enough, and a tear is two whole codes at two heights. The reader still says a code
  only where three neighbouring lines agree.
- It is drawn before the warp, the mask, the blend and the trim, as all content is, so it lies straight on the wall and arrives bent on a
  capture card behind a warped output.

An output's number is its place in the show's list: reordering outputs renumbers them. The node's tag makes this the one kind whose
picture differs between a primary and its hot backup, by design. Two nodes whose tags are the same cannot be told apart: `expect=` with
both is refused and names them.

## Beside the watermark

Round 3's watermark (`docs/round3/design/stability.md`) is another thing, and both stay:

| | The watermark | The frame code |
|---|---|---|
| When | during the show, small, over the content | rehearsal, the whole output |
| Drawn | last, after the warp and the gain | before the warp |
| Read by | the node's observer, which knows its place and size | anyone, from a file, finding it by itself |
| A camera | not made for one | made for one |
| Says which output and node | no | yes |
| Counts | the refresh | the show's frame and its quarter |

## Assumed, and not run

Assumed for the owner, who has not been asked: a command-line tool is enough for now, with no verb, desk pane or STATE block; and the
node's tag may stand on the wall in digits.

**Not run:** a real capture card, a real camera on a real wall (defocus, its surface, the room's light, automatic exposure), a real
projector, and Direct3D 12's drawing of the pattern, whose backend does not draw it yet. What is proved is proved on OpenGL 3.3 and ES 3.00
in software, on pictures made in software, and on clips encoded as H.264, MPEG-4 with reordered pictures, ProRes and Motion JPEG.
