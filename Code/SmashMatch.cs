using System;
using System.Threading.Tasks;
using Sandbox.Network;

namespace NeoSmash;

public enum SmashTeam { Spectator, Ant, Smasher }
public enum SmashPhase { Waiting, Freeze, First, Second, Break, Vote, Warmup, MapSelection }

public sealed class SmashMatch : Component, Component.INetworkListener, ISceneLoadingEvents
{
	[Property, Group( "Arenas" )] public List<SceneFile> ArenaChoices { get; set; } = new();
	[Property, Group( "Arenas" )] public int VoteSeconds { get; set; } = 15;

	[Property, Group( "Prefabs" )] public GameObject PlayerPrefab { get; set; }
	[Property, Group( "Prefabs" )] public GameObject PropProjectilePrefab { get; set; }
	[Property, Group( "Prefabs" )] public GameObject LauncherPickupPrefab { get; set; }
	[Property, Group( "Prefabs" )] public GameObject AmmoPickupPrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public GameObject LauncherPrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public Model SmasherModel { get; set; }
	[Property, Group( "Models & Prefabs" )] public GameObject RocketProjectilePrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public GameObject RocketExplosionPrefab { get; set; }
	[Property, Group( "Models & Prefabs" )] public List<Model> PlayerModels { get; set; } = new();

	[Property, Group( "Sounds & Music" )] public SoundEvent RoundMusic { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RoundPrepareSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RoundStartSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent PhaseTwoSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RoundEndSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent VendingFireSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RocketFireSound { get; set; }
	[Property, Group( "Sounds & Music" )] public SoundEvent RocketExplodeSound { get; set; }

	[Property, Group( "Match Rules" )] public int FirstPhaseSeconds { get; set; } = 40;
	[Property, Group( "Match Rules" )] public int SecondPhaseSeconds { get; set; } = 60;
	[Property, Group( "Match Rules" )] public int WarmupSeconds { get; set; } = 10;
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
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, int> ArenaVoteCounts { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public bool IsPracticeRound { get; private set; }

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
	private readonly Dictionary<Guid, int> votes = new();
	private readonly Dictionary<Guid, int> modelChoices = new();
	private readonly HashSet<Guid> nextSmashers = new();
	private readonly HashSet<Guid> playersChangingArena = new();
	private readonly Dictionary<SmashPlayer, SmashTeam> livingPlayers = new();
	private int smasherIndex;
	private int roundsOnArena;
	private bool roundMusicStarted;
	private bool creatingLobby;
	private bool switchingArena;
	private TimeUntil retryAt;
	private TimeUntil arenaJoinDeadline;
	private SmashArena Arena;
	private SoundHandle activeMusic;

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
		seconds = Math.Max( 5, seconds );
		match.FirstPhaseSeconds = Math.Max( 1, seconds * 2 / 5 );
		match.SecondPhaseSeconds = Math.Max( 1, seconds - match.FirstPhaseSeconds );
	}

	[ConCmd( "smash_phasetimes", Help = "Set the duration of Phase 1 and Phase 2 in seconds." )]
	public static void CmdSetPhaseDurations( int first, int second )
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match is null ) return;
		match.FirstPhaseSeconds = Math.Max( 1, first );
		match.SecondPhaseSeconds = Math.Max( 1, second );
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

	private int MinimumPlayers => Game.IsEditor && SoloPractice ? 1 : 2;

	protected override void OnAwake()
	{
		GameObject.Flags |= GameObjectFlags.DontDestroyOnLoad;
	}

	Task ISceneLoadingEvents.OnLoad( Scene scene, SceneLoadOptions options )
	{
		// The persistent bootstrap already provides the project's system scene.
		if ( Game.IsPlaying ) scene.WantsSystemScene = false;
		return Task.CompletedTask;
	}

	protected override void OnDestroy()
	{
		StopActiveMusic();
	}

	public void OnActive( Connection channel )
	{
		if ( !Networking.IsHost || switchingArena || !Arena.IsValid() ) return;
		EnsureNetworkObjects();
		SpawnPlayer( channel );
	}

	public void OnDisconnected( Connection channel )
	{
		if ( !Networking.IsHost ) return;

		foreach ( var player in Players.Where( p => p.Network.Owner == channel ).ToArray() )
		{
			livingPlayers.Remove( player );
			player.GameObject.Destroy();
		}

		if ( votes.Remove( channel.Id ) ) UpdateArenaVoteCounts();
		playersChangingArena.Remove( channel.Id );
		nextSmashers.Remove( channel.Id );
		modelChoices.Remove( channel.Id );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || switchingArena || !retryAt ) return;

		if ( !Arena.IsValid() )
		{
			Arena = Scene.GetAllComponents<SmashArena>().FirstOrDefault();
			if ( !Arena.IsValid() )
			{
				Phase = SmashPhase.MapSelection;
				return;
			}
			roundsOnArena = 0;
			Phase = SmashPhase.Waiting;
			Announcement = "Waiting for at least 2 players";
		}

		if ( !Networking.IsActive )
		{
			if ( !creatingLobby )
			{
				creatingLobby = true;
				Networking.CreateLobby( new LobbyConfig { Name = "Neo-Smash", MaxPlayers = 16 } );
			}
			return;
		}

		EnsureNetworkObjects();
		if ( Phase is SmashPhase.Waiting or SmashPhase.Warmup || IsPracticeRound )
		{
			foreach ( var channel in Connection.All.Where( c => c.IsActive ) ) SpawnPlayer( channel );
			if ( Connection.Local is not null ) SpawnPlayer( Connection.Local );
		}

		var active = Players.Where( p => p.Network.Owner is { } owner && (owner.IsActive || owner == Connection.Local) ).ToArray();
		foreach ( var player in livingPlayers.Keys.Where( p => !active.Contains( p ) ).ToArray() )
			livingPlayers.Remove( player );

		if ( playersChangingArena.Count != 0 )
		{
			playersChangingArena.ExceptWith( active.Select( p => p.Network.Owner.Id ) );
			if ( playersChangingArena.Count != 0 && !arenaJoinDeadline )
			{
				Announcement = "Waiting for players to load the arena";
				return;
			}
			playersChangingArena.Clear();
		}

		if ( Phase != SmashPhase.Vote && (active.Length < MinimumPlayers || active.Length < 2 && !IsPracticeRound && Phase == SmashPhase.Freeze) )
		{
			if ( IsLive && CheckRoundState() ) return;
			if ( Phase == SmashPhase.Waiting || Phase == SmashPhase.Break && !PhaseEnds ) return;
			WaitForPlayers( active );
			return;
		}

		if ( Phase == SmashPhase.Waiting || Phase != SmashPhase.Vote && IsPracticeRound && active.Length >= 2 )
		{
			WaitForPlayers( active );
			Phase = SmashPhase.Warmup;
			PhaseEnds = Math.Max( 0, WarmupSeconds );
			Announcement = "Warmup";
			return;
		}

		if ( Phase == SmashPhase.Warmup && PhaseEnds )
		{
			BeginRound( active );
			return;
		}

		if ( Phase == SmashPhase.Freeze && !IsPracticeRound && !BothTeamsAlive )
		{
			BeginRound( active );
			return;
		}

		if ( IsLive && CheckRoundState() ) return;

		if ( Phase == SmashPhase.First && !roundMusicStarted && PhaseEnds <= 3f )
		{
			roundMusicStarted = true;
			BroadcastRoundMusic( RoundMusic.IsValid() ? RoundMusic.ResourceName : "neosmash/sounds/phase2.music.sound" );
		}

		if ( Phase == SmashPhase.Freeze && PhaseEnds )
		{
			Phase = SmashPhase.First;
			PhaseEnds = Math.Max( 1, FirstPhaseSeconds );
			Announcement = "Phase 1 · Keep moving and use Shift to dive";
			Play2DSound( RoundStartSound, "neosmash/sounds/play.sound" );
		}
		else if ( Phase == SmashPhase.First && PhaseEnds )
		{
			EnterArenaPhase();
		}
		else if ( Phase == SmashPhase.Second && PhaseEnds )
		{
			EndRound( SmashTeam.Smasher, IsPracticeRound ? "Practice ended" : "Smashers survived the timer" );
		}
		else if ( Phase == SmashPhase.Break && PhaseEnds )
		{
			BeginRound( active );
		}
		else if ( Phase == SmashPhase.Vote && PhaseEnds )
		{
			var winner = ArenaVoteCounts.Where( vote => vote.Value > 0 && GetArenaChoice( vote.Key ).IsValid() )
				.OrderByDescending( vote => vote.Value )
				.ThenByDescending( vote => IsCurrentArena( vote.Key ) )
				.ThenBy( vote => vote.Key )
				.Select( vote => GetArenaChoice( vote.Key ) )
				.FirstOrDefault();
			if ( winner.IsValid() && winner.ResourcePath != Scene.Source?.ResourcePath )
				_ = LoadArena( winner );
			else
			{
				roundsOnArena = 0;
				if ( active.Length >= MinimumPlayers ) BeginRound( active );
				else WaitForPlayers( active );
			}
		}
	}

	private void EnsureNetworkObjects()
	{
		if ( !Network.Active ) GameObject.NetworkSpawn( true, null );
		Arena.InitializeHost();
	}

	private void WaitForPlayers( IEnumerable<SmashPlayer> players )
	{
		ResetArena();
		BroadcastStopRoundMusic();
		livingPlayers.Clear();
		IsPracticeRound = false;
		Phase = SmashPhase.Waiting;
		PhaseEnds = 0;
		Announcement = "Waiting for at least 2 players";
		var reserved = new List<Vector3>();
		foreach ( var player in players )
		{
			var spot = Arena.FindSpawn( SmashSpawnKind.SpectatorStart, reserved, 16, 72 ) ?? player.WorldTransform;
			reserved.Add( spot.Position );
			player.SpawnAt( SmashTeam.Spectator, spot.Position, spot.Rotation.Angles() );
		}
	}

	private async Task LoadArena( SceneFile target )
	{
		switchingArena = true;
		playersChangingArena.Clear();
		playersChangingArena.UnionWith( Connection.All.Where( c => c.IsActive && c != Connection.Local ).Select( c => c.Id ) );
		ResetArena();
		BroadcastStopRoundMusic();
		livingPlayers.Clear();
		IsPracticeRound = false;
		Phase = SmashPhase.Waiting;
		PhaseEnds = 0;
		Announcement = "Loading arena";
		foreach ( var player in Players.ToArray() )
			player.SpawnAt( SmashTeam.Spectator, player.WorldPosition, player.Aim );

		try
		{
			if ( target.IsValid() && await Game.ChangeSceneAsync( target, default ) )
			{
				arenaJoinDeadline = 30;
				return;
			}
			Log.Warning( $"Could not load Neo-Smash arena: {target?.ResourcePath}" );
		}
		catch ( Exception error )
		{
			Log.Warning( $"Could not load Neo-Smash arena {target?.ResourcePath}: {error.Message}" );
		}
		finally
		{
			switchingArena = false;
		}
		playersChangingArena.Clear();
		Announcement = "Could not load arena";
		retryAt = 2;
	}

	private void EnterArenaPhase()
	{
		var placements = new Dictionary<SmashPlayer, Transform>();
		if ( !PlanSpawns( livingPlayers.Where( p => p.Value == SmashTeam.Ant ).Select( p => p.Key ), SmashSpawnKind.AntArena, placements )
			|| !PlanSpawns( livingPlayers.Where( p => p.Value == SmashTeam.Smasher ).Select( p => p.Key ), SmashSpawnKind.SmasherArena, placements ) )
		{
			Announcement = "Waiting for clear arena spawn points";
			PhaseEnds = 2;
			return;
		}

		DestroyRoundObjects( projectiles );
		PlanSpawns( Players.Where( p => p.Team == SmashTeam.Spectator ), SmashSpawnKind.SpectatorArena, placements );
		foreach ( var (player, spot) in placements ) player.Relocate( spot );

		Phase = SmashPhase.Second;
		PhaseEnds = Math.Max( 1, SecondPhaseSeconds );
		Announcement = "Phase 2 · Rockets are live";
		SpawnPickups();
		Play2DSound( PhaseTwoSound, null );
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

	internal void Fire( SmashPlayer player, Angles aim )
	{
		var rocket = player.Team == SmashTeam.Ant && IsSecondPhase && player.HasLauncher && player.RocketAmmo > 0;
		if ( !Networking.IsHost || !IsLive || player.IsDiving || !player.ShotReady || player.Team != SmashTeam.Smasher && !rocket ) return;

		var prefab = rocket ? RocketProjectilePrefab : PropProjectilePrefab;
		if ( !prefab.IsValid() ) return;
		var gfx = LauncherPrefab?.Components.Get<SmashLauncherRig>( FindMode.EverythingInSelf );
		if ( !gfx.IsValid() || !gfx.Muzzle.IsValid() ) return;
		var propSettings = prefab.Components.Get<SmashPropProjectile>( FindMode.EverythingInSelf );
		var eye = player.Controller.EyePosition;
		var muzzle = eye + aim.ToRotation() * (gfx.ViewOffset + gfx.MuzzleOffset);
		var direction = aim.Forward;
		if ( rocket )
		{
			var onReticle = SmashLauncherRig.AimTarget( player, eye, direction );
			direction = (onReticle - muzzle).Normal;
			if ( direction.Dot( aim.Forward ) <= 0 ) return;
		}
		else if ( propSettings.IsValid() && IsSecondPhase )
		{
			direction = new Angles( Math.Max( aim.pitch, propSettings.ArenaMinimumPitch ), aim.yaw, 0 ).Forward;
		}

		var targetStart = rocket ? muzzle : muzzle + direction * (propSettings?.MuzzleClearance ?? 16);
		var start = Scene.Trace.Ray( eye, targetStart )
			.WithoutTags( "trigger", "player", "playerclip", "smash_projectile", "smash_prop_guide", "smash_prop_wall" )
			.IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( start.Hit || start.StartedSolid ) return;

		var obj = prefab.Clone( new CloneConfig { Transform = new Transform( targetStart, Rotation.LookAt( direction ) ), StartEnabled = false } );
		obj.Tags.Add( "smash_projectile" );
		if ( !rocket ) obj.Tags.Add( "smash_prop" );
		var prop = obj.Components.Get<SmashPropProjectile>( FindMode.EverythingInSelf );
		var missile = obj.Components.Get<SmashProjectile>( FindMode.EverythingInSelf );
		if ( !obj.Components.Get<Rigidbody>( FindMode.EverythingInSelf ).IsValid() || rocket && !missile.IsValid() || !rocket && !prop.IsValid() )
		{
			Log.Warning( $"Invalid projectile prefab: {prefab.Name}" );
			obj.Destroy();
			return;
		}

		if ( rocket )
		{
			missile.Owner = player;
			missile.LaunchDirection = direction;
		}
		else
		{
			prop.Owner = player;
			obj.WorldRotation *= Rotation.FromRoll( prop.RollOnLaunch );
		}

		if ( !obj.NetworkSpawn( true, null ) )
		{
			obj.Destroy();
			return;
		}

		projectiles.Add( obj );
		player.NextShot = rocket ? missile.Cooldown : prop.Cooldown;
		if ( rocket )
		{
			player.RocketAmmo--;
			missile.Launch();
			player.PlayLauncherFireAnimation();
			Play3DSound( RocketFireSound, "neosmash/sounds/fire.sound", muzzle );
		}
		else
		{
			prop.Launch( direction, IsSecondPhase );
			player.PlayLauncherFireAnimation();
			Play3DSound( VendingFireSound, "neosmash/sounds/fire.sound", muzzle );
		}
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

	[Rpc.Broadcast( NetFlags.HostOnly )]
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

	[Rpc.Broadcast( NetFlags.HostOnly )]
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

	private void StopActiveMusic()
	{
		if ( activeMusic is not null )
		{
			try { activeMusic.Stop( 0.0f ); } catch { }
			activeMusic = null;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastStopRoundMusic()
	{
		StopActiveMusic();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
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

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void PlayWeaponSound( string path, Vector3 position )
	{
		PlaySoundSafe( path, position, false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void PlayWeaponSoundEvent( string soundName, Vector3 position )
	{
		PlaySoundSafe( soundName, position, false );
	}

	private SceneFile GetArenaChoice( int index ) => index >= 0 && index < ArenaChoices.Count ? ArenaChoices[index] : null;

	public bool IsCurrentArena( int index ) => GetArenaChoice( index )?.ResourcePath == Scene.Source?.ResourcePath;

	public string ArenaName( int index )
	{
		var name = System.IO.Path.GetFileNameWithoutExtension( GetArenaChoice( index )?.ResourcePath );
		if ( string.IsNullOrWhiteSpace( name ) ) return string.Empty;
		name = name.Replace( "nsmash_", "" ).Replace( '_', ' ' );
		return char.ToUpperInvariant( name[0] ) + name[1..];
	}

	public void SelectArena( int index )
	{
		if ( Phase == SmashPhase.MapSelection )
		{
			if ( Networking.IsHost && !switchingArena && GetArenaChoice( index ).IsValid() )
				_ = LoadArena( GetArenaChoice( index ) );
			return;
		}

		if ( Phase != SmashPhase.Vote ) return;
		if ( Networking.IsHost && Connection.Local is not null ) RegisterVote( Connection.Local.Id, index );
		else RpcVoteForArena( index );
	}

	[Rpc.Host]
	private void RpcVoteForArena( int index )
	{
		if ( Rpc.Caller is { } caller ) RegisterVote( caller.Id, index );
	}

	internal void RegisterVote( Guid voter, int index )
	{
		if ( Phase != SmashPhase.Vote || !GetArenaChoice( index ).IsValid() || !Players.Any( p => p.Network.Owner?.Id == voter ) ) return;
		votes[voter] = index;
		UpdateArenaVoteCounts();
	}

	private void UpdateArenaVoteCounts()
	{
		ArenaVoteCounts.Clear();
		foreach ( var choice in votes.Values.GroupBy( index => index ) ) ArenaVoteCounts[choice.Key] = choice.Count();
	}

	public void OpenArenaVote()
	{
		if ( Networking.IsHost && Phase == SmashPhase.Break ) BeginArenaVote();
	}

	private void BeginArenaVote()
	{
		votes.Clear();
		ArenaVoteCounts.Clear();
		Phase = SmashPhase.Vote;
		PhaseEnds = Math.Max( 5, VoteSeconds );
		Announcement = "Choose the next arena";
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
		if ( !Networking.IsHost || !IsLive || !player.IsValid() || !livingPlayers.Remove( player, out var team ) ) return;

		var deathPosition = player.DeathPosition;
		var deathAngles = player.Aim;
		var ragdoll = player.CreateDeathRagdoll( lifetime: 10f );
		if ( ragdoll.IsValid() )
			ragdolls.Add( ragdoll );

		player.SpawnAt( SmashTeam.Spectator, deathPosition + Vector3.Up * 64f, deathAngles );
		player.DeathBody = ragdoll;
		Announcement = $"{player.PlayerName} {reason}";

		if ( team == SmashTeam.Smasher && player.Network.Owner is not null ) nextSmashers.Add( player.Network.Owner.Id );
		if ( team == SmashTeam.Ant && !IsPracticeRound )
		{
			var remainingAnts = livingPlayers.Where( entry => entry.Value == SmashTeam.Ant ).Select( entry => entry.Key ).ToArray();
			if ( remainingAnts.Length == 1 )
			{
				Announcement = $"{remainingAnts[0].PlayerName} is the last Ant standing";
				Play2DSound( null, "neosmash/sounds/nya.sound" );
			}
		}
		CheckRoundState();
	}

	private bool BothTeamsAlive => livingPlayers.ContainsValue( SmashTeam.Ant ) && livingPlayers.ContainsValue( SmashTeam.Smasher );

	private bool CheckRoundState()
	{
		if ( !IsLive || BothTeamsAlive ) return false;
		if ( IsPracticeRound )
		{
			if ( livingPlayers.Count != 0 ) return false;
			EndRound( SmashTeam.Smasher, "Practice ended" );
		}
		else if ( livingPlayers.ContainsValue( SmashTeam.Ant ) )
		{
			EndRound( SmashTeam.Ant, "All Smashers eliminated" );
		}
		else
		{
			EndRound( SmashTeam.Smasher, "All Ants eliminated" );
		}
		return true;
	}

	private void SpawnPlayer( Connection channel )
	{
		if ( channel is null || Players.Any( p => p.Network.Owner == channel ) || !PlayerPrefab.IsValid() || !Arena.IsValid() ) return;
		var kind = IsSecondPhase ? SmashSpawnKind.SpectatorArena : SmashSpawnKind.SpectatorStart;
		var spot = Arena.FindSpawn( kind, Players.Select( p => p.WorldPosition ).ToArray(), 16, 72 );
		if ( spot is null )
		{
			Log.Warning( $"No spectator spawn available in {Scene.Name} ({kind})" );
			return;
		}

		var playerObj = PlayerPrefab.Clone( new CloneConfig { Name = channel.DisplayName, Transform = spot.Value, StartEnabled = false } );
		var player = playerObj.Components.Get<SmashPlayer>( FindMode.EverythingInSelf );
		if ( !player.IsValid() || !player.Controller.IsValid() )
		{
			Log.Warning( "The player prefab needs SmashPlayer linked to a PlayerController." );
			playerObj.Destroy();
			return;
		}

		player.PlayerName = channel.DisplayName;
		player.SelectedModelIndex = Math.Clamp( modelChoices.GetValueOrDefault( channel.Id ), 0, Math.Max( 0, (PlayerModels?.Count ?? 0) - 1 ) );
		player.PrepareSpawn( SmashTeam.Spectator, spot.Value );
		if ( !playerObj.NetworkSpawn( new NetworkSpawnOptions
		{
			Owner = channel,
			StartEnabled = true,
			OrphanedMode = NetworkOrphaned.Destroy
		} ) ) playerObj.Destroy();
	}

	private void BeginRound( IEnumerable<SmashPlayer> players )
	{
		var active = players.OrderBy( p => p.Network.Owner.Id ).ToArray();
		var needed = active.Length > 1 ? Math.Min( (active.Length + 7) / 8, active.Length - 1 ) : 0;
		var smashers = active.Where( p => nextSmashers.Contains( p.Network.Owner.Id ) ).Take( needed ).ToList();
		for ( var i = 0; i < active.Length && smashers.Count < needed; i++ )
		{
			var candidate = active[(smasherIndex + i) % active.Length];
			if ( !smashers.Contains( candidate ) ) smashers.Add( candidate );
		}

		var ants = active.Where( p => !smashers.Contains( p ) ).ToArray();
		ResetArena();
		var placements = new Dictionary<SmashPlayer, Transform>();
		if ( !PlanSpawns( ants, SmashSpawnKind.AntStart, placements ) || !PlanSpawns( smashers, SmashSpawnKind.SmasherStart, placements ) )
		{
			WaitForPlayers( active );
			Announcement = "Waiting for clear round spawn points";
			retryAt = 2;
			return;
		}

		BroadcastStopRoundMusic();
		IsPracticeRound = needed == 0;
		roundMusicStarted = false;
		if ( !IsPracticeRound ) Round++;
		votes.Clear();
		ArenaVoteCounts.Clear();
		livingPlayers.Clear();
		foreach ( var player in smashers ) nextSmashers.Remove( player.Network.Owner.Id );
		smasherIndex = (smasherIndex + needed) % active.Length;
		Phase = SmashPhase.Freeze;
		foreach ( var (player, spot) in placements )
		{
			var team = smashers.Contains( player ) ? SmashTeam.Smasher : SmashTeam.Ant;
			livingPlayers.Add( player, team );
			player.SpawnAt( team, spot.Position, spot.Rotation.Angles() );
		}
		PhaseEnds = Math.Max( 1, FreezeSeconds );
		Announcement = IsPracticeRound ? "Practice" : $"Round {Round} · Smasher: {string.Join( ", ", smashers.Select( s => s.PlayerName ) )}";
		Play2DSound( RoundPrepareSound, "neosmash/sounds/prepare_to_fight.sound" );
	}

	private bool PlanSpawns( IEnumerable<SmashPlayer> group, SmashSpawnKind kind, Dictionary<SmashPlayer, Transform> placements )
	{
		var reserved = placements.Values.Select( spot => spot.Position ).ToList();
		foreach ( var player in group )
		{
			var spot = Arena.FindSpawn( kind, reserved, player.Controller.BodyRadius, player.Controller.BodyHeight );
			if ( spot is null )
			{
				Log.Warning( $"No safe spawn in {Scene.Name} ({kind}) for {player.PlayerName}" );
				return false;
			}

			reserved.Add( spot.Value.Position );
			placements.Add( player, spot.Value );
		}
		return true;
	}

	private static void DestroyRoundObjects( List<GameObject> objects )
	{
		foreach ( var obj in objects.Where( o => o.IsValid() ) ) obj.Destroy();
		objects.Clear();
	}

	private void ResetArena()
	{
		DestroyRoundObjects( projectiles );
		DestroyRoundObjects( pickups );
		DestroyRoundObjects( ragdolls );

		if ( Arena.IsValid() ) Arena.ResetPlatforms();
	}

	private void SpawnPickups()
	{
		DestroyRoundObjects( pickups );
		if ( !Arena.IsValid() ) return;
		SpawnPickupGroup( SmashSpawnKind.Launcher, LauncherPickupPrefab );
		SpawnPickupGroup( SmashSpawnKind.Ammo, AmmoPickupPrefab );
	}

	private void SpawnPickupGroup( SmashSpawnKind kind, GameObject prefab )
	{
		if ( !prefab.IsValid() ) return;
		foreach ( var point in Arena.Points( kind ).ToArray() )
		{
			var item = prefab.Clone( point.WorldTransform );
			if ( item.NetworkSpawn( true, null ) ) pickups.Add( item );
			else item.Destroy();
		}
	}

	private void EndRound( SmashTeam winners, string reason )
	{
		if ( !IsPracticeRound )
		{
			roundsOnArena++;
			if ( winners == SmashTeam.Ant ) AntWins++;
			else SmasherWins++;
		}

		BroadcastStopRoundMusic();
		Play2DSound( RoundEndSound, "neosmash/sounds/victory.sound" );

		if ( !IsPracticeRound && roundsOnArena >= RoundsPerMap )
		{
			BeginArenaVote();
			return;
		}

		Phase = SmashPhase.Break;
		PhaseEnds = Math.Max( 3, BreakSeconds );
		Announcement = $"{reason} · Next round soon";
	}
}
