using Sandbox.Animation;

/// <summary>
/// Pigeon behavior: peck attack (1 damage), coo, and the pigeon's animation. Flight and ground movement are
/// MoveModes on the pigeon prefab, so this only handles what the pigeon does with its beak and voice.
/// </summary>
public sealed class PigeonPillBehavior : PillBehavior
{
	static readonly string[] CooSounds =
	{
		"mount://hl2/sound/ambient/creatures/pigeon_idle1.wav",
		"mount://hl2/sound/ambient/creatures/pigeon_idle2.wav",
		"mount://hl2/sound/ambient/creatures/pigeon_idle3.wav",
		"mount://hl2/sound/ambient/creatures/pigeon_idle4.wav",
	};

	const float PeckDamage = 1f;
	const float PeckRange = 75f;
	const float PeckCooldown = 1.0f;
	const float CooCooldown = 1.0f;

	// Clips in mount://hl2/models/pigeon.mdl.vmdl (lookups are case-insensitive).
	const string IdleClip = "Idle01";
	const string WalkClip = "Walk";
	const string FlyClip = "Fly01";

	TimeSince _lastPeck;
	TimeSince _lastCoo;
	Graph _graph;
	SkinnedModelRenderer _graphRenderer;

	protected override void OnPillActivated()
	{
		_lastPeck = PeckCooldown;
		_lastCoo = CooCooldown;
	}

	protected override void OnPillDeactivated()
	{
		DisposeGraph();
	}

	protected override void OnPillUpdate()
	{
		UpdateAnimation();

		if ( !IsOwner ) return;

		if ( Input.Pressed( "attack1" ) && _lastPeck >= PeckCooldown )
		{
			_lastPeck = 0f;
			RequestAction( "peck" );
		}

		if ( Input.Pressed( "attack2" ) && _lastCoo >= CooCooldown )
		{
			_lastCoo = 0f;
			RequestAction( "coo" );
		}
	}

	protected override void OnPillAction( string action )
	{
		if ( !Networking.IsHost ) return;

		if ( action == "peck" )
			DoPeck();
		else if ( action == "coo" )
			PlaySound( CooSounds[Random.Shared.Next( 0, CooSounds.Length )] );
	}

	void DoPeck()
	{
		var eye = PillController.IsValid() ? PillController.EyeTransform : WorldTransform;
		var from = eye.Position;
		var to = from + eye.Forward * PeckRange;

		var tr = Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "trigger", "playercontroller" )
			.UseHitboxes()
			.Run();

		if ( !tr.Hit ) return;

		var damage = new DamageInfo();
		damage.Damage = PeckDamage;
		damage.Attacker = GameObject;
		damage.Weapon = GameObject;
		damage.Position = tr.HitPosition;
		damage.Origin = from;
		damage.Shape = tr.Shape;

		var damageable = tr.GameObject?.Components.Get<IDamageable>( FindMode.EverythingInSelfAndAncestors );
		damageable?.OnDamage( damage );
	}

	// Ground vs flight and walk speed are driven here; the MoveModes decide where the pigeon actually goes.
	void UpdateAnimation()
	{
		var renderer = PuppetRenderer;
		if ( !renderer.IsValid() || renderer.Model == null || !renderer.Model.IsValid ) return;

		if ( _graphRenderer != renderer )
		{
			DisposeGraph();
			BuildGraph( renderer );
		}

		if ( _graph == null || !PillController.IsValid() ) return;

		var horizontal = PillController.Velocity.WithZ( 0f ).Length;
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( "speed", Math.Clamp( horizontal / MathF.Max( 1f, PillController.WalkSpeed ), 0f, 1f ) );
		parameters.TrySet( "fly", PillController.IsOnGround ? 0f : 1f );
	}

	void BuildGraph( SkinnedModelRenderer renderer )
	{
		_graphRenderer = renderer;

		try
		{
			var basePath = renderer.Model.ResourcePath;
			var skeleton = Skeleton.Load( basePath + "/skeleton.skel" ) ?? Skeleton.Load( basePath + "/npc.skel" );
			var idle = Clip.Load( basePath + "/" + IdleClip + ".anim" );
			var walk = Clip.Load( basePath + "/" + WalkClip + ".anim" );
			var fly = Clip.Load( basePath + "/" + FlyClip + ".anim" );

			if ( idle == null || walk == null || fly == null )
			{
				Log.Warning( $"Pigeon pill: couldn't load clips from '{basePath}'." );
				return;
			}

			var builder = Graph.Builder;
			if ( skeleton != null ) builder.WithSkeleton( skeleton );

			var speed = builder.FloatParameter( "speed", 0f, 1f );
			var fly01 = builder.FloatParameter( "fly", 0f, 1f );

			var idleNode = builder.Clip( idle, new GraphBuilder.ClipSettings { Looping = true } );
			var walkNode = builder.Clip( walk, new GraphBuilder.ClipSettings { Looping = true } );
			var flyNode = builder.Clip( fly, new GraphBuilder.ClipSettings { Looping = true } );

			var ground = builder.Blend( idleNode, walkNode, speed );
			var pose = builder.Blend( ground, flyNode, fly01 );

			_graph = builder.Create( pose, "pill_pigeon" );
			Pill.SetPuppetAnimationGraph( _graph );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Pigeon pill: couldn't build animation graph: {e.Message}" );
		}
	}

	void DisposeGraph()
	{
		if ( _graph != null )
		{
			_graph.Dispose();
			_graph = null;
		}

		_graphRenderer = null;
	}
}
