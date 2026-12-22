using System;

namespace NeoSmash;

public readonly record struct ArenaOption( int Index, string Name, bool IsCurrent, int Votes );

internal readonly record struct HudState
{
	public string PhaseLabel { get; init; }
	public string Announcement { get; init; }
	public int AntWins { get; init; }
	public int SmasherWins { get; init; }
	public int? TimeLeft { get; init; }
	public string Role { get; init; }
	public string Hint { get; init; }
	public int? RocketAmmo { get; init; }
	public bool ShowCrosshair { get; init; }

	public static HudState Read( MatchDirector match, PlayerPawn player )
	{
		var phase = match?.Phase ?? RoundPhase.Waiting;
		var round = match?.IsPracticeRound == true ? "PRACTICE" : $"ROUND {match?.Round ?? 0}";
		var phaseLabel = phase switch
		{
			RoundPhase.Warmup => "WARMUP",
			RoundPhase.Freeze => $"{round} · FREEZE",
			RoundPhase.First => $"{round} · PHASE 1",
			RoundPhase.Second => $"{round} · PHASE 2",
			RoundPhase.Break => "NEXT ROUND",
			RoundPhase.Vote => "MAP VOTE",
			RoundPhase.MapSelection => "NEO-SMASH",
			_ => "WAITING"
		};

		var timeLeft = match?.TimeLeft;
		var waitingForVoteCountdown = phase == RoundPhase.MapSelection && timeLeft == 0;
		if ( phase == RoundPhase.Waiting || waitingForVoteCountdown )
			timeLeft = null;

		var role = player?.Team.ToString();
		if ( player?.Team == Team.Smasher )
			role += $" · {Math.Ceiling( player.Life.Health )} HP";

		var loadout = player?.Weapon;
		int? rocketAmmo = null;
		if ( loadout?.HasRocketLauncher == true )
			rocketAmmo = loadout.RocketAmmo;

		var showCrosshair = false;
		if ( match?.IsLive == true && loadout?.Launcher is { } launcher )
			showCrosshair = launcher.IsAvailableIn( phase );

		return new HudState
		{
			PhaseLabel = phaseLabel,
			Announcement = match?.Announcement,
			AntWins = match?.AntWins ?? 0,
			SmasherWins = match?.SmasherWins ?? 0,
			TimeLeft = timeLeft,
			Role = role,
			Hint = HintFor( phase, player ),
			RocketAmmo = rocketAmmo,
			ShowCrosshair = showCrosshair
		};
	}

	private static string HintFor( RoundPhase phase, PlayerPawn player )
	{
		if ( phase == RoundPhase.Freeze ) return "Get ready";
		if ( player?.Team == Team.Smasher ) return "Left click to launch props";
		if ( player?.Team != Team.Ant ) return "WASD · Fly";
		if ( phase != RoundPhase.Second ) return "Keep moving · Shift to dive";
		if ( player.Weapon.HasRocketLauncher ) return "Left click to fire the RPG";
		return player.Course.Finished ? "Pick up an RPG" : "Reach the end of the course";
	}
}
