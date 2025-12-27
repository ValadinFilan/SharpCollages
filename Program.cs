// dotnet add package SixLabors.ImageSharp
// dotnet add package Microsoft.Extensions.Http
// dotnet add package Microsoft.Extensions.Logging.Console

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {

        //Collection of cats: <hash, <index, worker, bytes>>
        var loaded_images = new System.Collections.Concurrent.ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
        var collage_images_queue = new System.Collections.Concurrent.ConcurrentQueue<byte[]>();
        var count_pushed_collages = new System.Collections.Concurrent.ConcurrentQueue<int>();

        int num_workers_download = 100;
        int num_workers_collage = 10;
        int num_workers_push = 10;

        var httpClient = new HttpClient();

        var allTasks = new List<Task>();

        var downloadTasks = AsyncUtils.RunTaskByWorkersAsync(async () => await CatLoader.DownloadCatWorkerAsync(httpClient, loaded_images), num_workers_download);
        var collageTasks = AsyncUtils.RunTaskByWorkersAsync(async () => await MasonryCollageBuilder.BuildJustifiedMasonryCollageJpegAsync(loaded_images, collage_images_queue, 1920, 1080), num_workers_collage);
        var pushTasks = AsyncUtils.RunTaskByWorkersAsync(async () => await CollagePusher.PushCollageAsync(collage_images_queue, count_pushed_collages), num_workers_push);

        allTasks.AddRange(downloadTasks);
        allTasks.AddRange(collageTasks);
        allTasks.AddRange(pushTasks);

        allTasks.Add(Task.Run(async () => {
            while(true)
            {
                System.Threading.Thread.Sleep(1000);
                
                Console.Clear();
                Console.WriteLine("+--------------------------+");
                Console.WriteLine("|   Stat           | Value |");
                Console.WriteLine("+------------------+-------+");
                Console.WriteLine($"| loaded_images    | {loaded_images.Count,5} |");
                Console.WriteLine($"| collage_queue    | {collage_images_queue.Count,5} |");
                Console.WriteLine($"| pushed_collages  | {count_pushed_collages.Count,5} |");
                Console.WriteLine("+------------------+-------+");
            }
        }));

        Console.WriteLine($"All tasks started: {allTasks.Count}");

        await Task.WhenAll(allTasks);
        Console.WriteLine($"All tasks completed: {allTasks.Count}");
        return 0;
    }
}
