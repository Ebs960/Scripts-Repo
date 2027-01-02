using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The rain or the blizzard one sees and hears over the campaign map while <see cref="Weather"/> says so. All drops and flakes are
/// one mesh; its shader lets them fall through a box around the point the camera looks at. Decoration only.
/// </summary>
[DisallowMultipleComponent]
public sealed class SpringRainEffect : MonoBehaviour
{
    [Tooltip("It disappears when the camera is this far above the sea.")]
    [Min(10f)] public float highestView = 130f;
    [Range(0f, 1f)] public float loudness = 0.2f;
    [Tooltip("Color of the drops; the last value is how dense they are.")]
    public Color drops = new Color(0.72f, 0.80f, 0.90f, 0.30f);

    [Tooltip("Color of the snow a blizzard drives along; the last value is how dense it is.")]
    public Color snow = new Color(0.95f, 0.97f, 1f, 0.55f);
    [Range(0f, 1f)] public float windLoudness = 0.3f;

    private const int Drops = 2600, Flakes = 6500; // the drops of the rain are the first of the flakes
    private const float FadeSeconds = 2.5f;
    private static readonly int BoxId = Shader.PropertyToID("_RainBox"), HeightId = Shader.PropertyToID("_RainHeight"), EyeId = Shader.PropertyToID("_RainEye"),
        ColorId = Shader.PropertyToID("_RainColor"), FallId = Shader.PropertyToID("_RainFall"), ShapeId = Shader.PropertyToID("_RainShape");

    private HexMapChunkManager map;
    private Material material;
    private Mesh mesh;
    private AudioSource voice;
    private AudioClip rush, howl;
    private bool snows; // what is shown now; it only changes while nothing is to be seen
    private float shown, over = 1f, nextLook, fallen;

    private void Awake() => map = GetComponent<HexMapChunkManager>();

    private void OnDisable()
    {
        if (voice != null) voice.Stop();
    }

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (mesh != null) Destroy(mesh);
        if (rush != null) Destroy(rush);
        if (howl != null) Destroy(howl);
    }

    private void LateUpdate()
    {
        Camera view = Camera.main;
        bool rains = map != null && map.IsBuilt && map.Grid != null && map.PlanetGenerator != null && view != null && view.cullingMask != 0
            && Weather.On(map.PlanetGenerator.planetIndex) != WeatherKind.Clear
            && (GameManager.Instance == null || GameManager.Instance.currentPlanetIndex == map.PlanetGenerator.planetIndex)
            && map.CurrentTerrainLayer == GameManager.PlanetLayerType.Surface
            && !(BattleManager.Instance != null && BattleManager.Instance.IsBattleActive && BattleManager.Instance.ActiveBattleIsShown);
        if (!rains && shown <= 0f) return;
        if (view == null || map == null || map.PlanetGenerator == null) { shown = 0f; Hear(0f); return; }
        bool wantsSnow = Weather.On(map.PlanetGenerator.planetIndex) == WeatherKind.Blizzard;
        if (rains && wantsSnow != snows)
        {
            if (shown <= 0f) { snows = wantsSnow; nextLook = 0f; }
            else rains = false;
        }

        float sea = map.PlanetGenerator.SeaLevelWorldY, above = view.transform.position.y - sea;
        Vector3 forward = view.transform.forward;
        if (above <= 0f || above > highestView || forward.y > -0.1f) rains = false;
        Vector3 middle = forward.y > -0.1f ? view.transform.position : view.transform.position - forward * (above / forward.y);
        if (Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + 0.4f;
            Vector3 local = map.transform.InverseTransformPoint(middle);
            local.x = Mathf.Repeat(local.x + map.MapWidth * 0.5f, map.MapWidth) - map.MapWidth * 0.5f;
            int tile = map.Grid.GetTileAtPosition(local);
            var data = tile >= 0 ? (TileSystem.GetForPlanet(map.PlanetGenerator.planetIndex) ?? TileSystem.Instance)?.GetTileData(tile) : null;
            over = data == null || !data.isLand && snows || (snows ? Weather.SnowsIn(data.biome) : Weather.RainsIn(data.biome)) ? 1f : 0.12f; // a few drops are lost over deserts
        }
        shown = Mathf.MoveTowards(shown, rains ? over : 0f, Time.deltaTime / FadeSeconds);
        Hear(shown * (1f - 0.6f * Mathf.InverseLerp(20f, highestView, above)));
        if (shown <= 0f || !Prepare()) return;

        // The box reaches from the ground to just below the camera and is as wide as what can be seen.
        float width = Mathf.Clamp(above * 2.1f, 34f, 190f);
        fallen += Time.deltaTime;
        material.SetVector(BoxId, new Vector4(middle.x - width * 0.5f, sea - 0.5f, middle.z - width * 0.5f, width));
        material.SetFloat(HeightId, above * 0.92f);
        material.SetVector(EyeId, view.transform.position);
        material.SetVector(FallId, snows ? new Vector4(24f, 9f, 7f, fallen) : new Vector4(2.6f, 30f, 1.1f, fallen));
        material.SetVector(ShapeId, snows ? new Vector4(2.1f, 0.55f) : Vector4.one);
        Color color = snows ? snow : drops;
        color.a *= Mathf.SmoothStep(0f, 1f, shown);
        material.SetColor(ColorId, color);
        Graphics.RenderMesh(new RenderParams(material)
        {
            layer = map.gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            worldBounds = new Bounds(middle + Vector3.up * (above * 0.5f), new Vector3(width, above + 2f, width)),
        }, mesh, snows ? 1 : 0, Matrix4x4.identity);
    }

    private bool Prepare()
    {
        if (material != null) return true;
        var shader = Resources.Load<Shader>("CampaignRain");
        if (shader == null || !shader.isSupported) return false;
        material = new Material(shader) { name = "Campaign Rain", hideFlags = HideFlags.DontSave };
        // Every corner of a drop holds the drop's place in the box; the shader does the rest.
        var random = new System.Random(4711);
        var places = new Vector3[Flakes * 4];
        var corners = new Vector4[Flakes * 4];
        var triangles = new int[Flakes * 6];
        for (int i = 0; i < Flakes; i++)
        {
            var place = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            float size = 0.7f + 0.6f * (float)random.NextDouble(), speed = 0.85f + 0.3f * (float)random.NextDouble();
            for (int c = 0; c < 4; c++)
            {
                places[i * 4 + c] = place;
                corners[i * 4 + c] = new Vector4(c % 2 == 0 ? -1f : 1f, c < 2 ? 0f : 1f, size, speed);
            }
            int v = i * 4, t = i * 6;
            triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
            triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
        }
        mesh = new Mesh { name = "Campaign Rain", hideFlags = HideFlags.DontSave };
        mesh.SetVertices(places);
        mesh.SetUVs(0, corners);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(triangles, 0, Drops * 6, 0);
        mesh.SetTriangles(triangles, 1);
        mesh.UploadMeshData(true);
        return true;
    }

    // ---- the sound: a soft rush with single drops in it, made once ----

    private void Hear(float volume)
    {
        if (volume <= 0.001f)
        {
            if (voice != null && voice.isPlaying) voice.Stop();
            return;
        }
        if (voice == null)
        {
            voice = gameObject.AddComponent<AudioSource>();
            voice.loop = true;
            voice.playOnAwake = false;
            voice.spatialBlend = 0f;
        }
        AudioClip wanted = snows ? howl != null ? howl : howl = Howl() : rush != null ? rush : rush = Rush();
        if (voice.clip != wanted) voice.clip = wanted;
        voice.volume = volume * (snows ? windLoudness : loudness);
        if (!voice.isPlaying) voice.Play();
    }

    private static AudioClip Rush()
    {
        const int Rate = 22050, Length = Rate * 5, Overlap = Rate / 2;
        var random = new System.Random(815);
        var sound = new float[Length + Overlap];
        float low = 0f, lower = 0f;
        for (int i = 0; i < sound.Length; i++)
        {
            float noise = (float)random.NextDouble() * 2f - 1f;
            low += 0.38f * (noise - low);
            lower += 0.03f * (low - lower);
            sound[i] = (low - lower) * 0.55f;
        }
        for (int d = 0; d < 420; d++)
        {
            int at = random.Next(sound.Length - 900);
            float pitch = 1400f + 2600f * (float)random.NextDouble(), strength = 0.05f + 0.16f * Mathf.Pow((float)random.NextDouble(), 3f);
            for (int i = 0; i < 900; i++)
                sound[at + i] += strength * Mathf.Exp(-i / 130f) * Mathf.Sin(2f * Mathf.PI * pitch * i / Rate);
        }
        return Loop("Spring Rain", sound, Length, Overlap, Rate);
    }

    // Wind: noise through two narrow filters whose pitch wanders, so that it rises and falls.
    private static AudioClip Howl()
    {
        const int Rate = 22050, Length = Rate * 9, Overlap = Rate;
        var random = new System.Random(1977);
        var sound = new float[Length + Overlap];
        float low1 = 0f, band1 = 0f, low2 = 0f, band2 = 0f, rumble = 0f;
        for (int i = 0; i < sound.Length; i++)
        {
            float t = i / (float)Rate, noise = (float)random.NextDouble() * 2f - 1f;
            float gust = 0.55f + 0.30f * Mathf.Sin(t * 1.13f) + 0.15f * Mathf.Sin(t * 2.71f + 1f);
            float high = 330f + 210f * gust + 40f * Mathf.Sin(t * 5.3f), deep = 150f + 70f * gust;
            Filter(noise, high, 0.05f, ref low1, ref band1);
            Filter(noise, deep, 0.16f, ref low2, ref band2);
            rumble += 0.02f * (noise - rumble);
            sound[i] = (band1 * 0.10f + band2 * 0.16f) * (0.35f + gust) + rumble * 0.9f * gust;
        }
        return Loop("Blizzard", sound, Length, Overlap, Rate);

        static void Filter(float input, float pitch, float damping, ref float low, ref float band)
        {
            float f = 2f * Mathf.Sin(Mathf.PI * pitch / Rate);
            low += f * band;
            band += f * (input - low - damping * band);
        }
    }

    private static AudioClip Loop(string title, float[] sound, int Length, int Overlap, int Rate)
    {
        // The end runs into the beginning, so the loop has no seam.
        var loop = new float[Length];
        for (int i = 0; i < Length; i++)
        {
            float blend = i < Overlap ? i / (float)Overlap : 1f;
            loop[i] = Mathf.Clamp(blend >= 1f ? sound[i] : sound[i] * Mathf.Sqrt(blend) + sound[Length + i] * Mathf.Sqrt(1f - blend), -1f, 1f);
        }
        var clip = AudioClip.Create(title, Length, 1, Rate, false);
        clip.SetData(loop, 0);
        return clip;
    }
}
