namespace UnrealEngine3;

/// <summary>One static triangle mesh for the level. Use the cooked convex faces
/// for simple collision, or the k-DOP triangles where no simple hull exists.</summary>
internal sealed class WorldCollision : IDisposable
{
	readonly PooledBuffer<Vector3> points = new();
	readonly PooledBuffer<int> triangles = new();
	readonly List<(int Body, List<Level.Instance> Instances)> bodies = new();

	public void AddBody( int id, List<Level.Instance> instances ) => bodies.Add( (id, instances) );

	public void AddTriangles( StaticMesh mesh, Transform transform, float scale )
	{
		int first = points.Span.Length;
		var dest = points.Append( mesh.Count );
		for ( int i = 0; i < dest.Length; i++ ) dest[i] = transform.PointToWorld( mesh.Position( i ) * scale );
		var faces = new Reader( mesh.Collision );
		var output = triangles.Append( mesh.Collision.Length / 8 * 3 );
		bool mirrored = Mirrored( transform.Scale );
		for ( int i = 0; i < output.Length; i += 3 )
		{
			output[i] = first + faces.Short();
			output[i + (mirrored ? 2 : 1)] = first + faces.Short();
			output[i + (mirrored ? 1 : 2)] = first + faces.Short();
			faces.Skip( 2 ); // Material
		}
	}

	static bool Mirrored( Vector3 size ) => size.x * size.y * size.z < 0;

	void AddHulls( Reader geometry, List<Level.Instance> instances, float scale )
	{
		while ( geometry.Property( out var kind, out var elements ) )
		{
			if ( !kind.SequenceEqual( "ConvexElems"u8 ) ) continue;
			int count = elements.Int();
			for ( int i = 0; i < count; i++ )
			{
				Reader vertices = default, indices = default;
				while ( elements.Property( out var key, out var data ) )
				{
					if ( key.SequenceEqual( "VertexData"u8 ) ) vertices = data;
					if ( key.SequenceEqual( "FaceTriData"u8 ) ) indices = data;
				}
				if ( vertices.Remaining == 0 || indices.Remaining == 0 ) continue;
				foreach ( var instance in instances )
				{
					if ( !instance.Collides ) continue;
					var transform = instance.Transform;
					int first = points.Span.Length;
					var v = vertices;
					var dest = points.Append( v.Int() );
					for ( int j = 0; j < dest.Length; j++ ) dest[j] = transform.PointToWorld( v.Vector() * scale );

					var f = indices;
					var faces = triangles.Append( f.Int() );
					bool mirrored = Mirrored( transform.Scale );
					for ( int j = 0; j < faces.Length; j += 3 )
					{
						faces[j] = first + f.Int();
						faces[j + (mirrored ? 2 : 1)] = first + f.Int();
						faces[j + (mirrored ? 1 : 2)] = first + f.Int();
					}
				}
			}
		}
	}

	public Model Create( Level level, float scale, string name )
	{
		foreach ( var (id, instances) in bodies.OrderBy( x => x.Body ) )
		{
			var setup = level.Read( id );
			while ( setup.Property( out var key, out var value ) )
				if ( key.SequenceEqual( "AggGeom"u8 ) ) AddHulls( value, instances, scale );
		}
		if ( triangles.Span.Length == 0 ) return null;
		return Model.Builder.WithName( name ).AddCollisionMesh( points.Span, triangles.Span ).Create();
	}

	public void Dispose()
	{
		points.Dispose();
		triangles.Dispose();
	}
}
