# a11y-installer: an accessible Windows installer template

A single-file installer wizard that can wrap any Windows application directory. It installs
per user, needs no administrator rights, and puts keyboard focus on the page description so a
screen reader announces what each step is about.

Product identity, version, publisher, install directory, shortcuts, registry key, download and
update URLs, diagnostics hook, and every user-facing string live in one JSON file. This
repository contains no game or application payload.

## What problem it solves

Many Windows installers are poor with screen readers: focus jumps, progress is silent, buttons
are custom-drawn, and errors disappear. This template uses only standard WinForms controls and
deliberately does the following:

- **Description first on every page.** Focus lands on a read-only description box whose
  accessible name includes "step N of M", so the screen reader starts at the top of the page.
- **Keyboard only.** Enter goes next/install/finish, Esc cancels, and Alt plus the underlined
  letter activates a button or checkbox.
- **Audible progress.** The progress bar is paired with status text that changes every 10%,
  not on every file, to avoid constant announcements.
- **Clear failures.** Invalid directories, low disk space, running processes, and launch
  failures have specific messages. A failed launch reports the exit code and can open a
  diagnostics command.
- **Per-user install.** The default location is under `%LOCALAPPDATA%\Programs\...`; no UAC
  prompt, no HKLM writes.
- **Single-file distribution.** The application payload is appended to the installer exe. The
  target machine needs no separate installer engine.
- **Upgrade and uninstall.** The app is registered in "Apps & features". Reinstalling returns
  to the previous location. Uninstall copies itself to a temporary directory before deleting
  the install directory.
- **Accidental-deletion guard.** An install marker is written into the install directory; the
  uninstaller only deletes a directory whose marker matches the product ID.

## How it works

```
[A11ySetup.exe][payload.zip][8-byte offset][A11YSET1]
```

- The last 16 bytes are a little-endian int64 offset to the start of the zip, followed by the
  ASCII marker `A11YSET1`.
- `setup-info.txt` at the zip root contains `product=` and `version=`. The installer checks the
  product ID so a payload for product A cannot be appended to an installer configured for
  product B.
- Installation extracts the zip, then writes the uninstaller, `.a11y-installer.json` marker,
  `.a11y-installer.config.json` config copy, shortcuts, and the HKCU uninstall entry.
- The uninstaller is the same exe without the appended zip. It prefers the config copy in the
  install directory, so an install made with `/CONFIG=` can still be uninstalled correctly.

## Repository layout

```
Installer/                         C# sources (.NET Framework 4.8 / WinForms)
  A11ySetup.csproj
  app.manifest
  Config.cs                        config model, default strings, placeholders
  PathSafety.cs                    install-directory safety checks (wizard and silent)
  Program.cs                       entry point, payload, install, uninstall, shortcuts
  WizardForm.cs                    five-page wizard
build_installer.py                 build, zip, append, SHA256
installer.config.example.json      placeholder configuration
examples/
  diagnostics.cmd                  generic diagnostics launcher
  diagnostics.ps1                  diagnostics script (UTF-8 BOM)
tools/check_repo.py                pre-commit scan for secrets, local paths, binaries, terms
LICENSE                            Apache License 2.0
NOTICE                             third-party and runtime notes
```

The real local configuration can live in the repository root or in `Installer/`; both are
ignored by git and must not be committed. At run time a config may also sit next to the exe or
be passed with `/CONFIG=`.

## Quick start

### 1. Create a configuration

```powershell
Copy-Item installer.config.example.json installer.config.json
```

Change `product.id`, `product.name`, `publisher`, `appExe`, install directories, shortcuts,
and so on. Do not change `product.id` after publishing: the registry key, default directory,
and payload check depend on it.

### 2. Prepare a payload

The payload is whatever should appear in the install directory. Its layout is yours, as long
as the configuration points at the right paths:

```
D:\build\payload\
  app\YourApp.exe
  help\readme.txt
  help\diagnostics.cmd
  CustomData\readme.txt
```

- `product.appExe` is a relative path such as `app\YourApp.exe`.
- `diagnostics.command` can point to `help\diagnostics.cmd`; copy the two example diagnostics
  files from `examples\` if you want a starting point.
- Folders listed in `uninstall.preserveFolders` are kept on uninstall when they contain user
  files, for example `CustomData`.

### 3. Build

```powershell
python build_installer.py `
  --payload D:\build\payload `
  --config installer.config.json `
  --out dist
```

Output:

```
dist\Your Product_1.0.0_setup.exe
dist\Your Product_1.0.0_setup.exe.sha256
```

Build only the installer:

```powershell
dotnet build Installer\A11ySetup.csproj -c Release
```

Building needs the .NET SDK and the .NET Framework 4.8 targeting pack / reference assemblies.
The target machine does not need a separate .NET install: Windows 10 2004+ and Windows 11
normally include .NET Framework 4.8.

### 4. Test

```powershell
$setup = "dist\Your Product_1.0.0_setup.exe"
$dir = "$env:TEMP\a11y-install-test"

# Silent install, no shortcuts
Start-Process $setup -ArgumentList '/S', "/D=$dir", '/NOSHORTCUT' -Wait

# Inspect files, marker, registry
Get-ChildItem $dir
Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\your-product'

# Silent uninstall (the parent returns immediately; a temporary child continues)
Start-Process "$dir\Uninstall.exe" -ArgumentList '/S' -Wait
```

Do not pass `/S` directly from Git Bash: it rewrites `/S` as a path. Use PowerShell
`Start-Process`, or run from cmd.

## Build requirements

- Windows 10 2004 or later, or Windows 11.
- .NET SDK 6 or later (`dotnet build`).
- .NET Framework 4.8 developer pack / targeting pack (Visual Studio 2019+ with
  ".NET Framework 4.8 development tools"), or the `Microsoft.NETFramework.ReferenceAssemblies.net48`
  reference assemblies.
- Python 3.8 or later (standard library only).
- No WiX, NSIS, Inno Setup, or third-party installer engine.

Troubleshooting:

- Missing `v4.8` reference assemblies: install the .NET Framework 4.8 Developer Pack, or pass
  `A11Y_SETUP_MSBUILD_PROPERTIES=TargetFrameworkRootPath=...` (separate multiple properties
  with semicolons).
- Slow or failing NuGet restore: a build-machine network issue, not an installer issue.
- `dotnet` not on PATH: install the SDK, or pass `--setup-exe` with an already built
  `A11ySetup.exe` and only run the packaging step. `--setup-exe` does not re-embed the config;
  that exe must have been built with the same config (`-p:InstallerConfigFile=...`), otherwise
  the product-ID check will reject the payload.

## Configuration reference

### `product`

| Field | Meaning |
| --- | --- |
| `id` | Stable ASCII identifier used for the default registry key, default directory, and payload check. Do not change after publishing. |
| `name` | Product name shown in the UI and shortcuts. |
| `displayName` | Name in "Apps & features"; falls back to `name`. |
| `version` | Config version; a version in the payload's `setup-info.txt` takes precedence. |
| `publisher` | Registry `Publisher`. |
| `appExe` | Main executable, relative to the install directory, e.g. `app\YourApp.exe`. |
| `processNames` | Process names (without `.exe`) checked before install/uninstall; derived from `appExe` when empty. |
| `uninstallerName` | Uninstaller filename, default `Uninstall.exe`; ASCII is recommended. |
| `defaultInstallDir` | Default install directory; environment variables such as `%LOCALAPPDATA%` are expanded. |
| `userDataDir` | Settings/log directory used in messages and `{UserDataDir}`; never deleted by uninstall. |
| `registryKey` | Key under HKCU, default `Software\Microsoft\Windows\CurrentVersion\Uninstall\<id>`. HKCU only. |
| `startMenuFolder` | Folder name under the user's Start Menu Programs directory. |
| `uninstallShortcutName` | Start-menu uninstall shortcut name; empty disables it. |

### `install`

| Field | Meaning |
| --- | --- |
| `createStartMenuByDefault` | Default state of the Start Menu checkbox. |
| `createDesktopByDefault` | Default state of the desktop checkbox. |
| `replaceDirectories` | Top-level directories deleted before an upgrade, default `["app", "help"]`. Simple relative paths only. |
| `browseSubfolder` | Subfolder created when the user browses to a non-empty folder. |
| `launch.enabled` | Show the "launch after install" checkbox. |
| `launch.arguments` | Launch arguments; placeholders are expanded. |
| `launch.waitSeconds` | Seconds to watch the launched process; 0 disables watching. |

### `uninstall`

`preserveFolders` is an array:

| Field | Meaning |
| --- | --- |
| `enabled` | Whether this rule is active. |
| `name` | Top-level folder under the install directory. |
| `noteFile` | Name of the bundled note file; a folder containing only that file is still deleted. |

### `shortcuts`

`startMenu` is an array; `desktop` is one object. Each entry supports:

| Field | Meaning |
| --- | --- |
| `enabled` | Whether to create it. |
| `name` | Shortcut name; placeholders allowed. |
| `target` | One of `app`, `file`, `folder`, `url`, `uninstaller`. |
| `path` | Target for `file`/`folder`/`url`; missing files are skipped, missing folders are created. |
| `arguments` | Launch arguments. |
| `description` | Shortcut description, readable by screen readers. |

`url` creates a Windows `.url` Internet Shortcut. A `.lnk` pointed at an HTTP URL ends up with
an empty target.

### `diagnostics`

| Field | Meaning |
| --- | --- |
| `command` | Diagnostics command relative to the install directory, e.g. `help\diagnostics.cmd`; empty hides the hint. |
| `reportFileName` | Report filename used in messages; the script decides where to write it. |
| `shortcutName` | Fallback name used in the hint when no matching shortcut is found. |
| `supportUrl` | Where to send the report; overrides `links.support` for hints. |

`examples\diagnostics.cmd` and `diagnostics.ps1` are a working starting point. Copy them into
`payload\help\`. The `.ps1` must be saved as UTF-8 with BOM, otherwise Windows PowerShell
reads Chinese text as ANSI and may fail to parse. The example targets no specific vendor:
`$ScreenReaderProcesses` at the top of `diagnostics.ps1` is empty by default. Add the process
names you need (without `.exe`); when it is empty, the report only prints a note.

### `links`

`homepage`, `download`, `update`, and `support` are metadata and hints; nothing is fetched
automatically:

- `homepage` → registry `URLInfoAbout`
- `update` → registry `URLUpdateInfo`
- `support` → registry `HelpLink`
- They can also be used by `target: "url"` shortcuts.

### `ui`

| Field | Meaning |
| --- | --- |
| `fontFamily` | UI font, default `Microsoft YaHei UI`; use `Segoe UI` for English projects. |
| `fontSize` | Font size, 6–24, default 10. |

The window is a fixed 640×420. Description boxes have vertical scrollbars; there is no
responsive layout.

### `build`

| Field | Meaning |
| --- | --- |
| `outputNamePattern` | Output filename pattern using `{name}`, `{id}`, `{version}`; default `{name}_{version}_setup.exe`. |

### `strings`

Overrides any UI string. Key names and default values are in `DefaultStrings` in
`Installer/Config.cs`. Main groups:

- `Page.1.Title` … `Page.5.Title`, `Page.Welcome`, `Page.Location.New`,
  `Page.Location.Existing`, `Page.Shortcuts`, `Page.Installing`, `Page.Finished`
- `Button.*`, `Check.*`, `Label.*`, `Accessible.*`, `Status.*`
- `Error.*`, `Uninstall.*`
- `Text.*`: computed sentences such as shortcut lists, diagnostics hints, and uninstall hints

Use `\r\n` inside a value for a line break. The example config overrides only `Page.Welcome`;
everything else uses the built-in Chinese defaults.

## Placeholders

Every `strings` value and every shortcut name/description/path expands these placeholders:

| Placeholder | Meaning |
| --- | --- |
| `{ProductId}`, `{ProductName}`, `{DisplayName}`, `{Publisher}` | Product identity |
| `{Version}`, `{VersionText}` | Version; `VersionText` has a leading space |
| `{DefaultDir}`, `{UserDataDir}`, `{InstallDir}` | Default install dir, user data dir, current install dir |
| `{StartMenuFolder}`, `{DesktopShortcutName}`, `{UninstallShortcut}` | Shortcut names |
| `{ShortcutList}` | Start-menu shortcut names joined by `Text.ListSeparator` |
| `{ShortcutSentence}`, `{FinishShortcutSentence}` | Shortcut sentences before/after install |
| `{DiagnosticsHint}`, `{DiagnosticsShortcutName}`, `{ReportFileName}` | Diagnostics hint |
| `{SupportHint}`, `{SupportUrl}`, `{Homepage}`, `{DownloadUrl}`, `{UpdateUrl}` | Help and links |
| `{UninstallHint}` | How to uninstall |
| `{ExistingDir}`, `{ExistingVersion}` | Detected previous install |
| `{Page}`, `{Total}`, `{PageTitle}` | Wizard page numbering |
| `{Percent}`, `{TotalMb}`, `{FreeMb}`, `{FreeText}`, `{NeededMb}`, `{DriveName}` | Progress and disk messages |
| `{Message}`, `{Code}`, `{CodeHex}`, `{PayloadProduct}` | Error details |
| `{PreserveConfirm}`, `{PreserveList}`, `{PreserveNote}` | Uninstall preservation text |

Unknown placeholders are left as-is so configuration typos are visible.

## Installer file format

The final 16 bytes:

```
offset 0..7   little-endian int64: start offset of the zip
offset 8..15  ASCII "A11YSET1"
```

Zip length = total file length − 16 − offset. `setup-info.txt` at the zip root:

```
product=your-product
version=1.0.0
```

`build_installer.py` writes this file. If you package by hand, include it; without it the
product-ID check is skipped when `product` is empty.

## Install and uninstall flow

1. Load config (`/CONFIG=` > `.a11y-installer.config.json` / `installer.config.json` next to
   the exe > embedded config > built-in defaults).
2. Open the appended zip; compare `product` with `product.id`.
3. Check whether any process in `processNames` is running from the install directory.
4. Create the install directory, write the marker, delete the configured replacement folders.
5. Extract the payload; write the uninstaller, config copy, and marker.
6. Create Start Menu/desktop shortcuts as requested; write the HKCU uninstall entry.
7. On the finish page, optionally launch the app and watch for `waitSeconds`; an early exit
   reports the exit code and opens diagnostics when configured.

Uninstall:

1. Load the config copy in the install directory (if present) and verify the product ID in
   `.a11y-installer.json`.
2. After confirmation, if the uninstaller is inside the install directory, copy it to a
   temporary directory and continue from there.
3. Wait for the app to exit; delete the install directory; keep preserved folders that contain
   user files.
4. Delete the Start Menu folder, desktop `.lnk`/`.url`, and the HKCU registry key.
5. The temporary copy deletes itself.

## Command line

Installer:

| Argument | Meaning |
| --- | --- |
| `/S` | Silent install. |
| `/D=dir` | Install directory; defaults to the registered previous location, then the config default. |
| `/NOSHORTCUT` | Skip Start Menu and desktop shortcuts. |
| `/CONFIG=file` | Use an external config (development/testing); the config is copied into the install directory. |
| `/uninstall` | Run in uninstall mode even if the exe has a payload. |

Uninstaller:

| Argument | Meaning |
| --- | --- |
| `/S` | Silent uninstall. |
| `/D=dir` | Directory to uninstall; defaults to the uninstaller's directory. |
| `/confirmed` | Skip the confirmation box (internal). |
| `/tempcopy` | Mark this process as a temporary copy that should delete itself (internal). |

A silent uninstall's parent returns immediately: it must exit to release the installed
`Uninstall.exe`. To wait for completion, poll until the install directory or registry key
disappears.

## Accessibility notes

- Only standard `Button`, `TextBox`, `CheckBox`, `ProgressBar`, and `Label` controls; no custom
  drawing.
- Each page's description is a read-only multiline `TextBox` with `AccessibleRole=StaticText`.
  On entry it is focused and `Select(0,0)` is called, so reading starts at the top.
- Enter inside the description also advances (a read-only multiline text box normally swallows
  Enter).
- Status text updates every 10%, and on every step after 90%, to avoid constant announcements.
- A launch failure reports the exit code and hex value, and tries to open the configured
  diagnostics command.
- High contrast/system colors: the description uses `SystemColors.Control`; buttons and
  checkboxes use the system renderer.
- Font family and size are configurable; the window is fixed-size and long text scrolls.

## Known limitations

- **No real screen-reader walkthrough has been done.** Reading order may differ across
  screen readers and Windows versions. Test with NVDA, Narrator, or your target screen reader
  before publishing.
- The default UI is Simplified Chinese. Other languages require overriding `strings`; no full
  translation is included.
- No code signing. Unsigned installers trigger SmartScreen warnings; sign your releases.
- No auto-update, delta update, or rollback. `download`/`update` are metadata and shortcuts.
- Per-user only (HKCU). No machine-wide install, MSI, services, or file associations.
- Long paths: the manifest declares `longPathAware`, but Windows must also enable long paths;
  the wizard uses a conservative 250-character check.
- Uninstall depends on `.a11y-installer.json`; if it is deleted, the uninstaller refuses to
  delete the directory. Reinstall once, then uninstall.
- `.url` shortcuts do not store a description; `.lnk` descriptions can be read by screen
  readers.
- The launch watcher is a heuristic. Launchers that exit and hand off to a child may be
  reported as failures; set `launch.waitSeconds` to 0 to disable watching.
- Fixed 640×420 layout; very large fonts, long translations, or high DPI may require scrolling.
- ZipArchive extraction does not preserve ACLs, alternate data streams, symlinks, or file
  timestamps.
- If some files cannot be deleted, uninstall removes the registry entry and asks for manual
  cleanup; it does not retry until success.
- Not verified on 32-bit Windows, early Windows 10 builds, or ARM64.

## Security notes

- The config is trusted input: the installer deletes configured top-level directories, the
  Start Menu folder, and the HKCU registry key. Do not run installers or configs from
  untrusted sources.
- The installer writes only HKCU and the user-chosen directory; no administrator rights.
- It refuses drive roots, Windows/Program Files/ProgramData, the profile root, Desktop,
  Documents, AppData roots, and the temp root as install directories. The target must be empty
  or an existing install of the same product.
- The install directory should be dedicated: uninstall deletes the whole directory except
  folders listed in `preserveFolders`. Do not install into a folder you also use for other
  files.
- Zip entry paths are validated to prevent extraction outside the install directory.
- The uninstaller only deletes a directory with a matching product marker; a missing marker
  means refusal.
- The installer makes no network requests and collects no telemetry. The diagnostics example
  only reads local information and writes a desktop file.
- The build script uses only `dotnet build` and the Python standard library; no third-party
  Python packages.

## Verification status

- .NET Framework 4.8 build: 0 warnings, 0 errors (.NET SDK 10 + 4.8 reference assemblies).
- Example payload silent install: files, marker, config copy, and HKCU entry correct.
- Start Menu: five `.lnk` plus one `.url`; desktop `.lnk`; log folder created.
- Silent uninstall: install directory, Start Menu, desktop, and registry cleaned; preserved
  folder kept; temporary uninstaller copy removed itself.
- Bad config, missing config, and product-ID mismatch: exit code 1, no target directory.
- Uninstall of a non-install directory: refused, files kept.
- The wizard starts and shows its window title; no screen-reader walkthrough or page-by-page
  clicking was done.

## Pre-publish check

- Before committing:

  ```powershell
  python tools\check_repo.py
  ```

  It scans for secrets, local paths, binaries/release artifacts, and logs. Optional private
  terms can live in `tools/terms.local.txt` (ignored, not committed).
- Do not commit `installer.config.json`, payloads, `dist/`, `bin/`, `obj/`, or any exe/zip.
- If you change `Payload.MagicText` in C#, also change `MAGIC` in `build_installer.py`.
- Update `NOTICE` when adding third-party components, and verify Apache-2.0 compatibility.

## License

Apache License 2.0. See `LICENSE`. Runtime and third-party notes are in `NOTICE`.
