using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Logging;
using ShoSho.UI.Services;
using Xunit;

namespace ShoSho.Tests;

public class CategoryStoreTests : IDisposable
{
    private readonly string _tempDirectory;

    public CategoryStoreTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "ShoSho-CategoryStoreTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_ShouldPersistCategoriesAtomically()
    {
        var filePath = Path.Combine(_tempDirectory, "categories.json");
        var initial = new[]
        {
            new CustomCategory("Аніме", "🎌"),
            new CustomCategory("Подкасти", "🎧")
        };

        CategoryStore.Save(initial, filePath);

        Assert.True(File.Exists(filePath));
        Assert.False(File.Exists(filePath + ".tmp"));

        var loaded = CategoryStore.Load(filePath);
        Assert.Equal(2, loaded.Count);
        Assert.Equal("Аніме", loaded[0].Name);
        Assert.Equal("🎌", loaded[0].Icon);
        Assert.Equal("Подкасти", loaded[1].Name);
        Assert.Equal("🎧", loaded[1].Icon);

        var updated = new[] { new CustomCategory("Документалки", "🎥") };
        CategoryStore.Save(updated, filePath);

        var reloaded = CategoryStore.Load(filePath);
        var single = Assert.Single(reloaded);
        Assert.Equal("Документалки", single.Name);
        Assert.Equal("🎥", single.Icon);
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_ShouldReturnEmptyList()
    {
        var filePath = Path.Combine(_tempDirectory, "missing.json");
        var logger = new TestLogger();

        var loaded = CategoryStore.Load(filePath, logger);

        Assert.Empty(loaded);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void Load_WhenJsonIsCorrupted_ShouldNotThrow_ReturnEmptyList_AndLogWarning()
    {
        var filePath = Path.Combine(_tempDirectory, "corrupted.json");
        File.WriteAllText(filePath, "{ invalid json [");
        var logger = new TestLogger();

        var loaded = CategoryStore.Load(filePath, logger);

        Assert.Empty(loaded);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public void Load_ShouldFilterInvalidAndEmptyEntries()
    {
        var filePath = Path.Combine(_tempDirectory, "mixed.json");
        File.WriteAllText(filePath, """
            [
              null,
              { "Name": "", "Icon": "🎬" },
              { "Name": "   ", "Icon": "📚" },
              { "Name": "Комікси", "Icon": "" },
              { "Name": "Музика", "Icon": "   " },
              { "Name": "Аніме", "Icon": "🎌" },
              { "Name": "Настільні ігри", "Icon": "🎲" }
            ]
            """);
        var logger = new TestLogger();

        var loaded = CategoryStore.Load(filePath, logger);

        Assert.Equal(2, loaded.Count);
        Assert.Equal(new CustomCategory("Аніме", "🎌"), loaded[0]);
        Assert.Equal(new CustomCategory("Настільні ігри", "🎲"), loaded[1]);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public void Load_WhenFileExceedsSizeLimit_ShouldReturnEmptyList_AndLogWarning()
    {
        var filePath = Path.Combine(_tempDirectory, "oversized.json");
        var oversizedContent = new string(' ', (int)CategoryStore.MaxFileSizeBytes + 1);
        File.WriteAllText(filePath, oversizedContent);
        var logger = new TestLogger();

        var loaded = CategoryStore.Load(filePath, logger);

        Assert.Empty(loaded);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    private sealed class TestLogger : ILogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }
}
