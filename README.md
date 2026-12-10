# WalkingAvatar Pilot Study

A Unity 6 / Quest 3 experiment testing whether people with severe peripheral visual field loss
(retinitis pigmentosa) can anticipate a walking guide's change of direction **before the trajectory
itself changes**, and whether the answer depends on how the guide is depicted.

The participant sits, watches a leader walking ahead, and presses **A** the instant they detect a
change. The avatar and the automated camera freeze together; the right thumbstick then indicates
left, right, step up or step down.

> **Status: in development.** The application runs, but the motion library is made of placeholders
> and no part of this has been validated with participants. See
> [What needs validation](#what-needs-validation) before drawing any conclusion from it.

---

## The three representations

Every condition is presented three ways, driven from **one skeleton**, so joint positions,
trajectory and timing are identical across them and only the depiction differs.

**Left turn, 90°** — the four columns are −1.0 s, −0.6 s, −0.3 s, −0.1 s and +0.4 s around the
measured movement onset.

![Three representations, 90° left turn](docs/images/representations_turn_left_90.png)

**Right turn, 30°** — the turn is visible in the body at +0.4 s in all three.

![Three representations, 30° right turn](docs/images/representations_turn_right_30.png)

**Step up** — the step conditions use CMU stair recordings as temporary placeholders.

![Three representations, step up](docs/images/representations_step_up.png)

## Simulated visual field loss

A gaze-contingent overlay restricts the visible field to a configurable diameter, driven by Pupil
Labs Neon gaze when connected and head-centred as an explicitly labelled fallback. Per-eye
perimetry maps are supported alongside the simple angular field.

![RP visual field maps](docs/images/rp_field_maps.png)

*This figure shows the field maps the simulation uses. A through-the-headset capture of the
simulation over a live stimulus is not included: the overlay shader needs its real runtime context
and cannot be reproduced by an offline blit — see [Known gaps](#known-gaps).*

## Researcher interface

Light-mode desktop and headset interfaces share one configuration object, so what is set at the
desk is what runs in the headset.

![Overview screen](docs/images/ui_overview.png)
![Experiment setup screen](docs/images/ui_experiment_setup.png)

## Participant interface

Nothing is pointed at and nothing has to be found. The four options sit near the centre so a
participant with a restricted field does not have to search for them, and the thumbstick submits
directly — there is no confirmation step.

![Participant response screen](docs/images/participant_response.png)

---

## Design

| | |
|---|---|
| Task | Participant-triggered detection, not fixed temporal occlusion |
| Representations | Realistic avatar, skeleton, point-light |
| Conditions | Turn left/right 30°, 60°, 90°; step up; step down |
| Repetitions | 6 |
| Trials | 3 × 8 × 6 = **144** |
| Following distance | 2 m |
| Responses | A = detection, right thumbstick = direction |

### The camera

The camera follows the leader by translating along **one axis only** — the heading the leader had at
the first frame of the trial. Yaw, pitch, roll, lateral offset and height are never written, and it
drives the XR rig origin rather than the camera, so headset tracking is untouched.

This matters more than it looks. A camera that turned to follow the leader would rotate the whole
scene and announce the direction before the body did, which would quietly destroy the measure. When
the leader turns, the camera continues straight and the leader leaves the view sideways. Camera
position, yaw and travel are recorded per trial so the data can demonstrate this rather than assert it.

### Input

All controller input goes through one service with three action maps — **Menu**, **Response**,
**Diagnostics** — exactly one live at a time, so a menu press can never register as a detection.
The thumbstick uses a 0.5 deadzone with a dominant-axis test (a diagonal flick is not an answer),
must return below 0.2 before the next answer, and A must be released before it re-arms.

Keyboard equivalents throughout: **Space** detects, **arrow keys** answer, **Enter** advances,
**Esc** goes back.

---

## What works

Verified to the level stated. "Render verified" means the actual rendered output was inspected, not
that the code looked right.

| Area | State |
|---|---|
| OpenXR controller input | Compiled; replaces `OVRInput`, which carries no data in this project |
| Detection trial loop | Compiled; deadlock found in a Play session and fixed |
| Experiment state machine | Compiled; illegal transitions refused and logged, with recovery |
| Following camera | Compiled; returns to the start position every trial |
| Motion library | **Runtime verified** — 21 clips, all 8 conditions, two joint layouts in one manifest |
| Three representations | **Render verified** — identical motion, turns and steps |
| Researcher interface | **Render verified** — five screens, no clipping or overlapping text |
| Participant response screen | **Render verified** |
| Validation gate | Compiled; formal sessions blocked on placeholder motion |
| Trial logging | Compiled; 55 columns, flushed per trial |

### Recording

One row per trial, written incrementally so a crash or a removed headset cannot lose a session.
Detection time and direction-response time are recorded **separately**, along with detection time
relative to the objective movement onset, the trial outcome, the motion validation status, and the
camera pose and travel at the freeze.

---

## What needs change

- **Experiment setup fields are display-only.** Group, platform, repetitions, practice count, break
  frequency and seed are shown but not yet editable.
- **Live session screen is a stub.** The researcher dashboard — trial number, progress, pause,
  resume, repeat, abort — is not built.
- **Results screen is a stub.** No accuracy, detection-timing summary or export yet.
- **Motion inspector is a shell.** It opens the existing diagnostic overlay rather than the
  timeline-scrubbing, frame-stepping inspector the design calls for.
- **Gaze recording is not wired to the interface.** `ResearchSessionLogger` does not run in the
  shipped scene configuration, so its gaze CSV is currently never produced.
- **`PerceptionTrialManager.cs` is dead code** — no scene references it and the `ManeuverLibrary`
  asset it needs does not exist. It should be removed.

## What needs validation

This is the part that decides whether the experiment means anything.

- **The motion library is a placeholder.** All 21 clips are flagged `validated: false`. The turn
  clips come from iClone Motion Director, which is **not validated for natural anticipatory body
  cues** — measurements on them found no anticipatory signal above gait sway. The step conditions
  use CMU stair-flight recordings standing in for a single step.
- **No participant data exists.** Nothing here has been run with a participant, sighted or otherwise.
- **The following camera is unverified in motion.** The constraint is implemented and logged; it has
  not yet been confirmed over a full turn at runtime.
- **Detection timing is unmeasured.** Whether detection times fall before the objective onset, which
  is the whole question, is untested.
- **Eye tracking is unverified** against a connected Neon, including calibration and latency.
- **Nothing has been verified on the Quest** in the current build.

### The motion problem, stated plainly

Authentic motion capture does not mean ordinary walking. Screening LAFAN1 found only 6.1 % of its
locomoting time was ordinary walking, and of 24 turn candidates just 2 had a usable ordinary-walking
approach. Clips are **not** selected for strong anticipatory cues — that would manufacture the
effect being measured. The requirement is ordinary relaxed walking with natural variability
preserved, and the search continues through controlled biomechanics datasets and, if necessary,
custom capture.

## Known gaps

- The stimulus renderer has an `rp=` option intended to show the simulation over a stimulus. It
  produces a black frame, because the overlay shader needs its real runtime context rather than an
  offline blit. Use a Play Mode capture instead.
- Unity must be allowed to recompile after edits. A successful render from the editor is **not**
  evidence that new code compiled — check the `Assembly-CSharp.dll` timestamp.

---

## Running it

Unity 6 (6000.2.4f1), URP 17.2, OpenXR with Meta Quest Support. The Oculus XR plugin is **not**
installed, so `OVRInput` and `OVRCameraRig`'s controller anchors carry no data; input reads
`InputDevices` and the Input System instead.

The application runs fully without a headset: menus, settings, a complete session, motion
inspection, recording and export, with mouse and keyboard.

```
Space        detect movement
Arrow keys   direction response
Enter        continue
Esc          back
```

## Layout

```
Assets/ExperimentIntegration/
  Runtime/           trial loop, state machine, following camera, motion library, figures
  Runtime/Input/     XrInput — the one place controller input is read
  Runtime/UI/        design system, researcher screens, participant response
  Editor/            bake, retarget, stimulus render, UI render
  RP/                gaze-contingent visual field simulation
  Resources/         motion libraries (ExperimentMotion is the active one)
Assets/PerceptionPilot/Scripts/    response collection, maneuver types, trial logging
```

## Credits

CMU Graphics Lab Motion Capture Database — created with funding from NSF EIA-0196217.
Character assets made in iClone / Character Creator (Reallusion).
