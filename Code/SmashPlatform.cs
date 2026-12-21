using System;

namespace NeoSmash;

[Title( "Smash Platform" )]
public sealed class SmashPlatform : Component
{
	public sealed class PieceLink
	{
		public SmashPlatformPiece PieceA { get; set; }
		public SmashPlatformPiece PieceB { get; set; }
	}

	[Property] public Rigidbody Body { get; set; }
	[Property] public float MinimumPropImpactSpeed { get; set; } = 300;
	[Property] public float ImpulseMultiplier { get; set; } = 0.15f;
	[Property] public float MaximumKickSpeed { get; set; } = 420;

	[Property, Range( 0f, 1f ), Title( "Break Chance (0..1)" )]
	public float BreakChance { get; set; } = 0.5f;

	[Property, Range( 0f, 1f ), Title( "Chain Break Chance (0..1)" )]
	public float ChainBreakChance { get; set; } = 0.45f;

	[Property, Title( "Vertex Weld Tolerance (units)" )]
	public float NeighborPadding { get; set; } = 2.0f;

	[Property, Title( "Minimum Shared Edge Span" )]
	public float MinSharedEdgeLength { get; set; } = 6f;

	[Property, Title( "Split Cooldown (sec)" )]
	public float SplitCooldown { get; set; } = 0.15f;

	[Property, Group( "Baked Connections" ), Title( "Baked Links (Prefab Safe)" )]
	public List<PieceLink> BakedLinks { get; set; } = new();

	[Property, Group( "Baked Connections" ), Title( "Edit Pair: Piece A" )]
	public SmashPlatformPiece EditPieceA { get; set; }

	[Property, Group( "Baked Connections" ), Title( "Edit Pair: Piece B" )]
	public SmashPlatformPiece EditPieceB { get; set; }

	[Property, Group( "Debug" ), Title( "Show Connection Gizmos" )]
	public bool ShowDebugGizmos { get; set; } = true;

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

	[Button( "Bake Auto Connections", Icon = "auto_fix_high" )]
	public void BakeAutoConnections()
	{
		allPieces.Clear();
		allPieces.AddRange( Components.GetAll<SmashPlatformPiece>( FindMode.EverythingInDescendants ) );

		foreach ( var piece in allPieces )
		{
			if ( piece.IsValid() )
				piece.CacheInitialBounds();
		}

		BuildAutoAdjacencyGraph();

		BakedLinks ??= new List<PieceLink>();
		BakedLinks.Clear();

		foreach ( var kvp in faceAdjacency )
		{
			var a = kvp.Key;
			if ( !a.IsValid() ) continue;

			foreach ( var b in kvp.Value )
			{
				if ( !b.IsValid() || a.GameObject.Id.CompareTo( b.GameObject.Id ) >= 0 ) continue;
				BakedLinks.Add( new PieceLink { PieceA = a, PieceB = b } );
			}
		}

		adjacencyBuilt = true;
		Log.Info( $"[SmashPlatform] Baked {BakedLinks.Count} links for {GameObject.Name}" );
	}

	[Button( "Toggle Link (Edit Piece A <-> B)", Icon = "link" )]
	public void ToggleEditPairLink()
	{
		if ( !EditPieceA.IsValid() || !EditPieceB.IsValid() || EditPieceA == EditPieceB )
		{
			Log.Warning( "[SmashPlatform] Assign two different pieces to Edit Piece A and Edit Piece B first." );
			return;
		}

		if ( BakedLinks is null || BakedLinks.Count == 0 )
		{
			BakeAutoConnections();
		}

		var existing = BakedLinks.FirstOrDefault( l =>
			l is not null &&
			((l.PieceA == EditPieceA && l.PieceB == EditPieceB) ||
			 (l.PieceA == EditPieceB && l.PieceB == EditPieceA)) );

		if ( existing is not null )
		{
			BakedLinks.Remove( existing );
			Log.Info( $"[SmashPlatform] Removed link: {EditPieceA.GameObject.Name} <-> {EditPieceB.GameObject.Name}" );
		}
		else
		{
			BakedLinks.Add( new PieceLink { PieceA = EditPieceA, PieceB = EditPieceB } );
			Log.Info( $"[SmashPlatform] Added link: {EditPieceA.GameObject.Name} <-> {EditPieceB.GameObject.Name}" );
		}

		adjacencyBuilt = false;
		EnsureAdjacencyBuilt();
	}

	[Button( "Clear Baked Links", Icon = "delete_sweep" )]
	public void ClearBakedLinks()
	{
		BakedLinks?.Clear();
		adjacencyBuilt = false;
		Log.Info( $"[SmashPlatform] Cleared baked links on {GameObject.Name}" );
	}

	private void RefreshEditorAdjacency()
	{
		var pieces = Components.GetAll<SmashPlatformPiece>( FindMode.EverythingInDescendants ).ToList();
		if ( pieces.Count == 0 ) return;

		if ( !Game.IsPlaying )
		{
			allPieces.Clear();
			allPieces.AddRange( pieces );
			adjacencyBuilt = false;
		}
		EnsureAdjacencyBuilt();
	}

	internal void DrawPieceNeighborhoodGizmos( SmashPlatformPiece selectedPiece )
	{
		if ( !selectedPiece.IsValid() ) return;

		RefreshEditorAdjacency();
		Gizmo.Transform = global::Transform.Zero;

		var centerA = selectedPiece.GetWorldPieceBounds().Center;
		Gizmo.Draw.Color = Color.Yellow;
		Gizmo.Draw.SolidSphere( centerA, 5f );

		if ( !faceAdjacency.TryGetValue( selectedPiece, out var neighbors ) ) return;

		foreach ( var neighbor in neighbors )
		{
			if ( !neighbor.IsValid() ) continue;

			var nBounds = neighbor.GetWorldPieceBounds();
			var centerB = nBounds.Center;

			Gizmo.Draw.Color = Color.Cyan;
			Gizmo.Draw.LineThickness = 3f;
			Gizmo.Draw.Line( centerA, centerB );
			Gizmo.Draw.SolidSphere( centerB, 4f );

			Gizmo.Draw.Color = Color.Cyan.WithAlpha( 0.7f );
			Gizmo.Draw.LineThickness = 1.5f;
			Gizmo.Draw.LineBBox( nBounds );
		}
	}

	protected override void DrawGizmos()
	{
		if ( !ShowDebugGizmos || !Gizmo.IsSelected ) return;

		var pieces = Components.GetAll<SmashPlatformPiece>( FindMode.EverythingInDescendants ).ToList();
		if ( pieces.Count == 0 ) return;

		RefreshEditorAdjacency();

		Gizmo.Transform = global::Transform.Zero;
		bool usingBaked = BakedLinks is not null && BakedLinks.Count > 0;

		foreach ( var kvp in faceAdjacency )
		{
			var a = kvp.Key;
			if ( !a.IsValid() ) continue;

			var centerA = a.GetWorldPieceBounds().Center;
			int neighborCount = kvp.Value.Count( n => n.IsValid() );

			Gizmo.Draw.Color = neighborCount > 0 ? Color.Green : Color.Red;
			Gizmo.Draw.SolidSphere( centerA, 3.5f );

			foreach ( var b in kvp.Value )
			{
				if ( !b.IsValid() || a.GameObject.Id.CompareTo( b.GameObject.Id ) >= 0 ) continue;

				var centerB = b.GetWorldPieceBounds().Center;
				Gizmo.Draw.Color = usingBaked ? Color.Cyan : Color.Green;
				Gizmo.Draw.LineThickness = 2.5f;
				Gizmo.Draw.Line( centerA, centerB );
			}
		}

		if ( EditPieceA.IsValid() )
		{
			Gizmo.Draw.Color = Color.Yellow;
			Gizmo.Draw.SolidSphere( EditPieceA.GetWorldPieceBounds().Center, 5f );
		}
		if ( EditPieceB.IsValid() )
		{
			Gizmo.Draw.Color = Color.Orange;
			Gizmo.Draw.SolidSphere( EditPieceB.GetWorldPieceBounds().Center, 5f );
		}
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

		if ( BakedLinks is not null && BakedLinks.Count > 0 )
		{
			LoadBakedAdjacencyGraph();
		}
		else
		{
			BuildAutoAdjacencyGraph();
		}
	}

	private void LoadBakedAdjacencyGraph()
	{
		faceAdjacency.Clear();
		foreach ( var p in allPieces )
		{
			if ( p.IsValid() )
				faceAdjacency[p] = new HashSet<SmashPlatformPiece>();
		}

		foreach ( var link in BakedLinks )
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

	private void BuildAutoAdjacencyGraph()
	{
		faceAdjacency.Clear();
		var vertCache = new Dictionary<SmashPlatformPiece, List<Vector3>>();
		var colCache = new Dictionary<SmashPlatformPiece, List<Collider>>();

		foreach ( var p in allPieces )
		{
			if ( p.IsValid() )
			{
				faceAdjacency[p] = new HashSet<SmashPlatformPiece>();
				vertCache[p] = DeduplicatePoints( p.GetMeshVerticesWorld(), 0.25f );
				colCache[p] = p.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants )
					.Where( c => c.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() == p )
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

		float weldTolSq = MathF.Pow( Math.Max( 0.5f, NeighborPadding ), 2f );
		float minSpanSq = MathF.Pow( Math.Max( 2f, MinSharedEdgeLength ), 2f );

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

				if ( !a.InitialLocalBounds.Grow( NeighborPadding + 2f ).Overlaps( b.InitialLocalBounds ) )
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
					if ( AreInitialFaceNeighborsByBBox( a.InitialLocalBounds, b.InitialLocalBounds ) )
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

	private bool AreInitialFaceNeighborsByBBox( BBox localA, BBox localB )
	{
		var pad = Math.Max( 1f, NeighborPadding );
		var minContact = Math.Max( 1f, MinSharedEdgeLength );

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
