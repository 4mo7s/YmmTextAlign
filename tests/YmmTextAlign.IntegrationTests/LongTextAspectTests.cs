using System.Collections.Immutable;
using System.IO;
using System.Runtime.Loader;
using YmmTextAlign;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Effects;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.UndoRedo;

internal static partial class Program
{
    private static void RunLongTextAndAspect()
    {
        var timeline = new Timeline();
        timeline.VideoInfo.Width = 1920;
        timeline.VideoInfo.Height = 1080;
        timeline.VideoInfo.FPS = 30;
        var scenes = new Scenes(true);
        var undo = new UndoRedoManager();
        undo.Subscribe(timeline);
        using var vm = new AlignToolViewModel();
        vm.SetTimelineToolInfo(new TimelineToolInfo(timeline, scenes, undo, new AsyncAwaitStatus()));
        using var raster = new Raster(timeline, scenes);
        IItem Select(bool voice, string text, BasePoint point)
        {
            IItem item;
            if (voice)
            {
                var character = new Character { IsJimakuVisible = true, Font = "Yu Gothic", DisplayInterval = 0,
                    HideInterval = 0, BasePoint = point };
                character.FontSize.AddToEachValues(100 - character.FontSize.GetValue(0, 90, 30));
                item = new VoiceItem { Character = character, Serif = text, Length = 90 };
            }
            else
            {
                var textItem = new TextItem { Text = text, Font = "Yu Gothic", BasePoint = point, Length = 90 };
                textItem.FontSize.AddToEachValues(100 - textItem.FontSize.GetValue(0, 90, 30));
                item = textItem;
            }
            timeline.Items = ImmutableList.Create(item);
            timeline.SelectedItems = timeline.Items;
            return item;
        }
        void Place(IItem item, int? col, int? row)
        {
            Check(vm.Align(col, row), $"long/aspect placement {col},{row}: {vm.Status}");
            var b = raster.Bounds(item);
            if (!vm.AnchorPointBasis)
            {
                var tx = col == 0 ? -960 + vm.HorizontalMargin : col == 1 ? 0 : 960 - vm.HorizontalMargin;
                var ty = row == 0 ? -540 + vm.VerticalMargin : row == 1 ? 0 : 540 - vm.VerticalMargin;
                var fx = col == 0 ? b.Left : col == 1 ? (b.Left + b.Right) / 2 : b.Right;
                var fy = row == 0 ? b.Top : row == 1 ? (b.Top + b.Bottom) / 2 : b.Bottom;
                Check(!col.HasValue || Math.Abs(fx - tx) <= 2, "actual host output horizontal edge/center aligned");
                Check(!row.HasValue || Math.Abs(fy - ty) <= 2, "actual host output vertical edge/center aligned");
            }
            // Only check that all pixels fit if the actual object fits. Larger
            // text is deliberately permitted to extend beyond the other edge.
            if (b.Width < 1920 - 2 * vm.HorizontalMargin && b.Height < 1080 - 2 * vm.VerticalMargin)
            {
                try { raster.CheckPixels(item, col.HasValue, row.HasValue, vm.HorizontalMargin, vm.VerticalMargin); }
                catch (Exception ex) { throw new Exception($"Pixel check failed: direction={col},{row}, bounds={b}, effects={YukkuriMovieMaker.Json.Json.GetJsonText(((IVideoItem)item).VideoEffects, null)}", ex); }
            }
        }

        foreach (var voice in new[] { false, true })
        foreach (var text in new[] { new string('W', 45), string.Join("\r\n", Enumerable.Repeat("長い文章", 22)) })
        foreach (var anchor in new[] { false, true })
        {
            var item = Select(voice, text, BasePoint.CenterCenter);
            var before = raster.Bounds(item);
            vm.AnchorPointBasis = anchor;
            for (var row = 0; row < 3; row++)
            for (var col = 0; col < 3; col++)
            {
                Place(item, col, row);
                var after = raster.Bounds(item);
                Check(Math.Abs(before.Width - after.Width) <= 2 && Math.Abs(before.Height - after.Height) <= 2,
                    "oversized text dimensions preserved, no automatic resize");
                Check(((IVideoItem)item).VideoEffects.Count == 0, "plain oversized text needs no correction effect");
            }
        }
        Console.WriteLine("PASS: oversized width/height, text and voice, anchor ON/OFF, 72 placements without resize");
        if (aspectPluginPath is null)
        {
            Console.WriteLine("SKIP: actual third-party aspect DLL tests (provide --aspect-plugin=<path>)");
            return;
        }
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(aspectPluginPath));
        var type = assembly.GetType("AutomaticAspectRatio.AutomaticAspectRatioEffect", true)!;
        IVideoEffect Aspect(bool initialize, string mode = "WidthDown", string target = "WidthOnly")
        {
            var effect = (VideoEffectBase)Activator.CreateInstance(type)!;
            if (initialize)
            {
                effect.BeginEdit();
                type.GetProperty("Mode")!.SetValue(effect, Enum.Parse(type.GetProperty("Mode")!.PropertyType, mode));
                type.GetProperty("Target")!.SetValue(effect, Enum.Parse(type.GetProperty("Target")!.PropertyType, target));
                effect.EndEditAsync().GetAwaiter().GetResult();
            }
            return effect;
        }
        string Settings(IVideoItem video) => YukkuriMovieMaker.Json.Json.GetJsonText(
            video.VideoEffects.Where(e => e is not AlignmentOffsetEffect).ToArray(), null);

        vm.AnchorPointBasis = false;
        vm.HorizontalMargin = -40;
        vm.VerticalMargin = 80;
        var aspectCases = 0;
        foreach (var initialize in new[] { false, true })
        foreach (var text in new[] { "短い文字", new string('W', 45) })
        foreach (var point in new[] { BasePoint.LeftTop, BasePoint.CenterCenter, BasePoint.RightBottom })
        for (var row = 0; row < 3; row++)
        foreach (var col in new[] { 0, 2 })
        {
            var item = Select(false, text, point);
            var video = (IVideoItem)item;
            var effect = Aspect(initialize);
            video.VideoEffects = ImmutableList.Create(effect);
            var settings = Settings(video);
            Place(item, col, row);
            Check(Settings(video) == settings && ReferenceEquals(video.VideoEffects[0], effect),
                "actual aspect effect identity and settings retained");
            Check(((TextItem)item).BasePoint == point, "aspect alignment leaves text anchor unchanged");
            aspectCases++;
        }
        Console.WriteLine($"PASS: actual AutomaticAspectRatio {assembly.GetName().Version}, {aspectCases} placements, negative horizontal margin, left/right top/middle/bottom");

        foreach (var voice in new[] { false, true })
        foreach (var anchor in new[] { false, true })
        foreach (var mode in new[] { "WidthDown", "WidthUpDown", "HeightDown" })
        {
            var item = Select(voice, "調整付き\r\n複数行", BasePoint.CenterCenter);
            var effect = Aspect(true, mode, "WidthHeight");
            if (item is VoiceItem v) v.Character.JimakuVideoEffects = ImmutableList.Create(effect);
            else ((IVideoItem)item).VideoEffects = ImmutableList.Create(effect);
            var settings = Settings((IVideoItem)item);
            var character = item is VoiceItem caption ? YukkuriMovieMaker.Json.Json.GetJsonText(caption.Character, null) : null;
            vm.AnchorPointBasis = anchor;
            vm.VerticalMargin = -60;
            for (var row = 0; row < 3; row++)
            for (var col = 0; col < 3; col++)
            {
                Place(item, col, row);
                Check(Settings((IVideoItem)item) == settings, "aspect original settings retained through repeated alignment");
                Check(((IVideoItem)item).VideoEffects.Count(e => e is AlignmentOffsetEffect) <= 1,
                    "correction is reused rather than appended on every click");
                if (item is VoiceItem captionItem)
                    Check(YukkuriMovieMaker.Json.Json.GetJsonText(captionItem.Character, null) == character, "aspect alignment of voice leaves character unchanged");
            }
        }
        Console.WriteLine("PASS: actual aspect width/height modes, both negative margins, text/voice, anchor ON/OFF, repeated correction reuse");

        var undoItem = (TextItem)Select(false, "位置補正テスト", BasePoint.CenterCenter);
        var originalEffect = Aspect(true);
        undoItem.VideoEffects = ImmutableList.Create(originalEffect);
        var beforeJson = YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null);
        vm.AnchorPointBasis = false;
        vm.HorizontalMargin = -40;
        vm.VerticalMargin = 80;
        undo.Clear();
        undo.Subscribe(timeline);
        Place(undoItem, 2, 2);
        Check(undoItem.VideoEffects.Last() is AlignmentOffsetEffect, "unstable aspect sizing triggers correction effect");
        Check(undoItem.X.GetValue(0, 90, 30) == 0 && undoItem.Y.GetValue(0, 90, 30) == 0,
            "correction leaves aspect input coordinates unchanged");
        var afterJson = YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null);
        var bounds = raster.Bounds(undoItem);
        var clone = (TextItem)undoItem.GetClone();
        var clonedBounds = raster.Bounds(clone);
        Check(Math.Abs(bounds.Left - clonedBounds.Left) <= 2 && Math.Abs(bounds.Top - clonedBounds.Top) <= 2,
            "host JSON clone restores correction type/settings and actual output");
        undo.UndoAsync().GetAwaiter().GetResult();
        Check(YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null) == beforeJson, "undo removes correction and restores entire original item");
        undo.RedoAsync().GetAwaiter().GetResult();
        Check(YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null) == afterJson, "redo restores added correction and placement");
        var correction = (AlignmentOffsetEffect)undoItem.VideoEffects.Last();
        var correctedY = correction.Y.GetValue(0, 90, 30);
        Place(undoItem, 0, null);
        Check(correction.Y.GetValue(0, 90, 30) == correctedY && undoItem.Y.GetValue(0, 90, 30) == 0,
            "correction X-only preserves item Y and correction Y");
        var correctedX = correction.X.GetValue(0, 90, 30);
        Place(undoItem, null, 0);
        Check(correction.X.GetValue(0, 90, 30) == correctedX && undoItem.X.GetValue(0, 90, 30) == 0,
            "correction Y-only preserves item X and correction X");
        Console.WriteLine("PASS: correction serialization, undo/redo, input settings preserved, separate axes");
        vm.ChangeTextAlignment = true;
        for (var col = 0; col < 3; col++)
        {
            Place(undoItem, col, 1);
            Check(VerticalPart(undoItem.BasePoint) == "Center", "correction retains vertical base point with internal alignment ON");
            Check(undoItem.VideoEffects.Count(e => e is AlignmentOffsetEffect) == 1, "internal alignment changes reuse correction");
        }
        vm.ChangeTextAlignment = false;
        var mixedVoice = (VoiceItem)Select(true, "ボイス字幕\r\n二行目", BasePoint.CenterCenter);
        mixedVoice.Character.JimakuVideoEffects = ImmutableList.Create(Aspect(true));
        timeline.Items = ImmutableList.Create<IItem>(undoItem, mixedVoice);
        timeline.SelectedItems = timeline.Items;
        var textBeforeBatch = YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null);
        var voiceBeforeBatch = YukkuriMovieMaker.Json.Json.GetJsonText(mixedVoice, null);
        undo.Clear();
        undo.Subscribe(timeline);
        Check(vm.Align(0, 2), "mixed batch creates/reuses corrections");
        Check(mixedVoice.JimakuVisibility == JimakuVisibility.Custom && mixedVoice.JimakuVideoEffects.Last() is AlignmentOffsetEffect,
            "voice custom effects receive their own correction");
        var textAfterBatch = YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null);
        var voiceAfterBatch = YukkuriMovieMaker.Json.Json.GetJsonText(mixedVoice, null);
        undo.UndoAsync().GetAwaiter().GetResult();
        Check(YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null) == textBeforeBatch &&
            YukkuriMovieMaker.Json.Json.GetJsonText(mixedVoice, null) == voiceBeforeBatch,
            "one undo restores reused text correction and inherited voice caption");
        undo.RedoAsync().GetAwaiter().GetResult();
        Check(YukkuriMovieMaker.Json.Json.GetJsonText(undoItem, null) == textAfterBatch &&
            YukkuriMovieMaker.Json.Json.GetJsonText(mixedVoice, null) == voiceAfterBatch,
            "one redo restores both corrections in mixed batch");
        Console.WriteLine("PASS: correction with internal alignment ON and mixed text/voice batch undo/redo");

        var shape = new ShapeItem { Length = 90, VideoEffects = ImmutableList.Create(Aspect(true)) };
        timeline.Items = timeline.SelectedItems = ImmutableList.Create<IItem>(shape);
        var shapeSettings = Settings(shape);
        foreach (int col in new[] { 0, 2 })
        for (int row = 0; row < 3; row++)
        {
            Check(vm.Align(col, row), $"shape with aspect correction: {vm.Status}");
            var visible = VisibleBounds(raster, shape);
            var dx = col == 0 ? visible.Left + 1000 : visible.Right - 1000;
            var dy = row == 0 ? visible.Top + 460 : row == 1 ? (visible.Top + visible.Bottom) / 2 : visible.Bottom - 460;
            Check(Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2, $"shape visible bounds after aspect correction: {visible}");
            Check(Settings(shape) == shapeSettings && shape.VideoEffects.Count(e => e is AlignmentOffsetEffect) <= 1,
                "shape aspect settings preserved, no duplicate offsets");
        }
        Console.WriteLine("PASS: shape with actual aspect effect, six side placements, negative margin");
    }

    private static void ReproduceAspect(string hostDirectory)
    {
        var path = Path.Combine(hostDirectory, "user", "plugin", "アスペクト比自動調整", "AutomaticAspectRatio.dll");
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        var type = assembly.GetType("AutomaticAspectRatio.AutomaticAspectRatioEffect", true)!;
        var timeline = new Timeline();
        timeline.VideoInfo.Width = 1920;
        timeline.VideoInfo.Height = 1080;
        timeline.VideoInfo.FPS = 30;
        var scenes = new Scenes(true);
        var undo = new UndoRedoManager();
        undo.Subscribe(timeline);
        using var vm = new AlignToolViewModel { HorizontalMargin = -40, VerticalMargin = 80 };
        vm.SetTimelineToolInfo(new TimelineToolInfo(timeline, scenes, undo, new AsyncAwaitStatus()));
        foreach (var initialized in new[] { false, true })
        foreach (var text in new[] { "短い文字", new string('W', 45) })
        foreach (var point in new[] { BasePoint.LeftTop, BasePoint.CenterCenter, BasePoint.RightBottom })
        foreach (var column in new[] { 0, 2 })
        {
            var item = new TextItem { Text = text, Font = "Yu Gothic", Length = 90, BasePoint = point };
            item.FontSize.AddToEachValues(100 - item.FontSize.GetValue(0, 90, 30));
            var effect = (IVideoEffect)Activator.CreateInstance(type)!;
            if (initialized)
            {
                ((VideoEffectBase)effect).BeginEdit();
                ((VideoEffectBase)effect).EndEditAsync().GetAwaiter().GetResult();
            }
            item.VideoEffects = ImmutableList.Create(effect);
            timeline.Items = ImmutableList.Create<IItem>(item);
            timeline.SelectedItems = timeline.Items;
            var aligned = vm.Align(column, 1);
            Console.WriteLine($"Aspect actual DLL: initialized={initialized}, long={text.Length > 10}, point={point}, col={column}, result={aligned}, status={vm.Status}");
        }
    }
}
