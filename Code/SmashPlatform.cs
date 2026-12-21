using System;

namespace NeoSmash;

[Title( "Smash Platform" )]
public sealed class SmashPlatform : Component
{
	[Property] public Rigidbody Body { get; set; }
	[Property] public float MinimumPropImpactSpeed { get; set; } = 300;
	[Property] public float ImpulseMultiplier { get; set; } = 0.15f;
	[Property] public float MaximumKickSpeed { get; set; } = 420;

	[Property, Range( 0f, 1f ), Title( "Break Chance (0..1)" )]
	public float BreakChance { get; set; } = 0.5f;

	private Transform home;
	private readonly List<SmashPlatformPiece> pieces = new();

	protected override void OnAwake()
	{
		Body ??= Components.Get<Rigidbody>();
		home = WorldTransform;

		pieces.Clear();
		pieces.AddRange( Components.GetAll<SmashPlatformPiece>( FindMode.EverythingInDescendants ) );
	}

	internal void ResetPlatform()
	{
		foreach ( var piece in pieces )
		{
			if ( piece.IsValid() )
				piece.ResetPiece();
		}

		if ( !Body.IsValid() ) return;
		Body.MotionEnabled = false;
		Body.Velocity = Vector3.Zero;
		Body.AngularVelocity = Vector3.Zero;
		WorldTransform = home;
		GameObject.Network.ClearInterpolation();
	}

	internal void OnHit( Vector3 impulse, GameObject hitObject = null, bool applyBaseImpulse = true )
	{
		if ( !Body.IsValid() ) return;

		Body.MotionEnabled = true;

		if ( applyBaseImpulse && ImpulseMultiplier > 0 )
		{
			var kick = (impulse * ImpulseMultiplier).ClampLength( Body.Mass * MaximumKickSpeed );
			Body.ApplyImpulse( kick );
		}

		if ( !Networking.IsHost || !hitObject.IsValid() ) return;

		var piece = hitObject.Components.GetInAncestorsOrSelf<SmashPlatformPiece>();
		if ( piece.IsValid() && !piece.IsDetached && piece.ParentPlatform == this )
		{
			if ( Game.Random.Float( 0f, 1f ) <= BreakChance )
			{
				var detachImpulse = (impulse * ImpulseMultiplier * 0.5f) + Vector3.Random * 80f;
				piece.Detach( detachImpulse );
			}
		}
	}

	internal void Push( Vector3 impulse ) => OnHit( impulse, null, true );
}
