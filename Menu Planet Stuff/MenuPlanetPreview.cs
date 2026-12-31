using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// The planet in the main menu and the game setup. MenuPlanetGlobe makes it from the chosen settings,
/// MenuPlanetPreviewWorldGeneratorV2 runs that in the background, and this script shows the result: the surface, a
/// shell of clouds and a shell of air, slowly turning. It shows the character of a world, not the map of the next game.
/// </summary>
public class MenuPlanetPreview : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Renderer of the sphere. If left empty, searches children on Awake.")]
    [SerializeField] private MeshRenderer previewRenderer;
    [SerializeField] private Shader previewShader;
    [SerializeField] private Shader cloudShader;
    [SerializeField] private Shader atmosphereShader;
    [SerializeField] private MenuPlanetPreviewWorldGeneratorV2 worldGenerator;
    [SerializeField] private Light previewLight;
    [SerializeField] private Camera previewCamera;

    [Header("Rotation")]
    [SerializeField] private float rotationSpeed = 5f;
    [SerializeField] private float cloudRotationMultiplier = 1.25f;

    [Header("Light")]
    [Tooltip("Where the sun stands as seen by the camera: right, up, toward the viewer.")]
    [SerializeField] private Vector3 sunPosition = new Vector3(-0.52f, 0.42f, 0.744f);
    [SerializeField] private Color sunColor = new Color(1f, 0.97f, 0.91f, 1f);
    [SerializeField, Range(0f, 3f)] private float sunBrightness = 1.34f;
    [SerializeField, Range(0f, 2f)] private float reliefStrength = 1f;

    [Header("Clouds")]
    [SerializeField] private bool enableCloudShell = true;
    [SerializeField, Range(0f, 0.1f)] private float cloudAltitude = 0.012f;
    [SerializeField, Range(0f, 1f)] private float cloudCover = 0.40f;
    [SerializeField, Range(0f, 1f)] private float cloudOpacity = 0.82f;
    [SerializeField, Range(0f, 1f)] private float cloudShadowStrength = 0.30f;

    [Header("Atmosphere")]
    [SerializeField] private bool enableAtmosphereShell = true;
    [SerializeField, Range(1.01f, 1.15f)] private float atmosphereShellScale = 1.06f;
    [SerializeField, Range(0f, 3f)] private float atmosphereBrightness = 0.75f;

    [Header("HDRP Post-Processing")]
    [SerializeField] private bool enableBloom = true;
    [SerializeField] private float bloomThreshold = 0.9f;
    [SerializeField, Range(0f, 2f)] private float bloomIntensity = 0.25f;

    [Header("Mesh")]
    [SerializeField, Range(0, 6)] private int icosphereSubdivisions = 5;

    [Header("World")]
    [SerializeField, Range(0f, 1f)] private float temperature = 0.5f;
    [SerializeField, Range(0f, 1f)] private float moisture = 0.5f;
    [Tooltip("0 = normal world, 0.5 = infernal, 1 = demonic")]
    [SerializeField, Range(0f, 1f)] private float mapStyle = 0f;
    [SerializeField] private float seed = 0f;
    [SerializeField] private bool randomizeSeed = true;
    [SerializeField] private float basePlanetScale = 1f;

    [Header("Space Background")]
    [Tooltip("Optional material to use for a space/star background behind the preview sphere.")]
    [SerializeField] private Material spaceBackgroundMaterial;
    [SerializeField] private bool createBackgroundQuad = true;

    public bool HasGeneratedWorldTextures => worldGenerator != null && worldGenerator.IsReady;

    private int landPreset = 2, terrainPreset = 2, waterwaysPreset = 1;
    private bool hasStoredRandomSeed;
    private Material surface, clouds, air;
    private GameObject cloudShell, airShell, backgroundQuad;
    private Vector3 surfaceScale = Vector3.one;

    private static readonly int SurfaceTex = Shader.PropertyToID("_SurfaceTex"), ReliefTex = Shader.PropertyToID("_ReliefTex"), CloudTex = Shader.PropertyToID("_CloudTex");
    private static readonly int SunDirection = Shader.PropertyToID("_SunDirection"), SunColor = Shader.PropertyToID("_SunColor"), Brightness = Shader.PropertyToID("_Brightness");
    private static readonly int ReliefStrength = Shader.PropertyToID("_ReliefStrength"), CloudDensity = Shader.PropertyToID("_CloudDensity"), CloudShadowStrength = Shader.PropertyToID("_CloudShadowStrength");
    private static readonly int CloudAltitude = Shader.PropertyToID("_CloudAltitude"), CloudColor = Shader.PropertyToID("_CloudColor"), EmberStrength = Shader.PropertyToID("_EmberStrength");
    private static readonly int AtmosphereColor = Shader.PropertyToID("_AtmosphereColor"), AtmosphereIntensity = Shader.PropertyToID("_AtmosphereIntensity"), ShellScale = Shader.PropertyToID("_ShellScale");
    private static readonly int WorldToClouds = Shader.PropertyToID("_WorldToClouds"), Painted = Shader.PropertyToID("_Painted");

    // ---------------------------------------------------------------- lifecycle

    private void Awake()
    {
        if (previewRenderer == null) previewRenderer = GetComponentInChildren<MeshRenderer>();
        if (previewCamera == null) previewCamera = GetComponentInChildren<Camera>(true);
        if (worldGenerator == null && !TryGetComponent(out worldGenerator)) worldGenerator = gameObject.AddComponent<MenuPlanetPreviewWorldGeneratorV2>();
        if (previewRenderer == null) { Debug.LogWarning("[MenuPlanetPreview] No MeshRenderer found."); return; }
        if (randomizeSeed) seed = Random.Range(0f, 10000f);

        surface = MakeMaterial(previewShader, "Custom/MenuPlanetPreview", (int)RenderQueue.Geometry);
        previewRenderer.sharedMaterial = surface;
        previewRenderer.shadowCastingMode = ShadowCastingMode.Off;
        surfaceScale = previewRenderer.transform.localScale;
        if (previewRenderer.TryGetComponent(out MeshFilter filter)) filter.sharedMesh = IcoSphere(icosphereSubdivisions);

        if (enableCloudShell) cloudShell = MakeShell("_CloudShell", clouds = MakeMaterial(cloudShader, "Custom/MenuPlanetClouds", (int)RenderQueue.Transparent), icosphereSubdivisions);
        if (enableAtmosphereShell) airShell = MakeShell("_AtmosphereShell", air = MakeMaterial(atmosphereShader, "Custom/MenuPlanetAtmosphere", (int)RenderQueue.Transparent + 1), 4);
        SetPlanetScaleMultiplier(1f);
        SetupSpaceBackground();
        SetupPostProcessing();

        worldGenerator.Finished += ShowWorld;
        ApplyLook();
        RequestWorld(true);
    }

    private void OnDestroy()
    {
        if (worldGenerator != null) worldGenerator.Finished -= ShowWorld;
        if (surface != null) Destroy(surface);
        if (clouds != null) Destroy(clouds);
        if (air != null) Destroy(air);
    }

    private void OnValidate()
    {
        if (!Application.isPlaying || surface == null) return;
        ApplyLook();
        RequestWorld();
    }

    private void Update()
    {
        if (previewRenderer == null) return;
        previewRenderer.transform.Rotate(Vector3.up, -rotationSpeed * Time.deltaTime, Space.Self);
        if (cloudShell == null) return;
        cloudShell.transform.Rotate(Vector3.up, -rotationSpeed * cloudRotationMultiplier * Time.deltaTime, Space.Self);
        if (surface != null) surface.SetMatrix(WorldToClouds, cloudShell.transform.worldToLocalMatrix);
    }

    private void LateUpdate()
    {
        if (backgroundQuad != null && previewCamera != null)
            backgroundQuad.transform.rotation = Quaternion.LookRotation(previewCamera.transform.position - backgroundQuad.transform.position);
    }

    // ---------------------------------------------------------------- world

    private void RequestWorld(bool atOnce = false)
    {
        if (worldGenerator == null) return;
        worldGenerator.Show(new MenuPlanetGlobe.Settings
        {
            seed = seed, land = landPreset, terrain = terrainPreset, waterways = waterwaysPreset,
            temperature = temperature, moisture = moisture, style = mapStyle,
        }, atOnce);
    }

    private void ShowWorld()
    {
        if (surface == null) return;
        surface.SetTexture(SurfaceTex, worldGenerator.Surface);
        surface.SetTexture(ReliefTex, worldGenerator.Relief);
        surface.SetTexture(CloudTex, worldGenerator.Clouds);
        surface.SetFloat(Painted, 1f);
        if (clouds != null) clouds.SetTexture(CloudTex, worldGenerator.Clouds);
        ApplyLook(); // clouds and air change together with the ground below them
    }

    private void ApplyLook()
    {
        float infernal = Mathf.Clamp01((mapStyle - 0.2f) / 0.3f), demonic = Mathf.Clamp01((mapStyle - 0.7f) / 0.3f);
        Vector3 sun = sunPosition;
        if (previewCamera != null)
        {
            Transform view = previewCamera.transform;
            sun = view.right * sunPosition.x + view.up * sunPosition.y - view.forward * sunPosition.z;
        }
        sun.Normalize();
        float cover = HasGeneratedWorldTextures ? Mathf.Clamp01(cloudCover + (moisture - 0.5f) * 0.26f - infernal * 0.05f) : 0f;
        Color airColor = Color.Lerp(new Color(0.30f, 0.55f, 1f), new Color(0.46f, 0.58f, 0.86f), Mathf.Clamp01((temperature - 0.67f) / 0.33f));
        airColor = Color.Lerp(airColor, new Color(1f, 0.32f, 0.10f), infernal);
        airColor = Color.Lerp(airColor, new Color(0.85f, 0.08f, 0.12f), demonic);

        if (surface != null)
        {
            surface.SetVector(SunDirection, sun);
            surface.SetColor(SunColor, sunColor);
            surface.SetFloat(Brightness, sunBrightness);
            surface.SetFloat(ReliefStrength, reliefStrength);
            surface.SetFloat(CloudDensity, cover);
            surface.SetFloat(CloudShadowStrength, enableCloudShell ? cloudShadowStrength : 0f);
            surface.SetColor(AtmosphereColor, airColor);
        }
        if (clouds != null)
        {
            Color white = Color.Lerp(Color.Lerp(Color.white, new Color(0.20f, 0.16f, 0.15f), infernal), new Color(0.13f, 0.06f, 0.06f), demonic);
            white.a = cloudOpacity;
            clouds.SetVector(SunDirection, sun);
            clouds.SetColor(SunColor, sunColor);
            clouds.SetColor(CloudColor, white);
            clouds.SetFloat(CloudDensity, cover);
            clouds.SetFloat(CloudAltitude, cloudAltitude);
            clouds.SetFloat(EmberStrength, infernal * 0.35f);
        }
        if (air != null)
        {
            air.SetVector(SunDirection, sun);
            air.SetColor(AtmosphereColor, airColor);
            air.SetFloat(AtmosphereIntensity, atmosphereBrightness);
            air.SetFloat(ShellScale, atmosphereShellScale);
        }
    }

    // ---------------------------------------------------------------- settings from the menu

    /// <summary>Order of the land presets: Archipelago, Islands, Standard, Large Continents, Pangaea, Terrestrial.</summary>
    public void SetLandPreset(int preset) { if (Change(ref landPreset, Mathf.Clamp(preset, 0, 5))) RequestWorld(); }

    /// <summary>0 = flat to 4 = alpine</summary>
    public void SetTerrainRoughnessPreset(int preset) { if (Change(ref terrainPreset, Mathf.Clamp(preset, 0, 4))) RequestWorld(); }

    /// <summary>0 = sparse, 1 = standard, 2 = abundant</summary>
    public void SetWaterwaysPreset(int preset) { if (Change(ref waterwaysPreset, Mathf.Clamp(preset, 0, 2))) RequestWorld(); }

    /// <summary>0 = frozen, 0.4 = temperate, 1 = scorching</summary>
    public void SetTemperature(float value) { if (Change(ref temperature, Mathf.Clamp01(value))) RequestWorld(); }

    /// <summary>0 = desert, 0.4 = standard, 1 = oceanic</summary>
    public void SetMoisture(float value) { if (Change(ref moisture, Mathf.Clamp01(value))) RequestWorld(); }

    /// <summary>0 = normal, 0.5 = infernal, 1 = demonic</summary>
    public void SetMapStyle(float value) { if (Change(ref mapStyle, Mathf.Clamp01(value))) RequestWorld(); }

    public void SetWorldSeed(int worldSeed, bool randomSeed, bool forceReroll = false)
    {
        float next = seed;
        randomizeSeed = randomSeed;
        if (!randomSeed)
        {
            next = Mathf.Abs(worldSeed % 100000);
            hasStoredRandomSeed = false;
        }
        else if (!hasStoredRandomSeed || forceReroll)
        {
            next = Random.Range(0f, 10000f);
            hasStoredRandomSeed = true;
        }
        if (Change(ref seed, next)) RequestWorld();
    }

    public void RandomizePreviewSeed() => SetWorldSeed(Mathf.RoundToInt(seed), true, true);

    public void SetPlanetScaleMultiplier(float multiplier)
    {
        float scale = basePlanetScale * Mathf.Clamp(multiplier, 0.75f, 1.35f);
        if (previewRenderer != null) previewRenderer.transform.localScale = surfaceScale * scale;
        if (cloudShell != null) cloudShell.transform.localScale = surfaceScale * scale;
        if (airShell != null) airShell.transform.localScale = surfaceScale * scale * atmosphereShellScale;
    }

    private static bool Change(ref int value, int next) { if (value == next) return false; value = next; return true; }
    private static bool Change(ref float value, float next) { if (Mathf.Approximately(value, next)) return false; value = next; return true; }

    // ---------------------------------------------------------------- setup

    private static Material MakeMaterial(Shader shader, string label, int queue)
    {
        if (shader == null) shader = Shader.Find(label);
        if (shader == null) { Debug.LogError($"[MenuPlanetPreview] Shader '{label}' not found."); return null; }
        return new Material(shader) { name = label, renderQueue = queue, hideFlags = HideFlags.DontSave };
    }

    private GameObject MakeShell(string label, Material material, int subdivisions)
    {
        if (material == null) return null;
        var shell = new GameObject(label) { layer = previewRenderer.gameObject.layer };
        shell.transform.SetParent(previewRenderer.transform.parent, false);
        shell.transform.SetLocalPositionAndRotation(previewRenderer.transform.localPosition, previewRenderer.transform.localRotation);
        shell.AddComponent<MeshFilter>().sharedMesh = IcoSphere(subdivisions);
        var renderer = shell.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return shell;
    }

    private void SetupPostProcessing()
    {
        if (previewCamera == null) return;
        if (previewCamera.TryGetComponent(out HDAdditionalCameraData data))
        {
            data.customRenderingSettings = true;
            FrameSettingsOverrideMask mask = data.renderingPathCustomFrameSettingsOverrideMask;
            mask.mask[(uint)FrameSettingsField.Postprocess] = true;
            data.renderingPathCustomFrameSettingsOverrideMask = mask;
            FrameSettings settings = data.renderingPathCustomFrameSettings;
            settings.SetEnabled(FrameSettingsField.Postprocess, true);
            data.renderingPathCustomFrameSettings = settings;
        }
        var volume = previewCamera.gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 100;
        volume.profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var bloom = volume.profile.Add<Bloom>(true);
        bloom.threshold.Override(bloomThreshold);
        bloom.intensity.Override(enableBloom ? bloomIntensity : 0f);
        bloom.scatter.Override(0.6f);
        var exposure = volume.profile.Add<Exposure>(true);
        exposure.mode.Override(ExposureMode.Fixed);
        exposure.fixedExposure.Override(0f);
        // The shader already gives the final colors. The look of the campaign map would wash them out.
        volume.profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.None);
        var grade = volume.profile.Add<ColorAdjustments>(true);
        grade.postExposure.Override(0f); grade.contrast.Override(0f); grade.saturation.Override(0f); grade.hueShift.Override(0f); grade.colorFilter.Override(Color.white);
    }

    private void SetupSpaceBackground()
    {
        if (!createBackgroundQuad || spaceBackgroundMaterial == null || previewCamera == null) return;
        backgroundQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        backgroundQuad.name = "MenuPlanetPreview_SpaceBackground";
        backgroundQuad.layer = previewRenderer.gameObject.layer;
        backgroundQuad.transform.SetParent(transform, false);
        Bounds bounds = previewRenderer.bounds;
        float extent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        Vector3 forward = (bounds.center - previewCamera.transform.position).normalized;
        backgroundQuad.transform.position = bounds.center + forward * (extent + 1.5f);
        backgroundQuad.transform.localScale = new Vector3(extent * 6f, extent * 6f, 1f);
        backgroundQuad.GetComponent<MeshRenderer>().sharedMaterial = spaceBackgroundMaterial;
        if (backgroundQuad.TryGetComponent(out Collider hit)) Destroy(hit);
    }

    // ---------------------------------------------------------------- sphere of even triangles

    private static readonly Dictionary<int, Mesh> Spheres = new Dictionary<int, Mesh>();

    private static Mesh IcoSphere(int subdivisions)
    {
        subdivisions = Mathf.Clamp(subdivisions, 0, 6);
        if (Spheres.TryGetValue(subdivisions, out Mesh known) && known != null) return known;
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        var vertices = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
        };
        for (int i = 0; i < vertices.Count; i++) vertices[i] = vertices[i].normalized;
        var faces = new List<int>
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };
        var halves = new Dictionary<long, int>();
        int Half(int a, int b)
        {
            long key = ((long)Mathf.Min(a, b) << 32) + Mathf.Max(a, b);
            if (halves.TryGetValue(key, out int index)) return index;
            index = vertices.Count;
            vertices.Add((vertices[a] + vertices[b]).normalized);
            halves[key] = index;
            return index;
        }
        for (int s = 0; s < subdivisions; s++)
        {
            var finer = new List<int>(faces.Count * 4);
            halves.Clear();
            for (int i = 0; i < faces.Count; i += 3)
            {
                int a = faces[i], b = faces[i + 1], c = faces[i + 2], ab = Half(a, b), bc = Half(b, c), ca = Half(c, a);
                finer.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            faces = finer;
        }
        var mesh = new Mesh { name = "Menu Planet Sphere", hideFlags = HideFlags.DontSave, indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(vertices);
        mesh.SetNormals(vertices);
        mesh.SetTriangles(faces, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 3f);
        Spheres[subdivisions] = mesh;
        return mesh;
    }
}
