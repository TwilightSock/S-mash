using System;

namespace NeoSmash;

[Title( "Smasher Prop Projectile" )]
public sealed class SmashPropProjectile : Component, Component.ICollisionListener
{
	[Property, Group( "Phase 1" )] public float LaunchSpeed { get; set; } = 4000;
	[Property, Group( "Phase 2" )] public float ArenaLaunchSpeed { get; set; } = 1200;
	[Property, Group( "Phase 2" )] public float ArenaMinimumPitch { get; set; } = 4;
	[Property, Group( "Phase 2" )] public float ArenaRollingSpeed { get; set; } = 900;
	[Property, Group( "Phase 2" )] public float ArenaFriction { get; set; } = 0.025f;
	[Property, Group( "Phase 2" )] public float ArenaRollingResistance { get; set; } = 0.002f;
	[Property, Group( "Launch" )] public float MuzzleClearance { get; set; } = 16;
	[Property, Group( "Launch" )] public float RollOnLaunch { get; set; } = 90;
	[Property, Group( "Launch" )] public Vector3 Spin { get; set; } = new( 2, 1, 0 );
	[Property, Group( "Impact" )] public float MinimumHitSpeed { get; set; } = 400;
	[Property, Group( "Impact" )] public float DirectHitDamage { get; set; } = 100;
	[Property] public float Cooldown { get; set; } = 4;
	[Property] public float LifetimeSeconds { get; set; } = 24;

	internal SmashPlayer Owner { get; set; }
	private readonly HashSet<SmashPlayer> hitPlayers = new();
	private Vector3 incomingVelocity;
	private bool rolling;
	private bool arenaShot;
	private TimeSince age;

	internal void Launch( Vector3 direction, bool inArena )
	{
		var body = Components.Get<Rigidbody>();
		if ( !body.IsValid() ) return;
		body.CollisionEventsEnabled = true;

		// Включаем непрерывное обнаружение столкновений (CCD), чтобы быстрый проп
		// не пролетал сквозь тонкие платформы и игроков за ней на скорости 4000
		body.EnhancedCcd = true;

		arenaShot = inArena;
		var collider = Components.Get<BoxCollider>();
		if ( inArena && collider.IsValid() )
		{
			collider.Friction = ArenaFriction;
			collider.RollingResistance = ArenaRollingResistance;
		}
		age = 0;
		incomingVelocity = direction * (inArena ? ArenaLaunchSpeed : LaunchSpeed);
		body.Velocity = incomingVelocity;
		body.AngularVelocity = WorldRotation * Spin;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( LifetimeSeconds > 0 && age >= LifetimeSeconds )
		{
			GameObject.Destroy();
			return;
		}
		var body = Components.Get<Rigidbody>();
		if ( !body.IsValid() ) return;
		if ( rolling && ArenaRollingSpeed > 0 )
			body.Velocity = body.Velocity.ClampLength( ArenaRollingSpeed );
		incomingVelocity = body.Velocity;
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !collision.Other.GameObject.IsValid() ) return;
		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match?.IsLive != true ) return;

		var target = collision.Other.Collider.IsValid()
			? collision.Other.Collider.GameObject
			: collision.Other.GameObject;

		if ( arenaShot && (target.Tags.Has( "world" ) || target.Tags.Has( "smash_prop_guide" ) || target.Tags.Has( "smash_prop_wall" )) ) rolling = true;

		var player = match.FindPlayer( target );
		var impactSpeed = MathF.Max( incomingVelocity.Length, MathF.Abs( collision.Contact.NormalSpeed ) );
		if ( player.IsValid() && player.Team == SmashTeam.Ant && impactSpeed >= MinimumHitSpeed && hitPlayers.Add( player ) )
		{
			var attacker = Owner.IsValid() ? Owner.PlayerName : "a Smasher";
			player.ApplyDamage( DirectHitDamage, $"was smashed by {attacker}" );
			if ( player.Team == SmashTeam.Ant ) player.Knockdown( incomingVelocity.Normal * MathF.Min( 800, impactSpeed * 0.2f ) + Vector3.Up * 80 );
		}

		var piece = target.Components.GetInAncestorsOrSelf<SmashPlatformPiece>();
		var platform = piece.IsValid() && piece.ParentPlatform.IsValid()
			? piece.ParentPlatform
			: target.Components.GetInAncestorsOrSelf<SmashPlatform>();

		if ( !platform.IsValid() || impactSpeed < platform.MinimumPropImpactSpeed ) return;

		var body = Components.Get<Rigidbody>();
		if ( !body.IsValid() ) return;

		var contactNormal = collision.Contact.Normal;
		var contactPoint = collision.Contact.Point;

		// Если проп влетел глубоко в стык раскалывающейся конструкции — выталкиваем его слегка
		// назад по нормали удара и гасим чрезмерную скорость пробития, чтобы он не застревал внутри обломков
		if ( contactNormal.LengthSquared > 0.01f )
		{
			WorldPosition += contactNormal.Normal * 4f;
			if ( Network.Active )
			{
				GameObject.Network.ClearInterpolation();
			}
		}

		// Ограничиваем скорость самого пропа сразу после удара о платформу, чтобы он не пробивал её насквозь в момент SetParent
		if ( body.Velocity.Length > 950f )
		{
			body.Velocity = body.Velocity.Normal * 650f;
		}

		platform.OnHit( incomingVelocity * body.Mass, target, true, contactPoint );
	}
}
