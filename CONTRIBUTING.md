# Contributing to CheckModsExtended

This document outlines prerequisites, verification commands, and coding conventions for contributing to CheckModsExtended.

This is an independently maintained project. Issues and pull requests are reviewed as time permits.

## Prerequisites

- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- CSharpier CLI tool (`dotnet tool install -g csharpier`)
- System archive extraction utilities:
  - Windows: Built-in `tar` (`bsdtar`) on Windows 10/11
  - Linux: `libarchive-tools` (`bsdtar`) or `7zip` (`7z`/`7zz`) for `.7z` and `.rar` archive tests
  - macOS: Built-in `bsdtar`
- Playwright Chromium browser binary for Web Manager E2E tests (installed after the first build via `pwsh tests/CheckModsExtended.Tests/bin/Debug/net10.0/playwright.ps1 install chromium`; set `CHECKMODS_SKIP_PLAYWRIGHT=true` only when explicitly opting out on unsupported hosts)
- Docker (optional) for container packaging and multi-platform build testing (`docker build .` or `docker compose up`)

## Build & Verification

Before opening a pull request, run the following verification commands from the repository root:

```powershell
dotnet build CheckModsExtended.slnx
pwsh tests/CheckModsExtended.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test CheckModsExtended.slnx --no-build
dotnet format analyzers --verify-no-changes CheckModsExtended.slnx
dotnet csharpier check .
```

To format code with CSharpier:
```powershell
dotnet csharpier format .
```

## Cross-Platform & Container Verification

The application compiles to standalone Native AOT binaries across four runtime identifiers: `win-x64`, `linux-x64`, `linux-arm64`, and `osx-arm64`.

To publish a standalone binary locally:
```powershell
dotnet publish src/CheckModsExtended/CheckModsExtended.csproj -c Release -r <RID> -o ./publish/<RID>
```

To build and test the multi-stage Docker container locally:
```bash
docker build -t checkmodsextended:local .
```

## Core Code Conventions

- **Architecture**: Classes are `public sealed` (composition over inheritance). Primary constructors and collection expressions (`[]`) are standard.
- **Error Handling**: Discriminated unions via `OneOf<TSuccess, TError1, ...>` are required for expected failure modes. Control flow must not use exceptions. Catch and convert exceptions to typed error records only at API or I/O boundaries.
- **Testing**: Tests use xUnit with hand-crafted fakes. Mocking frameworks are not used. Test methods use `Snake_case_behavior()` naming.
- **Async & Documentation**: Public async methods accept `CancellationToken cancellationToken = default` (except framework base overrides), and XML documentation on all public types and members (including per-variant `<returns>` descriptions on `OneOf` methods) is compiler-enforced via `<GenerateDocumentationFile>true</GenerateDocumentationFile>`.
- **Code Formatting**: CSharpier is authoritative. Lines are limited to 120 characters and Allman-style braces are required.
