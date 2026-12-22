
namespace NeoSmash;

[Title( "Phase 2 Pickup Spawn" )]
[EditorHandle( "materials/gizmo/spawnpoint.png" )]
public sealed class PickupSpawn : Component, IRoundReset, ISecondPhaseStart
{
	[Property] public GameObject PickupPrefab { get; set; }
	private GameObject pickup;

	void ISecondPhaseStart.StartSecondPhase()
	{
		if ( !PickupPrefab.IsValid() || pickup.IsValid() ) return;
		pickup = PickupPrefab.Clone( WorldTransform );
		if ( !pickup.NetworkSpawn( true, null ) ) pickup.Destroy();
	}

	void IRoundReset.ResetForRound()
	{
		if ( pickup.IsValid() ) pickup.Destroy();
		pickup = null;
	}
}
