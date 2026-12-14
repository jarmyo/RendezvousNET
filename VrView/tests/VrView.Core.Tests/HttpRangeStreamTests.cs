using System.Net;
using System.Net.Http.Headers;
using VrView.Core;
using Xunit;

namespace VrView.Core.Tests;

public class HttpRangeStreamTests
{
    /// <summary>A server that answers range requests from a byte array.</summary>
    private sealed class RangeServer(byte[] file, bool ranges = true) : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            if (!ranges || request.Headers.Range?.Ranges.FirstOrDefault() is not { } r)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
            long from = r.From ?? 0, to = Math.Min(r.To ?? file.Length - 1, file.Length - 1);
            var content = new ByteArrayContent(file[(int)from..(int)(to + 1)]);
            content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, file.Length);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content });
        }
    }

    [Fact]
    public void Reads_any_part_of_a_big_file_fetching_only_the_blocks_needed()
    {
        var file = new byte[3_000_000];
        new Random(4).NextBytes(file);
        var server = new RangeServer(file);
        using var stream = new HttpRangeStream(new HttpClient(server), "https://site/video.mp4");
        Assert.Equal(file.Length, stream.Length);
        stream.Seek(-100, SeekOrigin.End);
        var tail = new byte[100];
        Assert.Equal(100, stream.Read(tail, 0, 100));
        Assert.Equal(file[^100..], tail);
        // A read across two blocks.
        stream.Position = HttpRangeStream.BlockSize - 10;
        var across = new byte[30];
        Assert.Equal(30, stream.Read(across, 0, 30));
        Assert.Equal(file[(HttpRangeStream.BlockSize - 10)..(HttpRangeStream.BlockSize + 20)], across);
        Assert.True(server.Calls <= 4); // first block (size), last block, the next one: never the whole file
    }

    [Fact]
    public void A_server_without_ranges_gives_no_metadata_instead_of_downloading_the_video()
    {
        var stream = new HttpRangeStream(new HttpClient(new RangeServer(new byte[1000], ranges: false)), "https://site/v.mp4");
        Assert.Throws<IOException>(() => stream.Length);
        Assert.Null(SphericalMetadata.Read(new HttpRangeStream(new HttpClient(new RangeServer(new byte[1000], ranges: false)), "https://site/v.mp4")));
    }
}
