using System.Collections.Generic;
using UnityEngine;

/// <summary>Banner above a unit or an improvement on the campaign map.</summary>
public class UnitLabel : MonoBehaviour
{
    [SerializeField] private Vector3 offset = new Vector3(0, 8f, 0); // above the unit

    private const float ArmyCheckSeconds = 0.5f;
    private static readonly List<CombatUnit> members = new List<CombatUnit>();

    private Transform target;
    private Camera mainCam;
    private Canvas labelCanvas;
    private MapBanner banner;
    private bool presentationSuppressed;
    private bool restoreCanvas;
    private CombatUnit combatUnit;
    private BaseUnit unit;
    private ImprovementInstance improvement;

    private string shownName, shownOwner, shownFormation;
    private int health, maxHealth, shownMembers;
    private Color shownColor;
    private float nextArmyCheck;

    public void Initialize(Transform targetTransform, string unitName, string ownerName, int currentHP, int maxHP)
    {
        target = targetTransform;
        mainCam = Camera.main;
        banner = MapBanner.On(gameObject);

        Sprite icon = null;
        if (target != null)
        {
            unit = target.GetComponentInParent<BaseUnit>();
            combatUnit = unit as CombatUnit;
            if (unit == null) improvement = target.GetComponentInParent<ImprovementInstance>();
            if (combatUnit != null && combatUnit.data != null) icon = combatUnit.data.GetIcon(combatUnit.owner);
            else if (unit is WorkerUnit worker && worker.data != null) icon = worker.data.GetIcon(worker.owner);
        }
        banner.SetIcon(icon);
        UpdateLabel(unitName, ownerName, currentHP, maxHP);
    }

    public void UpdateLabel(string unitName, string ownerName, int currentHP, int maxHP)
    {
        shownName = string.IsNullOrEmpty(unitName) ? "Unknown Unit" : unitName;
        shownOwner = ownerName;
        health = currentHP;
        maxHealth = maxHP;
        ReadArmy();
        Refresh();
    }

    /// <summary>Sets the icon of things that are not units, such as improvements.</summary>
    public void SetIcon(Sprite icon)
    {
        if (banner != null) banner.SetIcon(icon);
    }

    private Civilization Owner => unit != null ? unit.owner : improvement != null ? improvement.owner : null;

    private bool ReadArmy()
    {
        nextArmyCheck = Time.unscaledTime + ArmyCheckSeconds;
        int count = 1;
        string formation = null;
        if (combatUnit != null && combatUnit.owner != null)
        {
            CampaignArmyService.GetMembers(combatUnit, members);
            count = Mathf.Max(1, members.Count);
            members.Clear();
            formation = combatUnit.MilitaryFormationName;
        }
        Color color = MapUi.ColorOf(Owner);
        bool changed = count != shownMembers || formation != shownFormation || color != shownColor;
        shownMembers = count;
        shownFormation = formation;
        shownColor = color;
        return changed;
    }

    private void Refresh()
    {
        if (banner == null) return;
        Civilization owner = Owner, player = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null;
        // Wild animals belong to nobody and march in no army, and an army of the player needs no reminder whose it is.
        string info = null;
        if (owner != null) info = owner == player && !string.IsNullOrWhiteSpace(shownFormation) ? shownFormation : shownOwner;
        float share = maxHealth > 0 ? (float)health / maxHealth : -1f;
        if (owner == null && share >= 1f) share = -1f;
        banner.Set(shownMembers > 1 ? $"{shownName} x{shownMembers}" : shownName, info, shownColor, share);
    }

    // smallest and largest: pixels one unit of the label may cover on screen.
    internal static void FaceCamera(Transform label, Camera cam, ref Vector3 basis, float smallest, float largest)
    {
        if (basis == Vector3.zero) basis = label.localScale;
        label.rotation = cam.transform.rotation;
        float depth = Mathf.Max(0.1f, Vector3.Dot(label.position - cam.transform.position, cam.transform.forward));
        float height = 2f * (cam.orthographic ? cam.orthographicSize : depth * Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * 0.5f));
        float pixels = cam.pixelHeight / Mathf.Max(height, 0.001f);
        float scale = Mathf.Abs(basis.y * (label.parent ? label.parent.lossyScale.y : 1f));
        float px = Mathf.Max(0.0001f, pixels * scale);
        label.localScale = basis * (Mathf.Clamp(px, smallest, largest) / px);
    }

    void LateUpdate()
    {
        if (labelCanvas == null) labelCanvas = GetComponent<Canvas>();
        UIManager.ApplyCampaignLabelVisibility(labelCanvas, ref presentationSuppressed, ref restoreCanvas);
        if (target == null || banner == null || presentationSuppressed || (labelCanvas != null && !labelCanvas.enabled)) return;
        if (unit != null && FogOfWarSight.IsConcealed(unit)) return;
        if (improvement != null)
        {
            bool found = FogOfWarSight.StateOf(TileSystem.GetForPlanet(improvement.PlanetIndex), improvement.tileIndex) > 0;
            banner.Show(found);
            if (!found) return;
        }

        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        transform.position = target.position + offset;
        banner.Face(mainCam);
        // Armies grow, split, get renamed and change hands.
        if (Time.unscaledTime >= nextArmyCheck && ReadArmy()) Refresh();
    }
}
