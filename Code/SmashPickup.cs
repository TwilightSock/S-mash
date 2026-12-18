namespace NeoSmash;

public sealed class SmashPickup : Component
{
	[Property] public bool IsLauncher { get; set; }
	[Property] public float PickupRadius { get; set; } = 48;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Scene.GetAllComponents<SmashMatch>().FirstOrDefault()?.IsSecondPhase != true ) return;
		var player = Scene.GetAllComponents<SmashPlayer>().FirstOrDefault( p =>
			p.Team == SmashTeam.Ant && !p.IsDiving && p.WorldPosition.Distance( WorldPosition ) <= PickupRadius
			&& (IsLauncher ? !p.HasLauncher : p.RocketAmmo < 5) );
		if ( player is null ) return;
		if ( IsLauncher ) player.HasLauncher = true;
		player.RocketAmmo = System.Math.Min( 5, player.RocketAmmo + 1 );
		GameObject.Destroy();
	}
}
