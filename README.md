# Pill packs

Each pill is a `.pill` resource under a `pills/` folder. Add common identity, puppet, controller
overrides, and faction there. Optional pill-specific mechanics belong in a behavior component,
selected by its TypeLibrary name:

```json
{
  "Name": "My Pill",
  "Faction": "Player",
  "ModelPath": "models/example.vmdl",
  "BehaviorClass": "MyPillBehavior"
}
```

`BehaviorClass` names a component type, like TFS2's `WeaponData.EngineClass`; it is not a
central-catalog key or a hardcoded list in `PillPlayer`. Create a regular shared `.csx` script
(not `.server.csx`) in your pack, derive its component from `PillBehavior`, and assign the class
name in your `.pill`. Give behavior classes unique names to avoid collisions with other packs:

```csharp
public sealed class MyPillBehavior : PillBehavior
{
    protected override void OnPillInput( string input )
    {
        if ( input == "attack1" )
            RequestAction( "attack" );
    }

    protected override void OnPillAction( string action )
    {
        if ( Networking.IsHost && action == "attack" )
            PlaySound( "sounds/my_pill.attack.sound" );
    }
}
```

The behavior is created while its pill is active and removed on restore. Override
`OnPillActivated`, `OnPillDeactivated`, `OnPillUpdate`, `OnPillFixedUpdate`, `OnPillInput`,
`OnPillAction`, `OnPillDamaged`, and `OnPillDied` as needed. It can access `Pill`, `Definition`,
`Player`, `PillController`, and `PuppetRenderer`.
Behavior-only values and mechanics stay with that behavior script; adding a new pill mechanic
does not require changing the shared `.pill` schema or `PillPlayer`.

The shared `PlaySound` helper supports both `.sound` events and mounted WAVs, and automatically
follows the player while they play. For HL1 GoldSrc WAVs, add `"hl1"` to the project `Mounts` and
use a path such as `mount://hl1/valve/sound/headcrab/hc_idle1.wav`.
