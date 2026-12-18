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
	[Sync( SyncFlags.FromHost )] public GameObject DiveBody { get; private set; }
	public bool ShotReady => NextShot;
	private SmashMatch Match => Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
	private GameObject view;
	private bool ownsView;
	private Angles spectatorAngles;
	private TimeUntil diveEnds;
	private float floorLimit;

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

	protected override void OnUpdate()
	{
		var match = Match;
		if ( match is null ) return;

		var diving = DiveBody.IsValid();
		if ( Networking.IsHost && Team != SmashTeam.Spectator )
		{
			var position = diving ? DivePosition() : WorldPosition;
			if ( position.z < floorLimit )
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
		}

		var isSpectating = Team == SmashTeam.Spectator;
		Controller.Renderer.Enabled = !isSpectating && !diving;
		Controller.Enabled = !isSpectating && !diving;
		if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = !isSpectating && !diving;
		if ( Controller.Body.IsValid() ) Controller.Body.MotionEnabled = !isSpectating && !diving;
		Controller.UseInputControls = match.Phase != SmashPhase.Freeze;
		Controller.WalkSpeed = Team == SmashTeam.Ant && match.Phase == SmashPhase.First ? 400 : 250;
		Controller.RunSpeed = Controller.WalkSpeed;
		if ( IsProxy ) return;

		if ( isSpectating && view.IsValid() )
		{
			spectatorAngles += Input.AnalogLook;
			spectatorAngles.pitch = Math.Clamp( spectatorAngles.pitch, -89, 89 );
			spectatorAngles.roll = 0;
			view.WorldRotation = spectatorAngles.ToRotation();
			var move = Input.AnalogMove;
			view.WorldPosition += (view.WorldRotation.Forward * move.x + view.WorldRotation.Left * move.y) * 450 * Time.Delta;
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
			if ( Input.Pressed( "use" ) ) SubmitVote( false );
			if ( Input.Pressed( "reload" ) ) SubmitVote( true );
			return;
		}

		if ( !match.IsLive ) return;
		if ( (Team == SmashTeam.Smasher || HasLauncher && RocketAmmo > 0) && ShotReady && Input.Down( "attack1" ) )
		{
			RequestShot( Controller.EyeAngles );
		}
		if ( Team == SmashTeam.Ant && match.Phase == SmashPhase.First && !diving && Input.Pressed( "run" ) )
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
		floorLimit = position.z - (team == SmashTeam.Ant && position.z < -1000 ? 450 : 1800);
		Teleport( position, angles );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	private void Teleport( Vector3 position, Angles angles )
	{
		WorldPosition = position;
		Controller.EyeAngles = angles;
		var body = Components.Get<Rigidbody>();
		if ( body.IsValid() ) body.Velocity = Vector3.Zero;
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
		if ( Rpc.Caller != Network.Owner || Team != SmashTeam.Ant || Match?.Phase != SmashPhase.First || DiveBody.IsValid() ) return;
		if ( !float.IsFinite( motion.x ) || !float.IsFinite( motion.y ) ) return;
		var ragdoll = Controller.CreateRagdoll( "Diving Ant" );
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

	[Rpc.Host]
	private void SubmitVote( bool switchArena )
	{
		if ( Rpc.Caller != Network.Owner || Rpc.Caller is null ) return;
		Match?.RegisterVote( Rpc.Caller.Id, switchArena );
	}

}
