# RotationCheck: 선형 vs 스프링 스냅 회전

CSE4330 가상현실 기말 프로젝트(박민지, 서강대학교 아트&테크놀로지학과).
Meta Quest 3S에서 90° yaw 스냅 회전을 두 가지 속도 곡선으로 보여 주고, 어느 쪽이 덜 어지러운지 비교한다.

- **선형**: 가속도를 고르게 나눔 (등가속 후 등감속)
- **스프링**: 출발할 때 한 번 크게 가속한 뒤 서서히 멈춤, `p(s) = 1 - (1 + k s) e^(-k s)`, `k = 6.64`

## 폴더

| 폴더 | 내용 |
|---|---|
| [`실험_10분/`](실험_10분/) | 실제로 진행한 10분 실험: 참가자 데이터, 분석 코드, 그림, 최종 보고서 |
| [`데모/`](데모/) | 데모 데이 부스용 체험 데모: 영상, 화면, 조작법 |
| `Assets/`, `Packages/`, `ProjectSettings/` | Unity 프로젝트 (두 폴더가 같이 쓰는 코드와 장면) |

## 열고 실행하기

1. Unity Hub에서 이 폴더를 **Add project from disk**로 연다 (Unity 6000.6.10f1, URP 17.6, Meta XR SDK 209).
2. 장면을 고른다.
   - 10분 실험: `Assets/Scenes/DemoRoom.unity` ([실험_10분/README.md](실험_10분/README.md))
   - 부스 데모: `Assets/Scenes/WA4Study.unity` ([데모/README.md](데모/README.md))
3. 헤드셋 없이도 Play 모드에서 키보드로 움직여 볼 수 있다. Quest 3S에서 돌리려면 Build Settings에서 Android로 바꾸고 Build And Run.

## 핵심 코드

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/SnapRotator.cs` | 선형·스프링 회전 곡선 |
| `Assets/Scripts/TargetGame.cs` | 10분 실험 과제 (표적 찾기, FMS, 시작 방향 가리키기) |
| `Assets/Scripts/ExperimentLogger.cs` | 10분 실험 CSV 기록 |
| `Assets/Scripts/Study/CuedTurnStudy.cs` | 후속 설계(방향·횟수 신호 과제, 블라인드 A/B)와 부스 데모 |
| `Assets/Scripts/Study/StudyLogger.cs` | 후속 설계 CSV 기록 |

코드 작성에 AI 도구(Claude)의 도움을 받았다.
