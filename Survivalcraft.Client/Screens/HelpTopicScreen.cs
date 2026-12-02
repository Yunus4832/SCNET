using System.Xml.Linq;

using Engine.Graphics;
using Engine.Input;

using Game.Help;

namespace Game.Screens;

public class HelpTopicScreen : Screen
{
    private readonly StackPanelWidget _bindingsPanel;

    private readonly ScrollPanelWidget _scrollPanel;

    private readonly LabelWidget _textLabel;

    private readonly LabelWidget _titleLabel;

    private HelpTopic? _topic;

    public HelpTopicScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/HelpTopicScreen");
        LoadContents(this, node);
        _titleLabel = Children.Find<LabelWidget>("Title")!;
        _textLabel = Children.Find<LabelWidget>("Text")!;
        _bindingsPanel = Children.Find<StackPanelWidget>("BindingsPanel")!;
        _scrollPanel = Children.Find<ScrollPanelWidget>("ScrollPanel")!;
    }

    public override void Enter(object[] parameters)
    {
        _topic = (HelpTopic)parameters[0];
        _titleLabel.Text = _topic.Title;
        var bindings = _topic.Bindings;
        _bindingsPanel.Children.Clear();
        if (bindings.Count > 0)
        {
            _textLabel.IsVisible = false;
            _bindingsPanel.IsVisible = true;
            foreach (var binding in bindings)
            {
                var row = new StackPanelWidget
                {
                    Direction = LayoutDirection.Horizontal,
                    HorizontalAlignment = WidgetAlignment.Center,
                    Margin = new Vector2(0f, 3f)
                };
                row.Children.Add(
                    new LabelWidget
                    {
                        Text = binding.Key,
                        Color = Color.White,
                        Size = new Vector2(260f, -1f),
                        TextAnchor = TextAnchor.Right,
                        WordWrap = true
                    }
                );
                row.Children.Add(new CanvasWidget { Size = new Vector2(20f, 0f) });
                row.Children.Add(
                    new LabelWidget
                    {
                        Text = binding.Action,
                        Color = new Color(192, 192, 192),
                        Size = new Vector2(360f, -1f),
                        WordWrap = true
                    }
                );
                _bindingsPanel.Children.Add(row);
            }
        }
        else
        {
            _bindingsPanel.IsVisible = false;
            _textLabel.IsVisible = true;
            _textLabel.Text = _topic.Text;
        }

        _scrollPanel.ScrollPosition = 0f;
    }

    public override void Update()
    {
        var closeKey = (_topic?.Id == HelpTopic.KeyboardId && Input.IsKeyDownOnce(Key.H)) ||
                       (_topic?.Id == HelpTopic.GamepadId && Input.IsPadButtonDownOnce(GamePadButton.Start));
        if (closeKey || Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked)
        {
            ScreensManager.SwitchScreen(ScreensManager.PreviousScreen);
        }
    }
}
