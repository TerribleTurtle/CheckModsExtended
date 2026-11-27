using System.Collections.Generic;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

public interface IBinaryParser
{
    BepInPluginAttribute? ExtractBepInPlugin(string dllPath);
    (BepInPluginAttribute? Plugin, string? AssemblyName, HashSet<string>? ReferencedNames) ReadPluginDllInfo(
        string dllPath
    );
    ServerModBinaryInfo? ExtractServerModMetadata(string dllPath);
}
