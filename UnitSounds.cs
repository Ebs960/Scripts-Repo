using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Footsteps, hooves, armor and wheels of everything that moves on the map or in a battle, and the sounds of foraging and
/// gathering. A sound starts with the movement and fades as soon as the figure stands still, so nobody has to end it.
/// </summary>
public sealed partial class UnitSounds : MonoBehaviour
{
    public enum Work { Foraging, Wood, Stone, Fishing }

    private sealed class Walker
    {
        public Component who;
        public Transform body;
        public UnitMovementSound kind;
        public HorseGait gait;
        public bool battle;
        public Vector3 last;
        public float still, loudness, shown, pitch;
        public AudioClip steps;
        public AudioSource first, second;
    }

    private const float FadeIn = 0.10f, FadeOut = 0.22f, Pause = 0.16f;

    private static UnitSounds instance;
    private readonly List<Walker> walkers = new List<Walker>();
    private readonly Stack<AudioSource> spare = new Stack<AudioSource>();
    private UnitSoundSet set;
    private AudioSource once;
    private int turn;

    private static UnitSounds Instance
    {
        get
        {
            if (instance != null || !Application.isPlaying) return instance;
            var clips = Resources.Load<UnitSoundSet>("Unit Sound Set");
            if (clips == null) return null;
            var host = new GameObject("Unit Sounds");
            DontDestroyOnLoad(host);
            instance = host.AddComponent<UnitSounds>();
            instance.set = clips;
            instance.once = instance.Source();
            return instance;
        }
    }

    // ---------------------------------------------------------------- called by units

    public static void Moves(BaseUnit unit)
    {
        if (unit == null || unit.currentLayer != TileLayer.Surface) return;
        UnitMovementSound kind = unit is CombatUnit combat ? KindOf(combat.data, unit.equippedArmor, unit)
            : unit.owner != null && unit.owner.GetCurrentAge() >= TechAge.ClassicalAge ? UnitMovementSound.Boots : UnitMovementSound.LightFeet;
        Begin(unit, unit.transform, kind, false);
    }

    public static void Moves(Band band, Transform body) => Begin(band, body, UnitMovementSound.LightFeet, false);

    public static void Moves(Herd herd)
    {
        if (herd == null) return;
        Herd.HerdSpecies most = Herd.HerdSpecies.Other;
        int count = 0;
        foreach (Herd.HerdEntry entry in herd.animals) if (entry != null && entry.count > count) { most = entry.species; count = entry.count; }
        Begin(herd, herd.transform, most == Herd.HerdSpecies.Elephant ? UnitMovementSound.Elephants : most == Herd.HerdSpecies.Camel ? UnitMovementSound.Camels : UnitMovementSound.SmallAnimals, false);
    }

    /// <summary>A unit in a tactical battle.</summary>
    public static void Moves(Component view, CombatUnitData data, EquipmentData armor) => Begin(view, view.transform, KindOf(data, armor, view), true);

    public static void Plays(Work work, Component who)
    {
        UnitSounds me = who != null ? Instance : null;
        if (me == null) return;
        AudioClip[] clips = work == Work.Wood ? me.set.gatheringWood : work == Work.Stone ? me.set.gatheringStone : work == Work.Fishing ? me.set.fishing : me.set.foraging;
        if (clips == null || clips.Length == 0) return;
        AudioClip clip = clips[me.turn++ % clips.Length]; // not UnityEngine.Random: the world generator depends on its sequence
        float loudness = me.Loudness(who, who.transform.position, false, out float side);
        if (clip == null || loudness <= 0.01f) return;
        me.once.panStereo = side;
        me.once.pitch = 0.97f + 0.02f * (me.turn % 4);
        me.once.PlayOneShot(clip, loudness * me.set.workVolume * GameOptionsSettings.EffectsVolume);
    }

    /// <summary>What it sounds like to collect something: chopping, picking or rummaging through the bushes.</summary>
    public static Work WorkFor(ResourceData resource)
    {
        if (resource == null) return Work.Foraging;
        string name = resource.resourceName ?? resource.name;
        if (Has(name, "wood", "timber", "lumber", "log", "bamboo")) return Work.Wood;
        if (Has(name, "fish", "crab", "pearl", "whale")) return Work.Fishing;
        return resource.category == ResourceCategory.Metals || Has(name, "stone", "flint", "clay", "marble", "obsidian", "salt", "coal", "gem", "diamond", "jade", "amber", "granite", "limestone", "ore", "sulfur", "saltpeter", "silicon", "uranium")
            ? Work.Stone : Work.Foraging;
    }

    // ---------------------------------------------------------------- who sounds like what

    private static bool Has(string text, params string[] words)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (string word in words) if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    public static UnitMovementSound KindOf(CombatUnitData data, EquipmentData armor, Component body)
    {
        if (data == null) return UnitMovementSound.LightFeet;
        if (data.movementSound != UnitMovementSound.Automatic) return data.movementSound;
        string name = string.IsNullOrEmpty(data.unitName) ? data.name : data.unitName;
        if (armor == null) armor = data.defaultArmor;
        bool plate = armor != null && armor.isProtectiveArmor && Has(armor.equipmentName, "plate", "cuirass", "breastplate", "heavy", "lamellar");
        bool mail = armor != null && armor.isProtectiveArmor && Has(armor.equipmentName, "mail", "scale", "bronze", "iron", "steel");

        if (data.uniqueAbilities != null && data.uniqueAbilities.isElephant || Has(name, "elephant", "mammoth")) return UnitMovementSound.Elephants;
        if (Has(name, "camel")) return UnitMovementSound.Camels;
        switch (data.unitType)
        {
            case CombatCategory.LightCavalry:
            case CombatCategory.HeavyCavalry:
            case CombatCategory.RangedCavalry:
            case CombatCategory.Dragoon:
                if (Has(name, "vehicle")) return UnitMovementSound.Tracks;
                if (Has(name, "chariot") || body != null && body.GetComponentInChildren<ChariotRig>() != null) return UnitMovementSound.Chariot;
                return data.unitType == CombatCategory.HeavyCavalry || plate || mail ? UnitMovementSound.ArmoredHorses : UnitMovementSound.Horses;
            case CombatCategory.Swordsman:
                if (Has(name, "gaesatae", "eagle", "caledonian", "werewolf")) return plate || mail ? UnitMovementSound.ArmoredBoots : UnitMovementSound.LightFeet;
                return plate || Has(name, "heavy", "royal guard", "men-at-arms", "paladin", "sacred", "plasma", "laser") ? UnitMovementSound.HeavyArmor : UnitMovementSound.ArmoredBoots;
            case CombatCategory.Spearman:
                if (plate || Has(name, "halberdier", "temple guard", "plasma", "laser", "heavy")) return UnitMovementSound.HeavyArmor;
                return mail || Has(name, "phalanx", "hoplite", "pikemen", "auxil", "mercenary guard", "guardsman", "divine") ? UnitMovementSound.ArmoredBoots
                    : Has(name, "levy", "militia", "citizen", "yayoi") ? UnitMovementSound.Boots : UnitMovementSound.LightFeet;
            case CombatCategory.Axeman:
                return plate || Has(name, "heavy") ? UnitMovementSound.HeavyArmor : mail || Has(name, "noble", "vanguard") ? UnitMovementSound.ArmoredBoots : UnitMovementSound.LightFeet;
            case CombatCategory.Clubman:
            case CombatCategory.SpearThrower:
            case CombatCategory.Archer:
                return plate || mail ? UnitMovementSound.ArmoredBoots : Has(name, "longbow", "levy", "dhanurdhara", "velites") ? UnitMovementSound.Boots : UnitMovementSound.LightFeet;
            case CombatCategory.Crossbowman:
            case CombatCategory.Gunman:
            case CombatCategory.MachineGun:
            case CombatCategory.Mutant:
                return plate || Has(name, "praetorian", "armor") ? UnitMovementSound.HeavyArmor : mail ? UnitMovementSound.ArmoredBoots : UnitMovementSound.Boots;
            case CombatCategory.Cyborg: return UnitMovementSound.HeavyArmor;
            case CombatCategory.Robot: return UnitMovementSound.Mech;
            case CombatCategory.Tank:
            case CombatCategory.FightingVehicle:
            case CombatCategory.Driller: return UnitMovementSound.Tracks;
            case CombatCategory.Mech: return UnitMovementSound.Mech;
            case CombatCategory.AntiAircraft: return UnitMovementSound.Tracks;
            case CombatCategory.Artillery:
                return Has(name, "horse", "field cannon") ? UnitMovementSound.HorseDrawn : Has(name, "missile", "turret", "starfire", "energy") ? UnitMovementSound.Tracks : UnitMovementSound.HandDrawn;
            case CombatCategory.Animal: return Has(name, "horse") ? UnitMovementSound.Horses : UnitMovementSound.SmallAnimals;
            default: return UnitMovementSound.Silent; // ships, aircraft and spacecraft
        }
    }

    // ---------------------------------------------------------------- playing

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    private static void Begin(Component who, Transform body, UnitMovementSound kind, bool battle)
    {
        if (who == null || body == null || kind == UnitMovementSound.Silent) return;
        UnitSounds me = Instance;
        if (me == null) return;
        Walker walker = me.walkers.Find(w => w.who == who);
        if (walker == null) me.walkers.Add(walker = new Walker { who = who, pitch = 0.97f + 0.06f * Mathf.Repeat(me.turn++ * 0.618f, 1f) });
        if (walker.kind != kind) me.Release(walker);
        walker.body = body;
        walker.kind = kind;
        walker.battle = battle;
        walker.gait = body.GetComponentInChildren<HorseGait>();
        walker.last = body.position;
        walker.still = 0f;
    }

    private void Update()
    {
        UpdateBlows();
        if (walkers.Count == 0) return;
        float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
        for (int i = walkers.Count - 1; i >= 0; i--)
        {
            Walker walker = walkers[i];
            bool there = walker.who != null && walker.body != null && walker.body.gameObject.activeInHierarchy;
            if (there)
            {
                Vector3 position = walker.body.position;
                walker.still = (position - walker.last).sqrMagnitude > 1e-8f ? 0f : walker.still + dt;
                walker.last = position;
            }
            if (!there || walker.still > Pause && walker.shown <= 0f)
            {
                Release(walker);
                walkers.RemoveAt(i);
                continue;
            }
            walker.loudness = walker.still > Pause ? 0f : Loudness(walker.who, walker.last, walker.battle, out _);
        }
        // The nearest ones are heard.
        if (walkers.Count > set.mostUnits) walkers.Sort((a, b) => b.loudness.CompareTo(a.loudness));
        float share = 1f / Mathf.Sqrt(Mathf.Clamp(walkers.Count, 1, set.mostUnits)), volume = set.movementVolume * GameOptionsSettings.EffectsVolume * Mathf.Lerp(share, 1f, 0.45f);
        for (int i = 0; i < walkers.Count; i++)
        {
            Walker walker = walkers[i];
            float wanted = i < set.mostUnits ? walker.loudness : 0f;
            AudioClip steps = Steps(walker, out float pace);
            bool change = walker.steps != null && walker.steps != steps;
            walker.shown = Mathf.MoveTowards(walker.shown, change ? 0f : wanted, dt / (change || wanted < walker.shown ? FadeOut : FadeIn));
            if (change && walker.shown <= 0f) Release(walker);
            if (walker.shown <= 0f) { Release(walker); continue; }
            if (walker.first == null)
            {
                walker.steps = steps;
                walker.first = Loop(steps, walker);
                AudioClip extra = walker.kind == UnitMovementSound.ArmoredHorses ? set.horseArmor
                    : walker.kind == UnitMovementSound.Chariot || walker.kind == UnitMovementSound.HorseDrawn || walker.kind == UnitMovementSound.HandDrawn ? set.wheels : null;
                if (extra != null) walker.second = Loop(extra, walker);
            }
            Loudness(walker.who, walker.last, walker.battle, out float side);
            Set(walker.first, walker.shown * volume, side, walker.pitch * pace);
            Set(walker.second, walker.shown * volume * (walker.kind == UnitMovementSound.ArmoredHorses ? 0.8f : 0.9f), side, walker.pitch * Mathf.Lerp(1f, pace, 0.5f));
        }
    }

    private AudioClip Steps(Walker walker, out float pace)
    {
        pace = 1f;
        switch (walker.kind)
        {
            case UnitMovementSound.LightFeet: return set.lightFeet;
            case UnitMovementSound.Boots:
            case UnitMovementSound.HandDrawn: return set.boots;
            case UnitMovementSound.ArmoredBoots: return set.armoredBoots;
            case UnitMovementSound.HeavyArmor: return set.heavyArmor;
            case UnitMovementSound.Camels: return set.camels;
            case UnitMovementSound.Elephants: return set.elephants;
            case UnitMovementSound.SmallAnimals: return set.smallAnimals;
            case UnitMovementSound.Tracks: return set.tracks;
            case UnitMovementSound.Mech: return set.mech;
        }
        float gait = walker.gait != null ? walker.gait.Gait : 2f;
        // A canter is a slow gallop. The limits lie apart so that the clip does not flip back and forth.
        bool gallops = gait > (walker.steps == set.horseGallop ? 2.4f : 2.6f), walks = gait < (walker.steps == set.horseWalk ? 1.6f : 1.4f);
        if (gallops) pace = Mathf.Lerp(0.88f, 1.04f, gait - 3f);
        return gallops ? set.horseGallop : walks ? set.horseWalk : set.horseTrot;
    }

    /// <summary>How loud something is for the player: by distance to the camera, and silent when it cannot be seen.</summary>
    private float Loudness(Component who, Vector3 at, bool battle, out float side)
    {
        side = 0f;
        Camera view = Camera.main;
        if (view == null || view.cullingMask == 0) return 0f;
        if (LoadingPanelController.Instance != null && LoadingPanelController.Instance.IsAnyLoadingVisible) return 0f;
        if (!battle)
        {
            if (BattleManager.Instance != null && BattleManager.Instance.IsBattleActive && BattleManager.Instance.ActiveBattleIsShown) return 0f;
            int planet = who is BaseUnit unit ? unit.planetIndex : who is Band band ? band.PlanetIndex : who is Herd herd ? herd.planetIndex : -1;
            if (GameManager.Instance != null && planet >= 0 && planet != GameManager.Instance.currentPlanetIndex) return 0f;
            if (FogOfWarSight.IsConcealed(who)) return 0f;
        }
        Vector3 seen = view.WorldToViewportPoint(at);
        if (seen.z < 0f) return 0f;
        side = Mathf.Clamp((seen.x - 0.5f) * 1.1f, -0.7f, 0.7f);
        float reach = battle ? 1.6f : 1f, near = 1f - Mathf.InverseLerp(set.near * reach, set.far * reach, Vector3.Distance(view.transform.position, at));
        // What is off the screen only just makes it into the ear.
        float beside = Mathf.Max(Mathf.Abs(seen.x - 0.5f), Mathf.Abs(seen.y - 0.5f)) - 0.5f;
        return Mathf.Pow(near, 1.5f) * (1f - Mathf.Clamp01(beside * 2.5f));
    }

    private AudioSource Source()
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;
        return source;
    }

    private AudioSource Loop(AudioClip clip, Walker walker)
    {
        if (clip == null) return null;
        AudioSource source = spare.Count > 0 ? spare.Pop() : Source();
        source.clip = clip;
        source.loop = true;
        source.volume = 0f;
        source.Play();
        // Two units of one kind should not walk in step.
        source.time = clip.length * Mathf.Repeat(walker.pitch * 37.7f, 0.95f);
        return source;
    }

    private static void Set(AudioSource source, float volume, float side, float pitch)
    {
        if (source == null) return;
        source.volume = volume;
        source.panStereo = side;
        source.pitch = pitch;
    }

    private void Release(Walker walker)
    {
        Free(ref walker.first);
        Free(ref walker.second);
        walker.steps = null;
        walker.shown = 0f;
    }

    private void Free(ref AudioSource source)
    {
        if (source != null) { source.Stop(); source.clip = null; spare.Push(source); }
        source = null;
    }
}
