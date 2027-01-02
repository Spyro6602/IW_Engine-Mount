namespace UnrealEngine3.MondayNightCombat;

internal sealed class Arena( BaseFileSystem files, string file, int version, string title ) : MapScene( files, file, version )
{
	public override string Title => title;
	FunlandMaterials funland;

	protected override Stream OpenLevel()
	{
		var delta = $"HostileGame/Patches/Maps/{System.IO.Path.GetFileName( file )}.patch";
		if ( !files.FileExists( delta ) ) return base.OpenLevel();
		using var original = base.OpenLevel();
		using var patch = files.OpenRead( delta );
		return PackagePatch.Apply( original, patch );
	}

	protected override void BuildScene()
	{
		try
		{
			base.BuildScene();
		}
		finally
		{
			funland?.Dispose();
			funland = null;
		}
	}

	internal override Kind ActorType( ReadOnlySpan<byte> type )
	{
		if ( type.SequenceEqual( "HPlayerStart"u8 ) ) return Kind.Start;
		if ( type.SequenceEqual( "HStaticMeshSpecialCollision"u8 ) ) return Kind.Mesh;
		return base.ActorType( type );
	}

	protected override void Environment( GameObject root )
	{
		root.AddComponent<AmbientLight>().Color = new Color( 0.68f, 0.73f, 0.84f );
		var sun = new GameObject( true, "Sun" ) { WorldRotation = Rotation.From( 54, 38, 0 ) };
		var light = sun.AddComponent<DirectionalLight>();
		light.LightColor = new Color( 1f, 0.92f, 0.84f ) * 1.35f;
		light.Shadows = false;
	}

	internal override Material Surface( Material material, string name, Texture atlas )
	{
		string key = System.IO.Path.GetFileName( name ).ToLowerInvariant();
		if ( key.Contains( "archfog" ) || key.Contains( "shadowcaster" ) || key.Contains( "light_block" ) ) return null;
		bool barrier = key.Contains( "spawn_barrier" );
		bool glass = (key.Contains( "glass" ) && !key.Contains( "advertscreen" )) || barrier || key.Contains( "forcefield" );
		bool sky = key.Contains( "skydome" );
		if ( name.StartsWith( "HDLC2/", StringComparison.OrdinalIgnoreCase ) )
		{
			funland ??= new FunlandMaterials( (Mount)Host, files, version );
			material = funland.Get( name ) ?? material;
		}
		if ( material is null or { IsError: true } )
		{
			string image = key switch
			{
				"m_advertscreen" => "HDeco_Logos/Textures/T_Advert_MNC",
				"m_advertscreen_wide" => "HDeco_Logos/Textures/T_Advert_Banner_Spunk",
				"m_spawnscreen" => "HDeco_Logos/Textures/spawner_on",
				"m_countdownclock" => "HDeco_Logos/Textures/T_Advert_MNC",
				_ => null
			};
			var data = new MaterialData();
			if ( image != null ) data.Textures["Diffuse"] = $"mount://{Host.Ident}/textures/{image}.vtex";
			else if ( !glass ) data.Vectors["DiffuseColor"] = new Vector3( 0.12f, 0.15f, 0.2f );
			material = MondayNightCombat.Surface.Create( (Mount)Host, $"{Path}/{name}", data );
		}
		if ( atlas == null && !glass && !sky ) return material;
		var copy = material.CreateCopy();
		if ( glass )
		{
			copy.SetFeature( "F_TRANSLUCENT", 1 );
			copy.Set( "g_flOpacity", barrier ? 0.12f : 0.25f );
			if ( barrier ) copy.Set( "g_vTint", key.Contains( "team1" ) ? new Vector3( 0.05f, 0.5f, 1 ) : new Vector3( 1, 0.26f, 0.04f ) );
		}
		if ( sky ) copy.Set( "g_bSky", true );
		else if ( atlas != null )
		{
			copy.Set( "g_tLightmap", atlas );
			copy.Set( "g_bBaked", true );
		}
		return copy;
	}
}
