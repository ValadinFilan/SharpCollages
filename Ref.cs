// dotnet add package SixLabors.ImageSharp
// dotnet add package Microsoft.Extensions.Http
// dotnet add package Microsoft.Extensions.Logging.Console


/*
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var baseUrl = args.Length > 0 ? args[0] : "http://algisothal.ru:8889/";
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
        {
            Console.Error.WriteLine($"Invalid baseUri: {baseUrl}");
            return 2;
        }

        var services = new ServiceCollection();

        services.AddLogging(b =>
        {
            b.ClearProviders();
            b.AddSimpleConsole(o =>
            {
                o.SingleLine = true;
                o.TimestampFormat = "HH:mm:ss ";
            });
            b.SetMinimumLevel(LogLevel.Information);
        });

        services.AddHttpClient("cats", client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CatCollage/.NET8");
        });

        services.AddSingleton<CatCollageService>();

        var sp = services.BuildServiceProvider();
        var svc = sp.GetRequiredService<CatCollageService>();

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));

        try
        {
            var path = await svc.BuildAndUploadCollageAsync(baseUri, cts.Token);
            Console.WriteLine($"Done: {path}");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Canceled/timeout.");
            return 1;
        }
    }
}

public sealed class CatCollageService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<CatCollageService> _logger;

    private const int TargetUniqueImages = 12;

    // Фиксируем ширину, а высоту подбираем/вычисляем (без crop/pad нельзя гарантировать 1920x1080)
    private const int CanvasWidth = 1920;
    private const int DesiredCanvasHeight = 1080;

    // “Justified” раскладка в 3 ряда (12 штук распределяются по рядам динамически)
    private const int MaxParallelism = 6;
    private static readonly TimeSpan PerRequestTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan OverallAcquireTimeout = TimeSpan.FromMinutes(3);

    private const int DownloadMaxRetries = 4;
    private const int UploadMaxRetries = 4;

    public CatCollageService(IHttpClientFactory httpClientFactory, ILogger<CatCollageService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<string> BuildAndUploadCollageAsync(Uri baseUri, CancellationToken ct)
    {
        using var overallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        overallCts.CancelAfter(OverallAcquireTimeout);

        var client = _httpClientFactory.CreateClient("cats");
        var catEndpoint = new Uri(baseUri, "cat");

        var unique = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
        var accepted = new ConcurrentQueue<(string Hash, byte[] Bytes)>();

        using var gate = new SemaphoreSlim(MaxParallelism, MaxParallelism);
        using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(overallCts.Token);

        var workerCount = MaxParallelism * 2;
        var workers = Enumerable.Range(0, workerCount)
            .Select(i => DownloadWorkerAsync(i, client, catEndpoint, gate, unique, accepted, stopCts))
            .ToArray();

        await Task.WhenAll(workers);

        var finalImages = accepted.Take(TargetUniqueImages).Select(x => x.Bytes).ToArray();
        if (finalImages.Length != TargetUniqueImages)
            throw new InvalidOperationException($"Collected {finalImages.Length} unique images, expected {TargetUniqueImages}.");

        _logger.LogInformation("Building masonry collage width={W}, desiredHeight≈{H}, rows={R}", CanvasWidth, DesiredCanvasHeight, 3);

        var collageBytes = BuildJustifiedMasonryCollageJpeg(
            finalImages,
            canvasWidth: CanvasWidth,
            desiredCanvasHeight: DesiredCanvasHeight);

        var fileName = $"collage_{DateTime.Now:yyyyMMdd_HHmmss}.jpg";
        var localPath = Path.Combine(AppContext.BaseDirectory, fileName);

        await File.WriteAllBytesAsync(localPath, collageBytes, overallCts.Token);
        _logger.LogInformation("Saved: {Path} ({Bytes} bytes)", localPath, collageBytes.Length);

        await UploadCollageAsync(client, catEndpoint, collageBytes, fileName, overallCts.Token);
        _logger.LogInformation("Uploaded to {Uri}", catEndpoint);

        return localPath;
    }

    private async Task DownloadWorkerAsync(
        int workerId,
        HttpClient client,
        Uri catEndpoint,
        SemaphoreSlim gate,
        ConcurrentDictionary<string, byte[]> unique,
        ConcurrentQueue<(string Hash, byte[] Bytes)> accepted,
        CancellationTokenSource stopCts)
    {
        var ct = stopCts.Token;

        while (!ct.IsCancellationRequested)
        {
            if (unique.Count >= TargetUniqueImages)
            {
                stopCts.Cancel();
                break;
            }

            try
            {
                await gate.WaitAsync(ct);
                byte[] bytes;
                try
                {
                    bytes = await ExecuteWithRetriesAsync(
                        operationName: $"GET /cat (worker {workerId})",
                        maxRetries: DownloadMaxRetries,
                        ct: ct,
                        action: async attemptCt =>
                        {
                            using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(attemptCt);
                            reqCts.CancelAfter(PerRequestTimeout);

                            using var resp = await client.GetAsync(catEndpoint, HttpCompletionOption.ResponseHeadersRead, reqCts.Token);
                            resp.EnsureSuccessStatusCode();
                            return await resp.Content.ReadAsByteArrayAsync(reqCts.Token);
                        });
                }
                finally
                {
                    gate.Release();
                }

                var hash = Sha256Hex(bytes);
                if (unique.TryAdd(hash, bytes))
                {
                    accepted.Enqueue((hash, bytes));
                    _logger.LogInformation("Accepted {Count}/{Target} (worker {Worker})",
                        unique.Count, TargetUniqueImages, workerId);

                    if (unique.Count >= TargetUniqueImages)
                        stopCts.Cancel();
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Worker {Worker} download failed; continuing.", workerId);
                try { await Task.Delay(TimeSpan.FromMilliseconds(250), ct); } catch {  }
            }
        }
    }

    // Внутри каждого ряда все картинки имеют одинаковую высоту (в ряду), ширина пропорциональна Wi/Hi
    // Ряд подгоняется так, чтобы суммарно заполнить ширину canvasWidth без зазоров
    // Высота холста = сумма высот рядов. Подбираем разбиение на 3 ряда ближе к desiredCanvasHeight
    private static byte[] BuildJustifiedMasonryCollageJpeg(
        byte[][] images,
        int canvasWidth,
        int desiredCanvasHeight)
    {
        var ars = new double[images.Length];
        for (int i = 0; i < images.Length; i++)
        {
            var info = Image.Identify(images[i]);
            if (info is null)
                throw new InvalidOperationException("Failed to identify image.");

            ars[i] = info.Width / (double)info.Height;
        }

        // Перебираем все разбиения 12 картинок на 3 ряда, но в том же порядке, что и изначально,
        // выбираем то разбиение, где итоговая высота ближе всего к desiredCanvasHeight
        // на выходе получаем два места разреза исходного массива, чтобы образовалось 3 ряда

        int bestI = 0, bestJ = 0;
        double bestScore = double.MaxValue;
        double bestH1 = 0, bestH2 = 0, bestH3 = 0;

        for (int i = 1; i <= images.Length - 2; i++)
        for (int j = i + 1; j <= images.Length - 1; j++)
        {
            double s1 = ars.Take(i).Sum();
            double s2 = ars.Skip(i).Take(j - i).Sum();
            double s3 = ars.Skip(j).Sum();

            if (s1 <= 0 || s2 <= 0 || s3 <= 0) continue;

            double h1 = canvasWidth / s1;
            double h2 = canvasWidth / s2;
            double h3 = canvasWidth / s3;

            double totalH = h1 + h2 + h3;
            double score = Math.Abs(totalH - desiredCanvasHeight);

            if (score < bestScore)
            {
                bestScore = score;
                bestI = i;
                bestJ = j;
                bestH1 = h1;
                bestH2 = h2;
                bestH3 = h3;
            }
        }

        // Переводим высоты в int так, чтобы суммарно точно совпало, чтобы не было 1px дыры снизу
        int h1i = Math.Max(1, (int)Math.Round(bestH1));
        int h2i = Math.Max(1, (int)Math.Round(bestH2));
        int totalHi = Math.Max(1, (int)Math.Round(bestH1 + bestH2 + bestH3));
        int h3i = Math.Max(1, totalHi - h1i - h2i);

        using var canvas = new Image<Rgba32>(canvasWidth, totalHi);

        void DrawRow(int start, int count, int y, int rowH)
        {
            int x = 0;

            for (int k = 0; k < count; k++)
            {
                int idx = start + k;

                int w = (k == count - 1)
                    ? (canvasWidth - x)
                    : Math.Max(1, (int)Math.Round(ars[idx] * rowH));

                if (x + w > canvasWidth)
                    w = Math.Max(1, canvasWidth - x);

                using var img = Image.Load<Rgba32>(images[idx]);

                img.Mutate(ctx => ctx.Resize(w, rowH));

                canvas.Mutate(ctx => ctx.DrawImage(img, new Point(x, y), 1f));
                x += w;

                if (x >= canvasWidth) break;
            }
        }

        int y0 = 0;
        DrawRow(start: 0, count: bestI, y: y0, rowH: h1i);
        y0 += h1i;

        DrawRow(start: bestI, count: bestJ - bestI, y: y0, rowH: h2i);
        y0 += h2i;

        DrawRow(start: bestJ, count: images.Length - bestJ, y: y0, rowH: h3i);

        var encoder = new JpegEncoder { Quality = 85 };

        using var outStream = new MemoryStream();
        canvas.Save(outStream, encoder);

        return outStream.ToArray();
    }

    private async Task UploadCollageAsync(HttpClient client, Uri catEndpoint, byte[] jpegBytes, string fileName, CancellationToken ct)
    {
        await ExecuteWithRetriesAsync(
            operationName: "POST /cat",
            maxRetries: UploadMaxRetries,
            ct: ct,
            action: async attemptCt =>
            {
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(attemptCt);
                reqCts.CancelAfter(PerRequestTimeout);

                using var form = new MultipartFormDataContent();
                var file = new ByteArrayContent(jpegBytes);
                file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                form.Add(file, "file", fileName);

                using var resp = await client.PostAsync(catEndpoint, form, reqCts.Token);
                resp.EnsureSuccessStatusCode();
                return 0;
            });
    }

    private async Task<T> ExecuteWithRetriesAsync<T>(
        string operationName,
        int maxRetries,
        CancellationToken ct,
        Func<CancellationToken, Task<T>> action)
    {
        Exception? last = null;

        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                return await action(ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (attempt < maxRetries)
            {
                last = ex;

                var backoffMs = (int)(200 * Math.Pow(2, attempt)) + Random.Shared.Next(0, 150);
                _logger.LogWarning(ex, "{Op} failed (attempt {Attempt}/{Max}). Backoff {Delay}ms",
                    operationName, attempt + 1, maxRetries + 1, backoffMs);

                await Task.Delay(TimeSpan.FromMilliseconds(backoffMs), ct);
            }
        }

        throw new HttpRequestException($"{operationName} failed after {maxRetries + 1} attempts.", last);
    }

    private static string Sha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash);
    }
}
*/