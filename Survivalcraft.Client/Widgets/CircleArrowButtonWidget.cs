using Engine.Graphics;

namespace Game.Widgets;

/// <summary>
///     圆形箭头按钮方向。
/// </summary>
public enum ArrowDirection
{
    Left = 0,

    Right = 1
}

/// <summary>
///     半透明玻璃风格圆形方向翻页按钮。
/// </summary>
public class CircleArrowButtonWidget : ButtonWidget
{
    private const float _defaultSize = 56f;

    private const int _capSegments = 8;

    private const int _cornerSegments = 6;

    private readonly BevelledRectangleWidget _circleWidget;

    private readonly ChevronOverlayWidget _chevronWidget;

    private readonly ClickableWidget _clickableWidget;

    public CircleArrowButtonWidget()
    {
        Size = new Vector2(_defaultSize, _defaultSize);
        _circleWidget = new BevelledRectangleWidget
        {
            DirectionalLight = 0f,
            AmbientLight = 1f,
            BevelSize = 1.5f,
            RoundingCount = 12,
            RoundingRadius = _defaultSize * 0.5f,
            ShadowSize = 5f
        };
        _chevronWidget = new ChevronOverlayWidget();
        _clickableWidget = new ClickableWidget { SoundName = "Audio/UI/ButtonClick" };
        Children.Add(_circleWidget);
        Children.Add(_chevronWidget);
        Children.Add(_clickableWidget);
        UpdateVisualState();
    }

    /// <summary>
    ///     获取或设置箭头指向方向。
    /// </summary>
    public ArrowDirection Direction { get => _chevronWidget.Direction; set => _chevronWidget.Direction = value; }

    public override bool IsClicked { get => _clickableWidget.IsClicked; set => _clickableWidget.IsClicked = value; }

    public override bool IsChecked { get => _clickableWidget.IsChecked; set => _clickableWidget.IsChecked = value; }

    public override bool IsAutoCheckingEnabled
    {
        get => _clickableWidget.IsAutoCheckingEnabled;
        set => _clickableWidget.IsAutoCheckingEnabled = value;
    }

    public override string Text { get => string.Empty; set { } }

    public override BitmapFont Font { get => field ?? LabelWidget.BitmapFont; set; } = null!;

    public override Color Color { get; set; } = Color.White;

    public override void Update()
    {
        UpdateVisualState();
    }

    protected override void MeasureOverride(Vector2 parentAvailableSize)
    {
        UpdateVisualState();
        base.MeasureOverride(parentAvailableSize);
    }

    public override void ArrangeOverride()
    {
        base.ArrangeOverride();
        var diameter = MathF.Min(ActualSize.X, ActualSize.Y);
        if (diameter > 0f)
        {
            _circleWidget.RoundingRadius = diameter * 0.5f;
        }
    }

    private void UpdateVisualState()
    {
        var diameter = MathF.Min(ActualSize.X > 0f ? ActualSize.X : Size.X, ActualSize.Y > 0f ? ActualSize.Y : Size.Y);
        if (diameter > 0f)
        {
            _circleWidget.RoundingRadius = diameter * 0.5f;
        }

        if (!IsEnabledGlobal)
        {
            _circleWidget.CenterColor = new Color(20, 24, 32) * 0.25f;
            _circleWidget.BevelColor = Color.White * 0.20f;
            _circleWidget.ShadowColor = Color.Black * 0.14f;
            _chevronWidget.Tint = new Color(220, 226, 235) * 0.30f;
        }
        else if (_clickableWidget.IsPressed)
        {
            _circleWidget.CenterColor = new Color(44, 52, 66) * 0.78f;
            _circleWidget.BevelColor = Color.White * 0.85f;
            _circleWidget.ShadowColor = Color.Black * 0.45f;
            _chevronWidget.Tint = Color.White;
        }
        else
        {
            _circleWidget.CenterColor = new Color(20, 24, 32) * 0.58f;
            _circleWidget.BevelColor = Color.White * 0.50f;
            _circleWidget.ShadowColor = Color.Black * 0.38f;
            _chevronWidget.Tint = new Color(245, 248, 252) * 0.92f;
        }
    }

    private sealed class ChevronOverlayWidget : Widget
    {
        public ChevronOverlayWidget()
        {
            IsHitTestVisible = false;
            IsDrawRequired = true;
        }

        public ArrowDirection Direction { get; set; } = ArrowDirection.Left;

        public Color Tint { get; set; } = new Color(245, 248, 252) * 0.92f;

        public override void Draw(DrawContext dc)
        {
            var batch = dc.PrimitivesRenderer2D.FlatBatch(1, DepthStencilState.None);
            var start = batch.TriangleVertices.Count;
            var size = ActualSize;
            var minSize = MathF.Min(size.X, size.Y);
            var r = 2.4f * minSize / _defaultSize;
            var arm = 0.18f * minSize;
            var sign = Direction == ArrowDirection.Left ? 1f : -1f;
            var s = 1f / MathF.Sqrt(2f);
            var rDiag = r * MathF.Sqrt(2f);

            var tip = new Vector2(size.X * (Direction == ArrowDirection.Left ? 0.39f : 0.61f), size.Y * 0.50f);
            var upper = tip + new Vector2(sign * arm, -arm);
            var lower = tip + new Vector2(sign * arm, arm);

            var p1 = new Vector2(-sign * s, -s) * r;
            var p2 = new Vector2(-sign * s, s) * r;
            var innerTip = tip + new Vector2(sign * rDiag, 0f);
            var m1 = tip + new Vector2(sign * s, -s) * r;
            var m2 = tip + new Vector2(sign * s, s) * r;

            // Emit disjoint geometry so low-alpha states render without endpoint or corner overdraw.
            batch.QueueQuad(upper + p1, upper - p1, innerTip, m1 + p1, 0f, Tint);
            batch.QueueQuad(lower - p2, lower + p2, m2 + p2, innerTip, 0f, Tint);

            batch.QueueTriangle(innerTip, m1 + p1, tip, 0f, Tint);
            batch.QueueTriangle(tip, m1 + p1, tip + p1, 0f, Tint);
            batch.QueueTriangle(innerTip, tip, m2 + p2, 0f, Tint);
            batch.QueueTriangle(tip, tip + p2, m2 + p2, 0f, Tint);

            var cornerStart = MathF.Atan2(p1.Y, p1.X);
            var cornerEnd = Direction == ArrowDirection.Left
                ? cornerStart - MathF.PI * 0.5f
                : cornerStart + MathF.PI * 0.5f;
            QueueArc(batch, tip, r, cornerStart, cornerEnd, _cornerSegments, Tint);

            var upperMid = MathF.Atan2(-s, sign * s);
            QueueArc(batch, upper, r, upperMid - MathF.PI * 0.5f, upperMid + MathF.PI * 0.5f, _capSegments, Tint);

            var lowerMid = MathF.Atan2(s, sign * s);
            QueueArc(batch, lower, r, lowerMid - MathF.PI * 0.5f, lowerMid + MathF.PI * 0.5f, _capSegments, Tint);

            batch.TransformTriangles(GlobalTransform, start);
        }

        private static void QueueArc(
            FlatBatch2D batch,
            Vector2 center,
            float radius,
            float startAngle,
            float endAngle,
            int segments,
            Color color
        )
        {
            var prev = center + new Vector2(MathF.Cos(startAngle), MathF.Sin(startAngle)) * radius;
            for (var i = 1; i <= segments; i++)
            {
                var angle = MathUtils.Lerp(startAngle, endAngle, i / (float)segments);
                var next = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                batch.QueueTriangle(center, prev, next, 0f, color);
                prev = next;
            }
        }
    }
}
