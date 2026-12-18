namespace NeoSmash;

[Title( "Launcher Model and Muzzle" )]
public sealed class SmashLauncherRig : Component
{
	[Property] public GameObject Muzzle { get; set; }
	[Property] public Vector3 ViewOffset { get; set; } = new( 20, -12, -14 );
	[Property] public Vector3 HandOffset { get; set; }

	public Vector3 MuzzleOffset => Muzzle.IsValid() ? WorldTransform.PointToLocal( Muzzle.WorldPosition ) : Vector3.Zero;

	internal static Vector3 AimTarget( SmashPlayer player, Vector3 eye, Vector3 direction )
	{
		return player.Scene.Trace.Ray( eye, eye + direction * 16000 )
			.IgnoreGameObjectHierarchy( player.GameObject )
			.WithoutTags( "trigger", "playerclip", "smash_projectile", "smash_prop_guide", "smash_prop_wall" ).Run().EndPosition;
	}
}
