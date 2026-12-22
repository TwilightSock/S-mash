using System;
using System.Threading.Tasks;
using Sandbox.Network;

namespace NeoSmash;

public enum Team { Spectator, Ant, Smasher }
public enum RoundPhase { Waiting, Freeze, First, Second, Break, Vote, Warmup, MapSelection }

public sealed class MatchDirector : Component, ISceneLoadingEvents
{
	[Property, Group( "Match Rules" ), Sync( SyncFlags.FromHost )] public int FirstPhaseSeconds { get; private set; } = 40;
	[Property, Group( "Match Rules" ), Sync( SyncFlags.FromHost )] public int SecondPhaseSeconds { get; private set; } = 60;
	[Property, Group( "Match Rules" )] public int WarmupSeconds { get; set; } = 10;
	[Property, Group( "Match Rules" )] public int FreezeSeconds { get; set; } = 3;
	[Property, Group( "Match Rules" )] public int BreakSeconds { get; set; } = 10;
	[Property, Group( "Match Rules" )] public bool SoloPractice { get; set; } = true;

	[Sync( SyncFlags.FromHost )] public RoundPhase Phase { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil PhaseEnds { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Round { get; private set; }
	[Sync( SyncFlags.FromHost )] public int AntWins { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SmasherWins { get; private set; }
	[Sync( SyncFlags.FromHost )] public string Announcement { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool IsPracticeRound { get; private set; }


	public IEnumerable<PlayerPawn> Players => Scene.GetAllComponents<PlayerPawn>();
	public PlayerPawn LocalPlayer => Players.FirstOrDefault( p => !p.IsProxy );
	public bool IsLive => Phase == RoundPhase.First || Phase == RoundPhase.Second;
	public bool IsSecondPhase => Phase == RoundPhase.Second;
	public int TimeLeft => Math.Max( 0, (int)MathF.Ceiling( PhaseEnds ) );

	private readonly List<KillFeedEntry> killFeed = new();
	internal IEnumerable<KillFeedEntry> RecentDeaths => killFeed.Where( entry => !entry.Expires );

	private readonly HashSet<Guid> nextSmashers = new();
	private readonly HashSet<Guid> playersChangingArena = new();
	private readonly Dictionary<PlayerPawn, Team> livingPlayers = new();
	private int smasherIndex;
	private int roundsOnArena;
	private bool roundMusicStarted;
	private bool switchingArena;
	private bool initialVoteRunning;
	private TimeUntil retryAt;
	private TimeUntil arenaJoinDeadline;
	internal Arena Arena { get; private set; }
	public MapVoting Maps => Components.Get<MapVoting>( FindMode.EverythingInSelf );
	private PlayerSpawner Spawner => Components.Get<PlayerSpawner>( FindMode.EverythingInSelf );
	private RoundAudio Audio => Components.Get<RoundAudio>( FindMode.EverythingInSelf );
	internal bool CanSpawnPlayers => !switchingArena && Arena.IsValid();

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

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || switchingArena || !retryAt ) return;

		if ( !Spawner.EnsureLobby() ) return;
		EnsureNetworkObjects();

		if ( !Arena.IsValid() )
		{
			Arena = Scene.GetAllComponents<Arena>().FirstOrDefault();
			if ( !Arena.IsValid() )
			{
				UpdateInitialVote();
				return;
			}
			Maps.SetCurrentArena( Scene.Source?.ResourcePath );
			roundsOnArena = 0;
			Phase = RoundPhase.Waiting;
			Announcement = "Waiting for at least 2 players";
		}

		if ( Phase is RoundPhase.Waiting or RoundPhase.Warmup || IsPracticeRound ) Spawner.SpawnActiveConnections();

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

		var notEnoughPlayers = active.Length < MinimumPlayers;
		var missingOpponentAtRoundStart = Phase == RoundPhase.Freeze && !IsPracticeRound && active.Length < 2;
		if ( Phase != RoundPhase.Vote && (notEnoughPlayers || missingOpponentAtRoundStart) )
		{
			if ( IsLive && CheckRoundState() ) return;

			var roundBreakInProgress = Phase == RoundPhase.Break && !PhaseEnds;
			if ( Phase == RoundPhase.Waiting || roundBreakInProgress ) return;

			WaitForPlayers( active );
			return;
		}

		var practiceHasOpponent = IsPracticeRound && active.Length >= 2 && Phase != RoundPhase.Vote;
		if ( Phase == RoundPhase.Waiting || practiceHasOpponent )
		{
			WaitForPlayers( active );
			Phase = RoundPhase.Warmup;
			PhaseEnds = Math.Max( 0, WarmupSeconds );
			Announcement = "Warmup";
			return;
		}

		if ( Phase == RoundPhase.Warmup && PhaseEnds )
		{
			BeginRound( active );
			return;
		}

		if ( Phase == RoundPhase.Freeze && !IsPracticeRound && !BothTeamsAlive )
		{
			BeginRound( active );
			return;
		}

		if ( IsLive && CheckRoundState() ) return;

		if ( Phase == RoundPhase.First && !roundMusicStarted && PhaseEnds <= 3f )
		{
			roundMusicStarted = true;
			Audio.StartMusic();
		}

		if ( !PhaseEnds ) return;

		switch ( Phase )
		{
			case RoundPhase.Freeze:
				Phase = RoundPhase.First;
				PhaseEnds = Math.Max( 1, FirstPhaseSeconds );
				Announcement = "Phase 1 · Keep moving and use Shift to dive";
				Audio.PlayCue( Audio.RoundStartSound );
				break;

			case RoundPhase.First:
				EnterArenaPhase();
				break;

			case RoundPhase.Second:
				EndRound( Team.Smasher, IsPracticeRound ? "Practice ended" : "Smashers survived the timer" );
				break;

			case RoundPhase.Break:
				BeginRound( active );
				break;

			case RoundPhase.Vote:
				var winner = Maps.GetWinningArena();
				if ( winner.IsValid() && winner.ResourcePath != Scene.Source?.ResourcePath )
				{
					_ = LoadArena( winner );
					break;
				}

				roundsOnArena = 0;
				if ( active.Length >= MinimumPlayers ) BeginRound( active );
				else WaitForPlayers( active );
				break;
		}
	}

	private void UpdateInitialVote()
	{
		Phase = RoundPhase.MapSelection;
		if ( !initialVoteRunning )
		{
			PhaseEnds = 0;
			var connectedPlayers = Connection.All.Count( connection => connection.IsActive );
			var waitingForPlayers = connectedPlayers < MinimumPlayers;
			Announcement = waitingForPlayers ? "Waiting for players before the first map vote" : "Vote to start solo practice";
			var waitingForSoloVote = connectedPlayers == 1 && !Maps.HasVotes;
			if ( waitingForPlayers || waitingForSoloVote ) return;

			initialVoteRunning = true;
			PhaseEnds = Math.Max( 5, Maps.VoteSeconds );
			Announcement = "Vote for the first arena";
			return;
		}

		if ( !PhaseEnds ) return;
		var winner = Maps.GetWinningArena() ?? Maps.GetDefaultArena();
		if ( winner.IsValid() ) _ = LoadArena( winner );
		else Announcement = "No arenas are configured";
	}

	internal void EnsureNetworkObjects()
	{
		if ( !Network.Active ) GameObject.NetworkSpawn( true, null );
	}

	private void WaitForPlayers( IEnumerable<PlayerPawn> players )
	{
		if ( Arena.IsValid() ) Arena.ResetRound();
		Audio.StopMusic();
		livingPlayers.Clear();
		IsPracticeRound = false;
		Phase = RoundPhase.Waiting;
		PhaseEnds = 0;
		Announcement = "Waiting for at least 2 players";
		var reserved = new List<Vector3>();
		foreach ( var player in players )
		{
			var spot = Arena.FindSpawn( SpawnRole.SpectatorStart, reserved, 16 ) ?? player.WorldTransform;
			reserved.Add( spot.Position );
			player.SpawnAt( Team.Spectator, spot.Position, spot.Rotation.Angles() );
		}
	}

	internal void RemovePlayer( PlayerPawn player ) => livingPlayers.Remove( player );

	internal void RemoveConnection( Guid id )
	{
		Maps.RemoveVoter( id );
		playersChangingArena.Remove( id );
		nextSmashers.Remove( id );
	}

	internal void SetPhaseDurations( int first, int second )
	{
		if ( !Networking.IsHost ) return;
		FirstPhaseSeconds = Math.Max( 1, first );
		SecondPhaseSeconds = Math.Max( 1, second );
	}

	internal void SetPhaseTime( float seconds )
	{
		if ( Networking.IsHost ) PhaseEnds = seconds;
	}

	internal void SkipToSecondPhase()
	{
		if ( Phase is not (RoundPhase.First or RoundPhase.Freeze) ) return;
		Phase = RoundPhase.First;
		PhaseEnds = 0.05f;
	}

	private async Task LoadArena( SceneFile target )
	{
		switchingArena = true;
		initialVoteRunning = false;
		playersChangingArena.Clear();
		playersChangingArena.UnionWith( Connection.All.Where( c => c.IsActive && c != Connection.Local ).Select( c => c.Id ) );
		if ( Arena.IsValid() ) Arena.ResetRound();
		Audio.StopMusic();
		livingPlayers.Clear();
		IsPracticeRound = false;
		Phase = RoundPhase.Waiting;
		PhaseEnds = 0;
		Announcement = "Loading arena";
		foreach ( var player in Players.ToArray() )
			player.SpawnAt( Team.Spectator, player.WorldPosition, player.Aim );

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
		var placements = new Dictionary<PlayerPawn, Transform>();
		if ( !PlanSpawns( livingPlayers.Where( p => p.Value == Team.Ant ).Select( p => p.Key ), SpawnRole.AntArena, placements )
			|| !PlanSpawns( livingPlayers.Where( p => p.Value == Team.Smasher ).Select( p => p.Key ), SpawnRole.SmasherArena, placements ) )
		{
			Announcement = "Waiting for clear arena spawn points";
			PhaseEnds = 2;
			return;
		}

		PlanSpawns( Players.Where( p => p.Team == Team.Spectator ), SpawnRole.SpectatorArena, placements );
		foreach ( var (player, spot) in placements ) player.Relocate( spot );

		Phase = RoundPhase.Second;
		PhaseEnds = Math.Max( 1, SecondPhaseSeconds );
		Announcement = "Phase 2 · Rockets are live";
		Arena.BeginSecondPhase();
		Audio.PlayCue( Audio.PhaseTwoSound );
	}

	public void OpenArenaVote()
	{
		if ( Networking.IsHost && Phase == RoundPhase.Break ) BeginArenaVote();
	}

	private void BeginArenaVote()
	{
		Maps.ClearVotes();
		Phase = RoundPhase.Vote;
		PhaseEnds = Math.Max( 5, Maps.VoteSeconds );
		Announcement = "Choose the next arena";
	}

	internal void Eliminate( PlayerPawn player, EliminationCause cause, PlayerPawn attacker = null )
	{
		if ( !Networking.IsHost || !IsLive || !player.IsValid() || !livingPlayers.Remove( player, out var team ) ) return;

		var deathPosition = player.Life.DeathPosition;
		var deathAngles = player.Aim;
		var ragdoll = player.Life.CreateDeathRagdoll( player.Life.CorpseLifetime );

		player.SpawnAt( Team.Spectator, deathPosition + Vector3.Up * 64f, deathAngles );
		player.Life.DeathBody = ragdoll;
		player.Deaths++;
		var hasKiller = attacker.IsValid() && attacker != player;
		if ( hasKiller ) attacker.Kills++;

		ShowDeath( hasKiller ? attacker.PlayerName : null, player.PlayerName, team, cause );

		if ( team == Team.Smasher && player.Network.Owner is not null ) nextSmashers.Add( player.Network.Owner.Id );
		if ( team == Team.Ant && !IsPracticeRound )
		{
			var remainingAnts = livingPlayers.Where( entry => entry.Value == Team.Ant ).Select( entry => entry.Key ).ToArray();
			if ( remainingAnts.Length == 1 )
			{
				Announcement = $"{remainingAnts[0].PlayerName} is the last Ant standing";
				Audio.PlayCue( Audio.LastAntSound );
			}
		}
		CheckRoundState();
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	private void ShowDeath( string killer, string victim, Team victimTeam, EliminationCause cause )
	{
		killFeed.RemoveAll( entry => entry.Expires );
		killFeed.Insert( 0, new KillFeedEntry( killer, victim, victimTeam, cause, 7f ) );
		if ( killFeed.Count > 5 ) killFeed.RemoveAt( 5 );
	}

	private bool BothTeamsAlive => livingPlayers.ContainsValue( Team.Ant ) && livingPlayers.ContainsValue( Team.Smasher );

	private bool CheckRoundState()
	{
		if ( !IsLive || BothTeamsAlive ) return false;
		if ( IsPracticeRound )
		{
			if ( livingPlayers.Count != 0 ) return false;
			EndRound( Team.Smasher, "Practice ended" );
		}
		else if ( livingPlayers.ContainsValue( Team.Ant ) )
		{
			EndRound( Team.Ant, "All Smashers eliminated" );
		}
		else
		{
			EndRound( Team.Smasher, "All Ants eliminated" );
		}
		return true;
	}

	private void BeginRound( IEnumerable<PlayerPawn> players )
	{
		var active = players.OrderBy( p => p.Network.Owner.Id ).ToArray();
		var smasherSlots = Arena.CountSpawns( SpawnRole.SmasherStart );
		var needed = active.Length > 1 ? Math.Min( smasherSlots, (active.Length + 7) / 8 ) : 0;
		if ( active.Length > 1 && needed == 0 )
		{
			WaitForPlayers( active );
			Announcement = "Add a Smasher start point to this arena";
			retryAt = 2;
			return;
		}
		var smashers = active.Where( p => nextSmashers.Contains( p.Network.Owner.Id ) ).Take( needed ).ToList();
		for ( var i = 0; i < active.Length && smashers.Count < needed; i++ )
		{
			var candidate = active[(smasherIndex + i) % active.Length];
			if ( !smashers.Contains( candidate ) ) smashers.Add( candidate );
		}

		var ants = active.Where( p => !smashers.Contains( p ) ).ToArray();
		if ( Arena.IsValid() ) Arena.ResetRound();
		var placements = new Dictionary<PlayerPawn, Transform>();
		if ( !PlanSpawns( ants, SpawnRole.AntStart, placements ) || !PlanSpawns( smashers, SpawnRole.SmasherStart, placements ) )
		{
			WaitForPlayers( active );
			Announcement = "Waiting for clear round spawn points";
			retryAt = 2;
			return;
		}

		Audio.StopMusic();
		IsPracticeRound = needed == 0;
		roundMusicStarted = false;
		if ( !IsPracticeRound ) Round++;
		Maps.ClearVotes();
		livingPlayers.Clear();
		foreach ( var player in smashers ) nextSmashers.Remove( player.Network.Owner.Id );
		smasherIndex = (smasherIndex + needed) % active.Length;
		Phase = RoundPhase.Freeze;
		foreach ( var (player, spot) in placements )
		{
			var team = smashers.Contains( player ) ? Team.Smasher : Team.Ant;
			livingPlayers.Add( player, team );
			player.SpawnAt( team, spot.Position, spot.Rotation.Angles() );
		}
		PhaseEnds = Math.Max( 1, FreezeSeconds );
		Announcement = IsPracticeRound ? "Practice" : $"Round {Round} · Smasher: {string.Join( ", ", smashers.Select( s => s.PlayerName ) )}";
		Audio.PlayCue( Audio.RoundPrepareSound );
	}

	private bool PlanSpawns( IEnumerable<PlayerPawn> group, SpawnRole kind, Dictionary<PlayerPawn, Transform> placements )
	{
		var reserved = placements.Values.Select( spot => spot.Position ).ToList();
		foreach ( var player in group )
		{
			var spot = Arena.FindSpawn( kind, reserved, player.Controller.BodyRadius );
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

	private void EndRound( Team winners, string reason )
	{
		if ( !IsPracticeRound )
		{
			roundsOnArena++;
			if ( winners == Team.Ant ) AntWins++;
			else SmasherWins++;
		}

		Audio.StopMusic();
		Audio.PlayCue( Audio.RoundEndSound );

		if ( !IsPracticeRound && roundsOnArena >= Maps.RoundsPerMap )
		{
			BeginArenaVote();
			return;
		}

		Phase = RoundPhase.Break;
		PhaseEnds = Math.Max( 3, BreakSeconds );
		Announcement = $"{reason} · Next round soon";
	}
}
