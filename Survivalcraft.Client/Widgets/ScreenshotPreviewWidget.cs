using System.Xml.Linq;

using Engine.Graphics;
using Engine.Input;

namespace Game.Widgets;

/// <summary>全视口屏幕截图预览与保存确认组件。</summary>
public class ScreenshotPreviewWidget : CanvasWidget
{
    private const float _horizontalReserve = 40f;

    private const float _verticalReserve = 132f;

    private const float _cornerRadius = 16f;

    private static readonly Color _saveIdleColor = new(36, 138, 60, 155);

    private static readonly Color _savePressedColor = new(50, 175, 78, 215);

    private static readonly Color _discardIdleColor = new(24, 28, 36, 155);

    private static readonly Color _discardPressedColor = new(165, 56, 50, 205);

    private readonly ClickableWidget _discardButton;

    private readonly BevelledRectangleWidget _discardCircle;

    private readonly Action _onClosed;

    private readonly Action<Exception> _onSaveFailed;

    private readonly Action _onSaved;

    private readonly CanvasWidget _photoFrame;

    private readonly RoundedImageWidget _previewImage;

    private Texture2D? _previewTexture;

    private readonly ClickableWidget _saveButton;

    private readonly BevelledRectangleWidget _saveCircle;

    private readonly CapturedScreenshot _screenshot;

    private bool _dismissed;

    public ScreenshotPreviewWidget(
        CapturedScreenshot screenshot,
        Action onSaved,
        Action<Exception> onSaveFailed,
        Action onClosed
    )
    {
        _screenshot = screenshot;
        _onSaved = onSaved;
        _onSaveFailed = onSaveFailed;
        _onClosed = onClosed;

        var node = AssetManager.Get<XElement>("Widgets/ScreenshotPreviewWidget");
        LoadContents(this, node);

        _photoFrame = Children.Find<CanvasWidget>("PhotoFrame")!;
        _saveCircle = Children.Find<BevelledRectangleWidget>("SaveCircle")!;
        _saveButton = Children.Find<ClickableWidget>("SaveButton")!;
        _discardCircle = Children.Find<BevelledRectangleWidget>("DiscardCircle")!;
        _discardButton = Children.Find<ClickableWidget>("DiscardButton")!;

        _previewTexture = Texture2D.Load(screenshot.Image);
        _previewImage = new RoundedImageWidget(_previewTexture, _cornerRadius);
        _photoFrame.Children.Insert(1, _previewImage);

        Children.Find<CanvasWidget>("SaveButtonContainer")!.Children.Add(new IconOverlayWidget(true));
        Children.Find<CanvasWidget>("DiscardButtonContainer")!.Children.Add(new IconOverlayWidget(false));

        UpdatePreviewSize(new Vector2(640f, 360f));
    }

    public override void Update()
    {
        if (_dismissed)
        {
            return;
        }

        _saveCircle.CenterColor = _saveButton.IsPressed ? _savePressedColor : _saveIdleColor;
        _discardCircle.CenterColor = _discardButton.IsPressed ? _discardPressedColor : _discardIdleColor;

        if (_saveButton.IsClicked || Input.IsKeyDownOnce(Key.Enter))
        {
            var screenshot = _screenshot;
            var onSaved = _onSaved;
            var onSaveFailed = _onSaveFailed;
            Dismiss();
            _ = Task.Run(() =>
                {
                    try
                    {
                        ScreenCaptureManager.SavePhoto(screenshot);
                        Dispatcher.Dispatch(onSaved);
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"Error saving screenshot. Reason: {ex.Message}");
                        Dispatcher.Dispatch(() => onSaveFailed(ex));
                    }
                }
            );
            return;
        }

        if (_discardButton.IsClicked || Input.Cancel || Input.Back)
        {
            Dismiss();
        }
    }

    /// <summary>关闭预览组件并释放临时预览纹理。</summary>
    public void Dismiss()
    {
        if (_dismissed)
        {
            return;
        }

        _dismissed = true;
        if (ParentWidget != null)
        {
            Input.Clear();
            ParentWidget.Children.Remove(this);
        }

        _previewTexture?.Dispose();
        _previewTexture = null;
        _onClosed();
    }

    protected override void MeasureOverride(Vector2 parentAvailableSize)
    {
        UpdatePreviewSize(
            new Vector2(
                MathF.Max(160f, parentAvailableSize.X - _horizontalReserve),
                MathF.Max(90f, parentAvailableSize.Y - _verticalReserve)
            )
        );
        base.MeasureOverride(parentAvailableSize);
    }

    private void UpdatePreviewSize(Vector2 maxBounds)
    {
        var imageSize = FitSize(_screenshot.Image.Width, _screenshot.Image.Height, maxBounds.X, maxBounds.Y);
        _previewImage.DesiredImageSize = imageSize;
        _photoFrame.Size = imageSize;
    }

    private static Vector2 FitSize(int imageWidth, int imageHeight, float maxWidth, float maxHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0)
        {
            return new Vector2(maxWidth, maxHeight);
        }

        var scale = MathF.Min(maxWidth / imageWidth, maxHeight / imageHeight);
        return new Vector2(MathF.Round(imageWidth * scale), MathF.Round(imageHeight * scale));
    }

    private sealed class RoundedImageWidget : Widget
    {
        private const int _cornerSegments = 8;

        private readonly float _radius;

        private readonly Texture2D _texture;

        public Vector2 DesiredImageSize { get; set; }

        public RoundedImageWidget(Texture2D texture, float radius)
        {
            _texture = texture;
            _radius = radius;
            IsHitTestVisible = false;
            IsDrawRequired = true;
        }

        protected override void MeasureOverride(Vector2 parentAvailableSize)
        {
            DesiredSize = DesiredImageSize;
        }

        public override void Draw(DrawContext dc)
        {
            var width = ActualSize.X;
            var height = ActualSize.Y;
            if (width <= 0f || height <= 0f)
            {
                return;
            }

            var radius = MathF.Min(_radius, MathF.Min(width, height) * 0.5f);
            var batch = dc.PrimitivesRenderer2D.TexturedBatch(
                _texture,
                false,
                0,
                DepthStencilState.None,
                null,
                null,
                SamplerState.LinearClamp
            );
            var start = batch.TriangleVertices.Count;
            var center = new Vector2(width * 0.5f, height * 0.5f);
            var centerUv = new Vector2(0.5f, 0.5f);

            var points = new Vector2[(_cornerSegments + 1) * 4];
            var index = 0;
            AppendArc(points, ref index, new Vector2(radius, radius), radius, MathF.PI, MathF.PI * 1.5f);
            AppendArc(points, ref index, new Vector2(width - radius, radius), radius, -MathF.PI * 0.5f, 0f);
            AppendArc(points, ref index, new Vector2(width - radius, height - radius), radius, 0f, MathF.PI * 0.5f);
            AppendArc(points, ref index, new Vector2(radius, height - radius), radius, MathF.PI * 0.5f, MathF.PI);

            for (var i = 0; i < points.Length; i++)
            {
                var p1 = points[i];
                var p2 = points[(i + 1) % points.Length];
                batch.QueueTriangle(
                    center,
                    p1,
                    p2,
                    0f,
                    centerUv,
                    new Vector2(p1.X / width, p1.Y / height),
                    new Vector2(p2.X / width, p2.Y / height),
                    Color.White
                );
            }

            batch.TransformTriangles(GlobalTransform, start);
        }

        private static void AppendArc(
            Vector2[] buffer,
            ref int index,
            Vector2 center,
            float radius,
            float startAngle,
            float endAngle
        )
        {
            for (var i = 0; i <= _cornerSegments; i++)
            {
                var angle = MathUtils.Lerp(startAngle, endAngle, i / (float)_cornerSegments);
                buffer[index++] = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            }
        }
    }

    private sealed class IconOverlayWidget : Widget
    {
        private readonly bool _isCheckmark;

        public IconOverlayWidget(bool isCheckmark)
        {
            _isCheckmark = isCheckmark;
            IsHitTestVisible = false;
            IsDrawRequired = true;
        }

        public override void Draw(DrawContext dc)
        {
            var batch = dc.PrimitivesRenderer2D.FlatBatch(1, DepthStencilState.None);
            var start = batch.TriangleVertices.Count;
            var size = ActualSize;
            var color = new Color(245, 248, 252, 255);
            var halfThickness = 2.6f * MathF.Min(size.X, size.Y) / 64f;
            if (_isCheckmark)
            {
                var p1 = new Vector2(size.X * 0.30f, size.Y * 0.52f);
                var p2 = new Vector2(size.X * 0.44f, size.Y * 0.66f);
                var p3 = new Vector2(size.X * 0.72f, size.Y * 0.34f);
                QueueRoundSegment(batch, p1, p2, halfThickness, color);
                QueueRoundSegment(batch, p2, p3, halfThickness, color);
            }
            else
            {
                var a1 = new Vector2(size.X * 0.34f, size.Y * 0.34f);
                var a2 = new Vector2(size.X * 0.66f, size.Y * 0.66f);
                var b1 = new Vector2(size.X * 0.66f, size.Y * 0.34f);
                var b2 = new Vector2(size.X * 0.34f, size.Y * 0.66f);
                QueueRoundSegment(batch, a1, a2, halfThickness, color);
                QueueRoundSegment(batch, b1, b2, halfThickness, color);
            }

            batch.TransformTriangles(GlobalTransform, start);
        }

        private static void QueueRoundSegment(FlatBatch2D batch, Vector2 a, Vector2 b, float halfThickness, Color color)
        {
            var dir = Vector2.Normalize(b - a);
            var perp = new Vector2(-dir.Y, dir.X) * halfThickness;
            batch.QueueQuad(a - perp, a + perp, b + perp, b - perp, 0f, color);
            QueueDisc(batch, a, halfThickness, color);
            QueueDisc(batch, b, halfThickness, color);
        }

        private static void QueueDisc(FlatBatch2D batch, Vector2 center, float radius, Color color)
        {
            const int segments = 10;
            var prev = center + new Vector2(radius, 0f);
            for (var i = 1; i <= segments; i++)
            {
                var angle = i * MathF.Tau / segments;
                var next = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                batch.QueueTriangle(center, prev, next, 0f, color);
                prev = next;
            }
        }
    }
}
