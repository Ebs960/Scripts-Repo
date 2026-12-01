using UnityEngine;

/// <summary>Physical rig and attachment references, independent of equipped weapons.</summary>
public sealed class UnitAnimationRigBinding : MonoBehaviour
{
    public UnitAnimationRegistry registry;
    public UnitAnimationRig rig = UnitAnimationRig.Infantry;
    public UnitMountSpecies mountSpecies;
    public GameObject visualRoot;
    public Animator humanoidOrRider;
    public Animator mount;
    public Animator[] crew;
    public Animator mechanical;
    public UnitAnimationProfile mountLocomotion, mechanicalLocomotion;
    public Transform saddle, seat, riderSeatRoot;
    public Transform weaponHolder, projectileWeaponHolder, projectileHandHolder, shieldHolder, miscHolder, backEquipmentHolder;
    public Transform projectileSpawn, projectileNock;

    public static UnitAnimationRigBinding Find(GameObject root) =>
        root != null ? root.GetComponentInChildren<UnitAnimationRigBinding>(true) : null;
}
