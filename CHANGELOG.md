# Changelog

All notable changes to this project will be documented in this file.

## [2.0.0] - 2026-07-16

This release incorporates structural changes to the command-line interface, output formatting, dependency injection initialization, and cross-platform compilation capabilities, as well as introducing a full Web Manager GUI.

First, a sincere thank you to Refringe for the foundational work on the original SPT-Check-Mods. This fork builds directly upon that project, expanding it with new architectural changes, performance improvements, and security features.

### Added
- **Web Manager GUI**: Added a browser-based Graphical User Interface for managing mods.
  - Running the executable without arguments launches the local Web Manager GUI on `http://localhost:37194`, while passing `cli` (or using `run-cli.bat`) or any CLI arguments runs the terminal mode.
  - Features a Tarkov-themed interface built with HTML/CSS/JS.
  - Safely served over a dynamically bound local Kestrel web server.
  - Allows ignoring updates with a single click.
  - Includes integrated links to download mod ZIP files and view mod pages directly.
- **Mod Match Confirmation**: Interactive CLI prompt and Web Manager `CONFIRM?` modal (`POST /api/confirm`) for confirming or rejecting fuzzy Forge API mod matches, stored in `confirmed-matches.json`.
- **Instant Cache-then-Network Loading**: Added a persistent disk cache that stores scan results locally. The Web GUI and CLI load cached data on startup and trigger a fresh scan in the background.
- **End-of-Run Routing**: The CLI now prompts after a scan finishes, allowing the user to launch the Web GUI or trigger a rescan without closing the application.
- **Strict Error Handling**: Enforced strict API response destructuring and specific exception filters across the new Web Endpoints and GitHub Release client to prevent exceptions from being swallowed silently.
- **Settings Modal**: Added a dedicated settings modal to the Web GUI, allowing users to configure application settings.
- **Robust IO Operations**: The settings persistence layer was rewritten to use atomic file swaps, preventing file corruption if the application exits unexpectedly during a write.
- **Code Standards**: Enforced `public sealed` composition, explicit typing, and strict exception filtering per the `.editorconfig` standards.
- **CLI Framework Integration**: The command-line interface is now handled by `Spectre.Console.Cli`. This allows execution via explicit commands rather than relying solely on the default behavior.
  - `check-mods list`: Lists locally installed mods without initiating external network requests to check for updates.
  - `check-mods ignore`: Provides an interactive prompt to manage the ignored updates list.
  - `-y` or `--no-prompt`: Executes in headless mode, skipping interactive prompts and utilizing default selections.
  - `-v` or `--verbose`: Configures the internal logger to output debug-level information to the log file.
- **Machine-Readable Export Formats**: The `-f` or `--format` flag has been introduced to support structured data outputs. Output can be formatted as `table` (default), `json`, or `csv`. These formats bypass standard console rendering to support headless CI/CD pipeline integration and programmatic parsing.
- **Cross-Platform Native AOT Compilation**: The application is published using Native AOT (Ahead-of-Time) compilation. Standalone executables are now provided for `win-x64`, `linux-x64`, `osx-x64`, `linux-arm64`, and `osx-arm64`. The binaries run independently of a system-level .NET runtime installation.
- **Package-Only Server Mod Parsing**: Support is included for parsing server mods that do not contain compiled `.dll` files. The scanner extracts metadata directly from `package.json` payloads on both Linux and Windows environments.
- **Linux & Steam Deck Support**: Releases continue to provide a pre-compiled Linux binary for running natively on Linux servers, WSL, and the Steam Deck.
- **Verifiable & Scanned Releases**: All releases are now automatically scanned by over 70 antivirus engines via VirusTotal and cryptographically signed using GitHub Artifact Attestations (Build Provenance). You can view the scan reports directly at the bottom of these release notes.
- **Custom Icon**: Added an SVG/ICO icon for the executable (a dark tactical shield with a green checkmark).

### Changed
- **Web UI Detail Pane**: Redesigned the mod detail slider (right-side pane) with updated styling, alert boxes, and dependency cards.
- **Web UI Styling & Accessibility**: Refactored the Web GUI using responsive layout. Standardized CSS styling, added toast notifications for background actions, and improved screen reader accessibility.
- **Default Execution Mode**: Running the executable without arguments launches the local Web Manager GUI on `http://localhost:37194`, while passing `cli` (or using `run-cli.bat`) or any CLI arguments runs the terminal mode.
- **Automated Rate Limiting and Concurrency**: Network requests utilize a token bucket rate limiter in combination with parallel execution loops. This controls the volume of concurrent outbound requests to the Forge API when parsing large local mod directories.
- **Static Mod Scanning**: Mod files are analyzed statically rather than dynamically loaded into memory, avoiding DLL execution during metadata extraction.
- **Parallel Update Checks**: The update checker fetches mod updates concurrently, reducing the total time required to process large mod lists.
- **API Rate Limiting**: Added automated rate-limiting to pace Forge API requests when checking large mod lists.
- **Pipeline Architecture**: The core codebase has been restructured into discrete, testable workflow steps to make it easier to maintain and extend.

### Fixed
- **Headless Confirmation Guard**: Skips interactive terminal confirmation prompts in Web GUI and `--no-prompt` modes.
- **Split & Nested SPT Path Detection**: Resolves parent `BepInEx` directories and avoids false-positive `EscapeFromTarkov.exe` matches when locating the SPT server executable.
- **Web UI Cache Invalidation**: Fixed an issue where clicking the "Scan Local Mods" button in the Web UI would refresh using stale data. The backend memory cache is now cleared when a manual scan is triggered.
- **False Positive Drift Detection**: Fixed an issue where the Web GUI's "Drift Detection" would show false positives. The local scan now reconciles matched mod APIs so the hash properties (LocalName and LocalVersion) are symmetrically verified between cache and local disk.
- **UI Sorting**: Ensured the default UI sort places "Status" (needs updating) on top, with a fallback to alphabetical name sort.
- **Cache Scoping**: Fixed an issue where the global mod cache would prompt to load results from a different SPT installation when running the CLI. The cache is now strictly bound to the specific SPT installation path it was scanned from.
- **Immediate Exit**: Fixed an issue where selecting "Close Check Mods" at the end of a CLI run would prompt "Press any key to exit..." before closing.
- **Metadata & Licensing**: Added `TerribleTurtle` alongside `Refringe` to the assembly metadata and copyright headers to correctly attribute the fork.
- **Configuration Safety Adjustments**: The `appsettings.example.json` file has been modified to remove empty string fallbacks for file paths. Relative and rooted paths are resolved through the dependency injection container, preventing logs or data files from being written to unintended working directories.
