using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using YmmTextAlign;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.UndoRedo;

internal static partial class Program
{
    private static void RunNegativeMargins()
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

        IItem Select(bool voice)
        {
            IItem item = voice
                ? new VoiceItem { Character = new Character { IsJimakuVisible = true, Font = "Yu Gothic",
                    DisplayInterval = 0, HideInterval = 0 }, JimakuVisibility = JimakuVisibility.UseCharacterSetting,
                    Serif = "字幕の一行目\r\n二行目", Length = 90 }
                : new TextItem { Text = "テキスト一行目\r\n二行目", Font = "Yu Gothic", Length = 90 };
            timeline.Items = ImmutableList.Create(item);
            timeline.SelectedItems = timeline.Items;
            return item;
        }
        static string Input(double value) => value.ToString(CultureInfo.CurrentCulture);
        var margins = new[] { (-40d, -60d), (-40d, 80d), (80d, -60d), (0d, 0d), (80d, 80d) };
        foreach (var voice in new[] { false, true })
        foreach (var anchor in new[] { false, true })
        foreach (var (mx, my) in margins)
        {
            var item = Select(voice);
            vm.AnchorPointBasis = anchor;
            Check(vm.TrySetMargins(Input(mx), Input(my)), "signed/zero/positive margin input accepted");
            for (var row = 0; row < 3; row++)
            for (var col = 0; col < 3; col++)
            {
                Check(vm.Align(col, row), $"signed margin placement: voice={voice}, anchor={anchor}, margins={mx},{my}, direction={col},{row}: {vm.Status}");
                raster.CheckPixels(item, true, true, mx, my);
                if (!anchor)
                {
                    var bounds = raster.Bounds(item);
                    var x = col == 0 ? bounds.Left - (-960 + mx) : col == 1 ? (bounds.Left + bounds.Right) / 2 : bounds.Right - (960 - mx);
                    var y = row == 0 ? bounds.Top - (-540 + my) : row == 1 ? (bounds.Top + bounds.Bottom) / 2 : bounds.Bottom - (540 - my);
                    Check(Math.Abs(x) <= 2 && Math.Abs(y) <= 2, "signed margins place rendered edges/center at requested coordinates");
                    if (mx < 0 && col != 1)
                        Check(col == 0 ? bounds.Left < -960 : bounds.Right > 960, "negative horizontal margin allows intentional out-of-frame placement");
                    if (my < 0 && row != 1)
                        Check(row == 0 ? bounds.Top < -540 : bounds.Bottom > 540, "negative vertical margin allows intentional out-of-frame placement");
                }
            }
        }
        Console.WriteLine("PASS: 180 signed/zero/positive margin placements, text and voice, anchor ON/OFF, all nine directions");

        vm.AnchorPointBasis = false;
        var text = (TextItem)Select(false);
        text.X.AddToEachValues(37);
        text.Y.AddToEachValues(-22);
        Check(vm.TrySetMargins("-40", "-60"), "negative input accepted for axes");
        Check(vm.Align(0, null) && text.Y.GetValue(0, 90, 30) == -22, "negative margin X-only preserves Y");
        var xBefore = text.X.GetValue(0, 90, 30);
        Check(vm.Align(null, 2) && text.X.GetValue(0, 90, 30) == xBefore, "negative margin Y-only preserves X");

        var view = new AlignToolView { DataContext = vm };
        view.Measure(new System.Windows.Size(180, 360));
        view.Arrange(new Rect(0, 0, 180, 360));
        ((TextBox)view.FindName("HorizontalMarginBox")).Text = "-40";
        ((TextBox)view.FindName("VerticalMarginBox")).Text = "-60";
        var button = (Button)((UniformGrid)view.FindName("PlacementGrid")).Children[8];
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Check(vm.Status.Contains("整列しました") && vm.HorizontalMargin == -40 && vm.VerticalMargin == -60,
            "actual panel click accepts both negative margin fields");
        var uiBounds = raster.Bounds(text);
        Check(Math.Abs(uiBounds.Right - 1000) <= 2 && Math.Abs(uiBounds.Bottom - 600) <= 2,
            "panel click applies negative offsets instead of clamping to zero");

        foreach (var invalid in new[] { "NaN", "Infinity", "-Infinity", "abc", "" })
        {
            Check(!vm.TrySetMargins(invalid, "-60") && vm.HorizontalMargin == -40, "invalid horizontal margin leaves settings unchanged");
            Check(!vm.TrySetMargins("-40", invalid) && vm.VerticalMargin == -60, "invalid vertical margin leaves settings unchanged");
        }
        Check(vm.TrySetMargins(Input(-12.5), Input(-35.25)), "negative decimal margins accepted");
        Check(vm.Align(2, 2), "negative decimal margins align");
        var fractional = raster.Bounds(text);
        Check(Math.Abs(fractional.Right - 972.5) <= 2 && Math.Abs(fractional.Bottom - 575.25) <= 2,
            "negative fractional margin geometry");
        var oldX = text.X.GetValue(0, 90, 30);
        vm.HorizontalMargin = 960;
        Check(!vm.Align(2, 2) && text.X.GetValue(0, 90, 30) == oldX, "positive half-width margin still rejected without movement");
        vm.HorizontalMargin = double.NegativeInfinity;
        Check(!vm.Align(2, 2) && text.X.GetValue(0, 90, 30) == oldX, "nonfinite property value still rejected without movement");

        var voiceItem = Select(true);
        text = new TextItem { Text = "混在選択", Font = "Yu Gothic", Length = 90 };
        timeline.Items = ImmutableList.Create<IItem>(text, voiceItem);
        timeline.SelectedItems = timeline.Items;
        vm.HorizontalMargin = -40;
        vm.VerticalMargin = -60;
        undo.Clear();
        undo.Subscribe(timeline);
        Check(vm.Align(2, 2), "negative margins mixed text/voice batch");
        raster.CheckPixels(text, true, true, -40, -60);
        raster.CheckPixels(voiceItem, true, true, -40, -60);
        var aligned = text.X.GetValue(0, 90, 30);
        undo.UndoAsync().GetAwaiter().GetResult();
        Check(text.X.GetValue(0, 90, 30) == 0 && ((VoiceItem)voiceItem).JimakuVisibility == JimakuVisibility.UseCharacterSetting,
            "one undo restores signed-margin batch and voice inheritance");
        undo.RedoAsync().GetAwaiter().GetResult();
        Check(text.X.GetValue(0, 90, 30) == aligned, "redo reapplies signed-margin batch");
        Console.WriteLine("PASS: signed margin axes, panel input/click, fractions, invalid values, mixed selection and undo/redo");
    }
}
