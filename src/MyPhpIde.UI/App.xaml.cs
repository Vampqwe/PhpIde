using System;
using System.IO;
using System.Windows;
using MyPhpIde.Core.Services;
using Serilog;

namespace MyPhpIde.UI;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Directory.CreateDirectory(AppPaths.LogsDirectory);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                path: Path.Combine(AppPaths.LogsDirectory, "ide.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        Log.Information("=== Запуск V-engine:php-Ide ===");
        Log.Information("Корневая директория: {RootDir}", AppPaths.RootDirectory);

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Необработанная ошибка UI");
            MessageBox.Show($"Произошла ошибка интерфейса:\n{args.Exception.Message}\n\nПодробности записаны в logs\\ide.log",
                "V-engine:php-Ide", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "Критическая ошибка домена приложения");
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("=== Завершение работы V-engine:php-Ide ===");
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
