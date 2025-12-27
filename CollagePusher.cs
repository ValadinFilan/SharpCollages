class CollagePusher
{
    private static string baseUrl = "http://algisothal.ru:8889/cat";
    

    public static async Task PushCollageAsync(
        System.Collections.Concurrent.ConcurrentQueue<byte[]> collage_images_queue, 
        System.Collections.Concurrent.ConcurrentQueue<int> count_pushed_collages)
    {
        while(true)
        {
            System.Threading.Thread.Sleep(1000);

            byte[] collage = null;
            lock (collage_images_queue)
            {
                if (collage_images_queue.Count >= 1)
                {
                    collage_images_queue.TryDequeue(out collage);
                }
            }

            if (collage != null)
            { 
                try
                {
                    using var client = new HttpClient();
                    using var form = new MultipartFormDataContent();
                    var file = new ByteArrayContent(collage);
                    file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                    form.Add(file, "file", "collage.jpg");
                    using var response = await client.PostAsync(baseUrl, form, System.Threading.CancellationToken.None);
                    response.EnsureSuccessStatusCode();
                    count_pushed_collages.Enqueue(1);

                    Console.WriteLine($"Pushed collage...");
                }
                catch(Exception ex)
                {
                    Console.WriteLine($"Error pushing collage: {ex.Message}");
                }
            }
        }
    }
}