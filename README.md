<p align="center">
  <img src="assets/logo.png" width="160" alt="Opencode Portable logo">
</p>

<h1 align="center">Opencode Portable</h1>

<p align="center">Run <a href="https://github.com/anomalyco/opencode">opencode</a> as a truly portable app on <b>Windows 10 / 11</b>: double-click, pick a folder, work.<br>Close it — quit, X, Ctrl+C, even Task Manager kill — and the app removes its own files, best-effort within timeouts (verifiable with the checklist below; <a href="#verify-cleanup">scope note on OS telemetry</a>).</p>

<p align="center">
  <a href="README.md"><img src="https://img.shields.io/badge/English-selected-blue" alt="English"></a>
  <a href="README.it.md"><img src="https://img.shields.io/badge/Italiano-leggi-lightgrey" alt="Italiano"></a>
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green.svg" alt="License: MIT"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-blue" alt="Windows 10 | 11">
  <a href="https://github.com/terzastella/opencode-portable/releases"><img src="https://img.shields.io/github/v/release/terzastella/opencode-portable" alt="Release"></a>
  <a href="https://github.com/terzastella/opencode-portable/actions"><img src="https://github.com/terzastella/opencode-portable/actions/workflows/build.yml/badge.svg" alt="CI build"></a>
</p>

> Free models currently work with no login (verified Dec 2026) - but upstream
> gated them server-side before (`FreeTierError`, Sep 2026) and may do it
> again. Backup plan, already built in: one-time Zen login
> (`opencode auth login`, or `OPENCODE_API_KEY` per session): script
> launchers persist it in `data/`, the exe wipes it every run unless you opt
> in with `--persist-auth`. External providers (NVIDIA, Anthropic, OpenAI, …)
> were **not tested** with this project: API keys are accepted per session
> but provider setups are unverified.
>
> Tested with opencode `2.4.5` (pinned in `UPSTREAM_VERSION`; v2 ships as npm tgz, re-zipped as the embedded payload).

## Download

No install, no setup: grab **`OpencodePortable.exe`** from the
[latest release](https://github.com/terzastella/opencode-portable/releases),
put it anywhere (Desktop, USB stick), double-click it. That's the whole
installation.

Verify the download against the published `.sha256` (attached next to the
exe in every release, alongside the CycloneDX SBOM `OpencodePortable.exe.cdx.json`):

```powershell
if ((Get-FileHash OpencodePortable.exe -Algorithm SHA256).Hash.ToLower() -ne (Get-Content OpencodePortable.exe.sha256)) { throw 'hash mismatch' }
```

## Quickstart

1. **Double-click** `OpencodePortable.exe`.
2. **Pick the work folder** (explorer dialog, or drag-and-drop it into the console).
3. **Work.** On close, everything the app wrote — config, cache, state, tmp,
   binary — is deleted with the per-run folder. Nothing else is written next
   to the exe, except opt-in `auth/` (`--persist-auth`) and a staged update
   `OpencodePortable.new.exe` (`--update` or the daily background check). The
   upstream opencode binary is cached in host TEMP, never next to the exe.

## Why portable

| Concern | What you get |
|---|---|
| Isolation | Config, data, cache, state and temp live in `<workspace>/.opencode-portable-<timestamp>-<pid>-<rand>/`, deleted on exit — normal quit, X/Alt+F4, Ctrl+C and Task Manager kill included |
| Offline | Embedded opencode binary, extracted on first run when no newer cached copy exists. With network, the launcher checks npm for a newer upstream opencode **before the folder picker** and caches the verified binary in host TEMP (`OPENCODE_PORTABLE_PAYLOAD_UPDATE=0` disables it). Offline or on failure it starts with the newest available (cache or embedded). opencode's own model traffic and OS reputation checks still use the network |
| Fast startup | Skips the blocking 10–30 s `models.dev` fetch |
| No login needed today | Free models currently work anonymously (upstream gated them once via `FreeTierError` — backup: one-time Zen login, scripts persist it in `data/`, exe wipes it unless `--persist-auth`, or `OPENCODE_API_KEY` per session, never stored) |
| Concurrent runs | Each run gets its own folder — no sharing, no locks |

## Verify cleanup

After a run, check nothing was left behind:

```cmd
:: 1. workspace clean (shows hidden/system too):
dir "C:\path\to\workspace" /a
:: 2. known leftovers on C: (the exe itself is expected):
dir C:\*opencode* /s /b /a
dir C:\opwatch-*.exe /s /b /a
:: 3. host TEMP: crash/watchdog leftovers after failures:
dir %TEMP%\opencode-portable-crash-* /a
dir %TEMP%\opencode-portable-watchdog-*.log /a
:: 4. payload cache (expected after a network run; --clean-host removes it):
dir %TEMP%\opencode-portable-payload /a
:: 5. no lingering processes (tasklist takes no wildcards):
tasklist | findstr /I "opencode opwatch"
```

Expected: only your files, only the exe, no processes. The TEMP payload cache is
expected when the launcher downloaded a newer upstream; `--clean-host` removes
it. After any crash or forced kill, run `OpencodePortable.exe --clean "C:\path\to\workspace"` and
`--clean-host`, then re-check.

<details>
<summary><b>Build from source</b></summary>

```bash
git clone https://github.com/terzastella/opencode-portable.git
cd opencode-portable
```

```powershell
# All-in-one exe (requires .NET 10 SDK) — embeds the pinned opencode
# (`-Version latest` resolves upstream instead), hashes it, publishes to dist/:
.\scripts\publish-fat.ps1
```

See [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md) for the full architecture.

</details>

<details>
<summary><b>Option B — scripts (Windows .cmd/.ps1, Linux/macOS .sh)</b></summary>

Download the binary for your OS into `bin/` (binaries are **not** committed to git):

```powershell
# Windows
.\scripts\setup.ps1
# optionally: .\scripts\setup.ps1 -Version 2.4.3
```

```bash
# Linux / macOS
./scripts/setup.sh
# optionally: ./scripts/setup.sh --version 2.4.3
```

Run it:

```cmd
:: Windows (double-click works too)
opencode-portable.cmd --help
```

```powershell
# Windows PowerShell (pipeline-capable)
.\opencode-portable.ps1 --help
```

```bash
# Linux / macOS
./opencode-portable.sh --help
```

On first run `config/opencode.json` is auto-created from `config/opencode.example.json`.
(`--help` is opencode's own flag: it needs the downloaded binary, otherwise launchers fail closed.)

</details>

<details>
<summary><b>Project structure</b></summary>

```
.
├── dist/OpencodePortable.exe  # single-file Windows app (build: scripts/publish-fat.ps1)
├── opencode-portable.cmd   # Windows launcher (double-click friendly)
├── opencode-portable.ps1   # Windows PowerShell launcher (mirror)
├── opencode-portable.sh    # Linux / macOS launcher (mirror)
├── bin/                    # binaries go here (git-ignored, see scripts/setup.*)
├── assets/                 # logo.svg, logo.png, opencode-portable.ico
├── config/
│   ├── opencode.example.json  # tracked template
│   └── opencode.json          # your local config (git-ignored, auto-created)
├── data/                   # all runtime files (git-ignored)
│   ├── config/ data/ cache/ state/ tmp/
├── scripts/
│   ├── setup.ps1           # download windows-x64/arm64 binary
│   ├── setup.sh            # download linux/darwin x64/arm64 binary
│   ├── publish-fat.ps1     # build the all-in-one exe (embeds upstream zip)
│   ├── pack-release.ps1/.sh  # clean release archives with secret scan
│   └── install-shortcuts.ps1  # Desktop + Start Menu shortcuts with icon
├── src/OpencodePortable/   # C# source of the single-file exe
├── docs/HOW-IT-WORKS.md    # architecture details
├── .github/workflows/      # CI: smoke on push/PR, full payload + release on tags
├── UPSTREAM_VERSION        # pinned upstream opencode version
├── global.json             # pinned .NET SDK
├── THIRD-PARTY-NOTICES.md  # components, versions, licenses
├── SECURITY.md             # policy, scope, disclosure
├── CHANGELOG.md            # release history
├── LICENSE                 # MIT
├── README.md               # this file (EN)
└── README.it.md            # Italian version
```

(`bin/` holds `opencode.exe` + `.gitkeep`; `config/` holds the tracked
`opencode.example.json`; `dist/`, `data/`, `src/**/payload|bin|obj` are
git-ignored build/runtime outputs.)

Desktop shortcuts (Windows):

```powershell
.\scripts\install-shortcuts.ps1            # create Desktop + Start Menu shortcuts
.\scripts\install-shortcuts.ps1 -Uninstall # remove them
```

Shortcuts launch `opencode-portable.cmd` with the custom icon from `assets/opencode-portable.ico`. (Deliberately the script, not the exe: shortcuts are for quick terminal use; the exe is the double-click app. Windows-only script; validates its folders first.) Working directory is the portable root.

</details>

<details>
<summary><b>How it works</b></summary>

| Concern | What the launchers do |
|---|---|
| Isolation | Set `XDG_CONFIG_HOME`, `XDG_DATA_HOME`, `XDG_CACHE_HOME`, `XDG_STATE_HOME` to `data/...`, `OPENCODE_CONFIG` to `config/opencode.json`, and run opencode with `--standalone` (private server: no machine-wide background service, no fixed service port) |
| Fast startup | Set `OPENCODE_DISABLE_MODELS_FETCH=1` (skips the blocking 10–30 s `models.dev` fetch) |
| Temp | Isolated per-run tmp (`TMP/TEMP/TMPDIR` point inside it, deleted on exit). Naming differs per launcher: `run-HHMMSScc-RAND` (cmd, locale-sanitized), `run-yyyyMMdd-HHmmss-PID-rand` (ps1), `mktemp run-YYYYMMDD-HHMMSS-PID-XXX` (sh); the exe needs no sub-level (its root is already per-run) |
| Crash leftovers | Swept next run (exe + ps1 + sh: dead PID + exact stamp only, live never touched; cmd: age >7 days + own marker only, no PID check — >7-day live cmd sessions unsupported) |
| Host pollution guard | Snapshot `%TEMP%\opencode`, `%LOCALAPPDATA%\opencode`, `%APPDATA%\opencode` (Win) or `~/.config/opencode`, `~/.local/share/opencode`, `~/.cache/opencode` (Unix) and remove them on exit **only if this run created them** (exe also covers `%USERPROFILE%\.config\opencode` + `.local\share\opencode`) |
| Env hygiene | `.ps1`/`.sh` restore or scope env vars (`try/finally`, `trap`); concurrent instances are safe |

The exe adds: supervised child folder picker (native crash degrades to
drag-and-drop fallback), deletion retried against locked files (leftovers
reported, never silent), `--clean <workspace>` sweeper, and an orphan watchdog
(`opwatch-<pid>-<rand>.exe`, self-deleting) covering even Task Manager group
kills. Watchdog telemetry is written to `%TEMP%` only on failure/abort/leftovers, never on success (identity-scrubbed, swept on the next run).

See [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md) for details.

</details>

<details>
<summary><b>Binaries policy</b></summary>

`bin/`, `data/`, `dist/`, `src/**/payload|bin|obj` and local `config/opencode.json` are git-ignored. The repo ships **source only**:

- `scripts/setup.ps1` → v1 `opencode-windows-x64.zip` (or `-arm64`, auto-detected, WOW64-aware) from upstream GitHub releases; v2 `cli-windows-x64-<ver>.tgz` (or `-arm64`) from npm registry (`@opencode`, fallback `@opencode-ai`), `package/bin/opencode.exe` extracted via tar
- `scripts/setup.sh` → v1 `opencode-linux-x64.tar.gz` / `opencode-darwin-arm64.zip`, etc. (fails fast on unsupported OS/arch); v2 `cli-<os>-<arch>-<ver>.tgz` from npm, same fallback
- If `bin/` is empty the launchers **refuse to run** (fail-closed): reusing `opencode` from `PATH` requires explicit opt-in (`--from-path` — stripped anywhere by exe/cmd, first-arg-only by ps1/sh — or `OPENCODE_ALLOW_PATH_FALLBACK=1`), and the resolved path is always printed. The exe prefers a bundled binary and only then looks at PATH.

For distribution: `pack-release.ps1` builds `opencode-portable-win-x64.zip`, `pack-release.sh` builds `opencode-portable-linux-macos.tar.gz`. Both secret-scan the content and never include `data/`, `bin/*` (except `.gitkeep`), `dist/` or local configs. The all-in-one exe itself (`dist/`) is never committed (~210 MB).

</details>

<details>
<summary><b>Security notes</b></summary>

- **Binaries are trusted upstream artifacts**: `setup.*` downloads and `publish-fat.ps1` embeds over HTTPS (v1: GitHub releases zip; v2: npm registry tgz, re-zipped as payload). The embedded payload hash (SHA-256) is pinned at build time and re-verified before every extraction; `setup.*` additionally fail closed against the committed `UPSTREAM_VERSION.sha256` pin (v2 pin = tgz hash) *where a pin exists for that arch+version* — currently `windows-x64` only; other arches warn loudly and fall back to TLS-only trust, never silently. Missing piece (no unilateral fix): v1 upstream publishes no checksums/signatures of its own — if they ever do, verify against them; v2 tgz carries npm `integrity` (sha512) plus our sha256 pin. v1 GitHub assets additionally carry a Sigstore release attestation, verified when `gh` is present and authenticated (in-toto release predicate); otherwise the hash pin governs.
- **Credentials live in `data/` (scripts) or `<workspace>/.opencode-portable-*/` (exe)** (auth tokens, API keys): never share or publish those folders, and never ship an archive containing them — `pack-release` excludes them by design. A lost USB stick means lost credentials. The per-run root inherits the workspace ACLs: on shared/synced folders others may read live credentials — use a local, single-user workspace for secret sessions.
- **Downloaded files carry Mark-of-the-Web**: on other PCs Windows may block the `.ps1` launchers (execution policy) and SmartScreen may flag the unsigned exe. Verify the `.sha256` first, then use `opencode-portable.cmd`, or `Unblock-File`, after inspecting the content.
- This wrapper isolates files, it does **not sandbox** opencode itself: an AI coding agent runs shell commands in your workspace — review what it does, as with any upstream install.
- **Trust model**: the workspace is NOT a security boundary — use only folders you trust (no network shares, synced folders writable by others, or untrusted repos); anyone who can write the workspace can influence config, cache and extracted binaries. Same for `--from-path` / `OPENCODE_ALLOW_PATH_FALLBACK=1`: it bypasses the bundled-payload trust and runs whatever `opencode` is first in PATH — resolved path is always printed, hash it yourself if unsure.
- **Updates**: opencode never updates itself (`update: "disable"` in the config template), but the launcher keeps it current: before the folder picker it asks npm for the latest `2.x` and, if newer than the cached/embedded one, downloads and verifies it (SHA-512 npm integrity) into host TEMP. Offline or on failure it starts with the newest available. `OPENCODE_PORTABLE_PAYLOAD_UPDATE=0` disables the check. Each portable release still pins its embedded payload in `UPSTREAM_VERSION` at build time (`publish-fat` uses the file unless `-Version` overrides it, then embeds + hashes it). The portable exe itself self-updates from our own GitHub releases: by default it checks at most once a day in the background while opencode runs, verifies the release `.sha256` fail-closed, stages `.new.exe` and swaps it after exit (`OPENCODE_PORTABLE_AUTO_UPDATE=0` disables the background check). The explicit `--check-update` / `--update [--yes]` paths use the same trust gate. A check that fails offline is silent and retried on a later launch.
- **CI**: every push/PR builds on Windows and runs the self-test suite (status badge above; tags run an extra full-payload `fat` job).
- **No Windows Error Reporting (launcher + picker only)**: the exe silences WER for its own crashes (including supervised picker-child AVs) so nothing lands in `ReportArchive`; a native crash of the `opencode` payload itself still reports to WER (separate image, default error mode) — `--clean-host` does not cover those. Diagnostics stay in our own `crash-*.log` (`<root>/state/` normally, `%TEMP%\opencode-portable-crash-*/` only if crashing before any workspace is known, swept after 7 days; last 5 kept, identity scrubbed: profile/TEMP paths, username, domain, hostname). `--clean-host` removes our host-side traces (old WER archives, watchdog telemetry leftovers, TEMP crash dir) — pre-existing archives may need admin.
- **Cleanup scope**: this removes application-created files and known runtime artifacts (verifiable with the checklist below). It is **not** forensic anti-tracking: OS/security telemetry outside our control (Prefetch, Amcache/Shimcache, BAM, JumpLists/Recent, Defender/SmartScreen telemetry, USN Journal, pagefile/hiberfil, shell history, console scrollback, antivirus logs) cannot be removed by any portable app. Prefer `--workspace <dir>` over drag-and-drop (typed paths persist in PSReadLine history and scrollback).

</details>

<details>
<summary><b>Exe flags & exit codes</b></summary>

| Flag | Effect |
|---|---|
| `--workspace <dir>` / `--workspace=<dir>` | Skip the picker, start directly there |
| `--console` | Skip the dialog, go straight to drag-and-drop input |
| `--from-path` | Opt in to reusing `opencode` from PATH if no binary found (anywhere pre-`--`; also `OPENCODE_ALLOW_PATH_FALLBACK=1`) |
| `--picker-exe <path>` / `--picker-exe=<path>` | Use another executable as the picker child (diagnostics) |
| `--pick-folder [title] [initial]` | Child mode: native dialog, stdout protocol `PICK-OK` (0) / `PICK-CANCEL` (1) / `PICK-ERROR` (2) |
| `--watch <pid> <ticks> <dir>` | Watchdog mode (spawned automatically, orphan hop) |
| `--watch-hop <pid> <ticks> <dir>` | Internal hop: spawns the detached `--watch` grandchild and exits (do not call directly) |
| `--clean <dir>` | Sweep stale roots without launching; errors on missing dir |
| `--clean-host` | Remove own host traces (WER archives, watchdog telemetry, TEMP crash/update dirs and the auto-update throttle file); always exit 0. Never touches the opt-in `auth/` dir — use `--forget-auth` |
| `--persist-auth` | Keep Zen login across runs in `<exe-dir>/auth/` (also `OPENCODE_PORTABLE_PERSIST_AUTH=1`); only `auth.json` survives, everything else is still wiped |
| `--forget-auth` | Delete the persistent `auth/` dir (explicit logout); exit 0 |
| `--check-update` | Check our own GitHub releases for a newer portable right now (does not wait for the daily background check) |
| `--update [--yes]` | Download + `.sha256`-verify + stage new portable (`.new.exe` + detached replace); prompts unless `--yes` |
| `OPENCODE_PORTABLE_AUTO_UPDATE=0` | Env var: disable the once-a-day background self-update (also `false`/`off`/`no`) |
| `OPENCODE_PORTABLE_PAYLOAD_UPDATE=0` | Env var: disable the pre-picker upstream payload update check (also `false`/`off`/`no`) |
| `--self-test` | Non-UI COM smoke test only (instantiate + options + WER-silenced check, never `Show` — needs no human click) |
| `--test-fallback`, `--test-close`, `--test-robust-delete`, `--test-watchdog`, `--test-watchdog-proc`, `--test-watchdog-copy`, `--test-watchdog-hop`, `--test-detached`, `--test-junction`, `--test-midrun-delete`, `--test-race`, `--test-longpath`, `--test-update-parse`, `--test-update-verify`, `--test-update-replace`, `--test-payload-compare`, `--test-payload-fetch <x.y.z>` | Built-in self-tests, gated behind `OPENCODE_ENABLE_TESTFLAGS=1` (see source) |
| `--report-console <file>` | Detachment probe, gated like the test flags above |
| `--has-payload` | Report embedded payload info; exit 0 iff present (used by publish-fat) |
| `--` | Everything after is forwarded to opencode verbatim, even launcher-like flags |

Exit codes: `0` = ok / picker cancelled / `--clean-host` done / `--has-payload` present; `1` = invalid workspace (incl. drive root), missing binary/config, failed fallback, failed self-test, `--clean` missing dir, `--watch`/`--watch-hop`/`--picker-exe`/`--report-console` misuse, watchdog abort, fatal error (MessageBox + `crash-*.log` with line numbers); `2` = `--pick-folder` child internal error only (the parent auto-falls-back, never exits 2 in a normal run); otherwise opencode's own exit code is propagated.

</details>

<details>
<summary><b>Config</b></summary>

Scripts flow: edit `config/opencode.json` (defaults: `update: "disable"`, `share: "disabled"` — sensible for a portable install). The template lives in `config/opencode.example.json`; delete your local `opencode.json` to reset to defaults.

Exe flow: the config is **ephemeral per run** (`<root>/config/opencode.json`, from the template next to the exe or the embedded default) and deleted on exit with everything else.

Note: this project targets opencode's built-in free models, which currently
work with no login (upstream gated them server-side once and may do it again).
Login/auth state persists for script launchers (`data/`) but never for the exe
(fresh root every run) unless you opt in with `--persist-auth`; provider API
keys, if you ever need other models, are typed per session, never stored
(see [HOW-IT-WORKS](docs/HOW-IT-WORKS.md) § Auth note).

</details>

## Docs

Full architecture: [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md) (English).
Field-test matrix: [docs/FIELD-TESTS.md](docs/FIELD-TESTS.md) (fill in with VM runs).

## License

[MIT](LICENSE) — © 2026 Terzastella.
