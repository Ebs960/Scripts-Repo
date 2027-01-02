using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// The main screen in four corners. Top left: what the civilization has and what it is learning. Top right: the way to
/// every other screen, with crises, warnings and messages below. Bottom right: the map and the end of the turn. Bottom
/// left: whatever is selected. Built when the game starts from the parts of the Player UI prefab; switch "Four Corners" off on the
/// HudTopBar to get the old arrangement back.
/// </summary>
public partial class HudTopBar
{
    private const float Edge = 20f, StripHeight = 52f, TurnWidth = 384f, TurnHeight = 72f, MapHeight = 314f;
    private static readonly Color Deep = new Color(0.040f, 0.082f, 0.150f, 0.97f), Line = new Color(0.69f, 0.55f, 0.27f);

    /// <summary>Whether panels at the edge of the screen should take the places of the four corners.</summary>
    public static bool FourCorners { get; private set; } = true;

    private sealed class Notice { public GameObject root; public TextMeshProUGUI title, detail; public Image plate; }

    private HudYieldWidget scienceYieldWidget, cultureYieldWidget;
    private Image civEmblem;
    private Button victoryButton;
    private VictoryProgressPanel victory;
    private CrisisMissionTrackerUI crisisTracker;
    private Notice crisisNotice, famineNotice;
    private RectTransform noticeColumn;
    private bool minimapPlaced;
    private static HudTopBar shown;

    private void Awake()
    {
        FourCorners = fourCorners;
        shown = this;
        if (fourCorners) BuildFourCorners();
    }

    private void BuildFourCorners()
    {
        var canvas = (RectTransform)transform;
        BuildStrip(canvas);
        PlaceProgressCards(canvas);
        BuildScreenButtons(canvas);
        BuildEndTurn(canvas);
        BuildNotices(canvas);
        // Everything the new corners replace
        if (campaignBar != null) campaignBar.gameObject.SetActive(false);
        Transform sideBar = canvas.Find("Politics and Government Side Bar");
        if (sideBar != null) sideBar.gameObject.SetActive(false);
        layerDropdown = null; // the one on the minimap does the same
    }

    // ---------------------------------------------------------------- top left

    private void BuildStrip(RectTransform canvas)
    {
        Image strip = MapUi.Picture("Top Strip", canvas, Deep);
        strip.raycastTarget = true;
        Pin(strip.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, StripHeight));
        strip.rectTransform.SetAsFirstSibling();
        Image line = MapUi.Picture("Gold Line", strip.transform, Line);
        Pin(line.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 2f));

        RectTransform left = Row("Yields and Stores", strip.transform, 24f, TextAnchor.MiddleLeft);
        Pin(left, Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(Edge, 0f), Vector2.zero);
        FitWidth(left);

        // Science and culture are copies of the gold widget with the icons of the progress cards.
        var progress = GetComponentInChildren<HudScienceProgress>(true);
        var tradition = GetComponentInChildren<HudCultureProgress>(true);
        Sprite scienceIcon = IconOf(progress), cultureIcon = IconOf(tradition);
        if (goldYieldWidget != null)
        {
            if (scienceIcon != null) scienceYieldWidget = Instantiate(goldYieldWidget, left, false);
            if (cultureIcon != null) cultureYieldWidget = Instantiate(goldYieldWidget, left, false);
        }
        Adopt(foodYieldWidget, left);
        Adopt(goldYieldWidget, left);
        Adopt(scienceYieldWidget, left, scienceIcon, false);
        Adopt(cultureYieldWidget, left, cultureIcon, false);
        Adopt(policyYieldWidget, left);
        Adopt(faithYieldWidget, left);

        Image divider = MapUi.Picture("Divider", left, new Color(Line.r, Line.g, Line.b, 0.55f));
        var size = divider.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = 1.5f; size.preferredHeight = 30f;

        if (resourceCategoryWidgets != null)
            foreach (HudResourceCategoryWidget widget in resourceCategoryWidgets)
            {
                if (widget == null) continue;
                widget.transform.SetParent(left, false);
                widget.ArrangeInRow(28f, 19f);
            }

        RectTransform right = Row("Civilization", strip.transform, 10f, TextAnchor.MiddleRight);
        Pin(right, new Vector2(1f, 0f), Vector2.one, new Vector2(1f, 0.5f), new Vector2(-Edge, 0f), Vector2.zero);
        FitWidth(right);
        civEmblem = MapUi.Picture("Emblem", right, Color.white);
        civEmblem.preserveAspect = true;
        size = civEmblem.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = size.preferredHeight = 34f;
        civNameText = MapUi.Text("Civ Name", right, MenuUiTypography.Heading(), 22f, MapUi.Parchment);
    }

    private static Sprite IconOf(Component card)
    {
        var widget = card != null ? card.GetComponentInChildren<HudYieldWidget>(true) : null;
        return widget != null ? widget.Icon : null;
    }

    private static void Adopt(HudYieldWidget widget, RectTransform row, Sprite icon = null, bool showAmount = true)
    {
        if (widget == null) return;
        widget.transform.SetParent(row, false);
        widget.transform.SetAsLastSibling();
        widget.ArrangeInRow(32f, 20f, icon, showAmount);
    }

    private void PlaceProgressCards(RectTransform canvas)
    {
        float y = -StripHeight - 12f;
        foreach (Component card in new Component[] { GetComponentInChildren<HudScienceProgress>(true), GetComponentInChildren<HudCultureProgress>(true) })
        {
            if (card == null) continue;
            var rect = (RectTransform)card.transform;
            rect.SetParent(canvas, false);
            rect.SetSiblingIndex(1);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(Edge, y);
            rect.localScale = new Vector3(1.4f, 1.4f, 1f);
            y -= rect.sizeDelta.y * 1.4f + 8f;
        }
    }

    // ---------------------------------------------------------------- top right

    private void BuildScreenButtons(RectTransform canvas)
    {
        var area = MapUi.Box("Screens", canvas);
        area.SetSiblingIndex(1);
        Pin(area, Vector2.one, Vector2.one, Vector2.one, new Vector2(-Edge, -StripHeight - 12f), new Vector2(4f * 88f + 3f * 8f, 2f * 76f + 8f));
        var grid = area.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(88f, 76f);
        grid.spacing = new Vector2(8f, 8f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 4;

        // The first row is about the state, the second about the world.
        MakeScreenButton(area, "Government", "Your form of government, its bonuses and its leader.").onClick.AddListener(() => UIManager.Instance?.ShowGovernmentPanel(currentCiv));
        policyButton = MakeScreenButton(area, "Policies", "Choose the policies that shape your civilization.");
        MakeScreenButton(area, "Governors", "Appoint governors and give them cities.").onClick.AddListener(() => UIManager.Instance?.ShowGovernmentGovernors(currentCiv));
        religionButton = MakeScreenButton(area, "Religion", "Beliefs, holy sites and the spread of your faith.");
        diplomacyButton = MakeScreenButton(area, "Diplomacy", "Everyone you have met, and how they feel about you.");
        tradeButton = MakeScreenButton(area, "Trade", "Trade routes and deals. Needs the right culture first.");
        equipmentButton = MakeScreenButton(area, "Equipment", "Weapons, armor and gear in your stores.");
        victoryButton = MakeScreenButton(area, "Victory", "How close everyone is to winning.");
        victory = GetComponentInChildren<VictoryProgressPanel>(true);
        if (victory != null)
        {
            victory.Place(Vector2.one, new Vector2(-Edge, -BelowButtons));
            victoryButton.onClick.AddListener(() => { victory.Toggle(); PlaceNotices(); });
        }
    }

    private static Button MakeScreenButton(Transform parent, string label, string about)
    {
        Button button = MakeButton(label, parent, 8f);
        Image icon = MapUi.Picture("Icon", button.transform, new Color(0.95f, 0.84f, 0.60f), Resources.Load<Sprite>("HUD Icons/" + label));
        icon.preserveAspect = true;
        Pin(icon.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -11f), new Vector2(32f, 32f));
        TextMeshProUGUI text = MapUi.Text("Label", button.transform, MenuUiTypography.Body(), 15f, MapUi.Parchment);
        text.alignment = TextAlignmentOptions.Center;
        text.text = label;
        text.enableAutoSizing = true; text.fontSizeMin = 11f; text.fontSizeMax = 15f;
        Pin(text.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 7f), new Vector2(-8f, 22f));
        button.gameObject.AddComponent<SimpleTooltipTarget>().Bind(label, about);
        return button;
    }

    /// <summary>A navy plate with a golden rim that lights up under the cursor.</summary>
    private static Button MakeButton(string name, Transform parent, float radius)
    {
        Image rim = MapUi.Plate(name, parent, Color.white, radius);
        rim.raycastTarget = true;
        Image fill = MapUi.Plate("Fill", rim.transform, new Color(Deep.r, Deep.g, Deep.b, 1f), radius - 1f);
        Stretch(fill.rectTransform, 2f);
        var button = rim.gameObject.AddComponent<Button>();
        button.targetGraphic = rim;
        ColorBlock colors = button.colors;
        colors.normalColor = colors.selectedColor = Line;
        colors.highlightedColor = new Color(1f, 0.88f, 0.55f);
        colors.pressedColor = new Color(0.55f, 0.43f, 0.20f);
        colors.disabledColor = new Color(0.35f, 0.36f, 0.40f);
        button.colors = colors;
        rim.gameObject.AddComponent<CanvasGroup>();
        UIManager.Instance?.WireUIInteractions(rim.gameObject);
        return button;
    }

    // ---------------------------------------------------------------- bottom right

    private void BuildEndTurn(RectTransform canvas)
    {
        Image rim = MapUi.Plate("End Turn", canvas, Color.white, 9f);
        rim.raycastTarget = true;
        Pin(rim.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-16f, 14f + MapHeight + 6f), new Vector2(TurnWidth, TurnHeight));
        rim.rectTransform.SetSiblingIndex(1);
        Stretch(MapUi.Plate("Edge", rim.transform, new Color(0.40f, 0.29f, 0.10f), 8f).rectTransform, 2f);
        Stretch(MapUi.Plate("Shade", rim.transform, new Color(0.73f, 0.55f, 0.23f), 7f).rectTransform, 3.5f);
        Image shine = MapUi.Plate("Shine", rim.transform, new Color(0.90f, 0.76f, 0.44f), 7f);
        Stretch(shine.rectTransform, 3.5f);
        shine.rectTransform.offsetMin = new Vector2(3.5f, TurnHeight * 0.42f);
        endTurnButton = rim.gameObject.AddComponent<Button>();
        endTurnButton.targetGraphic = rim;
        ColorBlock colors = endTurnButton.colors;
        colors.normalColor = colors.selectedColor = new Color(0.96f, 0.86f, 0.62f);
        colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(0.70f, 0.55f, 0.30f);
        colors.disabledColor = new Color(0.45f, 0.42f, 0.36f);
        endTurnButton.colors = colors;
        rim.gameObject.AddComponent<CanvasGroup>();

        var ink = new Color(0.13f, 0.09f, 0.03f);
        TextMeshProUGUI title = MapUi.Text("Title", rim.transform, MenuUiTypography.Heading(), 27f, ink, FontStyles.Bold);
        title.alignment = TextAlignmentOptions.Center;
        title.text = "End Turn";
        Pin(title.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f), new Vector2(0f, -7f), new Vector2(-20f, 34f));
        RectTransform date = Row("Date", rim.transform, 7f, TextAnchor.MiddleCenter);
        Pin(date, Vector2.zero, new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(-20f, 22f));
        seasonText = MapUi.Text("Season", date, MenuUiTypography.Body(), 17f, ink, FontStyles.Bold);
        MapUi.Text("Dot", date, MenuUiTypography.Body(), 17f, ink, FontStyles.Bold).text = "•";
        roundText = MapUi.Text("Turn", date, MenuUiTypography.Body(), 17f, ink, FontStyles.Bold);
        UIManager.Instance?.WireUIInteractions(rim.gameObject);
    }

    // The minimap has a canvas of its own and may come to life later than this one.
    private void PlaceMinimap()
    {
        var minimap = FindAnyObjectByType<MinimapUI>(FindObjectsInactive.Include);
        RectTransform panel = minimap != null ? minimap.Panel : null;
        if (panel == null) return;
        minimapPlaced = true;
        var scaler = panel.GetComponentInParent<CanvasScaler>(true);
        if (scaler != null)
        {   // the same size on every screen as the rest
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
        }
        panel.anchoredPosition = new Vector2(-12f, 10f);
        PlaceEndTurn(panel);

        // One row above the map: layer, star map, map mode
        TMP_Dropdown layers = minimap.layerDropdown, modes = minimap.ModeDropdown;
        if (layers != null) SetRow((RectTransform)layers.transform, 72f, 122f);
        if (modes != null)
        {
            var row = (RectTransform)modes.transform;
            SetRow(row, 294f, 134f);
            if (row.Find("Selector Art") is RectTransform art)
            {
                art.sizeDelta = new Vector2(142f, art.sizeDelta.y);
                if (layers != null && layers.transform.Find("Selector Art") == null)
                {
                    RectTransform copy = Instantiate(art, layers.transform, false);
                    copy.name = art.name;
                    copy.SetAsFirstSibling();
                    copy.sizeDelta = new Vector2(130f, art.sizeDelta.y);
                    if (layers.TryGetComponent(out Image plain) && modes.TryGetComponent(out Image model)) { plain.sprite = model.sprite; plain.color = model.color; }
                }
            }
        }
        Transform stars = campaignBar != null ? campaignBar.Find("Space Map Button") : null;
        if (stars is RectTransform starMap)
        {
            starMap.SetParent(panel, false);
            SetRow(starMap, 198f, 92f);
        }
    }

    // The button stands on the row of the map, however tall the map turns out to be.
    private void PlaceEndTurn(RectTransform panel)
    {
        if (endTurnButton == null) return;
        float top = (262f + 17f) * Mathf.Max(1f, panel.localScale.y); // the upper edge of that row, see SetRow
        ((RectTransform)endTurnButton.transform).anchoredPosition = new Vector2(-16f, 10f + top + 6f);
    }

    private static void SetRow(RectTransform rect, float x, float width)
    {
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(x, 262f);
        rect.sizeDelta = new Vector2(width, 34f);
    }

    // ---------------------------------------------------------------- warnings and messages, below the buttons

    private const float BelowButtons = StripHeight + 12f + 160f + 12f;

    private void BuildNotices(RectTransform canvas)
    {
        RectTransform column = noticeColumn = MapUi.Box("Warnings", canvas);
        column.SetSiblingIndex(1);
        Pin(column, Vector2.one, Vector2.one, Vector2.one, new Vector2(-Edge, -BelowButtons), new Vector2(TurnWidth, 0f));
        var stack = column.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = 8f;
        stack.childAlignment = TextAnchor.UpperRight;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = stack.childForceExpandHeight = false;
        column.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        crisisTracker = GetComponentInChildren<CrisisMissionTrackerUI>(true);
        crisisTracker?.HideTracker();
        crisisNotice = MakeNotice(column, "Crisis", new Color(0.37f, 0.12f, 0.12f, 0.97f), new Color(0.88f, 0.47f, 0.36f), () => crisisTracker?.ShowDetails());
        famineNotice = MakeNotice(column, "Alert", new Color(0.30f, 0.20f, 0.07f, 0.97f), new Color(0.90f, 0.66f, 0.28f), ShowStarvingBand);
    }

    // The victory window opens in the same place and pushes them down.
    private void PlaceNotices()
    {
        if (noticeColumn == null) return;
        float top = BelowButtons + (victory != null && victory.IsOpen ? victory.Height + 12f : 0f);
        noticeColumn.anchoredPosition = new Vector2(-Edge, -top);
    }

    /// <summary>Puts a passing message below the buttons and warnings in the upper right corner.</summary>
    public static void PlaceMessage(RectTransform card)
    {
        if (!FourCorners || shown == null || shown.noticeColumn == null || card == null) return;
        shown.PlaceNotices();
        LayoutRebuilder.ForceRebuildLayoutImmediate(shown.noticeColumn);
        float warnings = shown.noticeColumn.rect.height;
        card.anchorMin = card.anchorMax = card.pivot = Vector2.one;
        card.anchoredPosition = new Vector2(-Edge, shown.noticeColumn.anchoredPosition.y - (warnings > 1f ? warnings + 8f : 0f));
    }

    private static Notice MakeNotice(Transform parent, string icon, Color fill, Color rim, UnityAction action)
    {
        // The rounded pictures lie behind the row and take no part in the layout, so the text decides the height.
        RectTransform root = MapUi.Box(icon + " Notice", parent);
        Image plate = MapUi.Plate("Rim", root, rim, 26f), inner = MapUi.Plate("Fill", root, fill, 24f);
        plate.raycastTarget = true;
        foreach (Image picture in new[] { plate, inner })
            picture.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Stretch(plate.rectTransform, 0f);
        Stretch(inner.rectTransform, 2f);
        var row = root.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(16, 24, 7, 8);
        row.spacing = 12f;
        row.childAlignment = TextAnchor.MiddleLeft;
        row.childControlWidth = row.childControlHeight = true;
        row.childForceExpandWidth = row.childForceExpandHeight = false;
        Image sign = MapUi.Picture("Icon", root, Color.white, Resources.Load<Sprite>("HUD Icons/" + icon));
        sign.preserveAspect = true;
        var size = sign.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = size.preferredHeight = 28f;
        var lines = MapUi.Box("Lines", root).gameObject.AddComponent<VerticalLayoutGroup>();
        lines.childControlWidth = lines.childControlHeight = true;
        lines.childForceExpandWidth = lines.childForceExpandHeight = false;
        var notice = new Notice
        {
            root = root.gameObject, plate = plate,
            title = MapUi.Text("Title", lines.transform, MenuUiTypography.Body(), 17f, MapUi.Parchment, FontStyles.Bold),
            detail = MapUi.Text("Detail", lines.transform, MenuUiTypography.Body(), 15f, new Color(0.92f, 0.84f, 0.76f)),
        };
        foreach (TextMeshProUGUI text in new[] { notice.title, notice.detail })
        {
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.gameObject.AddComponent<TextWidthCap>().widest = 290f;
        }
        var button = root.gameObject.AddComponent<Button>();
        button.targetGraphic = plate;
        button.onClick.AddListener(action);
        UIManager.Instance?.WireUIInteractions(root.gameObject);
        notice.root.SetActive(false);
        return notice;
    }

    private static void Show(Notice notice, bool visible, string title = null, string detail = null)
    {
        if (notice == null) return;
        if (notice.root.activeSelf != visible) notice.root.SetActive(visible);
        if (!visible) return;
        if (notice.title.text != title) notice.title.text = title;
        if (notice.detail.text != detail) notice.detail.text = detail;
    }

    private void ShowStarvingBand()
    {
        Band hungry = currentCiv?.bands?.FirstOrDefault(band => band != null && band.IsStarving);
        if (hungry == null) return;
        FindAnyObjectByType<PlanetaryCameraManager>()?.JumpToWorldPoint(hungry.transform.position);
        UnitSelectionManager.Instance?.SelectBand(hungry);
    }

    // ---------------------------------------------------------------- keeping it up to date

    private void RefreshCorners()
    {
        if (!fourCorners || currentCiv == null) return;
        Sprite emblem = currentCiv.civData != null ? currentCiv.civData.icon : null;
        if (civEmblem != null)
        {
            civEmblem.sprite = emblem;
            civEmblem.gameObject.SetActive(emblem != null);
        }
        scienceYieldWidget?.Bind("Science", 0, currentCiv.cachedSciencePerTurn, null, currentCiv);
        cultureYieldWidget?.Bind("Culture", 0, currentCiv.cachedCulturePerTurn, null, currentCiv);
        WatchCorners();
    }

    // Runs a few times a second.
    private void WatchCorners()
    {
        if (!fourCorners) return;
        if (!minimapPlaced) PlaceMinimap();
        if (victoryButton != null) victoryButton.interactable = victory != null && victory.CanOpen;
        Dim(victoryButton); Dim(tradeButton); Dim(endTurnButton);
        PlaceNotices();
        string crisis = null, mission = null;
        Show(crisisNotice, crisisTracker != null && crisisTracker.TryGetHeadline(out crisis, out mission), crisis, mission);
        int hungry = 0;
        if (currentCiv?.bands != null) foreach (Band band in currentCiv.bands) if (band != null && band.IsStarving) hungry++;
        Show(famineNotice, hungry > 0, hungry == 1 ? "A band is starving" : $"{hungry} bands are starving", "Click to find it");
    }

    private static void Dim(Button button)
    {
        if (button != null && button.TryGetComponent(out CanvasGroup group)) group.alpha = button.interactable ? 1f : 0.55f;
    }

    // ---------------------------------------------------------------- shapes

    private static void Pin(RectTransform rect, Vector2 from, Vector2 to, Vector2 pivot, Vector2 at, Vector2 size)
    {
        rect.anchorMin = from; rect.anchorMax = to; rect.pivot = pivot;
        rect.anchoredPosition = at; rect.sizeDelta = size;
    }

    private static void Stretch(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.one * inset; rect.offsetMax = Vector2.one * -inset;
    }

    private static RectTransform Row(string name, Transform parent, float spacing, TextAnchor alignment)
    {
        RectTransform row = MapUi.Box(name, parent);
        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = spacing;
        layout.childAlignment = alignment;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        return row;
    }

    private static void FitWidth(RectTransform row) => row.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
}

/// <summary>Puts the icon and the numbers of a widget side by side in one line.</summary>
internal static class HudRow
{
    public static void Arrange(GameObject root, Image icon, float iconSize, float textSize, params TMP_Text[] texts)
    {
        if (!root.TryGetComponent(out HorizontalLayoutGroup row)) row = root.AddComponent<HorizontalLayoutGroup>();
        row.spacing = 6f;
        row.childAlignment = TextAnchor.MiddleLeft;
        row.childControlWidth = row.childControlHeight = true;
        row.childForceExpandWidth = row.childForceExpandHeight = false;
        if (!root.TryGetComponent(out LayoutElement place)) place = root.AddComponent<LayoutElement>();
        place.minHeight = 42f;
        root.transform.localScale = Vector3.one;
        // The whole cell answers to the cursor, not only the icon.
        if (!root.TryGetComponent(out Graphic area))
        {
            area = root.AddComponent<Image>();
            area.color = Color.clear;
        }
        area.raycastTarget = true;
        if (icon != null)
        {
            icon.preserveAspect = true;
            if (!icon.TryGetComponent(out LayoutElement size)) size = icon.gameObject.AddComponent<LayoutElement>();
            size.minWidth = size.minHeight = size.preferredWidth = size.preferredHeight = iconSize;
        }
        foreach (TMP_Text text in texts)
        {
            if (text == null) continue;
            text.enableAutoSizing = false;
            text.fontSize = textSize;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.margin = Vector4.zero;
            text.raycastTarget = false;
        }
    }
}

/// <summary>Lets a text take the width it needs up to a limit, beyond which it is cut off.</summary>
internal sealed class TextWidthCap : MonoBehaviour, ILayoutElement
{
    public float widest = 300f;
    private TMP_Text text;

    private TMP_Text Text => text != null ? text : text = GetComponent<TMP_Text>();
    public void CalculateLayoutInputHorizontal() { }
    public void CalculateLayoutInputVertical() { }
    public float minWidth => -1f;
    public float preferredWidth => Mathf.Min(widest, Text.preferredWidth);
    public float flexibleWidth => -1f;
    public float minHeight => -1f;
    public float preferredHeight => -1f;
    public float flexibleHeight => -1f;
    public int layoutPriority => 2;
}

/// <summary>
/// Panels about the current selection stand in the lower left corner. The tile card keeps to the right of them.
/// </summary>
public static class LeftDock
{
    public const float Edge = 20f;
    private static readonly List<RectTransform> Panels = new List<RectTransform>();

    /// <summary>Moves a panel to the left edge of its canvas and remembers it. Its height above the edge stays.</summary>
    public static void Add(RectTransform panel, bool move = true)
    {
        if (panel == null || !HudTopBar.FourCorners) return;
        if (move)
        {
            panel.anchorMin = new Vector2(0f, panel.anchorMin.y);
            panel.anchorMax = new Vector2(0f, panel.anchorMax.y);
            panel.anchoredPosition = new Vector2(Edge + panel.sizeDelta.x * panel.pivot.x * panel.localScale.x, panel.anchoredPosition.y);
        }
        if (!Panels.Contains(panel)) Panels.Add(panel);
    }

    private static readonly Vector3[] Corners = new Vector3[4];

    /// <summary>The right edge in pixels of the widest panel on display, or 0.</summary>
    public static float RightEdge()
    {
        float edge = 0f;
        for (int i = Panels.Count - 1; i >= 0; i--)
        {
            if (Panels[i] == null) { Panels.RemoveAt(i); continue; }
            if (!Panels[i].gameObject.activeInHierarchy) continue;
            Panels[i].GetWorldCorners(Corners);
            edge = Mathf.Max(edge, Corners[2].x);
        }
        return edge;
    }
}
