
namespace NeoSmash;

[Title( "Ant Course Finish" )]
[EditorHandle( "materials/gizmo/spawnpoint.png" )]
public sealed class CourseFinish : Component
{
	[Property] public Vector3 Size { get; set; } = new( 512, 192, 192 );

	private BBox LocalBounds => new( -Size * 0.5f, Size * 0.5f );
	private MatchDirector match;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !match.IsValid() ) match = Scene.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match?.IsSecondPhase != true ) return;

		var bounds = LocalBounds;
		foreach ( var player in match.Players )
		{
			if ( player.Team != Team.Ant || player.Course.Finished || player.Life.IsDiving ) continue;
			if ( bounds.Contains( WorldTransform.PointToLocal( player.WorldPosition ) ) ) player.Course.Complete();
		}
	}

	protected override void DrawGizmos()
	{
		if ( !Gizmo.IsSelected ) return;
		Gizmo.Draw.Color = Color.Green;
		Gizmo.Draw.LineBBox( LocalBounds );
	}
}
