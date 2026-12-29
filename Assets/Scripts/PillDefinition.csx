/// <summary>Faction others see the player as while this pill is active.</summary>
public enum PillFaction
{
	Player,
	Ally,
	Enemy,
	Citizen,
	Monster,
	/// <summary>Nobody treats you as an enemy; NPCs leave you alone unless directly provoked.</summary>
	Neutral,
}

/// <summary>
/// A pill definition resource. One .pill file per pill; any pill pack can add its own .pill
/// files under a "pills" folder and they are picked up automatically.
/// The pill's body is a prefab authored in the editor (model, movement, behavior components). Everything the
/// engine's player needs is a checkbox here, so the pill is never tied to the engine's player prefab.
/// </summary>
[AssetType( Name = "Pill", Extension = "pill", Category = "Pills" )]
public sealed class PillDefinition : GameResource
{
	/// <summary>Pack the pill is listed under in the spawn menu.</summary>
	public string Pack { get; set; } = "Pills";

	/// <summary>
	/// Faction NPCs treat you as while morphed. With Monster, friendly (Ally) units attack you
	/// and Enemy units ignore you; Player leaves the normal player relationships alone.
	/// </summary>
	public PillFaction Faction { get; set; } = PillFaction.Player;

	/// <summary>Name shown in the spawn menu.</summary>
	public string Name { get; set; }

	/// <summary>Short description of the pill, shown as the tile tooltip.</summary>
	public string Description { get; set; }

	/// <summary>Material icon name used for the tile when no texture or thumbnail is shown.</summary>
	public string Icon { get; set; } = "medication";

	/// <summary>Custom icon texture. Takes priority over the auto-generated thumbnail when set.</summary>
	public Texture IconTexture { get; set; }

	/// <summary>Automatically render the pill's preview icon from its prefab. Turn off to keep the material icon.</summary>
	public bool AutoThumbnail { get; set; } = true;

	/// <summary>
	/// Body prefab of the pill: its model, movement and behavior components. Spawned in place of the player
	/// when the pill is taken. Only the components it needs; engine player parts are added by the checkboxes below.
	/// </summary>
	public PrefabFile Prefab { get; set; }

	/// <summary>Mount that has to be mounted for the prefab's models and sounds to load, such as "hl1". Null if none.</summary>
	public string RequiredMount { get; set; }

	// Player kit. Each checkbox decides whether the engine component is added to the pill's body.

	/// <summary>Adds the engine's Player component (health, damage, death, PlayerData). Off = a non-controlled body such as a box.</summary>
	public bool Controlled { get; set; } = true;

	/// <summary>Adds the PlayerInventory (hotbar and weapon slots).</summary>
	public bool Inventory { get; set; } = true;

	/// <summary>Gives the weapons in <see cref="LoadoutWeapons"/> when the pill is taken.</summary>
	public bool Loadout { get; set; }

	/// <summary>Weapon prefab paths given to the pill, in order (e.g. "weapons/melee/crowbar/weapon_crowbar.prefab").</summary>
	public List<string> LoadoutWeapons { get; set; } = new();

	/// <summary>Adds PlayerStats.</summary>
	public bool PlayerStats { get; set; } = true;

	/// <summary>Adds PlayerFallDamage.</summary>
	public bool FallDamage { get; set; } = true;

	/// <summary>Adds PlayerCarry (carrying props).</summary>
	public bool Carry { get; set; } = true;

	/// <summary>Adds PlayerDamageIndicators (damage HUD).</summary>
	public bool DamageIndicators { get; set; } = true;

	/// <summary>Adds SandboxVoice.</summary>
	public bool Voice { get; set; } = true;

	/// <summary>Adds the world nameplate.</summary>
	public bool Nameplate { get; set; }

	/// <summary>Adds the flashlight.</summary>
	public bool Flashlight { get; set; }

	/// <summary>Adds the engine's walk movement mode (the pill's prefab can provide its own instead).</summary>
	public bool MoveModeWalk { get; set; } = true;

	/// <summary>Adds the engine's swim movement mode.</summary>
	public bool MoveModeSwim { get; set; } = true;

	/// <summary>Adds the engine's ladder movement mode.</summary>
	public bool MoveModeLadder { get; set; } = true;

	/// <summary>Adds the engine's noclip movement mode.</summary>
	public bool MoveModeNoclip { get; set; } = true;

	/// <summary>Adds the engine's sit movement mode.</summary>
	public bool MoveModeSit { get; set; }

	// Stat overrides. Null keeps the base player's value.

	/// <summary>Max health while morphed. The player's health is restored on exit.</summary>
	public float? Health { get; set; }

	public float? WalkSpeed { get; set; }
	public float? RunSpeed { get; set; }
	public float? JumpSpeed { get; set; }
	public float? BodyHeight { get; set; }
	public float? BodyRadius { get; set; }

	/// <summary>When false the duck input is disabled while morphed.</summary>
	public bool CanDuck { get; set; } = true;

	/// <summary>Makes the local player use the third person camera while morphed.</summary>
	public bool ThirdPerson { get; set; } = true;

	/// <summary>Third person boom length while morphed. 0 keeps the player's own camera offset.</summary>
	public float CameraDistance { get; set; }

	/// <summary>Third person camera height offset while morphed. 0 keeps the player's own.</summary>
	public float CameraHeight { get; set; }

	/// <summary>
	/// The preview is the prefab's thumbnail, so pills, NPCs and entities all get a rendered icon from the same renderer.
	/// </summary>
	public override Bitmap RenderThumbnail( ThumbnailOptions options )
	{
		if ( !AutoThumbnail ) return base.RenderThumbnail( options );

		if ( Prefab != null )
		{
			var scene = Prefab.GetScene();
			if ( scene != null )
			{
				// Prefabs that dress the body (clothing, etc.) need the prefab rendered with its wardrobe.
				// Plain model bodies render best from the model itself; skinned preview scenes without a pose
				// can draw mounted GoldSrc models wrong.
				var hasDresser = scene.GetAllComponents<Dresser>().Any();
				if ( !hasDresser )
				{
					var renderer = scene.GetAllComponents<SkinnedModelRenderer>().FirstOrDefault();
					var model = renderer?.Model;
					if ( model != null && model.IsValid && !model.IsError )
						return model.RenderThumbnail( options );
				}
			}

			return Prefab.RenderThumbnail( options );
		}

		return base.RenderThumbnail( options );
	}
}
