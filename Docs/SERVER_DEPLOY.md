# 온라인 서버 배포·운영 안내

온라인 대전 서버(`Server/QuoridorServer`)를 랩실 서버에서 상시 실행하고, develop 브랜치의 서버 코드가 바뀌면 자동으로 다시 배포하는 구성입니다.

## 1. 구조

```
GitHub (bocchi428/quoridor, develop)
        │  2분마다 서버가 직접 확인 (서버 → GitHub 방향만 사용, 외부에서 서버로 들어오는 접속 없음)
        ▼
랩실 서버 iialab (Ubuntu 26.04, 계정 sang)
  ~/quoridor-server/
    repo/        빌드용 소스. Server/ 와 Assets/script/ 만 받음 (Unity 프로젝트 전체가 아님)
    dotnet/      .NET SDK 9 (빌드용, 이 폴더에만 설치)
    releases/    버전(커밋)별 실행 파일. 런타임 포함이라 서버에 .NET 설치가 필요 없음
    current      지금 실행 중인 버전을 가리키는 링크
    state/       배포 상태, 마지막 테스트·빌드 로그
    run-deploy.sh  배포 실행기
```

- 서버에는 Unity가 설치되어 있지 않고, 필요하지도 않습니다.
- 관리자 권한(sudo) 없이 `sang` 계정의 사용자 서비스(systemd --user)로 동작합니다. `linger`가 켜져 있어 로그아웃하거나 서버가 재부팅되어도 자동으로 다시 실행됩니다.
- 방과 진행 중인 대전은 서버 메모리에만 있습니다. **서버가 재시작되면(자동 배포 포함) 진행 중이던 대전과 방은 사라집니다.** 클라이언트는 자동으로 다시 접속하지만 방은 새로 만들어야 합니다.

| 항목 | 값 |
|---|---|
| 서비스 이름 | `quoridor-server.service` (사용자 서비스) |
| 자동 배포 | `quoridor-deploy.timer` → `quoridor-deploy.service` (2분마다) |
| 포트 | TCP 5300 (`/ws` 웹소켓, `/healthz` 상태 확인) |
| 설치 경로 | `/home/sang/quoridor-server` |
| 서비스 정의 | `/home/sang/.config/systemd/user/quoridor-*.{service,timer}` |
| 배포 스크립트 원본 | 저장소의 `Server/deploy/quoridor-deploy.sh`, `Server/deploy/install.sh` |

## 2. 접속 주소

| 어디서 | 게임에 넣는 서버 주소 | 확인 여부 |
|---|---|---|
| 랩실 내부망 (같은 공유기) | `192.168.68.170` (= `ws://192.168.68.170:5300/ws`) | 서버가 모든 주소에서 5300 을 받고 있음. 내부망의 다른 PC에서 직접 접속해 보는 확인은 아직 못 함 |
| Tailscale 로 연결된 PC | `100.123.46.106` (= `ws://100.123.46.106:5300/ws`) | 확인함 (상태 확인, 웹소켓 접속) |
| 외부 인터넷 | 고정 주소 미정 (아래 참고) | 임시 Cloudflare Quick Tunnel 로 외부에서 `/healthz` 가 열리는 것까지만 확인함 |

참고: 처음 전달받은 주소는 192.168.68.171 이었지만, 서버에서 확인한 실제 내부 주소는 **192.168.68.170** 입니다.

### 외부 고정 주소 (미정)

게임 서버의 5300 포트를 인터넷에 직접 열지 않고, 터널로 공개하는 방식을 씁니다. 후보는 둘입니다.

1. **Tailscale Funnel (추천)**: 이 서버는 이미 Tailscale Funnel 을 쓰고 있습니다(443, 8443 은 다른 서비스가 사용 중). 남은 포트 10000 을 쓰면 `wss://iialab.taileb48d1.ts.net:10000/ws` 가 고정 주소가 됩니다. 서버 관리자가 한 번 실행해야 합니다.
   ```bash
   sudo tailscale funnel --bg --https=10000 http://127.0.0.1:5300
   ```
   설정은 Tailscale 이 기억하므로 재부팅 후에도 유지됩니다.
2. **Cloudflare Named Tunnel**: Cloudflare 계정과 도메인이 있어야 합니다. `cloudflared` 는 서버에 이미 설치되어 있습니다. 터널 토큰은 저장소에 넣지 말고 서버의 `~/.cloudflared/` 에만 둡니다.

임시 확인용으로는 `cloudflared tunnel --url http://127.0.0.1:5300` (Quick Tunnel)을 쓸 수 있지만, 실행할 때마다 주소가 바뀌므로 상시 운영에는 맞지 않습니다.

## 3. 자동 배포

- 서버가 2분마다 `origin/develop` 을 확인합니다. GitHub 에서 서버로 접속하는 것이 아니라 서버가 받아 오는 방식이라, SSH 포트를 외부에 열거나 GitHub 에 비밀값을 등록할 필요가 없습니다.
- 아래 경로의 내용이 바뀌었을 때만 배포합니다. 그 밖의 변경(Unity 화면, 카메라, 효과음, 문서 등)은 서버를 건드리지 않습니다.
  - `Server/**` (서버 코드, 테스트, 배포 스크립트)
  - `Assets/script/AI/QuoridorBoard.cs`
  - `Assets/script/Online/OnlineProtocol.cs`
  - 서버 프로젝트(`QuoridorServer.csproj`)가 가져다 쓰는 파일이 늘어나면 `Server/deploy/quoridor-deploy.sh` 의 `WATCH` 목록에 추가해야 합니다.
- 순서: 변경 감지 → 테스트(`Server/Tests`) → 빌드 → 새 버전으로 교체 → 서비스 재시작 → `/healthz` 확인
- 테스트나 빌드가 실패하면 실행 중인 서버는 그대로 둡니다.
- 교체 후 30초 안에 `/healthz` 가 `ok` 를 돌려주지 않으면 바로 이전 버전으로 되돌립니다.
- 실패한 서버 코드는 같은 내용으로는 다시 시도하지 않습니다. 고친 커밋이 develop 에 올라오면 다시 배포합니다.
- 배포는 한 번에 하나만 실행됩니다(잠금 파일).
- 최근 5개 버전을 보관합니다.

## 4. 운영 명령

서버에 `sang` 계정으로 접속한 뒤 실행합니다. (SSH 로 접속했는데 `systemctl --user` 가 버스 오류를 내면 `export XDG_RUNTIME_DIR=/run/user/$(id -u)` 를 먼저 실행합니다.)

```bash
# 상태 한눈에 보기 (실행 중인 버전, 서비스 상태, 상태 확인 결과)
~/quoridor-server/run-deploy.sh --status

# 시작 / 중지 / 재시작
systemctl --user start quoridor-server
systemctl --user stop quoridor-server
systemctl --user restart quoridor-server

# 서버 로그 (접속, 방, 대전 기록)
journalctl --user -u quoridor-server -f
journalctl --user -u quoridor-server --since "1 hour ago"

# 자동 배포 로그, 다음 확인 시각
journalctl --user -u quoridor-deploy --since today
systemctl --user list-timers quoridor-deploy.timer

# 마지막 테스트 / 빌드 출력
cat ~/quoridor-server/state/last-test.log
cat ~/quoridor-server/state/last-build.log

# 수동 배포: 최신 develop 으로 지금 바로 (변경이 없어도 다시 빌드)
~/quoridor-server/run-deploy.sh --force

# 되돌리기: 바로 이전 버전으로
~/quoridor-server/run-deploy.sh --rollback

# 자동 배포 잠시 끄기 / 다시 켜기
systemctl --user stop quoridor-deploy.timer
systemctl --user start quoridor-deploy.timer

# 서버에서 직접 상태 확인
curl http://127.0.0.1:5300/healthz
```

되돌린 뒤에는, 되돌려진 서버 코드를 자동 배포가 다시 올리지 않습니다. 서버 코드를 고친 커밋이 올라오거나 `--force` 를 실행하면 다시 배포됩니다.

## 5. 다른 서버에 새로 설치할 때

리눅스(x64) 서버에서 일반 사용자 계정으로:

```bash
git clone --filter=blob:none --no-checkout https://github.com/bocchi428/quoridor.git /tmp/q
git -C /tmp/q sparse-checkout set --cone Server && git -C /tmp/q checkout develop
bash /tmp/q/Server/deploy/install.sh
```

`git`, `curl` 만 있으면 됩니다. .NET SDK 는 설치 스크립트가 `~/quoridor-server/dotnet` 에 받습니다.

## 6. 인증 정보

- 저장소에는 비밀번호, 키, 토큰이 들어 있지 않습니다. 저장소가 공개라서 서버가 코드를 받는 데 인증이 필요 없습니다.
- 서버 접속은 SSH 키로 합니다. 접속할 PC의 공개키를 서버의 `/home/sang/.ssh/authorized_keys` 에 등록합니다. 개인키는 각자의 PC `~/.ssh/` 에만 둡니다.
- 서버는 랩실 내부망과 Tailscale 에서만 SSH 로 닿습니다. Tailscale 은 랩실 계정(iialab.kit)이 기기를 공유해 줘야 보입니다.
- 외부 공개에 Cloudflare 터널을 쓰게 되면 터널 인증 파일은 서버의 `~/.cloudflared/` 에만 둡니다.

## 7. 알려진 제약

- 서버가 재시작되면 진행 중인 대전과 방이 사라집니다. 서버 코드를 develop 에 합칠 때는 대전 중인 사람이 없는 시간에 하는 것이 좋습니다.
- 이 서버는 여러 사람이 같이 쓰는 랩실 서버입니다. 디스크가 94% 차 있어(여유 약 57GB) 여유가 줄면 빌드가 실패할 수 있습니다. 이 구성이 쓰는 용량은 약 800MB 입니다.
- 관리자 권한 없이 구성했기 때문에 방화벽 설정은 확인·변경하지 못했습니다. 내부망의 다른 PC에서 5300 으로 접속이 안 되면 관리자에게 `sudo ufw allow 5300/tcp` 를 요청해야 합니다.
