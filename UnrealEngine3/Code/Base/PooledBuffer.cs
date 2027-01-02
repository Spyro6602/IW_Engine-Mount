using System.Buffers;

namespace UnrealEngine3;

/// <summary>Temporary storage for decoding and uploading. Only expose the requested range to readers.</summary>
internal sealed class PooledBuffer<T> : IDisposable where T : unmanaged
{
	T[] buffer;
	public Span<T> Span => buffer.AsSpan( 0, length );
	int length;

	public T[] Rent( int count )
	{
		if ( buffer is null || count > buffer.Length )
		{
			Dispose();
			buffer = ArrayPool<T>.Shared.Rent( count );
		}
		length = count;
		return buffer;
	}

	public Span<T> Append( int count )
	{
		int offset = length;
		length = checked(length + count);
		if ( buffer == null || length > buffer.Length )
		{
			var next = ArrayPool<T>.Shared.Rent( length );
			if ( buffer != null )
			{
				buffer.AsSpan( 0, offset ).CopyTo( next );
				ArrayPool<T>.Shared.Return( buffer );
			}
			buffer = next;
		}
		return buffer.AsSpan( offset, count );
	}

	public void Dispose()
	{
		if ( buffer is null ) return;
		ArrayPool<T>.Shared.Return( buffer );
		buffer = null;
		length = 0;
	}
}
