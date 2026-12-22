namespace NeoSmash;

public sealed class ArenaHazard : Component, Component.ITriggerListener
{
	public void OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost ) return;
		var match = Scene.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match?.IsLive != true ) return;
		var player = PlayerPawn.FindFrom( other.GameObject );
		if ( !player.IsValid() || player.Team == Team.Spectator ) return;
		if ( player.Team == Team.Smasher && match.Phase == RoundPhase.First ) return;

		// A sweep can report a trigger crossed between two distant spawn points.
		var bounds = other.GameObject.GetBounds();
		if ( !player.Life.IsDiving )
		{
			var feet = player.WorldPosition;
			var radius = player.Controller.BodyRadius;
			bounds = new BBox( feet - new Vector3( radius, radius, 0 ),
				feet + new Vector3( radius, radius, player.Controller.BodyHeight ) );
		}
		if ( !GameObject.GetBounds().Overlaps( bounds ) ) return;
		player.Life.FallOffArena();
	}
}
