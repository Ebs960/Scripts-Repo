using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Everything that flies in a tactical battle: arrows, bolts, sling stones, catapult stones, cannonballs, musket balls, bullets,
/// shells, rockets, missiles, bombs, torpedoes and beams. Every soldier, gun and ship of a unit fires for itself. What a unit
/// fires goes by its weapon, its ammunition, its kind and its age. The bodies are built here; no model files are needed.
/// </summary>
public sealed class BattleShots : MonoBehaviour
{
    public enum Style
    {
        None, Arrow, FlamingArrow, Bolt, GreatBolt, Javelin, SlingStone, CatapultStone, Cannonball, MusketBall, Bullet, Shell, LobbedShell,
        Rocket, Missile, Bomb, Torpedo, Laser, HeavyLaser, Plasma, HeavyPlasma, Railgun, DarkEnergy
    }

    // How each of them is fired and flies. World units and seconds; a person is a little less than two units tall.
    private sealed class Manner
    {
        public int each, most;             // shots of one soldier or gun, and of the whole unit
        public float spread;               // seconds over which the unit fires
        public float speed, arc;           // arc: height of the curve compared to the distance
        public float size = 1f;            // length of the body
        public float powder, flash;        // smoke and fire at the muzzle
        public float misses;               // part of the shots that only hit the ground
        public bool sudden;                // a beam: there at once
    }

    private static readonly Dictionary<Style, Manner> Manners = new Dictionary<Style, Manner>
    {
        { Style.Arrow, new Manner { each = 1, most = 12, spread = 0.26f, speed = 34f, arc = 0.11f, size = 1.25f, misses = 0.3f } },
        { Style.FlamingArrow, new Manner { each = 1, most = 12, spread = 0.26f, speed = 30f, arc = 0.13f, size = 1.25f, misses = 0.3f } },
        { Style.Bolt, new Manner { each = 1, most = 12, spread = 0.30f, speed = 46f, arc = 0.045f, size = 0.8f, misses = 0.25f } },
        { Style.GreatBolt, new Manner { each = 1, most = 4, spread = 0.35f, speed = 42f, arc = 0.06f, size = 2.3f } },
        { Style.Javelin, new Manner { each = 1, most = 12, spread = 0.24f, speed = 25f, arc = 0.13f, size = 1.75f, misses = 0.25f } },
        { Style.SlingStone, new Manner { each = 1, most = 12, spread = 0.28f, speed = 37f, arc = 0.06f, size = 0.17f, misses = 0.3f } },
        { Style.CatapultStone, new Manner { each = 1, most = 3, spread = 0.40f, speed = 17f, arc = 0.36f, size = 0.66f } },
        { Style.Cannonball, new Manner { each = 1, most = 6, spread = 0.40f, speed = 46f, arc = 0.05f, size = 0.32f, powder = 1.6f, flash = 1.05f } },
        { Style.MusketBall, new Manner { each = 1, most = 12, spread = 0.34f, speed = 78f, size = 0.12f, powder = 0.7f, flash = 0.38f, misses = 0.4f } },
        { Style.Bullet, new Manner { each = 2, most = 20, spread = 0.55f, speed = 100f, size = 0.16f, flash = 0.24f, misses = 0.4f } },
        { Style.Shell, new Manner { each = 1, most = 5, spread = 0.38f, speed = 64f, arc = 0.02f, size = 0.55f, powder = 0.7f, flash = 1.1f } },
        { Style.LobbedShell, new Manner { each = 1, most = 4, spread = 0.45f, speed = 22f, arc = 0.50f, size = 0.55f, powder = 0.9f, flash = 1f } },
        { Style.Rocket, new Manner { each = 3, most = 9, spread = 0.85f, speed = 26f, arc = 0.28f, size = 0.95f, powder = 0.5f, flash = 0.6f } },
        { Style.Missile, new Manner { each = 1, most = 4, spread = 0.45f, speed = 27f, arc = 0.15f, size = 1.25f, powder = 0.6f, flash = 0.7f } },
        { Style.Bomb, new Manner { each = 2, most = 6, spread = 0.60f, speed = 13f, size = 0.85f } },
        { Style.Torpedo, new Manner { each = 1, most = 3, spread = 0.40f, speed = 13f, size = 1.5f } },
        { Style.Laser, new Manner { each = 1, most = 10, spread = 0.42f, size = 0.05f, sudden = true, misses = 0.2f } },
        { Style.HeavyLaser, new Manner { each = 1, most = 4, spread = 0.40f, size = 0.12f, sudden = true } },
        { Style.Plasma, new Manner { each = 1, most = 9, spread = 0.42f, speed = 42f, size = 0.20f, misses = 0.2f } },
        { Style.HeavyPlasma, new Manner { each = 1, most = 4, spread = 0.40f, speed = 34f, size = 0.45f } },
        { Style.Railgun, new Manner { each = 1, most = 3, spread = 0.40f, size = 0.14f, sudden = true } },
        { Style.DarkEnergy, new Manner { each = 1, most = 2, spread = 0.35f, speed = 21f, size = 0.50f } },
    };

    private static readonly Color Red = new Color(3.2f, 0.25f, 0.15f, 1f), Green = new Color(0.35f, 2.6f, 1.9f, 1f), Blue = new Color(0.45f, 1.3f, 3.2f, 1f), Violet = new Color(1.9f, 0.4f, 3.2f, 1f);
    private static readonly Color TracerLight = new Color(3f, 2f, 0.8f, 0.85f);

    // ---------------------------------------------------------------- who fires what

    /// <summary>What a unit fires with one of its weapons. None for blows and for weapons without a picture.</summary>
    public static Style StyleOf(BattleUnitSnapshot unit, int weaponIndex)
    {
        if (unit == null) return Style.None;
        CombatUnitData data = unit.UnitData;
        bool indexed = weaponIndex >= 0 && weaponIndex < unit.Weapons.Count;
        EquipmentData weapon = indexed ? unit.Weapons[weaponIndex].equipment : unit.VisualProjectileWeapon;
        GameCombat.ProjectileData ammunition = weaponIndex >= 0 && weaponIndex < unit.WeaponProjectiles.Count ? unit.WeaponProjectiles[weaponIndex] : null;
        return StyleOf(data, weapon, ammunition);
    }

    internal static Style StyleOf(CombatUnitData data, EquipmentData weapon, GameCombat.ProjectileData ammunition)
    {
        string names = (data != null ? data.unitName : string.Empty) + "|" + (weapon != null ? weapon.equipmentName : string.Empty) + "|" + (ammunition != null ? ammunition.projectileName : string.Empty);
        CombatCategory kind = data != null ? data.unitType : CombatCategory.Gunman;
        bool large = kind is CombatCategory.Artillery or CombatCategory.Tank or CombatCategory.AntiAircraft or CombatCategory.Bomber or CombatCategory.Mech
            || data != null && (CombatUnitData.IsNavalCategory(kind) || CombatUnitData.IsSpaceCategory(kind));
        TechAge age = UnitSounds.AgeOf(data);
        switch (UnitSounds.ImpactOf(data, weapon, ammunition, true))
        {
            case UnitImpactSound.Arrow:
                if (Has(names, "ballista", "scorpion", "siege tower")) return Style.GreatBolt;
                if (ammunition != null ? ammunition.category == GameCombat.ProjectileCategory.Javelin : kind == CombatCategory.SpearThrower || Has(names, "javelin", "throwing spear", "pilum", "atlatl")) return Style.Javelin;
                if (ammunition != null ? ammunition.category == GameCombat.ProjectileCategory.Bolt : kind == CombatCategory.Crossbowman || Has(names, "crossbow", "arbalest", "chu ko nu")) return Style.Bolt;
                return Has(names, "flaming", "fire arrow") ? Style.FlamingArrow : Style.Arrow;
            case UnitImpactSound.SlingStone: return Style.SlingStone;
            case UnitImpactSound.CatapultStone: return Style.CatapultStone;
            case UnitImpactSound.Cannonball: return Style.Cannonball;
            case UnitImpactSound.Bullet: return age < TechAge.SteamAge ? Style.MusketBall : Style.Bullet;
            case UnitImpactSound.Shell: return Has(names, "mortar", "howitzer", "grenade") || kind == CombatCategory.Artillery && age >= TechAge.ModernAge && !Has(names, "anti-tank") ? Style.LobbedShell : Style.Shell;
            case UnitImpactSound.Missile:
                if (kind == CombatCategory.Bomber || Has(names, "dive bomber")) return Style.Bomb;
                return Has(names, "rocket") ? Style.Rocket : Style.Missile;
            case UnitImpactSound.Torpedo: return Style.Torpedo;
            case UnitImpactSound.Laser: return large ? Style.HeavyLaser : Style.Laser;
            case UnitImpactSound.Plasma: return large ? Style.HeavyPlasma : Style.Plasma;
            case UnitImpactSound.Railgun: return Style.Railgun;
            case UnitImpactSound.DarkEnergy: return Style.DarkEnergy;
            default: return Style.None;
        }
    }

    private static bool Has(string text, params string[] words)
    {
        foreach (string word in words) if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    /// <summary>Whether it leaves a hand, so that it starts there instead of at the end of a barrel.</summary>
    public static bool IsThrown(Style style) => style is Style.Arrow or Style.FlamingArrow or Style.Bolt or Style.Javelin or Style.SlingStone;

    // ---------------------------------------------------------------- shots under way

    private sealed class Shot
    {
        public Style style;
        public Manner manner;
        public Transform body;
        public Vector3 from, to, at, last;
        public float wait, age, time, trail, lies;
        public bool hits, metal, fired, landed;
        public BattleShotGround ground;
        public Volley volley;
        public Vector3 spin;
    }

    private sealed class Volley { public bool landed, burst; public int fired; }

    private readonly List<Shot> shots = new List<Shot>();
    private readonly Dictionary<Style, Stack<Transform>> spare = new Dictionary<Style, Stack<Transform>>();
    private readonly BattleShotEffects effects = new BattleShotEffects();
    private readonly System.Random random = new System.Random(90125);
    private Transform bodies;
    private Mesh mesh;
    private MeshRenderer picture;
    private Camera view;
    private int layer;

    private float Range(float from, float to) => from + (to - from) * (float)random.NextDouble();

    public static BattleShots Create(Transform parent, int layer)
    {
        var host = new GameObject("Shots") { layer = layer };
        host.transform.SetParent(parent, false);
        var shots = host.AddComponent<BattleShots>();
        shots.layer = layer;
        shots.Build();
        return shots;
    }

    private void Build()
    {
        bodies = new GameObject("Bodies") { layer = layer }.transform;
        bodies.SetParent(transform, false);
        mesh = new Mesh { name = "Shot Effects", indexFormat = IndexFormat.UInt32 };
        mesh.MarkDynamic();
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        picture = gameObject.AddComponent<MeshRenderer>();
        picture.shadowCastingMode = ShadowCastingMode.Off;
        picture.receiveShadows = false;
        var shader = Resources.Load<Shader>("BattleShot");
        if (shader != null && shader.isSupported) picture.sharedMaterial = new Material(shader) { name = "Battle Shots", renderQueue = (int)RenderQueue.Transparent + 30 };
        picture.enabled = false;
    }

    public void Clear()
    {
        foreach (Shot shot in shots) Keep(shot);
        shots.Clear();
        effects.Clear();
        if (picture != null) picture.enabled = false;
    }

    private void OnDestroy()
    {
        if (picture != null && picture.sharedMaterial != null) Destroy(picture.sharedMaterial);
        if (mesh != null) Destroy(mesh);
    }

    /// <summary>A whole unit fires at another. Returns when the first shot comes down; the rest follow by themselves.</summary>
    /// <param name="muzzles">Where the shots start, one for every soldier or gun.</param>
    /// <param name="marks">The enemies they are aimed at.</param>
    /// <param name="floor">Height of the ground where the enemy stands.</param>
    public IEnumerator Fire(Style style, Camera camera, List<Vector3> muzzles, List<Vector3> marks, Func<Vector3, float> floor, BattleShotGround ground, bool metal, bool burst)
    {
        if (!Manners.TryGetValue(style, out Manner manner) || muzzles.Count == 0 || marks.Count == 0) yield break;
        view = camera;
        int each = burst ? manner.each * 4 : manner.each, count = Mathf.Min(muzzles.Count * each, manner.most);
        float spread = burst ? 1f : manner.spread;
        var volley = new Volley { burst = burst && style == Style.Bullet };
        if (volley.burst) UnitSounds.Rattles(muzzles[0]);
        for (int i = 0; i < count; i++)
        {
            Vector3 mark = marks[random.Next(marks.Count)];
            bool hits = i == 0 || Range(0f, 1f) >= manner.misses;
            if (!hits || style == Style.CatapultStone || style == Style.Cannonball || style == Style.LobbedShell || style == Style.Bomb)
            {   // into the ground among them
                float around = Range(0f, 6.2831853f), off = Range(0.3f, 1.3f);
                mark += new Vector3(Mathf.Cos(around) * off, 0f, Mathf.Sin(around) * off);
                if (ground != BattleShotGround.Nothing && floor != null) mark.y = floor(mark);
            }
            Vector3 from = muzzles[i % muzzles.Count];
            float distance = Vector3.Distance(from, mark);
            float flight = manner.sudden ? 0.02f : Mathf.Clamp(distance / manner.speed, 0.06f, 2.4f);
            if (style == Style.Bomb) flight = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0.5f, from.y - mark.y) / 7f), 0.35f, 1.2f);
            shots.Add(new Shot
            {
                style = style, manner = manner, from = from, to = mark, at = from, last = from, time = flight, hits = hits, metal = metal, ground = ground, volley = volley,
                wait = i == 0 ? 0f : spread * Mathf.Clamp01((i + Range(-0.45f, 0.45f)) / count),
                spin = new Vector3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f)) * 420f,
            });
        }
        float limit = Time.unscaledTime + 3.5f;
        while (!volley.landed && Time.unscaledTime < limit) yield return null;
    }

    private void Update()
    {
        if (shots.Count == 0 && !effects.Any) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            Shot shot = shots[i];
            if (shot.landed)
            {
                shot.lies -= dt;
                if (shot.lies > 0f) continue;
                Keep(shot);
                shots.RemoveAt(i);
                continue;
            }
            if (shot.wait > 0f) { shot.wait -= dt; if (shot.wait > 0f) continue; }
            if (!shot.fired) { shot.fired = true; Leave(shot); }
            shot.age += dt;
            float part = Mathf.Clamp01(shot.age / shot.time);
            Move(shot, part);
            if (part < 1f) { Trail(shot, dt); continue; }
            Land(shot);
            shot.landed = true;
            shot.volley.landed = true;
        }
        effects.Step(dt);
    }

    private void Leave(Shot shot)
    {
        Vector3 towards = (shot.to - shot.from).normalized;
        if (!shot.volley.burst) UnitSounds.Launches(shot.style, shot.from, shot.volley.fired++);
        if (shot.manner.arc > 0.25f) towards = (towards + Vector3.up * 1.1f).normalized;
        if (shot.manner.flash > 0f) effects.Muzzle(shot.from, towards, shot.manner.flash * Range(0.85f, 1.15f), shot.manner.powder);
        switch (shot.style)
        {
            case Style.Laser:
            case Style.HeavyLaser:
                effects.Beam(shot.from, shot.to, shot.manner.size, 0.17f, Red);
                effects.Glow(shot.from, shot.manner.size * 5f, 0.12f, Red);
                break;
            case Style.Railgun:
                effects.Beam(shot.from, shot.to, shot.manner.size, 0.34f, Blue);
                effects.Energy(shot.from, 0.45f, Blue, false);
                break;
            case Style.Plasma: case Style.HeavyPlasma: effects.Glow(shot.from, shot.manner.size * 3.4f, 0.14f, Green); break;
            case Style.DarkEnergy: effects.Glow(shot.from, 1.3f, 0.3f, Violet); break;
        }
        shot.body = Body(shot.style);
        if (shot.body == null) return;
        shot.body.localScale = Vector3.one * (shot.manner.size * (shot.style is Style.CatapultStone or Style.SlingStone ? Range(0.85f, 1.15f) : 1f));
        shot.body.gameObject.SetActive(true);
    }

    private static void Move(Shot shot, float part)
    {
        shot.last = shot.at;
        Vector3 at;
        if (shot.style == Style.Bomb)
        {
            at = Vector3.Lerp(shot.from, shot.to, part);
            at.y = shot.from.y + (shot.to.y - shot.from.y) * part * part;
        }
        else
        {
            bool driven = shot.style == Style.Missile || shot.style == Style.Rocket; // slow at first
            float way = driven ? part * (0.45f + 0.55f * part) : part;
            at = Vector3.Lerp(shot.from, shot.to, way);
            float height = Vector3.Distance(shot.from, shot.to) * shot.manner.arc;
            at.y += 4f * height * way * (1f - way);
            if (driven) at += Vector3.Cross(shot.to - shot.from, Vector3.up).normalized * (Mathf.Sin(way * 9f + shot.spin.x) * 0.22f * (1f - way) * Mathf.Clamp01(way * 5f));
        }
        shot.at = at;
        if (shot.body == null) return;
        shot.body.position = at;
        Vector3 along = at - shot.last;
        if (shot.style is Style.CatapultStone or Style.SlingStone or Style.Cannonball) shot.body.rotation = Quaternion.Euler(shot.spin * shot.age);
        else if (along.sqrMagnitude > 1e-8f) shot.body.rotation = Quaternion.LookRotation(along);
        else if (part <= 0f) shot.body.rotation = Quaternion.LookRotation(shot.to - shot.from);
    }

    private void Trail(Shot shot, float dt)
    {
        Vector3 along = shot.at - shot.last;
        float moved = along.magnitude;
        if (moved < 1e-5f) return;
        Vector3 way = along / moved;
        switch (shot.style)
        {
            case Style.MusketBall: effects.Tracer(Tail(shot, way, 1.1f), shot.at, 0.028f, new Color(1.5f, 1.35f, 1.1f, 0.55f)); break;
            case Style.Bullet: effects.Tracer(Tail(shot, way, 1.9f), shot.at, 0.034f, TracerLight); break;
            case Style.Shell: effects.Tracer(Tail(shot, way, 1.6f), shot.at, 0.06f, new Color(2.4f, 1.3f, 0.5f, 0.5f)); break;
            case Style.Cannonball: effects.Tracer(Tail(shot, way, 1.3f), shot.at, 0.11f, new Color(0.9f, 0.9f, 0.88f, 0.22f)); break;
            case Style.Plasma:
            case Style.HeavyPlasma:
                effects.Tracer(Tail(shot, way, shot.manner.size * 6f), shot.at, shot.manner.size * 0.8f, Green);
                effects.Shine(shot.at, shot.manner.size * 2.2f, Green);
                break;
            case Style.DarkEnergy:
                effects.Shine(shot.at, 1.05f, Violet);
                effects.Tracer(Tail(shot, way, 2.4f), shot.at, 0.3f, new Color(1.2f, 0.3f, 2.2f, 0.6f));
                break;
        }
        float step = shot.style is Style.Missile or Style.Rocket ? 0.34f : shot.style == Style.FlamingArrow ? 0.30f : shot.style == Style.Torpedo ? 0.22f : 0f;
        if (step <= 0f) return;
        Vector3 back = shot.at - way * (shot.manner.size * 0.5f);
        shot.trail += moved;
        for (int i = 0; shot.trail >= step && i < 8; i++)
        {
            shot.trail -= step;
            Vector3 place = back - way * shot.trail;
            if (shot.style == Style.Torpedo) effects.Wake(new Vector3(place.x, place.y + 0.12f, place.z));
            else if (shot.style == Style.FlamingArrow) effects.Flame(shot.at + way * 0.5f);
            else effects.Exhaust(place, -way, shot.style == Style.Missile ? 0.36f : 0.26f);
        }
    }

    // A tracer never reaches back behind the muzzle.
    private static Vector3 Tail(Shot shot, Vector3 way, float length) => shot.at - way * Mathf.Min(length, Vector3.Distance(shot.at, shot.from));

    private void Land(Shot shot)
    {
        Vector3 at = shot.at = shot.to, way = (shot.to - shot.from).normalized;
        bool onGround = !shot.hits, rings = shot.hits && shot.metal;
        BattleShotGround ground = shot.ground;
        shot.lies = 0f;
        switch (shot.style)
        {
            case Style.Arrow:
            case Style.FlamingArrow:
            case Style.Bolt:
            case Style.GreatBolt:
            case Style.Javelin:
                if (rings) effects.Sparks(at, way * -0.6f, 4, 3.5f, TracerLight, 0.03f);
                else if (onGround) effects.Burst(at, 0.16f, ground);
                if (shot.style == Style.FlamingArrow) for (int i = 0; i < 5; i++) effects.Flame(at);
                // What misses stays in the ground for a while.
                if (onGround && ground == BattleShotGround.Land && shot.body != null) { shot.lies = Range(2.2f, 3.6f); shot.body.position = at - way * (shot.manner.size * 0.32f); }
                break;
            case Style.SlingStone: effects.Burst(at, 0.2f, onGround ? ground : ground == BattleShotGround.Land ? BattleShotGround.Land : BattleShotGround.Nothing); break;
            case Style.CatapultStone:
                effects.Burst(at, 1.8f, ground);
                if (ground == BattleShotGround.Land && shot.body != null) { shot.lies = 2.6f; shot.body.position = at + Vector3.up * (shot.manner.size * 0.15f); }
                break;
            case Style.Cannonball:
                effects.Burst(at, 1.05f, ground);
                if (shot.metal) effects.Sparks(at, way * -0.5f, 12, 6f, TracerLight);
                if (ground == BattleShotGround.Land && shot.body != null) { shot.lies = 2f; shot.body.position = at + Vector3.up * (shot.manner.size * 0.1f); }
                break;
            case Style.MusketBall:
            case Style.Bullet:
                if (rings) effects.Sparks(at, way * -0.7f, 5, 5f, TracerLight, 0.032f);
                else if (onGround) effects.Burst(at, 0.22f, ground);
                else effects.Smoke(at, way * -0.5f + Vector3.up * 0.4f, 0.06f, 0.28f, 0.4f, new Color(0.34f, 0.30f, 0.25f, 0.45f));
                break;
            case Style.Shell: effects.Explosion(at, 0.9f, ground); break;
            case Style.LobbedShell: effects.Explosion(at, 1.05f, ground); break;
            case Style.Rocket: effects.Explosion(at, 0.95f, ground); break;
            case Style.Missile: effects.Explosion(at, 1.4f, ground); break;
            case Style.Bomb: effects.Explosion(at, 1.45f, ground); break;
            case Style.Torpedo: effects.Explosion(at, 0.8f, BattleShotGround.Nothing); effects.Burst(at, 2.2f, BattleShotGround.Water); break;
            case Style.Laser: effects.Energy(at, 0.32f, Red, true); break;
            case Style.HeavyLaser: effects.Energy(at, 0.75f, Red, true); break;
            case Style.Plasma: effects.Energy(at, 0.5f, Green, true); break;
            case Style.HeavyPlasma: effects.Energy(at, 1.1f, Green, true); effects.Burst(at, 0.7f, ground); break;
            case Style.Railgun: effects.Energy(at, 0.9f, Blue, true); effects.Sparks(at, way * 0.9f, 20, 11f, TracerLight); effects.Burst(at, 0.9f, ground); break;
            case Style.DarkEnergy: effects.Implosion(at, 1f, Violet); break;
        }
        if (shot.lies <= 0f) Keep(shot);
    }

    private void LateUpdate()
    {
        if (picture == null) return;
        bool any = effects.Any && view != null && picture.sharedMaterial != null;
        if (any)
        {
            Transform eye = view.transform;
            effects.Draw(transform.position, eye.position, eye.right, eye.up, eye.forward);
            any = effects.Corners.Count > 0;
            if (any)
            {
                mesh.Clear();
                mesh.SetVertices(effects.Corners);
                mesh.SetUVs(0, effects.Places);
                mesh.SetUVs(1, effects.Colors);
                mesh.SetUVs(2, effects.States);
                mesh.SetTriangles(effects.Triangles, 0, false);
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
            }
        }
        if (picture.enabled != any) picture.enabled = any;
    }

    // ---------------------------------------------------------------- bodies

    private Transform Body(Style style)
    {
        if (spare.TryGetValue(style, out Stack<Transform> pool))
            while (pool.Count > 0) { Transform kept = pool.Pop(); if (kept != null) return kept; }
        Mesh shape = BattleShotModels.Shape(style, out Material[] materials);
        if (shape == null) return null;
        var body = new GameObject(style.ToString()) { layer = layer };
        body.transform.SetParent(bodies, false);
        body.AddComponent<MeshFilter>().sharedMesh = shape;
        body.AddComponent<MeshRenderer>().sharedMaterials = materials;
        return body.transform;
    }

    private void Keep(Shot shot)
    {
        if (shot.body == null) return;
        shot.body.gameObject.SetActive(false);
        if (!spare.TryGetValue(shot.style, out Stack<Transform> pool)) spare[shot.style] = pool = new Stack<Transform>();
        pool.Push(shot.body);
        shot.body = null;
    }
}

/// <summary>The bodies of everything that is fired. Each is one unit long and points along +Z.</summary>
internal static class BattleShotModels
{
    private enum Stuff { Iron, Steel, Brass, Stone, Flint, Wood, Feather, White, RedPaint, Olive, Dark }

    private sealed class Maker
    {
        public readonly List<Vector3> places = new List<Vector3>();
        public readonly Dictionary<Stuff, List<int>> parts = new Dictionary<Stuff, List<int>>();

        private List<int> Part(Stuff stuff) { if (!parts.TryGetValue(stuff, out var part)) parts[stuff] = part = new List<int>(); return part; }

        private void Triangle(Stuff stuff, Vector3 a, Vector3 b, Vector3 c)
        {
            if (Vector3.Cross(b - a, c - a).sqrMagnitude < 1e-12f) return;
            var part = Part(stuff);
            part.Add(places.Count); places.Add(a);
            part.Add(places.Count); places.Add(b);
            part.Add(places.Count); places.Add(c);
        }

        /// <summary>A turned body: pairs of place along Z and radius, from the back to the front.</summary>
        public void Turned(Stuff stuff, int sides, params float[] line)
        {
            for (int i = 0; i + 3 < line.Length; i += 2)
                for (int s = 0; s < sides; s++)
                {
                    float a = s * 6.2831853f / sides, b = (s + 1) * 6.2831853f / sides;
                    Vector3 At(float angle, int k) => new Vector3(Mathf.Cos(angle) * line[k + 1], Mathf.Sin(angle) * line[k + 1], line[k]);
                    Triangle(stuff, At(a, i), At(b, i), At(b, i + 2));
                    Triangle(stuff, At(a, i), At(b, i + 2), At(a, i + 2));
                }
        }

        /// <summary>Thin fins or feathers around the axis, seen from both sides.</summary>
        public void Fins(Stuff stuff, int count, float back, float front, float sweep, float inner, float outer)
        {
            for (int i = 0; i < count; i++)
            {
                float angle = (i + 0.25f) * 6.2831853f / count;
                var way = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                Vector3 a = way * inner + Vector3.forward * back, b = way * inner + Vector3.forward * front, c = way * outer + Vector3.forward * (front - sweep), d = way * outer + Vector3.forward * (back - sweep * 0.25f);
                Triangle(stuff, a, b, c); Triangle(stuff, a, c, d);
                Triangle(stuff, a, c, b); Triangle(stuff, a, d, c);
            }
        }

        /// <summary>A ball, or a rough stone.</summary>
        public void Ball(Stuff stuff, int rings, int sides, float rough, int seed)
        {
            var random = new System.Random(seed);
            var grid = new Vector3[rings + 1, sides];
            for (int r = 0; r <= rings; r++)
                for (int s = 0; s < sides; s++)
                {
                    bool pole = r == 0 || r == rings;
                    float up = r * Mathf.PI / rings, around = s * 6.2831853f / sides;
                    float radius = 0.5f * (1f - (pole && s > 0 ? 0f : rough * (float)random.NextDouble()));
                    grid[r, s] = pole && s > 0 ? grid[r, 0] : new Vector3(Mathf.Sin(up) * Mathf.Cos(around), Mathf.Cos(up) * (1f - rough * 0.5f), Mathf.Sin(up) * Mathf.Sin(around)) * radius;
                }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < sides; s++)
                {
                    int next = (s + 1) % sides;
                    Triangle(stuff, grid[r, s], grid[r, next], grid[r + 1, next]);
                    Triangle(stuff, grid[r, s], grid[r + 1, next], grid[r + 1, s]);
                }
        }

        public Mesh Finish(string name, bool smooth, out Material[] materials)
        {
            var mesh = new Mesh { name = name, subMeshCount = parts.Count };
            mesh.SetVertices(places);
            materials = new Material[parts.Count];
            int index = 0;
            foreach (var part in parts) { mesh.SetTriangles(part.Value, index); materials[index++] = Look(part.Key); }
            if (smooth) { var normals = new Vector3[places.Count]; for (int i = 0; i < normals.Length; i++) normals[i] = places[i].normalized; mesh.normals = normals; }
            else mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }

    private static readonly Dictionary<BattleShots.Style, (Mesh mesh, Material[] materials)> made = new Dictionary<BattleShots.Style, (Mesh, Material[])>();
    private static readonly Dictionary<Stuff, Material> looks = new Dictionary<Stuff, Material>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget() { made.Clear(); looks.Clear(); }

    private static Material Look(Stuff stuff)
    {
        if (looks.TryGetValue(stuff, out Material look) && look != null) return look;
        look = new Material(Shader.Find("HDRP/Lit")) { name = "Shot " + stuff };
        (Color color, float metal, float smooth) = stuff switch
        {
            Stuff.Iron => (new Color(0.075f, 0.075f, 0.08f), 0.35f, 0.45f),
            Stuff.Steel => (new Color(0.52f, 0.54f, 0.57f), 0.55f, 0.6f),
            Stuff.Brass => (new Color(0.72f, 0.50f, 0.20f), 0.5f, 0.6f),
            Stuff.Stone => (new Color(0.43f, 0.41f, 0.38f), 0f, 0.1f),
            Stuff.Flint => (new Color(0.24f, 0.23f, 0.22f), 0f, 0.45f),
            Stuff.Wood => (new Color(0.44f, 0.29f, 0.16f), 0f, 0.2f),
            Stuff.Feather => (new Color(0.86f, 0.83f, 0.76f), 0f, 0.1f),
            Stuff.White => (new Color(0.85f, 0.86f, 0.87f), 0f, 0.5f),
            Stuff.RedPaint => (new Color(0.62f, 0.08f, 0.06f), 0f, 0.45f),
            Stuff.Olive => (new Color(0.20f, 0.24f, 0.13f), 0f, 0.3f),
            _ => (new Color(0.012f, 0.004f, 0.02f), 0f, 0.9f),
        };
        look.SetColor("_BaseColor", color);
        look.SetFloat("_Metallic", metal);
        look.SetFloat("_Smoothness", smooth);
        return looks[stuff] = look;
    }

    internal static Mesh Shape(BattleShots.Style style, out Material[] materials)
    {
        if (made.TryGetValue(style, out var known) && known.mesh != null) { materials = known.materials; return known.mesh; }
        materials = null;
        var maker = new Maker();
        bool smooth = false;
        switch (style)
        {
            case BattleShots.Style.Arrow:
            case BattleShots.Style.FlamingArrow:
                maker.Turned(Stuff.Wood, 5, -0.5f, 0f, -0.5f, 0.019f, 0.42f, 0.019f);
                maker.Turned(Stuff.Steel, 4, 0.38f, 0f, 0.39f, 0.042f, 0.5f, 0f);
                maker.Fins(Stuff.Feather, 3, -0.47f, -0.30f, 0.05f, 0.012f, 0.075f);
                break;
            case BattleShots.Style.Bolt:
            case BattleShots.Style.GreatBolt:
                maker.Turned(Stuff.Wood, 6, -0.5f, 0f, -0.5f, 0.028f, 0.36f, 0.028f);
                maker.Turned(Stuff.Iron, 4, 0.34f, 0f, 0.35f, 0.044f, 0.5f, 0f);
                maker.Fins(Stuff.Wood, 3, -0.48f, -0.26f, 0.07f, 0.016f, 0.078f);
                break;
            case BattleShots.Style.Javelin:
                maker.Turned(Stuff.Wood, 6, -0.5f, 0f, -0.48f, 0.012f, 0f, 0.019f, 0.40f, 0.015f);
                maker.Turned(Stuff.Flint, 4, 0.37f, 0f, 0.40f, 0.038f, 0.5f, 0f);
                break;
            case BattleShots.Style.SlingStone: maker.Ball(Stuff.Stone, 4, 6, 0.25f, 3); break;
            case BattleShots.Style.CatapultStone: maker.Ball(Stuff.Stone, 6, 9, 0.24f, 8); break;
            case BattleShots.Style.Cannonball: maker.Ball(Stuff.Iron, 10, 14, 0f, 1); smooth = true; break;
            case BattleShots.Style.MusketBall: maker.Ball(Stuff.Steel, 5, 8, 0f, 1); smooth = true; break;
            case BattleShots.Style.Bullet: maker.Turned(Stuff.Brass, 8, -0.5f, 0f, -0.5f, 0.17f, 0.05f, 0.17f, 0.32f, 0.11f, 0.5f, 0f); break;
            case BattleShots.Style.Shell:
            case BattleShots.Style.LobbedShell:
                maker.Turned(Stuff.Brass, 10, -0.5f, 0f, -0.5f, 0.15f, -0.40f, 0.165f, -0.36f, 0.16f);
                maker.Turned(Stuff.Olive, 10, -0.36f, 0.16f, 0.08f, 0.16f, 0.30f, 0.11f, 0.40f, 0.065f);
                maker.Turned(Stuff.Steel, 10, 0.40f, 0.065f, 0.5f, 0f);
                break;
            case BattleShots.Style.Rocket:
                maker.Turned(Stuff.Olive, 8, -0.5f, 0f, -0.5f, 0.06f, 0.22f, 0.06f);
                maker.Turned(Stuff.RedPaint, 8, 0.22f, 0.06f, 0.25f, 0.078f, 0.38f, 0.06f, 0.5f, 0f);
                maker.Fins(Stuff.Olive, 4, -0.5f, -0.30f, 0.08f, 0.05f, 0.16f);
                break;
            case BattleShots.Style.Missile:
                maker.Turned(Stuff.Iron, 10, -0.5f, 0f, -0.5f, 0.045f, -0.44f, 0.058f);
                maker.Turned(Stuff.White, 10, -0.44f, 0.058f, 0.30f, 0.058f);
                maker.Turned(Stuff.RedPaint, 10, 0.30f, 0.058f, 0.34f, 0.056f, 0.43f, 0.036f, 0.5f, 0f);
                maker.Fins(Stuff.Steel, 4, -0.44f, -0.26f, 0.10f, 0.05f, 0.17f);
                maker.Fins(Stuff.Steel, 4, 0.02f, 0.16f, 0.09f, 0.05f, 0.115f);
                break;
            case BattleShots.Style.Bomb:
                maker.Turned(Stuff.Olive, 10, -0.36f, 0.05f, -0.15f, 0.15f, 0.10f, 0.18f, 0.32f, 0.14f, 0.45f, 0.06f, 0.5f, 0f);
                maker.Fins(Stuff.Iron, 4, -0.5f, -0.20f, 0.06f, 0.03f, 0.18f);
                break;
            case BattleShots.Style.Torpedo:
                maker.Turned(Stuff.Steel, 10, -0.5f, 0f, -0.47f, 0.025f, -0.34f, 0.06f, 0.36f, 0.06f);
                maker.Turned(Stuff.RedPaint, 10, 0.36f, 0.06f, 0.45f, 0.046f, 0.49f, 0.02f, 0.5f, 0f);
                maker.Fins(Stuff.Iron, 4, -0.46f, -0.34f, 0.03f, 0.03f, 0.10f);
                break;
            case BattleShots.Style.DarkEnergy: maker.Ball(Stuff.Dark, 9, 12, 0f, 1); smooth = true; break;
            default: return null; // light only
        }
        Mesh mesh = maker.Finish("Shot " + style, smooth, out materials);
        made[style] = (mesh, materials);
        return mesh;
    }
}
