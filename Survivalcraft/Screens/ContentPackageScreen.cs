using System.Xml.Linq;

using Content.Packaging;

using Game.Application;
using Game.Content;

namespace Game.Screens;

public sealed class ContentPackageScreen : Screen
{
    private const string _typeName = nameof(ContentPackageScreen);

    private enum PackageAction
    {
        Create = 0,

        Details = 1,

        Import = 2,

        Export = 3,

        Install = 4,

        Delete = 5
    }

    private static readonly ContentPackageType[] _allowedTypes =
    [
        ContentPackageType.World,
        ContentPackageType.BlocksTexture,
        ContentPackageType.CharacterSkin,
        ContentPackageType.FurniturePack
    ];

    private readonly ActionPanelWidget _actionPanel;

    private readonly ListPanelWidget _packageList;

    private readonly LabelWidget _pickerUnavailableLabel;

    private bool _busy;

    private int _operationGeneration;

    public ContentPackageScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/ContentPackageScreen");
        LoadContents(this, node);
        _packageList = Children.Find<ListPanelWidget>("PackageList")!;
        _actionPanel = Children.Find<ActionPanelWidget>("Actions")!;
        _pickerUnavailableLabel = Children.Find<LabelWidget>("PickerUnavailable")!;
        _actionPanel.ItemTextProvider = item =>
            Localization.ClientLanguage.Catalog.GetContentWidgets(_typeName, item.ToString()!);
        _actionPanel.ItemEnabledProvider = IsActionEnabled;
        _actionPanel.ItemColorProvider = item => item is PackageAction.Delete ? new Color(150, 50, 35) : null;
        _actionPanel.ItemClicked += ExecuteAction;
        _actionPanel.SetPrimaryItems(
            [
                PackageAction.Create,
                PackageAction.Import,
                PackageAction.Export,
                PackageAction.Install
            ]
        );
        _actionPanel.SetSecondaryItems([PackageAction.Details, PackageAction.Delete]);
        _packageList.ItemWidgetFactory = item =>
        {
            var package = (ContentPackageCacheEntry)item;
            var widget = (ContainerWidget)LoadWidget(
                this,
                AssetManager.Get<XElement>("Widgets/ContentServerItem"),
                null
            );
            widget.Children.Find<RectangleWidget>("ContentServerItem.Icon")!.Subtexture =
                GetPackageTypeIcon(package.Type);
            widget.Children.Find<LabelWidget>("ContentServerItem.Name")!.Text =
                $"{package.Name}  {package.Version}";
            var details = $"{package.Type} | {package.Identifier} | {DataSizeFormatter.Format(package.Size)}";
            if (!string.IsNullOrWhiteSpace(package.Summary))
            {
                details += $" | {package.Summary.Trim()}";
            }

            widget.Children.Find<LabelWidget>("ContentServerItem.Details")!.Text = details;
            return widget;
        };
    }

    internal static Engine.Graphics.Subtexture GetPackageTypeIcon(ContentPackageType type)
    {
        var assetName = type switch
        {
            ContentPackageType.Mod => "Textures/Atlas/ModIcon",
            ContentPackageType.World => "Textures/Atlas/WorldIcon",
            ContentPackageType.BlocksTexture => "Textures/Atlas/TexturePackIcon",
            ContentPackageType.CharacterSkin => "Textures/Atlas/CharacterSkinIcon",
            ContentPackageType.FurniturePack => "Textures/Atlas/FurnitureIcon",
            _ => "Textures/Atlas/PackageIcon"
        };
        return TextureAtlasManager.GetSubtexture(assetName);
    }

    public override void Enter(object[] parameters)
    {
        _operationGeneration++;
        Refresh();
    }

    public override void Leave()
    {
        _operationGeneration++;
        _busy = false;
        _actionPanel.ShowPrimaryItems();
        _packageList.SelectedItem = null;
    }

    public override void Update()
    {
        var pickerAvailable = FilePicker.IsAvailable;
        _pickerUnavailableLabel.IsVisible = !pickerAvailable;
        _actionPanel.IsEnabled = !_busy;
        _actionPanel.Refresh();

        if (Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked)
        {
            ScreensManager.SwitchScreen("Content");
        }
    }

    private bool IsActionEnabled(object item)
    {
        if (_busy || item is not PackageAction action)
        {
            return false;
        }

        var hasSelection = _packageList.SelectedItem is ContentPackageCacheEntry;
        return action switch
        {
            PackageAction.Create or PackageAction.Import => FilePicker.IsAvailable,
            PackageAction.Export => FilePicker.IsAvailable && hasSelection,
            PackageAction.Install or PackageAction.Delete or PackageAction.Details => hasSelection,
            _ => false
        };
    }

    private void ExecuteAction(object item)
    {
        if (item is not PackageAction action || !IsActionEnabled(action))
        {
            return;
        }

        var selected = _packageList.SelectedItem as ContentPackageCacheEntry;
        switch (action)
        {
            case PackageAction.Create:
                CreatePackage();
                break;
            case PackageAction.Import:
                ImportPackages();
                break;
            case PackageAction.Export when selected is not null:
                ExportPackage(selected);
                break;
            case PackageAction.Details when selected is not null:
                DialogsManager.Alert($"{selected.Name}\n\n{selected.Description}");
                break;
            case PackageAction.Install when selected is not null:
                InstallPackage(selected);
                break;
            case PackageAction.Delete when selected is not null:
                ConfirmDelete(selected);
                break;
        }
    }

    private void CreatePackage()
    {
        var generation = _operationGeneration;
        ContentPackageCreationDialogs.Show(
            busy => SetBusy(generation, busy),
            () =>
            {
                if (IsCurrentOperation(generation))
                {
                    DialogsManager.Alert(Localization.ClientLanguage.Catalog.Get(_typeName, "CreationSaved"));
                }
            },
            exception => ShowError(generation, exception)
        );
    }

    private void InstallPackage(ContentPackageCacheEntry package)
    {
        var generation = _operationGeneration;
        ContentPackageInstallDialogs.Show(
            package,
            busy => SetBusy(generation, busy),
            () =>
            {
                if (IsCurrentOperation(generation))
                {
                    DialogsManager.Alert(Localization.ClientLanguage.Catalog.Get(_typeName, "Installed"));
                }
            },
            exception => ShowError(generation, exception)
        );
    }

    private void Refresh()
    {
        var selectedHash = (_packageList.SelectedItem as ContentPackageCacheEntry)?.PackageHash;
        var cache = CreateCache();
        cache.RebuildIndex();
        _packageList.ClearItems();
        foreach (var package in cache.List().Where(entry => entry.Type != ContentPackageType.Mod)
                     .OrderBy(entry => entry.Type).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase))
        {
            _packageList.AddItem(package);
            if (string.Equals(package.PackageHash, selectedHash, StringComparison.OrdinalIgnoreCase))
            {
                _packageList.SelectedItem = package;
            }
        }
    }

    private async void ImportPackages()
    {
        var generation = _operationGeneration;
        _busy = true;
        try
        {
            var files = await FilePicker.PickFilesAsync(
                new FilePickerRequest(
                    [ContentPackageReader.FileExtension],
                    true,
                    Localization.ClientLanguage.Catalog.Get(_typeName, "SelectPackages")
                )
            );
            if (files.Count == 0)
            {
                return;
            }

            if (!IsCurrentOperation(generation))
            {
                return;
            }

            var cache = CreateCache();
            var imported = 0;
            foreach (var file in files)
            {
                await using var source = await file.OpenReadAsync(CancellationToken.None);
                await cache.ImportAllowedAsync(source, _allowedTypes);
                imported++;
            }

            Dispatcher.Dispatch(() =>
                {
                    if (!IsCurrentOperation(generation))
                    {
                        return;
                    }

                    Refresh();
                    DialogsManager.Alert(
                        string.Format(
                            Localization.ClientLanguage.Catalog.Get(_typeName, "ImportComplete"),
                            imported
                        )
                    );
                }
            );
        }
        catch (Exception exception)
        {
            Dispatcher.Dispatch(() =>
                {
                    if (IsCurrentOperation(generation))
                    {
                        Refresh();
                        ShowError(exception);
                    }
                }
            );
        }
        finally
        {
            SetBusy(generation, false);
        }
    }

    private async void ExportPackage(ContentPackageCacheEntry package)
    {
        var generation = _operationGeneration;
        _busy = true;
        try
        {
            var fileName = MakeFileName($"{package.Identifier}-{package.Version}") + ContentPackageReader.FileExtension;
            var target = await FilePicker.PickSaveTargetAsync(
                new FileSaveRequest(
                    fileName,
                    "application/vnd.scnet.content-package",
                    Localization.ClientLanguage.Catalog.Get(_typeName, "ExportTitle")
                )
            );
            if (target is null)
            {
                return;
            }

            if (!IsCurrentOperation(generation))
            {
                return;
            }

            await using var destination = await target.OpenWriteAsync(CancellationToken.None);
            await CreateCache().ExportAsync(package.PackageHash, destination);
            Dispatcher.Dispatch(() =>
                {
                    if (IsCurrentOperation(generation))
                    {
                        DialogsManager.Alert(
                            Localization.ClientLanguage.Catalog.Get(_typeName, "ExportComplete"),
                            target.Name
                        );
                    }
                }
            );
        }
        catch (Exception exception)
        {
            Dispatcher.Dispatch(() => ShowError(generation, exception));
        }
        finally
        {
            SetBusy(generation, false);
        }
    }

    private void ConfirmDelete(ContentPackageCacheEntry package)
    {
        var generation = _operationGeneration;
        DialogsManager.ShowDialog(
            null,
            new MessageDialog(
                Localization.ClientLanguage.Catalog.Get(_typeName, "DeleteTitle"),
                string.Format(
                    Localization.ClientLanguage.Catalog.Get(_typeName, "DeleteQuestion"),
                    package.Name,
                    package.Version
                ),
                Localization.ClientLanguage.Catalog.Get("Usual", "yes"),
                Localization.ClientLanguage.Catalog.Get("Usual", "no"),
                button =>
                {
                    if (button != MessageDialogButton.Button1 || !IsCurrentOperation(generation))
                    {
                        return;
                    }

                    CreateCache().Delete(package.PackageHash);
                    Refresh();
                }
            )
        );
    }

    private static string MakeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(value.Select(character => invalid.Contains(character) ? '_' : character));
    }

    private static ContentPackageCache CreateCache() =>
        new(Storage.GetSystemPath(ClientApplication.Paths.ContentPackageCache));

    private bool IsCurrentOperation(int generation)
    {
        return generation == _operationGeneration && ReferenceEquals(ScreensManager.CurrentScreen, this);
    }

    private void SetBusy(int generation, bool busy)
    {
        if (generation == _operationGeneration)
        {
            _busy = busy;
        }
    }

    private void ShowError(int generation, Exception exception)
    {
        if (IsCurrentOperation(generation))
        {
            ShowError(exception);
        }
    }

    private static void ShowError(Exception exception)
    {
        DialogsManager.ShowDialog(
            null,
            new MessageDialog(
                Localization.ClientLanguage.Catalog.Get("Usual", "error"),
                exception.Message,
                Localization.ClientLanguage.Catalog.Get("Usual", "ok")
            )
        );
    }
}
