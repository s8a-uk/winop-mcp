# Windows-side locations (paths as seen from WSL), under the Windows user's %LOCALAPPDATA% (evaluated only when used)
LOCALAPPDATA_WSL ?= $(shell wslpath "$$(powershell.exe -NoProfile -Command '[Console]::OutputEncoding=[Text.Encoding]::UTF8; $$env:LOCALAPPDATA' 2>/dev/null | tr -d '\r')" 2>/dev/null)
WINOP_DIR ?= $(if $(LOCALAPPDATA_WSL),$(LOCALAPPDATA_WSL)/winop-mcp/WinOp)
WINOP_TEST_DIR ?= $(if $(LOCALAPPDATA_WSL),$(LOCALAPPDATA_WSL)/winop-mcp/test)
T = $(WINOP_TEST_DIR)
EXEC := docker compose exec dev
PS := powershell.exe -NoProfile -ExecutionPolicy Bypass -File
# The Windows-side run is tests/verify.ps1 (staged next to the exes), shared with CI. Its exit code is the number of failures
VERIFY := $(PS) "$$(wslpath -w "$(T)/verify.ps1")"
# Test targets: the s8a-uk/winop-ui-targets release pinned by tests/targets.lock.json, fetched into out/targets-cache/<tag>/.
# TARGETS_DIR=<a winop-ui-targets build output (its build.ps1 -Out), /mnt/c/... for a Windows folder> stages that instead, no fetch
TARGETS_DIR ?=
LOCK := tests/targets.lock.json
TARGETS_CACHE = out/targets-cache/$(shell jq -r .tag $(LOCK))
# TARGETS="wpf swing special": fetch-targets and stage-test handle only these targets (default: all of the lock / of the source).
# Names are target folders; win32.zip holds win32, win32-qtclass and win32-chromeclass, so a win32-* name fetches win32.zip
TARGETS ?=
ZIPS = $(if $(TARGETS),$(patsubst %,%.zip,$(sort $(patsubst win32-%,win32,$(TARGETS)))),$$(jq -r '.assets | keys[]' $(LOCK)))

.PHONY: up down test build build-uia sign-uia test-exe fetch-targets \
	stage-test verify-scenarios verify-mcp verify verify-local stage-privilege verify-privilege package deploy deploy-uia
up:
	UID=$$(id -u) GID=$$(id -g) docker compose up -d --build
down:
	docker compose down
test: up
	$(EXEC) dotnet test tests/WinOp.Core.Tests/WinOp.Core.Tests.csproj
build: up
	$(EXEC) dotnet publish src/WinOp/WinOp.csproj -c Release -r win-x64 -o /src/out/WinOp
# uiAccess build (WinOpUiAccess.exe). Signing is sign-uia; placing it is install.ps1 -Mode uiaccess
build-uia: up
	$(EXEC) dotnet publish src/WinOp/WinOp.csproj -c Release -r win-x64 -p:UiAccess=true -o /src/out/WinOpUiAccess
sign-uia: up
	$(EXEC) scripts/sign-uiaccess.sh
test-exe: up
	$(EXEC) dotnet publish tests/WinOp.Scenarios/WinOp.Scenarios.csproj -c Release -r win-x64 -o /src/out/test

# Downloads the pinned assets (gh; the repository is public), checks each against its sha256 in the lock, and extracts every zip
# into $(TARGETS_CACHE)/targets (each zip holds <name>/ folders of the targets root). TARGETS=... limits it to those assets
fetch-targets:
	for z in $(ZIPS); do jq -e --arg z "$$z" '.assets[$$z] // "" | test("^[0-9a-f]{64}$$")' $(LOCK) >/dev/null || \
	  { echo "$(LOCK) pins no sha256 for $$z (no release yet, or no such target): set TARGETS_DIR=<a winop-ui-targets build output>"; exit 1; }; done
	mkdir -p $(TARGETS_CACHE)/targets
	gh release download "$$(jq -r .tag $(LOCK))" -R "$$(jq -r .repo $(LOCK))" -D $(TARGETS_CACHE) --skip-existing \
	  $$(for z in $(ZIPS); do echo -p $$z; done)
	for z in $(ZIPS); do echo "$$(jq -r --arg z "$$z" '.assets[$$z]' $(LOCK))  $$z"; done | (cd $(TARGETS_CACHE) && sha256sum -c -)
	for z in $(ZIPS); do python3 -I -m zipfile -e $(TARGETS_CACHE)/$$z $(TARGETS_CACHE)/targets || exit 1; done

# Copy what the Windows-side tests need to $(T). The exes must be built (cp fails otherwise). Separate from the resident WinOp (winop-mcp\WinOp\, port 47800).
# Targets come from TARGETS_DIR or the fetched release; not uwp, a package to install (tests/install-uwp.ps1, CI only).
# The targets folder is emptied first, so targets of an earlier run are not tested again (refused if the test location is unknown)
stage-test:
	test -n "$(T)" && test -n "$(filter %test,$(T))"
	mkdir -p "$(T)/WinOp" "$(T)/run"
	rm -rf -- "$(T)/targets"
	cp out/WinOp/WinOp.exe "$(T)/WinOp/"
	cp out/test/WinOpScenarios.exe "$(T)/"
	src="$(or $(TARGETS_DIR),$(TARGETS_CACHE)/targets)"; [ ! -d "$$src" ] || { mkdir -p "$(T)/targets" && \
	  for d in "$$src"/*/; do n="$$(basename "$$d")"; [ "$$n" = uwp ] || { [ -n "$(TARGETS)" ] && ! echo " $(TARGETS) " | grep -q " $$n "; } || \
	    cp -r "$$d" "$(T)/targets/" || exit 1; done; }
	[ ! -d tests/mcp ] || cp -r tests/mcp/. "$(T)/"
	[ ! -f scripts/mcp-call.ps1 ] || cp scripts/mcp-call.ps1 "$(T)/"
	cp tests/verify.ps1 tests/privilege-tests.ps1 "$(T)/"
# WinOpScenarios.exe twice (all, then --only abandon --uia-wait-ms 400). Report: $(T)/run/scenarios.txt
verify-scenarios:
	$(VERIFY) -Part scenarios
# Starts WinOp.exe --local-only --port 47830 from $(T) and stops it at the end, then --selfcheck
verify-mcp:
	$(VERIFY) -Part mcp
# Builds first, so an old exe is never tested
verify: build test-exe $(if $(TARGETS_DIR),,fetch-targets) stage-test
	$(VERIFY)
# Quick local verification: a small subset of targets (winforms: main input target with window handles; wpf: UIA; swing: no UIA inside the window; special)
verify-local: TARGETS = winforms wpf swing special
verify-local: build test-exe $(if $(TARGETS_DIR),,fetch-targets) stage-test
	$(VERIFY) -Frameworks $$(echo $(TARGETS) | tr ' ' ,) -McpTarget wpf
# Staging for scripts/privilege-matrix/admin-session.ps1 and matrix.sh in %LOCALAPPDATA%\winop-mcp\priv-test (after make build build-uia sign-uia)
PRIV_STAGE = $(if $(LOCALAPPDATA_WSL),$(LOCALAPPDATA_WSL)/winop-mcp/priv-test)
stage-privilege:
	test -n "$(PRIV_STAGE)"
	$(MAKE) fetch-targets TARGETS=winforms
	mkdir -p "$(PRIV_STAGE)"
	cp out/WinOp/WinOp.exe out/WinOpUiAccess/WinOpUiAccess.signed.exe out/WinOpUiAccess/WinOpUiAccess.cer scripts/mcp-call.ps1 "$(PRIV_STAGE)/"
	cp -r "$(TARGETS_CACHE)/targets/winforms/." "$(PRIV_STAGE)/winforms/"
# Needs UAC (run admin-session.ps1 first)
verify-privilege:
	bash scripts/privilege-matrix/matrix.sh

# Release layout (also used by release.yml). Developer-only scripts (sign-uiaccess.sh, privilege-matrix/) are excluded
EXE ?= out/WinOp/WinOp.exe
PKG ?= out/pkg/winop-mcp
package:
	mkdir -p "$(PKG)/wsl"
	cp "$(EXE)" LICENSE THIRD-PARTY-NOTICES.txt scripts/install.ps1 scripts/uninstall.ps1 scripts/mcp-call.ps1 "$(PKG)/"
	cp scripts/winop-env.sh scripts/winop-headers.sh scripts/register-claude.sh scripts/mcp.sh "$(PKG)/wsl/"
# Copy the release layout into the resident location (stop WinOp first if it is running)
deploy: package
	test -n "$(WINOP_DIR)"
	mkdir -p "$(WINOP_DIR)"
	cp -r "$(PKG)/." "$(WINOP_DIR)/"
# Stage the signed uiAccess build and certificate for install.ps1 -Mode uiaccess (after make build-uia sign-uia)
deploy-uia:
	test -n "$(WINOP_DIR)"
	mkdir -p "$(WINOP_DIR)/../stage"
	cp out/WinOpUiAccess/WinOpUiAccess.signed.exe out/WinOpUiAccess/WinOpUiAccess.cer "$(WINOP_DIR)/../stage/"

# Optional local-only targets (gitignored)
-include local.mk
