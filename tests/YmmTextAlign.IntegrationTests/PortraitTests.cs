using System.Collections.Immutable;
using System.IO;
using YmmTextAlign;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Effects;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.UndoRedo;
using FrameTime = YukkuriMovieMaker.Player.Video.FrameTime;
using HostJson = YukkuriMovieMaker.Json.Json;

internal static partial class Program
{
    private static void PortraitTests()
    {
        TestPortrait("SimpleTachiePlugin", "DefaultFace", "Face");
        TestPortrait("AnimationTachiePlugin", "Body", "Body");
        TestPsdPortrait();
    }

    private static void TestPortrait(string pluginName, string itemField, string faceField)
    {
        var directory = Directory.CreateDirectory("work/rebuild-verification/portraits").FullName;
        var defaultPath = Path.Combine(directory, "立ち絵.png");
        var facePath = Path.Combine(directory, "表情.jpg");
        SaveVisualFixture(defaultPath);
        SaveVisualFixture(facePath);
        var plugin = PluginLoader.TachiePlugins.Single(p => p.GetType().Name == pluginName);
        var cp = plugin.CreateCharacterParameter();
        var ip = plugin.CreateItemParameter();
        var fp = plugin.CreateFaceParameter();
        // The built-in plugin's parameter implementations are internal.
        cp.GetType().GetProperty("Directory")!.SetValue(cp, directory);
        ip.GetType().GetProperty(itemField)!.SetValue(ip, defaultPath);
        fp.GetType().GetProperty(faceField)!.SetValue(fp, facePath);
        var character = new Character { Name = "テスト", TachieType = plugin.GetType(), TachieCharacterParameter = cp };
        var portrait = new TachieItem { Character = character, TachieItemParameter = ip, Frame = 5, Length = 90, Layer = 1 };
        var face = new TachieFaceItem { Character = character, TachieFaceParameter = fp, Frame = 24, Length = 15, Layer = 3 };
        var voice = new VoiceItem { Character = character, JimakuVisibility = JimakuVisibility.Hidden,
            Frame = 42, Length = 20, Layer = 2, TachieFaceParameter = fp };
        var offset = new AlignmentOffsetEffect();
        face.TachieFaceEffects = ImmutableList.Create<IVideoEffect>(offset);
        offset.X.BeginEdit();
        offset.X.AnimationType = AnimationType.直線移動;
        offset.X.EndEditAsync().GetAwaiter().GetResult();
        offset.X.Values[0].Value = 0;
        offset.X.Values[1].Value = 100;
        var timeline = new Timeline();
        timeline.VideoInfo.Width = 1280;
        timeline.VideoInfo.Height = 720;
        timeline.VideoInfo.FPS = 30;
        timeline.VideoInfo.BackgroundColor = System.Windows.Media.Colors.Transparent;
        timeline.Items = ImmutableList.Create<IItem>(portrait, face, voice);
        timeline.SelectedItems = ImmutableList.Create<IItem>(portrait, face);
        var scenes = new Scenes(false);
        var undo = new UndoRedoManager();
        undo.Subscribe(timeline);
        using var vm = new AlignToolViewModel { ChangeTextAlignment = true, HorizontalMargin = 51, VerticalMargin = 43 };
        vm.SetTimelineToolInfo(new TimelineToolInfo(timeline, scenes, undo, new AsyncAwaitStatus()));
        using var devices = new GraphicsDevices();
        using var context = devices.CreateContext();
        var scene = new Scene(timeline, scenes, Array.Empty<Guid>());
        if (!scene.TryCreateVideoSource(context, out var render)) throw new Exception("could not create host timeline");
        using var source = render;
        string Snapshot() => HostJson.GetJsonText(new { character, portrait.TachieItemParameter, face, voice }, null);
        var snapshot = Snapshot();
        double Value(Animation animation) => animation.GetValue(timeline.CurrentFrame - portrait.Frame, portrait.Length, 30);

        // Independently render the actual timeline. The host chooses the face,
        // applies its effects at the face-local time, and handles speech.
        void Place(int frame, int? column, int? row) =>
            PlacePortrait(timeline, vm, context, source, frame, column, row);

        for (var row = 0; row < 3; row++)
        for (var col = 0; col < 3; col++)
            Place(5, col, row);
        portrait.Zoom.AddToEachValues(25);
        portrait.Rotation.AddToEachValues(23);
        portrait.IsInverted = true;
        Place(18, 0, 2);
        Place(28, 2, 1);
        Place(34, 0, 2);
        timeline.LayerSettings.IsVisibles[face.Layer] = false;
        Place(34, 2, 2);
        timeline.LayerSettings.IsVisibles[face.Layer] = true;
        Place(39, 1, 1);
        Check(snapshot == Snapshot() && portrait.Character == character && portrait.TachieItemParameter == ip,
            "portrait alignment leaves shared character, face, face effects, voice and portrait parameters unchanged");
        vm.HorizontalMargin = -23;
        vm.VerticalMargin = -19;
        ip.GetType().GetProperty("IsHiddenWhenNoSpeech")!.SetValue(ip, true);
        var y0 = Value(portrait.Y);
        Place(45, 2, null);
        Check(Value(portrait.Y) == y0, "portrait horizontal-only placement preserves Y");
        var x0 = Value(portrait.X);
        Place(45, null, 0);
        Check(Value(portrait.X) == x0, "portrait vertical-only placement preserves X");
        var y1 = Value(portrait.Y);
        timeline.CurrentFrame = 65;
        Check(!vm.Align(0, 2) && Value(portrait.X) == x0 && Value(portrait.Y) == y1,
            "portrait hidden outside speech remains unchanged");
        timeline.SelectedItems = ImmutableList.Create<IItem>(face);
        Check(!vm.Align(1, 1), "a face change alone has no position to edit");
        // Other selected items start later. Only the portrait is visible at
        // frame 45 so its final pixels can still be checked independently.
        var image = new ImageItem(facePath) { Frame = 100, Length = 30, Layer = 1 };
        var caption = new VoiceItem { Character = character, JimakuVisibility = JimakuVisibility.Custom,
            Serif = "字幕", Font = "Yu Gothic", Frame = 100, Length = 30, Layer = 2 };
        var text = new TextItem { Text = "文字", Font = "Yu Gothic", Frame = 100, Length = 30, Layer = 3 };
        var shape = new ShapeItem { Frame = 100, Length = 30, Layer = 4 };
        timeline.Items = timeline.Items.AddRange([image, caption, text, shape]);
        timeline.SelectedItems = ImmutableList.Create<IItem>(portrait, image, caption, text, shape);
        timeline.CurrentFrame = 45;
        double[] Positions() => timeline.SelectedItems.Cast<IVideoItem>()
            .SelectMany(i => new[] { i.X.GetValue(0, i.Length, 30), i.Y.GetValue(0, i.Length, 30) }).ToArray();
        var before = Positions();
        undo.Clear();
        undo.Subscribe(timeline);
        Place(45, 0, 2);
        var after = Positions();
        Check(before.Zip(after).All(v => v.First != v.Second), "all five selected item types moved in both axes");
        undo.UndoAsync().GetAwaiter().GetResult();
        Check(Positions().SequenceEqual(before), "one undo restored portrait and four other item types");
        undo.RedoAsync().GetAwaiter().GetResult();
        Check(Positions().SequenceEqual(after), "one redo restored the mixed placement");
        Console.WriteLine($"PASS: {pluginName} visible pixels, nine directions, transforms, animated face effects, speech, negative margins and single axes");
    }

    private static void PlacePortrait(Timeline timeline, AlignToolViewModel vm,
        IGraphicsDevicesAndContext context, ITimelineSource source, int frame, int? column, int? row)
    {
        timeline.CurrentFrame = frame;
        Check(vm.Align(column, row), $"portrait {frame} {column},{row}: {vm.Status}");
        source.Update(new FrameTime(frame, 30).Time, TimelineSourceUsage.Paused);
        // A larger canvas catches overshoot and lets us check negative margins.
        const int width = 1536, height = 976;
        var b = VisibleBounds(Raster.DrawPixels(context, [source.Output], width, height), width, height);
        var x = timeline.VideoInfo.Width / 2d - vm.HorizontalMargin;
        var y = timeline.VideoInfo.Height / 2d - vm.VerticalMargin;
        var dx = column switch { 0 => b.Left + x, 1 => (b.Left + b.Right) / 2, 2 => b.Right - x, _ => 0 };
        var dy = row switch { 0 => b.Top + y, 1 => (b.Top + b.Bottom) / 2, 2 => b.Bottom - y, _ => 0 };
        Check(Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2,
            $"portrait visible pixels at {frame} {column},{row}, bounds={b}, error={dx},{dy}");
    }

    private static void TestPsdPortrait()
    {
        var directory = Directory.CreateDirectory("work/rebuild-verification/portraits").FullName;
        // A synthetic 64x48 RGB PSD with one 16x10 layer at x=7, y=11.
        // Header and layer record, then four raw 8-bit planes and a blank composite.
        var psdPath = Path.Combine(directory, "rectangle.psd");
        using (var file = File.Create(psdPath))
        {
            file.Write(Convert.FromHexString(
                "38425053000100000000000000030000003000000040000800030000000000000000000002D80000" +
                "02D000010000000B0000000700000015000000170004FFFF000000A20000000000A20001000000A2" +
                "0002000000A23842494D6E6F726DFF0000000000000C000000000000000003626F78"));
            foreach (byte channel in new byte[] { 255, 255, 0, 0 })
            {
                file.Write([0, 0]);
                file.Write(Enumerable.Repeat(channel, 16 * 10).ToArray());
            }
            file.Write(new byte[6 + 3 * 64 * 48]);
        }
        var psdPlugin = PluginLoader.TachiePlugins.Single(p => p.GetType().Name == "PsdTachiePlugin");
        var psdParameter = psdPlugin.CreateCharacterParameter();
        psdParameter.GetType().GetProperty("FilePath")!.SetValue(psdParameter, psdPath);
        var psd = new TachieItem
        {
            Character = new Character { Name = "PSD", TachieType = psdPlugin.GetType(), TachieCharacterParameter = psdParameter },
            TachieItemParameter = psdPlugin.CreateItemParameter(), Frame = 5, Length = 90, Layer = 1
        };
        var timeline = new Timeline();
        timeline.VideoInfo.Width = 1280;
        timeline.VideoInfo.Height = 720;
        timeline.VideoInfo.FPS = 30;
        timeline.VideoInfo.BackgroundColor = System.Windows.Media.Colors.Transparent;
        timeline.Items = timeline.SelectedItems = ImmutableList.Create<IItem>(psd);
        var scenes = new Scenes(false);
        using var vm = new AlignToolViewModel();
        vm.SetTimelineToolInfo(new TimelineToolInfo(timeline, scenes, new UndoRedoManager(), new AsyncAwaitStatus()));
        using var devices = new GraphicsDevices();
        using var context = devices.CreateContext();
        var scene = new Scene(timeline, scenes, Array.Empty<Guid>());
        if (!scene.TryCreateVideoSource(context, out var render)) throw new Exception("could not create host timeline");
        using var source = render;
        void Place(int frame, int col, int row) => PlacePortrait(timeline, vm, context, source, frame, col, row);
        vm.HorizontalMargin = 51;
        vm.VerticalMargin = 43;
        for (var row = 0; row < 3; row++)
        for (var col = 0; col < 3; col++)
            Place(5, col, row);
        psd.Zoom.AddToEachValues(25);
        psd.Rotation.AddToEachValues(23);
        psd.IsInverted = true;
        Place(18, 0, 2);
        Console.WriteLine("PASS: PSD portrait with offset layer, nine directions, zoom, rotation and inversion");
    }
}

