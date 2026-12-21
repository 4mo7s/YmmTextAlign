using System.ComponentModel.DataAnnotations;
using System.Numerics;
using Vortice.Direct2D1;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Effects;

namespace YmmTextAlign;

// Public host effect contract. Kept last so position-dependent sizing effects
// see the original item coordinates, before the alignment translation.
[VideoEffect("テキスト整列・位置補正", ["描画"], [], false, false)]
public sealed class AlignmentOffsetEffect : VideoEffectBase
{
    public override string Label => "テキスト整列・位置補正";
    [Display(Name = "X補正")]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation X { get; } = new(0, -100000, 100000);
    [Display(Name = "Y補正")]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation Y { get; } = new(0, -100000, 100000);

    public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new Processor(this);
    public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription description) => [];
    protected override IEnumerable<IAnimatable> GetAnimatables() => [X, Y];

    private sealed class Processor(AlignmentOffsetEffect effect) : IVideoEffectProcessor
    {
        private ID2D1Image? input;
        public ID2D1Image Output => input ?? throw new InvalidOperationException("位置補正の入力がありません");
        public void SetInput(ID2D1Image? image) => input = image;
        public void ClearInput() => input = null;
        public DrawDescription Update(EffectDescription description)
        {
            var frame = description.ItemPosition.Frame;
            var length = description.ItemDuration.Frame;
            var fps = description.FPS;
            return description.DrawDescription with { Draw = description.DrawDescription.Draw + new Vector3(
                (float)effect.X.GetValue(frame, length, fps), (float)effect.Y.GetValue(frame, length, fps), 0) };
        }
        public void Dispose() => input = null;
    }
}
