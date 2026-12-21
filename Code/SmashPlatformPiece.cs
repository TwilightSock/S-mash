using System;

namespace NeoSmash;

[Title( "Smash Platform Piece" )]
public sealed class SmashPlatformPiece : Component
{
	[Property, Title( "Manual Neighbors (optional)" )]
	public List<SmashPlatformPiece> ManualNeighbors { get; set; } = new();

	public SmashPlatform ParentPlatform { get; private set; }
	public bool IsDetached { get; private set; }
	public SmashPlatformPiece GroupRoot { get; private set; }
	public BBox InitialLocalBounds { get; private set; }

	private Transform initialLocalTransform;

	protected override void OnAwake()
	{
		ParentPlatform = Components.GetInAncestors<SmashPlatform>();
		initialLocalTransform = LocalTransform;
	}

	protected override void DrawGizmos()
	{
		if ( !Gizmo.IsSelected && !Gizmo.IsChildSelected ) return;

		var bounds = GetWorldPieceBounds();

		Gizmo.Transform = global::Transform.Zero;
		Gizmo.Draw.Color = Color.Yellow;
		Gizmo.Draw.LineThickness = 3f;
		Gizmo.Draw.LineBBox( bounds );

		Gizmo.Draw.Color = Color.Yellow.WithAlpha( 0.18f );
		Gizmo.Draw.SolidBox( bounds );

		var platform = Components.GetInAncestors<SmashPlatform>();
		if ( platform.IsValid() && platform.ShowDebugGizmos )
		{
			platform.DrawPieceNeighborhoodGizmos( this );
		}
	}

	internal void CacheInitialBounds()
	{
		if ( !ParentPlatform.IsValid() ) return;

		var platformTx = ParentPlatform.WorldTransform;
		var box = BBox.FromPositionAndSize( platformTx.PointToLocal( WorldPosition ), 1f );
		bool found = false;

		foreach ( var col in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( col.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
				continue;

			var b = TransformWorldBBoxToPlatformLocal( col.GetWorldBounds(), platformTx );
			box = found ? box.AddBBox( b ) : b;
			found = true;
		}

		if ( !found )
		{
			foreach ( var ren in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( ren.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
					continue;

				var b = TransformWorldBBoxToPlatformLocal( ren.Bounds, platformTx );
				box = found ? box.AddBBox( b ) : b;
				found = true;
			}
		}

		if ( !found )
		{
			foreach ( var mesh in Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( mesh.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
					continue;

				var worldB = mesh.Model is not null ? mesh.Model.Bounds.Transform( mesh.WorldTransform ) : mesh.GameObject.GetBounds();
				var b = TransformWorldBBoxToPlatformLocal( worldB, platformTx );
				box = found ? box.AddBBox( b ) : b;
				found = true;
			}
		}

		InitialLocalBounds = found ? box : BBox.FromPositionAndSize( platformTx.PointToLocal( WorldPosition ), 16f );
	}

	internal List<Vector3> GetMeshVerticesWorld()
	{
		var points = new List<Vector3>();

		foreach ( var meshComp in Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( meshComp.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
				continue;

			var poly = meshComp.Mesh;
			if ( poly is not null )
			{
				var tx = meshComp.WorldTransform;
				foreach ( var v in poly.GetVertexPositions() )
				{
					points.Add( tx.PointToWorld( v ) );
				}
			}
		}

		return points;
	}

	internal BBox GetWorldPieceBounds()
	{
		var box = BBox.FromPositionAndSize( WorldPosition, 1f );
		bool found = false;

		foreach ( var col in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( col.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
				continue;

			var b = col.GetWorldBounds();
			box = found ? box.AddBBox( b ) : b;
			found = true;
		}

		if ( found ) return box;

		foreach ( var ren in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( ren.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
				continue;

			var b = ren.Bounds;
			box = found ? box.AddBBox( b ) : b;
			found = true;
		}

		if ( found ) return box;

		foreach ( var mesh in Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( mesh.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
				continue;

			var b = mesh.Model is not null ? mesh.Model.Bounds.Transform( mesh.WorldTransform ) : mesh.GameObject.GetBounds();
			box = found ? box.AddBBox( b ) : b;
			found = true;
		}

		return found ? box : BBox.FromPositionAndSize( WorldPosition, 32f );
	}

	private static BBox TransformWorldBBoxToPlatformLocal( BBox worldBox, Transform platformTx )
	{
		var mins = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var maxs = new Vector3( float.MinValue, float.MinValue, float.MinValue );

		for ( int x = 0; x <= 1; x++ )
		for ( int y = 0; y <= 1; y++ )
		for ( int z = 0; z <= 1; z++ )
		{
			var corner = new Vector3(
				x == 0 ? worldBox.Mins.x : worldBox.Maxs.x,
				y == 0 ? worldBox.Mins.y : worldBox.Maxs.y,
				z == 0 ? worldBox.Mins.z : worldBox.Maxs.z
			);
			var localPt = platformTx.PointToLocal( corner );
			mins = Vector3.Min( mins, localPt );
			maxs = Vector3.Max( maxs, localPt );
		}

		return new BBox( mins, maxs );
	}

	internal void FormDetachedGroup( List<SmashPlatformPiece> followers, Vector3 impulse )
	{
		if ( !Networking.IsHost ) return;

		var validFollowers = followers.Where( f => f.IsValid() && f != this ).ToList();
		var followerIds = validFollowers.Select( f => f.GameObject.Id ).ToList();

		ApplyGroupState( validFollowers, impulse );
		BroadcastFormGroup( followerIds, impulse );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastFormGroup( List<Guid> followerIds, Vector3 impulse )
	{
		if ( Networking.IsHost ) return;

		var followers = new List<SmashPlatformPiece>();
		foreach ( var id in followerIds )
		{
			var obj = Scene.Directory.FindByGuid( id );
			var piece = obj?.Components.Get<SmashPlatformPiece>();
			if ( piece.IsValid() )
			{
				followers.Add( piece );
			}
		}

		ApplyGroupState( followers, impulse );
	}

	private void ApplyGroupState( List<SmashPlatformPiece> followers, Vector3 impulse )
	{
		if ( !ParentPlatform.IsValid() ) return;

		IsDetached = true;
		GroupRoot = this;

		GameObject.SetParent( null, true );

		foreach ( var follower in followers )
		{
			if ( !follower.IsValid() ) continue;

			var oldRb = follower.Components.Get<Rigidbody>();
			if ( oldRb.IsValid() )
			{
				oldRb.Destroy();
			}

			follower.IsDetached = true;
			follower.GroupRoot = this;
			follower.GameObject.SetParent( GameObject, true );
		}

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
		GroupRoot = null;

		if ( Network.Active )
		{
			GameObject.Network.ClearInterpolation();
		}
	}
}
