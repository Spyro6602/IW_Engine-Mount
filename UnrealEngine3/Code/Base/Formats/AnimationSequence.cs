using Sandbox.Animation;
using System.Buffers.Binary;

namespace UnrealEngine3;

internal static class AnimationSequence
{
	enum RotationFormat { Quaternion, Float96, Fixed48 }

	public static Clip Decode( Reader reader, string path, Skeleton skeleton, AnimationSet.Track[] mapping, float scale )
	{
		int frames = 0;
		float duration = 0, rate = 1;
		bool variable = false;
		var format = RotationFormat.Quaternion;
		Reader offsets = default;
		while ( reader.Property( out var key, out var value ) )
		{
			if ( key.SequenceEqual( "NumFrames"u8 ) ) frames = value.Int();
			else if ( key.SequenceEqual( "SequenceLength"u8 ) ) duration = value.Float();
			else if ( key.SequenceEqual( "RateScale"u8 ) ) rate = value.Float();
			else if ( key.SequenceEqual( "CompressedTrackOffsets"u8 ) ) offsets = value;
			else if ( key.SequenceEqual( "KeyEncodingFormat"u8 ) ) variable = value.Name() == "AKF_VariableKeyLerp";
			else if ( key.SequenceEqual( "RotationCompressionFormat"u8 ) )
			{
				format = value.Name() switch
				{
					"ACF_None" => RotationFormat.Quaternion,
					"ACF_Float96NoW" => RotationFormat.Float96,
					"ACF_Fixed48NoW" => RotationFormat.Fixed48,
					_ => throw new InvalidDataException( "Unsupported rotation compression" )
				};
			}
		}

		if ( frames is < 1 or > 65535 || !(duration > 0) || !(rate > 0) || offsets.Int() != mapping.Length * 4 )
			throw new InvalidDataException( "Invalid animation header" );
		if ( reader.Int() != 0 ) throw new InvalidDataException( "Expected cooked animation tracks" );
		var bytes = reader.Take( reader.Int() );
		int timeSize = variable ? (frames > 255 ? 2 : 1) : 0;
		int stride = format switch { RotationFormat.Fixed48 => 6, RotationFormat.Float96 => 12, _ => 16 };

		using var channels = new PooledBuffer<Channel>();
		channels.Rent( mapping.Length * 2 );
		var keys = channels.Span;
		for ( int i = 0; i < mapping.Length; i++ )
		{
			keys[i * 2] = new Channel( offsets.Int(), offsets.Int(), 12, timeSize, false );
			keys[i * 2 + 1] = new Channel( offsets.Int(), offsets.Int(), stride, timeSize, true );
		}

		using var transforms = new PooledBuffer<Transform>();
		transforms.Rent( skeleton.BoneCount );
		var pose = transforms.Span;
		foreach ( var bone in skeleton.Bones ) pose[bone.Index] = bone.LocalTransform;
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = Math.Max( 1, frames - 1 ) * rate / duration };
		for ( int frame = 0; frame < frames; frame++ )
		{
			for ( int i = 0; i < mapping.Length; i++ )
			{
				var track = mapping[i];
				if ( track.Bone < 0 ) continue;

				ref var bone = ref pose[track.Bone];
				ref var position = ref keys[i * 2];
				ref var rotation = ref keys[i * 2 + 1];
				if ( track.UsePosition && (frame == 0 || position.Count > 1) )
				{
					var data = position.Sample( bytes, frame, out float t );
					var vector = data.Vector();
					bone.Position = (t > 0 ? Vector3.Lerp( vector, data.Vector(), t ) : vector) * scale;
				}

				if ( frame == 0 || rotation.Count > 1 )
				{
					var data = rotation.Sample( bytes, frame, out float t );
					var first = ReadRotation( ref data, rotation.Count == 1 ? RotationFormat.Float96 : format );
					var orientation = t > 0 ? Rotation.Slerp( first, ReadRotation( ref data, format ), t ) : first;
					// UE3 stores non-root animation quaternions conjugated relative to the reference skeleton.
					bone.Rotation = track.Bone == 0 ? orientation : orientation.Inverse;
				}
			}
			builder.AddFrame( pose );
		}
		if ( frames == 1 ) builder.AddFrame( pose );
		return builder.Create( path );
	}

	static Rotation ReadRotation( ref Reader r, RotationFormat format )
	{
		var xyz = format == RotationFormat.Fixed48
			? new Vector3( r.Short() - 32767, r.Short() - 32767, r.Short() - 32767 ) / 32767f
			: new Vector3( r.Float(), r.Float(), r.Float() );
		float w = format == RotationFormat.Quaternion ? r.Float() : MathF.Sqrt( Math.Max( 0, 1 - xyz.LengthSquared ) );
		return new Rotation( -xyz.x, xyz.y, -xyz.z, w ).Normal;
	}

	// Walk sparse keys forward once. The frame table follows the aligned key data.
	struct Channel
	{
		public readonly int Count;
		readonly int start, stride, times, timeSize;
		int current;

		public Channel( int offset, int count, int size, int timeSize, bool rotation )
		{
			if ( count < 1 || offset < 0 ) throw new InvalidDataException( "Invalid animation track" );
			Count = count;
			// Multi-key rotation tracks in this layout begin with 3 minima and 3 ranges.
			start = checked(offset + (rotation && count > 1 ? 24 : 0));
			stride = count == 1 ? 12 : size;
			times = checked(start + stride * count + 3) & ~3;
			this.timeSize = timeSize;
			current = 0;
		}

		readonly int Time( ReadOnlySpan<byte> data, int index ) => timeSize == 1
			? data[times + index] : BinaryPrimitives.ReadUInt16LittleEndian( data[(times + index * 2)..] );

		public Reader Sample( ReadOnlySpan<byte> data, int frame, out float blend )
		{
			blend = 0;
			if ( Count == 1 ) return new Reader( data[start..] );
			if ( timeSize == 0 ) return new Reader( data[(start + stride * frame)..] );

			while ( current + 1 < Count && Time( data, current + 1 ) <= frame ) current++;
			int first = Time( data, current );
			if ( current + 1 < Count && first < frame )
				blend = (float)(frame - first) / (Time( data, current + 1 ) - first);
			return new Reader( data[(start + stride * current)..] );
		}
	}
}
