namespace NeoSmash;

public sealed class PlayerPresentation : Component
{
	[Property] public string LauncherHoldType { get; set; } = "rpg";
	[Property] public int LauncherPose { get; set; }

	private PlayerPawn Player => Components.Get<PlayerPawn>( FindMode.EverythingInSelf );
	private PlayerController Controller => Player.Controller;

	internal LauncherPresentation Visuals => Components.Get<LauncherPresentation>( FindMode.EverythingInSelf );

	protected override void OnUpdate()
	{
		var renderer = Controller?.Renderer;
		if ( !renderer.IsValid() ) return;

		var visible = !Player.Life.IsDiving && Player.Team != Team.Spectator;
		var firstPerson = !IsProxy && visible && !Controller.ThirdPerson;
		var renderType = firstPerson ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
		var prefab = visible ? Player.Weapon.Launcher?.VisualPrefab : null;

		if ( renderer.UseAnimGraph && renderer.Animation is { } animation )
		{
			animation.Parameters.TrySet( "holdtype", prefab.IsValid() ? LauncherHoldType : "none" );
			animation.Parameters.TrySet( "holdtype_pose", LauncherPose );
		}

		Visuals.UpdateVisuals( prefab, renderer, firstPerson );
		var worldLauncher = Visuals.WorldLauncher;
		foreach ( var model in renderer.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( worldLauncher.IsValid() && (model.GameObject == worldLauncher || worldLauncher.IsDescendant( model.GameObject )) )
				continue;

			model.Enabled = visible;
			if ( visible && model.RenderType != renderType )
				model.RenderType = renderType;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void ShotFired( string sound, Vector3 muzzle )
	{
		var renderer = Controller?.Renderer;
		if ( renderer.IsValid() && renderer.UseAnimGraph && renderer.Animation is { } animation )
			animation.Parameters.TrySet( "b_attack", true );

		if ( !string.IsNullOrEmpty( sound ) ) Sound.Play( sound, muzzle );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	internal void PickupCollected( string sound ) => Sound.Play( sound );
}
