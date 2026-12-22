
namespace NeoSmash;

public sealed class LauncherPresentation : Component, ICameraModifier
{
	[Property] public string GripBone { get; set; } = "hold_R";
	[Property] public string FallbackGripBone { get; set; } = "hand_R";

	private GameObject firstPersonModel;
	private GameObject heldModel;
	private GameObject activePrefab;
	private GameObject grip;
	private Transform firstPersonPose;

	internal GameObject WorldLauncher => heldModel;

	int ICameraModifier.CameraOrder => 200;

	private GameObject FindGrip( SkinnedModelRenderer renderer )
	{
		var bone = renderer.GetBoneObject( GripBone );
		if ( bone.IsValid() || string.IsNullOrEmpty( FallbackGripBone ) ) return bone;
		return renderer.GetBoneObject( FallbackGripBone );
	}

	internal GameObject CreateWorldLauncherObject( SkinnedModelRenderer renderer, GameObject prefab )
	{
		return CreateModel( prefab, FindGrip( renderer ), false, out _ );
	}

	private static GameObject CreateModel( GameObject prefab, GameObject parent, bool firstPerson, out Transform pose )
	{
		pose = default;
		if ( !parent.IsValid() || !prefab.IsValid() ) return null;

		var rig = prefab.Components.Get<LauncherModel>();
		var poseObject = firstPerson ? rig?.FirstPersonPose : rig?.HandPose;
		if ( !poseObject.IsValid() ) return null;
		pose = poseObject.LocalTransform;

		var model = prefab.Clone( new CloneConfig { Parent = parent, Transform = parent.WorldTransform } );
		model.Name = firstPerson ? "First Person Launcher" : "Held Launcher";
		model.NetworkMode = NetworkMode.Never;
		model.LocalTransform = pose;
		foreach ( var renderer in model.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			renderer.RenderOptions.Game = !firstPerson;
			renderer.RenderOptions.Overlay = firstPerson;
			if ( firstPerson ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		return model;
	}

	internal void UpdateVisuals( GameObject prefab, SkinnedModelRenderer renderer, bool firstPerson )
	{
		if ( activePrefab != prefab )
		{
			DestroyModels();
			activePrefab = prefab;
		}

		if ( !prefab.IsValid() ) return;
		var hand = FindGrip( renderer );
		if ( hand != grip )
		{
			if ( heldModel.IsValid() ) heldModel.Destroy();
			grip = hand;
			heldModel = CreateModel( prefab, grip, false, out _ );
		}

		if ( !IsProxy && !firstPersonModel.IsValid() && Scene.Camera.IsValid() )
			firstPersonModel = CreateModel( prefab, Scene.Camera.GameObject, true, out firstPersonPose );

		if ( firstPersonModel.IsValid() ) firstPersonModel.Enabled = firstPerson;
		if ( heldModel.IsValid() )
		{
			var renderType = firstPerson ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
			foreach ( var model in heldModel.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
				if ( model.RenderType != renderType ) model.RenderType = renderType;
		}
	}

	void ICameraModifier.PostCameraSetup( CameraComponent camera, in CameraView view )
	{
		if ( IsProxy || camera != Scene.Camera || !firstPersonModel.IsValid() || !firstPersonModel.Enabled ) return;

		firstPersonModel.WorldPosition = view.Transform.PointToWorld( firstPersonPose.Position );
		firstPersonModel.WorldRotation = view.Rotation * firstPersonPose.Rotation;
	}

	protected override void OnDestroy() => DestroyModels();

	private void DestroyModels()
	{
		if ( firstPersonModel.IsValid() ) firstPersonModel.Destroy();
		if ( heldModel.IsValid() ) heldModel.Destroy();
		firstPersonModel = null;
		heldModel = null;
		grip = null;
	}
}
