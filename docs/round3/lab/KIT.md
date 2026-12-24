# The lab kit (E4)

`tools/lab-kit` measures on one Windows laptop what that laptop can answer, and gives every other line of `docs/round3/PLAN.md` §7 its
reason. A person starts it with `lab-kit.cmd` when no show runs, answers its questions, reads the folder it writes and commits it.

**So far:** no figure from a graphics card has been taken. Everything that needs no graphics card is held by the kit's own checks
("What is proven, and where", below).

## Run it

Use a computer that is on no show and no rehearsal, on mains power, with nothing else open. Allow about 25 minutes.

1. **Get the kit.** Every Windows build of PlayMap on GitHub makes it. Open the repository `jammin808/Mapper`, which is public, and sign in:
   GitHub gives the file only to somebody who is signed in, with any account. Choose Actions, then the `build` workflow, then the newest
   run on `main` that has a green tick. The file is at the bottom of its page, under Artifacts: `PlayMap-lab-kit-<version>-win-x64-unsigned`.
   GitHub keeps it for 30 days. Unzip it into a folder of its own. It takes about 750 MB. It needs no .NET and installs nothing.
2. **Windows can warn, or refuse.** The kit is not signed. If your company or Smart App Control blocks it, stop there. The kit does not
   work around a block, and you should not turn protection off on a show laptop for it. `SHA256SUMS` lists every file with its hash.
3. **Double-click `lab-kit.cmd`.** It first says what it will do. Then it asks whether this computer is on a show or a rehearsal. Only a
   typed `no` goes on. It also asks any PlayMap, Patterns or Stagewatch that is open, and stops if one is armed, live or does not answer.
4. **Read the list.** It shows what this computer is, what it can measure here, how long each takes, and why every other line will not
   run. Nothing is measured until you type `yes` to a group: the load (K1, K2), the pictures (K3, L4) and the watching (K5).
5. **Say yes to Windows once** if you chose the pictures or the watching.
6. **Leave the computer alone while it measures.** A show program that opens or arms ends the line. Closing the window ends the kit.
7. **Read every file of the finished folder.** It is in `results`, beside `lab-kit.cmd`. **The repository is public**: anyone can read a
   folder that is pushed to it, and it stays in the repository's history even if it is deleted later. If you would not show it to everyone, do
   not commit it.

The kit never commits, uploads or sends anything, changes no setting, restarts nothing, and ends only programs it started.

| Typed | What it does |
|---|---|
| `lab-kit.cmd` | asks, measures and writes the folder |
| `lab-kit.cmd -List` | shows the computer and the list; measures and writes nothing |
| `lab-kit.cmd -Out <folder>` | puts the results there |
| `lab-kit.cmd -Answers <file>` | takes the answers from a `.psd1` file: `@{ show = 'no'; load = 'yes'; present = 'yes'; display = '1'; watch = 'yes' }`. One it does not hold is a no. The folder says that a file answered |

K1 to K4 want every show program closed. K5 wants one PlayMap open and not armed. So for K5 open your project in PlayMap and run the kit a
second time.

It ends with 0 when it finished, 2 when it stopped before it measured, 3 on a fault of its own, and 1 when Windows did not start it.

## Two defaults, taken because nobody has said otherwise

- A finished folder goes into `docs/round3/lab/records/`, under the name the kit gave it. Its sibling that ends in `-raw-DO-NOT-COMMIT`
  is never committed.
- K5 watches whichever PlayMap the person has open, not armed. It does not ask for a certain project.

Which computers exist (O7) is not answered either. The kit's own hardware list says what the one it runs on is, and that decides its lines.

## What each answer means

- **PASS** and **FAIL** answer the line's question. For a line that asks for a figure, PASS says that the figure is whole, not that it is good.
- **BLOCKED**: the line started and could not answer. It has its reason, and no figure in `SUMMARY.md`. Where K5 could not tell the time for one
  frame, its reason says that `modes.csv` and `outputs.csv` still have how the frames went to the display. They answer nothing by themselves.
- **NOT RUN**: the line never started. It has its reason.

Every line of the plan's lab table is in the folder too, each with its result and its reason. Most need equipment no laptop has.

## The lines that load the processor

They need a graphics card, mains power and every show program closed. Four 4K60 HAP Q films play into four small pictures of 64 x 36, with no
window. For part of the time every processor is kept busy.

- **K1, what PlayMap costs this computer.** About 9 minutes. The same work at Windows' process class HIGH and at NORMAL, alone and beside the
  full load, each twice, the second time in mirrored order.
- **K2, what it costs with the desk open in front.** About 8 minutes. As K1, with PlayMap's own window attached and in front for the whole of
  each reading. It opens eight times. If another window comes in front, the line is BLOCKED.

A reading counts only when PlayMap drew on a graphics card, Windows said that it kept the class it was given, and every film still played at
the end. A picture drawn by the processor is never reported as a graphics card's.

## The lines PresentMon watches

Windows asks once whether PresentMon may make changes. It makes none: it needs that yes to listen to what Windows says of every frame.
Say no and K3, L4 and K5 are NOT RUN. It runs as administrator, so the kit cannot stop it; it is told how long to run and ends by itself,
and the kit says how long that still takes when a line stops early.

- **K3, does PlayMap's OpenGL picture go straight to the display.** The bench draws PlayMap's own OpenGL picture for 60 seconds on the
  display you choose. It passes only when every frame shown after the first 10 seconds was Independent Flip. Its figure is the share that was.
  A picture that ran at more than one and a half times the display's rate did not wait for the display, and is BLOCKED.
- **L4, the NVIDIA picture in Windows' present timing.** The bench asks Windows for a time for each frame. It passes when Windows takes the
  picture in one of the two ways the bench asks (`SUMMARY.md` says which) and 95 percent of the frames after the first 10 seconds appear
  within half a refresh of the time asked for. **Half a refresh is this kit's own reading**: the plan names no tolerance, and Windows only
  promises "as close as possible".
- **K4, the graphics card's time for a made load at the display's own size.** Not in this version of the kit: it is always NOT RUN, and says so.
  It is worth building only if K5 leaves the question open.
- **K5, is the time to draw one frame inside the target.** PresentMon watches the PlayMap you have open for 60 seconds. Its figure is the
  99th percentile of the GPU time of a whole frame: PresentMon gives each output a part of it, and the kit adds the parts of one frame, never of two. The
  target (12.5 ms above 55 frames a second, else 15 ms) is provisional, so the page gives it beside the figure and it decides nothing: PASS
  says that the figure is whole and every frame shown went straight to the display.

The picture flashes white once a second, by the clock, however fast its frames come. PlayMap's bench flashes faster on its own; the kit does
not, for people who are photosensitive.

The displays are listed by where Windows has them: `first on the right` is the one nearest the main display. The numbers are the list's own,
not the ones Windows shows with Identify. The kit cannot put its number on each display. If you are not sure which is which, look at the
arrangement in Windows' display settings before you choose; if the wrong display lights up, close the window. A display that is unplugged,
mirrored or moved while a line runs ends the line.

Fewer than 95 percent of the frames recorded is BLOCKED, never a figure. K3 and L4 count against the bench's own record. For K5 there is none,
so the kit counts what PresentMon's own rows point at: each says how long before it the present before it was. A frame that came late is not
a missing one. A project too heavy for its rate therefore gets its figure, over the target, and `SUMMARY.md` says that it did not keep its pace.
A frame Windows never told PresentMon of looks the same as a late one, so that sentence names both.

PresentMon writes a GPU time it did not measure as `0.0000`, so a zero is read as not measured. `modes.csv` has the share of each way a frame
went to the display, for each output. The frame rows themselves stay in the raw folder.

**Which present begins a frame** is in no record. PlayMap hands the graphics card a frame's whole drawing before it shows the first output, so
the kit takes the output with the largest part as the first. Where none stands out, it works the figure out for each output that could be the first.
If all fall on one side of the target it gives the largest. If they do not, K5 is BLOCKED and says so.

**Frames that never reached a display** went no way, so they are in no share of `modes.csv`. `SUMMARY.md` has theirs. More than 5 in 100 of
them is a FAIL. PlayMap draws every output at one rate, so a second display with a lower rate drops frames by design and fails K5 so: its GPU
time is still given. Where PresentMon says of no frame that it was shown, the line is BLOCKED.

**Output 0** in `modes.csv` and `outputs.csv` is every output together. PresentMon tells one OpenGL window from another only where the graphics
driver gives it a swap chain of its own. Where it does not, one frame that was composed is still a FAIL, but no file says on which output.
The kit then asks Windows how many output windows PlayMap has open, to know how many parts make one frame. Where Windows does not say, K5 is
BLOCKED. An output opened or closed while the kit watches ends the line.

In `outputs.csv` a numbered output's `gpu_ms` is only the part that fell to it, never a whole frame. The whole is in `SUMMARY.md`.

## Reading `legs.csv`

- An empty cell is a figure nobody gave. It is never a zero.
- Where the line is BLOCKED, every measured cell is empty. The rows say only how far it came. The numbers are in the raw folder.
- The warm-up, reading 2 of K1, has its numbers and `counted` says no. It is in no figure of the line.
- `output_late_10s` is the late pictures in the last 10 seconds of the reading, not in all of it. It and the other columns that make no
  figure of `SUMMARY.md` can be empty in a reading that counts.
- `decoders` is the films still playing at the end of the reading.

## What it cannot see

- **Another maker's show program, or an AGMessage on another port.** The first question, answered by the person, is the only cover.
- **Mains power that comes and goes between two looks.** The kit looks every 2 seconds, and before and after each reading.
- **A film that stopped and began again inside a reading.** The films are counted at the start of the work and at the end of the reading.
- **The power of each line.** `hardware.json` has the power as it was before the last line. A line that says PASS was on mains power at
  every look, whatever that says.
- **A name it does not know.** The finished folder is searched for this computer's own names and addresses, for any address, path, link
  or key, and for nothing else. That is why a person reads it. A user or computer name that is also a word of the kit's, or of what the
  makers call the processor, the graphics card or the Windows edition (`Ada`, `Core`), is found only in a path: elsewhere it is the
  hardware's.
- **A window closed in the middle of a line.** Windows ends the kit's programs then, but a folder `lab-kit-` and eight letters or digits
  can stay in the temporary files. It holds the keys of a PlayMap that no longer runs. Delete it.

## What is proven, and where

- **On every push, on Linux and on Windows** (`tools/lab-kit/selfcheck.ps1`, on Windows in PowerShell 5.1 and in 7): the table of lines,
  what may be in a finished folder, the questions to the show programs (against stand-ins), the reading of every figure, and the run itself,
  against made-up readings and stand-in programs.
- **On every push, on Windows, with the kit as you get it** (`tools/lab-kit/build.ps1`, `run-in-ci.ps1`): what is in its folder, and a whole
  run on a computer with no graphics card, where every line has to be NOT RUN with its reason and nothing may start. The bench has to refuse
  a display that is not there, and to draw its picture and flash no faster than it is told, and PlayMap's windows have to be of the class the kit counts.
  PresentMon is asked for its own columns, which have to be the ones the kit reads.
- **Only on a real computer**: every figure, Windows' question about PresentMon, Windows' own warnings, and anything that needs a graphics card.

If the build's computer does not let PresentMon record, the job says "not proved" about its columns and goes on. Then the first K3 on a real
computer is what reads them: a column that is not there makes the line BLOCKED, never a figure of zero.

From a checkout, `tools/lab-kit/selfcheck.ps1 -Folder <finished folder>` checks a finished folder again, before it is committed or after.
