using System;

namespace NeoSmash;

/// <summary>
/// Вешается на труп, созданный PlayerController.CreateRagdoll(),
/// либо на отвязанный DiveBody. Позу и модель копирует движок.
/// </summary>
[Title( "Neo-Smash Ragdoll" )]
public sealed class RagdollLifetime : Component, IRoundReset
{
	void IRoundReset.ResetForRound() => GameObject.Destroy();

	[Property] public float Lifetime { get; set; } = 15f;

	/// <summary>true — тело уже летит (дайв/нокдаун), скорость не трогаем.</summary>
	[Property] public bool PreserveVelocity { get; set; }

	public Vector3 Velocity { get; set; }

	private TimeUntil die;
	private bool velocityApplied;

	protected override void OnStart()
	{
		die = Lifetime;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		if ( !PreserveVelocity && !velocityApplied )
		{
			var physics = Components.Get<ModelPhysics>();

			if ( physics.IsValid() && physics.Bodies.Count > 0 )
			{
				foreach ( var part in physics.Bodies )
					if ( part.Component.IsValid() )
						part.Component.Velocity = Velocity;

				velocityApplied = true;
			}
		}

		if ( die ) GameObject.Destroy();
	}
}
