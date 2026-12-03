using System;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ShoSho.Core.Models;
using ShoSho.UI.ViewModels;

namespace ShoSho.UI;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ILogger<MainWindow> _logger;

    public MainWindow(MainViewModel viewModel, ILogger<MainWindow>? logger = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger ?? NullLogger<MainWindow>.Instance;
        DataContext = _viewModel;

        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.InitializeCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load main window data.");
            MessageBox.Show(
                "Не вдалося завантажити дані. Деталі записано в журнал роботи програми.",
                "ShoSho — Помилка",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void StatusComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox && comboBox.DataContext is MediaItem item)
        {
            if (_viewModel.UpdateItemStatusCommand.CanExecute(item))
            {
                _viewModel.UpdateItemStatusCommand.Execute(item);
            }
        }
    }
    private void CloseTagPopup_Click(object sender, RoutedEventArgs e) => TagToggle.IsChecked = false;
}