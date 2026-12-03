using System.Xml.Linq;

using Game.Application;
using Game.Modding.Blocks;

namespace Game.Screens;

public class RecipaediaScreen : Screen
{
    private enum RecipaediaAction
    {
        Details = 0,

        Recipes = 1
    }

    private readonly ActionPanelWidget _actionPanel;

    private readonly ListPanelWidget _blocksList;

    private readonly List<string> _categories = [];

    private readonly Dictionary<string, int> _categoryCounts = [];

    private readonly SelectionDrawerWidget _categoryDrawer;

    private int _categoryIndex;

    private int _listCategoryIndex = -1;

    private BlockPresentationCatalog? _loadedCatalog;

    private int _loadedLanguageRevision = -1;

    private Screen? _previousScreen;

    private int _selectedRecipeCount;

    private int? _selectedValue;

    public RecipaediaScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/RecipaediaScreen");
        LoadContents(this, node);
        _blocksList = Children.Find<ListPanelWidget>("BlocksList")!;
        _actionPanel = Children.Find<ActionPanelWidget>("Actions")!;
        _categoryDrawer = new SelectionDrawerWidget
        {
            Size = new Vector2(180f, 56f),
            ExpansionDirection = SelectionDrawerDirection.Up,
            MaxVisibleItems = 6
        };
        _categoryDrawer.ItemTextProvider = item => GetCategoryDisplayName((string)item);
        _categoryDrawer.SelectionChanged += OnCategorySelectionChanged;

        _actionPanel.PrimaryAccessory = _categoryDrawer;
        _actionPanel.ItemTextProvider = GetActionText;
        _actionPanel.ItemEnabledProvider = IsActionEnabled;
        _actionPanel.ItemClicked += ExecuteAction;
        _actionPanel.SetPrimaryItems([RecipaediaAction.Details, RecipaediaAction.Recipes], [1.6f, 1f, 1f, 0f]);

        RefreshCategories();

        _blocksList.ItemWidgetFactory = delegate(object item)
        {
            var value = (int)item;
            var contents = Terrain.ExtractContents(value);
            var block = ClientApplication.Content.PreviewCatalog.Get(contents);
            var node2 = AssetManager.Get<XElement>("Widgets/RecipaediaItem");
            var obj = (ContainerWidget)LoadWidget(this, node2, null);
            obj.Children.Find<BlockIconWidget>("RecipaediaItem.Icon")!.Catalog =
                ClientApplication.Content.PreviewCatalog;
            obj.Children.Find<BlockIconWidget>("RecipaediaItem.Icon")!.Value = value;
            obj.Children.Find<LabelWidget>("RecipaediaItem.Text")!.Text = block.GetDisplayName(null, value);
            obj.Children.Find<LabelWidget>("RecipaediaItem.Details")!.Text = block.GetDescription(value);
            return obj;
        };
        _blocksList.ItemClicked += delegate(object item)
        {
            if (_blocksList.SelectedItem == item && item is int)
            {
                ScreensManager.SwitchScreen("RecipaediaDescription", item, _blocksList.Items.Cast<int>().ToList());
            }
        };
    }

    public override void Enter(object[] parameters)
    {
        if (ScreensManager.PreviousScreen != ScreensManager.FindScreen<Screen>("RecipaediaRecipes") &&
            ScreensManager.PreviousScreen != ScreensManager.FindScreen<Screen>("RecipaediaDescription"))
        {
            _previousScreen = ScreensManager.PreviousScreen;
        }

        var languageChanged = _loadedLanguageRevision != Localization.ClientLanguage.Revision;
        if (!ReferenceEquals(_loadedCatalog, ClientApplication.Content.PreviewCatalog))
        {
            RefreshCategories();
        }
        else
        {
            _categoryDrawer.RefreshItems();
            if (languageChanged && _listCategoryIndex == _categoryIndex)
            {
                var selectedItem = _blocksList.SelectedItem;
                var scrollPosition = _blocksList.ScrollPosition;
                PopulateBlocksList();
                _blocksList.SelectedItem = selectedItem;
                _blocksList.ScrollPosition = scrollPosition;
            }
        }

        _loadedLanguageRevision = Localization.ClientLanguage.Revision;
        _actionPanel.Refresh();
    }

    public override void Leave()
    {
        _categoryDrawer.Close();
    }

    public override void Update()
    {
        if (_listCategoryIndex != _categoryIndex)
        {
            PopulateBlocksList();
        }

        int? value = null;
        var recipeCount = 0;
        if (_blocksList.SelectedItem is int item)
        {
            value = item;
            recipeCount = ClientApplication.Content.PreviewCatalog.Rules.Recipes.ReadonlyRecipes.Count(r =>
                r.ResultValue == value
            );
        }

        if (_selectedValue != value || _selectedRecipeCount != recipeCount)
        {
            _selectedValue = value;
            _selectedRecipeCount = recipeCount;
            _actionPanel.Refresh();
        }

        if (!_categoryDrawer.IsOpen)
        {
            var nextIndex = _categoryIndex;
            if (Input.Left)
            {
                nextIndex = MathUtils.Max(_categoryIndex - 1, 0);
            }

            if (Input.Right)
            {
                nextIndex = MathUtils.Min(_categoryIndex + 1, _categories.Count - 1);
            }

            if (nextIndex != _categoryIndex)
            {
                _categoryIndex = nextIndex;
                _categoryDrawer.SelectedItem = _categories[_categoryIndex];
            }
        }

        if (!_categoryDrawer.IsOpen &&
            (Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked))
        {
            ScreensManager.SwitchScreen(_previousScreen);
        }
    }

    private void RefreshCategories()
    {
        var catalog = ClientApplication.Content.PreviewCatalog;
        var selectedCategory = _categoryIndex >= 0 && _categoryIndex < _categories.Count
            ? _categories[_categoryIndex]
            : string.Empty;

        _loadedCatalog = catalog;
        _loadedLanguageRevision = Localization.ClientLanguage.Revision;
        _categories.Clear();
        _categories.Add(string.Empty);
        _categories.AddRange(catalog.ReadOnlyCategories);

        _categoryCounts.Clear();
        var total = 0;
        foreach (var value in catalog.GetCreativeValues())
        {
            total++;
            var category = catalog.Get(Terrain.ExtractContents(value)).GetCategory(value);
            _categoryCounts[category] = _categoryCounts.GetValueOrDefault(category) + 1;
        }

        _categoryCounts[string.Empty] = total;

        var restoredIndex = _categories.IndexOf(selectedCategory);
        _categoryIndex = restoredIndex >= 0 ? restoredIndex : 0;
        _listCategoryIndex = -1;
        _categoryDrawer.SetItems(_categories.Cast<object>());
        _categoryDrawer.SelectedItem = _categories[_categoryIndex];
    }

    private void OnCategorySelectionChanged()
    {
        if (_categoryDrawer.SelectedItem is not string category)
        {
            return;
        }

        var index = _categories.IndexOf(category);
        if (index >= 0 && index != _categoryIndex)
        {
            _categoryIndex = index;
        }
    }

    private string GetCategoryDisplayName(string category)
    {
        var name = string.IsNullOrEmpty(category)
            ? Localization.ClientLanguage.Catalog.Get("BlocksManager", "All Blocks")
            : Localization.ClientLanguage.Catalog.Get("BlocksManager", category);
        return $"{name} ({_categoryCounts.GetValueOrDefault(category)})";
    }

    private string GetActionText(object action)
    {
        return (RecipaediaAction)action switch
        {
            RecipaediaAction.Details => Localization.ClientLanguage.Catalog.GetContentWidgets(
                nameof(RecipaediaScreen),
                1
            ),
            RecipaediaAction.Recipes => _selectedRecipeCount > 0
                ? $"{_selectedRecipeCount} {(_selectedRecipeCount == 1 ? Localization.ClientLanguage.Catalog.Get(nameof(RecipaediaScreen), 1) : Localization.ClientLanguage.Catalog.Get(nameof(RecipaediaScreen), 2))}"
                : Localization.ClientLanguage.Catalog.Get(nameof(RecipaediaScreen), 3),
            _ => string.Empty
        };
    }

    private bool IsActionEnabled(object action)
    {
        return (RecipaediaAction)action switch
        {
            RecipaediaAction.Details => _selectedValue.HasValue,
            RecipaediaAction.Recipes => _selectedValue.HasValue && _selectedRecipeCount > 0,
            _ => false
        };
    }

    private void ExecuteAction(object action)
    {
        if (!_selectedValue.HasValue)
        {
            return;
        }

        switch ((RecipaediaAction)action)
        {
            case RecipaediaAction.Details:
                ScreensManager.SwitchScreen(
                    "RecipaediaDescription",
                    _selectedValue.Value,
                    _blocksList.Items.Cast<int>().ToList()
                );
                break;
            case RecipaediaAction.Recipes:
                if (_selectedRecipeCount > 0)
                {
                    ScreensManager.SwitchScreen("RecipaediaRecipes", _selectedValue.Value);
                }

                break;
        }
    }

    private void PopulateBlocksList()
    {
        _listCategoryIndex = _categoryIndex;
        var text = _categories[_categoryIndex];
        _blocksList.ScrollPosition = 0f;
        _blocksList.ClearItems();

        var catalog = ClientApplication.Content.PreviewCatalog;
        foreach (var value in catalog.GetCreativeValues())
        {
            if (string.IsNullOrEmpty(text) || catalog.Get(Terrain.ExtractContents(value)).GetCategory(value) == text)
            {
                _blocksList.AddItem(value);
            }
        }
    }
}
