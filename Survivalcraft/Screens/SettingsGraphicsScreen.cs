using System.Globalization;
using System.Xml.Linq;

namespace Game.Screens;

public class SettingsGraphicsScreen : Screen
{
    private readonly SliderWidget _viewAngleSlider;

    private readonly SliderWidget _brightnessSlider;

    public SettingsGraphicsScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/SettingsGraphicsScreen");
        LoadContents(this, node);
        _brightnessSlider = Children.Find<SliderWidget>("BrightnessSlider")!;
        _viewAngleSlider = Children.Find<SliderWidget>("ViewAngleSlider")!;
    }

    public override void Update()
    {
        if (_viewAngleSlider.IsSliding)
        {
            Configuration.ClientConfiguration.Preferences.ViewAngle = _viewAngleSlider.Value;
        }

        if (_brightnessSlider.IsSliding)
        {
            Configuration.ClientConfiguration.SetBrightness(_brightnessSlider.Value);
        }

        _brightnessSlider.Value = Configuration.ClientConfiguration.Preferences.Brightness;
        _brightnessSlider.Text =
            MathUtils.Round(Configuration.ClientConfiguration.Preferences.Brightness * 10f)
                .ToString(CultureInfo.InvariantCulture);
        _viewAngleSlider.Value = Configuration.ClientConfiguration.Preferences.ViewAngle;
        _viewAngleSlider.Text =
            $"{MathUtils.Round(Configuration.ClientConfiguration.Preferences.ViewAngle * 100f)}%";
        if (Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked)
        {
            ScreensManager.SwitchScreen(ScreensManager.PreviousScreen);
        }
    }
}
