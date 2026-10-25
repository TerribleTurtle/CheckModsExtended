using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Mono.Cecil;

namespace CheckModsExtended.Services;

/// <summary>
/// Implementation of <see cref="IBinaryParser"/>.
/// </summary>
[UnconditionalSuppressMessage(
    "Trimming",
    "IL2026",
    Justification = "We are inspecting dynamically loaded mod assemblies, not application code."
)]
[UnconditionalSuppressMessage(
    "Trimming",
    "IL2072",
    Justification = "We are inspecting dynamically loaded mod assemblies, not application code."
)]
[UnconditionalSuppressMessage(
    "Trimming",
    "IL2075",
    Justification = "We are inspecting dynamically loaded mod assemblies, not application code."
)]
public sealed class BinaryParser(IFileSystem fileSystem) : IBinaryParser
{
    /// <inheritdoc />
    public BepInPluginAttribute? ExtractBepInPlugin(string dllPath)
    {
        using var stream = fileSystem.Open(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var module = ModuleDefinition.ReadModule(stream);

        foreach (var type in module.Types)
        {
            var plugin = ExtractBepInPluginAttribute(type);
            if (plugin is not null)
            {
                return plugin;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public (BepInPluginAttribute? Plugin, string? AssemblyName, HashSet<string>? ReferencedNames) ReadPluginDllInfo(
        string dllPath
    )
    {
        using var stream = fileSystem.Open(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var module = ModuleDefinition.ReadModule(stream);

        BepInPluginAttribute? plugin = null;
        foreach (var type in module.Types)
        {
            plugin = ExtractBepInPluginAttribute(type);
            if (plugin is not null)
            {
                break;
            }
        }

        var referencedNames = module.AssemblyReferences.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var assemblyName = module.Assembly?.Name?.Name ?? Path.GetFileNameWithoutExtension(dllPath);

        return (plugin, assemblyName, referencedNames);
    }

    private static BepInPluginAttribute? ExtractBepInPluginAttribute(TypeDefinition type)
    {
        if (!type.HasCustomAttributes)
        {
            return null;
        }

        var attr = type.CustomAttributes.FirstOrDefault(a =>
            a.AttributeType.Name == "BepInPlugin"
            || a.AttributeType.Name == "BepInPluginAttribute"
            || a.AttributeType.FullName.Contains("BepInPlugin")
        );

        if (attr is null || !attr.HasConstructorArguments || attr.ConstructorArguments.Count < 3)
        {
            return null;
        }

        var guid = attr.ConstructorArguments[0].Value?.ToString() ?? "";
        var name = attr.ConstructorArguments[1].Value?.ToString() ?? "";
        var version = attr.ConstructorArguments[2].Value?.ToString() ?? "";

        if (string.IsNullOrWhiteSpace(guid) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        return new BepInPluginAttribute(guid, name, version);
    }

    /// <inheritdoc />
    public ServerModBinaryInfo? ExtractServerModMetadata(string dllPath)
    {
        using var stream = fileSystem.Open(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var module = ModuleDefinition.ReadModule(stream);

        var metadataType = module.Types.FirstOrDefault(t => !t.IsAbstract && InheritsFrom(t, "AbstractModMetadata"));

        if (metadataType is null)
        {
            return null;
        }

        var modGuid = GetStringProperty(metadataType, "ModGuid");
        var name = GetStringProperty(metadataType, "Name");
        var author = GetStringProperty(metadataType, "Author");
        var modVersion = GetStringProperty(metadataType, "Version") ?? GetSemanticVersionProperty(metadataType);
        var sptVersion = GetStringProperty(metadataType, "SptVersion");
        var modUrl = GetStringProperty(metadataType, "Url");

        var version = modVersion ?? GetAssemblyVersion(module);

        return new ServerModBinaryInfo(modGuid, name, author, version, sptVersion, modUrl);
    }

    private static bool InheritsFrom(TypeDefinition type, string baseTypeName)
    {
        var current = type.BaseType;
        while (current is not null)
        {
            if (current.Name == baseTypeName)
            {
                return true;
            }

            try
            {
                var resolved = current.Resolve();
                current = resolved?.BaseType;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                break;
            }
        }

        return false;
    }

    private static string? GetSemanticVersionProperty(TypeDefinition type)
    {
        var current = type;
        while (current is not null)
        {
            var getter = current.Methods.FirstOrDefault(m => m.Name == "get_Version");
            if (getter?.HasBody == true)
            {
                var v = ExtractVersionFromInstructions(getter.Body.Instructions);
                if (v is not null)
                {
                    return v;
                }
            }

            foreach (var ctor in current.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.HasBody))
            {
                var v = ExtractVersionFromInstructions(ctor.Body.Instructions);
                if (v is not null)
                {
                    return v;
                }
            }

            try
            {
                current = current.BaseType?.Resolve();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                break;
            }
        }

        return null;
    }

    private static string? ExtractVersionFromInstructions(
        Mono.Collections.Generic.Collection<Mono.Cecil.Cil.Instruction> instructions
    )
    {
        for (int i = 0; i < instructions.Count; i++)
        {
            var instruction = instructions[i];
            if (
                instruction.OpCode.Code == Mono.Cecil.Cil.Code.Newobj
                && instruction.Operand is MethodReference methodRef
                && methodRef.DeclaringType.Name == "Version"
                && methodRef.Name == ".ctor"
                && methodRef.Parameters.Count == 3
            )
            {
                if (i >= 3)
                {
                    var major = GetLdcI4Value(instructions[i - 3]);
                    var minor = GetLdcI4Value(instructions[i - 2]);
                    var patch = GetLdcI4Value(instructions[i - 1]);

                    if (major.HasValue && minor.HasValue && patch.HasValue)
                    {
                        return $"{major.Value}.{minor.Value}.{patch.Value}";
                    }
                }
            }
        }

        return null;
    }

    private static int? GetLdcI4Value(Mono.Cecil.Cil.Instruction instruction)
    {
        return instruction.OpCode.Code switch
        {
            Mono.Cecil.Cil.Code.Ldc_I4_0 => 0,
            Mono.Cecil.Cil.Code.Ldc_I4_1 => 1,
            Mono.Cecil.Cil.Code.Ldc_I4_2 => 2,
            Mono.Cecil.Cil.Code.Ldc_I4_3 => 3,
            Mono.Cecil.Cil.Code.Ldc_I4_4 => 4,
            Mono.Cecil.Cil.Code.Ldc_I4_5 => 5,
            Mono.Cecil.Cil.Code.Ldc_I4_6 => 6,
            Mono.Cecil.Cil.Code.Ldc_I4_7 => 7,
            Mono.Cecil.Cil.Code.Ldc_I4_8 => 8,
            Mono.Cecil.Cil.Code.Ldc_I4_M1 => -1,
            Mono.Cecil.Cil.Code.Ldc_I4_S => Convert.ToInt32(instruction.Operand),
            Mono.Cecil.Cil.Code.Ldc_I4 => Convert.ToInt32(instruction.Operand),
            _ => null,
        };
    }

    private static string? GetStringProperty(TypeDefinition type, string propertyName)
    {
        var getter = type.Methods.FirstOrDefault(m => m.Name == $"get_{propertyName}");
        if (getter?.HasBody == true)
        {
            foreach (var instruction in getter.Body.Instructions)
            {
                if (instruction.OpCode.Code == Mono.Cecil.Cil.Code.Ldstr)
                {
                    return instruction.Operand as string;
                }
            }
        }

        foreach (var ctor in type.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.HasBody))
        {
            string? lastString = null;
            foreach (var instruction in ctor.Body.Instructions)
            {
                if (instruction.OpCode.Code == Mono.Cecil.Cil.Code.Ldstr)
                {
                    lastString = instruction.Operand as string;
                }
                else if (instruction.OpCode.Code == Mono.Cecil.Cil.Code.Stfld)
                {
                    if (
                        instruction.Operand is Mono.Cecil.FieldReference fieldRef
                        && fieldRef.Name.Contains($"<{propertyName}>")
                    )
                    {
                        if (lastString != null)
                        {
                            return lastString;
                        }
                    }

                    // Reset the tracked string after ANY field assignment so it doesn't leak
                    // into properties that are dynamically initialized (e.g. via reflection).
                    lastString = null;
                }
            }
        }

        return null;
    }

    private static string GetAssemblyVersion(ModuleDefinition module)
    {
        var infoVersionAttr = module.Assembly?.CustomAttributes.FirstOrDefault(a =>
            a.AttributeType.Name == "AssemblyInformationalVersionAttribute"
        );
        if (infoVersionAttr is not null && infoVersionAttr.HasConstructorArguments)
        {
            var fullVersion = infoVersionAttr.ConstructorArguments[0].Value?.ToString();
            if (!string.IsNullOrEmpty(fullVersion))
            {
                var plusIndex = fullVersion.IndexOf('+');
                if (plusIndex > 0)
                {
                    return fullVersion[..plusIndex];
                }
                return fullVersion;
            }
        }

        var version = module.Assembly?.Name?.Version;
        if (version is null)
        {
            return "0.0.0";
        }

        return version.Build >= 0
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : (module.Assembly?.Name?.Version?.ToString() ?? "0.0.0");
    }
}
