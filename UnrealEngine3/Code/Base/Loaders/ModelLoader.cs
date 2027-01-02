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

	void AddSection( ModelBuilder builder, MeshSection section, ReadOnlySpan<byte> indices, Span<Vertex> vertices, PooledBuffer<int> buffer )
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
		var mesh = new StaticMesh( r );
		int count = mesh.Count;
		using var points = new PooledBuffer<Vector3>();
		using var vertices = new PooledBuffer<Vertex>();
		using var triangles = new PooledBuffer<int>();
		points.Rent( count );
		vertices.Rent( count );
		float scale = Host.Scale;
		for ( int i = 0; i < count; i++ )
		{
			var data = mesh.Attributes( i );
			var tangent = data.Direction();
			data.Skip( 1 );
			var normal = data.Direction();
			vertices.Span[i] = new Vertex
			{
				Position = points.Span[i] = mesh.Position( i ) * scale,
				Normal = normal,
				Tangent = new( tangent, data.Byte() < 128 ? 1 : -1 ),
				UV = mesh.UV( ref data )
			};
		}

		foreach ( var section in mesh.Sections )
		{
			if ( section.Count == 0 ) continue;
			AddSection( builder, section, mesh.Indices, vertices.Span.Slice( section.Start, section.End - section.Start + 1 ), triangles );
		}
		Physics.AddProp( builder, package, mesh.Body, points.Span, mesh.Indices, scale );
	}
}
