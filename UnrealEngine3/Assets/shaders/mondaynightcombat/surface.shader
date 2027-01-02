import sbox.surface.v1;

public struct MondayNightCombatSurface : ISurface
{
	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;
	Texture2D TeamMask;
	[Srgb] Texture2D Emission;
	bool HasNormal;
	bool PackedEmission;
	float3 Tint;
	float3 EmissionColor;
	float3 Primary;
	float3 Secondary;
	float3 Tertiary;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float3 color = i.Sample( Color, i.Uv ).rgb;
		float3 mask = i.Sample( TeamMask, i.Uv ).rgb;
		float3 tint = lerp( Tint, Tertiary, mask.b );
		tint = lerp( tint, Secondary, mask.g );
		tint = lerp( tint, Primary, mask.r );
		o.Albedo = color * tint * i.VertexTint.rgb;
		float3 emission = i.Sample( Emission, i.Uv ).rgb;
		o.Emission = (PackedEmission ? emission.ggg : emission) * EmissionColor;
		o.Roughness = lerp( 0.77, 0.22, i.Sample( Specular, i.Uv ).r );
		if ( HasNormal )
		{
			float2 xy = i.Sample( Normal, i.Uv ).rg * 2 - 1;
			o.Normal = i.ToWorld( float3( xy, sqrt( saturate( 1 - dot( xy, xy ) ) ) ) );
		}
	}
}
