using System;
using System.Collections.Generic;
using GameCombat;

[Serializable]
public struct UnitStatPreview
{
    public float attack, defense, health, movement, range, workPoints;
    public float meleeAttack, rangedAttack;
    /// <summary>Penetration of the held weapon plus the unit's innate penetration, by attack mode.</summary>
    public float meleeArmorPenetration, rangedArmorPenetration;
    public float ammunitionDamage, ammunitionArmorPenetration;
    /// <summary>The part of <see cref="defense"/> that enemy armor penetration can ignore.</summary>
    public float armorDefense;
    public float shieldDefense;
}

public static class EquipmentStatPreviewService
{
    public static UnitStatPreview Calculate(CombatUnitData data, UnitLoadoutTemplate loadout)
    {
        var value = new UnitStatPreview();
        if (data != null)
        {
            value.attack = data.baseAttack;
            value.meleeAttack = data.baseMeleeAttack;
            value.rangedAttack = data.baseRangedAttack;
            value.meleeArmorPenetration = data.baseMeleeArmorPenetration;
            value.rangedArmorPenetration = data.baseRangedArmorPenetration;
            value.defense = data.baseDefense;
            value.health = data.baseHealth;
            value.movement = data.baseMovePoints;
            value.range = data.baseRange;
        }
        AddEquipment(ref value, loadout);
        return value;
    }

    public static UnitStatPreview Calculate(WorkerUnitData data, UnitLoadoutTemplate loadout)
    {
        var value = new UnitStatPreview { health = data != null ? data.baseHealth : 0, movement = data != null ? data.baseMovePoints : 0, workPoints = data != null ? data.baseWorkPoints : 0, range = 1 };
        AddEquipment(ref value, loadout); return value;
    }

    private static void AddEquipment(ref UnitStatPreview value, UnitLoadoutTemplate loadout)
    {
        if (loadout == null) return;
        foreach (var slot in UnitLoadoutTemplate.Slots)
        {
            var item = loadout.Get(slot); if (item == null) continue;
            value.attack += item.attackBonus; value.defense += item.defenseBonus; value.health += item.healthBonus;
            value.movement += item.movementBonus; value.range += item.rangeBonus; value.workPoints += item.workPointsBonus;
            value.meleeAttack += item.attackBonus + item.meleeAttackBonus;
            value.rangedAttack += item.attackBonus + item.rangedAttackBonus;
            value.armorDefense += item.ProtectiveArmorDefense;
            if (slot == EquipmentType.Shield) value.shieldDefense += Math.Max(0f, item.defenseBonus);
            if (slot != EquipmentType.Weapon) continue;

            // A weapon only lends its penetration to the kind of attack it makes.
            if (item.usesProjectiles || item.rangedAttackBonus > 0f) value.rangedArmorPenetration += item.armorPenetration;
            else value.meleeArmorPenetration += item.armorPenetration;

            ProjectileData ammunition = item.AcceptsAmmunition(loadout.projectile) ? loadout.projectile
                : item.AcceptsAmmunition(item.projectileData) ? item.projectileData : null;
            if (ammunition == null) continue;
            value.ammunitionDamage += ammunition.damage;
            value.ammunitionArmorPenetration += ammunition.armorPenetration;
            value.rangedAttack += ammunition.damage;
        }
    }

    /// <summary>Before/after lines for the loadout screen. Rows that are zero on both sides are omitted.</summary>
    public static string Describe(UnitStatPreview before, UnitStatPreview after, bool worker)
    {
        var lines = new List<string>();
        void Row(string label, float from, float to)
        {
            if (from != 0f || to != 0f) lines.Add($"{label} {from:0.#} \u2192 {to:0.#}");
        }
        if (!worker)
        {
            Row("Melee Attack", before.meleeAttack, after.meleeAttack);
            Row("Ranged Attack", before.rangedAttack, after.rangedAttack);
            if (after.ammunitionDamage != 0f) lines.Add($"  includes ammunition {after.ammunitionDamage:+0.#;-0.#}");
            Row("Melee Armor Penetration", before.meleeArmorPenetration, after.meleeArmorPenetration);
            Row("Ranged Armor Penetration", before.rangedArmorPenetration, after.rangedArmorPenetration);
            if (after.ammunitionArmorPenetration != 0f) lines.Add($"  ammunition penetration {after.ammunitionArmorPenetration:+0.#;-0.#}");
        }
        Row("Defense", before.defense, after.defense);
        if (after.armorDefense != 0f || after.shieldDefense != 0f)
            lines.Add($"  body armor {after.armorDefense:0.#}, shield {after.shieldDefense:0.#}");
        Row("Health", before.health, after.health);
        Row("Movement", before.movement, after.movement);
        Row("Range", before.range, after.range);
        if (worker) Row("Work", before.workPoints, after.workPoints);
        return string.Join("\n", lines);
    }
}
