/// <summary>
/// Base class for optional, pill-specific runtime behavior. Set PillDefinition.BehaviorClass to
/// the TypeLibrary name of a derived component. The pill system attaches it while morphed and
/// removes it on restore; packs can add their own derived scripts without changing the core.
/// </summary>
[Category( "Pills" )]
public class PillBehavior : Component
{
	/// <summary>The active pill/player runtime this behavior belongs to.</summary>
	public PillPlayer Pill { get; private set; }

	/// <summary>The definition selected for this behavior.</summary>
	public PillDefinition Definition => Pill.IsValid() ? Pill.ActivePill : null;

	/// <summary>Player controlled by this pill.</summary>
	public Player Player => Pill.IsValid() ? Pill.Player : null;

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

	internal void HandlePillInput( string input )
	{
		if ( Pill.IsValid() && Pill.IsMorphed )
			OnPillInput( input );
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

	/// <summary>Owner input hook. Input names are sampled by PillPlayer and dispatched here.</summary>
	protected virtual void OnPillInput( string input ) { }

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
	/// Broadcast a behavior sound from the pill player. Playback follows the player until the sound ends.
	/// This only has an effect on the host.
	/// </summary>
	protected void PlaySound( string soundPath )
	{
		if ( Pill.IsValid() )
			Pill.PlayBehaviorSound( soundPath );
	}
}
