using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

// Combat balance audit. Everything above the UNITY_EDITOR block is plain C# so the same matrix
// can be produced outside the editor; damage always comes from CombatDamageFormula.

public sealed class AuditAmmunition
{
    public string Name;
    public int Age;
    public int Category;
    public float Damage, ArmorPenetration;
    /// <summary>Chance of an Expose on-hit effect, 0 when the ammunition has none.</summary>
    public float ExposeChance;
    /// <summary>True when the ammunition carries any on-hit effect, which is a purpose of its own.</summary>
    public bool HasEffect;
    public int ProductionCost;
}

public sealed class AuditEquipment
{
    public string Name;
    public int Age;
    /// <summary>EquipmentType value: 0 weapon, 1 shield, 2 body, 3 miscellaneous, 4 tool.</summary>
    public int Slot;
    public float Attack, Melee, Ranged, Defense, Health, ArmorPenetration;
    public bool IsProtectiveArmor, TwoHanded, UsesProjectiles;
    public int ProjectileCategory;
    public AuditAmmunition DefaultAmmunition;
    public int ProductionCost;

    public bool IsRangedWeapon => Slot == 0 && (UsesProjectiles || (Ranged > 0f && Melee <= 0f));
    public float ArmorDefense => Slot == 2 && IsProtectiveArmor ? Math.Max(0f, Defense) : 0f;
}

public sealed class AuditCategoryBonus
{
    public int Category;
    public float AttackAdd, AttackPct, DefenseAdd, DefensePct;
}

public sealed class AuditUnit
{
    public string Name, Source;
    public int Age, Category;
    public float BaseMelee, BaseRanged, BaseDefense, BaseHealth, Range;
    public float MeleeArmorPenetration, RangedArmorPenetration;
    public float FollowUpMultiplier, VolleyMultiplier = 1f, IncomingRangedMultiplier = 1f;
    public float IgnoredDefense, IgnoredShield;
    public AuditEquipment Weapon, ProjectileWeapon, Shield, Armor, Miscellaneous;
    public AuditAmmunition Ammunition;
    public readonly List<AuditCategoryBonus> Bonuses = new List<AuditCategoryBonus>();
    /// <summary>Equipment compatibility lists, used to build a standard same-age kit.</summary>
    public readonly List<AuditEquipment> AllowedWeapons = new List<AuditEquipment>();
    public readonly List<AuditEquipment> AllowedArmor = new List<AuditEquipment>();
    public readonly List<AuditEquipment> AllowedShields = new List<AuditEquipment>();

    public bool AttacksAtRange => ProjectileWeapon != null || Range > 1f;
    public float MaxHealth => BaseHealth + Items().Sum(i => i.Health);

    public IEnumerable<AuditEquipment> Items()
    {
        if (Weapon != null) yield return Weapon;
        if (ProjectileWeapon != null) yield return ProjectileWeapon;
        if (Shield != null) yield return Shield;
        if (Armor != null) yield return Armor;
        if (Miscellaneous != null) yield return Miscellaneous;
    }
}

public sealed class AuditRow
{
    public AuditUnit Attacker, Defender;
    public bool Ranged;
    public CombatDamageInput Input;
    public CombatDamageBreakdown Result;
    public int MaxHealth, AttacksToDefeat, RoundsToDefeat;
    /// <summary>Why a minimum-damage result is an authored hard counter rather than a balance problem; null otherwise.</summary>
    public string IntentionalReason;
    public bool SameAge => Attacker.Age == Defender.Age;
    public bool UnintendedMinimum => Result.MinimumDamageApplied && IntentionalReason == null;
}

public sealed class AuditReport
{
    public readonly List<AuditRow> Rows = new List<AuditRow>();
    public string Csv, Markdown;
    public int SameAgeCount, SameAgeMinimum, SameAgeUnintendedMinimum;
    public int KitCount, KitMinimum;
    public float SameAgeMinimumPercent => SameAgeCount == 0 ? 0f : 100f * SameAgeMinimum / SameAgeCount;
    public float SameAgeUnintendedPercent => SameAgeCount == 0 ? 0f : 100f * SameAgeUnintendedMinimum / SameAgeCount;
    public float KitMinimumPercent => KitCount == 0 ? 0f : 100f * KitMinimum / KitCount;
}

public static class CombatBalanceAuditCore
{
    public static readonly string[] AgeNames =
    {
        "Paleolithic", "Neolithic", "Copper", "Bronze", "Iron", "Classical", "Dark", "Feudal", "Castle",
        "Renaissance", "Colonial", "Enlightenment", "Steam", "Imperial", "Modern", "Information", "Nano",
        "Solar", "Interstellar", "Galactic",
    };

    private static readonly string[] CategoryNames =
    {
        "Spearman", "Swordsman", "Axeman", "Clubman", "Artillery", "Archer", "Crossbowman", "SpearThrower",
        "Spaceship", "Aircraft", "Submarine", "HeavyShip", "Boat", "SeaCrawler", "Gunman", "Robot", "Mutant",
        "Cyborg", "Driller", "LavaSwimmer", "Tank", "LightCavalry", "HeavyCavalry", "RangedCavalry", "Dragoon",
        "Animal", "LightShip", "TorpedoShip", "Fighter", "Bomber", "GroundAttack", "MachineGun",
        "AircraftCarrier", "SpaceCarrier", "AntiAircraft", "Helicopter", "SeaPlane", "FightingVehicle", "Mech",
    };

    public static string CategoryName(int category) =>
        category >= 0 && category < CategoryNames.Length ? CategoryNames[category] : category.ToString();

    public static string AgeName(int age) => age >= 0 && age < AgeNames.Length ? AgeNames[age] : "Unassigned";

    /// <summary>Age from a unit folder such as "Bronze Age Units"; -1 for folders outside the age curve.</summary>
    public static int AgeFromFolder(string folder)
    {
        for (int i = 0; i < AgeNames.Length; i++)
            if (folder.StartsWith(AgeNames[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    // 0 land, 1 sea, 2 air, 3 space, -1 not an ordinary combatant.
    public static int DomainOf(int category)
    {
        switch (category)
        {
            case 25: return -1;
            case 8: case 33: return 3;
            case 9: case 28: case 29: case 30: case 35: case 36: return 2;
            case 10: case 11: case 12: case 13: case 26: case 27: case 32: return 1;
            default: return 0;
        }
    }

    public static CombatDamageInput BuildInput(AuditUnit attacker, AuditUnit defender, bool ranged)
    {
        var input = CombatDamageInput.Create();
        AuditEquipment weapon = ranged ? attacker.ProjectileWeapon : attacker.Weapon;
        input.BaseAttack = ranged ? attacker.BaseRanged : attacker.BaseMelee;
        if (weapon != null)
        {
            input.WeaponAttack = weapon.Attack + (ranged ? weapon.Ranged : weapon.Melee);
            input.WeaponArmorPenetration = weapon.ArmorPenetration;
            AuditAmmunition ammunition = !ranged || !weapon.UsesProjectiles ? null
                : attacker.Ammunition != null && attacker.Ammunition.Category == weapon.ProjectileCategory ? attacker.Ammunition
                : weapon.DefaultAmmunition != null && weapon.DefaultAmmunition.Category == weapon.ProjectileCategory ? weapon.DefaultAmmunition
                : null;
            if (ammunition != null)
            {
                input.AmmunitionDamage = ammunition.Damage;
                input.AmmunitionArmorPenetration = ammunition.ArmorPenetration;
            }
        }
        foreach (var item in attacker.Items())
            if (item.Slot != 0) input.FlatAttackModifiers += item.Attack + (ranged ? item.Ranged : item.Melee);
        input.BonusArmorPenetration = ranged ? attacker.RangedArmorPenetration : attacker.MeleeArmorPenetration;

        input.InnateDefense = defender.BaseDefense;
        input.BodyArmorDefense = defender.Armor != null ? defender.Armor.ArmorDefense : 0f;
        input.ShieldDefense = defender.Shield != null ? Math.Max(0f, defender.Shield.Defense) : 0f;
        input.OtherFlatDefense = defender.Items().Sum(i => i.Defense) - input.BodyArmorDefense - input.ShieldDefense;

        foreach (var bonus in attacker.Bonuses)
            if (bonus.Category == defender.Category)
            {
                input.FlatAttackModifiers += bonus.AttackAdd;
                input.AttackMultiplier *= 1f + bonus.AttackPct;
            }
        foreach (var bonus in defender.Bonuses)
            if (bonus.Category == attacker.Category)
            {
                input.OtherFlatDefense += bonus.DefenseAdd;
                input.DefenseMultiplier *= 1f + bonus.DefensePct;
            }

        input.IgnoredTotalDefenseFraction = attacker.IgnoredDefense;
        input.IgnoredShieldDefenseFraction = attacker.IgnoredShield;
        // A stationary volley is one attack whose damage is multiplied; neutral ground means no charge or cover.
        if (ranged)
            input.FinalDamageMultiplier *= (attacker.VolleyMultiplier > 1f ? attacker.VolleyMultiplier : 1f)
                * defender.IncomingRangedMultiplier;
        return input;
    }

    public static AuditRow Evaluate(AuditUnit attacker, AuditUnit defender)
    {
        bool ranged = attacker.AttacksAtRange && attacker.BaseRanged + (attacker.ProjectileWeapon?.Ranged ?? 0f) > 0f;
        var row = new AuditRow { Attacker = attacker, Defender = defender, Ranged = ranged };
        row.Input = BuildInput(attacker, defender, ranged);
        row.Result = CombatDamageFormula.Calculate(row.Input);
        row.MaxHealth = Math.Max(1, (int)Math.Round(defender.MaxHealth));
        row.AttacksToDefeat = CombatDamageFormula.AttacksToDefeat(row.Result.FinalDamage, row.MaxHealth);

        // A follow-up strike is a second genuine attack each round with its own minimum of 1.
        int perRound = row.Result.FinalDamage;
        if (!ranged && attacker.FollowUpMultiplier > 0f)
        {
            var followUp = row.Input;
            followUp.FinalDamageMultiplier *= attacker.FollowUpMultiplier;
            perRound += CombatDamageFormula.Calculate(followUp).FinalDamage;
        }
        row.RoundsToDefeat = CombatDamageFormula.AttacksToDefeat(perRound, row.MaxHealth);
        if (row.Result.MinimumDamageApplied) row.IntentionalReason = IntentionalCounter(attacker, defender);
        return row;
    }

    // Matchups that are meant to end at minimum damage. Everything else at minimum is a balance problem.
    private static string IntentionalCounter(AuditUnit attacker, AuditUnit defender)
    {
        if (attacker.Category == 32 || attacker.Category == 33) return "carriers fight with their aircraft";
        bool armoredVehicle = defender.Category == 20 || defender.Category == 38;
        bool antiArmor = attacker.Category == 20 || attacker.Category == 38 || attacker.Category == 4
            || attacker.Category == 15 || attacker.Category == 37;
        if (armoredVehicle && !antiArmor) return "infantry weapons against armored vehicles";
        if (defender.Bonuses.Any(b => b.Category == attacker.Category && (b.DefensePct > 0f || b.DefenseAdd > 0f)))
            return "defender has an authored defense bonus against this attacker";
        return null;
    }

    /// <summary>
    /// The unit with the standard gear of its own time: the newest weapon, heaviest armor and best
    /// shield from its compatibility lists that is at most two ages old, with the newest plain
    /// ammunition. A default item is only replaced by a newer one.
    /// </summary>
    public static AuditUnit WithStandardKit(AuditUnit unit, IList<AuditAmmunition> ammunition)
    {
        bool Current(AuditEquipment item) => item.Age <= unit.Age && item.Age >= unit.Age - 2;
        var kit = With(unit, armor: unit.Armor, shield: unit.Shield, ammunition: unit.Ammunition);
        kit.Source = unit.Source; kit.Weapon = unit.Weapon; kit.ProjectileWeapon = unit.ProjectileWeapon; kit.Range = unit.Range;
        kit.Miscellaneous = unit.Miscellaneous; kit.MeleeArmorPenetration = unit.MeleeArmorPenetration; kit.RangedArmorPenetration = unit.RangedArmorPenetration;
        kit.FollowUpMultiplier = unit.FollowUpMultiplier; kit.VolleyMultiplier = unit.VolleyMultiplier; kit.IncomingRangedMultiplier = unit.IncomingRangedMultiplier;
        kit.IgnoredDefense = unit.IgnoredDefense; kit.IgnoredShield = unit.IgnoredShield; kit.Bonuses.AddRange(unit.Bonuses);

        bool ranged = unit.AttacksAtRange;
        var carried = ranged ? kit.ProjectileWeapon : kit.Weapon;
        var newest = unit.AllowedWeapons.Where(w => Current(w) && w.IsRangedWeapon == ranged)
            .OrderByDescending(w => w.Age).ThenByDescending(w => w.Attack + (ranged ? w.Ranged : w.Melee)).FirstOrDefault();
        if (newest != null && (carried == null || newest.Age > carried.Age))
        {
            if (ranged) kit.ProjectileWeapon = newest; else kit.Weapon = newest;
        }
        if (ranged && kit.ProjectileWeapon != null && kit.ProjectileWeapon.UsesProjectiles && kit.Ammunition == null)
            kit.Ammunition = ammunition.Where(a => a.Category == kit.ProjectileWeapon.ProjectileCategory && !a.HasEffect && a.Age <= unit.Age)
                .OrderByDescending(a => a.Age).ThenByDescending(a => a.Damage).FirstOrDefault();
        if (kit.Armor == null)
            kit.Armor = unit.AllowedArmor.Where(a => Current(a) && a.ArmorDefense > 0f).OrderByDescending(a => a.ArmorDefense).FirstOrDefault();
        var held = ranged ? kit.ProjectileWeapon : kit.Weapon;
        if (kit.Shield == null && (held == null || !held.TwoHanded))
            kit.Shield = unit.AllowedShields.Where(Current).OrderByDescending(s => s.Defense).FirstOrDefault();
        return kit;
    }

    private static bool CanAttack(AuditUnit unit) =>
        unit.AttacksAtRange ? unit.BaseRanged + (unit.ProjectileWeapon?.Ranged ?? 0f) > 0f || unit.BaseMelee > 0f
                            : unit.BaseMelee + (unit.Weapon?.Melee ?? 0f) > 0f;

    public static AuditReport Run(IList<AuditUnit> units, IList<AuditEquipment> equipment, IList<AuditAmmunition> ammunition)
    {
        var report = new AuditReport();
        var fighters = units.Where(u => u.Age >= 0 && DomainOf(u.Category) >= 0).OrderBy(u => u.Age).ThenBy(u => u.Category).ThenBy(u => u.Name).ToList();
        foreach (var attacker in fighters)
        {
            if (!CanAttack(attacker)) continue;
            foreach (var defender in fighters)
            {
                if (attacker == defender || Math.Abs(attacker.Age - defender.Age) > 1) continue;
                if (DomainOf(attacker.Category) != DomainOf(defender.Category)) continue;
                report.Rows.Add(Evaluate(attacker, defender));
            }
        }
        // Second scenario: land units of the same age, both wearing the standard gear of that age.
        var kitted = fighters.Where(u => DomainOf(u.Category) == 0).Select(u => WithStandardKit(u, ammunition))
            .Where(k => k.Items().Any()).ToList();
        var kitRows = new List<AuditRow>();
        foreach (var attacker in kitted)
        {
            if (!CanAttack(attacker)) continue;
            foreach (var defender in kitted)
                if (attacker != defender && attacker.Age == defender.Age) kitRows.Add(Evaluate(attacker, defender));
        }
        report.KitCount = kitRows.Count;
        report.KitMinimum = kitRows.Count(r => r.UnintendedMinimum);

        report.Csv = BuildCsv(report.Rows);
        report.Markdown = BuildMarkdown(report, fighters, equipment, ammunition, kitRows);
        return report;
    }

    private static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string BuildCsv(List<AuditRow> rows)
    {
        var csv = new StringBuilder();
        csv.AppendLine("AttackerAge,Attacker,AttackerCategory,DefenderAge,Defender,DefenderCategory,Mode,"
            + "AttackerBaseAttack,WeaponAttack,AmmunitionDamage,WeaponArmorPenetration,AmmunitionArmorPenetration,TotalArmorPenetration,"
            + "DefenderInnateDefense,BodyArmorDefense,ShieldDefense,ArmorDefenseIgnored,RemainingArmorDefense,EffectiveDefense,"
            + "EffectiveAttack,UnclampedDamage,FinalDamage,MinimumDamageTriggered,MaxTargetHealth,AttacksToDefeat,RoundsToDefeat,IntentionalCounter");
        foreach (var r in rows)
        {
            var i = r.Input;
            var b = r.Result;
            csv.Append(AgeName(r.Attacker.Age)).Append(',').Append(Quote(r.Attacker.Name)).Append(',').Append(CategoryName(r.Attacker.Category)).Append(',')
                .Append(AgeName(r.Defender.Age)).Append(',').Append(Quote(r.Defender.Name)).Append(',').Append(CategoryName(r.Defender.Category)).Append(',')
                .Append(r.Ranged ? "Ranged" : "Melee").Append(',')
                .Append(F(i.BaseAttack)).Append(',').Append(F(i.WeaponAttack)).Append(',').Append(F(i.AmmunitionDamage)).Append(',')
                .Append(F(i.WeaponArmorPenetration + i.BonusArmorPenetration)).Append(',').Append(F(i.AmmunitionArmorPenetration)).Append(',').Append(F(b.TotalArmorPenetration)).Append(',')
                .Append(F(i.InnateDefense)).Append(',').Append(F(i.BodyArmorDefense)).Append(',').Append(F(i.ShieldDefense)).Append(',')
                .Append(F(b.ArmorDefenseIgnored)).Append(',').Append(F(b.RemainingArmorDefense)).Append(',').Append(F(b.EffectiveDefense)).Append(',')
                .Append(F(b.EffectiveAttack)).Append(',').Append(b.UnclampedDamage).Append(',').Append(b.FinalDamage).Append(',')
                .Append(b.MinimumDamageApplied ? "yes" : "no").Append(',').Append(r.MaxHealth).Append(',')
                .Append(r.AttacksToDefeat).Append(',').Append(r.RoundsToDefeat).Append(',').Append(Quote(r.IntentionalReason ?? "")).AppendLine();
        }
        return csv.ToString();
    }

    private static string Quote(string text) => text != null && text.Contains(",") ? "\"" + text + "\"" : text;

    private static string BuildMarkdown(AuditReport report, List<AuditUnit> fighters, IList<AuditEquipment> equipment, IList<AuditAmmunition> ammunition, List<AuditRow> kitRows)
    {
        var md = new StringBuilder();
        var sameAge = report.Rows.Where(r => r.SameAge).ToList();
        report.SameAgeCount = sameAge.Count;
        report.SameAgeMinimum = sameAge.Count(r => r.Result.MinimumDamageApplied);
        report.SameAgeUnintendedMinimum = sameAge.Count(r => r.UnintendedMinimum);

        md.AppendLine("# Combat balance audit");
        md.AppendLine();
        md.AppendLine("Default loadouts, neutral terrain, no charge, flanking, cover or commander. Same-domain matchups only.");
        md.AppendLine();
        md.AppendLine($"**Ordinary same-age matchups reduced to minimum damage: {report.SameAgeUnintendedMinimum} of {report.SameAgeCount} ({F(report.SameAgeUnintendedPercent)}%)** (review target: under 5%).");
        md.AppendLine();
        md.AppendLine($"Including intentional hard counters: {report.SameAgeMinimum} of {report.SameAgeCount} ({F(report.SameAgeMinimumPercent)}%).");
        md.AppendLine();
        md.AppendLine($"Same-age land units in standard same-age gear: {report.KitMinimum} of {report.KitCount} ({F(report.KitMinimumPercent)}%) ordinary matchups at minimum damage.");
        md.AppendLine();

        md.AppendLine("## Minimum damage by age");
        md.AppendLine();
        md.AppendLine("| Age | Units | Matchups | Ordinary at minimum | % | Intentional counters | Median attacks to defeat | In standard gear: at minimum | % |");
        md.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var group in sameAge.GroupBy(r => r.Attacker.Age).OrderBy(g => g.Key))
        {
            var list = group.ToList();
            int min = list.Count(r => r.UnintendedMinimum);
            int intended = list.Count(r => r.Result.MinimumDamageApplied) - min;
            var kit = kitRows.Where(r => r.Attacker.Age == group.Key).ToList();
            int kitMin = kit.Count(r => r.UnintendedMinimum);
            string kitText = kit.Count == 0 ? "- | -" : $"{kitMin} of {kit.Count} | {F(100f * kitMin / kit.Count)}";
            md.AppendLine($"| {AgeName(group.Key)} | {fighters.Count(u => u.Age == group.Key)} | {list.Count} | {min} | {F(100f * min / list.Count)} | {intended} | {Median(list.Select(r => r.AttacksToDefeat))} | {kitText} |");
        }
        md.AppendLine();

        md.AppendLine("## Minimum damage by attacker category (same age)");
        md.AppendLine();
        md.AppendLine("| Category | Matchups | Ordinary at minimum | % | Intentional counters |");
        md.AppendLine("| --- | ---: | ---: | ---: | ---: |");
        foreach (var group in sameAge.GroupBy(r => r.Attacker.Category).OrderBy(g => g.Key))
        {
            var list = group.ToList();
            int min = list.Count(r => r.UnintendedMinimum);
            md.AppendLine($"| {CategoryName(group.Key)} | {list.Count} | {min} | {F(100f * min / list.Count)} | {list.Count(r => r.Result.MinimumDamageApplied) - min} |");
        }
        md.AppendLine();

        md.AppendLine("## Flags");
        md.AppendLine();
        Section(md, "Ordinary same-age attacks reduced to minimum damage (unintended)",
            sameAge.Where(r => r.UnintendedMinimum)
                .Select(r => $"{AgeName(r.Attacker.Age)}: {r.Attacker.Name} ({F(r.Result.EffectiveAttack)} attack) vs {r.Defender.Name} ({F(r.Result.EffectiveDefense)} defense)"));

        Section(md, "Intentional hard counters and specialist exceptions at minimum damage",
            sameAge.Where(r => r.Result.MinimumDamageApplied && r.IntentionalReason != null).GroupBy(r => r.IntentionalReason)
                .Select(g => $"{g.Key}: {g.Count()} matchups, for example {g.First().Attacker.Name} vs {g.First().Defender.Name}"));

        Section(md, "Same-age units in standard gear reduced to minimum damage",
            kitRows.Where(r => r.UnintendedMinimum)
                .Select(r => $"{AgeName(r.Attacker.Age)}: {r.Attacker.Name} ({F(r.Result.EffectiveAttack)} attack, penetration {F(r.Result.TotalArmorPenetration)}) vs {r.Defender.Name} ({F(r.Result.EffectiveDefense)} defense)"));

        Section(md, "Units that cannot meaningfully damage most contemporaries (over 10 rounds to defeat more than half)",
            sameAge.GroupBy(r => r.Attacker).Where(g => g.Count(r => r.RoundsToDefeat > 10) * 2 > g.Count())
                .Select(g => $"{AgeName(g.Key.Age)}: {g.Key.Name} ({g.Count(r => r.RoundsToDefeat > 10)} of {g.Count()} opponents)"));

        Section(md, "Units that defeat most contemporaries in one attack",
            sameAge.GroupBy(r => r.Attacker).Where(g => g.Count(r => r.AttacksToDefeat <= 1) * 2 > g.Count())
                .Select(g => $"{AgeName(g.Key.Age)}: {g.Key.Name} ({g.Count(r => r.AttacksToDefeat <= 1)} of {g.Count()} opponents)"));

        Section(md, "Ranged attack that cannot be used (range 1 and no ranged weapon)",
            fighters.Where(u => !u.AttacksAtRange && u.BaseRanged > u.BaseMelee)
                .Select(u => $"{AgeName(u.Age)}: {u.Name} (melee {F(u.BaseMelee)}, ranged {F(u.BaseRanged)})"));

        AppendEquipmentFlags(md, fighters, equipment, ammunition);
        AppendWeaponComparison(md, equipment);
        return md.ToString();
    }

    private static void Section(StringBuilder md, string title, IEnumerable<string> lines)
    {
        var list = lines.ToList();
        md.AppendLine($"### {title} ({list.Count})");
        md.AppendLine();
        if (list.Count == 0) md.AppendLine("None.");
        foreach (string line in list.Take(80)) md.AppendLine("- " + line);
        if (list.Count > 80) md.AppendLine($"- ... and {list.Count - 80} more (see the matrix CSV).");
        md.AppendLine();
    }

    private static int Median(IEnumerable<int> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
    }

    private static float Median(IEnumerable<float> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? 0f : sorted[sorted.Count / 2];
    }

    // Reference infantry for an age: median stats of that age's melee land units, with no equipment.
    private static AuditUnit Reference(List<AuditUnit> fighters, int age)
    {
        var pool = fighters.Where(u => DomainOf(u.Category) == 0 && !u.AttacksAtRange && u.BaseMelee > 0f).ToList();
        var same = pool.Where(u => u.Age == age).ToList();
        for (int spread = 1; same.Count < 3 && spread < AgeNames.Length; spread++)
            same = pool.Where(u => Math.Abs(u.Age - age) <= spread).ToList();
        if (same.Count == 0) return null;
        return new AuditUnit
        {
            Name = AgeName(age) + " reference infantry", Age = age, Category = 1,
            BaseMelee = Median(same.Select(u => u.BaseMelee)), BaseRanged = Median(same.Select(u => u.BaseMelee)),
            BaseDefense = Median(same.Select(u => u.BaseDefense)), BaseHealth = Median(same.Select(u => u.BaseHealth)), Range = 1f,
        };
    }

    private static AuditUnit With(AuditUnit source, AuditEquipment weapon = null, AuditEquipment armor = null, AuditEquipment shield = null, AuditAmmunition ammunition = null)
    {
        var copy = new AuditUnit
        {
            Name = source.Name, Age = source.Age, Category = source.Category, BaseMelee = source.BaseMelee, BaseRanged = source.BaseRanged,
            BaseDefense = source.BaseDefense, BaseHealth = source.BaseHealth, Range = source.Range, Armor = armor, Shield = shield, Ammunition = ammunition,
        };
        if (weapon != null && weapon.IsRangedWeapon) { copy.ProjectileWeapon = weapon; copy.Range = 2f; }
        else copy.Weapon = weapon;
        return copy;
    }

    private static void AppendEquipmentFlags(StringBuilder md, List<AuditUnit> fighters, IList<AuditEquipment> equipment, IList<AuditAmmunition> ammunition)
    {
        var armors = equipment.Where(e => e.ArmorDefense > 0f).ToList();
        var weapons = equipment.Where(e => e.Slot == 0).ToList();

        var doubling = new List<string>();
        foreach (var armor in armors)
        {
            var reference = Reference(fighters, armor.Age);
            if (reference == null) continue;
            int bare = Evaluate(reference, reference).AttacksToDefeat;
            int worn = Evaluate(reference, With(reference, armor: armor)).AttacksToDefeat;
            if (worn >= bare * 2 + 1)
                doubling.Add($"{AgeName(armor.Age)}: {armor.Name} (+{F(armor.Defense)} defense, +{F(armor.Health)} health) raises attacks to defeat from {bare} to {worn}");
        }
        Section(md, "Armor that more than doubles survivability against a same-age attacker", doubling);

        var useless = new List<string>();
        foreach (var weapon in weapons.Where(w => w.ArmorPenetration > 0f))
        {
            // Contemporary armor: the same age or the one before. Armor older than that is obsolete by design.
            var sameAgeArmor = armors.Where(a => a.Age == weapon.Age || a.Age == weapon.Age - 1).ToList();
            if (sameAgeArmor.Count > 0 && weapon.ArmorPenetration >= sameAgeArmor.Max(a => a.ArmorDefense))
                useless.Add($"{AgeName(weapon.Age)}: {weapon.Name} (penetration {F(weapon.ArmorPenetration)}) ignores every contemporary armor (best {F(sameAgeArmor.Max(a => a.ArmorDefense))})");
        }
        Section(md, "Armor penetration that makes a whole same-age armor tier useless", useless);

        var dominant = new List<string>();
        foreach (var weapon in weapons.Where(w => !w.IsRangedWeapon && w.ArmorPenetration > 0f))
        {
            // The best-penetrating weapon of its age and grip must give up raw attack to someone.
            var rivals = weapons.Where(o => o != weapon && !o.IsRangedWeapon && o.Age == weapon.Age && o.TwoHanded == weapon.TwoHanded).ToList();
            if (rivals.Count > 0 && rivals.All(o => o.ArmorPenetration < weapon.ArmorPenetration)
                && rivals.All(o => weapon.Attack + weapon.Melee >= o.Attack + o.Melee))
                dominant.Add($"{AgeName(weapon.Age)}: {weapon.Name} (attack {F(weapon.Attack + weapon.Melee)}, penetration {F(weapon.ArmorPenetration)}) has both the best penetration and the best raw attack of its age");
        }
        Section(md, "High-penetration weapons that also dominate unarmored targets", dominant);

        var pointless = new List<string>();
        foreach (var round in ammunition.Where(a => a.ArmorPenetration > 0f && !a.HasEffect))
        {
            var better = ammunition.FirstOrDefault(o => o != round && o.Category == round.Category && o.Age <= round.Age
                && o.Damage >= round.Damage && o.ArmorPenetration >= round.ArmorPenetration && o.ProductionCost <= round.ProductionCost
                && (o.Damage > round.Damage || o.ArmorPenetration > round.ArmorPenetration));
            if (better != null)
                pointless.Add($"{AgeName(round.Age)}: {round.Name} is outclassed by {better.Name} in both damage and penetration");
        }
        Section(md, "Armor-piercing ammunition without a meaningful purpose", pointless);

        var stacking = new List<string>();
        foreach (var round in ammunition.Where(a => a.ArmorPenetration >= 3f && a.ExposeChance > 0.3f))
            stacking.Add($"{round.Name}: penetration {F(round.ArmorPenetration)} with a {F(round.ExposeChance * 100f)}% Expose chance");
        foreach (var unit in fighters.Where(u => u.IgnoredDefense > 0f || u.IgnoredShield > 0f))
        {
            float penetration = Math.Max(unit.MeleeArmorPenetration + (unit.Weapon?.ArmorPenetration ?? 0f),
                unit.RangedArmorPenetration + (unit.ProjectileWeapon?.ArmorPenetration ?? 0f));
            if (penetration >= 2f)
                stacking.Add($"{unit.Name}: penetration {F(penetration)} plus ignores {F(unit.IgnoredDefense * 100f)}% defense and {F(unit.IgnoredShield * 100f)}% shield defense");
        }
        Section(md, "Excessive stacking of penetration, shield bypass and defense reduction", stacking);
    }

    // Same-age weapons against an unarmored and a heavily armored reference target.
    private static void AppendWeaponComparison(StringBuilder md, IList<AuditEquipment> equipment)
    {
        md.AppendLine("## Weapon differentiation");
        md.AppendLine();
        md.AppendLine("Damage of a reference attacker (attack 12, +1.5 per age) holding each weapon against a same-age target (defense 4, +1 per age) that is unarmored or wears that age's heaviest armor.");
        md.AppendLine();
        md.AppendLine("| Age | Weapon | Attack | Penetration | vs unarmored | vs heaviest armor |");
        md.AppendLine("| --- | --- | ---: | ---: | ---: | ---: |");
        var armors = equipment.Where(e => e.ArmorDefense > 0f).ToList();
        foreach (var weapon in equipment.Where(e => e.Slot == 0).OrderBy(e => e.Age).ThenBy(e => e.IsRangedWeapon).ThenBy(e => e.Name))
        {
            var attacker = With(new AuditUnit { Name = "ref", Age = weapon.Age, BaseMelee = 12f + 1.5f * weapon.Age, BaseRanged = 12f + 1.5f * weapon.Age, Range = 1f }, weapon);
            var target = new AuditUnit { Name = "ref", Age = weapon.Age, BaseDefense = 4f + weapon.Age, BaseHealth = 100f, Range = 1f };
            var heaviest = armors.Where(a => a.Age <= weapon.Age && a.Age >= weapon.Age - 2).OrderByDescending(a => a.ArmorDefense).FirstOrDefault();
            int bare = Evaluate(attacker, target).Result.FinalDamage;
            string armored = heaviest == null ? "-" : Evaluate(attacker, With(target, armor: heaviest)).Result.FinalDamage + " (" + heaviest.Name + ")";
            md.AppendLine($"| {AgeName(weapon.Age)} | {weapon.Name} | {F(weapon.Attack + (weapon.IsRangedWeapon ? weapon.Ranged : weapon.Melee))} | {F(weapon.ArmorPenetration)} | {bare} | {armored} |");
        }
        md.AppendLine();
    }
}
