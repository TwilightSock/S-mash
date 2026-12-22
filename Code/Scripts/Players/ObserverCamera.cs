using System;

namespace NeoSmash;

public sealed class ObserverCamera : Component, ICameraModifier
{
	[Property] public GameObject ObserverEye { get; set; }
	[Property] public float SpectatorSpeed { get; set; } = 450f;
	[Property] public float DeathCameraSeconds { get; set; } = 3f;
	[Property] public float DeathCameraDistance { get; set; } = 120f;
	[Property] public float DiveCameraDistance { get; set; } = 95f;
	[Property] public Vector3 FollowOffset { get; set; } = new( 0, 0, 24 );
	[Property] public Vector2 PitchRange { get; set; } = new( -80, 80 );

	private PlayerPawn Player => Components.Get<PlayerPawn>( FindMode.EverythingInSelf );
	private Angles look;

	private GameObject FollowTarget
	{
		get
		{
			var player = Player;
			if ( player.Life.IsDiving ) return player.Life.DiveBody;
			if ( player.TimeSinceSpawned < DeathCameraSeconds ) return player.Life.DeathBody;
			return null;
		}
	}

	private bool IsObserving => Player.Team == Team.Spectator || Player.Life.IsDiving;

	internal void ResetLook( Angles angles ) => look = angles;

	protected override void OnUpdate()
	{
		if ( IsProxy || !IsObserving ) return;

		look += Input.AnalogLook;
		look.pitch = Math.Clamp( look.pitch, PitchRange.x, PitchRange.y );
		look.roll = 0;
		if ( FollowTarget.IsValid() ) return;

		var move = Input.AnalogMove;
		var vertical = (Input.Down( "jump" ) ? 1f : 0f) - (Input.Down( "duck" ) ? 1f : 0f);
		var orientation = look.ToRotation();
		var direction = orientation.Forward * move.x + orientation.Left * move.y + Vector3.Up * vertical;
		WorldPosition += direction.ClampLength( 1f ) * SpectatorSpeed * Time.Delta;
		WorldRotation = orientation;
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( IsProxy || !IsObserving || camera != Scene.Camera ) return;

		view.Rotation = look.ToRotation();
		view.Position = ObserverEye.IsValid() ? ObserverEye.WorldPosition : WorldPosition;
		var target = FollowTarget;
		if ( !target.IsValid() ) return;

		var physics = target.Components.Get<ModelPhysics>();
		var center = physics.IsValid() && physics.Bodies.Count > 0
			? physics.Bodies[0].Component.WorldPosition
			: target.WorldPosition;
		center += FollowOffset;
		var distance = Player.Life.IsDiving ? DiveCameraDistance : DeathCameraDistance;
		view.Position = Scene.Trace.Ray( center, center - view.Rotation.Forward * distance )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( target )
			.WithoutTags( "playerclip", "trigger" ).Run().EndPosition;
	}
}
