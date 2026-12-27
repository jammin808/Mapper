"""Makes the pictures a camera takes of a projector's scan, and where every pixel of both really is, without PlayMap.

Mitsuba 3 projects PlayMap's own patterns (patterns.png) onto a scene and photographs it; OpenCV lays a lens's distortion on one of the
sets and checks every point before anything is written. No test runs this: the committed pictures are the fixture. See README.md.

    python make_truth.py            make every set again and write it
    python make_truth.py --check    make every set again, write nothing, and compare it with what is here: pictures to a level, numbers exactly
    python make_truth.py box flat   only these sets

The world is right-handed, Z up, Y away from the audience, in millimetres. A pixel's coordinates run right and down from the top-left
corner of its picture, so the first pixel's centre is (0.5, 0.5); OpenCV puts it at (0, 0), and every call into it takes the half off
and puts it back."""
import json
import os
import sys

import cv2
import mitsuba as mi
import numpy as np

mi.set_variant("scalar_rgb")
from mitsuba import ScalarTransform4f as T  # noqa: E402  (the variant decides what this name is)

HERE = os.path.dirname(os.path.abspath(__file__))
PW, PH = 256, 160          # the projector's raster, and the patterns'
CW, CH = 320, 240          # the camera's
ROWS_FROM = 16             # frames 0 to 15 are white, black and the column pictures; 16 to 29 the row pictures
PAD = 60                   # dark rows above and below the projector's raster: what the lens shift moves it through
SAMPLES = 64               # rays a camera pixel
WHITE = 0.75               # where the brightest 0.2 % of the white picture land, of the camera's full scale
GAMMA = 2.2                # what a projector does to a level before it is light
NEARER = 500.0             # the second point on every projector pixel's light: this much nearer the audience
AGREE = 0.01               # Mitsuba and OpenCV must put every point on the same pixel to this, or nothing is written
STAGE = np.array([[1, 0, 0], [0, 0, 1], [0, -1, 0]], float)   # this world's axes in the stage's (X right, Y up, Z to the audience)

LENS = [-0.12, 0.02, 0.005, -0.004, 0.0]   # OpenCV's order: k1, k2, p1, p2, k3
CAMERA = dict(at=[-1700, -4900, 2100], aim=[0, -300, 1200], up=[0.02, 0, 1], fov=46.0)
PROJECTOR = dict(at=[900, -4600, 1500], aim=[100, -300, 1250], up=[-0.03, 0, 1], fov=38.0, up_rows=25)
WALL_CAMERA = dict(at=[-1500, -4800, 1750], aim=[0, 0, 1400], up=[0.02, 0, 1], fov=46.0)
SETS = {
    "box": dict(surfaces="box", camera=CAMERA, projector=PROJECTOR),
    "box-lens": dict(surfaces="box", camera=CAMERA, projector=PROJECTOR, lens=LENS),
    # The camera knocked 40 mm after the last column picture: only the row pictures, at the exposure of "box".
    "box-moved": dict(surfaces="box", camera=dict(CAMERA, at=[-1660.63, -4895, 2095], aim=[25, -300, 1195]), projector=PROJECTOR,
                      rows_only=True, exposure_of="box"),
    "curve": dict(surfaces="curve", camera=dict(at=[-1300, -4700, 1750], aim=[0, 0, 1400], up=[0.02, 0, 1], fov=52.0),
                  projector=dict(at=[700, -4200, 1100], aim=[150, 0, 1350], up=[-0.03, 0, 1], fov=42.0, up_rows=25)),
    "flat": dict(surfaces="flat", camera=WALL_CAMERA,
                 projector=dict(at=[700, -4200, 1100], aim=[150, 0, 1350], up=[-0.03, 0, 1], fov=38.0, up_rows=25)),
    "square": dict(surfaces="flat", camera=WALL_CAMERA,
                   projector=dict(at=[100, -4200, 1350], aim=[100, 0, 1350], up=[0, 0, 1], fov=38.0, up_rows=0)),
}
WORDS = {
    "box": "a wall at y = 0, a floor at z = 0, and a box 1000 x 700 x 1800 centred on (150, -1100, 900), turned 33 degrees about z",
    "curve": "the inside of an upright cylinder of radius 3500 about x = 0, y = -3500, from z = -500 to z = 3500",
    "flat": "a wall at y = 0",
}
RADIUS = 3500.0


def focal(width, fov):
    return width / 2 / np.tan(np.radians(fov) / 2)


def turn(device):
    """The device's right, down and forward in the world, as rows: what a world vector is multiplied by to reach the device."""
    at, aim, up = (np.array(device[k], float) for k in ("at", "aim", "up"))
    forward = (aim - at) / np.linalg.norm(aim - at)
    right = np.cross(forward, up)
    right /= np.linalg.norm(right)
    return np.stack([right, np.cross(forward, right), forward])


def matrix(f, cx, cy):
    """OpenCV's camera matrix for a centre said in corner coordinates."""
    return np.array([[f, 0, cx - 0.5], [0, f, cy - 0.5], [0, 0, 1]], float)


def seen(device, points, f, cx, cy, lens=None):
    """Where OpenCV says the device sees the points, in corner coordinates."""
    r = turn(device)
    rvec, _ = cv2.Rodrigues(r)
    tvec = -r @ np.array(device["at"], float)
    out, _ = cv2.projectPoints(np.asarray(points, float).reshape(-1, 1, 3), rvec, tvec, matrix(f, cx, cy), np.array(lens or [0.0] * 5, float))
    return out.reshape(-1, 2) + 0.5


def surfaces(kind):
    grey = lambda v: {"type": "twosided", "b": {"type": "diffuse", "reflectance": {"type": "rgb", "value": v}}}
    wall = {"type": "rectangle", "to_world": T().translate([0, 0, 1500]).rotate([1, 0, 0], 90).scale([3000, 2000, 1]), "b": grey(0.7)}
    if kind == "flat":
        return {"wall": wall}
    if kind == "curve":
        return {"wall": {"type": "cylinder", "p0": [0, -RADIUS, -500], "p1": [0, -RADIUS, 3500], "radius": RADIUS, "b": grey(0.7)}}
    return {
        "wall": wall,
        "floor": {"type": "rectangle", "to_world": T().translate([0, -1500, 0]).scale([3000, 2000, 1]), "b": grey(0.5)},
        "box": {"type": "cube", "to_world": T().translate([150, -1100, 900]).rotate([0, 0, 1], 33).scale([500, 350, 900]), "b": grey(0.65)},
    }


def look(device):
    return T().look_at(origin=device["at"], target=device["aim"], up=device["up"])


def eye(device, width, height, fov):
    return {"type": "perspective", "fov": fov, "fov_axis": "x", "to_world": look(device), "near_clip": 1, "far_clip": 1e5,
            "film": {"type": "hdrfilm", "width": width, "height": height, "pixel_format": "luminance", "rfilter": {"type": "box"}},
            "sampler": {"type": "stratified", "sample_count": SAMPLES}}


def light(projector, picture):
    """The projector showing the picture (rows of light, 0 to 1). The raster sits in a taller dark one, which is what lens shift does."""
    tall = np.zeros((PH + 2 * PAD, PW, 1), np.float32)
    top = PAD - projector["up_rows"]
    tall[top:top + PH, :, 0] = picture
    return {"type": "projector", "fov": projector["fov"], "fov_axis": "x", "to_world": look(projector), "scale": 1.6e7,
            "irradiance": {"type": "bitmap", "bitmap": mi.Bitmap(tall), "raw": True, "filter_type": "nearest", "wrap_mode": "clamp"}}


def cast(kind, device, width, height, fov, pixels):
    """The surface point and its normal each pixel's ray meets first, by Mitsuba's own camera; None where it meets nothing."""
    scene = mi.load_dict({"type": "scene", "eye": eye(device, width, height, fov), **surfaces(kind)})
    sensor, out = scene.sensors()[0], []
    for x, y in pixels:
        ray, _ = sensor.sample_ray(0, 0.5, [x / width, y / height], [0.5, 0.5])
        hit = scene.ray_intersect(mi.Ray3f(ray.o, ray.d))
        out.append((np.array(hit.p, float), np.array(hit.n, float), np.array(ray.o, float), np.array(ray.d, float)) if hit.is_valid() else None)
    return out


def projector_points(kind, projector):
    """For every 8th projector pixel each way: the pixel, the point it lights, and the point its light passes half a metre nearer."""
    pixels = [(x + 0.5, y + 0.5) for y in range(4, PH, 8) for x in range(4, PW, 8)]
    top = PAD - projector["up_rows"]
    out = []
    for (x, y), hit in zip(pixels, cast(kind, projector, PW, PH + 2 * PAD, projector["fov"], [(x, y + top) for x, y in pixels])):
        if hit is None:
            continue
        point, _, start, way = hit
        near = start + way * ((point[1] - NEARER - start[1]) / way[1])
        out.append([x, y, *point, *near])
    return np.array(out)


def camera_points(kind, camera, lens):
    """For every 8th camera pixel each way: the pixel and the point it sees. A pixel within 1.5 of an edge between two surfaces is left
    out: which of the two it sees is a matter of the sampling."""
    f = focal(CW, camera["fov"])
    pixels = [(x + 0.5, y + 0.5) for y in range(4, CH, 8) for x in range(4, CW, 8)]
    round_it = [(0, 0), (-1.5, -1.5), (1.5, -1.5), (-1.5, 1.5), (1.5, 1.5)]
    asked = np.array([(x + a, y + b) for x, y in pixels for a, b in round_it])
    if lens:
        k = matrix(f, CW / 2, CH / 2)
        asked = cv2.undistortPoints((asked - 0.5).reshape(-1, 1, 2), k, np.array(lens, float), P=k).reshape(-1, 2) + 0.5
    hits, out = cast(kind, camera, CW, CH, camera["fov"], asked), []
    for i, (x, y) in enumerate(pixels):
        five = hits[5 * i:5 * i + 5]
        if any(h is None for h in five):
            continue
        point, normal = five[0][0], five[0][1]
        if all(abs(np.dot(h[1], normal)) > 0.98 and abs(np.dot(h[0] - point, normal)) < 15 for h in five):
            out.append([x, y, *point])
    return np.array(out)


def photograph(kind, camera, projector, picture, margin, seed):
    """The camera's picture of the scene under one projected picture, linear, with margin pixels more on every side. Only the light
    straight from the projector: nothing it lights lights anything else."""
    f = focal(CW, camera["fov"])
    w, h = CW + 2 * margin, CH + 2 * margin
    scene = mi.load_dict({"type": "scene", "integrator": {"type": "path", "max_depth": 2}, "projector": light(projector, picture),
                          "eye": eye(camera, w, h, float(np.degrees(2 * np.arctan(w / 2 / f)))), **surfaces(kind)})
    return np.array(mi.render(scene, spp=SAMPLES, seed=seed))[:, :, 0]


def through_lens(picture, camera, lens, margin):
    """The picture as the distorting lens would take it: OpenCV says where each of its pixels looks in the picture without one."""
    k = matrix(focal(CW, camera["fov"]), CW / 2, CH / 2)
    grid = np.stack(np.meshgrid(np.arange(CW), np.arange(CH)), -1).reshape(-1, 1, 2).astype(np.float64)
    at = cv2.undistortPoints(grid, k, np.array(lens, float), P=k).reshape(CH, CW, 2) + margin
    at = at.astype(np.float32)
    return np.clip(cv2.remap(picture.astype(np.float32), at[..., 0], at[..., 1], cv2.INTER_CUBIC), 0, None)


def light_lands(kind, camera, projector, seen_points):
    """Whether the light itself, not only the ray that stands for it, lands where OpenCV says: two ramps, one across and one down, are
    projected, and how bright the camera sees each against white names the projector pixel. The 95 % of the disagreement, in pixels."""
    f = focal(PW, projector["fov"])
    want = seen(projector, seen_points[:, 2:5], f, PW / 2, PH / 2 + projector["up_rows"])
    white = photograph(kind, camera, projector, np.ones((PH, PW)), 0, 0)
    across = photograph(kind, camera, projector, np.tile((np.arange(PW) + 0.5) / PW, (PH, 1)), 0, 0)
    down = photograph(kind, camera, projector, np.tile(((np.arange(PH) + 0.5) / PH)[:, None], (1, PW)), 0, 0)
    off = []
    for (x, y), at in zip(seen_points[:, :2], want):
        i, j = int(y), int(x)
        if 2 < at[0] < PW - 2 and 2 < at[1] < PH - 2 and white[i, j] > 0.2 * white.max():
            off.append(np.hypot(across[i, j] / white[i, j] * PW - at[0], down[i, j] / white[i, j] * PH - at[1]))
    return float(np.percentile(off, 95))


def model(kind):
    """The scene as the stage's imported model has it, in the stage's metres. The curve is one flat strip a degree, 0.13 mm off at most."""
    vertices, triangles = [], []

    def quad(*corners):
        n = len(vertices)
        vertices.extend([round(float(v), 6) for v in STAGE @ np.array(c, float) / 1000] for c in corners)
        triangles.extend([[n, n + 1, n + 2], [n, n + 2, n + 3]])

    if kind == "curve":
        at = lambda degrees, z: [RADIUS * np.cos(np.radians(degrees)), RADIUS * np.sin(np.radians(degrees)) - RADIUS, z]
        for d in range(20, 160):
            quad(at(d, -500), at(d + 1, -500), at(d + 1, 3500), at(d, 3500))
        return dict(vertices=vertices, triangles=triangles)
    quad([-3000, 0, -500], [3000, 0, -500], [3000, 0, 3500], [-3000, 0, 3500])
    if kind == "box":
        quad([-3000, -3500, 0], [3000, -3500, 0], [3000, 500, 0], [-3000, 500, 0])
        c, s = np.cos(np.radians(33)), np.sin(np.radians(33))
        corner = lambda x, y, z: [150 + c * 500 * x - s * 350 * y, -1100 + s * 500 * x + c * 350 * y, 900 + 900 * z]
        for face in ([(-1, -1, -1), (1, -1, -1), (1, -1, 1), (-1, -1, 1)], [(-1, 1, -1), (1, 1, -1), (1, 1, 1), (-1, 1, 1)],
                     [(-1, -1, -1), (-1, 1, -1), (-1, 1, 1), (-1, -1, 1)], [(1, -1, -1), (1, 1, -1), (1, 1, 1), (1, -1, 1)],
                     [(-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)]):
            quad(*(corner(*p) for p in face))
    return dict(vertices=vertices, triangles=triangles)


def given(one):
    """What an operator would have typed in before the scan, in the stage's metres and turns, and which of it was measured."""
    camera, projector = one["camera"], one["projector"]
    r, _ = cv2.Rodrigues(STAGE @ turn(camera).T)
    place = lambda device: [round(float(v), 6) for v in STAGE @ np.array(device["at"], float) / 1000]
    f = focal(CW, camera["fov"])
    return {
        "camera": {
            "width": CW, "height": CH,
            "fieldOfViewDegrees": round(float(np.degrees(2 * np.arctan(CW / 2 / (f * 1.08)))), 3),
            "calibratedFieldOfViewDegrees": camera["fov"],
            "lens": one.get("lens", [0.0] * 5),
            "position": place(camera),
            "rotation": [round(float(v), 9) for v in r.ravel()],
        },
        "projector": {
            "width": PW, "height": PH,
            "throwRatio": round(focal(PW, projector["fov"]) / PW * 0.93, 4),
            "lensShiftUp": projector["up_rows"] / PH,
            "position": place(projector),
        },
        "exact": ["camera.calibratedFieldOfViewDegrees", "camera.lens", "camera.position", "camera.rotation", "projector.lensShiftUp",
                  "projector.position", "model"],
        "model": model(one["surfaces"]),
    }


def text(value):
    """JSON a person can read: a name a line, and each row of numbers on a line of its own."""
    def put(v, indent):
        if isinstance(v, dict):
            return "{\n" + ",\n".join(f"{indent}  {json.dumps(k)}: {put(x, indent + '  ')}" for k, x in v.items()) + f"\n{indent}}}"
        if isinstance(v, list) and v and isinstance(v[0], list):
            return "[\n" + ",\n".join(json.dumps(x, separators=(",", ":")) for x in v) + "\n]"
        return json.dumps(v)
    return put(value, "") + "\n"


def make(name, plan, exposures):
    one = SETS[name]
    kind, camera, projector, lens = one["surfaces"], one["camera"], one["projector"], one.get("lens")
    lit, saw = projector_points(kind, projector), camera_points(kind, camera, lens)
    fp, fc = focal(PW, projector["fov"]), focal(CW, camera["fov"])
    centre = PH / 2 + projector["up_rows"]
    off = max(np.abs(seen(projector, lit[:, 2:5], fp, PW / 2, centre) - lit[:, :2]).max(),
              np.abs(seen(projector, lit[:, 5:8], fp, PW / 2, centre) - lit[:, :2]).max(),
              np.abs(seen(camera, saw[:, 2:5], fc, CW / 2, CH / 2, lens) - saw[:, :2]).max())
    if off > AGREE:
        raise SystemExit(f"{name}: Mitsuba and OpenCV put a point {off:.4f} px apart: nothing written")
    plain = saw if not lens else camera_points(kind, camera, None)
    lands = light_lands(kind, camera, projector, plain)
    if lands > 0.25:
        raise SystemExit(f"{name}: the light lands {lands:.3f} px from where OpenCV puts it: nothing written")
    margin = 40 if lens else 0
    frames = []
    for i in range(ROWS_FROM if one.get("rows_only") else 0, len(plan)):
        picture = photograph(kind, camera, projector, (plan[i] / 255.0) ** GAMMA, margin, i)
        frames.append(through_lens(picture, camera, lens, margin) if lens else picture)
    if "exposure_of" in one:
        exposure = exposures[one["exposure_of"]]
    else:
        exposure = exposures[name] = float(np.percentile(frames[0], 99.8))
    strip = np.clip(np.round(np.concatenate(frames) / exposure * WHITE * 255), 0, 255).astype(np.uint8)
    # A tenth of a millimetre is under a hundredth of a pixel of either picture.
    tenth = lambda v: int(v) if (v := round(float(v), 1)) == int(v) else v
    rows = lambda points: [[tenth(v) for v in p] for p in points]
    device = lambda d, w, h: {"width": w, "height": h, "stands": d["at"], "aimsAt": d["aim"], "up": d["up"], "horizontalFieldOfViewDegrees": d["fov"]}
    truth = {
        "world": "right-handed, Z up, Y away from the audience, millimetres; pixels right and down from the picture's top-left corner",
        "scene": WORDS[kind],
        "cameraAsBuilt": {**device(camera, CW, CH), "lens": lens or [0.0] * 5},
        "projectorAsBuilt": {**device(projector, PW, PH), "rasterMovedUpRows": projector["up_rows"]},
    }
    if one.get("rows_only"):
        truth["pictures"] = "the row pictures alone, taken after the camera was knocked; the points are the set's it was knocked in"
    else:
        truth["projectorPoints"] = "pixel x, y; the wall point it lights; the point its light passes 500 mm nearer the audience"
        truth["cameraPoints"] = "pixel x, y; the surface point it sees"
        truth["projector"] = rows(lit)
        truth["camera"] = rows(saw)
    print(f"{name}: OpenCV within {off:.5f} px of {len(lit)} projector and {len(saw)} camera points; the light within {lands:.3f} px (95 %)", flush=True)
    return strip, truth, None if one.get("rows_only") else given(one)


def said(path, words, check):
    if not check:
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(words)
        return
    with open(path, encoding="utf-8", newline="") as f:
        if f.read() != words:
            raise SystemExit(f"{os.path.relpath(path, HERE)} is not what this script writes")


def main(arguments):
    check = "--check" in arguments
    names = [a for a in arguments if not a.startswith("--")] or list(SETS)
    strip = cv2.imread(os.path.join(HERE, "patterns.png"), cv2.IMREAD_UNCHANGED)
    if strip is None or strip.dtype != np.uint8 or strip.ndim != 2 or strip.shape != (30 * PH, PW):
        raise SystemExit("patterns.png is not 30 pictures of 256 x 160 in 8-bit grey: the test that writes it says how")
    plan = strip.reshape(-1, PH, PW).astype(float)
    exposures, worst = {}, 0
    for name in [n for n in SETS if n in names or any(SETS[k].get("exposure_of") == n for k in names)]:
        pictures, truth, told = make(name, plan, exposures)
        path = os.path.join(HERE, "given", name + ".png")
        old = cv2.imread(path, cv2.IMREAD_UNCHANGED) if os.path.exists(path) else None
        if old is not None and old.shape == pictures.shape:
            apart = np.abs(old.astype(int) - pictures.astype(int))
            worst = max(worst, int(apart.max()))
            print(f"  {name}: {int((apart > 0).sum())} of {apart.size} pixels differ from the ones here, by {int(apart.max())} level(s) at most")
        elif check:
            raise SystemExit(f"{name}: there is no picture here to check against")
        if name not in names:
            continue
        if not check:
            cv2.imwrite(path, pictures, [cv2.IMWRITE_PNG_COMPRESSION, 9])
        for folder, value in (("truth", truth), ("given", told)):
            if value is not None:
                said(os.path.join(HERE, folder, name + ".json"), text(value), check)
    if check and worst > 1:
        raise SystemExit(f"the pictures differ by {worst} levels: not the ones here")


if __name__ == "__main__":
    main(sys.argv[1:])
