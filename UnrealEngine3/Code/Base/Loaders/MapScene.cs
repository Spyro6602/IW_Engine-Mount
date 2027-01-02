namespace UnrealEngine3;

internal class MapScene( BaseFileSystem files, string file, int version ) : SceneLoader<GameMount>
{
	internal enum Kind { Ignore, Start, Mesh }
	readonly List<Model> models = new();

	internal virtual Kind ActorType( ReadOnlySpan<byte> type )
	{
		if ( type.SequenceEqual( "PlayerStart"u8 ) ) return Kind.Start;
		if ( type.SequenceEqual( "StaticMeshActor"u8 ) || type.SequenceEqual( "SkeletalMeshActor"u8 ) ) return Kind.Mesh;
		return Kind.Ignore;
	}

	protected virtual void Environment( GameObject root ) { }
	internal virtual Material Surface( Material material, string name, Texture atlas ) => material;

	protected virtual Stream OpenLevel() => files.OpenRead( file );

	protected override void BuildScene()
	{
		using var source = OpenLevel();
		using var stream = new ChunkStream( source );
		var package = new Package( files, file, version, stream );
		using var level = new Level( package, stream, Host.Scale );
		level.ReadActors( this );

		var root = new GameObject( true, package.Name ) { IsStatic = true };
		root.Scene.NavMesh.IsEnabled = false;
		using var geometry = new WorldGeometry( this, Host, package, level );
		geometry.Build( root, models );
		Environment( root );
		foreach ( var start in level.Starts )
		{
			var spawn = new GameObject( true, "Player Start" );
			spawn.WorldPosition = start.Position;
			spawn.WorldRotation = start.Rotation;
			spawn.AddComponent<SpawnPoint>();
		}
	}

	protected override void OnSceneUnloaded() => models.Clear();
}
