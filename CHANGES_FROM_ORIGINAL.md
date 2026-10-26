# Architectural & Feature Additions

`CheckModsExtended` began as a fork of Refringe's [SPT-Check-Mods](https://github.com/refringe) repository (`v1.2.1`, MIT License). The original repository and SPT Forge listing are no longer publicly hosted. The original application established a foundation for mod management, including API integration, server/client mod reconciliation, dependency analysis, and update detection.

This fork builds upon that foundation by modifying the internal architecture and introducing several features. Below is a factual list of the structural and functional changes introduced in this repository.

## Architecture & Build Pipeline

- **.NET Standardization:** The project targets `.NET 10.0` with `LangVersion 14` in a standard `src/` and `tests/` layout, using explicit `Microsoft.Extensions.DependencyInjection` registrations and source-generated JSON serialization for Native AOT compatibility.
- **Modular Pipeline:** The core scanning and update workflow has been decoupled into discrete pipeline steps and extraction modules (`JsonManifestParser`, `PluginMetadataExtractor`, `ServerModExtractor`).
- **Static Security Analysis:** Dynamic assembly loading via `AssemblyLoadContext` has been replaced with `Mono.Cecil` (`BinaryParser.cs`), traversing derived `AbstractModMetadata` hierarchies and extracting both string-literal and integer `SemanticVersioning.Version` constructors statically without loading or executing mod DLLs in memory.
- **Embedded Web Server:** The application references `Microsoft.AspNetCore.App` as a framework dependency and embeds the `wwwroot` directory into the single-file executable, enabling it to host a local Kestrel web server without separate static asset files on disk.
- **Automated Zipping:** Custom MSBuild `RoslynCodeTaskFactory` tasks compress the published standalone executable into a `.zip` archive during the publish phase.
- **Cross-Platform Native AOT & Docker Packaging:** The application is compiled using Native AOT into standalone executables for `win-x64`, `linux-x64`, `linux-arm64`, and `osx-arm64`, and distributed as multi-arch container images (`linux/amd64`, `linux/arm64`) on GitHub Container Registry (`ghcr.io/terribleturtle/checkmodsextended:latest`).

## Reliability & Error Handling

- **Error Handling Architecture:** Exception-based control flow for API communication and archive installation has been replaced with Discriminated Unions using the `OneOf` library, establishing strictly typed error records (`NotFound`, `ApiError`, `InvalidInput`, `InvalidSptVersion`, `NoCompatibleVersion`, `UnsupportedDownloadHost`, `CorruptArchive`, `AmbiguousArchiveLayout`, `InstallVerificationFailed`, `BackupRestoreError`).
- **Global API Safeguards:** All embedded web endpoints share a centralized Minimal API endpoint filter that rethrows cancellation tokens and maps unexpected pipeline failures (e.g., `IOException` or network timeouts) to structured HTTP 500 JSON payloads, alongside loopback `Host`/`Origin` validation, UNC and directory-traversal validation on settings and log paths, `SemaphoreSlim` scan serialization, and target allowlisting on system-open requests.
- **Network Resilience:** The application utilizes `Microsoft.Extensions.Http.Resilience` ordered outside the token-bucket rate limiter so retry attempts remain rate-limited, paired with a global cooldown gate that honors `Retry-After` and `X-RateLimit-Reset` headers across concurrent workers. It normalizes 1-part, 2-part, 4-part, and `v`-prefixed version numbers and displays warnings upon network disconnection while rethrowing user-requested cancellations.
- **Graceful File Locks:** Diagnostic tools and caching services detect and handle file locks (`UnauthorizedAccessException` or `IOException`) by creating temporary copies or skipping locked files without interrupting the scan.
- **Structured Logging:** Console logging has been replaced with `Serilog` file sinks, directing diagnostic logs to a persistent file rather than the user interface.
- **Fallback Link Extraction:** If Forge API data is unavailable, the application attempts to extract fallback GitHub repository links directly from local mod configuration files.

## Performance & File Management

- **Concurrent Processing:** Sequential mod fetching has been replaced with background concurrent processing (`ModPartitioner.cs`, `UpdateOrchestrationService.cs`) that aligns with Forge API rate limits.
- **Local Caching System:** A file-backed cache (`ScanCacheService.cs`) stores scan results in `scan_cache.json` as well as per-folder cache files under `<AppData>/scan_caches/`, while an in-memory plugin scan cache (`PluginScanCache.cs`) shares parsed BepInEx plugin metadata between misplaced-mod detection and client mod consolidation during a scan.
- **File System Abstraction:** File access is managed through a decoupled `IFileSystem` interface.

## User Interface & Commands

- **Web GUI (Default):** A locally hosted web workspace available at `localhost:37194` (configurable via `gui [SptPath] [--host <IP>] [--port <PORT>] [--no-browser]` or `CHECKMODS_HOST`, `CHECKMODS_PORT`, and `CHECKMODS_NO_BROWSER` environment variables) using a cache-then-network architecture. The frontend is structured into ES modules (`wwwroot/js/{state,services,components}`) with a locally bundled Alpine.js 3 runtime (`wwwroot/js/vendor/alpine.esm.js`) and system font stacks so it operates without external CDN or font requests. It provides:
  - A split-view layout with a faceted filter bar, an 8-column mod grid with `MAJOR`/`MINOR`/`PATCH` SemVer diff badges, and a 4-tab docked side inspector (`Overview`, `Dependencies`, `Updater`, `Backups`).
  - Both full Forge API scanning (`POST /api/scan`) and offline local disk scanning (`GET /api/local`).
  - Structured Server-Sent Events (`/api/scan/progress`) broadcasting scan phase, item progress (`Current`/`Total`), active item name, and Forge API rate-limit cooldown countdowns.
  - REST endpoints for dry-run update planning (`POST /api/updates/plan`), single and batch update installation (`POST /api/updates/install`, including locally incompatible mods that have a compatible SPT release on Forge), on-demand and pre-update backup archive creation, listing, and rollback (`POST /api/backups/create`, `GET /api/backups`, `POST /api/backups/restore`), runtime SPT root path switching (`POST /api/system/path`), native OS folder selection (`POST /api/system/pick-folder`), diagnostic bundle export (`POST /api/system/diag`, `GET /api/system/diag/download`), and cache reset (`POST /api/system/clean`).
  - Source-filtered ignore list management (`All`, `User`, `Community`) and multi-format export tools (Discord support Markdown summary, Markdown table, JSON, and plain mod list).
- **Mod Match Confirmation & Unlinking:** Confirm, reject, or unlink fuzzy Forge API mod matches from the CLI or Web GUI (`POST /api/confirm`, `GET /api/confirmed-matches`, `POST /api/confirm/unlink`), persisted in `confirmed_matches.json`, with immediate version and dependency enrichment, Inspector/Settings unlink controls, and a 6-second `Undo` toast.
- **CLI Commands & Mod Updater:** Built with `Spectre.Console.Cli`, the application switches to CLI mode when passed `cli` or any command-line arguments, supporting `table`, `json`, and `csv` output formats, SPT installation discovery across Windows and standalone Linux/Docker server layouts (`SPTarkov.Server.Core.dll`, `SPT.Server.Linux`, `SPT.Server`), and distinct exit codes (`--fail-on <incompatible|outdated>`, `-t|--type <all|server|client>`):
  - `update`: Downloads, verifies magic bytes (`.zip`, `.7z`, `.rar`), extracts `.zip` archives natively while delegating `.7z` and `.rar` extraction to system `tar` (`bsdtar` on Windows 10/11 and macOS) or `bsdtar` (`libarchive-tools`) / `7z` (`7zip`) on Linux, normalizes archive directory layouts across server (`SPT/user/mods` or SPT 4.1 `SPT_Runtime/user/mods`) and client (`BepInEx/plugins` and `BepInEx/patchers`) roots while unwrapping wrapper folders that contain root documentation files, creates pre-update backups, preserves user configuration files by writing changed upstream defaults to `<filename>.new` with added-key diffs, and re-scans disk to verify installation.
  - `rollback`: Lists (`-l|--list`), creates manual backup snapshots without rolling back (`-c|--create [<MOD>]`), or restores (`-m|--mod`, `--file <PATH>`) mod backup archives (retaining up to 3 backups per mod in `<AppData>/backups`).
  - `list`: View installed mods locally without network requests.
  - `ignore`: Manage the ignore list manually (`list`, `add`, `remove`).
  - `clean`: Clear local caches, confirmed matches, ignored updates, and overrides.
  - `diag`: Zip and export application logs for debugging, with optional custom output path (`-o|--output <PATH>`).
  - `license`: Display the application license in the terminal.
