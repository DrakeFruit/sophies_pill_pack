using Sandbox.Movement;

/// <summary>
/// Seagull ground movement: Bloodsigil's crow walk mode. Same speeds, direction multipliers and
/// minimum sustainable wish speed as Bloodsigil.BloodsigilMoveModeWalk, which is the crow's active
/// ground mode (its Score beats CrowMoveMode).
/// </summary>
[Icon( "directions_walk" )]
[Group( "Movement" )]
[Title( "MoveMode - Seagull Ground" )]
public sealed class SeagullGroundMoveMode : MoveModeWalk
{
	[Property]
	public float SideSpeedMultiplier { get; set; } = 0.65f;

	[Property]
	public float BackwardSpeedMultiplier { get; set; } = 0.65f;

	private Vector3.SmoothDamped _smoothedMovement;

	// Engine Walk brake floor (~480/s at BrakePower 1) beats its accel below ~60 u/s wish,
	// so slower wishes stall instead of moving. Keep active input above that floor.
	private const float MinSustainableWishSpeed = 62f;

	public override int Score( PlayerController controller )
	{
		return base.Score( controller ) + 1;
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

	public override void OnJump()
	{
		// Walk.PostPhysicsStep re-grounds the body every step (StickToGround), which snaps a short hop straight
		// back onto the floor. Hold grounding off long enough for the takeoff so flight can take over.
		this.Controller.PreventGrounding( 0.2f );
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		// ignore pitch when walking
		eyes = eyes.Angles() with { pitch = 0 };

		// don't normalize, because analog input might want to go slow
		input = input.ClampLength( 1 );

		var direction = eyes * input;
		var velocity = GetBalancedSpeed( input );

		if ( !direction.IsNearlyZero( 0.1f ) )
			velocity = MathF.Max( velocity, MinSustainableWishSpeed * input.Length );

		if ( direction.IsNearlyZero( 0.1f ) )
		{
			direction = 0;
		}
		else
		{
			// Retain momentum, once we're moving, we're moving. Don't lerp between directions, only between speeds.
			_smoothedMovement.Current = direction.Normal * _smoothedMovement.Current.Length;
		}

		_smoothedMovement.Target = direction * velocity;
		// Wish ramp only; the engine chases WishVelocity itself (MoveModeWalk.AddVelocity),
		// so keep this short or starts stack both smoothings. Stops/crouch cut instantly below.
		_smoothedMovement.SmoothTime = _smoothedMovement.Target.Length < _smoothedMovement.Current.Length
			? this.Controller.DeaccelerationTime
			: this.Controller.AccelerationTime;
		_smoothedMovement.Update( Time.Delta );

		if ( _smoothedMovement.Current.IsNearlyZero( 0.01f ) )
		{
			_smoothedMovement.Current = 0;
		}

		return _smoothedMovement.Current;
	}

	float GetBalancedSpeed( Vector3 input )
	{
		bool run = Input.Down( this.Controller.AltMoveButton );
		if ( this.Controller.RunByDefault ) run = !run;

		var velocity = run ? this.Controller.RunSpeed : this.Controller.WalkSpeed;
		if ( this.Controller.IsDucking ) velocity = this.Controller.DuckedSpeed;

		return velocity * GetDirectionSpeedMultiplier( input );
	}

	float GetDirectionSpeedMultiplier( Vector3 input )
	{
		// Ducking is already the slow state; penalizing direction too drops wish
		// under the engine stall floor and crouch strafes grind to a halt.
		if ( this.Controller.IsDucking )
			return 1f;

		var speedMultiplier = 1f;
		if ( input.x < 0f )
			speedMultiplier *= BackwardSpeedMultiplier;
		if ( MathF.Abs( input.y ) > 0f )
			speedMultiplier *= MathX.Lerp( 1f, SideSpeedMultiplier, MathF.Abs( input.y ) );

		return speedMultiplier;
	}
}
