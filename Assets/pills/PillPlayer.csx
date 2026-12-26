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

	public bool IsMorphed
	{
		get { return !string.IsNullOrEmpty( ActivePillId ); }
	}

	public PillDefinition ActivePill
	{
		get { return PillRegistry.Get( ActivePillId ); }
	}

	/// <summary>The visible pill model, if one has loaded.</summary>
	public SkinnedModelRenderer PuppetRenderer => _puppetRenderer;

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
	GameObject _behaviorObject;
	PillBehavior _behavior;
	PillDefinition _activeDef;
	bool _bodyWasEnabled = true;
	GameObject _inventoryHudObject;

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

	/// <summary>Submit an action string to this pill's attached behavior on the host.</summary>
	public void SubmitBehaviorAction( string action )
	{
		if ( string.IsNullOrWhiteSpace( action ) || !IsMorphed )
			return;

		if ( Networking.IsHost )
			DispatchBehaviorAction( action );
		else
			RequestBehaviorAction( action );
	}

	[Rpc.Host]
	public void RequestBehaviorAction( string action )
	{
		if ( Rpc.Caller != Network.Owner || string.IsNullOrWhiteSpace( action ) || !IsMorphed )
			return;

		DispatchBehaviorAction( action );
	}

	void DispatchBehaviorAction( string action )
	{
		if ( _behavior.IsValid() )
			_behavior.HandlePillAction( action );
	}

	/// <summary>Play a behavior-selected sound to all peers. Must be called on the host.</summary>
	public void PlayBehaviorSound( string soundPath )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( soundPath ) )
			return;

		BroadcastBehaviorSound( soundPath, GetCurrentWorldPosition() );
	}

	Vector3 GetCurrentWorldPosition()
	{
		if ( Controller.IsValid() && Controller.Body.IsValid() )
			return Controller.Body.WorldPosition;

		if ( Player.IsValid() )
			return Player.WorldPosition;

		return GameObject.WorldPosition;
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
	void BroadcastBehaviorSound( string soundPath, Vector3 position )
	{
		if ( string.IsNullOrEmpty( soundPath ) ) return;

		Sound.Play( soundPath, position + Vector3.Up * 50f );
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

		AttachBehavior( def );
		HideNonPuppetRenderers();
	}

	void AttachBehavior( PillDefinition def )
	{
		if ( string.IsNullOrWhiteSpace( def.BehaviorClass ) )
			return;

		var type = TypeLibrary.GetType( def.BehaviorClass );
		if ( type == null )
		{
			Log.Warning( $"Pill '{def.ResourceName}': behavior class '{def.BehaviorClass}' was not found." );
			return;
		}

		var behaviorObject = new GameObject( GameObject, true, "PillBehavior" );
		PillBehavior behavior = null;
		try
		{
			// TypeDescription.TargetType is not exposed by the .csx runtime. Create through the
			// component collection and validate by casting to our behavior base instead.
			behavior = behaviorObject.Components.Create( type ) as PillBehavior;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Pill '{def.ResourceName}': couldn't create behavior '{def.BehaviorClass}': {e.Message}" );
			behaviorObject.Destroy();
			return;
		}

		if ( behavior == null )
		{
			Log.Warning( $"Pill '{def.ResourceName}': behavior '{def.BehaviorClass}' must derive from PillBehavior." );
			behaviorObject.Destroy();
			return;
		}

		_behaviorObject = behaviorObject;
		_behavior = behavior;
		behavior.AttachTo( this );
	}

	void ClearBehavior()
	{
		if ( _behavior.IsValid() )
			_behavior.DetachFromPill();

		if ( _behaviorObject.IsValid() )
			_behaviorObject.Destroy();

		_behavior = null;
		_behaviorObject = null;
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

		// Include disabled components so an already-morphed player can recover from earlier builds
		// that disabled PlayerInventory wholesale.
		_inventory = Player.GetComponent<PlayerInventory>( true );
		_hiddenWeapon = null;
		_bodyWasEnabled = Player.Body.IsValid() && Player.Body.Enabled;
	}

	/// <summary>
	/// Keep the inventory component enabled so Sandbox systems can still query it (for example,
	/// ToolsTab calls Player.GetWeapon<Toolgun>()). The active weapon itself is disabled, while
	/// PillSystem cancels pickup, switch, and drop events. This preserves the inventory data intact.
	/// </summary>
	void HideInventory()
	{
		if ( !_inventory.IsValid() ) return;

		// Keep it queryable by Sandbox systems; weapon switching/pickup/drop are blocked by PillSystem.
		_inventory.Enabled = true;

		var active = _inventory.ActiveWeapon;
		if ( active.IsValid() )
		{
			_hiddenWeapon = active;
			if ( active.GameObject.IsValid() && active.GameObject.Enabled )
				active.GameObject.Enabled = false;

			// Holster rather than disabling PlayerInventory: its Pump would otherwise keep
			// calling the hidden weapon's control method and produce dry-fire/attack sounds.
			if ( Networking.IsHost )
				_inventory.ForceHolster();
		}
	}

	void ShowInventory()
	{
		if ( _inventory.IsValid() )
			_inventory.Enabled = true;

		// During a pill-to-pill change, retain the saved weapon and keep hands empty.
		if ( IsMorphed || !_hiddenWeapon.IsValid() )
			return;

		if ( _hiddenWeapon.GameObject.IsValid() )
			_hiddenWeapon.GameObject.Enabled = true;

		if ( Networking.IsHost && _inventory.IsValid() )
		{
			_inventory.SwitchWeapon( _hiddenWeapon );
		}

		_hiddenWeapon = null;
	}

	void ClearPresentation()
	{
		ClearBehavior();

		if ( _puppet.IsValid() )
			_puppet.Destroy();

		_puppet = null;
		_puppetRenderer = null;
		_activeDef = null;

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
		ClearBehavior();

		if ( _puppet.IsValid() )
			_puppet.Destroy();

		if ( _clipGraph != null )
		{
			_clipGraph.Dispose();
			_clipGraph = null;
		}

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

			var builder = Graph.Builder;
			if ( skeleton != null ) builder.WithSkeleton( skeleton );

			var speed = builder.FloatParameter( "speed", 0f, 1f );
			var idleNode = builder.Clip( idle, new GraphBuilder.ClipSettings { Looping = true } );
			var moveNode = builder.Clip( move, new GraphBuilder.ClipSettings { Looping = true } );
			var pose = builder.Blend( idleNode, moveNode, speed );

			_clipGraph = builder.Create( pose, "pill_" + def.ResourceName );
			renderer.Animation.Graph = _clipGraph;
			renderer.UseAnimGraph = true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Pill '{def.ResourceName}': could not build animation graph: {e.Message}" );
		}
	}

	/// <summary>Replace the generic locomotion graph with a behavior-owned animation graph.</summary>
	public void SetPuppetAnimationGraph( Graph graph )
	{
		if ( _clipGraph != null )
		{
			_clipGraph.Dispose();
			_clipGraph = null;
		}

		if ( graph == null || !_puppetRenderer.IsValid() )
			return;

		_puppetRenderer.Animation.Graph = graph;
		_puppetRenderer.UseAnimGraph = true;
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

		if ( _behavior.IsValid() )
		{
			if ( !IsProxy )
			{
				if ( Input.Pressed( "jump" ) )
					_behavior.HandlePillInput( "jump" );

				if ( Input.Pressed( "attack1" ) )
					_behavior.HandlePillInput( "attack1" );
			}

			_behavior.UpdatePillBehavior();
		}

		if ( _clipGraph == null || !_puppetRenderer.IsValid() ) return;

		var def = _activeDef;
		if ( def == null ) return;

		var horizontal = Controller.Velocity.WithZ( 0f ).Length;
		var speed = Math.Clamp( horizontal / MathF.Max( 1f, def.MoveClipSpeed ), 0f, 1f );
		var parameters = _puppetRenderer.Animation.Parameters;
		parameters.TrySet( "speed", speed );
	}

	protected override void OnFixedUpdate()
	{
		if ( _behavior.IsValid() )
			_behavior.FixedUpdatePillBehavior();
	}
}
