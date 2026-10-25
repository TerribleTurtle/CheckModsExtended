# Contributing to CheckModsExtended

This document outlines prerequisites, verification commands, and coding conventions for contributing to CheckModsExtended.

This is an independently maintained project. Issues and pull requests are reviewed as time permits.

## Prerequisites

- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- CSharpier CLI tool (`dotnet tool install -g csharpier`)

## Build & Verification

Before opening a pull request, run the following verification commands from the repository root:

```powershell
dotnet build CheckModsExtended.slnx
dotnet test CheckModsExtended.slnx --no-build
dotnet format analyzers --verify-no-changes CheckModsExtended.slnx
dotnet csharpier check .
```

To format code with CSharpier:
```powershell
dotnet csharpier format .
```

## Core Code Conventions

- **Architecture**: Classes are `public sealed` (composition over inheritance). Primary constructors and collection expressions (`[]`) are standard.
- **Error Handling**: Discriminated unions via `OneOf<TSuccess, TError1, ...>` are required for expected failure modes. Control flow must not use exceptions. Catch and convert exceptions to typed error records only at API or I/O boundaries.
- **Testing**: Tests use xUnit with hand-crafted fakes. Mocking frameworks are not used. Test methods use `Snake_case_behavior()` naming.
- **Code Formatting**: CSharpier is authoritative. Lines are limited to 120 characters and Allman-style braces are required.
