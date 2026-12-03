#!/usr/bin/env bash
# Karambol 테스트 빌드 페이지(https://aitest.wooridev.com/carrom/)를 올린다. Git Bash에서 실행한다.
# 모양과 올리는 방식은 Ludo 저장소의 Tools/hub(https://aitest.wooridev.com/ludo/)와 같다.
#
#   tools/hub/deploy.sh                       페이지(index.html, hub.json, qr.js, icon.png, shot.jpg)만 올림
#   tools/hub/deploy.sh <빌드 파일>...        빌드 파일을 올리고 페이지도 올림(.zip은 pc/, .apk는 apk/)
#
# 새 빌드를 올릴 때는 먼저 hub.json의 builds(파일 이름·크기·sha256·커밋)와 notes(패치노트)를 고친다.
# 서버 위치는 /srv/playcoc/carrom 이다. 사이트 루트(/srv/playcoc)의 하위 폴더라 웹 서버 설정을 바꿀 필요가 없다.
# 사이트 전체가 GitHub 로그인 뒤에 있어서, 올린 뒤 확인은 서버의 파일 크기와 해시로 한다.
#
# ssh 호스트(user@host)는 환경 변수 CARROM_DEV_HOST, 없으면 이 폴더의 .host 파일 첫 줄에서 읽는다.
# 이 저장소는 공개라서 호스트를 파일에 적어 두지 않는다(.host는 .gitignore에 들어 있다).
set -euo pipefail

HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
HOST=${CARROM_DEV_HOST:-$( [ -f "$HERE/.host" ] && head -n1 "$HERE/.host" | tr -d '\r' || true )}
[ -n "$HOST" ] || { echo "[오류] ssh 호스트가 없습니다. CARROM_DEV_HOST=user@host 로 실행하거나 tools/hub/.host 에 적으세요" >&2; exit 1; }
DIR=/srv/playcoc/carrom

put() { # put <로컬 파일> <서버 상대 경로>: 임시 이름으로 올린 뒤 바꿔치기한다
  ssh "$HOST" "cat > '$DIR/.$(basename "$2").tmp' && chmod 644 '$DIR/.$(basename "$2").tmp' && mv '$DIR/.$(basename "$2").tmp' '$DIR/$2'" < "$1"
  local remote local_size
  remote=$(ssh "$HOST" "stat -c %s '$DIR/$2'")
  local_size=$(stat -c %s "$1")
  [ "$remote" = "$local_size" ] || { echo "[오류] 크기가 다릅니다: $2 (로컬 $local_size, 서버 $remote)" >&2; exit 1; }
  echo "  올림: $2 ($remote bytes)"
}

node -e 'JSON.parse(require("fs").readFileSync(process.argv[1], "utf8"))' "$HERE/hub.json" || { echo "[오류] hub.json 형식이 잘못됐습니다" >&2; exit 1; }

ssh "$HOST" "mkdir -p '$DIR/pc' '$DIR/apk'"

for FILE in "$@"; do
  [ -f "$FILE" ] || { echo "[오류] 파일이 없습니다: $FILE" >&2; exit 1; }
  NAME=$(basename "$FILE")
  case "$NAME" in *.apk) SUB=apk ;; *.zip) SUB=pc ;; *) echo "[오류] .apk 또는 .zip만 올릴 수 있습니다: $NAME" >&2; exit 1 ;; esac
  grep -q "\"$NAME\"" "$HERE/hub.json" || { echo "[오류] hub.json의 builds에 $NAME 이 없습니다. 먼저 hub.json을 고치세요" >&2; exit 1; }
  echo "== 빌드 올리기: $NAME"
  ssh "$HOST" "cat > '$DIR/$SUB/.$NAME.tmp' && chmod 644 '$DIR/$SUB/.$NAME.tmp' && mv '$DIR/$SUB/.$NAME.tmp' '$DIR/$SUB/$NAME'" < "$FILE"
  REMOTE_SHA=$(ssh "$HOST" "sha256sum '$DIR/$SUB/$NAME'" | cut -d' ' -f1)
  LOCAL_SHA=$(sha256sum "$FILE" | cut -d' ' -f1)
  [ "$REMOTE_SHA" = "$LOCAL_SHA" ] || { echo "[오류] 올린 파일의 해시가 다릅니다" >&2; exit 1; }
  echo "  올림: $SUB/$NAME (sha256 $REMOTE_SHA)"
done

echo "== 페이지 올리기"
for f in icon.png shot.jpg qr.js hub.json index.html; do
  [ -f "$HERE/$f" ] && put "$HERE/$f" "$f"
done
echo "== 끝: https://aitest.wooridev.com/carrom/"
