using Engine.Graphics;
using Engine.Input;

using Game.Platforms;

namespace Game.Widgets;

public class TextBoxWidget : Widget
{
    public Func<string, int, float, Vector2, float>? CalculateCharacterPosition;

    public Func<int, string, string>? DeleteOneText;

    private double _focusStartTime;

    private bool _hasFocus;

    private float _scroll;

    private Vector2? _size;

    private string _text = string.Empty;

    private TextInputSession? _textInputSession;

    private string _compositionText = string.Empty;

    private int _compositionCaretPosition;

    private int _placeholderLanguageRevision = -1;

    private string _resolvedPlaceholderText = string.Empty;

    private string _sourcePlaceholderText = string.Empty;

    public bool MoveNextFlag;

    public Vector2 Size { get => _size ?? Vector2.Zero; set => _size = value; }

    public string Text
    {
        get => _text;
        set
        {
            var text = value.Length > MaximumLength ? value[..MaximumLength] : value;
            if (text == _text)
            {
                return;
            }

            _text = text;
            CaretPosition = CaretPosition;
            TextChanged?.Invoke(this);
        }
    }

    public int MaximumLength
    {
        get;
        set
        {
            field = MathUtils.Max(value, 0);
            if (Text.Length > field)
            {
                Text = Text.Substring(0, field);
            }
        }
    } = 512;

    public bool IsPassword { get; set; }

    public bool OverwriteMode { get; set; }

    public bool HasFocus
    {
        get => _hasFocus;
        set
        {
            if (value == _hasFocus)
            {
                return;
            }

            _hasFocus = value;
            if (value)
            {
                BeginTextInput();
            }
            else
            {
                EndTextInput();
            }
        }
    }

    public BitmapFont Font { get; set; }

    public float FontScale { get; set; }

    public Vector2 FontSpacing { get; set; }

    public Color Color { get; set; }

    public bool HideText { get; set; }

    /// <summary>
    ///     输入为空时显示的占位提示文本。
    /// </summary>
    public string PlaceholderText
    {
        get
        {
            RefreshPlaceholderText();
            return _resolvedPlaceholderText;
        }
        set
        {
            var next = value ?? string.Empty;
            if (_sourcePlaceholderText == next)
            {
                RefreshPlaceholderText();
                return;
            }

            _sourcePlaceholderText = next;
            _placeholderLanguageRevision = -1;
            RefreshPlaceholderText();
        }
    }

    /// <summary>
    ///     占位提示文本颜色。
    /// </summary>
    public Color PlaceholderColor { get; set; } = new(128, 128, 128);

    /// <summary>
    ///     文本和占位提示的水平对齐方式。
    /// </summary>
    public WidgetAlignment TextAlignment { get; set; } = WidgetAlignment.Center;

    public bool HasDisplayText => _text.Length > 0 || _compositionText.Length > 0;

    public bool TextureLinearFilter { get; set; }

    public int CaretPosition
    {
        get;
        set
        {
            field = MathUtils.Clamp(value, 0, Text.Length);
            _focusStartTime = Time.RealTime;
        }
    }

    public event Action<int, string>? MoveCursor;

    public event Action<TextBoxWidget>? TextChanged;

    public event Action<TextBoxWidget>? Enter;

    public event Action<TextBoxWidget>? Escape;

    public event Action<TextBoxWidget>? FocusLost;


    public TextBoxWidget()
    {
        ClampToBounds = true;
        Color = Color.White;
        TextureLinearFilter = true;
        Font = AssetManager.Get<BitmapFont>("Fonts/Pericles");
        FontScale = 1f;
    }

    private void BeginTextInput()
    {
        ClearPendingTextInput();
        CaretPosition = _text.Length;
        TextInputRectangle? initialRectangle = null;
        if (ActualSize.X > 0f && ActualSize.Y > 0f)
        {
            var displayText = GetDisplayText();
            var textWidth = MeasureDisplayTextWidth(displayText);
            var availableWidth = MathUtils.Max(ActualSize.X - 1f, 0f);
            var displayCaretPosition = CaretPosition + _compositionCaretPosition;
            var caretX = CalculateCaretX(displayText, displayCaretPosition);
            var textOriginX = CalculateTextOriginX(textWidth, availableWidth);
            initialRectangle = CreateTextInputRectangle(MathUtils.Clamp(textOriginX + caretX, 0f, availableWidth));
        }

        _textInputSession?.Dispose();
        _textInputSession = TextInputManager.BeginInput(
            commitText: text =>
            {
                if (!HasFocus)
                {
                    return;
                }

                ClearComposition();
                EnterText(text);
            },
            backspace: () =>
            {
                if (!HasFocus)
                {
                    return;
                }

                ClearComposition();
                DeleteCharacterBeforeCaret();
            },
            updateComposition: composition =>
            {
                if (!HasFocus)
                {
                    return;
                }

                _compositionText = composition.Text;
                _compositionCaretPosition = composition.CaretPosition;
                _focusStartTime = Time.RealTime;
            },
            initialRectangle: initialRectangle
        );
    }

    private void EndTextInput()
    {
        _textInputSession?.Dispose();
        _textInputSession = null;
        ClearComposition();
        FocusLost?.Invoke(this);
    }

    private static void ClearPendingTextInput()
    {
        KeyboardInput.GetInput();
    }

    public override void Update()
    {
        if (HasFocus)
        {
            HandleBackspace();
            var inputString = ReadTextInput();
            if (!string.IsNullOrEmpty(inputString))
            {
                EnterText(inputString);
            }
        }

        // 处理电脑键盘输入时会处理成游戏输入
        if (Input.Click.HasValue)
        {
            var isClicked = HitTestGlobal(Input.Click.Value.Start) == this &&
                            HitTestGlobal(Input.Click.Value.End) == this;
            if (isClicked && HasFocus)
            {
                // 已聚焦时再次点击需要重新唤起输入法
                BeginTextInput();
            }
            else
            {
                HasFocus = isClicked;
            }
        }

        if (!HasFocus)
        {
            return;
        }

        // 处理复制粘贴事件
        if (Input.IsKeyDown(Key.Control))
        {
            if (Input.IsKeyDownOnce(Key.V))
            {
                EnterText(ClipboardManager.ClipboardString);
            }
            else if (!IsPassword && Input.IsKeyDownOnce(Key.C))
            {
                ClipboardManager.ClipboardString = Text;
            }
            else if (!IsPassword && Input.IsKeyDownOnce(Key.X))
            {
                ClipboardManager.ClipboardString = Text;
                Text = string.Empty;
            }
        }

        if (Input.IsKeyDownOnce(Key.Tab))
        {
            MoveNext(ScreensManager.CurrentScreen!.Children);
        }

        if (Input.IsKeyDownRepeat(Key.LeftArrow))
        {
            CaretPosition = MathUtils.Max(0, --CaretPosition);
            MoveCursor?.Invoke(CaretPosition, Text);
        }

        if (Input.IsKeyDownRepeat(Key.RightArrow))
        {
            CaretPosition = MathUtils.Min(Text.Length, ++CaretPosition);
            MoveCursor?.Invoke(CaretPosition, Text);
        }

        if (IsDeletePressed())
        {
            DeleteCharacterAtCaret();
        }

        if (Input.IsKeyDownOnce(Key.Home))
        {
            CaretPosition = 0;
        }

        if (Input.IsKeyDownOnce(Key.End))
        {
            CaretPosition = Text.Length;
        }

        if (Input.IsKeyDownRepeat(Key.UpArrow))
        {
            CaretPosition = 0;
        }

        if (Input.IsKeyDownRepeat(Key.DownArrow))
        {
            CaretPosition = Text.Length;
        }

        if (Input.IsKeyDownRepeat(Key.Enter))
        {
            SubmitText();
        }

        if (Input.IsKeyDownRepeat(Key.Escape))
        {
            CancelText();
        }
    }

    private string ReadTextInput()
    {
        var input = KeyboardInput.GetInput();
        return Input.IsKeyDown(Key.Control) ? string.Empty : input;
    }

    private void HandleBackspace()
    {
        if (!IsBackspacePressed())
        {
            return;
        }

        DeleteCharacterBeforeCaret();
    }

    private bool IsBackspacePressed()
    {
        return KeyboardInput.BackspacePressed || Input.IsKeyDownRepeat(Key.BackSpace);
    }

    private bool IsDeletePressed()
    {
        return KeyboardInput.DeletePressed || Input.IsKeyDownRepeat(Key.Delete);
    }

    private void DeleteCharacterBeforeCaret()
    {
        if (CaretPosition == 0)
        {
            return;
        }

        CaretPosition--;
        if (Text.Length > 0)
        {
            Text = DeleteOneText != null
                ? DeleteOneText(CaretPosition, Text)
                : Text.Remove(CaretPosition, 1);
        }

        if (Text.Length == 0)
        {
            _scroll = 0f;
        }
    }

    private void DeleteCharacterAtCaret()
    {
        if (CaretPosition >= Text.Length)
        {
            return;
        }

        Text = Text.Remove(CaretPosition, 1);
    }

    private void SubmitText()
    {
        Enter?.Invoke(this);
        if (ClientPlatform.Kind is Platform.Android && _compositionText.Length == 0)
        {
            HasFocus = false;
        }
    }

    private void CancelText()
    {
        Escape?.Invoke(this);
    }

    public override void UpdateCeases()
    {
        HasFocus = false;
        base.UpdateCeases();
    }

    public void MoveNext(WidgetsList widgets)
    {
        foreach (var widget in widgets)
        {
            if (widget is TextBoxWidget textBox)
            {
                if (!MoveNextFlag && textBox == this)
                {
                    MoveNextFlag = true;
                }
                else if (MoveNextFlag)
                {
                    textBox.HasFocus = true;
                    HasFocus = false;
                    MoveNextFlag = false;
                }
            }

            if (widget is ContainerWidget container)
            {
                MoveNext(container.Children);
            }
        }
    }

    protected override void MeasureOverride(Vector2 parentAvailableSize)
    {
        IsDrawRequired = true;
        if (_size.HasValue)
        {
            DesiredSize = _size.Value;
            return;
        }

        var displayText = GetDisplayText();
        DesiredSize = Font.MeasureText(
            displayText.Length == 0 ? " " : displayText,
            new Vector2(FontScale),
            FontSpacing
        );

        DesiredSize += new Vector2(1f * FontScale * Font.Scale, 0f);
    }

    public override void Draw(DrawContext dc)
    {
        var color = Color * GlobalColorTransform;
        var displayText = GetDisplayText();
        var textWidth = MeasureDisplayTextWidth(displayText);
        var availableWidth = MathUtils.Max(ActualSize.X - 1f, 0f);
        var caretX = _hasFocus ? CalculateCaretX(displayText, CaretPosition + _compositionCaretPosition) : 0f;

        if (textWidth <= availableWidth)
        {
            _scroll = 0f;
        }
        else
        {
            if (_hasFocus)
            {
                if (caretX - _scroll < 0f)
                {
                    _scroll = MathUtils.Max(caretX, 0f);
                }

                if (caretX - _scroll > availableWidth)
                {
                    _scroll = caretX - availableWidth;
                }
            }

            _scroll = MathUtils.Clamp(_scroll, 0f, MathUtils.Max(textWidth - availableWidth, 0f));
        }

        var textOriginX = CalculateTextOriginX(textWidth, availableWidth);
        var samplerState = TextureLinearFilter ? SamplerState.LinearClamp : SamplerState.PointClamp;
        if (!string.IsNullOrEmpty(displayText) && !HideText)
        {
            var position = new Vector2(textOriginX, ActualSize.Y / 2f);
            var fontBatch2D =
                dc.PrimitivesRenderer2D.FontBatch(Font, 1, DepthStencilState.None, null, null, samplerState);
            var count = fontBatch2D.TriangleVertices.Count;
            fontBatch2D.QueueText(
                displayText,
                position,
                0f,
                color,
                TextAnchor.VerticalCenter,
                new Vector2(FontScale),
                FontSpacing
            );
            fontBatch2D.TransformTriangles(GlobalTransform, count);

            DrawCompositionUnderline(dc, color, displayText, textOriginX);
        }

        var hasVisiblePlaceholder = false;
        var placeholderOriginX = 0f;
        if (!HasDisplayText && !HideText)
        {
            var placeholder = PlaceholderText;
            if (!string.IsNullOrEmpty(placeholder) && ActualSize.X > 0f)
            {
                var fittedPlaceholder = FitPlaceholderText(placeholder, ActualSize.X);
                if (!string.IsNullOrEmpty(fittedPlaceholder))
                {
                    var placeholderWidth = MeasureDisplayTextWidth(fittedPlaceholder);
                    placeholderOriginX = CalculatePlaceholderOriginX(placeholderWidth);
                    var placeholderColor = (_hasFocus ? PlaceholderColor * 0.72f : PlaceholderColor) *
                                           GlobalColorTransform;
                    var fontBatch2D =
                        dc.PrimitivesRenderer2D.FontBatch(Font, 1, DepthStencilState.None, null, null, samplerState);
                    var count = fontBatch2D.TriangleVertices.Count;
                    fontBatch2D.QueueText(
                        fittedPlaceholder,
                        new Vector2(placeholderOriginX, ActualSize.Y / 2f),
                        0f,
                        placeholderColor,
                        TextAnchor.VerticalCenter,
                        new Vector2(FontScale),
                        FontSpacing
                    );
                    fontBatch2D.TransformTriangles(GlobalTransform, count);
                    hasVisiblePlaceholder = true;
                }
            }
        }

        if (!_hasFocus)
        {
            return;
        }

        var caretDrawX = !HasDisplayText && hasVisiblePlaceholder && TextAlignment == WidgetAlignment.Center
            ? MathUtils.Max(placeholderOriginX - 3f, 0f)
            : MathUtils.Clamp(textOriginX + caretX, 0f, availableWidth);
        var v = new Vector2(caretDrawX, ActualSize.Y / 2f);

        UpdateTextInputRectangle(caretDrawX);
        if (!(MathUtils.Remainder(Time.RealTime - _focusStartTime, 0.5) < 0.25))
        {
            return;
        }

        var flatBatch2D = dc.PrimitivesRenderer2D.FlatBatch(1, DepthStencilState.None);
        var count2 = flatBatch2D.TriangleVertices.Count;
        flatBatch2D.QueueQuad(
            v - new Vector2(0f, Font.GlyphHeight / 2f * FontScale * Font.Scale),
            v + new Vector2(1f, Font.GlyphHeight / 2f * FontScale * Font.Scale),
            0f,
            color
        );
        flatBatch2D.TransformTriangles(GlobalTransform, count2);
    }

    public void EnterText(string s)
    {
        if (OverwriteMode)
        {
            if (CaretPosition + s.Length > MaximumLength)
            {
                return;
            }

            if (CaretPosition < _text.Length)
            {
                var text = Text;
                text = text.Remove(CaretPosition, s.Length);
                Text = text.Insert(CaretPosition, s);
            }
            else
            {
                Text = _text + s;
            }

            CaretPosition += s.Length;
        }
        else if (_text.Length + s.Length <= MaximumLength)
        {
            if (CaretPosition < _text.Length)
            {
                Text = Text.Insert(CaretPosition, s);
            }
            else
            {
                Text = _text + s;
            }

            CaretPosition += s.Length;
        }
    }

    private string GetDisplayText()
    {
        var display = string.IsNullOrEmpty(_compositionText) ? Text : Text.Insert(CaretPosition, _compositionText);
        return IsPassword ? new string('*', display.Length) : display;
    }

    private void ClearComposition()
    {
        _compositionText = string.Empty;
        _compositionCaretPosition = 0;
    }

    private float MeasureDisplayTextWidth(string text)
    {
        return string.IsNullOrEmpty(text)
            ? 0f
            : Font.MeasureText(text, new Vector2(FontScale), FontSpacing).X;
    }

    private float CalculateTextOriginX(float textWidth, float availableWidth)
    {
        if (textWidth > availableWidth)
        {
            return -_scroll;
        }

        return TextAlignment switch
        {
            WidgetAlignment.Center => (ActualSize.X - textWidth) * 0.5f,
            WidgetAlignment.Far => MathUtils.Max(ActualSize.X - textWidth - 1f, 0f),
            _ => 0f
        };
    }

    private float CalculatePlaceholderOriginX(float placeholderWidth)
    {
        return TextAlignment switch
        {
            WidgetAlignment.Center => MathUtils.Max((ActualSize.X - placeholderWidth) * 0.5f, 0f),
            WidgetAlignment.Far => MathUtils.Max(ActualSize.X - placeholderWidth, 0f),
            _ => 0f
        };
    }

    private string FitPlaceholderText(string text, float maxWidth)
    {
        if (MeasureDisplayTextWidth(text) <= maxWidth)
        {
            return text;
        }

        const string ellipsis = "...";
        var ellipsisWidth = MeasureDisplayTextWidth(ellipsis);
        var fitWidth = MathUtils.Max(maxWidth - ellipsisWidth, 0f);
        var fittingLength = Font.FitText(fitWidth, text, 0, text.Length, FontScale, FontSpacing.X);
        if (fittingLength <= 0)
        {
            return MeasureDisplayTextWidth(ellipsis) <= maxWidth ? ellipsis : string.Empty;
        }

        return text[..fittingLength].TrimEnd() + ellipsis;
    }

    private void RefreshPlaceholderText()
    {
        var languageRevision = Localization.ClientLanguage.Revision;
        if (_placeholderLanguageRevision == languageRevision)
        {
            return;
        }

        _placeholderLanguageRevision = languageRevision;
        _resolvedPlaceholderText = ResolvePlaceholderText(_sourcePlaceholderText);
    }

    private static string ResolvePlaceholderText(string value)
    {
        if (value.StartsWith('[') && value.EndsWith(']'))
        {
            var parts = value.Substring(1, value.Length - 2).Split([':']);
            if (parts.Length == 3 && parts[0] == "Help")
            {
                return Localization.ClientLanguage.Catalog.GetHelpTopic(parts[1], parts[2]);
            }

            return parts.Length > 1
                ? Localization.ClientLanguage.Catalog.GetContentWidgets(parts[0], parts[1])
                : value;
        }

        return value;
    }

    private void DrawCompositionUnderline(DrawContext dc, Color color, string displayText, float textOriginX)
    {
        if (string.IsNullOrEmpty(_compositionText))
        {
            return;
        }

        var start = Font.CalculateCharacterPosition(
            displayText,
            CaretPosition,
            new Vector2(FontScale),
            FontSpacing
        );
        var end = Font.CalculateCharacterPosition(
            displayText,
            CaretPosition + _compositionText.Length,
            new Vector2(FontScale),
            FontSpacing
        );
        var y = ActualSize.Y / 2f + Font.GlyphHeight * FontScale * Font.Scale / 2f;
        var flatBatch = dc.PrimitivesRenderer2D.FlatBatch(1, DepthStencilState.None);
        var count = flatBatch.LineVertices.Count;
        flatBatch.QueueLine(
            new Vector2(textOriginX + start, y),
            new Vector2(textOriginX + end, y),
            0f,
            color
        );
        flatBatch.TransformLines(GlobalTransform, count);
    }

    private void UpdateTextInputRectangle(float caretDrawX)
    {
        if (!_hasFocus || _textInputSession is null)
        {
            return;
        }

        TextInputManager.SetCursorRectangle(CreateTextInputRectangle(caretDrawX));
    }

    private float CalculateCaretX(string displayText, int displayCaretPosition)
    {
        return CalculateCharacterPosition?.Invoke(
                   displayText,
                   displayCaretPosition,
                   FontScale,
                   FontSpacing
               ) ??
               Font.CalculateCharacterPosition(
                   displayText,
                   displayCaretPosition,
                   new Vector2(FontScale),
                   FontSpacing
               );
    }

    private TextInputRectangle CreateTextInputRectangle(float caretDrawX)
    {
        var localPosition = new Vector2(
            caretDrawX,
            ActualSize.Y / 2f + Font.GlyphHeight * FontScale * Font.Scale / 2f
        );
        var screenPosition = WidgetToScreen(localPosition);
        var windowScale = MathUtils.Max(Window.Scale, 0.0001f);
        return new TextInputRectangle(
            (int)MathF.Round(screenPosition.X / windowScale),
            (int)MathF.Round(screenPosition.Y / windowScale),
            1,
            Math.Max(1, (int)MathF.Round(Font.GlyphHeight * FontScale * Font.Scale / windowScale))
        );
    }
}
