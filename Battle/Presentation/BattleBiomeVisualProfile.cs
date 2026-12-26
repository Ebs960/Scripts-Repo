using UnityEngine;

[CreateAssetMenu(menuName="Battle/Biome Visual Profile",fileName="Battle Biome Visual Profile")]
public sealed class BattleBiomeVisualProfile : ScriptableObject
{
    public Biome biome;
    [Header("Ground (optional override)")] public BiomeVisualData biomeVisualOverride;
    [Header("Vegetation and Props")]
    public GameObject[] treePrefabs;
    public GameObject[] grassPrefabs;
    public GameObject[] bushPrefabs;
    public GameObject[] rockPrefabs;
    public GameObject[] environmentalPropPrefabs;
    [Tooltip("When an art array is empty, allow the renderer to create a restrained, material-coloured primitive instead of leaving the battlefield bare.")]
    public bool allowProceduralFallback = true;
    [Header("Fallback Palette")]
    public Color foliageColor = new(.22f,.38f,.14f,1f);
    public Color grassColor = new(.3f,.46f,.18f,1f);
    public Color rockColor = new(.38f,.36f,.32f,1f);
    public Color clutterColor = new(.34f,.27f,.17f,1f);
    [Header("Feature Props")]
    public GameObject[] softCoverPrefabs;
    public GameObject[] hardCoverPrefabs;
    public GameObject[] portPrefabs;
    [Header("Base Density (times the maximum = average per open cell)")]
    [Range(0f,1f)] public float treeDensity=.05f;
    [Range(0f,1f)] public float grassDensity=.5f;
    [Range(0f,1f)] public float bushDensity=.08f;
    [Range(0f,1f)] public float rockDensity=.12f;
    [Range(0f,1f)] public float propDensity=.04f;
    [Header("Maximum Instances Per Cell")]
    [Min(0)] public int maximumTrees=3;
    [Min(0)] public int maximumGrassClumps=14;
    [Min(0)] public int maximumBushes=2;
    [Min(0)] public int maximumRocks=2;
    [Min(0)] public int maximumProps=1;
    [Header("Feature Multipliers")]
    [Tooltip("Forest cells should clearly read as forest while open ground stays clean, so this is large.")]
    [Min(0f)] public float forestTreeMultiplier=14f;
    [Min(0f)] public float forestBushMultiplier=4f;
    [Min(0f)] public float mountainRockMultiplier=2f;
    [Min(0f)] public float mountainVegetationMultiplier=.5f;
    [Header("Scale Variation")]
    public Vector2 treeScaleRange=new(.85f,1.15f);
    public Vector2 grassScaleRange=new(.8f,1.2f);
    public Vector2 bushScaleRange=new(.8f,1.2f);
    public Vector2 rockScaleRange=new(.75f,1.25f);
    public Vector2 propScaleRange=new(.9f,1.1f);
    [Header("Placement")]
    [Min(0f)] public float unitClearRadius=.85f;
    [Range(0f,.9f)] public float edgePadding=.06f;
    [Range(0f,1f)] public float riverClearHalfWidth=.2f;
    [Header("Elevation (x = elevation 0..3)")]
    public AnimationCurve vegetationByElevation=AnimationCurve.Linear(0f,1f,3f,.25f);
    public AnimationCurve rockByElevation=AnimationCurve.Linear(0f,.5f,3f,2f);

    private void OnValidate()
    {
        treeScaleRange=ValidateRange(treeScaleRange);grassScaleRange=ValidateRange(grassScaleRange);
        bushScaleRange=ValidateRange(bushScaleRange);rockScaleRange=ValidateRange(rockScaleRange);propScaleRange=ValidateRange(propScaleRange);
        if(biomeVisualOverride!=null&&biomeVisualOverride.surfaceFamily==null)Debug.LogWarning($"[{name}] Ground override has no SurfaceFamilyData; campaign biome ground will be used as a fallback.",this);
        if(biome==Biome.Any)Debug.LogWarning($"[{name}] Select a concrete biome; Biome.Any is not rendered by generated battle cells.",this);
    }
    private static Vector2 ValidateRange(Vector2 value){value.x=Mathf.Max(.01f,value.x);value.y=Mathf.Max(value.x,value.y);return value;}
}
