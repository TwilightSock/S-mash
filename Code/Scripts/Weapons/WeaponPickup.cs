namespace NeoSmash;

public sealed class WeaponPickup : Component
{
	[Property] public bool IsLauncher { get; set; }
	[Property] public float PickupRadius { get; set; } = 48;
	[Property] public SoundEvent PickupSound { get; set; }

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerPawn>() )
		{
			if ( player.WorldPosition.Distance( WorldPosition ) > PickupRadius || !CanReach( player ) ) continue;
			if ( !player.Weapon.TryCollect( IsLauncher ) ) continue;
			if ( PickupSound.IsValid() ) player.Presentation.PickupCollected( PickupSound.ResourceName );
			GameObject.Destroy();
			return;
		}
	}

	private bool CanReach( PlayerPawn player )
	{
		var trace = Scene.Trace.Ray( player.WorldPosition + Vector3.Up * 24, WorldPosition )
			.IgnoreGameObjectHierarchy( player.GameObject ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger", "playerclip", "smash_projectile", "smash_prop_guide", "smash_prop_wall" ).Run();
		return !trace.Hit && !trace.StartedSolid;
	}
}
