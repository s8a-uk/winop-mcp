# Security Policy

## Reporting a Vulnerability

Please do **not** open a public GitHub issue for security vulnerabilities.

Instead, report vulnerabilities privately through GitHub's Private Vulnerability Reporting (Security Advisories) on this repository. Include a clear description of the issue, reproduction steps, and affected mode (`medium`, `uiaccess`, or `admin`).

## Security Model and Known Boundaries

WinOp MCP is designed for a **single-user workstation** where no untrusted software runs under your Windows account:

- **Transport and authentication:** WinOp listens over plain HTTP on `127.0.0.1` and (when present) the WSL2 virtual adapter address, requiring a 256-bit random bearer token stored in `%LOCALAPPDATA%\winop-mcp\token.txt` and rejecting browser-originated requests carrying an `Origin` header (`403`). Any process running as your Windows user (including plain Low-integrity processes, since Windows' default mandatory label does not block read-up) can read `token.txt`.
- **Privilege modes:**
  - `medium` (default) runs at medium integrity and does not cross UIPI: it cannot read UI Automation elements or send input to elevated windows. Screenshots and child-window text (`WM_GETTEXT`) of elevated windows are still readable.
  - `uiaccess` and `admin` are opt-in modes that can read and operate elevated windows. Because a normal-privilege process under your user can launch an installed `WinOpUiAccess.exe` without a UAC prompt and read `token.txt`, this UIPI/UAC bypass exists **for as long as `uiaccess` (or `admin`) mode remains installed**—not only while you manually run it. Uninstall these modes when no longer needed.
- **User-writable scripts in `medium` mode:** In `medium` mode, `%LOCALAPPDATA%\winop-mcp\WinOp\install.ps1` and `uninstall.ps1` live in a user-writable directory. Running them from an elevated PowerShell (for example, to add or remove the firewall rule) trusts those files; only run them elevated on a machine where nothing untrusted runs under your user account.
- **Stop key:** `Ctrl+Alt+Shift+Backspace` is a user-facing convenience to pause AI actions (input tools, `invoke`, `set_value`, and minimized-window screenshots), not a security boundary. Non-minimized read-only tools continue to work while paused, and restarting the process clears the paused state.
- **Untrusted screen content:** Window titles, UI Automation strings, and screenshots are forwarded to the MCP client as-is and may contain prompt-injection attempts.
