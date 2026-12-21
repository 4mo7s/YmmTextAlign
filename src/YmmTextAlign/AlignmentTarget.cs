using System.Collections.Immutable;
using YukkuriMovieMaker.Plugin.Effects;
using YukkuriMovieMaker.Project.Items;

namespace YmmTextAlign;

// Voice captions use JimakuX/Y. Their effective settings can belong to a
// shared Character, so only the selected item's custom caption is edited.
internal sealed class AlignmentTarget(IVideoItem original)
{
    // Groups, transitions and frame buffers also implement IVideoItem, but
    // their geometry depends on other layers. Only measure standalone sources.
    internal static bool CanAlign(IVideoItem item) => !item.IsLocked &&
        item is TextItem or VoiceItem or ShapeItem or ImageItem or TachieItem or VideoItem;

    internal double X(int frame, int fps) => original.X.GetValue(frame, original.Length, fps);
    internal double Y(int frame, int fps) => original.Y.GetValue(frame, original.Length, fps);

    internal PreparedItem Prepare(int? textColumn)
    {
        if (original is not VoiceItem voice)
        {
            if (original is TachieItem portrait && portrait.Character?.TachieType is null)
                throw new InvalidOperationException("立ち絵のキャラクターと種類を設定してください");
            var clone = (IVideoItem)original.GetClone();
            if (clone is TextItem text && textColumn.HasValue)
                text.BasePoint = TextAlignment.WithHorizontal(text.BasePoint, textColumn.Value);
            return new PreparedItem(clone, clone as TextItem, original.VideoEffects);
        }
        if (voice.Character is null)
            throw new InvalidOperationException("キャラクターが設定されていないボイスアイテムです");
        if (voice.JimakuVisibility == JimakuVisibility.Hidden ||
            voice.JimakuVisibility == JimakuVisibility.UseCharacterSetting && !voice.Character.IsJimakuVisible)
            throw new InvalidOperationException("字幕が非表示のボイスアイテムは整列できません");

        // Verified public host conversion resolves character vs custom settings.
        // Z, decorations and Z-order are not copied by that constructor in 4.53.
        var caption = new TextItem(voice) { Decorations = voice.Decorations };
        if (textColumn.HasValue)
            caption.BasePoint = TextAlignment.WithHorizontal(caption.BasePoint, textColumn.Value);
        caption.Z.CopyFrom(original.Z);
        caption.IsZOrderEnabled = original.IsZOrderEnabled;
        var snapshot = new VoiceItem { Frame = voice.Frame,
            Length = voice.Length, Layer = voice.Layer, JimakuVisibility = JimakuVisibility.Custom };
        snapshot.KeyFrames.CopyFrom(voice.KeyFrames);
        CopyCaption(caption, snapshot);
        snapshot.Serif = voice.Serif;
        snapshot.Decorations = voice.Decorations;
        snapshot.Character = voice.Character;
        // Inherited effects become independent custom effects on commit. Measure
        // those exact instances so random seeds agree with the resulting item.
        var effects = voice.JimakuVisibility == JimakuVisibility.Custom ? original.VideoEffects : caption.VideoEffects;
        return new PreparedItem(snapshot, caption, effects);
    }

    internal void Apply(TextItem? settings, double dx, double dy, bool horizontal, bool vertical)
    {
        if (original is VoiceItem voice && settings is not null)
        {
            if (voice.JimakuVisibility != JimakuVisibility.Custom)
            {
                CopyCaption(settings, voice);
                voice.JimakuVisibility = JimakuVisibility.Custom;
            }
            voice.BasePoint = settings.BasePoint;
        }
        else if (original is TextItem text && settings is not null)
            text.BasePoint = settings.BasePoint;

        // For voice captions the interface now resolves to local JimakuX/Y.
        if (horizontal) original.X.AddToEachValues(dx);
        if (vertical) original.Y.AddToEachValues(dy);
    }

    internal void AppendOffset(AlignmentOffsetEffect effect) => original.VideoEffects = original.VideoEffects.Add(effect);

    private static void CopyCaption(TextItem text, VoiceItem voice)
    {
        voice.JimakuX.CopyFrom(text.X);
        voice.JimakuY.CopyFrom(text.Y);
        voice.JimakuZ.CopyFrom(text.Z);
        voice.JimakuOpacity.CopyFrom(text.Opacity);
        voice.JimakuZoom.CopyFrom(text.Zoom);
        voice.JimakuRotation.CopyFrom(text.Rotation);
        voice.JimakuFadeIn = text.FadeIn;
        voice.JimakuFadeOut = text.FadeOut;
        voice.JimakuBlend = text.Blend;
        voice.JimakuIsInverted = text.IsInverted;
        voice.JimakuIsClippingWithObjectAbove = text.IsClippingWithObjectAbove;
        voice.JimakuIsAlwaysOnTop = text.IsAlwaysOnTop;
        voice.JimakuIsZOrderEnabled = text.IsZOrderEnabled;
        voice.Font = text.Font;
        voice.FontSize.CopyFrom(text.FontSize);
        voice.LineHeight2.CopyFrom(text.LineHeight2);
        voice.LetterSpacing2.CopyFrom(text.LetterSpacing2);
        voice.WordWrap = text.WordWrap;
        voice.MaxWidth.CopyFrom(text.MaxWidth);
        voice.BasePoint = text.BasePoint;
        voice.FontColor = text.FontColor;
        voice.Style = text.Style;
        voice.StyleColor = text.StyleColor;
        voice.Bold = text.Bold;
        voice.Italic = text.Italic;
        voice.Underline = text.Underline;
        voice.Strikethrough = text.Strikethrough;
        voice.IsTrimEndSpace = text.IsTrimEndSpace;
        voice.IsDevidedPerCharacter = text.IsDevidedPerCharacter;
        voice.DisplayInterval = text.DisplayInterval;
        voice.DisplayDirection = text.DisplayDirection;
        voice.HideInterval = text.HideInterval;
        voice.HideDirection = text.HideDirection;
        voice.JimakuVideoEffects = text.VideoEffects;
    }
}

internal sealed record PreparedItem(IVideoItem Video, TextItem? TextSettings, ImmutableList<IVideoEffect> Effects) : IDisposable
{
    public void Dispose()
    {
        // The temporary voice subscribes to the shared character's events.
        if (Video is VoiceItem snapshot) snapshot.Character = null;
    }
}
