namespace NeoSmash;

public enum SmashSpawnKind
{
	AntStart,
	SmasherStart,
	SpectatorStart,
	AntArena,
	SmasherArena,
	SpectatorArena,
	Launcher,
	Ammo
}

[Title( "Neo-Smash Spawn Point" )]
[EditorHandle( "place" )]
public sealed class SmashSpawnPoint : Component
{
	[Property] public SmashSpawnKind Kind { get; set; }
	[Property, Range( 16, 512 )] public float GroundSearchDistance { get; set; } = 128;
}
