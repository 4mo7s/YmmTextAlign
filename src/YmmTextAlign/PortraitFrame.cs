using System.Collections.Immutable;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Effects;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;

namespace YmmTextAlign;

internal static class PortraitFrame
{
    // YMM4's TimelineSource supplies these two properties before calling
    // TachieSource.Update. Both the source class and IFaceItem are internal
    // in 4.53.0.1 and 4.56.1.0. Resolve them only on the temporary source,
    // never during plugin loading, and fail this item if the contract changes.
    internal static (IItem? Face, ImmutableList<IVideoEffect> Effects) Configure(
        ISource source, TachieItem portrait, Timeline timeline, int frame)
    {
        var faces = timeline.Items.Where(i => i switch
            {
                TachieFaceItem f => f.Character == portrait.Character,
                VoiceItem v => v.Character == portrait.Character,
                _ => false
            })
            .Where(i => !i.IsHidden && timeline.LayerSettings.IsVisibles[i.Layer] &&
                frame >= i.Frame && frame - i.Frame < i.Length)
            .OrderByDescending(i => i.Layer).ToArray();

        var activeFaces = source.GetType().GetProperty("ActiveFaces");
        var activeVoice = source.GetType().GetProperty("ActiveVoice");
        if (activeFaces?.SetMethod is null || activeVoice?.SetMethod is null ||
            activeVoice.PropertyType != typeof(VoiceItem) ||
            !activeFaces.PropertyType.IsGenericType ||
            activeFaces.PropertyType.GetGenericTypeDefinition() != typeof(IEnumerable<>) ||
            activeFaces.PropertyType.GetGenericArguments()[0] is not { IsInterface: true } faceType ||
            !faceType.IsAssignableFrom(typeof(TachieFaceItem)) || !faceType.IsAssignableFrom(typeof(VoiceItem)))
            throw new NotSupportedException("このYMM4では立ち絵の表情を取得できません");

        var typedFaces = Array.CreateInstance(faceType, faces.Length);
        Array.Copy(faces, typedFaces, faces.Length);
        activeFaces.SetValue(source, typedFaces);
        activeVoice.SetValue(source, faces.OfType<VoiceItem>().FirstOrDefault());

        // Only the top face supplies additional effects, timed relative to
        // its own start. It is never the target of a placement or correction.
        return faces.FirstOrDefault() switch
        {
            TachieFaceItem f => (f, f.TachieFaceEffects),
            VoiceItem v => (v, v.TachieFaceEffects),
            _ => (null, ImmutableList<IVideoEffect>.Empty)
        };
    }
}
