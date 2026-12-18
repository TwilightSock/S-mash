using System;

namespace NeoSmash;

public sealed class SmashPlayer : Component
{
	[Property] public PlayerController Controller { get; set; }

	[Sync( SyncFlags.FromHost )] public SmashTeam Team { get; private set; }
	[Sync( SyncFlags.FromHost )] public string PlayerName { get; set; }
	[Sync( SyncFlags.FromHost )] public int SelectedModelIndex { get; set; } = 0;
	[Sync( SyncFlags.FromHost )] public TimeUntil NextShot { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HasLauncher { get; set; }
	[Sync( SyncFlags.FromHost )] public int RocketAmmo { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 100f;
	[Sync( SyncFlags.FromHost )] public GameObject DiveBody { get; private set; }

	public float MaxHealth => Team == SmashTeam.Smasher ? 300f : 100f;
	public bool ShotReady => NextShot;
	internal float DebugFloorLimit => floorLimit;

	private SmashMatch Match => Scene.GetAllComponents<SmashMatch>().FirstOrDefault();

	private GameObject view;
	private bool ownsView;
	private GameObject viewModelObj;
	private GameObject worldModelObj;
	private bool hadLauncher;
	private bool isThirdPerson;

	private Angles spectatorAngles;
	private TimeUntil diveEnds;
	private float floorLimit;
	private TimeSince timeSinceSpawned;
	private string lastAppliedModelKey;

	private static readonly string[] WatermelonPaths =
	{
		"models/sbox_props/watermelon/watermelon.vmdl",
		"models/sbox_props/watermelon/watermelon01.vmdl",
		"models/food/watermelon/watermelon.vmdl",
		"models/props/watermelon/watermelon.vmdl",
		"models/citizen_props/watermelon01.vmdl",
		"models/rust/watermelon.vmdl",
		"models/dev/sphere.vmdl"
	};

	protected override void OnStart()
	{
		if ( IsProxy ) return;

		view = Scene.Camera?.GameObject;
		if ( view.IsValid() ) return;

		view = new GameObject( true, "Local camera" );
		view.NetworkMode = NetworkMode.Never;
		view.Components.Create<CameraComponent>().IsMainCamera = true;
		ownsView = true;
	}

	internal static Model TryLoadModel( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) ) return null;

		var candidates = new List<string> { path };
		if ( path.EndsWith( ".vmdl_c" ) ) candidates.Add( path[..^2] );
		else if ( path.EndsWith( ".vmdl" ) ) candidates.Add( path + "_c" );

		foreach ( var p in candidates )
		{
			var m = Model.Load( p );
			if ( m != null && m.IsValid() && !m.IsError ) return m;
		}

		return null;
	}

	internal static Model TryLoadWatermelon()
	{
		foreach ( var path in WatermelonPaths )
		{
			var m = TryLoadModel( path );
			if ( m != null ) return m;
		}

		return null;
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

		Model desired = null;
		string key = null;
		Color tint = Color.White;

		if ( Team == SmashTeam.Spectator )
		{
			var specModel = (match.SpectatorModel != null && match.SpectatorModel.IsValid() && !match.SpectatorModel.IsError)
				? match.SpectatorModel
				: TryLoadWatermelon();

			if ( specModel != null )
			{
				desired = specModel;
				key = "__spectator__";
				if ( specModel.ResourcePath != null && specModel.ResourcePath.Contains( "sphere", StringComparison.OrdinalIgnoreCase ) )
					tint = new Color( 0.25f, 0.85f, 0.3f );
			}
		}
		else
		{
			if ( match.PlayerModels != null && match.PlayerModels.Count > 0 )
			{
				int idx = Math.Clamp( SelectedModelIndex, 0, match.PlayerModels.Count - 1 );
				var m = match.PlayerModels[idx];
				if ( m != null && m.IsValid() && !m.IsError )
				{
					desired = m;
					key = $"__player_{idx}__";
				}
			}

			if ( desired == null )
			{
				var fallback = TryLoadModel( "models/player/sbzombie/zombie_male.vmdl" )
					?? TryLoadModel( "models/dev/box.vmdl" );

				if ( fallback != null )
				{
					desired = fallback;
					key = "__fallback__";
				}
			}
		}

		if ( desired != null && key != lastAppliedModelKey )
		{
			ApplyModelToRenderer( renderer, desired, tint );
			lastAppliedModelKey = key;
		}

		UpdateLauncherVisuals( match, renderer );
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, int val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		try { renderer.Animation.Parameters.Set( name, val ); } catch { }
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, float val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		try { renderer.Animation.Parameters.Set( name, val ); } catch { }
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, bool val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		try { renderer.Animation.Parameters.Set( name, val ); } catch { }
	}

	private static void SafeSetParam( SkinnedModelRenderer renderer, string name, Vector3 val )
	{
		if ( !renderer.IsValid() || !renderer.UseAnimGraph || renderer.Animation is null ) return;
		try { renderer.Animation.Parameters.Set( name, val ); } catch { }
	}

	private void SyncAnimParams( SkinnedModelRenderer playerRenderer, bool hasRpg )
	{
		if ( !playerRenderer.IsValid() || !playerRenderer.UseAnimGraph || playerRenderer.Animation is null ) return;

		SafeSetParam( playerRenderer, "holdtype", hasRpg ? 3 : 0 );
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
		var wmModel = (match.LauncherModel != null && match.LauncherModel.IsValid() && !match.LauncherModel.IsError)
			? match.LauncherModel
			: TryLoadModel( "weapons/rpg/w_recoillessrifle.vmdl" );

		if ( !match.LauncherWorldModelPrefab.IsValid() && wmModel == null ) return null;

		targetRenderer.CreateBoneObjects = true;
		var holdBone = targetRenderer.GetBoneObject( "hold_R" ) ?? targetRenderer.GameObject;

		GameObject launcherObj;
		if ( match.LauncherWorldModelPrefab.IsValid() )
		{
			launcherObj = match.LauncherWorldModelPrefab.Clone( holdBone.WorldTransform );
			launcherObj.Name = "RPG WorldModel";
			launcherObj.SetParent( holdBone, false );
			launcherObj.LocalPosition = Vector3.Zero;
			launcherObj.LocalRotation = Rotation.Identity;
			launcherObj.NetworkMode = NetworkMode.Never;
		}
		else
		{
			launcherObj = new GameObject( true, "RPG WorldModel" );
			launcherObj.NetworkMode = NetworkMode.Never;
			launcherObj.SetParent( holdBone, false );
			launcherObj.LocalPosition = Vector3.Zero;
			launcherObj.LocalRotation = Rotation.Identity;

			var wmRenderer = launcherObj.Components.Create<SkinnedModelRenderer>();
			wmRenderer.Model = wmModel;
		}

		foreach ( var child in launcherObj.Children.ToArray() )
		{
			if ( child.Name.Contains( "Hand", StringComparison.OrdinalIgnoreCase ) ||
				 child.Name.Contains( "Arm", StringComparison.OrdinalIgnoreCase ) )
			{
				child.Destroy();
			}
		}

		var wmSkinned = launcherObj.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( wmSkinned.IsValid() )
			wmSkinned.BoneMergeTarget = targetRenderer;

		return launcherObj;
	}

	private void UpdateLauncherVisuals( SmashMatch match, SkinnedModelRenderer playerRenderer )
	{
		var showLauncher = HasLauncher && Team == SmashTeam.Ant && !IsDiving;

		if ( showLauncher != hadLauncher )
		{
			hadLauncher = showLauncher;
			DestroyWeaponModels();

			if ( showLauncher )
			{
				if ( !IsProxy && view.IsValid() && match.LauncherViewModelPrefab.IsValid() )
				{
					viewModelObj = match.LauncherViewModelPrefab.Clone( view.WorldTransform );
					viewModelObj.SetParent( view, false );
					viewModelObj.LocalPosition = Vector3.Zero;
					viewModelObj.LocalRotation = Rotation.Identity;
					viewModelObj.NetworkMode = NetworkMode.Never;

					foreach ( var r in viewModelObj.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
						r.RenderType = ModelRenderer.ShadowRenderType.Off;

					var vmRenderer = viewModelObj.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
					SafeSetParam( vmRenderer, "b_deploy", true );
				}

				worldModelObj = CreateWorldLauncherObject( match, playerRenderer );
			}
		}

		SyncAnimParams( playerRenderer, showLauncher );

		if ( !IsProxy && Controller.IsValid() )
		{
			var isThirdPersonNow = Team == SmashTeam.Spectator || IsDiving || isThirdPerson;

			if ( viewModelObj.IsValid() )
			{
				if ( viewModelObj.Enabled == isThirdPersonNow )
					viewModelObj.Enabled = !isThirdPersonNow;

				foreach ( var r in viewModelObj.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
					if ( r.RenderType != ModelRenderer.ShadowRenderType.Off )
						r.RenderType = ModelRenderer.ShadowRenderType.Off;
			}

			if ( playerRenderer.IsValid() )
			{
				var desiredBodyRender = isThirdPersonNow
					? ModelRenderer.ShadowRenderType.On
					: ModelRenderer.ShadowRenderType.ShadowsOnly;

				if ( playerRenderer.RenderType != desiredBodyRender )
					playerRenderer.RenderType = desiredBodyRender;
			}

			if ( worldModelObj.IsValid() )
			{
				var desiredWorldRender = isThirdPersonNow
					? ModelRenderer.ShadowRenderType.On
					: ModelRenderer.ShadowRenderType.ShadowsOnly;

				foreach ( var r in worldModelObj.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
					if ( r.RenderType != desiredWorldRender )
						r.RenderType = desiredWorldRender;
			}
		}
	}

	internal void PlayLauncherFireAnimation()
	{
		if ( viewModelObj.IsValid() )
		{
			var vmRenderer = viewModelObj.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
			SafeSetParam( vmRenderer, "b_attack", true );
			if ( RocketAmmo > 0 ) SafeSetParam( vmRenderer, "b_reload", true );
		}

		var playerRenderer = ResolveRenderer();
		SafeSetParam( playerRenderer, "b_attack", true );
	}

	internal Vector3 GetMuzzlePosition()
	{
		if ( !IsProxy && viewModelObj.IsValid() && viewModelObj.Enabled )
		{
			var vmRenderer = viewModelObj.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
			if ( vmRenderer.IsValid() && vmRenderer.GetAttachment( "muzzle" ) is { } muzzle )
				return muzzle.Position;
		}

		if ( worldModelObj.IsValid() )
		{
			var wmSkinned = worldModelObj.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
			if ( wmSkinned.IsValid() && wmSkinned.GetAttachment( "muzzle" ) is { } muzzle )
				return muzzle.Position;
		}

		var eye = Controller.IsValid() ? Controller.EyePosition : WorldPosition + Vector3.Up * 64f;
		var forward = Controller.IsValid() ? Controller.EyeAngles.Forward : WorldRotation.Forward;
		return eye + forward * 48f;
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

			if ( HasLauncher && Match is { } match )
			{
				var ragRenderer = ragdoll.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
				if ( ragRenderer.IsValid() )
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

		ragdoll.NetworkSpawn();

		var life2 = ragdoll.Components.Create<SmashRagdoll>();
		life2.Lifetime = lifetime;
		life2.PreserveVelocity = false;
		life2.Velocity = DeathVelocity;

		return ragdoll;
	}

	private void DrawViewDebug()
	{
		if ( DebugOverlay is null ) return;

		string mode;
		if ( Team == SmashTeam.Spectator )
			mode = "3-Е ЛИЦО (Наблюдатель / Spectator)";
		else if ( IsDiving )
			mode = "3-Е ЛИЦО (Дайв / Рэгдолл)";
		else if ( isThirdPerson )
			mode = "3-Е ЛИЦО (Кастомная камера на C)";
		else if ( Controller.IsValid() && Controller.ThirdPerson )
			mode = "3-Е ЛИЦО (Встроенное в PlayerController!)";
		else
			mode = "1-Е ЛИЦО (First Person)";

		var ctrlThird = Controller.IsValid() ? Controller.ThirdPerson.ToString() : "null";
		var ctrlCam = Controller.IsValid() ? Controller.UseCameraControls.ToString() : "null";
		var vmActive = viewModelObj.IsValid() && viewModelObj.Enabled;

		DebugOverlay.ScreenText( new Vector2( 24, 140 ), "[DEBUG КАМЕРЫ]", size: 15, flags: TextFlag.LeftTop, color: Color.Yellow );
		DebugOverlay.ScreenText( new Vector2( 24, 160 ), $"Режим: {mode}", size: 15, flags: TextFlag.LeftTop, color: Color.Yellow );
		DebugOverlay.ScreenText( new Vector2( 24, 180 ), $"isThirdPerson: {isThirdPerson} | Controller.ThirdPerson: {ctrlThird}", size: 15, flags: TextFlag.LeftTop, color: Color.Yellow );
		DebugOverlay.ScreenText( new Vector2( 24, 200 ), $"UseCameraControls: {ctrlCam} | ViewModel активна: {vmActive}", size: 15, flags: TextFlag.LeftTop, color: Color.Yellow );
	}

	protected override void OnUpdate()
	{
		var match = Match;
		if ( match is null ) return;

		UpdateModel( match );

		var diving = DiveBody.IsValid();

		if ( Networking.IsHost && Team != SmashTeam.Spectator )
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
				Teleport( ground.Hit ? ground.HitPosition + Vector3.Up * 4 : position, Controller.EyeAngles );
			}

			if ( match.Phase == SmashPhase.Freeze )
			{
				if ( Controller.IsValid() && Controller.Body.IsValid() )
					Controller.Body.Velocity = Vector3.Zero;
				if ( Controller.IsValid() )
					Controller.WishVelocity = Vector3.Zero;
			}
		}

		var isSpectating = Team == SmashTeam.Spectator;

		var renderer = ResolveRenderer();
		if ( renderer.IsValid() ) renderer.Enabled = !diving;

		if ( Controller.IsValid() )
		{
			Controller.Enabled = !isSpectating && !diving;
			if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = !isSpectating && !diving;
			if ( Controller.Body.IsValid() ) Controller.Body.MotionEnabled = !isSpectating && !diving;

			Controller.UseInputControls = match.Phase != SmashPhase.Freeze;
			Controller.UseCameraControls = !isSpectating && !diving && !isThirdPerson;
			Controller.WalkSpeed = Team == SmashTeam.Ant && match.Phase == SmashPhase.First ? 400 : 250;
			Controller.RunSpeed = Controller.WalkSpeed;
		}

		if ( IsProxy ) return;

		DrawViewDebug();

		if ( !isSpectating && !diving && (Input.Pressed( "View" ) || Input.Keyboard.Pressed( "C" )) )
		{
			isThirdPerson = !isThirdPerson;
			if ( Controller.IsValid() )
			{
				Controller.ThirdPerson = isThirdPerson;
				Controller.UseCameraControls = !isThirdPerson;
			}
		}

		if ( match.Phase == SmashPhase.Freeze )
		{
			if ( Controller.IsValid() && Controller.Body.IsValid() )
				Controller.Body.Velocity = Vector3.Zero;
			if ( Controller.IsValid() )
				Controller.WishVelocity = Vector3.Zero;
		}

		if ( match.Phase != SmashPhase.Vote && Team == SmashTeam.Spectator )
		{
			if ( match.PlayerModels != null )
			{
				var count = Math.Min( match.PlayerModels.Count, 9 );
				for ( int i = 0; i < count; i++ )
				{
					if ( Input.Pressed( $"Slot{i + 1}" ) )
						match.RegisterModelChoice( i );
				}
			}
		}

		if ( isSpectating && view.IsValid() )
		{
			spectatorAngles += Input.AnalogLook;
			spectatorAngles.pitch = Math.Clamp( spectatorAngles.pitch, -70, 70 );
			spectatorAngles.roll = 0;

			var lookRot = spectatorAngles.ToRotation();
			var move = Input.AnalogMove;
			var moveVel = (lookRot.Forward * move.x + lookRot.Left * move.y) * 450f;

			WorldPosition += moveVel * Time.Delta;
			WorldRotation = lookRot;

			var eyePos = WorldPosition + Vector3.Up * 64;
			var camPos = eyePos - lookRot.Forward * 180;

			var trace = Scene.Trace.Ray( eyePos, camPos )
				.IgnoreGameObjectHierarchy( GameObject )
				.Run();

			view.WorldPosition = trace.EndPosition;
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
		else if ( isThirdPerson && view.IsValid() && Controller.IsValid() )
		{
			var lookRot = Controller.EyeAngles.ToRotation();
			var eyePos = Controller.EyePosition;
			var camPos = eyePos - lookRot.Forward * 140f + lookRot.Right * 22f + Vector3.Up * 12f;

			var trace = Scene.Trace.Ray( eyePos, camPos )
				.WithoutTags( "player", "trigger", "smash_projectile" )
				.IgnoreGameObjectHierarchy( GameObject )
				.Run();

			view.WorldPosition = trace.EndPosition;
			view.WorldRotation = lookRot;
		}

		if ( match.Phase == SmashPhase.Vote )
		{
			if ( Input.Pressed( "use" ) ) SubmitVote( false );
			if ( Input.Pressed( "reload" ) ) SubmitVote( true );
			return;
		}

		if ( !match.IsLive ) return;

		if ( (Team == SmashTeam.Smasher || HasLauncher && RocketAmmo > 0) && ShotReady && Input.Down( "attack1" ) )
		{
			if ( Team == SmashTeam.Ant && HasLauncher )
				PlayLauncherFireAnimation();

			RequestShot( Controller.EyeAngles, GetMuzzlePosition() );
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

	internal void SpawnAt( SmashTeam team, Vector3 position, Angles angles )
	{
		ClearDive();

		Team = team;
		NextShot = 0;
		HasLauncher = false;
		RocketAmmo = 0;
		Health = MaxHealth;
		timeSinceSpawned = 0f;

		var safeLimit = team == SmashTeam.Ant && position.z < -1000 ? 900f : 2400f;
		floorLimit = position.z - safeLimit;

		WorldPosition = position;
		WorldRotation = angles.ToRotation();

		if ( Controller.IsValid() )
		{
			Controller.EyeAngles = angles;
			Controller.WishVelocity = Vector3.Zero;
			if ( Controller.Body.IsValid() )
			{
				Controller.Body.WorldPosition = position;
				Controller.Body.Velocity = Vector3.Zero;
			}
		}

		Teleport( position, angles );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	private void Teleport( Vector3 position, Angles angles )
	{
		WorldPosition = position;
		WorldRotation = angles.ToRotation();

		if ( Controller.IsValid() )
		{
			Controller.EyeAngles = angles;
			Controller.WishVelocity = Vector3.Zero;
			if ( Controller.Body.IsValid() )
			{
				Controller.Body.WorldPosition = position;
				Controller.Body.Velocity = Vector3.Zero;
			}
		}

		var body = Components.Get<Rigidbody>();
		if ( body.IsValid() )
		{
			body.WorldPosition = position;
			body.Velocity = Vector3.Zero;
		}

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

		ragdoll.NetworkSpawn();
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

		ragdoll.NetworkSpawn();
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
	private void RequestShot( Angles aim, Vector3 muzzlePos )
	{
		if ( Rpc.Caller != Network.Owner ) return;
		if ( !float.IsFinite( aim.pitch ) || !float.IsFinite( aim.yaw ) ) return;

		Match?.Fire( this, aim, muzzlePos );
	}

	[Rpc.Host]
	private void SubmitVote( bool switchArena )
	{
		if ( Rpc.Caller != Network.Owner || Rpc.Caller is null ) return;
		Match?.RegisterVote( Rpc.Caller.Id, switchArena );
	}
}
