using System;
using Sandbox.Network;

namespace NeoSmash;

public sealed class MapVoting : Component
{
	private MatchDirector Match => Components.Get<MatchDirector>( FindMode.EverythingInSelf );

	[Property, Group( "Arenas" )] public List<SceneFile> ArenaChoices { get; set; } = new();
	[Property, Group( "Arenas" )] public int VoteSeconds { get; set; } = 15;
	[Property, Group( "Match Rules" )] public int RoundsPerMap { get; set; } = 15;
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, int> ArenaVoteCounts { get; private set; } = new();

	[Sync( SyncFlags.FromHost )] public string CurrentArenaPath { get; private set; }

	private readonly Dictionary<Guid, int> votes = new();
	internal bool HasVotes => votes.Count > 0;

	private SceneFile GetArenaChoice( int index ) => index >= 0 && index < ArenaChoices.Count ? ArenaChoices[index] : null;

	public bool IsCurrentArena( int index ) => CurrentArenaPath is not null && GetArenaChoice( index )?.ResourcePath == CurrentArenaPath;

	internal void SetCurrentArena( string path ) => CurrentArenaPath = path;

	public string ArenaName( int index )
	{
		var name = System.IO.Path.GetFileNameWithoutExtension( GetArenaChoice( index )?.ResourcePath );
		if ( string.IsNullOrWhiteSpace( name ) ) return string.Empty;
		name = name.Replace( "nsmash_", "" ).Replace( '_', ' ' );
		return char.ToUpperInvariant( name[0] ) + name[1..];
	}

	public bool IsVoting => Match.Phase is RoundPhase.MapSelection or RoundPhase.Vote;

	public void SelectArena( int index )
	{
		if ( !IsVoting ) return;
		if ( Networking.IsHost )
		{
			if ( Connection.Local is { } local ) RegisterVote( local.Id, index );
		}
		else RpcVoteForArena( index );
	}

	[Rpc.Host]
	private void RpcVoteForArena( int index )
	{
		if ( Rpc.Caller is { } caller ) RegisterVote( caller.Id, index );
	}

	private void RegisterVote( Guid voter, int index )
	{
		if ( !Networking.IsHost || !IsVoting || !GetArenaChoice( index ).IsValid() ) return;
		if ( !Connection.All.Any( c => c.Id == voter && c.IsActive ) ) return;
		votes[voter] = index;
		UpdateArenaVoteCounts();
	}

	private void UpdateArenaVoteCounts()
	{
		ArenaVoteCounts.Clear();
		foreach ( var choice in votes.Values.GroupBy( index => index ) ) ArenaVoteCounts[choice.Key] = choice.Count();
	}

	internal void RemoveVoter( Guid voter )
	{
		if ( votes.Remove( voter ) ) UpdateArenaVoteCounts();
	}

	internal void ClearVotes()
	{
		votes.Clear();
		ArenaVoteCounts.Clear();
	}

	internal SceneFile GetDefaultArena() => ArenaChoices.FirstOrDefault( choice => choice.IsValid() );

	internal SceneFile GetWinningArena()
	{
		return ArenaVoteCounts.Where( vote => vote.Value > 0 && GetArenaChoice( vote.Key ).IsValid() )
			.OrderByDescending( vote => vote.Value )
			.ThenByDescending( vote => IsCurrentArena( vote.Key ) )
			.ThenBy( vote => vote.Key )
			.Select( vote => GetArenaChoice( vote.Key ) )
			.FirstOrDefault();
	}
}
