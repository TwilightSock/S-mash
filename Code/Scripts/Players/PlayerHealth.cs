using System;

namespace NeoSmash;

public sealed class PlayerHealth : Component
{
	private PlayerPawn Player => Components.Get<PlayerPawn>( FindMode.EverythingInSelf );
	private PlayerController Controller => Player.Controller;
	private Team Team => Player.Team;
	private MatchDirector Match => Player.Match;
	private TimeUntil diveEnds;
	private PlayerPawn lastPropAttacker;
	private TimeUntil propCreditEnds;

	[Property] public float AntHealth { get; set; } = 100f;
	[Property] public float SmasherHealth { get; set; } = 300f;
	[Property] public float CorpseLifetime { get; set; } = 10f;
	[Property] public float DiveDuration { get; set; } = 3f;
	[Property] public float DiveSpeedMultiplier { get; set; } = 2f;
	[Property] public float MaxDiveSpeed { get; set; } = 800f;
	[Property] public float DiveLift { get; set; } = 105f;
	[Property] public float MinimumDiveInputSpeed { get; set; } = 50f;
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 100f;
	[Sync( SyncFlags.FromHost )] public GameObject DiveBody { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject DeathBody { get; internal set; }
	public float MaxHealth => Team == Team.Smasher ? SmasherHealth : AntHealth;

	internal void ResetForSpawn()
	{
		DeathBody = null;
		Health = MaxHealth;
		lastPropAttacker = null;
	}

	internal bool IsDiving => DiveBody.IsValid();

	private Rigidbody PrimaryDivePart()
	{
		if ( !DiveBody.IsValid() ) return null;

		var physics = DiveBody.Components.Get<ModelPhysics>();
		if ( !physics.IsValid() || physics.Bodies.Count == 0 ) return null;

		var part = physics.Bodies[0].Component;
		return part.IsValid() ? part : null;
	}

	internal Vector3 DeathPosition
	{
		get
		{
			var part = PrimaryDivePart();
			return part.IsValid() ? part.WorldPosition : WorldPosition;
		}
	}

	internal Vector3 DeathVelocity
	{
		get
		{
			var part = PrimaryDivePart();
			if ( part.IsValid() ) return part.Velocity;

			if ( Controller.IsValid() && Controller.Body.IsValid() ) return Controller.Body.Velocity;
			return Controller.IsValid() ? Controller.Velocity : Vector3.Zero;
		}
	}

	private GameObject CreateCleanRagdoll( string ragdollName )
	{
		if ( !Controller.IsValid() ) return null;

		var savedWorldModel = Player.Presentation.Visuals.WorldLauncher;
		var savedParent = savedWorldModel.IsValid() ? savedWorldModel.Parent : null;
		var savedPose = savedWorldModel.IsValid() ? savedWorldModel.LocalTransform : default;
		if ( savedWorldModel.IsValid() )
			savedWorldModel.SetParent( null, true );

		var ragdoll = Controller.CreateRagdoll( ragdollName );

		if ( savedWorldModel.IsValid() && savedParent.IsValid() )
		{
			savedWorldModel.SetParent( savedParent, false );
			savedWorldModel.LocalTransform = savedPose;
		}

		if ( !ragdoll.IsValid() ) return ragdoll;

		foreach ( var dresser in ragdoll.Components.GetAll<Dresser>( FindMode.EverythingInSelfAndDescendants ).ToArray() )
			dresser.Destroy();

		var bodyRenderer = ragdoll.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !bodyRenderer.IsValid() ) return ragdoll;

		bodyRenderer.Enabled = true;
		bodyRenderer.RenderType = ModelRenderer.ShadowRenderType.On;

		foreach ( var renderer in bodyRenderer.Components.GetAll<ModelRenderer>( FindMode.EverythingInDescendants ) )
		{
			renderer.Enabled = true;
			renderer.RenderType = ModelRenderer.ShadowRenderType.On;
		}

		var weaponPrefab = Player.Weapon.Launcher?.VisualPrefab;
		if ( !weaponPrefab.IsValid() ) return ragdoll;

		var heldModel = Player.Presentation.Visuals.CreateWorldLauncherObject( bodyRenderer, weaponPrefab );
		if ( heldModel.IsValid() )
		{
			foreach ( var renderer in heldModel.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
				renderer.RenderType = ModelRenderer.ShadowRenderType.On;
		}

		return ragdoll;
	}

	internal GameObject CreateDeathRagdoll( float lifetime )
	{
		if ( !Networking.IsHost ) return null;

		if ( IsDiving )
		{
			var corpse = DiveBody;
			DiveBody = null;
			corpse.Name = "Death Ragdoll";

			var life = corpse.Components.Create<RagdollLifetime>();
			life.Lifetime = lifetime;
			life.PreserveVelocity = true;
			return corpse;
		}

		if ( !Controller.IsValid() ) return null;

		var renderer = Controller.Renderer;
		if ( !renderer.IsValid() || renderer.Model is null || !renderer.Model.IsValid() ) return null;

		var ragdoll = CreateCleanRagdoll( "Death Ragdoll" );
		if ( !ragdoll.IsValid() ) return null;

		ragdoll.NetworkSpawn( true, Network.Owner );

		var ragdollLifetime = ragdoll.Components.Create<RagdollLifetime>();
		ragdollLifetime.Lifetime = lifetime;
		ragdollLifetime.Velocity = DeathVelocity;

		return ragdoll;
	}

	[Rpc.Host]
	internal void RequestDive( Vector3 motion )
	{
		if ( Rpc.Caller != Network.Owner || Team != Team.Ant || Match?.IsLive != true || DiveBody.IsValid() ) return;
		if ( !float.IsFinite( motion.x ) || !float.IsFinite( motion.y ) ) return;

		var horizontal = motion.WithZ( 0 );
		var speed = Math.Clamp( horizontal.Length * DiveSpeedMultiplier, 0, MaxDiveSpeed );
		var velocity = horizontal.Normal * speed + Vector3.Up * DiveLift;
		StartDive( "Diving Ant", velocity );
	}

	internal void ApplyDamage( float amount, EliminationCause cause, PlayerPawn attacker )
	{
		if ( !Networking.IsHost || Team == Team.Spectator ) return;
		if ( Match is null || !Match.IsLive ) return;
		if ( Team == Team.Smasher && !Match.IsSecondPhase ) return;
		if ( amount <= 0f ) return;

		Health = MathF.Max( 0f, Health - amount );

		if ( Health <= 0f )
			Match.Eliminate( Player, cause, attacker );
	}

	internal void ApplyPropHit( float damage, Vector3 velocity, PlayerPawn attacker )
	{
		if ( !Networking.IsHost || Team != Team.Ant || Match?.IsLive != true ) return;

		lastPropAttacker = attacker;
		propCreditEnds = 4f;
		Push( velocity );
		ApplyDamage( damage, EliminationCause.Prop, attacker );

		if ( Team == Team.Ant && IsProxy )
			PushFromHost( velocity );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	private void PushFromHost( Vector3 velocity )
	{
		if ( Team == Team.Ant ) Push( velocity );
	}

	private void Push( Vector3 velocity )
	{
		if ( IsDiving )
		{
			var physics = DiveBody.Components.Get<ModelPhysics>();
			if ( !physics.IsValid() ) return;

			foreach ( var part in physics.Bodies )
			{
				var body = part.Component;
				if ( body.IsValid() ) body.ApplyImpulse( velocity * body.Mass );
			}
			return;
		}

		var controllerBody = Controller?.Body;
		if ( controllerBody.IsValid() )
			controllerBody.ApplyImpulse( velocity * controllerBody.Mass );
	}

	internal void FallOffArena()
	{
		var pushedBySmasher = !propCreditEnds && lastPropAttacker.IsValid();
		var cause = pushedBySmasher ? EliminationCause.PropFall : EliminationCause.Fall;
		Match?.Eliminate( Player, cause, pushedBySmasher ? lastPropAttacker : null );
	}

	internal void ApplyBlastImpulse( Vector3 impulse )
	{
		if ( !Networking.IsHost || Team == Team.Spectator ) return;

		if ( Team == Team.Ant )
		{
			Knockdown( impulse );
			return;
		}

		if ( Controller.IsValid() && Controller.Body.IsValid() )
			Controller.Body.Velocity += impulse;
	}

	internal void Knockdown( Vector3 impulse )
	{
		if ( !Networking.IsHost || Team != Team.Ant ) return;
		if ( DiveBody.IsValid() ) return;

		StartDive( "Ant Knockdown", impulse );
	}

	private void StartDive( string name, Vector3 velocity )
	{
		var ragdoll = CreateCleanRagdoll( name );
		if ( !ragdoll.IsValid() ) return;

		ragdoll.NetworkSpawn( true, Network.Owner );
		DiveBody = ragdoll;
		diveEnds = DiveDuration;

		var physics = ragdoll.Components.Get<ModelPhysics>();
		if ( physics.IsValid() )
			foreach ( var part in physics.Bodies ) part.Component.Velocity = velocity;
	}

	internal Vector3 DivePosition()
	{
		var physics = DiveBody.Components.Get<ModelPhysics>();
		return physics.IsValid() && physics.Bodies.Count > 0
			? physics.Bodies[0].Component.WorldPosition
			: DiveBody.WorldPosition;
	}

	internal void ClearDive()
	{
		if ( DiveBody.IsValid() ) DiveBody.Destroy();
		DiveBody = null;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Team == Team.Spectator ) return;
		if ( Match is not { IsLive: true } match ) return;

		var diving = IsDiving;
		var position = diving ? DivePosition() : WorldPosition;
		var arena = match.Arena;
		var canFall = Player.TimeSinceSpawned > 1.0f && arena.IsValid();
		if ( canFall && position.z < arena.FallHeight( match.Phase ) )
		{
			FallOffArena();
			return;
		}

		if ( !diving || !diveEnds ) return;

		var ground = Scene.Trace.Ray( position + Vector3.Up * 16, position - Vector3.Up * 48 )
			.IgnoreGameObjectHierarchy( DiveBody )
			.IgnoreGameObjectHierarchy( GameObject )
			.Run();
		var standingPosition = ground.Hit ? ground.HitPosition + Vector3.Up * 4 : position;

		ClearDive();
		Player.Relocate( new Transform( standingPosition, Player.Aim.ToRotation() ) );
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost ) ClearDive();
	}
}
