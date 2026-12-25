using System.Threading.Tasks;
using Sandbox.Animation;

/// <summary>
/// Lives on every player. Owns the synced pill state and applies it on every peer:
/// the host validates apply/restore requests, strips weapons and handles health;
/// every peer hides the normal body and shows the pill's puppet, and applies stat overrides.
/// </summary>
[Title( "Pill Player" )]
[Category( "Pills" )]
public sealed class PillPlayer : Component
{
	[RequireComponent] public Player Player { get; set; }
	[RequireComponent] public PlayerController Controller { get; set; }

	/// <summary>
	/// The pill this player is currently morphed into. Empty means normal player.
	/// Written by the host only and replicated to every peer.
	/// </summary>
	[Sync( SyncFlags.FromHost )]
	public string ActivePillId { get; set; } = "";

	/// <summary>Host: true while a jump-attack lunge is playing / in flight.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool IsLeaping { get; set; }

	public bool IsMorphed
	{
		get { return !string.IsNullOrEmpty( ActivePillId ); }
	}

	public PillDefinition ActivePill
	{
		get { return PillRegistry.Get( ActivePillId ); }
	}

	// Host-only saved player state, restored when the pill ends.
	float _savedHealth = 100f;
	float _savedMaxHealth = 100f;
	bool _hasSavedHealth;

	// Local presentation state, rebuilt whenever ActivePillId changes.
	bool _baseSaved;
	bool _presenting;
	string _presentedPillId;
	SkinnedModelRenderer _originalRenderer;
	readonly List<ModelRenderer> _hiddenRenderers = new();
	PlayerInventory _inventory;
	BaseCombatWeapon _hiddenWeapon;
	TimeSince _lastHidePass;
	float _baseWalkSpeed, _baseRunSpeed, _baseJumpSpeed, _baseBodyHeight, _baseBodyRadius;
	Vector3 _baseCameraOffset;
	bool _baseThirdPerson;
	string _baseDuckButton = "";
	GameObject _puppet;
	SkinnedModelRenderer _puppetRenderer;
	Graph _clipGraph;
	PillDefinition _activeDef;
	TimeSince _lastVoiceClick;
	bool _bodyWasEnabled = true;
	GameObject _inventoryHudObject;

	// Jump-attack lunge / bite state.
	bool _canBite;
	bool _lungeAirborne;
	bool _lungeLeftGround;
	TimeSince _leapStart;
	float _leapClipDuration = 1f;
	bool _leapResetPending;
	bool _wasLeapingForAnim;

	protected override void OnStart()
	{
		ApplyPresentation();
	}

	// ---------------------------------------------------------------------
	// Requests (any peer -> host)
	// ---------------------------------------------------------------------

	/// <summary>Ask the host to morph this player into the given pill.</summary>
	[Rpc.Host]
	public void RequestApply( string pillId )
	{
		if ( Rpc.Caller != Network.Owner ) return;
		ApplyPillHost( PillRegistry.Get( pillId ) );
	}

	/// <summary>Ask the host to end the current pill.</summary>
	[Rpc.Host]
	public void RequestRestore()
	{
		if ( Rpc.Caller != Network.Owner ) return;
		RestoreHost();
	}

	/// <summary>Owner asks the host to start a lunge (jump attack).</summary>
	[Rpc.Host]
	public void RequestLunge()
	{
		if ( Rpc.Caller != Network.Owner ) return;

		var def = ActivePill;
		if ( def == null || def.LungeForward <= 0f ) return;
		if ( IsLeaping || _canBite ) return;

		IsLeaping = true;
		_canBite = true;
		_leapStart = 0f;

		if ( !string.IsNullOrEmpty( def.JumpSound ) )
			BroadcastVoice( def.JumpSound );
	}

	/// <summary>Owner tells the host the lunge has landed.</summary>
	[Rpc.Host]
	public void RequestLanded()
	{
		if ( Rpc.Caller != Network.Owner ) return;

		_canBite = false;
		IsLeaping = false;
	}

	/// <summary>Left click while morphed: play one of the pill's voice lines.</summary>
	[Rpc.Host]
	public void RequestAttack()
	{
		if ( Rpc.Caller != Network.Owner ) return;

		if ( _lastVoiceClick < 0.4f ) return;

		var def = ActivePill;
		if ( def == null || def.VoiceLines == null || def.VoiceLines.Length == 0 ) return;

		_lastVoiceClick = 0f;

		var index = Random.Shared.Next( 0, def.VoiceLines.Length );
		BroadcastVoice( def.VoiceLines[index] );
	}

	// ---------------------------------------------------------------------
	// Host logic
	// ---------------------------------------------------------------------

	void ApplyPillHost( PillDefinition def )
	{
		if ( !Networking.IsHost || !Player.IsValid() ) return;

		if ( def == null )
		{
			RestoreHost();
			return;
		}

		if ( Player.Health <= 0f ) return;

		if ( !_hasSavedHealth )
		{
			_savedHealth = Player.Health;
			_savedMaxHealth = Player.MaxHealth;
			_hasSavedHealth = true;
		}

		ActivePillId = def.ResourceName;

		if ( def.Health.HasValue )
		{
			Player.MaxHealth = def.Health.Value;
			Player.Health = def.Health.Value;
		}

		if ( !string.IsNullOrEmpty( def.MorphVoice ) )
			BroadcastVoice( def.MorphVoice );
	}

	void RestoreHost()
	{
		if ( !Networking.IsHost ) return;

		ActivePillId = "";

		if ( _hasSavedHealth )
		{
			if ( Player.IsValid() )
			{
				Player.MaxHealth = _savedMaxHealth;
				Player.Health = MathF.Min( _savedHealth, _savedMaxHealth );
			}
			_hasSavedHealth = false;
		}
	}

	/// <summary>Called by <see cref="PillSystem"/> on the host when the player dies.</summary>
	internal void OnPlayerDiedHost()
	{
		if ( !Networking.IsHost ) return;

		ActivePillId = "";
		_hasSavedHealth = false;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void BroadcastVoice( string soundPath )
	{
		if ( string.IsNullOrEmpty( soundPath ) ) return;

		Sound.Play( soundPath, GameObject.WorldPosition + Vector3.Up * 50f );
	}

	// ---------------------------------------------------------------------
	// Presentation (every peer)
	// ---------------------------------------------------------------------

	void ApplyPresentation()
	{
		var wanted = ActivePillId;
		if ( wanted == null ) wanted = "";

		if ( _presenting && _presentedPillId == wanted ) return;

		ClearPresentation();

		_presentedPillId = wanted;
		_presenting = true;

		var def = PillRegistry.Get( wanted );
		_activeDef = def;
		if ( def == null ) return;

		SaveBaseState();

		Controller.WalkSpeed = _baseWalkSpeed;
		if ( def.WalkSpeed.HasValue ) Controller.WalkSpeed = def.WalkSpeed.Value;

		Controller.RunSpeed = _baseRunSpeed;
		if ( def.RunSpeed.HasValue ) Controller.RunSpeed = def.RunSpeed.Value;

		Controller.JumpSpeed = _baseJumpSpeed;
		if ( def.JumpSpeed.HasValue ) Controller.JumpSpeed = def.JumpSpeed.Value;

		Controller.BodyHeight = _baseBodyHeight;
		if ( def.BodyHeight.HasValue ) Controller.BodyHeight = def.BodyHeight.Value;

		Controller.BodyRadius = _baseBodyRadius;
		if ( def.BodyRadius.HasValue ) Controller.BodyRadius = def.BodyRadius.Value;

		Controller.DuckButton = def.CanDuck ? _baseDuckButton : "";

		if ( !IsProxy )
		{
			Controller.ThirdPerson = def.ThirdPerson;

			if ( def.CameraDistance > 0f || def.CameraHeight != 0f )
			{
				var camDist = def.CameraDistance > 0f ? def.CameraDistance : _baseCameraOffset.x;
				var camHeight = def.CameraHeight != 0f ? def.CameraHeight : _baseCameraOffset.z;
				Controller.CameraOffset = new Vector3( camDist, _baseCameraOffset.y, camHeight );
			}
		}

		HideInventory();

		// While morphed the weapon HUD has no business showing: switch the inventory HUD panel off.
		// The player's control code finds it with Scene.Get<Inventory>(), so with it disabled the
		// slot keys and mouse wheel can't open or step the inventory menu either.
		if ( !IsProxy )
		{
			var inventoryHud = Scene.Get<Sandbox.Inventory>();
			if ( inventoryHud.IsValid() )
			{
				_inventoryHudObject = inventoryHud.GameObject;
				_inventoryHudObject.Enabled = false;
			}
		}

		// Switching off the whole Body object hides the normal body, its clothing and bones together
		// with anything attached to those bones - weapon world models, their muzzle glow particles
		// and lights - which component-level hiding missed.
		if ( Player.Body.IsValid() )
			Player.Body.Enabled = false;

		if ( def.PuppetPrefab != null )
			BuildPrefabPuppet( def );
		else
			BuildModelPuppet( def );

		HideNonPuppetRenderers();
	}

	void SaveBaseState()
	{
		if ( _baseSaved ) return;
		_baseSaved = true;

		_baseWalkSpeed = Controller.WalkSpeed;
		_baseRunSpeed = Controller.RunSpeed;
		_baseJumpSpeed = Controller.JumpSpeed;
		_baseBodyHeight = Controller.BodyHeight;
		_baseBodyRadius = Controller.BodyRadius;
		_baseCameraOffset = Controller.CameraOffset;
		_baseThirdPerson = Controller.ThirdPerson;
		_baseDuckButton = Controller.DuckButton;
		_originalRenderer = Controller.Renderer;

		_inventory = Player.GetComponent<PlayerInventory>();
		_hiddenWeapon = null;
		_bodyWasEnabled = Player.Body.IsValid() && Player.Body.Enabled;
	}

	/// <summary>
	/// The pill can't hold weapons: switch the player's inventory component off (so weapons stop
	/// firing and accepting input) and hide the currently held weapon. Re-enabling it on exit gives
	/// back the exact same hotbar, ammo and active weapon.
	/// </summary>
	void HideInventory()
	{
		if ( !_inventory.IsValid() ) return;

		var active = _inventory.ActiveWeapon;
		if ( active.IsValid() )
		{
			_hiddenWeapon = active;
			if ( active.GameObject.IsValid() && active.GameObject.Enabled )
				active.GameObject.Enabled = false;
		}

		_inventory.Enabled = false;
	}

	void ShowInventory()
	{
		if ( _inventory.IsValid() )
			_inventory.Enabled = true;

		if ( _hiddenWeapon.IsValid() && _hiddenWeapon.GameObject.IsValid() )
			_hiddenWeapon.GameObject.Enabled = true;

		_hiddenWeapon = null;
	}

	void ClearPresentation()
	{
		if ( _puppet.IsValid() )
			_puppet.Destroy();

		_puppet = null;
		_puppetRenderer = null;
		_activeDef = null;
		_canBite = false;
		_lungeAirborne = false;
		_lungeLeftGround = false;
		_leapResetPending = false;
		_wasLeapingForAnim = false;
		if ( Networking.IsHost ) IsLeaping = false;

		if ( _clipGraph != null )
		{
			_clipGraph.Dispose();
			_clipGraph = null;
		}

		if ( !_baseSaved ) return;

		Controller.Renderer = _originalRenderer;
		Controller.WalkSpeed = _baseWalkSpeed;
		Controller.RunSpeed = _baseRunSpeed;
		Controller.JumpSpeed = _baseJumpSpeed;
		Controller.BodyHeight = _baseBodyHeight;
		Controller.BodyRadius = _baseBodyRadius;
		Controller.DuckButton = _baseDuckButton;

		if ( !IsProxy )
		{
			Controller.ThirdPerson = _baseThirdPerson;
			Controller.CameraOffset = _baseCameraOffset;
		}

		if ( Player.Body.IsValid() && _bodyWasEnabled )
			Player.Body.Enabled = true;

		ShowHiddenRenderers();
		ShowInventory();

		if ( _inventoryHudObject.IsValid() )
			_inventoryHudObject.Enabled = true;
		_inventoryHudObject = null;
	}

	protected override void OnDestroy()
	{
		// Never leave the local weapon HUD switched off if this component goes away mid-pill.
		if ( _inventoryHudObject.IsValid() )
			_inventoryHudObject.Enabled = true;
		_inventoryHudObject = null;
	}

	/// <summary>
	/// Hides every renderer under the player that isn't part of the puppet. That covers the normal
	/// body and its clothing, but also things the engine attaches to the body's bones - such as the
	/// active weapon's world model (w_usp under hold_R), which would otherwise float where the old
	/// body's hand used to be.
	/// </summary>
	void HideNonPuppetRenderers()
	{
		if ( !GameObject.IsValid() ) return;

		foreach ( var renderer in GameObject.GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( renderer == null || !renderer.IsValid() ) continue;
			// IsAncestor(x) is true when x is this object or one of its ancestors.
			if ( _puppet.IsValid() && renderer.GameObject.IsAncestor( _puppet ) ) continue;
			if ( !renderer.Enabled ) continue;

			renderer.Enabled = false;
			_hiddenRenderers.Add( renderer );
		}
	}

	void ShowHiddenRenderers()
	{
		foreach ( var renderer in _hiddenRenderers )
		{
			if ( renderer.IsValid() ) renderer.Enabled = true;
		}

		_hiddenRenderers.Clear();
	}

	async Task BuildModelPuppet( PillDefinition def )
	{
		var go = new GameObject( GameObject, true, "PillPuppet" );
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		_puppet = go;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = true;
		_puppetRenderer = renderer;

		if ( !string.IsNullOrEmpty( def.RequiredMount ) )
			await Sandbox.Mounting.Directory.Mount( def.RequiredMount );

		if ( _puppet != go || !go.IsValid() ) return;

		var model = await Model.LoadAsync( def.ModelPath );

		if ( _puppet != go || !go.IsValid() ) return;

		if ( model == null || model.IsError || !model.IsValid )
		{
			Log.Warning( $"Pill '{def.ResourceName}': could not load model '{def.ModelPath}'." );
			go.Destroy();
			_puppet = null;
			_puppetRenderer = null;
			return;
		}

		renderer.Model = model;

		if ( !string.IsNullOrEmpty( def.IdleClip ) && !string.IsNullOrEmpty( def.MoveClip ) )
			BuildClipGraph( renderer, def );

		// Let the player controller animate and rotate the puppet as if it were the body.
		Controller.Renderer = renderer;
		renderer.WorldRotation = Rotation.FromYaw( Controller.EyeAngles.yaw );
	}

	void BuildPrefabPuppet( PillDefinition def )
	{
		var prefab = def.PuppetPrefab;
		if ( prefab == null || !prefab.IsValid )
		{
			Log.Warning( $"Pill '{def.ResourceName}': puppet prefab is not set or failed to load." );
			return;
		}

		var scene = prefab.GetScene();
		if ( scene == null )
		{
			Log.Warning( $"Pill '{def.ResourceName}': puppet prefab has no scene." );
			return;
		}

		var clone = scene.Clone( new CloneConfig { Parent = GameObject, Name = "PillPuppet", StartEnabled = true } );
		if ( clone == null )
		{
			Log.Warning( $"Pill '{def.ResourceName}': could not clone puppet prefab '{prefab.ResourcePath}'." );
			return;
		}

		clone.LocalPosition = Vector3.Zero;
		clone.LocalRotation = Rotation.Identity;

		// A puppet prefab can be a wrapper object with the model as a child (how the editor
		// creates prefabs from a model), so look through the whole clone for its renderer.
		var renderer = clone.GetComponentInChildren<SkinnedModelRenderer>( true );
		if ( renderer == null )
		{
			Log.Warning( $"Pill '{def.ResourceName}': puppet prefab has no SkinnedModelRenderer." );
			clone.Destroy();
			return;
		}

		// Puppets are cosmetic: switch off any physics the prefab brought along (ragdoll bones,
		// rigidbodies, colliders) so the model never simulates or falls away on its own.
		foreach ( var component in clone.GetComponentsInChildren<Component>( true ) )
		{
			if ( component is ModelPhysics || component is Rigidbody || component is Collider )
				component.Enabled = false;
		}

		_puppet = clone;
		_puppetRenderer = renderer;

		// Dresser skips proxies on awake, so apply the outfit explicitly on every peer.
		var dresser = clone.GetComponentInChildren<Dresser>( true );
		if ( dresser != null )
			dresser.Apply();

		// Mounted Source 1 models have no built-in anim graph; build one from their clips.
		if ( !string.IsNullOrEmpty( def.IdleClip ) && !string.IsNullOrEmpty( def.MoveClip ) )
			BuildClipGraph( renderer, def );

		Controller.Renderer = renderer;
		renderer.WorldRotation = Rotation.FromYaw( Controller.EyeAngles.yaw );
	}

	void BuildClipGraph( SkinnedModelRenderer renderer, PillDefinition def )
	{
		try
		{
			var basePath = renderer.Model.ResourcePath;

			var skeleton = Skeleton.Load( basePath + "/skeleton.skel" );
			var idle = Clip.Load( basePath + "/" + def.IdleClip.ToLowerInvariant() + ".anim" );
			var move = Clip.Load( basePath + "/" + def.MoveClip.ToLowerInvariant() + ".anim" );

			if ( idle == null || move == null )
			{
				Log.Warning( $"Pill '{def.ResourceName}': could not load clips '{def.IdleClip}' / '{def.MoveClip}' from '{basePath}'." );
				return;
			}

			Clip jump = null;
			if ( !string.IsNullOrEmpty( def.JumpClip ) )
				jump = Clip.Load( basePath + "/" + def.JumpClip.ToLowerInvariant() + ".anim" );

			var builder = Graph.Builder;
			if ( skeleton != null ) builder.WithSkeleton( skeleton );

			// All control parameters must be declared before any graph nodes are added.
			var speed = builder.FloatParameter( "speed", 0f, 1f );

			GraphBuilder.Node leap = null;
			GraphBuilder.Node leapReset = null;
			if ( jump != null )
			{
				_leapClipDuration = jump.Duration > 0f ? jump.Duration : 1f;
				leap = builder.FloatParameter( "leap", 0f, 1f );
				leapReset = builder.BoolParameter( "leap_reset" );
			}

			var idleNode = builder.Clip( idle, new GraphBuilder.ClipSettings { Looping = true } );
			var moveNode = builder.Clip( move, new GraphBuilder.ClipSettings { Looping = true } );
			var pose = builder.Blend( idleNode, moveNode, speed );

			// Optional one-shot leap (jump attack) layer, restarted with the "leap_reset" pulse.
			if ( jump != null )
			{
				var jumpNode = builder.Clip( jump, new GraphBuilder.ClipSettings { Looping = false, ResetTime = leapReset } );
				pose = builder.Blend( pose, jumpNode, leap );
			}

			_clipGraph = builder.Create( pose, "pill_" + def.ResourceName );
			renderer.Animation.Graph = _clipGraph;
			renderer.UseAnimGraph = true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Pill '{def.ResourceName}': could not build animation graph: {e.Message}" );
		}
	}

	protected override void OnUpdate()
	{
		var current = ActivePillId;
		if ( current == null ) current = "";

		if ( current != _presentedPillId )
			ApplyPresentation();

		if ( _activeDef != null )
		{
			HideInventory();

			// Safety net: pick up renderers attached after the morph (e.g. a weapon world model
			// parented to a body bone) without scanning every frame.
			if ( _lastHidePass > 0.25f )
			{
				_lastHidePass = 0f;
				HideNonPuppetRenderers();
			}
		}

		if ( !IsProxy && _activeDef != null )
		{
			if ( _activeDef.LungeForward > 0f && Input.Pressed( "jump" ) && Controller.IsOnGround && !IsLeaping && !_lungeAirborne )
				DoLunge( _activeDef );

			if ( _lungeAirborne )
			{
				if ( !Controller.IsOnGround )
				{
					_lungeLeftGround = true;
				}
				else if ( _lungeLeftGround )
				{
					_lungeAirborne = false;
					_lungeLeftGround = false;
					RequestLanded();
				}
			}
		}

		if ( !IsProxy && Input.Pressed( "attack1" ) )
			RequestAttack();

		if ( _clipGraph == null || !_puppetRenderer.IsValid() ) return;

		var def = _activeDef;
		if ( def == null ) return;

		var horizontal = Controller.Velocity.WithZ( 0f ).Length;
		var speed = Math.Clamp( horizontal / MathF.Max( 1f, def.MoveClipSpeed ), 0f, 1f );
		var parameters = _puppetRenderer.Animation.Parameters;
		parameters.TrySet( "speed", speed );

		if ( !string.IsNullOrEmpty( def.JumpClip ) )
		{
			if ( IsLeaping != _wasLeapingForAnim )
			{
				_wasLeapingForAnim = IsLeaping;
				if ( IsLeaping )
				{
					parameters.TrySet( "leap_reset", true );
					_leapResetPending = true;
				}
			}
			else if ( _leapResetPending )
			{
				_leapResetPending = false;
				parameters.TrySet( "leap_reset", false );
			}

			parameters.TrySet( "leap", IsLeaping ? 1f : 0f );
		}
	}

	void DoLunge( PillDefinition def )
	{
		var forward = Rotation.FromYaw( Controller.EyeAngles.yaw ).Forward;
		var velocity = forward * def.LungeForward + Vector3.Up * def.LungeUp;

		// Use the controller's own launch so it stops grounding/braking us for the takeoff.
		// Setting Body.Velocity directly let ground friction kill the hop within a tick.
		Controller.Jump( velocity );

		_lungeAirborne = true;
		_lungeLeftGround = false;
		RequestLunge();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !_canBite && !IsLeaping ) return;

		var def = ActivePill;
		if ( def == null )
		{
			_canBite = false;
			IsLeaping = false;
			return;
		}

		// The leap clip ending (or a lunge that somehow never lands) ends the flight state.
		if ( IsLeaping && _leapStart > MathF.Max( 0.2f, _leapClipDuration ) )
			IsLeaping = false;

		if ( _leapStart > 2.5f )
		{
			_canBite = false;
			IsLeaping = false;
		}

		if ( !_canBite ) return;
		TryBite( def );
	}

	void TryBite( PillDefinition def )
	{
		if ( def.BiteDamage <= 0f ) return;

		var eyePos = Player.WorldPosition + Vector3.Up * MathF.Max( 8f, Controller.BodyHeight * 0.6f );
		var direction = Controller.EyeAngles.ToRotation().Forward;
		var to = eyePos + direction * 5f + Vector3.Down * 5f;

		var trace = Scene.Trace.Box( new Vector3( 8f, 8f, 8f ), eyePos, to )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();

		if ( !trace.Hit || trace.GameObject == null ) return;

		var damageable = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( damageable == null ) return;

		_canBite = false;

		if ( !string.IsNullOrEmpty( def.BiteSound ) )
			BroadcastVoice( def.BiteSound );

		var info = new DamageInfo( def.BiteDamage, GameObject, GameObject );
		info.Position = trace.HitPosition;
		info.Origin = eyePos;
		info.Tags.Add( "melee" );
		damageable.OnDamage( info );
	}
}
