# Sourced by mcp.sh, register-claude.sh and winop-headers.sh. Sets winop_url and token_file.
# In NAT mode the default gateway is used only if it is the Windows side of the WSL adapter (vEthernet (WSL*)),
# so the token never goes to a LAN router or a VPN gateway. Mirrored mode reaches Windows on 127.0.0.1 (not confirmed on real hardware)
la=$(wslpath "$(powershell.exe -NoProfile -Command "[Console]::OutputEncoding=[Text.Encoding]::UTF8; \$env:LOCALAPPDATA" 2>/dev/null | tr -d '\r')")
token_file="$la/winop-mcp/token.txt"
if [ "$(wslinfo --networking-mode 2>/dev/null)" = mirrored ]; then
  host=127.0.0.1
else
  host=$(ip route show default | awk '{print $3; exit}')
  wsl_ips=$(powershell.exe -NoProfile -Command "(Get-NetIPAddress -AddressFamily IPv4 -InterfaceAlias 'vEthernet (WSL*' -ErrorAction SilentlyContinue).IPAddress" | tr -d '\r')
  [ -n "$host" ] && grep -qxF "$host" <<<"$wsl_ips" || { echo "default gateway ${host:-none} is not the Windows WSL adapter (${wsl_ips:-none}); not sending the token" >&2; exit 1; }
fi
winop_url="http://$host:${WINOP_PORT:-47800}/mcp"
