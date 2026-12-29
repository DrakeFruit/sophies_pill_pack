/// <summary>
/// Base class for pill-specific runtime behavior authored as a component on the pill's body prefab.
/// PillPlayer finds it on the spawned prefab, attaches it while morphed, and detaches it on restore;
/// packs can add their own derived scripts without changing the core.
/// </summary>
[Category( "Pills" )]
public class PillBehavior : Component
{
	/// <summary>Resource name of the pill this body belongs to. Synced so clients can identify the body without PillPlayer sync.</summary>
	[Sync( SyncFlags.FromHost )]
	public string PillId { get; set; } = "";

	/// <summary>The active pill/player runtime this behavior belongs to.</summary>
	public PillPlayer Pill { get; private set; }

	/// <summary>The definition selected for this behavior.</summary>
	public PillDefinition Definition => Pill.IsValid() ? Pill.ActivePill : null;

	/// <summary>Player controlled by this pill.</summary>
	public Player Player => Pill.IsValid() ? Pill.BodyPlayer : null;

	/// <summary>Player controller used by this pill.</summary>
	public PlayerController PillController => Pill.IsValid() ? Pill.Controller : null;

	/// <summary>Visible puppet renderer, if one has loaded.</summary>
	public SkinnedModelRenderer PuppetRenderer => Pill.IsValid() ? Pill.PuppetRenderer : null;

	/// <summary>True on the player-owning peer.</summary>
	public bool IsOwner => Pill.IsValid() && !Pill.IsProxy;

	internal void AttachTo( PillPlayer owner )
	{
		Pill = owner;
		OnPillActivated();
	}

	internal void DetachFromPill()
	{
		OnPillDeactivated();
		Pill = null;
	}

	internal void UpdatePillBehavior()
	{
		if ( Pill.IsValid() && Pill.IsMorphed )
			OnPillUpdate();
	}

	internal void FixedUpdatePillBehavior()
	{
		if ( Pill.IsValid() && Pill.IsMorphed )
			OnPillFixedUpdate();
	}

	internal void HandlePillAction( string action )
	{
		if ( Pill.IsValid() && Pill.IsMorphed )
			OnPillAction( action );
	}

	internal void HandlePillDamage( PlayerDamageParams damage )
	{
		if ( Pill.IsValid() && Pill.IsMorphed )
			OnPillDamaged( damage );
	}

	internal void HandlePillDeath()
	{
		if ( Pill.IsValid() && Pill.IsMorphed )
			OnPillDied();
	}

	/// <summary>Called on every peer when the selected behavior is attached.</summary>
	protected virtual void OnPillActivated() { }

	/// <summary>Called before this behavior is removed when the pill ends or changes.</summary>
	protected virtual void OnPillDeactivated() { }

	/// <summary>Per-frame behavior hook, called by PillPlayer while this behavior is active.</summary>
	protected virtual void OnPillUpdate() { }

	/// <summary>Fixed-tick behavior hook, called by PillPlayer while this behavior is active.</summary>
	protected virtual void OnPillFixedUpdate() { }

	/// <summary>Host-side hook for damage taken by the morphed player.</summary>
	protected virtual void OnPillDamaged( PlayerDamageParams damage ) { }

	/// <summary>Host-side hook before the player dies and the pill is cleared.</summary>
	protected virtual void OnPillDied() { }

	/// <summary>
	/// Host-side action hook for owner requests. Each behavior defines its own action names and
	/// validates what they do; the core only transports the generic action string.
	/// </summary>
	protected virtual void OnPillAction( string action ) { }

	/// <summary>Ask the host to deliver a behavior-defined action.</summary>
	protected void RequestAction( string action )
	{
		if ( Pill.IsValid() )
			Pill.SubmitBehaviorAction( action );
	}

	/// <summary>
	/// Broadcast a behavior sound from this networked pill body. Playback follows the body until the
	/// sound ends. This only has an effect on the host.
	/// </summary>
	protected void PlaySound( string soundPath )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( soundPath ) || !GameObject.IsValid() ) return;

		BroadcastPillSound( soundPath, GameObject.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void BroadcastPillSound( string soundPath, Vector3 position )
	{
		if ( string.IsNullOrEmpty( soundPath ) || !GameObject.IsValid() ) return;

		SoundHandle handle;
		if ( soundPath.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) )
		{
			// Mounted GoldSrc WAVs are registered as WAV-backed .vsnd resources, e.g.
			// mount://hl1/valve/sound/headcrab/hc_idle1.wav.vsnd.
			var soundFilePath = soundPath.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase )
				? soundPath + ".vsnd"
				: soundPath;
			var soundFile = SoundFile.Load( soundFilePath );
			if ( soundFile is null )
			{
				if ( Networking.IsHost )
					Log.Warning( $"Pill sound file not found: '{soundPath}'." );
				return;
			}

			handle = Sound.PlayFile( soundFile );
			if ( handle.IsValid() )
			{
				handle.Position = position + Vector3.Up * 50f;
				handle.Distance = 500f;
			}
		}
		else
		{
			handle = Sound.Play( soundPath, position + Vector3.Up * 50f );
		}

		if ( !handle.IsValid() ) return;

		handle.Parent = GameObject;
		handle.FollowParent = true;
		handle.LocalTransform = new Transform( Vector3.Up * 50f );
	}
}
