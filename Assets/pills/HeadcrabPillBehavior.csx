using Sandbox.Animation;

/// <summary>Headcrab-specific leap attack, bite, animation and sounds.</summary>
public sealed class HeadcrabPillBehavior : PillBehavior
{
	const float LungeForward = 200f;
	const float LungeUp = 300f;
	const float BiteDamage = 60f;
	const float LeapTimeout = 2.5f;
	const string LeapClip = "jumpattack_broadcast";
	const string MorphSound = "mount://gmod/sounds/events/k_lab.headcrabalert.sound";
	const string JumpSound = "mount://gmod/sounds/events/npc_headcrab.attack.sound";
	const string BiteSound = "mount://gmod/sounds/events/npc_headcrab.bite.sound";

	bool _canBite;
	bool _localLeapActive;
	bool _localLeftGround;
	bool _hostLeftGround;
	bool _wasAirborne;
	bool _clearLeapReset;
	TimeSince _leapStart;
	Graph _attackGraph;
	SkinnedModelRenderer _graphRenderer;

	protected override void OnPillActivated()
	{
		if ( Networking.IsHost )
			PlaySound( MorphSound );
	}

	protected override void OnPillDeactivated()
	{
		_canBite = false;
		_localLeapActive = false;
		DisposeAttackGraph();
	}

	protected override void OnPillUpdate()
	{
		if ( IsOwner )
			UpdateOwnerLanding();

		UpdateAttackAnimation();
	}

	protected override void OnPillFixedUpdate()
	{
		if ( !Networking.IsHost || !_canBite )
			return;

		if ( _leapStart > LeapTimeout )
		{
			_canBite = false;
			return;
		}

		if ( Controller.IsOnGround )
		{
			if ( _hostLeftGround )
				_canBite = false;

			return;
		}

		_hostLeftGround = true;
		TryBite();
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
			PlaySound( JumpSound );
		}
		else if ( action == "landed" )
		{
			_canBite = false;
		}
	}

	protected override void OnPillInput( string input )
	{
		if ( input != "jump" || !Controller.IsOnGround || _localLeapActive )
			return;

		var forward = Rotation.FromYaw( Controller.EyeAngles.yaw ).Forward;
		Controller.Jump( forward * LungeForward + Vector3.Up * LungeUp );

		_localLeapActive = true;
		_localLeftGround = false;
		RequestAction( "lunge" );
	}

	void UpdateOwnerLanding()
	{
		if ( !_localLeapActive )
			return;

		if ( !Controller.IsOnGround )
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

	void TryBite()
	{
		var playerPosition = Controller.Body.IsValid() ? Controller.Body.WorldPosition : Player.WorldPosition;
		var eyePos = playerPosition + Vector3.Up * MathF.Max( 8f, Controller.BodyHeight * 0.6f );
		var direction = Controller.EyeAngles.ToRotation().Forward;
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
		var horizontalSpeed = Controller.Velocity.WithZ( 0f ).Length;
		var moveClipSpeed = definition != null ? definition.MoveClipSpeed : 100f;
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( "speed", Math.Clamp( horizontalSpeed / MathF.Max( 1f, moveClipSpeed ), 0f, 1f ) );

		var airborne = !Controller.IsOnGround;
		if ( airborne && !_wasAirborne )
		{
			parameters.TrySet( "leap_reset", true );
			_clearLeapReset = true;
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
			var skeleton = Skeleton.Load( basePath + "/skeleton.skel" );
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
