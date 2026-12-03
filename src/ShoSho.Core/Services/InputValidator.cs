namespace ShoSho.Core.Services;

public static class InputValidator
{
    public const int MaxTitleLength = 255;
    public const int MaxTextLength = 2000;
    public const int MaxPosterUrlLength = 1000;
    public const int MaxTagLength = 50;
    public const int MaxTagCount = 20;
    public const int MaxCategoryNameLength = 50;
    public const int MaxCategoryIconLength = 10;
    public const int MinRating = 1;
    public const int MaxRating = 5;

    private static readonly char[] TagSeparators = { ',', '#' };

    public static string? ValidateTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return "Поле «Назва» є обов'язковим.";

        if (title.Trim().Length > MaxTitleLength)
            return $"Назва має містити до {MaxTitleLength} символів.";

        return null;
    }

    public static string? ValidateDescription(string? description)
    {
        if (description is { Length: > MaxTextLength })
            return $"Опис / нотатка має містити до {MaxTextLength} символів.";

        return null;
    }

    public static string? ValidateReviewText(string? reviewText)
    {
        if (reviewText is { Length: > MaxTextLength })
            return $"Відгук має містити до {MaxTextLength} символів.";

        return null;
    }

    public static string? ValidateRating(int? rating)
    {
        if (rating is < MinRating or > MaxRating)
            return $"Оцінка має бути від {MinRating} до {MaxRating}.";

        return null;
    }

    public static string? ValidateRatingInput(string? ratingText)
    {
        if (string.IsNullOrWhiteSpace(ratingText))
            return null;

        if (!int.TryParse(ratingText.Trim(), out var parsed))
            return $"Оцінка має бути цілим числом від {MinRating} до {MaxRating}.";

        return ValidateRating(parsed);
    }

    public static string? ValidateTags(string? tagsText)
    {
        if (string.IsNullOrWhiteSpace(tagsText))
            return null;

        var tags = tagsText
            .Split(TagSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToList();

        if (tags.Count > MaxTagCount)
            return $"Можна додати не більше {MaxTagCount} тегів до однієї картки.";

        if (tags.Any(t => t.Length > MaxTagLength))
            return $"Тег має містити до {MaxTagLength} символів.";

        return null;
    }

    public static string? ValidatePosterUrl(string? posterUrl)
    {
        if (string.IsNullOrWhiteSpace(posterUrl))
            return null;

        var trimmed = posterUrl.Trim();

        if (trimmed.Length > MaxPosterUrlLength)
            return $"Адреса обкладинки має містити до {MaxPosterUrlLength} символів.";

        if (trimmed.Any(char.IsControl))
            return "Адреса обкладинки не може містити керуючі символи.";

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return "Адреса обкладинки має бути коректним URL зі схемою http або https.";
        }

        return null;
    }

    public static string? ValidateCategoryName(string? name, IEnumerable<string>? existingNames = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Введіть назву категорії.";

        if (name.Any(char.IsControl))
            return "Назва категорії не може містити керуючі символи.";

        var trimmed = name.Trim();

        if (trimmed.Length > MaxCategoryNameLength)
            return $"Назва категорії має містити до {MaxCategoryNameLength} символів.";

        if (existingNames != null &&
            existingNames.Any(existing => string.Equals(existing?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return "Категорія з такою назвою вже існує.";
        }

        return null;
    }

    public static string? ValidateCategoryIcon(string? icon)
    {
        if (string.IsNullOrEmpty(icon))
            return null;

        if (icon.Any(char.IsControl))
            return "Іконка категорії не може містити керуючі символи.";

        if (icon.Trim().Length > MaxCategoryIconLength)
            return $"Іконка категорії має містити до {MaxCategoryIconLength} символів.";

        return null;
    }

    public static string? ValidateMediaItem(
        string? title,
        string? description,
        string? reviewText,
        int? rating,
        string? tagsText,
        string? posterUrl)
    {
        return ValidateTitle(title)
            ?? ValidatePosterUrl(posterUrl)
            ?? ValidateTags(tagsText)
            ?? ValidateDescription(description)
            ?? ValidateRating(rating)
            ?? ValidateReviewText(reviewText);
    }
}

