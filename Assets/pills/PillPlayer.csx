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

	// Host-only saved player state, restored when the pill ends.
	float _savedHealth = 100f;
	float _savedMaxHealth = 100f;
	bool _hasSavedHealth;
	readonly List<string> _savedWeaponPaths = new();
	readonly List<int> _savedWeaponSlots = new();
	readonly List<int> _savedWeaponClips = new();
	readonly List<int> _savedWeaponClips2 = new();
	string _savedActiveWeaponPath = "";
	bool _hasSavedInventory;

	// Local presentation state, rebuilt whenever ActivePillId changes.
	bool _baseSaved;
	bool _presenting;
	string _presentedPillId;
	SkinnedModelRenderer _originalRenderer;
	readonly List<ModelRenderer> _bodyRenderers = new();
	float _baseWalkSpeed, _baseRunSpeed, _baseJumpSpeed, _baseBodyHeight, _baseBodyRadius;
	Vector3 _baseCameraOffset;
	bool _baseThirdPerson;
	string _baseDuckButton = "";
	GameObject _puppet;
	SkinnedModelRenderer _puppetRenderer;
	Graph _clipGraph;
	PillDefinition _activeDef;
	TimeSince _lastVoiceClick;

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

		SaveAndStripWeapons();

		ActivePillId = def.Id;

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

		var wasMorphed = IsMorphed;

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

		if ( wasMorphed )
			RestoreWeapons();
	}

	/// <summary>
	/// Remember the player's hotbar once, then take it away so the pill has no weapons.
	/// Calling this again while already morphed keeps the original snapshot.
	/// </summary>
	void SaveAndStripWeapons()
	{
		if ( !Player.IsValid() ) return;

		var inventory = Player.GetComponent<PlayerInventory>();
		if ( !inventory.IsValid() ) return;

		if ( !_hasSavedInventory )
		{
			_hasSavedInventory = true;

			var active = inventory.ActiveWeapon;
			if ( active.IsValid() )
				_savedActiveWeaponPath = active.GameObject.PrefabInstanceSource;

			foreach ( var weapon in inventory.Weapons )
			{
				var path = weapon.GameObject.PrefabInstanceSource;
				if ( string.IsNullOrEmpty( path ) ) continue;

				_savedWeaponPaths.Add( path );
				_savedWeaponSlots.Add( weapon.Slot );
				_savedWeaponClips.Add( weapon.Clip1 );
				_savedWeaponClips2.Add( weapon.Clip2 );
			}
		}

		foreach ( var weapon in inventory.Weapons.ToArray() )
			inventory.Remove( weapon );
	}

	/// <summary>Give the player back the hotbar they had before the pill.</summary>
	void RestoreWeapons()
	{
		if ( !_hasSavedInventory ) return;
		_hasSavedInventory = false;

		var inventory = Player.GetComponent<PlayerInventory>();
		if ( inventory.IsValid() )
		{
			for ( var i = 0; i < _savedWeaponPaths.Count; i++ )
			{
				if ( !inventory.Pickup( _savedWeaponPaths[i], _savedWeaponSlots[i], false ) ) continue;
			}

			// The pickups are fresh clones; put the saved magazine counts back.
			for ( var i = 0; i < _savedWeaponPaths.Count; i++ )
			{
				var path = _savedWeaponPaths[i];

				var occurrence = 0;
				for ( var j = 0; j < i; j++ )
				{
					if ( _savedWeaponPaths[j] == path ) occurrence++;
				}

				var restored = FindWeapon( inventory, path, occurrence );
				if ( restored == null ) continue;

				if ( restored.Clip1 >= 0 && i < _savedWeaponClips.Count ) restored.Clip1 = _savedWeaponClips[i];
				if ( restored.Clip2 >= 0 && i < _savedWeaponClips2.Count ) restored.Clip2 = _savedWeaponClips2[i];
			}

			if ( !string.IsNullOrEmpty( _savedActiveWeaponPath ) )
			{
				foreach ( var weapon in inventory.Weapons )
				{
					if ( weapon.GameObject.PrefabInstanceSource == _savedActiveWeaponPath )
					{
						inventory.SwitchWeapon( weapon );
						break;
					}
				}
			}
		}

		_savedWeaponPaths.Clear();
		_savedWeaponSlots.Clear();
		_savedWeaponClips.Clear();
		_savedWeaponClips2.Clear();
		_savedActiveWeaponPath = "";
	}

	static BaseCombatWeapon FindWeapon( PlayerInventory inventory, string prefabPath, int occurrence )
	{
		var seen = 0;
		foreach ( var weapon in inventory.Weapons )
		{
			if ( weapon.GameObject.PrefabInstanceSource != prefabPath ) continue;
			if ( seen == occurrence ) return weapon;
			seen++;
		}

		return null;
	}

	/// <summary>Called by <see cref="PillSystem"/> on the host when the player dies.</summary>
	internal void OnPlayerDiedHost()
	{
		if ( !Networking.IsHost ) return;

		ActivePillId = "";
		_hasSavedHealth = false;
		_hasSavedInventory = false;
		_savedWeaponPaths.Clear();
		_savedWeaponSlots.Clear();
		_savedWeaponClips.Clear();
		_savedWeaponClips2.Clear();
		_savedActiveWeaponPath = "";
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
			Controller.ThirdPerson = def.ThirdPerson;

		foreach ( var renderer in _bodyRenderers )
		{
			if ( renderer.IsValid() ) renderer.Enabled = false;
		}

		if ( !string.IsNullOrEmpty( def.PuppetPrefab ) )
			BuildPrefabPuppet( def );
		else
			BuildModelPuppet( def );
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

		_bodyRenderers.Clear();
		if ( Player.Body.IsValid() )
			_bodyRenderers.AddRange( Player.Body.GetComponentsInChildren<ModelRenderer>( true ) );
	}

	void ClearPresentation()
	{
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

		foreach ( var renderer in _bodyRenderers )
		{
			if ( renderer.IsValid() ) renderer.Enabled = true;
		}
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
			Log.Warning( $"Pill '{def.Id}': could not load model '{def.ModelPath}'." );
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
		var prefab = GameObject.GetPrefab( def.PuppetPrefab );
		if ( prefab == null )
		{
			Log.Warning( $"Pill '{def.Id}': could not load puppet prefab '{def.PuppetPrefab}'." );
			return;
		}

		var clone = prefab.Clone( new CloneConfig { Parent = GameObject, Name = "PillPuppet", StartEnabled = true } );
		if ( clone == null )
		{
			Log.Warning( $"Pill '{def.Id}': could not clone puppet prefab '{def.PuppetPrefab}'." );
			return;
		}

		clone.LocalPosition = Vector3.Zero;
		clone.LocalRotation = Rotation.Identity;

		var renderer = clone.GetComponent<SkinnedModelRenderer>( true );
		if ( renderer == null )
		{
			Log.Warning( $"Pill '{def.Id}': puppet prefab has no SkinnedModelRenderer." );
			clone.Destroy();
			return;
		}

		_puppet = clone;
		_puppetRenderer = renderer;

		// Dresser skips proxies on awake, so apply the outfit explicitly on every peer.
		var dresser = clone.GetComponent<Dresser>( true );
		if ( dresser != null )
			dresser.Apply();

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
				Log.Warning( $"Pill '{def.Id}': could not load clips '{def.IdleClip}' / '{def.MoveClip}' from '{basePath}'." );
				return;
			}

			var builder = Graph.Builder;
			if ( skeleton != null ) builder.WithSkeleton( skeleton );

			var speed = builder.FloatParameter( "speed", 0f, 1f );
			var idleNode = builder.Clip( idle, new GraphBuilder.ClipSettings { Looping = true } );
			var moveNode = builder.Clip( move, new GraphBuilder.ClipSettings { Looping = true } );
			var pose = builder.Blend( idleNode, moveNode, speed );

			_clipGraph = builder.Create( pose, "pill_" + def.Id );
			renderer.Animation.Graph = _clipGraph;
			renderer.UseAnimGraph = true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Pill '{def.Id}': could not build animation graph: {e.Message}" );
		}
	}

	protected override void OnUpdate()
	{
		var current = ActivePillId;
		if ( current == null ) current = "";

		if ( current != _presentedPillId )
			ApplyPresentation();

		if ( !IsProxy && Input.Pressed( "attack1" ) )
			RequestAttack();

		if ( _clipGraph == null || !_puppetRenderer.IsValid() ) return;

		var def = _activeDef;
		if ( def == null ) return;

		var horizontal = Controller.Velocity.WithZ( 0f ).Length;
		var speed = Math.Clamp( horizontal / MathF.Max( 1f, def.MoveClipSpeed ), 0f, 1f );
		_puppetRenderer.Animation.Parameters.TrySet( "speed", speed );
	}
}
