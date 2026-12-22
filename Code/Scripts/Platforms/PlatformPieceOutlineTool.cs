namespace NeoSmash;

[Title( "Smash Piece Outline All" )]
public sealed class PlatformPieceOutlineTool : Component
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

		foreach ( var piece in Components.GetAll<PlatformPiece>( FindMode.EverythingInDescendants ) )
			PlatformGizmos.DrawPieceMeshHighlight( piece, OutlineColor, LineThickness, FillAlpha, FallbackToBBox );
	}
}
