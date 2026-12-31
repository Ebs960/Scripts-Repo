# Unit animation setup

Campaign units, formation members, and tactical figures use the same animation driver. Equipment defines the attack style. A rig binding describes which Animators and attachment transforms can play or display that style. Existing saves continue to store equipment and unit state. The driver reconstructs controller overrides in memory.

## Profiles and controllers

The registry at `Resources/UnitAnimationRegistry.asset` uses the existing Settler Unit controller as the infantry master. Its slot asset references the controller's existing clips. The initial club, bow, and firearm profiles use the existing club attack, Bow Shot, and Firing Rifle motions. Known humanoid prefabs using the Settler, Archer, or Musketeer controller can use these profiles automatically. Other or ambiguous rigs keep their prefab controller until explicitly bound. The horse controller and its slot profile are available for a binding marked Horse.

Set `Animation Family` on equipment that needs an explicit family. Projectile weapons without a family use their projectile category. Grip comes from the existing two-handed field. The registry matches family, physical rig, species, grip, and shield use. An equipment override takes precedence when its rig and species match. Equal matches follow registry order. A missing profile or controller family keeps the original prefab controller. Empty profile clips leave their master slots intact. Animator parameters are checked before writes. Legacy ranged controllers fall back to their existing Attack trigger when they lack RangedAttack.

Use `IsWalking`, `IsIdle`, and `IsFortified` as bools and `Attack`, `RangedAttack`, `Hit`, `Death`, and `Rout` as triggers. A controller can omit states it cannot play. Add Reload, Charge, or Victory triggers and transitions when the corresponding clips are available. For each master family, the slot asset must name the *original clips* already assigned to its states. Different actions that need independent overrides need distinct original clip assets.

## Armor model variants

Body armor remains equipment for its gameplay stats, but its appearance is a complete unit-model replacement. On each body `EquipmentData` asset, add an `Armor Model Visual Override` for every supported pair of unit data and civilization data. Both references must match exactly; an unmatched pair keeps the unit's normal civilization-specific model. Combat units and workers use this same lookup.

Each override must reference a visual-only prefab: include its `UnitAnimationRigBinding`, renderers, animators, and attachment transforms, but no `BaseUnit` or gameplay state. The runtime keeps the original unit root and replaces only its visible model, then rebinds animation and equipment attachments to the replacement rig. Use the same visual-only prefab for campaign units, formation figures, and tactical battle figures. Armor models are not attached as props.

## Riders and composite rigs

Add a Unit Animation Rig Binding to the visual root when possible. Assign the rider or lead humanoid, independent mount Animator, crew Animators, and mechanical Animator. Set the physical rig type and mount species. Use a saddle or seat already under the mount or vehicle hierarchy. Assign Rider Seat Root only when the character's visual root should follow that anchor.

Mounted riders, camel and elephant rigs, chariots, and siege crews still need their compatible master controllers, slot assets, clips, and prefab bindings. In particular, author seated idle and locomotion clips and the rider attacks appropriate to each mount and weapon. Assign mount and mechanical locomotion profiles separately so rider equipment changes do not select animal or vehicle motions. Generic models need animation clips that target their specific imported hierarchy. Keep their authored controller until a compatible family is available.

## Horses and chariots

Horse motions come from two files in `Animations/Horses and Chariots`: one for the bare horse (`Horse_001`, used by the war horse and wild horses) and one for the working horse skeleton (used by chariot teams). Both contain Idle, Walk, Trot, Canter, Gallop, Rear, Hit, Death and Graze and are played by `War Horse.controller` and `Chariot Horse.controller`. `HorseGait` picks the gait and its pace from the real speed of the unit.

A chariot prefab uses rig Chariot: the archer is the lead figure, the driver is the crew and keeps his own controller, the first horse is the mount and the second is in Team. `ChariotRig` turns the wheels, lays the yoke on the horses and draws the reins.

## Attachments and release

Assign weapon, projectile weapon, shield, miscellaneous, and back holders in the binding. Set Projectile Spawn and Projectile Nock where the rig supplies them. Weapon prefab spawn and nock points remain supported for existing content. Use profile pose offsets for foot and mounted grips. Assign back equipment on the weapon or the matching family profile and supply the quiver, javelin bundle, or other prefab for that family. The initial profiles leave these models unassigned.

For an event-driven ranged clip, place `Anim_ReleaseProjectile` on the lead attack clip at the release frame. Existing load, nock, and clear event names remain available. Formation extras and tactical figures never release campaign projectiles. Set Projectile Release Seconds for clips without a release event and for culled or unavailable Animators. The supplied bow and firearm timings are fallback defaults and can be adjusted to match authored release frames.

## Animals

Each animal in `Units/Animals/Rigged` is one FBX with its own skeleton and all of its clips (Idle, Walk, Trot, Run, Attack, Hit, Death, Eat; the wild horse uses the horse clips). Its controller is `Animations/Controllers/Animal <name>.controller`. `HorseGait` on the prefab picks the gait from the real speed: `gaitSpeeds` holds the speed of each gait in back heights per second, `freeAnimal` lets it eat now and then, `walksByItself` is for animals no unit script moves (the packed herd).

## Trees

`Vegetation/ProceduralTreeMeshes.cs` grows the campaign trees. `codeMadeTrees` on the Campaign Vegetation Database switches back to the authored models. `CampaignVegetationRenderer.FellForest(planet, tile)` shows a forest being cut down, `SetForestGrowth(planet, tile, 0..1)` shows a young one. When a wood resource is removed or added during play the trees fall or sprout by themselves.
