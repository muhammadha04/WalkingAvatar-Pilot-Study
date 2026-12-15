# Where we are — 10 Dec 2026, 16:15

## Motion acquisition

**Zenodo 12818935 adopted for the turn conditions.** CC BY 4.0, 23 subjects, 254 recordings,
Xsens 23-segment positions at 60 Hz, median recording 54.5 s, 1.22 m/s.
1320 turn events with a continuous straight approach; 483 with >= 2 s.

**Kawabata 2024** — reference only. Approach before turn onset is a median 0.67–0.77 s
(1 of 97 trials reaches 2 s). Kept as the optical, force-plate-anchored reference for
validating turn kinematics. Raw data at `/home/claude/kraw` in the cloud container (transient).

**KIT** — rejected. Downloads are login-gated (no account created). Content is RoboTrainer,
exoskeleton, scripted 4-step turns; only ~25 S-shape curved-path recordings are relevant.

**Step up / step down have no source in any dataset.** Zenodo is strictly flat (pelvis height
varies 5.1 cm, pure gait bob, zero step-like events). This alone requires custom capture.

## What was built

`zconvert.py` — position-to-rotation converter. The retarget pipeline needs local joint
rotations; Zenodo ships positions only. Per joint it builds an orthonormal frame from the
measured geometry (bone direction + anatomical reference), the same frame on a synthetic rest
pose, and takes A = F_measured * F_rest^T.

**Forward-kinematics reconstruction error: mean 3.1 mm, p95 12 mm.** Worst at the hands
(~11 mm), where the rigid-bone assumption is weakest. Trunk and limb trajectories are faithful.

## Two bugs found and fixed

1. **Post-onset window too short.** A 2 s window cut 90 deg turns mid-turn, and the baker then
   mislabelled them by measurement (a 94 deg turn measured 19 deg). Now 4 s, and selection
   requires >= 3.5 s of recording after onset.
2. **Rest pose built with the wrong vertical axis.** The T-pose was built Y-up then passed
   through the Z-up-to-Y-up converter, laying the skeleton on its side. Unity read a tiny
   humanScale and inflated every baked clip ~8x (hips at 8 m, walking at 7.6–10.6 m/s).
   Fixed: the rest pose is built directly in Unity convention.
   NOTE: the "approach drifts 0.3–0.6 m sideways" warnings in the earlier retarget log were an
   artefact of this bug, not a property of the data. They are gone after the fix.

## Current state in the project

- Six representative clips retargeted to `Assets/ExperimentIntegration/Resources/ZenodoPreview`
  (NOT activated). Event JSONs in `SourceMotionData/events_zenodo/`.
- Baked scale verified correct: hips 0.91–0.97 m, walking 1.01–1.38 m/s.
- `MotionSource.txt` restored to `ExperimentMotion` (it was temporarily ZenodoPreview to render).
- Attribution in `SourceMotionRetarget.cs` fixed: Zenodo clips are no longer credited to CMU,
  and the credit records that head orientation is estimated.

| clip | actor | turn measured | approach | head yaw rel. thorax SD | raw-minus-filtered SD |
|---|---|---|---|---|---|
| Zenodo_sub_07_rec_8_L31 | sub_07 | -45.9 | 6.18 s | 3.9 deg | 0.3 deg |
| Zenodo_sub_13_rec_6_R29 | sub_13 | +49.1 | 8.52 s | 6.6 deg | 0.3 deg |
| Zenodo_sub_05_rec_7_L63 | sub_05 | -77.7 | 3.98 s | 4.4 deg | 0.2 deg |
| Zenodo_sub_11_rec_8_R73 | sub_11 | +80.3 | 4.30 s | 5.4 deg | 0.4 deg |
| Zenodo_sub_16_rec_3_R88 | sub_16 | +95.6 | 2.78 s | 11.0 deg | 0.8 deg |
| Zenodo_sub_21_rec_9_L89 | sub_21 | -117.6 | 3.22 s | 7.6 deg | 0.2 deg |

Six distinct actors. Selection was on approach length and actor spread only — never on cue strength.

## Two findings that need a decision

**The condition label depends on the presented window.** My screening measures yaw change within
the detected event; the baker measures path heading change across the whole clip. With a 4 s
post-onset window these disagree substantially — the "30 deg" clips present 46–49 deg of total
path change. The experimental condition must be defined on the presented window, not on the
screening detector.

**The preliminary and final onset definitions disagree by up to 467 ms.** Per-clip differences
between the exported t0 and the baker's heading-rate rule: -100, +67, -167, -467, -383, -167 ms.
That is large relative to any anticipation effect, and is the clearest argument yet for settling
the final trajectory-based onset definition properly.

## Head orientation — still unresolved

Estimated, not measured. The head is a leaf with one marker, so yaw comes only from the azimuth
of the ~3–4 cm head-above-neck offset. Noise is lower than feared (raw minus 3 Hz filtered:
SD 0.2–0.8 deg), so the estimate is **precise but of unverified accuracy** — low noise is not
correctness. No smoothing applied, per instruction.

## Next steps

1. Ask the Zenodo authors for the original MVNX / segment orientation exports.
   Record 10.5281/zenodo.12818935; related paper 10.1016/j.compbiomed.2024.108943.
2. Visual inspection in Unity of the six ZenodoPreview clips — foot sliding, naturalness,
   retargeting artefacts. NOT approved for experimental use.
3. Head yaw diagnostic figure: raw vs filtered vs thorax.
4. Prototype neutral open hall with multiple destinations; no corridors or doors.
5. Trajectory-based onset detector, developed independently of head orientation.
6. Custom capture stays active — required for step up/down, and for accurate head orientation.
