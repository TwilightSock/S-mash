namespace NeoSmash;

public sealed class SmashPickup : Component
{
	public bool IsLauncher { get; set; }

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var player = Scene.GetAllComponents<SmashPlayer>().FirstOrDefault( p =>
			p.Team == SmashTeam.Ant && p.WorldPosition.Distance( WorldPosition ) <= 48
			&& (IsLauncher ? !p.HasLauncher : p.RocketAmmo < 5) );
		if ( player is null ) return;
		if ( IsLauncher ) player.HasLauncher = true;
		player.RocketAmmo = System.Math.Min( 5, player.RocketAmmo + 1 );
		GameObject.Destroy();
	}
}
