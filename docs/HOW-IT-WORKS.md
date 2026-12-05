# How it works

Two ways to run opencode portably. The recommended one is the single-file
Windows app; the scripts cover scripted use and Linux/macOS.

## A. OpencodePortable.exe (Windows, recommended)

One file to distribute (`dist/OpencodePortable.exe`, built with
`scripts/publish-fat.ps1`). On a normal run nothing is written next to the exe,
except opt-in `--persist-auth` (an `auth/` dir) and `--update` (a staged
`.new.exe` for the post-exit replace). Double-click flow:

1. **Workspace selection** — a supervised child process shows the native
   folder picker (`--pick-folder` protocol: `PICK-OK:<path>` (0),
   `PICK-CANCEL` (1), `PICK-ERROR:<trace>` (2)). A native crash in the dialog
   kills only the child (exit `0xC0000005`) and the parent falls back to
   drag-and-drop console input (3 attempts, quotes stripped, UTF-8, `\\?\`
   normalized). `--workspace <dir>` skips the picker, `--console` goes straight
   to drag-and-drop, `--picker-exe <path>` overrides the child (diagnostics).
   Cancel exits silently with code 0. Self-test (`--self-test`) never shows
   the dialog. Exit codes: `0` ok/cancel/`--clean-host`/`--has-payload`;
   `1` invalid workspace (incl. drive root), missing binary/config, failed
   fallback/self-test, `--clean` missing dir, `--watch`/`--watch-hop`/`--picker-exe`
   misuse, watchdog abort, fatal (MessageBox + `crash-*.log`); `2` only for a
   direct `--pick-folder` child error (parent auto-falls-back); otherwise
   opencode's own code is propagated.
2. **Portable root** — everything lives inside the selected workspace under
   a per-run `.opencode-portable-<timestamp>-<pid>-<rand>/` folder (config,
   data, cache, state, tmp, `bin/opencode.exe`). Deletion is best-effort with
   budgets (normal exit ~10 s, close handler ~3 s, watchdog ~15 s, sweeper
   retry): leftovers are reported, never silent, and swept next run or via
   `--clean <workspace>`. Concurrent runs get separate folders (no sharing,
   no locks); the sweeper only removes exact-stamp names with dead PIDs —
   live processes and user directories are never touched.
3. **Watchdog** — at startup the app copies itself to `%TEMP%\opwatch-<pid>-<rand>.exe`
   and spawns the copy detached; the copy spawns a `--watch` grandchild and
   exits, leaving an orphan no Task Manager tree-kill can reach from our
   processes. Whatever kills the parent (normal exit, crash, window close,
   Task Manager) wakes it: it kills processes still executing from inside the
   folder, deletes the per-run root, then self-deletes the copy. PID reuse is
   defeated via process start-time matching; host TEMP telemetry
   (`opencode-portable-watchdog-<pid>.log`) is removed on success. Killing the
   copy too (or power loss) falls back to the next-run sweeper and `--clean`.
4. **Payload check** — before the folder picker, `PayloadUpdate.EnsureLatest`
   asks npm for the latest upstream opencode; if newer than the embedded/cached
   one it downloads the tgz, verifies the npm SHA-512 integrity, smoke-tests the
   binary and caches it in host TEMP (see § Payload updater). Offline or on
   failure it proceeds with the newest available. `OPENCODE_PORTABLE_PAYLOAD_UPDATE=0`
   skips the network entirely.
5. **First run** — with no newer cached binary, the opencode payload embedded at
   BUILD time is extracted to `<stamp-root>/bin/opencode.exe` (fresh every run,
   ~260 MB — re-extraction cost per launch; staged via the workspace tmp, never
   host TEMP). Without an embedded payload the exe errors out explicitly instead
   of downloading. A dev run (`dotnet run`) falls back to `BaseDirectory`-relative
   `bin/opencode.exe` when no payload is embedded.
6. **Isolated run** — XDG redirect into the per-run root
   (`XDG_*` → `<root>/{config,data,cache,state}`, `OPENCODE_CONFIG` →
   `<root>/config/opencode.json`, `TMP/TEMP/TMPDIR` → `<root>/tmp` directly —
   no extra `run-*` level, the root itself is per-run), `CWD=workspace`, child
   env via `ProcessStartInfo` (no shell pollution), `OPENCODE_DISABLE_MODELS_FETCH=1`
   (skips the blocking 10–30 s `models.dev` fetch), `--standalone` (private
   server: opencode v2 would otherwise start a machine-wide background service
   on a fixed port — outside the root and colliding with other installs; injected
   only for the TUI, `run` and `models`, since other subcommands like `upgrade`
   or `auth` reject the flag; never when `--server` is given), fail-closed PATH
   (opt-in via `--from-path` anywhere pre-`--` or `OPENCODE_ALLOW_PATH_FALLBACK=1`;
   bundled binary preferred, PATH only if nothing found), exit code propagation.

## B. Scripts (opencode-portable.cmd/.ps1/.sh)

Config, data, cache and logs stay inside `./data` next to the scripts.

| Concern | What the launchers do |
|---|---|
| Isolation | Set `XDG_CONFIG_HOME`, `XDG_DATA_HOME`, `XDG_CACHE_HOME`, `XDG_STATE_HOME` to `data/...`, and `OPENCODE_CONFIG` to the local `opencode.json` (auto-created from `config/opencode.example.json`) |
| Fast startup | Set `OPENCODE_DISABLE_MODELS_FETCH=1` (skips the blocking 10–30s `models.dev` fetch) |
| Temp | Per-launcher naming differs: `run-HHMMSScc-RAND` (cmd, locale-sanitized), `run-yyyyMMdd-HHmmss-PID-rand` (ps1), `mktemp run-YYYYMMDD-HHMMSS-PID-XXXXXX` (sh). Sweepers: exe/ps1/sh strict (dead PID + exact stamp only, live never touched), cmd age >7 days + own `.portable-cmd` marker only (no PID check; >7-day live cmd sessions unsupported — use ps1/exe for those) |
| Crash leftovers | Swept next run (strict) or via `--clean <workspace>` |
| Host pollution guard | Snapshot `%TEMP%\opencode`, `%LOCALAPPDATA%\opencode`, `%APPDATA%\opencode`, `%USERPROFILE%\.config\opencode`, `%USERPROFILE%\.local\share\opencode` (Win; exe only — mirrors cover TEMP/LOCALAPPDATA/APPDATA) or `~/.config|~/.local/share|~/.cache/opencode` (Unix) and remove them on exit **only if this run created them** |
| Env hygiene | `.ps1`/`.sh` restore or scope env vars (`try/finally`, `trap`); exe passes env to the child only (no shell pollution); concurrent instances are safe |
| Binary | `bin/` or fail-closed error (PATH reuse needs `--from-path` / env opt-in, resolved path always printed) |

## Binaries policy

`bin/`, `data/`, `dist/`, `src/**/payload|bin|obj` and local `config/opencode.json` are git-ignored. The repo ships **source only**:

- `scripts/setup.*` → v1: upstream GitHub zip/tar.gz into `bin/`; v2: npm registry `cli-<os>-<arch>-<version>.tgz` (`@opencode`, fallback `@opencode-ai`), `package/bin/opencode(.exe)` extracted (script flow; honors `GITHUB_TOKEN` only for github.com, fails fast on unsupported OS/arch)
- `scripts/publish-fat.ps1` → uses the pinned version from `UPSTREAM_VERSION` (explicit `-Version/-Arch` win, RID matched), downloads v1 zip or v2 tgz (v2 re-zipped as `opencode.zip` so the runtime stays zip-only), embeds the zip, publishes the all-in-one exe into `dist/` (never committed), verifies via `--has-payload`
- `scripts/pack-release.ps1` → `opencode-portable-win-x64.zip`; `scripts/pack-release.sh` → `opencode-portable-linux-macos.tar.gz`. Both secret-scan and never include `data/`, `bin/*`, `dist/` or local configs.
- CI (`.github/workflows/build.yml`): a tag push `v*` runs `build-fat` (publish-fat + payload assert + smoke run) and then creates the GitHub release from `dist/` with `gh release create` (assets `OpencodePortable.exe`, `.sha256`, `.cdx.json`, `--latest`). Re-runs are idempotent (an existing release is left untouched).

## Releasing

Maintainer flow for a new launcher version:

1. Bump `<Version>` in `src/OpencodePortable/OpencodePortable.csproj`, update
   `UPSTREAM_VERSION` (plus its pin line in `UPSTREAM_VERSION.sha256`) and add
   the CHANGELOG entry.
2. Commit and push `main`.
3. `git tag vX.Y.Z && git push origin vX.Y.Z` - the tag **must** point at a
   commit that already contains the release step, or the run builds without
   publishing.
4. CI builds `dist/`, smoke-tests it and publishes the release automatically
   (see Binaries policy). Verify the asset digest against the `.sha256`.

Never force-push a release tag: the published assets are what users verify.

## Payload updater (upstream opencode, before the picker)

Single-file distribution: nothing is written next to the exe. At startup, after
flag handling and **before the folder picker**, `PayloadUpdate.EnsureLatest`:

- asks `opencode.ai/update/api/latest/cli/npm` for the latest version (6 s
  timeout). A failed check is not retried for 1 hour, so offline launches do not
  wait on the network every time.
- if it is newer than both the embedded payload and the TEMP cache, downloads
  the npm tgz (`@opencode/cli-windows-x64`), verifies `dist.integrity` (SHA-512)
  from the same metadata, extracts `opencode.exe`, runs it with `--version` and
  only then adopts it.
- caches `%TEMP%\opencode-portable-payload\opencode-<ver>.exe` + `.sha256`
  (hash re-checked on every use) and keeps the two newest versions.
- adopts only the same major (2.x): a 3.x CLI may change flags the launcher
  relies on, so it waits for a launcher release.
- offline or on failure starts with the newest available (cache, else embedded)
  with a warning. `OPENCODE_PORTABLE_PAYLOAD_UPDATE=0` skips the network.
- `--clean-host` removes the cache; `--test-payload-compare` and
  `--test-payload-fetch <x.y.z>` are the manual tests (test flags need
  `OPENCODE_ENABLE_TESTFLAGS=1`).

Trust: future versions cannot be pre-pinned, so the gate is TLS + npm's SHA-512
integrity for that exact version + the `--version` smoke test. The committed
`UPSTREAM_VERSION.sha256` pin still covers the embedded payload at build time.

## Self-updater (portable, background + explicit, best-effort cleanup)

A normal run checks our releases **at most once a day**, in the background
while opencode is open (`AutoUpdate.cs`): startup is not blocked, an offline
or rate-limited check fails silently and is retried on a later launch. The
throttle is a small host-TEMP cache file holding the last check time, the tag
and its public asset URLs; `--clean-host` removes it and it is swept after 7
days. `OPENCODE_PORTABLE_AUTO_UPDATE=0` (also `false`/`off`/`no`) turns the
background check off. `OPENCODE_PORTABLE_PAYLOAD_UPDATE=0` disables the
startup payload check too: with both set the launcher is fully offline.
`--check-update` and `--update [--yes]` run the same check on demand.

- `GET api.github.com/repos/terzastella/opencode-portable/releases/latest`
  (retry/timeout like the scripts, `GITHUB_TOKEN` header in-process only),
  compare tag against the assembly version (`csproj <Version>`).
- `--update` and the auto-updater share `Updater.DownloadAndVerify`: download
  `OpencodePortable.exe` + `OpencodePortable.exe.sha256` from the SAME release
  into a unique host-TEMP dir, verify sha256 fail-closed (+ size floor).
- Both paths stage `OpencodePortable.new.exe` next to the exe (the
  auto-updater does it as soon as the download is verified; the copy goes
  through a `.part` file, so an interrupted copy cannot leave a truncated exe
  — a stray `.part` is deleted at the next launch). At exit the launcher
  spawns a detached system powershell helper that moves it over (a running
  Windows exe is locked). Because staging precedes the exit, even an abrupt
  window close leaves the verified update for the next launch.
- Temp is deleted via `RobustDelete`; leftovers are reported and swept next
  run / via `--clean-host` (which now covers `opencode-portable-update-*`).
- The helper spawn only proves the mover started, not that the swap landed:
  a leftover `OpencodePortable.new.exe` next to the exe is reported at the
  next launch and the replace is retried on exit (idempotent; manual fallback
  — close all instances, rename by hand — is printed when staging).

## Auth note

Free models currently work with **no login** (verified Dec 2026 against the
2.4.3 payload: fresh root, no `auth.json` anywhere, no key in env; a `run`
against a free model returned normally). But
upstream gated them server-side before (`FreeTierError`, Sep 2026, hit even
official builds) and may do it again — so a one-time-login backup is built
in, not bolted on:

- `opencode auth login` (browser/OAuth) writes `$XDG_DATA_HOME/opencode/auth.json`
  (resolved from `$XDG_DATA_HOME` like the rest of the v2 state; fallback `~/.opencode/auth.json`, covered by
  the host guard). Scripts persist it automatically (`data/` survives runs).
  The exe wipes it with the root **unless** `--persist-auth` (or
  `OPENCODE_PORTABLE_PERSIST_AUTH=1`): then `<exe-dir>/auth/auth.json` is
  seeded into each fresh root and copied back atomically before deletion
  (normal exit + console-close handler; watchdog/sweeper kills keep the
  last-good copy, re-login only in rare rotation races). `--forget-auth`
  deletes it (explicit logout); `--clean-host` never touches it.
- `OPENCODE_API_KEY` per session (inherited env, never stored, never logged):
  no files at all, works on every flow including stock exe. Best for
  multi-PC without carrying credentials.

Bearer tokens at rest: whoever holds `data/` or `<exe>/auth/` is you on any
PC (roams with the USB stick — the point). BitLocker-encrypt portable
drives; revoke from `opencode.ai/console` if lost. Never share or publish
`data/`, `.opencode-portable-*/` or `<exe>/auth/` — they may hold credentials.
Other providers' keys are typed per session or exported in your shell profile
(e.g. `ANTHROPIC_API_KEY`) — never stored by this project.
