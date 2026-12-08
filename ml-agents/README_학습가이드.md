# 쿼리도 강화학습 AI (Unity ML-Agents) 가이드

## 구성

| 파일 | 역할 |
|---|---|
| `Assets/script/AI/QuoridorBoard.cs` | 물리 없이 동작하는 쿼리도 규칙 엔진 (말 이동·점프·대각선, 벽 겹침/교차, BFS 최단거리, 합법 수 계산) |
| `Assets/script/AI/QuoridorAgent.cs` | ML-Agents 에이전트 (관측 706개, 행동 140가지 + Action Mask) |
| `Assets/script/AI/QuoridorTrainingManager.cs` / `QuoridorTrainingEnv.cs` | 셀프플레이 학습 환경 (보드 여러 판을 동시에 실행) |
| `Assets/script/AI/QuoridorRLBrain.cs` | 실제 게임(PVE)에서 학습된 모델(.onnx)로 수를 고름 |
| `Assets/script/AI/Editor/QuoridorRLMenu.cs` | 상단 메뉴 `Quoridor` (학습 씬 생성, Player 2에 브레인 추가) |
| `Assets/script/AI/QuoridorSearchBot.cs` | 몇 수 앞까지 읽는 수읽기(알파-베타 탐색) 봇. 학습 상대와 평가 기준으로 사용 |
| `ml-agents/quoridor_selfplay.yaml` | PPO + Self-Play 학습 설정 |
| `Assets/script/AI/QuoridorPolicySearch.cs` | 모델이 고른 후보 수를 수읽기로 확인하는 옵션 (기본 꺼짐) |
| `ml-agents/학습기록.md` | 버전별(v1~v6) 변경 내용과 평가 결과 |

버전: Unity 2022.3 + `com.unity.ml-agents 3.0.0-exp.1` + Python `mlagents 1.0.0` (Release 21)

## 1. Unity 패키지

`Packages/manifest.json` 에 `com.unity.ml-agents: 3.0.0-exp.1` 을 추가해 두었습니다. Unity로 돌아가면 자동으로 설치됩니다 (Sentis 도 같이 설치됨). Console 에 빨간 에러가 없는지 확인하세요.

## 2. Python 환경 (한 번만)

1. **Python 3.10.x (64-bit)** 설치. 3.11 이상은 안 됩니다. 설치할 때 "Add python.exe to PATH" 체크.
2. 프로젝트 폴더(`quoridor`)에서 PowerShell 또는 Git Bash:

```bash
py -3.10 -m venv venv-mlagents
# PowerShell:  .\venv-mlagents\Scripts\Activate.ps1
# Git Bash:    source venv-mlagents/Scripts/activate
python -m pip install --upgrade pip
pip install torch~=1.13.1 -f https://download.pytorch.org/whl/torch_stable.html
pip install mlagents==1.0.0
mlagents-learn --help      # 도움말이 나오면 성공
```

> `venv-mlagents/` 와 `results/` 는 용량이 크므로 `.gitignore` 에 추가하세요.

## 3. 학습 씬 만들기

Unity 상단 메뉴 **Quoridor > Create RL Training Scene** → `Assets/Scenes/QuoridorTraining.unity` 가 생성됩니다.
`QuoridorTraining` 오브젝트의 Inspector 에서 동시 판 수(`environmentCount`, 기본 32), 보조 보상(`shapingScale`), 수 제한(`maxPliesPerGame`, 기본 120), 규칙 기반 상대 비율(`botEnvironmentRatio`, 기본 0.5)을 조절할 수 있습니다.

> 학습 환경 코드나 이 값들을 바꾼 뒤에는 학습용 빌드(`quoridor_train`)를 다시 만들고, 새 `--run-id` 로 처음부터 학습해야 합니다.

## 4. 학습 실행

```bash
mlagents-learn ml-agents/quoridor_selfplay.yaml --run-id=quoridor_v1
```

"Start training by pressing the Play button in the Unity Editor" 가 나오면 **QuoridorTraining 씬에서 Play**.

- 중단: 터미널에서 `Ctrl + C` (그 시점까지의 모델이 저장됨)
- 이어서 학습: 같은 명령 뒤에 `--resume`
- 그래프 보기: 다른 터미널에서 `tensorboard --logdir results` → 브라우저에서 http://localhost:6006
  - `Quoridor/WinRateVsRunner`, `Quoridor/WinRateVsBlocker`, `Quoridor/WinRateVsOpening`, `Quoridor/WinRateVsSearch1~3`, `Quoridor/WinRateVsSearch5` (직진 봇 / 벽 막기 봇 / 오프닝 봇 / 수읽기 1~3수, 5수 봇 상대 승률) 이 오르는지를 실력 기준으로 봅니다. 다만 마지막 체크포인트가 가장 강하다는 보장은 없으므로, 체크포인트는 학습 뒤에 따로 평가해서 고르세요 ([학습기록.md](학습기록.md) 참고).
  - `Quoridor/PlyLimitRate` (수 제한에 걸린 판 비율) 는 낮게 유지되어야 합니다. 계속 오르면 버티기 수순으로 굳고 있는 것입니다.
  - `Self-play/ELO` 는 자기 과거 버전 상대 수치라 참고용입니다 (봇과 둔 판도 섞여 집계됩니다).
  - Unity Console / Player 로그에도 2000판마다 같은 통계가 출력됩니다.
- 더 빠르게: 학습 씬만 넣고 Windows 로 빌드한 뒤
  `mlagents-learn ml-agents/quoridor_selfplay.yaml --run-id=quoridor_v1 --env=Build/Quoridor.exe --no-graphics --num-envs=4`

CPU 기준으로 수백만 스텝(수 시간~하루)은 돌려야 쓸 만한 수준이 됩니다. 처음엔 100만 스텝 정도로 동작만 확인해 보세요.

## 5. 게임에 모델 연결

1. 학습 결과: `results/quoridor_v1/Quoridor.onnx` (최종), `results/quoridor_v1/Quoridor/Quoridor-XXXXXX.onnx` (중간 체크포인트)
2. `.onnx` 파일을 `Assets/AIModels/` 같은 폴더로 복사
3. 게임 씬(SampleScene)을 열고 메뉴 **Quoridor > Add RL Brain To Player 2**
4. Player 2 의 `QuoridorRLBrain` 에 모델 연결 후 씬 저장
   - `Hard Model`: 최종 모델 (항상 가장 좋은 수)
   - `Normal Model`: 최종 모델 또는 중간 체크포인트 (확률적으로 수 선택)
   - `Beginner Model`: 초반 체크포인트 (+ 30% 무작위 수)
   - 하나만 넣어도 나머지 난이도에서 그 모델을 같이 씁니다.

모델을 하나도 넣지 않으면 기존 AI(BFS + 탐욕)가 그대로 동작합니다.

## 6. 설계 요약 (보고서용)

- **알고리즘**: PPO (Proximal Policy Optimization) + Self-Play. 두 에이전트(Team 0/1)가 같은 정책을 공유하며, 과거 버전의 자기 자신과 대국하면서 학습 (ELO 로 실력 추적)
- **관측 (706)**: 내 위치/상대 위치 one-hot(81×2), 가로·세로 벽 중심(64×2), 막힌 칸 경계(72×2), 남은 벽 수 2개, 양쪽 BFS 최단거리 2개, 말 이동별 거리 변화(12), 벽별 상대 거리 증가(64×2), 벽별 내 거리 증가(64×2)
  - 항상 "내가 아래에서 위로 간다"는 시점으로 보드를 180도 회전해서 보여 주므로, 하나의 정책이 선공/후공 모두 둘 수 있음
- **행동 (140)**: 말 이동 12가지(한 칸 4, 직선 점프 4, 대각선 4) + 가로벽 64 + 세로벽 64
  - 규칙상 불가능한 수(벽 겹침·교차, 상대 길을 완전히 막는 벽, 벽 없음)는 **Action Masking** 으로 아예 선택하지 못하게 함
- **보상**: 승리 +1, 패배 -1. 120수를 넘기면 목표에 더 가까운 쪽의 판정승(+0.5 / -0.5), 거리가 같으면 양쪽 모두 -0.2 (무승부로 버티는 수순을 막기 위함). 보조 보상은 제로섬으로, 수를 둔 쪽에 `0.01 × Δ(상대 최단거리 − 내 최단거리)`, 상대에게 같은 크기의 벌점
- **상대**: 전체 판의 50%는 셀프플레이, 50%는 규칙 기반 봇과 대국. 규칙 기반 봇 판의 50%는 수읽기 봇(절반은 5수, 나머지는 1~3수 중 무작위 깊이. 절반의 판은 벽 1~9개로 약화), 나머지의 40%는 오프닝(정석) 봇(Standard / Sidewall / Shiller / Shatranj / Rush 중 하나를 선공으로 둔 뒤 벽 막기 봇처럼 진행), 그 나머지는 최단 경로 직진 봇 25% / 상대 경로를 막는 벽 봇 75% (10% 무작위 이동). 벽 막기 봇은 절반의 판에서 벽 10개, 나머지 판에서는 1~9개 중 무작위 개수로 시작해 난이도에 단계를 둔다. 자기 과거 버전만 상대하면 벽을 낭비하는 수순으로 굳어지는 것을 막는다
- **무작위 시작 국면**: 오프닝 봇 판을 뺀 판의 50%는 양쪽이 무작위 수를 2개 또는 4개 둔 상태에서 시작한다. 표준 시작 수순만 외워 낯선 국면에서 무너지는 것을 막는다
- **난이도**: Hard = 결정적(argmax) 추론, Normal = 확률적 샘플링, Beginner = 30% 무작위 + 확률적 샘플링 (난이도별로 다른 체크포인트 사용 가능)

## 문제 해결

- `mlagents-learn` 이 Unity 와 연결 안 됨: 터미널 메시지가 나온 뒤 60초 안에 Play 를 눌러야 합니다. 방화벽이 5004 포트를 막는지 확인.
- `pip install mlagents` 에서 numpy/protobuf 오류: 가상환경이 Python 3.10 인지 확인 (`python --version`).
- 게임에서 "모델 결정 시간 초과" 경고: 모델의 관측/행동 크기가 코드와 다를 때 납니다. 코드(`QuoridorBoard.ObservationSize`, `ActionCount`)를 바꿨다면 다시 학습해야 합니다.
