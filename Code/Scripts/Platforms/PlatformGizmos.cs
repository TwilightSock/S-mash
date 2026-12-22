namespace NeoSmash;

internal static class PlatformGizmos
{
	internal static void DrawPieceMeshHighlight( PlatformPiece piece, Color outlineColor, float lineThickness, float fillAlpha, bool fallbackToBounds = true )
	{
		if ( !piece.IsValid() ) return;

		bool drewMesh = false;

		foreach ( var meshComp in piece.Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( meshComp.Components.GetInAncestorsOrSelf<PlatformPiece>() != piece )
				continue;

			if ( meshComp.Model.IsValid() )
			{
				Gizmo.Transform = meshComp.WorldTransform;
				DrawModelWireframe( meshComp.Model, outlineColor, lineThickness, fillAlpha );
				drewMesh = true;
			}
		}

		foreach ( var renderer in piece.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer.Components.GetInAncestorsOrSelf<PlatformPiece>() != piece )
				continue;

			if ( renderer.Model.IsValid() )
			{
				Gizmo.Transform = renderer.WorldTransform;
				DrawModelWireframe( renderer.Model, outlineColor, lineThickness, fillAlpha );
				drewMesh = true;
			}
		}

		Gizmo.Transform = global::Transform.Zero;

		if ( !drewMesh && fallbackToBounds )
		{
			var bounds = piece.GetWorldPieceBounds();
			Gizmo.Draw.Color = outlineColor;
			Gizmo.Draw.LineThickness = lineThickness;
			Gizmo.Draw.LineBBox( bounds );

			if ( fillAlpha > 0.001f )
			{
				Gizmo.Draw.Color = outlineColor.WithAlpha( fillAlpha );
				Gizmo.Draw.SolidBox( bounds );
			}
		}
	}

	private static void DrawModelWireframe( Model model, Color outlineColor, float lineThickness, float fillAlpha )
	{
		var verts = model.GetVertices();
		var indices = model.GetIndices();

		if ( verts is null || indices is null || verts.Length == 0 || indices.Length < 3 )
			return;

		Gizmo.Draw.Color = outlineColor;
		Gizmo.Draw.LineThickness = lineThickness;

		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			var v0 = verts[indices[i]].Position;
			var v1 = verts[indices[i + 1]].Position;
			var v2 = verts[indices[i + 2]].Position;

			Gizmo.Draw.Line( v0, v1 );
			Gizmo.Draw.Line( v1, v2 );
			Gizmo.Draw.Line( v2, v0 );
		}

		if ( fillAlpha > 0.001f )
		{
			Gizmo.Draw.Color = outlineColor.WithAlpha( fillAlpha );
			for ( int i = 0; i + 2 < indices.Length; i += 3 )
			{
				var v0 = verts[indices[i]].Position;
				var v1 = verts[indices[i + 1]].Position;
				var v2 = verts[indices[i + 2]].Position;

				Gizmo.Draw.SolidTriangle( new Triangle( v0, v1, v2 ) );
			}
		}
	}

	internal static void DrawNeighborhood( PlatformGraph graph, PlatformPiece selectedPiece )
	{
		if ( !selectedPiece.IsValid() ) return;

		DrawPieceMeshHighlight( selectedPiece, Color.Yellow, 2.5f, 0.14f );

		var centerA = selectedPiece.GetWorldPieceBounds().Center;
		Gizmo.Transform = global::Transform.Zero;
		Gizmo.Draw.Color = Color.Yellow;
		Gizmo.Draw.SolidSphere( centerA, 5f );

		if ( !graph.Neighbors.TryGetValue( selectedPiece, out var neighbors ) ) return;

		foreach ( var neighbor in neighbors )
		{
			if ( !neighbor.IsValid() ) continue;

			DrawPieceMeshHighlight( neighbor, Color.Cyan, 2f, 0.10f );

			var centerB = neighbor.GetWorldPieceBounds().Center;
			Gizmo.Transform = global::Transform.Zero;
			Gizmo.Draw.Color = Color.Cyan;
			Gizmo.Draw.LineThickness = 3f;
			Gizmo.Draw.Line( centerA, centerB );
			Gizmo.Draw.SolidSphere( centerB, 4f );
		}
	}

	internal static void DrawPlatform( BreakablePlatform platform, List<PlatformPiece> filter1Pieces, List<PlatformPiece> filter2Pieces, bool hasAnyFilter )
	{
		bool hasFilter1 = filter1Pieces.Count > 0;
		bool hasFilter2 = filter2Pieces.Count > 0;
		if ( hasAnyFilter )
		{
			var set1 = new HashSet<PlatformPiece>( filter1Pieces );
			var set2 = new HashSet<PlatformPiece>( filter2Pieces );

			foreach ( var a in set1 )
			{
				if ( !a.IsValid() ) continue;
				DrawPieceMeshHighlight( a, Color.Yellow, 2.5f, 0.14f );
				Gizmo.Transform = global::Transform.Zero;
				Gizmo.Draw.Color = Color.Yellow;
				Gizmo.Draw.SolidSphere( a.GetWorldPieceBounds().Center, 5.5f );
			}

			foreach ( var b in set2 )
			{
				if ( !b.IsValid() ) continue;
				DrawPieceMeshHighlight( b, Color.Orange, 2f, 0.12f );
				Gizmo.Transform = global::Transform.Zero;
				Gizmo.Draw.Color = Color.Orange;
				Gizmo.Draw.SolidSphere( b.GetWorldPieceBounds().Center, 5f );
			}

			foreach ( var kvp in platform.Graph.Neighbors )
			{
				var a = kvp.Key;
				if ( !a.IsValid() ) continue;

				foreach ( var b in kvp.Value )
				{
					if ( !b.IsValid() || a.GameObject.Id.CompareTo( b.GameObject.Id ) >= 0 ) continue;

					bool isMatch;
					if ( hasFilter1 && hasFilter2 )
					{
						isMatch = (set1.Contains( a ) && set2.Contains( b )) ||
								  (set1.Contains( b ) && set2.Contains( a ));
					}
					else if ( hasFilter1 )
					{
						isMatch = set1.Contains( a ) || set1.Contains( b );
					}
					else if ( hasFilter2 )
					{
						isMatch = set2.Contains( a ) || set2.Contains( b );
					}
					else
					{
						isMatch = false;
					}

					if ( !isMatch ) continue;

					var centerA = a.GetWorldPieceBounds().Center;
					var centerB = b.GetWorldPieceBounds().Center;

					Gizmo.Transform = global::Transform.Zero;
					Gizmo.Draw.Color = Color.Yellow;
					Gizmo.Draw.LineThickness = 4f;
					Gizmo.Draw.Line( centerA, centerB );

					if ( !set1.Contains( a ) && !set2.Contains( a ) )
					{
						DrawPieceMeshHighlight( a, Color.Cyan, 1.8f, 0.09f );
						Gizmo.Transform = global::Transform.Zero;
						Gizmo.Draw.Color = Color.Cyan;
						Gizmo.Draw.SolidSphere( centerA, 4f );
					}
					if ( !set1.Contains( b ) && !set2.Contains( b ) )
					{
						DrawPieceMeshHighlight( b, Color.Cyan, 1.8f, 0.09f );
						Gizmo.Transform = global::Transform.Zero;
						Gizmo.Draw.Color = Color.Cyan;
						Gizmo.Draw.SolidSphere( centerB, 4f );
					}
				}
			}
		}
		else
		{
			Gizmo.Transform = global::Transform.Zero;
			foreach ( var kvp in platform.Graph.Neighbors )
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
					Gizmo.Draw.Color = platform.UseBakedLinksOnly ? Color.Cyan : Color.Green;
					Gizmo.Draw.LineThickness = 2.5f;
					Gizmo.Draw.Line( centerA, centerB );
				}
			}
		}

		if ( platform.EditPieceA.IsValid() )
		{
			DrawPieceMeshHighlight( platform.EditPieceA, Color.Yellow, 2.5f, 0.14f );
			Gizmo.Transform = global::Transform.Zero;
			Gizmo.Draw.Color = Color.Yellow;
			Gizmo.Draw.SolidSphere( platform.EditPieceA.GetWorldPieceBounds().Center, 5f );
		}
		if ( platform.EditPieceB.IsValid() )
		{
			DrawPieceMeshHighlight( platform.EditPieceB, Color.Orange, 2.5f, 0.14f );
			Gizmo.Transform = global::Transform.Zero;
			Gizmo.Draw.Color = Color.Orange;
			Gizmo.Draw.SolidSphere( platform.EditPieceB.GetWorldPieceBounds().Center, 5f );
		}
	}
}
