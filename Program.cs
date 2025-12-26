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

        Console.WriteLine("Loading cats...");
        byte[][] cats = await CatLoader.LoadCatsAsync(12, 12);
        Console.WriteLine("Building collage...");
        byte[] collage = MasonryCollageBuilder.BuildJustifiedMasonryCollageJpeg(cats, 1920, 1080);
        Console.WriteLine("Pushing collage...");
        await CollagePusher.PushCollageAsync(collage);
        Console.WriteLine("Collage pushed successfully");

        return 0;
    }
}

