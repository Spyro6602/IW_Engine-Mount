namespace UnrealEngine3;

public abstract class GameMount : BaseGameMount
{
	protected abstract string Directory { get; }
	protected abstract int PackageVersion { get; }
	internal abstract float Scale { get; }
	protected virtual bool IncludePackage( string name ) => true;
	protected virtual bool IncludeModel( string package, string name, bool skeletal ) => true;
	internal virtual (string Package, string Asset) SharedPhysics( string model ) => default;
	internal abstract Material CreateMaterial( string path, MaterialData data );

	BaseFileSystem files;
	readonly Dictionary<string, Package> packages = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		files = SteamAppId is long id ? context.GetFileSystem( id ) : null;
		IsInstalled = files?.DirectoryExists( Directory ) == true;
	}

	protected override Task Mount( MountContext context )
	{
		foreach ( var file in files.FindFile( Directory, "*.upk" ) )
		{
			if ( !IncludePackage( System.IO.Path.GetFileNameWithoutExtension( file ) ) ) continue;
			try
			{
				var package = new Package( files, $"{Directory}/{file}", PackageVersion );
				packages[package.Name] = package;
				Register( context, package );
			}
			catch ( InvalidDataException e )
			{
				Log.Warning( e.Message );
			}
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		packages.Clear();
	}

	void Register( MountContext context, Package package )
	{
		for ( int id = 1; id <= package.Count; id++ )
		{
			var type = package.Class( id );
			bool skeletal = type.SequenceEqual( "SkeletalMesh"u8 );
			if ( skeletal || type.SequenceEqual( "StaticMesh"u8 ) )
			{
				if ( IncludeModel( package.Name, package.ObjectName( id ), skeletal ) )
					context.Add( ResourceType.Model, $"models/{package.ObjectPath( id )}", new ModelLoader( package, id, skeletal ) );
			}
			else if ( type.SequenceEqual( "MaterialInstanceConstant"u8 ) || type.SequenceEqual( "Material"u8 ) )
			{
				context.Add( ResourceType.Material, $"materials/{package.ObjectPath( id )}", new MaterialLoader( package, id ) { Flags = ResourceFlags.DeveloperOnly } );
			}
			else if ( type.SequenceEqual( "Texture2D"u8 ) && !package.IsThumbnail( id ) )
			{
				context.Add( ResourceType.Texture, $"textures/{package.ObjectPath( id )}", new TextureLoader( package, id ) { Flags = ResourceFlags.DeveloperOnly } );
			}
		}
	}

	internal Package FindPackage( string name ) => packages.GetValueOrDefault( name );
	internal virtual string ResolveMaterial( string path ) => path;
	internal string MaterialPath( Package package, int id ) => $"mount://{Ident}/materials/{ResolveMaterial( package.ObjectPath( id ) )}.vmat";
	internal string TexturePath( Package package, int id ) => $"mount://{Ident}/textures/{package.ObjectPath( id )}.vtex";
}
