using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the player can see right now. Foreign units, bands and herds outside of that are hidden together with
/// their labels, and foreign cities until their land is explored. Only their visuals change: they keep moving,
/// fighting and being simulated.
/// </summary>
public sealed class FogOfWarSight : MonoBehaviour
{
    private const int CheckEveryFrames = 6, RefreshEveryChecks = 8;

    private static readonly HashSet<Component> concealed = new HashSet<Component>();
    private static readonly List<Component> gone = new List<Component>();
    private static readonly List<Renderer> renderers = new List<Renderer>();
    private static readonly List<Canvas> labels = new List<Canvas>();
    private int checks;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => concealed.Clear();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        var host = new GameObject("Fog of War Sight");
        DontDestroyOnLoad(host);
        host.AddComponent<FogOfWarSight>();
    }

    /// <summary>0 = never seen, 1 = explored, 2 = in sight now.</summary>
    public static int StateOf(TileSystem tiles, int tile)
    {
        if (tiles == null || !tiles.enableFogOfWar) return 2;
        byte[] fog = tiles.GetMergedFogArray();
        return fog == null || (uint)tile >= (uint)fog.Length ? 2 : fog[tile];
    }

    public static bool IsConcealed(Component subject) => subject != null && concealed.Contains(subject);

    private void LateUpdate()
    {
        if (Time.frameCount % CheckEveryFrames != 0) return;
        var civs = CivilizationManager.Instance;
        int planet = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : -1;
        TileSystem tiles = planet >= 0 ? TileSystem.GetForPlanet(planet) : null;
        if (civs == null || civs.playerCiv == null || tiles == null) return;

        // Equipment can change while a unit is out of sight, so hidden units are gone over again now and then.
        bool refresh = ++checks % RefreshEveryChecks == 0;
        foreach (BaseUnit unit in UnitVisualLodSystem.Units)
            if (unit != null && unit.planetIndex == planet) Check(unit, unit.owner, unit.currentTileIndex, tiles, refresh);
        foreach (Civilization civ in civs.GetAllCivs())
        {
            if (civ == null || civ == civs.playerCiv) continue;
            foreach (Band band in civ.bands)
                if (band != null && band.PlanetIndex == planet) Check(band, civ, band.CurrentTileIndex, tiles, refresh);
            foreach (Herd herd in civ.herds)
                if (herd != null && herd.planetIndex == planet) Check(herd, civ, herd.currentTileIndex, tiles, refresh);
            // Cities do not walk away: once found, they stay on the map.
            foreach (City city in civ.cities)
                if (city != null && city.planetIndex == planet) Check(city, civ, city.centerTileIndex, tiles, refresh, 1);
        }

        gone.Clear();
        foreach (Component subject in concealed)
            if (subject == null) gone.Add(subject);
        foreach (Component subject in gone) concealed.Remove(subject);
    }

    private static void Check(Component subject, Civilization owner, int tile, TileSystem tiles, bool refresh, int needed = 2)
    {
        bool foreign = owner == null || (owner.MapActorSlot != tiles.localPlayerCivId && !tiles.alliedCivs.Contains(owner.MapActorSlot));
        bool hide = foreign && tile >= 0 && StateOf(tiles, tile) < needed;
        bool hidden = concealed.Contains(subject);
        if (hide == hidden && !(hide && refresh)) return;
        if (hide) concealed.Add(subject);
        else concealed.Remove(subject);

        subject.GetComponentsInChildren(true, renderers);
        foreach (Renderer part in renderers)
            if (part.forceRenderingOff != hide) part.forceRenderingOff = hide;
        renderers.Clear();
        subject.GetComponentsInChildren(true, labels);
        foreach (Canvas label in labels)
        {
            var group = label.GetComponent<CanvasGroup>();
            if (group == null) group = label.gameObject.AddComponent<CanvasGroup>();
            group.alpha = hide ? 0f : 1f;
            group.blocksRaycasts = !hide;
        }
        labels.Clear();
    }
}
