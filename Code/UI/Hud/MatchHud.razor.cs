using System;
using Sandbox.UI;

namespace NeoSmash;

public partial class MatchHud : PanelComponent
{
	private MatchDirector match;
	private bool ownsCursor;
	private Vector2 reticle = new( 50, 50 );

	private MatchDirector Match
	{
		get
		{
			if ( !match.IsValid() )
				match = Scene?.GetAllComponents<MatchDirector>().FirstOrDefault();

			return match;
		}
	}

	private HudState State { get; set; } = HudState.Read( null, null );
	private bool ShowScoreboard => Match.IsValid() && Input.Down( "Score" );
	private IEnumerable<KillFeedEntry> RecentDeaths => Match?.RecentDeaths ?? Enumerable.Empty<KillFeedEntry>();

	private bool IsInitialVote => Match?.Phase == RoundPhase.MapSelection;
	private bool CanEditHostRules => Networking.IsHost && Match?.Phase is RoundPhase.MapSelection or RoundPhase.Break or RoundPhase.Vote;
	private bool showHostRules;
	private bool ShowArenaChoices => Match?.Maps.IsVoting == true;
	private bool CanOpenVote => Networking.IsHost && Match?.Phase == RoundPhase.Break;
	private int FirstSeconds => Match?.FirstPhaseSeconds ?? 0;
	private int SecondSeconds => Match?.SecondPhaseSeconds ?? 0;
	private string ReticleStyle => FormattableString.Invariant( $"left: {reticle.x:0.00}%; top: {reticle.y:0.00}%;" );
	private IReadOnlyList<ArenaOption> ArenaOptions
	{
		get
		{
			var maps = Match.Maps;
			var options = new List<ArenaOption>();
			for ( var index = 0; index < maps.ArenaChoices.Count; index++ )
			{
				var name = maps.ArenaName( index );
				if ( string.IsNullOrEmpty( name ) ) continue;

				maps.ArenaVoteCounts.TryGetValue( index, out var votes );
				options.Add( new ArenaOption( index, name, maps.IsCurrentArena( index ), votes ) );
			}

			return options;
		}
	}

	private void SelectArena( int index ) => Match?.Maps.SelectArena( index );
	private void OpenVote() => Match?.OpenArenaVote();

	private void ChangePhaseTime( RoundPhase phase, int delta )
	{
		if ( !CanEditHostRules ) return;

		var first = FirstSeconds;
		var second = SecondSeconds;
		if ( phase == RoundPhase.First ) first += delta;
		if ( phase == RoundPhase.Second ) second += delta;

		Match.SetPhaseDurations( first, second );
	}

	protected override void OnUpdate()
	{
		var currentMatch = Match;
		var player = currentMatch?.LocalPlayer;
		State = HudState.Read( currentMatch, player );
		UpdateReticle( player );

		if ( !CanEditHostRules ) showHostRules = false;
		var showArenaChoices = ShowArenaChoices;
		if ( showArenaChoices && Connection.Local is { IsActive: true } )
		{
			var shortcutCount = Math.Min( 9, currentMatch.Maps.ArenaChoices.Count );
			for ( var index = 0; index < shortcutCount; index++ )
			{
				if ( Input.Pressed( $"Slot{index + 1}" ) )
					SelectArena( index );
			}
		}

		var showCursor = showArenaChoices || CanOpenVote;
		if ( showCursor == ownsCursor ) return;

		ownsCursor = showCursor;
		Mouse.Visibility = showCursor ? MouseVisibility.Visible : MouseVisibility.Auto;
	}

	private void UpdateReticle( PlayerPawn player )
	{
		reticle = new( 50, 50 );
		if ( !State.ShowCrosshair || player?.Weapon.HasRocketLauncher != true ) return;

		var controller = player.Controller;
		var camera = Scene.Camera;
		if ( controller?.ThirdPerson != true || !camera.IsValid() ) return;

		var target = LauncherModel.AimTarget( player, controller.EyePosition, controller.EyeAngles.Forward );
		var screen = camera.PointToScreenNormal( target, out var behind );
		if ( !behind ) reticle = screen * 100;
	}

	protected override void OnDestroy()
	{
		if ( ownsCursor ) Mouse.Visibility = MouseVisibility.Auto;
		base.OnDestroy();
	}

	protected override int BuildHash()
	{
		var hash = new HashCode();
		hash.Add( State );
		hash.Add( reticle );
		hash.Add( ShowScoreboard );
		foreach ( var entry in RecentDeaths ) hash.Add( entry );
		hash.Add( IsInitialVote );
		hash.Add( CanEditHostRules );
		hash.Add( showHostRules );
		hash.Add( ShowArenaChoices );
		hash.Add( CanOpenVote );
		hash.Add( FirstSeconds );
		hash.Add( SecondSeconds );
		if ( Match?.Maps is { } maps )
		{
			hash.Add( maps.CurrentArenaPath );
			foreach ( var choice in maps.ArenaVoteCounts ) hash.Add( choice );
		}
		return hash.ToHashCode();
	}
}
