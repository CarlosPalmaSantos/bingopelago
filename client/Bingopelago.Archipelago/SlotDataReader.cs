using Bingopelago.Core;
using Newtonsoft.Json.Linq;

namespace Bingopelago.Archipelago;

public static class SlotDataReader
{
    public const int SupportedSchema = 1;

    public static GameConfig Read(JObject data)
    {
        var schema = Get<int>(data, "schema");
        if (schema != SupportedSchema)
            throw new FormatException($"This game uses data version {schema}, but this app supports version {SupportedSchema}. " +
                                      "Use the app that matches the APWorld.");
        var goal = data["goal"] as JObject ?? throw new FormatException("slot_data has no goal.");
        return new GameConfig(
            Get<string>(data, "seed"),
            Get<int>(data, "max_number"),
            Get<string>(goal, "type") switch
            {
                "lines" => GoalType.Lines,
                "complete_all" => GoalType.CompleteAll,
                var other => throw new FormatException($"Unknown goal '{other}'."),
            },
            Get<int>(goal, "count"),
            Get<bool>(data, "line_checks"),
            Get<int>(data, "starting_balls"),
            Get<int[]>(data, "draw_order")).Validated();
    }

    private static T Get<T>(JObject data, string key)
    {
        try
        {
            if (data[key] is { Type: not JTokenType.Null } token && token.ToObject<T>() is { } value) return value;
        }
        catch (Exception e) when (e is not FormatException)
        {
            throw new FormatException($"slot_data field '{key}' is not valid.", e);
        }
        throw new FormatException($"slot_data has no '{key}'.");
    }
}
