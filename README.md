# SPT Check Mods Extended

A .NET 10 console and web application that validates Single Player Tarkov (SPT) mod compatibility using the Forge API.

<p align="center">
  <img width="100%" alt="Web Manager Workspace and Mod Overview Inspector" src=".github/assets/web-manager-overview.png" />
</p>
<p align="center">
  <img width="49%" alt="Web Manager Dry-Run Update Preview and Config Preservation" src=".github/assets/web-manager-updater.png" />
  <img width="49%" alt="Web Manager Mod Backups Archive Modal" src=".github/assets/web-manager-backups.png" />
</p>
<p align="center">
  <img width="100%" alt="CLI Mod Version Summary and Available Updates" src=".github/assets/cli-terminal-scan.png" />
</p>

## Acknowledgments

`CheckModsExtended` began as a fork of Refringe's [SPT Check Mods](https://github.com/refringe) (`v1.2.1`, MIT License). The original repository and SPT Forge listing are no longer publicly hosted. Thank you to Refringe for their foundational work in the SPT modding community.

For a detailed list of architectural changes and features introduced in this fork, please read [Architectural & Feature Additions](CHANGES_FROM_ORIGINAL.md).

## Features

- **Forge API Integration**: Verifies mods against the official SPT Forge database
- **Version Compatibility**: Checks installed mod versions against SPT version requirements
- **Update Detection**: Identifies mods with available updates and provides download links
- **Mod Updating & Rollback**: Downloads, verifies, backs up, and installs mod updates from `.zip`, `.7z`, and `.rar` archives while preserving existing user configuration files (`.new` files and added-key diffs) and retaining up to 3 rollback backups per mod per SPT installation
- **Dependency Analysis**: Builds dependency trees, identifies missing dependencies, and detects conflicts
- **Installation Checks**: Detects mods installed in the wrong folder, reports them in the CLI and Web Manager GUI, and excludes them from the rest of the run
- **Mod Match Confirmation**: Confirm or reject fuzzy Forge API mod matches via the Web Manager or interactive CLI, with confirmed matches saved locally and enriched immediately
- **Dismissable Update Prompts**: Lets you ignore false-positive "update available" prompts for mods whose files are already current, with an optional shared community list
- **SPT & Self-Update Checking**: Notifies you when new SPT versions or CheckModsExtended app versions are available
- **Web Manager GUI**: An offline-capable, locally hosted split-view web workspace with Dark and Light themes (respecting OS `prefers-color-scheme`), a top command bar (`Rescan`, `Preview Safe Updates`, and `Tools` menu), a `Loadout Health` summary bar, faceted status and scope filtering, a 7-column mod grid with a unified `Version` diff column and SemVer diff badges (`MAJOR`/`MINOR`/`PATCH`), inline SVG quick actions, full-cell `Shift+Click` range selection, a desktop-persistent 4-tab right inspector (`Overview`, `Dependencies` displaying `New Update Dependencies` and clickable blocking-mod row jumps, `Updater`, `Backups` scoped per SPT installation), preview-first dry-run update plans with SPT-relative `Overwrite`/`Preserve (.new)` file actions, confirmed backup rollback and cache reset, searchable mod-grouped backup archives, native OS folder picker and saved multi-installation SPT path switching with per-folder scan caching, modal focus trapping with a `?` keyboard shortcuts legend, and Discord support report export
- **Offline CLI Commands**: Terminal commands allowing you to view and manage your mod list without an internet connection
- **Security Analysis**: Statically extracts metadata without executing any underlying mod code
- **Parallel Scanning**: Checks mods concurrently while respecting Forge API network limits
- **Fallback Links**: Attempts to extract fallback GitHub links directly from local files if a mod is missing from the Forge API

## Requirements

- A valid SPT 4.0 or 4.1+ installation (supports `<GameRoot>/SPT`, SPT 4.1 `<GameRoot>/SPT_Runtime` split layouts, and standalone Linux/Docker server directories containing `SPTarkov.Server.Core.dll`, `SPT.Server.Linux`, or `SPT.Server`)
- .NET 10.0 SDK (only required when building from source; standalone release binaries are Native AOT compiled and run without a system .NET runtime)
- System `tar` (`bsdtar` on Windows 10/11 and macOS) or `bsdtar` / `7z` on Linux for `.7z` and `.rar` archive extraction. `.zip` archives are extracted natively. On Linux distributions, install `libarchive-tools` (`sudo apt install libarchive-tools`) or `7zip` (`7z`/`7zz`).

## Installation

### Option 1: Download Release
Download and extract the latest release archive for your operating system from the [Releases](https://github.com/TerribleTurtle/CheckModsExtended/releases) page:

- **Windows (`win-x64`)**: Extract `CheckModsExtended-win-x64.exe` into your SPT directory or run it from any location pointing to your SPT path.
- **Linux (`linux-x64`, `linux-arm64`)**: Extract the binary, grant execution permissions, and run:
  ```bash
  chmod +x CheckModsExtended-linux-x64
  ./CheckModsExtended-linux-x64
  ```
- **macOS (`osx-arm64`)**: Extract the binary and grant execution permissions. If blocked by macOS Gatekeeper, remove the quarantine attribute:
  ```bash
  chmod +x CheckModsExtended-osx-arm64
  xattr -d com.apple.quarantine CheckModsExtended-osx-arm64
  ./CheckModsExtended-osx-arm64
  ```

### Option 2: Docker Container
CheckModsExtended publishes multi-architecture container images (`linux/amd64`, `linux/arm64`) to the GitHub Container Registry at `ghcr.io/terribleturtle/checkmodsextended:latest`. The image includes `libarchive-tools` (`bsdtar`) and is pre-configured to run the Web Manager on port `37194`.

#### Using Docker Compose
Create a `docker-compose.yml` file pointing to your host SPT directory and persistent configuration volume:

```yaml
services:
  checkmods:
    image: ghcr.io/terribleturtle/checkmodsextended:latest
    container_name: spt-check-mods
    ports:
      - "127.0.0.1:37194:37194"
    volumes:
      - /path/to/spt:/spt
      - checkmods-config:/config
    environment:
      - AppPaths__AppDataDirectory=/config
      - CHECKMODS_HOST=0.0.0.0
      - CHECKMODS_PORT=37194
      - CHECKMODS_NO_BROWSER=true
    restart: unless-stopped

volumes:
  checkmods-config:
```

Start the container:
```bash
docker compose up -d
```
Access the Web Manager GUI at `http://localhost:37194`. If publishing the port on a non-loopback interface or accessing it via a custom hostname, set `CHECKMODS_ALLOWED_HOSTS` (for example, `CHECKMODS_ALLOWED_HOSTS=spt-server.local`).

#### Using Docker CLI (Web GUI)
```bash
docker run -d \
  --name spt-check-mods \
  -p 127.0.0.1:37194:37194 \
  -v /path/to/spt:/spt \
  -v checkmods-config:/config \
  ghcr.io/terribleturtle/checkmodsextended:latest
```

#### Using Docker CLI (One-Shot Terminal Check)
Run an automated CLI scan against your mounted `/spt` directory without running a daemon container:
```bash
docker run --rm \
  -v /path/to/spt:/spt \
  -v checkmods-config:/config \
  ghcr.io/terribleturtle/checkmodsextended:latest \
  cli /spt
```

### Option 3: Build from Source
```bash
git clone https://github.com/TerribleTurtle/CheckModsExtended.git
cd CheckModsExtended
dotnet build CheckModsExtended.slnx
```

## Usage

### Web Manager GUI (Default)

The **Web Manager GUI** is the default execution mode. Double-click the executable (or run it without arguments) to open the web dashboard in your default browser on `http://localhost:37194`.

```bash
# Windows (starts local server on 127.0.0.1:37194 and launches browser)
CheckModsExtended-win-x64.exe

# Specify custom SPT path, host interface, port, or disable automatic browser launching:
CheckModsExtended-win-x64.exe gui "/path/to/spt" --host 0.0.0.0 --port 37194 --no-browser

# Linux / macOS
./CheckModsExtended-linux-x64 gui /path/to/spt --host 0.0.0.0 --port 37194 --no-browser
```

The Web Manager server accepts the following CLI flags and corresponding environment variables:

| Option | Environment Variable | Default | Description |
| :--- | :--- | :--- | :--- |
| `[SptPath]` | — | Current directory | Path to the SPT installation directory |
| `--host <IP>` | `CHECKMODS_HOST` | `127.0.0.1` | Network interface to bind (`0.0.0.0` binds all interfaces) |
| `--allowed-hosts <HOSTS>` | `CHECKMODS_ALLOWED_HOSTS` | Loopback & local NIC IPs | Comma- or semicolon-separated hostnames allowed in `Host`/`Origin` headers when bound to a non-loopback address |
| `-p`, `--port <PORT>` | `CHECKMODS_PORT` | `37194` | Port number to listen on |
| `--no-browser` | `CHECKMODS_NO_BROWSER` | `false` | Disables automatic browser launch upon startup |
| `-h`, `--help` | — | — | Displays `gui` usage and options without starting the web server |

From the Web Manager GUI, you can:
- Add, save, and switch between multiple SPT installation folders at runtime using the native Windows folder picker (`Browse…`), cold-start folder prompt, or path input, with independent scan caches persisted per folder
- Run a full Forge API compatibility scan (`Rescan`) or an offline local disk scan (`Tools` → `Local Scan`)
- Monitor live scan progress with phase indicators, item counters, active mod names, and Forge API rate-limit cooldown timers
- Review the proportional `Loadout Health` bar, sort by `Status`, `Mod Name`, `Author`, `Scope`, or unified `Version`, search by name, local name, author, or GUID (with `/` shortcut and clear button), filter by status (`All`, `Updates Ready`, `Blocked`, `Incompatible`, `Needs Confirmation`, `Up to Date`, `Unknown`, `Ignored`) and scope (`All`, `Server`, `Client`, `Paired`; paired mods appear in both `Server` and `Client` scope views), and select ranges via full-cell `Shift+Click`
- **Inspector & Dependency Delta**: Inspect mod metadata (`Forge ID`, `GUID`, target SPT version, load warnings, duplicate alerts, fallback GitHub source links), clickable blocking-mod row jumps (automatically relaxing hiding filters), conflict badges, misplaced-mod `Open Folder` links, fuzzy Forge API match candidates, and newly introduced update dependencies (`New Update Dependencies`) in the persistent desktop right inspector (which shows an installation overview when no mod is selected and collapses to a drawer on narrower viewports)
- **Match Confirmation**: Confirm, reject, inspect (`View on Forge`), or unlink fuzzy Forge API mod matches from the single Inspector `Match Confirmation Required` card, the Inspector `Unlink Match` button, `Tools` → `Settings & Shortcuts` → `Manually Linked Mods`, or the 6-second `Undo` notification toast
- **Preview-First Dry-Run & Updating**: Route row and batch updates through dry-run previews (`Preview Selected`, `Preview Safe Updates`, or the Inspector `Updater` tab showing SPT-relative `Overwrite` / `Preserve (.new)` file actions, target cleanup directories, and `.new` configuration key diffs) before installing single, selected-batch, or all safe mod updates (including locally incompatible mods that have a compatible SPT release available on Forge)
- **Scoped Backups**: Search and browse mod-grouped backup archives in `Tools` → `Backups`, create on-demand snapshots (per-mod via **Create Backup** in the Inspector `Backups` tab, in batch via **Backup Selected** in the selection bar, or across your entire installation via **Backup All Mods**), and restore backups through a confirmation dialog, scoped per active SPT installation
- **Ignored Updates**: Manage ignored mod updates with `All` / `User` / `Community` source filtering, mod-name persistence, aggregated bulk-ignore summary toasts, and search in `Tools` → `Ignored`
- Export diagnostic log archives (`Tools` → `Diagnostics`), reset application caches through a confirmation prompt (`Tools` → `Settings & Shortcuts` → `Clear Cache & Reset State`), open the keyboard shortcuts legend with `?` (with focus trapping across all open modals), and generate formatted Discord support summaries, Markdown tables, JSON exports, or plain mod lists with host filesystem paths redacted (`Tools` → `Discord Summary`)

### Command Line Interface (CLI)

The executable acts as a hybrid CLI and web server. If you pass **any** arguments (or explicitly pass `cli`), it runs in terminal mode without launching the web server.

To run the default update check in the current directory:
```bash
CheckModsExtended-win-x64.exe cli
```

You can also point it at an SPT installation elsewhere by passing the path:
```bash
CheckModsExtended-win-x64.exe "/path/to/spt"
```
```bash
./CheckModsExtended-linux-x64 "/path/to/spt"
```

If you built from source, use `dotnet run --project src/CheckModsExtended` from the repository root. The `--` passes arguments through to the application rather than to the .NET CLI:
```bash
# Run the CLI and point to your SPT installation directory
dotnet run --project src/CheckModsExtended -- /path/to/spt
```

To run non-interactively (e.g. for CI or scripts), use `--no-prompt`:
```bash
CheckModsExtended-win-x64.exe --no-prompt
```

For automated scripts or server startup checks, use `--fail-on` and `-t|--type`:
```bash
# Exit with code 4 if any server mod is incompatible or missing dependencies
CheckModsExtended-win-x64.exe cli "/path/to/spt" -y --type server --fail-on incompatible
```

### CLI Commands

CheckModsExtended provides subcommands for automated checking, updating, rollback, diagnostics, and mod listing.

### Updating & Rolling Back Mods

CheckModsExtended downloads, verifies, backs up, and installs mod updates while preserving existing user configurations:

- **Archive Extraction**: `.zip` archives are extracted natively via .NET APIs (rejecting symlinks, reparse points, and traversal entries). Extraction of `.7z` and `.rar` archives pre-lists and validates entries (`tar -t -v -f` or `7z l -slt`) against path traversal, symlinks, entry-count caps, and uncompressed-size limits before extracting via system `tar` (`bsdtar` on Windows 10/11 and macOS) or `bsdtar` (`libarchive-tools`) / `7z` (`7zip`) on Linux.
- **Configuration Preservation**: Existing configuration files (`BepInEx/config/**`, `user/mods/<Mod>/config/**`, `*.cfg`, `config*.json*`, `settings*.json*`) are never overwritten. If an updated mod archive includes a modified default configuration file, your existing file is kept and the incoming default is written alongside it as `<filename>.new` with any newly added keys listed in the summary.
- **Rollback Backups**: Up to 3 backup archives are retained per mod per SPT installation in `<AppData>/backups` (legacy pathless backups remain readable across installations). You can create a manual backup snapshot without rolling back using `rollback -c|--create [<MOD>]`, list backups using `rollback -l|--list`, or restore a previous version using `rollback -m|--mod <ID_OR_NAME>` or `--file <PATH>`.

### Command-Line Options

The application supports the following subcommands and options:

- **Update Mods**: Downloads, verifies, backs up, and installs available mod updates while preserving existing user configuration files.
  ```bash
  CheckModsExtended-win-x64.exe update [SptPath] [OPTIONS]
  ```
  Options:
  - `-a`, `--all`: Install all safe mod updates
  - `-m`, `--mod <ID_OR_NAME>`: Update a specific mod by Forge API ID, GUID, or name
  - `-t`, `--type <TYPE>`: Component filter (`all`, `server`, or `client`; defaults to `all`)
  - `--dry-run`: Preview planned file actions and configuration diffs without modifying disk
  - `--keep-extra-files`, `--in-place`: Extract over the existing directory without removing unmatched files
  - `--no-backup`: Skip creating a pre-update backup archive
  - `-f`, `--format <TYPE>`: Output format (`table`, `json`, `csv`)

- **Rollback Mods**: Creates on-demand mod backups or restores a mod from its backup archive (scoped per SPT installation while retaining up to 3 backups per mod per install in `<AppData>/backups`). When run interactively without `--mod` or `--file`, presents an interactive backup picker and confirmation prompt (skipped when `-y|--no-prompt` or `-f json|csv` is passed).
  ```bash
  CheckModsExtended-win-x64.exe rollback [SptPath] [OPTIONS]
  ```
  Options:
  - `-m`, `--mod <ID_OR_NAME>`: Mod Forge API ID, GUID, or name to back up or roll back (restores the most recent backup or backs up all mods when `--create` is passed without `--mod`; ambiguous substring filters matching multiple distinct mods are rejected)
  - `-c`, `--create`: Create a manual backup snapshot without rolling back (for `<MOD>` or all installed mods if omitted)
  - `-l`, `--list`: List available backups without restoring
  - `--file <PATH>`: Restore from a specific backup `.zip` file path
  - `-f`, `--format <TYPE>`: Output format (`table`, `json`, `csv`)

- **List Local Mods**: Prints a table (or `json`/`csv` via `-f|--format`) of locally installed client and server mods without checking the internet for updates.
  ```bash
  CheckModsExtended-win-x64.exe list [SptPath]
  ```
  Options:
  - `-t`, `--type <TYPE>`: Filter by type (`server`, `client`)
  - `--sort <SORT>`: Sort by field (`name`, `author`, `version`, `type`)
  - `-l`, `--limit <LIMIT>`: Limit the number of results
  - `--search <SEARCH>`: Search by text
  - `-f`, `--format <TYPE>`: Output format (`table`, `json`, `csv`)

- **Ignore List Management**: View or manage mods you don't want to receive update notifications for.
  ```bash
  CheckModsExtended-win-x64.exe ignore list
  ```
  Options:
  - `--source <SOURCE>` (or `-s`, `--status <SOURCE>`): Filter by source (`User`, `Remote`, or `Community`)
  - `--sort <SORT>`: Sort by field (`id`, `name`, `localversion`, `ignoredversion`, `source`)
  - `-l`, `--limit <LIMIT>`: Limit the number of results
  - `--search <SEARCH>`: Search by name or API mod ID
  - `-f`, `--format <TYPE>`: Output format (`table`, `json`, `csv`)

  ```bash
  CheckModsExtended-win-x64.exe ignore add <ApiModId> <LocalVersion> <LatestVersion> [-n|--name <NAME>] [-f|--format <TYPE>]
  ```
  Displays resolved mod names in `ignore list` by recording `-n|--name` or resolving metadata from the scan cache or Forge API when omitted.
  ```bash
  CheckModsExtended-win-x64.exe ignore remove <ApiModId> [-f|--format <TYPE>]
  ```

- **Clean Up**: Clear CheckModsExtended-owned cached scan data, ignored updates, confirmed matches, API keys, staging files, and logs (unlinking directory symlinks or NTFS junctions without traversing external folders) while preserving user mod backups in `<AppData>/backups` and any non-owned files. Prompts for `[y/N]` confirmation when running interactively unless `-y|--no-prompt` or structured `-f json|csv` output is passed.
  ```bash
  CheckModsExtended-win-x64.exe clean [-y|--no-prompt] [-f|--format <TYPE>]
  ```

- **Diagnostics**: Zip and export the application's log files from AppData (or a configured custom `LoggingOptions:LogFilePath`) for sharing (falls back to system temp directory if the working directory is read-only).
  ```bash
  CheckModsExtended-win-x64.exe diag [OPTIONS]
  ```
  Options:
  - `-o`, `--output <PATH>`: Custom output directory or `.zip` file path for the exported diagnostic bundle (rejects traversal/UNC paths and appends a numeric suffix rather than overwriting existing `.zip` files)
  - `-f`, `--format <TYPE>`: Output format (`table`, `json`, `csv`)

- **License**: Display the application license.
  ```bash
  CheckModsExtended-win-x64.exe license [-f|--format <TYPE>]
  ```

**Global Options:**
- `-v` or `--verbose`: Enables verbose logging output.
- `-d` or `--debug`: Enables debug logging output (includes stack traces).
- `-f` or `--format <TYPE>`: Sets output format (`table`, `json`, `csv`). Structured `json` and `csv` modes run headless, emit `[]` or the CSV header on zero-mod scans, and route errors and cancellation notices to `stderr`.
- `-y` or `--no-prompt`: Runs headless without interactive prompts.

### Exit Codes

- `0`: Execution succeeded.
- `1`: Invalid SPT installation path or unrecognized SPT version.
- `2`: Unhandled error or failed update/rollback/diagnostic operation.
- `3`: User requested exit during an interactive prompt.
- `4`: Active installed-loadout incompatibilities, missing dependencies, or dependency conflicts detected (when `--fail-on incompatible` or `--fail-on outdated` is specified).
- `5`: Available mod updates detected (when `--fail-on outdated` is specified).

## Troubleshooting

You can override application settings using environment variables. This is useful for debugging or configuring network behavior.

**Enable Debug Logging:**
```bash
# Windows CLI
set LoggingOptions__MinimumLogLevel=Debug
CheckModsExtended-win-x64.exe

# Windows PowerShell
$env:LoggingOptions__MinimumLogLevel="Debug"
.\CheckModsExtended-win-x64.exe

# Linux CLI with custom log level
LoggingOptions__MinimumLogLevel=Debug ./CheckModsExtended-linux-x64
```

## Configuration

### Local Storage
CheckModsExtended stores state, cache, logs, and backups in a platform-specific application directory:

- **Windows**: `%APPDATA%\SptCheckModsExtended`
- **Linux**: `~/.config/SptCheckModsExtended`
- **macOS**: `~/Library/Application Support/SptCheckModsExtended`
- **Docker / Container**: `/config` (configured via `AppPaths__AppDataDirectory=/config` or volume mount)

Within this directory:

- **Logs**: `logs\checkmod.log` (within the app data directory)
- **Ignored updates**: `ignored-updates.json` (within the app data directory)
- **Confirmed matches**: `confirmed_matches.json` (within the app data directory)
- **Scan cache**: `scan_cache.json` and per-installation caches in `scan_caches\scan_cache_<hash>.json` (within the app data directory)
- **Mod backups**: `backups\` (within the app data directory; retains up to 3 `.zip` backup archives per mod per SPT installation while preserving legacy pathless backups, and is preserved by `clean`)
- **User configuration**: `appsettings.json` (optional; loaded from the working directory)

> **Note on Telemetry**: When a community shared ignore list URL is configured (`IgnoredUpdateOptions__RemoteUrl`) and enabled, CheckModsExtended makes a remote HTTPS GET request to that URL to fetch suppressed updates (`https://` is required for `IgnoredUpdateOptions__RemoteUrl` and `ForgeApiOptions__BaseUrl`; `http://` is permitted only for loopback addresses). You can disable this at any time by setting `IgnoredUpdateOptions__RemoteUrl=""`.

### Supported Mod Formats
- **Server Mods**: SPT mods with `AbstractModMetadata` (including `.dll` files in subdirectories) or `package.json` in `SPT/user/mods` (SPT 4.0) or `SPT_Runtime/user/mods` (SPT 4.1)
- **Client Mods**: BepInEx plugins with `BepInPlugin` attribute in `BepInEx/plugins` (and companion preloader patchers in `BepInEx/patchers`)

## Issues & Feedback

Bug reports, issues, and suggestions are welcome via the GitHub Issue tracker.

Please note that this is primarily a personal fork. While feedback and community input are appreciated, I do not maintain an active community presence and may not respond quickly to pull requests or feature ideas. Feel free to use and modify the code as you see fit. For contribution guidelines and verification workflows, see [CONTRIBUTING.md](CONTRIBUTING.md).

## Security

**Release Integrity**  
All binary releases attached to this repository are verified through automated CI checks:
- **Build Provenance**: Every release includes a GitHub Artifact Attestation that cryptographically signs the binary, verifying it was built directly from this repository's actions.
- **VirusTotal Scanning**: Every release archive is uploaded to VirusTotal and scanned by 70+ antivirus engines. A link to the scan report is appended to the release notes.
- **Checksums**: SHA256 checksums are generated and provided alongside the releases for manual verification.

For general security concerns, please review the [Security Policy](.github/SECURITY.md).

For details regarding static assembly inspection and `AssemblyLoadContext` behavior, please read the [Security Advisory](SECURITY_ADVISORY.md).

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for third-party open-source notices.
