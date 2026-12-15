#!/usr/bin/env bash
# headersHelper for Claude Code: prints the Authorization header read from token.txt at connect time,
# so the token is not stored in ~/.claude.json nor shown on a command line.
# When given the registered host ($1), refuses to output the token if the current WSL adapter IP no longer matches.
set -euo pipefail
. "$(dirname "$(readlink -f "$0")")/winop-env.sh"
if [ $# -ge 1 ] && [ "$1" != "$host" ]; then
  echo "registered host $1 does not match the current WSL host ($host); re-run register-claude.sh" >&2
  exit 1
fi
if [ ! -r "$token_file" ]; then
  echo "token file not found: $token_file (start WinOp.exe once first)" >&2
  exit 1
fi
token=$(tr -d '\r\n' < "$token_file")
if [ -z "$token" ]; then
  echo "token file is empty: $token_file" >&2
  exit 1
fi
printf '{"Authorization":"Bearer %s"}\n' "$token"
