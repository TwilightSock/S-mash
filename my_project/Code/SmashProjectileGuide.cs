namespace NeoSmash;

public sealed class SmashProjectileGuide : Component, Component.ITriggerListener
{
	[Property] public Vector3 Heading { get; set; }

	public void OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost ) return;
		var projectile = other.GameObject.Components.GetInAncestorsOrSelf<SmashPropProjectile>();
		if ( !projectile.IsValid() ) return;
		var body = projectile.Components.Get<Rigidbody>();
		if ( body.IsValid() ) body.Velocity = Heading.Normal * body.Velocity.Length;
	}
}
