#!/usr/bin/env bash
# Quoridor 온라인 서버 자동 배포 (랩실 서버에서 실행).
#
# develop 브랜치를 확인해서 서버에 영향을 주는 파일이 바뀌었을 때만
#   빌드 → 테스트 → 새 버전으로 교체 → 서비스 재시작 → 상태 확인
# 을 한다. 빌드나 테스트가 실패하면 실행 중인 서버는 그대로 둔다.
# 교체 후 상태 확인에 실패하면 바로 이전 버전으로 되돌린다.
#
# 사용법:
#   quoridor-deploy.sh             바뀐 것이 있을 때만 배포 (타이머가 2분마다 실행)
#   quoridor-deploy.sh --force     바뀐 것이 없어도 최신 develop 으로 다시 배포
#   quoridor-deploy.sh --rollback  바로 이전 버전으로 되돌리기
#   quoridor-deploy.sh --status    현재 상태 보기
#
# 이 파일은 저장소의 Server/deploy/ 에 있고, 서버에서는 run-deploy.sh 가 최신 사본을 받아 실행한다.
set -euo pipefail

ROOT="${QUORIDOR_ROOT:-$HOME/quoridor-server}"
REPO="$ROOT/repo"            # 빌드용 소스 (Server/ 와 Assets/script/ 만 받는다)
RELEASES="$ROOT/releases"    # 버전별 실행 파일
CURRENT="$ROOT/current"      # 지금 서비스가 실행하는 버전을 가리키는 링크
STATE="$ROOT/state"
BRANCH="${QUORIDOR_BRANCH:-develop}"
SERVICE="quoridor-server.service"
PORT="${QUORIDOR_PORT:-5300}"
KEEP=5                       # 남겨 둘 이전 버전 수

# 이 경로가 바뀌었을 때만 서버를 다시 배포한다 (Unity 화면·카메라·소리만 바뀌면 건드리지 않는다).
# QuoridorServer.csproj 가 가져다 쓰는 파일이 늘어나면 여기에도 추가한다.
WATCH=(
  "Server"
  "Assets/script/AI/QuoridorBoard.cs"
  "Assets/script/Online/OnlineProtocol.cs"
)

export DOTNET_ROOT="$ROOT/dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

mkdir -p "$RELEASES" "$STATE"

log() { echo "[$(date '+%Y-%m-%d %H:%M:%S')] $*"; }

healthy() {
  local i
  for i in $(seq 1 30); do
    if [ "$(curl -fsS -m 2 "http://127.0.0.1:$PORT/healthz" 2>/dev/null)" = "ok" ]; then return 0; fi
    sleep 1
  done
  return 1
}

current_sha() { [ -L "$CURRENT" ] && basename "$(readlink -f "$CURRENT")" || echo ""; }

# 서버에 영향을 주는 파일들의 내용 지문. 지문이 같으면 서버 코드는 같은 것이다.
fingerprint() { git -C "$REPO" ls-tree "$1" -- "${WATCH[@]}" | sha1sum | cut -d' ' -f1; }
release_fp() { cat "$RELEASES/$1/.fingerprint" 2>/dev/null || echo ""; }

activate() {   # activate <sha>: 링크를 바꾸고 서비스를 다시 시작한 뒤 상태를 확인한다
  ln -sfn "$RELEASES/$1" "$CURRENT.new"
  mv -T "$CURRENT.new" "$CURRENT"
  systemctl --user restart "$SERVICE"
  healthy
}

status() {
  echo "실행 중인 버전 : $(current_sha)"
  echo "이전 버전      : $(cat "$STATE/previous_sha" 2>/dev/null || echo -)"
  echo "마지막 실패    : $(cat "$STATE/failed_sha" 2>/dev/null || echo -)"
  echo "서비스         : $(systemctl --user is-active "$SERVICE" 2>/dev/null || true)"
  echo "상태 확인      : $(curl -fsS -m 2 "http://127.0.0.1:$PORT/healthz" 2>/dev/null || echo 응답 없음)"
  echo "보관 중인 버전 : $(ls -1t "$RELEASES" 2>/dev/null | tr '\n' ' ')"
}

MODE="${1:-auto}"

if [ "$MODE" = "--status" ]; then status; exit 0; fi

# 배포가 겹치지 않게 한다
exec 9>"$STATE/deploy.lock"
if ! flock -n 9; then log "다른 배포가 진행 중이라 건너뜁니다."; exit 0; fi

if [ "$MODE" = "--rollback" ]; then
  prev="$(cat "$STATE/previous_sha" 2>/dev/null || true)"
  if [ -z "$prev" ] || [ ! -d "$RELEASES/$prev" ]; then log "되돌릴 이전 버전이 없습니다."; exit 1; fi
  cur="$(current_sha)"
  log "이전 버전으로 되돌립니다: $cur → $prev"
  if activate "$prev"; then
    echo "$cur" > "$STATE/previous_sha"
    # 되돌린 버전의 서버 코드는, 서버 코드가 다시 바뀔 때까지 자동으로 배포하지 않는다
    echo "$cur" > "$STATE/failed_sha"
    release_fp "$cur" > "$STATE/failed_fp"
    log "되돌리기 완료."
    exit 0
  fi
  log "되돌린 버전도 상태 확인에 실패했습니다. journalctl --user -u $SERVICE 를 확인하세요."
  exit 1
fi

cd "$REPO"
git fetch --quiet origin "$BRANCH"
new="$(git rev-parse "origin/$BRANCH")"
cur="$(current_sha)"

newfp="$(fingerprint "$new")"

if [ "$MODE" != "--force" ]; then
  [ "$new" = "$cur" ] && exit 0
  [ "$new" = "$(cat "$STATE/checked_sha" 2>/dev/null || true)" ] && exit 0   # 이미 확인한 커밋
  echo "$new" > "$STATE/checked_sha"
  if [ -n "$cur" ] && [ "$newfp" = "$(release_fp "$cur")" ]; then
    log "새 커밋 ${new:0:8}: 서버 관련 변경이 없어 배포하지 않습니다."
    exit 0
  fi
  if [ "$newfp" = "$(cat "$STATE/failed_fp" 2>/dev/null || true)" ]; then
    log "새 커밋 ${new:0:8}: 서버 코드가 지난번 실패한(또는 되돌린) 것과 같아 배포하지 않습니다. 서버 코드를 고치거나 --force 로 배포하세요."
    exit 0
  fi
  if [ -n "$cur" ] && git cat-file -e "$cur^{commit}" 2>/dev/null; then
    log "서버 관련 변경을 발견했습니다 (${cur:0:8} → ${new:0:8}):"
    git diff --name-only "$cur" "$new" -- "${WATCH[@]}" | sed 's/^/    /'
  fi
fi

log "배포 시작: ${new:0:8}"
git checkout --quiet --force --detach "$new"

fail() {
  echo "$new" > "$STATE/failed_sha"
  echo "$newfp" > "$STATE/failed_fp"
  log "실패: $1. 실행 중인 서버는 그대로 둡니다. (같은 서버 코드는 다시 시도하지 않습니다. 고친 커밋이 올라오면 다시 배포합니다)"
  exit 1
}

# 1. 테스트 (서버와 규칙 코드). 테스트는 자체 포트를 쓰므로 실행 중인 서버에 영향이 없다.
log "테스트 실행..."
( cd Server/Tests && dotnet run -c Release ) > "$STATE/last-test.log" 2>&1 || { tail -15 "$STATE/last-test.log"; fail "테스트 실패"; }
tail -1 "$STATE/last-test.log"

# 2. 빌드: 런타임을 포함한 실행 파일 (서버에 .NET 을 따로 설치하지 않아도 된다)
out="$RELEASES/$new"
rm -rf "$out.tmp"
log "빌드..."
dotnet publish Server/QuoridorServer/QuoridorServer.csproj -c Release -r linux-x64 --self-contained true -o "$out.tmp" \
  > "$STATE/last-build.log" 2>&1 || { tail -15 "$STATE/last-build.log"; rm -rf "$out.tmp"; fail "빌드 실패"; }
echo "$newfp" > "$out.tmp/.fingerprint"
if [ "$out" = "$(readlink -f "$CURRENT" 2>/dev/null || true)" ]; then
  # 실행 중인 버전을 --force 로 다시 만드는 경우: 서비스를 잠깐 멈추고 바꾼다
  systemctl --user stop "$SERVICE" || true
fi
rm -rf "$out"
mv "$out.tmp" "$out"
chmod +x "$out/QuoridorServer"

# 3. 교체 → 재시작 → 상태 확인. 실패하면 이전 버전으로 되돌린다.
log "서비스 교체 및 재시작..."
if activate "$new"; then
  [ -n "$cur" ] && [ "$cur" != "$new" ] && echo "$cur" > "$STATE/previous_sha"
  rm -f "$STATE/failed_sha" "$STATE/failed_fp"
  log "배포 완료: ${new:0:8} (상태 확인 ok)"
else
  log "새 버전이 상태 확인에 실패했습니다."
  echo "$new" > "$STATE/failed_sha"
  echo "$newfp" > "$STATE/failed_fp"
  if [ -n "$cur" ] && [ "$cur" != "$new" ] && [ -d "$RELEASES/$cur" ] && activate "$cur"; then
    log "이전 버전 ${cur:0:8} 으로 되돌렸습니다."
  else
    log "되돌리기도 실패했습니다. journalctl --user -u $SERVICE 를 확인하세요."
  fi
  exit 1
fi

# 4. 오래된 버전 정리 (실행 중인 것과 바로 이전 것은 남긴다)
prev="$(cat "$STATE/previous_sha" 2>/dev/null || true)"
ls -1t "$RELEASES" | tail -n +$((KEEP + 1)) | while read -r old; do
  [ "$old" = "$new" ] || [ "$old" = "$prev" ] || rm -rf "${RELEASES:?}/$old"
done
