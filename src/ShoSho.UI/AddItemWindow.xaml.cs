using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShoSho.Core.Models;
using ShoSho.Core.Services;

namespace ShoSho.UI;

public partial class AddItemWindow : Window
{
    public string ItemTitle => TitleInput.Text.Trim();
    public string MediaType => (string)TypeInput.SelectedItem;
    public string Status => (string)StatusInput.SelectedItem;
    public string? PosterUrl => string.IsNullOrWhiteSpace(PosterInput.Text) ? null : PosterInput.Text.Trim();
    public string Tags => TagsInput.Text;
    public string Note => NoteInput.Text.Trim();
    public int? Rating => int.TryParse(RatingInput.Text, out var rating) ? rating : null;
    public string Review => ReviewInput.Text.Trim();

    public AddItemWindow(string title = "", string tags = "",
        IEnumerable<string>? types = null, string? selectedType = null)
    {
        InitializeComponent();
        TitleInput.Text = title;
        TagsInput.Text = tags;

        var typeList = (types ?? new[] { "Книга", "Фільм", "Серіал", "Гра", "Інше" }).ToList();
        TypeInput.ItemsSource = typeList;
        TypeInput.SelectedItem = selectedType != null && typeList.Contains(selectedType)
            ? selectedType
            : typeList[0];

        StatusInput.ItemsSource = Enum.GetValues<MediaStatus>().Select(s => s.ToDisplayName());
        StatusInput.SelectedIndex = 0;

        ValidateTitle();
    }

    private void StatusChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReviewPanel != null)
            ReviewPanel.Visibility = Status == MediaStatusExtensions.Completed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TitleInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        ValidateTitle();
    }

    private bool ValidateTitle()
    {
        var titleError = InputValidator.ValidateTitle(TitleInput.Text);

        if (titleError != null)
        {
            if (TitleErrorText != null)
            {
                TitleErrorText.Text = titleError;
                TitleErrorText.Visibility = Visibility.Visible;
            }
            TitleInput.BorderBrush = Brushes.IndianRed;
            if (SaveButton != null) SaveButton.IsEnabled = false;
            return false;
        }
        else
        {
            if (TitleErrorText != null) TitleErrorText.Visibility = Visibility.Collapsed;
            TitleInput.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xD6, 0xC8));
            if (SaveButton != null) SaveButton.IsEnabled = true;
            return true;
        }
    }

    private void SaveClicked(object sender, RoutedEventArgs e)
    {
        var titleError = InputValidator.ValidateTitle(TitleInput.Text);
        if (titleError != null)
        {
            ValidateTitle();
            ErrorText.Text = titleError;
            return;
        }

        var posterError = InputValidator.ValidatePosterUrl(PosterUrl);
        if (posterError != null)
        {
            ErrorText.Text = posterError;
            return;
        }

        var tagsError = InputValidator.ValidateTags(Tags);
        if (tagsError != null)
        {
            ErrorText.Text = tagsError;
            return;
        }

        var noteError = InputValidator.ValidateDescription(Note);
        if (noteError != null)
        {
            ErrorText.Text = noteError;
            return;
        }

        if (Status == MediaStatusExtensions.Completed)
        {
            var ratingError = InputValidator.ValidateRatingInput(RatingInput.Text);
            if (ratingError != null)
            {
                ErrorText.Text = ratingError;
                return;
            }

            var reviewError = InputValidator.ValidateReviewText(Review);
            if (reviewError != null)
            {
                ErrorText.Text = reviewError;
                return;
            }
        }

        ErrorText.Text = string.Empty;
        DialogResult = true;
    }
}
