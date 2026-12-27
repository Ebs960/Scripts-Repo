using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class FactionSelectionPresentation : MonoBehaviour
{
    private MainMenuManager menu;
    private RectTransform root;
    private RectTransform roster;
    private RectTransform detailArea;
    private RectTransform heroSlot;
    private RectTransform heroViewport;
    private RectTransform header;
    private RectTransform footer;
    [SerializeField] private ScrollRect rosterScroll;
    [SerializeField] private ScrollRect detailsScroll;
    [SerializeField] private ScrollRect bonusesScroll;
    [SerializeField] private Sprite uniqueUnitFallback;
    [SerializeField] private Sprite uniqueBuildingFallback;
    [SerializeField] private AspectRatioFitter artworkFitter;
    [SerializeField] private TextMeshProUGUI artworkPlaceholder;
    [Header("Leader screen")]
    [SerializeField] private Image chosenCivilizationIcon;
    [SerializeField] private TextMeshProUGUI chosenCivilizationName;
    private const float RowHeight = 60f;
    private const float CivilizationRowHeight = 88f;
    private static readonly Color RowLabelColor = new(.93f, .94f, .96f, 1f);
    private static readonly Color SelectedRowLabelColor = new(1f, .84f, .50f, 1f);
    private readonly List<GameObject> uniqueRows = new();
    private readonly HashSet<ScriptableObject> displayedUniques = new();
    private bool usesSavedLayout;
    private Vector2 lastSize;
    private GameObject lastFocusedRow;

    public void Initialize(MainMenuManager manager)
    {
        if (menu != null) return;
        menu = manager;
        var panel = (RectTransform)menu.civSelectionPanel.transform;
        if (rosterScroll != null)
        {
            BindSavedLayout(panel, false);
            return;
        }
        InitializePlainShell(panel);
    }

    public void ConfigureLeaderButton(Button button, string name)
    {
        ConfigureRow(button, name, 24f);
    }

    /// <summary>One roster row. Civilizations and leaders share it so both screens read the same.</summary>
    private void ConfigureRow(Button button, string name, float labelInset, float rowHeight = RowHeight, float labelSize = 26f)
    {
        var image = button.GetComponent<Image>() ?? button.gameObject.AddComponent<Image>();
        image.sprite = null;
        image.overrideSprite = null;
        image.color = Color.white;
        image.raycastTarget = true;
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;
        button.interactable = true;

        var layout = button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();
        layout.ignoreLayout = false;
        layout.minHeight = layout.preferredHeight = rowHeight;

        if (button.transform.Find("Selection Accent") == null)
        {
            var accent = CreateImage("Selection Accent", button.transform, new Color(.86f, .66f, .31f, 1f));
            accent.raycastTarget = false;
            SetRect(accent.rectTransform, Vector2.zero, Vector2.up, new Vector2(0f, 8f), new Vector2(4f, -8f));
        }

        var label = button.GetComponentInChildren<TextMeshProUGUI>(true) ?? CreateText("Name", button.transform, name);
        Move(label.rectTransform, button.transform);
        label.gameObject.SetActive(true);
        label.text = name;
        ConfigureText(label, labelSize);
        if (menu.selectedCivName != null)
        {
            label.font = menu.selectedCivName.font;
            label.fontSharedMaterial = menu.selectedCivName.fontSharedMaterial;
        }
        label.enableAutoSizing = true;
        label.fontSizeMin = 16f;
        label.fontSizeMax = labelSize;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        SetRect(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(labelInset, 4f), new Vector2(-12f, -4f));
        SetRowSelected(button, false);
    }

    /// <summary>Highlights a roster row with a navy fill, a thin gold edge and a gold name.</summary>
    public static void SetRowSelected(Button button, bool selected)
    {
        var colors = button.colors;
        colors.normalColor = selected ? new Color(.12f, .22f, .35f, 1f) : new Color(.12f, .22f, .35f, 0f);
        colors.highlightedColor = selected ? colors.normalColor : new Color(.10f, .18f, .29f, .8f);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color(.08f, .14f, .23f, 1f);
        colors.colorMultiplier = 1f;
        button.colors = colors;
        var accent = button.transform.Find("Selection Accent");
        if (accent != null) accent.gameObject.SetActive(selected);
        var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null) label.color = selected ? SelectedRowLabelColor : RowLabelColor;
    }

    /// <summary>Keeps the civilization visible while its leader is being chosen.</summary>
    public void ShowChosenCivilization(CivData civ)
    {
        if (chosenCivilizationName != null) chosenCivilizationName.text = civ != null ? civ.civName : string.Empty;
        if (chosenCivilizationIcon == null) return;
        chosenCivilizationIcon.sprite = civ != null ? civ.icon : null;
        chosenCivilizationIcon.enabled = chosenCivilizationIcon.sprite != null;
    }

    private void InitializePlainShell(RectTransform panel)
    {
        SetRect(panel, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        var background = CreateImage("FactionSelectionShell", panel, new Color(.025f, .04f, .065f, 1f));
        background.raycastTarget = true;
        root = background.rectTransform;
        SetRect(root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

        header = CreateRect("CivilizationHeader", root);
        if (menu.selectedCivIcon != null)
        {
            Move(menu.selectedCivIcon.rectTransform, header);
            menu.selectedCivIcon.preserveAspect = true;
            menu.selectedCivIcon.raycastTarget = false;
            SetRect(menu.selectedCivIcon.rectTransform, Vector2.zero, Vector2.up, Vector2.zero, new Vector2(64f, 0f));
        }
        if (menu.selectedCivName != null)
        {
            Move(menu.selectedCivName.rectTransform, header);
            ConfigureText(menu.selectedCivName, 36f);
            menu.selectedCivName.enableAutoSizing = true;
            menu.selectedCivName.fontSizeMin = 20f;
            menu.selectedCivName.fontSizeMax = 36f;
            SetRect(menu.selectedCivName.rectTransform, Vector2.zero, Vector2.one, new Vector2(84f, 0f), Vector2.zero);
        }

        rosterScroll = CreateScroll("CivilizationRoster", root);
        roster = rosterScroll.content;
        menu.civButtonContainer = roster;
        detailArea = CreateRect("CivilizationDetails", root);
        heroSlot = CreateRect("HeroArtworkSlot", detailArea);
        var viewportImage = CreateImage("HeroArtworkViewport", heroSlot, new Color(.045f, .07f, .11f, 1f));
        heroViewport = viewportImage.rectTransform;
        heroViewport.gameObject.AddComponent<RectMask2D>();
        var viewportFitter = heroViewport.gameObject.AddComponent<AspectRatioFitter>();
        viewportFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        viewportFitter.aspectRatio = 16f / 9f;
        artworkPlaceholder = CreateText("ArtworkPlaceholder", heroViewport, "Choose a civilization");
        artworkPlaceholder.alignment = TextAlignmentOptions.Center;
        SetRect(artworkPlaceholder.rectTransform, Vector2.zero, Vector2.one, new Vector2(16f, 16f), new Vector2(-16f, -16f));

        if (menu.selectedCivArtwork == menu.selectedCivIcon && menu.selectedCivArtwork != null)
        {
            Debug.LogWarning("[Faction Selection] Hero artwork must be separate from the civilization emblem. Creating a dedicated Image.", menu);
            menu.selectedCivArtwork = null;
        }
        if (menu.selectedCivArtwork == null)
            menu.selectedCivArtwork = CreateImage("HeroArtwork", heroViewport, Color.white);
        else
            Move(menu.selectedCivArtwork.rectTransform, heroViewport);
        menu.selectedCivArtwork.transform.SetAsLastSibling();
        menu.selectedCivArtwork.raycastTarget = false;
        menu.selectedCivArtwork.maskable = true;
        menu.selectedCivArtwork.type = Image.Type.Simple;
        menu.selectedCivArtwork.preserveAspect = true;
        menu.selectedCivArtwork.color = Color.white;
        artworkFitter = menu.selectedCivArtwork.GetComponent<AspectRatioFitter>()
            ?? menu.selectedCivArtwork.gameObject.AddComponent<AspectRatioFitter>();
        artworkFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

        detailsScroll = CreateScroll("DescriptionAndBonuses", detailArea);
        AddDetailText(menu.selectedCivDescription);
        CreateText("BonusesHeading", detailsScroll.content, "Civilization Bonuses");
        AddDetailText(menu.selectedCivBonuses);

        footer = CreateRect("FactionNavigation", root);
        ConfigureNavigationButton(menu.backFromCivButton, false);
        ConfigureNavigationButton(menu.selectCivButton, true);

        foreach (Transform child in panel)
            if (child != root) child.gameObject.SetActive(false);
        ApplyLayout();
        ShowArtwork(null, false);
    }

    public void InitializeLeader(MainMenuManager manager)
    {
        if (menu != null) return;
        menu = manager;
        BindSavedLayout((RectTransform)menu.leaderSelectionPanel.transform, true);
    }

    private void BindSavedLayout(RectTransform panel, bool leader)
    {
        usesSavedLayout = true;
        root = panel;
        SetRect(panel, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        roster = rosterScroll.content;
        if (leader)
        {
            menu.leaderButtonContainer = roster;
            ShowLeaderArtwork(null, false);
        }
        else
        {
            menu.civButtonContainer = roster;
            ShowArtwork(null, false);
        }
    }


    public Button CreateCivilizationButton()
    {
        var image = CreateImage("CivilizationButton", roster, Color.white);
        return image.gameObject.AddComponent<Button>();
    }

    public void ConfigureCivilizationButton(Button button, CivData civ, Sprite placeholder)
    {
        Move((RectTransform)button.transform, roster);
        button.transform.SetAsLastSibling();
        ConfigureRow(button, civ.civName, 100f, CivilizationRowHeight, 30f);
        var existing = button.transform.Find("FactionEmblem");
        var emblem = existing != null ? existing.GetComponent<Image>() : CreateImage("FactionEmblem", button.transform, Color.white);
        Move(emblem.rectTransform, button.transform);
        emblem.sprite = civ.icon != null ? civ.icon : placeholder;
        emblem.overrideSprite = null;
        emblem.preserveAspect = true;
        emblem.raycastTarget = false;
        emblem.gameObject.SetActive(emblem.sprite != null);
        SetRect(emblem.rectTransform, new Vector2(0f, .5f), new Vector2(0f, .5f), new Vector2(16f, -34f), new Vector2(84f, 34f));
    }

    public void ShowArtwork(Sprite artwork, bool hasSelection)
    {
        ShowArtwork(menu.selectedCivArtwork, artwork, hasSelection ? "Artwork not yet assigned" : "Choose a civilization");
    }

    public void ShowLeaderArtwork(Sprite artwork, bool hasSelection)
    {
        ShowArtwork(menu.leaderSelectionBackgroundImage, artwork, hasSelection ? "Artwork not yet assigned" : "Choose a leader");
    }

    private void ShowArtwork(Image image, Sprite artwork, string placeholder)
    {
        image.overrideSprite = null;
        image.sprite = artwork;
        image.enabled = artwork != null;
        if (artworkFitter != null && artwork != null)
            artworkFitter.aspectRatio = artwork.rect.width / artwork.rect.height;
        if (artworkPlaceholder != null)
        {
            artworkPlaceholder.gameObject.SetActive(artwork == null);
            artworkPlaceholder.text = placeholder;
        }
    }

    public void ResetScroll()
    {
        Canvas.ForceUpdateCanvases();
        rosterScroll.StopMovement();
        rosterScroll.verticalNormalizedPosition = 1f;
        ResetDetailsScroll();
    }

    public void ResetDetailsScroll()
    {
        detailsScroll.StopMovement();
        detailsScroll.verticalNormalizedPosition = 1f;
        if (bonusesScroll != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(bonusesScroll.content);
            bonusesScroll.StopMovement();
            bonusesScroll.verticalNormalizedPosition = 1f;
        }
    }

    public void ShowCivilizationUniques(CivData civ)
    {
        ClearUniques();
        if (civ == null) return;

        AddUnitReplacements(civ.uniqueUnitReplacements);
        if (civ.uniqueUnits != null)
            foreach (var unit in civ.uniqueUnits)
                AddUniqueUnit(unit);
        if (civ.uniqueBuildings != null)
            foreach (var building in civ.uniqueBuildings)
                if (building != null) AddUniqueBuilding(building, building.replacesBuilding);
    }

    public void ShowLeaderUniques(LeaderData leader)
    {
        ClearUniques();
        if (leader == null) return;

        AddUnitReplacements(leader.uniqueUnits);
        if (leader.uniqueBuildings != null)
            foreach (var entry in leader.uniqueBuildings)
                if (entry != null) AddUniqueBuilding(entry.uniqueBuilding, entry.replacesBuilding);
    }

    private void ClearUniques()
    {
        foreach (var row in uniqueRows)
        {
            row.SetActive(false);
            Destroy(row);
        }
        uniqueRows.Clear();
        displayedUniques.Clear();
    }

    private void AddUnitReplacements(UniqueUnitDefinition[] units)
    {
        if (units == null) return;
        foreach (var entry in units)
            if (entry != null) AddUniqueUnit(entry.uniqueUnit, entry.replacesUnit);
    }

    private void AddUniqueUnit(CombatUnitData unit, CombatUnitData replacement = null)
    {
        if (unit == null || !displayedUniques.Add(unit)) return;
        var sprite = unit.icon;
        if (sprite == null && replacement != null) sprite = replacement.icon;
        AddUniqueRow(unit.unitName, "Unique Unit", sprite != null ? sprite : uniqueUnitFallback);
    }

    private void AddUniqueBuilding(BuildingData building, BuildingData replacement)
    {
        if (building == null || !displayedUniques.Add(building)) return;
        var sprite = building.icon;
        if (sprite == null && replacement != null) sprite = replacement.icon;
        AddUniqueRow(building.buildingName, "Unique Building", sprite != null ? sprite : uniqueBuildingFallback);
    }

    private void AddUniqueRow(string displayName, string category, Sprite sprite)
    {
        var content = bonusesScroll != null ? bonusesScroll.content : detailsScroll.content;
        var row = CreateImage("Unique Content Row", content, new Color(.03f, .08f, .14f, .7f));
        row.transform.SetSiblingIndex(uniqueRows.Count);
        uniqueRows.Add(row.gameObject);

        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(8, 8, 6, 6);
        layout.spacing = 12f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        if (sprite != null)
        {
            var icon = CreateImage("Icon", row.transform, Color.white);
            icon.sprite = sprite;
            icon.preserveAspect = true;
            var size = icon.gameObject.AddComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = size.preferredHeight = 48f;
        }

        var label = CreateText("Name and Category", row.transform,
            $"<b>{displayName}</b>\n<size=75%>{category}</size>");
        label.fontSize = 23f;
        label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
    }

    private void LateUpdate()
    {
        if (root == null) return;
        if (!usesSavedLayout && lastSize != root.rect.size) ApplyLayout();
        var focused = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (focused == lastFocusedRow) return;
        lastFocusedRow = focused;
        if (focused == null || !focused.transform.IsChildOf(roster)) return;
        Canvas.ForceUpdateCanvases();
        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(rosterScroll.viewport, focused.transform);
        var viewport = rosterScroll.viewport.rect;
        float offset = bounds.max.y > viewport.yMax ? viewport.yMax - bounds.max.y
            : bounds.min.y < viewport.yMin ? viewport.yMin - bounds.min.y : 0f;
        roster.anchoredPosition += new Vector2(0f, offset);
    }

    private void ApplyLayout()
    {
        lastSize = root.rect.size;
        float width = lastSize.x;
        float height = lastSize.y;
        const float margin = 24f;
        SetRect(header, Vector2.up, Vector2.one, new Vector2(margin, -88f), new Vector2(-margin, -margin));
        SetRect(footer, Vector2.zero, Vector2.right, new Vector2(margin, margin), new Vector2(-margin, 88f));
        float bodyHeight = Mathf.Max(0f, height - 224f);
        float bodyWidth = Mathf.Max(0f, width - margin * 2f);
        if (width < 900f)
        {
            float rosterHeight = Mathf.Min(280f, bodyHeight * .28f);
            SetRect((RectTransform)rosterScroll.transform, Vector2.up, Vector2.one,
                new Vector2(margin, -112f - rosterHeight), new Vector2(-margin, -112f));
            SetRect(detailArea, Vector2.zero, Vector2.one, new Vector2(margin, 112f), new Vector2(-margin, -136f - rosterHeight));
            bodyHeight = Mathf.Max(0f, bodyHeight - rosterHeight - margin);
        }
        else
        {
            float rosterWidth = Mathf.Clamp(bodyWidth * .25f, 240f, 400f);
            SetRect((RectTransform)rosterScroll.transform, Vector2.zero, Vector2.up,
                new Vector2(margin, 112f), new Vector2(margin + rosterWidth, -112f));
            SetRect(detailArea, Vector2.zero, Vector2.one,
                new Vector2(margin * 2f + rosterWidth, 112f), new Vector2(-margin, -112f));
            bodyWidth -= rosterWidth + margin;
        }
        float artHeight = Mathf.Min(bodyWidth * 9f / 16f, bodyHeight * .6f);
        SetRect(heroSlot, Vector2.up, Vector2.one, new Vector2(0f, -artHeight), Vector2.zero);
        SetRect((RectTransform)detailsScroll.transform, Vector2.zero, Vector2.one,
            Vector2.zero, new Vector2(0f, -artHeight - 16f));
    }

    private void ConfigureNavigationButton(Button button, bool next)
    {
        if (button == null) return;
        Move((RectTransform)button.transform, footer);
        SetRect((RectTransform)button.transform, new Vector2(next ? .52f : 0f, 0f),
            new Vector2(next ? 1f : .48f, 1f), Vector2.zero, Vector2.zero);
        var colors = button.colors;
        colors.normalColor = new Color(.18f, .24f, .33f, 1f);
        colors.highlightedColor = new Color(.35f, .37f, .36f, 1f);
        colors.selectedColor = new Color(.35f, .37f, .36f, 1f);
        colors.pressedColor = new Color(.12f, .18f, .27f, 1f);
        colors.disabledColor = new Color(.12f, .15f, .19f, .6f);
        colors.colorMultiplier = 1f;
        button.colors = colors;
        var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null) label.color = new Color(.85f, .78f, .60f, 1f);
    }

    private void AddDetailText(TextMeshProUGUI text)
    {
        AddDetailText(text, detailsScroll);
    }

    private static void AddDetailText(TextMeshProUGUI text, ScrollRect scroll)
    {
        if (text == null) return;
        Move(text.rectTransform, scroll.content);
        ConfigureText(text, 24f);
        text.enableAutoSizing = false;
    }

    private TextMeshProUGUI CreateText(string name, Transform parent, string value)
    {
        var text = CreateRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        if (menu.selectedCivDescription != null) text.font = menu.selectedCivDescription.font;
        text.text = value;
        ConfigureText(text, 24f);
        return text;
    }

    private static void ConfigureText(TextMeshProUGUI text, float size)
    {
        text.fontSize = size;
        text.color = new Color(.87f, .87f, .84f, 1f);
        text.alignment = TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
    }

    private static ScrollRect CreateScroll(string name, Transform parent)
    {
        var image = CreateImage(name, parent, new Color(.035f, .055f, .09f, 1f));
        image.raycastTarget = true;
        image.gameObject.AddComponent<RectMask2D>();
        var scroll = image.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = image.rectTransform;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 36f;
        scroll.content = CreateRect("Content", image.transform);
        SetRect(scroll.content, Vector2.up, Vector2.one, Vector2.zero, Vector2.zero);
        scroll.content.pivot = Vector2.up;
        var layout = scroll.content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(8, 8, 8, 8);
        layout.spacing = 12f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        var fitter = scroll.content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        return scroll;
    }

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        var image = CreateRect(name, parent).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.gameObject.layer = parent.gameObject.layer;
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Move(RectTransform rect, Transform parent)
    {
        rect.SetParent(parent, false);
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        rect.gameObject.SetActive(true);
    }

    private static void SetRect(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }
}
