using System;

namespace NeoSmash;

[Title( "Smash Piece Hover Helper" )]
public sealed class SmashPieceHoverHelper : Component
{
	[Property, Title( "Show Hover Label & Highlight" )]
	public bool EnabledInEditor { get; set; } = true;

	[Property, Title( "Highlight Color" )]
	public Color HoverColor { get; set; } = Color.Cyan;

	[Property, Range( 0f, 1f ), Title( "Fill Alpha" )]
	public float FillAlpha { get; set; } = 0.14f;

	[Property, Title( "Line Thickness" )]
	public float LineThickness { get; set; } = 2.5f;

	[Property, Title( "Depth Offset (Anti Z-Fighting)" )]
	public float DepthOffset { get; set; } = 0.25f;

	[Property, Title( "Show All Piece Names When Platform Selected" )]
	public bool ShowAllNamesWhenSelected { get; set; } = false;

	protected override void DrawGizmos()
	{
		if ( !EnabledInEditor || Game.IsPlaying ) return;

		var pieces = Components.GetAll<SmashPlatformPiece>( FindMode.EverythingInDescendants ).ToList();
		if ( pieces.Count == 0 ) return;

		SmashPlatformPiece hoveredPiece = null;

		if ( Gizmo.HasMouseFocus )
		{
			var ray = Gizmo.CurrentRay;
			float closestDist = float.MaxValue;

			foreach ( var piece in pieces )
			{
				if ( !piece.IsValid() ) continue;

				bool hit = false;
				float hitDist = float.MaxValue;

				foreach ( var meshComp in piece.Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
				{
					if ( meshComp.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
						continue;

					if ( meshComp.Model.IsValid() && TraceModel( meshComp.Model, meshComp.WorldTransform, ray, out var meshDist ) )
					{
						if ( meshDist < hitDist )
						{
							hit = true;
							hitDist = meshDist;
						}
					}
				}

				if ( !hit )
				{
					foreach ( var renderer in piece.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
					{
						if ( renderer.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
							continue;

						if ( renderer.Model.IsValid() && TraceModel( renderer.Model, renderer.WorldTransform, ray, out var modelDist ) )
						{
							if ( modelDist < hitDist )
							{
								hit = true;
								hitDist = modelDist;
							}
						}
					}
				}

				if ( !hit )
				{
					foreach ( var col in piece.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
					{
						if ( col.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
							continue;

						var tr = Scene.Trace.Ray( ray, 10000f )
							.WithAnyTags( col.Tags.TryGetAll().ToArray() )
							.Run();

						if ( tr.Hit && tr.GameObject.IsValid() &&
							 tr.GameObject.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() == piece )
						{
							hit = true;
							hitDist = tr.Distance;
							break;
						}
					}
				}

				if ( !hit )
				{
					var bounds = piece.GetWorldPieceBounds();
					if ( bounds.Trace( ray, 10000f, out var boxDist ) )
					{
						hit = true;
						hitDist = boxDist;
					}
				}

				if ( hit && hitDist < closestDist )
				{
					closestDist = hitDist;
					hoveredPiece = piece;
				}
			}
		}

		if ( ShowAllNamesWhenSelected && Gizmo.IsSelected )
		{
			Gizmo.Transform = global::Transform.Zero;
			foreach ( var piece in pieces )
			{
				if ( !piece.IsValid() || piece == hoveredPiece ) continue;
				var center = piece.GetWorldPieceBounds().Center;
				Gizmo.Draw.Color = Color.White.WithAlpha( 0.75f );
				Gizmo.Draw.Text( piece.GameObject.Name, new Transform( center ), "Roboto", 14 );
			}
		}

		if ( hoveredPiece.IsValid() )
		{
			bool drewMesh = false;

			foreach ( var meshComp in hoveredPiece.Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( meshComp.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != hoveredPiece )
					continue;

				if ( meshComp.Model.IsValid() )
				{
					Gizmo.Transform = meshComp.WorldTransform;
					DrawModelWireframe( meshComp.Model );
					drewMesh = true;
				}
			}

			foreach ( var renderer in hoveredPiece.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( renderer.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != hoveredPiece )
					continue;

				if ( renderer.Model.IsValid() )
				{
					Gizmo.Transform = renderer.WorldTransform;
					DrawModelWireframe( renderer.Model );
					drewMesh = true;
				}
			}

			Gizmo.Transform = global::Transform.Zero;
			var bounds = hoveredPiece.GetWorldPieceBounds();

			if ( !drewMesh )
			{
				Gizmo.Draw.Color = HoverColor;
				Gizmo.Draw.LineThickness = LineThickness;
				Gizmo.Draw.LineBBox( bounds );

				if ( FillAlpha > 0.001f )
				{
					Gizmo.Draw.Color = HoverColor.WithAlpha( FillAlpha );
					Gizmo.Draw.SolidBox( bounds );
				}
			}

			var labelPos = bounds.Center + Vector3.Up * 6f;
			Gizmo.Draw.Color = Color.White;
			Gizmo.Draw.Text( hoveredPiece.GameObject.Name, new Transform( labelPos ), "Roboto", 18 );
		}
	}

	private void DrawModelWireframe( Model model )
	{
		var verts = model.GetVertices();
		var indices = model.GetIndices();

		if ( verts is null || indices is null || verts.Length == 0 || indices.Length < 3 )
			return;

		// Вычисляем локальный центр куска, чтобы слегка выдвинуть полигоны наружу и убрать Z-fighting с поверхностью меша
		Vector3 center = Vector3.Zero;
		for ( int i = 0; i < verts.Length; i++ )
		{
			center += verts[i].Position;
		}
		center /= verts.Length;

		float pushOut = Math.Max( 0f, DepthOffset );

		if ( FillAlpha > 0.001f )
		{
			Gizmo.Draw.Color = HoverColor.WithAlpha( FillAlpha );
			for ( int i = 0; i + 2 < indices.Length; i += 3 )
			{
				var v0 = verts[indices[i]].Position;
				var v1 = verts[indices[i + 1]].Position;
				var v2 = verts[indices[i + 2]].Position;

				var faceNormal = Vector3.Cross( v1 - v0, v2 - v0 );
				if ( faceNormal.LengthSquared > 1e-8f )
				{
					faceNormal = faceNormal.Normal;
					if ( Vector3.Dot( faceNormal, ((v0 + v1 + v2) / 3f) - center ) < 0f )
						faceNormal = -faceNormal;
				}

				var offset = faceNormal * pushOut;
				var p0 = v0 + offset;
				var p1 = v1 + offset;
				var p2 = v2 + offset;

				Gizmo.Draw.SolidTriangle( new Triangle( p0, p1, p2 ) );
				Gizmo.Draw.SolidTriangle( new Triangle( p0, p2, p1 ) );
			}
		}

		Gizmo.Draw.Color = FillAlpha > 0.85f ? Color.White : HoverColor;
		Gizmo.Draw.LineThickness = LineThickness;

		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			var v0 = verts[indices[i]].Position;
			var v1 = verts[indices[i + 1]].Position;
			var v2 = verts[indices[i + 2]].Position;

			var faceNormal = Vector3.Cross( v1 - v0, v2 - v0 );
			if ( faceNormal.LengthSquared > 1e-8f )
			{
				faceNormal = faceNormal.Normal;
				if ( Vector3.Dot( faceNormal, ((v0 + v1 + v2) / 3f) - center ) < 0f )
					faceNormal = -faceNormal;
			}

			var offset = faceNormal * (pushOut + 0.05f);
			var p0 = v0 + offset;
			var p1 = v1 + offset;
			var p2 = v2 + offset;

			Gizmo.Draw.Line( p0, p1 );
			Gizmo.Draw.Line( p1, p2 );
			Gizmo.Draw.Line( p2, p0 );
		}
	}

	private static bool TraceModel( Model model, Transform worldTx, Ray worldRay, out float hitDistance )
	{
		hitDistance = float.MaxValue;

		var verts = model.GetVertices();
		var indices = model.GetIndices();
		if ( verts is null || indices is null || verts.Length == 0 || indices.Length < 3 )
			return false;

		var localOrigin = worldTx.PointToLocal( worldRay.Position );
		var localEnd = worldTx.PointToLocal( worldRay.Position + worldRay.Forward * 10000f );
		var localDir = (localEnd - localOrigin).Normal;

		bool anyHit = false;
		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			var v0 = verts[indices[i]].Position;
			var v1 = verts[indices[i + 1]].Position;
			var v2 = verts[indices[i + 2]].Position;

			if ( RayIntersectsTriangle( localOrigin, localDir, v0, v1, v2, out var localHit ) )
			{
				var worldHit = worldTx.PointToWorld( localHit );
				float dist = worldHit.Distance( worldRay.Position );
				if ( dist < hitDistance )
				{
					hitDistance = dist;
					anyHit = true;
				}
			}
		}

		return anyHit;
	}

	private static bool RayIntersectsTriangle( Vector3 rayOrigin, Vector3 rayDir, Vector3 v0, Vector3 v1, Vector3 v2, out Vector3 hitPoint )
	{
		hitPoint = Vector3.Zero;
		const float EPSILON = 1e-6f;

		var edge1 = v1 - v0;
		var edge2 = v2 - v0;
		var h = Vector3.Cross( rayDir, edge2 );
		float a = Vector3.Dot( edge1, h );

		if ( a > -EPSILON && a < EPSILON )
			return false;

		float f = 1.0f / a;
		var s = rayOrigin - v0;
		float u = f * Vector3.Dot( s, h );
		if ( u < 0.0f || u > 1.0f )
			return false;

		var q = Vector3.Cross( s, edge1 );
		float v = f * Vector3.Dot( rayDir, q );
		if ( v < 0.0f || u + v > 1.0f )
			return false;

		float t = f * Vector3.Dot( edge2, q );
		if ( t > EPSILON )
		{
			hitPoint = rayOrigin + rayDir * t;
			return true;
		}

		return false;
	}
}
