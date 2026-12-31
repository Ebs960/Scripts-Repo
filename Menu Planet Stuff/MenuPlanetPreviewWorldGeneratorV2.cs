using System;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Makes the planet in the menu on a background thread and keeps its pictures. The old planet stays on display until
/// the new one is finished.
/// </summary>
public class MenuPlanetPreviewWorldGeneratorV2 : MonoBehaviour
{
    [SerializeField] private bool logWorldGenerationDiagnostics = true;

    public Texture2D Surface { get; private set; }
    public Texture2D Relief { get; private set; }
    public Texture2D Clouds { get; private set; }
    public bool IsReady => Surface != null;
    public event Action Finished;

    private readonly MenuPlanetGlobe globe = new MenuPlanetGlobe();
    private MenuPlanetGlobe.Settings wanted, making;
    private byte[] shownClouds;
    private Task work;
    private volatile bool due;      // somebody waits for a new planet
    private bool lookingAhead, lookedAhead;
    private float startedAt, shownAt;

    /// <summary>Asks for a planet. Several changes within one frame make one planet.</summary>
    public void Show(MenuPlanetGlobe.Settings settings)
    {
        wanted = settings;
        due = true;
    }

    private void LateUpdate()
    {
        if (work != null)
        {
            if (!work.IsCompleted) return;
            bool failed = work.IsFaulted;
            if (failed) Debug.LogException(work.Exception, this);
            work = null;
            if (lookingAhead) lookingAhead = false;
            else if (!failed && !due) Display();
        }
        if (due)
        {
            due = false;
            if (wanted.seed != making.seed) lookedAhead = false;
            startedAt = Time.realtimeSinceStartup;
            making = wanted;
            work = Task.Run(() => globe.Make(making));
        }
        else if (IsReady && !lookedAhead && Time.realtimeSinceStartup - shownAt > 0.5f)
        {
            // Nobody is waiting, so get ready for the next change.
            lookingAhead = lookedAhead = true;
            work = Task.Run(() => { globe.LookAhead(() => due); if (due) lookedAhead = false; });
        }
    }

    private void Display()
    {
        Surface = Upload(Surface, globe.surface, MenuPlanetGlobe.MapWidth, MenuPlanetGlobe.MapHeight, TextureFormat.RGBA32, false, "Menu Planet Surface");
        Relief = Upload(Relief, globe.relief, MenuPlanetGlobe.MapWidth, MenuPlanetGlobe.MapHeight, TextureFormat.RGBA32, true, "Menu Planet Relief");
        if (shownClouds != globe.clouds)
            Clouds = Upload(Clouds, shownClouds = globe.clouds, MenuPlanetGlobe.CloudWidth, MenuPlanetGlobe.CloudHeight, TextureFormat.R8, true, "Menu Planet Clouds");
        shownAt = Time.realtimeSinceStartup;
        if (logWorldGenerationDiagnostics)
            Debug.Log($"[MenuPlanetPreview] Land {globe.LandShare:P0}, {globe.Rivers} rivers, {globe.Lakes} lake systems after {(Time.realtimeSinceStartup - startedAt) * 1000f:F0} ms");
        Finished?.Invoke();
    }

    private static Texture2D Upload(Texture2D texture, byte[] pixels, int width, int height, TextureFormat format, bool linear, string label)
    {
        if (texture == null)
            texture = new Texture2D(width, height, format, true, linear)
            {
                name = label, filterMode = FilterMode.Trilinear, anisoLevel = 8, hideFlags = HideFlags.DontSave,
                wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
            };
        texture.SetPixelData(pixels, 0);
        texture.Apply(true);
        return texture;
    }

    private void OnDestroy()
    {
        if (Surface != null) Destroy(Surface);
        if (Relief != null) Destroy(Relief);
        if (Clouds != null) Destroy(Clouds);
        Surface = Relief = Clouds = null;
    }
}
