using System;
using System.Linq;
using ShoSho.Core.Services;
using Xunit;

namespace ShoSho.Tests;

public class InputValidatorTests
{
    // ---------- Title ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void ValidateTitle_WhenEmptyOrWhitespace_ReturnsError(string? title)
    {
        var error = InputValidator.ValidateTitle(title);

        Assert.NotNull(error);
    }

    [Fact]
    public void ValidateTitle_WhenExactly255CharactersAfterTrim_ReturnsNull()
    {
        var title = "  " + new string('а', 255) + "  ";

        var error = InputValidator.ValidateTitle(title);

        Assert.Null(error);
    }

    [Fact]
    public void ValidateTitle_When256Characters_ReturnsError()
    {
        var title = new string('а', 256);

        var error = InputValidator.ValidateTitle(title);

        Assert.NotNull(error);
    }

    // ---------- Description & ReviewText ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Коротка нотатка")]
    public void ValidateDescription_WhenWithinLimit_ReturnsNull(string? description)
    {
        Assert.Null(InputValidator.ValidateDescription(description));
    }

    [Fact]
    public void ValidateDescription_WhenExactly2000Characters_ReturnsNull()
    {
        var description = new string('б', 2000);

        Assert.Null(InputValidator.ValidateDescription(description));
    }

    [Fact]
    public void ValidateDescription_When2001Characters_ReturnsError()
    {
        var description = new string('б', 2001);

        Assert.NotNull(InputValidator.ValidateDescription(description));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Чудовий фільм")]
    public void ValidateReviewText_WhenWithinLimit_ReturnsNull(string? reviewText)
    {
        Assert.Null(InputValidator.ValidateReviewText(reviewText));
    }

    [Fact]
    public void ValidateReviewText_WhenExactly2000Characters_ReturnsNull()
    {
        var reviewText = new string('в', 2000);

        Assert.Null(InputValidator.ValidateReviewText(reviewText));
    }

    [Fact]
    public void ValidateReviewText_When2001Characters_ReturnsError()
    {
        var reviewText = new string('в', 2001);

        Assert.NotNull(InputValidator.ValidateReviewText(reviewText));
    }

    // ---------- Rating ----------

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ValidateRating_WhenNullOrBetween1And5_ReturnsNull(int? rating)
    {
        Assert.Null(InputValidator.ValidateRating(rating));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(100)]
    public void ValidateRating_WhenOutOfRange_ReturnsError(int rating)
    {
        Assert.NotNull(InputValidator.ValidateRating(rating));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1")]
    [InlineData(" 5 ")]
    public void ValidateRatingInput_WhenValid_ReturnsNull(string? ratingText)
    {
        Assert.Null(InputValidator.ValidateRatingInput(ratingText));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("6")]
    [InlineData("-2")]
    [InlineData("abc")]
    [InlineData("3.5")]
    public void ValidateRatingInput_WhenInvalid_ReturnsError(string ratingText)
    {
        Assert.NotNull(InputValidator.ValidateRatingInput(ratingText));
    }

    // ---------- Tags ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("затишок, #вечір, драма")]
    public void ValidateTags_WhenValid_ReturnsNull(string? tags)
    {
        Assert.Null(InputValidator.ValidateTags(tags));
    }

    [Fact]
    public void ValidateTags_WhenTagIsExactly50Characters_ReturnsNull()
    {
        var tag = new string('т', 50);

        Assert.Null(InputValidator.ValidateTags($"  {tag} , #інший "));
    }

    [Fact]
    public void ValidateTags_WhenTagExceeds50Characters_ReturnsError()
    {
        var longTag = new string('т', 51);

        Assert.NotNull(InputValidator.ValidateTags($"нормальний, {longTag}"));
    }

    [Fact]
    public void ValidateTags_WhenExactly20Tags_ReturnsNull()
    {
        var tags = string.Join(", ", Enumerable.Range(1, 20).Select(i => $"тег{i}"));

        Assert.Null(InputValidator.ValidateTags(tags));
    }

    [Fact]
    public void ValidateTags_WhenMoreThan20Tags_ReturnsError()
    {
        var tags = string.Join(", ", Enumerable.Range(1, 21).Select(i => $"тег{i}"));

        Assert.NotNull(InputValidator.ValidateTags(tags));
    }

    // ---------- PosterUrl ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://example.com/poster.jpg")]
    [InlineData("http://example.com/images/cover.png?size=large")]
    [InlineData("  HTTPS://cdn.example.org/p/123.webp  ")]
    public void ValidatePosterUrl_WhenEmptyOrValidHttpHttps_ReturnsNull(string? url)
    {
        Assert.Null(InputValidator.ValidatePosterUrl(url));
    }

    [Fact]
    public void ValidatePosterUrl_WhenExactly1000Characters_ReturnsNull()
    {
        const string prefix = "https://example.com/";
        var url = prefix + new string('a', 1000 - prefix.Length);

        Assert.Equal(1000, url.Length);
        Assert.Null(InputValidator.ValidatePosterUrl(url));
    }

    [Fact]
    public void ValidatePosterUrl_When1001Characters_ReturnsError()
    {
        const string prefix = "https://example.com/";
        var url = prefix + new string('a', 1001 - prefix.Length);

        Assert.Equal(1001, url.Length);
        Assert.NotNull(InputValidator.ValidatePosterUrl(url));
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/poster.jpg")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("pack://application:,,,/ShoSho.UI;component/Assets/placeholder.jpg")]
    [InlineData("/relative/path/poster.jpg")]
    [InlineData("poster.jpg")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("https:///missing-host")]
    [InlineData("not a url at all")]
    [InlineData("https://example.com/poster\n.jpg")]
    [InlineData("http://localhost/poster.jpg")]
    [InlineData("http://127.0.0.1/poster.jpg")]
    [InlineData("http://192.168.1.1/poster.jpg")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[::1]/poster.jpg")]
    public void ValidatePosterUrl_WhenDisallowedSchemeOrInvalid_ReturnsError(string url)
    {
        Assert.NotNull(InputValidator.ValidatePosterUrl(url));
    }

    // ---------- CategoryName ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateCategoryName_WhenEmptyOrWhitespace_ReturnsError(string? name)
    {
        Assert.NotNull(InputValidator.ValidateCategoryName(name));
    }

    [Fact]
    public void ValidateCategoryName_WhenExactly50Characters_ReturnsNull()
    {
        var name = new string('к', 50);

        Assert.Null(InputValidator.ValidateCategoryName(name));
    }

    [Fact]
    public void ValidateCategoryName_When51Characters_ReturnsError()
    {
        var name = new string('к', 51);

        Assert.NotNull(InputValidator.ValidateCategoryName(name));
    }

    [Theory]
    [InlineData("Ані\0ме")]
    [InlineData("Аніме\n")]
    [InlineData("Аніме\r")]
    [InlineData("\tАніме")]
    [InlineData("Категорія\u0007")]
    [InlineData("Категорія\u001F")]
    public void ValidateCategoryName_WhenContainsControlCharacters_ReturnsError(string name)
    {
        Assert.NotNull(InputValidator.ValidateCategoryName(name));
    }

    [Fact]
    public void ValidateCategoryName_WhenDuplicateIgnoringCase_ReturnsError()
    {
        var existing = new[] { "Фільми", "Книги", "Аніме" };

        Assert.NotNull(InputValidator.ValidateCategoryName("фільми", existing));
        Assert.NotNull(InputValidator.ValidateCategoryName("АНІМЕ", existing));
        Assert.NotNull(InputValidator.ValidateCategoryName("  книги  ", existing));
    }

    [Fact]
    public void ValidateCategoryName_WhenUniqueAndValid_ReturnsNull()
    {
        var existing = new[] { "Фільми", "Книги" };

        Assert.Null(InputValidator.ValidateCategoryName("Подкасти", existing));
    }

    // ---------- CategoryIcon ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("🏷")]
    [InlineData("🎬")]
    [InlineData("1234567890")]
    public void ValidateCategoryIcon_WhenWithin10Characters_ReturnsNull(string? icon)
    {
        Assert.Null(InputValidator.ValidateCategoryIcon(icon));
    }

    [Fact]
    public void ValidateCategoryIcon_WhenExceeds10Characters_ReturnsError()
    {
        var icon = new string('★', 11);

        Assert.NotNull(InputValidator.ValidateCategoryIcon(icon));
    }

    [Fact]
    public void ValidateCategoryIcon_WhenContainsControlCharacter_ReturnsError()
    {
        Assert.NotNull(InputValidator.ValidateCategoryIcon("🏷\n"));
    }

    // ---------- ValidateMediaItem ----------

    [Fact]
    public void ValidateMediaItem_WhenAllFieldsValid_ReturnsNull()
    {
        var error = InputValidator.ValidateMediaItem(
            title: "Дюна",
            description: "Наукова фантастика",
            reviewText: "Вражаюча екранізація",
            rating: 5,
            tagsText: "фантастика, #атмосфера",
            posterUrl: "https://example.com/dune.jpg");

        Assert.Null(error);
    }

    [Fact]
    public void ValidateMediaItem_WhenPosterUrlUnsafe_ReturnsError()
    {
        var error = InputValidator.ValidateMediaItem(
            title: "Дюна",
            description: "Нотатка",
            reviewText: "Відгук",
            rating: 5,
            tagsText: "фантастика",
            posterUrl: "file:///C:/Windows/win.ini");

        Assert.NotNull(error);
    }
}

