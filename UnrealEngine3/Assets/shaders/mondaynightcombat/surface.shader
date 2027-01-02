import sbox.surface.v1;

public struct ArenaLighting
{
	public float4 Scale : COLOR0;
}

[Stream( Stream.Color ), Stream( Stream.SecondaryUv )]
public struct MondayNightCombatSurface : ISurface
{
	typealias Varyings = ArenaLighting;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;
	Texture2D TeamMask;
	[Srgb] Texture2D Emission;
	Texture2D Lightmap;
	bool Baked;
	bool Sky;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	float Opacity;
	bool HasNormal;
	bool PackedEmission;
	float3 Tint;
	float3 EmissionColor;
	float3 Primary;
	float3 Secondary;
	float3 Tertiary;

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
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
		if ( Translucent ) o.Opacity = Opacity;
		if ( Sky )
		{
			o.Emission = o.Albedo;
			o.Albedo = 0;
		}
		else if ( Baked )
		{
			float3 light = i.Sample( Lightmap, i.Uv2 ).rgb * (2 * i.Varyings.Scale.rgb);
			o.Emission += o.Albedo * light * light;
			o.Albedo *= 0.25;
		}
		if ( HasNormal )
		{
			float2 xy = i.Sample( Normal, i.Uv ).rg * 2 - 1;
			o.Normal = i.ToWorld( float3( xy, sqrt( saturate( 1 - dot( xy, xy ) ) ) ) );
		}
	}
}
