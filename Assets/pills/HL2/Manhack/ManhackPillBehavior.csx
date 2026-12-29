using Sandbox.Animation;

/// <summary>
/// Manhack behavior: spinning blades, engine/blade loops, a slice attack and the manhack's fly
/// animation. Movement is a flight MoveMode on the prefab.
/// </summary>
public sealed class ManhackPillBehavior : PillBehavior
{
	const float SliceDamage = 20f;
	const float SliceCooldown = 0.3f;
	const float SliceReach = 7f;
	const float SliceSweep = 4f;
	const float AlertCooldown = 1.5f;
	const float HurtSoundCooldown = 0.35f;
	const float GrindInterval = 0.2f;
	const float WallStunDuration = 0.25f;
	const float BounceSpeed = 600f;
	const float BodyCenterHeight = 14f;

	// Clips in mount://hl2/models/manhack.mdl.vmdl.
	const string FlyClip = "fly";

	const string EngineLoop1Path = "mount://hl2/sound/npc/manhack/mh_engine_loop1.wav";
	const string EngineLoop2Path = "mount://hl2/sound/npc/manhack/mh_engine_loop2.wav";
	const string BladeLoopPath = "mount://hl2/sound/npc/manhack/mh_blade_loop1.wav";
	const string SnickSound = "mount://hl2/sound/npc/manhack/mh_blade_snick1.wav";
	const string BatSound = "mount://hl2/sound/npc/manhack/bat_away.wav";
	const string DieSound = "mount://hl2/sound/npc/manhack/gib.wav";
	const string AlertSound = "mount://hl2/sound/ambient/alarms/manhack_alert_pass1.wav";

	static readonly string[] FleshSounds =
	{
		"mount://hl2/sound/npc/manhack/grind_flesh1.wav",
		"mount://hl2/sound/npc/manhack/grind_flesh2.wav",
		"mount://hl2/sound/npc/manhack/grind_flesh3.wav",
	};

	static readonly string[] GrindSounds =
	{
		"mount://hl2/sound/npc/manhack/grind1.wav",
		"mount://hl2/sound/npc/manhack/grind2.wav",
		"mount://hl2/sound/npc/manhack/grind3.wav",
		"mount://hl2/sound/npc/manhack/grind4.wav",
		"mount://hl2/sound/npc/manhack/grind5.wav",
	};

	TimeSince _lastSlice;
	TimeSince _lastAlert = 10f;
	TimeSince _lastHurtSound = 10f;
	TimeSince _lastGrind = 10f;
	TimeSince _stunTime;
	TimeSince _spinUp;
	bool _controlsLocked;
	bool _savedUseInputControls = true;
	Graph _graph;
	SkinnedModelRenderer _graphRenderer;
	SoundHandle _engine1, _engine2, _blades;
	SoundFile _engine1File, _engine2File, _bladesFile;
	bool _bodyGroupsSet;

	protected override void OnPillActivated()
	{
		_lastSlice = SliceCooldown;
		_spinUp = 0f;
	}

	protected override void OnPillDeactivated()
	{
		UnlockControls();
		StopLoops();
		DisposeGraph();
	}

	protected override void OnPillUpdate()
	{
		UpdateAnimation();
		EnsureLoops();
		UpdateLoopPitch();
		UpdateWallStun();
		CheckWallContact();

		if ( !IsOwner ) return;

		if ( Input.Pressed( "attack2" ) && _lastAlert >= AlertCooldown )
		{
			_lastAlert = 0f;
			RequestAction( "alert" );
		}
	}

	protected override void OnPillDamaged( PlayerDamageParams damage )
	{
		if ( !Networking.IsHost || _lastHurtSound < HurtSoundCooldown ) return;
		_lastHurtSound = 0f;
		PlaySound( BatSound );
	}

	protected override void OnPillDied()
	{
		StopLoops();
		if ( Networking.IsHost )
			PlaySound( DieSound );
	}

	protected override void OnPillAction( string action )
	{
		if ( !Networking.IsHost ) return;

		if ( action == "slice" )
			PlaySound( RandomSound( FleshSounds ) );
		else if ( action == "alert" )
			PlaySound( AlertSound );
		else if ( action == "grind" )
			PlaySound( RandomSound( GrindSounds ) );
	}

	void CheckWallContact()
	{
		if ( !IsOwner || !PillController.IsValid() ) return;
		if ( _lastGrind < GrindInterval ) return;

		var velocity = PillController.Velocity;
		var wish = PillController.WishVelocity;

		var direction = velocity.Length > 40f ? velocity.Normal
			: wish.Length > 40f ? wish.Normal
			: Vector3.Zero;
		if ( direction.Length < 0.1f ) return;

		var center = PillController.WorldPosition + Vector3.Up * BodyCenterHeight;
		var tr = Scene.Trace.Sphere( SliceReach, center, center + direction * SliceSweep )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();

		if ( !tr.Hit ) return;

		var normal = tr.Normal;
		var damageable = tr.GameObject?.Components.Get<IDamageable>( FindMode.EverythingInSelfAndAncestors );
		var isCharacter = damageable is Sandbox.Npcs.BaseNpc || damageable is Player;

		if ( isCharacter )
		{
			if ( direction.Dot( normal ) > 0.1f ) return;
		}
		else
		{
			// HL2 manhack only grinds near-vertical walls (|up dot normal| < 0.25).
			if ( MathF.Abs( normal.z ) >= 0.25f ) return;
			if ( direction.Dot( normal ) > -0.2f ) return;
			if ( damageable != null && !(damageable is Prop) ) return;
		}

		_lastGrind = 0f;

		var incoming = velocity.Length > 40f ? velocity : wish;
		var reflected = incoming - normal * (2f * incoming.Dot( normal ));
		if ( reflected.Length < 0.1f )
			reflected = normal;
		var bounceSpeed = MathF.Max( BounceSpeed, incoming.Length );

		var body = PillController.Body;
		if ( body.IsValid() )
			body.Velocity = reflected.Normal * bounceSpeed;

		LockControls();

		// The owner is also the simulating peer, so bounce + sparks/damage happen here and the
		// host broadcasts the contact sound to everyone.
		if ( isCharacter )
		{
			if ( _lastSlice >= SliceCooldown )
			{
				_lastSlice = 0f;

				var damage = new DamageInfo();
				damage.Damage = SliceDamage;
				damage.Attacker = GameObject;
				damage.Weapon = GameObject;
				damage.Position = tr.HitPosition;
				damage.Origin = center;
				damage.Shape = tr.Shape;
				damage.Tags.Add( "melee" );
				damageable.OnDamage( damage );
			}

			RequestAction( "slice" );
		}
		else
		{
			SpawnWallSparks( tr.HitPosition + normal * 2f, normal, direction );
			RequestAction( "grind" );
		}
	}

	void UpdateWallStun()
	{
		if ( !_controlsLocked ) return;

		// Player.OnControl writes UseInputControls from its move event every frame, so keep
		// forcing it off for the duration of the stun.
		if ( PillController.IsValid() && PillController.UseInputControls )
			PillController.UseInputControls = false;

		if ( _stunTime >= WallStunDuration )
			UnlockControls();
	}

	void LockControls()
	{
		_stunTime = 0f;
		if ( !_controlsLocked && PillController.IsValid() )
		{
			_controlsLocked = true;
			_savedUseInputControls = PillController.UseInputControls;
			PillController.UseInputControls = false;
		}

		var mode = GameObject.Components.Get<ManhackFlightMoveMode>();
		if ( mode != null )
			mode.ControlsLocked = true;
	}

	void UnlockControls()
	{
		if ( _controlsLocked )
		{
			_controlsLocked = false;
			if ( PillController.IsValid() )
				PillController.UseInputControls = _savedUseInputControls;
		}

		var mode = GameObject.Components.Get<ManhackFlightMoveMode>();
		if ( mode != null )
			mode.ControlsLocked = false;
	}

	void SpawnWallSparks( Vector3 position, Vector3 normal, Vector3 incoming )
	{
		if ( Networking.IsDedicatedServer ) return;

		try
		{
			// HL2 SparkDirection: halfway between the surface normal and the flight direction.
			var heading = incoming.Length > 0.1f ? incoming.Normal : normal;
			var sparkDirection = normal + heading;
			if ( sparkDirection.Length < 0.1f ) sparkDirection = normal;
			sparkDirection = sparkDirection.Normal;

			for ( var i = 0; i < 12; i++ )
			{
				var spread = new Vector3(
					Game.Random.Float( -1f, 1f ),
					Game.Random.Float( -1f, 1f ),
					Game.Random.Float( -0.3f, 1f ) );
				var dir = (sparkDirection + spread * 0.75f).Normal;
				var speed = Game.Random.Float( 180f, 420f );
				Source1.Tracer.Create( "effects/spark", position, dir, speed * 0.09f, speed * 0.04f,
					Game.Random.Float( 1.5f, 2.5f ), speed, "hl2" );
			}

			var flareGo = new GameObject( true, "Manhack Sparks" );
			flareGo.NetworkMode = NetworkMode.Never;
			flareGo.WorldPosition = position;

			var burst = flareGo.Components.Create<Source1.SpriteBurst>();
			if ( burst != null )
			{
				var flare = burst.Add( "effects/yellowflare", "hl2", 0f, Game.Random.Float( 4f, 7f ),
					new Color( 1f, 0.78f, 0.35f, 1f ), 0.18f );
				if ( flare != null )
					burst.FadeTo( flare, 0f, new Color( 1f, 0.35f, 0.08f, 1f ) );
			}
			else
			{
				flareGo.Destroy();
			}
		}
		catch
		{
			// Effects are cosmetic; never let them break movement.
		}
	}

	static string RandomSound( string[] sounds )
	{
		return sounds[Random.Shared.Next( 0, sounds.Length )];
	}

	void UpdateAnimation()
	{
		var renderer = PuppetRenderer;
		if ( !renderer.IsValid() || renderer.Model == null || !renderer.Model.IsValid ) return;

		if ( !_bodyGroupsSet )
		{
			try
			{
				renderer.SetBodyGroup( "Blade", 0 );
				renderer.SetBodyGroup( "BladeBlur", 1 );
				_bodyGroupsSet = true;
			}
			catch
			{
				_bodyGroupsSet = true;
			}
		}

		if ( _graphRenderer != renderer )
		{
			DisposeGraph();
			BuildGraph( renderer );
		}
	}

	void BuildGraph( SkinnedModelRenderer renderer )
	{
		_graphRenderer = renderer;

		try
		{
			var basePath = renderer.Model.ResourcePath;
			var skeleton = Skeleton.Load( basePath + "/skeleton.skel" ) ?? Skeleton.Load( basePath + "/npc.skel" );
			var fly = Clip.Load( basePath + "/" + FlyClip + ".anim" );

			if ( fly == null )
			{
				Log.Warning( $"Manhack pill: couldn't load clip '{FlyClip}' from '{basePath}'." );
				return;
			}

			var builder = Graph.Builder;
			if ( skeleton != null ) builder.WithSkeleton( skeleton );

			var flyNode = builder.Clip( fly, new GraphBuilder.ClipSettings { Looping = true } );
			_graph = builder.Create( flyNode, "pill_manhack" );
			Pill.SetPuppetAnimationGraph( _graph );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Manhack pill: couldn't build animation graph: {e.Message}" );
		}
	}

	void EnsureLoops()
	{
		if ( Networking.IsDedicatedServer ) return;

		var pillBody = Pill.IsValid() ? Pill.PillBody : null;
		if ( pillBody == null || !pillBody.IsValid() ) return;

		if ( _engine1File == null ) _engine1File = LoadSoundFile( EngineLoop1Path );
		if ( _engine2File == null ) _engine2File = LoadSoundFile( EngineLoop2Path );
		if ( _bladesFile == null ) _bladesFile = LoadSoundFile( BladeLoopPath );

		if ( !_engine1.IsValid() || !_engine1.IsPlaying )
			_engine1 = StartLoop( pillBody, _engine1File, 0.55f, 1f );
		if ( !_engine2.IsValid() || !_engine2.IsPlaying )
			_engine2 = StartLoop( pillBody, _engine2File, 0.35f, 0.9f );
		if ( !_blades.IsValid() || !_blades.IsPlaying )
			_blades = StartLoop( pillBody, _bladesFile, 0.4f, 1f );
	}

	static SoundFile LoadSoundFile( string path )
	{
		var filePath = path.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) ? path + ".vsnd" : path;
		return SoundFile.Load( filePath );
	}

	SoundHandle StartLoop( GameObject pillBody, SoundFile file, float volume, float pitch )
	{
		if ( file == null || !file.IsValidForPlayback ) return default;

		var handle = Sound.PlayFile( file );
		if ( !handle.IsValid() ) return default;

		handle.Volume = volume;
		handle.Pitch = pitch;
		handle.Distance = 900f;
		handle.Parent = pillBody;
		handle.FollowParent = true;
		handle.LocalTransform = new Transform( Vector3.Up * 16f );
		return handle;
	}

	void UpdateLoopPitch()
	{
		if ( Networking.IsDedicatedServer ) return;

		// HL2 spools the engine up over 2 seconds to 0.7 volume.
		var volume = 0.7f * Math.Clamp( (float)_spinUp / 2f, 0f, 1f );
		var speed = PillController.IsValid() ? PillController.Velocity.Length : 0f;
		var t = Math.Clamp( speed / 520f, 0f, 1f );
		if ( _engine1.IsValid() ) { _engine1.Volume = volume; _engine1.Pitch = 1f + t * 0.25f; }
		if ( _engine2.IsValid() ) { _engine2.Volume = volume; _engine2.Pitch = 0.85f + t * 0.35f; }
		if ( _blades.IsValid() ) { _blades.Volume = volume; _blades.Pitch = 1f + t * 0.45f; }
	}

	void StopLoops()
	{
		if ( _engine1.IsValid() ) _engine1.Stop();
		if ( _engine2.IsValid() ) _engine2.Stop();
		if ( _blades.IsValid() ) _blades.Stop();
		_engine1 = default;
		_engine2 = default;
		_blades = default;
	}

	void DisposeGraph()
	{
		if ( _graph != null )
		{
			_graph.Dispose();
			_graph = null;
		}

		_graphRenderer = null;
		_bodyGroupsSet = false;
	}
}
