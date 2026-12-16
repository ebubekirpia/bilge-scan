using System.IO.Compression;

namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>
/// Taramasız PNG'nin satırlarını sırayla verir (IDAT'ı açar, süzgeci geri alır); görüntünün tamamı belleğe alınmaz.
/// Streams the raw (unfiltered) rows of a non-interlaced PNG without loading the image.
/// </summary>
internal sealed class PngRows : IDisposable
{
    private readonly FileStream _file;
    private readonly ZLibStream _inflate;
    private readonly int _rowBytes;
    private readonly int _bytesPerPixel;
    private byte[] _previous;
    private byte[] _current;
    private readonly byte[] _filtered;

    public PngRows(string path, StreamingPdfWriter.PngInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        Info = info;
        var bitsPerPixel = info.BitDepth * (info.ColorType == 2 ? 3 : 1);
        _rowBytes = ((info.Width * bitsPerPixel) + 7) / 8;
        _bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        _previous = new byte[_rowBytes];
        _current = new byte[_rowBytes];
        _filtered = new byte[_rowBytes];
        _file = File.OpenRead(path);
        _inflate = new ZLibStream(new IdatStream(_file, info.IdatChunks), CompressionMode.Decompress);
    }

    public StreamingPdfWriter.PngInfo Info { get; }

    /// <summary>Sıradaki satır (süzgeci geri alınmış); bir sonraki çağrıda geçerliliğini yitirir.</summary>
    public ReadOnlySpan<byte> ReadRow()
    {
        var filter = _inflate.ReadByte();
        if (filter < 0)
        {
            throw new InvalidDataException("PNG satırı eksik.");
        }

        _inflate.ReadExactly(_filtered);
        (_previous, _current) = (_current, _previous);
        for (var i = 0; i < _rowBytes; i++)
        {
            var left = i >= _bytesPerPixel ? _current[i - _bytesPerPixel] : 0;
            var up = _previous[i];
            var upLeft = i >= _bytesPerPixel ? _previous[i - _bytesPerPixel] : 0;
            _current[i] = (byte)(_filtered[i] + filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                4 => Paeth(left, up, upLeft),
                _ => throw new InvalidDataException("PNG süzgeci geçersiz."),
            });
        }

        return _current;
    }

    public void Dispose()
    {
        _inflate.Dispose();
        _file.Dispose();
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>IDAT parçalarını art arda tek akış gibi okur / concatenates IDAT payloads.</summary>
    private sealed class IdatStream(FileStream file, IReadOnlyList<(long Offset, long Length)> chunks) : Stream
    {
        private int _chunk;
        private long _remaining = chunks.Count > 0 ? chunks[0].Length : 0;
        private bool _positioned;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            while (_chunk < chunks.Count)
            {
                if (!_positioned)
                {
                    file.Seek(chunks[_chunk].Offset, SeekOrigin.Begin);
                    _remaining = chunks[_chunk].Length;
                    _positioned = true;
                }

                if (_remaining == 0)
                {
                    _chunk++;
                    _positioned = false;
                    continue;
                }

                var read = file.Read(buffer, offset, (int)Math.Min(count, _remaining));
                if (read == 0)
                {
                    return 0;
                }

                _remaining -= read;
                return read;
            }

            return 0;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
