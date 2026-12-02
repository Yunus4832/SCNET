using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

using Content.Packaging;

using Engine.Graphics;

using Game.Help;
using Game.Managers;
using Game.Modding;

using Rendezvous.Protocol;

using ServerSource.Protocol;

using Survivalcraft.Test.Modding;

namespace Survivalcraft.Test.Managers;

[Collection(ConfigFileCollection.Name)]
public sealed class AboutHelpTopicTest
{
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("pt-PT")]
    [InlineData("ru-RU")]
    public void AboutReadsRunningAssembliesAndActualFormatVersions(string culture)
    {
        AssetManager.Initialize();
        using var runtime = GameModRuntime.Start();
        Game.Localization.ClientLanguage.Publish(runtime.Content.CreateLanguageCatalog(culture));
        var topic = HelpTopic.Create(HelpTopic.AboutId, new JsonObject());
        var text = topic.Text;
        Assert.Contains(AboutHelpTopic.ShortBuildVersion(VersionsManager.BuildVersion), text);
        Assert.Contains(
            typeof(Texture2D).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
                .InformationalVersion.Split('+', 2)[0],
            text
        );
        foreach (var (key, value) in new[]
                 {
                     ("GameProtocol", VersionsManager.ProtocolVersion.ToString()),
                     ("ServerSourceProtocol", ServerSourceProtocol.CurrentVersion.ToString()),
                     ("SignalingProtocol", SignalCodec.CurrentVersion.ToString()),
                     ("RelayProtocol", RelayDatagramCodec.CurrentVersion.ToString()),
                     ("PackageFormat", ContentPackageManifest.CurrentFormatVersion.ToString())
                 })
        {
            Assert.Contains($"{Game.Localization.ClientLanguage.Catalog.Get("About", key)}: {value}", text);
        }

        Assert.Contains(RuntimeInformation.ProcessArchitecture.ToString(), text);
        Assert.Contains(AboutHelpTopic.SourceUrl, text);
        Assert.DoesNotContain("[Help:", text);
        Assert.Equal("[Help:controls/keyboard:value]", HelpTopic.Create(HelpTopic.KeyboardId, new JsonObject()).Text);
        Assert.False(
            string.IsNullOrWhiteSpace(Game.Localization.ClientLanguage.Catalog.GetHelpTopic(HelpTopic.AboutId, "Title"))
        );
        Assert.False(
            string.IsNullOrWhiteSpace(
                Game.Localization.ClientLanguage.Catalog.GetHelpTopic(HelpTopic.DisclaimerId, "Title")
            )
        );
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("pt-PT")]
    [InlineData("ru-RU")]
    public void NamespaceGroupedHelpOrderAndBindingsAreValidInEveryLanguage(string culture)
    {
        AssetManager.Initialize();
        using var runtime = GameModRuntime.Start();
        Game.Localization.ClientLanguage.Publish(runtime.Content.CreateLanguageCatalog(culture));
        var topics = (JsonObject)Game.Localization.ClientLanguage.Catalog.KeyWords["Help"]!;
        var list = topics
            .Select(pair => HelpTopic.Create(pair.Key, (JsonObject)pair.Value!))
            .ToList();
        list.Add(HelpTopic.Create("scnet.territory/territory_stone", new JsonObject()));
        list.Sort(HelpTopic.Compare);

        var ids = list.Select(topic => topic.Id).ToArray();
        Assert.Equal("controls/touch", ids[0]);
        Assert.Equal([HelpTopic.AboutId, HelpTopic.DisclaimerId], ids.TakeLast(2));

        var modIndex = Array.IndexOf(ids, "scnet.territory/territory_stone");
        var lastCraftingIndex = Array.FindLastIndex(
            ids,
            id => id.StartsWith("crafting/", StringComparison.Ordinal)
        );
        var firstMultiplayerIndex = Array.FindIndex(
            ids,
            id => id.StartsWith("multiplayer/", StringComparison.Ordinal)
        );
        Assert.True(modIndex > lastCraftingIndex && modIndex < firstMultiplayerIndex);

        var p2p = Array.IndexOf(ids, "multiplayer/p2p");
        Assert.True(p2p >= 0);
        Assert.Equal(
            ["multiplayer/p2p", "multiplayer/admission", "multiplayer/player_identity"],
            ids.Skip(p2p).Take(3)
        );

        foreach (var id in new[] { HelpTopic.KeyboardId, HelpTopic.GamepadId })
        {
            var bindings = HelpTopic.Create(id, new JsonObject()).Bindings;
            Assert.NotEmpty(bindings);
            foreach (var binding in bindings)
            {
                Assert.False(string.IsNullOrWhiteSpace(binding.Key));
                Assert.False(string.IsNullOrWhiteSpace(binding.Action));
            }
        }

        foreach (var key in new[] { "multiplayer/admission", "multiplayer/player_identity" })
        {
            Assert.False(
                string.IsNullOrWhiteSpace(Game.Localization.ClientLanguage.Catalog.GetHelpTopic(key, "Title"))
            );
            Assert.False(
                string.IsNullOrWhiteSpace(Game.Localization.ClientLanguage.Catalog.GetHelpTopic(key, "value"))
            );
        }
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("pt-PT")]
    [InlineData("ru-RU")]
    public void LocalizedHelpBodiesRenderWithoutBrokenEscapeSequences(string culture)
    {
        AssetManager.Initialize();
        using var runtime = GameModRuntime.Start();
        Game.Localization.ClientLanguage.Publish(runtime.Content.CreateLanguageCatalog(culture));
        var topics = (JsonObject)Game.Localization.ClientLanguage.Catalog.KeyWords["Help"]!;
        foreach (var (key, _) in topics)
        {
            if (key is HelpTopic.KeyboardId or HelpTopic.GamepadId)
            {
                continue;
            }

            var text = Game.Localization.ClientLanguage.Catalog.GetHelpTopic(key, "value");
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(text.Trim(), text);
            Assert.DoesNotContain("\n\n\n", text);
            Assert.DoesNotMatch(@"\\(?:\s|[nrt])", text);
        }
    }

    [Theory]
    [InlineData("0.1.2+123456789abcdef", "0.1.2+12345678")]
    [InlineData("0.1.2-beta.1+abcdef0123456789", "0.1.2-beta.1+abcdef01")]
    [InlineData("0.1.2+1234", "0.1.2+1234")]
    [InlineData("0.1.2", "0.1.2")]
    public void DisplayUsesAtMostEightRevisionCharacters(string full, string expected)
    {
        Assert.Equal(expected, AboutHelpTopic.ShortBuildVersion(full));
    }

    [Fact]
    public void SignalCodecUsesTheDisplayedWireVersionAndRejectsOthers()
    {
        var bytes = SignalCodec.Encode(new SignalMessage("probe", Guid.NewGuid()));
        Assert.Equal(SignalCodec.CurrentVersion, bytes[4]);
        Assert.True(SignalCodec.TryDecode(bytes, out _));
        bytes[4]++;
        Assert.False(SignalCodec.TryDecode(bytes, out _));
    }

    [Fact]
    public void RelayCodecUsesTheDisplayedWireVersionAndRejectsOthers()
    {
        var key = new byte[32];
        var bytes = RelayDatagramCodec.Encode(Guid.NewGuid(), 0, 1, key, new byte[] { 1 });
        Assert.Equal(RelayDatagramCodec.CurrentVersion, bytes[4]);
        Assert.True(RelayDatagramCodec.TryDecode(bytes, key, out _));
        bytes[4]++;
        Assert.False(RelayDatagramCodec.TryDecode(bytes, key, out _));
    }
}
