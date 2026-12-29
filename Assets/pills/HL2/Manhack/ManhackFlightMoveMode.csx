using Sandbox.Movement;

/// <summary>
/// Manhack flight: gravity-free drone movement. Same noclip-style velocity smoothing and body
/// rotation as the seagull's flight mode, but it always scores as the active movement mode so
/// the manhack hovers instead of switching to a walking mode on the ground.
/// </summary>
[Icon( "flight" )]
[Group( "Movement" )]
[Title( "MoveMode - Manhack Flight" )]
public sealed class ManhackFlightMoveMode : MoveModeWalk
{
	[Property] public bool EnableCollision { get; set; } = true;

	[Property, Group( "Movement" )] public float FlyingWalkSpeed { get; set; } = 320f;
	[Property, Group( "Movement" )] public float FlyingRunSpeed { get; set; } = 520f;
	[Property, Group( "Movement" )] public float AscendSpeed { get; set; } = 260f;
	[Property, Group( "Movement" )] public float DescendSpeed { get; set; } = 280f;

	// GroundAngle, StepUpHeight and StepDownHeight are inherited from MoveModeWalk.

	/// <summary>Set while a wall impact briefly stuns the manhack; ignores movement input but still coasts on knockback velocity.</summary>
	public bool ControlsLocked { get; set; }

	public override int Score( PlayerController controller )
	{
		return 25;
	}

	public override bool AllowGrounding => true;
	public override bool AllowFalling => true;

	float _savedGravityScale = 1f;

	public override void AddVelocity()
	{
		if ( ControlsLocked ) return;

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
	}

	public override void PrePhysicsStep()
	{
		// Flight uses noclip-style movement only; no walk stepping.
		if ( StepUpHeight > 0f )
		{
			TrySteppingUp( StepUpHeight );
		}
	}

	public override void PostPhysicsStep()
	{
		// No StickToGround; the manhack stays where it is when not moving.
	}

	Vector3.SmoothDamped smoothedMovement;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		if ( ControlsLocked )
		{
			smoothedMovement.Current = Vector3.Zero;
			return Vector3.Zero;
		}

		var angles = eyes.Angles();
		var pitch = Math.Clamp( angles.pitch, -89f, 89f );
		eyes = new Angles( pitch, angles.yaw, 0f ).ToRotation();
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
		var visual = GetVisualRenderer( renderer );
		if ( !visual.IsValid() || !this.Controller.IsValid() ) return;

		var eyeAngles = this.Controller.EyeAngles;
		var aim = Rotation.FromYaw( eyeAngles.yaw + 180f ).Forward;
		var target = ClampedLookRotation( aim, visual.WorldRotation );
		visual.WorldRotation = Rotation.Slerp( visual.WorldRotation, target, Math.Clamp( Time.Delta * 16f, 0f, 1f ) );
	}

	SkinnedModelRenderer GetVisualRenderer( SkinnedModelRenderer fallback )
	{
		foreach ( var child in GameObject.Children )
		{
			if ( !string.Equals( child.Name, "Visual", StringComparison.OrdinalIgnoreCase ) ) continue;
			var visual = child.Components.Get<SkinnedModelRenderer>();
			if ( visual.IsValid() ) return visual;
		}

		return fallback;
	}

	// Rotation.LookAt flips 180 degrees when the direction is parallel to up, so limit pitch to +-89 degrees.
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
		body.Gravity = false;
		body.LinearDamping = 5f;
		body.AngularDamping = 1f;
		body.GravityScale = 0f;
		body.Tags.Set( "noclip", !EnableCollision );
	}
}
