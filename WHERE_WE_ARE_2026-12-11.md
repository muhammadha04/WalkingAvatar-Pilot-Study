# Zenodo retargeting - chirality bug found and fixed (2026-12-11)

## What was wrong
The arms appeared above the head in all three representations. Two earlier fixes did not cure it:

1. Quaternion handedness (modes A/B vs C/D) - real, fixed, but not the cause of the raised arms.
2. Rest pose rebuilt with identity local rotations - mathematically cleaner, rendered identically.

The actual cause was in the SYNTHETIC T-POSE (`tpose_raw` in scripts/handed.py). It placed the body's
LEFT side at +X while the raw frame has forward +Y and up +Z, where right-handed chirality requires
left = up x fwd = -X. The rest pose was therefore mirrored relative to the data.

Why it hid for so long: forward kinematics reconstructs the measured marker positions either way
(3.0 mm mean), because the rest frames and the per-frame rotations are mirrored consistently. The error
only becomes visible when Unity reads bone axes off the T-pose for `AvatarBuilder.BuildHumanAvatar`:
the left-arm bone pointed to the wrong side, so the arm axes were inverted and "arms down" baked as
"arms up". The legs survived it because their bone axis is vertical, not lateral, so a lateral mirror
barely moves them. FK self-consistency is not a chirality check.

## Fix
`tpose_raw` now uses ('Left',-1.),('Right',1.). FK unchanged at 3.0 mm mean / 12.5 mm p95.

## Verification (all objective, not by eye)
- T-pose chirality: (right->left hand).(up x fwd) = +1.254 -> correct.
- Unity-space check on all six clips: (RightHand-LeftHand) and (RightFoot-LeftFoot) both project
  positive onto cross(up,fwd), which is RIGHT in Unity. Shoulder widths 0.30-0.40 m. All six OK.
- Renders zenD_R88 and zenD_L31: arms hang and swing, avatar walks away from camera, turn visible.
- Gait, measured on the exported Unity-space skeleton (NOT yet on the retargeted avatar):
  speed 0.91-1.25 m/s, stride 1.08-1.47 m, mid-stance foot slide median 1.4-4.7 cm/s,
  worst net drift of a planted foot 2.0 cm per contact. No meaningful sliding at source.

## Still open
- Foot sliding has NOT been measured on the retargeted HD Aaron avatar, only on the source skeleton.
  Retargeting onto different limb proportions can introduce sliding that is absent here.
- Head-yaw diagnostic figure (raw vs 3 Hz filtered vs thorax) not yet produced.
- Comparison against Kawabata reference recordings not yet done.
- Condition label depends on the presented window: with a 4 s post-onset window the "30 deg" clips
  present 46-49 deg. Needs a decision.
- Preliminary vs final onset definitions disagree by -450 to +67 ms. Needs a decision.
- Clips remain validated:false and are NOT approved for formal experimental use.
- MotionSource.txt is ExperimentMotion. ZenodoPreview is built but not activated.

## 2026-12-13 - head orientation defect (found by Rafi in the render)
The head was turned about 90 deg to the side in every baked clip, in all three representations.

Cause: in `frames_raw` the reference axis for the Head joint was the world vertical. The neck->head bone is
itself close to vertical (median 18.9 deg apart), so almost nothing of that reference survives projection
perpendicular to the bone, and what remained was the azimuth of the few-centimetre head-above-neck lean -
which sits about 90 deg off the shoulder line. Measured on sub_16/rec_3: head yaw minus thorax yaw
mean -89.6 deg, median -93.9 deg.

Why my earlier check missed it: I quantified head-yaw VARIABILITY (SD 3.9-11.0 deg per clip) and never the
MEAN offset. A constant rotation is invisible in an SD. Checking dispersion is not checking correctness.

Fix: Head now references the shoulder line, as Neck does. Head yaw minus thorax yaw is now
-0.5 / +0.3 / -0.7 deg on the three clips checked; FK unchanged at 2.9-3.1 mm.

CONSEQUENCE, and it is a real loss: head orientation is now tied to the thorax, so there is NO independent
head yaw in these clips. A single head marker cannot fix head rotation. Head orientation is "not measured",
not "estimated". Any head-turn anticipatory cue is absent from this dataset and cannot be studied with it.
That strengthens the case for either obtaining the authors' original MVNX/segment-orientation export or
recording our own motions.

## 2026-12-13 - HOLD dataset screened (as far as possible without the files)
HOLD (github.com/rai-opensource/hold, RAI Institute + Boston Dynamics, Oct 2026) is real and matches its
description: Vicon optical, 120 Hz, BVH, 552 trajectories (276 originals + mirrors), 576.6 min, CC BY 4.0.

BLOCKER FOR THIS STUDY: the README credits "Jonathan Foster for serving as our human performer" - one named
performer, and no document in the repo mentions subjects, participants or a subject count. 276 trajectories
from a single actor cannot carry a between-actor stimulus set; the current Zenodo selection deliberately
uses six distinct actors. To be confirmed with the authors (dkang@rai-inst.com).

Two further concerns: the locomotion was collected to cover a velocity/heading space for robot policy
training, iteratively filling policy capability gaps, which is performed locomotion rather than naturalistic
goal-directed walking; and every file was post-processed, though the described processing targets foot/ground
contact rather than torso or head.

NOT ANSWERED, because the BVH files could not be downloaded: head/neck rotation channels, approach durations
before turn onset, the left/right 30/60/90 distribution, and box-climbing suitability for step up/down.
The .bvh files are Git LFS; this session's anonymous git lane does not serve LFS objects, and the credentialed
path (add_repo access:push) was refused by the auto-mode classifier.

## 2026-12-13 - environment integration completed
- StudyConfig carries Environment (OpenSpace default / Corridor), TileSizeMeters, TileContrast,
  FloorBrightness, LightIntensity, CastBodyShadow, SkyboxResource, plus ApplyEnvironment().
- ResearcherUI has a new Environment screen (sidebar entry is automatic) with scene, floor, lighting/sky
  and a constraints panel. Rendered and checked: nothing outside the frame, no overlapping text.
- SeatedWalkingPlatform: ApplyEnvironment builds the open space when the config selects it and tears it
  down for the corridor; CreateCorridorPreview no longer builds the corridor in open-space mode. The open
  space does not call EnsureDemoShadowLight, so no cast body shadow reaches the point-light condition.
- Both assemblies recompiled 2026-12-13 14:00:42 with no errors.

## 2026-12-13 (later) - HOLD pilot stimuli built; HOLD is a pilot source, not the final library

Six clips baked to Assets/ExperimentIntegration/Resources/HoldPreview, all validated:false, NOT activated.
Built from three clean right-turn recordings plus mirrors generated here:
  30 L/R  S0_normal_walk_0  +-34.8 deg   T0 2.12 s   approach 2.12 s
  60 L/R  S5_normal_walk_0  +-59.9 deg   T0 1.70 s   approach 1.71 s
  90 L/R  u4_normal_walk    +-93.3/93.8  T0 2.37 s   approach 2.37 s

### Converter
BVH carries joint rotations, so nothing is reconstructed from marker positions: no synthetic rest pose and
no frame construction, which removes the failure modes that produced the arms-up and 90-degree-head defects.
HOLD's rest pose is a genuine T-pose. Axes verified empirically: raw +Y is forward (checked against walking
direction), so (x,y,z) -> (x,z,y) and (x,y,z,w) -> (x,z,y,-w) are correct and the figure faces +Z in Unity.
Only approximation: HOLD has four spine segments, Unity's humanoid rig has three, so the pipeline's Spine2
takes HOLD's Spine3 WORLD rotation and the Spine1-to-Spine3 bone is treated as rigid. FK error 3.3-4.3 mm
mean, 8-10 mm p95.

### HOLD's shipped mirrors are unusable - do not use data/bvh/*_mirrored.bvh
They reflect the skeleton WITHOUT renaming joints, so the bone called LeftArm sits at +X, the right side
(verified: LeftArm x is -0.178 in the original and +0.178 in the mirror). Unity reads bone axes off those
names and bakes the arms above the head with the figure facing the camera - the same artefact as before.
Mirroring is now done in the converter: reflect about Unity X=0 and swap left with right. Under M=diag(-1,1,1)
a quaternion maps to (x,-y,-z,w). Verified exact: max |FK(mirror) - reflect(FK(original))| = 0.000000 m.
The shipped mirrors are still valid as geometry (speed identical, heading exactly negated, r=1.0000); the
fault is only the joint naming.

### Trajectory onset
Final definition is geometric: fit the straight approach as a line, take the first sustained departure past
a threshold that adapts to the approach's own lateral wander (median 2.8 cm SD, p90 6.2 cm). This is LATER
than the heading-rate rule by a median of +0.41 s - the rate threshold fires before the path visibly
deviates. Sensitivity: across thresholds 2-12 cm and persistence 0-0.3 s, T0 moves by about -0.89 to +0.19 s
(roughly a 1 s span); for the three pilot clips the span is 0.3-1.0 s. That is large relative to detection
latency, so T0 must be fixed and documented, and both definitions should be logged per trial.

### Head rotation before onset (descriptive, one performer, 43 recordings)
Clean walking turns only, signed toward the upcoming turn, against the geometric onset:
  head vs thorax  -1.0 to -0.5 s : +5.59 deg per recording, 86% of recordings positive
  head vs thorax  -0.5 to  0   s : +6.09 deg per recording, 91% positive
  thorax vs pelvis -0.5 to 0   s : -0.89 deg, 53%  (no thorax lead)
  pelvis vs baseline -0.5 to 0 s : +19.82 deg, 95% (the whole body leads the path)
Ordering is head -> whole body -> path. Magnitudes are upper bounds: the geometric threshold is conservative.

### Why these are pilot stimuli only
Measured over 4 s the "60" clip is 127 deg and the "90" clip is 191 deg: both are sections of larger
continuous turns, and the "30" clip is a weave whose heading returns toward baseline. The clip windows were
chosen so the presented turn equals the nominal angle under the pipeline's own metric. Across 79 clean turns
the median total natural turn is 186 deg (p90 415) and 70% continue past 2 s. Zenodo behaves the same way
(69% continue), so this is a property of continuous natural walking, not of HOLD; Zenodo's turns are simply
gentler (20 deg per 2 s vs HOLD's 94). One independent recording per angle means turn magnitude is
confounded with recording-specific kinematics. Mirroring fixes direction, not diversity.

### Step up/down: HOLD does not supply them
Of 24 "ascent" candidates, nearly all occur at t = 1.0-1.2 s, the start of the recording, with durations of
2.7-75 s: capture-onset artefacts, not steps. Two descents, both long-duration. Box climbs (0.35 m+) are a
different movement that the protocol excludes. Custom capture remains required for step up/down.

## 2026-12-13 (evening) - render defects from Rafi's review, all five addressed

1. STARTING DISTANCE - fixed. The preview camera clamped camZ at 0, so whenever the walker started nearer
   than the following distance the camera sat at the origin and the first frame showed the walker on top of
   the participant, cropped. Clamp removed; the camera now starts followDist behind the walker and is
   forward-only from there, as LeaderFollowCamera is. A second bug was introduced and fixed in the same pass:
   the forward-only clamp persisted ACROSS representations, so the point-light and stick rows inherited the
   realistic row's final camera position and their early frames came out empty. Reset per mode.

2. SHADOWS - not a defect. They are deliberate soft CONTACT shadows drawn by MocapFigure as unlit quads with
   a radial alpha texture: one body shadow (0.45 m, alpha 0.22) and two per-foot shadows (0.26 m), with
   shadowCastingMode Off and receiveShadows false. The directional light casts no shadow at all. They are
   identical in all three representations by design, which is the point: ground contact without leaking body
   shape into the point-light condition. Say the word and they can be reduced or removed.

3. BLACK POINT-LIGHT DOTS - implemented. MocapFigure.SetColour recolours every mark; the renderer takes
   dots=black|white. Black is clearly more legible against the light floor in both point-light and stick.

4. HEAD ORIENTATION IN THE REDUCED DISPLAYS - verified present, but quantify before relying on it.
   In the BAKED clip the head markers are real: ear separation 0.150 m, nose offset 0.117 m, and head yaw
   minus shoulder-line yaw is mean +8.3 deg, SD 5.6 deg, range 18.2 deg. So independent head rotation does
   survive retargeting into the point-light and stick-figure displays. Visibility at a 2 m viewing distance:
   an ear marker moves about 7 mm for a 5.6 deg differential (13 arcmin) and 24 mm across the full range
   (41 arcmin). Above normal acuity, but small, and the target population has severe peripheral field loss.
   The head representation was NOT enlarged: that would amplify a cue.

5. FLOOR - fixed. The grout line sat at x<grout with a soft shoulder only on its inner side, so once wrapped
   every line had a hard edge on one side and a soft edge on the other, which read as an irregular grid in
   the distance. The line is now centred on the tile boundary and symmetric about it, computed from the
   periodic distance to the nearest boundary. The far field now resolves as a regular perspective grid.

Original mocap timing and joint rotations were not altered by any of this.

## 2026-12-13 (night) - automated Play Mode self-test harness

HOW TO RUN (repeatable, for regression after any change):
  1. write a file Temp/selftest.request   (contents optional, e.g. "reps=1")
  2. set Assets/ExperimentIntegration/Resources/MotionSource.txt to HoldPreview
  3. press Play in Unity
The test configures a short session, drives it with scripted controller input through the same code path a
participant's button press uses, writes IntegrationEvidence/selftest-report.md, deletes the request file and
leaves Play Mode by itself.

Pieces added:
- XrInput.ScriptedInput / ScriptDetect / ScriptContinue / ScriptDirection: a one-shot override applied after
  the hardware pass, so the test exercises the real input path and a connected controller cannot fight it.
  Off in every normal session.
- PerceptionPilotDemoRunner: read-only CurrentState, TrialsStarted, TrialsAnswered, TrialsMissed, LastClipId,
  LastManeuver, LastMode.
- Runtime/SelfTest.cs: boots from the request file via RuntimeInitializeOnLoadMethod.

The report separates automated PASS/FAIL from items marked NEEDS HEADSET. It deliberately refuses to pass
anything about how the motion looks or how the headset feels.

One check is coded as a KNOWN FAIL on purpose: the trial log carries a single T0 and no raw pelvis
trajectory. Rafi asked for both onset definitions and the raw trajectory to be stored, so the test will keep
failing until that is implemented, rather than quietly omitting it.

## Head rotation: source vs baked (asked for, now measured)
HOLD_90R, head-minus-thorax yaw measured the same way on both sides:
  source (BVH forward kinematics, decimated 120 -> 60 Hz): SD 5.67 deg
  baked  (ear axis vs shoulder line in the .bytes clip):   SD 5.59 deg,  ratio 0.99
  correlation r = +0.998 at ZERO lag
So retargeting preserves the head-rotation cue in both magnitude and timing. An earlier attempt gave r=0.31
at a 1.5 s lag; that was my own inconsistent axis convention between the two measurements, not a real lag.

## Default mark colour is now black
MocapFigure.color defaults to near-black for the point-light and stick-figure marks. The renderer still takes
dots=white to compare. Contact shadows kept as they are, identical across the three representations.
