namespace UnrealEngine3;

internal sealed class MaterialLoader( Package package, int id ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = new MaterialData();
		using var buffer = new PooledBuffer<byte>();
		MaterialLoader current = this;
		for ( int depth = 0; current != null && depth < 16; depth++ )
			current = current.Read( data, buffer );

		return Host.CreateMaterial( Path, data );
	}

	MaterialLoader Read( MaterialData data, PooledBuffer<byte> buffer )
	{
		var reader = package.Read( id, buffer );
		int parent = 0;
		while ( reader.Property( out var key, out var value ) )
		{
			if ( key.SequenceEqual( "Parent"u8 ) ) parent = value.Int();
			else if ( key.SequenceEqual( "TextureParameterValues"u8 ) ) ReadParameters( data, value, true );
			else if ( key.SequenceEqual( "VectorParameterValues"u8 ) ) ReadParameters( data, value, false );
			else if ( key.SequenceEqual( "ReferencedTextures"u8 ) && data.References.Count == 0 && !data.Textures.ContainsKey( "Diffuse" ) )
			{
				int count = value.Int();
				for ( int i = 0; i < count; i++ )
				{
					int texture = value.Int();
					if ( texture != 0 ) data.References.Add( (package.ObjectName( texture ), Host.TexturePath( package, texture )) );
				}
			}
		}
		return parent == 0 ? null : Host.GetByPath( Host.MaterialPath( package, parent ) ) as MaterialLoader;
	}

	void ReadParameters( MaterialData data, Reader values, bool texture )
	{
		int count = values.Int();
		for ( int i = 0; i < count; i++ )
		{
			string name = null;
			Reader parameter = default;
			while ( values.Property( out var field, out var value ) )
			{
				if ( field.SequenceEqual( "ParameterName"u8 ) ) name = value.Name();
				if ( field.SequenceEqual( "ParameterValue"u8 ) ) parameter = value;
			}
			if ( name == null || parameter.Remaining == 0 ) continue;
			if ( texture )
			{
				int index = parameter.Int();
				if ( index != 0 && !data.Textures.ContainsKey( name ) ) data.Textures.Add( name, Host.TexturePath( package, index ) );
			}
			else data.Vectors.TryAdd( name, new Vector3( parameter.Float(), parameter.Float(), parameter.Float() ) );
		}
	}
}

internal sealed class MaterialData
{
	public readonly Dictionary<string, string> Textures = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, Vector3> Vectors = new( StringComparer.OrdinalIgnoreCase );
	public readonly List<(string Name, string Path)> References = new();
}
