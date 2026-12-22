using Rex.Media.IO;

namespace Rex.Media.Tests.Robustness;

/// <summary>Bytes arriving from somewhere that never says how many there will be, as a live stream does.</summary>
internal sealed class UnsizedSource(byte[] data) : IByteSource
{
    private readonly MemoryByteSource _inner = new(data, "unsized");

    public string Name => _inner.Name;

    public long? Length => null;

    public bool CanSeek => true;

    public int Read(long position, Span<byte> destination, CancellationToken cancellationToken) => _inner.Read(position, destination, cancellationToken);

    public void Dispose() => _inner.Dispose();
}

/// <summary>A file still being written: what it holds now is not yet all it will hold.</summary>
internal sealed class StillGrowingSource(byte[] data) : IGrowingByteSource
{
    private readonly MemoryByteSource _inner = new(data, "growing");

    public string Name => _inner.Name;

    public long? Length => _inner.Length;

    public bool CanSeek => true;

    public ByteSourceExtent Extent => new(data.Length, 0);

    public int Read(long position, Span<byte> destination, CancellationToken cancellationToken) => _inner.Read(position, destination, cancellationToken);

    public ByteSourceChange WaitForChange(ByteSourceExtent observed, TimeSpan timeout, CancellationToken cancellationToken) => ByteSourceChange.TimedOut;

    public void Dispose() => _inner.Dispose();
}
