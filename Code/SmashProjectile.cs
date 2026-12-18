namespace NeoSmash;

public sealed class SmashProjectile : Component, Component.ICollisionListener
{
	public SmashPlayer Owner { get; set; }
	public bool IsRocket { get; set; }
	private TimeUntil lifetime = 8;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && lifetime ) GameObject.Destroy();
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !Owner.IsValid() ) return;
		var target = collision.Other.GameObject;
		if ( !target.IsValid() ) return;
		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		var player = match?.FindPlayer( target );
		if ( IsRocket )
		{
			if ( player == Owner || match is null ) return;
			foreach ( var enemy in Scene.GetAllComponents<SmashPlayer>().Where( p =>
				p.Team == SmashTeam.Smasher && p.WorldPosition.Distance( WorldPosition ) <= 110 ).ToArray() )
				match.Eliminate( enemy, $"was hit by {Owner.PlayerName}'s rocket" );
			match.PlayWeaponSound( "neosmash/sounds/rocket_impact.sound", WorldPosition );
			GameObject.Destroy();
			return;
		}

		if ( player.IsValid() && player.Team == SmashTeam.Ant )
			match?.Eliminate( player, $"was smashed by {Owner.PlayerName}" );

		var body = target.Components.Get<Rigidbody>();
		if ( !body.IsValid() || !target.Tags.Has( "smash_platform" ) || body.MotionEnabled ) return;
		body.MotionEnabled = true;
		body.Velocity = Components.Get<Rigidbody>().Velocity * 0.22f + Vector3.Up * 60;
	}
}
