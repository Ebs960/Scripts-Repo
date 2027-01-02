using System.Linq;
using UnityEngine;

/// <summary>Shows how full the wood stockpile of a camp is. Its model holds one child per layer of wood, named "Logs 1", "Logs 2" and so on.</summary>
public sealed class BandWoodStack : MonoBehaviour
{
    private Transform[] layers;

    public void Show(int stored, int capacity)
    {
        layers ??= GetComponentsInChildren<Transform>(true).Where(x => x.name.StartsWith("Logs ", System.StringComparison.Ordinal)).OrderBy(x => x.name, System.StringComparer.Ordinal).ToArray();
        int shown = capacity <= 0 ? 0 : Mathf.CeilToInt(layers.Length * Mathf.Clamp01(stored / (float)capacity));
        for (int i = 0; i < layers.Length; i++) layers[i].gameObject.SetActive(i < shown);
    }
}
