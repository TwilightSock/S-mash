namespace NeoSmash;

[Title( "Physics Platform" )]
public sealed class PhysicsPlatform : Component, IRoundReset
{
	[Property] public Rigidbody Body { get; set; }
	[Property] public float MinimumPropImpactSpeed { get; set; } = 300f;
	[Property] public float ImpulseMultiplier { get; set; } = 0.15f;
	[Property] public float MaximumKickSpeed { get; set; } = 420f;

	private Transform home;
	private bool startsMoving;

	protected override void OnAwake()
	{
		Body ??= Components.Get<Rigidbody>();
		if ( !Body.IsValid() ) return;
		home = WorldTransform;
		startsMoving = Body.MotionEnabled;
	}

	internal void ReceivePropImpact( float speed, Vector3 impulse )
	{
		if ( !Body.IsValid() || Body.MotionEnabled || speed < MinimumPropImpactSpeed ) return;

		Push( impulse );
	}

	internal void Push( Vector3 impulse )
	{
		if ( !Networking.IsHost || !Body.IsValid() ) return;
		Body.MotionEnabled = true;
		if ( ImpulseMultiplier > 0 )
			Body.ApplyImpulse( (impulse * ImpulseMultiplier).ClampLength( Body.Mass * MaximumKickSpeed ) );
	}

	void IRoundReset.ResetForRound()
	{
		if ( !Body.IsValid() ) return;
		Body.MotionEnabled = startsMoving;
		Body.Velocity = Vector3.Zero;
		Body.AngularVelocity = Vector3.Zero;
		WorldTransform = home;
		Network.ClearInterpolation();
	}
}
