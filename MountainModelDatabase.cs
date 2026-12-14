using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Terrain/Mountain Model Database", fileName = "MountainModelDatabase")]
public class MountainModelDatabase : ScriptableObject
{
    [Serializable]
    public sealed class MountainModelEntry
    {
        public string assetId;
        [Tooltip("One centered hex-piece prefab. All open/connected boundary vertices must match the database's other pieces.")]
        public GameObject prefab;
        [Tooltip("Canonical mask: Isolated 0; Endpoint 1; Sharp Bend 3; Gentle Bend 5; Straight 9; Fan 7; Asymmetric A 11; Asymmetric B 19; Three-Way 21; Broad 15; Irregular 23; Four-Way 27; Perimeter 31; Interior 63. Bit 0 is the first displayed digit.")]
        [Range(0, 63)] public int canonicalAdjacencyMask;
        [Min(0.001f), Tooltip("Full normalized width across opposite hex edges; prefab root rotation and scale should be identity/one.")]
        public float authoredReferenceHexWidth = 1f;
        public float authoredReferenceBaseElevation;
        [Min(0f)] public float placementWeight = 1f;
        [Min(0f)] public float interiorHeightVariation;
        public Material[] materialOverrides;
    }

    public struct RotatedModel
    {
        public MountainModelEntry Entry;
        public int RotationSteps;
    }

    [SerializeField] private List<MountainModelEntry> entries = new List<MountainModelEntry>();
    [NonSerialized] private List<RotatedModel>[] lookup;

    public IReadOnlyList<MountainModelEntry> Entries => entries;

    public IReadOnlyList<RotatedModel> GetModelsForMask(int mask)
    {
        EnsureLookup();
        return lookup[mask & 63];
    }

    private void EnsureLookup()
    {
        if (lookup != null) return;
        lookup = new List<RotatedModel>[64];
        for (int mask = 0; mask < lookup.Length; mask++)
            lookup[mask] = new List<RotatedModel>();

        if (entries == null) return;
        foreach (MountainModelEntry entry in entries)
        {
            if (entry == null || entry.prefab == null || string.IsNullOrWhiteSpace(entry.assetId) ||
                entry.authoredReferenceHexWidth <= 0f || entry.placementWeight <= 0f)
                continue;

            int canonical = entry.canonicalAdjacencyMask & 63;
            for (int rotation = 0; rotation < 6; rotation++)
            {
                int rotated = RotateMask(canonical, rotation);
                lookup[rotated].Add(new RotatedModel { Entry = entry, RotationSteps = rotation });
            }
        }
    }

    public static int RotateMask(int mask, int clockwiseSteps)
    {
        int steps = ((clockwiseSteps % 6) + 6) % 6;
        int result = mask & 63;
        for (int i = 0; i < steps; i++)
            result = ((result << 1) & 63) | ((result >> 5) & 1);
        return result;
    }

    private void OnValidate()
    {
        lookup = null;
        if (entries == null) return;
        foreach (MountainModelEntry entry in entries)
        {
            if (entry == null) continue;
            entry.canonicalAdjacencyMask &= 63;
            entry.authoredReferenceHexWidth = Mathf.Max(0.001f, entry.authoredReferenceHexWidth);
            entry.placementWeight = Mathf.Max(0f, entry.placementWeight);
        }
    }
}
