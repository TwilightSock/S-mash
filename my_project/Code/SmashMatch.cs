using System;
using System.Threading.Tasks;
using Sandbox.Network;

namespace NeoSmash;

public enum SmashTeam { Spectator, Ant, Smasher }
public enum SmashPhase { Waiting, Freeze, First, Second, Break, Vote }

public sealed class SmashMatch : Component, Component.INetworkListener
{
	[Property] public SceneFile OtherArena { get; set; }

	[Property, Group( "Models & Prefabs" )] public Model ProjectileModel { get; set; }
	[Property, Group( "Models & Prefabs" )] public Model RocketModel { get; set; }
	[Property, Group( "Models & Prefabs" )] public Model LauncherModel { get; set; }
	[Property, Group( "Models & Prefabs" )] public GameObject LauncherViewModelPrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public GameObject LauncherWorldModelPrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public GameObject RocketProjectilePrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public GameObject RocketExplosionPrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public Model SpectatorModel { get; set; }
	[Property, Group( "Models & Prefabs" )] public List<Model> PlayerModels { get; set; } = new();

	[Property, Group( "Sounds & Music" )] public SoundEvent RoundMusic { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RoundStartSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent PhaseTwoSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RoundEndSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent VendingFireSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RocketFireSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RocketExplodeSound { get; set; }

	[Property, Group( "Match Rules" )] public int RoundSeconds { get; set; } = 100;
	[Property, Group( "Match Rules" )] public int FreezeSeconds { get; set; } = 3;
	[Property, Group( "Match Rules" )] public int BreakSeconds { get; set; } = 10;
	[Property, Group( "Match Rules" )] public int RoundsPerMap { get; set; } = 15;
	[Property, Group( "Match Rules" )] public bool SoloPractice { get; set; } = true;

	[Sync( SyncFlags.FromHost )] public SmashPhase Phase { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil PhaseEnds { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Round { get; private set; }
	[Sync( SyncFlags.FromHost )] public int AntWins { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SmasherWins { get; private set; }
	[Sync( SyncFlags.FromHost )] public string Announcement { get; private set; }
	[Sync( SyncFlags.FromHost )] public int StayVotes { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SwitchVotes { get; private set; }
	[Sync( SyncFlags.FromHost )] public int VoteTarget { get; private set; }

	public int AntScore => AntWins;
	public int SmasherScore => SmasherWins;
	public string Banner { get => Announcement; private set => Announcement = value; }

	public IEnumerable<SmashPlayer> Players => Scene.GetAllComponents<SmashPlayer>();
	public SmashPlayer LocalPlayer => Players.FirstOrDefault( p => !p.IsProxy );
	public bool IsLive => Phase == SmashPhase.First || Phase == SmashPhase.Second;
	public bool IsSecondPhase => Phase == SmashPhase.Second;
	public int TimeLeft => Math.Max( 0, (int)MathF.Ceiling( PhaseEnds ) );

	private readonly List<GameObject> projectiles = new();
	private readonly List<GameObject> pickups = new();
	private readonly List<GameObject> ragdolls = new();
	private readonly Dictionary<Guid, bool> votes = new();
	private readonly Dictionary<Guid, int> modelChoices = new();
	private readonly Dictionary<GameObject, Transform> platformHomes = new();
	private readonly HashSet<Guid> nextSmashers = new();
	private int smasherIndex;
	private bool switchingArena;
	private static SoundHandle activeMusic;

	[ConCmd( "smash_help", Help = "Показать список консольных команд Neo-Smash" )]
	public static void PrintConsoleHelp()
	{
		Log.Info( "=== Neo-Smash Console Commands ===" );
		Log.Info( "  smash_skip               - пропустить текущую фазу (Freeze / Phase 1 / Phase 2 / Break)" );
		Log.Info( "  smash_phase2             - мгновенно перейти ко 2-й фазе и заспавнить РПГ" );
		Log.Info( "  smash_time <сек>         - установить оставшееся время текущей фазы (пример: smash_time 5)" );
		Log.Info( "  smash_roundtime <сек>    - изменить общую длительность раунда (пример: smash_roundtime 30)" );
		Log.Info( "  smash_rpg [патроны]      - выдать всем Ant гранатомёт Ashford R-7 (по умолчанию 3 ракеты)" );
		Log.Info( "==================================" );
	}

	[ConCmd( "smash_skip", Help = "Пропустить текущую фазу матча" )]
	public static void CmdSkipPhase()
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match is null ) return;
		match.PhaseEnds = 0.05f;
	}

	[ConCmd( "smash_phase2", Help = "Перейти сразу ко второй фазе раунда" )]
	public static void CmdStartPhase2()
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match is null ) return;

		if ( match.Phase == SmashPhase.First || match.Phase == SmashPhase.Freeze )
		{
			match.Phase = SmashPhase.First;
			match.PhaseEnds = 0.05f;
		}
	}

	[ConCmd( "smash_time", Help = "Установить остаток времени текущей фазы в секундах" )]
	public static void CmdSetPhaseTime( float seconds )
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match is null ) return;
		match.PhaseEnds = Math.Max( 0.1f, seconds );
	}

	[ConCmd( "smash_roundtime", Help = "Изменить общую длительность будущих раундов в секундах" )]
	public static void CmdSetRoundTime( int seconds )
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match is null ) return;
		match.RoundSeconds = Math.Max( 5, seconds );
	}

	[ConCmd( "smash_rpg", Help = "Выдать всем Ant гранатомёт Ashford R-7 с указанным числом ракет" )]
	public static void CmdGiveRpg( int ammo = 3 )
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match is null ) return;

		foreach ( var player in match.Players )
		{
			if ( player.Team == SmashTeam.Ant )
			{
				player.HasLauncher = true;
				player.RocketAmmo = Math.Max( 1, ammo );
			}
		}
	}

	private void EnsureDefaultModels()
	{
		if ( SpectatorModel == null || !SpectatorModel.IsValid() || SpectatorModel.IsError )
		{
			var watermelon = SmashPlayer.TryLoadWatermelon();
			if ( watermelon != null ) SpectatorModel = watermelon;
		}

		if ( PlayerModels == null ) PlayerModels = new();
		PlayerModels.RemoveAll( m => m == null || !m.IsValid() || m.IsError );

		string[] defaultModelPaths =
		{
			"models/player/sbzombie/zombie_male.vmdl",
			"models/player/skeleton/skeleton_player_model.vmdl",
			"models/citizen/citizen.vmdl"
		};

		foreach ( var path in defaultModelPaths )
		{
			var loaded = SmashPlayer.TryLoadModel( path );
			if ( loaded != null && !PlayerModels.Any( m => m.ResourcePath == loaded.ResourcePath ) )
				PlayerModels.Add( loaded );
		}

		if ( LauncherModel == null || !LauncherModel.IsValid() || LauncherModel.IsError )
		{
			var launcher = SmashPlayer.TryLoadModel( "weapons/rpg/w_recoillessrifle.vmdl" );
			if ( launcher != null ) LauncherModel = launcher;
		}
	}

	protected override void OnStart()
	{
		PrintConsoleHelp();

		if ( !Networking.IsHost ) return;

		EnsureDefaultModels();

		foreach ( var obj in Scene.GetAllObjects( false ).Where( o => o.Tags.Has( "smash_platform" ) ) )
			platformHomes[obj] = obj.WorldTransform;

		if ( !Networking.IsActive )
		{
			Networking.CreateLobby( new LobbyConfig { Name = "Neo-Smash", MaxPlayers = 16 } );
			return;
		}

		if ( Connection.Local is not null && Players.All( p => p.Network.Owner != Connection.Local ) )
			SpawnPlayer( Connection.Local );

		BeginRound();
	}

	protected override void OnDestroy()
	{
		StopActiveMusic();
	}

	public void OnActive( Connection channel )
	{
		if ( !Networking.IsHost ) return;

		EnsureDefaultModels();
		SpawnPlayer( channel );

		var minPlayers = SoloPractice ? 1 : 2;
		if ( Players.Count() >= minPlayers && (Phase == SmashPhase.Waiting || Phase == SmashPhase.Break || Phase == SmashPhase.Vote && Players.Count() < 3) )
			BeginRound();
	}

	public void OnDisconnected( Connection channel )
	{
		if ( !Networking.IsHost ) return;

		foreach ( var player in Players.Where( p => p.Network.Owner == channel ).ToArray() )
			player.GameObject.Destroy();

		if ( IsLive ) CheckRoundState();
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		var minPlayers = SoloPractice ? 1 : 2;
		if ( Phase == SmashPhase.Waiting && Players.Count() >= minPlayers )
		{
			BeginRound();
			return;
		}

		if ( Phase == SmashPhase.Freeze && PhaseEnds )
		{
			Phase = SmashPhase.First;
			PhaseEnds = Math.Max( 12, RoundSeconds * 2 / 5 );
			Announcement = "Phase 1 · Keep moving and use Shift to dive";
			Play2DSound( RoundStartSound, "neosmash/sounds/round_start.sound" );
		}
		else if ( Phase == SmashPhase.First && PhaseEnds )
		{
			Phase = SmashPhase.Second;
			PhaseEnds = Math.Max( 12, RoundSeconds - RoundSeconds * 2 / 5 );
			Announcement = "Phase 2 · Rockets are live";

			var antsToMove = Players.Where( p => p.Team == SmashTeam.Ant ).ToArray();
			var smashersToMove = Players.Where( p => p.Team == SmashTeam.Smasher ).ToArray();

			PlaceByMarkerName( antsToMove, SmashTeam.Ant, "anttele" );
			PlaceByMarkerName( smashersToMove, SmashTeam.Smasher, "smashtele" );

			SpawnPickups();
			Play2DSound( PhaseTwoSound, "neosmash/sounds/phase2.sound" );
		}
		else if ( Phase == SmashPhase.Second && PhaseEnds )
		{
			EndRound( SmashTeam.Ant, "Ants survived the timer" );
		}
		else if ( Phase == SmashPhase.Break && PhaseEnds )
		{
			BeginRound();
		}
		else if ( Phase == SmashPhase.Vote && PhaseEnds && !switchingArena )
		{
			switchingArena = true;
			if ( SwitchVotes >= VoteTarget && OtherArena.IsValid() )
				Game.ActiveScene.Load( OtherArena );
			else
			{
				Round = 0;
				BeginRound();
			}
		}
	}

	public void RegisterModelChoice( int index )
	{
		if ( PlayerModels == null || PlayerModels.Count == 0 ) return;
		index = Math.Clamp( index, 0, PlayerModels.Count - 1 );

		if ( Networking.IsHost )
		{
			if ( Connection.Local is not null )
				ApplyModelChoiceFor( Connection.Local.Id, index );
		}
		else
		{
			RpcSetModelChoice( index );
		}
	}

	[Rpc.Host]
	private void RpcSetModelChoice( int index )
	{
		if ( Rpc.Caller is null ) return;
		ApplyModelChoiceFor( Rpc.Caller.Id, index );
	}

	private void ApplyModelChoiceFor( Guid playerId, int index )
	{
		if ( PlayerModels == null || PlayerModels.Count == 0 ) return;
		index = Math.Clamp( index, 0, PlayerModels.Count - 1 );

		modelChoices[playerId] = index;

		var player = Players.FirstOrDefault( p => p.Network.Owner?.Id == playerId );
		if ( player.IsValid() )
			player.SelectedModelIndex = index;
	}

	internal void Fire( SmashPlayer player, Angles aim, Vector3 muzzlePos = default )
	{
		var rocket = player.Team == SmashTeam.Ant && Phase == SmashPhase.Second && player.HasLauncher && player.RocketAmmo > 0;

		if ( !IsLive || !player.ShotReady || player.Team != SmashTeam.Smasher && !rocket ) return;

		var direction = aim.Forward;
		var eye = player.Controller.EyePosition;

		var targetStart = rocket && muzzlePos != Vector3.Zero ? muzzlePos : eye + direction * 54f;
		var start = Scene.Trace.Ray( eye, targetStart )
			.WithoutTags( "trigger", "player", "smash_projectile" )
			.IgnoreGameObjectHierarchy( player.GameObject )
			.Run();

		if ( start.Hit && !rocket ) return;

		player.NextShot = rocket ? 1.5f : 4f;
		if ( rocket ) player.RocketAmmo--;

		GameObject obj;
		if ( rocket && RocketProjectilePrefab.IsValid() )
		{
			obj = RocketProjectilePrefab.Clone( start.EndPosition );
			obj.Name = "Ashford R-7 Rocket";
		}
		else
		{
			obj = new GameObject( false, rocket ? "Rocket" : "Vending machine" );
			obj.WorldPosition = start.EndPosition;

			var render = obj.Components.Create<ModelRenderer>();
			var model = rocket ? RocketModel : ProjectileModel;
			render.Model = model ?? Model.Load( "models/dev/box.vmdl" );

			if ( model is null && rocket )
			{
				render.Tint = Color.White;
				obj.WorldScale = new Vector3( 0.52f, 0.11f, 0.11f );
			}
			else if ( model is null )
			{
				render.Tint = Color.Orange;
				obj.WorldScale = new Vector3( 0.7f, 0.7f, 1.15f );
			}
		}

		obj.WorldRotation = rocket ? Rotation.LookAt( direction ) : Rotation.LookAt( direction ) * Rotation.FromRoll( 90 );
		obj.Tags.Add( "smash_projectile" );

		var shape = obj.Components.Get<BoxCollider>() ?? obj.Components.Create<BoxCollider>();
		if ( !rocket || shape.Scale == Vector3.Zero )
		{
			var model = rocket ? RocketModel : ProjectileModel;
			shape.Scale = model?.Bounds.Size ?? new Vector3( 34, 34, 60 );
			shape.Center = model?.Bounds.Center ?? Vector3.Zero;
		}

		var body = obj.Components.Get<Rigidbody>() ?? obj.Components.Create<Rigidbody>();
		body.MassOverride = rocket ? 15 : 1200;
		body.Gravity = !rocket;
		body.LinearDamping = 0f;
		body.AngularDamping = 0f;
		body.EnhancedCcd = true;
		body.CollisionEventsEnabled = true;

		if ( rocket )
			body.Locking = new PhysicsLock { Pitch = true, Yaw = true, Roll = true };

		var projectile = obj.Components.Get<SmashProjectile>() ?? obj.Components.Create<SmashProjectile>();
		projectile.Owner = player;
		projectile.IsRocket = rocket;
		projectile.LaunchDirection = direction;

		obj.NetworkSpawn();

		if ( !rocket )
			body.Velocity = direction * 4000;

		projectiles.Add( obj );

		if ( rocket )
			Play3DSound( RocketFireSound, "neosmash/sounds/fire.sound", eye );
		else
			Play3DSound( VendingFireSound, "neosmash/sounds/fire.sound", eye );
	}

	internal void PlayExplosionEffects( Vector3 position )
	{
		TriggerRocketExplosionEffects( position );
	}

	internal void TriggerRocketExplosionEffects( Vector3 position )
	{
		Play3DSound( RocketExplodeSound, "neosmash/sounds/rocket_impact.sound", position );
		BroadcastExplosionEffects( position );
	}

	[Rpc.Broadcast]
	private void BroadcastExplosionEffects( Vector3 position )
	{
		if ( RocketExplosionPrefab.IsValid() )
		{
			var vfx = RocketExplosionPrefab.Clone( position );
			vfx.NetworkMode = NetworkMode.Never;
			_ = DestroyAfterDelay( vfx, 3.0f );
		}

		var flashObj = new GameObject( true, "Rocket Explosion Flash" );
		flashObj.WorldPosition = position;
		flashObj.NetworkMode = NetworkMode.Never;

		var light = flashObj.Components.Create<PointLight>();
		light.LightColor = new Color( 1f, 0.55f, 0.15f );
		light.Radius = 420f;
		light.Attenuation = 1.5f;

		_ = DestroyAfterDelay( flashObj, 0.14f );
	}

	private static async Task DestroyAfterDelay( GameObject obj, float seconds )
	{
		await GameTask.DelaySeconds( seconds );
		if ( obj.IsValid() ) obj.Destroy();
	}

	private void Play2DSound( SoundEvent ev, string fallbackPath )
	{
		if ( ev.IsValid() )
			PlaySoundSafe( ev.ResourceName, Vector3.Zero, true );
		else
			PlaySoundSafe( fallbackPath, Vector3.Zero, true );
	}

	private void Play3DSound( SoundEvent ev, string fallbackPath, Vector3 pos )
	{
		if ( ev.IsValid() )
			PlaySoundSafe( ev.ResourceName, pos, false );
		else
			PlaySoundSafe( fallbackPath, pos, false );
	}

	[Rpc.Broadcast]
	public void PlaySoundSafe( string path, Vector3 position, bool is2D )
	{
		if ( string.IsNullOrWhiteSpace( path ) ) return;
		try
		{
			var snd = is2D ? Sound.Play( path ) : Sound.Play( path, position );
			if ( snd is not null )
			{
				snd.Volume = 1.0f;
				snd.SpacialBlend = is2D ? 0.0f : 1.0f;
			}
		}
		catch { }
	}

	private static void StopActiveMusic()
	{
		if ( activeMusic is not null )
		{
			try { activeMusic.Stop( 0.0f ); } catch { }
			activeMusic = null;
		}
		Sound.StopAll( 0.0f );
	}

	[Rpc.Broadcast]
	private void BroadcastStopRoundMusic()
	{
		StopActiveMusic();
	}

	[Rpc.Broadcast]
	private void BroadcastRoundMusic( string path )
	{
		StopActiveMusic();
		if ( string.IsNullOrWhiteSpace( path ) ) return;

		try
		{
			activeMusic = Sound.Play( path );
			if ( activeMusic is not null )
			{
				activeMusic.Volume = 0.6f;
				activeMusic.SpacialBlend = 0.0f;
			}
		}
		catch { }
	}

	[Rpc.Broadcast]
	public void PlayWeaponSound( string path, Vector3 position )
	{
		PlaySoundSafe( path, position, false );
	}

	[Rpc.Broadcast]
	public void PlayWeaponSoundEvent( string soundName, Vector3 position )
	{
		PlaySoundSafe( soundName, position, false );
	}

	internal void RegisterVote( Guid voter, bool switchArena )
	{
		if ( Phase != SmashPhase.Vote || !Players.Any( p => p.Network.Owner?.Id == voter ) ) return;

		votes[voter] = switchArena;
		StayVotes = votes.Values.Count( v => !v );
		SwitchVotes = votes.Values.Count( v => v );
	}

	internal SmashPlayer FindPlayer( GameObject obj )
	{
		if ( !obj.IsValid() ) return null;

		var direct = obj.Components.GetInAncestorsOrSelf<SmashPlayer>();
		if ( direct.IsValid() ) return direct;

		var root = obj.Root;
		return Players.FirstOrDefault( p => p.DiveBody.IsValid() && (p.DiveBody == obj || p.DiveBody == root) );
	}

	internal void Eliminate( SmashPlayer player, string reason )
	{
		if ( !Networking.IsHost || !player.IsValid() || player.Team == SmashTeam.Spectator ) return;

		var wasSmasher = player.Team == SmashTeam.Smasher;

		var ragdoll = player.CreateDeathRagdoll( lifetime: 10f );
		if ( ragdoll.IsValid() )
			ragdolls.Add( ragdoll );

		player.SpawnAt( SmashTeam.Spectator, player.DeathPosition + Vector3.Up * 64f, player.Controller.EyeAngles );
		Announcement = $"{player.PlayerName} {reason}";

		if ( wasSmasher && player.Network.Owner is not null ) nextSmashers.Add( player.Network.Owner.Id );
		CheckRoundState();
	}

	private void CheckRoundState()
	{
		if ( !IsLive ) return;

		var ants = Players.Count( p => p.Team == SmashTeam.Ant );
		var smashers = Players.Count( p => p.Team == SmashTeam.Smasher );

		if ( ants == 0 && smashers == 0 )
		{
			EndRound( SmashTeam.Smasher, "Everyone eliminated" );
			return;
		}

		if ( SoloPractice && Players.Count() < 2 ) return;

		if ( smashers == 0 ) EndRound( SmashTeam.Ant, "Smasher eliminated" );
		else if ( ants == 0 ) EndRound( SmashTeam.Smasher, "All Ants eliminated" );
	}

	private Transform FindSafeSpawn( params string[] tags )
	{
		var all = Scene.GetAllObjects( true ).ToArray();
		var spots = all.Where( o => tags.Any( o.Tags.Has ) ).ToArray();
		if ( spots.Length == 0 )
			spots = all.Where( o => o.Tags.Has( "info_player_start" ) || o.Name.Contains( "info_player", StringComparison.OrdinalIgnoreCase ) ).ToArray();

		if ( spots.Length == 0 )
			spots = all.Where( o => o.Tags.Has( "smash_platform" ) || o.Name.Contains( "physbox", StringComparison.OrdinalIgnoreCase ) ).ToArray();

		if ( spots.Length > 0 )
		{
			var chosen = spots[Random.Shared.Next( spots.Length )];
			var basePos = chosen.WorldPosition;

			var surface = Scene.Trace.Ray( basePos + Vector3.Up * 250f, basePos - Vector3.Up * 150f )
				.WithoutTags( "player", "trigger" )
				.Run();

			var finalPos = surface.Hit ? surface.HitPosition + Vector3.Up * 12f : basePos + Vector3.Up * 48f;
			return new Transform( finalPos, chosen.WorldRotation );
		}

		var groundTrace = Scene.Trace.Ray( new Vector3( 0, 0, 3000 ), new Vector3( 0, 0, -3000 ) )
			.WithoutTags( "player", "trigger" )
			.Run();

		var safePos = groundTrace.Hit ? groundTrace.HitPosition + Vector3.Up * 24f : new Vector3( 0, 0, 900f );
		return new Transform( safePos, Rotation.Identity );
	}

	private void SpawnPlayer( Connection channel )
	{
		EnsureDefaultModels();

		var playerObj = new GameObject( true, channel.DisplayName );
		playerObj.Tags.Add( "player" );

		var controller = playerObj.Components.Create<PlayerController>();
		controller.UseInputControls = true;
		controller.UseCameraControls = true;
		controller.BodyHeight = 72;
		controller.BodyRadius = 16;
		controller.WalkSpeed = 250;
		controller.RunSpeed = 250;
		controller.JumpSpeed = 340;
		controller.ThirdPerson = false;

		var bodyObj = new GameObject( true, "ZombieBody" );
		bodyObj.SetParent( playerObj, false );

		var renderer = bodyObj.Components.Create<SkinnedModelRenderer>();

		int chosenIdx = 0;
		if ( modelChoices.TryGetValue( channel.Id, out var savedIdx ) && PlayerModels != null && PlayerModels.Count > 0 )
			chosenIdx = Math.Clamp( savedIdx, 0, PlayerModels.Count - 1 );

		Model initialModel = (PlayerModels != null && PlayerModels.Count > 0)
			? PlayerModels[chosenIdx]
			: SmashPlayer.TryLoadModel( "models/player/sbzombie/zombie_male.vmdl" );

		if ( initialModel != null && initialModel.IsValid() )
		{
			renderer.Model = initialModel;
			renderer.UseAnimGraph = true;
		}

		controller.Renderer = renderer;

		var player = playerObj.Components.Create<SmashPlayer>();
		player.Controller = controller;
		player.PlayerName = channel.DisplayName;
		player.SelectedModelIndex = chosenIdx;

		playerObj.NetworkSpawn( channel );

		var spot = FindSafeSpawn( "info_player_start" );
		player.SpawnAt( SmashTeam.Spectator, spot.Position + Vector3.Up * 96, spot.Rotation.Angles() );
	}

	private void BeginRound()
	{
		EnsureDefaultModels();
		BroadcastStopRoundMusic();

		var active = Players.OrderBy( p => p.Network.Owner?.Id ).ToArray();
		if ( active.Length == 0 ) return;

		if ( active.Length < 2 && !SoloPractice )
		{
			Phase = SmashPhase.Waiting;
			PhaseEnds = 5;
			Announcement = "Waiting for at least 2 players · or toggle Solo Practice on Neo-Smash";
			foreach ( var player in active )
				player.SpawnAt( SmashTeam.Spectator, player.WorldPosition, player.Controller.EyeAngles );
			return;
		}

		ResetArena();

		Round++;
		switchingArena = false;
		votes.Clear();

		var smashers = new List<SmashPlayer>();
		foreach ( var player in active )
		{
			if ( player.Network.Owner is not null && nextSmashers.Remove( player.Network.Owner.Id ) )
				smashers.Add( player );
		}

		var needed = Math.Clamp( (int)MathF.Ceiling( active.Length / 8f ), 1, Math.Max( 1, active.Length - 1 ) );
		if ( active.Length == 1 ) needed = 0;

		for ( var i = 0; i < active.Length && smashers.Count < needed; i++ )
		{
			var candidate = active[(smasherIndex + i) % active.Length];
			if ( !smashers.Contains( candidate ) ) smashers.Add( candidate );
		}

		smasherIndex = (smasherIndex + Math.Max( 1, needed )) % active.Length;

		var ants = active.Where( p => !smashers.Contains( p ) ).ToArray();
		Place( ants, SmashTeam.Ant, "info_player_start", "info_player_rebel" );
		Place( smashers, SmashTeam.Smasher, "info_player_combine", "info_player_deathmatch" );

		Phase = SmashPhase.Freeze;
		PhaseEnds = Math.Max( 1, FreezeSeconds );
		Announcement = smashers.Count > 0 ? $"Round {Round} · Smasher: {string.Join( ", ", smashers.Select( s => s.PlayerName ) )}" : $"Round {Round} · Practice";
		BroadcastRoundMusic( RoundMusic.IsValid() ? RoundMusic.ResourceName : "neosmash/sounds/music.sound" );
	}

	private void PlaceByMarkerName( IEnumerable<SmashPlayer> group, SmashTeam team, string markerName )
	{
		var markers = Scene.GetAllObjects( true )
			.Where( o => o.Name.Equals( markerName, StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( o => o.WorldPosition.x )
			.ToArray();

		int index = 0;
		foreach ( var player in group )
		{
			if ( markers.Length > 0 )
			{
				var point = markers[index % markers.Length];
				var offset = index >= markers.Length ? new Vector3( (index / markers.Length) * 32, 0, 0 ) : Vector3.Zero;
				player.SpawnAt( team, point.WorldPosition + offset, point.WorldRotation.Angles() );
			}
			else
			{
				Place( new[] { player }, team, "info_player_start", "info_player_rebel" );
			}
			index++;
		}
	}

	private void Place( IEnumerable<SmashPlayer> group, SmashTeam team, params string[] tags )
	{
		var all = Scene.GetAllObjects( true ).ToArray();
		var spots = all.Where( o => tags.Any( o.Tags.Has ) ).ToArray();
		if ( spots.Length == 0 )
			spots = all.Where( o => o.Tags.Has( "info_player_start" ) || o.Name.Contains( "info_player", StringComparison.OrdinalIgnoreCase ) ).ToArray();

		if ( spots.Length == 0 )
			spots = all.Where( o => o.Tags.Has( "smash_platform" ) || o.Name.Contains( "physbox", StringComparison.OrdinalIgnoreCase ) ).ToArray();

		foreach ( var player in group )
		{
			GameObject chosenObj = null;
			if ( spots.Length > 0 )
			{
				var available = spots.Where( s => s.WorldPosition.Distance( player.WorldPosition ) > 120f ).ToArray();
				var pool = available.Length > 0 ? available : spots;
				chosenObj = pool[Random.Shared.Next( pool.Length )];
			}

			var spot = chosenObj.IsValid() ? chosenObj.WorldTransform : FindSafeSpawn( tags );
			var surface = Scene.Trace.Ray( spot.Position + Vector3.Up * 250f, spot.Position - Vector3.Up * 150f )
				.WithoutTags( "player", "trigger" )
				.Run();

			var spawnPos = surface.Hit ? surface.HitPosition + Vector3.Up * 12f : spot.Position + Vector3.Up * 48f;
			player.SpawnAt( team, spawnPos, spot.Rotation.Angles() );
		}
	}

	private void ResetArena()
	{
		foreach ( var obj in projectiles.Where( o => o.IsValid() ) ) obj.Destroy();
		projectiles.Clear();

		foreach ( var obj in pickups.Where( o => o.IsValid() ) ) obj.Destroy();
		pickups.Clear();

		foreach ( var obj in ragdolls.Where( o => o.IsValid() ) ) obj.Destroy();
		ragdolls.Clear();

		foreach ( var (obj, home) in platformHomes )
		{
			if ( !obj.IsValid() ) continue;
			var body = obj.Components.Get<Rigidbody>();
			if ( !body.IsValid() ) continue;
			body.MotionEnabled = false;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			obj.WorldTransform = home;
		}
	}

	private void SpawnPickups()
	{
		foreach ( var obj in pickups.Where( o => o.IsValid() ) ) obj.Destroy();
		pickups.Clear();

		foreach ( var point in Scene.GetAllObjects( true ).Where( o => o.Tags.Has( "smash_rocket" ) || o.Tags.Has( "smash_ammo" ) ) )
		{
			var launcher = point.Tags.Has( "smash_rocket" );
			var item = new GameObject( true, launcher ? "Rocket launcher pickup" : "Rocket ammo pickup" );
			item.WorldPosition = point.WorldPosition + Vector3.Up * 18;
			item.WorldRotation = point.WorldRotation;

			var render = item.Components.Create<ModelRenderer>();
			var model = launcher ? LauncherModel : RocketModel;
			render.Model = model ?? Model.Load( "models/dev/box.vmdl" );

			if ( model is null && launcher )
			{
				render.Tint = Color.Green;
				item.WorldScale = new Vector3( 0.85f, 0.2f, 0.24f );
			}
			else if ( model is null )
			{
				render.Tint = Color.Yellow;
				item.WorldScale = new Vector3( 0.52f, 0.14f, 0.14f );
			}

			var pickup = item.Components.Create<SmashPickup>();
			pickup.IsLauncher = launcher;

			item.NetworkSpawn();
			pickups.Add( item );
		}
	}

	private void EndRound( SmashTeam winners, string reason )
	{
		if ( winners == SmashTeam.Ant ) AntWins++;
		else SmasherWins++;

		BroadcastStopRoundMusic();
		Play2DSound( RoundEndSound, "neosmash/sounds/round_end.sound" );

		if ( Round >= RoundsPerMap )
		{
			Phase = SmashPhase.Vote;
			PhaseEnds = 15;
			StayVotes = 0;
			SwitchVotes = 0;
			VoteTarget = Math.Max( 1, Players.Count() / 2 + 1 );
			Announcement = $"{reason} · Vote for next arena";
			return;
		}

		Phase = SmashPhase.Break;
		PhaseEnds = Math.Max( 3, BreakSeconds );
		Announcement = $"{reason} · Next round soon";
	}
}
