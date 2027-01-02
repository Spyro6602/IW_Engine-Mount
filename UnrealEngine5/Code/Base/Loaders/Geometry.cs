using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace UnrealEngine5;

internal static class Geometry
{
	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.Color] public Color32 Color;
	}

	[StructLayout( LayoutKind.Sequential, Pack = 4 )]
	struct SkinnedVertex4( Vertex vertex, ulong bones, ulong weights )
	{
		[VertexLayout.Position] public Vector3 Position = vertex.Position;
		[VertexLayout.Normal] public Vector3 Normal = vertex.Normal;
		[VertexLayout.Tangent] public Vector4 Tangent = vertex.Tangent;
		[VertexLayout.TexCoord] public Vector2 UV = vertex.UV;
		[VertexLayout.Color] public Color32 Color = vertex.Color;
		[VertexLayout.BlendIndices] public Color32 Bones = new( (uint)bones );
		[VertexLayout.BlendWeight] public Color32 Weights = new( (uint)weights );
	}

	[StructLayout( LayoutKind.Sequential, Pack = 4 )]
	struct SkinnedVertex8( Vertex vertex, ulong bones, ulong weights )
	{
		[VertexLayout.Position] public Vector3 Position = vertex.Position;
		[VertexLayout.Normal] public Vector3 Normal = vertex.Normal;
		[VertexLayout.Tangent] public Vector4 Tangent = vertex.Tangent;
		[VertexLayout.TexCoord] public Vector2 UV = vertex.UV;
		[VertexLayout.Color] public Color32 Color = vertex.Color;
		[VertexLayout.BlendIndices] public ulong Bones = bones;
		[VertexLayout.BlendWeight] public ulong Weights = weights;
	}

	public static Mesh Create( MeshData.Lod lod, MeshData.Section section, MeshData.Bone[] bones, Material material )
	{
		var mesh = new Mesh( material );
		var bounds = BBox.FromPositionAndSize( Position( lod, section.FirstVertex ), 0 );
		if ( section.Bones is null )
		{
			using var buffer = new PooledBuffer<Vertex>();
			var vertices = buffer.Rent( section.VertexCount );
			for ( int j = 0; j < section.VertexCount; j++ )
			{
				vertices[j] = Read( lod, section.FirstVertex + j );
				bounds = bounds.AddPoint( vertices[j].Position );
			}
			mesh.CreateVertexBuffer( section.VertexCount, buffer.Span );
		}
		else
		{
			bool packed = lod.Influences == 8;
			using var four = packed ? null : new PooledBuffer<SkinnedVertex4>();
			using var eight = packed ? new PooledBuffer<SkinnedVertex8>() : null;
			var vertices = four?.Rent( section.VertexCount );
			var vertices8 = eight?.Rent( section.VertexCount );
			for ( int j = 0; j < section.VertexCount; j++ )
			{
				int index = section.FirstVertex + j;
				var v = Read( lod, index );
				bounds = bounds.AddPoint( v.Position );
				var (joints, weights) = Skin( lod, section, index, bones, v.Position );
				if ( packed ) vertices8[j] = new( v, joints, weights );
				else vertices[j] = new( v, joints, weights );
			}
			if ( packed ) mesh.CreateVertexBuffer( section.VertexCount, eight.Span );
			else mesh.CreateVertexBuffer( section.VertexCount, four.Span );
			if ( lod.Morphs is not null )
			{
				using var deltas = new PooledBuffer<MorphDelta>();
				foreach ( var (name, morph) in lod.Morphs )
				{
					var local = deltas.Rent( morph.Length );
					int count = 0;
					foreach ( var delta in morph )
					{
						int index = delta.VertexIndex - section.FirstVertex;
						if ( (uint)index < section.VertexCount )
							local[count++] = delta with { VertexIndex = index };
					}
					if ( count > 0 ) mesh.AddMorph( name, local.AsSpan( 0, count ) );
				}
			}
		}
		mesh.Bounds = bounds;
		using var indices = new PooledBuffer<int>();
		indices.Rent( checked(section.Triangles * 3) );
		ReadIndices( lod, section, indices.Span );
		mesh.CreateIndexBuffer( indices.Span.Length, indices.Span );
		return mesh;
	}

	public static Vector3 Position( MeshData.Lod lod, int index )
	{
		var v = lod.Positions.Span[(12 * index)..];
		return new Vector3( BinaryPrimitives.ReadSingleLittleEndian( v ), -BinaryPrimitives.ReadSingleLittleEndian( v[4..] ),
			BinaryPrimitives.ReadSingleLittleEndian( v[8..] ) ) / 2.54f;
	}

	static Vertex Read( MeshData.Lod lod, int i )
	{
		int size = lod.PreciseTangents ? 8 : 4;
		var vectors = lod.Tangents.Span[(i * size * 2)..];
		var tangent = Unpack( vectors, size );
		var normal = Unpack( vectors[size..], size );
		var uv = lod.UVs.Span[(i * lod.Channels * (lod.FloatUVs ? 8 : 4))..];
		var color = Color32.White;
		if ( !lod.Colors.IsEmpty )
		{
			var bgra = lod.Colors.Span[(i * 4)..];
			color = new( bgra[2], bgra[1], bgra[0], bgra[3] );
		}
		return new Vertex
		{
			Position = Position( lod, i ),
			Normal = (Vector3)normal,
			Tangent = new( tangent.x, tangent.y, tangent.z, -normal.w ),
			UV = lod.FloatUVs
				? new( BinaryPrimitives.ReadSingleLittleEndian( uv ), BinaryPrimitives.ReadSingleLittleEndian( uv[4..] ) )
				: new( (float)BinaryPrimitives.ReadHalfLittleEndian( uv ), (float)BinaryPrimitives.ReadHalfLittleEndian( uv[2..] ) ),
			Color = color
		};
	}

	static Vector4 Unpack( ReadOnlySpan<byte> v, int size )
	{
		if ( size == 4 )
			return new Vector4( (sbyte)v[0], -(sbyte)v[1], (sbyte)v[2], (sbyte)v[3] ) / 127f;

		return new Vector4( BinaryPrimitives.ReadInt16LittleEndian( v ), -BinaryPrimitives.ReadInt16LittleEndian( v[2..] ),
			BinaryPrimitives.ReadInt16LittleEndian( v[4..] ), BinaryPrimitives.ReadInt16LittleEndian( v[6..] ) ) / 32767f;
	}

	public static void ReadIndices( MeshData.Lod lod, MeshData.Section section, Span<int> indices )
	{
		int stride = lod.IndexSize;
		var bytes = lod.Indices.Span[(section.FirstIndex * stride)..];
		for ( int i = 0; i < indices.Length; i++ )
		{
			int index = stride == 2 ? BinaryPrimitives.ReadUInt16LittleEndian( bytes ) : BinaryPrimitives.ReadInt32LittleEndian( bytes );
			index -= section.FirstVertex;
			if ( (uint)index >= section.VertexCount ) throw new InvalidDataException( "Invalid section index." );
			indices[i] = index;
			bytes = bytes[stride..];
		}
		// Reflecting Y already converts Unreal's clockwise winding.
	}

	// Map the section palette to skeleton indices and normalize the packed weights to exactly 255.
	static (ulong Bones, ulong Weights) Skin( MeshData.Lod lod, MeshData.Section section, int i, MeshData.Bone[] bones, Vector3 position )
	{
		int count = lod.Influences;
		var row = lod.Weights.Span.Slice( i * count * 2, count * 2 );
		var values = row[count..];
		int total = 0;
		foreach ( byte value in values ) total += value;
		if ( total == 0 ) throw new InvalidDataException( "Unweighted skin point." );

		ulong joints = 0, weights = 0;
		int sum = 0, previous = 0;
		for ( int j = 0; j < count; ++j )
		{
			if ( values[j] == 0 ) continue;
			sum += values[j];
			int next = total == 255 ? sum : (sum * 255 + total / 2) / total;
			int weight = next - previous;
			previous = next;
			if ( weight == 0 ) continue;

			byte joint = checked((byte)section.Bones[row[j]]);
			joints |= (ulong)joint << (8 * j);
			weights |= (ulong)weight << (8 * j);
			ref var bone = ref bones[joint];
			bone.Bounds = bone.Bounds.AddPoint( bone.Bind.PointToLocal( position ) );
		}

		return (joints, weights);
	}
}
