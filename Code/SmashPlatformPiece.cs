using System;

namespace NeoSmash;

[Title( "Smash Platform Piece" )]
public sealed class SmashPlatformPiece : Component
{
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

	/// <summary>
	/// Генерирует плотное облако точек по реальной поверхности меша/коллайдера,
	/// используя трассировку/проекцию на коллайдеры и вершины PolygonMesh.
	/// </summary>
	internal List<Vector3> GetDenseSurfacePoints()
	{
		var points = new List<Vector3>();

		// 1. Вершины PolygonMesh + все отрезки между вершинами одной грани/меша
		foreach ( var meshComp in Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( meshComp.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this )
				continue;

			var poly = meshComp.Mesh;
			if ( poly is not null )
			{
				var tx = meshComp.WorldTransform;
				var worldVerts = poly.GetVertexPositions()
					.Select( v => tx.PointToWorld( v ) )
					.ToList();

				points.AddRange( worldVerts );

				for ( int i = 0; i < worldVerts.Count; i++ )
				{
					for ( int j = i + 1; j < worldVerts.Count; j++ )
					{
						AddEdgeSamples( points, worldVerts[i], worldVerts[j] );
					}
				}
			}
		}

		// 2. Плотная 3D-сетка по реальной поверхности коллайдеров через FindClosestPoint
		var bounds = GetWorldPieceBounds();
		var colliders = Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants )
			.Where( c => c.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() == this )
			.ToList();

		if ( colliders.Count > 0 )
		{
			int steps = 10;
			for ( int ix = 0; ix <= steps; ix++ )
			for ( int iy = 0; iy <= steps; iy++ )
			for ( int iz = 0; iz <= steps; iz++ )
			{
				var pt = new Vector3(
					MathX.Lerp( bounds.Mins.x, bounds.Maxs.x, ix / (float)steps ),
					MathX.Lerp( bounds.Mins.y, bounds.Maxs.y, iy / (float)steps ),
					MathX.Lerp( bounds.Mins.z, bounds.Maxs.z, iz / (float)steps )
				);

				foreach ( var col in colliders )
				{
					var closest = col.FindClosestPoint( pt );
					if ( closest.DistanceSquared( pt ) <= 16f )
					{
						points.Add( closest );
						break;
					}
				}
			}
		}

		if ( points.Count == 0 )
		{
			points.Add( bounds.Center );
		}

		return points;
	}

	private static void AddEdgeSamples( List<Vector3> list, Vector3 a, Vector3 b )
	{
		float len = a.Distance( b );
		int subdivisions = Math.Clamp( (int)(len / 12f), 2, 16 );
		for ( int s = 1; s < subdivisions; s++ )
		{
			list.Add( Vector3.Lerp( a, b, s / (float)subdivisions ) );
		}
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
