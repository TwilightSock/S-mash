using System;

namespace NeoSmash;

public sealed class SmashProjectile : Component, Component.ICollisionListener
{
	public SmashPlayer Owner { get; set; }
	public bool IsRocket { get; set; }

	// Параметры Ashford R-7 из RpgProjectile.cs (Sandbox)
	private const float IgnitionDelay = 0.06f;
	private const float InitialLaunchSpeed = 300f;
	private const float CruiseRocketSpeed = 1500f;
	private const float ExplosionRadius = 256f;
	private const float ExplosionMaxDamage = 150f;
	private const float ExplosionForce = 750f;

	[Sync( SyncFlags.FromHost )] public bool Ignited { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 LaunchDirection { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 BarrelDirection { get; set; }

	private TimeUntil lifetime = 10f;
	private TimeSince timeSinceCreated = 0f;
	private bool exploded;
	private bool fxStarted;
	private readonly HashSet<SmashPlayer> hitAnts = new();

	// Параметры торгового автомата (Smasher)
	private const float KnockdownSpeedThreshold = 400f;
	private const float KnockbackScale = 0.2f;
	private const float KnockbackMaxSpeed = 800f;
	private const float KnockUpImpulse = 80f;
	private const float PlatformPushScale = 0.15f;
	private const float PlatformPushMaxSpeed = 600f;
	private const float PlatformUpPush = 60f;

	protected override void OnStart()
	{
		if ( IsRocket && Networking.IsHost )
		{
			var startDir = BarrelDirection != Vector3.Zero ? BarrelDirection.Normal : LaunchDirection.Normal;
			UpdateDirection( startDir, InitialLaunchSpeed );
		}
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
		if ( IsRocket && Ignited && !fxStarted )
		{
			fxStarted = true;

			// Включаем дочерний объект Fx (Smoke, Point Light, trail_rpg, Sound Point)
			foreach ( var child in GameObject.Children )
			{
				if ( child.Name.Equals( "Fx", StringComparison.OrdinalIgnoreCase ) ||
					 child.Name.Contains( "Exhaust", StringComparison.OrdinalIgnoreCase ) )
				{
					child.Enabled = true;
				}
			}
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !IsRocket ) return;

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
			var aimRay = new Ray( eye, Owner.Controller.EyeAngles.Forward );
			var trace = Scene.Trace.Ray( aimRay, 16000f )
				.IgnoreGameObjectHierarchy( Owner.GameObject )
				.WithoutTags( "trigger", "smash_projectile" )
				.Run();

			var target = trace.Hit ? trace.EndPosition - trace.Normal * 10f : trace.EndPosition;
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
		if ( !Networking.IsHost || !Owner.IsValid() ) return;

		var target = collision.Other.GameObject;
		if ( !target.IsValid() ) return;

		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		var player = match?.FindPlayer( target );

		if ( IsRocket )
		{
			if ( player == Owner || match is null ) return;
			Explode();
			return;
		}

		// Логика торгового автомата Smasher
		var selfBody = Components.Get<Rigidbody>();
		var selfVelocity = selfBody.IsValid() ? selfBody.Velocity : Vector3.Zero;

		if ( player.IsValid() && player.Team == SmashTeam.Ant && !hitAnts.Contains( player ) )
		{
			var impactSpeed = MathF.Max( selfVelocity.Length, collision.Contact.NormalSpeed );
			if ( impactSpeed >= KnockdownSpeedThreshold )
			{
				hitAnts.Add( player );
				player.Knockdown( CalculateKnockdownImpulse( selfVelocity ) );
			}
		}

		var body = target.Components.Get<Rigidbody>();
		if ( !body.IsValid() || !target.Tags.Has( "smash_platform" ) || body.MotionEnabled ) return;
		body.MotionEnabled = true;
		body.Velocity = CalculatePlatformPush( selfVelocity );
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
				.WithoutTags( "player", "smash_projectile", "trigger" )
				.Run();

			if ( trace.Hit ) continue;

			var falloff = Math.Clamp( 1f - (dist / ExplosionRadius), 0.15f, 1f );
			var damage = ExplosionMaxDamage * falloff;
			var impulse = (delta.Normal + Vector3.Up * 0.45f).Normal * (ExplosionForce * falloff);

			if ( targetPlayer.Team == SmashTeam.Smasher )
			{
				var killerName = Owner.IsValid() ? Owner.PlayerName : "a rocket";
				targetPlayer.ApplyBlastImpulse( impulse );
				targetPlayer.ApplyDamage( damage, $"was blown up by {killerName}'s Ashford R-7" );
			}
		}

		// 2. Взрывная волна по физическим объектам и платформам
		foreach ( var body in Scene.FindInPhysics( new Sphere( pos, ExplosionRadius ) )
			.Select( go => go.Components.GetInAncestorsOrSelf<Rigidbody>() )
			.Where( rb => rb.IsValid() && !rb.Tags.Has( "smash_projectile" ) )
			.Distinct() )
		{
			if ( body.Tags.Has( "smash_platform" ) && !body.MotionEnabled )
				body.MotionEnabled = true;

			var dir = (body.WorldPosition - pos).Normal;
			var dist = body.WorldPosition.Distance( pos );
			var falloff = Math.Clamp( 1f - (dist / ExplosionRadius), 0.1f, 1f );
			body.ApplyImpulse( (dir + Vector3.Up * 0.35f).Normal * (ExplosionForce * 600f * falloff) );
		}

		// 3. Сетевой визуальный эффект взрыва и звук (видно всем игрокам)
		match?.PlayExplosionEffects( pos );
		GameObject.Destroy();
	}

	private static Vector3 CalculateKnockdownImpulse( Vector3 projectileVelocity )
	{
		var horizontal = projectileVelocity.WithZ( 0 );
		var horizontalLen = horizontal.Length;
		if ( horizontalLen < 1f )
			return Vector3.Up * KnockUpImpulse;

		var speed = Math.Clamp( horizontalLen * KnockbackScale, 0f, KnockbackMaxSpeed );
		return horizontal.Normal * speed + Vector3.Up * KnockUpImpulse;
	}

	private static Vector3 CalculatePlatformPush( Vector3 projectileVelocity )
	{
		var push = projectileVelocity * PlatformPushScale;
		if ( push.Length > PlatformPushMaxSpeed )
			push = push.Normal * PlatformPushMaxSpeed;
		return push + Vector3.Up * PlatformUpPush;
	}
}
