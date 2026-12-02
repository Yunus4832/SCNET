using Engine.Graphics;
using Engine.Media.Images;

using Game.Application;

namespace Game.Screens;

/// <summary>表示捕获在内存中、等待预览确认保存的屏幕截图。</summary>
public sealed record CapturedScreenshot(Image Image, string SuggestedFileName);

public static class ScreenCaptureManager
{
    private static readonly string _screenshotDirectory = ClientApplication.Paths.ScreenCaptures;

    private static bool _captureRequested;

    private static Action<CapturedScreenshot> _successHandler = static _ => { };

    private static Action<Exception> _failureHandler = static _ => { };

    public static void Run()
    {
        if (!_captureRequested)
        {
            return;
        }

        try
        {
            int width;
            int height;
            switch (Configuration.ClientConfiguration.Preferences.ScreenshotSize)
            {
                case ScreenshotSize.ScreenSize:
                {
                    width = MathUtils.Max(Window.ScreenSize.X, Window.ScreenSize.Y);
                    height = MathUtils.Min(Window.ScreenSize.X, Window.ScreenSize.Y);
                    var aspectRatio = width / (float)height;
                    width = MathUtils.Min(width, 2048);
                    height = (int)MathUtils.Round(width / aspectRatio);
                    break;
                }
                case ScreenshotSize.FullHD:
                    width = 1920;
                    height = 1080;
                    break;
                default:
                    width = 1920;
                    height = 1080;
                    break;
            }

            var now = DateTime.Now;
            var fileName =
                $"Survivalcraft {now.Year:D4}-{now.Month:D2}-{now.Day:D2} {now.Hour:D2}-{now.Minute:D2}-{now.Second:D2}.png";
            var screenshot = Capture(width, height, fileName);
            _successHandler.Invoke(screenshot);
            GC.Collect();
        }
        catch (Exception ex)
        {
            Log.Error($"Error capturing screen. Reason: {ex.Message}");
            _failureHandler.Invoke(ex);
        }
        finally
        {
            _captureRequested = false;
            _successHandler = static _ => { };
            _failureHandler = static _ => { };
        }
    }

    public static void CapturePhoto(Action<CapturedScreenshot> success, Action<Exception> failure)
    {
        if (_captureRequested)
        {
            return;
        }

        _captureRequested = true;
        _successHandler = success;
        _failureHandler = failure;
    }

    /// <summary>将预览确认后的截图写入截图目录。</summary>
    public static string SavePhoto(CapturedScreenshot screenshot)
    {
        if (!Storage.DirectoryExists(_screenshotDirectory))
        {
            Storage.CreateDirectory(_screenshotDirectory);
        }

        var path = Storage.CombinePaths(_screenshotDirectory, screenshot.SuggestedFileName);
        using var stream = Storage.OpenFile(path, OpenFileMode.CreateOrOpen);
        Image.Save(screenshot.Image, stream, ImageFormat.Png, false);
        return path;
    }

    private static CapturedScreenshot Capture(int width, int height, string filename)
    {
        var project = ClientApplication.World?.Project;
        if (project is null)
        {
            throw new InvalidOperationException("ClientApplication.World?.Project is not initialized");
        }

        using var renderTarget2D =
            new RenderTarget2D(width, height, 1, ColorFormat.Rgba8888, DepthFormat.Depth24Stencil8);
        var renderTarget = Display.RenderTarget;
        var dictionary = new Dictionary<ComponentGui, bool>();
        var resolutionMode = ResolutionMode.High;
        try
        {
            if (!Configuration.ClientConfiguration.Preferences.ShowGuiInScreenshots)
            {
                foreach (var componentCharacter in project.FindSubsystem<SubsystemCharacters>(true)!
                             .ComponentCharacters)
                {
                    dictionary[componentCharacter.Entity.FindComponent<ComponentGui>(true)!] =
                        componentCharacter.Entity.FindComponent<ComponentGui>(true)!.ControlsContainerWidget.IsVisible;
                    componentCharacter.Entity.FindComponent<ComponentGui>(true)!.ControlsContainerWidget.IsVisible =
                        false;
                }
            }

            resolutionMode = Configuration.ClientConfiguration.Preferences.ResolutionMode;
            Configuration.ClientConfiguration.Preferences.ResolutionMode = ResolutionMode.High;
            Display.RenderTarget = renderTarget2D;
            ScreensManager.Draw();
            if (Configuration.ClientConfiguration.Preferences.ShowLogoInScreenshots)
            {
                var primitivesRenderer2D = new PrimitivesRenderer2D();
                var texture2D = AssetManager.Get<Texture2D>("Textures/Branding/ScreenCaptureOverlay");
                var vector = new Vector2((width - texture2D.Width) / 2, 0f);
                var corner = vector + new Vector2(texture2D.Width, texture2D.Height);
                primitivesRenderer2D.TexturedBatch(texture2D, false, 0, DepthStencilState.None)
                    .QueueQuad(vector, corner, 0f, new Vector2(0f, 0f), new Vector2(1f, 1f), Color.White);
                primitivesRenderer2D.Flush();
            }
        }
        finally
        {
            Display.RenderTarget = renderTarget;
            foreach (var item in dictionary)
            {
                item.Key.ControlsContainerWidget.IsVisible = item.Value;
            }

            Configuration.ClientConfiguration.Preferences.ResolutionMode = resolutionMode;
        }

        var image = new Image(renderTarget2D.Width, renderTarget2D.Height);
        renderTarget2D.GetData(
            image.Pixels,
            0,
            new Rectangle(0, 0, renderTarget2D.Width, renderTarget2D.Height)
        );
        return new CapturedScreenshot(image, filename);
    }
}
