class CollagePusher
{
    private static string baseUrl = "http://algisothal.ru:8889/cat";
    
    public static async Task PushCollageAsync(byte[] collage)
    {
        using var client = new HttpClient();
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(collage);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "collage.jpg");
        using var response = await client.PostAsync(baseUrl, form, System.Threading.CancellationToken.None);
        response.EnsureSuccessStatusCode();
    }
}