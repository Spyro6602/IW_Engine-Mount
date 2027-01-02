namespace UnrealEngine3;

internal struct Bone
{
	public string Name;
	public int Parent;
	public Transform Bind;
	public BBox Bounds;
}

internal sealed partial class ModelLoader
{
	static Bone[] ReadBones( ref Reader r, float scale )
	{
		r.Skip( 24 ); // Origin and rotation origin
		var bones = new Bone[r.Int()];
		for ( int i = 0; i < bones.Length; i++ )
		{
			ref var bone = ref bones[i];
			bone.Name = r.Name();
			r.Skip( 4 );
			var rotation = new Rotation( -r.Float(), r.Float(), -r.Float(), r.Float() ).Normal;
			var local = new Transform( r.Vector() * scale, rotation );
			r.Skip( 4 );
			bone.Parent = r.Int();
			r.Skip( 4 );
			bone.Bind = i == 0 ? local : bones[bone.Parent].Bind.ToWorld( local );
		}

		return bones;
	}

	void ReadSkeletal( ModelBuilder builder, ref Reader r )
	{
		float scale = Host.Scale;
		var materials = new int[r.Int()];
		for ( int i = 0; i < materials.Length; i++ ) materials[i] = r.Int();
		var bones = ReadBones( ref r, scale );
		r.Skip( 4 );
		if ( r.Int() < 1 ) throw new InvalidDataException( "Missing skeletal mesh LOD" );
		var sections = new Section[r.Int()];
		for ( int i = 0; i < sections.Length; i++ )
		{
			int slot = r.Short(), chunk = r.Short();
			sections[chunk] = new( materials[slot], r.Int(), r.Short() * 3, 0, 0 );
			r.Skip( 1 );
		}
		var indices = r.Array( 2 );
		r.Skip( checked(r.Int() * 12) ); // Legacy edges
		r.Skip( checked(r.Int() * 2) ); // Active bones
		r.Skip( r.Int() ); // Shadow flags
		if ( r.Int() != sections.Length ) throw new InvalidDataException( "Unexpected chunk count" );

		using var vertices = new PooledBuffer<Vertex>();
		using var triangles = new PooledBuffer<int>();
		using var points = new PooledBuffer<Vector3>();
		bool ragdoll = Physics.AddRagdoll( Host, builder, package, id, bones );
		if ( !ragdoll ) points.Rent( indices.Length / 2 );
		int pointCount = 0;
		for ( int i = 0; i < sections.Length; i++ )
		{
			int start = r.Int();
			int rigidCount = r.Int();
			var rigid = new Reader( r.Take( checked(rigidCount * 33) ) );
			int softCount = r.Int();
			var soft = new Reader( r.Take( checked(softCount * 40) ) );
			var palette = r.Take( checked(r.Int() * 2) );
			r.Skip( 12 );

			vertices.Rent( checked(rigidCount + softCount) );
			var span = vertices.Span;
			for ( int j = 0; j < span.Length; j++ )
			{
				bool rigidVertex = j < rigidCount;
				ref var data = ref rigidVertex ? ref rigid : ref soft;
				var position = data.Vector() * scale;
				if ( !ragdoll ) points.Span[pointCount++] = position;
				var tangent = Direction( ref data );
				data.Skip( 1 );
				var bitangent = Direction( ref data );
				data.Skip( 1 );
				var normal = Direction( ref data );
				data.Skip( 1 );
				span[j] = new Vertex
				{
					Position = position,
					Normal = normal,
					Tangent = new( tangent, normal.Cross( tangent ).Dot( bitangent ) < 0 ? -1 : 1 ),
					UV = new( data.Float(), data.Float() )
				};
				Skin( ref span[j], ref data, rigidVertex, palette, bones );
			}

			AddSection( builder, sections[i] with { Start = start }, indices, span, triangles );
		}

		for ( int i = 0; i < bones.Length; i++ )
		{
			ref readonly var bone = ref bones[i];
			// Runtime meshes derive inverse bind matrices directly from these model-space transforms.
			builder.AddBone( bone.Name, bone.Bind.Position, bone.Bind.Rotation, bone.Bounds, i == 0 ? null : bones[bone.Parent].Name );
		}

		if ( !ragdoll )
			Physics.AddProp( builder, package, 0, points.Span[..pointCount], indices, scale );
	}

	static void Skin( ref Vertex vertex, ref Reader reader, bool rigid, ReadOnlySpan<byte> palette, Bone[] bones )
	{
		var indices = reader.Take( rigid ? 1 : 4 );
		ReadOnlySpan<byte> weights = rigid ? [255, 0, 0, 0] : reader.Take( 4 );
		Span<byte> ids = stackalloc byte[4];
		for ( int i = 0; i < 4; i++ )
		{
			if ( weights[i] == 0 )
			{
				ids[i] = 0;
				continue;
			}

			var map = new Reader( palette[(indices[i] * 2)..] );
			ids[i] = checked((byte)map.Short());
			ref var bone = ref bones[ids[i]];
			bone.Bounds = bone.Bounds.AddPoint( bone.Bind.PointToLocal( vertex.Position ) );
		}
		vertex.Bones = new( ids[0], ids[1], ids[2], ids[3] );
		vertex.Weights = new( weights[0], weights[1], weights[2], weights[3] );
	}
}
