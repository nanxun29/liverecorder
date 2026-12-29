#!/usr/bin/env bash
set -euo pipefail

IMAGE=${1:?usage: smoke-docker-image.sh image platform}
PLATFORM=${2:?platform is required}
SUFFIX="${GITHUB_RUN_ID:-local}-${PLATFORM##*/}"
NETWORK="liverecorder-smoke-$SUFFIX"
DATABASE="liverecorder-db-$SUFFIX"
APP="liverecorder-app-$SUFFIX"
cleanup() {
  docker logs "$APP" 2>&1 || true
  docker rm -f "$APP" "$DATABASE" >/dev/null 2>&1 || true
  docker network rm "$NETWORK" >/dev/null 2>&1 || true
}
trap cleanup EXIT
docker network create "$NETWORK" >/dev/null
docker run -d --name "$DATABASE" --network "$NETWORK" \
  -e POSTGRES_DB=live_recorder -e POSTGRES_USER=live_recorder \
  -e POSTGRES_PASSWORD=ci-smoke-password postgres:16-alpine >/dev/null
ready=0
for attempt in $(seq 1 60); do
  if docker exec "$DATABASE" pg_isready -U live_recorder -d live_recorder; then
    ready=1; break
  fi
  sleep 2
done
test "$ready" = 1
docker run -d --platform "$PLATFORM" --name "$APP" --network "$NETWORK" \
  -e "ConnectionStrings__DefaultConnection=Host=$DATABASE;Port=5432;Database=live_recorder;Username=live_recorder;Password=ci-smoke-password" \
  "$IMAGE" >/dev/null
ready=0
for attempt in $(seq 1 90); do
  if docker exec "$APP" curl -fsS http://localhost:8080/health/ready; then
    ready=1; break
  fi
  sleep 2
done
test "$ready" = 1
docker exec "$APP" curl -fsS http://localhost:8080/health | grep '"status":"healthy"' >/dev/null
docker exec "$APP" curl -fsS http://localhost:8080/api/auth/oauth/provider >/dev/null
docker exec "$APP" curl -fsS http://localhost:8080/api/openapi/ai.json | grep '"openapi"' >/dev/null
docker exec "$APP" curl -fsS http://localhost:8080/ | grep -i '<!doctype html>' >/dev/null
docker exec "$APP" curl -fsS http://localhost:8080/record-tasks | grep -i '<!doctype html>' >/dev/null
docker exec "$APP" ffmpeg -version >/dev/null
docker exec "$APP" node --version
docker exec "$APP" test -s /app/wwwroot/index.html
printf 'Smoke test passed: %s (%s)\n' "$IMAGE" "$PLATFORM"
