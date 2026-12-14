using System.Net;
using System.Net.Http.Headers;

namespace VrView.Core;

/// <summary>
/// A read-only, seekable view of a web file that fetches only the parts that are read, with HTTP Range
/// requests in blocks. Enough to read an MP4's boxes (its spherical metadata sits in the moov box, often at
/// the end of a file of several GB) without downloading the video.
/// </summary>
public sealed class HttpRangeStream : Stream
{
    public const int BlockSize = 64 * 1024;
    /// <summary>A file that needs more requests than this is not read further (a stalled or huge walk).</summary>
    public const int MaxRequests = 64;

    private readonly HttpClient _client;
    private readonly string _url;
    private readonly IReadOnlyDictionary<string, string> _headers;
    private readonly Dictionary<long, byte[]> _blocks = [];
    private long _position;
    private long _length = -1;

    public int Requests { get; private set; }

    public HttpRangeStream(HttpClient client, string url, IReadOnlyDictionary<string, string>? headers = null)
    {
        _client = client;
        _url = url;
        _headers = headers ?? new Dictionary<string, string>();
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;

    /// <summary>The file's size, from the first range answer ("bytes 0-65535/123456").</summary>
    public override long Length
    {
        get
        {
            if (_length < 0) Block(0);
            return _length;
        }
    }

    public override long Position
    {
        get => _position;
        set => _position = Math.Max(0, value);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count <= 0 || _position >= Length) return 0;
        int done = 0;
        while (done < count && _position < _length)
        {
            long start = _position / BlockSize * BlockSize;
            var block = Block(start);
            int inBlock = (int)(_position - start);
            if (inBlock >= block.Length) break;
            int n = Math.Min(count - done, block.Length - inBlock);
            Array.Copy(block, inBlock, buffer, offset + done, n);
            done += n;
            _position += n;
        }
        return done;
    }

    private byte[] Block(long start)
    {
        if (_blocks.TryGetValue(start, out var cached)) return cached;
        if (++Requests > MaxRequests) throw new IOException("Too many requests to read the file's boxes");
        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        foreach (var (k, v) in _headers) request.Headers.TryAddWithoutValidation(k, v);
        request.Headers.Range = new RangeHeaderValue(start, start + BlockSize - 1);
        // Synchronous on purpose: the box reader is synchronous and runs on a worker thread.
        using var response = _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (response.StatusCode != HttpStatusCode.PartialContent)
            throw new IOException($"The server does not send parts of the file ({(int)response.StatusCode})");
        if (_length < 0)
            _length = response.Content.Headers.ContentRange?.Length
                      ?? throw new IOException("The server did not say the file's size");
        var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        if (bytes.Length > BlockSize) Array.Resize(ref bytes, BlockSize);
        _blocks[start] = bytes;
        return bytes;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => Length + offset,
        };
        return _position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
