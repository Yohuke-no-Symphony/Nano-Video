namespace NanoVideo.Core.Assets;

internal sealed class AssetReadStream : Stream
{
    private readonly AssetReader reader;
    private readonly Guid id;
    private readonly AssetReadKind kind;
    private long position;
    private bool disposed;

    internal AssetReadStream(AssetReader reader, Guid id, AssetReadKind kind)
    {
        this.reader = reader;
        this.id = id;
        this.kind = kind;
        Length = reader.Read(new(id, kind)).Length;
    }

    public override bool CanRead => !disposed;
    public override bool CanSeek => !disposed;
    public override bool CanWrite => false;
    public override long Length { get; }

    public override long Position
    {
        get => position;
        set
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Position >= Length || buffer.IsEmpty)
        {
            return 0;
        }
        var count = (int)Math.Min(Math.Min(buffer.Length, AssetReader.BLOCK_BYTES), Length - Position);
        var block = reader.Read(new(id, kind, Position, count));
        if (block.Length != Length || block.Data is not { Length: > 0 } bytes || bytes.Length > count)
        {
            throw new InvalidDataException();
        }
        bytes.CopyTo(buffer);
        Position += bytes.Length;
        return bytes.Length;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(Position + offset),
            SeekOrigin.End => checked(Length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        return Position;
    }

    protected override void Dispose(bool disposing)
    {
        disposed = true;
        base.Dispose(disposing);
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
