using System.IO.Compression;
using System.Security.Cryptography;
using Egorik.Infrastructure.Persistence;

namespace Egorik.Infrastructure.Speech;

public sealed class TinyAsrVoiceModelService(ApplicationDataPaths paths, HttpClient httpClient) : ILocalVoiceModel
{
    internal const string Asr = "en-ru-uk.tzf";
    internal const string Vad = "silero_vad.onnx";
    private const string BaseUrl = "https://huggingface.co/TelegramMessenger/TinyASR/resolve/0b8ad96c026b90e3d47e20fa2b3d7b0c87a68239/models/";

    public string DisplayName => "TinyASR";
    public int DownloadMegabytes => 35;
    public string ModelDirectory => Path.Combine(paths.RootDirectory, "models", "tinyasr-ru-v10");
    public bool IsInstalled => File.Exists(Path.Combine(ModelDirectory, Asr)) &&
                               File.Exists(Path.Combine(ModelDirectory, Vad));

    ILocalDecoder ILocalVoiceModel.Open() => new TinyAsrDecoder(ModelDirectory);

    public async ValueTask DownloadAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsInstalled)
        {
            progress?.Report(1);
            return;
        }

        TinyAsrDecoder.CheckRuntime();
        var staging = ModelDirectory + "." + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            await DownloadFileAsync(staging, Asr, 33400935, "5215D4E6C90B9C119F1267862D83833BA5B6EA9C28C5DF4EBEFE4265E26F2F53",
                progress, cancellationToken).ConfigureAwait(false);
            await DownloadFileAsync(staging, Vad, 1936861, "4F4FD094F7D05A852D037C5C190C91FD2C0B87047F4F788DA63AD7322E7FBC13",
                progress, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, ModelDirectory);
            progress?.Report(1);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, true);
            }
        }
    }

    private async Task DownloadFileAsync(string staging, string name, int size, string sha256,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(BaseUrl + name + ".gz",
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        var path = Path.Combine(staging, name);
        await using var archive = new FileStream(path + ".gz", FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (archive.Position + read > size)
            {
                throw new InvalidDataException($"Превышен размер файла {name}.");
            }

            await archive.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            progress?.Report((name == Asr ? 0 : 0.93) + archive.Position / (double)size * (name == Asr ? 0.93 : 0.06));
        }

        archive.Position = 0;
        if (archive.Length != size || Convert.ToHexString(await SHA256.HashDataAsync(archive, cancellationToken)) != sha256)
        {
            throw new InvalidDataException($"Не прошла проверка файла {name}.");
        }

        archive.Position = 0;
        await using var gzip = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true);
        await using var output = File.Create(path);
        await gzip.CopyToAsync(output, cancellationToken);
    }
}
