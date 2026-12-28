using UnityEngine;

[CreateAssetMenu(menuName = "Terrain/Forest Visual Profile", fileName = "Forest Visual Profile")]
public sealed class ForestVisualProfile : ScriptableObject
{
    [Header("Resource")]
    public ResourceData resource;

    [Header("Optional Authored Tree Prefabs")]
    [Tooltip("Leave empty until authored tree models are ready. Procedural meshes are used in the meantime.")]
    public GameObject deciduousTreePrefab;
    [Tooltip("Leave empty until authored tree models are ready. Procedural meshes are used in the meantime.")]
    public GameObject coniferTreePrefab;

    [Header("Procedural Distribution")]
    [Min(0)] public int treesPerTileMinimum = 5;
    [Min(0)] public int treesPerTileMaximum = 8;
    [Range(0.1f, 0.9f)] public float spreadRadius = 0.62f;
    [Min(0f)] public float groundOffset = 0.015f;
    [Min(0.01f)] public float minimumScale = 0.75f;
    [Min(0.01f)] public float maximumScale = 1.25f;
    public int seedSalt = 17431;

    [Header("Procedural Appearance")]
    public Material barkMaterial;
    public Material foliageMaterial;
    public Color barkTint = new Color(0.27f, 0.15f, 0.075f, 1f);
    public Color foliageTint = new Color(0.12f, 0.31f, 0.12f, 1f);
}
