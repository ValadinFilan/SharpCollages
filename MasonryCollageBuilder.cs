using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

public sealed class MasonryCollageBuilder
{
    public static async Task<byte[]> BuildJustifiedMasonryCollageJpegAsync(
        System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> images,
        System.Collections.Concurrent.ConcurrentQueue<byte[]> collage_images_queue,
        int canvasWidth,
        int desiredCanvasHeight)
    {

        while(true)
        {
            System.Threading.Thread.Sleep(1000);
            lock (images)
            {
                if (images.Count >= 12)
                {
                    string[] hashes = images.Keys.Take(12).ToArray();

                    var collageImagesList = new System.Collections.Generic.List<byte[]>();  
                    foreach (string hash in hashes)
                    {
                        if (images.TryRemove(hash, out byte[] imageBytes))
                        {
                            collageImagesList.Add(imageBytes);
                        }
                    }

                    byte[][] collage_images_array = collageImagesList.ToArray();

                    Console.WriteLine($"Building collage... {collage_images_array.Length} images");
                    byte[] bytes = BuildJustifiedMasonryCollageJpeg(collage_images_array, canvasWidth, desiredCanvasHeight);
                    collage_images_queue.Enqueue(bytes);
                }
            }

        }
    }


    public static byte[] BuildJustifiedMasonryCollageJpeg(
        byte[][] images,
        int canvasWidth,
        int desiredCanvasHeight)
    {
        if (images.Length < 3)
            throw new ArgumentException("At least 3 images are required for 3 rows.", nameof(images));

        var decoded = new Image<Rgba32>[images.Length];

        Parallel.For(0, images.Length, i =>
        {
            decoded[i] = Image.Load<Rgba32>(images[i]);
        });

        try
        {
            var ars = new double[images.Length];
            for (int i = 0; i < decoded.Length; i++)
            {
                var img = decoded[i];
                if (img is null)
                    throw new InvalidOperationException("Failed to decode image.");

                ars[i] = img.Width / (double)img.Height;
            }

            var layout = ChooseBestLayout(ars, canvasWidth, desiredCanvasHeight);

            var targetWidths = new int[images.Length];
            var targetHeights = new int[images.Length];

            FillRowSizes(ars, canvasWidth, start: 0, count: layout.Split1, rowHeight: layout.Row1Height, targetWidths, targetHeights);
            FillRowSizes(ars, canvasWidth, layout.Split1, count: layout.Split2 - layout.Split1, rowHeight: layout.Row2Height, targetWidths, targetHeights);
            FillRowSizes(ars, canvasWidth, layout.Split2, count: images.Length - layout.Split2, rowHeight: layout.Row3Height, targetWidths, targetHeights);

            var resized = new Image<Rgba32>[images.Length];

            Parallel.For(0, images.Length, i =>
            {
                resized[i] = decoded[i].Clone(ctx => ctx.Resize(targetWidths[i], targetHeights[i]));
            });

            try
            {
                using var canvas = new Image<Rgba32>(canvasWidth, layout.TotalHeight);

                int y = 0;
                DrawRow(canvas, resized, targetWidths, start: 0, count: layout.Split1, y, layout.Row1Height);
                y += layout.Row1Height;

                DrawRow(canvas, resized, targetWidths, start: layout.Split1, count: layout.Split2 - layout.Split1, y, layout.Row2Height);
                y += layout.Row2Height;

                DrawRow(canvas, resized, targetWidths, start: layout.Split2, count: images.Length - layout.Split2, y, layout.Row3Height);

                using var outStream = new MemoryStream();
                JpegEncoder _encoder = new JpegEncoder { Quality = 85 };
                canvas.Save(outStream, _encoder);
                return outStream.ToArray();
            }
            finally
            {
                foreach (var img in resized)
                    img?.Dispose();
            }
        }
        finally
        {
            foreach (var img in decoded)
                img?.Dispose();
        }
    }

    private static Layout ChooseBestLayout(double[] ars, int canvasWidth, int desiredCanvasHeight)
    {
        int bestI = 0, bestJ = 0;
        double bestScore = double.MaxValue;
        double bestH1 = 0, bestH2 = 0, bestH3 = 0;

        for (int i = 1; i <= ars.Length - 2; i++)
        for (int j = i + 1; j <= ars.Length - 1; j++)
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

        int h1i = Math.Max(1, (int)Math.Round(bestH1));
        int h2i = Math.Max(1, (int)Math.Round(bestH2));
        int totalHi = Math.Max(1, (int)Math.Round(bestH1 + bestH2 + bestH3));
        int h3i = Math.Max(1, totalHi - h1i - h2i);

        return new Layout(bestI, bestJ, h1i, h2i, h3i, totalHi);
    }

    private static void FillRowSizes(
        double[] ars,
        int canvasWidth,
        int start,
        int count,
        int rowHeight,
        int[] targetWidths,
        int[] targetHeights)
    {
        int x = 0;

        for (int k = 0; k < count; k++)
        {
            int idx = start + k;

            int w = (k == count - 1)
                ? (canvasWidth - x)
                : Math.Max(1, (int)Math.Round(ars[idx] * rowHeight));

            if (x + w > canvasWidth)
                w = Math.Max(1, canvasWidth - x);

            targetWidths[idx] = w;
            targetHeights[idx] = rowHeight;
            x += w;
        }
    }

    private static void DrawRow(
        Image<Rgba32> canvas,
        Image<Rgba32>[] images,
        int[] widths,
        int start,
        int count,
        int y,
        int rowHeight)
    {
        int x = 0;
        for (int k = 0; k < count; k++)
        {
            int idx = start + k;
            var img = images[idx];

            canvas.Mutate(ctx => ctx.DrawImage(img, new Point(x, y), 1f));
            x += widths[idx];

            if (x >= canvas.Width)
                break;
        }
    }

    private readonly record struct Layout(
        int Split1,
        int Split2,
        int Row1Height,
        int Row2Height,
        int Row3Height,
        int TotalHeight);
}
