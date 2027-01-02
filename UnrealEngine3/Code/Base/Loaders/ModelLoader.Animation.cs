using Sandbox.Animation;

namespace UnrealEngine3;

internal sealed partial class ModelLoader
{
	Dictionary<string, string> clips;

	public void AddClip( string name, string path )
	{
		clips ??= new( StringComparer.OrdinalIgnoreCase );
		// The same model can have several sets with a clip of this name.
		// Only expose a shorthand when the selection is unambiguous.
		if ( !clips.TryAdd( name, path ) ) clips[name] = null;
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.AnimationSkeleton;
		if ( !skeletal ) return null;
		if ( name.Equals( "skeleton.skel", StringComparison.OrdinalIgnoreCase ) ) return new SkeletonLoader( package, id );

		type = ResourceType.AnimationGraph;
		if ( clips == null || !name.EndsWith( ".ag", StringComparison.OrdinalIgnoreCase ) ) return null;
		return clips.GetValueOrDefault( name[..^3] ) is { } path ? new LoopGraphLoader( path ) : null;
	}

	sealed class SkeletonLoader( Package source, int mesh ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			// The reference skeleton precedes every LOD. No model, materials or physics are needed.
			using var stream = source.Open();
			using var buffer = new PooledBuffer<byte>();
			var reader = source.ReadHeader( stream, mesh, buffer, 32 * 1024 );
			reader.SkipProperties();
			reader.Skip( 28 );
			reader.Skip( checked(reader.Int() * 4) );
			var bones = ReadBones( ref reader, Host.Scale );
			var builder = new SkeletonBuilder();
			for ( int i = 0; i < bones.Length; i++ )
			{
				ref readonly var bone = ref bones[i];
				if ( i == 0 ) builder.AddBone( bone.Name, bone.Bind );
				else
				{
					ref readonly var parent = ref bones[bone.Parent];
					builder.AddBone( bone.Name, parent.Bind.ToLocal( bone.Bind ), parent.Name );
				}
			}
			return builder.Create( Path );
		}
	}
}

internal sealed class AnimationLoader( AnimationSet set, int sequence ) : ResourceLoader<GameMount>
{
	protected override object Load() => set.Load( Path, sequence, Host.Scale );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.AnimationGraph;
		return name.Equals( "loop.ag", StringComparison.OrdinalIgnoreCase ) ? new LoopGraphLoader( Path ) : null;
	}
}

internal sealed class LoopGraphLoader( string path ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		if ( Clip.Load( path ) is not { IsError: false } clip ) return null;
		var graph = new GraphBuilder().WithSkeleton( clip.Skeleton );
		return graph.Create( graph.Clip( clip ), Path );
	}
}
