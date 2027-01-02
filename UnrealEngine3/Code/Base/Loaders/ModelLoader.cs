using System.Runtime.InteropServices;

namespace UnrealEngine3;

internal sealed partial class ModelLoader( Package package, int id, bool skeletal ) : ResourceLoader<GameMount>
{
	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	readonly record struct Section( int Material, int First, int Count, int Start, int End );

	protected override object Load()
	{
		using var source = new PooledBuffer<byte>();
		var reader = package.Read( id, source );
		reader.SkipProperties();
		reader.Skip( 28 ); // FBoxSphereBounds
		var builder = Model.Builder.WithName( Path );
		if ( skeletal ) ReadSkeletal( builder, ref reader );
		else ReadStatic( builder, ref reader );
		return builder.Create();
	}

	static Vector3 Direction( ref Reader r )
	{
		var result = new Vector3( r.Byte() - 127.5f, 127.5f - r.Byte(), r.Byte() - 127.5f );
		return result.Normal;
	}

	void AddSection( ModelBuilder builder, Section section, ReadOnlySpan<byte> indices, Span<Vertex> vertices, PooledBuffer<int> buffer )
	{
		if ( section.Count == 0 ) return;
		buffer.Rent( section.Count );
		var local = buffer.Span;
		var r = new Reader( indices[checked(section.First * 2)..] );
		for ( int i = 0; i < local.Length; i++ )
		{
			int index = r.Short() - section.Start;
			if ( (uint)index >= vertices.Length ) throw new InvalidDataException( "Index outside section" );
			local[i] = index;
		}

		Material material = null;
		if ( section.Material != 0 ) material = Material.Load( Host.MaterialPath( package, section.Material ) );
		if ( material is null || material.IsError ) material = Material.Load( "materials/default/white.vmat" );
		var bounds = BBox.FromPositionAndSize( vertices[0].Position, 0 );
		foreach ( ref readonly var vertex in vertices ) bounds = bounds.AddPoint( vertex.Position );
		var mesh = new Mesh( material ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( local.Length, local );
		builder.AddMesh( mesh );
	}

	void ReadStatic( ModelBuilder builder, ref Reader r )
	{
		int body = r.Int();
		r.Array( 32 ); // Collision tree
		r.Array( 8 );
		r.Skip( 4 );
		if ( r.Int() < 1 ) throw new InvalidDataException( "Missing static mesh LOD" );
		r.Skip( 16 ); // Stripped source triangles

		var sections = new Section[r.Int()];
		for ( int i = 0; i < sections.Length; i++ )
		{
			int material = r.Int();
			r.Skip( 12 );
			sections[i] = new( material, r.Int(), checked(r.Int() * 3), r.Int(), r.Int() );
			r.Skip( 4 ); // Material slot
			r.Skip( checked(r.Int() * 8 + 1) ); // Fragment ranges and platform flag
		}

		r.Skip( 8 );
		var positions = new Reader( r.Array( 12 ) );
		r.Skip( 4 ); // UV count
		int stride = r.Int();
		r.Skip( 4 );
		bool full = r.Int() != 0;
		var attributes = r.Array( stride );
		r.Skip( 8 );
		r.Array( 4 ); // Vertex colors
		r.Array( 4 ); // Shadow volume data
		int count = r.Int();
		var indices = r.Array( 2 );

		using var points = new PooledBuffer<Vector3>();
		using var vertices = new PooledBuffer<Vertex>();
		using var triangles = new PooledBuffer<int>();
		points.Rent( count );
		vertices.Rent( count );
		float scale = Host.Scale;
		for ( int i = 0; i < count; i++ )
		{
			var data = new Reader( attributes[(i * stride)..] );
			var tangent = Direction( ref data );
			data.Skip( 1 );
			var normal = Direction( ref data );
			vertices.Span[i] = new Vertex
			{
				Position = points.Span[i] = positions.Vector() * scale,
				Normal = normal,
				Tangent = new( tangent, data.Byte() < 128 ? 1 : -1 ),
				UV = full ? new( data.Float(), data.Float() ) : new( data.Half(), data.Half() )
			};
		}

		foreach ( var section in sections )
		{
			if ( section.Count == 0 ) continue;
			AddSection( builder, section, indices, vertices.Span.Slice( section.Start, section.End - section.Start + 1 ), triangles );
		}
		Physics.AddProp( builder, package, body, points.Span, indices, scale );
	}
}
