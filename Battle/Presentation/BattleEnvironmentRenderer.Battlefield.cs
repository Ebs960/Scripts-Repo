using System.Collections.Generic;
using UnityEngine;

/// <summary>Everything that stands on the open ground of a battle: woods, meadows, water, bridges, villages and walls.</summary>
public sealed partial class BattleEnvironmentRenderer
{
    private static readonly Color Timber = new Color(.34f, .235f, .15f), OldTimber = new Color(.27f, .20f, .14f), Stone = new Color(.47f, .45f, .41f),
        Earth = new Color(.33f, .25f, .16f), Clay = new Color(.52f, .42f, .30f), Thatch = new Color(.50f, .41f, .23f);

    private VegetationModelLibrary campaignPlants; // the trees and grasses of the campaign map
    private Material worksMaterial;
    private BattleGround land;
    private BattleBoardLayout landLayout;
    private readonly Dictionary<int, (GameObject view, bool breached)> works = new Dictionary<int, (GameObject, bool)>();

    private static float Chance(int seed, int index, int salt) => ForestDistribution.UnitValue(seed, index, salt);

    private void BuildBattlefield(BattleSession session, BattleBoardLayout layout, BattleBiomeVisualDatabase database, Material groundMaterial)
    {
        land = layout.Ground;
        landLayout = layout;
        worksMaterial = BattlefieldScenery.BuiltMaterial(groundMaterial);
        campaignPlants ??= new VegetationModelLibrary(vegetationDatabase, campaignOnly: true);

        var water = land.Water();
        if (water != null)
        {
            waterMaterial = CreateWaterMaterial(database?.waterMaterial);
            if (waterMaterial.HasProperty("_WaveAmplitude")) waterMaterial.SetFloat("_WaveAmplitude", .012f);
            var mesh = BattlefieldScenery.ToMesh(water, "Battlefield Water");
            surfaceMeshes.Add(mesh);
            CreateSurface("Battlefield Water", mesh, Vector3.zero, waterMaterial, Color.white);
        }

        Biome country = LandBiome(session.Map);
        var profile = database?.Get(country);
        int seed = session.RandomSeed;
        for (int i = 0; i < session.Map.CellCount; i++)
        {
            BattleCell cell = session.Map.Cells[i];
            if (cell.IsWater && !cell.HasRiver) continue;
            var cellProfile = database?.Get(cell.Biome);
            Vector3 center = layout.GetCellCenter(i);
            if (cellProfile != null && !cell.IsWater)
                foreach (var placement in BattleEnvironmentLayout.Generate(cell, cellProfile, seed, BattleBoardLayout.HexRadius, default, default))
                {
                    // Trees and grass come from the campaign map's own plants below.
                    if (placement.Kind == BattleDecorationKind.Tree || placement.Kind == BattleDecorationKind.Grass) continue;
                    // No rocks and no heaps of stones: they only stand in the way of the fighters.
                    if (placement.Kind == BattleDecorationKind.Rock || placement.Kind == BattleDecorationKind.HardCover || placement.Kind == BattleDecorationKind.Prop) continue;
                    if (placement.Kind == BattleDecorationKind.Bush && Mathf.Repeat(placement.Yaw * 3.71f, 1f) > .4f) continue;
                    float x = center.x + placement.LocalPosition.x, z = center.z + placement.LocalPosition.z;
                    if (!Dry(x, z)) continue;
                    Spawn(cellProfile, placement, new Vector3(center.x, land.Height(x, z) - placement.LocalPosition.y, center.z), cell.Biome);
                }
            bool guarded = cell.HasHardCover || cell.IsObjective || cell.HasPort || cell.HasFeature(BattleTerrainFeature.Bridge);
            if (cell.IsForest && !guarded) Wood(cell.Biome, center.x, center.z, Chance(seed, i, 197) < .4f ? 1 : 2, seed, i, .8f, 1f);
            else if (!guarded && !cell.IsWater) Lone(cell.Biome, profile, center.x, center.z, seed, i, 1f);
            Meadow(cell.Biome, center.x, center.z, cell.IsForest ? .6f : 1f, seed, i);
            AddExtraVegetation(session, layout, cell);
        }
        Outskirts(country, profile, seed);

        if (land.HasBridge) Bridge(seed);
        Litter(session.Map, seed);
        Camps(session, seed);
        Settlement(session, seed);
        RefreshFortifications(session);
        ObjectiveFlag(session, seed);
        Piers(session, seed);

        var visual = profile != null ? profile.biomeVisualOverride : null;
        if (visual == null) visual = Object.FindAnyObjectByType<BattleManager>()?.ResolveCampaignBiomeVisuals()?.Get(country);
        bool autumn = VegetationDatabase.TurnsInAutumn(country) && BattlefieldScenery.SeasonNow == Season.Autumn;
        vegetation.SetTileStates(new[] { VegetationTileState.Pack(2, BattlefieldScenery.SnowOf(visual), autumn) }, 1);
    }

    private static Biome LandBiome(BattleMap map)
    {
        foreach (var cell in map.Cells) if (!cell.IsWater) return cell.Biome;
        return map.CellCount > 0 ? map.Cells[0].Biome : Biome.Plains;
    }

    private bool Dry(float x, float z, float above = .16f) => land.Height(x, z) > BattleGround.WaterLevel + above;

    private bool Steep(float x, float z)
    {
        float here = land.Height(x, z);
        return Mathf.Abs(land.Height(x + .8f, z) - here) + Mathf.Abs(land.Height(x, z + .8f) - here) > .95f;
    }

    private bool Plant(VegetationCategory category, Biome biome, float x, float z, float height, float pick, float yaw, float random, Color tint)
    {
        VegetationModel model = campaignPlants.Pick(category, biome, pick);
        if (model == null) return false;
        return TryAddVegetation(model, new Vector3(x, land.Height(x, z), z), yaw * 360f, height, 0f, random, tint);
    }

    private Color TintOf(Biome biome)
    {
        var rule = vegetationDatabase != null ? vegetationDatabase.GetRule(biome) : null;
        return rule != null ? rule.tint : Color.white;
    }

    // Trees stand around the edge of a cell, so whoever fights in the wood can still be seen.
    // Few and small: the fight is what there is to see.
    private void Wood(Biome biome, float x, float z, int trees, int seed, int index, float clear, float grown)
    {
        Color tint = TintOf(biome);
        for (int i = 0; i < trees; i++)
        {
            float angle = (i + .7f * Chance(seed, index, 211 + i)) * Mathf.PI * 2f / trees + Chance(seed, index, 199) * 6.28f;
            // On the field they stand between two cells of a row, where they hide nobody from the camera.
            if (clear > .5f) angle = ((Chance(seed, index, 199) < .5f ? 0f : 1f) + i) * Mathf.PI + (Chance(seed, index, 211 + i) - .5f) * .9f;
            float far = Mathf.Lerp(clear, 1f, Chance(seed, index, 223 + i)) * BattleBoardLayout.HexRadius;
            float tx = x + Mathf.Cos(angle) * far, tz = z + Mathf.Sin(angle) * far;
            if (!Dry(tx, tz) || Steep(tx, tz) || OnTrack(tz)) continue;
            Tree(biome, tx, tz, seed, index * 16 + i, tint, grown);
        }
    }

    private bool OnTrack(float z) => trackOnBoard && Mathf.Abs(z) < 2.2f;
    private bool trackOnBoard;

    private void Tree(Biome biome, float x, float z, int seed, int number, Color tint, float grown)
    {
        float size = Chance(seed, number, 241);
        Plant(VegetationCategory.Tree, biome, x, z, Mathf.Lerp(2.3f, 3.2f, size) * grown, Chance(seed, number, 251), Chance(seed, number, 257), Chance(seed, number, 263) * .6f, tint * Mathf.Lerp(.9f, 1.08f, Chance(seed, number, 269)));
    }

    // Open cells hold a tree or a cactus here and there.
    private void Lone(Biome biome, BattleBiomeVisualProfile profile, float x, float z, int seed, int index, float grown)
    {
        bool desert = biome == Biome.Desert;
        float often = desert ? .14f : profile != null ? Mathf.Min(.12f, profile.treeDensity * profile.maximumTrees * .25f) : 0f;
        if (Chance(seed, index, 307) >= often) return;
        float angle = Chance(seed, index, 311) * 6.2832f, far = Mathf.Lerp(.7f, .98f, Chance(seed, index, 313)) * BattleBoardLayout.HexRadius;
        float tx = x + Mathf.Cos(angle) * far, tz = z + Mathf.Sin(angle) * far;
        if (!Dry(tx, tz) || Steep(tx, tz) || OnTrack(tz)) return;
        if (desert) Plant(VegetationCategory.Cactus, biome, tx, tz, Mathf.Lerp(1f, 1.9f, Chance(seed, index, 317)), Chance(seed, index, 331), Chance(seed, index, 337), .2f, Color.white);
        else Tree(biome, tx, tz, seed, index * 16 + 9, TintOf(biome), grown);
    }

    private void Meadow(Biome biome, float x, float z, float amount, int seed, int index)
    {
        var rule = vegetationDatabase != null ? vegetationDatabase.GetRule(biome) : null;
        if (rule == null || rule.grass <= 0f) return;
        var quality = vegetationQuality != null ? vegetationQuality.ActivePreset?.Get(VegetationCategory.Grass) : null;
        int tufts = Mathf.RoundToInt(9f * amount * Mathf.Min(1.2f, rule.grass / 12f + .35f) * (quality != null ? quality.densityMultiplier : 1f));
        Color tint = rule.tint;
        for (int i = 0; i < tufts; i++)
        {
            float r = Mathf.Sqrt(Chance(seed, index, 400 + i * 5)) * 1.02f * BattleBoardLayout.HexRadius, a = Chance(seed, index, 401 + i * 5) * 6.2832f;
            float gx = x + Mathf.Cos(a) * r, gz = z + Mathf.Sin(a) * r;
            // Grass grows in patches.
            float patch = Mathf.PerlinNoise(gx * .13f + (seed & 511), gz * .13f + ((seed >> 9) & 511));
            if (Chance(seed, index, 402 + i * 5) > Mathf.SmoothStep(.12f, 1f, Mathf.InverseLerp(.25f, .62f, patch))) continue;
            if (!Dry(gx, gz, .22f) || OnTrack(gz * 1.5f)) continue;
            Plant(VegetationCategory.Grass, biome, gx, gz, Mathf.Lerp(.16f, .32f, Chance(seed, index, 403 + i * 5)) * TallGrass(biome, gx, gz, seed, r), Chance(seed, index, 404 + i * 5), a, Chance(seed, index, 405 + i * 5), tint * Mathf.Lerp(.88f, 1.1f, patch));
        }
    }

    // Here and there the grass stands high, and along the water it always does.
    private float TallGrass(Biome biome, float x, float z, int seed, float fromMiddle)
    {
        bool byWater = land.HasRiver && land.ToRiver(x, z, out _) < 5.5f || biome == Biome.Swamp;
        float most = byWater ? 2.7f : biome == Biome.Savannah ? 2.3f : biome == Biome.Plains ? 2f : 1.6f;
        float stand = byWater ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.56f, .72f, Mathf.PerlinNoise(x * .045f + (seed & 127) + 60f, z * .045f + ((seed >> 7) & 127))));
        // Where a unit stands it is trodden down.
        return Mathf.Lerp(1f, most, stand * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.35f, .8f, fromMiddle / BattleBoardLayout.HexRadius)));
    }

    private static float WoodShare(Biome biome) => biome switch
    {
        Biome.Tropical => .4f, Biome.Temperate => .3f, Biome.Swamp => .18f, Biome.Tundra => .14f, Biome.Plains => .1f, Biome.Savannah => .08f, _ => 0f,
    };

    // ---- things that lie about ----

    private static readonly Color Bark = new Color(.25f, .185f, .125f), FreshWood = new Color(.56f, .43f, .27f), OldBone = new Color(.74f, .69f, .57f),
        Hide = new Color(.49f, .37f, .25f), PaleHide = new Color(.62f, .52f, .38f), Mound = new Color(.47f, .28f, .17f), Ash = new Color(.10f, .09f, .085f);

    private static bool HasTimber(Biome biome) => biome is Biome.Plains or Biome.Temperate or Biome.Tropical or Biome.Swamp or Biome.Tundra or Biome.Savannah;

    // Fallen trunks and stumps near the woods, bones and termite mounds in dry country. They stand at the rims of cells, out of the way.
    private void Litter(BattleMap map, int seed)
    {
        var parts = new BattleWorks(seed ^ 0x2B1D);
        foreach (var cell in map.Cells)
        {
            int i = cell.BattleIndex;
            if (cell.IsWater || cell.HasBeach || cell.HasHardCover || cell.IsObjective || cell.HasPort) continue;
            bool nearWood = cell.IsForest;
            foreach (int n in cell.NeighborIndices ?? System.Array.Empty<int>()) nearWood |= map.Cells[n].IsForest;
            float roll = Chance(seed, i, 701), turn = Chance(seed, i, 709) * 360f;
            float angle = (Mathf.Floor(Chance(seed, i, 719) * 6f) + .5f) * Mathf.PI / 3f - Mathf.PI / 6f, far = BattleBoardLayout.HexRadius * .84f;
            Vector3 center = landLayout.GetCellCenter(i);
            float x = center.x + Mathf.Cos(angle) * far, z = center.z + Mathf.Sin(angle) * far;
            if (!Dry(x, z, .3f) || Steep(x, z) || OnTrack(z)) continue;
            if (nearWood && HasTimber(cell.Biome))
            {
                if (roll < .13f) Trunk(parts, x, z, turn);
                else if (roll < .25f) Stump(parts, x, z);
            }
            else if (cell.Biome == Biome.Savannah && roll < .07f) TermiteMound(parts, x, z);
            else if (cell.Biome is Biome.Desert or Biome.Savannah or Biome.Tundra or Biome.Arctic && roll > .965f) Skeleton(parts, x, z, turn);
        }
        Raise("Things on the Ground", parts);
    }

    private void Trunk(BattleWorks parts, float x, float z, float turn)
    {
        float length = Mathf.Lerp(2.4f, 4.2f, parts.Any()), thick = Mathf.Lerp(.17f, .27f, parts.Any());
        Vector3 way = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
        Vector3 from = new Vector3(x, 0f, z) - way * (length * .5f), to = from + way * length;
        from.y = land.Height(from.x, from.z) + thick * .55f;
        to.y = land.Height(to.x, to.z) + thick * .45f;
        Quaternion lie = Quaternion.FromToRotation(Vector3.up, to - from);
        parts.Post(from, Vector3.Distance(from, to), thick, Bark, .18f, lie);
        parts.Post(from - (to - from).normalized * .03f, .06f, thick * .84f, FreshWood, 0f, lie); // the broken end
        for (int i = 0; i < 4; i++)
        {
            Vector3 at = Vector3.Lerp(from, to, .35f + .17f * i);
            parts.Post(at, .35f + .6f * parts.Any(), thick * .28f, Bark, .1f, lie * Quaternion.Euler(0f, parts.Any() * 180f - 90f, 0f) * Quaternion.Euler(48f + 20f * parts.Any(), 0f, 0f));
        }
    }

    private void Stump(BattleWorks parts, float x, float z)
    {
        float thick = Mathf.Lerp(.24f, .38f, parts.Any()), high = Mathf.Lerp(.35f, .7f, parts.Any());
        Vector3 foot = Foot(x, z, .15f);
        parts.Post(foot, high + .15f, thick, Bark, 0f, Quaternion.identity);
        parts.Post(foot + Vector3.up * (high + .13f), .04f, thick * .8f, FreshWood, .01f, Quaternion.identity);
        for (int i = 0; i < 5; i++)
        {
            float a = (i + .6f * parts.Any()) * Mathf.PI * .4f;
            parts.Post(foot + new Vector3(Mathf.Cos(a), .28f, Mathf.Sin(a)) * thick * .7f, thick * 1.5f, thick * .32f, Bark, .1f, Quaternion.Euler(0f, 90f - a * Mathf.Rad2Deg, 0f) * Quaternion.Euler(112f, 0f, 0f));
        }
    }

    private void TermiteMound(BattleWorks parts, float x, float z)
    {
        int towers = 2 + (int)(parts.Any() * 3f);
        for (int i = 0; i < towers; i++)
        {
            float a = parts.Any() * 6.28f, off = i == 0 ? 0f : .35f + .2f * parts.Any(), high = (i == 0 ? 1.5f : .8f) * (.75f + .5f * parts.Any()), thick = .28f + .12f * parts.Any();
            Vector3 foot = Foot(x + Mathf.Cos(a) * off, z + Mathf.Sin(a) * off);
            parts.Post(foot, high * .55f + .25f, thick * 1.25f, Mound, 0f);
            parts.Post(foot + Vector3.up * (high * .5f), high * .5f, thick * .8f, Mound, high * .22f);
        }
    }

    // The ribs, spine and skull of a great animal that died here long ago.
    private void Skeleton(BattleWorks parts, float x, float z, float turn)
    {
        Quaternion facing = Quaternion.Euler(0f, turn, 0f);
        Vector3 P(float side, float up, float along)
        {
            Vector3 p = facing * new Vector3(side, 0f, along);
            return new Vector3(x + p.x, land.Height(x + p.x, z + p.z) + up, z + p.z);
        }
        for (float at = -.9f; at < 1.1f; at += .22f) parts.Beam(P(0f, .62f - .12f * at * at, at), P(0f, .62f - .12f * (at + .2f) * (at + .2f), at + .2f), .09f, OldBone);
        for (int i = 0; i < 6; i++)
            for (int side = -1; side <= 1; side += 2)
            {
                if (parts.Any() < .15f) continue;
                float at = -.55f + i * .22f, wide = .48f - .05f * Mathf.Abs(i - 2);
                parts.Beam(P(0f, .6f, at), P(side * wide, .48f, at + .03f), .05f, OldBone);
                parts.Beam(P(side * wide, .5f, at + .03f), P(side * wide * .85f, -.05f, at + .06f), .045f, OldBone);
            }
        parts.Block(P(.1f, 0f, 1.5f), new Vector3(.34f, .3f, .55f), facing * Quaternion.Euler(0f, 14f, 0f), OldBone, .7f);
        for (int side = -1; side <= 1; side += 2) parts.Beam(P(.1f + side * .14f, .25f, 1.4f), P(.1f + side * .5f, .42f, 1.55f), .05f, OldBone);
    }

    // Behind each army lies the camp it came from. Wild animals have none, and neither has a town.
    private void Camps(BattleSession session, int seed)
    {
        foreach (BattleSide side in new[] { BattleSide.Attacker, BattleSide.Defender })
        {
            if (side == BattleSide.Defender && session.SiegeType != BattleSiegeType.None) continue;
            bool people = false;
            foreach (var unit in session.Units)
                people |= unit.Side == side && unit.Domain == BattleDomain.Land && unit.Snapshot?.UnitData is CombatUnitData data && data.unitType != CombatCategory.Animal;
            if (!people) continue;
            Vector3 middle = Vector3.zero;
            int count = 0;
            foreach (var cell in session.Map.Cells)
                if (cell.DeploymentOwner == side) { middle += landLayout.GetCellCenter(cell.BattleIndex); count++; }
            if (count == 0) continue;
            middle.y = 0f;
            if (middle.sqrMagnitude < 1f) continue;
            Vector3 way = middle.normalized, along = new Vector3(way.z, 0f, -way.x);
            float far = 0f;
            while (far < 400f && land.Outside(way.x * far, way.z * far) < 7f) far += 1f;
            Vector3 heart = way * (far + 4f);
            if (!Dry(heart.x, heart.z, .4f)) continue;

            var parts = new BattleWorks(seed ^ (side == BattleSide.Attacker ? 0x3C5A : 0x7E11));
            int tents = Mathf.Clamp(3 + session.Units.Count / 4, 3, 7);
            for (int i = 0; i < tents; i++)
            {
                float a = i * Mathf.PI * 2f / tents + .5f * parts.Any(), off = 5.2f + 1.8f * parts.Any();
                Vector3 at = heart + along * (Mathf.Cos(a) * off * 1.5f) + way * (Mathf.Sin(a) * off);
                if (!Dry(at.x, at.z, .3f) || Steep(at.x, at.z) || OnTrack(at.z) || land.Outside(at.x, at.z) < 1.5f) continue;
                Vector3 toFire = heart - at;
                Tent(parts, at.x, at.z, Quaternion.LookRotation(new Vector3(toFire.x, 0f, toFire.z)), 1.05f + .3f * parts.Any());
            }
            for (int i = 0; i < 7; i++) // the fire
            {
                float a = i * .9f;
                parts.Post(Foot(heart.x + Mathf.Cos(a) * .55f, heart.z + Mathf.Sin(a) * .55f, .05f), .95f, .075f, i % 2 == 0 ? Bark : Ash, .05f, Quaternion.Euler(0f, 90f - a * Mathf.Rad2Deg + 180f, 0f) * Quaternion.Euler(42f, 0f, 0f));
            }
            for (int i = 0; i < 5; i++) // spears and poles in a stand
            {
                float a = i * 1.257f;
                Vector3 at = heart + along * 3f + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * .4f;
                parts.Post(Foot(at.x, at.z, .1f), 2f, .035f, FreshWood, .2f, Quaternion.Euler(0f, 90f - a * Mathf.Rad2Deg + 180f, 0f) * Quaternion.Euler(13f, 0f, 0f));
            }
            Raise(side == BattleSide.Attacker ? "Attacker's Camp" : "Defender's Camp", parts);
        }
    }

    private void Tent(BattleWorks parts, float x, float z, Quaternion facing, float size)
    {
        Vector3 foot = Foot(x, z, .15f);
        Color cover = parts.Any() < .5f ? Hide : PaleHide;
        parts.Block(foot, new Vector3(2.3f, 1.95f, 2.7f) * size, facing, cover, .05f, .92f);
        parts.Block(foot + facing * new Vector3(0f, .1f, 1.345f * size), new Vector3(.95f, 1.35f, .06f) * size, facing * Quaternion.Euler(-3f, 0f, 0f), Ash, .12f, 1f); // the way in
        for (int end = -1; end <= 1; end += 2)
            for (int side = -1; side <= 1; side += 2)
                parts.Beam(foot + facing * new Vector3(side * .95f, .1f, end * 1.33f) * size, foot + facing * new Vector3(-side * .2f, 2.35f, end * 1.22f) * size, .07f, OldTimber);
    }

    // The country around the board: open close by, so nothing stands between the camera and the fight, and groves farther out.
    private void Outskirts(Biome biome, BattleBiomeVisualProfile profile, int seed)
    {
        float share = WoodShare(biome), hex = BattleBoardLayout.HexRadius;
        int board = land.BoardRadius, last = board + 9;
        for (int q = -last; q <= last; q++)
            for (int r = Mathf.Max(-last, -q - last); r <= Mathf.Min(last, -q + last); r++)
            {
                int ring = Mathf.Max(Mathf.Abs(q), Mathf.Max(Mathf.Abs(r), Mathf.Abs(q + r)));
                if (ring <= board) continue;
                int index = 100000 + (q + 64) * 128 + r + 64;
                float x = hex * 1.7320508f * (q + r * .5f), z = hex * 1.5f * r;
                if (!Dry(x, z)) continue;
                bool wood = Wooded(x, z, seed, share);
                int away = ring - board;
                float grown = Mathf.Lerp(1f, 1.45f, (away - 2) / 6f);
                if (wood && away > 2) Wood(biome, x, z, away > 5 ? 3 : 1, seed, index, .25f, grown);
                else if (!wood && away > 1) Lone(biome, profile, x, z, seed, index, grown);
                if (away <= 3) Meadow(biome, x, z, .8f - .2f * away, seed, index);
            }
        if (share <= 0f) return;
        Color tint = TintOf(biome);
        float near = (last + .5f) * hex * 1.5f;
        for (int i = 0; i < 380; i++)
        {
            float angle = Chance(seed, i, 601) * 6.2832f, far = near * 1.05f + Mathf.Pow(Chance(seed, i, 607), 1.4f) * 250f;
            float x = Mathf.Cos(angle) * far, z = Mathf.Sin(angle) * far;
            if (!Wooded(x, z, seed, share * 1.1f)) continue;
            for (int k = 0; k < 5; k++)
            {
                float a = Chance(seed, i, 613 + k) * 6.2832f, d = 2f + 7f * Mathf.Sqrt(Chance(seed, i, 631 + k));
                float tx = x + Mathf.Cos(a) * d, tz = z + Mathf.Sin(a) * d;
                if (Dry(tx, tz) && !Steep(tx, tz)) Tree(biome, tx, tz, seed, 5000000 + i * 8 + k, tint, 1.45f);
            }
        }
    }

    private static bool Wooded(float x, float z, int seed, float share)
    {
        float noise = Mathf.PerlinNoise(x * .022f + (seed & 255), z * .022f + ((seed >> 8) & 255)) * .7f + Mathf.PerlinNoise(x * .061f + 40f, z * .061f + (seed & 63)) * .3f;
        return noise < Mathf.Lerp(.2f, .66f, share);
    }

    // ---- what people have built ----

    private GameObject Raise(string name, BattleWorks parts)
    {
        if (parts.IsEmpty || worksMaterial == null) return null;
        var mesh = parts.ToMesh(name);
        surfaceMeshes.Add(mesh);
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.layer = gameObject.layer;
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        go.GetComponent<MeshRenderer>().sharedMaterial = worksMaterial;
        spawned.Add(go);
        return go;
    }

    private Vector3 Foot(float x, float z, float deeper = .25f) => new Vector3(x, land.Height(x, z) - deeper, z);

    private void Bridge(int seed)
    {
        var parts = new BattleWorks(seed);
        float deck = BattleGround.DeckHeight, half = BattleGround.DeckHalfLength, side = BattleGround.DeckHalfWidth;
        for (float x = -half; x <= half; x += .34f)
            parts.Block(new Vector3(x, deck - .12f, (parts.Any() - .5f) * .1f), new Vector3(.3f, .1f, side * 2f), Quaternion.Euler(0f, (parts.Any() - .5f) * 3f, 0f), Timber);
        for (int s = -1; s <= 1; s += 2)
        {
            float z = s * (side - .08f);
            parts.Beam(new Vector3(-half, deck - .22f, z), new Vector3(half, deck - .22f, z), .2f, OldTimber);
            for (float x = -half + .2f; x <= half; x += 1.5f)
            {
                float bed = land.Height(x, z) - .3f;
                parts.Post(new Vector3(x, bed, z), deck + .75f - bed, .1f, OldTimber);
            }
            parts.Beam(new Vector3(-half + .2f, deck + .66f, z), new Vector3(half - .2f, deck + .66f, z), .1f, Timber);
        }
        Raise("Bridge", parts);
    }

    /// <summary>Walls, gates and towers. Called again after every action, so breaches show at once.</summary>
    public void RefreshFortifications(BattleSession session)
    {
        if (land == null || session?.FortificationProfile == null) return;
        var ring = new HashSet<int>();
        int middle = -1, number = 0;
        foreach (var structure in session.Fortifications)
        {
            ring.Add(structure.CellIndex);
            if (structure.Kind == BattleFortificationKind.Strongpoint) middle = structure.CellIndex;
        }
        foreach (var structure in session.Fortifications)
        {
            number++;
            if (works.TryGetValue(structure.StructureId, out var shown) && shown.breached == structure.IsBreached) continue;
            if (shown.view != null) { spawned.Remove(shown.view); DestroyTrackedObject(shown.view); }
            var parts = new BattleWorks(session.RandomSeed + structure.StructureId * 31);
            var material = session.FortificationProfile.material;
            Vector3 center = landLayout.GetCellCenter(structure.CellIndex);
            if (structure.Kind == BattleFortificationKind.Strongpoint)
                Tower(parts, center.x - .52f * BattleBoardLayout.HexRadius, center.z + .5f * BattleBoardLayout.HexRadius, material);
            else
            {
                var cell = session.Map.Cells[structure.CellIndex];
                Vector3 outward = middle >= 0 ? center - landLayout.GetCellCenter(middle) : Vector3.forward;
                outward.y = 0f;
                outward.Normalize();
                foreach (int neighbor in cell.NeighborIndices ?? System.Array.Empty<int>())
                {
                    if (ring.Contains(neighbor)) continue;
                    Vector3 way = landLayout.GetCellCenter(neighbor) - center;
                    way.y = 0f;
                    Vector3 across = new Vector3(way.z, 0f, -way.x).normalized * (BattleBoardLayout.HexRadius * .5f);
                    Vector3 edge = center + way * .47f;
                    bool gate = structure.Kind == BattleFortificationKind.Gate && Vector3.Dot(way.normalized, outward) > .95f;
                    Wall(parts, edge - across, edge + across, way.normalized, material, structure.IsBreached, gate);
                }
            }
            var view = Raise($"{structure.Kind} {structure.StructureId}", parts);
            if (view != null) view.layer = gameObject.layer;
            works[structure.StructureId] = (view, structure.IsBreached);
        }
    }

    private void Wall(BattleWorks parts, Vector3 from, Vector3 to, Vector3 outward, BattleFortificationMaterial material, bool breached, bool gate)
    {
        Vector3 along = (to - from).normalized;
        float length = Vector3.Distance(from, to);
        Quaternion turn = Quaternion.LookRotation(outward, Vector3.up);
        float gap = breached ? length * .3f : gate ? 1.1f : 0f, half = length * .5f;
        bool stone = material == BattleFortificationMaterial.Stone || material == BattleFortificationMaterial.Metal || material == BattleFortificationMaterial.Other;
        bool earth = material == BattleFortificationMaterial.Earthwork;
        Color color = stone ? Stone : earth ? Earth : Timber;

        if (stone || earth)
        {
            float step = stone ? .82f : .7f, thick = stone ? .85f : 2.3f, high = stone ? 2.5f : 1.25f;
            int blocks = Mathf.CeilToInt(length / step);
            for (int i = 0; i < blocks; i++)
            {
                float at = (i + .5f) * length / blocks, off = Mathf.Abs(at - half);
                Vector3 p = from + along * at;
                float height = high;
                if (off < gap)
                {
                    if (!breached) continue; // the gateway
                    height *= .18f + .3f * parts.Any();
                    parts.Block(Foot(p.x + outward.x * (1.2f * parts.Any()), p.z + outward.z * (1.2f * parts.Any()), .1f), Vector3.one * (.35f + .45f * parts.Any()), Quaternion.Euler(parts.Any() * 40f, parts.Any() * 360f, parts.Any() * 40f), color);
                }
                Vector3 foot = Foot(p.x, p.z, .5f);
                parts.Block(foot, new Vector3(length / blocks + .06f, height + .5f, thick), turn, color, earth ? 1f : 1f, earth ? .3f : .86f);
                if (stone && height == high && i % 2 == 0) parts.Block(foot + Vector3.up * (height + .5f) + outward * (thick * .3f), new Vector3(length / blocks * .72f, .5f, thick * .32f), turn, color);
                if (earth && height == high) parts.Post(foot + Vector3.up * .95f + outward * 1f, 1.25f, .07f, OldTimber, .22f, Quaternion.LookRotation(outward, Vector3.up) * Quaternion.Euler(48f, 0f, 0f));
            }
        }
        else
        {
            for (float at = .12f; at < length; at += .3f)
            {
                float off = Mathf.Abs(at - half);
                Vector3 p = from + along * at;
                if (off < gap && !breached) continue;
                if (off < gap && parts.Any() < .6f) continue;
                float height = off < gap ? .5f + .7f * parts.Any() : 2.35f + .25f * parts.Any();
                parts.Post(Foot(p.x, p.z), height + .25f, .15f, color, off < gap ? .05f : .32f);
            }
            for (int side = 0; side < 2; side++)
            {
                Vector3 a = from + along * (side == 0 ? 0f : half + gap), b = from + along * (side == 0 ? half - gap : length);
                for (float high = .8f; high < 2f; high += .95f)
                    parts.Beam(Foot(a.x, a.z, -high) - outward * .2f, Foot(b.x, b.z, -high) - outward * .2f, .13f, OldTimber);
            }
        }

        if (!gate) return;
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 p = from + along * (half + side * (1.1f + .1f));
            if (stone) parts.Block(Foot(p.x, p.z, .5f), new Vector3(.8f, 4f, 1.2f), turn, color * .95f);
            else parts.Post(Foot(p.x, p.z), 3.7f, .24f, OldTimber);
            if (breached) continue;
            Vector3 door = from + along * (half + side * .52f);
            parts.Block(Foot(door.x, door.z, .05f), new Vector3(1f, 2.3f, .14f), turn, Timber);
        }
        Vector3 lintel = from + along * half;
        if (!breached) parts.Block(Foot(lintel.x, lintel.z, -2.75f), new Vector3(3f, .35f, stone ? 1.1f : .4f), turn, stone ? color : OldTimber);
    }

    private void Tower(BattleWorks parts, float x, float z, BattleFortificationMaterial material)
    {
        Vector3 foot = Foot(x, z, .4f);
        if (material == BattleFortificationMaterial.Stone || material == BattleFortificationMaterial.Metal || material == BattleFortificationMaterial.Other)
        {
            parts.Block(foot, new Vector3(2.3f, 5.2f, 2.3f), Quaternion.identity, Stone, .93f);
            Vector3 top = foot + Vector3.up * 5.2f;
            parts.Block(top, new Vector3(2.6f, .3f, 2.6f), Quaternion.identity, Stone * .9f);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                Vector3 p = new Vector3(Mathf.Clamp(Mathf.Cos(a) * 1.6f, -1.1f, 1.1f), .3f, Mathf.Clamp(Mathf.Sin(a) * 1.6f, -1.1f, 1.1f));
                parts.Block(top + p, new Vector3(.42f, .5f, .42f), Quaternion.identity, Stone);
            }
            return;
        }
        for (int i = 0; i < 4; i++)
        {
            float sx = i % 2 == 0 ? -1f : 1f, sz = i < 2 ? -1f : 1f;
            parts.Post(foot + new Vector3(sx * .85f, 0f, sz * .85f), 5f, .13f, OldTimber, 0f, Quaternion.identity);
            parts.Beam(foot + new Vector3(sx * .85f, .7f, sz * .85f), foot + new Vector3(-sx * .85f, 3f, sz * .85f), .09f, Timber);
        }
        parts.Block(foot + Vector3.up * 3.3f, new Vector3(2.3f, .16f, 2.3f), Quaternion.identity, Timber);
        for (int s = -1; s <= 1; s += 2)
        {
            parts.Block(foot + new Vector3(0f, 3.46f, s * 1.08f), new Vector3(2.3f, .6f, .09f), Quaternion.identity, Timber);
            parts.Block(foot + new Vector3(s * 1.08f, 3.46f, 0f), new Vector3(.09f, .6f, 2.3f), Quaternion.identity, Timber);
        }
        parts.Block(foot + Vector3.up * 5f, new Vector3(2.7f, .95f, 2.7f), Quaternion.identity, Thatch, .05f);
    }

    // The houses that are fought over.
    private void Settlement(BattleSession session, int seed)
    {
        if (session.SiegeType != BattleSiegeType.Settlement && session.SiegeType != BattleSiegeType.FortifiedSettlement) return;
        var heart = session.Map.GetCell(session.Objective.CellIndex);
        if (heart == null) return;
        var parts = new BattleWorks(seed ^ 0x51ED);
        var places = new List<int> { heart.BattleIndex };
        if (session.FortificationProfile == null) places.AddRange(heart.NeighborIndices ?? System.Array.Empty<int>()); // otherwise the walls stand there
        foreach (int index in places)
        {
            var cell = session.Map.GetCell(index);
            if (cell == null || cell.IsWater) continue;
            Vector3 center = landLayout.GetCellCenter(index);
            int huts = index == heart.BattleIndex ? 3 : 2;
            float turn = parts.Any() * 6.2832f;
            for (int i = 0; i < huts; i++)
            {
                // In the middle the back corners belong to the tower and the banner.
                float angle = index == heart.BattleIndex ? -2.95f + i * 1.38f + parts.Any() * .25f : turn + i * Mathf.PI * 2f / huts + parts.Any() * .5f, x = center.x + Mathf.Cos(angle) * 2.75f, z = center.z + Mathf.Sin(angle) * 2.75f;
                if (!Dry(x, z) || OnTrack(z)) continue;
                parts.Hut(Foot(x, z, 0f), Quaternion.Euler(0f, -angle * Mathf.Rad2Deg + 90f + parts.Any() * 24f, 0f), .72f + .2f * parts.Any(), parts.Any() < .5f ? Clay : Timber, Thatch);
            }
        }
        Raise("Settlement", parts);
    }

    private void ObjectiveFlag(BattleSession session, int seed)
    {
        foreach (var cell in session.Map.Cells)
        {
            if (!cell.IsObjective) continue;
            Vector3 center = landLayout.GetCellCenter(cell.BattleIndex);
            float x = center.x + 1.75f, z = center.z + 1.9f;
            var parts = new BattleWorks(seed ^ cell.BattleIndex);
            Vector3 foot = Foot(x, z);
            parts.Post(foot, 4.6f, .07f, OldTimber, .12f, Quaternion.identity);
            for (int i = 0; i < 6; i++) // a banner that hangs in soft folds
                parts.Block(foot + new Vector3(.17f + i * .24f, 3.25f - i * .03f, .09f * Mathf.Sin(i * 1.5f)), new Vector3(.26f, 1.15f - i * .05f, .05f), Quaternion.Euler(0f, 18f * Mathf.Cos(i * 1.5f), 0f), new Color(.74f, .5f, .1f));
            Raise("Objective", parts);
        }
    }

    private void Piers(BattleSession session, int seed)
    {
        foreach (var cell in session.Map.Cells)
        {
            if (!cell.HasPort || cell.IsWater) continue;
            Vector2 toSea = FeatureDirection(session.Map, cell, landLayout, c => c.IsWater);
            if (toSea == Vector2.zero) continue;
            var parts = new BattleWorks(seed ^ cell.BattleIndex);
            Vector3 center = landLayout.GetCellCenter(cell.BattleIndex), way = new Vector3(toSea.x, 0f, toSea.y), side = new Vector3(way.z, 0f, -way.x);
            Quaternion turn = Quaternion.LookRotation(way, Vector3.up);
            for (float at = 1.6f; at < 8f; at += .34f)
                parts.Block(new Vector3(center.x, .5f, center.z) + way * at, new Vector3(1.7f, .1f, .3f), turn, Timber);
            for (float at = 2f; at < 8f; at += 1.4f)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 p = center + way * at + side * (.8f * s);
                    float bed = Mathf.Min(land.Height(p.x, p.z), .3f) - .3f;
                    parts.Post(new Vector3(p.x, bed, p.z), .95f - bed, .1f, OldTimber);
                }
            Raise("Pier", parts);
        }
    }

    private void ClearBattlefield()
    {
        works.Clear();
        land = null;
        landLayout = null;
        DestroyTrackedObject(worksMaterial);
        worksMaterial = null;
    }
}
