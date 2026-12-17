namespace AutomaticChiselling;

/// <summary>
/// The materials a model came with: the blocks a copy from the world really had, or the ones of an
/// imported schematic. Kept apart from the working mapping (inside the model file, see
/// <see cref="ModelMaterials"/>), so the model's own palette can be brought back after experiments with
/// automatic palettes.
/// </summary>
public static class OriginalMaterials
{
    public static bool Has(string modelName)
    {
        MaterialMapping m = ModelMaterials.GetOriginal(modelName);
        return m != null && !m.IsEmpty;
    }

    /// <summary>A copy of the model's original materials, or null.</summary>
    public static MaterialMapping Get(string modelName)
    {
        MaterialMapping m = ModelMaterials.GetOriginal(modelName);
        return (m == null || m.IsEmpty) ? null : m.Clone();
    }

    /// <summary>Stores them and writes them into the model's file (once the file exists).</summary>
    public static void Set(string modelName, MaterialMapping mapping)
    {
        if (string.IsNullOrEmpty(modelName) || mapping == null || mapping.IsEmpty)
        {
            return;
        }
        ModelMaterials.SetOriginal(modelName, mapping.Clone());
        ModelMaterials.FlushAll();
    }

    /// <summary>The model is deleted: everything about its materials is forgotten.</summary>
    public static void Remove(string modelName)
    {
        ModelMaterials.Forget(modelName);
    }

    public static void Rename(string oldName, string newName)
    {
        ModelMaterials.Rename(oldName, newName);
    }
}
