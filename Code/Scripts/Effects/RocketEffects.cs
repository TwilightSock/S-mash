using System.Threading.Tasks;

namespace NeoSmash;

public sealed class RocketEffects : Component
{
	[Property] public GameObject IgnitionEffects { get; set; }
	[Property] public GameObject RocketExplosionPrefab { get; set; }
	[Property] public SoundEvent ImpactSound { get; set; }
	[Property] public Color FlashColor { get; set; } = new( 1f, 0.55f, 0.15f );
	[Property] public float FlashRadius { get; set; } = 420f;
	[Property] public float FlashSeconds { get; set; } = 0.14f;
	[Property] public float ExplosionEffectSeconds { get; set; } = 3f;

	private RocketProjectile Projectile => Components.Get<RocketProjectile>();
	private bool fxStarted;

	protected override void OnUpdate()
	{
		if ( fxStarted || !Projectile.Ignited ) return;
		fxStarted = true;
		if ( IgnitionEffects.IsValid() ) IgnitionEffects.Enabled = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Explode( Vector3 position )
	{
		if ( ImpactSound.IsValid() ) Sound.Play( ImpactSound, position );
		if ( RocketExplosionPrefab.IsValid() )
		{
			var vfx = RocketExplosionPrefab.Clone( position );
			vfx.NetworkMode = NetworkMode.Never;
			_ = DestroyAfterDelay( vfx, ExplosionEffectSeconds );
		}

		var flashObj = new GameObject( true, "Rocket Explosion Flash" );
		flashObj.WorldPosition = position;
		flashObj.NetworkMode = NetworkMode.Never;

		var light = flashObj.Components.Create<PointLight>();
		light.LightColor = FlashColor;
		light.Radius = FlashRadius;
		light.Attenuation = 1.5f;

		_ = DestroyAfterDelay( flashObj, FlashSeconds );
	}

	private static async Task DestroyAfterDelay( GameObject obj, float seconds )
	{
		await GameTask.DelaySeconds( seconds );
		if ( obj.IsValid() ) obj.Destroy();
	}
}
