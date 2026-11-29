#!/usr/bin/env bash
set -euo pipefail

# Pin the official Linux amd64 binary and verify it before execution.
VERSION=1.0.4
SHA256=efc8097bc233cfda022cc5e598f082ddc2caaace9d935d4801f6a7c79c1943c4
test "$(uname -m)" = x86_64
DESTINATION="${RUNNER_TEMP:?RUNNER_TEMP is required}/fnpack"
curl --fail --silent --show-error --location --retry 3 \
  "https://static2.fnnas.com/fnpack/fnpack-$VERSION-linux-amd64" -o "$DESTINATION"
printf '%s  %s\n' "$SHA256" "$DESTINATION" | sha256sum --check
chmod 0755 "$DESTINATION"
printf 'FNPACK=%s\n' "$DESTINATION" >> "${GITHUB_ENV:?GITHUB_ENV is required}"
