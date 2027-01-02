using Sandbox.Animation;

namespace UnrealEngine3;

internal sealed class AnimationSet( Package package, int id, string skeletonPath )
{
	public readonly record struct Track( int Bone, bool UsePosition );
	readonly object trackLock = new();
	Track[] tracks;

	public static void Register( GameMount host, MountContext context, List<(Package Package, int Id)> sets )
	{
		using var buffer = new PooledBuffer<byte>();
		using var header = new PooledBuffer<byte>();
		foreach ( var (source, index) in sets )
		{
			using var stream = source.Open();
			var reader = source.ReadHeader( stream, index, buffer, int.MaxValue );
			string preview = null;
			Reader sequences = default;
			while ( reader.Property( out var key, out var value ) )
			{
				if ( key.SequenceEqual( "PreviewSkelMeshName"u8 ) ) preview = value.Name();
				else if ( key.SequenceEqual( "Sequences"u8 ) ) sequences = value;
			}
			if ( sequences.Remaining == 0 ) continue;

			var mesh = host.AnimationModel( source.Name, source.ObjectName( index ), preview )?.Replace( '.', '/' );
			if ( mesh == null || host.GetByPath( $"mount://{host.Ident}/models/{mesh}.vmdl" ) is not ModelLoader target ) continue;

			var set = new AnimationSet( source, index, $"{target.Path}/skeleton.skel" );
			var directory = $"animations/{source.ObjectPath( index )}";
			int count = sequences.Int();
			for ( int i = 0; i < count; i++ )
			{
				int sequence = sequences.Int();
				if ( sequence <= 0 || !source.Class( sequence ).SequenceEqual( "AnimSequence"u8 ) ) continue;

				// The export is called AnimSequence_N. Its leading FName tag holds the public name.
				var tag = source.ReadHeader( stream, sequence, header, 36 );
				if ( !tag.Property( out var field, out var name ) || !field.SequenceEqual( "SequenceName"u8 ) ) continue;
				var label = name.Name();
				var clip = new AnimationLoader( set, sequence );
				context.Add( ResourceType.AnimationClip, $"{directory}/{label}", clip );
				target.AddClip( label, clip.Path );
			}
		}
	}

	public Clip Load( string path, int sequence, float scale )
	{
		var skeleton = Skeleton.Load( skeletonPath );
		if ( skeleton is not { IsError: false } ) return null;
		lock ( trackLock )
		{
			tracks ??= MapTracks( skeleton );
		}
		using var source = new PooledBuffer<byte>();
		return AnimationSequence.Decode( package.Read( sequence, source ), path, skeleton, tracks, scale );
	}

	Track[] MapTracks( Skeleton skeleton )
	{
		using var buffer = new PooledBuffer<byte>();
		var reader = package.Read( id, buffer );
		Reader names = default;
		bool rotationOnly = true;
		HashSet<string> useTranslation = null, forceMesh = null;
		while ( reader.Property( out var key, out var value ) )
		{
			if ( key.SequenceEqual( "TrackBoneNames"u8 ) ) names = value;
			else if ( key.SequenceEqual( "bAnimRotationOnly"u8 ) ) rotationOnly = value.Int() != 0;
			else if ( key.SequenceEqual( "UseTranslationBoneNames"u8 ) ) useTranslation = ReadNames( value );
			else if ( key.SequenceEqual( "ForceMeshTranslationBoneNames"u8 ) ) forceMesh = ReadNames( value );
		}

		var map = new Track[names.Int()];
		for ( int i = 0; i < map.Length; i++ )
		{
			var name = names.Name();
			int index = -1;
			foreach ( var bone in skeleton.Bones )
			{
				if ( !bone.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) continue;
				index = bone.Index;
				break;
			}
			bool translate = !rotationOnly || index == 0 || useTranslation?.Contains( name ) == true;
			map[i] = new( index, translate && forceMesh?.Contains( name ) != true );
		}
		return map;
	}

	static HashSet<string> ReadNames( Reader reader )
	{
		int count = reader.Int();
		var names = new HashSet<string>( count, StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < count; i++ ) names.Add( reader.Name() );
		return names;
	}
}
