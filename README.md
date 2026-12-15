# WinOp MCP

[日本語](README.ja.md)

WinOp MCP is a Streamable HTTP MCP server that lets an AI client—such as Claude Code—inspect and operate the Windows desktop. It can list windows, read UI Automation trees, capture screenshots, and send mouse and keyboard input. Its primary use case is Claude Code running inside WSL2 to control Windows applications, though any MCP client on Windows works as well.

WinOp ships as a single native executable (C# / .NET 10, NativeAOT). It listens on `127.0.0.1:47800` and, when available, the WSL2 virtual adapter address. Every request must include the bearer token stored in `%LOCALAPPDATA%\winop-mcp\token.txt` (generated on first launch). Browser-originated requests carrying an `Origin` header are rejected with `403`.

## Requirements

- **Runtime:** Windows 10 version 2004 (Build 19041) or later, or Windows 11 (x64). Release binaries are not code-signed, so Windows SmartScreen may ask for confirmation on first launch.
- **Building from source:** An x86-64 host with Docker and Docker Compose (in WSL2 or Linux; no .NET SDK is required on the host). Running the Windows-side verification suite (`make verify*`) from WSL2 also requires `jq`, `python3`, and an authenticated GitHub CLI (`gh`).

## Installation

1. Download `winop-mcp-v<version>.zip` from [Releases](../../releases) and extract it.
2. Open PowerShell in the extracted folder and run the installer:
   - **Windows clients only** (no administrator privileges required):
     ```powershell
     powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
     ```
   - **Windows + WSL2 clients** (run from an elevated PowerShell of your own Windows account to add an inbound firewall rule for `WinOp.exe` on port 47800; elevating with a different administrator account installs into that account's profile):
     ```powershell
     powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -Firewall
     ```
   `install.ps1` copies WinOp into `%LOCALAPPDATA%\winop-mcp\WinOp\` and registers it to start automatically at sign-in. Pass `-Port <1-65535>` to use a different port.
3. Start WinOp once so it creates `%LOCALAPPDATA%\winop-mcp\token.txt` (if you changed `-Port`, follow the `Start-Process` command printed by `install.ps1` instead):
   ```powershell
   explorer.exe "$env:LOCALAPPDATA\winop-mcp\WinOp\WinOp.exe"
   ```

### Connecting Claude Code from WSL2

In WSL2, run the `bash ... register-claude.sh` line printed by `install.ps1`, then execute the command it outputs. The bearer token is never saved in Claude Code's settings: `winop-headers.sh` reads `token.txt` on each connection and refuses to send it if the WSL adapter IP has changed.

> **Note on WSL2 NAT networking:** Windows assigns a new IP address to the WSL2 virtual adapter after each reboot. Re-run `register-claude.sh` (with `WINOP_PORT=<port>` if using a non-default port) and the printed command after rebooting. WSL2 mirrored networking (using `127.0.0.1`) is also supported in the scripts, though not yet verified on real hardware.

### Connecting Claude Code on Windows

Make sure WinOp has been started at least once (step 3 above) so `token.txt` exists, then run:

```powershell
claude mcp add -s user --transport http winop http://127.0.0.1:47800/mcp --header "Authorization: Bearer <contents of %LOCALAPPDATA%\winop-mcp\token.txt>"
```

Note that this saves the token in Claude Code's user configuration (and in your shell history if typed directly).

### Operations (Status, Stopping, Updating, Logs)

- **Health check:** Run `& "$env:LOCALAPPDATA\winop-mcp\WinOp\WinOp.exe" --selfcheck` (checks token, UIA root, and Direct3D device; results are also saved to `%LOCALAPPDATA%\winop-mcp\log\selfcheck.txt`), or call `status` via `mcp-call.ps1` (Windows) / `wsl/mcp.sh` (WSL2):
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\winop-mcp\WinOp\mcp-call.ps1" http://127.0.0.1:47800/mcp tools/call '{"name":"status","arguments":{}}'
  ```
- **Stopping:** `taskkill /im WinOp.exe` (for `medium` mode; `uiaccess` / `admin` require an elevated prompt—see `install.ps1` output).
- **Updating:** Extract the new release zip and run `install.ps1` again (it stops the running instance and replaces the prior installation while keeping `token.txt`).
- **Logs:** `%LOCALAPPDATA%\winop-mcp\log\winop.log` (rotates at 5 MB; records tool names, durations, and error codes only—never tokens, window titles, or typed text).

### Uninstalling

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\winop-mcp\WinOp\uninstall.ps1"
```

If a Windows Firewall rule was created (via `-Firewall` or by clicking Allow on the Windows prompt—typical for WSL2 users), run `uninstall.ps1` from an **elevated** PowerShell. Pass `-Purge` to also delete `token.txt` and logs. If you installed with `-Mode admin` or `-Mode uiaccess`, run `"%ProgramFiles%\WinOp\uninstall.ps1"` from an elevated PowerShell (from outside `%ProgramFiles%\WinOp\` so the folder can be removed).

## Tools

`status`, `list_windows`, `snapshot`, `screenshot`, `focus_window`, `click`, `scroll`, `drag`, `type_text`, `press_keys`, `invoke`, `set_value`.

Each tool's description (exposed to the MCP client) documents its parameters, return format, and error codes.

## Safety and Limitations

- **Emergency pause hotkey:** Press `Ctrl+Alt+Shift+Backspace` to pause AI actions, and press it again to resume. A red badge stays visible while paused. Pausing blocks input tools, `invoke`, `set_value`, and screenshots of minimized windows; `list_windows`, `snapshot`, and screenshots of non-minimized windows continue to work. The paused state is not persisted across restarts. This hotkey is a desk-side convenience, not a security boundary. When multiple WinOp instances run at the same integrity level, the hotkey toggles all of them (keep their states aligned); while an elevated window is in the foreground, a normal-privilege instance's hook cannot receive the hotkey.
- **Physical input takes priority:** Input tools refuse to run or stop mid-operation if you have used the mouse or keyboard within the last second, or if the target window loses focus.
- **Single-user workstation only:** The token file is readable by any process running under your Windows account, and plain HTTP cannot authenticate the server to the client. On a shared PC, another local user could bind the port first and capture your token. Use WinOp only on a machine you use alone.
- **Privilege levels:** The default `medium` mode runs with standard privileges: it cannot read UI Automation elements or send input to elevated windows (screenshots and child-window `WM_GETTEXT` strings are still readable). The optional `uiaccess` and `admin` modes can operate elevated windows. Because a normal-privilege process under your user can launch an installed `WinOpUiAccess.exe` without a UAC prompt and read `token.txt`, this privilege bridge exists **for as long as `uiaccess` (or `admin`) mode remains installed**—not only while you manually run it. Install these modes only when needed and uninstall them afterwards (see [scripts/install.ps1](scripts/install.ps1)). Release zips do not include the `uiaccess` build because it requires a local self-signed certificate trusted in `LocalMachine\Root`; build and sign it from source with `make build-uia sign-uia deploy-uia`.
- **On-screen text is untrusted input:** Window titles, UI Automation names/values, and screenshots are passed directly to the model. Untrusted content on screen (web pages, chat messages, filenames) may contain prompt-injection attempts—always review what the model does.
- **Visual indicators:** A colored ring highlights the window being operated, and a status badge appears on screen while WinOp is active (in English, or Japanese when Windows' display language is Japanese).

## Building and Testing

All builds run inside a Docker container (on an x86-64 host with WSL2 or Linux; no .NET SDK on the host). Do **not** push the built Docker image to a public registry—it contains Microsoft CRT and Windows SDK libraries fetched via `xwin`.

- `make test` — run unit tests
- `make build` — publish `out/WinOp/WinOp.exe`
- `make package` — assemble the release folder layout (run `make build` first)
- `make deploy` — copy the release layout into `%LOCALAPPDATA%\winop-mcp\WinOp\` (run `make build` and stop any running `WinOp.exe` first; does not register autostart or firewall rules)

Windows-side integration tests (run from WSL2; avoid touching the mouse and keyboard while they execute):

- `make verify-local` — run against a small local subset of targets
- `make verify` — run against all targets from the pinned [winop-ui-targets](https://github.com/s8a-uk/winop-ui-targets) release

## Security

See [SECURITY.md](SECURITY.md) for vulnerability reporting instructions and the security model.

## License

MIT. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
