namespace NeoSmash;

[Title( "Fridge Turn Guide" )]
public sealed class SmashProjectileGuide : Component, Component.ITriggerListener
{
	[Property] public Vector3 Heading { get; set; }
	[Property] public float EntryDepth { get; set; } = 65;
	[Property] public float MinimumTurnSpeed { get; set; } = 180;
	private readonly HashSet<SmashPropProjectile> pending = new();

	public void OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost ) return;
		var projectile = other.GameObject.Components.GetInAncestorsOrSelf<SmashPropProjectile>();
		if ( projectile.IsValid() ) pending.Add( projectile );
	}

	public void OnTriggerExit( Collider other )
	{
		if ( !Networking.IsHost ) return;
		var projectile = other.GameObject.Components.GetInAncestorsOrSelf<SmashPropProjectile>();
		if ( projectile.IsValid() ) pending.Remove( projectile );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || pending.Count == 0 ) return;
		var turnHeight = GameObject.GetBounds().Maxs.z - EntryDepth;
		pending.RemoveWhere( p => !p.IsValid() );
		foreach ( var projectile in pending.Where( p => p.WorldPosition.z <= turnHeight ).ToArray() )
		{
			pending.Remove( projectile );
			var body = projectile.Components.Get<Rigidbody>();
			if ( !body.IsValid() ) continue;
			// A fridge can graze the trigger on the ramp below before it has fallen off the current ramp.
			var speed = System.Math.Max( MinimumTurnSpeed, body.Velocity.WithZ( 0 ).Length );
			var horizontal = Heading.WithZ( 0 ).Normal * speed;
			body.Velocity = horizontal.WithZ( body.Velocity.z );
		}
	}
}
