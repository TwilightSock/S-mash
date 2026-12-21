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

	[Property, Title( "Neighbor Search Padding" )]
	public float NeighborPadding { get; set; } = 8f;

	[Property, Title( "Minimum Shared Edge Contact" )]
	public float MinSharedEdgeLength { get; set; } = 4f;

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
		foreach ( var p in allPieces )
		{
			if ( p.IsValid() )
				faceAdjacency[p] = new HashSet<SmashPlatformPiece>();
		}

		for ( int i = 0; i < allPieces.Count; i++ )
		{
			var a = allPieces[i];
			if ( !a.IsValid() ) continue;

			for ( int j = i + 1; j < allPieces.Count; j++ )
			{
				var b = allPieces[j];
				if ( !b.IsValid() ) continue;

				if ( AreInitialFaceNeighbors( a.InitialLocalBounds, b.InitialLocalBounds ) )
				{
					faceAdjacency[a].Add( b );
					faceAdjacency[b].Add( a );
				}
			}
		}
	}

	private bool AreInitialFaceNeighbors( BBox localA, BBox localB )
	{
		var pad = Math.Max( 1f, NeighborPadding );
		var minContact = Math.Max( 1f, MinSharedEdgeLength );

		if ( !localA.Grow( pad ).Overlaps( localB ) )
			return false;

		float overlapX = MathF.Min( localA.Maxs.x, localB.Maxs.x ) - MathF.Max( localA.Mins.x, localB.Mins.x );
		float overlapY = MathF.Min( localA.Maxs.y, localB.Maxs.y ) - MathF.Max( localA.Mins.y, localB.Mins.y );
		float overlapZ = MathF.Min( localA.Maxs.z, localB.Maxs.z ) - MathF.Max( localA.Mins.z, localB.Mins.z );

		// Динамически адаптируем порог перекрытия к реальным размерам кусков,
		// чтобы тонкие платформы (высота меньше 12 юнитов) не считались несвязанными!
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

			var bounds = GetRawPieceBounds( piece );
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

	private BBox GetRawPieceBounds( SmashPlatformPiece piece )
	{
		var box = BBox.FromPositionAndSize( piece.WorldPosition, 1f );
		bool found = false;

		foreach ( var col in piece.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( col.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
				continue;

			var b = col.GetWorldBounds();
			box = found ? box.AddBBox( b ) : b;
			found = true;
		}

		if ( found ) return box;

		foreach ( var ren in piece.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( ren.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
				continue;

			var b = ren.Bounds;
			box = found ? box.AddBBox( b ) : b;
			found = true;
		}

		if ( found ) return box;

		foreach ( var mesh in piece.Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( mesh.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
				continue;

			var b = mesh.Model is not null ? mesh.Model.Bounds.Transform( mesh.WorldTransform ) : mesh.GameObject.GetBounds();
			box = found ? box.AddBBox( b ) : b;
			found = true;
		}

		return found ? box : BBox.FromPositionAndSize( piece.WorldPosition, 32f );
	}

	internal void Push( Vector3 impulse ) => OnHit( impulse, null, true );
}
