using System.Collections.Immutable;
using System.Numerics;
using System.Windows;
using Vortice.Direct2D1;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Effects;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.Settings;
using FrameTime = YukkuriMovieMaker.Player.Video.FrameTime;

namespace YmmTextAlign;

internal sealed class RenderedItemBounds : IDisposable
{
    private readonly GraphicsDevices devices;
    private readonly IGraphicsDevicesAndContext context;

    internal RenderedItemBounds(GraphicsDevices devices)
    {
        this.devices = devices;
        context = devices.CreateContext();
    }

    internal Session CreateSession(PreparedItem prepared, int frame, Timeline timeline, Scenes scenes) =>
        new(devices, context, prepared, frame, timeline, scenes);

    public void Dispose()
    {
        // Sources return decoded files to a path-based cache when disposed.
        // Do not keep files open or reuse stale content after an overwrite.
        try { context.Dispose(); }
        finally { devices.CacheProvider.Clear(); }
    }

    internal sealed class Session : IDisposable
    {
        private readonly IGraphicsDevicesAndContext context;
        private readonly IVideoItem video;
        private readonly TimelineItemSourceDescription description;
        private readonly TimelineItemSourceDescription? faceDescription;
        private readonly bool measurePixels;
        private readonly double opacity;
        private (double X, double Y, double OffsetX, double OffsetY, Rect Result)? lastMeasurement;
        private readonly int frame;
        private readonly int fps;
        private ISource? source;
        private readonly List<OutputChain> chains = new();
        private Point? previousPosition;
        private Rect? previousBounds;
        private Rect? referenceBounds;
        internal bool HasPositionDependentGeometry { get; private set; }

        internal Session(IGraphicsDevices devices, IGraphicsDevicesAndContext context, PreparedItem prepared,
            int frame, Timeline timeline, Scenes scenes)
        {
            video = prepared.Video;
            measurePixels = prepared.TextSettings is null;
            if (video.IsClippingWithObjectAbove)
                throw new NotSupportedException("上のオブジェクトでクリッピングする設定は未対応です");
            if (prepared.TextSettings is { } text)
            {
                if (string.IsNullOrWhiteSpace(text.Text))
                    throw new InvalidOperationException("空のテキストは整列できません");
                if (text.IsDevidedPerCharacter || text.DisplayInterval != 0 || text.HideInterval != 0)
                    throw new NotSupportedException("一文字ずつ表示・個別文字描画は未対応です");
            }

            this.context = context;
            this.frame = frame;
            fps = timeline.VideoInfo.FPS;
            opacity = 1;
            if (measurePixels)
            {
                var fadeIn = video.FadeIn > 0 ? Math.Min(1, (double)frame / fps / video.FadeIn) : 1;
                var fadeOut = video.FadeOut > 0 ? Math.Min(1, (double)(video.Length - frame) / fps / video.FadeOut) : 1;
                opacity = Value(video.Opacity) / 100 * Math.Min(fadeIn, fadeOut);
            }
            // A single clone and processor chain keep random/stateful effects
            // consistent while measuring candidate positions at the same frame.
            var scene = new Scene(timeline, scenes, Array.Empty<Guid>());
            var absoluteFrame = video.Frame + frame;
            var timelineDescription = new TimelineSourceDescription(
                new System.Drawing.Size(timeline.VideoInfo.Width, timeline.VideoInfo.Height),
                new FrameTime(absoluteFrame, fps), new FrameTime(Math.Max(timeline.Length, video.Frame + video.Length), fps),
                fps, TimelineSourceUsage.Paused, scene.ID, scene.AllScenesWithParentScenesInfo);
            description = new TimelineItemSourceDescription(timelineDescription, frame, video.Length, video.Layer);
            try
            {
                source = video.CreateVideoSource(devices, scene);
                var faceEffects = ImmutableList<IVideoEffect>.Empty;
                if (video is TachieItem portrait)
                {
                    var face = PortraitFrame.Configure(source, portrait, timeline, absoluteFrame);
                    faceEffects = face.Effects;
                    if (face.Face is { } active)
                        faceDescription = new TimelineItemSourceDescription(timelineDescription,
                            absoluteFrame - active.Frame, active.Length, video.Layer);
                }
                source.Update(description);
                foreach (var output in source.Outputs)
                {
                    if (output.TimeOffset != TimeSpan.Zero || output.DurationOffset != TimeSpan.Zero)
                        throw new NotSupportedException("出力ごとに時間が変わる描画は未対応です");
                    var chain = new OutputChain(output);
                    chains.Add(chain);
                    // Keep effect identity for effects whose random seed uses the
                    // model object. Separate processors read settings through the
                    // public contract; no effect settings are edited here.
                    foreach (var effect in prepared.Effects.Where(e => e.IsEnabled))
                        chain.Processors.Add(effect.CreateVideoEffect(context));
                    chain.ItemEffectCount = chain.Processors.Count;
                    foreach (var effect in faceEffects.Where(e => e.IsEnabled))
                        chain.Processors.Add(effect.CreateVideoEffect(context));
                }
            }
            catch { Dispose(); throw; }
        }

        internal Rect Measure(double x, double y) => MeasureWithOffset(x, y, 0, 0);

        internal Rect MeasureWithOffset(double x, double y, double offsetX, double offsetY)
        {
            // The solver often checks the same candidate again. Avoid a second
            // GPU readback for that exact position within this one frame.
            if (lastMeasurement is { } last && last.X == x && last.Y == y &&
                last.OffsetX == offsetX && last.OffsetY == offsetY)
                return last.Result;
            lastMeasurement = null;
            var positionChanged = previousPosition.HasValue && previousPosition.Value != new Point(x, y);
            previousPosition = new Point(x, y);
            video.X.AddToEachValues(x - Value(video.X));
            video.Y.AddToEachValues(y - Value(video.Y));
            var zoom = Value(video.Zoom) / 100;
            var rotation = Value(video.Rotation);
            var z = Value(video.Z);
            if (!double.IsFinite(zoom) || zoom == 0 || !double.IsFinite(rotation) || !double.IsFinite(z))
                throw new InvalidOperationException("拡大率・回転・Z座標が無効です");
            var bounds = Rect.Empty;
            var visible = Rect.Empty;
            for (var i = 0; i < chains.Count; i++)
            {
                var chain = chains[i];
                var output = chain.Output;
                var drawing = new DrawDescription(new Vector3((float)Value(video.X), (float)Value(video.Y), (float)z)
                    + new Vector3(output.DrawingOffset, 0), output.Center, new Vector2((float)zoom),
                    new Vector3(0, 0, (float)rotation), Matrix4x4.Identity,
                    (Vortice.Direct2D1.InterpolationMode)SettingsBase<YMMSettings>.Default.GetZoomMode(),
                    opacity, video.IsInverted, ImmutableList<VideoEffectController>.Empty);
                var image = output.Output;
                // The offset belongs to the item, before any active face effects.
                for (var p = 0; p <= chain.Processors.Count; p++)
                {
                    if (p == chain.ItemEffectCount)
                        drawing = drawing with { Draw = drawing.Draw + new Vector3((float)offsetX, (float)offsetY, 0) };
                    if (p == chain.Processors.Count) break;
                    var processor = chain.Processors[p];
                    var timing = p < chain.ItemEffectCount ? description : faceDescription!;
                    processor.SetInput(image);
                    drawing = processor.Update(new EffectDescription(timing, drawing, i, chains.Count, 0, 0));
                    image = processor.Output;
                }
                if (positionChanged && chain.PreviousZoom.HasValue &&
                    Vector2.Distance(chain.PreviousZoom.Value, drawing.Zoom) > 0.00001f)
                    HasPositionDependentGeometry = true;
                chain.PreviousZoom = drawing.Zoom;
                if (!float.IsFinite(drawing.Zoom.X) || !float.IsFinite(drawing.Zoom.Y) ||
                    Math.Abs(drawing.Zoom.X) < 0.000001f || Math.Abs(drawing.Zoom.Y) < 0.000001f)
                    throw new InvalidOperationException("エフェクトにより拡大率がゼロになるため、座標だけでは整列できません");
                output.DrawingEffect.SetInput(image);
                output.DrawingEffect.Update(new EffectDescription(description, drawing, i, chains.Count, 0, 0));
                var rendered = context.DeviceContext.GetImageLocalBounds(output.DrawingEffect.Output);
                if (!float.IsFinite(rendered.Left) || !float.IsFinite(rendered.Top) ||
                    !float.IsFinite(rendered.Right) || !float.IsFinite(rendered.Bottom))
                    throw new InvalidOperationException("エフェクト適用後の描画範囲が有限ではありません");
                if (rendered.Right <= rendered.Left || rendered.Bottom <= rendered.Top) continue;
                var extent = new Rect(rendered.Left, rendered.Top,
                    (double)rendered.Right - rendered.Left, (double)rendered.Bottom - rendered.Top);
                bounds.Union(extent);
                if (measurePixels)
                    visible.Union(VisiblePixels.Measure(context.DeviceContext, output.DrawingEffect.Output, extent));
            }
            // Detect resizing on continuous geometry, not the rounded pixel
            // extent, which can vary by 1px with a fractional translation.
            if (positionChanged && previousBounds.HasValue &&
                (Math.Abs(previousBounds.Value.Width - bounds.Width) > 0.01 || Math.Abs(previousBounds.Value.Height - bounds.Height) > 0.01))
                HasPositionDependentGeometry = true;
            if (bounds.IsEmpty || measurePixels && visible.IsEmpty)
                throw new InvalidOperationException("このフレームに描画される内容がありません。素材と再生位置を確認してください");
            previousBounds = bounds;
            referenceBounds ??= bounds;
            // A position-dependent resize can approach a zero-width image at
            // the frame edge. Bounds alone must not accept that disappearing
            // text as an alignment solution. Leave tiny original text alone.
            if (HasPositionDependentGeometry &&
                (referenceBounds.Value.Width >= 1 && bounds.Width < 1 ||
                 referenceBounds.Value.Height >= 1 && bounds.Height < 1))
                throw new InvalidOperationException("位置の変更で1px未満に縮小されるため、座標だけでは整列できません");
            if (!measurePixels) bounds.Inflate(1, 1);
            var result = measurePixels ? visible : bounds;
            lastMeasurement = (x, y, offsetX, offsetY, result);
            return result;
        }

        private double Value(Animation animation) => animation.GetValue(frame, video.Length, fps);
        public void Dispose()
        {
            foreach (var chain in chains)
            {
                chain.Output.DrawingEffect.ClearInput();
                for (var i = chain.Processors.Count - 1; i >= 0; i--)
                { chain.Processors[i].ClearInput(); chain.Processors[i].Dispose(); }
            }
            chains.Clear();
            source?.Dispose();
            source = null;
        }
        private sealed class OutputChain(ISourceOutput output)
        {
            internal ISourceOutput Output { get; } = output;
            internal List<IVideoEffectProcessor> Processors { get; } = new();
            internal int ItemEffectCount { get; set; }
            internal Vector2? PreviousZoom { get; set; }
        }
    }
}
