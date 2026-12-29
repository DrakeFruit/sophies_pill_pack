using Sandbox.Movement;

/// <summary>
/// Seagull flight: Bloodsigil's crow noclip mode. Same speeds, smoothing, rigidbody behaviour and
/// body rotation. Derives from MoveModeWalk (rather than plain MoveMode) only because Breen cannot
/// declare the `in SceneTraceResult` parameter to override IsStandableSurface; it overrides every
/// movement/physics hook back to Bloodsigil's noclip behaviour.
/// </summary>
[Icon( "flight" )]
[Group( "Movement" )]
[Title( "MoveMode - Seagull Flight" )]
public sealed class SeagullFlightMoveMode : MoveModeWalk
{
	[Property] public bool EnableCollision { get; set; } = false;

	[Property, Group( "Movement" )] public float FlyingWalkSpeed { get; set; } = 400f;
	[Property, Group( "Movement" )] public float FlyingRunSpeed { get; set; } = 800f;
	[Property, Group( "Movement" )] public float AscendSpeed { get; set; } = 300f;
	[Property, Group( "Movement" )] public float DescendSpeed { get; set; } = 300f;

	// GroundAngle, StepUpHeight and StepDownHeight are inherited from MoveModeWalk.

	public override int Score( PlayerController controller )
	{
		return controller.IsOnGround ? -1 : 25;
	}

	public override bool AllowGrounding => true;
	public override bool AllowFalling => true;

	float _savedGravityScale = 1f;

	public override void AddVelocity()
	{
		Rigidbody body = this.Controller.Body;
		Vector3 wishVelocity = this.Controller.WishVelocity;
		if ( !wishVelocity.IsNearZeroLength )
		{
			float z = body.Velocity.z;
			Vector3 vector = body.Velocity;
			float length = vector.Length;
			float num2 = MathF.Max( wishVelocity.Length, length );
			vector = vector.AddClamped( wishVelocity * 1f, wishVelocity.Length );

			if ( vector.Length > num2 )
			{
				vector = vector.Normal * num2;
			}
			if ( this.Controller.IsOnGround )
			{
				vector.z = z;
			}

			body.Velocity = vector;
		}
	}

	protected override void OnUpdateAnimatorState( SkinnedModelRenderer renderer )
	{
		if ( renderer.IsValid() )
			renderer.Animation.Parameters.TrySet( "b_noclip", true );
	}

	public override void OnModeBegin()
	{
		this.Controller.IsClimbing = true;
		var body = this.Controller.Body;
		if ( body.IsValid() )
		{
			_savedGravityScale = body.GravityScale;
			body.Gravity = false;
			body.GravityScale = 0f;
		}
	}

	public override void OnModeEnd( MoveMode next )
	{
		base.OnModeEnd( next );
		this.Controller.IsClimbing = false;
		var body = this.Controller.Body;
		if ( body.IsValid() )
		{
			body.Velocity = body.Velocity.ClampLength( this.Controller.RunSpeed );
			body.Tags.Set( "noclip", false );
			body.GravityScale = _savedGravityScale;
		}
		if ( this.Controller.Renderer.IsValid() )
			this.Controller.Renderer.Animation.Parameters.TrySet( "b_noclip", false );
	}

	public override void PrePhysicsStep()
	{
		// Do not call MoveModeWalk.PrePhysicsStep: flight uses Bloodsigil's noclip stepping only.
		if ( StepUpHeight > 0f )
		{
			TrySteppingUp( StepUpHeight );
		}
	}

	public override void PostPhysicsStep()
	{
		// Do not call MoveModeWalk.PostPhysicsStep: flight uses Bloodsigil's noclip grounding only.
		if ( StepDownHeight > 0f )
		{
			StickToGround( StepDownHeight );
		}
	}

	Vector3.SmoothDamped smoothedMovement;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		eyes = eyes.Angles();
		var upDown =
			  (Input.Down( "jump" ) ? Vector3.Up : Vector3.Zero)
			+ (Input.Down( "duck" ) ? Vector3.Down : Vector3.Zero);
		input = input.ClampLength( 1f );

		Vector3 moveDir = (eyes * input) + upDown;
		bool isRunning = Input.Down( this.Controller.AltMoveButton );
		if ( this.Controller.RunByDefault )
		{
			isRunning = !isRunning;
		}

		float horizontalSpeed = isRunning ? FlyingRunSpeed : FlyingWalkSpeed;

		if ( moveDir.IsNearlyZero( 0.1f ) ) moveDir = 0f;
		else smoothedMovement.Current = moveDir.Normal * smoothedMovement.Current.Length;

		var target = (moveDir.WithZ( 0 ) * horizontalSpeed) +
					 Vector3.Zero.WithZ( moveDir.z > 0 ? moveDir.z * AscendSpeed : moveDir.z * DescendSpeed );
		smoothedMovement.Target = target;
		smoothedMovement.SmoothTime = smoothedMovement.Target.Length < smoothedMovement.Current.Length
			? this.Controller.DeaccelerationTime
			: this.Controller.AccelerationTime;

		smoothedMovement.Update( Time.Delta );
		if ( smoothedMovement.Current.IsNearlyZero( 0.01f ) ) smoothedMovement.Current = 0f;

		return smoothedMovement.Current;
	}

	protected override void OnRotateRenderBody( SkinnedModelRenderer renderer )
	{
		var velocity = this.Controller.WishVelocity;

		if ( velocity.Length > 10 )
		{
			var targetRotation = ClampedLookRotation( velocity.Normal, renderer.WorldRotation );
			renderer.WorldRotation = Rotation.Slerp( renderer.WorldRotation, targetRotation,
				Time.Delta * 2.0f * this.Controller.RotationSpeed * velocity.Length.Remap( 0, 100 ) );
		}
		else
		{
			var forward = renderer.WorldRotation.Forward;
			var target = new Vector3( forward.x, forward.y, 0 ).Normal;

			var rotation = Rotation.LookAt( target, Vector3.Up );
			renderer.WorldRotation = Rotation.Slerp( renderer.WorldRotation, rotation,
				Time.Delta * 2.0f * this.Controller.RotationSpeed * 0.5f );
		}
	}

	// Rotation.LookAt flips 180 degrees when the direction is parallel to up, so limit pitch to +-89 degrees.
	// When the movement direction is vertical, keep the body's current horizontal facing.
	static Rotation ClampedLookRotation( Vector3 direction, Rotation fallback )
	{
		var maxZ = MathF.Sin( MathF.PI * 0.5f * (89f / 90f) );
		var z = Math.Clamp( direction.z, -maxZ, maxZ );

		var flat = direction.WithZ( 0f );
		if ( flat.Length < 0.0001f )
		{
			var forward = fallback.Forward;
			flat = new Vector3( forward.x, forward.y, 0f );
			if ( flat.Length < 0.0001f ) flat = new Vector3( 1f, 0f, 0f );
		}

		flat = flat.Normal;
		var horizontal = MathF.Sqrt( MathF.Max( 0f, 1f - z * z ) );
		var clamped = new Vector3( flat.x * horizontal, flat.y * horizontal, z );
		return Rotation.LookAt( clamped, Vector3.Up );
	}

	public override void UpdateRigidBody( Rigidbody body )
	{
		// Same net result as Bloodsigil's NoclipMoveMode.UpdateRigidBody (which builds on MoveMode's),
		// without MoveModeWalk's ground friction and physics-step side effects.
		body.Gravity = false;
		body.LinearDamping = 5f;
		body.AngularDamping = 1f;

		// The engine still runs MoveModeWalk's internal Begin/FinishPhysicsStep on this active mode,
		// which apply half-gravity each when airborne. Zero gravity scale cancels them so flight stays
		// gravity-free exactly like Bloodsigil's plain MoveMode noclip.
		body.GravityScale = 0f;

		body.Tags.Set( "noclip", !EnableCollision );
	}
}
