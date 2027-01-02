using System;
using UnityEngine;
using GameCombat;

/// <summary>What a kind of animal sounds like when it attacks and when it is hurt.</summary>
[Serializable]
public sealed class AnimalCalls
{
    public string name;
    [Tooltip("Words in the names of the animals this is for. The first entry that fits is used.")]
    public string[] animals;
    public AudioClip[] attack, hurt;
    [Tooltip("Above 1 for smaller animals, below 1 for larger ones.")]
    [Range(0.4f, 2.5f)] public float pitch = 1f;
}

/// <summary>Animals roar when they attack and wail when they are hit.</summary>
public sealed partial class UnitSounds
{
    private AnimalCalls CallsOf(CombatUnitData data)
    {
        if (data == null || data.unitType != CombatCategory.Animal || set.animalCalls == null) return null;
        string name = string.IsNullOrEmpty(data.unitName) ? data.name : data.unitName;
        foreach (AnimalCalls calls in set.animalCalls)
            if (calls?.animals != null && calls.animals.Length > 0 && Has(name, calls.animals)) return calls;
        return null;
    }

    // Great beasts have deeper voices than their smaller relatives.
    private static float Depth(CombatUnitData data)
    {
        string name = string.IsNullOrEmpty(data.unitName) ? data.name : data.unitName;
        return Has(name, "sabretooth", "cave lion", "dire wolf", "mammoth", "rhino") ? 0.86f : Has(name, "gazelle") ? 1.25f : Has(name, "hyena") ? 1.15f : 1f;
    }

    /// <summary>An animal goes at somebody in a battle. Other units have no voice here.</summary>
    public static void Roars(BattleUnitSnapshot animal, Vector3 at, int figures) => Call(animal, at, figures, false, false);

    /// <summary>An animal is hit. A dying one cries out longer and lower.</summary>
    public static void Wails(BattleUnitSnapshot animal, Vector3 at, int figures, bool dies) => Call(animal, at, figures, true, dies);

    private static void Call(BattleUnitSnapshot animal, Vector3 at, int figures, bool hurt, bool dies)
    {
        UnitSounds me = Instance;
        AnimalCalls calls = me != null ? me.CallsOf(animal?.UnitData) : null;
        AudioClip[] clips = calls == null ? null : hurt ? calls.hurt : calls.attack;
        if (clips == null || clips.Length == 0) return;
        float loudness = me.Loudness(null, at, true, out float side);
        if (loudness <= 0.01f) return;
        float depth = calls.pitch * Depth(animal.UnitData);
        int voices = figures >= 4 ? 2 : 1; // a pack or a herd answers
        for (int i = 0; i < voices; i++)
        {
            int number = me.turn++;
            float any = Mathf.Repeat(number * 0.618f, 1f);
            AudioClip clip = clips[number % clips.Length];
            if (clip == null) continue;
            me.blows.Add(new Blow
            {
                clip = clip,
                at = Time.unscaledTime + (hurt ? 0.07f : 0f) + i * (0.22f + 0.2f * any),
                loudness = loudness * (i == 0 ? 1f : 0.55f) * me.set.animalVolume,
                side = Mathf.Clamp(side + i * (any - 0.5f) * 0.4f, -0.8f, 0.8f),
                pitch = depth * (dies ? 0.84f : 1f) * (0.95f + 0.1f * any),
            });
        }
    }
}
