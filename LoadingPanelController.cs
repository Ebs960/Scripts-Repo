using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

public class LoadingPanelController : MonoBehaviour
{
    [SerializeField] private Slider progressSlider;
    [SerializeField] private TextMeshProUGUI statusText;
    [Tooltip("Optional numeric percentage label driven by SetProgress.")]
    [SerializeField] private TextMeshProUGUI percentText;
    [Tooltip("The visual 'Loading Panel' child. Must not be this controller's own GameObject or the Canvas root.")]
    [SerializeField] private GameObject loadingPanel;
    [Tooltip("Optional companion that selects one shared historical background per regular loading session.")]
    [SerializeField] private LoadingHistoricalBackground historicalBackground;

    private const string LoadingPanelChildName = "Loading Panel";

    [Header("UI Blocking System")]
    [Tooltip("Hide all game UI while loading panel is active")]
    [SerializeField] private bool hideAllUIWhileLoading = true;

    [Header("Space Loading Integration")]
    [Tooltip("Prefab of the space loading panel to instantiate when needed")]
    public GameObject spaceLoadingPanelPrefab;
    [Tooltip("Reference to instantiated space loading panel (auto-assigned)")]
    public SpaceLoadingPanelController spaceLoadingPanel;
    [Tooltip("Should this panel automatically switch to space loading for space scenarios?")]
    public bool enableSpaceLoadingIntegration = true;
    [Tooltip("Should the space loading panel persist between scenes?")]
    public bool persistSpaceLoadingPanel = true;

    // UI Management for blocking system
    private static LoadingPanelController instance;
    private readonly List<GameObject> hiddenUIElements = new List<GameObject>();
    private readonly Dictionary<GameObject, bool> originalUIStates = new Dictionary<GameObject, bool>();
    private Coroutine waitForMinimapCoroutine;
    private bool waitingForMinimapUiRestore;
    private bool regularLoadingSessionActive;
    private Canvas transitionCanvas;
    private int previousSortingOrder;
    private int lastDisplayedPercent = -1;
    private float furthestProgress;
    private int vSyncBefore, frameRateBefore;
    
    public static LoadingPanelController Instance => instance;
    public bool IsLoadingVisible => loadingPanel != null && loadingPanel.activeInHierarchy;
    public bool IsSpaceLoadingVisible => spaceLoadingPanel != null && spaceLoadingPanel.spaceLoadingPanel != null && spaceLoadingPanel.spaceLoadingPanel.activeInHierarchy;
    public bool IsAnyLoadingVisible => IsLoadingVisible || IsSpaceLoadingVisible;
    public bool IsUiBlocked => IsAnyLoadingVisible || waitingForMinimapUiRestore;

    void Awake()
    {
        // Singleton pattern
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        
        ResolveLoadingPanel();
        if (historicalBackground == null)
            historicalBackground = GetComponentInChildren<LoadingHistoricalBackground>(true);
            
        // Initialize space loading panel if prefab is assigned
        InitializeSpaceLoadingPanel();
        
        // IMPORTANT: Hide all UI immediately on startup to prevent premature visibility
        if (hideAllUIWhileLoading)
        {
            HideAllGameUI();
        }

        // The prefab ships with the panel visible and GameManager drives the initial world-generation
        // session purely through SetProgress/SetStatus, so a visible panel at startup is a session start.
        if (loadingPanel != null && loadingPanel != gameObject && loadingPanel.activeSelf)
            BeginRegularLoadingSession();
    }

    /// <summary>
    /// Locates the visual loading panel. Never resolves to this controller's own GameObject (or the Canvas
    /// root) so showing/hiding the visuals cannot deactivate the controller itself.
    /// </summary>
    private void ResolveLoadingPanel()
    {
        if (loadingPanel == gameObject)
        {
            Debug.LogWarning("[LoadingPanel] loadingPanel referenced the controller root; looking for the '" + LoadingPanelChildName + "' child instead.", this);
            loadingPanel = null;
        }
        if (loadingPanel != null) return;

        Transform child = transform.Find(LoadingPanelChildName);
        if (child == null)
        {
            // Fall back to the first direct child that owns the progress slider or status text.
            foreach (Transform candidate in transform)
            {
                bool ownsSlider = progressSlider != null && progressSlider.transform.IsChildOf(candidate);
                bool ownsStatus = statusText != null && statusText.transform.IsChildOf(candidate);
                if (ownsSlider || ownsStatus) { child = candidate; break; }
            }
        }

        if (child != null)
        {
            loadingPanel = child.gameObject;
            Debug.LogWarning("[LoadingPanel] loadingPanel was unassigned; using child '" + child.name + "'. Assign it explicitly in the prefab.", this);
        }
        else
        {
            Debug.LogWarning("[LoadingPanel] No '" + LoadingPanelChildName + "' child found. Loading visuals cannot be shown or hidden independently of the controller.", this);
        }
    }

    /// <summary>
    /// Initialize or find the space loading panel
    /// </summary>
    private void InitializeSpaceLoadingPanel()
    {
        // Try to find existing space loading panel first
        if (spaceLoadingPanel == null)
        {
            spaceLoadingPanel = FindAnyObjectByType<SpaceLoadingPanelController>();
        }
        
        // If none found and we have a prefab, instantiate it
        if (spaceLoadingPanel == null && spaceLoadingPanelPrefab != null)
        {
            GameObject spaceLoadingGO = Instantiate(spaceLoadingPanelPrefab);
            spaceLoadingPanel = spaceLoadingGO.GetComponent<SpaceLoadingPanelController>();
            
            if (spaceLoadingPanel != null)
            {
                // Make it persistent if requested
                if (persistSpaceLoadingPanel)
                {
                    DontDestroyOnLoad(spaceLoadingGO);
                }
                
                // CRITICAL: Hide immediately after creation
                spaceLoadingPanel.HideSpaceLoading();
}
            else
            {
                Debug.LogWarning("[LoadingPanel] Space loading prefab does not have SpaceLoadingPanelController component");
                Destroy(spaceLoadingGO);
            }
        }
        
        // Ensure any existing panel is hidden
        if (spaceLoadingPanel != null)
        {
            spaceLoadingPanel.HideSpaceLoading();
        }
    }

    public void SetProgress(float value)
    {
        // Several systems report at the same time. The bar only ever moves forward.
        value = furthestProgress = Mathf.Max(furthestProgress, value);
        if (progressSlider != null)
            progressSlider.value = value;

        if (percentText != null)
        {
            // Only touch the label when the integer percent changes; SetProgress runs inside tight generation loops.
            int percent = Mathf.RoundToInt(Mathf.Clamp01(value) * 100f);
            if (percent != lastDisplayedPercent)
            {
                lastDisplayedPercent = percent;
                percentText.SetText("{0}%", percent);
            }
        }
    }

    public void SetStatus(string text)
    {
        if (statusText != null)
            statusText.text = text;
    }

    /// <summary>
    /// Show the regular loading panel
    /// </summary>
    public void ShowLoading(string status)
    {
        // Hide all game UI while loading
        if (hideAllUIWhileLoading)
            HideAllGameUI();

        ShowRegularLoading(status);
    }

    public bool TryShowTransitionLoading(string status)
    {
        if (IsUiBlocked || !isActiveAndEnabled || loadingPanel == null || !TryGetComponent(out Canvas canvas))
            return false;

        transitionCanvas = canvas;
        previousSortingOrder = canvas.sortingOrder;
        canvas.sortingOrder = 1000;
        // Reuse the startup visuals without resetting campaign panels or restarting startup services.
        ShowRegularLoading(status);
        return true;
    }

    public void HideTransitionLoading()
    {
        if (transitionCanvas == null) return;
        loadingPanel.SetActive(false);
        EndRegularLoadingSession();
        transitionCanvas.sortingOrder = previousSortingOrder;
        transitionCanvas = null;
        UIManager.Instance?.RefreshUIVisibility();
    }

    /// <summary>
    /// Single internal entry point for the regular (historical artwork) loading interface. A loading session
    /// starts here and ends in HideLoading; repeated show calls during one session reuse the same artwork.
    /// </summary>
    private void ShowRegularLoading(string status)
    {
        if (loadingPanel != null)
            loadingPanel.SetActive(true);

        BeginRegularLoadingSession();
        SetStatus(status);
        SetProgress(0f);
    }

    private void BeginRegularLoadingSession()
    {
        if (regularLoadingSessionActive) return;
        regularLoadingSessionActive = true;
        lastDisplayedPercent = -1;
        furthestProgress = 0f;
        // Loading is split into many small steps with one frame between them, so it must not wait for the screen.
        vSyncBefore = QualitySettings.vSyncCount;
        frameRateBefore = Application.targetFrameRate;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        if (historicalBackground != null)
            historicalBackground.BeginSession();
    }

    private void OnDestroy() => EndRegularLoadingSession();

    private void EndRegularLoadingSession()
    {
        if (!regularLoadingSessionActive) return;
        regularLoadingSessionActive = false;
        QualitySettings.vSyncCount = vSyncBefore;
        Application.targetFrameRate = frameRateBefore;
        if (historicalBackground != null)
            historicalBackground.EndSession();
    }

    /// <summary>
    /// Hide the regular loading panel
    /// </summary>
    public void HideLoading()
    {
        if (loadingPanel != null)
            loadingPanel.SetActive(false);

        EndRegularLoadingSession();
            
        // Minimaps generate on demand, so MinimapsPreGenerated may never become true;
        // waiting on it left the whole gameplay UI blocked after loading.
        if (waitForMinimapCoroutine != null)
        {
            StopCoroutine(waitForMinimapCoroutine);
            waitForMinimapCoroutine = null;
        }
        waitingForMinimapUiRestore = false;
        if (hideAllUIWhileLoading)
            TryRestoreGameUI();
    }

    /// <summary>
    /// Show space-specific loading if applicable, otherwise show regular loading
    /// </summary>
    public void ShowLoading(string status, bool isSpaceTravel = false)
    {
        // Hide all game UI first
        if (hideAllUIWhileLoading)
            HideAllGameUI();
            
        if (isSpaceTravel && enableSpaceLoadingIntegration)
        {
            // Ensure we have a space loading panel
            if (spaceLoadingPanel == null)
            {
                InitializeSpaceLoadingPanel();
            }
            
            if (spaceLoadingPanel != null)
            {
                // Use space loading panel for space travel
                spaceLoadingPanel.ShowSpaceLoading(status);
                return;
            }
            else
            {
                Debug.LogWarning("[LoadingPanel] Space travel requested but no space loading panel available, using regular loading");
            }
        }

        // Use regular loading panel
        ShowRegularLoading(status);
    }

    /// <summary>
    /// Hide both regular and space loading panels
    /// </summary>
    public void HideAllLoading()
    {
        HideLoading();

        if (spaceLoadingPanel != null)
        {
            spaceLoadingPanel.HideSpaceLoading();
        }
        
        // Restore only when no loading UI is visible and minimap generation is complete.
        if (hideAllUIWhileLoading)
            TryRestoreGameUI();
    }
    
    /// <summary>
    /// Update space travel progress
    /// </summary>
    public void UpdateSpaceProgress(float progress, string status = "")
    {
        if (spaceLoadingPanel != null)
        {
            spaceLoadingPanel.SetProgress(progress);
            if (!string.IsNullOrEmpty(status))
            {
                spaceLoadingPanel.SetStatus(status);
            }
        }
    }

    /// <summary>
    /// Public method to manually assign space loading panel
    /// </summary>
    public void SetSpaceLoadingPanel(SpaceLoadingPanelController panel)
    {
        spaceLoadingPanel = panel;
    }
    
    /// <summary>
    /// Auto-detect if this is a space travel scenario based on status text
    /// </summary>
    public void ShowLoadingAuto(string status)
    {
        bool isSpaceTravel = status.ToLower().Contains("travel") || 
                           status.ToLower().Contains("planet") || 
                           status.ToLower().Contains("space") ||
                           status.ToLower().Contains("star chart") ||
                           status.ToLower().Contains("orbit");
        
        ShowLoading(status, isSpaceTravel);
    }
    
    /// <summary>
    /// Static helper method to show loading using singleton space loading panel
    /// </summary>
    public static void ShowSpaceLoadingStatic(string status)
    {
        if (SpaceLoadingPanelController.Instance != null)
        {
            SpaceLoadingPanelController.Instance.ShowSpaceLoading(status);
        }
        else
        {
            Debug.LogWarning("[LoadingPanel] No SpaceLoadingPanelController instance available for static call");
        }
    }
    
    /// <summary>
    /// Static helper method to hide space loading using singleton
    /// </summary>
    public static void HideSpaceLoadingStatic()
    {
        if (SpaceLoadingPanelController.Instance != null)
        {
            SpaceLoadingPanelController.Instance.HideSpaceLoading();
        }
    }
    
    /// <summary>
    /// Hide all game UI elements while loading
    /// </summary>
    private void HideAllGameUI()
    {
        // Do not clear the stored states here: a second call during the same loading
        // session would record everything as "was inactive" and nothing would be restored.

        // Hide UIManager and its panels
        if (UIManager.Instance != null)
        {
            StoreAndHideUIElement(UIManager.Instance.gameObject);
            
            // Hide specific panels managed by UIManager
            var panels = new GameObject[] {
                UIManager.Instance.gameplayHudRoot,
                UIManager.Instance.notificationPanel,
                UIManager.Instance.cityPanel,
                UIManager.Instance.techPanel,
                UIManager.Instance.culturePanel,
                UIManager.Instance.religionPanel,
                UIManager.Instance.tradePanel,
                UIManager.Instance.diplomacyPanel,
                UIManager.Instance.equipmentPanel,
                UIManager.Instance.militaryPanel,
                UIManager.Instance.unitInfoPanel,
                UIManager.Instance.pauseMenuPanel
            };
            
            foreach (var panel in panels)
            {
                if (panel != null)
                    StoreAndHideUIElement(panel);
            }
            
            // Hide SpaceMapUI if it exists
            if (UIManager.Instance.spaceMapUI != null)
                StoreAndHideUIElement(UIManager.Instance.spaceMapUI.gameObject);
        }
        
        // Don't hide MinimapUI GameObject since it needs to stay active for coroutines
        // MinimapUI now handles its own UI element hiding internally
        var minimapUI = FindAnyObjectByType<MinimapUI>();
        if (minimapUI != null)
        {
            minimapUI.HideVisualsForBlockingUI();
        }
        
        // Hide SpaceMapUI instances
        var spaceMapUIs = FindObjectsByType<SpaceMapUI>();
        foreach (var spaceMapUI in spaceMapUIs)
        {
            if (spaceMapUI != null)
                StoreAndHideUIElement(spaceMapUI.gameObject);
        }
        
        // Hide other UI systems
        var cityUIs = FindObjectsByType<CityUI>();
        foreach (var cityUI in cityUIs)
        {
            if (cityUI != null)
                StoreAndHideUIElement(cityUI.gameObject);
        }
        
        var techUIs = FindObjectsByType<TechUI>();
        foreach (var techUI in techUIs)
        {
            if (techUI != null)
                StoreAndHideUIElement(techUI.gameObject);
        }
        
        var transportUIs = FindObjectsByType<TransportUIManager>();
        foreach (var transportUI in transportUIs)
        {
            if (transportUI != null)
                StoreAndHideUIElement(transportUI.gameObject);
        }
    }
    
    /// <summary>
    /// Show all previously hidden game UI elements
    /// </summary>
    private void ShowAllGameUI()
    {
        var minimapUI = FindAnyObjectByType<MinimapUI>();

        foreach (var uiElement in hiddenUIElements)
        {
            if (uiElement != null && originalUIStates.TryGetValue(uiElement, out bool originalState))
            {
                uiElement.SetActive(originalState);
            }
        }
        if (minimapUI != null)
            minimapUI.ShowVisualsAfterBlockingUI();
        hiddenUIElements.Clear();
        originalUIStates.Clear();

        // Panels that are active in the scene must not pop open after loading; an open
        // full-screen panel also makes UIManager hide the gameplay HUD (top bar).
        if (UIManager.Instance != null)
            UIManager.Instance.ResetPanelsAfterLoading();
        
        // Trigger any UI systems that were waiting for loading to complete
        TriggerDeferredUIInitialization();
        
        // FIXED: Initialize music tracks when loading is complete and UI is shown
        if (MusicManager.Instance != null)
        {
MusicManager.Instance.InitializeMusicTracks();
        }
        else
        {
            Debug.LogWarning("[LoadingPanel] MusicManager.Instance is null, cannot initialize music tracks");
        }
    }
    
    /// <summary>
    /// Trigger UI systems that were waiting for loading to complete
    /// </summary>
    private void TriggerDeferredUIInitialization()
    {
        // Trigger MinimapUI initialization if it was deferred
        var minimapUI = FindAnyObjectByType<MinimapUI>();
        if (minimapUI != null)
        {
            minimapUI.TriggerDeferredInitialization();
}
        
        // Ensure UIManager panels are properly restored
        if (UIManager.Instance != null)
        {
            // Gameplay HUD root should be active after loading
            if (UIManager.Instance.gameplayHudRoot != null)
            {
                UIManager.Instance.gameplayHudRoot.SetActive(true);
            }
        }
    }
    
    /// <summary>
    /// Wait for minimap generation to complete before showing UI
    /// </summary>
    private System.Collections.IEnumerator WaitForMinimapCompletionAndShowUI()
    {
        var minimapUI = FindAnyObjectByType<MinimapUI>();
        
        if (minimapUI != null)
        {
            while (!minimapUI.MinimapsPreGenerated)
            {
                yield return null;
            }
        }
        waitingForMinimapUiRestore = false;
        waitForMinimapCoroutine = null;
        
        // Now show all the UI
        TryRestoreGameUI();
    }
    
    /// <summary>
    /// Public method that can be called when minimap generation is complete
    /// to ensure UI is properly restored
    /// </summary>
    public void OnMinimapGenerationComplete()
    {
        if (hideAllUIWhileLoading && hiddenUIElements.Count > 0)
        {
            waitingForMinimapUiRestore = false;
            TryRestoreGameUI();
        }
    }

    private void TryRestoreGameUI()
    {
        if (IsAnyLoadingVisible || waitingForMinimapUiRestore)
            return;

        ShowAllGameUI();
    }
    
    /// <summary>
    /// Store original state and hide a UI element
    /// </summary>
    private void StoreAndHideUIElement(GameObject uiElement)
    {
        if (uiElement == null) return;

        if (!originalUIStates.ContainsKey(uiElement))
            originalUIStates[uiElement] = uiElement.activeSelf;
        if (uiElement.activeSelf)
        {
            uiElement.SetActive(false);
            if (!hiddenUIElements.Contains(uiElement))
                hiddenUIElements.Add(uiElement);
        }
    }
}