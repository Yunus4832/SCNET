using System.Xml.Linq;

using Engine.Graphics;

using Game.Application;

namespace Game.Screens;

public class BestiaryDescriptionScreen : Screen
{
    private const string _typeName = nameof(BestiaryDescriptionScreen);

    private readonly LabelWidget _descriptionWidget;

    private readonly ContainerWidget _dropsPanel;

    private int _index;

    private IList<BestiaryCreatureInfo> _infoList = [];

    private readonly ButtonWidget _leftButtonWidget;

    private readonly ModelWidget _modelWidget;

    private readonly LabelWidget _nameWidget;

    private readonly LabelWidget _propertyNames1Widget;

    private readonly LabelWidget _propertyNames2Widget;

    private readonly LabelWidget _propertyValues1Widget;

    private readonly LabelWidget _propertyValues2Widget;

    private readonly ButtonWidget _rightButtonWidget;

    public BestiaryDescriptionScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/BestiaryDescriptionScreen");
        LoadContents(this, node);
        _modelWidget = Children.Find<ModelWidget>("Model")!;
        _nameWidget = Children.Find<LabelWidget>("Name")!;
        _leftButtonWidget = Children.Find<ButtonWidget>("Left")!;
        _rightButtonWidget = Children.Find<ButtonWidget>("Right")!;
        _descriptionWidget = Children.Find<LabelWidget>("Description")!;
        _propertyNames1Widget = Children.Find<LabelWidget>("PropertyNames1")!;
        _propertyValues1Widget = Children.Find<LabelWidget>("PropertyValues1")!;
        _propertyNames2Widget = Children.Find<LabelWidget>("PropertyNames2")!;
        _propertyValues2Widget = Children.Find<LabelWidget>("PropertyValues2")!;
        _dropsPanel = Children.Find<ContainerWidget>("Drops")!;
    }

    public override void Enter(object[] parameters)
    {
        var item = (BestiaryCreatureInfo)parameters[0];
        _infoList = (IList<BestiaryCreatureInfo>)parameters[1];
        _index = _infoList.IndexOf(item);
        UpdateCreatureProperties();
    }

    public override void Update()
    {
        _leftButtonWidget.IsEnabled = _index > 0;
        _rightButtonWidget.IsEnabled = _index < _infoList.Count - 1;
        if (_leftButtonWidget.IsClicked || Input.Left)
        {
            _index = MathUtils.Max(_index - 1, 0);
            UpdateCreatureProperties();
        }

        if (_rightButtonWidget.IsClicked || Input.Right)
        {
            _index = MathUtils.Min(_index + 1, _infoList.Count - 1);
            UpdateCreatureProperties();
        }

        if (Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked)
        {
            ScreensManager.SwitchScreen(ScreensManager.PreviousScreen);
        }
    }

    private void UpdateCreatureProperties()
    {
        if (_index < 0 || _index >= _infoList.Count)
        {
            return;
        }

        var bestiaryCreatureInfo = _infoList[_index];
        _modelWidget.AutoRotationVector = new Vector3(0f, 1f, 0f);
        BestiaryScreen.SetupBestiaryModelWidget(
            bestiaryCreatureInfo,
            _modelWidget,
            new Vector3(-1f, 0f, -1f),
            true,
            true
        );
        _nameWidget.Text = bestiaryCreatureInfo.DisplayName;
        _descriptionWidget.Text = bestiaryCreatureInfo.Description;
        var yesText = Localization.ClientLanguage.Catalog.Get("Usual", "yes");
        var noText = Localization.ClientLanguage.Catalog.Get("Usual", "no");
        _propertyNames1Widget.Text = string.Join(
            "\n",
            TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "resilience")),
            TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "attack")),
            TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "herding")),
            TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, 1))
        );
        _propertyValues1Widget.Text = string.Join(
            "\n",
            $"{bestiaryCreatureInfo.AttackResilience}",
            bestiaryCreatureInfo.AttackPower > 0f
                ? bestiaryCreatureInfo.AttackPower.ToString("0.0")
                : Localization.ClientLanguage.Catalog.Get("Usual", "none"),
            bestiaryCreatureInfo.IsHerding ? yesText : noText,
            bestiaryCreatureInfo.CanBeRidden ? yesText : noText
        );
        var spawnerEggsLabel = TrimLabel(Localization.ClientLanguage.Catalog.Get("BlocksManager", "Spawner Eggs"));
        if (!spawnerEggsLabel.EndsWith(':') && !spawnerEggsLabel.EndsWith('：'))
        {
            spawnerEggsLabel += ":";
        }

        _propertyNames2Widget.Text = string.Join(
            "\n",
            TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "speed")),
            TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "jump height")),
            TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "weight")),
            spawnerEggsLabel
        );
        var speedUnit = TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "speed unit"));
        var lengthUnit = TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "length unit"));
        var weightUnit = TrimLabel(Localization.ClientLanguage.Catalog.Get(_typeName, "weight unit"));
        _propertyValues2Widget.Text = string.Join(
            "\n",
            $"{bestiaryCreatureInfo.MovementSpeed * 3.6:0} {speedUnit}",
            $"{bestiaryCreatureInfo.JumpHeight:0.0} {lengthUnit}",
            $"{bestiaryCreatureInfo.Mass} {weightUnit}",
            bestiaryCreatureInfo.HasSpawnerEgg ? yesText : noText
        );
        _dropsPanel.Children.Clear();
        if (bestiaryCreatureInfo.Loot.Count > 0)
        {
            foreach (var item in bestiaryCreatureInfo.Loot)
            {
                var text = item.MinCount >= item.MaxCount
                    ? $"{item.MinCount}"
                    : string.Format(
                        Localization.ClientLanguage.Catalog.Get(_typeName, "range"),
                        item.MinCount,
                        item.MaxCount
                    );
                if (item.Probability < 1f)
                {
                    text += string.Format(
                        Localization.ClientLanguage.Catalog.Get(_typeName, 2),
                        $"{item.Probability * 100f:0}"
                    );
                }

                _dropsPanel.Children.Add(
                    new StackPanelWidget
                    {
                        Margin = new Vector2(20f, 0f),
                        Children =
                        {
                            new BlockIconWidget
                            {
                                Catalog = ClientApplication.Content.PreviewCatalog,
                                Size = new Vector2(32f),
                                Scale = 1.2f,
                                VerticalAlignment = WidgetAlignment.Center,
                                Value = item.Value
                            },
                            new CanvasWidget
                            {
                                Size = new Vector2(10f, 0f)
                            },
                            new LabelWidget
                            {
                                VerticalAlignment = WidgetAlignment.Center,
                                Text = text
                            }
                        }
                    }
                );
            }
        }
        else
        {
            _dropsPanel.Children.Add(
                new LabelWidget
                {
                    Margin = new Vector2(20f, 0f),
                    Font = AssetManager.Get<BitmapFont>("Fonts/Pericles"),
                    Text = Localization.ClientLanguage.Catalog.Get("Usual", "nothing")
                }
            );
        }
    }

    private static string TrimLabel(string text)
    {
        return text.TrimEnd();
    }
}
