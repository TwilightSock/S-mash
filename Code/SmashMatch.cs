using System;
using System.Threading.Tasks;
using Sandbox.Network;

namespace NeoSmash;

public enum SmashTeam { Spectator, Ant, Smasher }
public enum SmashPhase { Waiting, Freeze, First, Second, Break, Vote }

public sealed class SmashMatch : Component, Component.INetworkListener
{
	[Property] public SceneFile OtherArena { get; set; }

	[Property, Group( "Prefabs" )] public GameObject PlayerPrefab { get; set; }
	[Property, Group( "Prefabs" )] public GameObject PropProjectilePrefab { get; set; }
	[Property, Group( "Prefabs" )] public GameObject LauncherPickupPrefab { get; set; }
	[Property, Group( "Prefabs" )] public GameObject AmmoPickupPrefab { get; set; }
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
	private bool hostInitialized;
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

	private SmashArena Arena => Components.Get<SmashArena>();
	private int MinimumPlayers => SoloPractice ? 1 : 2;

	protected override void OnStart()
	{
		foreach ( var obj in Scene.GetAllObjects( false ).Where( o => o.Tags.Has( "smash_platform" ) ) )
			platformHomes[obj] = obj.WorldTransform;

		if ( !Networking.IsHost ) return;
		if ( !Networking.IsActive )
		{
			Networking.CreateLobby( new LobbyConfig { Name = "Neo-Smash", MaxPlayers = 16 } );
			return;
		}

		InitializeHost();
		foreach ( var channel in Connection.All.Where( c => c.IsActive ) ) SpawnPlayer( channel );
		if ( Connection.Local is not null ) SpawnPlayer( Connection.Local );
	}

	private void InitializeHost()
	{
		if ( hostInitialized ) return;
		hostInitialized = true;
		if ( !Network.Active ) GameObject.NetworkSpawn();
		// Network the editable BSP meshes so clients rebuild their collision after scene travel.
		var mapMeshes = Scene.GetAllComponents<MeshComponent>()
			.Where( mesh => mesh.Tags.Has( "world" ) || mesh.Tags.Has( "smash_hazard" ) || mesh.Tags.Has( "smash_push" ) )
			.Select( mesh => mesh.GameObject );
		foreach ( var obj in platformHomes.Keys.Concat( mapMeshes ).Distinct().ToArray() )
		{
			if ( obj.IsValid() && !obj.Network.Active ) obj.NetworkSpawn( true, null );
		}
	}

	protected override void OnDestroy()
	{
		StopActiveMusic();
	}

	public void OnActive( Connection channel )
	{
		if ( !Networking.IsHost ) return;
		InitializeHost();
		SpawnPlayer( channel );
	}

	public void OnDisconnected( Connection channel )
	{
		if ( !Networking.IsHost ) return;

		foreach ( var player in Players.Where( p => p.Network.Owner == channel ).ToArray() )
			player.GameObject.Destroy();

		votes.Remove( channel.Id );
		nextSmashers.Remove( channel.Id );
		modelChoices.Remove( channel.Id );
		StayVotes = votes.Values.Count( vote => !vote );
		SwitchVotes = votes.Values.Count( vote => vote );
		if ( IsLive && Players.Count() >= MinimumPlayers ) CheckRoundState();
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		if ( Players.Count() < MinimumPlayers )
		{
			if ( Phase == SmashPhase.Waiting ) return;
			ResetArena();
			BroadcastStopRoundMusic();
			Phase = SmashPhase.Waiting;
			Announcement = "Waiting for players";
			PlaceTeam( Players.ToArray(), SmashTeam.Spectator, SmashSpawnKind.SpectatorStart, reset: true );
			return;
		}

		if ( Phase == SmashPhase.Waiting )
		{
			BeginRound();
			return;
		}

		if ( Phase == SmashPhase.Freeze && PhaseEnds )
		{
			Phase = SmashPhase.First;
			PhaseEnds = Math.Max( 1, RoundSeconds * 2 / 5 );
			Announcement = "Phase 1 · Keep moving and use Shift to dive";
			Play2DSound( RoundStartSound, "neosmash/sounds/play.sound" );
		}
		else if ( Phase == SmashPhase.First && PhaseEnds )
		{
			EnterArenaPhase();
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

	private void EnterArenaPhase()
	{
		DestroyRoundObjects( projectiles );
		var players = Players.ToArray();
		var reserved = new List<Vector3>();

		PlaceTeam( players.Where( p => p.Team == SmashTeam.Ant ), SmashTeam.Ant, SmashSpawnKind.AntArena, reset: false, reserved );
		PlaceTeam( players.Where( p => p.Team == SmashTeam.Smasher ), SmashTeam.Smasher, SmashSpawnKind.SmasherArena, reset: false, reserved );
		PlaceTeam( players.Where( p => p.Team == SmashTeam.Spectator ), SmashTeam.Spectator, SmashSpawnKind.SpectatorArena, reset: false, reserved );

		Phase = SmashPhase.Second;
		PhaseEnds = Math.Max( 1, RoundSeconds - RoundSeconds * 2 / 5 );
		Announcement = "Phase 2 · Rockets are live";
		SpawnPickups();
		BroadcastRoundMusic( RoundMusic.IsValid() ? RoundMusic.ResourceName : "neosmash/sounds/phase2.music.sound" );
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
		var offset = rocket
			? prefab.Components.Get<SmashProjectile>( FindMode.EverythingInSelf )?.LaunchOffset ?? Vector3.Forward * 50
			: Vector3.Forward * (prefab.Components.Get<SmashPropProjectile>( FindMode.EverythingInSelf )?.LaunchDistance ?? 54);
		var direction = aim.Forward;
		var eye = player.Controller.EyePosition;
		var rotation = aim.ToRotation();
		var targetStart = eye + rotation * offset;
		var start = Scene.Trace.Ray( eye, targetStart )
			.WithoutTags( "trigger", "player", "smash_projectile" )
			.IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( start.Hit || start.StartedSolid ) return;

		var obj = prefab.Clone( new CloneConfig { Transform = new Transform( targetStart, rotation ), StartEnabled = false } );
		obj.Tags.Add( "smash_projectile" );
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
			missile.BarrelDirection = (targetStart - eye).Normal;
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
			Play3DSound( RocketFireSound, "neosmash/sounds/fire.sound", eye );
		}
		else
		{
			prop.Launch( direction );
			Play3DSound( VendingFireSound, "neosmash/sounds/fire.sound", eye );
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

	private static void StopActiveMusic()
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

		var deathPosition = player.DeathPosition;
		var deathAngles = player.Aim;
		var ragdoll = player.CreateDeathRagdoll( lifetime: 10f );
		if ( ragdoll.IsValid() )
			ragdolls.Add( ragdoll );

		player.SpawnAt( SmashTeam.Spectator, deathPosition + Vector3.Up * 64f, deathAngles );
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
		if ( !playerObj.NetworkSpawn( true, channel ) ) playerObj.Destroy();
	}

	private void BeginRound()
	{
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
		Phase = SmashPhase.Freeze;
		var reserved = new List<Vector3>();
		PlaceTeam( ants, SmashTeam.Ant, SmashSpawnKind.AntStart, reset: true, reserved );
		PlaceTeam( smashers, SmashTeam.Smasher, SmashSpawnKind.SmasherStart, reset: true, reserved );
		PhaseEnds = Math.Max( 1, FreezeSeconds );
		Announcement = smashers.Count > 0 ? $"Round {Round} · Smasher: {string.Join( ", ", smashers.Select( s => s.PlayerName ) )}" : $"Round {Round} · Practice";
	}

	private void PlaceTeam( IEnumerable<SmashPlayer> group, SmashTeam team, SmashSpawnKind kind, bool reset, List<Vector3> reserved = null )
	{
		if ( !Arena.IsValid() ) return;
		reserved ??= new();
		foreach ( var player in group )
		{
			var spot = Arena.FindSpawn( kind, reserved, player.Controller.BodyRadius, player.Controller.BodyHeight );
			if ( spot is null )
			{
				Log.Warning( $"No safe spawn in {Scene.Name} ({kind}) for {player.PlayerName}" );
				var spectatorKind = kind is SmashSpawnKind.AntArena or SmashSpawnKind.SmasherArena
					? SmashSpawnKind.SpectatorArena : SmashSpawnKind.SpectatorStart;
				var spectator = Arena.FindSpawn( spectatorKind, reserved, 16, 72 );
				player.SpawnAt( SmashTeam.Spectator, (spectator ?? player.WorldTransform).Position, (spectator ?? player.WorldTransform).Rotation.Angles() );
				continue;
			}

			reserved.Add( spot.Value.Position );
			if ( reset ) player.SpawnAt( team, spot.Value.Position, spot.Value.Rotation.Angles() );
			else player.Relocate( spot.Value );
		}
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

		foreach ( var (obj, home) in platformHomes )
		{
			if ( !obj.IsValid() ) continue;
			var body = obj.Components.Get<Rigidbody>();
			if ( !body.IsValid() ) continue;
			body.MotionEnabled = false;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			obj.WorldTransform = home;
			obj.Network.ClearInterpolation();
		}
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
		if ( winners == SmashTeam.Ant ) AntWins++;
		else SmasherWins++;

		BroadcastStopRoundMusic();
		Play2DSound( RoundEndSound, "neosmash/sounds/victory.sound" );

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
