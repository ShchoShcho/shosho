using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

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
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            {
                return false;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string host = uri.DnsSafeHost.Trim().TrimEnd('.');
            if (string.IsNullOrWhiteSpace(host))
            {
                return false;
            }

            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(host, "local", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (IPAddress.TryParse(host, out var ipAddress) && IsBlockedIpAddress(ipAddress))
            {
                return false;
            }

            return true;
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

        private static bool IsBlockedIpAddress(IPAddress ipAddress)
        {
            if (ipAddress.IsIPv4MappedToIPv6)
            {
                ipAddress = ipAddress.MapToIPv4();
            }

            if (IPAddress.IsLoopback(ipAddress) ||
                ipAddress.Equals(IPAddress.Any) ||
                ipAddress.Equals(IPAddress.IPv6Any) ||
                ipAddress.Equals(IPAddress.Broadcast) ||
                ipAddress.Equals(IPAddress.None))
            {
                return true;
            }

            byte[] bytes = ipAddress.GetAddressBytes();

            if (ipAddress.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
            {
                // 0.0.0.0/8 (unspecified), 10.0.0.0/8 (private), 127.0.0.0/8 (loopback)
                if (bytes[0] == 0 || bytes[0] == 10 || bytes[0] == 127)
                {
                    return true;
                }

                // 100.64.0.0/10 (shared address space / CGNAT)
                if (bytes[0] == 100 && (bytes[1] & 0xC0) == 64)
                {
                    return true;
                }

                // 169.254.0.0/16 (link-local / cloud metadata)
                if (bytes[0] == 169 && bytes[1] == 254)
                {
                    return true;
                }

                // 172.16.0.0/12 (private)
                if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                {
                    return true;
                }

                // 192.168.0.0/16 (private)
                if (bytes[0] == 192 && bytes[1] == 168)
                {
                    return true;
                }

                // 224.0.0.0/4 (multicast) and 240.0.0.0/4 (reserved)
                if (bytes[0] >= 224)
                {
                    return true;
                }

                return false;
            }

            if (ipAddress.AddressFamily == AddressFamily.InterNetworkV6 && bytes.Length == 16)
            {
                // fc00::/7 (unique local address)
                if ((bytes[0] & 0xFE) == 0xFC)
                {
                    return true;
                }

                // fe80::/10 (link-local)
                if (ipAddress.IsIPv6LinkLocal || (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80))
                {
                    return true;
                }

                // fec0::/10 (site-local) or ff00::/8 (multicast)
                if (ipAddress.IsIPv6SiteLocal || ipAddress.IsIPv6Multicast || bytes[0] == 0xFF)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
