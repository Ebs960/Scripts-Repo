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

    [Header("Loudness")]
    [Range(0f, 1f)] public float movementVolume = 0.75f;
    [Range(0f, 1f)] public float workVolume = 0.9f;
    [Tooltip("Units closer to the camera than this are heard at full volume.")]
    [Min(1f)] public float near = 18f;
    [Tooltip("Units farther from the camera than this are not heard at all.")]
    [Min(2f)] public float far = 115f;
    [Tooltip("How many moving units are heard at once. The nearest ones win.")]
    [Range(1, 16)] public int mostUnits = 7;
}
