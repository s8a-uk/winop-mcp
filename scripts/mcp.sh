#!/usr/bin/env bash
# Calls WinOp's MCP server from WSL. usage: mcp.sh <method> [paramsJson]  example: mcp.sh tools/call '{"name":"status","arguments":{}}'
# Environment variables: WINOP_PORT (default 47800), WINOP_TIMEOUT (seconds, default 10)
set -euo pipefail
[ $# -ge 1 ] || { echo "usage: $0 <method> [paramsJson]" >&2; exit 2; }
. "$(dirname "$(readlink -f "$0")")/winop-env.sh"
token=$(tr -d '\r\n' < "$token_file")
body="{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"$1\",\"params\":${2:-{\}}}"
# Passing the token directly with -H would show it in ps, so pass the config through stdin
printf 'header = "Authorization: Bearer %s"\n' "$token" | curl -sS -m "${WINOP_TIMEOUT:-10}" -K - \
  -H 'Accept: application/json, text/event-stream' -H 'Content-Type: application/json' \
  -d "$body" "$winop_url"
echo
