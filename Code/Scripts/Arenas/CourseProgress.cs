
namespace NeoSmash;

public sealed class CourseProgress : Component
{
	[Sync( SyncFlags.FromHost )] public bool Finished { get; private set; }

	internal void ResetForSpawn() => Finished = false;
	internal void Complete() => Finished = true;
}
