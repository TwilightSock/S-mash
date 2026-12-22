using System;

namespace NeoSmash;

public sealed class PlayerPawn : Component
{
	[Property] public PlayerController Controller { get; set; }

	[Sync( SyncFlags.FromHost )] public Team Team { get; private set; }
	[Sync( SyncFlags.FromHost )] public string PlayerName { get; set; }
	[Sync] public Angles Aim { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Kills { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Deaths { get; internal set; }

	[Property] public float AntRunSpeed { get; set; } = 400f;
	[Property] public float CombatRunSpeed { get; set; } = 250f;

	public PlayerLoadout Weapon => Components.Get<PlayerLoadout>( FindMode.EverythingInSelf );
	public PlayerHealth Life => Components.Get<PlayerHealth>( FindMode.EverythingInSelf );
	public CourseProgress Course => Components.Get<CourseProgress>( FindMode.EverythingInSelf );
	internal PlayerPresentation Presentation => Components.Get<PlayerPresentation>( FindMode.EverythingInSelf );
	internal ObserverCamera CameraView => Components.Get<ObserverCamera>( FindMode.EverythingInSelf );
	internal MatchDirector Match => match.IsValid() ? match : match = Scene.GetAllComponents<MatchDirector>().FirstOrDefault();
	internal TimeSince TimeSinceSpawned { get; private set; }

	private MatchDirector match;

	protected override void OnUpdate()
	{
		var match = Match;
		if ( match is null || !Controller.IsValid() ) return;
		var diving = Life.IsDiving;
		var isSpectating = Team == Team.Spectator;
		var frozen = match.Phase == RoundPhase.Freeze;

		var controlsEnabled = !isSpectating && !diving;
		Controller.Enabled = controlsEnabled;
		if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = controlsEnabled;
		if ( Controller.Body.IsValid() ) Controller.Body.MotionEnabled = controlsEnabled && !frozen;

		Controller.UseInputControls = !frozen;
		Controller.HoldToJump = Team == Team.Ant && match.IsLive;
		if ( frozen ) Controller.WishVelocity = Vector3.Zero;
		Controller.UseCameraControls = controlsEnabled;
		Controller.WalkSpeed = Team == Team.Ant && match.Phase == RoundPhase.First ? AntRunSpeed : CombatRunSpeed;
		Controller.RunSpeed = Controller.WalkSpeed;

		if ( IsProxy ) return;

		Aim = Controller.EyeAngles;

		if ( Team == Team.Ant && match.IsLive && !diving && Input.Pressed( "run" ) )
		{
			var motion = Controller.Velocity.WithZ( 0 );
			if ( motion.Length > Life.MinimumDiveInputSpeed )
			{
				CameraView.ResetLook( Controller.EyeAngles );
				Life.RequestDive( motion );
			}
		}
	}

	internal void PrepareSpawn( Team team, Transform spawn )
	{
		Team = team;
		Life.ResetForSpawn();
		Weapon.ResetForSpawn( team );
		Course.ResetForSpawn();
		ApplyPlacement( spawn.Position, spawn.Rotation.Angles() );
	}

	internal void SpawnAt( Team team, Vector3 position, Angles angles )
	{
		Life.ClearDive();
		PrepareSpawn( team, new Transform( position, angles.ToRotation() ) );
		if ( IsProxy ) Teleport( position, angles );
	}

	internal void Relocate( Transform spawn )
	{
		Life.ClearDive();
		var angles = spawn.Rotation.Angles();
		ApplyPlacement( spawn.Position, angles );
		if ( IsProxy ) Teleport( spawn.Position, angles );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	private void Teleport( Vector3 position, Angles angles ) => ApplyPlacement( position, angles );

	private void ApplyPlacement( Vector3 position, Angles angles )
	{
		TimeSinceSpawned = 0;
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
		CameraView.ResetLook( angles );
	}

	internal static PlayerPawn FindFrom( GameObject obj )
	{
		if ( !obj.IsValid() ) return null;

		var direct = obj.Components.GetInAncestorsOrSelf<PlayerPawn>();
		if ( direct.IsValid() ) return direct;

		var root = obj.Root;
		foreach ( var player in obj.Scene.GetAllComponents<PlayerPawn>() )
		{
			var diveBody = player.Life.DiveBody;
			if ( diveBody.IsValid() && (diveBody == obj || diveBody == root) )
				return player;
		}

		return null;
	}
}
