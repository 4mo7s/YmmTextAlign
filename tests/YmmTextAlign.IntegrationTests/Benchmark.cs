using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YmmTextAlign;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.UndoRedo;

internal static partial class Program
{
    // Measure only the synchronous alignment call. Use the same fixtures and
    // alternating placements to compare release builds on the same host.
    private static void Benchmark()
    {
        var timeline = new Timeline();
        timeline.VideoInfo.Width = 1920;
        timeline.VideoInfo.Height = 1080;
        timeline.VideoInfo.FPS = 30;
        var undo = new UndoRedoManager();
        undo.Subscribe(timeline);
        var vm = new AlignToolViewModel();
        using var lifetime = (object)vm as IDisposable;
        vm.SetTimelineToolInfo(new TimelineToolInfo(timeline, new Scenes(true), undo, new AsyncAwaitStatus()));
        Console.WriteLine($"{vm.Title}, YMM4 {typeof(TextItem).Assembly.GetName().Version}");
        var dir = Directory.CreateDirectory("work/benchmark").FullName;
        var png = Path.Combine(dir, "sprite.png");
        SaveVisualFixture(png);
        var photo = Path.Combine(dir, "large.png");
        var data = new byte[1920 * 1080 * 4];
        for (int y = 40; y < 1000; y++) Array.Fill(data, (byte)255, (1920 * y + 180) * 4, 1610 * 4);
        SavePng(BitmapSource.Create(1920, 1080, 96, 96, PixelFormats.Bgra32, null, data, 1920 * 4), photo);

        void Time(string label, params IItem[] items)
        {
            timeline.Items = timeline.SelectedItems = ImmutableList.CreateRange(items);
            var samples = new double[15];
            for (int i = -3; i < samples.Length; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var ok = vm.Align((i & 1) * 2, (i & 1) * 2);
                var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (!ok || !vm.Status.StartsWith($"{items.Length}件を外形")) throw new Exception(vm.Status);
                if (i == -3) Console.Write($"{label}: first {ms:F2} ms, ");
                if (i >= 0) samples[i] = ms;
            }
            Array.Sort(samples);
            Console.WriteLine($"median {samples[7]:F2} ms (15 warm calls)");
        }
        var text = new TextItem { Text = "テキスト整列\r\n2行目", Font = "Yu Gothic", Length = 90 };
        var shape = new ShapeItem { Layer = 1, Length = 90 };
        var sprite = new ImageItem(png) { Layer = 2, Length = 90 };
        var large = new ImageItem(photo) { Layer = 3, Length = 90 };
        Time("text", text);
        Time("shape", shape);
        Time("PNG 192x128", sprite);
        Time("PNG 1920x1080", large);
        Time("mixed x4", text, shape, sprite, large);
    }
}
