using UnityEngine;

/// <summary>
/// Component placed on a ruin prefab. Carries the RuinData asset and the ruin's canonical
/// location so the visual is self-describing. AncientRuinsManager owns spawning, wrap
/// registration and persistence; this component never derives its tile from world position.
/// </summary>
public class AncientRuin : MonoBehaviour
{
    [Tooltip("The ScriptableObject describing this ruin's type and rewards. Set automatically by AncientRuinsManager at spawn time.")]
    public RuinData ruinData;

    [System.NonSerialized] public int planetIndex = -1;
    [System.NonSerialized] public int tileIndex = -1;
    [System.NonSerialized] public TileLayer layer = TileLayer.Surface;

    /// <summary>
    /// Called by AncientRuinsManager.DiscoverRuin when a civilization explores this ruin.
    /// Destroys the GameObject so the ruin disappears from the map.
    /// </summary>
    public void OnExplored()
    {
        Destroy(gameObject);
    }
}
