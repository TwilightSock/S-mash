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

	[Property, Range( 0f, 1f ), Title( "Chain Break Chance (0..1)" )]
	public float ChainBreakChance { get; set; } = 0.45f;

	[Property, Title( "Contact Tolerance (units)" )]
	public float NeighborPadding { get; set; } = 4f;

	[Property, Title( "Minimum Shared Edge Span" )]
	public float MinSharedEdgeLength { get; set; } = 6f;

	[Property, Title( "Split Cooldown (sec)" )]
	public float SplitCooldown { get; set; } = 0.15f;

	private Transform home;
	private readonly List<SmashPlatformPiece> allPieces = new();
	private readonly Dictionary<SmashPlatformPiece, TimeSince> lastSplitTime = new();
	private readonly Dictionary<SmashPlatformPiece, HashSet<SmashPlatformPiece>> faceAdjacency = new();
	private bool adjacencyBuilt;

	protected override void OnAwake()
	{
		Body ??= Components.Get<Rigidbody>();
		home = WorldTransform;

		allPieces.Clear();
		allPieces.AddRange( Components.GetAll<SmashPlatformPiece>( FindMode.EverythingInDescendants ) );
	}

	protected override void OnStart()
	{
		EnsureAdjacencyBuilt();
	}

	private void EnsureAdjacencyBuilt()
	{
		if ( adjacencyBuilt ) return;
		adjacencyBuilt = true;

		foreach ( var piece in allPieces )
		{
			if ( piece.IsValid() )
				piece.CacheInitialBounds();
		}

		BuildFaceAdjacencyGraph();
	}

	private void BuildFaceAdjacencyGraph()
	{
		faceAdjacency.Clear();
		var sampleCache = new Dictionary<SmashPlatformPiece, List<Vector3>>();

		foreach ( var p in allPieces )
		{
			if ( p.IsValid() )
			{
				faceAdjacency[p] = new HashSet<SmashPlatformPiece>();
				sampleCache[p] = p.GetDenseSurfacePoints();
			}
		}

		float maxGapSq = MathF.Pow( Math.Max( 1.5f, NeighborPadding ), 2f );
		float minSpanSq = MathF.Pow( Math.Max( 3f, MinSharedEdgeLength ), 2f );

		for ( int i = 0; i < allPieces.Count; i++ )
		{
			var a = allPieces[i];
			if ( !a.IsValid() ) continue;

			var ptsA = sampleCache[a];
			var colsA = a.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants )
				.Where( c => c.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() == a )
				.ToList();

			for ( int j = i + 1; j < allPieces.Count; j++ )
			{
				var b = allPieces[j];
				if ( !b.IsValid() ) continue;

				if ( !a.InitialLocalBounds.Grow( NeighborPadding + 2f ).Overlaps( b.InitialLocalBounds ) )
					continue;

				var ptsB = sampleCache[b];
				var colsB = b.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants )
					.Where( c => c.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() == b )
					.ToList();

				var contactPoints = new List<Vector3>();

				foreach ( var pt in ptsA )
				{
					if ( IsPointTouchingPiece( pt, colsB, ptsB, maxGapSq ) )
						contactPoints.Add( pt );
				}

				foreach ( var pt in ptsB )
				{
					if ( IsPointTouchingPiece( pt, colsA, ptsA, maxGapSq ) )
						contactPoints.Add( pt );
				}

				if ( HasRealFaceContact( contactPoints, minSpanSq ) )
				{
					faceAdjacency[a].Add( b );
					faceAdjacency[b].Add( a );
				}
			}
		}
	}

	private static bool IsPointTouchingPiece( Vector3 pt, List<Collider> targetCols, List<Vector3> targetPts, float maxGapSq )
	{
		if ( targetCols.Count > 0 )
		{
			foreach ( var col in targetCols )
			{
				if ( col.FindClosestPoint( pt ).DistanceSquared( pt ) <= maxGapSq )
					return true;
			}
			return false;
		}

		foreach ( var t in targetPts )
		{
			if ( t.DistanceSquared( pt ) <= maxGapSq )
				return true;
		}
		return false;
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

	private bool AreFaceNeighbors( SmashPlatformPiece a, SmashPlatformPiece b )
	{
		EnsureAdjacencyBuilt();
		return faceAdjacency.TryGetValue( a, out var set ) && set.Contains( b );
	}

	internal void ResetPlatform()
	{
		lastSplitTime.Clear();

		foreach ( var piece in allPieces )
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

	internal void OnHit( Vector3 impulse, GameObject hitObject = null, bool applyBaseImpulse = true, Vector3? hitPoint = null )
	{
		if ( !Body.IsValid() ) return;

		EnsureAdjacencyBuilt();

		var hitPiece = hitObject.IsValid() ? hitObject.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() : null;

		if ( hitPiece.IsValid() && hitPiece.IsDetached && hitPiece.ParentPlatform == this )
		{
			var root = hitPiece.GroupRoot.IsValid() ? hitPiece.GroupRoot : hitPiece;
			var islandRb = root.Components.Get<Rigidbody>();
			if ( islandRb.IsValid() && applyBaseImpulse && ImpulseMultiplier > 0 )
			{
				islandRb.MotionEnabled = true;
				var kick = (impulse * ImpulseMultiplier).ClampLength( islandRb.Mass * MaximumKickSpeed );
				islandRb.ApplyImpulse( kick );
			}
		}
		else
		{
			Body.MotionEnabled = true;
			if ( applyBaseImpulse && ImpulseMultiplier > 0 )
			{
				var kick = (impulse * ImpulseMultiplier).ClampLength( Body.Mass * MaximumKickSpeed );
				Body.ApplyImpulse( kick );
			}
		}

		if ( !Networking.IsHost || !hitPiece.IsValid() || hitPiece.ParentPlatform != this ) return;

		var currentCluster = GetCurrentPhysicsIsland( hitPiece );
		if ( currentCluster.Count <= 1 ) return;

		if ( hitPoint.HasValue )
		{
			var closest = FindClosestPieceInCluster( currentCluster, hitPoint.Value );
			if ( closest.IsValid() )
			{
				hitPiece = closest;
			}
		}

		var islandKey = GetIslandKey( hitPiece );
		if ( SplitCooldown > 0f && lastSplitTime.TryGetValue( islandKey, out var sinceSplit ) && sinceSplit < SplitCooldown )
			return;

		if ( Game.Random.Float( 0f, 1f ) <= BreakChance )
		{
			SplitIsland( currentCluster, hitPiece, impulse );
		}
	}

	private SmashPlatformPiece FindClosestPieceInCluster( List<SmashPlatformPiece> cluster, Vector3 point )
	{
		SmashPlatformPiece best = null;
		float bestDistSq = float.MaxValue;

		foreach ( var piece in cluster )
		{
			if ( !piece.IsValid() ) continue;

			var bounds = piece.GetWorldPieceBounds();
			var closestPoint = bounds.ClosestPoint( point );
			float distSq = closestPoint.DistanceSquared( point );

			if ( distSq < bestDistSq )
			{
				bestDistSq = distSq;
				best = piece;
			}
		}

		return best;
	}

	private SmashPlatformPiece GetIslandKey( SmashPlatformPiece piece )
	{
		if ( !piece.IsDetached )
		{
			return allPieces.FirstOrDefault( p => p.IsValid() && !p.IsDetached ) ?? piece;
		}
		return piece.GroupRoot.IsValid() ? piece.GroupRoot : piece;
	}

	private List<SmashPlatformPiece> GetCurrentPhysicsIsland( SmashPlatformPiece hitPiece )
	{
		if ( !hitPiece.IsDetached )
		{
			return allPieces.Where( p => p.IsValid() && !p.IsDetached ).ToList();
		}

		var islandRoot = hitPiece.GroupRoot.IsValid() ? hitPiece.GroupRoot : hitPiece;

		var island = new List<SmashPlatformPiece>();
		if ( islandRoot.IsValid() ) island.Add( islandRoot );

		foreach ( var p in allPieces )
		{
			if ( p.IsValid() && p.IsDetached && p != islandRoot && p.GroupRoot == islandRoot )
			{
				island.Add( p );
			}
		}

		return island;
	}

	private void SplitIsland( List<SmashPlatformPiece> islandPieces, SmashPlatformPiece startPiece, Vector3 impulse )
	{
		bool isMainPlatform = !startPiece.IsDetached;

		var toDetach = new List<SmashPlatformPiece> { startPiece };
		var visited = new HashSet<SmashPlatformPiece> { startPiece };
		var queue = new Queue<SmashPlatformPiece>();
		queue.Enqueue( startPiece );

		while ( queue.Count > 0 )
		{
			if ( toDetach.Count >= islandPieces.Count - 1 )
				break;

			var current = queue.Dequeue();
			var neighbors = islandPieces
				.Where( c => !visited.Contains( c ) && AreFaceNeighbors( current, c ) )
				.OrderBy( _ => Game.Random.Int( 0, 10000 ) )
				.ToList();

			foreach ( var candidate in neighbors )
			{
				if ( toDetach.Count >= islandPieces.Count - 1 )
					break;

				visited.Add( candidate );
				if ( ChainBreakChance > 0f && Game.Random.Float( 0f, 1f ) <= ChainBreakChance )
				{
					toDetach.Add( candidate );
					queue.Enqueue( candidate );
				}
			}
		}

		var remaining = islandPieces.Where( p => !toDetach.Contains( p ) ).ToList();
		var remainingClusters = FindConnectedClusters( remaining );

		var stayCluster = remainingClusters.OrderByDescending( c => c.Count ).First();
		var extraIslands = remainingClusters.Where( c => c != stayCluster ).ToList();

		if ( !isMainPlatform )
		{
			var oldRoot = startPiece.GroupRoot;
			if ( oldRoot.IsValid() && stayCluster.Contains( oldRoot ) )
			{
				stayCluster.Remove( oldRoot );
				stayCluster.Insert( 0, oldRoot );
			}
			RebuildDetachedIsland( stayCluster );
		}

		SpawnMergedChunk( toDetach, impulse );

		foreach ( var extra in extraIslands )
		{
			SpawnMergedChunk( extra, impulse * 0.5f );
		}

		MarkIslandCooldown( stayCluster );
		MarkIslandCooldown( toDetach );
		foreach ( var extra in extraIslands )
		{
			MarkIslandCooldown( extra );
		}
	}

	private void MarkIslandCooldown( List<SmashPlatformPiece> cluster )
	{
		if ( cluster.Count == 0 ) return;
		var key = GetIslandKey( cluster[0] );
		if ( key.IsValid() )
		{
			lastSplitTime[key] = 0;
		}
	}

	private void RebuildDetachedIsland( List<SmashPlatformPiece> stayCluster )
	{
		if ( stayCluster.Count == 0 ) return;

		var newRoot = stayCluster[0];
		var followers = stayCluster.Skip( 1 ).ToList();
		newRoot.FormDetachedGroup( followers, Vector3.Zero );
	}

	private void SpawnMergedChunk( List<SmashPlatformPiece> cluster, Vector3 impulse )
	{
		if ( cluster.Count == 0 ) return;

		var detachImpulse = (impulse * ImpulseMultiplier * 0.5f) + Vector3.Random * 80f;
		var rootPiece = cluster[0];
		var followers = cluster.Skip( 1 ).ToList();
		rootPiece.FormDetachedGroup( followers, detachImpulse );
	}

	private List<List<SmashPlatformPiece>> FindConnectedClusters( List<SmashPlatformPiece> pool )
	{
		var clusters = new List<List<SmashPlatformPiece>>();
		var visited = new HashSet<SmashPlatformPiece>();

		foreach ( var start in pool )
		{
			if ( visited.Contains( start ) ) continue;

			var cluster = new List<SmashPlatformPiece>();
			var queue = new Queue<SmashPlatformPiece>();
			visited.Add( start );
			queue.Enqueue( start );

			while ( queue.Count > 0 )
			{
				var curr = queue.Dequeue();
				cluster.Add( curr );

				foreach ( var next in pool )
				{
					if ( visited.Contains( next ) ) continue;
					if ( AreFaceNeighbors( curr, next ) )
					{
						visited.Add( next );
						queue.Enqueue( next );
					}
				}
			}

			clusters.Add( cluster );
		}

		return clusters;
	}

	internal void Push( Vector3 impulse ) => OnHit( impulse, null, true );
}
