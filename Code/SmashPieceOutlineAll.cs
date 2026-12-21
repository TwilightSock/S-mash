using System;

namespace NeoSmash;

[Title( "Smash Piece Outline All" )]
public sealed class SmashPieceOutlineAll : Component
{
	[Property, Title( "Enabled In Editor" )]
	public bool EnabledInEditor { get; set; } = true;

	[Property, Title( "Outline Color" )]
	public Color OutlineColor { get; set; } = Color.Red;

	[Property, Range( 0f, 1f ), Title( "Fill Alpha" )]
	public float FillAlpha { get; set; } = 0.08f;

	[Property, Title( "Line Thickness" )]
	public float LineThickness { get; set; } = 2f;

	[Property, Title( "Fallback To BBox If No Mesh" )]
	public bool FallbackToBBox { get; set; } = true;

	protected override void DrawGizmos()
	{
		if ( !EnabledInEditor || Game.IsPlaying ) return;
		if ( !Gizmo.IsSelected && !Gizmo.IsChildSelected ) return;

		var pieces = Components.GetAll<SmashPlatformPiece>( FindMode.EverythingInDescendants ).ToList();
		if ( pieces.Count == 0 ) return;

		foreach ( var piece in pieces )
		{
			if ( !piece.IsValid() ) continue;

			bool drewMesh = false;

			// 1. Проверяем MeshComponent (меши редактора s&box / Hammer)
			foreach ( var meshComp in piece.Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( meshComp.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
					continue;

				if ( meshComp.Model.IsValid() )
				{
					Gizmo.Transform = meshComp.WorldTransform;
					DrawModelWireframe( meshComp.Model );
					drewMesh = true;
				}
			}

			// 2. Проверяем ModelRenderer (если кусок использует готовую .vmdl модель)
			foreach ( var renderer in piece.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( renderer.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != piece )
					continue;

				if ( renderer.Model.IsValid() )
				{
					Gizmo.Transform = renderer.WorldTransform;
					DrawModelWireframe( renderer.Model );
					drewMesh = true;
				}
			}

			// 3. Запасной вариант через BBox, если у куска нет меша/модели
			if ( !drewMesh && FallbackToBBox )
			{
				Gizmo.Transform = global::Transform.Zero;
				var bounds = piece.GetWorldPieceBounds();

				Gizmo.Draw.Color = OutlineColor;
				Gizmo.Draw.LineThickness = LineThickness;
				Gizmo.Draw.LineBBox( bounds );

				if ( FillAlpha > 0.001f )
				{
					Gizmo.Draw.Color = OutlineColor.WithAlpha( FillAlpha );
					Gizmo.Draw.SolidBox( bounds );
				}
			}
		}
	}

	private void DrawModelWireframe( Model model )
	{
		var verts = model.GetVertices();
		var indices = model.GetIndices();

		if ( verts is null || indices is null || verts.Length == 0 || indices.Length < 3 )
			return;

		// Рисуем рёбра треугольников меша
		Gizmo.Draw.Color = OutlineColor;
		Gizmo.Draw.LineThickness = LineThickness;

		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			var v0 = verts[indices[i]].Position;
			var v1 = verts[indices[i + 1]].Position;
			var v2 = verts[indices[i + 2]].Position;

			Gizmo.Draw.Line( v0, v1 );
			Gizmo.Draw.Line( v1, v2 );
			Gizmo.Draw.Line( v2, v0 );
		}

		// Полупрозрачная заливка треугольников меша
		if ( FillAlpha > 0.001f )
		{
			Gizmo.Draw.Color = OutlineColor.WithAlpha( FillAlpha );
			for ( int i = 0; i + 2 < indices.Length; i += 3 )
			{
				var v0 = verts[indices[i]].Position;
				var v1 = verts[indices[i + 1]].Position;
				var v2 = verts[indices[i + 2]].Position;

				Gizmo.Draw.SolidTriangle( new Triangle( v0, v1, v2 ) );
			}
		}
	}
}
