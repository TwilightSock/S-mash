using System;
using Sandbox.Network;

namespace NeoSmash;

public sealed class PlayerSpawner : Component, Component.INetworkListener
{
	private MatchDirector Match => Components.Get<MatchDirector>( FindMode.EverythingInSelf );
	[Property, Group( "Prefabs" )] public GameObject PlayerPrefab { get; set; }

	private bool creatingLobby;

	internal bool EnsureLobby()
	{
		if ( !Networking.IsActive )
		{
			if ( !creatingLobby )
			{
				creatingLobby = true;
				Networking.CreateLobby( new LobbyConfig { Name = "Neo-Smash", MaxPlayers = 16 } );
			}
			return false;
		}

		return true;
	}

	internal void SpawnActiveConnections()
	{
		foreach ( var channel in Connection.All.Where( c => c.IsActive ) ) SpawnPlayer( channel );
		if ( Connection.Local is not null ) SpawnPlayer( Connection.Local );
	}

	public void OnActive( Connection channel )
	{
		if ( !Networking.IsHost || !Match.CanSpawnPlayers ) return;
		Match.EnsureNetworkObjects();
		SpawnPlayer( channel );
	}

	public void OnDisconnected( Connection channel )
	{
		if ( !Networking.IsHost ) return;

		foreach ( var player in Match.Players.Where( p => p.Network.Owner == channel ).ToArray() )
		{
			Match.RemovePlayer( player );
			player.GameObject.Destroy();
		}

		Match.RemoveConnection( channel.Id );
	}

	private void SpawnPlayer( Connection channel )
	{
		if ( channel is null || !PlayerPrefab.IsValid() ) return;

		var match = Match;
		if ( !match.Arena.IsValid() || match.Players.Any( player => player.Network.Owner == channel ) ) return;

		var kind = match.IsSecondPhase ? SpawnRole.SpectatorArena : SpawnRole.SpectatorStart;
		var occupiedSpawns = match.Players.Select( player => player.WorldPosition ).ToArray();
		var spot = match.Arena.FindSpawn( kind, occupiedSpawns, 16 );
		if ( spot is null )
		{
			Log.Warning( $"No spectator spawn available in {Scene.Name} ({kind})" );
			return;
		}

		var playerObj = PlayerPrefab.Clone( new CloneConfig { Name = channel.DisplayName, Transform = spot.Value, StartEnabled = false } );
		var player = playerObj.Components.Get<PlayerPawn>( FindMode.EverythingInSelf );
		if ( !player.IsValid()
			|| !player.Controller.IsValid()
			|| !player.Controller.Renderer.IsValid()
			|| !player.Weapon.IsValid()
			|| !player.Life.IsValid()
			|| !player.CameraView.IsValid()
			|| !player.Course.IsValid()
			|| !player.Presentation.IsValid() )
		{
			Log.Warning( "The player prefab needs PlayerPawn, PlayerLoadout, PlayerHealth, CourseProgress, PlayerPresentation, ObserverCamera and a linked PlayerController." );
			playerObj.Destroy();
			return;
		}

		player.PlayerName = channel.DisplayName;
		player.PrepareSpawn( Team.Spectator, spot.Value );
		if ( !playerObj.NetworkSpawn( new NetworkSpawnOptions
		{
			Owner = channel,
			StartEnabled = true,
			OrphanedMode = NetworkOrphaned.Destroy
		} ) ) playerObj.Destroy();
	}
}
