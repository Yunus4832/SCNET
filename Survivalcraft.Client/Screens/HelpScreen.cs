using System.Text.Json.Nodes;
using System.Xml.Linq;

using Game.Help;
using Game.Localization;

namespace Game.Screens;

public class HelpScreen : Screen
{
    private readonly ButtonWidget _bestiaryButton;

    private LanguageCatalog? _loadedCatalog;

    private Screen? _previousScreen;

    private readonly ButtonWidget _recipaediaButton;

    private readonly Dictionary<string, HelpTopic> _topics = new();

    private readonly ListPanelWidget _topicsList;

    public HelpScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/HelpScreen");
        LoadContents(this, node);
        _topicsList = Children.Find<ListPanelWidget>("TopicsList")!;
        _recipaediaButton = Children.Find<ButtonWidget>("RecipaediaButton")!;
        _bestiaryButton = Children.Find<ButtonWidget>("BestiaryButton")!;
        _topicsList.ItemWidgetFactory = delegate(object item)
        {
            var helpTopic = (HelpTopic)item;
            var node2 = AssetManager.Get<XElement>("Widgets/HelpTopicItem");
            var obj = (ContainerWidget)LoadWidget(this, node2, null);
            obj.Children.Find<LabelWidget>("HelpTopicItem.Title")!.Text = helpTopic.Title;
            return obj;
        };
        _topicsList.ItemClicked += delegate(object item)
        {
            if (item is HelpTopic helpTopic)
            {
                ShowTopic(helpTopic);
            }
        };
        LoadTopics();
    }

    private void EnsureTopicsLoaded()
    {
        if (!ReferenceEquals(_loadedCatalog, Localization.ClientLanguage.Catalog))
        {
            LoadTopics();
        }
    }

    private void LoadTopics()
    {
        var catalog = Localization.ClientLanguage.Catalog;
        _loadedCatalog = catalog;
        _topics.Clear();
        _topicsList.ClearItems();
        if (catalog.KeyWords["Help"] is not JsonObject kvs)
        {
            return;
        }

        var loaded = new List<HelpTopic>();
        foreach (var (key, item) in kvs)
        {
            if (item is not JsonObject itemObject)
            {
                continue;
            }

            var helpTopic = HelpTopic.Create(key, itemObject);
            if (!string.IsNullOrEmpty(helpTopic.Id) && _topics.TryAdd(helpTopic.Id, helpTopic))
            {
                loaded.Add(helpTopic);
            }
        }

        loaded.Sort(HelpTopic.Compare);
        foreach (var helpTopic in loaded)
        {
            _topicsList.AddItem(helpTopic);
        }
    }

    public override void Enter(object[] parameters)
    {
        EnsureTopicsLoaded();
        if (ScreensManager.PreviousScreen != ScreensManager.FindScreen<Screen>("HelpTopic") &&
            ScreensManager.PreviousScreen != ScreensManager.FindScreen<Screen>("Recipaedia") &&
            ScreensManager.PreviousScreen != ScreensManager.FindScreen<Screen>("Bestiary"))
        {
            _previousScreen = ScreensManager.PreviousScreen;
        }
    }

    public override void Leave()
    {
        _topicsList.SelectedItem = null;
    }

    public override void Update()
    {
        if (_recipaediaButton.IsClicked)
        {
            ScreensManager.SwitchScreen("Recipaedia");
        }

        if (_bestiaryButton.IsClicked)
        {
            ScreensManager.SwitchScreen("Bestiary");
        }

        if (Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked)
        {
            ScreensManager.SwitchScreen(_previousScreen);
        }
    }

    public HelpTopic GetTopic(string id)
    {
        EnsureTopicsLoaded();
        return _topics[id];
    }

    private void ShowTopic(HelpTopic helpTopic)
    {
        ScreensManager.SwitchScreen("HelpTopic", helpTopic);
    }
}
