#!/usr/bin/env bash
# Prints the command that registers WinOp with Claude Code (does not run it). The token is not in it:
# Claude Code runs winop-headers.sh on connect, which reads token.txt and refuses if the WSL adapter IP changed.
# In WSL2 NAT mode, Windows assigns a new WSL adapter IP on reboot; re-run this script after a reboot (or use mirrored networking).
set -euo pipefail
. "$(dirname "$(readlink -f "$0")")/winop-env.sh"
helper=$(dirname "$(readlink -f "$0")")/winop-headers.sh
sh_quote() { local s=$1; s=${s//"'"/"'\\''"}; printf "'%s'" "$s"; }
json_escape() { local s=$1; s=${s//\\/\\\\}; s=${s//\"/\\\"}; printf '%s' "$s"; }
# Invoke through bash with quoted path so spaces in Windows usernames and missing +x bits on /mnt/c still work.
# Pass the registered host so winop-headers.sh never sends the token to a stale IP after a reboot.
cmd="bash $(sh_quote "$helper") $(sh_quote "$host")"
json=$(printf '{"type":"http","url":"%s","headersHelper":"%s"}' "$(json_escape "$winop_url")" "$(json_escape "$cmd")")
echo "claude mcp remove -s user winop 2>/dev/null || true; claude mcp add-json -s user winop $(sh_quote "$json")"
# Note for when a long type_text is cut off by the client's timeout (not confirmed on real hardware):
#   The tool-call timeout can be changed with the environment variable MCP_TOOL_TIMEOUT (milliseconds) or the per-server timeout in .mcp.json (milliseconds; values under 1000 are ignored). Progress notifications do not extend it (wall-clock limit)
echo "# If a long type_text gets cut off, set MCP_TOOL_TIMEOUT=<milliseconds> before starting claude (not confirmed on real hardware)" >&2
