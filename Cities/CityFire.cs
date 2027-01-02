using System.Collections.Generic;
using UnityEngine;

/// <summary>Houses of a city that burn for a while. The fire starts in a few places and spreads from roof to roof.</summary>
public sealed class CityFire : MonoBehaviour
{
    private struct Blaze
    {
        public Vector3 roof;
        public float width, start, end, flames, smoke;
    }

    private static Material flame, soot;

    private readonly List<Blaze> blazes = new List<Blaze>();
    private ParticleSystem flames, smoke;

    /// <param name="roofs">Top of every house next to this object, w is its width.</param>
    /// <param name="share">Part of the houses that catch fire.</param>
    public void Burn(List<Vector4> roofs, float share, float seconds)
    {
        if (roofs.Count == 0 || !Prepare()) return;
        int count = Mathf.Clamp(Mathf.RoundToInt(roofs.Count * share), 1, 24);
        Vector3 origin = roofs[Random.Range(0, roofs.Count)];
        roofs.Sort((a, b) => ((Vector3)a - origin).sqrMagnitude.CompareTo(((Vector3)b - origin).sqrMagnitude));
        for (int i = 0; i < count; i++)
        {
            float start = Time.time + seconds * .45f * i / count + Random.Range(0f, .5f);
            blazes.Add(new Blaze { roof = roofs[i], width = roofs[i].w, start = start, end = start + seconds * Random.Range(.45f, .6f) });
        }
    }

    private void Update()
    {
        for (int i = blazes.Count - 1; i >= 0; i--)
        {
            var blaze = blazes[i];
            if (Time.time > blaze.end) { blazes.RemoveAt(i); continue; }
            if (Time.time < blaze.start) continue;
            // It catches, burns high and dies down again.
            float age = Mathf.InverseLerp(blaze.start, blaze.end, Time.time);
            float heat = Mathf.SmoothStep(0f, 1f, age * 5f) * Mathf.SmoothStep(0f, 1f, (1f - age) * 2.5f);
            blaze.flames += Time.deltaTime * 16f * heat;
            blaze.smoke += Time.deltaTime * 4.5f * Mathf.Max(.35f, heat);
            for (; blaze.flames >= 1f; blaze.flames--)
            {
                flames.Emit(new ParticleSystem.EmitParams
                {
                    position = Around(blaze, .42f) + Vector3.up * (blaze.width * .12f),
                    velocity = Vector3.up * (blaze.width * Random.Range(.35f, .8f)),
                    startSize = blaze.width * Random.Range(.45f, .95f) * Mathf.Lerp(.5f, 1f, heat),
                    startLifetime = Random.Range(.5f, .95f),
                    startColor = Color.white
                }, 1);
            }
            for (; blaze.smoke >= 1f; blaze.smoke--)
            {
                smoke.Emit(new ParticleSystem.EmitParams
                {
                    position = Around(blaze, .25f) + Vector3.up * (blaze.width * .5f),
                    velocity = new Vector3(.35f, 1.1f + Random.Range(0f, .5f), .12f) * blaze.width,
                    startSize = blaze.width * Random.Range(.7f, 1.2f),
                    startLifetime = Random.Range(2.6f, 4.2f),
                    startColor = new Color(0f, 0f, 0f, Random.Range(.55f, .85f))
                }, 1);
            }
            blazes[i] = blaze;
        }
        if (blazes.Count == 0 && flames != null && flames.particleCount + smoke.particleCount == 0) gameObject.SetActive(false);
    }

    private static Vector3 Around(Blaze blaze, float part)
    {
        var aside = Random.insideUnitCircle * (blaze.width * part);
        return blaze.roof + new Vector3(aside.x, 0f, aside.y);
    }

    private bool Prepare()
    {
        gameObject.SetActive(true);
        if (flames != null) return true;
        var shader = Shader.Find("Custom/CampfireFlame");
        if (shader == null) return false;
        if (flame == null)
        {
            flame = new Material(shader) { name = "City Flames", hideFlags = HideFlags.DontSave };
            flame.SetColor("_Color", Color.white);
            flame.SetFloat("_FlameShape", 1f);
            flame.SetFloat("_FlameBrightness", 2.4f);
        }
        if (soot == null)
        {
            soot = new Material(shader) { name = "City Smoke", hideFlags = HideFlags.DontSave };
            soot.SetColor("_Color", new Color(.085f, .078f, .072f, .5f));
            soot.SetFloat("_GlowStrength", 0f);
        }
        smoke = Particles("Smoke", soot, 700, 2.6f);
        flames = Particles("Flames", flame, 600, .55f);
        return true;
    }

    private ParticleSystem Particles(string title, Material material, int most, float growth)
    {
        var body = new GameObject(title);
        body.SetActive(false);
        body.transform.SetParent(transform, false);
        var system = body.AddComponent<ParticleSystem>();
        var main = system.main;
        main.playOnAwake = true;
        main.loop = true;
        main.maxParticles = most;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        var emission = system.emission;
        emission.enabled = false;
        var shape = system.shape;
        shape.enabled = false;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, growth));
        var color = system.colorOverLifetime;
        color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .18f), new GradientAlphaKey(.7f, .55f), new GradientAlphaKey(0f, 1f) });
        color.color = fade;
        var drawn = body.GetComponent<ParticleSystemRenderer>();
        drawn.sharedMaterial = material;
        drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        drawn.sortingFudge = growth > 1f ? 2f : -2f;
        body.SetActive(true);
        return system;
    }
}
