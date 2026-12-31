using System.Collections.Generic;
using UnityEngine;

/// <summary>Immutable, presentation-only mapping from battle cells to local tactical space.</summary>
public sealed class BattleBoardLayout
{
    /// <summary>World units per board unit. Hard-coded presentation sizes are authored at 1 and multiplied by this.</summary>
    public const float Scale = 3f;
    public const float HexRadius = 1.35f * Scale;
    public const float ElevationStep = 0.42f * Scale;
    public const float GroundReliefStrength = .12f * Scale;
    private readonly Vector3[] centers;
    private readonly List<Vector2> levelGround = new();
    private BattleMap map;
    private float reliefPhase;
    private bool rollingGround;
    public bool HasRollingGround => rollingGround;
    /// <summary>The open country of a battle on land or at a coast. Boards without it are made of separate cells.</summary>
    public BattleGround Ground;
    public Bounds Bounds { get; private set; }

    private BattleBoardLayout(int count) { centers = new Vector3[count]; }
    public Vector3 GetCellCenter(int index) => index >= 0 && index < centers.Length ? centers[index] : Vector3.zero;

    public Vector3 GetUnitPosition(BattleSession session, BattleUnitState unit)
    {
        if (session == null || unit == null) return Vector3.zero;
        Vector3 p = GetCellCenter(unit.CellIndex);
        p.y += DomainHeight(unit.Domain, unit.DepthBand);
        if (unit.Domain == BattleDomain.Land) p.y = Ground != null ? Ground.Footing(p.x, p.z) : p.y + GetGroundRelief(unit.CellIndex, p);
        return p;
    }

    /// <summary>Height a unit on its way across the board stands at, in a scale that has no steps between cells.</summary>
    public float GetPathHeight(Vector3 position) => Ground != null ? Ground.Footing(position.x, position.z) : GetGroundRelief(position);

    public float GetGroundRelief(Vector3 position)
    {
        if (!rollingGround) return 0f;
        float r = position.z / (HexRadius * 1.5f);
        float q = position.x / (HexRadius * Mathf.Sqrt(3f)) - r * .5f;
        float s = -q - r;
        int iq = Mathf.RoundToInt(q), ir = Mathf.RoundToInt(r), isRounded = Mathf.RoundToInt(s);
        float dq = Mathf.Abs(iq - q), dr = Mathf.Abs(ir - r), ds = Mathf.Abs(isRounded - s);
        if (dq > dr && dq > ds) iq = -ir - isRounded;
        else if (dr > ds) ir = -iq - isRounded;
        return map.TryGetBattleIndex(iq, ir, out int index) ? GetGroundRelief(index, position) : 0f;
    }

    public float GetGroundRelief(int cellIndex, Vector3 position)
    {
        if (Ground != null && cellIndex >= 0 && cellIndex < centers.Length)
            return Ground.Height(position.x, position.z) - centers[cellIndex].y - BattleCellView.GroundSurfaceOffset;
        if (!rollingGround || cellIndex < 0 || cellIndex >= centers.Length) return 0f;
        Vector3 center = centers[cellIndex];
        Vector3 local = position - center;
        float angle = Mathf.Repeat(Mathf.Atan2(local.z, local.x) * Mathf.Rad2Deg - 30f, 360f);
        int sector = Mathf.FloorToInt(angle / 60f);
        float a = (sector * 60f + 30f) * Mathf.Deg2Rad;
        float b = a + Mathf.PI / 3f;
        Vector3 cornerA = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * HexRadius;
        Vector3 cornerB = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * HexRadius;
        float determinant = cornerA.x * cornerB.z - cornerA.z * cornerB.x;
        float u = (local.x * cornerB.z - local.z * cornerB.x) / determinant;
        float v = (cornerA.x * local.z - cornerA.z * local.x) / determinant;
        // Match the rendered triangle fan, rather than placing props on a different curved surface.
        return (1f - u - v) * SampleRollingGround(center)
             + u * SampleRollingGround(center + cornerA) + v * SampleRollingGround(center + cornerB);
    }

    private float SampleRollingGround(Vector3 position)
    {
        float mask = 1f;
        var point = new Vector2(position.x, position.z);
        foreach (var level in levelGround)
        {
            float distance = Vector2.Distance(point, level);
            if (distance <= HexRadius + .001f) return 0f;
            mask = Mathf.Min(mask, Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(HexRadius, HexRadius * 2f, distance)));
        }
        float x = position.x / (HexRadius * 5f), z = position.z / (HexRadius * 5f);
        return GroundReliefStrength * mask * (
            Mathf.Sin(x + reliefPhase) * Mathf.Cos(z * .7f + reliefPhase) * .75f
            + Mathf.Sin((x + z) / .65f - reliefPhase) * .25f);
    }

    internal Vector3 GetGroundNormal(Vector3 position)
    {
        if (!rollingGround) return Vector3.up;
        float step = HexRadius * .01f;
        Vector3 dx = Vector3.right * step, dz = Vector3.forward * step;
        return new Vector3(SampleRollingGround(position - dx) - SampleRollingGround(position + dx),
            step * 2f, SampleRollingGround(position - dz) - SampleRollingGround(position + dz)).normalized;
    }

    public static float DomainHeight(BattleDomain domain, BattleDepthBand depth) => Scale * domain switch
    {
        BattleDomain.Underwater => depth == BattleDepthBand.Deep ? -0.8f : -0.35f,
        BattleDomain.Air => 2.2f,
        BattleDomain.Orbit => 4.2f,
        BattleDomain.Space => 0.45f,
        _ => 0.12f,
    };

    public static BattleBoardLayout Build(BattleSession session)
    {
        var map = session.Map;
        var result = new BattleBoardLayout(map.CellCount)
        {
            map = map,
            rollingGround = session.Theater == BattleTheater.PlanetaryJoint,
            reliefPhase = (session.RandomSeed & 65535) * (Mathf.PI * 2f / 65536f)
        };
        for (int i = 0; i < map.CellCount; i++)
        {
            var cell = map.Cells[i];
            // Pointy-top axial layout. Campaign coordinates deliberately play no part.
            float x = HexRadius * Mathf.Sqrt(3f) * (cell.LocalQ + cell.LocalR * .5f);
            float z = HexRadius * 1.5f * cell.LocalR;
            result.centers[i] = new Vector3(x, cell.ElevationLevel * ElevationStep, z);
            if (cell.IsWater || cell.HasRiver || cell.HasBeach)
                result.levelGround.Add(new Vector2(x, z));
        }
        result.CalculateBounds();
        return result;
    }

    private static void EmbedTopology(BattleMap map, Vector3[] output)
    {
        var placed = new bool[map.CellCount]; var queue = new Queue<int>();
        if (map.CellCount == 0) return; placed[0] = true; queue.Enqueue(0);
        Vector3[] directions = { new(2.34f,0,0), new(1.17f,0,2.03f), new(-1.17f,0,2.03f), new(-2.34f,0,0), new(-1.17f,0,-2.03f), new(1.17f,0,-2.03f) };
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue(); var neighbors = map.Cells[cell].NeighborIndices ?? System.Array.Empty<int>();
            for (int i = 0; i < neighbors.Length; i++) if (!placed[neighbors[i]])
            { placed[neighbors[i]] = true; output[neighbors[i]] = output[cell] + directions[i % 6]; queue.Enqueue(neighbors[i]); }
        }
    }

    private void CalculateBounds()
    {
        // Bounds is a struct: growing it through the property would only change a temporary copy.
        var bounds = centers.Length == 0 ? new Bounds(Vector3.zero, Vector3.one) : new Bounds(centers[0], Vector3.zero);
        for (int i = 0; i < centers.Length; i++) bounds.Encapsulate(centers[i]);
        bounds.Expand(new Vector3(HexRadius * 2f, ElevationStep * 2f, HexRadius * 2f));
        Bounds = bounds;
    }
}
