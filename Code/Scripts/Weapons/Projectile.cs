namespace NeoSmash;

public abstract class Projectile : Component, IRoundReset, ISecondPhaseStart
{
	internal PlayerPawn Owner { get; private set; }
	internal abstract float LaunchCooldown { get; }

	internal abstract (Vector3 Position, Vector3 Direction) GetLaunchPath( PlayerPawn player, RoundPhase phase, Angles aim, Vector3 eye, Vector3 muzzle );

	internal virtual void Prepare( PlayerPawn owner, Vector3 direction ) => Owner = owner;

	void IRoundReset.ResetForRound() => GameObject.Destroy();
	void ISecondPhaseStart.StartSecondPhase() => GameObject.Destroy();

	internal abstract void Launch( Vector3 direction, RoundPhase phase );
}
