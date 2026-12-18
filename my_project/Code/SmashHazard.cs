namespace NeoSmash;

public sealed class SmashHazard : Component, Component.ITriggerListener
{
	public void OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost ) return;
		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		if ( match?.IsLive != true ) return;
		var player = match?.FindPlayer( other.GameObject );
		if ( !player.IsValid() || player.Team == SmashTeam.Spectator || player.Team == SmashTeam.Smasher && match.Phase == SmashPhase.First ) return;

		// A sweep can report a trigger crossed between two distant spawn points.
		var bounds = other.GameObject.GetBounds();
		if ( !player.IsDiving )
		{
			var feet = player.WorldPosition;
			var radius = player.Controller.BodyRadius;
			bounds = new BBox( feet - new Vector3( radius, radius, 0 ),
				feet + new Vector3( radius, radius, player.Controller.BodyHeight ) );
		}
		if ( !GameObject.GetBounds().Overlaps( bounds ) ) return;
		match.Eliminate( player, "fell off the arena" );
	}
}
