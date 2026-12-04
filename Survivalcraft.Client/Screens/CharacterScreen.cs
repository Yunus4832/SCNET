using System.Globalization;
using System.Xml.Linq;

using Engine.Input;

using EntitySystem.Core;

using Game.Application;
using Game.Commands;
using Game.Commands.BuiltIn;

namespace Game.Screens;

public class CharacterScreen : Screen
{
    public enum Mode
    {
        Initial = 0,

        Edit = 1
    }

    private const string _typeName = nameof(CharacterScreen);

    private bool _continuingEntry;

    private readonly ButtonWidget _characterSkinButton;

    private readonly CharacterSkinsCache _characterSkinsCache;

    private readonly SelectionDrawerWidget _controlsDrawer;

    private readonly LabelWidget _descriptionLabel;

    private readonly WidgetInputDevice[] _inputDevices =
    [
        WidgetInputDevice.None,
        WidgetInputDevice.GamePad1,
        WidgetInputDevice.GamePad2,
        WidgetInputDevice.GamePad3,
        WidgetInputDevice.GamePad4
    ];

    private Mode _mode;

    private readonly TextBoxWidget _nameTextBox;

    private bool _nameWasInvalid;

    private readonly ButtonWidget _playButton;

    private readonly ButtonWidget _randomizeNameButton;

    private readonly ButtonWidget _randomizeSkinButton;

    private readonly ButtonWidget _characterSexButton;

    private readonly ClickableTextRowWidget _characterSexLabel;

    private CharacterData _characterData = null!;

    private readonly CharacterModelWidget _playerModel;

    public CharacterScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/CharacterScreen");
        LoadContents(this, node);
        _playerModel = Children.Find<CharacterModelWidget>("Model")!;
        _characterSexButton = Children.Find<ButtonWidget>("CharacterSexButton")!;
        _characterSexLabel = Children.Find<ClickableTextRowWidget>("CharacterSexLabel")!;
        _nameTextBox = Children.Find<TextBoxWidget>("Name")!;
        _randomizeNameButton = Children.Find<ButtonWidget>("RandomizeName")!;
        _characterSkinButton = Children.Find<ButtonWidget>("CharacterSkinButton")!;
        _randomizeSkinButton = Children.Find<ButtonWidget>("RandomizeSkin")!;
        _controlsDrawer = Children.Find<SelectionDrawerWidget>("Controls")!;
        _controlsDrawer.ItemTextProvider = item => GetDeviceDisplayName((WidgetInputDevice)item);
        _controlsDrawer.SetItems(_inputDevices.Cast<object>());
        _controlsDrawer.SelectionChanged += UpdateInputDevice;
        _descriptionLabel = Children.Find<LabelWidget>("DescriptionLabel")!;
        _playButton = Children.Find<ButtonWidget>("PlayButton")!;
        _characterSkinsCache = new CharacterSkinsCache();
        _playerModel.CharacterSkinsCache = _characterSkinsCache;
        _nameTextBox.FocusLost += delegate
        {
            if (_mode == Mode.Initial)
            {
                _characterData.Name = _nameTextBox.Text;
                return;
            }

            if (VerifyName())
            {
                _characterData.Name = _nameTextBox.Text.Trim();
            }
            else
            {
                _nameWasInvalid = true;
            }
        };
    }

    public override void Enter(object[] parameters)
    {
        _mode = (Mode)parameters[0];
        _characterData = _mode == Mode.Edit ? (CharacterData)parameters[1] : new CharacterData((Project)parameters[1]);
        var localSession = WorldNetworkBinding.FindNode(_characterData.Project)?.Self;
        if (_mode == Mode.Edit &&
            (!ReferenceEquals(_characterData.ControllerConnection, localSession) ||
             localSession?.PlayerAddress is null))
        {
            throw new InvalidOperationException("Only the current session's character can be edited here.");
        }

        _playerModel.CharacterSex = _characterData.CharacterSex;
        _playerModel.CharacterSkinName = _characterData.CharacterSkinName;
        _continuingEntry = false;

        _descriptionLabel.Text = string.Empty;
        _controlsDrawer.RefreshItems();
        _randomizeNameButton.IsVisible = _mode == Mode.Initial;

        if (_mode == Mode.Initial)
        {
            _characterData.Name = SuggestCharacterName();
            _characterSexButton.IsEnabled = true;
            _playButton.IsVisible = true;
        }
        else if (_mode == Mode.Edit)
        {
            _characterSexButton.IsEnabled = false;
            _playButton.IsVisible = false;
        }

        _nameTextBox.Text = _characterData.Name;
    }

    public override void Leave()
    {
        if (_mode == Mode.Initial) { _nameTextBox.HasFocus = false; }

        if (!_continuingEntry) { _characterData.SubsystemCharacters.ClearCharacterCreationRequest(); }

        _continuingEntry = false;
        _characterSkinsCache.Clear();
        _characterData = null!;
    }


    public override void Update()
    {
        // 退出时世界可能先卸载，角色页仍会在转场期间收到更新。
        if (_characterData is null || !ReferenceEquals(ClientApplication.World?.Project, _characterData.Project))
        {
            return;
        }


        if (_mode == Mode.Initial &&
            _characterData.SubsystemCharacters.FindCharacterData(player => player.IsLocalCharacter) is not null)
        {
            _continuingEntry = true;
            ClientApplication.World?.RequestEnter();
            return;
        }

        _characterSkinsCache.GetTexture(_characterData.CharacterSkinName);
        _playerModel.CharacterSex = _characterData.CharacterSex;
        _playerModel.CharacterSkinName = _characterData.CharacterSkinName;
        _characterSexButton.Text = _characterData.CharacterSex.ToString();
        if (_mode == Mode.Initial && _randomizeNameButton.IsClicked)
        {
            var previousName = _nameTextBox.Text.Trim();
            _nameTextBox.HasFocus = false;
            _characterData.Name = SuggestCharacterName(previousName);
        }

        if (!_nameTextBox.HasFocus)
        {
            _nameTextBox.Text = _characterData.Name;
        }

        _characterSkinButton.Text = CharacterSkinsManager.GetDisplayName(_characterData.CharacterSkinName);
        var inputDevice = _inputDevices.FirstOrDefault(id =>
            (id &
             _characterData.Project.FindSubsystem<SubsystemCharacterPresentation>(true)!.Get(_characterData)
                 .InputDevice) !=
            0
        );
        if (!Equals(_controlsDrawer.SelectedItem, inputDevice))
        {
            _controlsDrawer.SelectedItem = inputDevice;
        }

        if (_characterSexLabel.IsClicked)
        {
            UpdateCharacterSexDescription();
        }

        if (_characterSexButton.IsClicked)
        {
            _characterData.CharacterSex =
                _characterData.CharacterSex == CharacterSex.Male ? CharacterSex.Female : CharacterSex.Male;
            _characterData.RandomizeCharacterSkin();
        }

        if (_randomizeSkinButton.IsClicked)
        {
            RandomizeAvailableSkin();
        }

        if (_characterSkinButton.IsClicked)
        {
            var items = GetAvailableSkins();
            var dialog = new ListSelectionDialog(
                Localization.ClientLanguage.Catalog.Get(_typeName, 1),
                items,
                64f,
                delegate(object item)
                {
                    var node = AssetManager.Get<XElement>("Widgets/CharacterSkinItem");
                    var obj = (ContainerWidget)LoadWidget(this, node, null);
                    var texture = _characterSkinsCache.GetTexture((string)item);
                    obj.Children.Find<LabelWidget>("CharacterSkinItem.Text")!.Text =
                        CharacterSkinsManager.GetDisplayName((string)item);
                    obj.Children.Find<LabelWidget>("CharacterSkinItem.Details")!.Text =
                        $"{texture.Width}x{texture.Height}";
                    var playerModelWidget = obj.Children.Find<CharacterModelWidget>("CharacterSkinItem.Model")!;
                    playerModelWidget.CharacterSex = _characterData.CharacterSex;
                    playerModelWidget.CharacterSkinTexture = texture;
                    return obj;
                },
                item => _characterData.CharacterSkinName = (string)item,
                _characterData.CharacterSkinName
            );
            DialogsManager.ShowDialog(null, dialog);
        }

        if (_playButton.IsClicked && VerifyName())
        {
            if (_mode == Mode.Initial)
            {
                _characterData.SubsystemCharacters.RequestOwnCharacterCreation(_characterData);
                _continuingEntry = true;
                ClientApplication.World?.RequestEnter();
            }
        }

        if ((Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked) &&
            (_mode == Mode.Initial || VerifyName()))
        {
            if (_mode == Mode.Initial)
            {
                ClientApplication.World?.RequestLeave();
            }
            else
            {
                CommandGateway.Submit(
                    _characterData,
                    new UpdateOwnPlayerProfileCommand(
                        _characterData.Name,
                        _characterData.CharacterSkinName,
                        _characterData.CharacterSex
                    )
                );
                ScreensManager.SwitchScreen("Game");
            }
        }

        _nameWasInvalid = false;
    }

    private string SuggestCharacterName(string? previousName = null)
    {
        var catalog = Localization.ClientLanguage.Catalog;
        const StringSplitOptions options = StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries;
        var modifiers = catalog.GetContentWidgets(_typeName, "NameModifiers").Split('|', options);
        var nouns = catalog.GetContentWidgets(_typeName, "NameNouns").Split('|', options);
        var pattern = catalog.GetContentWidgets(_typeName, "NamePattern");
        var baseNames = modifiers.SelectMany(modifier =>
            nouns.Select(noun => string.Format(CultureInfo.InvariantCulture, pattern, modifier, noun))
        ).ToArray();
        return _characterData.SubsystemCharacters.SuggestCharacterName(
            baseNames,
            _nameTextBox.MaximumLength,
            previousName
        );
    }

    private void UpdateInputDevice()
    {
        if (_controlsDrawer.SelectedItem is not WidgetInputDevice inputDevice || _characterData is null)
        {
            return;
        }

        _characterData.Project.FindSubsystem<SubsystemCharacterPresentation>(true)!.Get(_characterData).InputDevice =
            inputDevice;
    }

    private void UpdateCharacterSexDescription()
    {
        var valuesDictionary = _characterData.Project.GameDatabase.FindValuesDictionaryForComponent(
            _characterData.Project.GameDatabase.FindEntityValuesDictionary(
                _characterData.GetEntityTemplateName(),
                true
            )!,
            typeof(ComponentCreature)
        );
        if (valuesDictionary == null)
        {
            return;
        }

        var description = valuesDictionary.GetValue<string>("Description");
        if (description.StartsWith('[') && description.EndsWith(']'))
        {
            var parts = description[1..^1].Split([":"], StringSplitOptions.RemoveEmptyEntries);
            description = Localization.ClientLanguage.Catalog.GetDatabase("Description", parts[1]);
        }

        _descriptionLabel.Text = description;
    }

    public static string GetDeviceDisplayName(WidgetInputDevice device)
    {
        return device switch
        {
            WidgetInputDevice.Keyboard | WidgetInputDevice.Mouse => Localization.ClientLanguage.Catalog.Get(
                _typeName,
                4
            ),
            WidgetInputDevice.GamePad1 => Localization.ClientLanguage.Catalog.Get(_typeName, 5) +
                                          (GamePad.IsConnected(0)
                                              ? ""
                                              : Localization.ClientLanguage.Catalog.Get(_typeName, 9)),
            WidgetInputDevice.GamePad2 => Localization.ClientLanguage.Catalog.Get(_typeName, 6) +
                                          (GamePad.IsConnected(1)
                                              ? ""
                                              : Localization.ClientLanguage.Catalog.Get(_typeName, 9)),
            WidgetInputDevice.GamePad3 => Localization.ClientLanguage.Catalog.Get(_typeName, 7) +
                                          (GamePad.IsConnected(2)
                                              ? ""
                                              : Localization.ClientLanguage.Catalog.Get(_typeName, 9)),
            WidgetInputDevice.GamePad4 => Localization.ClientLanguage.Catalog.Get(_typeName, 8) +
                                          (GamePad.IsConnected(3)
                                              ? ""
                                              : Localization.ClientLanguage.Catalog.Get(_typeName, 9)),
            _ => Localization.ClientLanguage.Catalog.Get(_typeName, 10)
        };
    }

    public bool VerifyName()
    {
        if (_nameWasInvalid)
        {
            return false;
        }

        string name;
        try { name = CharacterData.SanitizeName(_nameTextBox.Text.Trim()); }
        catch (InvalidOperationException)
        {
            DialogsManager.Alert(
                Localization.ClientLanguage.Catalog.GetContentWidgets(_typeName, "CreationInvalidProfile")
            );
            return false;
        }

        if (CharacterData.VerifyName(name))
        {
            if (_characterData.SubsystemCharacters.IsCharacterNameAvailable(name, _characterData.CharacterId))
            {
                _nameTextBox.Text = name;
                _characterData.Name = name;
                return true;
            }

            DialogsManager.Alert(
                Localization.ClientLanguage.Catalog.GetContentWidgets(_typeName, "CreationNameUnavailable")
            );
            return false;
        }

        DialogsManager.Alert(Localization.ClientLanguage.Catalog.Get(_typeName, 12));
        return false;
    }

    private string[] GetAvailableSkins()
    {
        CharacterSkinsManager.UpdateCharacterSkinsList();
        return CharacterSkinsManager.ReadOnlyCharacterSkinsNames
            .Where(name =>
                CharacterSkinsManager.GetCharacterSex(name) == _characterData.CharacterSex ||
                !CharacterSkinsManager.GetCharacterSex(name).HasValue
            )
            .ToArray();
    }

    private void RandomizeAvailableSkin()
    {
        var skins = GetAvailableSkins();
        if (skins.Length == 0)
        {
            return;
        }

        var alternatives = skins
            .Where(name => !string.Equals(name, _characterData.CharacterSkinName, StringComparison.Ordinal))
            .ToArray();
        var pool = alternatives.Length > 0 ? alternatives : skins;
        var random = new Random();
        _characterData.CharacterSkinName = pool[random.Int(0, pool.Length - 1)];
    }
}
