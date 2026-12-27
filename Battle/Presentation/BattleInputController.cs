using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public enum BattleInteractionMode { Selection, Movement, Attack, Deployment, Retreat, Embark, Disembark, Launch, Recovery, Depth, Detection }

/// <summary>Translates tactical gestures into BattleManager requests; it never edits simulation state.</summary>
public sealed class BattleInputController : MonoBehaviour
{
    private BattleManager manager;
    private BattleCameraController cameraController;
    public bool IsActive { get; private set; }
    public int SelectedUnitId { get; private set; } = -1;
    public int SelectedCellIndex { get; private set; } = -1;
    public BattleInteractionMode Mode { get; private set; }
    public BattleDomain DomainFilter { get; private set; } = BattleDomain.Land;
    public int SelectedWeaponIndex { get; private set; }
    public bool UseSpecialAttack { get; private set; }
    public bool IsCommandInputLocked { get; private set; }
    // Attack to deliver once the unit has finished walking into position.
    private int pendingAttackerId = -1, pendingTargetId = -1, pendingWeapon = -1, pendingBattleId = -1;
    private BattleAttackProfile pendingProfile;
    public event Action SelectionChanged;
    public event Action<string> RequestRejected;

    public void Bind(BattleManager battleManager, BattleCameraController camera)
    { manager = battleManager; cameraController = camera; }

    public void SetActive(bool active)
    { IsActive = active; if (!active) Cancel(); }

    public void SetMode(BattleInteractionMode mode) { Mode = mode; SelectionChanged?.Invoke(); }
    public void SetCommandInputLocked(bool locked) { IsCommandInputLocked = locked; }
    public void SetAttackSelection(int weaponIndex,bool special){SelectedWeaponIndex=Mathf.Max(0,weaponIndex);UseSpecialAttack=special;SelectionChanged?.Invoke();}
    public void SelectUnit(int unitId) { SelectedUnitId = unitId; SelectionChanged?.Invoke(); }

    public void SelectCell(int cellIndex, PointerEventData.InputButton button)
    {
        if (!IsActive || IsCommandInputLocked || manager?.ActiveBattle == null) return;
        var clicked = manager.GetUnitAtCell(cellIndex);
        if (button == PointerEventData.InputButton.Left)
        {
            if (clicked == null || clicked.Side != manager.ActiveBattle.ActiveSide) return;
            SelectedCellIndex = cellIndex;
            SelectedUnitId = clicked.UnitId;
            SelectionChanged?.Invoke();
            return;
        }
        if (button != PointerEventData.InputButton.Right) return;
        SelectedCellIndex = cellIndex;
        bool ok = true; string reason = string.Empty;
        switch (Mode)
        {
            case BattleInteractionMode.Selection:
            case BattleInteractionMode.Movement:
            case BattleInteractionMode.Attack: ok = IssueOrder(cellIndex, out reason); break;
            case BattleInteractionMode.Deployment: ok = manager.TryDeployUnit(SelectedUnitId, cellIndex, out reason); break;
            case BattleInteractionMode.Retreat: ok = manager.TryRetreatUnit(SelectedUnitId, cellIndex, out reason); break;
            case BattleInteractionMode.Embark: ok = clicked != null && manager.TryEmbarkUnit(SelectedUnitId, clicked.UnitId, out reason); break;
            case BattleInteractionMode.Disembark: ok = manager.TryDisembarkFirstCargo(SelectedUnitId, cellIndex, out reason); break;
            case BattleInteractionMode.Launch: ok = manager.TryLaunchFirstAircraft(SelectedUnitId, cellIndex, out reason); break;
            case BattleInteractionMode.Recovery: ok = clicked != null && manager.TryRecoverAircraft(SelectedUnitId, clicked.UnitId, out reason); break;
            default:
                if (clicked != null && clicked.Side == manager.ActiveBattle.ActiveSide)
                    SelectedUnitId = clicked.UnitId;
                break;
        }
        if (!ok) RequestRejected?.Invoke(string.IsNullOrEmpty(reason) ? "invalid tactical selection" : reason);
        SelectionChanged?.Invoke();
    }

    /// <summary>One order for the selected unit: attack the enemy in the cell, moving into range first if needed, or move there.</summary>
    private bool IssueOrder(int cellIndex, out string reason)
    {
        ClearPendingAttack();
        var unit = manager.GetBattleUnit(SelectedUnitId);
        if (unit == null || unit.Side != manager.ActiveBattle.ActiveSide)
        { reason = "left-click one of your units first"; return false; }

        var target = manager.GetVisibleEnemyAtCell(SelectedUnitId, cellIndex);
        if (target == null)
        {
            var occupant = manager.GetUnitAtCell(cellIndex);
            if (cellIndex == unit.CellIndex) { reason = "this unit is already there"; return false; }
            if (occupant != null && occupant.Side == unit.Side && occupant.Domain == unit.Domain)
            { reason = "another of your units is there"; return false; }
            return manager.TryMoveUnit(SelectedUnitId, cellIndex, out reason);
        }

        GetAttackPreference(unit, out int weapon, out var profile);
        if (!manager.TryPlanAttack(SelectedUnitId, target.UnitId, weapon, profile, out var plan, out reason)) return false;
        if (!plan.RequiresMove) return Attack(SelectedUnitId, target.UnitId, plan, out reason);

        // Set before moving: the walk is presented first and the attack follows when it finishes.
        pendingAttackerId = SelectedUnitId; pendingTargetId = target.UnitId;
        pendingWeapon = plan.WeaponIndex; pendingProfile = plan.Profile;
        pendingBattleId = manager.ActiveBattle.BattleId;
        if (!manager.TryMoveUnit(SelectedUnitId, plan.ApproachCell, out reason)) { ClearPendingAttack(); return false; }
        if (!IsCommandInputLocked) CompletePendingAttack();
        return true;
    }

    /// <summary>Weapon chosen with the attack selector; outside Attack mode the best available weapon is used.</summary>
    public void GetAttackPreference(BattleUnitState unit, out int weapon, out BattleAttackProfile profile)
    {
        bool chosen = Mode == BattleInteractionMode.Attack;
        profile = chosen && UseSpecialAttack ? unit?.Snapshot?.SpecialAttackProfile : null;
        weapon = chosen ? SelectedWeaponIndex : -1;
    }

    public void CompletePendingAttack()
    {
        if (pendingAttackerId < 0) return;
        int attackerId = pendingAttackerId, targetId = pendingTargetId, weapon = pendingWeapon, battleId = pendingBattleId;
        var profile = pendingProfile;
        ClearPendingAttack();
        var battle = manager?.ActiveBattle;
        if (!IsActive || battle == null || battle.BattleId != battleId) return;
        var attacker = manager.GetBattleUnit(attackerId);
        var target = manager.GetBattleUnit(targetId);
        if (attacker == null || !attacker.CanAct(battle.ActiveSide) || target == null || !target.IsAliveAndActive) return;

        string reason = "target is no longer in range";
        bool ok = manager.TryPlanAttack(attackerId, targetId, weapon, profile, out var plan, out string planReason)
            ? !plan.RequiresMove && Attack(attackerId, targetId, plan, out reason)
            : Fail(planReason, out reason);
        Submit(ok, reason);
    }

    private static bool Fail(string why, out string reason) { reason = why; return false; }

    private bool Attack(int attackerId, int targetId, BattleAttackPlan plan, out string reason)
        => plan.Profile != null
            ? manager.TryAttackUnitWithProfile(attackerId, targetId, plan.Profile, out reason)
            : manager.TryAttackUnitWithWeapon(attackerId, targetId, plan.WeaponIndex, out reason);

    private void ClearPendingAttack()
    { pendingAttackerId = pendingTargetId = pendingWeapon = pendingBattleId = -1; pendingProfile = null; }

    public void ChangeDepth(BattleDepthBand depth)
    { string reason = "battle manager unavailable"; Submit(manager != null && manager.TryChangeDepth(SelectedUnitId, depth, out reason), reason); }
    public void ActiveScan()
    { string reason = "battle manager unavailable"; Submit(manager != null && manager.TryActiveDetection(SelectedUnitId, out reason), reason); }
    public void SwitchDomain(BattleDomain domain) { DomainFilter = domain; SelectionChanged?.Invoke(); }
    public void RestorePresentationState(BattleInteractionMode mode, int selectedUnitId, int selectedCellIndex, BattleDomain domain)
    { Mode=mode; SelectedUnitId=selectedUnitId; SelectedCellIndex=selectedCellIndex; DomainFilter=domain; SelectionChanged?.Invoke(); }
    public void Cancel() { ClearPendingAttack(); Mode = BattleInteractionMode.Selection; SelectedCellIndex = -1; SelectionChanged?.Invoke(); }

    private void Update()
    {
        if (!IsActive) return;
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (keyboard?.escapeKey.wasPressedThisFrame == true) Cancel();
        Vector2 pan = Vector2.zero;
        float rotate = 0f;
        if (keyboard != null)
        {
            pan.x = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f)
                - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);
            pan.y = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f)
                - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);
            rotate = (keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f);
        }
        bool overUi = false;
        if (EventSystem.current != null && mouse != null)
        {
            if (EventSystem.current.currentInputModule is InputSystemUIInputModule uiInput)
                overUi = uiInput.GetLastRaycastResult(mouse.deviceId).module is GraphicRaycaster;
            else
                overUi = EventSystem.current.IsPointerOverGameObject();
        }
        float scroll = mouse != null ? NormalizeScroll(mouse.scroll.ReadValue().y) : 0f;
        cameraController?.RouteInput(pan, overUi ? 0f : scroll, rotate, Time.unscaledDeltaTime);
    }

    /// <summary>Wheel notches this frame. Depending on the Input System setting a notch reads as 1 or as 120.</summary>
    private static float NormalizeScroll(float raw)
    {
        float notches = Mathf.Abs(raw) >= 20f ? raw / 120f : raw;
        return Mathf.Clamp(notches, -4f, 4f);
    }

    private void Submit(bool success, string reason)
    { if (!success) RequestRejected?.Invoke(string.IsNullOrEmpty(reason) ? "command rejected" : reason); SelectionChanged?.Invoke(); }
}
