#!/bin/sh

# Deprecated compatibility script. Prefer the built-in persistent OpenList upload
# queue configured in the Web admin. No endpoint or credentials are stored here.

OPENLIST_BASE_URL="${OPENLIST_BASE_URL:-}"
OPENLIST_USERNAME="${OPENLIST_USERNAME:-}"
OPENLIST_PASSWORD="${OPENLIST_PASSWORD:-}"
OPENLIST_SOURCE_ROOT="${OPENLIST_SOURCE_ROOT:-}"
OPENLIST_DESTINATION_ROOT="${OPENLIST_DESTINATION_ROOT:-}"

segment_path="$LIVE_RECORDER_SEGMENT_FILE_PATH"
danmaku_path="$LIVE_RECORDER_DANMAKU_FILE_PATH"
platform="$LIVE_RECORDER_PLATFORM"

log_file="$LIVE_RECORDER_SCRIPT_LOG_PATH"

log() {
  echo "[$(date '+%Y-%m-%d %H:%M:%S')] $*" >> "$log_file"
}

# =========================
# 参数检查
# =========================

if [ -z "$OPENLIST_BASE_URL" ] || [ -z "$OPENLIST_USERNAME" ] || [ -z "$OPENLIST_PASSWORD" ]; then
  echo "错误：请通过环境变量配置 OPENLIST_BASE_URL、OPENLIST_USERNAME 和 OPENLIST_PASSWORD" >&2
  exit 1
fi

if [ -z "$OPENLIST_SOURCE_ROOT" ] || [ -z "$OPENLIST_DESTINATION_ROOT" ]; then
  echo "错误：请通过环境变量配置 OPENLIST_SOURCE_ROOT 和 OPENLIST_DESTINATION_ROOT" >&2
  exit 1
fi

if [ -z "$segment_path" ]; then
  log "错误：LIVE_RECORDER_SEGMENT_FILE_PATH 为空"
  exit 1
fi

if [ -z "$danmaku_path" ]; then
  log "错误：LIVE_RECORDER_DANMAKU_FILE_PATH 为空"
  exit 1
fi

if [ -z "$platform" ]; then
  log "错误：LIVE_RECORDER_PLATFORM 为空"
  exit 1
fi

# =========================
# 简单 JSON 字符串转义
# =========================

json_escape() {
  printf '%s' "$1" | sed 's/\\/\\\\/g; s/"/\\"/g'
}

# 从响应里抽取业务 code
extract_code() {
  printf '%s' "$1" | sed -n 's/.*"code"[[:space:]]*:[[:space:]]*\([0-9][0-9]*\).*/\1/p'
}

# =========================
# 1. 获取主播名和日期
# =========================

anchor_name=$(printf '%s\n' "$segment_path" | awk -F'/' '{print $(NF-2)}')
record_date=$(printf '%s\n' "$segment_path" | awk -F'/' '{print $(NF-1)}')

video_filename=$(basename "$segment_path")
danmaku_filename=$(basename "$danmaku_path")

log "主播名: $anchor_name"
log "日期: $record_date"
log "视频文件名: $video_filename"
log "弹幕文件名: $danmaku_filename"

remote_dir="${OPENLIST_DESTINATION_ROOT%/}/$platform/$anchor_name/$record_date"
src_dir="${OPENLIST_SOURCE_ROOT%/}/$platform/$anchor_name/$record_date"

log "OpenList 源目录: $src_dir"
log "OpenList 目标目录: $remote_dir"

# 转义后用于 JSON
username_json=$(json_escape "$OPENLIST_USERNAME")
password_json=$(json_escape "$OPENLIST_PASSWORD")
remote_dir_json=$(json_escape "$remote_dir")
src_dir_json=$(json_escape "$src_dir")
video_filename_json=$(json_escape "$video_filename")
danmaku_filename_json=$(json_escape "$danmaku_filename")

# =========================
# 2. 登录获取 token
# =========================

login_resp=$(curl -sS --location --request POST "$OPENLIST_BASE_URL/api/auth/login" \
  --header 'Content-Type: application/json' \
  --data-raw "{\"username\":\"$username_json\",\"password\":\"$password_json\"}")

login_code=$(extract_code "$login_resp")
token=$(printf '%s' "$login_resp" | sed -n 's/.*"token"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p')

if [ "$login_code" != "200" ] || [ -z "$token" ]; then
  log "错误：登录失败，响应: $login_resp"
  exit 1
fi

log "OpenList 登录成功"

# =========================
# 3. 递归创建目标目录
#    OpenList 的 /api/fs/mkdir 在部分网盘驱动（如移动云盘）上
#    不会自动创建父目录，父目录缺失时会报
#    "failed to get parent dir [...]: object not found"。
#    因此这里从根开始逐级 list + mkdir，确保每一层父目录都已存在。
# =========================

# 先判断完整目标目录是否已存在，存在则直接跳过创建
list_resp=$(curl -sS --location --request POST "$OPENLIST_BASE_URL/api/fs/list" \
  --header "Authorization: $token" \
  --header 'Content-Type: application/json' \
  --data-raw "{\"path\":\"$remote_dir_json\",\"password\":\"\",\"refresh\":false,\"page\":1,\"per_page\":1}")
list_code=$(extract_code "$list_resp")

if [ "$list_code" = "200" ]; then
  log "目标目录已存在: $remote_dir"
else
  log "目标目录不存在，逐级创建: $remote_dir"

  accum=""
  old_ifs="$IFS"
  IFS='/'
  for seg in $remote_dir; do
    [ -z "$seg" ] && continue
    accum="$accum/$seg"
    accum_json=$(json_escape "$accum")

    # 该层是否已存在？存在则跳过，避免无谓 mkdir 报错
    seg_list=$(curl -sS --location --request POST "$OPENLIST_BASE_URL/api/fs/list" \
      --header "Authorization: $token" \
      --header 'Content-Type: application/json' \
      --data-raw "{\"path\":\"$accum_json\",\"password\":\"\",\"refresh\":false,\"page\":1,\"per_page\":1}")
    seg_code=$(extract_code "$seg_list")
    if [ "$seg_code" = "200" ]; then
      continue
    fi

    mk_resp=$(curl -sS --location --request POST "$OPENLIST_BASE_URL/api/fs/mkdir" \
      --header "Authorization: $token" \
      --header 'Content-Type: application/json' \
      --data-raw "{\"path\":\"$accum_json\"}")
    mk_code=$(extract_code "$mk_resp")
    if [ "$mk_code" != "200" ]; then
      IFS="$old_ifs"
      log "错误：创建目录失败 ($accum)，响应: $mk_resp"
      exit 1
    fi
    log "已创建: $accum"
  done
  IFS="$old_ifs"

  log "目标目录创建成功: $remote_dir"
fi

# =========================
# 4. 移动文件到目标目录
# =========================

move_resp=$(curl -sS --location --request POST "$OPENLIST_BASE_URL/api/fs/move" \
  --header 'Content-Type: application/json' \
  --header "Authorization: $token" \
  --data-raw "{\"src_dir\":\"$src_dir_json\",\"dst_dir\":\"$remote_dir_json\",\"names\":[\"$danmaku_filename_json\",\"$video_filename_json\"]}")

move_code=$(extract_code "$move_resp")

if [ "$move_code" = "200" ]; then
  log "文件移动成功: $danmaku_filename, $video_filename -> $remote_dir"
else
  log "错误：文件移动失败，响应: $move_resp"
  exit 1
fi

exit 0
