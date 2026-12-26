using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BigDrawer.Controls;

/// <summary>
/// 生成 Apple / Figma 风格的 G² 连续曲率圆角（Squircle / Superellipse）矢量路径。
/// 在正圆角与直边之间引入平滑曲率过渡，避免普通圆弧在切点处的生硬折感；
/// 当宽高均等于直径（圆形/胶囊端点）时自动收敛为精确圆弧。
/// </summary>
public static class SquircleGeometry
{
    private const double CornerExpansion = 1.52;
    private const double KApex = 0.2928932188;      // 1 - 1/sqrt(2)
    private const double KCircleHandle = 0.2652164898; // (4/3)*tan(pi/16)
    private const double InvSqrt2 = 0.7071067812;

    public static StreamGeometry Create(double width, double height, double radius, double inset = 0)
    {
        var x = inset;
        var y = inset;
        var w = width - inset * 2.0;
        var h = height - inset * 2.0;

        var geo = new StreamGeometry();
        if (w <= 0 || h <= 0)
        {
            geo.Freeze();
            return geo;
        }

        var r = Math.Max(0.0, Math.Min(radius - inset, Math.Min(w, h) / 2.0));
        using (var ctx = geo.Open())
        {
            if (r <= 0.1)
            {
                ctx.BeginFigure(new Point(x, y), isFilled: true, isClosed: true);
                ctx.LineTo(new Point(x + w, y), isStroked: true, isSmoothJoin: false);
                ctx.LineTo(new Point(x + w, y + h), isStroked: true, isSmoothJoin: false);
                ctx.LineTo(new Point(x, y + h), isStroked: true, isSmoothJoin: false);
                geo.Freeze();
                return geo;
            }

            var px = Math.Min(r * CornerExpansion, w / 2.0);
            var py = Math.Min(r * CornerExpansion, h / 2.0);

            var smoothX = Math.Clamp((px / r - 1.0) / 0.52, 0.0, 1.0);
            var smoothY = Math.Clamp((py / r - 1.0) / 0.52, 0.0, 1.0);
            var smoothAvg = (smoothX + smoothY) * 0.5;

            // p0 -> apex 顺时针 45° 段：正圆切线柄长度为 (4/3)*tan(pi/16) = 0.2652165 * r；
            // 平滑 squircle 时适度拉长直边过渡柄至 ~0.56 * px，确保 G² 连续曲率无折角。
            var cEdgeX = px * (KCircleHandle * (1.0 - smoothX) + 0.56 * smoothX);
            var cEdgeY = py * (KCircleHandle * (1.0 - smoothY) + 0.56 * smoothY);
            var hM = r * KCircleHandle * (1.0 + 0.14 * smoothAvg);
            var d = hM * InvSqrt2;
            var apexOffset = r * KApex;

            var l = x;
            var t = y;
            var rr = x + w;
            var b = y + h;

            // 从左上角水平起点顺时针绘制 4 条直边 + 4 组对称三次 Bézier 连续曲率圆角
            ctx.BeginFigure(new Point(l + px, t), isFilled: true, isClosed: true);

            // 顶边
            if (rr - px > l + px + 0.01)
                ctx.LineTo(new Point(rr - px, t), isStroked: true, isSmoothJoin: true);

            // 右上角（顶点 rr - apexOffset, t + apexOffset）
            var trApex = new Point(rr - apexOffset, t + apexOffset);
            ctx.BezierTo(new Point(rr - px + cEdgeX, t), new Point(trApex.X - d, trApex.Y - d), trApex, true, true);
            ctx.BezierTo(new Point(trApex.X + d, trApex.Y + d), new Point(rr, t + py - cEdgeY), new Point(rr, t + py), true, true);

            // 右边
            if (b - py > t + py + 0.01)
                ctx.LineTo(new Point(rr, b - py), isStroked: true, isSmoothJoin: true);

            // 右下角
            var brApex = new Point(rr - apexOffset, b - apexOffset);
            ctx.BezierTo(new Point(rr, b - py + cEdgeY), new Point(brApex.X + d, brApex.Y - d), brApex, true, true);
            ctx.BezierTo(new Point(brApex.X - d, brApex.Y + d), new Point(rr - px + cEdgeX, b), new Point(rr - px, b), true, true);

            // 底边
            if (rr - px > l + px + 0.01)
                ctx.LineTo(new Point(l + px, b), isStroked: true, isSmoothJoin: true);

            // 左下角
            var blApex = new Point(l + apexOffset, b - apexOffset);
            ctx.BezierTo(new Point(l + px - cEdgeX, b), new Point(blApex.X + d, blApex.Y + d), blApex, true, true);
            ctx.BezierTo(new Point(blApex.X - d, blApex.Y - d), new Point(l, b - py + cEdgeY), new Point(l, b - py), true, true);

            // 左边
            if (b - py > t + py + 0.01)
                ctx.LineTo(new Point(l, t + py), isStroked: true, isSmoothJoin: true);

            // 左上角
            var tlApex = new Point(l + apexOffset, t + apexOffset);
            ctx.BezierTo(new Point(l, t + py - cEdgeY), new Point(tlApex.X - d, tlApex.Y + d), tlApex, true, true);
            ctx.BezierTo(new Point(tlApex.X + d, tlApex.Y - d), new Point(l + px - cEdgeX, t), new Point(l + px, t), true, true);
        }

        geo.Freeze();
        return geo;
    }
}

/// <summary>
/// 兼容 Border 属性的连续曲率圆角容器，零额外子元素开销并内置几何缓存。
/// </summary>
public class SquircleBorder : Decorator
{
    public static readonly DependencyProperty BackgroundProperty =
        DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty =
        DependencyProperty.Register(nameof(BorderBrush), typeof(Brush), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderThicknessProperty =
        DependencyProperty.Register(nameof(BorderThickness), typeof(Thickness), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(new Thickness(0),
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PaddingProperty =
        DependencyProperty.Register(nameof(Padding), typeof(Thickness), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(new Thickness(0),
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    private double _cachedW = -1;
    private double _cachedH = -1;
    private double _cachedR = -1;
    private double _cachedT = -1;
    private StreamGeometry? _fillGeom;
    private StreamGeometry? _strokeGeom;

    public Brush? Background
    {
        get => (Brush?)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public Brush? BorderBrush
    {
        get => (Brush?)GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public Thickness BorderThickness
    {
        get => (Thickness)GetValue(BorderThicknessProperty);
        set => SetValue(BorderThicknessProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    private double EffectiveRadius => CornerRadius.TopLeft;

    private double EffectiveThickness
    {
        get
        {
            var t = BorderThickness;
            return Math.Max(0.0, t.Left);
        }
    }

    private void EnsureGeometries(double width, double height)
    {
        var r = EffectiveRadius;
        var t = EffectiveThickness;
        if (Math.Abs(_cachedW - width) < 0.01
            && Math.Abs(_cachedH - height) < 0.01
            && Math.Abs(_cachedR - r) < 0.01
            && Math.Abs(_cachedT - t) < 0.01
            && _fillGeom != null)
        {
            return;
        }

        _cachedW = width;
        _cachedH = height;
        _cachedR = r;
        _cachedT = t;

        _fillGeom = SquircleGeometry.Create(width, height, r, inset: 0);
        _strokeGeom = t > 0 ? SquircleGeometry.Create(width, height, r, inset: t / 2.0) : null;
    }

    protected override Geometry? GetLayoutClip(Size layoutSlotSize)
    {
        if (!ClipToBounds) return null;
        var w = RenderSize.Width > 0 ? RenderSize.Width : layoutSlotSize.Width;
        var h = RenderSize.Height > 0 ? RenderSize.Height : layoutSlotSize.Height;
        if (w <= 0 || h <= 0) return null;
        EnsureGeometries(w, h);
        return _fillGeom;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var bt = BorderThickness;
        var pd = Padding;
        var horiz = bt.Left + bt.Right + pd.Left + pd.Right;
        var vert = bt.Top + bt.Bottom + pd.Top + pd.Bottom;

        var child = Child;
        if (child == null) return new Size(horiz, vert);

        var childConstraint = new Size(
            double.IsInfinity(constraint.Width) ? double.PositiveInfinity : Math.Max(0.0, constraint.Width - horiz),
            double.IsInfinity(constraint.Height) ? double.PositiveInfinity : Math.Max(0.0, constraint.Height - vert));

        child.Measure(childConstraint);
        var desired = child.DesiredSize;
        return new Size(desired.Width + horiz, desired.Height + vert);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var child = Child;
        if (child != null)
        {
            var bt = BorderThickness;
            var pd = Padding;
            var x = bt.Left + pd.Left;
            var y = bt.Top + pd.Top;
            var w = Math.Max(0.0, arrangeSize.Width - x - bt.Right - pd.Right);
            var h = Math.Max(0.0, arrangeSize.Height - y - bt.Bottom - pd.Bottom);
            child.Arrange(new Rect(x, y, w, h));
        }
        return arrangeSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = RenderSize.Width;
        var h = RenderSize.Height;
        if (w <= 0 || h <= 0) return;

        EnsureGeometries(w, h);

        var bg = Background;
        if (bg != null && _fillGeom != null)
        {
            dc.DrawGeometry(bg, null, _fillGeom);
        }

        var stroke = BorderBrush;
        var thickness = EffectiveThickness;
        if (stroke != null && thickness > 0 && _strokeGeom != null)
        {
            var pen = new Pen(stroke, thickness)
            {
                LineJoin = PenLineJoin.Round,
            };
            pen.Freeze();
            dc.DrawGeometry(null, pen, _strokeGeom);
        }
    }
}
