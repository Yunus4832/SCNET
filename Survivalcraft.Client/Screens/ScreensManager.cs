using Engine.Graphics;

namespace Game.Screens;

public static class ScreensManager
{
    public static Dictionary<string, Screen> Screens = new();

    private static AnimationData? _animationData;

    private static readonly PrimitivesRenderer2D _pr2 = new();

    private const float _debugUiScale = 1f;

    public static ContainerWidget RootWidget
    {
        get => field is not null ? field : throw new InvalidOperationException("RootWidget is not initialized");
        set;
    } = null!;

    public static bool IsAnimating => _animationData != null;

    public static Screen? CurrentScreen { get; set; }

    public static Screen? PreviousScreen { get; set; }

    public static event Action? OnEnterScreen;

    public static T? FindScreen<T>(string name, bool throwIfNull = false) where T : Screen
    {
        Screens.TryGetValue(name, out var value);
        if (value is null && throwIfNull)
        {
            throw new InvalidOperationException("Screen not found");
        }

        return (T?)value;
    }

    public static T? FindScreen<T>() where T : Screen
    {
        return Screens.Values.Where(s => s.GetType() == typeof(T)).Cast<T>().FirstOrDefault();
    }

    public static void AddScreen(string name, Screen screen)
    {
        Screens.Add(name, screen);
    }

    public static string GetCurrentScreenName()
    {
        return CurrentScreen != null ? GetScreenName(CurrentScreen) : string.Empty;
    }

    public static void SwitchScreen(string? name, params object[] parameters)
    {
        SwitchScreen(string.IsNullOrEmpty(name) ? null : FindScreen<Screen>(name), parameters);
    }

    public static void SwitchScreen(Screen? screen, params object[] parameters)
    {
        if (screen == CurrentScreen)
        {
            return;
        }

        if (_animationData != null)
        {
            EndAnimation();
        }

        _animationData = new AnimationData
        {
            NewScreen = screen,
            OldScreen = CurrentScreen,
            Parameters = parameters,
            Speed = CurrentScreen == null ? float.MaxValue : 4f
        };
        if (CurrentScreen != null)
        {
            RootWidget.IsUpdateEnabled = false;
            CurrentScreen.Input.Clear();
        }

        PreviousScreen = CurrentScreen!;
        CurrentScreen = screen;
        UpdateAnimation();
        if (CurrentScreen != null)
        {
            Log.Verbose($"Entered screen \"{GetScreenName(CurrentScreen)}\"");
        }
    }

    public static void Initialize(Screen initialScreen)
    {
        RootWidget = new CanvasWidget();
        RootWidget.WidgetsHierarchyInput = new WidgetInput();
        AddScreen("Loading", initialScreen);
        SwitchScreen("Loading");
    }

    public static void Update()
    {
        if (_animationData != null)
        {
            UpdateAnimation();
        }

        Widget.UpdateWidgetsHierarchy(RootWidget);
    }

    public static void Draw()
    {
        LayoutAndDrawWidgets();
    }

    private static void UpdateAnimation()
    {
        var frameDelta = MathUtils.Min(Time.FrameDuration, 0.1f);
        var factor = _animationData!.Factor;
        _animationData.Factor = MathUtils.Min(_animationData.Factor + _animationData.Speed * frameDelta, 1f);
        if (_animationData.Factor < 0.5f)
        {
            if (_animationData.OldScreen != null)
            {
                var oldOpacity = 2f * (0.5f - _animationData.Factor);
                var scale = 1f;
                _animationData.OldScreen.ColorTransform = new Color(oldOpacity, oldOpacity, oldOpacity, oldOpacity);
                _animationData.OldScreen.RenderTransform =
                    Matrix.CreateTranslation(
                        (0f - _animationData.OldScreen.ActualSize.X) / 2f,
                        (0f - _animationData.OldScreen.ActualSize.Y) / 2f,
                        0f
                    ) *
                    Matrix.CreateScale(scale) *
                    Matrix.CreateTranslation(
                        _animationData.OldScreen.ActualSize.X / 2f,
                        _animationData.OldScreen.ActualSize.Y / 2f,
                        0f
                    );
            }
        }
        else if (factor < 0.5f)
        {
            var animation = _animationData;
            ApplyScreenTransition(animation);
            if (_animationData != animation)
            {
                return;
            }
        }
        else if (_animationData.NewScreen != null)
        {
            var newOpacity = 2f * (_animationData.Factor - 0.5f);
            var scale2 = 1f;
            _animationData.NewScreen.ColorTransform = new Color(newOpacity, newOpacity, newOpacity, newOpacity);
            _animationData.NewScreen.RenderTransform =
                Matrix.CreateTranslation(
                    (0f - _animationData.NewScreen.ActualSize.X) / 2f,
                    (0f - _animationData.NewScreen.ActualSize.Y) / 2f,
                    0f
                ) *
                Matrix.CreateScale(scale2) *
                Matrix.CreateTranslation(
                    _animationData.NewScreen.ActualSize.X / 2f,
                    _animationData.NewScreen.ActualSize.Y / 2f,
                    0f
                );
        }

        if (_animationData.Factor >= 1f)
        {
            EndAnimation();
        }
    }

    private static void EndAnimation()
    {
        var animation = _animationData!;
        if (animation.Factor < 0.5f)
        {
            animation.Factor = 0.5f;
            ApplyScreenTransition(animation);
            if (_animationData != animation)
            {
                return;
            }
        }

        if (_animationData!.NewScreen != null)
        {
            _animationData.NewScreen.ColorTransform = Color.White;
            _animationData.NewScreen.RenderTransform = Matrix.CreateScale(1f);
        }

        _animationData = null;
    }

    private static void ApplyScreenTransition(AnimationData animation)
    {
        if (animation.OldScreen != null)
        {
            animation.OldScreen.Leave();
            RootWidget.Children.Remove(animation.OldScreen);
        }

        if (animation.NewScreen != null)
        {
            RootWidget.Children.Insert(0, animation.NewScreen);
            animation.NewScreen.ColorTransform = Color.Transparent;
            RootWidget.IsUpdateEnabled = true;
            animation.NewScreen.Enter(animation.Parameters);
            OnEnterScreen?.Invoke();
        }
    }

    private static string GetScreenName(Screen screen)
    {
        var key = Screens.FirstOrDefault(kvp => kvp.Value == screen).Key;
        return key ?? string.Empty;
    }

    private static void LayoutAndDrawWidgets()
    {
        if (_animationData != null)
        {
            Display.Clear(Color.Black, 1f, 0);
        }

        var logicalWidth = 850f /
                           MathUtils.Clamp(Configuration.ClientConfiguration.Preferences.UIScale, 0.5f, 1.2f) *
                           _debugUiScale;
        var vector = new Vector2(Display.Viewport.Width, Display.Viewport.Height);
        var uiScale = vector.X / logicalWidth;
        var availableSize = new Vector2(logicalWidth, logicalWidth / vector.X * vector.Y);
        var minimumHeight = logicalWidth * 9f / 16f;
        if (vector.Y / uiScale < minimumHeight)
        {
            uiScale = vector.Y / minimumHeight;
            availableSize = new Vector2(minimumHeight / vector.Y * vector.X, minimumHeight);
        }

        RootWidget.LayoutTransform = Matrix.CreateScale(uiScale, uiScale, 1f);
        if (Configuration.ClientConfiguration.Preferences.UpsideDownLayout)
        {
            RootWidget.LayoutTransform *= new Matrix(-1f, 0f, 0f, 0f, 0f, -1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f);
        }

        Widget.LayoutWidgetsHierarchy(RootWidget, availableSize);
        Widget.DrawWidgetsHierarchy(RootWidget);
    }

    private class AnimationData
    {
        public float Factor;

        public Screen? NewScreen;

        public Screen? OldScreen;

        public object[] Parameters = [];

        public float Speed;
    }
}
