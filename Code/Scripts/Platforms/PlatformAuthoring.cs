using System;
using PieceLink = NeoSmash.BreakablePlatform.PieceLink;

namespace NeoSmash;

internal sealed class PlatformAuthoring( BreakablePlatform platform )
{
	private string lastFilterSignature;

	private List<PlatformPiece> FindPiecesByQuery( string rawQuery )
	{
		var query = (rawQuery ?? "").Trim();
		if ( string.IsNullOrEmpty( query ) ) return new List<PlatformPiece>();

		var exact = platform.Pieces
			.Where( p => p.IsValid() && p.GameObject.Name.Equals( query, StringComparison.OrdinalIgnoreCase ) )
			.ToList();

		if ( exact.Count > 0 ) return exact;

		return platform.Pieces
			.Where( p => p.IsValid() && p.GameObject.Name.Contains( query, StringComparison.OrdinalIgnoreCase ) )
			.ToList();
	}

	private List<PlatformPiece> GetFilter2Targets()
	{
		if ( platform.SearchTargetNames is null || platform.SearchTargetNames.Count == 0 )
			return new List<PlatformPiece>();

		var targets = new HashSet<PlatformPiece>();
		foreach ( var nameEntry in platform.SearchTargetNames )
		{
			foreach ( var p in FindPiecesByQuery( nameEntry ) )
			{
				if ( p.IsValid() ) targets.Add( p );
			}
		}

		return targets.ToList();
	}

	private string BuildFilterSignature()
	{
		var q1 = (platform.SearchPieceName ?? "").Trim();
		var listStr = platform.SearchTargetNames is null
			? ""
			: string.Join( ",", platform.SearchTargetNames.Select( s => (s ?? "").Trim() ) );
		return $"{q1}|{listStr}";
	}

	internal void UpdateSearchFilter()
	{
		RefreshEditorAdjacency();
		platform.FilteredLinks ??= new List<PieceLink>();
		platform.FilteredLinks.Clear();

		lastFilterSignature = BuildFilterSignature();

		var filter1Pieces = FindPiecesByQuery( platform.SearchPieceName );
		var filter2Pieces = GetFilter2Targets();

		bool hasFilter1 = filter1Pieces.Count > 0;
		bool hasFilter2 = filter2Pieces.Count > 0;

		if ( !hasFilter1 && !hasFilter2 )
		{
			return;
		}

		var set1 = new HashSet<PlatformPiece>( filter1Pieces );
		var set2 = new HashSet<PlatformPiece>( filter2Pieces );

		foreach ( var kvp in platform.Graph.Neighbors )
		{
			var a = kvp.Key;
			if ( !a.IsValid() ) continue;

			foreach ( var b in kvp.Value )
			{
				if ( !b.IsValid() || a.GameObject.Id.CompareTo( b.GameObject.Id ) >= 0 ) continue;

				bool matches;
				if ( hasFilter1 && hasFilter2 )
				{
					matches = (set1.Contains( a ) && set2.Contains( b )) ||
							  (set1.Contains( b ) && set2.Contains( a ));
				}
				else if ( hasFilter1 )
				{
					matches = set1.Contains( a ) || set1.Contains( b );
				}
				else
				{
					matches = set2.Contains( a ) || set2.Contains( b );
				}

				if ( matches )
				{
					platform.FilteredLinks.Add( new PieceLink { PieceA = a, PieceB = b } );
				}
			}
		}

		Log.Info( $"[BreakablePlatform] Found {platform.FilteredLinks.Count} link(s) for active filters." );
	}

	internal void LinkFilter1ToFilter2()
	{
		RefreshEditorAdjacency();
		var filter1Pieces = FindPiecesByQuery( platform.SearchPieceName );
		var filter2Pieces = GetFilter2Targets();

		if ( filter1Pieces.Count == 0 || filter2Pieces.Count == 0 )
		{
			Log.Warning( "[BreakablePlatform] Fill Filter 1 (Name) and Filter 2 (Names List) first." );
			return;
		}

		platform.BakedLinks ??= new List<PieceLink>();
		platform.UseBakedLinksOnly = true;

		var added = AddMissingLinks( filter1Pieces, filter2Pieces );

		platform.InvalidateAdjacency();
		platform.EnsureAdjacencyBuilt();
		UpdateSearchFilter();
		Log.Info( $"[BreakablePlatform] Added {added} link(s) between Filter 1 and Filter 2." );
	}

	internal void KeepOnlyFilteredLinksForSource()
	{
		RefreshEditorAdjacency();
		var filter1Pieces = FindPiecesByQuery( platform.SearchPieceName );
		var filter2Pieces = GetFilter2Targets();

		if ( filter1Pieces.Count == 0 )
		{
			Log.Warning( "[BreakablePlatform] Fill Filter 1 (Source Piece Name) first." );
			return;
		}

		if ( !platform.UseBakedLinksOnly && (platform.BakedLinks is null || platform.BakedLinks.Count == 0) )
		{
			BakeAutoConnections();
		}

		platform.BakedLinks ??= new List<PieceLink>();
		platform.UseBakedLinksOnly = true;

		var set1 = new HashSet<PlatformPiece>( filter1Pieces );
		var set2 = new HashSet<PlatformPiece>( filter2Pieces );

		int removed = platform.BakedLinks.RemoveAll( l =>
		{
			if ( l is null || !l.PieceA.IsValid() || !l.PieceB.IsValid() ) return true;

			bool aIn1 = set1.Contains( l.PieceA );
			bool bIn1 = set1.Contains( l.PieceB );

			if ( aIn1 && !bIn1 )
				return !set2.Contains( l.PieceB );

			if ( bIn1 && !aIn1 )
				return !set2.Contains( l.PieceA );

			if ( aIn1 && bIn1 )
				return !(set2.Contains( l.PieceA ) || set2.Contains( l.PieceB ));

			return false;
		} );

		foreach ( var a in set1 )
		{
			if ( !a.IsValid() ) continue;
			a.ManualNeighbors?.RemoveAll( n => !n.IsValid() || !set2.Contains( n ) );
		}

		foreach ( var other in platform.Pieces )
		{
			if ( !other.IsValid() || set1.Contains( other ) || set2.Contains( other ) ) continue;
			other.ManualNeighbors?.RemoveAll( n => set1.Contains( n ) );
		}

		var added = AddMissingLinks( set1, set2 );

		platform.InvalidateAdjacency();
		platform.EnsureAdjacencyBuilt();
		UpdateSearchFilter();
		Log.Info( $"[BreakablePlatform] Isolated Filter 1 -> Filter 2: removed {removed} extra link(s), added {added} link(s)." );
	}

	private int AddMissingLinks( IEnumerable<PlatformPiece> sources, IEnumerable<PlatformPiece> targets )
	{
		var added = 0;
		foreach ( var source in sources )
		{
			foreach ( var target in targets )
			{
				if ( !source.IsValid() || !target.IsValid() || source == target ) continue;
				if ( platform.BakedLinks.Any( link => link?.Connects( source, target ) == true ) ) continue;

				platform.BakedLinks.Add( new PieceLink { PieceA = source, PieceB = target } );
				added++;
			}
		}

		return added;
	}

	internal void RemoveFilteredLinks()
	{
		if ( platform.FilteredLinks is null || platform.FilteredLinks.Count == 0 )
		{
			Log.Warning( "[BreakablePlatform] Search Results list is empty." );
			return;
		}

		if ( !platform.UseBakedLinksOnly && (platform.BakedLinks is null || platform.BakedLinks.Count == 0) )
		{
			BakeAutoConnections();
		}

		platform.BakedLinks ??= new List<PieceLink>();
		platform.UseBakedLinksOnly = true;

		int removedCount = 0;
		foreach ( var target in platform.FilteredLinks )
		{
			if ( target is null || !target.PieceA.IsValid() || !target.PieceB.IsValid() ) continue;

			removedCount += platform.BakedLinks.RemoveAll( link => link?.Connects( target.PieceA, target.PieceB ) == true );

			target.PieceA.ManualNeighbors?.Remove( target.PieceB );
			target.PieceB.ManualNeighbors?.Remove( target.PieceA );
		}

		platform.FilteredLinks.Clear();
		platform.InvalidateAdjacency();
		platform.EnsureAdjacencyBuilt();
		Log.Info( $"[BreakablePlatform] Removed {removedCount} link(s)." );
	}

	internal void BakeAutoConnections()
	{
		platform.RefreshPieces();

		foreach ( var piece in platform.Pieces )
		{
			if ( piece.IsValid() )
				piece.CacheInitialBounds();
		}

		platform.Graph.BuildAutomatic( platform.Pieces, platform.NeighborPadding, platform.MinSharedEdgeLength );

		platform.BakedLinks ??= new List<PieceLink>();
		platform.BakedLinks.Clear();

		foreach ( var kvp in platform.Graph.Neighbors )
		{
			var a = kvp.Key;
			if ( !a.IsValid() ) continue;

			foreach ( var b in kvp.Value )
			{
				if ( !b.IsValid() || a.GameObject.Id.CompareTo( b.GameObject.Id ) >= 0 ) continue;
				platform.BakedLinks.Add( new PieceLink { PieceA = a, PieceB = b } );
			}
		}

		platform.UseBakedLinksOnly = true;
		UpdateSearchFilter();
		Log.Info( $"[BreakablePlatform] Baked {platform.BakedLinks.Count} links for {platform.GameObject.Name}" );
	}

	internal void ToggleEditPairLink()
	{
		if ( !platform.EditPieceA.IsValid() || !platform.EditPieceB.IsValid() || platform.EditPieceA == platform.EditPieceB )
		{
			Log.Warning( "[BreakablePlatform] Assign two different pieces to Edit Piece A and Edit Piece B first." );
			return;
		}

		platform.BakedLinks ??= new List<PieceLink>();
		platform.UseBakedLinksOnly = true;

		var existing = platform.BakedLinks.FirstOrDefault( link => link?.Connects( platform.EditPieceA, platform.EditPieceB ) == true );

		if ( existing is not null )
		{
			platform.BakedLinks.Remove( existing );
			Log.Info( $"[BreakablePlatform] Removed link: {platform.EditPieceA.GameObject.Name} <-> {platform.EditPieceB.GameObject.Name}" );
		}
		else
		{
			platform.BakedLinks.Add( new PieceLink { PieceA = platform.EditPieceA, PieceB = platform.EditPieceB } );
			Log.Info( $"[BreakablePlatform] Added link: {platform.EditPieceA.GameObject.Name} <-> {platform.EditPieceB.GameObject.Name}" );
		}

		platform.InvalidateAdjacency();
		platform.EnsureAdjacencyBuilt();
		UpdateSearchFilter();
	}

	internal void ClearBakedLinks()
	{
		platform.BakedLinks ??= new List<PieceLink>();
		platform.BakedLinks.Clear();
		platform.FilteredLinks?.Clear();
		platform.UseBakedLinksOnly = true;
		platform.InvalidateAdjacency();
		platform.EnsureAdjacencyBuilt();
		Log.Info( $"[BreakablePlatform] Cleared all links on {platform.GameObject.Name}. Switched to manual mode." );
	}

	private void RefreshEditorAdjacency()
	{
		var pieces = platform.Components.GetAll<PlatformPiece>( FindMode.EverythingInDescendants ).ToList();
		if ( pieces.Count == 0 ) return;

		if ( !Game.IsPlaying ) platform.RefreshPieces();
		platform.EnsureAdjacencyBuilt();
	}

	internal void DrawPieceNeighborhoodGizmos( PlatformPiece selectedPiece )
	{
		if ( !selectedPiece.IsValid() ) return;
		RefreshEditorAdjacency();
		PlatformGizmos.DrawNeighborhood( platform.Graph, selectedPiece );
	}

	internal void DrawGizmos()
	{
		if ( !platform.ShowDebugGizmos || !Gizmo.IsSelected ) return;

		var pieces = platform.Components.GetAll<PlatformPiece>( FindMode.EverythingInDescendants ).ToList();
		if ( pieces.Count == 0 ) return;

		RefreshEditorAdjacency();

		var sig = BuildFilterSignature();
		if ( !Game.IsPlaying && sig != lastFilterSignature )
		{
			UpdateSearchFilter();
		}

		var filter1Pieces = FindPiecesByQuery( platform.SearchPieceName );
		var filter2Pieces = GetFilter2Targets();

		bool hasAnyFilter = filter1Pieces.Count > 0 || filter2Pieces.Count > 0 ||
			!string.IsNullOrWhiteSpace( platform.SearchPieceName ) ||
			(platform.SearchTargetNames is not null && platform.SearchTargetNames.Any( s => !string.IsNullOrWhiteSpace( s ) ));

		PlatformGizmos.DrawPlatform( platform, filter1Pieces, filter2Pieces, hasAnyFilter );
	}
}
