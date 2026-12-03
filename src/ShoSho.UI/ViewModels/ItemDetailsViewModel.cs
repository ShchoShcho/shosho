using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ShoSho.Core.Models;
using ShoSho.Core.Services;

namespace ShoSho.UI.ViewModels;

public partial class ItemDetailsViewModel : ObservableObject
{
    private readonly Func<ItemDetailsViewModel, Task> _save;
    private readonly Func<ItemDetailsViewModel, Task>? _delete;
    private readonly ILogger<ItemDetailsViewModel> _logger;
    private readonly int? _originalRating;
    private readonly string _originalReviewText;
    public bool CanEditReview => ReviewRules.CanEdit(Status);
    
    public Guid Id { get; }
    public string? CoverSource { get; }
    public string[] MediaTypes { get; }
    public string[] Statuses { get; }
    public int?[] Ratings { get; } = { null, 1, 2, 3, 4, 5 };

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _mediaType = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditReview))]
    private string _status = string.Empty;

    [ObservableProperty]
    private string _posterUrl = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _tags = string.Empty;

    [ObservableProperty]
    private int? _rating;

    [ObservableProperty]
    private string _reviewText = string.Empty;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    public event Action? Saved;
    public event Action? Deleted;

    public ItemDetailsViewModel(
        MediaItem item,
        string? coverSource,
        Func<ItemDetailsViewModel, Task> save,
        Func<ItemDetailsViewModel, Task>? delete = null,
        ILogger<ItemDetailsViewModel>? logger = null)
    {
        Id = item.Id;
        CoverSource = coverSource;
        _title = item.Title;
        _mediaType = item.Type;
        _status = item.Status;
        _posterUrl = item.PosterUrl ?? string.Empty;
        _description = item.Description;
        _tags = string.Join(", ", item.Tags.Select(t => t.Name));
        _rating = item.Review?.Rating ?? item.Rating;
        _reviewText = item.Review?.Text ?? string.Empty;
        _originalRating = _rating;
        _originalReviewText = _reviewText;
        MediaTypes = new[] { "Книга", "Фільм", "Серіал", "Гра", "Інше", item.Type }.Distinct().ToArray();
        Statuses = Enum.GetValues<MediaStatus>().Select(s => s.ToDisplayName()).Append(item.Status).Distinct().ToArray();
        _save = save;
        _delete = delete;
        _logger = logger ?? NullLogger<ItemDetailsViewModel>.Instance;
    }

    [RelayCommand]
    private void Edit() => IsEditing = true;

    [RelayCommand]
    public async Task DeleteAsync()
    {
        if (_delete == null || IsSaving) return;

        var result = MessageBox.Show(
            $"Ви дійсно бажаєте видалити запис «{Title}»?",
            "Підтвердження видалення",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes)
            return;

        try
        {
            IsSaving = true;
            ErrorMessage = string.Empty;

            await _delete(this);

            _logger.LogInformation("Media item deleted: {ItemId}", Id);
            Deleted?.Invoke();
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException)
        {
            _logger.LogError(ex, "Database error while deleting media item {ItemId}", Id);
            ErrorMessage = "Не вдалося видалити запис із бази даних. Деталі записано в журнал.";
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "I/O error while deleting media item {ItemId}", Id);
            ErrorMessage = "Не вдалося видалити запис через помилку читання або запису. Деталі записано в журнал.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while deleting media item {ItemId}", Id);
            ErrorMessage = "Не вдалося видалити запис. Деталі записано в журнал.";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        if (IsSaving) return;

        var validationError = InputValidator.ValidateMediaItem(
            Title,
            Description,
            ReviewText,
            Rating,
            Tags,
            PosterUrl);

        if (validationError != null)
        {
            _logger.LogWarning("Validation failed while saving media item {ItemId}: {ValidationError}", Id, validationError);
            ErrorMessage = validationError;
            return;
        }

        try
        {
            ReviewRules.ValidateChange(Status, Rating, ReviewText, _originalRating, _originalReviewText);
            IsSaving = true;
            ErrorMessage = string.Empty;
            await _save(this);
            _logger.LogInformation("Media item updated: {ItemId}", Id);
            Saved?.Invoke();
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Review rule validation failed for media item {ItemId}", Id);
            ErrorMessage = ex.Message;
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException)
        {
            _logger.LogError(ex, "Database error while saving media item {ItemId}", Id);
            ErrorMessage = "Не вдалося зберегти зміни в базу даних. Деталі записано в журнал.";
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "I/O error while saving media item {ItemId}", Id);
            ErrorMessage = "Не вдалося зберегти зміни через помилку читання або запису. Деталі записано в журнал.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while saving media item {ItemId}", Id);
            ErrorMessage = "Не вдалося зберегти зміни. Деталі записано в журнал.";
        }
        finally
        {
            IsSaving = false;
        }
    }
}
