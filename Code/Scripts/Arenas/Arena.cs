namespace NeoSmash;

[Title( "Neo-Smash Arena" )]
public sealed class Arena : Component
{
	[Property] public float PhaseOneFallHeight { get; set; } = -2000f;
	[Property] public float PhaseTwoFallHeight { get; set; } = -4000f;

	internal float FallHeight( RoundPhase phase ) => phase == RoundPhase.Second ? PhaseTwoFallHeight : PhaseOneFallHeight;

	internal void ResetRound() => Scene.RunEvent<IRoundReset>( receiver => receiver.ResetForRound() );
	internal void BeginSecondPhase() => Scene.RunEvent<ISecondPhaseStart>( receiver => receiver.StartSecondPhase() );

	internal int CountSpawns( SpawnRole kind ) => Points( kind ).Count();

	internal Transform? FindSpawn( SpawnRole kind, IReadOnlyList<Vector3> reserved, float radius )
	{
		var separation = radius * 2;
		foreach ( var point in Points( kind ) )
		{
			if ( reserved.All( position => position.Distance( point.WorldPosition ) >= separation ) )
				return point.WorldTransform;
		}

		return null;
	}

	private IEnumerable<ArenaSpawnPoint> Points( SpawnRole kind )
		=> Scene.GetAllComponents<ArenaSpawnPoint>().Where( point => point.Kind == kind );
}
