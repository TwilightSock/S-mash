using System;

namespace NeoSmash;

[Title( "Smasher Prop Projectile" )]
public sealed class PropProjectile : Projectile, Component.ICollisionListener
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
	[Property, Group( "Impact" )] public float MinimumHitSpeed { get; set; } = 200;
	[Property, Group( "Impact" )] public float DamageStartSpeed { get; set; } = 500;
	[Property, Group( "Impact" )] public float LethalHitSpeed { get; set; } = 1400;
	[Property, Group( "Impact" )] public float MaximumPushSpeed { get; set; } = 600;
	[Property] public float Cooldown { get; set; } = 4;
	[Property] public float LifetimeSeconds { get; set; } = 24;

	internal override float LaunchCooldown => Cooldown;
	private readonly Dictionary<PlayerPawn, TimeUntil> nextHit = new();
	private Vector3 incomingVelocity;
	private bool IsLiveShot => Owner.IsValid() && Owner.Match?.IsLive == true;
	private bool rolling;
	private bool arenaShot;
	private TimeSince age;

	internal override (Vector3 Position, Vector3 Direction) GetLaunchPath( PlayerPawn player, RoundPhase phase, Angles aim, Vector3 eye, Vector3 muzzle )
	{
		var direction = phase == RoundPhase.Second
			? new Angles( Math.Max( aim.pitch, ArenaMinimumPitch ), aim.yaw, 0 ).Forward
			: aim.Forward;
		return (muzzle + direction * MuzzleClearance, direction);
	}

	internal override void Prepare( PlayerPawn owner, Vector3 direction )
	{
		base.Prepare( owner, direction );
		GameObject.Tags.Add( "smash_prop" );
		WorldRotation *= Rotation.FromRoll( RollOnLaunch );
	}

	internal override void Launch( Vector3 direction, RoundPhase phase )
	{
		var inArena = phase == RoundPhase.Second;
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
		if ( !IsLiveShot ) return;

		var target = collision.Other.Collider.IsValid()
			? collision.Other.Collider.GameObject
			: collision.Other.GameObject;

		var hitRollingSurface = target.Tags.Has( "world" )
			|| target.Tags.Has( "smash_prop_guide" )
			|| target.Tags.Has( "smash_prop_wall" );
		if ( arenaShot && hitRollingSurface ) rolling = true;

		var contactSpeed = MathF.Abs( collision.Contact.NormalSpeed );
		var player = PlayerPawn.FindFrom( target );
		if ( player.IsValid() && player.Team == Team.Ant )
			HitPlayer( player, contactSpeed, -collision.Contact.Normal );

		var impactSpeed = MathF.Max( incomingVelocity.Length, contactSpeed );
		var body = Components.Get<Rigidbody>();
		if ( !body.IsValid() ) return;

		target.Components.GetInAncestorsOrSelf<PhysicsPlatform>()?.ReceivePropImpact( impactSpeed, incomingVelocity * body.Mass );

		var piece = target.Components.GetInAncestorsOrSelf<PlatformPiece>();
		var platform = piece.IsValid() && piece.ParentPlatform.IsValid()
			? piece.ParentPlatform
			: target.Components.GetInAncestorsOrSelf<BreakablePlatform>();

		if ( !platform.IsValid() || impactSpeed < platform.MinimumPropImpactSpeed ) return;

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

	private void HitPlayer( PlayerPawn player, float speed, Vector3 direction )
	{
		if ( speed < MinimumHitSpeed ) return;
		if ( nextHit.TryGetValue( player, out var ready ) && !ready ) return;

		nextHit[player] = 0.2f;
		var damageStart = MathF.Max( MinimumHitSpeed, DamageStartSpeed );
		var damageRange = MathF.Max( 1, LethalHitSpeed - damageStart );
		var damageFraction = Math.Clamp( (speed - damageStart) / damageRange, 0f, 1f );
		var pushSpeed = Math.Clamp( speed * 0.35f, 0f, MathF.Max( 0, MaximumPushSpeed ) );

		player.Life.ApplyPropHit( player.Life.MaxHealth * damageFraction, direction * pushSpeed, Owner );
	}
}
