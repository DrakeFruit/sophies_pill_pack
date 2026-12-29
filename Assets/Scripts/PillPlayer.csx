using Sandbox.Movement;

/// <summary>
/// Owns one connection's pill state. Lives on the connection's PlayerData object, not on the body,
/// so it survives the body swap. Morphing keeps the original human player object alive (preserving
/// its Player component, spawn timer, clothes, inventory, slots, active weapon and ammo), disables
/// its gameplay components and parents it under the spawned pill body. Restoring unparents the
/// human, re-enables everything and moves it to the pill's final transform.
/// </summary>
[Title( "Pill Player" )]
[Category( "Pills" )]
public sealed class PillPlayer : Component
{
	/// <summary>The pill this player is currently morphed into. Empty means a normal player. Written by the host only.</summary>
	[Sync( SyncFlags.FromHost )]
	public string ActivePillId { get; set; } = "";

	public bool IsMorphed => Networking.IsHost ? !string.IsNullOrEmpty( ActivePillId ) : !string.IsNullOrEmpty( _clientPillId );

	public PillDefinition ActivePill => PillRegistry.Get( Networking.IsHost ? ActivePillId : _clientPillId );

	/// <summary>The pill's body while morphed, or null.</summary>
	public GameObject PillBody => _pillBody;

	/// <summary>The pill's player controller while morphed, if the pill is controlled.</summary>
	public PlayerController Controller => _pillBody.IsValid() ? _pillBody.Components.Get<PlayerController>() : null;

	/// <summary>The player's Player component while morphed. Controlled pills reuse the original human Player.</summary>
	public Player BodyPlayer => _humanPlayer != null && _humanPlayer.IsValid() ? _humanPlayer : (_pillBody.IsValid() ? _pillBody.Components.Get<Player>() : null);

	/// <summary>Replace the body's animation graph with a behavior-owned one.</summary>
	public void SetPuppetAnimationGraph( Graph graph )
	{
		var renderer = PuppetRenderer;
		if ( !renderer.IsValid() ) return;

		renderer.Animation.Graph = graph;
		renderer.UseAnimGraph = true;
	}

	/// <summary>The pill body's model renderer, if it has one. Prefers a separate Visual renderer over the controller's hidden Body renderer.</summary>
	public SkinnedModelRenderer PuppetRenderer
	{
		get
		{
			if ( !_pillBody.IsValid() ) return null;

			foreach ( var renderer in _pillBody.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( renderer.IsValid() && renderer.GameObject.Name == "Visual" )
					return renderer;
			}

			return _pillBody.GetComponentInChildren<SkinnedModelRenderer>( true );
		}
	}

	// Shared state (each peer has its own PillPlayer instance on the PlayerData object).
	GameObject _pillBody;
	GameObject _human;
	Player _humanPlayer;
	GameObject _parkedPillBody;
	PillBehavior _behavior;
	float _lastHealth;
	bool _hasHealthSample;

	// Human state snapshot taken on morph and restored on exit.
	bool _humanParked;
	bool _humanRootParked;
	PlayerController _savedController;
	GameObject _savedBody;
	float _savedHealth = 100f;
	float _savedMaxHealth = 100f;
	float _savedArmour;
	float _savedMaxArmour = 100f;
	bool _savedNoclipping;
	List<GameObject> _savedChildren = new();
	List<bool> _savedChildEnabled = new();
	List<Component> _savedRootComponents = new();
	List<bool> _savedRootCompEnabled = new();
	List<Component> _createdComponents = new();
	List<GameObject> _createdChildren = new();
	PlayerInventory _originalInventory;
	BaseInventoryItem _savedActiveItem;
	BaseInventoryComponent.InventoryBehaviour _savedInventoryBehaviour;
	BaseInventoryComponent.PickupBehaviour _savedInventoryPickupMode;
	int _savedInventoryMaxSlots;
	float _savedInventoryPickupRadius;
	bool _savedInventoryAutoSwitchOnPickup;
	bool _savedInventoryAutoSwitchOnEmpty;
	bool _savedInventoryManualPumping;
	bool _savedInventoryGiveOnStart;
	bool _savedInventoryUsesLoadout;
	List<BaseInventoryItem> _savedInventoryItems = new();
	List<int> _savedInventorySlots = new();
	List<Vector3> _savedInventoryPositions = new();
	List<Rotation> _savedInventoryRotations = new();
	List<Vector3> _savedInventoryScales = new();
	List<bool> _savedInventoryEnabled = new();
	GameObject _inventoryStorage;
	GameObject _reparentedColliders;
	SandboxVoice _savedVoice;
	SkinnedModelRenderer _savedVoiceRenderer;
	GameObject _savedWorldChild;
	Vector3 _savedWorldLocalPos;

	// Proxy state: which pill the currently attached behavior belongs to.
	string _clientPillId = "";
	GameObject _stalePillBody;
	bool _wasMorphed;

	// Ragdolls made from GoldSrc models have prefixed pelvis bone names, which the sandbox death
	// camera doesn't find. Models without physics data also need a small fallback ragdoll.
	List<PillRagdollEntry> _fixedRagdolls = new();
	Vector3 _lastBodyVelocity;

	protected override void OnDestroy()
	{
		if ( _humanParked || _humanRootParked )
		{
			if ( _human != null && _human.IsValid() && !_human.IsDestroyed )
				UnparkHumanInternal( _human.WorldTransform );
			else
				DiscardHumanState();
		}

		CleanupFixedRagdolls();
		ClearPillBody( Networking.IsHost );
		_human = null;
		_humanPlayer = null;
	}

	// ---------------------------------------------------------------------
	// Requests (any peer -> host)
	// ---------------------------------------------------------------------

	/// <summary>Ask the host to morph this player into the given pill.</summary>
	public void RequestApply( string pillId )
	{
		if ( Networking.IsHost )
		{
			ApplyHost( PillRegistry.Get( pillId ) );
			return;
		}

		var net = PillNetwork.FindFor( Network.Owner );
		if ( net != null ) net.RequestApply( pillId );
	}

	/// <summary>Ask the host to end the current pill and restore the player.</summary>
	public void RequestRestore()
	{
		if ( Networking.IsHost )
		{
			RestoreHost();
			return;
		}

		var net = PillNetwork.FindFor( Network.Owner );
		if ( net != null ) net.RequestRestore();
	}

	/// <summary>Submit an action string to this pill's behavior on the host.</summary>
	public void SubmitBehaviorAction( string action )
	{
		if ( string.IsNullOrWhiteSpace( action ) || !IsMorphed ) return;

		if ( Networking.IsHost )
		{
			DispatchBehaviorAction( action );
			return;
		}

		var net = PillNetwork.FindFor( Network.Owner );
		if ( net != null ) net.RequestBehaviorAction( action );
	}

	internal void HostApplyFromNetwork( string pillId )
	{
		if ( !Networking.IsHost ) return;
		ApplyHost( PillRegistry.Get( pillId ) );
	}

	internal void HostRestoreFromNetwork()
	{
		if ( !Networking.IsHost ) return;
		RestoreHost();
	}

	internal void HostActionFromNetwork( string action )
	{
		if ( !Networking.IsHost ) return;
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
		if ( !Networking.IsHost || string.IsNullOrEmpty( soundPath ) ) return;

		BroadcastBehaviorSound( soundPath, _pillBody.IsValid() ? _pillBody.WorldPosition : WorldPosition );
	}

	internal void OnPlayerDamagedHost( PlayerDamageParams damage )
	{
		if ( !Networking.IsHost || !IsMorphed || !_behavior.IsValid() ) return;

		_behavior.HandlePillDamage( damage );
	}

	/// <summary>The pill's player died. The pill ends without a restore, and the engine respawns the player normally.</summary>
	internal void OnPlayerDiedHost()
	{
		if ( !Networking.IsHost ) return;

		if ( _behavior.IsValid() )
			_behavior.HandlePillDeath();

		if ( _human != null && _human.IsValid() && !_human.IsDestroyed )
		{
			// The Player component is killed by the engine (which destroys its GameObject). Detach
			// and clean up the pill body and any parked bookkeeping.
			DiscardHumanState();
			ClearPillBody();
		}
		else
		{
			DiscardHumanState();
			ClearPillBody();
		}

		ActivePillId = "";
	}

	// ---------------------------------------------------------------------
	// Host logic
	// ---------------------------------------------------------------------

	void ApplyHost( PillDefinition def )
	{
		if ( !Networking.IsHost || def == null || def.Prefab == null ) return;

		var owner = Network.Owner;
		var switching = IsMorphed;
		Player humanPlayer = switching ? _humanPlayer : Player.FindForConnection( owner );
		Transform transform;

		if ( switching )
		{
			transform = _pillBody.IsValid() ? _pillBody.WorldTransform : WorldTransform;
			// Restore the human before removing the old body; the human stays alive through the swap.
			UnparkHumanInternal( transform );
			ClearPillBody();
			if ( humanPlayer == null || !humanPlayer.IsValid() )
				humanPlayer = Player.FindForConnection( owner );
		}
		else
		{
			if ( humanPlayer == null || !humanPlayer.IsValid() || humanPlayer.Health <= 0f ) return;
			transform = humanPlayer.GameObject.WorldTransform;
		}

		var scene = def.Prefab.GetScene();
		var body = scene?.Clone( new CloneConfig { Name = owner?.DisplayName ?? "Pill", StartEnabled = false, Transform = transform } );
		if ( body == null || !body.IsValid() )
		{
			Log.Warning( $"Pill '{def.ResourceName}': could not clone prefab; restoring the player." );
			if ( _humanParked || _humanRootParked ) UnparkHumanInternal( transform );
			ActivePillId = "";
			return;
		}

		_pillBody = body;

		try
		{
			ApplyPillBodyKit( body, def );
			ApplyControllerOverrides( body, def );

			// Identify the pill on the networked body itself, so clients can detect morphs even
			// though PillPlayer is added to PlayerData at runtime and its sync state is local.
			foreach ( var behavior in body.Components.GetAll<PillBehavior>( FindMode.EverythingInSelf | FindMode.InDescendants ) )
			{
				if ( behavior.IsValid() )
					behavior.PillId = def.ResourceName;
			}

			if ( !body.NetworkSpawn( owner ) )
				throw new Exception( "the body could not be network-spawned" );

			body.Enabled = true;
			ApplyControllerOverrides( body, def );
			AttachBehavior( body, def );

			if ( !def.Controlled )
				ParkHumanDisabledRoot( humanPlayer );
			else
				ParkHuman( humanPlayer, def, body, true );

			GivePillLoadout( def );
			_hasHealthSample = false;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Pill '{def.ResourceName}' failed to apply, restoring the player: {e.Message}" );
			if ( _humanParked || _humanRootParked ) UnparkHumanInternal( transform );
			ClearPillBody();
			ActivePillId = "";
			return;
		}

		ActivePillId = def.ResourceName;
	}

	void ParkHumanDisabledRoot( Player player )
	{
		if ( player == null || !player.IsValid() ) return;

		if ( _humanRootParked )
			return;

		_humanPlayer = player;
		_human = player.GameObject;
		_parkedPillBody = _pillBody;

		var body = _human.Components.Get<Rigidbody>( FindMode.EverythingInSelf );
		if ( body.IsValid() )
			body.Velocity = 0;

		_humanRootParked = true;
		_human.Enabled = false;
	}

	void ParkHuman( Player player, PillDefinition def, GameObject body, bool isHost )
	{
		if ( player == null || !player.IsValid() || body == null || !body.IsValid() ) return;

		if ( _humanParked )
			UnparkHumanInternal( player.GameObject.WorldTransform );

		_human = player.GameObject;
		_humanPlayer = player;
		_parkedPillBody = body;

		// Hide the human's original weapons/inventory state before snapshotting its children.
		SnapshotAndClearInventory();

		// Snapshot the human's original state once, then hide its own visuals/movement/colliders.
		_savedChildren.Clear();
		_savedChildEnabled.Clear();
		foreach ( var child in _human.Children.ToList() )
		{
			_savedChildren.Add( child );
			_savedChildEnabled.Add( child.Enabled );
		}

		_savedRootComponents.Clear();
		_savedRootCompEnabled.Clear();
		foreach ( var component in _human.Components.GetAll( FindMode.EverythingInSelf ).ToList() )
		{
			if ( component is Player ) continue;
			_savedRootComponents.Add( component );
			_savedRootCompEnabled.Add( component.Enabled );
		}

		_savedController = player.Controller;
		_savedBody = player.Body;
		_savedHealth = player.Health;
		_savedMaxHealth = player.MaxHealth;
		_savedArmour = player.Armour;
		_savedMaxArmour = player.MaxArmour;
		_savedNoclipping = player.IsNoclipping;

		_savedVoice = null;
		_savedVoiceRenderer = null;
		_savedWorldChild = null;
		var voiceChild = FindHumanChild( "Voice" );
		if ( voiceChild != null )
		{
			var voice = voiceChild.Components.Get<SandboxVoice>();
			if ( voice != null )
			{
				_savedVoice = voice;
				_savedVoiceRenderer = voice.Renderer;
			}
		}
		var worldChild = FindHumanChild( "World" );
		if ( worldChild != null )
		{
			_savedWorldChild = worldChild;
			_savedWorldLocalPos = worldChild.LocalPosition;
		}

		_createdComponents.Clear();
		_createdChildren.Clear();
		_reparentedColliders = null;

		foreach ( var component in _savedRootComponents )
		{
			if ( component is PlayerInventory ) continue;
			component.Enabled = false;
		}
		foreach ( var child in _savedChildren )
			child.Enabled = false;

		_humanParked = true;
		_humanRootParked = false;

		// Hand the human's Player over to the pill's controller/body.
		var controller = body.Components.Get<PlayerController>();
		player.Controller = controller;
		var bodyChild = body.Children.FirstOrDefault( c => c.Name == "Body" ) ?? body;
		if ( !Game.TypeLibrary.SetProperty( player, "Body", bodyChild ) )
			Log.Warning( "Pill: couldn't assign the Body to the pill's Player." );

		if ( isHost )
		{
			var maxHealth = def.Health.HasValue ? def.Health.Value : _savedMaxHealth;
			player.MaxHealth = maxHealth;
			player.Health = maxHealth;
			player.Armour = 0f;
			Game.TypeLibrary.SetProperty( player, "IsNoclipping", false );
		}

		ApplyHumanKit( def, body, player, controller, isHost );
	}

	void ApplyHumanKit( PillDefinition def, GameObject body, Player player, PlayerController controller, bool isHost )
	{
		// Root kit components already on the human prefab are toggled; missing ones are created.
		ConfigureHumanKitComponents( def );
		ConfigureInventoryForPill( def );

		ApplyVoiceKit( def.Voice );
		ApplyNameplateKit( def.Nameplate, def, controller, player );
		ApplyFlashlightKit( def.Flashlight );

		// Re-parent the pill controller's colliders under the human so damageables can be found from
		// physics queries against the pill's collision shapes.
		var colliders = body.Children.FirstOrDefault( c => c.Name == "Colliders" );
		if ( colliders != null )
		{
			colliders.SetParent( _human, true );
			colliders.LocalPosition = Vector3.Zero;
			colliders.LocalRotation = Rotation.Identity;
			colliders.LocalScale = Vector3.One;
			_reparentedColliders = colliders;
		}

		// Point hitbox traces at the human, so damage reaches the original Player component.
		foreach ( var hitboxes in body.Components.GetAll<ModelHitboxes>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( hitboxes.IsValid() )
				hitboxes.Target = _human;
		}

		if ( _human.Parent != body )
			_human.SetParent( body, true );
		_human.LocalPosition = Vector3.Zero;
		_human.LocalRotation = Rotation.Identity;

		// Source 1 NPCs resolve a hit to the PlayerController's GameObject (the pill root) and look
		// for IDamageable there, while our Player stays on the parked human child. Use the engine's
		// native damageable Prop on the root and forward the damage it takes to the real Player.
		var damageProxy = body.Components.Get<Prop>();
		if ( damageProxy == null )
			damageProxy = body.Components.Create<Prop>();
		if ( damageProxy != null )
		{
			damageProxy.Health = 1000000000f;
			damageProxy.IsStatic = true;
			damageProxy.OnPropTakeDamage = damage =>
			{
				if ( player == null || !player.IsValid() || player.Health <= 0f )
					return;

				damageProxy.Health = 1000000000f;
				player.OnDamage( damage );
			};
		}
	}

	void SnapshotAndClearInventory()
	{
		_originalInventory = _human.Components.Get<PlayerInventory>( FindMode.EverythingInSelf );
		_savedInventoryItems.Clear();
		_savedInventorySlots.Clear();
		_savedInventoryPositions.Clear();
		_savedInventoryRotations.Clear();
		_savedInventoryScales.Clear();
		_savedInventoryEnabled.Clear();
		_savedActiveItem = null;
		_inventoryStorage = null;

		// On a client observing another player, don't reparent or disable their networked inventory items;
		// hiding the human's child hierarchy is enough for the remote view.
		if ( !Networking.IsHost && _humanPlayer != null && _humanPlayer.Network.Owner != Connection.Local )
		{
			_originalInventory = null;
			return;
		}

		if ( _originalInventory == null || !_originalInventory.IsValid() ) return;

		_savedInventoryBehaviour = _originalInventory.Behaviour;
		_savedInventoryMaxSlots = _originalInventory.MaxSlots;
		_savedInventoryPickupMode = _originalInventory.PickupMode;
		_savedInventoryPickupRadius = _originalInventory.PickupRadius;
		_savedInventoryAutoSwitchOnPickup = _originalInventory.AutoSwitchOnPickup;
		_savedInventoryAutoSwitchOnEmpty = _originalInventory.AutoSwitchOnEmpty;
		_savedInventoryManualPumping = _originalInventory.ManualPumping;
		_savedInventoryGiveOnStart = _originalInventory.GiveOnStart;
		_savedInventoryUsesLoadout = _originalInventory.UsesLoadout;
		_savedActiveItem = _originalInventory.ActiveItem;

		foreach ( var item in _originalInventory.Items.ToList() )
		{
			if ( item == null || !item.IsValid() ) continue;
			var go = item.GameObject;
			if ( go == null || !go.IsValid() || go.IsDestroyed ) continue;

			_savedInventoryItems.Add( item );
			_savedInventorySlots.Add( item.Slot );
			_savedInventoryPositions.Add( go.LocalPosition );
			_savedInventoryRotations.Add( go.LocalRotation );
			_savedInventoryScales.Add( go.LocalScale );
			_savedInventoryEnabled.Add( go.Enabled );
		}

		if ( Networking.IsHost )
			_originalInventory.ForceHolster();
		else
			_originalInventory.Switch( null, true );

		// Move the original items out of the human hierarchy so no inventory (including the cached
		// HUD inventory) sees or switches them while morphed.
		if ( _savedInventoryItems.Count > 0 )
		{
			_inventoryStorage = new GameObject( false, "Pill Inventory Storage" );
			_inventoryStorage.SetParent( GameObject, false );
			_inventoryStorage.Enabled = false;

			foreach ( var item in _savedInventoryItems )
			{
				var go = item.GameObject;
				if ( go == null || !go.IsValid() || go.IsDestroyed ) continue;
				go.SetParent( _inventoryStorage, true );
				go.Enabled = false;
			}
		}
	}

	void ConfigureInventoryForPill( PillDefinition def )
	{
		if ( _originalInventory == null || !_originalInventory.IsValid() ) return;

		_originalInventory.Enabled = true;
		_originalInventory.Behaviour = BaseInventoryComponent.InventoryBehaviour.Buckets;
		if ( def.Inventory )
		{
			_originalInventory.MaxSlots = 6;
			_originalInventory.PickupMode = BaseInventoryComponent.PickupBehaviour.Touch;
			_originalInventory.PickupRadius = 48f;
			_originalInventory.AutoSwitchOnPickup = true;
			_originalInventory.AutoSwitchOnEmpty = false;
			_originalInventory.ManualPumping = true;
		}
		else
		{
			_originalInventory.MaxSlots = 0;
			_originalInventory.PickupMode = BaseInventoryComponent.PickupBehaviour.None;
			_originalInventory.AutoSwitchOnPickup = false;
			_originalInventory.AutoSwitchOnEmpty = false;
			_originalInventory.ManualPumping = false;
		}
		_originalInventory.GiveOnStart = false;
		_originalInventory.UsesLoadout = false;
	}

	void RestoreOriginalInventory()
	{
		if ( _originalInventory == null || !_originalInventory.IsValid() )
		{
			if ( _inventoryStorage != null && _inventoryStorage.IsValid() && !_inventoryStorage.IsDestroyed )
				_inventoryStorage.Destroy();
			_inventoryStorage = null;
			return;
		}

		// Remove anything the pill picked up or received from a loadout.
		if ( Networking.IsHost )
			_originalInventory.ForceHolster();
		else
			_originalInventory.Switch( null, true );

		var pillItems = _originalInventory.Items.Select( x => x == null ? null : x.GameObject ).ToList();
		foreach ( var go in pillItems )
		{
			if ( go != null && go.IsValid() && !go.IsDestroyed )
				go.Destroy();
		}

		_originalInventory.Behaviour = _savedInventoryBehaviour;
		_originalInventory.MaxSlots = _savedInventoryMaxSlots;
		_originalInventory.PickupMode = _savedInventoryPickupMode;
		_originalInventory.PickupRadius = _savedInventoryPickupRadius;
		_originalInventory.AutoSwitchOnPickup = _savedInventoryAutoSwitchOnPickup;
		_originalInventory.AutoSwitchOnEmpty = _savedInventoryAutoSwitchOnEmpty;
		_originalInventory.ManualPumping = _savedInventoryManualPumping;
		_originalInventory.GiveOnStart = _savedInventoryGiveOnStart;
		_originalInventory.UsesLoadout = _savedInventoryUsesLoadout;
		_originalInventory.Enabled = true;

		// Put the original items back with their exact slot, transform and enabled state.
		for ( var i = 0; i < _savedInventoryItems.Count; i++ )
		{
			var item = _savedInventoryItems[i];
			if ( item == null || !item.IsValid() ) continue;
			var go = item.GameObject;
			if ( go == null || !go.IsValid() || go.IsDestroyed ) continue;

			go.SetParent( _human, false );
			go.LocalPosition = _savedInventoryPositions[i];
			go.LocalRotation = _savedInventoryRotations[i];
			go.LocalScale = _savedInventoryScales[i];
			item.Slot = _savedInventorySlots[i];
			go.Enabled = _savedInventoryEnabled[i];
		}

		if ( _inventoryStorage != null && _inventoryStorage.IsValid() && !_inventoryStorage.IsDestroyed )
			_inventoryStorage.Destroy();
		_inventoryStorage = null;

		if ( _savedActiveItem != null && _savedActiveItem.IsValid() )
		{
			_originalInventory.Switch( _savedActiveItem );
		}
		else if ( Networking.IsHost )
		{
			_originalInventory.ForceHolster();
		}
		else
		{
			_originalInventory.Switch( null, true );
		}

		_savedInventoryItems.Clear();
		_savedInventorySlots.Clear();
		_savedInventoryPositions.Clear();
		_savedInventoryRotations.Clear();
		_savedInventoryScales.Clear();
		_savedInventoryEnabled.Clear();
		_savedActiveItem = null;
	}

	void DiscardInventoryStorage()
	{
		if ( _inventoryStorage != null && _inventoryStorage.IsValid() && !_inventoryStorage.IsDestroyed )
			_inventoryStorage.Destroy();
		_inventoryStorage = null;

		_savedInventoryItems.Clear();
		_savedInventorySlots.Clear();
		_savedInventoryPositions.Clear();
		_savedInventoryRotations.Clear();
		_savedInventoryScales.Clear();
		_savedInventoryEnabled.Clear();
		_savedActiveItem = null;
		_originalInventory = null;
	}

	void ConfigureHumanKitComponents( PillDefinition def )
	{
		if ( _human == null || !_human.IsValid() ) return;

		var stats = _human.Components.Get<PlayerStats>( FindMode.EverythingInSelf );
		if ( stats == null && def.PlayerStats )
		{
			stats = _human.Components.Create<PlayerStats>();
			if ( stats != null ) _createdComponents.Add( stats );
		}
		if ( stats != null ) stats.Enabled = def.PlayerStats;

		var fallDamage = _human.Components.Get<PlayerFallDamage>( FindMode.EverythingInSelf );
		if ( fallDamage == null && def.FallDamage )
		{
			fallDamage = _human.Components.Create<PlayerFallDamage>();
			if ( fallDamage != null ) _createdComponents.Add( fallDamage );
		}
		if ( fallDamage != null ) fallDamage.Enabled = def.FallDamage;

		var carry = _human.Components.Get<PlayerCarry>( FindMode.EverythingInSelf );
		if ( carry == null && def.Carry )
		{
			carry = _human.Components.Create<PlayerCarry>();
			if ( carry != null ) _createdComponents.Add( carry );
		}
		if ( carry != null ) carry.Enabled = def.Carry;

		var indicators = _human.Components.Get<PlayerDamageIndicators>( FindMode.EverythingInSelf );
		if ( indicators == null && def.DamageIndicators )
		{
			indicators = _human.Components.Create<PlayerDamageIndicators>();
			if ( indicators != null ) _createdComponents.Add( indicators );
		}
		if ( indicators != null ) indicators.Enabled = def.DamageIndicators;
	}

	void ApplyVoiceKit( bool enabled )
	{
		GameObject child = FindHumanChild( "Voice" );
		if ( child == null && enabled )
		{
			child = new GameObject( _human, true, "Voice" );
			child.LocalPosition = new Vector3( 8f, 0f, 60f );
			_createdChildren.Add( child );
		}
		if ( child == null ) return;

		child.Enabled = enabled;
		if ( !enabled ) return;

		var voice = child.Components.Get<SandboxVoice>();
		if ( voice == null )
		{
			voice = child.Components.Create<SandboxVoice>();
			voice.Distance = 15000f;
			voice.WorldspacePlayback = false;
			voice.Mode = Voice.ActivateMode.PushToTalk;
			voice.PushToTalkInput = "voice";
		}

		var renderer = PuppetRenderer;
		if ( renderer.IsValid() )
			voice.Renderer = renderer;
	}

	void ApplyNameplateKit( bool enabled, PillDefinition def, PlayerController controller, Player player )
	{
		GameObject child = FindHumanChild( "World" );
		if ( child == null && enabled )
		{
			child = new GameObject( _human, true, "World" );
			_createdChildren.Add( child );
		}
		if ( child == null ) return;

		child.Enabled = enabled;
		if ( !enabled ) return;

		var height = def.BodyHeight ?? (controller.IsValid() ? controller.BodyHeight : 72f);
		child.LocalPosition = new Vector3( 0f, 0f, height + 10f );

		var worldPanel = child.Components.Get<WorldPanel>();
		if ( worldPanel == null ) child.Components.Create<WorldPanel>();
		var nameplate = child.Components.Get<Sandbox.UI.Nameplate>();
		if ( nameplate == null ) nameplate = child.Components.Create<Sandbox.UI.Nameplate>();
		if ( nameplate != null ) nameplate.Player = player;
	}

	void ApplyFlashlightKit( bool enabled )
	{
		GameObject child = FindHumanChild( "FlashLight" );
		if ( child == null && enabled )
		{
			child = new GameObject( _human, true, "FlashLight" );
			child.LocalPosition = new Vector3( 16f, 0f, 0f );
			_createdChildren.Add( child );
		}
		if ( child == null ) return;

		child.Enabled = enabled;
		if ( !enabled ) return;

		// The human prefab keeps its flashlight SpotLight disabled while off, so look it up
		// including disabled components rather than creating a second, always-enabled light.
		var light = child.Components.Get<SpotLight>( true );
		if ( light == null )
		{
			light = child.Components.Create<SpotLight>( false );
			light.Radius = 1500f;
			light.ConeInner = 20f;
			light.ConeOuter = 42f;
			light.Intensity = 1f;
			light.Shadows = true;
		}

		var flashlight = child.Components.Get<PlayerFlashlight>( true );
		if ( flashlight == null )
		{
			flashlight = child.Components.Create<PlayerFlashlight>();
			flashlight.Light = light;
		}
	}

	GameObject FindHumanChild( string name )
	{
		if ( _human == null || !_human.IsValid() ) return null;
		return _human.Children.FirstOrDefault( c => c.Name == name );
	}

	void UnparkHumanInternal( Transform transform )
	{
		var human = _human;
		var player = _humanPlayer;

		if ( _humanRootParked )
		{
			if ( human != null && human.IsValid() && !human.IsDestroyed )
			{
				human.WorldTransform = transform;
				human.Enabled = true;

				var body = human.Components.Get<Rigidbody>( FindMode.EverythingInSelf );
				if ( body.IsValid() )
					body.Velocity = 0;
			}

			_humanRootParked = false;
			_parkedPillBody = null;
			_human = null;
			_humanPlayer = null;
			return;
		}

		if ( !_humanParked )
			return;

		// Put the pill's colliders back with the pill before detaching the human.
		if ( _reparentedColliders != null && _reparentedColliders.IsValid() && !_reparentedColliders.IsDestroyed )
		{
			if ( _pillBody != null && _pillBody.IsValid() && !_pillBody.IsDestroyed )
				_reparentedColliders.SetParent( _pillBody, true );
			else
				_reparentedColliders.Destroy();
		}
		_reparentedColliders = null;

		if ( human != null && human.IsValid() && !human.IsDestroyed )
		{
			human.SetParent( null, true );
			human.WorldTransform = transform;

			// Remove pill-only components/children created while morphed.
			foreach ( var component in _createdComponents )
			{
				if ( component != null && component.IsValid() )
					component.Destroy();
			}
			_createdComponents.Clear();

			foreach ( var child in _createdChildren )
			{
				if ( child != null && child.IsValid() && !child.IsDestroyed )
					child.Destroy();
			}
			_createdChildren.Clear();

			// Restore the human's own components and children to their original enabled states.
			for ( var i = 0; i < _savedRootComponents.Count; i++ )
			{
				var component = _savedRootComponents[i];
				if ( component != null && component.IsValid() )
					component.Enabled = _savedRootCompEnabled[i];
			}

			for ( var i = 0; i < _savedChildren.Count; i++ )
			{
				var child = _savedChildren[i];
				if ( child != null && child.IsValid() && !child.IsDestroyed )
					child.Enabled = _savedChildEnabled[i];
			}

			RestoreOriginalInventory();

			if ( player != null && player.IsValid() )
			{
				player.Controller = _savedController;
				Game.TypeLibrary.SetProperty( player, "Body", _savedBody );
				player.Health = _savedHealth;
				player.MaxHealth = _savedMaxHealth;
				player.Armour = _savedArmour;
				player.MaxArmour = _savedMaxArmour;
				Game.TypeLibrary.SetProperty( player, "IsNoclipping", _savedNoclipping );
			}

			if ( _savedVoice != null && _savedVoice.IsValid() )
				_savedVoice.Renderer = _savedVoiceRenderer;
			if ( _savedWorldChild != null && _savedWorldChild.IsValid() && !_savedWorldChild.IsDestroyed )
				_savedWorldChild.LocalPosition = _savedWorldLocalPos;

			var rigidbody = human.Components.Get<Rigidbody>( FindMode.EverythingInSelf );
			if ( rigidbody.IsValid() )
				rigidbody.Velocity = 0;
		}

		_savedChildren.Clear();
		_savedChildEnabled.Clear();
		_savedRootComponents.Clear();
		_savedRootCompEnabled.Clear();
		_savedController = null;
		_savedBody = null;
		_savedVoice = null;
		_savedVoiceRenderer = null;
		_savedWorldChild = null;

		_humanParked = false;
		_parkedPillBody = null;
		_human = null;
		_humanPlayer = null;
	}

	void DiscardHumanState()
	{
		DiscardInventoryStorage();

		foreach ( var component in _createdComponents )
		{
			if ( component != null && component.IsValid() )
				component.Destroy();
		}
		_createdComponents.Clear();

		foreach ( var child in _createdChildren )
		{
			if ( child != null && child.IsValid() && !child.IsDestroyed )
				child.Destroy();
		}
		_createdChildren.Clear();

		_savedChildren.Clear();
		_savedChildEnabled.Clear();
		_savedRootComponents.Clear();
		_savedRootCompEnabled.Clear();
		_savedController = null;
		_savedBody = null;
		_savedVoice = null;
		_savedVoiceRenderer = null;
		_savedWorldChild = null;
		_reparentedColliders = null;

		_humanParked = false;
		_humanRootParked = false;
		_parkedPillBody = null;
		_human = null;
		_humanPlayer = null;
	}

	void RestoreHost()
	{
		if ( !Networking.IsHost || !IsMorphed ) return;

		var transform = _pillBody.IsValid() ? _pillBody.WorldTransform
			: (_human != null && _human.IsValid() ? _human.WorldTransform : WorldTransform);

		UnparkHumanInternal( transform );
		ClearPillBody();

		ActivePillId = "";
	}

	// ---------------------------------------------------------------------
	// Kit: engine components the pill's body gets, decided by the .pill checkboxes
	// ---------------------------------------------------------------------

	void ApplyPillBodyKit( GameObject body, PillDefinition def )
	{
		if ( !def.Controlled ) return;

		if ( def.MoveModeWalk ) body.Components.GetOrCreate<MoveModeWalk>();
		if ( def.MoveModeSwim ) body.Components.GetOrCreate<MoveModeSwim>();
		if ( def.MoveModeLadder ) body.Components.GetOrCreate<MoveModeLadder>();
		if ( def.MoveModeNoclip ) body.Components.GetOrCreate<NoclipMoveMode>();
		if ( def.MoveModeSit ) body.Components.GetOrCreate<SitMoveMode>();
	}

	void ApplyControllerOverrides( GameObject body, PillDefinition def )
	{
		var controller = body.Components.Get<PlayerController>();
		if ( !controller.IsValid() ) return;

		if ( def.WalkSpeed.HasValue ) controller.WalkSpeed = def.WalkSpeed.Value;
		if ( def.RunSpeed.HasValue ) controller.RunSpeed = def.RunSpeed.Value;
		if ( def.JumpSpeed.HasValue ) controller.JumpSpeed = def.JumpSpeed.Value;
		if ( def.BodyHeight.HasValue ) controller.BodyHeight = def.BodyHeight.Value;
		if ( def.BodyRadius.HasValue ) controller.BodyRadius = def.BodyRadius.Value;
		if ( !def.CanDuck ) controller.DuckButton = "";
		controller.ThirdPerson = def.ThirdPerson;
		if ( def.CameraDistance > 0f || def.CameraHeight != 0f )
		{
			var offset = controller.CameraOffset;
			controller.CameraOffset = new Vector3( def.CameraDistance > 0f ? def.CameraDistance : offset.x, offset.y, def.CameraHeight != 0f ? def.CameraHeight : offset.z );
		}
	}

	void GivePillLoadout( PillDefinition def )
	{
		if ( !def.Loadout || !def.Controlled || !def.Inventory ) return;
		if ( !Networking.IsHost ) return;
		if ( _originalInventory == null || !_originalInventory.IsValid() ) return;

		foreach ( var weapon in def.LoadoutWeapons )
		{
			if ( !string.IsNullOrWhiteSpace( weapon ) )
				_originalInventory.Pickup( weapon, false );
		}
	}

	void AttachBehavior( GameObject body, PillDefinition def )
	{
		_behavior = null;

		foreach ( var component in body.Components.GetAll( FindMode.EverythingInSelf | FindMode.InDescendants ) )
		{
			if ( component is not PillBehavior behavior ) continue;

			_behavior = behavior;
			if ( Networking.IsHost && def != null )
				behavior.PillId = def.ResourceName;
			behavior.AttachTo( this );
			break;
		}
	}

	void ClearPillBody( bool destroyBody = true )
	{
		if ( _behavior.IsValid() )
			_behavior.DetachFromPill();

		_behavior = null;

		if ( destroyBody && _pillBody.IsValid() )
		{
			if ( _pillBody.Children.Any( c => c == _human ) )
				_human.SetParent( null, true );
			_pillBody.Destroy();
		}

		_pillBody = null;
		_hasHealthSample = false;
	}

	// ---------------------------------------------------------------------
	// Sound (host broadcast)
	// ---------------------------------------------------------------------

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void BroadcastBehaviorSound( string soundPath, Vector3 position )
	{
		if ( string.IsNullOrEmpty( soundPath ) ) return;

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

		if ( !handle.IsValid() || !_pillBody.IsValid() ) return;

		handle.Parent = _pillBody;
		handle.FollowParent = true;
		handle.LocalTransform = new Transform( Vector3.Up * 50f );
	}

	// ---------------------------------------------------------------------
	// Lifecycle
	// ---------------------------------------------------------------------

	protected override void OnUpdate()
	{
		if ( _pillBody != null && _pillBody.IsValid() )
		{
			var controller = _pillBody.Components.Get<PlayerController>();
			if ( controller != null && controller.IsValid() )
				_lastBodyVelocity = controller.Velocity;
		}

		if ( Networking.IsHost )
			HostUpdate();
		else
			ClientUpdate();

		FixPillDeathRagdolls();

		if ( _behavior.IsValid() )
			_behavior.UpdatePillBehavior();
	}

	void FixPillDeathRagdolls()
	{
		// Update every corpse we've adapted: drive the custom physics pose (when present) and keep
		// the hidden human "pelvis" bone aligned for the sandbox death camera.
		for ( var i = _fixedRagdolls.Count - 1; i >= 0; i-- )
		{
			var entry = _fixedRagdolls[i];
			if ( entry == null || entry.Root == null || !entry.Root.IsValid() || entry.Root.IsDestroyed
				|| entry.Proxy == null || !entry.Proxy.IsValid() )
			{
				DestroyRagdollEntry( entry );
				_fixedRagdolls.RemoveAt( i );
				continue;
			}

			Vector3 pelvisWorld;
			if ( entry.CustomBodies.Count > 0 )
			{
				UpdateCustomRagdollPose( entry );

				var pelvisBody = entry.CustomBodies[0];
				if ( pelvisBody == null || !pelvisBody.IsValid() ) continue;
				pelvisWorld = pelvisBody.WorldTransform.Position;
			}
			else
			{
				if ( entry.Visual == null || !entry.Visual.IsValid() || entry.Visual.Model == null ) continue;
				var boneIndex = entry.SourcePelvisBone;
				if ( boneIndex < 0 || boneIndex >= entry.Visual.Model.Bones.AllBones.Count ) continue;

				var sourceBone = entry.Visual.Model.Bones.AllBones[boneIndex];
				if ( !entry.Visual.TryGetBoneTransform( sourceBone, out var sourceTx ) ) continue;
				pelvisWorld = sourceTx.Position;
			}

			if ( entry.Proxy.Model == null ) continue;
			var targetBone = entry.Proxy.Model.Bones.GetBone( "pelvis" );
			if ( targetBone == null ) continue;

			entry.Proxy.SetBoneTransform( targetBone, entry.Proxy.WorldTransform.ToLocal( new Transform( pelvisWorld ) ) );
		}

		// Look for new ragdolls belonging to this player; ordinary human ragdolls already have a
		// "pelvis" bone and are left alone.
		foreach ( var target in Game.ActiveScene.GetAllComponents<DeathCameraTarget>() )
		{
			if ( target == null || !target.IsValid() || target.Connection != Network.Owner ) continue;

			var root = target.GameObject;
			if ( root == null || !root.IsValid() || root.IsDestroyed ) continue;
			if ( ContainsRagdollRoot( root ) ) continue;

			var renderer = root.Components.Get<SkinnedModelRenderer>( FindMode.InSelf | FindMode.Enabled );
			if ( renderer == null || !renderer.IsValid() || renderer.Model == null ) continue;
			if ( renderer.Model.Bones.GetBone( "pelvis" ) != null ) continue;

			var physics = root.Components.Get<ModelPhysics>( FindMode.InSelf | FindMode.Enabled );
			if ( physics == null || !physics.IsValid() ) continue;

			var pelvisIndex = FindPelvisBone( renderer.Model );
			if ( pelvisIndex < 0 ) continue;

			InstallRagdollCameraProxy( root, renderer, physics, pelvisIndex );
		}
	}

	bool ContainsRagdollRoot( GameObject root )
	{
		foreach ( var entry in _fixedRagdolls )
		{
			if ( entry != null && entry.Root == root ) return true;
		}
		return false;
	}

	static int FindPelvisBone( Model model )
	{
		if ( model == null ) return -1;
		var bones = model.Bones.AllBones;
		for ( var i = 0; i < bones.Count; i++ )
		{
			var name = bones[i].Name;
			if ( string.Equals( name, "pelvis", StringComparison.OrdinalIgnoreCase )
				|| name.EndsWith( "Pelvis", StringComparison.OrdinalIgnoreCase )
				|| name.EndsWith( ".Pelvis", StringComparison.OrdinalIgnoreCase ) )
				return i;
		}

		// Models like HL2's pigeon use a body bone rather than a pelvis named bone.
		for ( var i = 0; i < bones.Count; i++ )
		{
			var name = bones[i].Name;
			if ( string.Equals( name, "body", StringComparison.OrdinalIgnoreCase )
				|| name.EndsWith( ".Body", StringComparison.OrdinalIgnoreCase )
				|| name.EndsWith( "Body", StringComparison.OrdinalIgnoreCase ) )
				return i;
		}

		return bones.Count > 0 ? 0 : -1;
	}

	static int FindHeadBone( Model model )
	{
		if ( model == null ) return -1;
		var bones = model.Bones.AllBones;
		for ( var i = 0; i < bones.Count; i++ )
		{
			var name = bones[i].Name;
			if ( string.Equals( name, "head", StringComparison.OrdinalIgnoreCase )
				|| name.EndsWith( "Head", StringComparison.OrdinalIgnoreCase )
				|| name.EndsWith( ".Head", StringComparison.OrdinalIgnoreCase ) )
				return i;
		}
		return -1;
	}


	void InstallRagdollCameraProxy( GameObject root, SkinnedModelRenderer originalRenderer, ModelPhysics physics, int pelvisIndex )
	{
		var model = originalRenderer.Model;
		var worldBones = originalRenderer.GetBoneTransforms( true );

		var visualGo = new GameObject( root, true, "PillRagdollVisual" );
		visualGo.LocalPosition = Vector3.Zero;
		visualGo.LocalRotation = Rotation.Identity;
		visualGo.LocalScale = Vector3.One;

		var visual = visualGo.Components.Create<SkinnedModelRenderer>();
		if ( visual == null ) return;
		visual.CopyFrom( originalRenderer );
		visual.UseAnimGraph = false;
		// The controller may use a hidden renderer (for example the manhack's offset Body);
		// the ragdoll should always be visible.
		visual.RenderType = ModelRenderer.ShadowRenderType.On;
		visual.RenderOptions.Game = true;

		// Re-point any clothing bone merges at the new visible renderer.
		foreach ( var child in root.Children )
		{
			if ( child == visualGo ) continue;
			foreach ( var childRenderer in child.Components.GetAll<SkinnedModelRenderer>( FindMode.InSelf | FindMode.Enabled ) )
			{
				if ( childRenderer.BoneMergeTarget == originalRenderer )
					childRenderer.BoneMergeTarget = visual;
			}
		}

		physics.Renderer = visual;

		var entry = new PillRagdollEntry();
		entry.Root = root;
		entry.Visual = visual;
		entry.SourcePelvisBone = pelvisIndex;

		// Models without authored physics (such as the HL2 seagull) get a small two-body fallback:
		// a pelvis/body box and a head sphere joined at the neck.
		if ( physics.Bodies.Count == 0 )
		{
			var headIndex = FindHeadBone( model );
			if ( headIndex >= 0 && pelvisIndex < worldBones.Length && headIndex < worldBones.Length )
				CreateFallbackRagdoll( entry, model, worldBones, pelvisIndex, headIndex );
		}

		// Add a hidden renderer on the ragdoll root with a standard "pelvis" bone for the sandbox
		// death camera to orbit.
		var proxy = root.Components.Create<SkinnedModelRenderer>();
		if ( proxy == null ) return;

		proxy.Model = Model.Load( "models/citizen_human/human.vmdl" );
		proxy.UseAnimGraph = false;
		proxy.RenderType = ModelRenderer.ShadowRenderType.Off;
		proxy.RenderOptions.Game = false;
		proxy.RenderOptions.Overlay = false;
		proxy.RenderOptions.Bloom = false;
		proxy.RenderOptions.AfterUI = false;
		entry.Proxy = proxy;

		originalRenderer.Enabled = false;
		originalRenderer.Destroy();

		if ( proxy.Model == null )
		{
			DestroyRagdollEntry( entry );
			return;
		}

		_fixedRagdolls.Add( entry );
	}

	void CreateFallbackRagdoll( PillRagdollEntry entry, Model model, Transform[] worldBones, int pelvisIndex, int headIndex )
	{
		var pelvisWorld = worldBones[pelvisIndex];
		var headWorld = worldBones[headIndex];
		var pelvisBone = model.Bones.AllBones[pelvisIndex];
		var headBone = model.Bones.AllBones[headIndex];

		var visualTransform = entry.Visual.WorldTransform;
		var pelvisModel = visualTransform.ToLocal( pelvisWorld );
		var headModel = visualTransform.ToLocal( headWorld );

		var pelvisBody = CreateRagdollBody( "PillRagdollPelvis", pelvisWorld, true, 3f );
		if ( pelvisBody == null ) return;

		var headBody = CreateRagdollBody( "PillRagdollHead", headWorld, false, 0.6f );
		if ( headBody == null )
		{
			pelvisBody.GameObject.Destroy();
			return;
		}

		var pelvisRb = pelvisBody.Components.Get<Rigidbody>( FindMode.InSelf | FindMode.Enabled );
		var headRb = headBody.Components.Get<Rigidbody>( FindMode.InSelf | FindMode.Enabled );
		if ( pelvisRb == null || headRb == null )
		{
			pelvisBody.Destroy();
			headBody.Destroy();
			return;
		}

		// Initial motion: carry a little of the pill's velocity into the corpse.
		pelvisRb.Velocity = _lastBodyVelocity;
		headRb.Velocity = _lastBodyVelocity;
		pelvisRb.AngularVelocity = new Vector3( 0.25f, 0.5f, 0.1f );

		// Capture the bind-pose offset of every bone relative to the pelvis or head body so the
		// whole seagull follows the two simulated bodies.
		var bones = model.Bones.AllBones;
		for ( var i = 0; i < bones.Count && i < worldBones.Length; i++ )
		{
			var bone = bones[i];
			var boneModel = visualTransform.ToLocal( worldBones[i] );
			var drivenByHead = false;
			for ( var current = bone; current != null; current = current.Parent )
			{
				if ( current == headBone )
				{
					drivenByHead = true;
					break;
				}
			}
			var offset = drivenByHead ? headModel.ToLocal( boneModel ) : pelvisModel.ToLocal( boneModel );

			entry.CustomBoneIndices.Add( i );
			entry.CustomHeadDriven.Add( drivenByHead );
			entry.CustomOffsets.Add( offset );
		}

		entry.CustomBodies.Add( pelvisRb );
		entry.CustomBodies.Add( headRb );

		var jointWorld = worldBones[headBone.Parent != null ? headBone.Parent.Index : headIndex];
		var joint = pelvisBody.Components.Create<BallJoint>( false );
		if ( joint != null )
		{
			joint.AnchorBody = pelvisBody;
			joint.Body = headBody;
			joint.Attachment = Joint.AttachmentMode.LocalFrames;
			joint.LocalFrame1 = pelvisWorld.ToLocal( jointWorld );
			joint.LocalFrame2 = headWorld.ToLocal( jointWorld );
			joint.EnableCollision = false;
			joint.BreakForce = 10000f;
			joint.BreakTorque = 10000f;
			joint.Enabled = true;
		}
	}

	GameObject CreateRagdollBody( string name, Transform boneWorld, bool isPelvis, float mass )
	{
		var go = new GameObject( true, name );
		go.Tags.Add( "ragdoll" );
		go.WorldTransform = boneWorld;

		var rigidbody = go.Components.Create<Rigidbody>( false );
		if ( rigidbody == null )
		{
			go.Destroy();
			return null;
		}

		rigidbody.MotionEnabled = true;
		rigidbody.Gravity = true;
		rigidbody.LinearDamping = 0.3f;
		rigidbody.AngularDamping = 0.5f;
		rigidbody.MassOverride = mass;

		if ( isPelvis )
		{
			var box = go.Components.Create<BoxCollider>();
			if ( box != null )
			{
				box.Center = new Vector3( -2.5f, 0f, 1.3f );
				box.Scale = new Vector3( 18f, 46f, 12f );
			}
		}
		else
		{
			var sphere = go.Components.Create<SphereCollider>();
			if ( sphere != null )
				sphere.Radius = 5f;
		}

		rigidbody.Enabled = true;
		return go;
	}

	void UpdateCustomRagdollPose( PillRagdollEntry entry )
	{
		if ( entry.Visual == null || !entry.Visual.IsValid() || entry.Visual.Model == null ) return;
		if ( entry.CustomBodies.Count < 2 ) return;

		var pelvisBody = entry.CustomBodies[0];
		var headBody = entry.CustomBodies[1];
		if ( pelvisBody == null || !pelvisBody.IsValid() || headBody == null || !headBody.IsValid() ) return;

		var visualTransform = entry.Visual.WorldTransform;
		var pelvisModel = visualTransform.ToLocal( pelvisBody.WorldTransform );
		var headModel = visualTransform.ToLocal( headBody.WorldTransform );
		var bones = entry.Visual.Model.Bones.AllBones;

		for ( var i = 0; i < entry.CustomBoneIndices.Count; i++ )
		{
			var boneIndex = entry.CustomBoneIndices[i];
			if ( boneIndex < 0 || boneIndex >= bones.Count ) continue;

			var baseModel = entry.CustomHeadDriven[i] ? headModel : pelvisModel;
			var boneModel = baseModel.ToWorld( entry.CustomOffsets[i] );
			entry.Visual.SetBoneTransform( bones[boneIndex], boneModel );
		}
	}

	void DestroyRagdollEntry( PillRagdollEntry entry )
	{
		if ( entry == null ) return;
		foreach ( var body in entry.CustomBodies )
		{
			if ( body != null && body.IsValid() && body.GameObject.IsValid() && !body.GameObject.IsDestroyed )
				body.GameObject.Destroy();
		}
		entry.CustomBodies.Clear();
	}

	void CleanupFixedRagdolls()
	{
		foreach ( var entry in _fixedRagdolls )
			DestroyRagdollEntry( entry );
		_fixedRagdolls.Clear();
	}

	void HostUpdate()
	{
		if ( !IsMorphed )
		{
			_hasHealthSample = false;
			return;
		}

		var humanAlive = _human != null && _human.IsValid() && !_human.IsDestroyed;
		var playerAlive = _humanPlayer != null && _humanPlayer.IsValid() && _humanPlayer.Health > 0f;

		// The player died: the engine destroyed the human Player object and will respawn normally.
		if ( !humanAlive || !playerAlive )
		{
			OnPlayerDiedHost();
			return;
		}

		if ( _pillBody == null || _pillBody.IsDestroyed || !_pillBody.IsValid() )
		{
			// Body vanished outside death: put the still-alive human back safely.
			UnparkHumanInternal( _human.WorldTransform );
			ClearPillBody();
			ActivePillId = "";
			return;
		}

		var bodyPlayer = BodyPlayer;
		if ( !bodyPlayer.IsValid() ) return;

		if ( _hasHealthSample && bodyPlayer.Health < _lastHealth )
		{
			var damage = new PlayerDamageParams();
			damage.DamageTaken = _lastHealth - bodyPlayer.Health;
			OnPlayerDamagedHost( damage );
		}

		_lastHealth = bodyPlayer.Health;
		_hasHealthSample = true;
	}

	void ClientUpdate()
	{
		if ( _stalePillBody != null && (_stalePillBody.IsDestroyed || !_stalePillBody.IsValid()) )
			_stalePillBody = null;

		// PillPlayer lives on PlayerData and is created independently on every peer, so its synced
		// ActivePillId cannot be relied on to reach remote clients. Instead detect the networked
		// pill body owned by this connection; PillBehavior.PillId is synced on the prefab component.
		var body = FindClientPillBody();
		var pillId = body != null ? ReadBodyPillId( body ) : "";

		if ( body != null && string.IsNullOrEmpty( pillId ) && !string.IsNullOrEmpty( ActivePillId ) )
			pillId = ActivePillId;

		if ( body == null || string.IsNullOrEmpty( pillId ) )
		{
			if ( body != null ) return; // body just arrived; wait for its synced pill id

			var hadMorph = _wasMorphed || _humanParked || _humanRootParked || (_pillBody != null && _pillBody.IsValid());
			_wasMorphed = false;

			if ( _pillBody != null && _pillBody.IsValid() )
				_stalePillBody = _pillBody;
			ClearPillBody( false );
			_clientPillId = "";
			_stalePillBody = null;

			if ( hadMorph )
			{
				var transform = _human != null && _human.IsValid() ? _human.WorldTransform : WorldTransform;
				if ( _human != null && _human.IsValid() && !_human.IsDestroyed )
					UnparkHumanInternal( transform );
				else
					DiscardHumanState();
			}

			return;
		}

		_wasMorphed = true;

		if ( _clientPillId != pillId || _pillBody != body )
		{
			if ( _humanParked || _humanRootParked )
			{
				var transform = _pillBody != null && _pillBody.IsValid() ? _pillBody.WorldTransform
					: (_human != null && _human.IsValid() ? _human.WorldTransform : WorldTransform);
				UnparkHumanInternal( transform );
			}

			if ( _pillBody != null && _pillBody.IsValid() && _pillBody != body )
				_stalePillBody = _pillBody;
			ClearPillBody( false );
			_pillBody = body;
			_clientPillId = pillId;
		}

		var def = PillRegistry.Get( pillId );
		if ( def == null ) return;

		if ( _parkedPillBody != body && !_humanParked && !_humanRootParked )
		{
			var localPlayer = Player.FindForConnection( Network.Owner );
			if ( localPlayer == null || !localPlayer.IsValid() || localPlayer.GameObject.IsDestroyed ) return;

			if ( !def.Controlled )
				ParkHumanDisabledRoot( localPlayer );
			else
				ParkHuman( localPlayer, def, body, false );
		}

		if ( _behavior == null || !_behavior.IsValid() )
			AttachBehavior( body, def );
	}

	static string ReadBodyPillId( GameObject body )
	{
		if ( body == null || !body.IsValid() ) return "";

		foreach ( var behavior in body.Components.GetAll<PillBehavior>( FindMode.EverythingInSelf | FindMode.InDescendants ) )
		{
			if ( behavior.IsValid() && !string.IsNullOrEmpty( behavior.PillId ) )
				return behavior.PillId;
		}

		return "";
	}

	GameObject FindClientPillBody()
	{
		// Find the networked body carrying a PillBehavior owned by this connection. This works for
		// non-controlled pills too, which have no Player component.
		foreach ( var component in Game.ActiveScene.GetAllComponents( typeof( PillBehavior ) ) )
		{
			if ( component is not PillBehavior ) continue;

			var go = component.GameObject;
			if ( go == null || !go.IsValid() || go.IsDestroyed ) continue;

			var root = go.Root;
			if ( root == null || !root.IsValid() || root.IsDestroyed ) continue;
			if ( root == _stalePillBody ) continue;
			if ( root.Network.Owner != Network.Owner ) continue;

			return root;
		}

		return null;
	}

	protected override void OnFixedUpdate()
	{
		if ( _behavior.IsValid() )
			_behavior.FixedUpdatePillBehavior();
	}
}


sealed class PillRagdollEntry
{
	public GameObject Root;
	public SkinnedModelRenderer Visual;
	public SkinnedModelRenderer Proxy;
	public int SourcePelvisBone;
	public List<Rigidbody> CustomBodies = new();
	public List<int> CustomBoneIndices = new();
	public List<bool> CustomHeadDriven = new();
	public List<Transform> CustomOffsets = new();
}
