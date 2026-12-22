using System;

namespace NeoSmash;

public sealed class SmashPlayer : Component
{
	[Property] public PlayerController Controller { get; set; }

	[Sync( SyncFlags.FromHost )] public SmashTeam Team { get; private set; }
	[Sync( SyncFlags.FromHost )] public string PlayerName { get; set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil NextShot { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HasLauncher { get; set; }
	[Sync( SyncFlags.FromHost )] public int RocketAmmo { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 100f;
	[Sync( SyncFlags.FromHost )] public GameObject DiveBody { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject DeathBody { get; internal set; }
	[Sync] public Angles Aim { get; private set; }

	public float MaxHealth => Team == SmashTeam.Smasher ? 300f : 100f;
	public bool ShotReady => NextShot;
	internal float DebugFloorLimit => floorLimit;

	private SmashMatch Match => Scene.GetAllComponents<SmashMatch>().FirstOrDefault();

	private GameObject view;
	private bool ownsView;
	private GameObject viewModelObj;
	private GameObject worldModelObj;
	private bool hadLauncher;
	private TimeSince sinceLauncherFired = 10;

	private Angles spectatorAngles;
	private TimeUntil diveEnds;
	private float floorLimit;
	private TimeSince timeSinceSpawned;
	private Model prefabModel;
	private Color prefabTint;
	private bool dresserApplied;

	protected override void OnStart()
	{
		var renderer = ResolveRenderer();
		prefabModel = renderer?.Model;
		prefabTint = renderer?.Tint ?? Color.White;
		EnsureDresser( renderer );

		spectatorAngles = WorldRotation.Angles();
		if ( Controller.IsValid() )
		{
			Controller.EyeAngles = spectatorAngles;
			Controller.HideBodyInFirstPerson = false;
		}
		if ( IsProxy ) return;

		view = Scene.Camera?.GameObject;
		if ( view.IsValid() ) return;

		view = new GameObject( true, "Local camera" );
		view.NetworkMode = NetworkMode.Never;
		view.Components.Create<CameraComponent>().IsMainCamera = true;
		ownsView = true;
	}

	private void EnsureDresser( SkinnedModelRenderer renderer )
	{
		if ( dresserApplied || !renderer.IsValid() ) return;

		var dresser = renderer.Components.GetOrCreate<Dresser>();
		dresser.BodyTarget = renderer;
		dresser.Source = Dresser.ClothingSource.OwnerConnection;
		_ = dresser.Apply();
		dresserApplied = true;
	}

	private SkinnedModelRenderer ResolveRenderer()
	{
		if ( Controller.IsValid() && Controller.Renderer.IsValid() )
			return Controller.Renderer;

		var r = Components.Get<SkinnedModelRenderer>();
		if ( r.IsValid() )
		{
			if ( Controller.IsValid() ) Controller.Renderer = r;
			return r;
		}

		foreach ( var child in GameObject.Children )
		{
			r = child.Components.Get<SkinnedModelRenderer>();
			if ( r.IsValid() )
			{
				if ( Controller.IsValid() ) Controller.Renderer = r;
				return r;
			}
		}

		return null;
	}

	private static bool IsSameOrChildOf( GameObject candidate, GameObject root )
	{
		for ( var current = candidate; current.IsValid(); current = current.Parent )
		{
			if ( current == root ) return true;
		}
		return false;
	}

	private void SetBodyAndClothingVisible( SkinnedModelRenderer rootRenderer, bool visible, ModelRenderer.ShadowRenderType renderType )
	{
		if ( !rootRenderer.IsValid() ) return;

		foreach ( var r in rootRenderer.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( worldModelObj.IsValid() && IsSameOrChildOf( r.GameObject, worldModelObj ) )
				continue;

			r.Enabled = visible;
			if ( visible && r.RenderType != renderType )
				r.RenderType = renderType;
		}
	}

	private void ApplyModelToRenderer( SkinnedModelRenderer renderer, Model model, Color tint )
	{
		if ( !renderer.IsValid() || model == null || !model.IsValid() || model.IsError ) return;

		renderer.GameObject.Enabled = true;
		renderer.Enabled = true;
		renderer.Model = model;
		renderer.Tint = tint;
		renderer.BoneMergeTarget = null;
		renderer.UseAnimGraph = true;
	}

	private void UpdateModel( SmashMatch match )
	{
		var renderer = ResolveRenderer();
		if ( !renderer.IsValid() ) return;

		if ( !renderer.GameObject.Enabled )
			renderer.GameObject.Enabled = true;

		EnsureDresser( renderer );

		if ( !dresserApplied && prefabModel != null && (renderer.Model != prefabModel || renderer.Tint != prefabTint) )
			ApplyModelToRenderer( renderer, prefabModel, prefabTint );

		UpdateLauncherVisuals( match, renderer );
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, int val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		renderer.Animation.Parameters.TrySet( name, val );
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, float val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		renderer.Animation.Parameters.TrySet( name, val );
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, bool val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		renderer.Animation.Parameters.TrySet( name, val );
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, Vector3 val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		renderer.Animation.Parameters.TrySet( name, val );
	}

	private void SyncAnimParams( SkinnedModelRenderer playerRenderer, bool hasRpg )
	{
		if ( !playerRenderer.IsValid() || !playerRenderer.UseAnimGraph || playerRenderer.Animation is null ) return;

		playerRenderer.Animation.Parameters.TrySet( "holdtype", hasRpg ? "rpg" : "none" );
		SafeSetParam( playerRenderer, "holdtype_handedness", 0 );
		SafeSetParam( playerRenderer, "holdtype_pose", 0 );
		SafeSetParam( playerRenderer, "holdtype_pose_hand", 0f );
		SafeSetParam( playerRenderer, "holdtype_attack", 1 );

		if ( Controller.IsValid() )
		{
			var localAim = playerRenderer.WorldRotation.Inverse * Controller.EyeAngles.Forward;
			SafeSetParam( playerRenderer, "aim_eyes", localAim );
			SafeSetParam( playerRenderer, "aim_head", localAim );
			SafeSetParam( playerRenderer, "aim_body", localAim );
			SafeSetParam( playerRenderer, "aim_body_weight", hasRpg ? 1.0f : 0.5f );
		}
	}

	private GameObject CreateWorldLauncherObject( SmashMatch match, SkinnedModelRenderer targetRenderer )
	{
		var launcherObj = CreateLauncherObject( match.LauncherPrefab, targetRenderer.GameObject, firstPerson: false );
		if ( launcherObj.IsValid() ) PlaceWorldLauncher( launcherObj, targetRenderer );
		return launcherObj;
	}

	private static GameObject CreateLauncherObject( GameObject prefab, GameObject parent, bool firstPerson )
	{
		if ( !prefab.IsValid() ) return null;
		var obj = prefab.Clone( new CloneConfig { Parent = parent, Transform = parent.WorldTransform } );
		obj.Name = firstPerson ? "RPG · First Person" : "RPG · World";
		obj.NetworkMode = NetworkMode.Never;
		foreach ( var renderer in obj.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			renderer.RenderOptions.Game = !firstPerson;
			renderer.RenderOptions.Overlay = firstPerson;
			renderer.RenderType = firstPerson ? ModelRenderer.ShadowRenderType.Off : ModelRenderer.ShadowRenderType.On;
		}
		return obj;
	}

	private static void PlaceWorldLauncher( GameObject launcher, SkinnedModelRenderer renderer )
	{
		if ( renderer.TryGetBoneTransform( "hold_R", out var grip ) || renderer.TryGetBoneTransform( "hand_R", out grip ) )
		{
			var offset = launcher.Components.Get<SmashLauncherRig>()?.HandOffset ?? Vector3.Zero;
			launcher.WorldPosition = grip.Position + grip.Rotation * offset;
			launcher.WorldRotation = grip.Rotation;
			return;
		}

		launcher.LocalPosition = new Vector3( 16, -12, 50 );
		launcher.LocalRotation = Rotation.Identity;
	}

	private void UpdateLauncherVisuals( SmashMatch match, SkinnedModelRenderer playerRenderer )
	{
		var showLauncher = !IsDiving && (Team == SmashTeam.Smasher || Team == SmashTeam.Ant && HasLauncher);

		if ( showLauncher != hadLauncher )
		{
			hadLauncher = showLauncher;
			DestroyWeaponModels();

			if ( showLauncher )
			{
				if ( !IsProxy && view.IsValid() )
					viewModelObj = CreateLauncherObject( match.LauncherPrefab, view, firstPerson: true );

				worldModelObj = CreateWorldLauncherObject( match, playerRenderer );
			}
		}

		SyncAnimParams( playerRenderer, showLauncher );

		var isVisible = !IsDiving && Team != SmashTeam.Spectator;
		var firstPerson = !IsProxy && isVisible && Controller.IsValid() && !Controller.ThirdPerson;
		var bodyRender = firstPerson ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
		SetBodyAndClothingVisible( playerRenderer, isVisible, bodyRender );

		if ( viewModelObj.IsValid() )
		{
			viewModelObj.Enabled = firstPerson;
			var recoil = MathF.Max( 0, 1f - (float)sinceLauncherFired * 8f ) * 4f;
			viewModelObj.LocalPosition = (viewModelObj.Components.Get<SmashLauncherRig>()?.ViewOffset ?? Vector3.Zero) - Vector3.Forward * recoil;
		}
		if ( worldModelObj.IsValid() )
		{
			PlaceWorldLauncher( worldModelObj, playerRenderer );
			foreach ( var renderer in worldModelObj.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
				if ( renderer.RenderType != bodyRender ) renderer.RenderType = bodyRender;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void PlayLauncherFireAnimation()
	{
		sinceLauncherFired = 0;
		var playerRenderer = ResolveRenderer();
		SafeSetParam( playerRenderer, "b_attack", true );
	}

	private void DestroyWeaponModels()
	{
		if ( viewModelObj.IsValid() ) viewModelObj.Destroy();
		if ( worldModelObj.IsValid() ) worldModelObj.Destroy();
		viewModelObj = null;
		worldModelObj = null;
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

	internal Rotation DeathRotation
	{
		get
		{
			var part = PrimaryDivePart();
			return part.IsValid() ? part.WorldRotation : WorldRotation;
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

		var savedWorldModel = worldModelObj;
		var savedParent = savedWorldModel.IsValid() ? savedWorldModel.Parent : null;
		if ( savedWorldModel.IsValid() )
			savedWorldModel.SetParent( null, true );

		var ragdoll = Controller.CreateRagdoll( ragdollName );

		if ( savedWorldModel.IsValid() && savedParent.IsValid() )
			savedWorldModel.SetParent( savedParent, false );

		if ( ragdoll.IsValid() )
		{
			foreach ( var extra in ragdoll.GetAllObjects( false ).Where( o => o.Name.Contains( "RPG", StringComparison.OrdinalIgnoreCase ) || o.Name.Contains( "rpg_vm", StringComparison.OrdinalIgnoreCase ) || o.Name.Contains( "rpg_wm", StringComparison.OrdinalIgnoreCase ) ).ToArray() )
				extra.Destroy();

			foreach ( var d in ragdoll.Components.GetAll<Dresser>( FindMode.EverythingInSelfAndDescendants ).ToArray() )
				d.Destroy();

			var ragRenderer = ragdoll.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
			if ( ragRenderer.IsValid() )
			{
				bool hasFullBodyOverride = ragRenderer.GameObject.Children.Any( c =>
				{
					var mr = c.Components.Get<ModelRenderer>();
					return mr.IsValid() && mr.Model.IsValid() &&
						(mr.Model.ResourcePath.Contains( "skeleton", StringComparison.OrdinalIgnoreCase ) ||
						 c.Name.Contains( "skeleton", StringComparison.OrdinalIgnoreCase ));
				} );

				ragRenderer.Enabled = !hasFullBodyOverride;
				ragRenderer.RenderType = ModelRenderer.ShadowRenderType.On;

				foreach ( var r in ragRenderer.Components.GetAll<ModelRenderer>( FindMode.EverythingInDescendants ) )
				{
					r.Enabled = true;
					r.RenderType = ModelRenderer.ShadowRenderType.On;
				}

				if ( (HasLauncher || Team == SmashTeam.Smasher) && Match is { } match )
				{
					var ragWeapon = CreateWorldLauncherObject( match, ragRenderer );
					if ( ragWeapon.IsValid() )
					{
						foreach ( var r in ragWeapon.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
							r.RenderType = ModelRenderer.ShadowRenderType.On;
					}
				}
			}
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

			var life = corpse.Components.Create<SmashRagdoll>();
			life.Lifetime = lifetime;
			life.PreserveVelocity = true;
			return corpse;
		}

		if ( !Controller.IsValid() ) return null;

		var renderer = ResolveRenderer();
		if ( !renderer.IsValid() || renderer.Model is null || !renderer.Model.IsValid() ) return null;

		var ragdoll = CreateCleanRagdoll( "Death Ragdoll" );
		if ( !ragdoll.IsValid() ) return null;

		ragdoll.NetworkSpawn( true, Network.Owner );

		var life2 = ragdoll.Components.Create<SmashRagdoll>();
		life2.Lifetime = lifetime;
		life2.PreserveVelocity = false;
		life2.Velocity = DeathVelocity;

		return ragdoll;
	}

	protected override void OnUpdate()
	{
		var match = Match;
		if ( match is null ) return;

		UpdateModel( match );

		var diving = DiveBody.IsValid();

		if ( Networking.IsHost && match.IsLive && Team != SmashTeam.Spectator )
		{
			var position = diving ? DivePosition() : WorldPosition;

			if ( timeSinceSpawned > 1.0f && position.z < floorLimit )
			{
				match.Eliminate( this, "fell off the arena" );
				diving = false;
			}
			else if ( diving && diveEnds )
			{
				var ground = Scene.Trace.Ray( position + Vector3.Up * 16, position - Vector3.Up * 48 )
					.IgnoreGameObjectHierarchy( DiveBody ).IgnoreGameObjectHierarchy( GameObject ).Run();

				ClearDive();
				diving = false;
				Relocate( new Transform( ground.Hit ? ground.HitPosition + Vector3.Up * 4 : position, Aim.ToRotation() ) );
			}
		}

		var isSpectating = Team == SmashTeam.Spectator;
		var frozen = match.Phase == SmashPhase.Freeze;

		var renderer = ResolveRenderer();
		var isVisible = !diving && !isSpectating;
		var firstPerson = !IsProxy && isVisible && Controller.IsValid() && !Controller.ThirdPerson;
		var bodyRender = firstPerson ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
		SetBodyAndClothingVisible( renderer, isVisible, bodyRender );

		if ( Controller.IsValid() )
		{
			Controller.Enabled = !isSpectating && !diving;
			if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = !isSpectating && !diving;
			if ( Controller.Body.IsValid() )
				Controller.Body.MotionEnabled = !isSpectating && !diving && !frozen;

			Controller.UseInputControls = !frozen;
			Controller.HoldToJump = Team == SmashTeam.Ant && match.IsLive;
			if ( frozen ) Controller.WishVelocity = Vector3.Zero;
			Controller.UseCameraControls = !isSpectating && !diving;
			Controller.WalkSpeed = Team == SmashTeam.Ant && match.Phase == SmashPhase.First ? 400 : 250;
			Controller.RunSpeed = Controller.WalkSpeed;
		}

		if ( IsProxy ) return;

		if ( Controller.IsValid() ) Aim = Controller.EyeAngles;

		if ( isSpectating && view.IsValid() )
		{
			spectatorAngles += Input.AnalogLook;
			spectatorAngles.pitch = Math.Clamp( spectatorAngles.pitch, -70, 70 );
			spectatorAngles.roll = 0;

			var lookRot = spectatorAngles.ToRotation();
			if ( DeathBody.IsValid() && timeSinceSpawned < 3f )
			{
				var body = DeathBody.Components.Get<ModelPhysics>();
				var target = body.IsValid() && body.Bodies.Count > 0 ? body.Bodies[0].Component.WorldPosition : DeathBody.WorldPosition;
				target += Vector3.Up * 24;
				var trace = Scene.Trace.Ray( target, target - lookRot.Forward * 120 )
					.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( DeathBody )
					.WithoutTags( "playerclip", "trigger" ).Run();
				view.WorldPosition = trace.EndPosition;
			}
			else
			{
				var move = Input.AnalogMove;
				var vertical = (Input.Down( "jump" ) ? 1f : 0f) - (Input.Down( "duck" ) ? 1f : 0f);
				var direction = lookRot.Forward * move.x + lookRot.Left * move.y + Vector3.Up * vertical;
				WorldPosition += direction.ClampLength( 1f ) * 450f * Time.Delta;
				WorldRotation = lookRot;
				view.WorldPosition = WorldPosition + Vector3.Up * 64;
			}
			view.WorldRotation = lookRot;
		}
		else if ( diving && view.IsValid() )
		{
			spectatorAngles += Input.AnalogLook;
			spectatorAngles.pitch = Math.Clamp( spectatorAngles.pitch, -80, 80 );
			spectatorAngles.roll = 0;

			var target = DivePosition() + Vector3.Up * 18;
			var end = target - spectatorAngles.Forward * 95;

			var trace = Scene.Trace.Ray( target, end ).IgnoreGameObjectHierarchy( DiveBody )
				.IgnoreGameObjectHierarchy( GameObject ).Run();

			view.WorldPosition = trace.EndPosition;
			view.WorldRotation = spectatorAngles.ToRotation();
		}

		if ( match.Phase == SmashPhase.Vote )
		{
			for ( var i = 0; i < Math.Min( 9, match.ArenaChoices.Count ); i++ )
				if ( Input.Pressed( $"Slot{i + 1}" ) ) match.SelectArena( i );
			return;
		}

		if ( !match.IsLive ) return;

		if ( !diving && (Team == SmashTeam.Smasher || HasLauncher && RocketAmmo > 0) && ShotReady && Input.Down( "attack1" ) )
		{
			if ( Networking.IsHost ) match.Fire( this, Controller.EyeAngles );
			else RequestShot( Controller.EyeAngles );
		}

		if ( Team == SmashTeam.Ant && match.IsLive && !diving && Input.Pressed( "run" ) )
		{
			var motion = Controller.Velocity.WithZ( 0 );
			if ( motion.Length > 50 )
			{
				spectatorAngles = Controller.EyeAngles;
				RequestDive( motion );
			}
		}
	}

	protected override void OnDestroy()
	{
		DestroyWeaponModels();
		if ( ownsView && view.IsValid() ) view.Destroy();
		if ( Networking.IsHost ) ClearDive();
	}

	internal void PrepareSpawn( SmashTeam team, Transform spawn )
	{
		Team = team;
		DeathBody = null;
		NextShot = 0;
		HasLauncher = false;
		RocketAmmo = 0;
		Health = MaxHealth;
		ApplyPlacement( spawn.Position, spawn.Rotation.Angles() );
	}

	internal void SpawnAt( SmashTeam team, Vector3 position, Angles angles )
	{
		ClearDive();
		PrepareSpawn( team, new Transform( position, angles.ToRotation() ) );
		if ( IsProxy ) Teleport( position, angles );
	}

	internal void Relocate( Transform spawn )
	{
		ClearDive();
		var angles = spawn.Rotation.Angles();
		ApplyPlacement( spawn.Position, angles );
		if ( IsProxy ) Teleport( spawn.Position, angles );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	private void Teleport( Vector3 position, Angles angles ) => ApplyPlacement( position, angles );

	private void ApplyPlacement( Vector3 position, Angles angles )
	{
		timeSinceSpawned = 0;
		floorLimit = position.z - (Team == SmashTeam.Ant && position.z < -1000 ? 900 : 2400);
		WorldPosition = position;
		WorldRotation = Rotation.FromYaw( angles.yaw );

		if ( Controller.IsValid() )
		{
			Controller.EyeAngles = angles;
			Controller.WishVelocity = Vector3.Zero;
			if ( Controller.Body.IsValid() )
			{
				Controller.Body.WorldPosition = position;
				Controller.Body.Velocity = Vector3.Zero;
				Controller.Body.AngularVelocity = Vector3.Zero;
			}
		}

		if ( Network.Active && !IsProxy ) Network.ClearInterpolation();
		spectatorAngles = angles;
		if ( view.IsValid() )
		{
			view.WorldPosition = position + Vector3.Up * 64;
			view.WorldRotation = angles.ToRotation();
		}
	}

	[Rpc.Host]
	private void RequestDive( Vector3 motion )
	{
		if ( Rpc.Caller != Network.Owner || Team != SmashTeam.Ant || Match?.IsLive != true || DiveBody.IsValid() ) return;
		if ( !float.IsFinite( motion.x ) || !float.IsFinite( motion.y ) ) return;

		var ragdoll = CreateCleanRagdoll( "Diving Ant" );
		if ( !ragdoll.IsValid() ) return;

		ragdoll.NetworkSpawn( true, Network.Owner );
		DiveBody = ragdoll;
		diveEnds = 3;

		var speed = Math.Clamp( motion.WithZ( 0 ).Length * 2, 0, 800 );
		var velocity = motion.WithZ( 0 ).Normal * speed + Vector3.Up * 105;

		var physics = ragdoll.Components.Get<ModelPhysics>();
		if ( physics.IsValid() )
			foreach ( var part in physics.Bodies ) part.Component.Velocity = velocity;
	}

	internal void ApplyDamage( float amount, string reason )
	{
		if ( !Networking.IsHost || Team == SmashTeam.Spectator ) return;
		if ( Match is null || !Match.IsLive ) return;
		if ( Team == SmashTeam.Smasher && !Match.IsSecondPhase ) return;
		if ( amount <= 0f ) return;

		Health = MathF.Max( 0f, Health - amount );

		if ( Health <= 0f )
			Match.Eliminate( this, reason );
	}

	internal void ApplyBlastImpulse( Vector3 impulse )
	{
		if ( !Networking.IsHost || Team == SmashTeam.Spectator ) return;

		if ( Team == SmashTeam.Ant )
		{
			Knockdown( impulse );
			return;
		}

		if ( Controller.IsValid() && Controller.Body.IsValid() )
			Controller.Body.Velocity += impulse;
	}

	internal void Knockdown( Vector3 impulse )
	{
		if ( !Networking.IsHost || Team != SmashTeam.Ant ) return;
		if ( DiveBody.IsValid() ) return;

		var ragdoll = CreateCleanRagdoll( "Ant Knockdown" );
		if ( !ragdoll.IsValid() ) return;

		ragdoll.NetworkSpawn( true, Network.Owner );
		DiveBody = ragdoll;
		diveEnds = 3;

		var physics = ragdoll.Components.Get<ModelPhysics>();
		if ( physics.IsValid() )
			foreach ( var part in physics.Bodies ) part.Component.Velocity = impulse;
	}

	private Vector3 DivePosition()
	{
		var physics = DiveBody.Components.Get<ModelPhysics>();
		return physics.IsValid() && physics.Bodies.Count > 0
			? physics.Bodies[0].Component.WorldPosition
			: DiveBody.WorldPosition;
	}

	private void ClearDive()
	{
		if ( DiveBody.IsValid() ) DiveBody.Destroy();
		DiveBody = null;
	}

	[Rpc.Host]
	private void RequestShot( Angles aim )
	{
		if ( Rpc.Caller != Network.Owner ) return;
		if ( !float.IsFinite( aim.pitch ) || !float.IsFinite( aim.yaw ) ) return;

		Match?.Fire( this, aim );
	}
}
