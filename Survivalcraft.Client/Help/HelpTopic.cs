using System.Text.Json.Nodes;

namespace Game.Help;

/// <summary>表示一条按键或手柄绑定说明条目。</summary>
public readonly record struct HelpBinding(string Key, string Action);

/// <summary>表示帮助页面中的单条主题。</summary>
public class HelpTopic
{
    public const string KeyboardId = "controls/keyboard";

    public const string GamepadId = "controls/gamepad";

    public const string HealthId = "survival/health";

    public const string HungerId = "survival/hunger";

    public const string StaminaId = "survival/stamina";

    public const string SleepId = "survival/sleep";

    public const string TemperatureId = "survival/temperature";

    public const string WetnessId = "survival/wetness";

    public const string LevelsId = "survival/levels";

    public const string ClothingId = "survival/clothing";

    public const string AboutId = "about/scnet";

    public const string DisclaimerId = "about/disclaimer";

    // 按 <命名空间>/<主题> 固定内置主题在各分组内的阅读顺序。
    private static readonly string[] _builtInOrder =
    [
        "controls/touch", KeyboardId, GamepadId, "controls/digging", "controls/placing", "controls/interacting",
        "controls/editing", "controls/throwing", "controls/dropping", "controls/splitting", "controls/sneaking",
        "controls/flying", "controls/ladders", "controls/riding", "controls/boats", HealthId, HungerId,
        "survival/food_rot", StaminaId, SleepId, TemperatureId, WetnessId, "survival/sickness", "survival/flu",
        ClothingId, "survival/armor", LevelsId, "survival/respawn", "crafting/mining", "crafting/crafting",
        "crafting/smelting", "crafting/farming", "crafting/buckets", "crafting/dyeing", "crafting/furniture",
        "crafting/electricity", "crafting/pistons", "multiplayer/server_list", "multiplayer/p2p",
        "multiplayer/admission", "multiplayer/player_identity", "multiplayer/hosting", "multiplayer/content_server",
        "multiplayer/mods", "multiplayer/files", AboutId, DisclaimerId
    ];

    public string Id { get; init; } = string.Empty;

    public string Namespace
    {
        get
        {
            var slash = Id.IndexOf('/');
            return slash > 0 ? Id[..slash] : string.Empty;
        }
    }

    public int? Order { get; init; }

    public string Title => $"[Help:{Id}:Title]";

    public string Text => Id == AboutId ? AboutHelpTopic.GetText() : $"[Help:{Id}:value]";

    public IReadOnlyList<HelpBinding> Bindings
    {
        get
        {
            if (Localization.ClientLanguage.Catalog.KeyWords["Help"] is not JsonObject help ||
                help[Id] is not JsonObject topic ||
                topic["Bindings"] is not JsonArray entries)
            {
                return [];
            }

            var result = new List<HelpBinding>(entries.Count);
            foreach (var entry in entries)
            {
                if (entry is not JsonObject obj) { continue; }

                var key = obj["Key"]?.GetValue<string>() ?? string.Empty;
                var action = obj["Action"]?.GetValue<string>() ?? string.Empty;
                if (key.Length > 0 || action.Length > 0)
                {
                    result.Add(new HelpBinding(key, action));
                }
            }

            return result;
        }
    }

    public static int Compare(HelpTopic left, HelpTopic right)
    {
        var leftNs = left.Namespace;
        var rightNs = right.Namespace;
        var leftRank = NamespaceRank(leftNs);
        var rightRank = NamespaceRank(rightNs);
        if (leftRank != rightRank)
        {
            return leftRank.CompareTo(rightRank);
        }

        if (leftRank == 100)
        {
            var nsComparison = string.Compare(leftNs, rightNs, StringComparison.Ordinal);
            if (nsComparison != 0)
            {
                return nsComparison;
            }
        }

        var leftBuiltIn = BuiltInRank(left.Id);
        var rightBuiltIn = BuiltInRank(right.Id);
        if (leftBuiltIn != rightBuiltIn)
        {
            return leftBuiltIn.CompareTo(rightBuiltIn);
        }

        var leftOrder = left.Order ?? int.MaxValue;
        var rightOrder = right.Order ?? int.MaxValue;
        if (leftOrder != rightOrder)
        {
            return leftOrder.CompareTo(rightOrder);
        }

        return string.Compare(left.Id, right.Id, StringComparison.Ordinal);
    }

    public static HelpTopic Create(string id, JsonObject item)
    {
        int? order = null;
        if (item["Order"] is JsonValue orderValue && orderValue.TryGetValue<int>(out var parsedOrder))
        {
            order = parsedOrder;
        }

        return new HelpTopic
        {
            Id = id,
            Order = order
        };
    }

    private static int NamespaceRank(string ns) =>
        ns switch
        {
            "controls" => 0,
            "survival" => 1,
            "crafting" => 2,
            "multiplayer" => 200,
            "about" => int.MaxValue,
            _ => 100
        };

    private static int BuiltInRank(string id)
    {
        var index = Array.IndexOf(_builtInOrder, id);
        return index >= 0 ? index : int.MaxValue;
    }
}
