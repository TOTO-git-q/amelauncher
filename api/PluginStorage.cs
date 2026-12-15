using System.Collections.Generic;

namespace Ame.Api
{
    /// <summary>Declared resource mounts, read-only. Keys are the exact relative paths in the plugin manifest.</summary>
    public interface IMountedResources
    {
        // Returns the resolved, declared path even if it does not exist; null for undeclared paths.
        string MountedPath(string declaredPath);
    }

    /// <summary>Optional support for importing a plugin's existing preferences without overwriting user choices.</summary>
    public interface IPluginSettings
    {
        bool HasExplicitValue(string key);
        bool TrySet(IReadOnlyDictionary<string, string> updates);
    }
}
