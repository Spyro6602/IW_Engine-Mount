namespace UnrealEngine3;

internal sealed partial class WorldGeometry( MapScene scene, GameMount host, Package package, Level level ) : IDisposable
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.TexCoord( 1 )] public Vector2 LightmapUV;
		[VertexLayout.Color] public Color32 Lighting;
	}

	readonly PooledBuffer<Vertex> vertices = new();
	readonly WorldCollision collision = new();
	readonly PooledBuffer<int> remap = new();
	readonly Dictionary<int, Texture> lightmaps = new();
	readonly Dictionary<(int Material, int Atlas, bool VertexLit), Material> surfaces = new();

	public void Dispose()
	{
		vertices.Dispose();
		remap.Dispose();
		collision.Dispose();
		foreach ( var batches in cells.Values )
			foreach ( var batch in batches.Values ) batch.Dispose();
	}

	public void Build( GameObject root, List<Model> models )
	{
		foreach ( var page in level.Meshes.Values.SelectMany( x => x ).Select( x => x.Lighting.Texture ).Where( x => x > 0 ).Distinct().OrderBy( package.Offset ) )
		{
			var reader = level.Read( page );
			reader.SkipProperties();
			reader.Skip( 20 ); // Source art and mip count
			if ( reader.Int() != 0 ) throw new InvalidDataException( "Expected an inline lightmap" );
			int length = reader.Int();
			reader.Skip( 8 );
			var pixels = reader.Take( length );
			int width = reader.Int(), height = reader.Int();
			lightmaps[page] = Texture.Create( width, height, ImageFormat.DXT1 ).WithStaticUsage().WithData( pixels ).Finish();
		}

		foreach ( var (id, instances) in level.Meshes.OrderBy( x => package.Offset( x.Key ) ) )
		{
			if ( id < 0 || package.Class( id ).SequenceEqual( "SkeletalMesh"u8 ) )
			{
				AddScenery( id, instances );
				continue;
			}
			var reader = level.Read( id );
			bool simple = true;
			while ( reader.Property( out var key, out var value ) )
				if ( key.SequenceEqual( "UseSimpleBoxCollision"u8 ) ) simple = value.Int() != 0;
			Vector3 center = reader.Vector() * host.Scale;
			reader.Skip( 16 );
			var mesh = new StaticMesh( reader );
			bool hulls = simple && mesh.Body > 0;
			if ( hulls && instances.Any( x => x.Collides ) ) collision.AddBody( mesh.Body, instances );
			foreach ( var instance in instances )
			{
				if ( !hulls && instance.Collides && !mesh.Collision.IsEmpty ) collision.AddTriangles( mesh, instance.Transform, host.Scale );
				if ( !instance.Hidden ) AddInstance( mesh, instance, instance.Transform.PointToWorld( center ) );
			}
		}
		BuildCells( root, models );
		var physics = collision.Create( level, host.Scale, $"{host.Ident}/{package.Name}/collision" );
		if ( physics == null ) return;
		models.Add( physics );
		root.AddComponent<ModelCollider>().Model = physics;
	}

	void AddScenery( int id, List<Level.Instance> instances )
	{
		var name = package.ObjectPath( id, false );
		string path = $"mount://{host.Ident}/models/{name}.vmdl";
		if ( host.GetByPath( path ) == null ) return;
		foreach ( var instance in instances )
		{
			if ( instance.Hidden ) continue;
			var obj = new GameObject( true, name ) { WorldTransform = instance.Transform };
			obj.AddComponent<SkinnedModelRenderer>().Model = Model.Load( path );
		}
	}

	void AddInstance( StaticMesh mesh, Level.Instance instance, Vector3 center )
	{
		var transform = instance.Transform;
		var scale = transform.Scale;
		float determinant = scale.x * scale.y * scale.z;
		if ( MathF.Abs( determinant ) < 1e-8f ) return;
		var rotation = transform.Rotation;
		var lighting = instance.Lighting;
		// Store the square root of the per-instance light scale in the vertex stream.
		// Surfaces on the same atlas can then batch even when their scales differ.
		var light = new Vector3( MathF.Sqrt( lighting.Brightness.x ), MathF.Sqrt( lighting.Brightness.y ), MathF.Sqrt( lighting.Brightness.z ) ) * 0.5f;
		var encoded = new Color32( Encode( light.x ), Encode( light.y ), Encode( light.z ) );
		var samples = lighting.Colors;
		vertices.Rent( mesh.Count );
		for ( int i = 0; i < mesh.Count; i++ )
		{
			var point = transform.PointToWorld( mesh.Position( i ) * host.Scale );
			var data = mesh.Attributes( i );
			var tangent = rotation * (data.Direction() * scale).Normal;
			data.Skip( 1 );
			var normal = rotation * (data.Direction() / scale).Normal;
			float sign = data.Byte() < 128 ? 1 : -1;
			var uv = mesh.UV( ref data );
			vertices.Span[i] = new Vertex
			{
				Position = point, Normal = normal, Tangent = new( tangent, determinant < 0 ? -sign : sign ),
				Lighting = samples != null && i * 4 + 2 < samples.Length
					? new Color32( (byte)(samples[i * 4 + 2] * light.x), (byte)(samples[i * 4 + 1] * light.y), (byte)(samples[i * 4] * light.z) )
					: encoded,
				UV = uv, LightmapUV = mesh.LightmapUV( ref data, uv ) * lighting.Scale + lighting.Bias
			};
		}

		foreach ( var section in mesh.Sections )
		{
			if ( section.Count == 0 ) continue;
			int id = section.Material;
			if ( instance.Materials != null && (uint)section.Slot < instance.Materials.Length && instance.Materials[section.Slot] != 0 )
				id = instance.Materials[section.Slot];
			if ( id == 0 ) continue;
			var material = GetSurface( id, lighting );
			if ( material is null ) continue;

			int count = section.End - section.Start + 1;
			remap.Rent( count );
			GetBatch( center, material ).Add( vertices.Span.Slice( section.Start, count ),
				mesh.Indices.Slice( section.First * 2, section.Count * 2 ), section.Start, determinant < 0, remap.Span );
		}
	}

	static byte Encode( float value ) => (byte)Math.Clamp( value * 255f + 0.5f, 0, 255 );

	Material GetSurface( int id, Level.Lightmap lighting )
	{
		var key = (id, lighting.Texture, lighting.Colors != null);
		if ( surfaces.TryGetValue( key, out var material ) ) return material;
		var name = package.ObjectPath( id, false );
		var path = $"mount://{host.Ident}/materials/{host.ResolveMaterial( name )}.vmat";
		var source = host.GetByPath( path ) != null ? Material.Load( path ) : null;
		material = scene.Surface( source, name, lighting.Colors != null ? Texture.White : lightmaps.GetValueOrDefault( lighting.Texture ) );
		surfaces[key] = material;
		return material;
	}
}
