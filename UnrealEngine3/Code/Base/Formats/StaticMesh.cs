namespace UnrealEngine3;

internal readonly record struct MeshSection( int Material, int First, int Count, int Start, int End, int Slot = 0 );

internal readonly ref struct StaticMesh
{
	public readonly int Body, Count;
	public readonly MeshSection[] Sections;
	public readonly ReadOnlySpan<byte> Indices, Collision;
	readonly ReadOnlySpan<byte> positions, attributes;
	readonly int stride, uvCount;
	readonly bool full;

	public StaticMesh( Reader r )
	{
		Body = r.Int();
		r.Array( 32 ); // Collision tree
		Collision = r.Array( 8 );
		r.Skip( 4 );
		if ( r.Int() < 1 ) throw new InvalidDataException( "Missing static mesh LOD" );
		r.Skip( 16 ); // Stripped source triangles

		Sections = new MeshSection[r.Int()];
		for ( int i = 0; i < Sections.Length; i++ )
		{
			int material = r.Int();
			r.Skip( 12 );
			Sections[i] = new( material, r.Int(), checked(r.Int() * 3), r.Int(), r.Int(), r.Int() );
			r.Skip( checked(r.Int() * 8 + 1) ); // Fragment ranges and platform flag
		}

		r.Skip( 8 );
		positions = r.Array( 12 );
		uvCount = r.Int();
		stride = r.Int();
		r.Skip( 4 );
		full = r.Int() != 0;
		attributes = r.Array( stride );
		r.Skip( 4 ); // Color stride
		if ( r.Int() > 0 ) r.Array( 4 ); // Vertex colors
		r.Array( 4 ); // Shadow extrusion distances
		r.Array( 4 ); // Shadow volume data
		Count = r.Int();
		Indices = r.Array( 2 );
	}

	public Vector3 Position( int index ) => new Reader( positions[(index * 12)..] ).Vector();
	public Reader Attributes( int index ) => new( attributes[(index * stride)..] );
	public Vector2 UV( ref Reader r ) => full ? new( r.Float(), r.Float() ) : new( r.Half(), r.Half() );
	public Vector2 LightmapUV( ref Reader r, Vector2 uv ) => uvCount > 1 ? UV( ref r ) : uv;
}
