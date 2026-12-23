using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class UnitVisualModelController : MonoBehaviour
{
    private Renderer[] baseRenderers = Array.Empty<Renderer>();
    private bool[] baseRendererStates = Array.Empty<bool>();
    private Animator[] baseAnimators = Array.Empty<Animator>();
    private bool[] baseAnimatorStates = Array.Empty<bool>();
    private bool baseVisualCaptured;
    private bool hasRequestedPrefab;
    private GameObject requestedPrefab;
    private GameObject activeVisualInstance;

    public UnitAnimationRigBinding ActiveBinding { get; private set; }

    public static bool IsValidVisualPrefab(GameObject visualPrefab, out string reason)
    {
        if (visualPrefab == null)
        {
            reason = "The visual prefab is missing.";
            return false;
        }

        if (visualPrefab.GetComponentInChildren<BaseUnit>(true) != null)
        {
            reason = "Visual-only armor prefabs cannot contain a BaseUnit component.";
            return false;
        }

        if (visualPrefab.GetComponentInChildren<UnitAnimationRigBinding>(true) == null)
        {
            reason = "A UnitAnimationRigBinding is required.";
            return false;
        }

        reason = null;
        return true;
    }

    /// <summary>True when <see cref="SetVisualPrefab"/> would be a no-op for this prefab.</summary>
    public bool IsShowing(GameObject visualPrefab)
    {
        return hasRequestedPrefab ? requestedPrefab == visualPrefab : visualPrefab == null;
    }

    public bool SetVisualPrefab(GameObject visualPrefab, Transform baseVisualRoot, Transform[] attachmentRoots)
    {
        if (hasRequestedPrefab && requestedPrefab == visualPrefab)
            return false;
        if (!hasRequestedPrefab && visualPrefab == null)
            return false;

        hasRequestedPrefab = true;
        requestedPrefab = visualPrefab;
        CaptureBaseVisual(baseVisualRoot, attachmentRoots);
        DestroyActiveVisual();
        SetBaseVisualsEnabled(true);
        ActiveBinding = null;

        if (visualPrefab == null)
            return true;

        if (!IsValidVisualPrefab(visualPrefab, out var reason))
        {
            Debug.LogError($"Armor model '{visualPrefab.name}' is invalid: {reason}", visualPrefab);
            return true;
        }

        activeVisualInstance = Instantiate(visualPrefab, transform, false);
        activeVisualInstance.name = visualPrefab.name;
        ActiveBinding = activeVisualInstance.GetComponentInChildren<UnitAnimationRigBinding>(true);
        if (ActiveBinding == null)
        {
            DestroyActiveVisual();
            Debug.LogError($"Instantiated armor model '{visualPrefab.name}' lost its UnitAnimationRigBinding.", visualPrefab);
            return true;
        }

        activeVisualInstance.SetActive(true);
        SetBaseVisualsEnabled(false);
        return true;
    }

    private void CaptureBaseVisual(Transform baseVisualRoot, Transform[] attachmentRoots)
    {
        if (baseVisualCaptured)
            return;

        baseVisualCaptured = true;
        if (baseVisualRoot == null)
            baseVisualRoot = transform;

        var renderers = new List<Renderer>();
        foreach (var renderer in baseVisualRoot.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || IsAttachment(renderer.transform, attachmentRoots) || IsFormationExtra(renderer.transform))
                continue;
            renderers.Add(renderer);
        }
        baseRenderers = renderers.ToArray();
        baseRendererStates = new bool[baseRenderers.Length];
        for (int i = 0; i < baseRenderers.Length; i++)
            baseRendererStates[i] = baseRenderers[i].enabled;

        var animators = new List<Animator>();
        foreach (var animator in transform.GetComponentsInChildren<Animator>(true))
        {
            if (animator == null || IsAttachment(animator.transform, attachmentRoots) || IsFormationExtra(animator.transform))
                continue;
            animators.Add(animator);
        }
        baseAnimators = animators.ToArray();
        baseAnimatorStates = new bool[baseAnimators.Length];
        for (int i = 0; i < baseAnimators.Length; i++)
            baseAnimatorStates[i] = baseAnimators[i].enabled;
    }

    private bool IsFormationExtra(Transform candidate)
    {
        if (candidate == null || candidate == transform)
            return false;

        Transform branch = candidate;
        while (branch.parent != null && branch.parent != transform)
            branch = branch.parent;
        return branch.parent == transform && branch.name.StartsWith("Soldier_", StringComparison.Ordinal);
    }

    private static bool IsAttachment(Transform candidate, Transform[] attachmentRoots)
    {
        if (candidate == null || attachmentRoots == null)
            return false;

        for (int i = 0; i < attachmentRoots.Length; i++)
        {
            var root = attachmentRoots[i];
            if (root != null && (candidate == root || candidate.IsChildOf(root)))
                return true;
        }
        return false;
    }

    private void SetBaseVisualsEnabled(bool enabled)
    {
        for (int i = 0; i < baseRenderers.Length; i++)
            if (baseRenderers[i] != null)
                baseRenderers[i].enabled = enabled && baseRendererStates[i];

        for (int i = 0; i < baseAnimators.Length; i++)
            if (baseAnimators[i] != null)
                baseAnimators[i].enabled = enabled && baseAnimatorStates[i];
    }

    private void DestroyActiveVisual()
    {
        if (activeVisualInstance == null)
            return;

        activeVisualInstance.SetActive(false);
        if (Application.isPlaying)
            Destroy(activeVisualInstance);
        else
            DestroyImmediate(activeVisualInstance);
        activeVisualInstance = null;
    }
}
