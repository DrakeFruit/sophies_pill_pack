using Sandbox.Animation;

/// <summary>Headcrab-specific leap attack, bite, animation and sounds.</summary>
public sealed class HeadcrabPillBehavior : PillBehavior
{
	const float LeapRange = 500f;
	const float ForwardLeapSpeed = 500f;
	const float MaxLeapSpeed = 650f;
	const float MinLeapRise = 16f;
	const float BiteDamage = 60f;
	const float LeapTimeout = 2.5f;
	const float LeapCooldown = 3f;
	const string LeapClip = "jump";

	static readonly string[] IdleSounds =
	{
		"mount://hl1/valve/sound/headcrab/hc_idle1.wav",
		"mount://hl1/valve/sound/headcrab/hc_idle2.wav",
		"mount://hl1/valve/sound/headcrab/hc_idle3.wav"
	};

	static readonly string[] PainSounds =
	{
		"mount://hl1/valve/sound/headcrab/hc_pain1.wav",
		"mount://hl1/valve/sound/headcrab/hc_pain2.wav",
		"mount://hl1/valve/sound/headcrab/hc_pain3.wav"
	};

	static readonly string[] AttackSounds =
	{
		"mount://hl1/valve/sound/headcrab/hc_attack1.wav",
		"mount://hl1/valve/sound/headcrab/hc_attack2.wav",
		"mount://hl1/valve/sound/headcrab/hc_attack3.wav"
	};

	static readonly string[] DeathSounds =
	{
		"mount://hl1/valve/sound/headcrab/hc_die1.wav",
		"mount://hl1/valve/sound/headcrab/hc_die2.wav"
	};

	const string AlertSound = "mount://hl1/valve/sound/headcrab/hc_alert1.wav";
	const string BiteSound = "mount://hl1/valve/sound/headcrab/hc_headbite.wav";

	bool _canBite;
	bool _localLeapActive;
	bool _localLeftGround;
	bool _hostLeftGround;
	bool _wasAirborne;
	bool _clearLeapReset;
	TimeSince _leapStart;
	TimeSince _lastIdleSoundCheck;
	TimeSince _lastLeapTime;
	Graph _attackGraph;
	SkinnedModelRenderer _graphRenderer;

	protected override void OnPillActivated()
	{
		_lastLeapTime = LeapCooldown;
		if ( Networking.IsHost )
			PlaySound( AlertSound );
	}

	protected override void OnPillDeactivated()
	{
		_canBite = false;
		_localLeapActive = false;
		DisposeAttackGraph();
	}

	protected override void OnPillUpdate()
	{
		UpdateIdleSounds();

		if ( IsOwner )
			UpdateOwnerLanding();

		UpdateAttackAnimation();
	}

	protected override void OnPillFixedUpdate()
	{
		if ( !Networking.IsHost || !_canBite )
			return;

		if ( !PillController.IsOnGround )
			_hostLeftGround = true;

		if ( _leapStart > LeapTimeout )
		{
			_canBite = false;
			return;
		}

		if ( PillController.IsOnGround )
		{
			if ( _hostLeftGround )
				_canBite = false;

			return;
		}

		_hostLeftGround = true;
		TryBite();
	}

	protected override void OnPillDamaged( PlayerDamageParams damage )
	{
		if ( Networking.IsHost )
			PlaySound( RandomSound( PainSounds ) );
	}

	protected override void OnPillDied()
	{
		if ( Networking.IsHost )
			PlaySound( RandomSound( DeathSounds ) );
	}

	protected override void OnPillAction( string action )
	{
		if ( !Networking.IsHost )
			return;

		if ( action == "lunge" )
		{
			if ( _canBite )
				return;

			_canBite = true;
			_hostLeftGround = false;
			_leapStart = 0f;
			PlaySound( AttackSounds[0] );
		}
		else if ( action == "landed" )
		{
			_canBite = false;
		}
	}

	protected override void OnPillInput( string input )
	{
		if ( input != "jump" || !PillController.IsOnGround || _localLeapActive || _lastLeapTime < LeapCooldown )
			return;

		PillController.Jump( CalculateLeapVelocity() );
		_lastLeapTime = 0f;

		_localLeapActive = true;
		_localLeftGround = false;
		RequestAction( "lunge" );
	}

	Vector3 CalculateLeapVelocity()
	{
		var origin = PillController.WorldPosition;
		var target = FindLeapTarget();
		if ( target.IsValid() )
		{
			// HL1 solves a ballistic arc to the target's eye, then caps total launch speed.
			var gravity = MathF.Max( -Scene.PhysicsWorld.Gravity.z, 1f );
			var offset = GetTargetEyePosition( target ) - origin;
			var riseSpeed = MathF.Sqrt( 2f * gravity * MathF.Max( offset.z, MinLeapRise ) );
			var velocity = ( offset * ( gravity / riseSpeed ) ).WithZ( riseSpeed );
			if ( velocity.Length > MaxLeapSpeed )
				velocity = velocity.Normal * MaxLeapSpeed;
			return velocity;
		}

		// HL1 no-target fallback: forward with a small upward component so the leap leaves the ground.
		var forward = Rotation.FromYaw( PillController.EyeAngles.yaw ).Forward;
		return forward.WithZ( .75f ).Normal * ForwardLeapSpeed;
	}

	GameObject FindLeapTarget()
	{
		var eyePosition = PillController.EyePosition;
		var forward = PillController.EyeAngles.ToRotation().Forward;
		var trace = Scene.Trace.Ray( eyePosition, eyePosition + forward * LeapRange )
			.IgnoreGameObjectHierarchy( Pill.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();

		if ( !trace.Hit || !trace.GameObject.IsValid() )
			return null;

		var damageable = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( damageable == null )
			return null;

		var component = damageable as Component;
		return component != null && component.GameObject.IsValid() ? component.GameObject : null;
	}

	Vector3 GetTargetEyePosition( GameObject target )
	{
		var targetController = target.GetComponentInParent<PlayerController>();
		if ( targetController.IsValid() )
			return targetController.WorldPosition + Vector3.Up * ( targetController.CurrentHeight - targetController.EyeDistanceFromTop );

		var targetNpc = target.GetComponentInParent<Sandbox.Npcs.BaseNpc>();
		if ( targetNpc.IsValid() )
			return targetNpc.EyePosition;

		var targetRenderer = target.GetComponentInChildren<SkinnedModelRenderer>();
		if ( targetRenderer.IsValid() )
		{
			var eyes = targetRenderer.GetAttachment( "eyes" );
			if ( eyes.HasValue )
				return eyes.Value.Position;
		}

		return target.GetBounds().Center;
	}

	void UpdateOwnerLanding()
	{
		if ( !_localLeapActive )
			return;

		if ( !PillController.IsOnGround )
		{
			_localLeftGround = true;
		}
		else if ( _localLeftGround )
		{
			_localLeapActive = false;
			_localLeftGround = false;
			RequestAction( "landed" );
		}
	}

	void UpdateIdleSounds()
	{
		if ( !Networking.IsHost || !PillController.IsOnGround || _canBite || _localLeapActive || _lastIdleSoundCheck <= 0.1f )
			return;

		_lastIdleSoundCheck = 0f;

		// GoldSrc checks a 0.1 chance against a 0..5 roll during each combat think.
		if ( Random.Shared.Next( 0, 50 ) == 0 )
			PlaySound( RandomSound( IdleSounds ) );
	}

	string RandomSound( string[] sounds )
	{
		return sounds[Random.Shared.Next( 0, sounds.Length )];
	}

	void TryBite()
	{
		var playerPosition = PillController.Body.IsValid() ? PillController.Body.WorldPosition : Player.WorldPosition;
		var eyePos = playerPosition + Vector3.Up * MathF.Max( 8f, PillController.BodyHeight * 0.6f );
		var direction = PillController.EyeAngles.ToRotation().Forward;
		var to = eyePos + direction * 5f + Vector3.Down * 5f;

		var trace = Scene.Trace.Box( new Vector3( 8f, 8f, 8f ), eyePos, to )
			.IgnoreGameObjectHierarchy( Pill.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();

		if ( !trace.Hit || trace.GameObject == null )
			return;

		var damageable = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( damageable == null )
			return;

		_canBite = false;
		PlaySound( BiteSound );

		var info = new DamageInfo( BiteDamage, Pill.GameObject, Pill.GameObject );
		info.Position = trace.HitPosition;
		info.Origin = eyePos;
		info.Tags.Add( "melee" );
		damageable.OnDamage( info );
	}

	void UpdateAttackAnimation()
	{
		var renderer = PuppetRenderer;
		if ( !renderer.IsValid() || renderer.Model == null || !renderer.Model.IsValid )
			return;

		if ( _graphRenderer != renderer )
		{
			DisposeAttackGraph();
			BuildAttackGraph( renderer );
		}

		if ( _attackGraph == null )
			return;

		var definition = Definition;
		var horizontalSpeed = PillController.Velocity.WithZ( 0f ).Length;
		var moveClipSpeed = definition != null ? definition.MoveClipSpeed : 100f;
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( "speed", Math.Clamp( horizontalSpeed / MathF.Max( 1f, moveClipSpeed ), 0f, 1f ) );

		var airborne = !PillController.IsOnGround;
		if ( airborne && !_wasAirborne )
		{
			parameters.TrySet( "leap_reset", true );
			_clearLeapReset = true;

			// HL1's leap animation event sometimes plays a second attack call after attack1.
			if ( Networking.IsHost )
			{
				var attackSound = Random.Shared.Next( 0, AttackSounds.Length );
				if ( attackSound != 0 )
					PlaySound( AttackSounds[attackSound] );
			}
		}
		else if ( _clearLeapReset )
		{
			parameters.TrySet( "leap_reset", false );
			_clearLeapReset = false;
		}

		_wasAirborne = airborne;
		parameters.TrySet( "leap", airborne ? 1f : 0f );
	}

	void BuildAttackGraph( SkinnedModelRenderer renderer )
	{
		_graphRenderer = renderer;

		var definition = Definition;
		if ( definition == null || string.IsNullOrEmpty( definition.IdleClip ) || string.IsNullOrEmpty( definition.MoveClip ) )
			return;

		try
		{
			var basePath = renderer.Model.ResourcePath;
			var skeleton = Skeleton.Load( basePath + "/npc.skel" );
			if ( skeleton == null )
				skeleton = Skeleton.Load( basePath + "/skeleton.skel" );
			var idle = Clip.Load( basePath + "/" + definition.IdleClip.ToLowerInvariant() + ".anim" );
			var move = Clip.Load( basePath + "/" + definition.MoveClip.ToLowerInvariant() + ".anim" );
			var leap = Clip.Load( basePath + "/" + LeapClip.ToLowerInvariant() + ".anim" );

			if ( idle == null || move == null || leap == null )
			{
				Log.Warning( $"Headcrab pill: couldn't load attack animation clips from '{basePath}'." );
				return;
			}

			var builder = Graph.Builder;
			if ( skeleton != null )
				builder.WithSkeleton( skeleton );

			var speed = builder.FloatParameter( "speed", 0f, 1f );
			var leapWeight = builder.FloatParameter( "leap", 0f, 1f );
			var leapReset = builder.BoolParameter( "leap_reset" );

			var idleNode = builder.Clip( idle, new GraphBuilder.ClipSettings { Looping = true } );
			var moveNode = builder.Clip( move, new GraphBuilder.ClipSettings { Looping = true } );
			var locomotion = builder.Blend( idleNode, moveNode, speed );
			var leapNode = builder.Clip( leap, new GraphBuilder.ClipSettings { Looping = false, ResetTime = leapReset } );
			var pose = builder.Blend( locomotion, leapNode, leapWeight );

			_attackGraph = builder.Create( pose, "pill_headcrab_attack" );
			Pill.SetPuppetAnimationGraph( _attackGraph );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Headcrab pill: couldn't build attack animation graph: {e.Message}" );
		}
	}

	void DisposeAttackGraph()
	{
		if ( _attackGraph != null )
		{
			_attackGraph.Dispose();
			_attackGraph = null;
		}

		_graphRenderer = null;
		_wasAirborne = false;
		_clearLeapReset = false;
	}
}
