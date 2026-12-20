using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TransportUIManager : MonoBehaviour
{
    public static TransportUIManager Instance { get; private set; }

    [Header("UI Elements")]
    [SerializeField] private GameObject transportPanel;
    [SerializeField] private Transform transportedUnitsContainer;
    [SerializeField] private Button loadUnitButton;
    [SerializeField] private GameObject unitButtonPrefab;
    [SerializeField] private TextMeshProUGUI capacityText;

    [Header("Deploy Mode Settings")]
    [SerializeField] private Color validDeployTileColor = new Color(0, 1, 0, 0.3f);
    [SerializeField] private Color invalidDeployTileColor = new Color(1, 0, 0, 0.3f);

    // Internal state
    private CombatUnit selectedTransport;
    private CombatUnit selectedUnitToLoad;
    private CombatUnit selectedUnitToUnload;
    private bool isInLoadMode = false;
    private bool isInDeployMode = false;
    private HexGrid grid;
    private PlanetGenerator planet;
    // Keyed by (planetIndex,tileIndex) to avoid cross-planet collisions
    private Dictionary<long, GameObject> tileHighlights = new Dictionary<long, GameObject>();
    private int lastHandledTileClickFrame = -1;
    public bool BlocksUnitSelection => isInLoadMode || isInDeployMode || lastHandledTileClickFrame == Time.frameCount;
    public bool IsTargeting => isInLoadMode || isInDeployMode;
    public void CancelTargeting()
    {
        isInLoadMode = false;
        isInDeployMode = false;
        selectedUnitToUnload = null;
        ClearAllHighlights();
    }

    void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
        {
            Destroy(gameObject);
            return;
        }
        
        // Use GameManager API for multi-planet support
        planet = GameManager.Instance?.GetCurrentPlanetGenerator();
        grid = planet != null ? planet.Grid : null;
        if (loadUnitButton != null)
            loadUnitButton.onClick.AddListener(EnterLoadUnitMode);
        if (transportPanel != null && selectedTransport == null)
            transportPanel.SetActive(false);
    }

    void OnDestroy()
    {
        UnsubscribeTransport();
        if (loadUnitButton != null) loadUnitButton.onClick.RemoveListener(EnterLoadUnitMode);
        if (Instance == this) Instance = null;
    }

    void OnDisable()
    {
        UnsubscribeTransport();
        isInLoadMode = false;
        isInDeployMode = false;
        selectedUnitToUnload = null;
        ClearAllHighlights();
        if (transportPanel != null && transportPanel.activeSelf)
            transportPanel.SetActive(false);
    }

    /// <summary>
    /// Shows the transport UI when a transport unit is selected.
    /// </summary>
    public void ShowTransportUI(CombatUnit transport)
    {
        if (transport == null || transport.data == null || !transport.data.isTransport)
            return;
        UnsubscribeTransport();
        // Store reference to selected transport
        selectedTransport = transport;
        planet = GameManager.Instance?.GetPlanetGenerator(transport.planetIndex);
        grid = planet != null ? planet.Grid : null;
        
        // Reset UI state
        isInLoadMode = false;
        isInDeployMode = false;
        selectedUnitToUnload = null;
        ClearAllHighlights();
        
        // Update UI
        if (transportPanel != null)
            transportPanel.SetActive(true);
            
        // Update capacity text
        UpdateCapacityText();
        
        // Clear and rebuild transported units list
        ClearTransportedUnitsList();
        PopulateTransportedUnitsList();
        
        // Subscribe to events
        selectedTransport.OnUnitLoaded.AddListener(OnUnitLoaded);
        selectedTransport.OnUnitUnloaded.AddListener(OnUnitUnloaded);
    }

    /// <summary>
    /// Hides the transport UI.
    /// </summary>
    public void HideTransportUI()
    {
        UnsubscribeTransport();
        
        // Reset UI state
        isInLoadMode = false;
        isInDeployMode = false;
        selectedUnitToUnload = null;
        ClearAllHighlights();
        
        // Hide panel
        if (transportPanel != null)
            transportPanel.SetActive(false);
    }

    private void UnsubscribeTransport()
    {
        if (selectedTransport == null) return;
        selectedTransport.OnUnitLoaded.RemoveListener(OnUnitLoaded);
        selectedTransport.OnUnitUnloaded.RemoveListener(OnUnitUnloaded);
        selectedTransport = null;
    }

    public bool TryHandleTileClick(int tileIndex)
    {
        if (selectedTransport == null || (!isInLoadMode && !isInDeployMode)) return false;
        lastHandledTileClickFrame = Time.frameCount;
        if (isInLoadMode) HandleTileClickInLoadMode(tileIndex);
        else HandleTileClickInDeployMode(tileIndex);
        return true;
    }

    /// <summary>
    /// Enters the mode for loading units into the transport.
    /// </summary>
    public void EnterLoadUnitMode()
    {
        if (selectedTransport == null)
            return;
            
        // Toggle load mode
        isInLoadMode = !isInLoadMode;
        isInDeployMode = false;
        
        if (isInLoadMode)
        {
            // Highlight adjacent tiles with valid units to load
            HighlightAdjacentTilesWithUnits();
        }
        else
        {
            // Clear highlights
            ClearAllHighlights();
        }
    }

    /// <summary>
    /// Enters the mode for deploying/unloading units from the transport.
    /// </summary>
    public void EnterDeployUnitMode(CombatUnit unitToUnload)
    {
        if (selectedTransport == null || unitToUnload == null)
            return;
            
        // Set up deploy mode
        isInDeployMode = true;
        isInLoadMode = false;
        selectedUnitToUnload = unitToUnload;
        
        // Highlight valid tiles for deployment
        HighlightValidDeploymentTiles(unitToUnload);
    }

    /// <summary>
    /// Attempts to load a unit when a tile is clicked in load mode.
    /// </summary>
    public void HandleTileClickInLoadMode(int tileIndex)
    {
        if (!isInLoadMode || selectedTransport == null)
            return;
            
        CombatUnit unit = FindLoadableUnitOnTile(tileIndex);
        if (unit != null)
        {
            // Attempt to load/base the unit.
            selectedTransport.LoadUnit(unit);
        }
        
        // Exit load mode
        isInLoadMode = false;
        ClearAllHighlights();
    }

    /// <summary>
    /// Attempts to deploy a unit when a tile is clicked in deploy mode.
    /// </summary>
    public void HandleTileClickInDeployMode(int tileIndex)
    {
        if (!isInDeployMode || selectedTransport == null || selectedUnitToUnload == null)
            return;
            
        // Check if this is a valid deployment tile
        bool canDeploy = false;
        
        // Check if tile is adjacent or same as transport
        if (tileIndex == selectedTransport.currentTileIndex)
        {
            canDeploy = true;
        }
        else
        {
            int pIndex = selectedTransport.planetIndex;
            var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
            int[] neighbors = ts != null ? ts.GetNeighbors(selectedTransport.currentTileIndex) : System.Array.Empty<int>();
            foreach (int neighbor in neighbors)
            {
                if (neighbor == tileIndex)
                {
                    canDeploy = true;
                    break;
                }
            }
        }
        
        // Check if the carrier can deploy this unit to this tile.
        if (canDeploy && selectedTransport.CanUnloadUnitTo(selectedUnitToUnload, tileIndex))
        {
            // Attempt to deploy
            selectedTransport.UnloadUnit(selectedUnitToUnload, tileIndex);
        }
        
        // Exit deploy mode
        isInDeployMode = false;
        selectedUnitToUnload = null;
        ClearAllHighlights();
    }

    // Helper methods for UI management

    private void UpdateCapacityText()
    {
        if (capacityText != null && selectedTransport != null)
        {
            int current = selectedTransport.GetTransportedUnits().Count;
            int max = selectedTransport.data.transportCapacity;
            capacityText.text = $"Capacity: {current}/{max}";
        }
    }

    private void ClearTransportedUnitsList()
    {
        if (transportedUnitsContainer == null)
            return;
            
        foreach (Transform child in transportedUnitsContainer)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
    }

    private void PopulateTransportedUnitsList()
    {
        if (transportedUnitsContainer == null || unitButtonPrefab == null || selectedTransport == null)
            return;
            
        List<CombatUnit> units = selectedTransport.GetTransportedUnits();
        foreach (var unit in units)
        {
            GameObject buttonObj = Instantiate(unitButtonPrefab, transportedUnitsContainer);
            Button button = buttonObj.GetComponent<Button>();
            
            // Set button text to unit name
            TextMeshProUGUI buttonText = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
            if (buttonText != null)
            {
                buttonText.text = unit.data.unitName;
                buttonText.enableAutoSizing = true;
                buttonText.fontSizeMin = 12;
                buttonText.fontSizeMax = 20;
            }
            
            // Set icon if available
            Image buttonImage = buttonObj.GetComponentInChildren<Image>();
            if (buttonImage != null && unit.data.GetIcon(unit.owner) != null)
            {
                buttonImage.sprite = unit.data.GetIcon(unit.owner);
            }
            
            // Set up button click handler
            if (button != null)
            {
                CombatUnit capturedUnit = unit; // Capture for lambda
                button.onClick.AddListener(() => EnterDeployUnitMode(capturedUnit));
            }
        }
    }

    private void HighlightAdjacentTilesWithUnits()
    {
        ClearAllHighlights();
        
        if (selectedTransport == null || grid == null)
            return;
            
        // Get current and adjacent tiles
        List<int> tilesToCheck = new List<int>();
        tilesToCheck.Add(selectedTransport.currentTileIndex);
        
        int pIndex = selectedTransport.planetIndex;
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        int[] neighbors = ts != null ? ts.GetNeighbors(selectedTransport.currentTileIndex) : System.Array.Empty<int>();
        if (neighbors != null)
        {
            tilesToCheck.AddRange(neighbors);
        }
        
        // Highlight tiles with units
        foreach (int tileIndex in tilesToCheck)
        {
            CombatUnit unit = FindLoadableUnitOnTile(tileIndex);
            if (unit != null)
            {
                // Highlight this tile as valid for loading/basing.
                HighlightTile(tileIndex, validDeployTileColor);
            }
        }
    }

    private CombatUnit FindLoadableUnitOnTile(int tileIndex)
    {
        if (selectedTransport == null)
            return null;

        int pIndex = selectedTransport.planetIndex;
        var occ = TileOccupancyManager.GetForPlanet(pIndex) ?? TileOccupancyManager.Instance;
        if (occ == null)
            return null;

        TileLayer[] layers = { TileLayer.Surface, TileLayer.Underwater, TileLayer.Atmosphere, TileLayer.Orbit };
        for (int i = 0; i < layers.Length; i++)
        {
            List<int> occupantIds = occ.GetAllOccupantIds(tileIndex, layers[i]);
            for (int j = 0; j < occupantIds.Count; j++)
            {
                GameObject unitObj = UnitRegistry.GetObject(occupantIds[j]);
                if (unitObj == null)
                    continue;

                CombatUnit unit = unitObj.GetComponent<CombatUnit>();
                if (unit != null && selectedTransport.CanLoadUnit(unit))
                    return unit;
            }
        }

        return null;
    }

    private void HighlightValidDeploymentTiles(CombatUnit unitToUnload)
    {
        ClearAllHighlights();
        
        if (selectedTransport == null || grid == null || unitToUnload == null)
            return;
            
        // Get current and adjacent tiles
        List<int> tilesToCheck = new List<int>();
        tilesToCheck.Add(selectedTransport.currentTileIndex);
        
        int pIndex = selectedTransport.planetIndex;
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        int[] neighbors = ts != null ? ts.GetNeighbors(selectedTransport.currentTileIndex) : System.Array.Empty<int>();
        if (neighbors != null)
        {
            tilesToCheck.AddRange(neighbors);
        }
        
        // Highlight valid deployment tiles
        foreach (int tileIndex in tilesToCheck)
        {
            bool canDeploy = selectedTransport.CanUnloadUnitTo(unitToUnload, tileIndex);
            Color highlightColor = canDeploy ? validDeployTileColor : invalidDeployTileColor;
            HighlightTile(tileIndex, highlightColor);
        }
    }

    private void HighlightTile(int tileIndex, Color color)
    {
        if (grid == null || planet == null)
            return;

        int pIndex = selectedTransport != null ? selectedTransport.planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
        long key = ((long)pIndex << 32) ^ (uint)tileIndex;

        // Create a highlight object if it doesn't exist
        if (!tileHighlights.ContainsKey(key))
        {
            GameObject highlightObj = GameObject.CreatePrimitive(PrimitiveType.Plane);
            highlightObj.name = $"TileHighlight_{tileIndex}";
            highlightObj.GetComponent<Collider>().enabled = false;

            // Position at tile center, slightly above
            var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
            Vector3 tileCenter = ts != null ? ts.GetTileSurfacePosition(tileIndex) : Vector3.zero;
            highlightObj.transform.position = tileCenter + Vector3.up * 0.05f;
            
            // Scale the highlight to match tile size
            float tileSize = 0.2f; // Adjust as needed
            highlightObj.transform.localScale = new Vector3(tileSize, 1, tileSize);
            
            // Create a material for the highlight
            Shader shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogError("[TransportUIManager] No shader is available for transport tile highlights.");
                Destroy(highlightObj);
                return;
            }
            Material highlightMat = new Material(shader);
            if (highlightMat.HasProperty("_UnlitColor"))
                highlightMat.SetColor("_UnlitColor", color);
            else
                highlightMat.color = color;
            if (highlightMat.HasProperty("_SurfaceType"))
                highlightMat.SetFloat("_SurfaceType", 1);
            if (highlightMat.HasProperty("_Mode"))
                highlightMat.SetFloat("_Mode", 3);
            highlightMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            highlightMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            highlightMat.SetInt("_ZWrite", 0);
            highlightMat.DisableKeyword("_ALPHATEST_ON");
            highlightMat.EnableKeyword("_ALPHABLEND_ON");
            highlightMat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            highlightMat.renderQueue = 3000;
            
            // Apply material
            MeshRenderer renderer = highlightObj.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = highlightMat;
            
            // Store in dictionary
            tileHighlights[key] = highlightObj;
        }
        else
        {
            // Update existing highlight color
            GameObject highlightObj = tileHighlights[key];
            MeshRenderer renderer = highlightObj.GetComponent<MeshRenderer>();
            if (renderer.sharedMaterial.HasProperty("_UnlitColor"))
                renderer.sharedMaterial.SetColor("_UnlitColor", color);
            else
                renderer.sharedMaterial.color = color;
        }
    }

    private void ClearAllHighlights()
    {
        foreach (var highlight in tileHighlights.Values)
        {
            if (highlight != null)
            {
                var renderer = highlight.GetComponent<MeshRenderer>();
                if (renderer != null && renderer.sharedMaterial != null)
                    Destroy(renderer.sharedMaterial);
            }
            Destroy(highlight);
        }
        tileHighlights.Clear();
    }

    private void OnUnitLoaded(CombatUnit unit)
    {
        // Update UI
        UpdateCapacityText();
        ClearTransportedUnitsList();
        PopulateTransportedUnitsList();
    }

    private void OnUnitUnloaded(CombatUnit unit)
    {
        // Update UI
        UpdateCapacityText();
        ClearTransportedUnitsList();
        PopulateTransportedUnitsList();
    }

}
