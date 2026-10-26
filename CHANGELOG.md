# Changelog

All notable changes to this project will be documented in this file.

## [2.0.0] - 2026-10-25

This release incorporates structural changes to the command-line interface, output formatting, dependency injection initialization, and cross-platform compilation capabilities, as well as introducing a Web Manager GUI.

First, thank you to Refringe for the foundational work on the original SPT-Check-Mods. This fork builds upon that project with architectural changes, concurrency support, and static metadata analysis.

### Added
- **Web Manager GUI**: Added an offline-capable, locally hosted split-view web workspace for managing mods.
  - Running the executable without arguments launches the local Web Manager GUI on `http://localhost:37194`, while passing `cli` or any CLI arguments runs the terminal mode.
  - Structured into ES modules (`wwwroot/js/{state,services,components}`) with a locally bundled Alpine.js 3 runtime (`wwwroot/js/vendor/alpine.esm.js`) and system font stacks for zero external CDN or font dependencies.
  - Features a faceted filter bar (`All`, `Updates Ready`, `Blocked`, `Incompatible`, `Needs Confirmation`, `Up to Date`, `Unknown`, `Ignored`; plus `All`/`Server`/`Client`/`Paired` scope toggles), an 8-column mod grid with SemVer diff badges (`MAJOR`, `MINOR`, `PATCH`), and a 4-tab docked side inspector (`Overview`, `Dependencies`, `Updater`, `Backups`).
  - Supports both full Forge API compatibility scans (`RESCAN MODS` / `POST /api/scan`) and offline local disk scans (`LOCAL SCAN` / `GET /api/local`) that reconcile disk additions/removals while preserving cached Forge API statuses for unchanged mods.
  - Streams structured Server-Sent Events (`/api/scan/progress`) with scan phases, item counters, active mod names, and Forge API rate-limit cooldown countdowns across both scanning and mod update planning/installation.
  - Provides dry-run update previews (`POST /api/updates/plan`) and single or batch mod update installation (`POST /api/updates/install`) with component filtering (`all`, `server`, `client`), target cleanup preview, and `.new` configuration diff notices.
  - Supports on-demand manual backup creation (`POST /api/backups/create`) per mod, for selected batches, or across all installed mods, alongside backup listing (`GET /api/backups`) and rollback support (`POST /api/backups/restore`).
  - Includes runtime SPT root path switching (`POST /api/system/path`), a diagnostic bundle confirmation modal supporting both custom disk destination paths (`POST /api/system/diag`) and direct browser `.zip` downloads (`GET /api/system/diag/download`), cache reset (`POST /api/system/clean`), source-filtered ignore list management (`All`, `User`, `Community`), and multi-format exports (Discord support Markdown summary, Markdown table, JSON, and plain mod list).
- **Mod Match Confirmation**: Interactive CLI prompt and Web Manager `CONFIRM?` modal (`POST /api/confirm`) for confirming or rejecting fuzzy Forge API mod matches, stored in `confirmed-matches.json`, with immediate version compatibility and dependency enrichment in the Web GUI.
- **Misplaced Mod Warning Banner**: Displays a collapsible warning banner in the Web GUI when misplaced mod files or folders are detected during a scan.
- **Cache-then-Network Loading**: Added a persistent disk cache (`scan_cache.json`) that stores scan results locally. The Web GUI and CLI load cached data on startup and trigger a fresh scan in the background.
- **End-of-Run Routing**: The CLI prompts after a scan finishes, allowing the user to launch the Web GUI or trigger a rescan without closing the application.
- **Strict Error Handling**: Enforced strict API response destructuring (`OneOf`) and a centralized Minimal API endpoint filter across the Web Endpoints, Forge API client, and GitHub Release client so exceptions are not swallowed silently and user cancellations rethrow cleanly.
- **Web API Security Guards**: Added loopback `Host`/`Origin` validation middleware in `WebManagerHost`, target validation on `POST /api/system/open`, and payload size and path traversal checks on `POST /api/settings`.
- **Settings Modal**: Added a dedicated settings modal to the Web GUI, allowing users to configure application settings persisted in `appsettings.user.json`.
- **Atomic IO Operations**: The settings persistence layer uses atomic file swaps to prevent file corruption if the application exits during a write.
- **Code Standards**: Enforced `public sealed` composition, explicit typing, XML documentation, and strict exception filtering per `.editorconfig`.
- **CLI Framework Integration**: The command-line interface is handled by `Spectre.Console.Cli`, supporting explicit subcommands and options:
  - `update`: Downloads, extracts, verifies, and installs mod updates (`--all`, `--mod`, `--type`, `--dry-run`, `--keep-extra-files`, `--no-backup`) while preserving existing user configuration files (writing incoming changed default configs as `.new`) and creating automatic rollback backups.
  - `rollback`: Lists (`-l|--list`), creates manual backup snapshots without rolling back (`-c|--create [<MOD>]`), or restores (`-m|--mod`, `--file <PATH>`) mod backup archives (retaining up to 3 backups per mod in `<AppData>/backups`).
  - `list`: Lists locally installed mods without initiating external network requests to check for updates.
  - `ignore list | add | remove`: Views or modifies the ignored updates list (`--source` filter and sorting).
  - `clean`: Clears the local application data directory (configuration overrides, ignored updates, confirmed matches, scan cache, and logs).
  - `diag`: Zips and exports application log files for troubleshooting, with optional custom output path (`-o|--output <PATH>`).
  - `license`: Displays the application license in the terminal.
  - `--fail-on <incompatible|outdated>` and `-t|--type <all|server|client>`: Supports component filtering and distinct exit codes (`1` for invalid path, `4` for incompatible mods, `5` for outdated mods) for automated scripts.
  - `-y` or `--no-prompt`: Executes in headless mode, skipping interactive prompts and utilizing default selections.
  - `-v` or `--verbose`: Configures the internal logger to output verbose information to the log file.
- **Machine-Readable Export Formats**: The `-f` or `--format` flag supports structured data outputs (`table` default, `json`, or `csv`) across the default update check, `update`, `rollback`, `list`, and `ignore list` commands, bypassing standard console rendering and footer output for CI/CD pipelines and programmatic parsing.
- **Cross-Platform Native AOT Compilation**: The application is published using Native AOT (Ahead-of-Time) compilation. Standalone executables are provided for `win-x64`, `linux-x64`, `linux-arm64`, and `osx-arm64`, running independently of a system-level .NET runtime installation.
- **Package-Only Server Mod Parsing**: Support is included for parsing server mods that do not contain compiled `.dll` files. The scanner extracts metadata directly from `package.json` payloads on both Linux and Windows environments.
- **Linux & Steam Deck Support**: Releases provide pre-compiled Linux binaries for running natively on Linux servers, WSL, and the Steam Deck.
- **Verifiable & Scanned Releases**: All releases are scanned by over 70 antivirus engines via VirusTotal and cryptographically signed using GitHub Artifact Attestations (Build Provenance).
- **Custom Icon**: Added an SVG/ICO icon for the executable (a dark tactical shield with a green checkmark).

### Changed
- **Web UI Detail Pane**: Updated the mod detail slider (right-side pane) styling, alert boxes, and dependency cards.
- **Web UI Styling & Accessibility**: Refactored the Web GUI with a responsive layout, standardized CSS styling, toast notifications for background actions, and ARIA attributes for screen reader accessibility.
- **Default Execution Mode**: Executing the binary without arguments launches the Web Manager GUI (`http://localhost:37194`), while passing `cli` or any CLI arguments runs the terminal interface.
- **Static Mod Scanning**: Mod files are analyzed statically via `Mono.Cecil` rather than dynamically loaded into memory, avoiding DLL execution during metadata extraction.
- **Concurrent Update Checks & Rate Limiting**: Network requests utilize a token bucket rate limiter in combination with parallel execution loops, pacing concurrent outbound requests to the Forge API when checking large mod lists.
- **.NET 10 & Native DI**: Updated the target framework to `net10.0` (C# 14), replaced `SPTarkov.DI` assembly attribute scanning with explicit `IServiceCollection` registrations, and enabled Native AOT and trim analysis checks.
- **Recursive Server Mod DLL Discovery**: Updated server mod scanning to search subdirectories inside `user/mods/<Mod>` for assemblies implementing `AbstractModMetadata` before falling back to `package.json`.
- **Pipeline Architecture & Repository Layout**: Restructured the core workflow into discrete, testable pipeline steps and organized the solution into standard `src/` and `tests/` directories.

### Fixed
- **Headless Confirmation Guard**: Skips interactive terminal confirmation prompts in Web GUI and `--no-prompt` modes.
- **Split & Nested SPT Path Detection**: Resolves parent `BepInEx` directories and avoids false-positive `EscapeFromTarkov.exe` matches when locating the SPT server executable.
- **Web UI Cache Invalidation**: Fixed an issue where clicking the "Scan Local Mods" button in the Web UI would refresh using stale data. The backend memory cache is now cleared when a manual scan is triggered.
- **False Positive Drift Detection**: Fixed an issue where the Web GUI's "Drift Detection" would show false positives. The local scan now reconciles matched mod APIs so the hash properties (`LocalName` and `LocalVersion`) are symmetrically verified between cache and local disk.
- **UI Sorting**: Set the default UI sort to place "Status" (needs updating) on top, with a fallback to alphabetical name sort.
- **Cache Scoping**: Scoped the mod cache strictly to the specific SPT installation path it was scanned from, preventing prompts to load results from a different SPT installation.
- **Immediate Exit**: Removed the redundant "Press any key to exit..." prompt after selecting "Close CheckModsExtended" at the end of a CLI run or when executing one-shot CLI subcommands (`list`, `clean`, `diag`, `license`, `ignore`).
- **Metadata & Licensing**: Added `TerribleTurtle` alongside `Refringe` to the assembly metadata and copyright headers, restored the MIT copyright header in `alpine.esm.js`, added `THIRD-PARTY-NOTICES.md` and `CONTRIBUTING.md`, and bundled `LICENSE` and `THIRD-PARTY-NOTICES.md` in published release `.zip` archives.
- **Self-Update Configuration & Copy**: Removed unused `UpdateCheckOptions` (`ForgeModId = 2471`) configuration and updated unrecognized build self-update notices to reference GitHub Releases.
- **Configuration Safety Adjustments**: Modified `appsettings.example.json` to remove empty string fallbacks for file paths. Relative and rooted paths are resolved through the dependency injection container, preventing logs or data files from being written to unintended working directories.
- **Deterministic Stream Disposal**: Wrapped `Mono.Cecil` module streams in explicit `using` declarations in `BinaryParser` so scanned DLL file handles are closed immediately after inspection, and added null-conditional assembly guards for `.netmodule` files.
- **Dependency & Local Version Normalization**: Standardized 1-part (`1`), 2-part (`1.0`), 4-part (`1.0.4.0`), and `v`-prefixed version normalization across `SemVer.NormalizeForApiQuery`, `SemVer.ParseOrDefault`, `CompatibilityValidationService`, and `ModInstallerService` so non-strict local version strings resolve installed dependencies, SPT compatibility checks, and enrichment queries consistently.
- **Single-Pass Client Plugin Caching & Parallel Misplaced-Mod Detection**: Populated `IPluginScanCache` during misplaced-mod detection (including loose client plugins in `BepInEx/plugins`), parallelized misplaced-mod DLL inspection via `Parallel.ForEachAsync`, and reused cached plugin metadata during client mod consolidation.
- **Duplicate & Unmatched Mod Resilience**: Replaced single-key dictionary indexing with index-list grouping and index-aligned mapping across `ModEnrichmentService`, `ModDependencyService`, `ModResolutionService`, and `EnrichModsWithVersionDataStep` so duplicate mod installations or empty GUIDs do not raise `ArgumentException`, and keyed Web GUI row selection by `localGuid || String(id)`.
- **Split SPT 4.0 & 4.1 (`SPT_Runtime`) Backup Restore & Plugin Migration Handling**: Validated archive staging and backup restore paths against both `<SptPath>` (`SPT` or `SPT_Runtime`) and parent `<ClientRoot>/BepInEx` directories for split SPT 4.0 and 4.1 installations, normalized `\` and `/` path separators on relative mod component paths across Windows, Linux, and macOS, backed up full server mod directories for C# `.dll` mods, unwrapped single-folder archives containing root documentation files, cleared `IPluginScanCache` before post-install verification, and cleaned or restored `BepInEx/patchers/<Subfolder>` directories and migrated loose-to-subfolder client plugin files during update and rollback operations.
- **CLI Exit Codes, Redirection & Metadata Extraction**: Returned exit code `1` (`InvalidPath`) when SPT version/executable validation fails, included `IsLocalSptIncompatible` in `--fail-on incompatible` exit code `4` checks, detected `Console.IsOutputRedirected` for headless piping, supported `--source community` in `ignore list`, and added base-type traversal and 3-int `Version` constructor parsing in `BinaryParser`.
- **Path & Settings Persistence Hardening**: Rejected UNC network paths in `SecurityHelper.GetSafePath`, validated `LoggingOptions.LogFilePath` in `SettingsService`, guarded against non-object JSON roots in `UpdateIgnoredUpdateOptionsAsync`, and cleaned up temporary `.tmp` files in `finally` blocks.
- **Native AOT Command & Decorator Registration**: Replaced reflection-based `ActivatorUtilities.CreateInstance` calls with explicit constructor instantiation and registered `Spectre.Console.Cli` commands and settings with `[DynamicallyAccessedMembers]` and `[DynamicDependency]` annotations for Native AOT builds.
- **Warm-Cache & Post-Mutation State Synchronization**: Hydrated `IPendingScanState` from `scan_cache.json` on `GET /api/cache` so update planning, installation, and backup creation work immediately on warm startup without requiring a full rescan, and synchronized `IPendingScanState` in place after update installation, backup rollback, and ignore mutations.
- **Subprocess Extraction & Mid-Install Cancellation Rollback**: Drained `tar` standard output and error streams concurrently in `ModInstallerService.ExtractTarSafelyAsync` with process tree termination on cancellation, included BepInEx `.cfg` files in pre-update backups via `ModBackupService.CollectModRelativePaths`, and automatically restored pre-update backups if an installation is canceled after disk mutation begins.
- **Pre-Release SPT SemVer Matching & Paired Fallback Links**: Added base `Major.Minor.Patch` fallback evaluation in `CompatibilityValidationService.SatisfiesRange` when the installed SPT version carries a pre-release label (e.g., `4.0.0-rc1`), preserved fallback GitHub repository URLs for paired mods in `ScanAndReconcileModsStep`, guarded against null or empty dependency GUIDs in `DependencyGraphBuilder`, and cleared rate-limit UI banners upon cooldown expiry in `ForgeRateLimitGate`.
