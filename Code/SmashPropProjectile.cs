using System;

namespace NeoSmash;

[Title( "Smasher Prop Projectile" )]
public sealed class SmashPropProjectile : Component, Component.ICollisionListener
{
	[Property] public float LaunchSpeed { get; set; } = 4000;
	[Property] public float LaunchDistance { get; set; } = 54;
	[Property] public float RollOnLaunch { get; set; } = 90;
	[Property] public Vector3 Spin { get; set; } = new( 2, 1, 0 );
	[Property] public float MinimumHitSpeed { get; set; } = 400;
	[Property] public float DirectHitDamage { get; set; } = 100;
	[Property] public float PlatformPushScale { get; set; } = 0.15f;
	[Property] public float MaxPlatformPush { get; set; } = 600;
	[Property] public float Cooldown { get; set; } = 4;

	internal SmashPlayer Owner { get; set; }
	private readonly HashSet<SmashPlayer> hitPlayers = new();
	private Vector3 incomingVelocity;

	internal void Launch( Vector3 direction )
	{
		var body = Components.Get<Rigidbody>();
		if ( !body.IsValid() ) return;
		body.CollisionEventsEnabled = true;
		incomingVelocity = direction * LaunchSpeed;
		body.Velocity = incomingVelocity;
		body.AngularVelocity = WorldRotation * Spin;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var body = Components.Get<Rigidbody>();
		if ( body.IsValid() ) incomingVelocity = body.Velocity;
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !collision.Other.GameObject.IsValid() ) return;
		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match?.IsLive != true ) return;

		var target = collision.Other.GameObject;
		var player = match.FindPlayer( target );
		var impactSpeed = MathF.Max( incomingVelocity.Length, MathF.Abs( collision.Contact.NormalSpeed ) );
		if ( player.IsValid() && player.Team == SmashTeam.Ant && impactSpeed >= MinimumHitSpeed && hitPlayers.Add( player ) )
		{
			var attacker = Owner.IsValid() ? Owner.PlayerName : "a Smasher";
			player.ApplyDamage( DirectHitDamage, $"was smashed by {attacker}" );
			if ( player.Team == SmashTeam.Ant ) player.Knockdown( incomingVelocity.Normal * MathF.Min( 800, impactSpeed * 0.2f ) + Vector3.Up * 80 );
		}

		var platform = target.Components.GetInAncestorsOrSelf<Rigidbody>();
		if ( !platform.IsValid() || !platform.Tags.Has( "smash_platform" ) || platform.MotionEnabled ) return;
		platform.MotionEnabled = true;
		platform.Velocity = incomingVelocity.Normal * MathF.Min( MaxPlatformPush, impactSpeed * PlatformPushScale ) + Vector3.Up * 60;
	}
}
