#!/usr/bin/env bash
# Quoridor 온라인 서버를 리눅스 서버에 처음 설치한다 (관리자 권한 없이, 로그인한 사용자 계정으로).
#
#   bash install.sh
#
# 하는 일:
#   1. ~/quoridor-server 아래에 빌드용 소스(Server/ 와 Assets/script/ 만)와 .NET SDK 를 받는다
#   2. 사용자 서비스(systemd --user)로 게임 서버와 자동 배포 타이머를 등록한다
#   3. 로그아웃하거나 재부팅해도 계속 실행되도록 linger 를 켠다
#   4. 최신 develop 으로 첫 배포를 한다
# 다시 실행해도 안전하다 (이미 있는 것은 건너뛴다).
set -euo pipefail

ROOT="${QUORIDOR_ROOT:-$HOME/quoridor-server}"
REPO_URL="${QUORIDOR_REPO:-https://github.com/bocchi428/quoridor.git}"
BRANCH="${QUORIDOR_BRANCH:-develop}"
PORT="${QUORIDOR_PORT:-5300}"
UNITS="$HOME/.config/systemd/user"

mkdir -p "$ROOT" "$UNITS"

# 1. 소스: Unity 프로젝트 전체가 아니라 서버 빌드에 필요한 폴더만 받는다
if [ ! -d "$ROOT/repo/.git" ]; then
  git clone --filter=blob:none --no-checkout --branch "$BRANCH" "$REPO_URL" "$ROOT/repo"
  git -C "$ROOT/repo" sparse-checkout set --cone Server Assets/script
  git -C "$ROOT/repo" checkout --quiet "$BRANCH"
fi

# 2. .NET SDK (빌드용). 서버 프로젝트의 TargetFramework 에 맞춘다.
if [ ! -x "$ROOT/dotnet/dotnet" ]; then
  channel="$(grep -o '<TargetFramework>net[0-9.]*' "$ROOT/repo/Server/QuoridorServer/QuoridorServer.csproj" | sed 's/.*net//')"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$ROOT/dotnet-install.sh"
  bash "$ROOT/dotnet-install.sh" --channel "${channel:-9.0}" --install-dir "$ROOT/dotnet"
fi

# 3. 배포 실행기: 저장소의 최신 배포 스크립트를 사본으로 떠서 실행한다
#    (실행 도중 git checkout 으로 스크립트 파일이 바뀌어도 안전하도록)
cat > "$ROOT/run-deploy.sh" <<EOF
#!/usr/bin/env bash
set -euo pipefail
export QUORIDOR_ROOT="$ROOT" QUORIDOR_BRANCH="$BRANCH" QUORIDOR_PORT="$PORT"
git -C "$ROOT/repo" fetch --quiet origin "$BRANCH"
git -C "$ROOT/repo" show "origin/$BRANCH:Server/deploy/quoridor-deploy.sh" > "$ROOT/.deploy.sh.new" 2>/dev/null \\
  && mv "$ROOT/.deploy.sh.new" "$ROOT/.deploy.sh" || rm -f "$ROOT/.deploy.sh.new"
exec bash "$ROOT/.deploy.sh" "\$@"
EOF
chmod +x "$ROOT/run-deploy.sh"
# 저장소에 배포 스크립트가 아직 없을 때(처음 설치)는 이 설치 파일 옆의 것을 쓴다
[ -f "$ROOT/.deploy.sh" ] || cp "$(dirname "$0")/quoridor-deploy.sh" "$ROOT/.deploy.sh"

# 4. 서비스
cat > "$UNITS/quoridor-server.service" <<EOF
[Unit]
Description=Quoridor online game server (port $PORT)
After=network-online.target
Wants=network-online.target

[Service]
WorkingDirectory=$ROOT/current
ExecStart=$ROOT/current/QuoridorServer
Environment=QUORIDOR_PORT=$PORT
Environment=DOTNET_gcServer=0
Restart=always
RestartSec=3

[Install]
WantedBy=default.target
EOF

cat > "$UNITS/quoridor-deploy.service" <<EOF
[Unit]
Description=Quoridor server auto deploy (checks $BRANCH)

[Service]
Type=oneshot
ExecStart=$ROOT/run-deploy.sh
EOF

cat > "$UNITS/quoridor-deploy.timer" <<EOF
[Unit]
Description=Check $BRANCH for Quoridor server changes every 2 minutes

[Timer]
OnBootSec=1min
OnUnitActiveSec=2min

[Install]
WantedBy=timers.target
EOF

systemctl --user daemon-reload
loginctl enable-linger "$USER" || echo "linger 를 켜지 못했습니다. 관리자에게 'sudo loginctl enable-linger $USER' 를 요청하세요 (재부팅 후 자동 시작에 필요)."

# 5. 첫 배포, 그 다음 자동 시작 등록
"$ROOT/run-deploy.sh" --force
systemctl --user enable quoridor-server.service
systemctl --user enable --now quoridor-deploy.timer
"$ROOT/run-deploy.sh" --status
