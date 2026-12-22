namespace NeoSmash;

public sealed class Launcher : Component
{
	[Property] public GameObject VisualPrefab { get; set; }
	[Property] public GameObject ProjectilePrefab { get; set; }
	[Property] public SoundEvent FireSound { get; set; }
	[Property] public bool AvailableInFirstPhase { get; set; }
	[Property] public bool AvailableInSecondPhase { get; set; } = true;
	[Property] public bool ConsumesAmmo { get; set; } = true;

	internal bool IsAvailableIn( RoundPhase phase ) => phase switch
	{
		RoundPhase.First => AvailableInFirstPhase,
		RoundPhase.Second => AvailableInSecondPhase,
		_ => false
	};

	internal bool TryLaunch( PlayerPawn player, RoundPhase phase, Angles aim, out float cooldown, out Vector3 muzzle )
	{
		cooldown = 0;
		muzzle = default;
		var rig = VisualPrefab?.Components.Get<LauncherModel>( FindMode.EverythingInSelf );
		var definition = ProjectilePrefab?.Components.Get<Projectile>( FindMode.EverythingInSelf );
		if ( !definition.IsValid() || !rig.IsValid() ) return false;

		var eye = player.Controller.EyePosition;
		if ( !rig.TryGetMuzzle( new Transform( eye, aim.ToRotation() ), out muzzle ) ) return false;
		var (position, direction) = definition.GetLaunchPath( player, phase, aim, eye, muzzle );
		if ( direction.Dot( aim.Forward ) <= 0 ) return false;

		var trace = player.Scene.Trace.Ray( eye, position )
			.WithoutTags( "trigger", "player", "playerclip", "smash_projectile", "smash_prop_guide", "smash_prop_wall" )
			.IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( trace.Hit || trace.StartedSolid ) return false;

		var launchTransform = new Transform( position, Rotation.LookAt( direction ) );
		var obj = ProjectilePrefab.Clone( new CloneConfig
		{
			Transform = launchTransform,
			StartEnabled = false
		} );
		var projectile = obj.Components.Get<Projectile>( FindMode.EverythingInSelf );
		if ( !projectile.IsValid() || !obj.Components.Get<Rigidbody>( FindMode.EverythingInSelf ).IsValid() )
		{
			Log.Warning( $"Invalid projectile prefab: {ProjectilePrefab.Name}" );
			obj.Destroy();
			return false;
		}

		obj.Tags.Add( "smash_projectile" );
		projectile.Prepare( player, direction );
		if ( !obj.NetworkSpawn( true, null ) )
		{
			obj.Destroy();
			return false;
		}

		projectile.Launch( direction, phase );
		cooldown = projectile.LaunchCooldown;
		return true;
	}
}
