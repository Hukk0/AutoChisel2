using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace AutomaticChiselling;

/// <summary>What happens to one material (block code) of a model.</summary>
public class MaterialRule
{
    /// <summary>Off: voxels of this material are neither placed nor chiselled (left as they are).</summary>
    public bool Disabled { get; set; }

    /// <summary>Another block code used instead of this material (null = keep).</summary>
    public string ReplaceWith { get; set; }

    [JsonIgnore]
    public bool IsDefault => !Disabled && string.IsNullOrEmpty(ReplaceWith);
}

/// <summary>
/// Material rules of one model, by block code: replace a material with another one, or switch it off.
/// Unlike the colour → block mapping this works on materials, so "granite → andesite" changes every
/// colour that uses granite at once, and a model imported from a schematic keeps its exact blocks.
/// </summary>
public class MaterialRuleSet
{
    public Dictionary<string, MaterialRule> ByCode { get; set; } = new Dictionary<string, MaterialRule>(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsEmpty
    {
        get
        {
            foreach (MaterialRule r in ByCode.Values)
            {
                if (r != null && !r.IsDefault)
                {
                    return false;
                }
            }
            return true;
        }
    }

    public MaterialRule Get(string code)
    {
        if (string.IsNullOrEmpty(code) || !ByCode.TryGetValue(code, out MaterialRule r))
        {
            return null;
        }
        return r;
    }

    public MaterialRule GetOrAdd(string code)
    {
        if (!ByCode.TryGetValue(code, out MaterialRule r) || r == null)
        {
            r = new MaterialRule();
            ByCode[code] = r;
        }
        return r;
    }

    public bool IsDisabled(string code)
    {
        return Get(code)?.Disabled ?? false;
    }

    /// <summary>The code that is really used for a material (after replacement).</summary>
    public string Resolve(string code)
    {
        string r = Get(code)?.ReplaceWith;
        return string.IsNullOrEmpty(r) ? code : r;
    }

    /// <summary>Palette indices whose material is switched off.</summary>
    public HashSet<byte> ExcludedIndices(MaterialMapping mapping)
    {
        HashSet<byte> set = new HashSet<byte>();
        if (mapping?.Assignments == null)
        {
            return set;
        }
        foreach (KeyValuePair<byte, string> kv in mapping.Assignments)
        {
            if (IsDisabled(kv.Value))
            {
                set.Add(kv.Key);
            }
        }
        return set;
    }

    /// <summary>Mapping with replacements applied and switched-off materials removed.</summary>
    public MaterialMapping Apply(MaterialMapping mapping)
    {
        if (mapping == null)
        {
            return null;
        }
        MaterialMapping result = new MaterialMapping
        {
            CaptureFacing = mapping.CaptureFacing
        };
        foreach (KeyValuePair<byte, string> kv in mapping.Assignments)
        {
            if (string.IsNullOrEmpty(kv.Value) || IsDisabled(kv.Value))
            {
                continue;
            }
            result.Assignments[kv.Key] = Resolve(kv.Value);
        }
        return result;
    }

    public MaterialRuleSet Clone()
    {
        MaterialRuleSet c = new MaterialRuleSet();
        foreach (KeyValuePair<string, MaterialRule> kv in ByCode)
        {
            if (kv.Value != null && !kv.Value.IsDefault)
            {
                c.ByCode[kv.Key] = new MaterialRule
                {
                    Disabled = kv.Value.Disabled,
                    ReplaceWith = kv.Value.ReplaceWith
                };
            }
        }
        return c;
    }
}

/// <summary>Rule sets of all models: kept inside the model files, see <see cref="ModelMaterials"/>.</summary>
public static class MaterialRulesStore
{
    /// <summary>The model's rules (an empty set the caller may fill; call <see cref="Save"/> afterwards).</summary>
    public static MaterialRuleSet For(string modelName)
    {
        return ModelMaterials.RulesFor(modelName);
    }

    /// <summary>The model's rules if it has any, without creating an entry.</summary>
    public static MaterialRuleSet Peek(string modelName)
    {
        return ModelMaterials.GetRules(modelName);
    }

    public static void Rename(string oldName, string newName)
    {
        ModelMaterials.Rename(oldName, newName);
    }

    /// <summary>Writes the rules that changed into their models.</summary>
    public static void Save()
    {
        ModelMaterials.FlushAll();
    }
}
