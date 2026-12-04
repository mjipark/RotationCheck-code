# RotationCheck: Linear vs. Spring Snap Turns

Unity project for a CSE4330 (Virtual Reality) course study on Meta Quest 3S.
It compares two 90° yaw snap-turn animations matched on 90% arrival time (0.388 s):

- **Linear**: constant acceleration then constant deceleration, `T = 0.5 s`
- **Spring**: critically damped spring, `p(s) = 1 - (1 + k s) e^(-k s)`, `k = 6.64`, `T = 0.662 s`

## Contents

| Path | What it is |
|---|---|
| `Assets/Scripts/SnapRotator.cs` | The two rotation profiles |
| `Assets/Scripts/Study/CuedTurnStudy.cs` | Cued-turn task, start-direction pointing, FMS prompts, blind A/B block |
| `Assets/Scripts/Study/StudyLogger.cs` | CSV logs written on the headset |
| `Assets/Scripts/Editor/StudySceneSetup.cs` | Builds the `WA4Study` scene |
| `Assets/Scripts/Dev/` | Editor-only smoke test and video capture (no headset needed) |
| `Docs/session-sheet.html` | Experimenter sheet for SSQ and post-session questions |

Unity 6000.6.10f1, URP 17.6, Meta XR SDK 209.

Participant data is not included in this repository.

Code written with AI assistance (Claude).
