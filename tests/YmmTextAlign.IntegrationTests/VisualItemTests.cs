using System.Collections.Immutable;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YmmTextAlign;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.Shape;
using YukkuriMovieMaker.UndoRedo;

internal static partial class Program
{
    // Use the host's WIC file reader, with no dependency on a user's media.
    // The asymmetric transparent border makes centering the file itself fail.
    private static void SaveVisualFixture(string path, bool empty = false)
    {
        const int width = 192, height = 128;
        bool jpeg = Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase);
        var bytes = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (empty || !jpeg && (x < 92 || x >= 172 || y < 11 || y >= 69)) continue;
            int i = (y * width + x) * 4;
            bytes[i] = (byte)x;
            bytes[i + 1] = (byte)y;
            bytes[i + 2] = 220;
            bytes[i + 3] = 255;
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4);
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder() : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    // Scan the final independently rendered pixels, including those outside
    // the frame. Project coordinates have their origin at the canvas center.
    private static Rect VisibleBounds(Raster raster, IItem item)
    {
        var bytes = raster.Pixels(item, out var width, out var height);
        return VisibleBounds(bytes, width, height);
    }

    private static Rect VisibleBounds(byte[] bytes, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (bytes[(y * width + x) * 4 + 3] == 0) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y);
        }
        Check(right >= left && bottom >= top, "rendered item produced visible pixels");
        return new Rect(left - width / 2d, top - height / 2d, right - left + 1, bottom - top + 1);
    }

    private static void VisualItemTests()
    {
        var directory = Directory.CreateDirectory("work/rebuild-verification/visual").FullName;
        var jpg = Path.Combine(directory, "photo.jpg");
        var png = Path.Combine(directory, "透過画像.png");
        var transparent = Path.Combine(directory, "empty.png");
        SaveVisualFixture(jpg);
        SaveVisualFixture(png);
        SaveVisualFixture(transparent, empty: true);
        var timeline = new Timeline();
        timeline.VideoInfo.Width = 1280;
        timeline.VideoInfo.Height = 720;
        timeline.VideoInfo.FPS = 30;
        var scenes = new Scenes(true);
        var undo = new UndoRedoManager();
        undo.Subscribe(timeline);
        using var vm = new AlignToolViewModel { HorizontalMargin = 42, VerticalMargin = 47 };
        vm.SetTimelineToolInfo(new TimelineToolInfo(timeline, scenes, undo, new AsyncAwaitStatus()));
        using var raster = new Raster(timeline, scenes);

        void Select(params IItem[] items)
        {
            timeline.Items = ImmutableList.CreateRange(items);
            timeline.SelectedItems = timeline.Items;
        }
        void CheckPlacement(IItem item, int? col, int? row)
        {
            var bounds = VisibleBounds(raster, item);
            var x = timeline.VideoInfo.Width / 2d - vm.HorizontalMargin;
            var y = timeline.VideoInfo.Height / 2d - vm.VerticalMargin;
            var dx = col switch { 0 => bounds.Left + x, 1 => (bounds.Left + bounds.Right) / 2, 2 => bounds.Right - x, _ => 0 };
            var dy = row switch { 0 => bounds.Top + y, 1 => (bounds.Top + bounds.Bottom) / 2, 2 => bounds.Bottom - y, _ => 0 };
            Check(Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2,
                $"{item.GetType().Name} visible edges/center at {col},{row}, bounds={bounds}, error={dx},{dy}");
        }
        double Value(Animation animation) => animation.GetValue(timeline.CurrentFrame, 90, 30);

        // Reusing a panel must not leave a file locked, or reuse its old pixels.
        var replacePath = Path.Combine(directory, "replace.png");
        SaveVisualFixture(replacePath);
        var replaced = new ImageItem(replacePath) { Length = 90 };
        Select(replaced);
        Check(vm.Align(0, 0), vm.Status);
        var oldPosition = (Value(replaced.X), Value(replaced.Y));
        SaveVisualFixture(replacePath, empty: true);
        Check(!vm.Align(2, 2) && oldPosition == (Value(replaced.X), Value(replaced.Y)),
            "a replacement image at the same path must be measured again");
        SaveVisualFixture(replacePath);
        Check(vm.Align(2, 2), vm.Status);
        CheckPlacement(replaced, 2, 2);
        Console.WriteLine("PASS: replacing a PNG between clicks, including an empty frame");

        var triangle = new ShapeItem
        {
            ShapeType2 = typeof(TriangleShapePlugin), ShapeParameter = new TriangleShapeParameter(new SharedDataStore()), Length = 90,
        };
        triangle.Rotation.AddToEachValues(27);
        triangle.Zoom.AddToEachValues(30);
        var photo = new ImageItem(jpg) { Length = 90 };
        var sprite = new ImageItem(png) { Length = 90 };
        var shape = new ShapeItem { Length = 90 };
        var circle = new ShapeItem
        {
            ShapeType2 = typeof(CircleShapePlugin), ShapeParameter = new CircleShapeParameter(new SharedDataStore()), Length = 90,
        };
        circle.VideoEffects = ImmutableList.Create(Effect("ShadowEffect", ("X", 42), ("Y", 27), ("Blur", 4)));
        foreach (var item in new VisualItem[] { shape, triangle, circle, photo, sprite })
        {
            Select(item);
            var before = VisibleBounds(raster, item);
            var effects = item.VideoEffects;
            var param = (item as ShapeItem)?.ShapeParameter;
            var zoom = Value(item.Zoom);
            var rotation = Value(item.Rotation);
            for (var row = 0; row < 3; row++)
            for (var col = 0; col < 3; col++)
            {
                vm.ChangeTextAlignment = (col + row) % 2 == 0;
                Check(vm.Align(col, row), $"{item.GetType().Name} {col},{row}: {vm.Status}");
                CheckPlacement(item, col, row);
            }
            var after = VisibleBounds(raster, item);
            Check(Math.Abs(before.Width - after.Width) <= 2 && Math.Abs(before.Height - after.Height) <= 2,
                "alignment preserves visual dimensions");
            Check(Value(item.Zoom) == zoom && Value(item.Rotation) == rotation &&
                item.VideoEffects == effects && (item as ShapeItem)?.ShapeParameter == param,
                "shape parameters, transform and effect instances preserved");
        }
        Check(photo.FilePath == jpg && sprite.FilePath == png, "image sources unchanged");
        Console.WriteLine("PASS: 45 nine-direction placements of rectangles, rotated triangles, shadowed circles, JPEG and transparent PNG");

        // Both dimensions cross a tile boundary. The opaque area lies entirely
        // in the last tile, far outside the frame before alignment.
        var bigPath = Path.Combine(directory, "large.png");
        const int size = 2304;
        var data = new byte[size * size * 4];
        for (int y = 2120; y < 2260; y++)
            Array.Fill(data, (byte)255, (size * y + 2100) * 4, 160 * 4);
        SavePng(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, data, size * 4), bigPath);
        var big = new ImageItem(bigPath) { Length = 90 };
        Select(big);
        Check(vm.Align(0, 0), vm.Status);
        CheckPlacement(big, 0, 0);
        big.Opacity.AddToEachValues(-100);
        var placedBig = (Value(big.X), Value(big.Y));
        Check(!vm.Align(2, 2) && placedBig == (Value(big.X), Value(big.Y)), "invisible item is not moved");
        Console.WriteLine("PASS: tiled image, off-canvas visible area, zero opacity");

        // Silent 128x64 GIF made for this test: a 64x32 rectangle is red at
        // top left for 0.5 s, then green at bottom right for 0.5 s.
        var gif = Path.Combine(directory, "moving.gif");
        File.WriteAllBytes(gif, Convert.FromBase64String(
            "R0lGODlhgABAAHAAACH5BAgyAAAALAAAAABAACAAgf8AAAAA/wAAAAAAAAIthI+py+0Po5y02ouz3rz7D4biSJbmiabqyrbuC8fyTNf2jef6zvf+DwwKh6QC" +
            "ACH5BAgyAAAALEAAIABAACAAgQCAAAAA/wAAAAAAAAIthI+py+0Po5y02ouz3rz7D4biSJbmiabqyrbuC8fyTNf2jef6zvf+DwwKh6QCADs="));
        var movie = new VideoItem { FilePath = gif, Length = 30 };
        Select(movie);
        foreach (var frame in new[] { 0, 20 })
        {
            timeline.CurrentFrame = frame;
            Check(vm.Align(1, 1), vm.Status);
            CheckPlacement(movie, 1, 1);
            Check(Math.Abs(movie.X.GetValue(frame, 30, 30) - (frame == 0 ? 32 : -32)) <= 2 &&
                  Math.Abs(movie.Y.GetValue(frame, 30, 30) - (frame == 0 ? 16 : -16)) <= 2,
                  "VideoItem aligns the visible frame, ignoring transparent padding");
            Check(vm.Align(2, 0), vm.Status);
            CheckPlacement(movie, 2, 0);
        }
        timeline.CurrentFrame = 0;
        Console.WriteLine("PASS: animated GIF, two distinct playing positions, center and edge alignment");


        // Anchor alignment of this asymmetric image is not its visible center.
        Select(sprite);
        vm.AnchorPointBasis = true;
        Check(vm.Align(1, 1) && Math.Abs(Value(sprite.X)) < .01 && Math.Abs(Value(sprite.Y)) < .01,
            "anchor center uses the image origin");
        var centered = VisibleBounds(raster, sprite);
        Check(Math.Abs(centered.Left + centered.Right) > 20, "asymmetric PNG retains transparent offset in anchor mode");
        Check(vm.Align(0, 0), vm.Status);
        raster.CheckPixels(sprite, true, true, vm.HorizontalMargin, vm.VerticalMargin);
        vm.AnchorPointBasis = false;
        vm.HorizontalMargin = -21;
        vm.VerticalMargin = -17;
        sprite.IsInverted = true;
        sprite.Rotation.AddToEachValues(-34);
        sprite.Zoom.AddToEachValues(45);
        sprite.VideoEffects = ImmutableList.Create(CenterEffect("Left", "Bottom", false));
        var yBefore = Value(sprite.Y);
        Check(vm.Align(2, null) && Value(sprite.Y) == yBefore, "image X-only retains Y: " + vm.Status);
        CheckPlacement(sprite, 2, null);
        var xBefore = Value(sprite.X);
        Check(vm.Align(null, 0) && Value(sprite.X) == xBefore, "image Y-only retains X: " + vm.Status);
        CheckPlacement(sprite, 2, 0);

        var animated = new ShapeItem { Length = 90 };
        Select(animated);
        animated.X.BeginEdit();
        animated.X.AnimationType = AnimationType.直線移動;
        animated.X.EndEditAsync().GetAwaiter().GetResult();
        animated.X.Values[0].Value = 10;
        animated.X.Values[1].Value = 100;
        timeline.CurrentFrame = 40;
        Check(vm.Align(0, 2), vm.Status);
        CheckPlacement(animated, 0, 2);
        Check(animated.X.AnimationType == AnimationType.直線移動 &&
            Math.Abs(animated.X.Values[1].Value - animated.X.Values[0].Value - 90) < .001,
            "aligning a shape at the current frame preserves keyframe differences");
        timeline.CurrentFrame = 0;

        var blank = new ImageItem(transparent) { Length = 90 };
        Select(blank);
        Check(!vm.Align(2, 2) && Value(blank.X) == 0 && Value(blank.Y) == 0, "fully transparent image left unchanged");
        var locked = new ShapeItem { Length = 90, IsLocked = true };
        var text = new TextItem { Length = 90, Text = "混在", Font = "Yu Gothic", BasePoint = BasePoint.RightTop };
        var voice = new VoiceItem { Length = 90, Serif = "字幕", JimakuVisibility = JimakuVisibility.UseCharacterSetting,
            Character = new Character { IsJimakuVisible = true, Font = "Yu Gothic", DisplayInterval = 0, HideInterval = 0 } };
        var rect = new ShapeItem { Length = 90 };
        var picture = new ImageItem(png) { Length = 90 };
        Select(rect, picture, text, voice, locked, blank);
        vm.ChangeTextAlignment = true;
        undo.Clear();
        undo.Subscribe(timeline);
        Check(vm.Align(0, 2), "mixed shapes, images, text and captions: " + vm.Status);
        CheckPlacement(rect, 0, 2);
        CheckPlacement(picture, 0, 2);
        Check(text.BasePoint == BasePoint.LeftTop && voice.JimakuVisibility == JimakuVisibility.Custom,
            "mixed selection still applies text-only settings");
        Check(Value(locked.X) == 0 && Value(locked.Y) == 0 && Value(blank.X) == 0 && Value(blank.Y) == 0,
            "locked and invisible items unaffected by mixed batch");
        var placed = (Value(rect.X), Value(rect.Y), Value(picture.X), Value(picture.Y));
        undo.UndoAsync().GetAwaiter().GetResult();
        Check((Value(rect.X), Value(rect.Y), Value(picture.X), Value(picture.Y)) == (0d, 0d, 0d, 0d) &&
            text.BasePoint == BasePoint.RightTop && voice.JimakuVisibility == JimakuVisibility.UseCharacterSetting,
            "one undo restores all four item types");
        undo.RedoAsync().GetAwaiter().GetResult();
        Check((Value(rect.X), Value(rect.Y), Value(picture.X), Value(picture.Y)) == placed &&
            text.BasePoint == BasePoint.LeftTop && voice.JimakuVisibility == JimakuVisibility.Custom,
            "one redo restores all four item types");
        Console.WriteLine("PASS: image anchors, negative margins, single-axis, animated shapes, transparent/locked items, mixed undo/redo");
    }
}
