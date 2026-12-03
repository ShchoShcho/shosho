using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ShoSho.Core.Services;

namespace ShoSho.UI.Services
{
    public static class ImageCacheService
    {
        public const long MaxImageSizeBytes = 5 * 1024 * 1024; // 5 MB
        private const int MaxRedirects = 3;

        private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/png",
            "image/webp",
            "image/gif"
        };

        private static readonly HttpClient _httpClient = new(new HttpClientHandler
        {
            AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        public static bool IsSafeImageUrl(string? url)
        {
            return InputValidator.IsSafeExternalHttpUrl(url);
        }

        public static bool IsAllowedContentType(string? mediaType)
        {
            return !string.IsNullOrWhiteSpace(mediaType) && AllowedContentTypes.Contains(mediaType.Trim());
        }

        public static bool IsValidImageHeader(ReadOnlySpan<byte> bytes)
        {
            // JPEG: FF D8 FF
            if (bytes.Length >= 3 &&
                bytes[0] == 0xFF &&
                bytes[1] == 0xD8 &&
                bytes[2] == 0xFF)
            {
                return true;
            }

            // PNG: 89 50 4E 47
            if (bytes.Length >= 4 &&
                bytes[0] == 0x89 &&
                bytes[1] == 0x50 &&
                bytes[2] == 0x4E &&
                bytes[3] == 0x47)
            {
                return true;
            }

            // WEBP: RIFF....WEBP
            if (bytes.Length >= 12 &&
                bytes[0] == (byte)'R' &&
                bytes[1] == (byte)'I' &&
                bytes[2] == (byte)'F' &&
                bytes[3] == (byte)'F' &&
                bytes[8] == (byte)'W' &&
                bytes[9] == (byte)'E' &&
                bytes[10] == (byte)'B' &&
                bytes[11] == (byte)'P')
            {
                return true;
            }

            // GIF: GIF8 (GIF87a / GIF89a)
            if (bytes.Length >= 4 &&
                bytes[0] == (byte)'G' &&
                bytes[1] == (byte)'I' &&
                bytes[2] == (byte)'F' &&
                bytes[3] == (byte)'8')
            {
                return true;
            }

            return false;
        }

        public static async Task<string?> GetLocalPosterAsync(string webUrl, ILogger? logger = null)
        {
            if (string.IsNullOrWhiteSpace(webUrl))
            {
                return null;
            }

            string trimmedUrl = webUrl.Trim();
            if (!IsSafeImageUrl(trimmedUrl))
            {
                logger?.LogWarning("Rejected unsafe poster URL: {Url}", trimmedUrl);
                return null;
            }

            try
            {
                // Шлях до кешу: %LocalAppData%/ShoSho/Cache
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string cacheFolder = Path.Combine(localAppData, "ShoSho", "Cache");

                if (!Directory.Exists(cacheFolder))
                {
                    Directory.CreateDirectory(cacheFolder);
                }

                byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(trimmedUrl));
                string fileName = Convert.ToHexString(hashBytes) + ".jpg";
                string localFilePath = Path.Combine(cacheFolder, fileName);

                if (File.Exists(localFilePath))
                {
                    return localFilePath;
                }

                using var response = await SendWithSafeRedirectsAsync(new Uri(trimmedUrl), logger);
                if (response is null)
                {
                    return null;
                }

                if (!response.IsSuccessStatusCode)
                {
                    logger?.LogWarning(
                        "Failed to download poster from {Url}. HTTP status: {StatusCode}",
                        trimmedUrl,
                        (int)response.StatusCode);
                    return null;
                }

                string? mediaType = response.Content.Headers.ContentType?.MediaType;
                if (!IsAllowedContentType(mediaType))
                {
                    logger?.LogWarning(
                        "Rejected poster with disallowed Content-Type '{ContentType}' from {Url}",
                        mediaType ?? "(none)",
                        trimmedUrl);
                    return null;
                }

                long? contentLength = response.Content.Headers.ContentLength;
                if (contentLength.HasValue && contentLength.Value > MaxImageSizeBytes)
                {
                    logger?.LogWarning(
                        "Rejected poster exceeding max size ({ContentLength} > {MaxBytes} bytes) from {Url}",
                        contentLength.Value,
                        MaxImageSizeBytes,
                        trimmedUrl);
                    return null;
                }

                int initialCapacity = contentLength is > 0 and <= MaxImageSizeBytes
                    ? (int)contentLength.Value
                    : 16 * 1024;

                await using var contentStream = await response.Content.ReadAsStreamAsync();
                using var memoryStream = new MemoryStream(initialCapacity);
                byte[] buffer = new byte[8192];
                long totalBytesRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer)) > 0)
                {
                    totalBytesRead += bytesRead;
                    if (totalBytesRead > MaxImageSizeBytes)
                    {
                        logger?.LogWarning(
                            "Aborted poster download exceeding max size ({MaxBytes} bytes) from {Url}",
                            MaxImageSizeBytes,
                            trimmedUrl);
                        return null;
                    }

                    memoryStream.Write(buffer, 0, bytesRead);
                }

                byte[] imageBytes = memoryStream.ToArray();
                if (!IsValidImageHeader(imageBytes))
                {
                    logger?.LogWarning("Rejected poster with invalid image magic bytes from {Url}", trimmedUrl);
                    return null;
                }

                await File.WriteAllBytesAsync(localFilePath, imageBytes);
                return localFilePath;
            }
            catch (HttpRequestException ex)
            {
                logger?.LogWarning(ex, "Network error while downloading poster from {Url}", trimmedUrl);
                return null;
            }
            catch (TaskCanceledException ex)
            {
                logger?.LogWarning(ex, "Request timed out or was canceled while downloading poster from {Url}", trimmedUrl);
                return null;
            }
            catch (IOException ex)
            {
                logger?.LogWarning(ex, "I/O error while caching poster for {Url}", trimmedUrl);
                return null;
            }
            catch (UnauthorizedAccessException ex)
            {
                logger?.LogWarning(ex, "Access denied while caching poster for {Url}", trimmedUrl);
                return null;
            }
        }

        private static async Task<HttpResponseMessage?> SendWithSafeRedirectsAsync(Uri initialUri, ILogger? logger)
        {
            Uri currentUri = initialUri;

            for (int redirectCount = 0; redirectCount <= MaxRedirects; redirectCount++)
            {
                var response = await _httpClient.GetAsync(currentUri, HttpCompletionOption.ResponseHeadersRead);
                if (!IsRedirectStatusCode(response.StatusCode))
                {
                    return response;
                }

                var location = response.Headers.Location;
                response.Dispose();

                if (location is null)
                {
                    logger?.LogWarning("Poster redirect response missing Location header for {Url}", currentUri);
                    return null;
                }

                var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                if (!IsSafeImageUrl(nextUri.AbsoluteUri))
                {
                    logger?.LogWarning("Rejected unsafe poster redirect target: {Url}", nextUri);
                    return null;
                }

                currentUri = nextUri;
            }

            logger?.LogWarning("Aborted poster download after exceeding max redirects ({MaxRedirects}) for {Url}", MaxRedirects, initialUri);
            return null;
        }

        private static bool IsRedirectStatusCode(HttpStatusCode statusCode)
        {
            return statusCode is HttpStatusCode.MovedPermanently
                or HttpStatusCode.Found
                or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect;
        }
    }
}
