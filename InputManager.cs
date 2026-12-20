using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;
using UnityEngine.InputSystem;

/// <summary>
/// Centralized input manager with priority system.
/// Handles all input to prevent conflicts between systems.
/// </summary>
public class InputManager : MonoBehaviour
{
    public static InputManager Instance { get; private set; }

    // Priority levels (higher number = higher priority)
    public enum InputPriority
    {
        Background = 0,        // TileSystem, camera
        Gameplay = 1,          // Unit selection, unit movement
        UI = 2,                // UI panels, context menus
        Modal = 3              // Dialogs, pause menus
    }

    private InputPriority currentPriority = InputPriority.Background;
    private bool isInputEnabled = true;
    private static readonly List<RaycastResult> uiHits = new List<RaycastResult>();

    public InputPriority CurrentPriority => currentPriority;
    public bool InputEnabled => isInputEnabled;
    public static int EscapeHandledFrame { get; private set; } = -1;
    public static bool EscapeAlreadyHandled => EscapeHandledFrame == Time.frameCount ||
        SpaceMapUI.EscapeHandledFrame == Time.frameCount;
    public static void MarkEscapeHandled() => EscapeHandledFrame = Time.frameCount;
    public static bool CampaignInputAllowed =>
        (Instance == null || Instance.isInputEnabled) &&
        (GameInteractionStateService.Instance == null || GameInteractionStateService.Instance.IsCampaignInteractive) &&
        (UIManager.Instance == null || !UIManager.Instance.BlocksCampaignInput) &&
        !ConfirmationDialogService.IsVisible &&
        (LoadingPanelController.Instance == null || !LoadingPanelController.Instance.IsUiBlocked) &&
        (PauseMenuManager.Instance == null || !PauseMenuManager.Instance.IsPaused) &&
        (GameManager.Instance == null || (!GameManager.Instance.gamePaused && !GameManager.Instance.IsMatchConcluded && !GameManager.Instance.IsRestoringSave)) &&
        (MissileLaunchMode.Instance == null || !MissileLaunchMode.Instance.BlocksMapInput) &&
        (SpaceMissionTargetingMode.Instance == null || !SpaceMissionTargetingMode.Instance.BlocksMapInput) &&
        (PlacementPreview.Instance == null || !PlacementPreview.Instance.IsActive);

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    void Update()
    {
        // MIGRATED: InputManager no longer processes input directly
        // Systems now handle their own input with priority checks
        // This manager only provides priority coordination
    }

    /// <summary>
    /// Check if mouse is over UI element
    /// </summary>
    public bool IsPointerOverUI()
    {
        return PointerOverUI();
    }

    public static bool PointerOverUI()
    {
        if (EventSystem.current == null) return false;
        if (Pointer.current == null) return EventSystem.current.IsPointerOverGameObject();
        uiHits.Clear();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current)
            { position = Pointer.current.position.ReadValue() }, uiHits);
        foreach (var hit in uiHits)
            if (hit.module is UnityEngine.UI.GraphicRaycaster) return true;
        return false;
    }

    /// <summary>
    /// Check if input is enabled (not blocked by modal dialogs)
    /// </summary>
    public bool IsInputEnabled()
    {
        return isInputEnabled;
    }

    /// <summary>
    /// Set input enabled state (for pause menus, dialogs)
    /// </summary>
    public void SetInputEnabled(bool enabled)
    {
        isInputEnabled = enabled;
    }

    /// <summary>
    /// Set priority level (called by systems when they take control)
    /// </summary>
    public void SetPriority(InputPriority priority)
    {
        currentPriority = priority;
    }

    /// <summary>
    /// Check if current system can process input at its priority level
    /// </summary>
    public bool CanProcessInput(InputPriority priority)
    {
        return priority >= currentPriority && (priority >= InputPriority.UI || CampaignInputAllowed);
    }
}

