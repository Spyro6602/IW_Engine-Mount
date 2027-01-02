namespace UnrealEngine3.MondayNightCombat;

/// <summary>The retail HDLC2 package predates Funland. Keep its patched exports
/// available only for the duration of the level build.</summary>
internal sealed class FunlandMaterials : IDisposable
{
	const string FileName = "HostileGame/CookedOriginal/Packages/HDLC2.upk";
	const string PatchName = "HostileGame/Patches/Packages/HDLC2.upk.patch";
	readonly Mount mount;
	readonly Package package;
	readonly MemoryStream stream;
	readonly Dictionary<string, int> exports = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> textures = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Material> materials = new( StringComparer.OrdinalIgnoreCase );

	public FunlandMaterials( Mount mount, BaseFileSystem files, int version )
	{
		this.mount = mount;
		if ( !files.FileExists( PatchName ) ) return;
		using var original = files.OpenRead( FileName );
		using var patch = files.OpenRead( PatchName );
		stream = PackagePatch.Apply( original, patch );
		package = new Package( files, FileName, version, stream );
		for ( int i = 1; i <= package.Count; i++ )
		{
			var type = package.Class( i );
			if ( type.SequenceEqual( "Texture2D"u8 ) ) exports[mount.TexturePath( package, i )] = i;
			else if ( type.SequenceEqual( "Material"u8 ) || type.SequenceEqual( "MaterialInstanceConstant"u8 ) )
				exports[package.ObjectPath( i )] = i;
		}
	}

	public Material Get( string name )
	{
		if ( materials.TryGetValue( name, out var material ) ) return material;
		if ( !exports.TryGetValue( name, out int id ) ) return null;
		using var buffer = new PooledBuffer<byte>();
		var data = new MaterialData();
		for ( int depth = 0; id > 0 && depth < 16; depth++ )
		{
			var reader = package.ReadHeader( stream, id, buffer, int.MaxValue );
			id = MaterialLoader.Read( mount, package, reader, data );
		}
		return materials[name] = Surface.Create( mount, $"funland/{name}", data, LoadTexture );
	}

	Texture LoadTexture( string path )
	{
		if ( textures.TryGetValue( path, out var texture ) ) return texture;
		if ( !exports.TryGetValue( path, out int id ) ) return null;
		return textures[path] = TextureLoader.Read( package, id, stream, path, false );
	}

	public void Dispose() => stream?.Dispose();
}
