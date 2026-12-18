namespace NeoSmash;

[Title( "Neo-Smash Arena" )]
public sealed class SmashArena : Component
{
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
