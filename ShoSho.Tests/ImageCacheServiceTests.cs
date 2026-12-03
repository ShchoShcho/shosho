using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ShoSho.Infrastructure.Data;
using ShoSho.UI.Services;
using Xunit;

namespace ShoSho.Tests;

public class ImageCacheServiceTests
{
    [Theory]
    [InlineData("https://example.com/a.jpg")]
    [InlineData("http://example.com/poster.png")]
    [InlineData("HTTPS://cdn.example.org/images/cover.webp?size=large")]
    [InlineData("https://8.8.8.8/poster.gif")]
    [InlineData("http://172.15.0.1/poster.jpg")]
    [InlineData("http://172.32.0.1/poster.jpg")]
    public void IsSafeImageUrl_WithPublicHttpOrHttpsUrl_ReturnsTrue(string url)
    {
        Assert.True(ImageCacheService.IsSafeImageUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/relative/path/poster.jpg")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com/a.jpg")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("http://localhost/a.jpg")]
    [InlineData("https://LOCALHOST:8080/a.jpg")]
    [InlineData("http://api.localhost/a.jpg")]
    [InlineData("http://localhost./a.jpg")]
    [InlineData("http://printer.local/a.jpg")]
    [InlineData("http://127.0.0.1/a.jpg")]
    [InlineData("http://127.12.34.56/a.jpg")]
    [InlineData("http://[::1]/a.jpg")]
    [InlineData("http://[::ffff:127.0.0.1]/a.jpg")]
    [InlineData("http://0.0.0.0/a.jpg")]
    [InlineData("http://10.0.0.1/a.jpg")]
    [InlineData("http://172.16.0.1/a.jpg")]
    [InlineData("http://172.31.255.255/a.jpg")]
    [InlineData("http://192.168.1.1/a.jpg")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[fc00::1]/a.jpg")]
    [InlineData("http://[fd12:3456:789a::1]/a.jpg")]
    [InlineData("http://[fe80::1]/a.jpg")]
    public void IsSafeImageUrl_WithUnsafeOrPrivateUrl_ReturnsFalse(string? url)
    {
        Assert.False(ImageCacheService.IsSafeImageUrl(url));
    }

    [Fact]
    public void IsValidImageHeader_WithValidJpegBytes_ReturnsTrue()
    {
        byte[] jpegHeader = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
        Assert.True(ImageCacheService.IsValidImageHeader(jpegHeader));
    }

    [Fact]
    public void IsValidImageHeader_WithValidPngBytes_ReturnsTrue()
    {
        byte[] pngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.True(ImageCacheService.IsValidImageHeader(pngHeader));
    }

    [Fact]
    public void IsValidImageHeader_WithValidWebpBytes_ReturnsTrue()
    {
        byte[] webpHeader =
        [
            (byte)'R', (byte)'I', (byte)'F', (byte)'F',
            0x24, 0x00, 0x00, 0x00,
            (byte)'W', (byte)'E', (byte)'B', (byte)'P',
            (byte)'V', (byte)'P', (byte)'8', (byte)' '
        ];
        Assert.True(ImageCacheService.IsValidImageHeader(webpHeader));
    }

    [Theory]
    [InlineData("GIF87a")]
    [InlineData("GIF89a")]
    public void IsValidImageHeader_WithValidGifBytes_ReturnsTrue(string header)
    {
        byte[] gifHeader = Encoding.ASCII.GetBytes(header);
        Assert.True(ImageCacheService.IsValidImageHeader(gifHeader));
    }

    [Fact]
    public void IsValidImageHeader_WithPlainText_ReturnsFalse()
    {
        byte[] textBytes = Encoding.UTF8.GetBytes("This is plain text, not an image.");
        Assert.False(ImageCacheService.IsValidImageHeader(textBytes));
    }

    [Fact]
    public void IsValidImageHeader_WithExeHeaderMz_ReturnsFalse()
    {
        byte[] exeHeader = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00];
        Assert.False(ImageCacheService.IsValidImageHeader(exeHeader));
    }

    [Fact]
    public void IsValidImageHeader_WithEmptyOrTruncatedBytes_ReturnsFalse()
    {
        Assert.False(ImageCacheService.IsValidImageHeader(ReadOnlySpan<byte>.Empty));
        Assert.False(ImageCacheService.IsValidImageHeader([0xFF, 0xD8]));
        Assert.False(ImageCacheService.IsValidImageHeader([0x89, 0x50, 0x4E]));
        Assert.False(ImageCacheService.IsValidImageHeader(Encoding.ASCII.GetBytes("RIFF1234AVI ")));
    }

    [Theory]
    [InlineData("image/jpeg", true)]
    [InlineData("IMAGE/PNG", true)]
    [InlineData("image/webp", true)]
    [InlineData("image/gif", true)]
    [InlineData("image/svg+xml", false)]
    [InlineData("text/html", false)]
    [InlineData("application/octet-stream", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsAllowedContentType_ValidatesSupportedImageMimeTypes(string? mediaType, bool expected)
    {
        Assert.Equal(expected, ImageCacheService.IsAllowedContentType(mediaType));
    }

    [Fact]
    public async Task GetLocalPosterAsync_WithUnsafeUrl_ReturnsNullAndLogsWarning()
    {
        var logger = new RecordingLogger();

        var result = await ImageCacheService.GetLocalPosterAsync("http://127.0.0.1/secret.jpg", logger);

        Assert.Null(result);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning);
    }

    [Theory]
    [InlineData("Data Source=../../evil.db")]
    [InlineData("Data Source=..\\..\\evil.db")]
    [InlineData("Data Source=../ShoShoEvil/evil.db")]
    [InlineData("Data Source=\\evil.db")]
    public void DbContextConfigure_WithRelativePathTraversal_ThrowsArgumentException(string connectionString)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ShoShoDbContext>();

        Assert.Throws<ArgumentException>(() => ShoShoDbContext.Configure(optionsBuilder, connectionString));
    }

    [Fact]
    public void DbContextConfigure_WithMemoryAndAbsoluteTempPath_Succeeds()
    {
        var memoryBuilder = new DbContextOptionsBuilder<ShoShoDbContext>();
        ShoShoDbContext.Configure(memoryBuilder, "Data Source=:memory:");
        Assert.True(memoryBuilder.IsConfigured);

        var tempDir = Path.Combine(Path.GetTempPath(), "ShoSho-path-test-" + Guid.NewGuid());
        try
        {
            var tempDbPath = Path.Combine(tempDir, "test.db");
            var tempBuilder = new DbContextOptionsBuilder<ShoShoDbContext>();
            ShoShoDbContext.Configure(tempBuilder, $"Data Source={tempDbPath}");
            Assert.True(tempBuilder.IsConfigured);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
