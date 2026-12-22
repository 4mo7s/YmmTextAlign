using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project.Items;

namespace YmmTextAlign;

public sealed class AlignToolViewModel : IToolViewModel, ITimelineToolViewModel, INotifyPropertyChanged, IDisposable
{
    private TimelineToolInfo? info;
    private GraphicsDevices? devices;
    private bool anchorPointBasis;
    private bool changeTextAlignment;
    private double horizontalMargin = 80;
    private double verticalMargin = 80;
    private const string SelectionHint = "テキスト・ボイス・図形・画像・立ち絵・動画を選択してください";
    private string status = SelectionHint;

    public string Title { get; } = $"テキスト整列 v{typeof(AlignToolViewModel).Assembly.GetName().Version!.ToString(2)}";
    public bool CanSuspend => true;
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<CreateNewToolViewRequestedEventArgs>? CreateNewToolViewRequested { add { } remove { } }
    public bool AnchorPointBasis { get => anchorPointBasis; set { anchorPointBasis = value; Notify(); } }
    public bool ChangeTextAlignment { get => changeTextAlignment; set { changeTextAlignment = value; Notify(); } }
    public double HorizontalMargin { get => horizontalMargin; set { horizontalMargin = value; Notify(); } }
    public double VerticalMargin { get => verticalMargin; set { verticalMargin = value; Notify(); } }
    public string Status { get => status; private set { status = value; Notify(); } }

    public void SetTimelineToolInfo(TimelineToolInfo toolInfo)
    {
        info = toolInfo;
        Status = SelectionHint;
    }
    public ToolState SaveState() => new() { Title = Title };
    public void LoadState(ToolState stateData) { }
    public void ReportFailure(Exception exception) => Status = $"整列に失敗しました: {exception.GetBaseException().Message}";

    // YMM4 disposes the tool view model on close or suspension.
    public void Dispose()
    {
        info = null;
        ReleaseDevices();
    }

    private void ReleaseDevices()
    {
        var current = devices;
        devices = null;
        current?.Dispose();
    }

    public bool TrySetMargins(string horizontal, string vertical)
    {
        if (!double.TryParse(horizontal, NumberStyles.Float, CultureInfo.CurrentCulture, out var x) ||
            !double.TryParse(vertical, NumberStyles.Float, CultureInfo.CurrentCulture, out var y) ||
            !double.IsFinite(x) || !double.IsFinite(y))
        { Status = "余白は有効な数値で指定してください（マイナス値も使用できます）"; return false; }
        HorizontalMargin = x;
        VerticalMargin = y;
        return true;
    }

    // A null axis is left untouched, including its animation values.
    public bool Align(int? horizontal, int? vertical)
    {
        if (info is null) { Status = "タイムラインがありません"; return false; }
        if (horizontal is null && vertical is null) return false;
        if (horizontal is < 0 or > 2 || vertical is < 0 or > 2)
        { Status = "整列方向が無効です"; return false; }

        var timeline = info.Timeline;
        if (!double.IsFinite(HorizontalMargin) || !double.IsFinite(VerticalMargin) ||
            HorizontalMargin >= timeline.VideoInfo.Width / 2.0 ||
            VerticalMargin >= timeline.VideoInfo.Height / 2.0)
        { Status = "余白は画面の幅・高さの半分未満の数値にしてください（マイナス可）"; return false; }
        var selected = timeline.SelectedItems.OfType<IVideoItem>().Where(AlignmentTarget.CanAlign).ToArray();
        if (selected.Length == 0)
        {
            Status = timeline.SelectedItems.Any(i => i is TachieFaceItem)
                ? "立ち絵を移動するには、立ち絵本体を選択してください"
                : "ロックされていない" + SelectionHint;
            return false;
        }

        var plans = new List<Placement>();
        var skipped = new List<string>();
        var resetDevices = false;
        try
        {
            // The device is expensive to create. Only the panel owns it.
            // Contexts, decoded media and measurements last for one click.
            using var renderer = new RenderedItemBounds(devices ??= new GraphicsDevices());
            foreach (var item in selected)
            {
                try
                {
                    var frame = timeline.CurrentFrame >= item.Frame && timeline.CurrentFrame < item.Frame + item.Length
                        ? timeline.CurrentFrame - item.Frame : 0;
                    var fps = timeline.VideoInfo.FPS;
                    var target = new AlignmentTarget(item);
                    var x = target.X(frame, fps);
                    var y = target.Y(frame, fps);
                    using var prepared = target.Prepare(ChangeTextAlignment ? horizontal : null);
                    using var session = renderer.CreateSession(prepared, frame, timeline, info.Scenes);
                    var offset = prepared.Effects.LastOrDefault() as AlignmentOffsetEffect;
                    if (offset is { IsEnabled: true })
                    {
                        plans.Add(OffsetPlacement(offset, false));
                        continue;
                    }
                    System.Windows.Point position;
                    try
                    {
                        // Non-anchor solves already start at the current position.
                        if (AnchorPointBasis) session.Measure(x, y);
                        position = RenderedPlacement.Solve(session.Measure, x, y, horizontal, vertical,
                            timeline.VideoInfo.Width, timeline.VideoInfo.Height, HorizontalMargin, VerticalMargin, AnchorPointBasis);
                    }
                    catch (Exception) when (session.HasPositionDependentGeometry)
                    {
                        plans.Add(OffsetPlacement(new AlignmentOffsetEffect(), true));
                        continue;
                    }
                    var dx = horizontal.HasValue ? position.X - x : 0;
                    var dy = vertical.HasValue ? position.Y - y : 0;
                    if (!double.IsFinite(dx) || !double.IsFinite(dy))
                        throw new InvalidOperationException("座標が無効です");
                    plans.Add(new Placement(target, prepared.TextSettings, dx, dy, null, false));

                    Placement OffsetPlacement(AlignmentOffsetEffect correction, bool append)
                    {
                        var currentX = x + (append ? 0 : correction.X.GetValue(frame, item.Length, fps));
                        var currentY = y + (append ? 0 : correction.Y.GetValue(frame, item.Length, fps));
                        // Correct after the item's own effects, before face effects.
                        // An existing correction is already in the measured chain.
                        var corrected = RenderedPlacement.Solve((cx, cy) => session.MeasureWithOffset(x, y, cx - currentX, cy - currentY),
                            currentX, currentY, horizontal, vertical, timeline.VideoInfo.Width, timeline.VideoInfo.Height,
                            HorizontalMargin, VerticalMargin, AnchorPointBasis);
                        var dx = horizontal.HasValue ? corrected.X - currentX : 0;
                        var dy = vertical.HasValue ? corrected.Y - currentY : 0;
                        if (!double.IsFinite(dx) || !double.IsFinite(dy) ||
                            Math.Abs(correction.X.GetValue(frame, item.Length, fps) + dx) > 100000 ||
                            Math.Abs(correction.Y.GetValue(frame, item.Length, fps) + dy) > 100000)
                            throw new InvalidOperationException("位置補正が設定可能な範囲を超えました");
                        return new Placement(target, prepared.TextSettings, dx, dy, correction, append);
                    }
                }
                catch (Exception ex)
                {
                    var cause = ex.GetBaseException();
                    skipped.Add(cause.Message);
                    // A single faulty source should not cancel the other placements.
                    resetDevices |= cause is SharpGen.Runtime.SharpGenException;
                }
            }
        }
        catch (Exception ex)
        {
            resetDevices = true;
            Status = $"描画の準備に失敗しました: {ex.GetBaseException().Message}";
            return false;
        }
        finally
        {
            // Release only after the click's contexts and sources are gone.
            if (resetDevices) ReleaseDevices();
        }
        if (plans.Count == 0)
        {
            Status = $"変更しませんでした: {string.Join(" / ", skipped.Distinct())}";
            return false;
        }

        info.UndoRedoManager.Record();
        foreach (var plan in plans)
        {
            plan.Target.Apply(plan.TextSettings, plan.Offset is null ? plan.Dx : 0, plan.Offset is null ? plan.Dy : 0,
                horizontal.HasValue, vertical.HasValue);
            if (plan.Offset is not null)
            {
                if (plan.AppendOffset) plan.Target.AppendOffset(plan.Offset);
                if (horizontal.HasValue) plan.Offset.X.AddToEachValues(plan.Dx);
                if (vertical.HasValue) plan.Offset.Y.AddToEachValues(plan.Dy);
            }
        }
        info.UndoRedoManager.Record();
        Status = skipped.Count == 0 ? $"{plans.Count}件を{(AnchorPointBasis ? "アンカーポイント" : "外形")}基準で整列しました"
            : $"{plans.Count}件を整列、{skipped.Count}件は変更なし: {string.Join(" / ", skipped.Distinct())}";
        if (plans.Any(p => p.Offset is not null)) Status += "（位置補正エフェクトを使用）";
        return true;
    }

    private sealed record Placement(AlignmentTarget Target, TextItem? TextSettings, double Dx, double Dy,
        AlignmentOffsetEffect? Offset, bool AppendOffset);
    private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
