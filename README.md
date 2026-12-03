# Sentinel

NanoAV and ScriptKiddieShield in one exe. Run it, accept the UAC prompt once, and it installs a single auto-start service that runs both engines.

C# 5, .NET Framework 4.8, x64, built with `csc.exe`.

## Layout

| Path | Content |
|---|---|
| `src\Nano\` | All NanoAV sources, unchanged except one flag (below). Namespace `NanoAV`. |
| `src\Shield\` | ScriptKiddieShield sources. Namespace `ScriptKiddieShield`. Entry point, service, installer. |
| `src\app.manifest` | `asInvoker`; the exe elevates itself once for install, so double-clicking a script (viewer) never raises UAC. |
| `docs\` | The original READMEs and the NanoAV changelog. |
| `build-sentinel.ps1` | Builds `bin\Sentinel.exe`. |

The original `NanoAV` and `ScriptKiddieShield` folders are untouched.

## Use

| Command | Effect |
|---|---|
| *(double-click)* / `install` | Install and start the service. |
| `install --audit` | Same, but the script shield only logs. |
| `uninstall` | Stop and remove the service, revert the policy. |
| `nano` | Run only the NanoAV engine in the foreground. |
| `log` | View the shield log. |
| `export-reg <file>` | Write the script-lockdown policy as a `.reg`. |

## What runs

- **Script shield**: Safer policy, WSH lockdown, AllSigned and Constrained Language PowerShell, Office macros off, read-only viewer for scripts, plus the runtime guard that suspends and kills script chains. See `docs\ScriptKiddieShield-README.md`.
- **NanoAV**: real-time file scanning, hash and threat-feed lookups (ThreatFox, others), memory scanning, C2 and beacon detection, DNS monitoring, behaviour correlation, reverse-shell killer, quarantine, whitelist, firewall blocking, COM server. See `docs\NanoAV-README.md`.

Both run side by side and overlap on purpose. A process the shield blocks is also written to the NanoAV log.

## Changes to NanoAV

- `EnableAutoStart` is now `false` in `NanoConfig.cs`. The scheduled task it created would start `Sentinel.exe`, which installs the service; the service replaces it.
- Everything else, including the COM server class, WMI watchers, `regasm`/Run-key installer code and its data folder `C:\ProgramData\NanoAV`, is kept as is. The old standalone installer path in `NanoAV.cs` is still compiled but is no longer the entry point; use `nano` to run the engine alone.

## Data

- Shield: `%ProgramData%\Sentinel` (log, `allowlist.txt`, `quarantine\`), writable by SYSTEM and Administrators only.
- NanoAV: `C:\ProgramData\NanoAV` (its own log, quarantine, whitelist, rules).

## Not yet done

- The two engines do not share whitelists or scores. The only link is the shield logging into the NanoAV log.
- Tested here: full compile, `.reg` export. Not tested: install, service start and NanoAV running under the service (needs elevation).
- Expect overlap in what gets killed. NanoAV may flag the viewer or the shield's process suspension; whitelist `Sentinel.exe` in NanoAV if it does.
- The release workflow and `build-sentinel.ps1` are adapted but have not been run.
