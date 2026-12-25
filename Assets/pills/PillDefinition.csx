/// <summary>
/// Everything the framework needs to know about a single pill.
/// A pill replaces what the player looks like and how they move, using the player's own controller.
/// </summary>
public sealed class PillDefinition
{
	/// <summary>Unique id used by the synced state and the spawn menu.</summary>
	public string Id { get; set; }

	/// <summary>Pack the pill is listed under in the spawn menu.</summary>
	public string Pack { get; set; } = "Pills";

	/// <summary>Name shown in the spawn menu.</summary>
	public string Name { get; set; }

	/// <summary>Short description of the pill, shown as the tile tooltip.</summary>
	public string Description { get; set; }

	/// <summary>Material icon name used for the pill's tile.</summary>
	public string Icon { get; set; } = "medication";

	/// <summary>
	/// Prefab used as the pill's puppet body. Takes priority over <see cref="ModelPath"/>.
	/// A prefab can carry a SkinnedModelRenderer with its animation graph and a Dresser with an outfit.
	/// </summary>
	public string PuppetPrefab { get; set; }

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
}
