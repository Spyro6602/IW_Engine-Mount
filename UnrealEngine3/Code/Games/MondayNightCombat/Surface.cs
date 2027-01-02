namespace UnrealEngine3.MondayNightCombat;

internal static class Surface
{
	public static Material Create( Mount mount, string path, MaterialData data, Func<string, Texture> local = null )
	{
		Texture Load( string key )
		{
			if ( key == null ) return null;
			if ( local?.Invoke( key ) is { } texture ) return texture;
			return mount.GetByPath( key ) == null ? null : Texture.Load( key );
		}

		Texture Map( string name ) => Load( data.Textures.GetValueOrDefault( name ) );
		Vector3 Color( string name, Vector3 fallback ) => data.Vectors.GetValueOrDefault( name, fallback );

		var diffuse = Map( "Diffuse" ) ?? Map( "Texture" ) ?? Map( "Tex" );
		if ( diffuse == null && path.Contains( "/M_AdvertScreen_", StringComparison.OrdinalIgnoreCase ) )
			diffuse = Load( $"mount://{mount.Ident}/textures/HDeco_Logos/Textures/T_Advert_MNC.vtex" );
		if ( diffuse == null && path.Contains( "/M_Crowd_Cards", StringComparison.OrdinalIgnoreCase ) )
			diffuse = Load( $"mount://{mount.Ident}/textures/HCrowd/Textures/t_crowd_frames.vtex" );
		if ( diffuse == null )
		{
			foreach ( var (name, reference) in data.References )
			{
				if ( !name.Contains( "diff", StringComparison.OrdinalIgnoreCase ) && !name.EndsWith( "_D", StringComparison.OrdinalIgnoreCase ) && !name.StartsWith( "t_sky", StringComparison.OrdinalIgnoreCase ) && !name.Contains( "skybox", StringComparison.OrdinalIgnoreCase )
					&& data.References.Count != 1 ) continue;
				diffuse = Load( reference );
				if ( diffuse != null ) break;
			}
		}

		var material = Material.Create( path, "shaders/mondaynightcombat/surface.shader" );
		var normal = Map( "NormalMap" ) ?? Map( "Normal" );
		var tint = Color( "DiffuseMultiplier", Vector3.One );
		if ( data.Vectors.TryGetValue( "TintColor", out var painted ) )
		{
			float peak = Math.Max( painted.x, Math.Max( painted.y, painted.z ) );
			if ( peak > 0 ) tint *= painted / peak;
		}
		if ( diffuse == null || data.Textures.Count == 0 )
		{
			tint = Path.GetFileNameWithoutExtension( path ).ToLowerInvariant() switch
			{
				"m_black" => new Vector3( 0.02f ),
				"m_teamcolor" or "m_orange" => new( 1, 0.18f, 0.02f ),
				"m_glowblue" => new( 0.03f, 0.35f, 1 ),
				_ => Color( "DiffuseColor", tint )
			};
		}

		material.Set( "g_tColor", diffuse ?? Texture.White );
		material.Set( "g_vTint", tint );
		material.Set( "g_tNormal", normal ?? Texture.White );
		material.Set( "g_bHasNormal", normal != null );
		material.Set( "g_tSpecular", Map( "Specular" ) ?? Texture.Black );
		material.Set( "g_bPackedEmission", data.Textures.ContainsKey( "NormalMap" ) || data.Textures.ContainsKey( "TeamColorMask" ) );
		material.Set( "g_tEmission", Map( "Emissive" ) ?? Map( "EmissiveMask" ) ?? Texture.Black );
		material.Set( "g_vEmissionColor", Color( "EmissiveMultiplier", Vector3.One ) );
		material.Set( "g_tTeamMask", Map( "TeamColorMask" ) ?? Texture.Black );
		material.Set( "g_vPrimary", Color( "PrimaryColor", new( 1, 0.18f, 0.02f ) ) );
		material.Set( "g_vSecondary", Color( "SecondaryColor", Vector3.One ) );
		material.Set( "g_vTertiary", Color( "TertiaryColor", Vector3.One ) );
		return material;
	}
}
