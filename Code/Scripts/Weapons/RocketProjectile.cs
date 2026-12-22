using System;

namespace NeoSmash;

public sealed class RocketProjectile : Projectile, Component.ICollisionListener
{
	internal override float LaunchCooldown => Cooldown;
	[Property] public float IgnitionDelay { get; set; } = 0.06f;
	[Property] public float InitialLaunchSpeed { get; set; } = 300;
	[Property] public float CruiseRocketSpeed { get; set; } = 1500;
	[Property] public float ExplosionRadius { get; set; } = 256;
	[Property] public float ExplosionMaxDamage { get; set; } = 150;
	[Property] public float ExplosionForce { get; set; } = 750;
	[Property] public float Cooldown { get; set; } = 1.5f;
	[Property] public float LifetimeSeconds { get; set; } = 10;

	[Sync( SyncFlags.FromHost )] public bool Ignited { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 LaunchDirection { get; set; }

	private TimeUntil lifetime;
	private TimeSince timeSinceCreated;
	private bool exploded;

	internal override (Vector3 Position, Vector3 Direction) GetLaunchPath( PlayerPawn player, RoundPhase phase, Angles aim, Vector3 eye, Vector3 muzzle )
	{
		var target = LauncherModel.AimTarget( player, eye, aim.Forward );
		return (muzzle, (target - muzzle).Normal);
	}

	internal override void Prepare( PlayerPawn owner, Vector3 direction )
	{
		base.Prepare( owner, direction );
		LaunchDirection = direction;
	}

	internal override void Launch( Vector3 direction, RoundPhase phase )
	{
		lifetime = LifetimeSeconds;
		timeSinceCreated = 0;
		var body = Components.Get<Rigidbody>();
		if ( body.IsValid() ) body.CollisionEventsEnabled = true;
		UpdateDirection( LaunchDirection, InitialLaunchSpeed );
	}

	private void UpdateDirection( Vector3 dir, float speed )
	{
		if ( dir.LengthSquared < 0.0001f ) return;
		dir = dir.Normal;

		WorldRotation = Rotation.LookAt( dir );

		var body = Components.Get<Rigidbody>();
		if ( body.IsValid() )
		{
			body.Velocity = dir * speed;
			body.AngularVelocity = Vector3.Zero;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;

		if ( lifetime )
		{
			Explode();
			return;
		}

		if ( !Ignited )
		{
			if ( timeSinceCreated < IgnitionDelay ) return;

			Ignited = true;
			UpdateDirection( LaunchDirection, CruiseRocketSpeed );
			return;
		}

		if ( Owner.IsValid() && Owner.Controller.IsValid() && Owner.Weapon.HasRocketLauncher )
		{
			var eye = Owner.Controller.EyePosition;
			var target = LauncherModel.AimTarget( Owner, eye, Owner.Aim.Forward );
			var body = Components.Get<Rigidbody>();
			if ( body.IsValid() && body.Velocity.Length > 10f )
			{
				var blend = 1f - MathF.Pow( 0.875f, Time.Delta / 0.015f );
				var newDir = Vector3.Lerp( body.Velocity.Normal, (target - WorldPosition).Normal, blend ).Normal;
				UpdateDirection( newDir, CruiseRocketSpeed );
			}
		}
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !collision.Other.GameObject.IsValid() ) return;
		var match = Scene.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match is null ) return;
		if ( Owner.IsValid() && PlayerPawn.FindFrom( collision.Other.GameObject ) == Owner ) return;

		Explode();
	}

	private void Explode()
	{
		if ( exploded ) return;
		exploded = true;

		var pos = WorldPosition;

		foreach ( var targetPlayer in Scene.GetAllComponents<PlayerPawn>().ToArray() )
		{
			if ( targetPlayer.Team == Team.Spectator ) continue;
			if ( targetPlayer == Owner ) continue;

			var targetCenter = targetPlayer.WorldPosition + Vector3.Up * 36f;
			var delta = targetCenter - pos;
			var dist = delta.Length;

			if ( dist > ExplosionRadius ) continue;

			var trace = Scene.Trace.Ray( pos, targetCenter )
				.WithoutTags( "player", "playerclip", "smash_projectile", "trigger", "smash_prop_guide", "smash_prop_wall" )
				.Run();

			if ( trace.Hit ) continue;

			var falloff = Math.Clamp( 1f - (dist / ExplosionRadius), 0.15f, 1f );
			var damage = ExplosionMaxDamage * falloff;
			var impulse = (delta.Normal + Vector3.Up * 0.45f).Normal * (ExplosionForce * falloff);

			if ( targetPlayer.Team == Team.Smasher )
			{
				targetPlayer.Life.ApplyBlastImpulse( impulse );
				targetPlayer.Life.ApplyDamage( damage, EliminationCause.Rocket, Owner );
			}
		}

		var pushedPlatforms = new HashSet<BreakablePlatform>();
		var pushedBodies = new HashSet<Rigidbody>();

		foreach ( var hitObj in Scene.FindInPhysics( new Sphere( pos, ExplosionRadius ) ) )
		{
			var body = hitObj.Components.GetInAncestorsOrSelf<Rigidbody>();
			if ( !body.IsValid() || body.Tags.Has( "smash_projectile" ) || body.Tags.Has( "player" ) ) continue;

			var dir = (hitObj.WorldPosition - pos).Normal;
			var dist = hitObj.WorldPosition.Distance( pos );
			var falloff = Math.Clamp( 1f - (dist / ExplosionRadius), 0.1f, 1f );
			var impulse = (dir + Vector3.Up * 0.35f).Normal * (ExplosionForce * 600f * falloff);

			var piece = hitObj.Components.GetInAncestorsOrSelf<PlatformPiece>();
			var platform = piece.IsValid() && piece.ParentPlatform.IsValid()
				? piece.ParentPlatform
				: hitObj.Components.GetInAncestorsOrSelf<BreakablePlatform>();

			if ( platform.IsValid() )
			{
				bool firstTime = pushedPlatforms.Add( platform );
				platform.OnHit( impulse, hitObj, firstTime, pos );
			}
			else if ( pushedBodies.Add( body ) )
			{
				var movingPlatform = body.Components.Get<PhysicsPlatform>();
				if ( movingPlatform.IsValid() ) movingPlatform.Push( impulse );
				else body.ApplyImpulse( impulse );
			}
		}

		Components.Get<RocketEffects>()?.Explode( pos );
		GameObject.Destroy();
	}



}
