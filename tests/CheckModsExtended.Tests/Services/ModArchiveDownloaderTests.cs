using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ModArchiveDownloaderTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly IFileSystem _fileSystem;

    public ModArchiveDownloaderTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), "ModArchiveDownloaderTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDirectory);
        _fileSystem = new FileSystem();
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            try
            {
                Directory.Delete(_testDirectory, true);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage>? handler = null,
        Func<HttpRequestMessage, Task<HttpResponseMessage>>? asyncHandler = null
    ) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (asyncHandler is not null)
            {
                return asyncHandler(request);
            }

            if (handler is not null)
            {
                return Task.FromResult(handler(request));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private ModArchiveDownloader CreateDownloader(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler);
        return new ModArchiveDownloader(httpClient, _fileSystem, NullLogger<ModArchiveDownloader>.Instance);
    }

    [Fact]
    public async Task DownloadArchiveAsync_ValidZip_ReturnsDownloadedArchive_WithZipFormat()
    {
        var zipBytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0xAA, 0xBB };
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/mod.zip", _testDirectory);

        Assert.True(result.IsT0);
        var archive = result.AsT0;
        Assert.Equal(ArchiveFormat.Zip, archive.Format);
        Assert.Equal(zipBytes.Length, archive.SizeBytes);
        Assert.True(File.Exists(archive.FilePath));
        Assert.Equal(".zip", Path.GetExtension(archive.FilePath));
    }

    [Fact]
    public async Task DownloadArchiveAsync_ValidZipEmptyEndHeader_ReturnsDownloadedArchive_WithZipFormat()
    {
        var zipBytes = new byte[] { 0x50, 0x4B, 0x05, 0x06, 0x00, 0x00, 0x00, 0x00 };
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/mod.zip", _testDirectory);

        Assert.True(result.IsT0);
        var archive = result.AsT0;
        Assert.Equal(ArchiveFormat.Zip, archive.Format);
        Assert.True(File.Exists(archive.FilePath));
    }

    [Fact]
    public async Task DownloadArchiveAsync_ValidSevenZip_ReturnsDownloadedArchive_WithSevenZipFormat()
    {
        var sevenZipBytes = new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x01 };
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sevenZipBytes) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-7z-compressed");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/mod.7z", _testDirectory);

        Assert.True(result.IsT0);
        var archive = result.AsT0;
        Assert.Equal(ArchiveFormat.SevenZip, archive.Format);
        Assert.True(File.Exists(archive.FilePath));
        Assert.Equal(".7z", Path.GetExtension(archive.FilePath));
    }

    [Fact]
    public async Task DownloadArchiveAsync_ValidRar_ReturnsDownloadedArchive_WithRarFormat()
    {
        var rarBytes = new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00, 0xFF };
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(rarBytes) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-rar-compressed");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/mod.rar", _testDirectory);

        Assert.True(result.IsT0);
        var archive = result.AsT0;
        Assert.Equal(ArchiveFormat.Rar, archive.Format);
        Assert.True(File.Exists(archive.FilePath));
        Assert.Equal(".rar", Path.GetExtension(archive.FilePath));
    }

    [Fact]
    public async Task DownloadArchiveAsync_HtmlContentType_ReturnsUnsupportedDownloadHost_AndDeletesTempFile()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<!DOCTYPE html><html><body>Landing</body></html>", Encoding.UTF8),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://drive.google.com/file/d/123", _testDirectory);

        Assert.True(result.IsT1);
        var error = result.AsT1;
        Assert.Equal("https://drive.google.com/file/d/123", error.Url);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_HtmlMarkupBody_ReturnsUnsupportedDownloadHost_AndDeletesTempFile()
    {
        var htmlContent = "<!DOCTYPE html>\n<html><head><title>Mega Download</title></head></html>";
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes(htmlContent)),
            };
            // Even if content type is octet-stream, the body starts with <!DOCTYPE
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://mega.nz/file/123", _testDirectory);

        Assert.True(result.IsT1);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_HtmlMarkupStartingWithHtmlTag_ReturnsUnsupportedDownloadHost()
    {
        var htmlContent = "   \r\n<html lang=\"en\"><body>Google Drive Virus Scan Warning</body></html>";
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes(htmlContent)),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://drive.google.com/uc?id=123", _testDirectory);

        Assert.True(result.IsT1);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_EmptyContent_ReturnsCorruptArchive_AndDeletesTempFile()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/empty.zip", _testDirectory);

        Assert.True(result.IsT2);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_UnknownMagicBytes_ReturnsCorruptArchive_AndDeletesTempFile()
    {
        var randomBytes = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(randomBytes) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/unknown.bin", _testDirectory);

        Assert.True(result.IsT2);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_HttpError_ReturnsApiError()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound) { ReasonPhrase = "Not Found" };
        });
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/notfound.zip", _testDirectory);

        Assert.True(result.IsT3);
        Assert.Equal(404, result.AsT3.StatusCode);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_HttpRequestException_ReturnsApiError()
    {
        var handler = new StubHttpMessageHandler(
            handler: null,
            asyncHandler: _ =>
                throw new HttpRequestException("Connection timed out", null, HttpStatusCode.GatewayTimeout)
        );
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/timeout.zip", _testDirectory);

        Assert.True(result.IsT3);
        Assert.Equal(504, result.AsT3.StatusCode);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_CancellationRequested_RethrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var downloader = CreateDownloader(handler);

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await downloader.DownloadArchiveAsync("https://example.com/cancelled.zip", _testDirectory, cts.Token);
        });
    }

    [Fact]
    public async Task DownloadArchiveAsync_TimeoutWithoutCancellationRequested_ReturnsApiError_AndDeletesTempFile()
    {
        var handler = new StubHttpMessageHandler(
            handler: null,
            asyncHandler: _ => throw new OperationCanceledException("The operation was canceled.")
        );
        var downloader = CreateDownloader(handler);

        var result = await downloader.DownloadArchiveAsync("https://example.com/timeout.zip", _testDirectory);

        Assert.True(result.IsT3);
        Assert.Contains("timed out", result.AsT3.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    [Fact]
    public async Task DownloadArchiveAsync_NonLoopbackHttpOrFileScheme_ReturnsUnsupportedDownloadHost_WithoutSendingRequest()
    {
        var requestCount = 0;
        var zipBytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0xAA, 0xBB };
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            return response;
        });
        var downloader = CreateDownloader(handler);

        var httpRemote = await downloader.DownloadArchiveAsync("http://evil.example.com/mod.zip", _testDirectory);
        var httpLan = await downloader.DownloadArchiveAsync("http://192.168.1.50:8080/mod.zip", _testDirectory);
        var fileScheme = await downloader.DownloadArchiveAsync("file:///C:/Temp/mod.zip", _testDirectory);

        Assert.True(httpRemote.IsT1);
        Assert.True(httpLan.IsT1);
        Assert.True(fileScheme.IsT1);
        Assert.Equal(0, requestCount);
        Assert.Empty(Directory.GetFiles(_testDirectory));

        var loopbackHttp = await downloader.DownloadArchiveAsync("http://127.0.0.1:18080/mod.zip", _testDirectory);
        Assert.True(loopbackHttp.IsT0);
        Assert.Equal(1, requestCount);
    }

    [Fact]
    public async Task DownloadArchiveAsync_ExceedingMaxDownloadBytes_RejectsContentLengthAndChunkedStream_AndCleansTempFile()
    {
        var oversizedBytes = new byte[1024];
        oversizedBytes[0] = 0x50;
        oversizedBytes[1] = 0x4B;
        oversizedBytes[2] = 0x03;
        oversizedBytes[3] = 0x04;

        var contentLengthHandler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(oversizedBytes),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            response.Content.Headers.ContentLength = oversizedBytes.Length;
            return response;
        });
        var cappedDownloader1 = new ModArchiveDownloader(
            new HttpClient(contentLengthHandler),
            _fileSystem,
            NullLogger<ModArchiveDownloader>.Instance
        )
        {
            MaxDownloadBytes = 512,
        };

        var headerRejected = await cappedDownloader1.DownloadArchiveAsync(
            "https://example.com/huge-header.zip",
            _testDirectory
        );
        Assert.True(headerRejected.IsT2);
        Assert.Empty(Directory.GetFiles(_testDirectory));

        var streamOnlyHandler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new UnknownLengthReadStream(oversizedBytes)),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            return response;
        });
        var cappedDownloader2 = new ModArchiveDownloader(
            new HttpClient(streamOnlyHandler),
            _fileSystem,
            NullLogger<ModArchiveDownloader>.Instance
        )
        {
            MaxDownloadBytes = 512,
        };

        var streamRejected = await cappedDownloader2.DownloadArchiveAsync(
            "https://example.com/huge-stream.zip",
            _testDirectory
        );
        Assert.True(streamRejected.IsT2);
        Assert.Empty(Directory.GetFiles(_testDirectory));
    }

    private sealed class UnknownLengthReadStream(byte[] data) : Stream
    {
        private int _offset;

        public override bool CanRead
        {
            get { return true; }
        }

        public override bool CanSeek
        {
            get { return false; }
        }

        public override bool CanWrite
        {
            get { return false; }
        }

        public override long Length
        {
            get { throw new NotSupportedException(); }
        }

        public override long Position
        {
            get { throw new NotSupportedException(); }
            set { throw new NotSupportedException(); }
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset >= data.Length)
            {
                return 0;
            }

            var toCopy = Math.Min(count, Math.Min(128, data.Length - _offset));
            Buffer.BlockCopy(data, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
