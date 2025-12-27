using System;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

class CatLoader
{
    private static string baseUrl = "http://algisothal.ru:8889/cat";
    private static string Sha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash);
    }

    public static async Task DownloadCatWorkerAsync(
        HttpClient httpClient, 
        System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> images)
    {
        HttpResponseMessage resp;
        byte[] bytes;
        do{

            try{
                resp = await httpClient.GetAsync(baseUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                
                resp.EnsureSuccessStatusCode();
                bytes = await resp.Content.ReadAsByteArrayAsync();

                bool isValidImage = !images.ContainsKey(Sha256Hex(bytes));
                
                if(isValidImage)
                {
                    images.TryAdd(Sha256Hex(bytes), bytes);
                }
            }
            catch(Exception ex){
                Console.WriteLine($"Error downloading cat: {ex.Message}");
                continue;
            }
        }while(true);
    }
}