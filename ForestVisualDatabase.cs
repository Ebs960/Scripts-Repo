using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Terrain/Forest Visual Database", fileName = "Forest Visual Database")]
public sealed class ForestVisualDatabase : ScriptableObject
{
    [SerializeField] private List<ForestVisualProfile> profiles = new List<ForestVisualProfile>();

    public ForestVisualProfile FindProfile(ResourceData resource)
    {
        if (resource == null || profiles == null) return null;

        for (int i = 0; i < profiles.Count; i++)
        {
            ForestVisualProfile profile = profiles[i];
            if (profile != null && profile.resource == resource)
                return profile;
        }

        for (int i = 0; i < profiles.Count; i++)
        {
            ForestVisualProfile profile = profiles[i];
            if (profile != null && profile.resource != null &&
                string.Equals(profile.resource.resourceName, resource.resourceName, System.StringComparison.OrdinalIgnoreCase))
                return profile;
        }

        return null;
    }
}
