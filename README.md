# Sentinel

The bundled ScriptKiddieShield applies machine-wide rules to listed script
types, including CommonJS and JavaScript modules. Installers and maintenance
that use scripts may be interrupted. Interpreter monitoring is best-effort.
One exe, one process. Sentinel installs every module under `modules\` and runs them inside a single `Sentinel.exe` process, one Windows service per module. Task Manager shows one Sentinel process; expanding it lists the module services ("Sentinel: NanoAV", "Sentinel: ScriptKiddieShield", "Sentinel: PasswordRotator").

C# 5, .NET Framework 4.8, x64, built with `csc.exe`.

## Build
```
build.bat
```
Output: `releases\<version>\Sentinel.exe`, a single file. Every file in `modules\` is embedded in it as a resource (`modules/<Name>/<file>`), and Sentinel unpacks them to `%ProgramFiles%\Sentinel\modules` when it installs. The version is set at the top of `build.bat` (and `AssemblyVersion` in `Program.cs`).

If `.bat` files are blocked on the machine, run the `csc` line by hand with one `/resource:<path>,modules/<Name>/<file>` argument per module file.

## Use
| Command | Effect |
|---|---|
| *(double-click)* | Install: copy Sentinel to `%ProgramFiles%\Sentinel`, unpack its embedded modules there, run each module's install, then create and start one service per hosted module. One UAC prompt. |
| `uninstall` | Stop and delete the module services, run each module's uninstall, remove `%ProgramFiles%\Sentinel`. |
| `list` | Show the modules embedded in this exe. |
| `log` | Open `%ProgramData%\Sentinel\sentinel.log`. |
| `--quiet` | No message boxes; result is the exit code (0 ok, 1 a module failed, 2 unknown switch, 4 no modules, 5 UAC declined). |

Run the install from the desktop of the account PasswordRotator should protect.

## Modules folder
```
modules\NanoAV\NanoAV.exe                         + sentinel.ini
modules\ScriptKiddieShield\ScriptKiddieShield.exe + sentinel.ini
modules\PasswordRotator\PasswordRotator.exe       + sentinel.ini
```
The exes are tracked in git. To update a module, replace its exe with the new build and rebuild Sentinel.

`Sentinel.ico` is embedded in `Sentinel.exe` by `build.bat`. The module exes in `modules\` are built with the same icon (`csc /win32icon:..\Sentinel\Sentinel.ico`, or `dotnet build -p:ApplicationIcon=...` for PasswordRotator). The modules' own repos are built without it.

## Adding a module
Create `modules\<Name>\<Name>.exe` (a .NET Framework 4.x exe for hosting) and, next to it, `sentinel.ini`, then rebuild (the new folder is embedded automatically):
```
install=<arguments>     run once by Sentinel install, as a separate process   (default: --quiet)
uninstall=<arguments>   run once by Sentinel uninstall, as a separate process (default: --uninstall --quiet)
host=<arguments>        run inside the Sentinel process as service Sentinel<Name> (default: not hosted)
```
A hosted module:
- must not create its own service or scheduled task;
- is started as its exe's `Main` in its own AppDomain, with `--stop-event <name>` appended to the `host` arguments;
- must return from `Main` when that manual-reset event is set. After 15 seconds Sentinel unloads its AppDomain.

Without `sentinel.ini`, Sentinel only runs the install and uninstall, and the module keeps its own service.

## How the modules run
- Each hosted module is a service (`SentinelNanoAV`, ...): SYSTEM, auto-start, restart-on-crash, type share-process, all pointing to `"%ProgramFiles%\Sentinel\Sentinel.exe" service`. Windows starts one process for all of them.
- A module whose `Main` returns is restarted after 5 seconds, backing off to 60 seconds while it keeps failing.
- All modules share one process: an unhandled exception in one module ends the process, and Windows restarts the services.

## Limits
- Each module install gets 120 seconds, then it is stopped and counted as failed.
- Running Sentinel again reinstalls everything in place; the services are stopped while the files are replaced.
