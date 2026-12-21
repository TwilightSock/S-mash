using System;

namespace NeoSmash;

[Title( "Smash Platform Piece" )]
public sealed class SmashPlatformPiece : Component
{
	public SmashPlatform ParentPlatform { get; private set; }
	public bool IsDetached { get; private set; }

	private Transform initialLocalTransform;

	protected override void OnAwake()
	{
		ParentPlatform = Components.GetInAncestors<SmashPlatform>();
		initialLocalTransform = LocalTransform;
	}

	internal void Detach( Vector3 impulse )
	{
		if ( !Networking.IsHost || IsDetached ) return;

		IsDetached = true;
		ApplyDetachPhysics( impulse );
		BroadcastDetach( impulse );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastDetach( Vector3 impulse )
	{
		if ( Networking.IsHost ) return;
		IsDetached = true;
		ApplyDetachPhysics( impulse );
	}

	private void ApplyDetachPhysics( Vector3 impulse )
	{
		if ( !ParentPlatform.IsValid() ) return;

		GameObject.SetParent( null, true );

		var rb = Components.GetOrCreate<Rigidbody>();
		rb.MotionEnabled = true;

		if ( impulse.LengthSquared > 0.01f )
		{
			rb.ApplyImpulse( impulse.ClampLength( rb.Mass * ParentPlatform.MaximumKickSpeed ) );
		}
	}

	internal void ResetPiece()
	{
		if ( !ParentPlatform.IsValid() ) return;

		var rb = Components.Get<Rigidbody>();
		if ( rb.IsValid() )
		{
			rb.Destroy();
		}

		GameObject.SetParent( ParentPlatform.GameObject, false );
		LocalTransform = initialLocalTransform;
		IsDetached = false;

		if ( Network.Active )
		{
			GameObject.Network.ClearInterpolation();
		}
	}
}
