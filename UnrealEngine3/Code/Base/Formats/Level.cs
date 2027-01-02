namespace UnrealEngine3;

/// <summary>The persistent level's actor references, transforms and placed mesh overrides.</summary>
internal sealed class Level( Package package, Stream input, float scale ) : IDisposable
{
	internal sealed class Instance
	{
		public int Mesh;
		public int[] Materials;
		public Transform Transform;
		public bool Hidden;
		public bool Collides = true;
		public Lightmap Lighting;
	}

	internal readonly record struct Lightmap( int Texture, Vector3 Brightness, Vector2 Scale, Vector2 Bias, byte[] Colors = null );
	internal readonly record struct Start( Vector3 Position, Rotation Rotation );

	readonly PooledBuffer<byte> buffer = new();
	public readonly List<Start> Starts = new();
	public readonly Dictionary<int, List<Instance>> Meshes = new();

	public Reader Read( int id, int limit = int.MaxValue ) => package.ReadHeader( input, id, buffer, limit );
	public void Dispose() => buffer.Dispose();

	public void ReadActors( MapScene scene )
	{
		int level = 1;
		while ( level <= package.Count && !package.Class( level ).SequenceEqual( "Level"u8 ) ) level++;
		if ( level > package.Count ) throw new InvalidDataException( "Missing persistent level" );
		var reader = Read( level, 65536 );
		reader.SkipProperties();
		reader.Skip( 4 ); // Actor array owner
		int count = reader.Int();
		var actors = new List<int>();
		for ( int i = 0; i < count; i++ )
		{
			int id = reader.Int();
			if ( id > 0 && scene.ActorType( package.Class( id ) ) != MapScene.Kind.Ignore ) actors.Add( id );
		}

		// Actor and component exports are stored in separate runs. Visit each in file order.
		actors.Sort( CompareOffset );
		var components = new List<(int Id, Instance Instance)>();
		foreach ( int id in actors )
		{
			var kind = scene.ActorType( package.Class( id ) );
			var actor = Read( id );
			actor.Skip( 26 ); // Remainder of the cooked actor state frame
			Vector3 position = default, pivot = default, size = Vector3.One;
			var rotation = Rotation.Identity;
			float uniform = 1;
			bool hidden = false, solid = true;
			int component = 0;
			while ( actor.Property( out var key, out var value ) )
			{
				if ( key.SequenceEqual( "Location"u8 ) ) position = value.Vector() * scale;
				else if ( key.SequenceEqual( "Rotation"u8 ) ) rotation = Rotator( ref value );
				else if ( key.SequenceEqual( "DrawScale"u8 ) ) uniform = value.Float();
				else if ( key.SequenceEqual( "DrawScale3D"u8 ) ) size = new( value.Float(), value.Float(), value.Float() );
				else if ( key.SequenceEqual( "PrePivot"u8 ) ) pivot = value.Vector() * scale;
				else if ( key.SequenceEqual( "bHidden"u8 ) ) hidden = value.Int() != 0;
				else if ( key.SequenceEqual( "bCollideActors"u8 ) || key.SequenceEqual( "bBlockActors"u8 ) ) solid &= value.Int() != 0;
				else if ( key.SequenceEqual( "StaticMeshComponent"u8 ) || key.SequenceEqual( "SkeletalMeshComponent"u8 ) ) component = value.Int();
			}

			if ( kind == MapScene.Kind.Start )
			{
				Starts.Add( new( position, rotation ) );
				continue;
			}
			if ( component <= 0 || (hidden && !solid) ) continue;
			size *= uniform;
			components.Add( (component, new Instance
			{
				Transform = new Transform( position - rotation * (pivot * size), rotation, size ),
				Hidden = hidden, Collides = solid
			}) );
		}

		components.Sort( (a, b) => CompareOffset( a.Id, b.Id ) );
		foreach ( var (id, instance) in components )
		{
			var component = Read( id );
			component.Skip( 4 ); // Component template owner
			while ( component.Property( out var key, out var value ) )
			{
				if ( key.SequenceEqual( "StaticMesh"u8 ) || key.SequenceEqual( "SkeletalMesh"u8 ) ) instance.Mesh = value.Int();
				else if ( key.SequenceEqual( "CollideActors"u8 ) || key.SequenceEqual( "BlockActors"u8 ) ||
					key.SequenceEqual( "BlockNonZeroExtent"u8 ) || key.SequenceEqual( "BlockRigidBody"u8 ) )
					instance.Collides &= value.Int() != 0;
				else if ( key.SequenceEqual( "HiddenGame"u8 ) ) instance.Hidden |= value.Int() != 0;
				else if ( key.SequenceEqual( "Materials"u8 ) )
				{
					instance.Materials = new int[value.Int()];
					for ( int j = 0; j < instance.Materials.Length; j++ ) instance.Materials[j] = value.Int();
				}
			}

			if ( instance.Mesh == 0 ) continue;
			if ( package.Class( id ).SequenceEqual( "StaticMeshComponent"u8 ) ) instance.Lighting = ReadLighting( component );
			if ( !Meshes.TryGetValue( instance.Mesh, out var instances ) ) Meshes.Add( instance.Mesh, instances = [] );
			instances.Add( instance );
		}
	}

	int CompareOffset( int a, int b ) => package.Offset( a ).CompareTo( package.Offset( b ) );

	static Rotation Rotator( ref Reader value )
	{
		const float degrees = 360f / 65536f;
		return Rotation.From( -value.Int() * degrees, -value.Int() * degrees, value.Int() * degrees );
	}

	static Lightmap ReadLighting( Reader data )
	{
		if ( data.Remaining < 4 || data.Int() == 0 ) return default;
		data.Skip( checked(data.Int() * 4) ); // Shadow maps
		data.Skip( checked(data.Int() * 4) ); // Shadow vertex buffers
		int type = data.Int();
		if ( type == 0 ) return default;
		data.Skip( checked(data.Int() * 16) ); // Light GUIDs
		if ( type == 1 )
		{
			data.Skip( 4 ); // Owner
			Samples( ref data );
			data.Skip( 24 ); // Directional coefficient scales
			var scale = new Vector3( data.Float(), data.Float(), data.Float() );
			var colors = Samples( ref data );
			return colors.IsEmpty ? default : new( 0, scale, default, default, colors.ToArray() );
		}
		if ( type != 2 ) throw new InvalidDataException( "Invalid lightmap type" );
		// The third atlas is the simple (non-directional) lighting coefficient.
		data.Skip( 32 );
		int texture = data.Int();
		var brightness = new Vector3( data.Float(), data.Float(), data.Float() );
		return new( texture, brightness, new( data.Float(), data.Float() ), new( data.Float(), data.Float() ) );
	}

	static ReadOnlySpan<byte> Samples( ref Reader data )
	{
		int flags = data.Int();
		data.Skip( 4 );
		int size = data.Int();
		data.Skip( 4 );
		return flags == 0 ? data.Take( size ) : default;
	}
}
