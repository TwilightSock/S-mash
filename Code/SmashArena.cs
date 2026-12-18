namespace NeoSmash;

[Title( "Neo-Smash Arena" )]
public sealed class SmashArena : Component
{
	private readonly Dictionary<GameObject, Transform> platformHomes = new();
	private bool hostInitialized;

	protected override void OnStart()
	{
		// Playing an arena directly in the editor can bypass the project startup scene.
		if ( !Game.IsEditor || !Networking.IsHost || Scene.GetAllComponents<SmashMatch>().Any() ) return;
		var options = new SceneLoadOptions { IsAdditive = true };
		if ( options.SetScene( "scenes/bootstrap.scene" ) ) Scene.BeginLoad( options );
	}

	internal void InitializeHost()
	{
		if ( hostInitialized ) return;
		hostInitialized = true;
		foreach ( var obj in Scene.GetAllObjects( false ).Where( o => o.Tags.Has( "smash_platform" ) ) )
			platformHomes[obj] = obj.WorldTransform;

		// Publish the editable BSP meshes so guests rebuild collision after arena travel.
		var mapMeshes = Scene.GetAllComponents<MeshComponent>()
			.Where( mesh => mesh.Tags.Has( "world" ) || mesh.Tags.Has( "smash_hazard" ) || mesh.Tags.Has( "smash_push" ) )
			.Select( mesh => mesh.GameObject );
		var playerClips = Scene.GetAllObjects( false ).Where( obj => obj.Tags.Has( "playerclip" ) );
		foreach ( var obj in platformHomes.Keys.Concat( mapMeshes ).Concat( playerClips ).Distinct().ToArray() )
		{
			if ( obj.IsValid() && !obj.Network.Active ) obj.NetworkSpawn( true, null );
		}
	}

	internal void ResetPlatforms()
	{
		foreach ( var (obj, home) in platformHomes )
		{
			if ( !obj.IsValid() ) continue;
			var body = obj.Components.Get<Rigidbody>();
			if ( !body.IsValid() ) continue;
			body.MotionEnabled = false;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			obj.WorldTransform = home;
			obj.Network.ClearInterpolation();
		}
	}

	public IEnumerable<SmashSpawnPoint> Points( SmashSpawnKind kind )
		=> Scene.GetAllComponents<SmashSpawnPoint>().Where( p => p.Kind == kind );

	public Transform? FindSpawn( SmashSpawnKind kind, IReadOnlyList<Vector3> reserved, float radius, float height )
	{
		var points = Points( kind ).ToArray();
		if ( points.Length == 0 ) return null;

		var spectator = kind is SmashSpawnKind.SpectatorStart or SmashSpawnKind.SpectatorArena;
		var spacing = radius * 2 + 12;
		for ( var ring = 0; ring <= 4; ring++ )
		{
			foreach ( var point in points )
			{
				for ( var x = -ring; x <= ring; x++ )
				for ( var y = -ring; y <= ring; y++ )
				{
					if ( System.Math.Max( System.Math.Abs( x ), System.Math.Abs( y ) ) != ring ) continue;
					var position = point.WorldPosition + new Vector3( x * spacing, y * spacing, 0 );
					if ( !spectator )
					{
						var floor = Scene.Trace.Ray( position + Vector3.Up * 24, position - Vector3.Up * point.GroundSearchDistance )
							.WithoutTags( "player", "trigger", "smash_projectile" ).Run();
						if ( !floor.Hit || floor.Normal.z < 0.65f ) continue;
						position = floor.HitPosition + Vector3.Up * 2;
						var clearance = new BBox( new Vector3( -radius, -radius, 0 ), new Vector3( radius, radius, height ) );
						var trace = Scene.Trace.Box( clearance, position, position + Vector3.Up )
							.WithoutTags( "player", "trigger", "smash_projectile" ).Run();
						if ( trace.Hit || trace.StartedSolid ) continue;
					}

					if ( reserved.Any( other => other.Distance( position ) < spacing ) ) continue;
					return new Transform( position, point.WorldRotation );
				}
			}
		}

		return null;
	}
}
