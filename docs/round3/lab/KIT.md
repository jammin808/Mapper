# The lab kit (E4)

`tools/lab-kit` measures on one Windows laptop what that laptop can answer, and gives every other line of `docs/round3/PLAN.md` §7 its
reason. A person starts it with `lab-kit.cmd` when no show runs, answers its questions, reads the folder it writes and commits it.

**So far:** it lists the computer, says for each line why it will or will not run, and has the code for K1 and K2, what PlayMap costs at
process class HIGH and at NORMAL, alone and beside a full load (K2 with the desk in front), and for K3, L4 and K5, which PresentMon watches.
K4 says that this version cannot run it yet. No figure from a graphics card has been taken, and PresentMon has not run on Windows: both
need a Windows computer.

## Two defaults, taken because nobody has said otherwise

- A finished folder goes into `docs/round3/lab/records/`, under the name the kit gave it. Its sibling that ends in `-raw-DO-NOT-COMMIT`
  is never committed.
- K5 will watch whichever PlayMap the person has open, not armed. It does not ask for a certain project.

Which computers exist (O7) is not answered either. The kit's own hardware list says what the one it runs on is, and that decides its lines.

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
- **K5, is the time to draw one frame inside the target.** PresentMon watches the PlayMap you have open for 60 seconds. Its figure is the
  99th percentile of the GPU time of a whole frame: PresentMon gives each output a part of it, and the kit adds the parts of one frame. The
  target (12.5 ms above 55 frames a second, else 15 ms) is provisional, so the page gives it beside the figure and it decides nothing: PASS
  says that the figure is whole and every frame shown went straight to the display.

The picture flashes white once a second, by the clock, however fast its frames come. PlayMap's bench flashes faster on its own; the kit does
not, for people who are photosensitive.

The displays are listed by where Windows has them: `first on the right` is the one nearest the main display. The numbers are the list's own,
not the ones Windows shows with Identify. The kit cannot put its number on each display. If you are not sure which is which, look at the
arrangement in Windows' display settings before you choose; if the wrong display lights up, close the window. A display that is unplugged,
mirrored or moved while a line runs ends the line.

Fewer than 95 percent of the frames recorded is BLOCKED, never a figure. PresentMon writes a GPU time it did not measure as `0.0000`, so a
zero is read as not measured. `modes.csv` has the share of each way a frame went to the display, for each output. The frame rows themselves
stay in the raw folder.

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
  or key, and for nothing else. That is why a person reads it.
- **A window closed in the middle of a line.** Windows ends the kit's programs then, but a folder `lab-kit-` and eight letters or digits
  can stay in the temporary files. It holds the keys of a PlayMap that no longer runs. Delete it.
