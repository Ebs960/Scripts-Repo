using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The Band panel in the lower left corner: a low window with the actions of the Band, which grows upward when the
/// player wants to build, recruit or look after the garrison.
/// </summary>
public sealed partial class BandPanel
{
    private enum Section { None, Camp, Garrison }

    private const float OpenHeight = 780f, HeaderBottom = 116f, SideInset = 50f, BottomInset = 42f, DockHeight = 210f;
    // The frame is painted for a window of this size and reaches a little beyond it on every side.
    private const float PaintedWidth = 640f, PaintedHeight = 780f, FrameLeft = 23f, FrameRight = 19f, FrameBottom = 24f, FrameTop = 20f, FramePiece = 112f;

    private RectTransform window, dock;
    private RawImage frameTop, frameBottom;
    private ScrollRect details;
    private TMP_Text statusLine, storesLine;
    private Button campButton, garrisonButton, quickArmyButton;
    private Section section;
    private bool docked;

    private void EnsureDock()
    {
        if (docked || !HudTopBar.FourCorners || forageButton == null) return;
        window = transform.Find("Compact Band Window") as RectTransform;
        details = GetComponentInChildren<ScrollRect>(true);
        if (window == null || details == null) return;
        docked = true;
        window.anchorMin = window.anchorMax = window.pivot = Vector2.zero;
        window.anchoredPosition = new Vector2(LeftDock.Edge + 4f, 30f);
        LeftDock.Add(window, false);

        if (window.Find("Fixed Header") is RectTransform header)
        {
            header.anchorMin = new Vector2(0f, 1f); header.anchorMax = Vector2.one; header.pivot = new Vector2(0.5f, 1f);
            header.offsetMin = new Vector2(52f, -HeaderBottom); header.offsetMax = new Vector2(-52f, -68f);
        }
        SplitFrame();

        dock = MapUi.Box("Dock", window);
        dock.anchorMin = Vector2.zero; dock.anchorMax = new Vector2(1f, 0f); dock.pivot = new Vector2(0.5f, 0f);
        dock.offsetMin = new Vector2(SideInset, BottomInset); dock.offsetMax = new Vector2(-SideInset, BottomInset + DockHeight);
        var stack = dock.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = 4f;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true; stack.childForceExpandHeight = false;

        statusLine = MapUi.Text("Status", dock, foodText != null ? foodText.font : MenuUiTypography.Body(), 17f, new Color(0.88f, 0.82f, 0.72f));
        Fix(statusLine.gameObject, 22f);
        storesLine = MapUi.Text("Stores", dock, statusLine.font, 15f, new Color(0.78f, 0.71f, 0.60f));
        storesLine.overflowMode = TextOverflowModes.Ellipsis;
        Fix(storesLine.gameObject, 18f);

        // The six actions move out of the scrolling list, where they stood at the very end.
        var actions = (RectTransform)forageButton.transform.parent;
        Transform list = actions.parent;
        foreach (Transform child in list)
            if (child.name == "Band Actions Header") child.gameObject.SetActive(false);
        actions.SetParent(dock, false);
        if (actions.TryGetComponent(out GridLayoutGroup grid))
        {
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 6;
            grid.cellSize = new Vector2(83f, 88f);
            grid.spacing = new Vector2(6f, 0f);
            grid.childAlignment = TextAnchor.UpperCenter;
        }
        Fix(actions.gameObject, 88f);
        Rename(foundSettlementButton, "Settle");
        Rename(splinterButton, "Splinter");
        Rename(gatherButton, "Gather");

        if (actionReasonText != null)
        {
            actionReasonText.transform.SetParent(dock, false);
            actionReasonText.fontSize = 14f;
            actionReasonText.textWrappingMode = TextWrappingModes.NoWrap;
            actionReasonText.overflowMode = TextOverflowModes.Ellipsis;
            Fix(actionReasonText.gameObject, 18f);
        }

        RectTransform row = MapUi.Box("Sections", dock);
        var line = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        line.spacing = 6f;
        line.childControlWidth = line.childControlHeight = line.childForceExpandWidth = line.childForceExpandHeight = true;
        Fix(row.gameObject, 48f);
        campButton = MakeSectionButton(row, "Build & Recruit", () => Open(Section.Camp));
        garrisonButton = MakeSectionButton(row, "Garrison", () => Open(Section.Garrison));
        quickArmyButton = MakeSectionButton(row, "Form Army", () => { SelectAll(); FormArmy(); });
        BindActionTooltip(campButton, "Build & Recruit", "Camp structures, equipment and new fighters.");
        BindActionTooltip(garrisonButton, "Garrison", "The fighters who live with the Band, and their gear.");
        BindActionTooltip(quickArmyButton, "Form Army", "Every fighter of the garrison leaves the camp as one army.");
        Fit();
    }

    // Shows a section above the actions, or hides it when it is already open.
    private void Open(Section next)
    {
        section = section == next ? Section.None : next;
        garrisonExpanded = section == Section.Garrison;
        Fit();
        Refresh();
        if (section == Section.None) return;
        Canvas.ForceUpdateCanvases();
        float top = section == Section.Garrison && garrisonHeaderButton != null
            ? -((RectTransform)garrisonHeaderButton.transform).anchoredPosition.y - ((RectTransform)garrisonHeaderButton.transform).rect.height * 0.5f : 0f;
        float most = Mathf.Max(0f, details.content.rect.height - ((RectTransform)details.transform).rect.height);
        details.content.anchoredPosition = new Vector2(details.content.anchoredPosition.x, Mathf.Clamp(top, 0f, most));
    }

    private void Fit()
    {
        bool open = section != Section.None;
        float height = open ? OpenHeight : HeaderBottom + 4f + DockHeight + BottomInset;
        window.sizeDelta = new Vector2(PaintedWidth, height);
        details.gameObject.SetActive(open);
        var list = (RectTransform)details.transform;
        list.anchorMin = Vector2.zero; list.anchorMax = Vector2.one;
        list.offsetMin = new Vector2(SideInset - 2f, BottomInset + DockHeight + 8f); list.offsetMax = new Vector2(-SideInset + 2f, -HeaderBottom - 6f);

        if (frameTop == null) return;
        // The upper piece shows as much of the painting as fits. The lower one always shows the same foot of it.
        float whole = PaintedHeight + FrameTop + FrameBottom, upper = height + FrameTop + FrameBottom - FramePiece;
        frameTop.rectTransform.sizeDelta = new Vector2(FrameLeft + FrameRight, upper);
        frameTop.uvRect = new Rect(0f, 1f - upper / whole, 1f, upper / whole);
        frameBottom.uvRect = new Rect(0f, 0f, 1f, FramePiece / whole);
    }

    // Squeezing the painted stones into a low window would flatten them, so the middle is left out instead.
    private void SplitFrame()
    {
        if (!(window.Find("Frame") is RectTransform frame) || !frame.TryGetComponent(out Image picture) || picture.sprite == null) return;
        Texture texture = picture.sprite.texture;
        picture.enabled = false;
        RawImage Piece(string name, float edge, float offset)
        {
            RectTransform rect = MapUi.Box(name, window);
            rect.SetSiblingIndex(frame.GetSiblingIndex());
            var piece = rect.gameObject.AddComponent<RawImage>();
            piece.texture = texture;
            piece.color = picture.color;
            piece.raycastTarget = true;
            rect.anchorMin = new Vector2(0f, edge); rect.anchorMax = new Vector2(1f, edge); rect.pivot = new Vector2(0.5f, edge);
            rect.anchoredPosition = new Vector2((FrameRight - FrameLeft) * 0.5f, offset);
            rect.sizeDelta = new Vector2(FrameLeft + FrameRight, FramePiece);
            return piece;
        }
        frameTop = Piece("Frame Top", 1f, FrameTop);
        frameBottom = Piece("Frame Bottom", 0f, -FrameBottom);
    }

    private Button MakeSectionButton(Transform parent, string label, UnityEngine.Events.UnityAction action)
    {
        if (formArmyButton == null) return null;
        GameObject copy = Instantiate(formArmyButton.gameObject, parent, false);
        copy.name = label + " Button";
        copy.SetActive(true);
        var button = copy.GetComponent<Button>();
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
        button.interactable = true;
        Rename(button, label);
        UIManager.Instance?.WireUIInteractions(copy);
        return button;
    }

    private static void Rename(Button button, string label)
    {
        var text = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
        if (text != null) text.text = label;
    }

    private static void Fix(GameObject item, float height)
    {
        if (!item.TryGetComponent(out LayoutElement size)) size = item.AddComponent<LayoutElement>();
        size.ignoreLayout = false;
        size.minHeight = size.preferredHeight = height;
        size.flexibleHeight = 0f;
    }

    // ---- fire, wood and stores ----

    private TMP_Text fireText;
    private Button fillButton, releaseButton, eatButton;

    /// <summary>A line about the fire and the buttons for the wood stockpile and the fat, right above the yields of the camp.</summary>
    private void EnsureCampRow()
    {
        if (fireText != null || stateText == null) return;
        Transform list = stateText.transform.parent;
        fireText = Instantiate(stateText, list, false);
        fireText.name = "Fire";
        fireText.transform.SetSiblingIndex(stateText.transform.GetSiblingIndex() + 1);
        RectTransform row = MapUi.Box("Wood And Food", list);
        row.SetSiblingIndex(fireText.transform.GetSiblingIndex() + 1);
        var line = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        line.spacing = 6f;
        line.childControlWidth = line.childControlHeight = line.childForceExpandWidth = line.childForceExpandHeight = true;
        Fix(row.gameObject, 40f);
        fillButton = MakeSectionButton(row, "Store Wood", () => { band.SetFillsStockpile(!band.FillsStockpile); Refresh(); });
        releaseButton = MakeSectionButton(row, "Release Wood", () => { band.ReleaseStoredWood(); Refresh(); });
        eatButton = MakeSectionButton(row, "Eat", () => { band.Owner?.EatFromStores(band.Owner.EdibleGoods); Refresh(); });
    }

    private void RefreshCampRow()
    {
        EnsureCampRow();
        if (fireText == null) return;
        string fire = DescribeFire(false);
        fireText.gameObject.SetActive(!string.IsNullOrEmpty(fire));
        fireText.text = fire;
        if (fillButton == null || releaseButton == null || eatButton == null) return;
        bool stockpile = band.WoodCapacity > 0;
        ResourceData edible = band.Owner?.EdibleGoods;
        fillButton.gameObject.SetActive(stockpile);
        releaseButton.gameObject.SetActive(stockpile);
        eatButton.gameObject.SetActive(edible != null);
        fillButton.transform.parent.gameObject.SetActive(stockpile || edible != null);
        if (stockpile)
        {
            Rename(fillButton, band.FillsStockpile ? "Storing: On" : "Storing: Off");
            BindActionTooltip(fillButton, "Store Wood", "The camp puts Wood aside for its fire at the start of every turn. It always leaves you 2 Wood for building.");
            SetAction(releaseButton, band.StoredWood > 0);
            BindActionTooltip(releaseButton, "Release Wood", $"Take the {band.StoredWood} stored Wood back to build with. The camp stops storing until you turn it on again.");
        }
        if (edible == null) return;
        Rename(eatButton, $"Eat {edible.resourceName}");
        BindActionTooltip(eatButton, $"Eat {edible.resourceName}", $"One gives {edible.foodWhenEaten} food. You have {band.Owner.GetResourceCount(edible)}. Your people also eat it on their own before they starve.");
    }

    private string DescribeFire(bool brief)
    {
        int turns = band.FireTurnsLeft;
        string wood = turns > 0 ? $"Wood for {turns} more {(turns == 1 ? "turn" : "turns")}" : "no Wood left";
        string line = band.Fire switch
        {
            CampfireState.Burning => turns > 0 ? $"Fire burning, {wood}" : $"<color=#FFC36C>Fire burning, {wood}</color>",
            CampfireState.Embers => "<color=#FF8A6C>Fire down to embers, needs Wood</color>",
            CampfireState.Out => "<color=#FF8A6C>Fire out, needs Wood</color>",
            _ => string.Empty
        };
        return brief || band.WoodCapacity <= 0 ? line : (line.Length > 0 ? line + "  •  " : string.Empty) + $"Stockpile {band.StoredWood}/{band.WoodCapacity}";
    }

    private string DescribeStores()
    {
        var stores = band.Owner?.resourceStockpile;
        if (stores == null) return string.Empty;
        string list = string.Join(", ", stores.Where(x => x.Key != null && x.Value > 0).OrderByDescending(x => x.Key == band.Data.gatheringWood).ThenBy(x => x.Key.resourceName)
            .Select(x => $"{x.Value} {x.Key.resourceName}"));
        return list.Length > 0 ? list : "No Wood or Stone yet";
    }

    private void RefreshDock()
    {
        if (!docked) return;
        string mood = band.IsStarving ? "<color=#FF8A6C>Starving</color>" : band.State.ToString();
        Set(statusLine, $"{mood}  •  {band.Population}/{band.MaximumPopulation} people  •  {band.CurrentMovePoints}/{band.StartingMovePoints} moves  •  +{band.FoodPerTurn} food");
        string stores = DescribeStores();
        string fire = DescribeFire(true);
        Set(storesLine, string.IsNullOrEmpty(fire) ? stores : fire + "  •  " + stores);
        Rename(garrisonButton, $"Garrison {band.Garrison.Count}/{band.GarrisonCapacity}");
        int fighters = band.Garrison.Count(unit => unit != null);
        SetAction(quickArmyButton, fighters > 0 && fighters <= (band.Owner?.GetMaxArmySize() ?? CampaignArmyService.DefaultArmySize));
    }
}
