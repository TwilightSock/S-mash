using System;

namespace NeoSmash;

internal sealed class PlatformGraph
{
	private readonly Dictionary<PlatformPiece, HashSet<PlatformPiece>> faceAdjacency = new();

	internal IReadOnlyDictionary<PlatformPiece, HashSet<PlatformPiece>> Neighbors => faceAdjacency;

	internal void LoadBaked( IReadOnlyList<PlatformPiece> allPieces, IReadOnlyList<BreakablePlatform.PieceLink> bakedLinks )
	{
		faceAdjacency.Clear();
		foreach ( var p in allPieces )
		{
			if ( p.IsValid() )
				faceAdjacency[p] = new HashSet<PlatformPiece>();
		}

		if ( bakedLinks is not null )
		{
			foreach ( var link in bakedLinks )
			{
				if ( link is null || !link.PieceA.IsValid() || !link.PieceB.IsValid() || link.PieceA == link.PieceB )
					continue;

				if ( faceAdjacency.ContainsKey( link.PieceA ) && faceAdjacency.ContainsKey( link.PieceB ) )
				{
					faceAdjacency[link.PieceA].Add( link.PieceB );
					faceAdjacency[link.PieceB].Add( link.PieceA );
				}
			}
		}

		foreach ( var p in allPieces )
		{
			if ( !p.IsValid() || p.ManualNeighbors is null ) continue;
			foreach ( var m in p.ManualNeighbors )
			{
				if ( m.IsValid() && m != p && faceAdjacency.ContainsKey( m ) )
				{
					faceAdjacency[p].Add( m );
					faceAdjacency[m].Add( p );
				}
			}
		}
	}

	internal void BuildAutomatic( IReadOnlyList<PlatformPiece> allPieces, float neighborPadding, float minSharedEdgeLength )
	{
		faceAdjacency.Clear();
		var vertCache = new Dictionary<PlatformPiece, List<Vector3>>();
		var colCache = new Dictionary<PlatformPiece, List<Collider>>();

		foreach ( var p in allPieces )
		{
			if ( p.IsValid() )
			{
				faceAdjacency[p] = new HashSet<PlatformPiece>();
				vertCache[p] = DeduplicatePoints( p.GetMeshVerticesWorld(), 0.25f );
				colCache[p] = p.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants )
					.Where( c => c.Components.GetInAncestorsOrSelf<PlatformPiece>() == p )
					.ToList();
			}
		}

		foreach ( var p in allPieces )
		{
			if ( !p.IsValid() || p.ManualNeighbors is null ) continue;
			foreach ( var m in p.ManualNeighbors )
			{
				if ( m.IsValid() && m != p && faceAdjacency.ContainsKey( m ) )
				{
					faceAdjacency[p].Add( m );
					faceAdjacency[m].Add( p );
				}
			}
		}

		float weldTolSq = MathF.Pow( Math.Max( 0.5f, neighborPadding ), 2f );
		float minSpanSq = MathF.Pow( Math.Max( 2f, minSharedEdgeLength ), 2f );

		for ( int i = 0; i < allPieces.Count; i++ )
		{
			var a = allPieces[i];
			if ( !a.IsValid() ) continue;

			var vertsA = vertCache[a];
			var colsA = colCache[a];

			for ( int j = i + 1; j < allPieces.Count; j++ )
			{
				var b = allPieces[j];
				if ( !b.IsValid() ) continue;

				if ( !a.InitialLocalBounds.Grow( neighborPadding + 2f ).Overlaps( b.InitialLocalBounds ) )
					continue;

				var vertsB = vertCache[b];
				var colsB = colCache[b];

				if ( vertsA.Count >= 3 && vertsB.Count >= 3 )
				{
					var sharedPoints = new List<Vector3>();

					CollectContactVertices( vertsA, vertsB, colsB, weldTolSq, sharedPoints );
					CollectContactVertices( vertsB, vertsA, colsA, weldTolSq, sharedPoints );

					var uniqueShared = DeduplicatePoints( sharedPoints, 0.5f );

					if ( uniqueShared.Count >= 3 && HasRealFaceContact( uniqueShared, minSpanSq ) )
					{
						faceAdjacency[a].Add( b );
						faceAdjacency[b].Add( a );
					}
				}
				else
				{
					if ( AreInitialFaceNeighborsByBBox( a.InitialLocalBounds, b.InitialLocalBounds, neighborPadding, minSharedEdgeLength ) )
					{
						faceAdjacency[a].Add( b );
						faceAdjacency[b].Add( a );
					}
				}
			}
		}
	}

	private static void CollectContactVertices(
		List<Vector3> sourceVerts,
		List<Vector3> targetVerts,
		List<Collider> targetCols,
		float weldTolSq,
		List<Vector3> outContacts )
	{
		foreach ( var va in sourceVerts )
		{
			bool matched = false;

			foreach ( var vb in targetVerts )
			{
				if ( va.DistanceSquared( vb ) <= weldTolSq )
				{
					outContacts.Add( (va + vb) * 0.5f );
					matched = true;
					break;
				}
			}

			if ( matched ) continue;

			foreach ( var col in targetCols )
			{
				var closest = col.FindClosestPoint( va );
				if ( closest.DistanceSquared( va ) <= weldTolSq )
				{
					outContacts.Add( (va + closest) * 0.5f );
					break;
				}
			}
		}
	}

	private static List<Vector3> DeduplicatePoints( List<Vector3> raw, float eps )
	{
		var result = new List<Vector3>();
		float epsSq = eps * eps;
		foreach ( var p in raw )
		{
			bool exists = false;
			foreach ( var existing in result )
			{
				if ( existing.DistanceSquared( p ) <= epsSq )
				{
					exists = true;
					break;
				}
			}
			if ( !exists ) result.Add( p );
		}
		return result;
	}

	private static bool AreInitialFaceNeighborsByBBox( BBox localA, BBox localB, float neighborPadding, float minSharedEdgeLength )
	{
		var pad = Math.Max( 1f, neighborPadding );
		var minContact = Math.Max( 1f, minSharedEdgeLength );

		if ( !localA.Grow( pad ).Overlaps( localB ) )
			return false;

		float overlapX = MathF.Min( localA.Maxs.x, localB.Maxs.x ) - MathF.Max( localA.Mins.x, localB.Mins.x );
		float overlapY = MathF.Min( localA.Maxs.y, localB.Maxs.y ) - MathF.Max( localA.Mins.y, localB.Mins.y );
		float overlapZ = MathF.Min( localA.Maxs.z, localB.Maxs.z ) - MathF.Max( localA.Mins.z, localB.Mins.z );

		float minSizeX = MathF.Min( localA.Size.x, localB.Size.x );
		float minSizeY = MathF.Min( localA.Size.y, localB.Size.y );
		float minSizeZ = MathF.Min( localA.Size.z, localB.Size.z );

		float reqX = MathF.Min( minContact, MathF.Max( 0.5f, minSizeX * 0.4f ) );
		float reqY = MathF.Min( minContact, MathF.Max( 0.5f, minSizeY * 0.4f ) );
		float reqZ = MathF.Min( minContact, MathF.Max( 0.5f, minSizeZ * 0.4f ) );

		int significantAxes = 0;
		if ( overlapX >= reqX ) significantAxes++;
		if ( overlapY >= reqY ) significantAxes++;
		if ( overlapZ >= reqZ ) significantAxes++;

		return significantAxes >= 2;
	}

	private static bool HasRealFaceContact( List<Vector3> pts, float minSpanSq )
	{
		if ( pts.Count < 3 ) return false;

		Vector3 p1 = pts[0];
		Vector3 p2 = pts[0];
		float bestDistSq = 0f;

		for ( int i = 0; i < pts.Count; i++ )
		{
			for ( int j = i + 1; j < pts.Count; j++ )
			{
				float dSq = pts[i].DistanceSquared( pts[j] );
				if ( dSq > bestDistSq )
				{
					bestDistSq = dSq;
					p1 = pts[i];
					p2 = pts[j];
				}
			}
		}

		if ( bestDistSq < minSpanSq ) return false;

		var lineDir = (p2 - p1).Normal;

		float maxPerpSq = 0f;
		foreach ( var pt in pts )
		{
			var v = pt - p1;
			var proj = lineDir * Vector3.Dot( v, lineDir );
			float perpSq = (v - proj).LengthSquared;
			if ( perpSq > maxPerpSq )
			{
				maxPerpSq = perpSq;
			}
		}

		return maxPerpSq >= minSpanSq;
	}
}
