using System;

namespace NeoSmash;

[Title( "Smash Platform" )]
public sealed class BreakablePlatform : Component, IRoundReset
{
	public sealed class PieceLink
	{
		public PlatformPiece PieceA { get; set; }
		public PlatformPiece PieceB { get; set; }

		internal bool Connects( PlatformPiece a, PlatformPiece b )
			=> (PieceA == a && PieceB == b) || (PieceA == b && PieceB == a);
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

	[Property, Group( "Baked Connections" ), Title( "Use Only Manual / Baked Links" )]
	public bool UseBakedLinksOnly { get; set; } = false;

	[Property, Group( "Baked Connections" ), Title( "Filter 1: Source Piece Name" )]
	public string SearchPieceName { get; set; } = "";

	[Property, Group( "Baked Connections" ), Title( "Filter 2: Target Piece Names List" )]
	public List<string> SearchTargetNames { get; set; } = new();

	[Property, Group( "Baked Connections" ), Title( "Search Results (Matching Links)" )]
	public List<PieceLink> FilteredLinks { get; set; } = new();

	[Property, Group( "Baked Connections" ), Title( "Baked Links (Prefab Safe)" )]
	public List<PieceLink> BakedLinks { get; set; } = new();

	[Property, Group( "Baked Connections" ), Title( "Edit Pair: Piece A" )]
	public PlatformPiece EditPieceA { get; set; }

	[Property, Group( "Baked Connections" ), Title( "Edit Pair: Piece B" )]
	public PlatformPiece EditPieceB { get; set; }

	[Property, Group( "Debug" ), Title( "Show Connection Gizmos" )]
	public bool ShowDebugGizmos { get; set; } = true;

	private Transform home;
	private readonly List<PlatformPiece> allPieces = new();
	private readonly Dictionary<PlatformPiece, TimeSince> lastSplitTime = new();
	private readonly PlatformGraph graph = new();
	private bool adjacencyBuilt;
	private PlatformAuthoring authoring;
	private PlatformAuthoring Authoring => authoring ??= new( this );
	internal PlatformGraph Graph => graph;
	internal IReadOnlyList<PlatformPiece> Pieces => allPieces;
	internal void InvalidateAdjacency() => adjacencyBuilt = false;

	protected override void OnAwake()
	{
		Body ??= Components.Get<Rigidbody>();
		home = WorldTransform;

		RefreshPieces();
		UpdateRemainingMass();
	}

	internal void RefreshPieces()
	{
		allPieces.Clear();
		allPieces.AddRange( Components.GetAll<PlatformPiece>( FindMode.EverythingInDescendants ) );
		InvalidateAdjacency();
	}

	protected override void OnStart()
	{
		EnsureAdjacencyBuilt();
		UpdateRemainingMass();
	}

	internal void UpdateRemainingMass()
	{
		if ( !Body.IsValid() ) return;
		float remainingMass = allPieces
			.Where( p => p.IsValid() && !p.IsDetached )
			.Sum( p => MathF.Max( 10f, p.PieceMass ) );

		if ( remainingMass > 0f )
		{
			Body.MassOverride = remainingMass;
			Body.LinearDamping = 0.25f;
			Body.AngularDamping = 0.5f;
		}
	}

	[Button( "Find Links For Filters", Icon = "search" )]
	public void UpdateSearchFilter() => Authoring.UpdateSearchFilter();

	[Button( "Link Filter 1 -> All Filter 2", Icon = "add_link" )]
	public void LinkFilter1ToFilter2() => Authoring.LinkFilter1ToFilter2();

	[Button( "Keep Only Filter 1 -> Filter 2 (Isolate)", Icon = "filter_alt" )]
	public void KeepOnlyFilteredLinksForSource() => Authoring.KeepOnlyFilteredLinksForSource();

	[Button( "Remove Found Links", Icon = "link_off" )]
	public void RemoveFilteredLinks() => Authoring.RemoveFilteredLinks();

	[Button( "Bake Auto Connections", Icon = "auto_fix_high" )]
	public void BakeAutoConnections() => Authoring.BakeAutoConnections();

	[Button( "Toggle Link (Edit Piece A <-> B)", Icon = "link" )]
	public void ToggleEditPairLink() => Authoring.ToggleEditPairLink();

	[Button( "Clear All Links (Start Fresh)", Icon = "delete_sweep" )]
	public void ClearBakedLinks() => Authoring.ClearBakedLinks();

	internal void DrawPieceNeighborhoodGizmos( PlatformPiece piece ) => Authoring.DrawPieceNeighborhoodGizmos( piece );

	protected override void DrawGizmos() => Authoring.DrawGizmos();

	internal void EnsureAdjacencyBuilt()
	{
		if ( adjacencyBuilt ) return;
		adjacencyBuilt = true;

		foreach ( var piece in allPieces )
		{
			if ( piece.IsValid() )
				piece.CacheInitialBounds();
		}

		bool hasManualPieceNeighbors = allPieces.Any( p => p.IsValid() && p.ManualNeighbors is not null && p.ManualNeighbors.Count > 0 );

		if ( UseBakedLinksOnly || (BakedLinks is not null && BakedLinks.Count > 0) || hasManualPieceNeighbors )
		{
			graph.LoadBaked( allPieces, BakedLinks );
		}
		else
		{
			graph.BuildAutomatic( allPieces, NeighborPadding, MinSharedEdgeLength );
		}
	}

	private bool AreFaceNeighbors( PlatformPiece a, PlatformPiece b )
	{
		EnsureAdjacencyBuilt();
		return graph.Neighbors.TryGetValue( a, out var set ) && set.Contains( b );
	}

	void IRoundReset.ResetForRound()
	{
		lastSplitTime.Clear();

		foreach ( var piece in allPieces )
		{
			if ( piece.IsValid() )
				piece.ResetPiece();
		}

		UpdateRemainingMass();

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

		var hitPiece = hitObject.IsValid() ? hitObject.Components.GetInAncestorsOrSelf<PlatformPiece>() : null;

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

	private PlatformPiece FindClosestPieceInCluster( List<PlatformPiece> cluster, Vector3 point )
	{
		PlatformPiece best = null;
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

	private PlatformPiece GetIslandKey( PlatformPiece piece )
	{
		if ( !piece.IsDetached )
		{
			return allPieces.FirstOrDefault( p => p.IsValid() && !p.IsDetached ) ?? piece;
		}
		return piece.GroupRoot.IsValid() ? piece.GroupRoot : piece;
	}

	private List<PlatformPiece> GetCurrentPhysicsIsland( PlatformPiece hitPiece )
	{
		if ( !hitPiece.IsDetached )
		{
			return allPieces.Where( p => p.IsValid() && !p.IsDetached ).ToList();
		}

		var islandRoot = hitPiece.GroupRoot.IsValid() ? hitPiece.GroupRoot : hitPiece;

		var island = new List<PlatformPiece>();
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

	private void SplitIsland( List<PlatformPiece> islandPieces, PlatformPiece startPiece, Vector3 impulse )
	{
		bool isMainPlatform = !startPiece.IsDetached;

		var toDetach = new List<PlatformPiece> { startPiece };
		var visited = new HashSet<PlatformPiece> { startPiece };
		var queue = new Queue<PlatformPiece>();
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

	private void MarkIslandCooldown( List<PlatformPiece> cluster )
	{
		if ( cluster.Count == 0 ) return;
		var key = GetIslandKey( cluster[0] );
		if ( key.IsValid() )
		{
			lastSplitTime[key] = 0;
		}
	}

	private void RebuildDetachedIsland( List<PlatformPiece> stayCluster )
	{
		if ( stayCluster.Count == 0 ) return;

		var newRoot = stayCluster[0];
		var followers = stayCluster.Skip( 1 ).ToList();
		newRoot.FormDetachedGroup( followers, Vector3.Zero );
	}

	private void SpawnMergedChunk( List<PlatformPiece> cluster, Vector3 impulse )
	{
		if ( cluster.Count == 0 ) return;

		var detachImpulse = (impulse * ImpulseMultiplier * 0.5f) + Vector3.Random * 80f;
		var rootPiece = cluster[0];
		var followers = cluster.Skip( 1 ).ToList();
		rootPiece.FormDetachedGroup( followers, detachImpulse );
	}

	private List<List<PlatformPiece>> FindConnectedClusters( List<PlatformPiece> pool )
	{
		var clusters = new List<List<PlatformPiece>>();
		var visited = new HashSet<PlatformPiece>();

		foreach ( var start in pool )
		{
			if ( visited.Contains( start ) ) continue;

			var cluster = new List<PlatformPiece>();
			var queue = new Queue<PlatformPiece>();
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
