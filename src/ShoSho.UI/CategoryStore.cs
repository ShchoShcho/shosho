using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ShoSho.UI.Services;

public record CustomCategory(string Name, string Icon);

public static class CategoryStore
{
    internal const long MaxFileSizeBytes = 1 * 1024 * 1024;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ShoSho", "categories.json");

    public static List<CustomCategory> Load(ILogger? logger = null) =>
        Load(FilePath, logger);

    internal static List<CustomCategory> Load(string filePath, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        try
        {
            if (!File.Exists(filePath))
            {
                return new List<CustomCategory>();
            }

            var fileInfo = new FileInfo(filePath);
            if (fileInfo.Length > MaxFileSizeBytes)
            {
                logger?.LogWarning(
                    "Category store file exceeds maximum size ({FileSizeBytes} > {MaxFileSizeBytes} bytes): {FilePath}",
                    fileInfo.Length,
                    MaxFileSizeBytes,
                    filePath);
                return new List<CustomCategory>();
            }

            var json = File.ReadAllText(filePath);
            var items = JsonSerializer.Deserialize<List<CustomCategory>>(json);
            if (items is null)
            {
                logger?.LogWarning("Category store JSON deserialized to null: {FilePath}", filePath);
                return new List<CustomCategory>();
            }

            var validItems = new List<CustomCategory>(items.Count);
            var skippedCount = 0;

            foreach (var item in items)
            {
                if (item is not null &&
                    !string.IsNullOrWhiteSpace(item.Name) &&
                    !string.IsNullOrWhiteSpace(item.Icon))
                {
                    validItems.Add(item);
                }
                else
                {
                    skippedCount++;
                }
            }

            if (skippedCount > 0)
            {
                logger?.LogWarning(
                    "Filtered {SkippedCount} invalid category entries from {FilePath}.",
                    skippedCount,
                    filePath);
            }

            return validItems;
        }
        catch (JsonException ex)
        {
            logger?.LogWarning(ex, "Corrupted JSON in category store file: {FilePath}", filePath);
            return new List<CustomCategory>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogError(ex, "I/O error while reading category store file: {FilePath}", filePath);
            return new List<CustomCategory>();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Unexpected error while loading category store file: {FilePath}", filePath);
            return new List<CustomCategory>();
        }
    }

    public static void Save(IEnumerable<CustomCategory> categories, ILogger? logger = null) =>
        Save(categories, FilePath, logger);

    internal static void Save(IEnumerable<CustomCategory> categories, string filePath, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var tempFilePath = filePath + ".tmp";

        try
        {
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(categories);
            File.WriteAllText(tempFilePath, json);
            File.Move(tempFilePath, filePath, overwrite: true);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to save category store to {FilePath}.", filePath);
            TryDeleteTempFile(tempFilePath, logger);
            throw;
        }
    }

    private static void TryDeleteTempFile(string tempFilePath, ILogger? logger)
    {
        try
        {
            if (File.Exists(tempFilePath))
            {
                File.Delete(tempFilePath);
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Failed to clean up temporary category store file: {TempFilePath}", tempFilePath);
        }
    }
}