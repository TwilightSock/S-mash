
namespace NeoSmash;

[Title( "Launcher Model and Muzzle" )]
public sealed class LauncherModel : Component
{
	[Property] public GameObject Muzzle { get; set; }
	[Property] public GameObject FirstPersonPose { get; set; }
	[Property] public GameObject HandPose { get; set; }
	[Property] public float AimDistance { get; set; } = 16000f;

	internal bool TryGetMuzzle( Transform eye, out Vector3 position )
	{
		position = default;
		if ( !FirstPersonPose.IsValid() || !Muzzle.IsValid() ) return false;

		var localMuzzle = WorldTransform.PointToLocal( Muzzle.WorldPosition );
		position = eye.PointToWorld( FirstPersonPose.LocalTransform.PointToWorld( localMuzzle ) );
		return true;
	}

	internal static Vector3 AimTarget( PlayerPawn player, Vector3 eye, Vector3 direction )
	{
		var rig = player.Weapon.Launcher?.VisualPrefab?.Components.Get<LauncherModel>( FindMode.EverythingInSelf );
		if ( !rig.IsValid() ) return eye;

		return player.Scene.Trace.Ray( eye, eye + direction * rig.AimDistance )
			.IgnoreGameObjectHierarchy( player.GameObject )
			.WithoutTags( "trigger", "playerclip", "smash_projectile", "smash_prop_guide", "smash_prop_wall" ).Run().EndPosition;
	}
}
