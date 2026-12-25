/// <summary>Faction others see the player as while this pill is active.</summary>
public enum PillFaction
{
	Player,
	Ally,
	Enemy,
	Citizen,
	Monster,
}

/// <summary>
/// A pill definition resource. One .pill file per pill; any pill pack can add its own .pill
/// files under a "pills" folder and they are picked up automatically.
/// A pill replaces what the player looks like and how they move, using the player's own controller.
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

	/// <summary>
	/// Custom icon texture. Takes priority over the auto-generated thumbnail when set.
	/// </summary>
	public Texture IconTexture { get; set; }

	/// <summary>
	/// Automatically render the pill's preview icon from its puppet prefab (or model) using the
	/// same thumbnail renderer entities and NPCs use. Turn off to keep the material icon.
	/// </summary>
	public bool AutoThumbnail { get; set; } = true;

	/// <summary>
	/// Prefab used as the pill's puppet body. Takes priority over <see cref="ModelPath"/>.
	/// A prefab can carry a SkinnedModelRenderer with its animation graph and a Dresser with an outfit.
	/// </summary>
	public PrefabFile PuppetPrefab { get; set; }

	/// <summary>Model used for the pill's body when no <see cref="PuppetPrefab"/> is set. mount:// paths are supported.</summary>
	public string ModelPath { get; set; }

	/// <summary>Mount that has to be mounted for <see cref="ModelPath"/> to load, such as "gmod". Null if none.</summary>
	public string RequiredMount { get; set; }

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

	/// <summary>Voice line played (for everyone) when this pill is applied.</summary>
	public string MorphVoice { get; set; }

	/// <summary>Voice lines played at random when the player attacks (left click) while morphed.</summary>
	public string[] VoiceLines { get; set; }

	/// <summary>
	/// Clips for mounted Source 1 models that have no built-in anim graph. A graph is built at runtime
	/// blending <see cref="IdleClip"/> into <see cref="MoveClip"/> using the "speed" parameter.
	/// </summary>
	public string IdleClip { get; set; }
	public string MoveClip { get; set; }

	/// <summary>Horizontal speed at which the move clip is fully blended in.</summary>
	public float MoveClipSpeed { get; set; } = 100f;

	/// <summary>Clip played when the pill lunges (jump attack), if any.</summary>
	public string JumpClip { get; set; }

	/// <summary>Forward velocity added by a lunge (jump), in units per second. 0 disables lunging.</summary>
	public float LungeForward { get; set; }

	/// <summary>Upward velocity of a lunge, in units per second.</summary>
	public float LungeUp { get; set; }

	/// <summary>Damage dealt by a bite while airborne after a lunge. 0 disables biting.</summary>
	public float BiteDamage { get; set; }

	/// <summary>Sound played when lunging.</summary>
	public string JumpSound { get; set; }

	/// <summary>Sound played on a successful bite.</summary>
	public string BiteSound { get; set; }

	/// <summary>Third person boom length while morphed. 0 keeps the player's own camera offset.</summary>
	public float CameraDistance { get; set; }

	/// <summary>Third person camera height offset while morphed. 0 keeps the player's own.</summary>
	public float CameraHeight { get; set; }

	/// <summary>
	/// Same idea as <see cref="ScriptedEntity"/>: the preview is just the puppet prefab's thumbnail
	/// (or the model's), so NPCs, entities and pills all get a rendered icon from the same renderer.
	/// </summary>
	public override Bitmap RenderThumbnail( ThumbnailOptions options )
	{
		if ( !AutoThumbnail ) return base.RenderThumbnail( options );

		if ( PuppetPrefab != null )
			return PuppetPrefab.RenderThumbnail( options );

		if ( !string.IsNullOrEmpty( ModelPath ) )
		{
			var model = Model.Load( ModelPath );
			if ( model != null && model.IsValid && !model.IsError )
				return model.RenderThumbnail( options );
		}

		return base.RenderThumbnail( options );
	}
}
