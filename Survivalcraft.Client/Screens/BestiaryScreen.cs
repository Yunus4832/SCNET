using System.Xml.Linq;

using Engine.Graphics;

using EntitySystem.TemplatesDatabase;

using Game.Components.Behavior;

namespace Game.Screens;

public class BestiaryScreen : Screen
{
    private readonly ListPanelWidget _creaturesList;

    private int _languageRevision = -1;

    private Screen? _previousScreen;

    public BestiaryScreen()
    {
        var node = AssetManager.Get<XElement>("Screens/BestiaryScreen");
        LoadContents(this, node);
        _creaturesList = Children.Find<ListPanelWidget>("CreaturesList")!;
        _creaturesList.ItemWidgetFactory = delegate(object item)
        {
            var bestiaryCreatureInfo2 = (BestiaryCreatureInfo)item;
            var node2 = AssetManager.Get<XElement>("Widgets/BestiaryItem");
            var obj = (ContainerWidget)LoadWidget(this, node2, null);
            var modelWidget = obj.Children.Find<ModelWidget>("BestiaryItem.Model")!;
            SetupBestiaryModelWidget(
                bestiaryCreatureInfo2,
                modelWidget,
                _creaturesList.Items.IndexOf(item) % 2 == 0 ? new Vector3(-1f, 0f, -1f) : new Vector3(1f, 0f, -1f),
                false,
                false
            );
            obj.Children.Find<LabelWidget>("BestiaryItem.Text")!.Text = bestiaryCreatureInfo2.DisplayName;
            obj.Children.Find<LabelWidget>("BestiaryItem.Details")!.Text = bestiaryCreatureInfo2.Description;
            return obj;
        };
        _creaturesList.ItemClicked += delegate(object item)
        {
            ScreensManager.SwitchScreen(
                "BestiaryDescription",
                item,
                _creaturesList.Items.Cast<BestiaryCreatureInfo>().ToList()
            );
        };
        var database = CurrentModRuntime.Value!.Database;
        var list = new List<BestiaryCreatureInfo>();
        foreach (var entitiesValuesDictionary in database.EntitiesValuesDictionaries)
        {
            var valuesDictionary =
                database.FindValuesDictionaryForComponent(entitiesValuesDictionary, typeof(ComponentCreature));
            if (valuesDictionary == null)
            {
                continue;
            }

            string? displayNameKey = null;
            var value = valuesDictionary.GetValue<string>("DisplayName");
            if (value.StartsWith('[') && value.EndsWith("]"))
            {
                var lp = value.Substring(1, value.Length - 2)
                    .Split([":"], StringSplitOptions.RemoveEmptyEntries);
                displayNameKey = lp[1];
                value = Localization.ClientLanguage.Catalog.GetDatabase("DisplayName", displayNameKey);
            }

            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            var order = -1;
            var value2 = entitiesValuesDictionary.GetValue<ValuesDictionary>("CreatureEggData", false);
            var value3 = entitiesValuesDictionary.GetValue<ValuesDictionary>("Character", false);
            if (value2 == null && value3 == null)
            {
                continue;
            }

            if (value2 != null)
            {
                var value4 = value2.GetValue<int>("EggTypeIndex");
                if (value4 < 0)
                {
                    continue;
                }

                order = value4;
            }

            var valuesDictionary2 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentCreatureModel)
                );
            var valuesDictionary3 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentBody)
                );
            var valuesDictionary4 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentHealth)
                );
            var valuesDictionary5 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentMiner)
                );
            var valuesDictionary6 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentLocomotion)
                );
            var valuesDictionary7 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentHerdBehavior)
                );
            var valuesDictionary8 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentMount)
                );
            var valuesDictionary9 =
                database.FindValuesDictionaryForComponent(
                    entitiesValuesDictionary,
                    typeof(ComponentLoot)
                );
            string? descriptionKey = null;
            var dy = valuesDictionary.GetValue<string>("Description");
            if (dy.StartsWith('[') && dy.EndsWith(']'))
            {
                var lp = dy.Substring(1, dy.Length - 2)
                    .Split([":"], StringSplitOptions.RemoveEmptyEntries);
                descriptionKey = lp[1];
                dy = Localization.ClientLanguage.Catalog.GetDatabase("Description", descriptionKey);
            }

            var bestiaryCreatureInfo = new BestiaryCreatureInfo
            {
                Order = order,
                DisplayName = value,
                DisplayNameKey = displayNameKey,
                Description = dy,
                DescriptionKey = descriptionKey,
                ModelName = valuesDictionary2?.GetValue<string>("ModelName") ?? string.Empty,
                TextureOverride = valuesDictionary2?.GetValue<string>("TextureOverride") ?? string.Empty,
                Mass = valuesDictionary3?.GetValue<float>("Mass") ?? 0,
                AttackResilience = valuesDictionary4?.GetValue<float>("AttackResilience") ?? 0,
                AttackPower = valuesDictionary5?.GetValue<float>("AttackPower") ?? 0f,
                MovementSpeed = MathUtils.Max(
                    valuesDictionary6?.GetValue<float>("WalkSpeed") ?? 0,
                    valuesDictionary6?.GetValue<float>("FlySpeed") ?? 0,
                    valuesDictionary6?.GetValue<float>("SwimSpeed") ?? 0
                ),
                JumpHeight = MathUtils.Sqr(valuesDictionary6?.GetValue<float>("JumpSpeed") ?? 0) / 20f,
                IsHerding = valuesDictionary7 != null,
                CanBeRidden = valuesDictionary8 != null,
                HasSpawnerEgg = value2?.GetValue<bool>("ShowEgg") ?? false,
                Loot = valuesDictionary9 != null
                    ? ComponentLoot.ParseLootList(
                        valuesDictionary9.GetValue<ValuesDictionary>("Loot"),
                        CurrentModRuntime.Value!.PreviewCatalog
                    )
                    : []
            };

            if (bestiaryCreatureInfo.TextureOverride == "")
            {
                Log.Debug($"Bestiary creature '{bestiaryCreatureInfo.DisplayName}' has no model texture.");
            }

            if (bestiaryCreatureInfo.ModelName == "")
            {
                Log.Debug($"Bestiary creature '{bestiaryCreatureInfo.DisplayName}' has no model.");
            }

            if (value3 != null && entitiesValuesDictionary.DatabaseObject.Name.ToLower().Contains("female"))
            {
                bestiaryCreatureInfo.AttackPower *= 0.8f;
                bestiaryCreatureInfo.AttackResilience *= 0.8f;
                bestiaryCreatureInfo.MovementSpeed *= 1.03f;
                bestiaryCreatureInfo.JumpHeight *= MathUtils.Sqr(1.03f);
            }

            list.Add(bestiaryCreatureInfo);
        }

        foreach (var item in list.OrderBy(ci => ci.Order))
        {
            _creaturesList.AddItem(item);
        }
    }

    public override void Enter(object[] parameters)
    {
        if (_languageRevision != Localization.ClientLanguage.Revision)
        {
            var creatures = _creaturesList.Items.Cast<BestiaryCreatureInfo>().ToArray();
            _creaturesList.ClearItems();
            foreach (var creature in creatures)
            {
                _creaturesList.AddItem(creature);
            }

            _languageRevision = Localization.ClientLanguage.Revision;
        }

        if (ScreensManager.PreviousScreen != ScreensManager.FindScreen<Screen>("BestiaryDescription"))
        {
            _previousScreen = ScreensManager.PreviousScreen;
        }

        _creaturesList.SelectedItem = null;
    }

    public override void Update()
    {
        if (Input.Back || Input.Cancel || Children.Find<ButtonWidget>("TopBar.Back")!.IsClicked)
        {
            ScreensManager.SwitchScreen(_previousScreen);
        }
    }

    public static void SetupBestiaryModelWidget(
        BestiaryCreatureInfo info,
        ModelWidget modelWidget,
        Vector3 offset,
        bool autoRotate,
        bool autoAspect
    )
    {
        modelWidget.Model = AssetManager.Get<Model>(info.ModelName);
        modelWidget.TextureOverride = AssetManager.Get<Texture2D>(info.TextureOverride);
        var absoluteTransforms = new Matrix[modelWidget.Model.Nodes.Count];
        modelWidget.Model.CopyAbsoluteNodeTransformsTo(absoluteTransforms);
        var boundingBox = modelWidget.Model.CalculateAbsoluteBoundingBox(absoluteTransforms);
        var x = MathUtils.Max(boundingBox.Size().X, 1.4f * boundingBox.Size().Y, boundingBox.Size().Z);
        modelWidget.ViewPosition = new Vector3(boundingBox.Center().X, 1.5f, boundingBox.Center().Z) +
                                   2.6f * MathUtils.Pow(x, 0.75f) * offset;
        modelWidget.ViewTarget = boundingBox.Center();
        modelWidget.ViewFov = 0.3f;
        modelWidget.AutoRotationVector = autoRotate
            ? new Vector3(0f, MathUtils.Clamp(1.7f / boundingBox.Size().Length(), 0.25f, 1.4f), 0f)
            : Vector3.Zero;
        if (!autoAspect)
        {
            return;
        }

        var modelAspectFactor = MathUtils.Clamp(boundingBox.Size().XZ.Length() / boundingBox.Size().Y, 1f, 1.5f);
        modelWidget.Size = new Vector2(modelWidget.Size.Y * modelAspectFactor, modelWidget.Size.Y);
    }
}
