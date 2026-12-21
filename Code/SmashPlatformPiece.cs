using System;

namespace NeoSmash;

[Title( "Smash Platform Piece" )]
public sealed class SmashPlatformPiece : Component
{
	[Property, Title( "Manual Neighbors (optional)" )]
	public List<SmashPlatformPiece> ManualNeighbors { get; set; } = new();

	[Property, Title( "Piece Base Mass (kg)" )]
	public float PieceMass { get; set; } = 350f;

	public SmashPlatform ParentPlatform { get; private set; }
	public SmashPlatformPiece GroupRoot { get; private set; }
	public bool IsDetached { get; private set; }
	public BBox InitialLocalBounds { get; private set; }

	private Transform initialLocalTransform;
	private bool boundsCached;
	private TimeUntil stabilizePhysicsTimer;
	private bool isStabilizingPhysics;

	protected override void OnAwake()
	{
		ParentPlatform = Components.GetInAncestors<SmashPlatform>();
		initialLocalTransform = LocalTransform;
		CacheInitialBounds();
	}

	protected override void OnFixedUpdate()
	{
		if ( !isStabilizingPhysics ) return;

		if ( stabilizePhysicsTimer )
		{
			isStabilizingPhysics = false;
			return;
		}

		if ( IsDetached && GroupRoot == this )
		{
			var rb = Components.Get<Rigidbody>();
			if ( rb.IsValid() && rb.MotionEnabled )
			{
				rb.Velocity = rb.Velocity.ClampLength( 520f );
				rb.AngularVelocity = rb.AngularVelocity.ClampLength( 8f );
			}
		}

		if ( ParentPlatform.IsValid() && ParentPlatform.Body.IsValid() && ParentPlatform.Body.MotionEnabled )
		{
			ParentPlatform.Body.Velocity = ParentPlatform.Body.Velocity.ClampLength( 520f );
			ParentPlatform.Body.AngularVelocity = ParentPlatform.Body.AngularVelocity.ClampLength( 8f );
		}
	}

	internal void CacheInitialBounds()
	{
		if ( !ParentPlatform.IsValid() )
			ParentPlatform = Components.GetInAncestors<SmashPlatform>();

		if ( !ParentPlatform.IsValid() ) return;

		var worldBox = GetRawWorldBounds();
		var platformTx = ParentPlatform.WorldTransform;

		var corners = new Vector3[]
		{
			new( worldBox.Mins.x, worldBox.Mins.y, worldBox.Mins.z ),
			new( worldBox.Maxs.x, worldBox.Mins.y, worldBox.Mins.z ),
			new( worldBox.Mins.x, worldBox.Maxs.y, worldBox.Mins.z ),
			new( worldBox.Maxs.x, worldBox.Maxs.y, worldBox.Mins.z ),
			new( worldBox.Mins.x, worldBox.Mins.y, worldBox.Maxs.z ),
			new( worldBox.Maxs.x, worldBox.Mins.y, worldBox.Maxs.z ),
			new( worldBox.Mins.x, worldBox.Maxs.y, worldBox.Maxs.z ),
			new( worldBox.Maxs.x, worldBox.Maxs.y, worldBox.Maxs.z ),
		};

		var min = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new Vector3( float.MinValue, float.MinValue, float.MinValue );

		foreach ( var c in corners )
		{
			var localPt = platformTx.PointToLocal( c );
			min = Vector3.Min( min, localPt );
			max = Vector3.Max( max, localPt );
		}

		InitialLocalBounds = new BBox( min, max );
		boundsCached = true;
	}

	internal BBox GetWorldPieceBounds()
	{
		if ( !boundsCached ) CacheInitialBounds();
		return GetRawWorldBounds();
	}

	private BBox GetRawWorldBounds()
	{
		var min = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new Vector3( float.MinValue, float.MinValue, float.MinValue );
		bool found = false;

		foreach ( var mr in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( mr.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this ) continue;
			if ( mr.Model.IsValid() )
			{
				var b = mr.Bounds;
				min = Vector3.Min( min, b.Mins );
				max = Vector3.Max( max, b.Maxs );
				found = true;
			}
		}

		if ( !found )
		{
			foreach ( var mc in Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( mc.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this ) continue;
				if ( mc.Model.IsValid() )
				{
					var b = mc.Model.Bounds.Transform( mc.WorldTransform );
					min = Vector3.Min( min, b.Mins );
					max = Vector3.Max( max, b.Maxs );
					found = true;
				}
			}
		}

		if ( !found )
		{
			foreach ( var col in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( col.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this ) continue;
				var b = col.GameObject.GetBounds();
				if ( b.Size.LengthSquared > 0.001f )
				{
					min = Vector3.Min( min, b.Mins );
					max = Vector3.Max( max, b.Maxs );
					found = true;
				}
			}
		}

		if ( !found )
		{
			var p = WorldPosition;
			return new BBox( p - 4f, p + 4f );
		}

		return new BBox( min, max );
	}

	internal List<Vector3> GetMeshVerticesWorld()
	{
		var result = new List<Vector3>();

		foreach ( var mc in Components.GetAll<MeshComponent>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( mc.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this ) continue;

			if ( mc.Mesh is not null )
			{
				var tx = mc.WorldTransform;
				foreach ( var v in mc.Mesh.GetVertexPositions() )
				{
					result.Add( tx.PointToWorld( v ) );
				}
			}
			else if ( mc.Model.IsValid() )
			{
				var tx = mc.WorldTransform;
				foreach ( var v in mc.Model.GetVertices() )
				{
					result.Add( tx.PointToWorld( v.Position ) );
				}
			}
		}

		if ( result.Count == 0 )
		{
			foreach ( var mr in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( mr.Components.GetInAncestorsOrSelf<SmashPlatformPiece>() != this ) continue;
				if ( mr.Model.IsValid() )
				{
					var tx = mr.WorldTransform;
					foreach ( var v in mr.Model.GetVertices() )
					{
						result.Add( tx.PointToWorld( v.Position ) );
					}
				}
			}
		}

		return result;
	}

	protected override void DrawGizmos()
	{
		if ( Game.IsPlaying ) return;
		if ( !Gizmo.IsSelected ) return;

		if ( !ParentPlatform.IsValid() )
			ParentPlatform = Components.GetInAncestors<SmashPlatform>();

		if ( ParentPlatform.IsValid() )
		{
			ParentPlatform.DrawPieceNeighborhoodGizmos( this );
		}
	}

	internal void FormDetachedGroup( List<SmashPlatformPiece> followers, Vector3 impulse )
	{
		if ( !Networking.IsHost ) return;

		var followerIds = followers
			.Where( f => f.IsValid() && f != this )
			.Select( f => f.GameObject.Id )
			.ToList();

		ApplyFormDetachedGroup( followerIds, impulse );
		BroadcastFormDetachedGroup( followerIds, impulse );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastFormDetachedGroup( List<Guid> followerIds, Vector3 impulse )
	{
		if ( Networking.IsHost ) return;
		ApplyFormDetachedGroup( followerIds, impulse );
	}

	private void ApplyFormDetachedGroup( List<Guid> followerIds, Vector3 impulse )
	{
		if ( !ParentPlatform.IsValid() ) return;

		var rootWorldTx = WorldTransform;
		float totalChunkMass = MathF.Max( 10f, PieceMass );

		var followerWorldTransforms = new Dictionary<Guid, Transform>();
		if ( followerIds is not null )
		{
			foreach ( var id in followerIds )
			{
				var obj = Scene.Directory.FindByGuid( id );
				if ( obj.IsValid() )
				{
					followerWorldTransforms[id] = obj.WorldTransform;
				}
			}
		}

		if ( Network.Active )
		{
			GameObject.Network.Interpolation = false;
		}

		GameObject.SetParent( null, true );
		WorldTransform = rootWorldTx;
		IsDetached = true;
		GroupRoot = this;
		GameObject.Tags.Add( "smash_debris" );

		if ( Network.Active )
		{
			GameObject.Network.ClearInterpolation();
			GameObject.Network.Interpolation = true;
		}

		var rb = Components.GetOrCreate<Rigidbody>();
		rb.MotionEnabled = true;

		if ( followerIds is not null )
		{
			foreach ( var id in followerIds )
			{
				var followerObj = Scene.Directory.FindByGuid( id );
				if ( !followerObj.IsValid() ) continue;

				var followerPiece = followerObj.Components.Get<SmashPlatformPiece>();
				if ( !followerPiece.IsValid() ) continue;

				totalChunkMass += MathF.Max( 10f, followerPiece.PieceMass );

				var oldRb = followerPiece.Components.Get<Rigidbody>();
				if ( oldRb.IsValid() )
				{
					oldRb.Destroy();
				}

				if ( Network.Active )
				{
					followerPiece.GameObject.Network.Interpolation = false;
				}

				followerPiece.GameObject.SetParent( GameObject, true );
				if ( followerWorldTransforms.TryGetValue( id, out var savedTx ) )
				{
					followerPiece.WorldTransform = savedTx;
				}

				followerPiece.IsDetached = true;
				followerPiece.GroupRoot = this;
				followerPiece.GameObject.Tags.Add( "smash_debris" );

				if ( Network.Active )
				{
					followerPiece.GameObject.Network.ClearInterpolation();
					followerPiece.GameObject.Network.Interpolation = true;
				}
			}
		}

		// Задаём тяжёлую массу обломку (сумма масс всех склеенных деталей),
		// чтобы игрок не мог пинать и сдвигать бетонные обломки ногами при ходьбе
		rb.MassOverride = totalChunkMass;
		rb.LinearDamping = 0.35f;
		rb.AngularDamping = 0.6f;

		var outwardDir = Vector3.Zero;
		if ( ParentPlatform.IsValid() )
		{
			var away = WorldPosition - ParentPlatform.WorldPosition;
			if ( away.LengthSquared > 0.01f )
				outwardDir = away.Normal;
		}

		rb.Velocity = outwardDir * 35f;
		rb.AngularVelocity = Vector3.Zero;

		if ( impulse.LengthSquared > 0.01f )
		{
			float maxImpulse = MathF.Min( totalChunkMass * ParentPlatform.MaximumKickSpeed, 25000f );
			rb.ApplyImpulse( impulse.ClampLength( maxImpulse ) );
		}

		stabilizePhysicsTimer = 0.12f;
		isStabilizingPhysics = true;

		if ( Network.Active )
		{
			GameObject.Network.ClearInterpolation();
		}

		// Пересчитываем оставшуюся массу главной платформы
		ParentPlatform.UpdateRemainingMass();
	}

	internal void ResetPiece()
	{
		if ( !ParentPlatform.IsValid() ) return;

		isStabilizingPhysics = false;

		var rb = Components.Get<Rigidbody>();
		if ( rb.IsValid() )
		{
			rb.Destroy();
		}

		if ( Network.Active )
		{
			GameObject.Network.Interpolation = false;
		}

		GameObject.SetParent( ParentPlatform.GameObject, false );
		LocalTransform = initialLocalTransform;
		IsDetached = false;
		GroupRoot = null;
		GameObject.Tags.Remove( "smash_debris" );

		if ( Network.Active )
		{
			GameObject.Network.ClearInterpolation();
			GameObject.Network.Interpolation = true;
		}
	}
}
