#!/usr/bin/env bash
# Privilege matrix test: calls the servers of three privilege levels (Medium 47810 / uiAccess 47801 / administrator 47802) from the Windows side via 127.0.0.1 and prints a results table.
# Prerequisite: scripts/privilege-matrix/admin-session.ps1 has been run as administrator (wait until priv-test-ready.flag appears). Runs with normal privileges only. Places priv-test-done.flag at the end (the administrator side cleans up)
# usage: matrix.sh [--hook]   --hook: also checks whether the Medium hook picks up physical input in front of the administrator's receiver (operate the mouse or keys within 15 seconds)
# Output contains only the administrator receiver's (winforms target) rows, counts and codes. Titles of other windows and element contents are not printed. Images are not saved
set -uo pipefail
HOOK=false; [ "${1:-}" = "--hook" ] && HOOK=true
TITLE='WinOp Test Target - WinForms'
# The Medium server is the staged exe on its own port, never the resident WinOp (47800)
PORTS=(47810 47801 47802)
la=$(cd /mnt/c && wslpath "$(cmd.exe /c echo %LOCALAPPDATA% 2>/dev/null | tr -d '\r')")
root="$la/winop-mcp"; W="$root/priv-test"
MCPCALL=$(wslpath -w "$W/mcp-call.ps1"); PARAMS=$(wslpath -w "$W/p.json")
WINOP_EXE=$(wslpath -w "$W/WinOp.exe"); UIA_EXE='C:\Program Files\WinOp\WinOpUiAccess.exe'
started_medium=false
declare -A R   # R[<port>.<row>]=value
pws() { powershell.exe -NoProfile -ExecutionPolicy Bypass "$@" 2>&1 | tr -d '\r'; }

# call <port> <tool> [argsJson] [tokenPath]: one line of JSON-RPC response ("error: ..." on failure)
call() {
  printf '{"name":"%s","arguments":%s}' "$2" "${3:-{\}}" > "$W/p.json"
  if [ $# -ge 4 ]; then pws -File "$MCPCALL" -Url "http://127.0.0.1:$1/mcp" -Method tools/call -ParamsJson "@$PARAMS" -TokenPath "$4" | sed '/^status=/d'
  else pws -File "$MCPCALL" -Url "http://127.0.0.1:$1/mcp" -Method tools/call -ParamsJson "@$PARAMS" | sed '/^status=/d'; fi
}
text()  { jq -r '[.result.content[]?|select(.type=="text").text]|join("\n")' <<<"$1" 2>/dev/null; }
iserr() { [ "$(jq -r '.result.isError // false' <<<"$1" 2>/dev/null)" = true ]; }
ecode() { text "$1" | jq -r '.error.code' 2>/dev/null; }
nimg()  { jq -r '[.result.content[]?|select(.type=="image")]|length' <<<"$1" 2>/dev/null; }
# Transient refusals of input tools (physical input, foregrounding failure) are retried up to 3 times
retry() { local r i; for i in 1 2 3; do r=$("$@"); iserr "$r" && case "$(ecode "$r")" in user_active|foreground_denied) sleep 2; continue;; esac; break; done; echo "$r"; }
up() { [[ "$(call "$1" status)" == *integrity* ]]; }
wait_up() { for _ in $(seq 40); do up "$1" && return 0; sleep 0.5; done; return 1; }

finish() {
  #   Stop the Medium we started and prompt the administrator side to clean up (the administrator side stops the uiAccess exe; also try stopping it from normal privileges)
  $started_medium && pws -Command "Get-Process WinOp -ErrorAction SilentlyContinue | Where-Object { \$_.Path -eq '$WINOP_EXE' } | Stop-Process -Force -ErrorAction SilentlyContinue" >/dev/null
  pws -Command "Get-Process WinOpUiAccess -ErrorAction SilentlyContinue | Where-Object { \$_.Path -eq '$UIA_EXE' } | Stop-Process -Force -ErrorAction SilentlyContinue" >/dev/null
  n0=$(grep -c 'cleanup done' "$root/log/priv-test.log" 2>/dev/null)
  date -Is > "$root/priv-test-done.flag"
  echo "done flag written; waiting for the admin cleanup (max 120 s)"
  for _ in $(seq 120); do [ "$(grep -c 'cleanup done' "$root/log/priv-test.log" 2>/dev/null)" -gt "${n0:-0}" ] && break; sleep 1; done
  grep -E 'cleanup done|error:' "$root/log/priv-test.log" | tail -2 | sed 's/^[0-9-]* [0-9:.]* //'
}
trap finish EXIT

# --- Preparation ---
for _ in $(seq 120); do [ -f "$root/priv-test-ready.flag" ] && break; sleep 1; done
[ -f "$root/priv-test-ready.flag" ] || { echo "admin session not ready (no priv-test-ready.flag); see $root/log/priv-test.log"; exit 1; }
up 47810 || { started_medium=true; pws -Command "Start-Process -FilePath '$WINOP_EXE' -ArgumentList '--local-only','--port','47810' -WindowStyle Hidden" >/dev/null; }
# uiAccess is started from here, with normal privileges (no elevation): starting it from the administrator session would give it an administrator token
up 47801 || pws -Command "Start-Process -FilePath '$UIA_EXE' -ArgumentList '--local-only','--port','47801' -WindowStyle Hidden" >/dev/null
for p in "${PORTS[@]}"; do wait_up "$p" || { echo "port $p did not come up"; R[$p.status]="DOWN"; }; done
hwnd=$(jq -r 'select(.ready) | .hwnd' "$W/target-state.json" 2>/dev/null)
[ -n "$hwnd" ] || { echo "no target hwnd in $W/target-state.json"; exit 1; }

# --- Each server ---
marker_of() { case "$1" in 47810) echo m47810;; 47801) echo u47801;; *) echo a47802;; esac; }
for p in "${PORTS[@]}"; do
  up "$p" || continue
  r=$(call "$p" status)
  R[$p.status]=$(text "$r" | jq -r '"\(.integrity)/ui=\(.uiAccess)/\(.elevationType)"' 2>/dev/null || echo '?')
  #   Token: the same token.txt passes (above), no token gives 401 (below)
  R[$p.token]="ok;none=$(call "$p" status '{}' '' | grep -o '401' | head -1 || true)"
  r=$(call "$p" list_windows)
  lw=$(text "$r")
  R[$p.counts]=$(grep -o ' access=[a-z]*' <<<"$lw" | sort | uniq -c | awk '{printf "%s=%s ", substr($2,8), $1}')
  R[$p.probe]=$(grep -F "title=\"$TITLE\"" <<<"$lw" | grep -o 'integrity=[a-z]* access=[a-z()]*' | tr ' ' '/')
  r=$(call "$p" snapshot "{\"hwnd\":$hwnd}")
  t=$(text "$r")
  if iserr "$r"; then R[$p.snap]="err:$(ecode "$r")"
  elif grep -q 'insufficient privilege' <<<"$t"; then R[$p.snap]="limited(img=$(nimg "$r"))"
  else R[$p.snap]="$(grep -o 'elements=[0-9]*' <<<"$t" | head -1)"; fi
  r=$(call "$p" screenshot "{\"hwnd\":$hwnd}")
  if iserr "$r"; then R[$p.shot]="err:$(ecode "$r")"
  else R[$p.shot]=$(text "$r" | jq -r '"\(.width)x\(.height) black=\(.allBlack)"' 2>/dev/null || echo '?'); fi
  r=$(retry call "$p" focus_window "{\"hwnd\":$hwnd}")
  if iserr "$r"; then R[$p.focus]="err:$(ecode "$r")"; else R[$p.focus]=ok; fi
  m=$(marker_of "$p")
  r=$(retry call "$p" type_text "{\"hwnd\":$hwnd,\"text\":\"$m\"}")
  if iserr "$r"; then R[$p.type]="err:$(ecode "$r")"; else R[$p.type]=$(text "$r" | jq -r '"\(.sent)/\(.total) stop=\(.stoppedReason)"' 2>/dev/null || echo '?'); fi
  sleep 1
  #   Read-back: our own snapshot if readable, otherwise from the administrator's server (47802). The actual value is also checked in the receiver's state file
  src=$p; [[ "${R[$p.snap]}" == elements=* ]] || src=47802
  rb=$(text "$(call "$src" snapshot "{\"hwnd\":$hwnd}")")
  grep -qF "$m" <<<"$rb" && v=yes || v=no
  jq -r '.state.singleLine' "$W/target-state.json" 2>/dev/null | grep -qF "$m" && g=yes || g=no
  R[$p.readback]="snap($src)=$v state=$g"
done

# --- Optional: Medium hook ---
if $HOOK && up 47810; then
  call 47802 focus_window "{\"hwnd\":$hwnd}" >/dev/null
  echo "move the mouse or press a key now (15 s)..."
  min=999999999; fg=no
  for _ in $(seq 15); do
    v=$(text "$(call 47810 status)" | jq -r '.lastPhysicalInputMs // 999999999'); [ "$v" -lt "$min" ] && min=$v
    call 47810 list_windows | jq -r '[.result.content[]?.text]|join("")' | grep -F "title=\"$TITLE\"" | grep -q ' foreground' && fg=yes
    sleep 1
  done
  R[47810.hook]="minLastInputMs=$min targetForeground=$fg"
fi

# --- Table ---
rows=(status token counts probe snap shot focus type readback hook)
printf '\n%-9s | %-30s | %-30s | %s\n' row "Medium 47810" "uiAccess 47801" "Admin 47802"
printf -- '----------+--------------------------------+--------------------------------+-----------------------------\n'
for k in "${rows[@]}"; do
  [ -n "${R[47810.$k]:-}${R[47801.$k]:-}${R[47802.$k]:-}" ] || continue
  printf '%-9s | %-30s | %-30s | %s\n' "$k" "${R[47810.$k]:--}" "${R[47801.$k]:--}" "${R[47802.$k]:--}"
done
echo
echo "expect: snap Medium=limited / uiAccess,Admin=elements=N; shot all ok black=false; focus+type Medium=err:blocked_by_privilege, others ok + readback yes"
