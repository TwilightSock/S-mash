using System;

namespace NeoSmash;

public sealed class SmashProjectile : Component, Component.ICollisionListener
{
	public SmashPlayer Owner { get; set; }
	[Property] public float IgnitionDelay { get; set; } = 0.06f;
	[Property] public float InitialLaunchSpeed { get; set; } = 300;
	[Property] public float CruiseRocketSpeed { get; set; } = 1500;
	[Property] public float ExplosionRadius { get; set; } = 256;
	[Property] public float ExplosionMaxDamage { get; set; } = 150;
	[Property] public float ExplosionForce { get; set; } = 750;
	[Property] public float Cooldown { get; set; } = 1.5f;
	[Property] public float LifetimeSeconds { get; set; } = 10;
	[Property] public GameObject IgnitionEffects { get; set; }

	[Sync( SyncFlags.FromHost )] public bool Ignited { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 LaunchDirection { get; set; }

	private TimeUntil lifetime;
	private TimeSince timeSinceCreated;
	private bool exploded;
	private bool fxStarted;
	internal void Launch()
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

	protected override void OnUpdate()
	{
		if ( !Ignited || fxStarted ) return;
		fxStarted = true;
		if ( IgnitionEffects.IsValid() ) IgnitionEffects.Enabled = true;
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

		// Лазерное наведение на прицел владельца (как в RpgWeapon / RpgProjectile)
		if ( Owner.IsValid() && Owner.Controller.IsValid() && Owner.HasLauncher )
		{
			var eye = Owner.Controller.EyePosition;
			var target = SmashLauncherRig.AimTarget( Owner, eye, Owner.Aim.Forward );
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
		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match is null || Owner.IsValid() && match.FindPlayer( collision.Other.GameObject ) == Owner ) return;
		Explode();
	}

	private void Explode()
	{
		if ( exploded ) return;
		exploded = true;

		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		var pos = WorldPosition;

		// 1. Взрывной урон по игрокам (падение урона с расстоянием + проверка стен)
		foreach ( var targetPlayer in Scene.GetAllComponents<SmashPlayer>().ToArray() )
		{
			if ( targetPlayer.Team == SmashTeam.Spectator ) continue;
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

			if ( targetPlayer.Team == SmashTeam.Smasher )
			{
				var killerName = Owner.IsValid() ? Owner.PlayerName : "a rocket";
				targetPlayer.ApplyBlastImpulse( impulse );
				targetPlayer.ApplyDamage( damage, $"was blown up by {killerName}'s RPG" );
			}
		}

		// 2. Взрывная волна по физическим объектам и платформам
		foreach ( var body in Scene.FindInPhysics( new Sphere( pos, ExplosionRadius ) )
			.Select( go => go.Components.GetInAncestorsOrSelf<Rigidbody>() )
			.Where( rb => rb.IsValid() && !rb.Tags.Has( "smash_projectile" ) )
			.Distinct() )
		{
			if ( body.Tags.Has( "player" ) ) continue;
			var dir = (body.WorldPosition - pos).Normal;
			var dist = body.WorldPosition.Distance( pos );
			var falloff = Math.Clamp( 1f - (dist / ExplosionRadius), 0.1f, 1f );
			var impulse = (dir + Vector3.Up * 0.35f).Normal * (ExplosionForce * 600f * falloff);
			var platform = body.Components.Get<SmashPlatform>();
			if ( platform.IsValid() ) platform.Push( impulse );
			else body.ApplyImpulse( impulse );
		}

		// 3. Сетевой визуальный эффект взрыва и звук (видно всем игрокам)
		match?.PlayExplosionEffects( pos );
		GameObject.Destroy();
	}

}
