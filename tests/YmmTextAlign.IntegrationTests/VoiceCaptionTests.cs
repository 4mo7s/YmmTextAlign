using System.Collections.Immutable;
using YmmTextAlign;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.UndoRedo;
using HostJson = YukkuriMovieMaker.Json.Json;

internal static partial class Program
{
    private static void RunVoiceCaptions()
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

        VoiceItem SelectVoice(JimakuVisibility mode, bool effects = false)
        {
            var character = new Character { Name = "字幕テスト", Font = "Yu Gothic", IsJimakuVisible = true,
                BasePoint = BasePoint.RightBottom, DisplayInterval = 0, HideInterval = 0, Style = Style.Border };
            character.FontSize.AddToEachValues(100 - character.FontSize.GetValue(0, 90, 30));
            character.X.AddToEachValues(47);
            character.Y.AddToEachValues(-31);
            if (effects) character.JimakuVideoEffects = ImmutableList.Create(
                CenterEffect("Custom", "Custom", true), Effect("ShadowEffect", ("X", 40), ("Y", 30)));
            var voice = new VoiceItem { Character = character, Serif = "字幕の1行目\r\n二行目\r\n三行目", Hatsuon = "じまくてすと",
                Length = 90, JimakuVisibility = mode, Font = "Yu Gothic", BasePoint = BasePoint.LeftTop,
                DisplayInterval = 0, HideInterval = 0, Style = Style.Shadow,
                PlaybackRate = 95, ContentOffset = TimeSpan.FromMilliseconds(200), AdditionalTime = 0.5,
                VoiceFadeIn = 0.1, VoiceFadeOut = 0.2, EchoIsEnabled = true,
                VoiceCache = new byte[] { 1, 2, 3 } };
            voice.FontSize.AddToEachValues(110 - voice.FontSize.GetValue(0, 90, 30));
            voice.Volume.AddToEachValues(16);
            voice.Pan.AddToEachValues(-20);
            voice.TachieFaceEffects = ImmutableList.Create(Effect("GaussianBlurEffect", ("Blur", 3)));
            if (effects) voice.JimakuVideoEffects = ImmutableList.Create(Effect("MarginEffect", ("Right", 25), ("Bottom", 10)));
            timeline.Items = ImmutableList.Create<IItem>(voice);
            timeline.SelectedItems = timeline.Items;
            timeline.CurrentFrame = 0;
            return voice;
        }
        string AudioAndFace(VoiceItem v) => HostJson.GetJsonText(new {
            v.Serif, v.Hatsuon, v.CharacterName, v.Pronounce, v.VoiceParameter, v.VoiceCache, v.FilePath, v.VoiceLength,
            v.Volume, v.Pan, v.PlaybackRate, v.ContentOffset, v.AdditionalTime, v.VoiceFadeIn, v.VoiceFadeOut,
            v.EchoIsEnabled, v.EchoInterval, v.EchoAttenuation, v.AudioEffects, v.TachieFaceParameter, v.TachieFaceEffects,
            v.LipSyncFrames, v.Frame, v.Length, v.Layer, v.KeyFrames
        }, null);
        void PlaceVoice(VoiceItem voice, int? col, int? row)
        {
            var audio = AudioAndFace(voice);
            var character = HostJson.GetJsonText(voice.Character, null);
            var expectedPoint = voice.JimakuVisibility == JimakuVisibility.Custom ? voice.BasePoint : voice.Character.BasePoint;
            Check(vm.Align(col, row), "voice alignment: " + vm.Status);
            raster.CheckPixels(voice, col.HasValue, row.HasValue, 80, 80);
            Check(voice.JimakuVisibility == JimakuVisibility.Custom, "only selected voice uses custom caption after alignment");
            Check(AudioAndFace(voice) == audio, "voice audio, face, timing and cache unchanged");
            Check(HostJson.GetJsonText(voice.Character, null) == character, "shared character settings unchanged");
            Check(!vm.ChangeTextAlignment || !col.HasValue ? voice.BasePoint == expectedPoint :
                VerticalPart(voice.BasePoint) == VerticalPart(expectedPoint), "voice base point follows alignment option");
            if (!vm.AnchorPointBasis)
            {
                var b = raster.Bounds(voice);
                var x = col == 0 ? b.Left + 880 : col == 1 ? (b.Left + b.Right) / 2 : b.Right - 880;
                var y = row == 0 ? b.Top + 460 : row == 1 ? (b.Top + b.Bottom) / 2 : b.Bottom - 460;
                Check(!col.HasValue || Math.Abs(x) <= 2, "voice caption rendered horizontal edge/center");
                Check(!row.HasValue || Math.Abs(y) <= 2, "voice caption rendered vertical edge/center");
            }
        }

        foreach (var mode in new[] { JimakuVisibility.Custom, JimakuVisibility.Visible, JimakuVisibility.UseCharacterSetting })
        foreach (var anchor in new[] { false, true })
        foreach (var internalAlign in new[] { false, true })
        for (var row = 0; row < 3; row++)
        for (var col = 0; col < 3; col++)
        {
            var voice = SelectVoice(mode);
            vm.AnchorPointBasis = anchor;
            vm.ChangeTextAlignment = internalAlign;
            PlaceVoice(voice, col, row);
        }
        Console.WriteLine("PASS: 108 voice multiline placements, three caption modes, both options, all nine directions");
        vm.AnchorPointBasis = false;
        vm.ChangeTextAlignment = false;
        foreach (var mode in new[] { JimakuVisibility.Custom, JimakuVisibility.UseCharacterSetting })
        {
            var voice = SelectVoice(mode, effects: true);
            var effectiveEffects = HostJson.GetJsonText(((IVideoItem)voice).VideoEffects, null);
            var oldY = ((IVideoItem)voice).Y.GetValue(0, 90, 30);
            PlaceVoice(voice, 2, null);
            Check(voice.JimakuY.GetValue(0, 90, 30) == oldY, "voice X-only retains effective Y");
            Check(HostJson.GetJsonText(voice.JimakuVideoEffects, null) == effectiveEffects, "effective caption effects retained on customization");
            var oldX = voice.JimakuX.GetValue(0, 90, 30);
            PlaceVoice(voice, null, 0);
            Check(voice.JimakuX.GetValue(0, 90, 30) == oldX, "voice Y-only retains X");
            if (mode != JimakuVisibility.Custom)
                Check(!ReferenceEquals(voice.JimakuVideoEffects[0], voice.Character.JimakuVideoEffects[0]), "custom effects independent of character");
        }

        var animated = SelectVoice(JimakuVisibility.UseCharacterSetting, effects: true);
        animated.Character.X.BeginEdit();
        animated.Character.X.AnimationType = AnimationType.直線移動;
        animated.Character.X.EndEditAsync().GetAwaiter().GetResult();
        animated.Character.X.Values[0].Value = 20;
        animated.Character.X.Values[1].Value = 120;
        animated.Character.Rotation.AddToEachValues(20);
        animated.Character.Zoom.AddToEachValues(10);
        animated.Character.Z.AddToEachValues(100);
        timeline.CurrentFrame = 40;
        var movement = animated.Character.X.GetValue(89, 90, 30) - animated.Character.X.GetValue(0, 90, 30);
        PlaceVoice(animated, 2, 2);
        Check(Math.Abs(animated.JimakuX.GetValue(89, 90, 30) - animated.JimakuX.GetValue(0, 90, 30) - movement) < 0.001,
            "inherited caption animation shape retained");
        Check(animated.JimakuRotation.GetValue(40, 90, 30) == 20 && animated.JimakuZoom.GetValue(40, 90, 30) == 110 &&
            animated.JimakuZ.GetValue(40, 90, 30) == 100, "caption rotation, zoom and Z preserved");
        Console.WriteLine("PASS: voice caption effects, separate axes, inherited animation, rotation/zoom/Z");

        foreach (var mode in new[] { JimakuVisibility.Hidden, JimakuVisibility.UseCharacterSetting, JimakuVisibility.Custom })
        {
            var voice = SelectVoice(mode);
            if (mode == JimakuVisibility.UseCharacterSetting) voice.Character.IsJimakuVisible = false;
            if (mode == JimakuVisibility.Custom) voice.DisplayInterval = 10;
            var before = HostJson.GetJsonText(voice, null);
            Check(!vm.Align(2, 2), "hidden or unsupported caption rejected");
            Check(HostJson.GetJsonText(voice, null) == before, "failed voice alignment does not customize or mutate item");
        }

        var selectedVoice = SelectVoice(JimakuVisibility.UseCharacterSetting, effects: true);
        var unselectedVoice = new VoiceItem { Character = selectedVoice.Character, Serif = "選択されていない字幕", Length = 90 };
        var text = new TextItem { Text = "テキスト", Font = "Yu Gothic", Length = 90 };
        var locked = new VoiceItem { Character = selectedVoice.Character, Serif = "ロック中", Length = 90, IsLocked = true };
        var hidden = new VoiceItem { Character = selectedVoice.Character, Serif = "非表示", Length = 90, JimakuVisibility = JimakuVisibility.Hidden };
        timeline.Items = ImmutableList.Create<IItem>(selectedVoice, unselectedVoice, text, locked, hidden);
        timeline.SelectedItems = ImmutableList.Create<IItem>(selectedVoice, text, locked, hidden);
        var unselectedBefore = HostJson.GetJsonText(unselectedVoice, null);
        var lockedBefore = HostJson.GetJsonText(locked, null);
        var voiceBefore = HostJson.GetJsonText(selectedVoice, null);
        undo.Clear();
        undo.Subscribe(timeline);
        Check(vm.Align(2, 2) && vm.Status.StartsWith("2件を整列、1件は変更なし"), "mixed text and voice selection skips hidden and locked");
        raster.CheckPixels(selectedVoice, true, true, 80, 80);
        raster.CheckPixels(text, true, true, 80, 80);
        Check(HostJson.GetJsonText(unselectedVoice, null) == unselectedBefore && HostJson.GetJsonText(locked, null) == lockedBefore,
            "unselected same-character and locked captions unchanged");
        var voiceAfter = HostJson.GetJsonText(selectedVoice, null);
        undo.UndoAsync().GetAwaiter().GetResult();
        Check(HostJson.GetJsonText(selectedVoice, null) == voiceBefore && text.X.GetValue(0, 90, 30) == 0,
            "one undo restores text movement, caption inheritance and all custom settings");
        undo.RedoAsync().GetAwaiter().GetResult();
        Check(HostJson.GetJsonText(selectedVoice, null) == voiceAfter, "redo restores custom caption and placement");
        Console.WriteLine("PASS: voice hidden/unsupported rejection, mixed selection, shared character safety, undo/redo");
    }
}
