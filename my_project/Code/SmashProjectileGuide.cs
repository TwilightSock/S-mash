namespace NeoSmash;

public sealed class SmashProjectileGuide : Component, Component.ITriggerListener
{
	[Property] public Vector3 Heading { get; set; }

	public void OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost ) return;
		var projectile = other.GameObject.Components.Get<SmashProjectile>();
		if ( !projectile.IsValid() || projectile.IsRocket ) return;
		var body = other.GameObject.Components.Get<Rigidbody>();
		if ( body.IsValid() ) body.Velocity = Heading.Normal * body.Velocity.Length;
	}
}
