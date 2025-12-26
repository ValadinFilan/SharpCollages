using System;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public class LoadResult
    {
        public byte[] Bytes { get; }
        public int WorkerIndex { get; }
        public int LoadTime { get; }
    
        public LoadResult(byte[] bytes, int workerIndex, int loadTime)
        {
            Bytes = bytes;
            WorkerIndex = workerIndex;
            LoadTime = loadTime;
        }
    }

class CatLoader
{
    private static string baseUrl = "http://algisothal.ru:8889/cat";
    private static string Sha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash);
    }

    private static void VisualizeLoadTime(System.Collections.Concurrent.ConcurrentDictionary<string, LoadResult> images)
    {
        var workerResults = images.Values
            .GroupBy(x => x.WorkerIndex)
            .OrderBy(g => g.Key);

        foreach (var group in workerResults)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"Worker {group.Key}: ");

            // Sort loads by their start time offset (from LoadTimeSeconds)
            var ordered = group
                .OrderBy(x => x.LoadTime)
                .ToList();

            foreach (var item in ordered)
            {
                // Visual width for the "bar": proportional to load time, at least 1 dash wide
                int dashes = Math.Max(1, item.LoadTime);
                sb.Append('<');
                sb.Append(new string('-', dashes));
                sb.Append($"{item.LoadTime}s");
                sb.Append(new string('-', dashes));
                sb.Append('>');
            }

            System.Console.WriteLine(sb.ToString());
        }
    }

    private static async Task DownloadCatWorkerAsync(HttpClient httpClient, System.Collections.Concurrent.ConcurrentDictionary<string, LoadResult> images, int count, int index)
    {
        //System.Console.WriteLine($"Starting worker {index}...");

        DateTime startTime = DateTime.Now;
        
        HttpResponseMessage resp;
        byte[] bytes;
        do{

            resp = await httpClient.GetAsync(baseUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            bytes = await resp.Content.ReadAsByteArrayAsync();

            bool isValidImage = images.Count < count && !images.ContainsKey(Sha256Hex(bytes));

            //System.Console.WriteLine($"Worker {index} downloaded cat in {endTime - startTime} seconds...");
            
            if(isValidImage)
            {
                TimeSpan elapsedTime = DateTime.Now - startTime;
                images.TryAdd(Sha256Hex(bytes), new LoadResult(bytes, index, (int)elapsedTime.TotalSeconds));

                //System.Console.WriteLine($"Worker {index} added cat {images.Count} in {elapsedTime.TotalSeconds:F1} seconds...");
                startTime = DateTime.Now;
            }


        }while(images.Count < count);

    }

    public static async Task<byte[][]> LoadCatsAsync(int count, int numWorkers)
    {
        //Collection of cats: <hash, <<index, worker>, bytes>>
        var images = new System.Collections.Concurrent.ConcurrentDictionary<string, LoadResult>(StringComparer.Ordinal);
        var httpClient = new HttpClient();
        var workers = new List<Task>();

        //Засекаем время начала загрузки
        DateTime startTime = DateTime.Now;

        //Запускаем воркеры
        for (int i = 0; i < numWorkers; i++) 
        {
            int idx = i;
            workers.Add(Task.Run(async () => await DownloadCatWorkerAsync(httpClient, images, count, idx)));
        }

        await Task.WhenAny(workers);

        //Засекаем время окончания загрузки
        DateTime endTime = DateTime.Now;

        VisualizeLoadTime(images);

        System.Console.WriteLine($"Loaded {images.Count} cats in {endTime - startTime} seconds...");
        return images.Values.Take(count).Select(x => x.Bytes).ToArray();
    }
}