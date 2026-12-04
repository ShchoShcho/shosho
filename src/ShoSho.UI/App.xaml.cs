using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using ShoSho.Infrastructure.Data;
using ShoSho.UI.ViewModels;

namespace ShoSho.UI;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private const long LogFileSizeLimitBytes = 5 * 1024 * 1024;
    private const int RetainedLogFileCount = 14;

    private ServiceProvider? _serviceProvider;
    private bool _isLoggerConfigured;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            var configuration = BuildConfiguration();
            ConfigureLogging(configuration);

            Log.ForContext<App>().Information("ShoSho application starting up.");

            var connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? ShoShoDbContext.DefaultConnectionString;

            var services = new ServiceCollection();

            services.AddLogging(b => b.ClearProviders().AddSerilog(dispose: true));

            services.AddPooledDbContextFactory<ShoShoDbContext>(options =>
            {
                ShoShoDbContext.Configure(options, connectionString);
            });

            services.AddTransient<MainViewModel>();
            services.AddTransient<MainWindow>();

            _serviceProvider = services.BuildServiceProvider();

            var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            EnsureFallbackLogging();
            Log.ForContext<App>().Fatal(ex, "Fatal error during application startup.");
            ShowFriendlyErrorMessage("Не вдалося запустити застосунок. Деталі записано в журнал роботи програми.");
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

        if (_isLoggerConfigured)
        {
            Log.ForContext<App>().Information("ShoSho application shutting down.");
        }

        _serviceProvider?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    private static IConfiguration BuildConfiguration()
    {
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
            .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
            .AddUserSecrets<App>(optional: true)
            .AddEnvironmentVariables("SHOSHO_")
            .Build();
    }

    private void ConfigureLogging(IConfiguration? configuration)
    {
        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShoSho",
            "logs");
        Directory.CreateDirectory(logDirectory);

        var logFilePath = Path.Combine(logDirectory, "shosho-.log");

        var defaultLevel = TryParseLogEventLevel(
            configuration?["Logging:LogLevel:Default"],
            out var parsedDefault)
            ? parsedDefault
            : LogEventLevel.Information;

        var loggerConfiguration = new LoggerConfiguration()
            .MinimumLevel.Is(defaultLevel);

        if (configuration is not null)
        {
            foreach (var entry in configuration.GetSection("Logging:LogLevel").GetChildren())
            {
                if (!string.Equals(entry.Key, "Default", StringComparison.OrdinalIgnoreCase) &&
                    TryParseLogEventLevel(entry.Value, out var overrideLevel))
                {
                    loggerConfiguration.MinimumLevel.Override(entry.Key, overrideLevel);
                }
            }
        }

        Log.Logger = loggerConfiguration
            .WriteTo.Debug(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.File(
                path: logFilePath,
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: LogFileSizeLimitBytes,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: RetainedLogFileCount,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        _isLoggerConfigured = true;
    }

    private void EnsureFallbackLogging()
    {
        if (_isLoggerConfigured)
        {
            return;
        }

        try
        {
            ConfigureLogging(configuration: null);
        }
        catch
        {
            // Ignore secondary logging setup failures during fatal error handling.
        }
    }

    private static bool TryParseLogEventLevel(string? value, out LogEventLevel level)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            level = LogEventLevel.Information;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "trace":
            case "verbose":
                level = LogEventLevel.Verbose;
                return true;
            case "debug":
                level = LogEventLevel.Debug;
                return true;
            case "information":
                level = LogEventLevel.Information;
                return true;
            case "warning":
                level = LogEventLevel.Warning;
                return true;
            case "error":
                level = LogEventLevel.Error;
                return true;
            case "critical":
            case "fatal":
                level = LogEventLevel.Fatal;
                return true;
            default:
                return Enum.TryParse(value, ignoreCase: true, out level);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        EnsureFallbackLogging();
        Log.ForContext<App>().Error(e.Exception, "Unhandled UI dispatcher exception.");
        ShowFriendlyErrorMessage("Сталася непередбачена помилка. Деталі записано в журнал роботи програми.");
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        EnsureFallbackLogging();
        if (e.ExceptionObject is Exception ex)
        {
            Log.ForContext<App>().Fatal(ex, "Unhandled AppDomain exception (IsTerminating={IsTerminating}).", e.IsTerminating);
        }
        else
        {
            Log.ForContext<App>().Fatal(
                "Unhandled AppDomain non-exception error: {ExceptionObject} (IsTerminating={IsTerminating}).",
                e.ExceptionObject,
                e.IsTerminating);
        }

        Log.CloseAndFlush();
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        EnsureFallbackLogging();
        Log.ForContext<App>().Error(e.Exception, "Unobserved task exception.");
        e.SetObserved();
    }

    private static void ShowFriendlyErrorMessage(string message)
    {
        MessageBox.Show(
            message,
            "ShoSho — Помилка",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
