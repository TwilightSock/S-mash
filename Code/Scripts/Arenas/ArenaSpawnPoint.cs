namespace NeoSmash;

public enum SpawnRole
{
	AntStart,
	SmasherStart,
	SpectatorStart,
	AntArena,
	SmasherArena,
	SpectatorArena
}

[Title( "Neo-Smash Spawn Point" )]
[EditorHandle( "materials/gizmo/spawnpoint.png" )]
public sealed class ArenaSpawnPoint : Component
{
	[Property] public SpawnRole Kind { get; set; }
}
