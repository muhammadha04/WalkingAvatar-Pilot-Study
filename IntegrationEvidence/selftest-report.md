# Walking study - automated Play Mode self-test

Run 2026-12-17 01:58:05  |  Unity 6000.2.4f1

**25 passed, 1 failed.** Items marked NEEDS HEADSET are outside what
automated testing can establish and must be judged on the Quest.

## Automated checks

| result | check | detail |
|---|---|---|
| PASS | Motion library loads |  folder=HoldPreview |
| PASS | All six HOLD pilot clips present | 6 of 6 found |
| PASS | SeatedWalkingPlatform present |  |
| PASS | Pilot runner created |  |
| PASS | Identical joint data across the three representations | max difference 0.000000 m at T0 |
| PASS | Session starts |  |
| PASS | Session runs to completion | 42 trials started, 42 answered, 0 missed |
| PASS | MocapFigure created |  |
| PASS | Detection accepted and avatar freezes | 42 trials, 9066 frozen frames compared, largest joint movement 0.00 mm |
| PASS | Direction selection reached | 3887 direction prompts driven |
| PASS | All three representations used | Realistic, PointLight, StickFigure |
| PASS | Several conditions presented | Straight, TurnRight30, TurnRight90, TurnRight60, TurnLeft90, TurnLeft60, TurnLeft30 |
| PASS | Trials answered | 42 answered, 0 missed |
| PASS | Camera never travels backwards within a trial | largest travel in a trial 0.71 m |
| PASS | Camera starts at the following distance (no zoom-in) | farthest 2.00 m, configured 2.00 m |
| PASS | Trial log written | P001_20261217_015638.csv, 42 data rows |
| PASS | Log column detection_rt_s |  |
| PASS | Log column detection_rel_onset_ms |  |
| PASS | Log column direction_rt_s |  |
| PASS | Log column trial_outcome |  |
| PASS | Log column camera_travel_m |  |
| PASS | Log column step_height_m |  |
| PASS | Every log row has the full column count | 56 columns |
| **FAIL** | Log records BOTH trajectory-onset definitions and raw trajectory | not implemented yet: the log carries one T0 only, and no raw pelvis trajectory |
| PASS | Open-space environment active | ground present and pinned |
| PASS | Floor stationary at the world origin | ground at (0.000, 0.000, 0.000) |

## Requires the headset

- **Walking looks natural** - gait, foot contact and turning quality can only be judged by eye in the headset
- **Head-orientation cue is perceptible** - measured at 13 arcmin typical, 40 arcmin peak at 2 m; perceptibility is an empirical question
- **Point-light and skeleton legibility in VR** - contrast and dot size on the headset panel, not in an editor render
- **Camera motion is comfortable** - forward translation without nausea
- **Controller feel and thumbstick reliability** - scripted input exercises the code path, not the hardware
- **Gaze-contingent RP simulation** - needs a headset with eye tracking; not exercised here
- **Quest 3 standalone performance** - frame rate and thermals

## Observations

- Library folder: HoldPreview, 6 clips
- clip HOLD_30L_S0_normal_walk_0: 235 frames, T0 2.117 s, duration 3.90 s, validated=False
- clip HOLD_30R_S0_normal_walk_0: 235 frames, T0 2.117 s, duration 3.90 s, validated=False
- clip HOLD_60L_S5_normal_walk_0: 240 frames, T0 1.700 s, duration 3.98 s, validated=False
- clip HOLD_60R_S5_normal_walk_0: 240 frames, T0 1.700 s, duration 3.98 s, validated=False
- clip HOLD_90L_u4_normal_walk: 291 frames, T0 2.367 s, duration 4.83 s, validated=False
- clip HOLD_90R_u4_normal_walk: 291 frames, T0 2.367 s, duration 4.83 s, validated=False
- LeaderFollowCamera present: yes
- Following distance during playback: 2.00 to 2.00 m
- States visited: Calibration -> Practice -> MotionPlayback -> DirectionSelection -> InterTrial -> TrialPreparation
