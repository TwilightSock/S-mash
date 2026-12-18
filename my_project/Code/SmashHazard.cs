namespace NeoSmash;

public sealed class SmashHazard : Component, Component.ITriggerListener
{
	public void OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost ) return;
		var match = Scene.GetAllComponents<SmashMatch>().FirstOrDefault();
		var player = match?.FindPlayer( other.GameObject );
		if ( !player.IsValid() || player.Team == SmashTeam.Smasher && match.Phase == SmashPhase.First ) return;
		match.Eliminate( player, "fell off the arena" );
	}
}
