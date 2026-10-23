# Security Advisory: Static Metadata Analysis vs. AssemblyLoadContext

## Overview
When scanning third-party server mods for metadata, loading untrusted `.dll` assemblies into the active runtime process can allow arbitrary code execution if a mod assembly contains a module initializer or constructor side effects.

## Background
Dynamic assembly inspection using `AssemblyLoadContext` alongside `Activator.CreateInstance` loads the target `.dll` into the application domain and instantiates its metadata class to read properties:

```csharp
// Dynamic loading pattern: loads and instantiates the assembly in-process
var context = new CustomAssemblyLoadContext();
var assembly = context.LoadFromAssemblyPath(dllPath);
var instance = Activator.CreateInstance(type);
```

Because `Activator.CreateInstance` executes the type's constructor (and any module initializers in the assembly), code inside the scanned `.dll` runs during the metadata check.

## Static Analysis Implementation
To read mod metadata without executing code from scanned `.dll` files, `CheckModsExtended` uses **static IL (Intermediate Language) bytecode inspection** via `Mono.Cecil` (`BinaryParser.cs`).

`Mono.Cecil` parses the `.dll` as a raw byte stream and inspects custom attributes and constructor IL instructions statically without loading the assembly into the .NET runtime:

```csharp
// Static inspection pattern: reads IL instructions without executing the assembly
using var stream = fileSystem.Open(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
using var module = ModuleDefinition.ReadModule(stream);

foreach (var instruction in constructor.Body.Instructions)
{
    // Extract metadata strings statically from IL instructions
}
```

## Recommendation for Mod Scanners
Tools that inspect third-party `.dll` mods should prefer static metadata readers such as `Mono.Cecil` or `System.Reflection.MetadataLoadContext` rather than `AssemblyLoadContext` and `Activator.CreateInstance` so that scanning a directory of mods never executes code inside those assemblies.
