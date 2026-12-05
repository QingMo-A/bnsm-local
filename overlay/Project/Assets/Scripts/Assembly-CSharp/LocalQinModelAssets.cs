using System;
using UnityEngine;

/// <summary>Client-only visual refinement of the original Qin minimi.</summary>
public static class LocalQinModelAssets
{
    public const string OriginalPath = "prefabs/minimi/3DCH2101";
    public const string ResourcePath = "LocalModels/QinYijue/3DCH2101";

    internal static UnityEngine.Object Load(string path, Type type)
    {
        if (!string.Equals(path.Replace('\\', '/').Trim('/'), OriginalPath, StringComparison.OrdinalIgnoreCase)) return null;
        var model = Resources.Load<GameObject>(ResourcePath);
        if (!model) return null;
        if (type == typeof(UnityEngine.Object) || type == typeof(GameObject)) return model;
        return typeof(Component).IsAssignableFrom(type) ? model.GetComponent(type) : null;
    }
}
