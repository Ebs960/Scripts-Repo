using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

/// <summary>
/// Puts the icon of a trait, effect, ability or religion into a line of text. A sprite needs no preparation: the first
/// time it is asked for, it is wrapped up so that TextMesh Pro can draw it between the letters in its own colors.
/// </summary>
public static class InlineIcon
{
    private const string Prefix = "inline-icon-";

    private static readonly Dictionary<Sprite, string> Names = new Dictionary<Sprite, string>();
    private static readonly Dictionary<string, TMP_SpriteAsset> Assets = new Dictionary<string, TMP_SpriteAsset>();
    private static bool listening;

    /// <summary>The icon followed by the text. Without an icon it is only the text.</summary>
    public static string Label(Sprite sprite, string text, int percent = 145)
    {
        string icon = Tag(sprite, percent);
        return icon.Length > 0 ? icon + " " + text : text;
    }

    /// <summary>The icon alone, as rich text. Its size is a share of the size of the letters around it.</summary>
    public static string Tag(Sprite sprite, int percent = 145)
    {
        if (sprite == null || sprite.texture == null) return string.Empty;
        if (!Names.TryGetValue(sprite, out string name) || Assets[name] == null)
        {
            name = Prefix + (Assets.Count + 1);
            TMP_SpriteAsset asset = Wrap(sprite, name);
            if (asset == null) return string.Empty;
            Names[sprite] = name;
            Assets[name] = asset;
        }
        if (!listening)
        {
            TMP_Text.OnSpriteAssetRequest += Find;
            listening = true;
        }
        return $"<size={percent}%><sprite=\"{name}\" index=0></size>";
    }

    /// <summary>Abilities by name with their icons, each once.</summary>
    public static List<string> Abilities(BaseUnit unit, bool describe)
    {
        var lines = new List<string>();
        if (unit == null) return lines;
        var seen = new HashSet<string>();
        foreach (IEnumerable<Ability> list in new IEnumerable<Ability>[] { unit.unlockedAbilities, unit.EquipmentGrantedAbilities })
        {
            if (list == null) continue;
            foreach (Ability ability in list)
            {
                if (ability == null || string.IsNullOrEmpty(ability.abilityName) || !seen.Add(ability.abilityName)) continue;
                string line = Label(ability.icon, ability.abilityName);
                lines.Add(describe && !string.IsNullOrWhiteSpace(ability.description) ? $"{line}: {ability.description.Trim()}" : line);
            }
        }
        return lines;
    }

    /// <summary>What afflicts or helps a unit on the campaign map, and for how many turns.</summary>
    public static List<string> Effects(BaseUnit unit)
    {
        var lines = new List<string>();
        if (unit?.ActiveStatusEffects == null) return lines;
        foreach (StatusEffect effect in unit.ActiveStatusEffects)
        {
            if (effect?.data == null) continue;
            string name = string.IsNullOrWhiteSpace(effect.data.effectName) ? effect.data.name : effect.data.effectName;
            lines.Add(Label(effect.data.icon, effect.remainingTurns > 0 ? $"{name} ({effect.remainingTurns})" : name));
        }
        return lines;
    }

    private static TMP_SpriteAsset Find(int hash, string name) =>
        Assets.TryGetValue(name, out TMP_SpriteAsset asset) ? asset : null;

    private static TMP_SpriteAsset Wrap(Sprite sprite, string name)
    {
        Shader shader = Shader.Find("TextMeshPro/Sprite");
        if (shader == null) return null;
        Rect area = sprite.rect;
        var asset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
        asset.name = name;
        asset.hideFlags = HideFlags.HideAndDontSave;
        // An asset without a version counts as an old one and would be converted, which empties it.
        typeof(TMP_Asset).GetField("m_Version", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.SetValue(asset, "1.1.0");
        asset.spriteSheet = sprite.texture;
        // The icon hangs a little below the line, so that its middle is level with the middle of the letters.
        var metrics = new GlyphMetrics(area.width, area.height, 0f, area.height * 0.80f, area.width);
        var glyph = new TMP_SpriteGlyph(0, metrics, new GlyphRect(area), 1f, 0, sprite);
        asset.spriteGlyphTable.Add(glyph);
        asset.spriteCharacterTable.Add(new TMP_SpriteCharacter(0xFFFE, glyph) { name = name });
        asset.material = new Material(shader) { name = name, mainTexture = sprite.texture, hideFlags = HideFlags.HideAndDontSave };
        asset.UpdateLookupTables();
        return asset;
    }
}
