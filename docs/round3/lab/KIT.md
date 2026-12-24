# The lab kit (E4)

`tools/lab-kit` measures on one Windows laptop what that laptop can answer, and gives every other line of `docs/round3/PLAN.md` §7 its
reason. A person starts it with `lab-kit.cmd` when no show runs, answers its questions, reads the folder it writes and commits it.

**So far:** it lists the computer, says for each line why it will or will not run, and has the code for K1 and K2, what PlayMap costs at
process class HIGH and at NORMAL, alone and beside a full load (K2 with the desk in front). K3, K4, K5 and L4 say that this version cannot
run them yet. No K1 or K2 figure from a graphics card has been taken: that needs the show laptop.

## Two defaults, taken because nobody has said otherwise

- A finished folder goes into `docs/round3/lab/records/`, under the name the kit gave it. Its sibling that ends in `-raw-DO-NOT-COMMIT`
  is never committed.
- K5 will watch whichever PlayMap the person has open, not armed. It does not ask for a certain project.

Which computers exist (O7) is not answered either. The kit's own hardware list says what the one it runs on is, and that decides its lines.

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
