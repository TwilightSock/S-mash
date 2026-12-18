using System;

namespace NeoSmash;

public enum SmashTeam { Spectator, Ant, Smasher }
public enum SmashPhase { Waiting, Freeze, First, Second, Break, Vote }

[Title( "Neo-Smash Match" )]
public sealed class SmashMatch : Component, Component.INetworkListener
{
	[Property] public SceneFile OtherArena { get; set; }
	[Property] public Model ProjectileModel { get; set; }
	[Property] public Model RocketModel { get; set; }
	[Property] public Model LauncherModel { get; set; }
	[Property] public float RoundSeconds { get; set; } = 100;
	[Property] public float FreezeSeconds { get; set; } = 3;
	[Property] public float BreakSeconds { get; set; } = 10;
	[Property] public int RoundsPerMap { get; set; } = 15;
	[Property] public bool SoloPractice { get; set; } = true;

	[Sync( SyncFlags.FromHost )] public SmashPhase Phase { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil PhaseEnds { get; private set; }
	[Sync( SyncFlags.FromHost )] public int AntWins { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SmasherWins { get; private set; }
	[Sync( SyncFlags.FromHost )] public string Announcement { get; private set; } = "";

	private readonly Dictionary<Rigidbody, Transform> platforms = new();
	private readonly Dictionary<Guid, bool> votes = new();
	private readonly List<GameObject> projectiles = new();
	private readonly List<GameObject> pickups = new();
	private int rounds;

	public bool IsLive => Phase is SmashPhase.First or SmashPhase.Second;
	private IEnumerable<SmashPlayer> Players => Scene.GetAllComponents<SmashPlayer>();
	private int MinimumPlayers => SoloPractice && Game.IsEditor ? 1 : 2;

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		if ( !Networking.IsActive && !Game.IsEditor ) Networking.CreateLobby( new Sandbox.Network.LobbyConfig() );
		GameObject.NetworkSpawn();
		foreach ( var platform in Scene.GetAllComponents<Rigidbody>().Where( x => x.Tags.Has( "smash_platform" ) ) )
		{
			platforms.Add( platform, platform.WorldTransform );
			platform.GameObject.NetworkSpawn();
		}

		foreach ( var connection in Connection.All ) SpawnPlayer( connection );
		if ( Connection.Local is not null ) SpawnPlayer( Connection.Local );
	}

	public void OnActive( Connection connection ) => SpawnPlayer( connection );

	public void OnDisconnected( Connection connection )
	{
		foreach ( var player in Players.Where( p => p.Network.Owner == connection ).ToArray() )
			player.GameObject.Destroy();
		votes.Remove( connection.Id );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		var players = Players.ToArray();
		if ( players.Length < MinimumPlayers )
		{
			if ( Phase != SmashPhase.Waiting )
			{
				ResetArena();
				foreach ( var player in players ) Place( player, SmashTeam.Spectator, "spec", 0 );
			}
			Phase = SmashPhase.Waiting;
			Announcement = "Waiting for players";
			return;
		}

		if ( Phase == SmashPhase.Waiting || Phase == SmashPhase.Break && PhaseEnds )
		{
			BeginRound( players );
			return;
		}

		if ( Phase == SmashPhase.Freeze && PhaseEnds )
		{
			SetPhase( SmashPhase.First, RoundSeconds * 0.4f, "" );
			return;
		}

		if ( Phase == SmashPhase.First && PhaseEnds )
		{
			foreach ( var player in players )
			{
				var marker = player.Team switch
				{
					SmashTeam.Ant => "anttele",
					SmashTeam.Smasher => "smashtele",
					_ => "spectele"
				};
				Place( player, player.Team, marker, 0 );
			}
			SpawnPickups();
			SetPhase( SmashPhase.Second, RoundSeconds * 0.6f, "Phase two" );
			return;
		}

		if ( Phase == SmashPhase.Vote && PhaseEnds )
		{
			if ( votes.Values.Count( x => x ) > votes.Values.Count( x => !x ) && OtherArena is not null )
			{
				Scene.Load( OtherArena );
				return;
			}
			rounds = 0;
			SetPhase( SmashPhase.Break, BreakSeconds, "Staying on this arena" );
			return;
		}

		if ( !IsLive ) return;
		var ants = players.Count( p => p.Team == SmashTeam.Ant );
		var smashers = players.Count( p => p.Team == SmashTeam.Smasher );
		if ( ants == 0 && smashers == 0 ) EndRound( SmashTeam.Spectator );
		else if ( ants == 0 || Phase == SmashPhase.Second && PhaseEnds ) EndRound( SmashTeam.Smasher );
		else if ( smashers == 0 && players.Length > 1 ) EndRound( SmashTeam.Ant );
	}

	internal void Fire( SmashPlayer player, Angles aim )
	{
		var rocket = player.Team == SmashTeam.Ant && Phase == SmashPhase.Second && player.HasLauncher && player.RocketAmmo > 0;
		if ( !IsLive || !player.ShotReady || player.Team != SmashTeam.Smasher && !rocket ) return;

		var direction = aim.Forward;
		var eye = player.Controller.EyePosition;
		var start = Scene.Trace.Ray( eye, eye + direction * 54 ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( start.Hit ) return;
		player.NextShot = rocket ? 1.25f : 4;
		if ( rocket ) player.RocketAmmo--;

		var obj = new GameObject( false, rocket ? "Rocket" : "Vending machine" );
		obj.WorldPosition = start.EndPosition;
		obj.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromRoll( 90 );
		obj.Tags.Add( "smash_projectile" );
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
		var shape = obj.Components.Create<BoxCollider>();
		shape.Scale = model?.Bounds.Size ?? new Vector3( 34, 34, 60 );
		shape.Center = model?.Bounds.Center ?? Vector3.Zero;
		var body = obj.Components.Create<Rigidbody>();
		body.MassOverride = rocket ? 15 : 250;
		body.Gravity = !rocket;
		body.EnhancedCcd = true;
		body.CollisionEventsEnabled = true;
		var projectile = obj.Components.Create<SmashProjectile>();
		projectile.Owner = player;
		projectile.IsRocket = rocket;
		obj.NetworkSpawn();
		body.Velocity = direction * (rocket ? 2200 : 1750);
		projectiles.Add( obj );
		PlayWeaponSound( "neosmash/sounds/fire.sound", eye );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void PlayWeaponSound( string sound, Vector3 position )
	{
		Sound.Play( sound, position );
	}

	internal void RegisterVote( Guid connection, bool switchArena )
	{
		if ( Phase == SmashPhase.Vote ) votes[connection] = switchArena;
	}

	internal SmashPlayer FindPlayer( GameObject body )
	{
		if ( !body.IsValid() ) return null;
		return body.Components.GetInAncestorsOrSelf<SmashPlayer>()
			?? Players.FirstOrDefault( p => p.DiveBody.IsValid() && (p.DiveBody == body || p.DiveBody.IsDescendant( body )) );
	}

	internal void Eliminate( SmashPlayer player, string reason )
	{
		if ( !IsLive || player.Team == SmashTeam.Spectator ) return;
		Announcement = $"{player.PlayerName} {reason}";
		Place( player, SmashTeam.Spectator, Phase == SmashPhase.Second ? "spectele" : "spec", 0 );
		var lastAnt = Players.Where( p => p.Team == SmashTeam.Ant ).Take( 2 ).ToArray();
		if ( lastAnt.Length == 1 ) Announcement = $"{lastAnt[0].PlayerName} is last ant standing!";
	}

	private void SpawnPlayer( Connection connection )
	{
		if ( !Networking.IsHost || Players.Any( p => p.Network.Owner == connection ) ) return;
		var obj = new GameObject( false, connection.DisplayName );
		obj.Tags.Add( "player" );
		var body = new GameObject( obj, true, "Citizen" );
		var renderer = body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "models/citizen/citizen.vmdl" );
		renderer.UseAnimGraph = true;
		var controller = obj.Components.Create<PlayerController>();
		controller.Renderer = renderer;
		controller.ThirdPerson = false;
		controller.UseCameraControls = true;
		controller.UseLookControls = true;
		controller.UseAnimatorControls = true;
		controller.EnableJumpBoost = true;
		var player = obj.Components.Create<SmashPlayer>();
		player.PlayerName = connection.DisplayName;
		player.Controller = controller;
		obj.NetworkSpawn( connection );
		Place( player, SmashTeam.Spectator, "spec", 0 );
	}

	private void BeginRound( SmashPlayer[] players )
	{
		ResetArena();
		var shuffled = players.OrderBy( _ => Game.Random.Float( 0, 1 ) ).ToArray();
		var smasherCount = players.Length == 1 ? 0 : players.Length < 7 ? 1 : Math.Max( 1, Markers( "smasher" ).Length );
		for ( int i = 0; i < shuffled.Length; i++ )
		{
			var smasher = i < smasherCount;
			Place( shuffled[i], smasher ? SmashTeam.Smasher : SmashTeam.Ant,
				smasher ? "smasher" : "ant", smasher ? i : i - smasherCount );
		}
		SetPhase( SmashPhase.Freeze, FreezeSeconds, "Prepare to fight" );
	}

	private GameObject[] Markers( string name ) => Scene.GetAllObjects( true )
		.Where( o => o.Name == name ).OrderBy( o => o.WorldPosition.x ).ToArray();

	private void Place( SmashPlayer player, SmashTeam team, string marker, int index )
	{
		var markers = Markers( marker );
		var point = markers.Length > 0 ? markers[index % markers.Length] : null;
		if ( point is not null )
		{
			var offset = index >= markers.Length ? new Vector3( (index / markers.Length) * 32, 0, 0 ) : Vector3.Zero;
			player.SpawnAt( team, point.WorldPosition + offset, point.WorldRotation.Angles() );
		}
		else
		{
			player.SpawnAt( team, Vector3.Up * 96, Angles.Zero );
		}
	}

	private void ResetArena()
	{
		foreach ( var obj in projectiles.Where( x => x.IsValid() ) ) obj.Destroy();
		projectiles.Clear();
		foreach ( var obj in pickups.Where( x => x.IsValid() ) ) obj.Destroy();
		pickups.Clear();
		foreach ( var (body, transform) in platforms )
		{
			if ( !body.IsValid() ) continue;
			body.MotionEnabled = false;
			body.WorldTransform = transform;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
		}
	}

	private void SpawnPickups()
	{
		foreach ( var marker in Scene.GetAllObjects( true ).Where( o => o.Tags.Has( "smash_ammo" ) || o.Tags.Has( "smash_rocket" ) ).ToArray() )
		{
			var launcher = marker.Tags.Has( "smash_rocket" );
			var obj = new GameObject( false, launcher ? "RPG pickup" : "Rocket ammo" );
			obj.WorldPosition = marker.WorldPosition;
			var render = obj.Components.Create<ModelRenderer>();
			var model = launcher ? LauncherModel : RocketModel;
			render.Model = model ?? Model.Load( "models/dev/box.vmdl" );
			if ( model is null )
			{
				obj.WorldScale = launcher ? new Vector3( 0.68f, 0.18f, 0.18f ) : new Vector3( 0.25f, 0.25f, 0.22f );
				render.Tint = launcher ? Color.Green : Color.Yellow;
			}
			var pickup = obj.Components.Create<SmashPickup>();
			pickup.IsLauncher = launcher;
			obj.NetworkSpawn();
			pickups.Add( obj );
		}
	}

	private void EndRound( SmashTeam winner )
	{
		if ( winner == SmashTeam.Ant ) AntWins++;
		if ( winner == SmashTeam.Smasher ) SmasherWins++;
		var result = winner == SmashTeam.Spectator ? "Draw" : $"{winner}s win";
		if ( ++rounds >= Math.Max( 1, RoundsPerMap ) && OtherArena is not null )
		{
			votes.Clear();
			SetPhase( SmashPhase.Vote, 15, result );
		}
		else SetPhase( SmashPhase.Break, BreakSeconds, result );
	}

	private void SetPhase( SmashPhase phase, float seconds, string announcement )
	{
		Phase = phase;
		PhaseEnds = seconds;
		Announcement = announcement;
	}
}
