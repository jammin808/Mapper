# Calibration truth PlayMap did not make

Pictures of PlayMap's scan patterns on walls whose shape and place are known exactly, made by programs of other authors, and the
truth to judge a scan's answer by. PlayMap's own simulators share the solver's camera model and ray caster, so half a pixel or a
swapped axis that both get wrong cancels out there and never shows. Here it does.

| File | What | Who reads it |
|---|---|---|
| `patterns.png` | the 30 patterns of a robust scan at 256 × 160, one above the other, written by the scan's own code | the maker |
| `given/<set>.png` | what a 320 × 240 camera saw of each, one above the other (`box-moved.png`: the 14 row pictures alone) | the solver |
| `given/<set>.json` | what an operator would have measured or typed in, and the stage's model | the solver |
| `truth/<set>.json` | which wall point each projector pixel lights and which surface point each camera pixel sees | the judge alone, once the answer is in |
| `make_truth.py`, `requirements.txt` | the maker and the packages it runs on | a person, by hand |

The tests are `tests/PlayMap.Engine.Tests/Calibration`. They copy `given` away from `truth` and solve from the copy, and they download
and run nothing of what is named below.

## The sets

`box`, an angled box before a wall on a floor; `box-lens`, the same through a lens that bends; `box-moved`, the same after the camera was
knocked 40 mm sideways, for the row pictures; `curve`, a wall of 3.5 m radius; `flat`, a wall met at an angle; `square`, a wall the
projector meets squarely, with no lens shift. The picture is about 3 m wide, 4 to 5 m from the projector.

**How the truth is stated.** As points and not as angles or focal lengths, so nobody has to agree with anybody's order of them. Millimetres,
right-handed, Z up and Y away from the audience: on purpose not PlayMap's metres and Y up. Pixels run right and down from the top-left
corner of the picture, so the first pixel's centre is 0.5, 0.5. Each `projector` row is a pixel, the wall point it lights, and the point
the same light passes half a metre nearer; each `camera` row is a pixel and the surface point it sees, leaving out pixels within 1.5 px of
an edge between two surfaces. `cameraAsBuilt` and `projectorAsBuilt` are for a person to read.

**What `given` gives away.** The camera's zoom when it counts as calibrated, its lens, where the camera and the projector stand, and the
lens shift are exact, as an operator's tape measure and the data sheet would have them, and `exact` in each file lists them. The guessed
zooms are 7 and 8 % off. The projector's aim is nobody's to measure and is not given.

**What the pictures leave out.** Light from the projector alone, with no bounce from wall to wall; a sharp projector and a sharp camera; no
noise and no room light, which the tests add. Each pattern goes through a 2.2 power before it is projected, as a projector sends it, and
the camera is linear, so the stripes reach the decoder bent.

**What they do not check.** The sign of the lens's k2: a solver with it turned round passes every mark. k3 is nought. A real lens, focus, a
phone's own processing and a hall are not in here.

## Making them again

Only when the patterns change, which the tests say in so many words. First `patterns.png`, then the pictures, about three minutes on four cores in all:

    PLAYMAP_WRITE_FIXTURES=1 dotnet test tests/PlayMap.Engine.Tests -c Debug --filter "FullyQualifiedName~TruthFilesTests"
    python3.13 -m venv /tmp/truth
    /tmp/truth/bin/pip install --require-hashes --only-binary :all: -r tests/fixtures/calibration-truth/requirements.txt
    /tmp/truth/bin/python tests/fixtures/calibration-truth/make_truth.py

`make_truth.py --check` makes them and compares them with what is here instead of writing. The noise of the renderer is seeded, so one
machine makes the same pictures each time; two machines may differ by a level of 255 here and there. The maker refuses to write
anything unless OpenCV, asked where each of the truth's points lands, agrees with the renderer to 0.01 px on every one of them, and the
projector's light lands where OpenCV says to a quarter of a pixel.

| Package | For | Licence |
|---|---|---|
| Mitsuba 3, 3.10.0 | the walls, the light, the camera: its `projector` is its perspective camera run backwards | BSD-3-Clause |
| Dr.Jit 1.6.0, nanobind-backend 1.0.0 | what Mitsuba runs on | BSD-3-Clause; BSD |
| OpenCV 5.1.0.95 (opencv-python-headless) | the lens's bend, and the check on the renderer | Apache-2.0 |
| NumPy 2.5.5 | the arithmetic between them | BSD-3-Clause, with parts under 0BSD, MIT, Zlib and CC0 |

None of it is shipped with PlayMap or needed to build or test it. The pictures, the truth and the script are the project's own work.

A set made wholly by others exists: "Simulated structured light 3D scanner datasets" (https://zenodo.org/records/17826191, CC BY 4.0). It
is not used: 2.1 to 7.4 GB a file, with stripes six pixels wide in six steps, which are not PlayMap's patterns.
