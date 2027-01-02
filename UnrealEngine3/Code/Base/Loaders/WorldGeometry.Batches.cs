namespace UnrealEngine3;

internal sealed partial class WorldGeometry
{
	// Each cell has its own culling bounds. Don't combine distant stands with
	// the playable area, or split the scene into a GameObject for every prop.
	const float CellSize = 2048;
	readonly Dictionary<(int X, int Y, int Z), Dictionary<Material, Batch>> cells = new();

	sealed class Batch : IDisposable
	{
		readonly PooledBuffer<Vertex> vertices = new();
		readonly PooledBuffer<int> indices = new();

		public void Add( ReadOnlySpan<Vertex> source, ReadOnlySpan<byte> faces, int start, bool mirrored, Span<int> remap )
		{
			remap.Fill( -1 );
			var output = indices.Append( faces.Length / 2 );
			var reader = new Reader( faces );
			int first = vertices.Span.Length, count = 0;
			for ( int i = 0; i < output.Length; i++ )
			{
				int index = reader.Short() - start;
				if ( remap[index] < 0 ) remap[index] = count++;
				output[i] = first + remap[index];
			}
			if ( mirrored )
				for ( int i = 0; i < output.Length; i += 3 )
					(output[i + 1], output[i + 2]) = (output[i + 2], output[i + 1]);

			var dest = vertices.Append( count );
			for ( int i = 0; i < source.Length; i++ )
				if ( remap[i] >= 0 ) dest[remap[i]] = source[i];
		}

		public Mesh Create( Material material )
		{
			var span = vertices.Span;
			var bounds = BBox.FromPositionAndSize( span[0].Position, 0 );
			foreach ( ref readonly var vertex in span ) bounds = bounds.AddPoint( vertex.Position );
			var mesh = new Mesh( material ) { Bounds = bounds };
			mesh.CreateVertexBuffer( span.Length, span );
			mesh.CreateIndexBuffer( indices.Span.Length, indices.Span );
			return mesh;
		}

		public void Dispose()
		{
			vertices.Dispose();
			indices.Dispose();
		}
	}

	Batch GetBatch( Vector3 center, Material material )
	{
		var cell = ((int)MathF.Floor( center.x / CellSize ), (int)MathF.Floor( center.y / CellSize ), (int)MathF.Floor( center.z / CellSize ));
		if ( !cells.TryGetValue( cell, out var batches ) ) cells[cell] = batches = new();
		if ( !batches.TryGetValue( material, out var batch ) ) batches[material] = batch = new();
		return batch;
	}

	void BuildCells( GameObject root, List<Model> models )
	{
		foreach ( var batches in cells.Values )
		{
			var builder = Model.Builder.WithName( $"{host.Ident}/{package.Name}/cell_{models.Count}" );
			foreach ( var (material, batch) in batches )
			{
				builder.AddMesh( batch.Create( material ) );
				batch.Dispose();
			}
			var model = builder.Create();
			models.Add( model );
			var cell = new GameObject( root, true, "Geometry" ) { IsStatic = true };
			cell.AddComponent<ModelRenderer>().Model = model;
		}
	}
}
