namespace NeoSmash;

public sealed class RoundAudio : Component
{
	[Property] public SoundEvent RoundMusic { get; set; }
	[Property] public SoundEvent RoundPrepareSound { get; set; }
	[Property] public SoundEvent RoundStartSound { get; set; }
	[Property] public SoundEvent PhaseTwoSound { get; set; }
	[Property] public SoundEvent RoundEndSound { get; set; }
	[Property] public SoundEvent LastAntSound { get; set; }

	private SoundHandle activeMusic;

	internal void PlayCue( SoundEvent sound )
	{
		if ( sound.IsValid() ) BroadcastCue( sound.ResourceName );
	}

	internal void StartMusic()
	{
		if ( RoundMusic.IsValid() ) BroadcastRoundMusic( RoundMusic.ResourceName );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastCue( string path ) => Sound.Play( path );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastRoundMusic( string path )
	{
		StopActiveMusic();
		activeMusic = Sound.Play( path );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void StopMusic() => StopActiveMusic();

	protected override void OnDestroy() => StopActiveMusic();

	private void StopActiveMusic()
	{
		activeMusic?.Stop( 0.0f );
		activeMusic = null;
	}
}
