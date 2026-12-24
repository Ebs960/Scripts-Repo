using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Pre-battle and result prefabs, built from the authored gold and navy artwork.</summary>
public static partial class BattleUIPrefabBuilder
{
    private static readonly Color Bronze = new(0.79f, 0.73f, 0.54f, 1f);
    private static readonly Color Danger = new(0.93f, 0.42f, 0.36f, 1f);

    private const string FontRoot = "Assets/Scripts Repo/Fonts/";
    private const string TitleFont = FontRoot + "Title Cinzel Black.asset";
    private const string HeadingFont = FontRoot + "Header Cinzel Extra Bold.asset";
    private const string BodyFont = FontRoot + "Subheader Source Sans 3 SemiBold.asset";

    /// <summary>A sprite plus the pixel bounds of its visible frame (from the top-left); the PNGs have wide transparent margins.</summary>
    private readonly struct Art
    {
        public readonly string Path;
        public readonly float Width, Height, Left, Top, Right, Bottom;

        public Art(string path, float width, float height, float left, float top, float right, float bottom)
        {
            Path = "Assets/Scripts Repo/UI/" + path;
            Width = width; Height = height; Left = left; Top = top; Right = right; Bottom = bottom;
        }

        public static Art Whole(string path) => new(path, 1, 1, 0, 0, 1, 1);
        public static Art ActionIcon(string file) => new("Tacticle Battle UI/" + file, 512, 512, 54, 67, 459, 445);
    }

    private static readonly Art ConfrontationShell = Art.Whole("Tacticle Battle UI/Battle Confrontation Shell.png");
    private static readonly Art SpaceShell = Art.Whole("Space UI/Combat Preview Shell.png");
    private static readonly Art ResultShell = Art.Whole("Tacticle Battle UI/Battle Results Shell.png");
    private static readonly Art TopBar = Art.Whole("Tacticle Battle UI/Battle Top Bar Image.png");
    private static readonly Art BottomBar = Art.Whole("Tacticle Battle UI/Battle Bottom Bar Image.png");
    private static readonly Art Plate = new("Tactical Battle Main Buton.png", 2172, 724, 42, 120, 2130, 600);
    private static readonly Art SmallPlate = new("Generic Rectangle Button.png", 2172, 724, 63, 201, 2109, 513);
    private static readonly Art UnitCard = new("Unit Card Icon Image.png", 1254, 1254, 225, 123, 1029, 1105);
    private static readonly Art CommanderRow = new("Military/Commander Selection Row.png", 2172, 724, 78, 126, 2094, 579);
    private static readonly Art OddsTrack = new("Production Progress Bar.png", 2172, 724, 57, 252, 2115, 470);
    private static readonly Art OddsFill = new("Production Progress Bar Fill.png", 2172, 724, 42, 321, 2130, 403);
    private static readonly Art Swords = new("Tacticle Battle UI/Attack Icon.png", 1254, 1254, 84, 111, 1170, 1140);

    // ------------------------------------------------------------- helpers

    /// <summary>Adds artwork behind <paramref name="parent"/>'s other children so its visible frame exactly covers the parent.</summary>
    private static Image Skin(RectTransform parent, Art art, string name = "Art")
    {
        var r = Node(name, parent);
        r.SetAsFirstSibling();
        float w = art.Right - art.Left, h = art.Bottom - art.Top;
        r.anchorMin = new Vector2(-art.Left / w, (art.Bottom - art.Height) / h);
        r.anchorMax = new Vector2((art.Width - art.Left) / w, art.Bottom / h);
        r.offsetMin = r.offsetMax = Vector2.zero;
        var image = r.gameObject.AddComponent<Image>();
        image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(art.Path);
        image.raycastTarget = false;
        if (image.sprite == null) Debug.LogError("[BattleUIPrefabBuilder] Missing sprite " + art.Path);
        return image;
    }

    private static TextMeshProUGUI Styled(Transform parent, string name, string text, string font, float size,
        TextAlignmentOptions align, Color color, bool wrap = false)
    {
        var t = Text(parent, name, text, size, align, color, FontStyles.Normal, wrap);
        var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(font);
        if (asset != null) t.font = asset;
        else Debug.LogError("[BattleUIPrefabBuilder] Missing font " + font);
        // Ellipsis hides a whole line when these tall fonts exceed their box by a pixel; single lines shrink to fit instead.
        if (!wrap) t.overflowMode = TextOverflowModes.Overflow;
        return t;
    }

    private static void ShrinkToFit(TextMeshProUGUI text, float minimum)
    {
        text.enableAutoSizing = true;
        text.fontSizeMax = text.fontSize;
        text.fontSizeMin = minimum;
    }

    private static void InvisibleHitArea(RectTransform r) => Panel(r, Color.clear).canvasRenderer.cullTransparentMesh = true;

    private static Button ArtButton(Transform parent, string name, string label, Art plate, float width, float height, float fontSize,
        Art? icon = null, Color? labelColor = null)
    {
        var r = Node(name, parent);
        r.sizeDelta = new Vector2(width, height);
        InvisibleHitArea(r);
        var button = r.gameObject.AddComponent<Button>();
        button.targetGraphic = Skin(r, plate);
        var colors = button.colors;
        colors.normalColor = colors.selectedColor = colors.disabledColor = new Color(0.86f, 0.86f, 0.86f, 1f);
        colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(0.65f, 0.65f, 0.65f, 1f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        float left = 16f;
        if (icon.HasValue)
        {
            float size = height * 0.62f, inset = height * 0.34f;
            var iconRect = Node("Icon", r);
            Place(iconRect, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(inset, 0), new Vector2(size * 1.07f, size));
            Skin(iconRect, icon.Value);
            left = inset + size * 1.07f + 8f;
        }
        if (!string.IsNullOrEmpty(label))
        {
            var text = Styled(r, "Label", label, HeadingFont, fontSize, TextAlignmentOptions.Center, labelColor ?? TextColor);
            Fill(text.rectTransform, left, 4, icon.HasValue ? height * 0.3f : 16f, 4);
            ShrinkToFit(text, 12);
        }
        r.gameObject.AddComponent<CanvasGroup>();
        r.gameObject.AddComponent<BattleHoverTip>();
        return button;
    }

    private static Button ArrowButton(Transform parent, string name, bool right)
    {
        var button = ArtButton(parent, name, null, Art.ActionIcon("04_Back.png"), 52, 50, 16);
        // The back chevron points left; mirroring the button's root would flip its tooltip anchor, so flip only the art.
        if (right)
        {
            var mirror = Node("Mirror", button.transform);
            Fill(mirror);
            mirror.localScale = new Vector3(-1, 1, 1);
            button.targetGraphic.transform.SetParent(mirror, false);
        }
        return button;
    }

    /// <summary>Small command icon used by the tactical HUD's flat buttons.</summary>
    private static void AddCommandIcon(Button button, string file)
    {
        var r = Node("Action Artwork", button.transform);
        Place(r, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(15, 0), new Vector2(21, 21));
        var image = r.gameObject.AddComponent<Image>();
        image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Scripts Repo/UI/Tacticle Battle UI/" + file);
        image.preserveAspect = true;
        image.raycastTarget = false;
        Fill(LabelOf(button).rectTransform, 27, 2, 3, 2);
    }

    // ------------------------------------------------------- confrontation

    /// <summary>
    /// Builds the planetary or deep-space preview. Positions are pixels of the shell artwork, so content
    /// lines up with the compartments painted into it.
    /// </summary>
    private static void BuildConfrontation(Scene scene, bool space)
    {
        var root = Root(space ? "BattleSpaceConfrontationPanel" : "BattleConfrontationPanel", scene);
        AddCanvas(root, 500);
        var view = root.gameObject.AddComponent<BattlePreviewPanel>();

        var backdrop = Node("Backdrop", root);
        Fill(backdrop);
        Panel(backdrop, new Color(0.01f, 0.015f, 0.03f, 0.7f));

        var panel = Node("Shell", root);
        Middle(panel, space ? 1448 : 1619, space ? 1086 : 971);
        // Centers the visible frame together with the button row hanging under it.
        panel.anchoredPosition = new Vector2(0, space ? 42 : 26);
        panel.localScale = Vector3.one * (space ? 0.88f : 1f);
        Skin(panel, space ? SpaceShell : ConfrontationShell).raycastTarget = true;

        var title = Styled(panel, "Title", "BATTLE", TitleFont, 38, TextAlignmentOptions.Center, Gold);
        var battlefield = Styled(panel, "Battlefield", string.Empty, BodyFont, 20, TextAlignmentOptions.Center, TextColor);
        if (space)
        {
            // Either side of the painted crest.
            TL(title.rectTransform, 262, 88, 214, 76);
            TL(battlefield.rectTransform, 972, 88, 214, 76);
            battlefield.textWrappingMode = TextWrappingModes.Normal;
            ShrinkToFit(battlefield, 13);
        }
        else
        {
            TL(title.rectTransform, 300, 124, 1019, 44);
            TL(battlefield.rectTransform, 300, 166, 1019, 28);
        }

        Set(view, "attackerSide", BuildConfrontationSide(panel, true, space));
        Set(view, "defenderSide", BuildConfrontationSide(panel, false, space));

        // ---- Forecast
        float width = space ? 590 : 620;
        var forecast = Node("Forecast", panel);
        if (space) TL(forecast, 110, 708, width, 244);
        else TL(forecast, 502, 222, width, 290);
        float y = 0;
        var forecastHeader = Styled(forecast, "Header", "AUTO-RESOLVE ODDS", HeadingFont, 20, TextAlignmentOptions.Center, Bronze);
        TL(forecastHeader.rectTransform, 0, y, width, 28);
        y += space ? 24 : 34;
        float oddsHeight = space ? 54 : 78, half = width * 0.5f - 44;
        var attackerOdds = Styled(forecast, "AttackerOdds", "--", TitleFont, space ? 46 : 62, TextAlignmentOptions.Center, Gold);
        TL(attackerOdds.rectTransform, 0, y, half, oddsHeight);
        var defenderOdds = Styled(forecast, "DefenderOdds", "--", TitleFont, space ? 46 : 62, TextAlignmentOptions.Center, Danger);
        TL(defenderOdds.rectTransform, width - half, y, half, oddsHeight);
        float swordSize = space ? 54 : 68;
        var swords = Node("Swords", forecast);
        TL(swords, (width - swordSize) * 0.5f, y + (oddsHeight - swordSize) * 0.5f, swordSize, swordSize);
        Skin(swords, Swords);
        y += oddsHeight + 6;

        var track = Node("OddsBar", forecast);
        TL(track, 20, y, width - 40, 40);
        y += space ? 44 : 50;
        Skin(track, OddsTrack);
        var channel = Node("Channel", track);
        Fill(channel, 18, 9, 18, 9);
        channel.gameObject.AddComponent<RectMask2D>();
        var attackerFill = Node("AttackerFill", channel);
        Fill(attackerFill);
        Skin(attackerFill, OddsFill);
        var defenderFill = Node("DefenderFill", channel);
        Fill(defenderFill);
        Skin(defenderFill, OddsFill).color = new Color(0.85f, 0.3f, 0.35f, 1f);

        var advantage = Styled(forecast, "Advantage", string.Empty, HeadingFont, space ? 20 : 24, TextAlignmentOptions.Center, TextColor);
        TL(advantage.rectTransform, 0, y, width, 32);
        ShrinkToFit(advantage, 14);
        y += space ? 28 : 34;
        var losses = Styled(forecast, "Losses", string.Empty, BodyFont, 20, TextAlignmentOptions.Center, TextColor);
        TL(losses.rectTransform, 0, y, width, 29);
        y += 28;
        ShrinkToFit(losses, 13);
        var factors = Styled(forecast, "Factors", string.Empty, BodyFont, 17, TextAlignmentOptions.Top, Muted, true);
        TL(factors.rectTransform, 0, y, width, 66);
        ShrinkToFit(factors, 12);

        // ---- Commander
        var commander = Node("CommanderSection", panel);
        if (space) TL(commander, 748, 712, width, 244);
        else TL(commander, 502, 530, width, 264);
        var commanderHeader = Styled(commander, "Header", "YOUR COMMANDER", HeadingFont, 20, TextAlignmentOptions.Center, Bronze);
        TL(commanderHeader.rectTransform, 0, 0, width, 28);
        const float rowWidth = 490, rowHeight = 110;
        var row = Node("CommanderRow", commander);
        TL(row, (width - rowWidth) * 0.5f, 38, rowWidth, rowHeight);
        Skin(row, CommanderRow);
        // Only the helmet emblem of the action icon: the row already paints a frame around this slot.
        var portrait = Node("CommanderIcon", row);
        TL(portrait, 21, 23, 66, 62);
        portrait.gameObject.AddComponent<RectMask2D>();
        Skin(portrait, new Art("Tacticle Battle UI/05_Assign_Commander.png", 512, 512, 120, 125, 392, 381));
        var selector = Styled(row, "CommanderSelector", string.Empty, BodyFont, 20, TextAlignmentOptions.Left, TextColor, true);
        TL(selector.rectTransform, 124, 18, rowWidth - 150, rowHeight - 36);
        ShrinkToFit(selector, 14);
        var previous = ArrowButton(commander, "PreviousCommanderButton", false);
        TL((RectTransform)previous.transform, 4, 68, 52, 50);
        var next = ArrowButton(commander, "NextCommanderButton", true);
        TL((RectTransform)next.transform, width - 56, 68, 52, 50);
        var role = ArtButton(commander, "RoleButton", "CHANGE ROLE", SmallPlate, 230, 48, 17);
        TL((RectTransform)role.transform, width * 0.5f - 238, 162, 230, 48);
        var assign = ArtButton(commander, "AssignButton", "ASSIGN", SmallPlate, 230, 48, 17, null, Gold);
        TL((RectTransform)assign.transform, width * 0.5f + 8, 162, 230, 48);

        // ---- Action row, recentred by the layout group when Back is hidden
        var actions = Node("Actions", panel);
        Place(actions, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, space ? -1066 : -848), new Vector2(1584, 84));
        var layout = actions.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 18;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        float actionWidth = space ? 335 : 350;
        var back = ArtButton(actions, "BackButton", "BACK", Plate, actionWidth, 82, 24, Art.ActionIcon("04_Back.png"));
        var retreat = ArtButton(actions, "RetreatButton", "RETREAT", Plate, actionWidth, 82, 24, Art.ActionIcon("03_Retreat.png"));
        var auto = ArtButton(actions, "AutoResolveButton", "AUTO-RESOLVE", Plate, actionWidth, 82, 24, Art.ActionIcon("02_Auto_Resolve.png"));
        var fight = ArtButton(actions, "FightButton", "FIGHT", Plate, actionWidth, 82, 28, Art.ActionIcon("01_Fight.png"), Gold);

        BuildModalTooltip(root);

        Set(view, "battlefieldText", battlefield);
        Set(view, "forecastSection", forecast);
        Set(view, "forecastPositionWithoutCommander", space ? new Vector2((1448 - width) * 0.5f, -712) : new Vector2(502, -372));
        Set(view, "attackerOddsText", attackerOdds);
        Set(view, "defenderOddsText", defenderOdds);
        Set(view, "attackerOddsFill", attackerFill);
        Set(view, "defenderOddsFill", defenderFill);
        Set(view, "advantageText", advantage);
        Set(view, "lossesText", losses);
        Set(view, "factorsText", factors);
        Set(view, "commanderSection", commander.gameObject);
        Set(view, "commanderSelectorText", selector);
        Set(view, "fightButton", fight);
        Set(view, "autoResolveButton", auto);
        Set(view, "retreatButton", retreat);
        Set(view, "cancelButton", back);
        Set(view, "previousCommanderButton", previous);
        Set(view, "nextCommanderButton", next);
        Set(view, "roleButton", role);
        Set(view, "assignButton", assign);
        Save(root, space ? SpaceConfrontationPath : ConfrontationPath);
    }

    private static BattleConfrontationSideView BuildConfrontationSide(RectTransform panel, bool attacker, bool space)
    {
        const float cardWidth = 120, cardHeight = 146, gap = 6;
        int columns = space ? 4 : 3;
        float width = columns * cardWidth + (columns - 1) * gap;
        var column = Node(attacker ? "AttackerSide" : "DefenderSide", panel);
        if (space) TL(column, attacker ? 94 : 856, 224, width, 424);
        else TL(column, attacker ? 70 : 1184, 218, width, 582);
        var view = column.gameObject.AddComponent<BattleConfrontationSideView>();
        // Stacked so the cards move up when there is no commander.
        var stack = column.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = space ? 6 : 4;
        stack.childControlWidth = stack.childControlHeight = false;
        stack.childForceExpandWidth = stack.childForceExpandHeight = false;

        // The space shell paints colored label tabs: left-aligned blue, right-aligned red.
        var sideLabel = Styled(column, "SideLabel", string.Empty, HeadingFont, 20,
            space && !attacker ? TextAlignmentOptions.Right : TextAlignmentOptions.Left, space ? TextColor : attacker ? Gold : Danger);
        TL(sideLabel.rectTransform, 0, 0, width, space ? 46 : 32);
        if (space) sideLabel.margin = new Vector4(60, 0, 60, 4);

        var force = Node("Force", column);
        TL(force, 0, 0, width, 64);
        var emblemRect = Node("Emblem", force);
        TL(emblemRect, 0, 0, 64, 64);
        var emblem = emblemRect.gameObject.AddComponent<Image>();
        emblem.preserveAspect = true;
        emblem.raycastTarget = false;
        emblem.enabled = false;
        var nameBlock = Node("NameBlock", force);
        Fill(nameBlock, 76);
        var civ = Styled(nameBlock, "CivName", string.Empty, HeadingFont, 30, TextAlignmentOptions.Left, Gold);
        Place(civ.rectTransform, new Vector2(0, 1), Vector2.one, new Vector2(0.5f, 1), Vector2.zero, new Vector2(0, 38));
        ShrinkToFit(civ, 18);
        var strength = Styled(nameBlock, "Strength", string.Empty, BodyFont, 20, TextAlignmentOptions.Left, TextColor);
        Place(strength.rectTransform, Vector2.zero, new Vector2(1, 0), new Vector2(0.5f, 0), Vector2.zero, new Vector2(0, 29));
        ShrinkToFit(strength, 13);

        var commander = Styled(column, "Commander", string.Empty, BodyFont, 18, TextAlignmentOptions.TopLeft, Muted, true);
        TL(commander.rectTransform, 0, 0, width, space ? 56 : 66);
        ShrinkToFit(commander, 12);

        // ---- Unit cards; larger armies scroll
        float listHeight = space ? cardHeight + 12 : cardHeight * 2 + gap;
        var list = Node("UnitCards", column);
        TL(list, 0, 0, width, listHeight);
        InvisibleHitArea(list);
        list.gameObject.AddComponent<RectMask2D>();
        var content = Node("Content", list);
        Place(content, new Vector2(0, 1), Vector2.one, new Vector2(0.5f, 1), Vector2.zero, Vector2.zero);
        var grid = content.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(cardWidth, cardHeight);
        grid.spacing = new Vector2(gap, gap);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = columns;
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var scroll = list.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = list;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30f;
        var card = BuildConfrontationCard(content);

        var reinforcementsSection = Node("Reinforcements", column);
        TL(reinforcementsSection, 0, 0, width, 66);
        var reinforcementsHeader = Styled(reinforcementsSection, "Header", "REINFORCEMENTS", HeadingFont, 16, TextAlignmentOptions.Left, Bronze);
        TL(reinforcementsHeader.rectTransform, 0, 0, width, 22);
        var reinforcements = Styled(reinforcementsSection, "Text", string.Empty, BodyFont, 17, TextAlignmentOptions.TopLeft, TextColor, true);
        TL(reinforcements.rectTransform, 0, 22, width, 44);
        ShrinkToFit(reinforcements, 12);

        Set(view, "sideLabel", sideLabel);
        Set(view, "nameBlock", nameBlock);
        Set(view, "civName", civ);
        Set(view, "strength", strength);
        Set(view, "emblem", emblem);
        Set(view, "commander", commander);
        Set(view, "cardScroll", scroll);
        Set(view, "cardContent", content);
        Set(view, "cardTemplate", card);
        Set(view, "reinforcementsSection", reinforcementsSection.gameObject);
        Set(view, "reinforcements", reinforcements);
        return view;
    }

    private static BattleConfrontationCard BuildConfrontationCard(Transform parent)
    {
        var root = Node("UnitCardTemplate", parent);
        root.sizeDelta = new Vector2(120, 146);
        Skin(root, UnitCard);
        var iconRect = Node("UnitIcon", root);
        TL(iconRect, 30, 17, 60, 54);
        var icon = iconRect.gameObject.AddComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        var fallback = Styled(root, "FallbackLabel", "??", TitleFont, 32, TextAlignmentOptions.Center, Bronze);
        TL(fallback.rectTransform, 15, 17, 90, 54);
        var unitName = Styled(root, "UnitName", string.Empty, BodyFont, 16, TextAlignmentOptions.Center, TextColor);
        TL(unitName.rectTransform, 14, 71, 92, 20);
        ShrinkToFit(unitName, 10);
        var healthBack = Node("HealthBar", root);
        TL(healthBack, 17, 93, 86, 8);
        Panel(healthBack, new Color(0.01f, 0.02f, 0.04f, 1f), false, false);
        var healthFill = Node("Fill", healthBack);
        Fill(healthFill);
        var healthFillImage = Panel(healthFill, Good, false, false);
        var healthText = Styled(root, "HealthText", string.Empty, BodyFont, 15, TextAlignmentOptions.Left, TextColor);
        TL(healthText.rectTransform, 18, 103, 54, 22);
        ShrinkToFit(healthText, 10);
        var soldierText = Styled(root, "SoldierText", string.Empty, BodyFont, 15, TextAlignmentOptions.Right, Bronze);
        TL(soldierText.rectTransform, 72, 103, 30, 22);

        var card = root.gameObject.AddComponent<BattleConfrontationCard>();
        Set(card, "icon", icon);
        Set(card, "fallbackLabel", fallback);
        Set(card, "unitName", unitName);
        Set(card, "healthFill", healthFill);
        Set(card, "healthFillImage", healthFillImage);
        Set(card, "healthText", healthText);
        Set(card, "soldierText", soldierText);
        root.gameObject.SetActive(false);
        return card;
    }

    // -------------------------------------------------------------- result

    private static void BuildResult(Scene scene)
    {
        var root = Root("BattleResultPanel", scene);
        AddCanvas(root, 530);
        var view = root.gameObject.AddComponent<BattleResultPanel>();

        var backdrop = Node("Backdrop", root);
        Fill(backdrop);
        Panel(backdrop, new Color(0.01f, 0.015f, 0.03f, 0.6f));
        var panel = Node("Shell", root);
        Middle(panel, 1134, 680);
        Skin(panel, ResultShell).raycastTarget = true;

        var title = Styled(panel, "Title", "BATTLE RESULT", TitleFont, 56, TextAlignmentOptions.Center, Gold);
        TopCenter(title.rectTransform, 66, 960, 68);
        ShrinkToFit(title, 30);
        var winner = Styled(panel, "Winner", string.Empty, HeadingFont, 26, TextAlignmentOptions.Center, TextColor);
        TopCenter(winner.rectTransform, 138, 960, 36);
        ShrinkToFit(winner, 16);
        var resolution = Styled(panel, "Resolution", string.Empty, BodyFont, 20, TextAlignmentOptions.Top, Muted, true);
        TopCenter(resolution.rectTransform, 176, 960, 54);
        ShrinkToFit(resolution, 14);
        var round = Styled(panel, "FinalRound", string.Empty, BodyFont, 20, TextAlignmentOptions.Center, Muted);
        TopCenter(round.rectTransform, 230, 960, 26);

        string[] headers = { "Lost", "Retreated", "Survived" };
        for (int i = 0; i < headers.Length; i++)
        {
            var header = Styled(panel, "Header" + headers[i], headers[i], HeadingFont, 18, TextAlignmentOptions.Center, Bronze);
            TL(header.rectTransform, 550 + i * 150, 268, 150, 28);
        }
        var attackerName = ResultRow(panel, "Attacker", 298, out var aLost, out var aRetreated, out var aSurvivors);
        var defenderName = ResultRow(panel, "Defender", 370, out var dLost, out var dRetreated, out var dSurvivors);

        var note = Styled(panel, "Note", "Counts are whole units, not individual soldiers.", BodyFont, 16, TextAlignmentOptions.Center, Muted);
        TopCenter(note.rectTransform, 442, 900, 24);

        var continueButton = ArtButton(panel, "ContinueButton", "CONTINUE", Plate, 350, 82, 26, Art.ActionIcon("06_Continue.png"), Gold);
        TopCenter((RectTransform)continueButton.transform, 486, 350, 82);
        BuildModalTooltip(root);

        Set(view, "titleText", title);
        Set(view, "winnerText", winner);
        Set(view, "resolutionText", resolution);
        Set(view, "roundText", round);
        Set(view, "attackerName", attackerName);
        Set(view, "attackerLost", aLost);
        Set(view, "attackerRetreated", aRetreated);
        Set(view, "attackerSurvivors", aSurvivors);
        Set(view, "defenderName", defenderName);
        Set(view, "defenderLost", dLost);
        Set(view, "defenderRetreated", dRetreated);
        Set(view, "defenderSurvivors", dSurvivors);
        Set(view, "continueButton", continueButton);
        Save(root, ResultPath);
    }

    private static TextMeshProUGUI ResultRow(RectTransform panel, string prefix, float y,
        out TextMeshProUGUI lost, out TextMeshProUGUI retreated, out TextMeshProUGUI survivors)
    {
        var row = Node(prefix + "Row", panel);
        TL(row, 72, y, 990, 64);
        Skin(row, SmallPlate);
        var name = Styled(row, prefix + "Name", prefix, HeadingFont, 24, TextAlignmentOptions.Left, TextColor);
        TL(name.rectTransform, 34, 8, 430, 48);
        ShrinkToFit(name, 14);
        lost = ResultCount(row, prefix + "Lost", 478);
        retreated = ResultCount(row, prefix + "Retreated", 628);
        survivors = ResultCount(row, prefix + "Survivors", 778);
        return name;
    }

    private static TextMeshProUGUI ResultCount(RectTransform row, string name, float x)
    {
        var count = Styled(row, name, "0", TitleFont, 28, TextAlignmentOptions.Center, TextColor);
        TL(count.rectTransform, x, 8, 150, 48);
        return count;
    }

    private static void BuildModalTooltip(RectTransform root)
    {
        var tooltipPanel = Node("TacticalHoverTooltipArtwork", root);
        Place(tooltipPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0), Vector2.zero, new Vector2(320, 10));
        Skin(tooltipPanel, SmallPlate).gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var layout = tooltipPanel.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(20, 20, 12, 12);
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        tooltipPanel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var label = Styled(tooltipPanel, "TooltipText", string.Empty, BodyFont, 17, TextAlignmentOptions.TopLeft, TextColor, true);
        var tooltip = tooltipPanel.gameObject.AddComponent<BattleTooltipView>();
        Set(tooltip, "canvasRect", root);
        Set(tooltip, "panel", tooltipPanel);
        Set(tooltip, "label", label);
        tooltipPanel.gameObject.SetActive(false);

        foreach (var tip in root.GetComponentsInChildren<BattleHoverTip>(true))
        {
            Set(tip, "tooltip", tooltip);
            Set(tip, "below", false);
        }
    }
}
