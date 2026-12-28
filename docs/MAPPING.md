# Mapping: the stage, the site and the solve

Where things sit in PlayMap and how a projector is solved into that place. The quad on the wall, the score, the ledger and
re-solving the projector that moved are in `docs/CALIBRATION.md`; surveys and control points in `docs/FACADE.md`; scanning in
`docs/ARCHITECTURE.md` §Scanning and `docs/SCAN-MULTIVIEW.md`; camera auto-align of flat screens in `docs/ALIGN.md`. The verbs are
in `docs/wire/wall.md` and `docs/wire/facade.md`.

Round 3 makes every mapping step doable by hand, from the first setup to adjusting a scan, keeps every automatic result under the
hand's edits, and gives the common jobs guides; *Not here yet*, at the end, says what that changes here.

## The stage

The stage is the project's 3D world: metres, right-handed, +Y up. Surfaces place their meshes with a transform (position, rotation
vector, scale); projectors, cameras and viewpoints have a pose (optical centre and rotation) and their optics. Mesh files are never
rewritten by a placement: a surface carries it. A pixel quad is drawn in its projector's raster rather than on a mesh, so no
stage move touches it.

A stage can be brought in from a designer's drawing (MVR) as a proposal a person takes in whole or in part: `docs/DRAWING.md`.

`STAGE STILL` writes pictures of the stage, for a pitch or a crew's briefing, as PNG files of 1920 × 1080 in the show folder's
`stills/`: from the front, from the side and above, and from the audience (a viewpoint named, else the project's first, else the
front of the stage). The front is +Z, or the side the viewpoint looks from, and the set's words say which. The content is what MAP
shows at that moment on the show's clock: under BLACKOUT the content still shows, under FREEZE the live moment shows, and during a
test pattern the pattern shows. A clip or an image is drawn as the show maps it; a generated picture (a test card, a gradient), a
playlist's too, is made at the shape of its screen, and a card names that screen; the size it prints is the drawing's, not the
screen's. Two screens on one playlist share its picture while it changes from one item to the next, and a screen with an effect of
its own shows the picture an output made of it, where one draws it. A screen with no content is one dark blue-grey however far back it hangs
(lighter where it lies flat, as an LED floor does), and lighter than the background and than the show's black. `CREW` leaves all content out, draws every screen blue, the projectors' lines whole, over what
stands in front of them, and a grid on the floor, a line a metre to two beyond the stage (a line every 10 m on a stage over 80 m).

A projector's lines go from its lens to the four corners of its light on the screen it is aimed at, and round that light where it
lies on the screen: straight on a flat one, turned or not, and bent on a curved one. The screen it is aimed at is the one the middle
of its raster lights, so a shifted lens is right too, or the one lit nearest to that middle; a projector over two screens is lined
on one. Light that goes past the screen's edge is lined as far as the screen would reach were it larger. Where a projector lights no
screen, its lines end at the depth of the stage's middle. In the audience's picture they can run out of it.

**A still shows where things are and what is on them. It does not show brightness, the projectors' light and blend, or shadows.**

A piece with no content is drawn in its own colour under a light that belongs to the picture and not to the show: from the front,
above and a little to one side, less with every metre behind the front, so the wall is darker than the stage before it. It never
burns a white piece out: its sides stay apart. A flat face looks flat also where the drawing shares corners between faces. A thin
dark line runs where one thing stands before another. The floor lies at the picture's floor, under the lowest piece framed, and goes
out into the background 3 m and half the stage's width beyond it; it is no part of the drawing and hides nothing.

What the pictures frame is worked out and never decides what is drawn. It is every piece with content or the tag `screen`, and of the
others those that stand with them: no farther across the floor than the screens are wide (at least 4 m, at most 12), no more than 2.5
times as wide and 1.25 times as high; a deck, low under the screens, may be five times as wide. The hall, its floor and the bar at the
far end are not in it. What stands or hangs over the framed ground, no more than a quarter of its width beyond it (2 to 4 m) and up to
twice as high, is the stage's own rigging: its towers and trusses are whole in the pictures too, and what is framed stays the same. A truss
that reaches farther counts as the hall's and can be cut.

A drawing with one layer brings the deck in as one surface with its hall, and by the rule above that surface is no part of the stage.
Where the pictures would frame the screens and nothing else, the separate pieces of the other surfaces are taken one by one in its place:
near the screens, those that stand within 1 m of each other from the screens out, so the deck, its lectern and its towers are framed
whole and the chairs in front of it are not.

The floor is at 0, or at the lowest framed point where that is under 0 or far over it (8 m, and one and a half times the framed
height), as in a model measured from the street; the set's words say so. From the front and from the side a `CREW` picture stands
far enough back to hold the projectors and their lines too, but for one that would put it more than three times as far; the
audience's is a seat's view and does not. What stands in front of the framed stage is cut away, the lines and the grid are not. A
low ceiling can still cover the picture from the side, and a gauze or any see-through piece with no content is drawn as a dark solid
that covers what is behind it: hide it. On a building set at an angle the front can be up to 45° off: turn MAP's view, press
*Viewpoint from this view*, then the viewpoint's *Picture from here*. That viewpoint sees all that MAP's view did, and on a tall
view more at the sides.

The models reach the graphics card a few at a frame before the first picture, and then the test cards are painted, one a frame.
While a picture leaves the node (a window, an NDI or other sender, LEDs) a model of more than about 100,000 triangles that nothing
shows yet is left out, and the set's words name it: taking it in would hold the frame. It is drawn when MAP's 3D view or an output
shows it already, or once nothing is being sent.

## The site frame

A surveyed site puts the stage in a coordinate system (`Stage.Site`): `EPSG:<code>` or `LOCAL`, a grid origin (E, N, H in metres,
held in double), a rotation, a grid scale and the venue's mains frequency. A grid point becomes a stage point by

```
dE = E − E0, dN = N − N0, a = rotation, k = grid scale
x = (cos a·dE + sin a·dN) / k      y = H − H0      z = −(−sin a·dE + cos a·dN) / k
```

so +X is grid east turned by the rotation, +Y up and +Z grid south, and `SiteFrame.ToGrid` is the exact inverse. Every geometry
reader takes `GeometryReadOptions` (the file's unit, Z-up or Y-up, the frame) and rebases each point in double before narrowing it
to float: OBJ and PLY as they parse, glTF, LAS and XYZ once read (clouds stay in double). A facade 5.4 million metres north of its
grid's origin therefore keeps its millimetres, where a float there steps 0.5 m. A site is at most 2 km across, and a file whose
points lie more than 2 km from the site's origin is refused (it is in another system, or local). Earth curvature (0.8 mm at
100 m) is ignored.

The first georeferenced import, or the first control points, set the origin at their centre rounded to 10 m; `SITE ORIGIN` sets it
by hand. The first origin moves nothing: the stage's coordinates are taken as relative to it. Moving it later is one edit that
moves everything placed in stage coordinates by the same rigid move (`StageMove`) — surfaces, the zeros of stage drawings, projectors,
cameras, viewpoints, pins, position priors, the calibration ledger's poses and LED fixtures placed in the world — so every grid position and every
pin's reprojection is kept. Control points and the thinned clouds of surveys are kept in grid coordinates, so they stay exact
whatever the frame becomes; pins and priors bound to a control point are re-derived from it in the same edit.

## Solving a projector from pins

A pin pairs a stage point with the projector pixel that lights it. `PROJECTOR SOLVE` fits the pose and the unlocked optics
(`PoseSolver`): closed forms (DLT with six or more pins, PnP with four when the optics are locked), RANSAC to flag a bad pick, then
Levenberg–Marquardt on the inliers. Locks hold what the pins cannot carry: `LOCK SHIFT|FOCAL|DISTORTION|NONE` for this solve and
after it. Pins on one plane hold the lens shift and the distortion; distortion is fitted from 10 pins. Each pin's residual and
inlier flag come back in pin order, and the calibration ledger records the result with its score (docs/CALIBRATION.md).

A pin may be bound to a surveyed control point (its `controlId`) instead of taking its stage point from a click on a model: the
point is then exactly where the surveyor shot it, re-derived whenever the site or the point moves. Setting a bound pin away from
its point is refused, and a solve refuses a bound pin that is not at its point, with the `SET` line that puts it there.

## The long throw

At 50–150 m a projector's pins cannot tell zoom from distance: on a flat facade seen head-on not at all, and with 2 m of relief
only to a few percent in zoom and metres along the axis while the picture still lands within 1.5 px. `PROJECTOR PRIOR` gives the
solve what it cannot see:

- the lens: `THROW <ratio> [±<pct>]` (±2 % by default), so the focal length f₀ = throw × raster width;
- the position: `AT <control point>` or `AT <x> <y> <z>` (±5 cm by default).

A prior is a residual row beside the pins' (`PosePriors`): r_f = σ_px·(f − f₀)/σ_f and r_C = σ_px·(C − C₀)/σ_C, with σ_px the noise
the pins are weighed against (1 px for hand pins, 0.3 px for a camera's dots). Only the refinement sees them, so a solve with no
prior is bit for bit the solve it always was.

The path a facade takes is:

1. **The lens prior** from the projector's datasheet (`PROJECTOR PRIOR <projector> THROW 3.02 ±2`), and the position prior when
   the projector's lens was surveyed.
2. **Pins on control points**: 8 to 15, spread over the picture and over the facade's depth.
3. **The solve.** `PROJECTOR SOLVE` (`LongThrowSolve`) first solves from the pins and the position prior. When its own information
   says the pins cannot carry the zoom (the focal's σ above 10 %), the zoom is locked at the lens prior and the solve runs again;
   the words say "the pins cannot tell zoom from distance" when the weakest direction lies along zoom and the along-axis distance
   (its share above 0.7), else "the pins cannot carry zoom". Without a lens prior the solve is kept and named weak, with the lines
   that fix it. Otherwise the lens prior joins the solve as a row. A lock the lens put there is asked again at the next solve
   without a `LOCK` word (more pins or more depth free it); an operator's `LOCK FOCAL` keeps the projector's own focal, and the
   lens prior then has nothing to weigh.
4. **Read the wall first.** The reply's `uncertainty` comes from the solve's own information matrix with the priors' added:
   `wallPx` (how far the picture could be off on the wall, p95 over the raster at the pins' depth), then `axisM` and `lateralM`
   (the projector's position along its axis and across it), `focalPct`, the condition and the weakest direction. STATE and the
   calibration score carry the same uncertainty. `locked` names the focal the lens locked; `priorsUsed` names the priors that
   shaped the solve.

`CALIBRATION RESOLVE` from pins runs this same solve; from a camera, the optics are held and a position prior joins the camera's
dots as rows, weighed against their 0.3 px.

## Scans placed on the stage

A structured-light scan through a calibrated camera bridges into the stage's model as it is placed: every visible surface on an
imported mesh, through its transform (`BridgeModel`), never a mesh file's raw coordinates. Decoded camera pixels ray-cast into that
model give thousands of 2D↔3D pairs per projector for `PoseSolver`. With no such model, or an uncalibrated camera, the scan
self-calibrates in the camera's frame and is carried into the stage by the camera rig's pose.

**What a scan from one place can and cannot know.** It says its doubt beside its answer, before `SCAN APPLY` (the wizard, STATE's scan
message and, once its surfaces were suggested, its `qualityWords`, `scan.json`) and after (the reply's `doubt`, the score, preflight), and it
is applied all the same: only a person decides. The assistant's explanation of a scan does not carry the doubt yet.

It says a doubt of:

- *A flat wall, or nearly, with no model of the stage* (`zoom`): however well the picture fits, for a flat wall has more than one answer. It
  is asked of the surface found, and of what was read as well: a wrong answer bends the wall it finds, and the pictures the camera and the
  projector have of it are still one plane's. On the grid all of 1,110 such walls were said, where asking the surface alone let a few in a
  thousand by, the worst of them 288 pixels off (docs/ROADMAP.md). Zoom and distance are not known, and whatever stands in front of the wall
  is hit wrongly. Give it the stage's model, or put something that stands out from the wall in the picture.
- *A flat wall the projector meets squarely*, model or not (`zoom`): the same. Measure the projector's distance or its zoom.
- *A zoom told too loosely on any other surface* (`zoom`, in words of its own): the picture is small in the camera or read roughly, or a
  lens shift, the camera's zoom or its place is not as typed. Such an answer may be right. Fill more of the camera's view with the picture,
  or measure the projector's distance.
- *A camera nobody calibrated* (`camera`): zoom and distance are a guess, always said. A scan that places such a camera marks it calibrated,
  for a re-solve and a scan into the model go through a placed camera, and keeps "zoom guessed" beside it (`opticsGuessed`), so the next scan
  through it says so too, until views solved together have measured the zoom, or a person who has measured it presses *Zoom measured* on the
  camera, or types `SET <camera> opticsGuessed false`. That vouches for the place too: a scan into the model believes both. Views measure it
  only when they see the light of two projectors or more, from places a fifth of the distance to the wall apart or more, on a surface that
  is not flat, and their own solve holds the zoom to 1.5 % once the noise is smoothed out of the surface. Views from one place, a hand's
  breadth apart, of a flat wall or of one projector leave the guess, the doubt and the score as they were.
- *A picture that shares too little with the first projector's* (`distance`): of several projectors scanned at once with no model, each
  takes its distance from the first one named in the scan and from no other, so one whose picture shares little of the camera's view with
  the first's may be right in itself and stand metres wrong. In a row of three or more the far ones do not reach the first, however well
  each overlaps its neighbour: give the stage's model, or scan them so that every picture overlaps the first.
- *Too little read* (`little`): too few points to judge the answer by.
- *The camera or a projector moved while the patterns ran* (`moved`). The columns are then read from one place and the rows from another, and
  the fit can be perfect all the same, so this is not worked out from the answer: a picture with marks all over it is shown before the
  patterns and again after them, and the two are laid over each other mark by mark: once as they are, and once with the wall's own bricks and
  paint taken out, for those stand still when the projector alone is knocked. A move of half a projector pixel or a third of a camera pixel,
  whichever is the larger, is said with how far it was, and the scan is C at best. On an object that stands in front of a wall a move of up
  to two and a half times that can go unsaid, and the size told can be under half the true one; with several views, `SCAN DROP` of that view
  is the line offered where every projector it saw keeps a view in which nothing moved, and else "scan that view again". A phone's scan stops
  by itself for a move of more than a camera pixel, and says a smaller one, of half a pixel or more, in this way.
- *The picture changed while the patterns ran* (`changed`): the marks are gone from where they were, so something moved a long way, or stood
  in the light at one end of the scan and not at the other. A person who walked through and left is no doubt.

  What could not be judged is no doubt and is not passed as still either: the finished scan's words, and the wizard's line above Apply, begin
  it "standing still:", and so do the last words of the score once the scan is applied, wherever the score is read; the grade is no lower for
  it. That is said when the camera sent no picture after the patterns, when it sees too little of the projector's, when it is so coarse that a
  move of more than a projector pixel would not show, when the projector's light does not stand out enough from what is on the wall, when an
  output was switched off, resized or blacked out before its last look (the patterns are all taken by then, so the scan is done), of the time
  between two projectors of a folder of photographs, or of a phone that did not look again, and of a projector between two views
  (`docs/SCAN-MULTIVIEW.md`).

  A lamp switched on or off, house lights that go down or come up and a camera that changes its exposure are no move, in a room up to twice as
  bright as the projector's white. A brighter one burns the camera's picture out, and a change of light there can read as `changed` or as a
  small move. A lens that focuses anew can be read as one: edges spread by three camera pixels more than before were read as 0.1 to 0.7 of a
  pixel, and a lens that zooms as it focuses did move the picture. Lock the camera's focus. A stand that sways by a fifth of a pixel or more,
  lamps that lie on the wall in deep standing bands, and a video as bright as the scan from an output that is not in it can be read as a small
  move as well: hold the camera firm, and black the outputs you leave out, for the scan darkens only its own.
- *A lens shift nobody typed, a lens left out, a camera or projector that moved between the pictures* (`disagrees`), when part of the picture
  then disagrees with the rest. Often it does not: below. With no model it takes a quarter of a pixel shared by neighbours on the surface, as
  a right answer leaves far less. Into the model there is one more cause: *something stands there that the model has not*, a lectern or a
  person. The rest of the answer is then as good as ever, and where the solve threw out one part of the picture and the rest agrees, the
  words say which part. Into the model a fainter mark counts too: *what the answer does not fit runs smoothly across the picture*, neighbour
  like neighbour, as noise does not. That is what a camera's zoom, a place or a lens told wrong leaves once the projector has been moved to
  hide it.

It cannot see, and **says nothing of**, a mistake that looks just like another depth or another place of the projector. The fit is then as
good as a right answer's, and the grade can be A:

- *A lens shift nobody typed that runs along the line from the camera to the projector*: vertical shift with the camera above or below the
  projector, sideways shift with the camera beside it. Without a model, a shift of a twentieth of the picture's height put it 5 projector
  pixels off on a box. Into a model whose surfaces do not all lie in one plane the scan finds the shift itself; into a single wall it
  cannot, and holds the shift the project has. "Taken as given" then names it, and nothing else does: no doubt is raised. With the projector
  straight below its picture and vertical shift nobody typed, the picture was right to a hundredth of a pixel on the wall and the zoom wrong
  by 10 % for a shift of 5 %, 18 % for 10 % and 34 % for 20 %, which is 1.5, 2.5 and 4 pixels off half a metre in front of the wall.
- *The projector, or the camera, knocked during the scan*: a projector moved sideways 40 mm was 3.5 to 5 pixels off, model or not, and into
  the model so was a camera lifted 40 mm; one lifted a centimetre, about 1. The answer does not show it, so the marks shown before the
  patterns and after them do (`moved`, above). What that does not see: a move under its mark, worked out to be 0.7 projector pixel off as a
  rule and 1.4 at worst where a camera pixel covers 1.9 of the projector's (a camera of 320 × 240 pixels, about 3 and at worst 5.7; the words
  then name how small a move would not show); a knock that springs back before the last picture; *a projector knocked between two views of one
  scan*, which is said to be unchecked (`docs/SCAN-MULTIVIEW.md` has the sizes); and *the camera and the projector moved
  together*, on one table or one truss. Between themselves nothing moved, so alone the answer is under 0.7 pixel off; into the stage's model
  it is 5 to 9.5 for a centimetre or a tenth of a degree, and mostly nothing is said. **Into a model, do not stand the camera on the
  projector's table.** The camera of a scan from a folder of photographs is judged within each projector's turn and not between two, which the
  scan says; a phone looks at each projector once more after the last one's turn, whether or not it shares its motion.
- *A calibrated camera whose zoom or lens is not what the project holds*. With no model, a zoom 2 % off was up to 1 pixel off on the
  surface, 5 % up to 2 and 10 % up to 5.2, and most were not said. Into the model no surface shows it always, a box included: of 37 scans
  each, 21 went unsaid at 2 % (up to 3.5 pixels off), 13 at 5 % (up to 8.1) and 3 at 10 % (up to 14).
- *A scan into the model through a camera that does not stand where the project says*, or with a model that is not the room: the answer moves
  with the camera, and most such answers were not said: 20 mm up to 2.1 pixels off, 40 mm up to 4.1, 100 mm up to 10.4.
- *Part of a bent lens typed wrong*: one of its terms left out or turned was 0.4 to 0.8 pixel off, half as much again half a metre nearer. A
  camera's bend of a tenth nobody typed was up to 2.4 pixels off into the model, unsaid in 17 of 36.
- *A picture read roughly*, told the truth and with no model: read to a quarter of a pixel or worse, 15 of 185 on walls that are not flat were
  wrong with no doubt, and 21 of 244 in a second set. Most are 0.5 to 1 pixel off half a metre nearer and right on the surface. One in some
  hundreds is far out: the worst anyone has measured was 38.6 pixels off on the surface and 56.9 half a metre nearer (a small box on a wall,
  the projector's zoom typed 30 % out), the next 13.5 and 18.9 (two pillars). A finer reading makes it rarer and does not end it: read to a
  tenth or better, 6 of 460, the worst 2.0 and 3.1. Let the picture fill more of the view, and type the projector's zoom as near as you can.

So the scan names what it took as it was told, in its words and above the wizard's Apply: "taken as given: the camera's zoom and lens, no lens
shift for Left, as none is typed". A lens shift the project holds is named too, whether a person typed it or an earlier scan left it there.
Check those by hand. Type the lens shift, or centre it; stand the camera and the projector on something that cannot be knocked, and not
the same thing; and look at the picture on the wall afterwards.

A flat or gently curved wall into the model is near the limit: read to a quarter of a pixel or worse it is now and then called in doubt
while it is right. "No doubt" means that none of the doubts was found, not that the answer is right. An answer of many views is not judged
(its `doubt` is absent), save that it says `camera` when nobody had measured the camera's zoom and the views did not either. It is no surer
for that: it was often half a pixel or more off half a metre nearer, with a good fit (docs/ROADMAP.md). What the views measured is worked
out once, when they are solved or read back from the project's folder, and everybody who asks reads that answer.

A scan can take more views: `SCAN START <camera> … INTO <scan>` from wherever the camera sees the light — a capture camera, a
phone, a folder a tethered camera shoots into. Every view of every projector is then solved together, anchored on the projectors'
pixels (docs/SCAN-MULTIVIEW.md): with nothing held, the result keeps the scan's own frame and scale by its anchor view's place
(where the scan's last solve put that camera); with `SCAN SOLVE <scan> HOLD <projector>…`, the held projectors stay at their stage
poses bit for bit and the solve is in the stage's frame (metric with two held) — re-solving only the projector that moved. A
single-view scan is placed by its camera (bridged into the model when the camera is calibrated), so the views added to it inherit
that placement; `SCAN APPLY` then puts the merged mesh and every solved projector not locked for the show (naming those it
leaves) on the stage as one edit, and its score names a view that disagrees with the rest (`SCAN DROP`).

A view the solve cannot fit has no error to give: every point it saw lands more than 2 projector pixels from where the rest have it. It
happens to ordinary scans, a camera whose zoom is told 8 % wrong moved two metres for one. Such a view failed. It is left out, its words
say so and why ("view v2 failed: only 0 of the 1,280 points it saw fit the rest …"), it has no `rmsPx`, and the scan is what the other
views say. A projector none of whose points fit is not solved and is not applied. A scan kept with such a solve in it is read back as not
solved, every other view and its pictures kept: `SCAN SOLVE` solves it again, and `SCAN APPLY` refuses it until then. A project
whose projector was put on the stage by such a solve, and whose own error was no number, opens with that projector not solved. Another
projector the same solve put there keeps the number the earlier build saved, which can read as a good one: solve and apply the scan again,
or check it against pins, before trusting either.

A scan's data lives in its folder, not in the project, so a site move does not reach it: a scan taken before `SITE ORIGIN` moved the
stage keeps the old frame's points. Each view of a scan keeps the site frame its place was solved in, and the scan's next view `INTO`
it, `SCAN SOLVE` or `SCAN DROP` carries its views by the move since (`StageMove.Between` the two frames) before the solve keeps the
frame by its anchor view, so the scan lands in the stage's frame now. A view placed before the site had an origin is taken as placed
in the site's frame now (the first origin moves nothing).

## Stacks

Projectors that light one picture are a stack (`StackGroup`: its members and a master). The 3D blend treats a stack as one projector
(`BlendSolver3D`): at every point a stack's weight is its master's geometry (incidence and distance), the least edge factor of its
members that see the point and their summed lumens, and every member's map gets the group's share, so stacked light adds and the
stack hands over to its neighbours as one projector.

Members placed by hand never land exactly on each other. `STACK ALIGN` fits each member's measured residual to the master's picture
from a scan that saw every member through one camera standing in one place — of a scan of many views, the view its last solve used
that saw them all, its decodes built into projector views (the smart scans of such a scan come from wherever each projector decoded
most, and camera pixels from two places do not pair) (`StackAlignment`): each member pixel the camera saw is taken to the camera,
back into the master's raster (`ViewInverse`), back through the master's own warp to the picture point its output draws there (an
operator's corner pin or lattice on the master, or a lattice it kept, is part of the picture the members land on), and from there to
where the member's render puts the same picture point (the identity when both share one model pose; through the stage's model when
their poses differ). The pairs fit a Catmull-Rom
`WarpLattice` (33 × 19 by default) — linear least squares in the node offsets, Huber-reweighted against stray decodes, a bending
penalty that leaves shifts and zooms free (a member the camera saw only in part takes the straight extension of its seen part beyond
it), conjugate gradients on the banded normal equations — and every tenth pair, held out of the fit and its reweighting, measures
the residual. A lattice whose Jacobian turns non-positive anywhere on the raster folds the picture over itself (decodes that come
back mirrored, from glass or a reflection, are consistent enough to pull it so): the fit says where (`StackFit.FoldsAt`) and
`STACK ALIGN` applies nothing. The pairs are taken back through the member's own warp, so the lattice is right under an operator's
corner pin or lattice; the fit runs off the control lane, and its result lands only while the members, their poses, optics, outputs
and warps stand as it read them. The
lattice is the member's measured correction (`MeasuredCorrection.Lattice`), drawn as the first layer
of its output's warp (`WarpField`, `WarpMeshBuilder`): before the operator's lattice and corner pin, with no shader of its own, so
the output's finished picture — what its display presents through any delay and what a send taps — carries it. It lives in the
project, so a hot backup has it with the show it mirrors. It keeps what it was fitted against (`MeasuredCorrection.FittedTo`: the
member's pose in its master's frame and both projectors' optics); `StackPoses` says when the projectors no longer stand so, and the
stack is no longer aligned until it is fitted again. A member an alignment draws through its measured warp grid is not stacked on:
that grid already registers it to its canvas. A lattice holds nothing to read from disk: align's preflight row and STATE's
`outputs[].measured` count it loaded as it stands.
`STACK MATCH` brings each member's white to the master's with per-channel gains of at most one, from the same scan's colour white
frames, through align's colour arithmetic (`StackColour`); level is left alone, because stacked light adds. Gains are never written
beside a lattice another stack fitted: the stack aligns that member first. A stack that loses a member holds, or
(`STACK FAILOVER … MATCH`) brings its blend group to the light that remains: its own members give that light already and stay as they
are, and every other output of the group dims to it (a member of another degraded stack by the light its own stack has left), through
a runtime degrade gain (`StackGains`, an `IOutputGains` composed with any other — under the hot backup's fence, so a fenced node is
black whatever it says). The gain is a fade on the leader's clock, read at the instant each frame is drawn for, and its instants move
with a step of that clock as the air's own do.

## The light plan

`LightPlan` turns the coverage analysis into light: at each sample E = derate·Φ·density²/(W·H)·U per projector (density in projector
pixels per metre on the surface, U the fall-off to the raster's corners), stacked members adding and separate projectors sharing an
overlap evenly; luminance, contrast against an ambient, pixel pitch and the lumens short of a target follow per surface.

## Coordinates on the earth

`Geodesy.cs` converts between geodetic latitude, longitude and height, ECEF and a local east-north-up frame, and projects with the
transverse Mercator by Krüger's series to sixth order in n (UTM by zone and hemisphere). `CrsInfo` knows the EPSG UTM families
(WGS 84 326zz/327zz, ETRS89 258zz, NAD83 269zz) and geographic WGS 84 and ETRS89, names a site's system ("ETRS89 / UTM zone
32N"), and reads a WKT's system from its root element's own EPSG authority (a compound system's horizontal part's) or, without one,
from a UTM name. Other systems are refused with
their words, never guessed.

A stage drawing has no place on the earth: its zero is the stage's zero, its x the stage's x, its z up, and its y the stage's −z.

## The facade guide

`SiteGuide` reads the workflow from the project: survey → control points → pins → the lens prior and the solve → stacks → blend →
score. Each step has a state (done, waiting, running, failed), words and the line that does it; the next step is the first not done.
`SITE GUIDE` answers the steps; STATE's `stage.site.next` is the live stage's next step.

## Not here yet

LAZ, the night capture profile, measured photometry and glass masks; a camera solved from its own pins; geographic
and other-zone surveys converted on import (the conversions exist; the import still refuses another system than the site's).

Round 3 adds the hand's part (`docs/round3/PLAN.md` D12, D13, §3.20; the design is `docs/round3/design/desk-workflows.md` §3, §5).
None of it is built yet. Its new rows are in the catalogue and answer "not available on this node yet".

- **A typed pose is a result** (`docs/CALIBRATION.md`'s *Not yet*). Over a pose typed by hand, `PROJECTOR SOLVE` and `SCAN APPLY`
  stage that projector's result and name the manual result it would replace.
- **A scan applied again.** `SCAN APPLY` keeps every surface's content, tags, masks and hand transforms, and every pixel quad as it
  stands, and applies every solved projector not locked for the show, but those it stages. A surface whose faces the new mesh lacks
  is kept, hidden and named in the reply, never deleted.
- **The hand, said.** `HAND <output>|<projector>|<surface>` says what a hand set over each automatic result, and `HAND CLEAR` takes
  an output's hand layer back to rest. A step that writes a value a person can also type refuses over a value typed since, naming
  each, unless the line says `KEEP` (the hand's values stay) or `REPLACE` (the reply lists what it replaced).
- **A film on a wall, seen from a seat.** Content projected from a viewpoint is built (`SurfaceMapping.Projection`, set today with
  `SET`). Round 3 adds `VIEWPOINT FIT`, which aims a viewpoint and fits its field of view to surfaces from its eye, and
  `SURFACE MAP <surface> PROJECTION FROM <viewpoint>` as the row that sets it, so the picture reads undistorted from that seat.
- **The guides.** The facade guide's shape becomes every guide's. `GUIDE` answers the flat-screen, wall, object, facade and
  first-light guides from pure planners, each step with its state, its facts and its automatic, hand and proposed lines. STATE
  `guides` lists the guides begun, and `SITE GUIDE` stays as the facade's row.

One canvas across outputs is in `docs/ALIGN.md`'s *Not yet*; every handle by one pixel, `PIN MOVE` among them, in
`docs/CALIBRATION.md`'s.
