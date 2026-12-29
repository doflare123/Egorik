using Avalonia;
using Egorik.Core.Commands.Voice;
using Egorik.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Egorik.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--export-voice-catalog", ..])
        {
            if (args.Length != 2) return 1;
            return RunExport(args[1]);
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static int RunExport(string path)
    {
        try
        {
            ExportAsync(path, CancellationToken.None).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidDataException or System.Text.Json.JsonException or ArgumentException)
        {
            Console.Error.WriteLine("Не удалось экспортировать голосовой каталог. Проверьте данные и путь нового файла.");
            return 1;
        }
    }

    private static async Task ExportAsync(string path, CancellationToken cancellationToken)
    {
        using var services = Bootstrapper.BuildServices();
        await services.GetRequiredService<IAssistantSettingsService>().LoadAsync(cancellationToken);
        var catalog = services.GetRequiredService<IVoiceCatalogService>();
        using var buffer = new MemoryStream();
        await catalog.ExportAsync(buffer, cancellationToken);
        buffer.Position = 0;
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        await buffer.CopyToAsync(output, cancellationToken);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
