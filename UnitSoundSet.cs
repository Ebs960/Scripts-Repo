using UnityEngine;

/// <summary>How a unit sounds on the move. "Automatic" goes by what kind of unit it is, its mount and the armor it wears.</summary>
public enum UnitMovementSound
{
    Automatic, Silent, LightFeet, Boots, ArmoredBoots, HeavyArmor, Horses, ArmoredHorses, Camels, Elephants, SmallAnimals, Chariot, HorseDrawn, HandDrawn, Tracks, Mech
}

/// <summary>The recordings behind the unit sounds. Any of them can be swapped for another clip; movement clips have to loop.</summary>
[CreateAssetMenu(fileName = "Unit Sound Set", menuName = "Audio/Unit Sound Set")]
public sealed class UnitSoundSet : ScriptableObject
{
    [Header("Movement (loops)")]
    public AudioClip lightFeet;
    public AudioClip boots, armoredBoots, heavyArmor, horseWalk, horseTrot, horseGallop, camels, elephants, smallAnimals, tracks, mech;
    [Tooltip("Played on top of the hooves.")]
    public AudioClip horseArmor;
    [Tooltip("Played on top of the hooves or feet of whoever pulls.")]
    public AudioClip wheels;

    [Header("Work")]
    public AudioClip[] foraging;
    public AudioClip[] gatheringWood, gatheringStone, fishing;

    [Header("Being hit")]
    [Tooltip("Clubs, fists, hooves and tusks.")]
    public AudioClip[] hitBlunt;
    [Tooltip("Blades, axes and spears.")]
    public AudioClip[] hitBlade;
    [Tooltip("Blades on metal armor or shields, mixed with the ones above.")]
    public AudioClip[] hitArmor;
    [Tooltip("Beasts of prey.")]
    public AudioClip[] hitClaws;
    [Tooltip("Arrows, bolts and thrown spears.")]
    public AudioClip[] hitArrow;
    public AudioClip[] hitSlingStone, catapultStone, cannonball;
    public AudioClip[] hitBullet;
    [Tooltip("Bullets on machines and armor.")]
    public AudioClip[] hitBulletMetal;
    [Tooltip("Shells of artillery, tanks and ships since the Steam Age.")]
    public AudioClip[] shell;
    [Tooltip("Missiles, rockets and bombs.")]
    public AudioClip[] missile;
    public AudioClip[] torpedo, hitLaser, hitPlasma, hitRailgun, hitDarkEnergy;
    [Tooltip("Laser swords and plasma spears.")]
    public AudioClip[] hitEnergyBlade;
    [Tooltip("Nuclear missiles on the campaign map.")]
    public AudioClip[] nuclear;

    [Header("Firing")]
    public AudioClip[] fireBow;
    public AudioClip[] fireCrossbow;
    [Tooltip("Ballistas and other engines that shoot great bolts.")]
    public AudioClip[] fireBallista;
    [Tooltip("Javelins and other thrown spears.")]
    public AudioClip[] fireThrow;
    public AudioClip[] fireSling, fireCatapult, fireMusket, fireCannon;
    [Tooltip("Single shots of rifles and pistols since the Steam Age.")]
    public AudioClip[] fireRifle;
    [Tooltip("A whole burst of about one second.")]
    public AudioClip[] fireMachineGun;
    [Tooltip("Guns of tanks, ships and artillery that fire straight ahead.")]
    public AudioClip[] fireGun;
    [Tooltip("Mortars and howitzers.")]
    public AudioClip[] fireMortar;
    [Tooltip("Rockets and missiles.")]
    public AudioClip[] fireRocket;
    [Tooltip("A bomb falls.")]
    public AudioClip[] fireBomb;
    public AudioClip[] fireTorpedo, fireLaser, fireHeavyLaser, firePlasma, fireHeavyPlasma, fireRailgun, fireDarkEnergy;

    [Header("Animals")]
    public AnimalCalls[] animalCalls;

    [Header("Loudness")]
    [Range(0f, 1f)] public float movementVolume = 0.75f;
    [Range(0f, 1f)] public float workVolume = 0.9f;
    [Range(0f, 1f)] public float impactVolume = 0.85f;
    [Range(0f, 1f)] public float firingVolume = 0.75f;
    [Range(0f, 1f)] public float animalVolume = 0.9f;
    [Tooltip("Units closer to the camera than this are heard at full volume.")]
    [Min(1f)] public float near = 18f;
    [Tooltip("Units farther from the camera than this are not heard at all.")]
    [Min(2f)] public float far = 115f;
    [Tooltip("How many moving units are heard at once. The nearest ones win.")]
    [Range(1, 16)] public int mostUnits = 7;
}
