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

    private const float _iconSizeRatio = 0.64f;

    private readonly BevelledRectangleWidget _circleWidget;

    private readonly ClickableWidget _clickableWidget;

    private readonly RectangleWidget _iconWidget;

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
        _iconWidget = new RectangleWidget
        {
            Size = new Vector2(36f, 36f),
            HorizontalAlignment = WidgetAlignment.Center,
            VerticalAlignment = WidgetAlignment.Center,
            IsHitTestVisible = false,
            OutlineColor = Color.Transparent,
            Subtexture = GetArrowSubtexture(ArrowDirection.Left)
        };
        _clickableWidget = new ClickableWidget { SoundName = "Audio/UI/ButtonClick" };
        Children.Add(_circleWidget);
        Children.Add(_iconWidget);
        Children.Add(_clickableWidget);
        UpdateVisualState();
    }

    /// <summary>
    ///     获取或设置箭头指向方向。
    /// </summary>
    public ArrowDirection Direction
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            _iconWidget.Subtexture = GetArrowSubtexture(value);
        }
    } = ArrowDirection.Left;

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
        UpdateMetrics(MathF.Min(ActualSize.X, ActualSize.Y));
    }

    private static Subtexture GetArrowSubtexture(ArrowDirection direction)
    {
        return TextureAtlasManager.GetSubtexture(
            direction == ArrowDirection.Left ? "Textures/Atlas/ChevronLeft" : "Textures/Atlas/ChevronRight"
        );
    }

    private void UpdateMetrics(float diameter)
    {
        if (diameter <= 0f)
        {
            return;
        }

        _circleWidget.RoundingRadius = diameter * 0.5f;
        var iconSize = MathF.Round(diameter * _iconSizeRatio);
        _iconWidget.Size = new Vector2(iconSize, iconSize);
    }

    private void UpdateVisualState()
    {
        var diameter = MathF.Min(ActualSize.X > 0f ? ActualSize.X : Size.X, ActualSize.Y > 0f ? ActualSize.Y : Size.Y);
        UpdateMetrics(diameter);

        if (!IsEnabledGlobal)
        {
            _circleWidget.CenterColor = new Color(20, 24, 32) * 0.25f;
            _circleWidget.BevelColor = Color.White * 0.20f;
            _circleWidget.ShadowColor = Color.Black * 0.14f;
            _iconWidget.FillColor = new Color(220, 226, 235) * 0.30f;
        }
        else if (_clickableWidget.IsPressed)
        {
            _circleWidget.CenterColor = new Color(44, 52, 66) * 0.78f;
            _circleWidget.BevelColor = Color.White * 0.85f;
            _circleWidget.ShadowColor = Color.Black * 0.45f;
            _iconWidget.FillColor = Color.White;
        }
        else
        {
            _circleWidget.CenterColor = new Color(20, 24, 32) * 0.58f;
            _circleWidget.BevelColor = Color.White * 0.50f;
            _circleWidget.ShadowColor = Color.Black * 0.38f;
            _iconWidget.FillColor = new Color(245, 248, 252) * 0.92f;
        }
    }
}
