namespace NeoSmash;

[Title( "Smash Platform" )]
public sealed class SmashPlatform : Component
{
	[Property] public Rigidbody Body { get; set; }
	[Property] public float MinimumPropImpactSpeed { get; set; } = 300;
	[Property] public float ImpulseMultiplier { get; set; } = 0.15f;
	[Property] public float MaximumKickSpeed { get; set; } = 420;

	private Transform home;

	protected override void OnAwake()
	{
		Body ??= Components.Get<Rigidbody>();
		home = WorldTransform;
	}

	internal void ResetPlatform()
	{
		if ( !Body.IsValid() ) return;
		Body.MotionEnabled = false;
		Body.Velocity = Vector3.Zero;
		Body.AngularVelocity = Vector3.Zero;
		WorldTransform = home;
		GameObject.Network.ClearInterpolation();
	}

	internal void Push( Vector3 impulse )
	{
		if ( !Body.IsValid() || ImpulseMultiplier <= 0 ) return;
		Body.MotionEnabled = true;
		var kick = (impulse * ImpulseMultiplier).ClampLength( Body.Mass * MaximumKickSpeed );
		Body.ApplyImpulse( kick );
	}
}
