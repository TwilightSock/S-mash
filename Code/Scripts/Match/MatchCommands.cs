using System;

namespace NeoSmash;

internal static class MatchCommands
{
	[ConCmd( "smash_help", Help = "Показать список консольных команд Neo-Smash" )]
	public static void PrintConsoleHelp()
	{
		Log.Info( "=== Neo-Smash Console Commands ===" );
		Log.Info( "  smash_skip               - пропустить текущую фазу матча" );
		Log.Info( "  smash_phase2             - перейти ко второй фазе и создать точки выдачи RPG" );
		Log.Info( "  smash_time <сек>         - изменить оставшееся время текущей фазы" );
		Log.Info( "  smash_roundtime <сек>    - изменить общую длительность двух фаз" );
		Log.Info( "==================================" );
	}

	[ConCmd( "smash_skip", Help = "Пропустить текущую фазу матча" )]
	public static void CmdSkipPhase()
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match is null ) return;
		match.SetPhaseTime( 0.05f );
	}

	[ConCmd( "smash_phase2", Help = "Перейти ко второй фазе раунда" )]
	public static void CmdStartPhase2()
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match is null ) return;

		match.SkipToSecondPhase();
	}

	[ConCmd( "smash_time", Help = "Установить остаток времени текущей фазы" )]
	public static void CmdSetPhaseTime( float seconds )
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match is null ) return;
		match.SetPhaseTime( Math.Max( 0.1f, seconds ) );
	}

	[ConCmd( "smash_roundtime", Help = "Изменить общую длительность будущих раундов" )]
	public static void CmdSetRoundTime( int seconds )
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match is null ) return;
		seconds = Math.Max( 5, seconds );
		var first = seconds * 2 / 5;
		match.SetPhaseDurations( first, seconds - first );
	}

	[ConCmd( "smash_phasetimes", Help = "Set the duration of Phase 1 and Phase 2 in seconds." )]
	public static void CmdSetPhaseDurations( int first, int second )
	{
		if ( !Networking.IsHost ) return;
		var match = Game.ActiveScene?.GetAllComponents<MatchDirector>().FirstOrDefault();
		if ( match is null ) return;
		match.SetPhaseDurations( first, second );
	}
}
