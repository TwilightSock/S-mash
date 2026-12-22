using System;

namespace NeoSmash;

public enum LauncherSlot { None, Prop, Rocket }

public sealed class PlayerLoadout : Component
{
	private PlayerPawn Player => Components.Get<PlayerPawn>( FindMode.EverythingInSelf );

	[Property] public GameObject SmasherLauncher { get; set; }
	[Property] public GameObject AntLauncher { get; set; }
	[Property] public int MaxRocketAmmo { get; set; } = 5;
	[Property] public int LauncherStartingAmmo { get; set; } = 1;

	[Sync( SyncFlags.FromHost )] public LauncherSlot Equipped { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil NextShot { get; private set; }
	[Sync( SyncFlags.FromHost )] public int RocketAmmo { get; private set; }

	public bool HasLauncher => Equipped != LauncherSlot.None;
	public bool HasRocketLauncher => Equipped == LauncherSlot.Rocket;
	internal Launcher Launcher => (Equipped switch
	{
		LauncherSlot.Prop => SmasherLauncher,
		LauncherSlot.Rocket => AntLauncher,
		_ => null
	})?.Components.Get<Launcher>( FindMode.EverythingInSelf );

	internal void ResetForSpawn( Team team )
	{
		Equipped = team == Team.Smasher ? LauncherSlot.Prop : LauncherSlot.None;
		NextShot = 0;
		RocketAmmo = 0;
	}

	internal bool TryCollect( bool isLauncherPickup )
	{
		if ( !Networking.IsHost || Player.Match?.IsSecondPhase != true || Player.Team != Team.Ant || Player.Life.IsDiving ) return false;
		if ( isLauncherPickup )
		{
			if ( HasLauncher || !Player.Course.Finished || !AntLauncher.IsValid() ) return false;
			Equipped = LauncherSlot.Rocket;
			RocketAmmo = Math.Clamp( LauncherStartingAmmo, 0, Math.Max( 0, MaxRocketAmmo ) );
			return true;
		}

		if ( !HasRocketLauncher || RocketAmmo >= MaxRocketAmmo ) return false;
		RocketAmmo++;
		return true;
	}

	private bool CanFire( Launcher launcher, RoundPhase phase )
	{
		if ( !launcher.IsValid() || !launcher.IsAvailableIn( phase ) ) return false;
		return !launcher.ConsumesAmmo || RocketAmmo > 0;
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || !Input.Down( "attack1" ) || !Player.Controller.IsValid() ) return;

		var aim = Player.Controller.EyeAngles;
		if ( Networking.IsHost )
		{
			Fire( aim );
			return;
		}

		if ( !NextShot || Player.Life.IsDiving ) return;
		if ( Player.Match is not { IsLive: true } match || !CanFire( Launcher, match.Phase ) ) return;

		RequestShot( aim );
	}

	private void Fire( Angles aim )
	{
		if ( !Networking.IsHost || !NextShot ) return;

		var player = Player;
		if ( player.Life.IsDiving || !player.Controller.IsValid() ) return;
		if ( player.Match is not { IsLive: true } match || !match.Arena.IsValid() ) return;

		var launcher = Launcher;
		if ( !CanFire( launcher, match.Phase ) ) return;
		if ( !launcher.TryLaunch( player, match.Phase, aim, out var cooldown, out var muzzle ) ) return;

		NextShot = cooldown;
		if ( launcher.ConsumesAmmo ) RocketAmmo--;

		var fireSound = launcher.FireSound;
		player.Presentation.ShotFired( fireSound.IsValid() ? fireSound.ResourceName : null, muzzle );
	}

	[Rpc.Host]
	private void RequestShot( Angles aim )
	{
		if ( Rpc.Caller != Network.Owner || !float.IsFinite( aim.pitch ) || !float.IsFinite( aim.yaw ) ) return;
		Fire( aim );
	}
}
