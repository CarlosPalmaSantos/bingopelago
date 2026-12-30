namespace Bingopelago.Archipelago;

/// <summary>DataStorage schema. Each slot writes only its own keys; the other slots read them.</summary>
public static class StorageKeys
{
    private static string Prefix(string seed, int team, int slot) => $"apbingo_v1_{seed}_{team}_s{slot}";

    /// <summary>int, written with "max": balls called.</summary>
    public static string Applied(string seed, int team, int slot) => Prefix(seed, team, slot) + "_applied";

    /// <summary>list of location IDs, written with "update" (set union): checks marked.</summary>
    public static string Marks(string seed, int team, int slot) => Prefix(seed, team, slot) + "_marks";

    // Read-only keys provided by the Archipelago server.
    public static string SlotData(int slot) => $"_read_slot_data_{slot}";
    public static string Hints(int team, int slot) => $"_read_hints_{team}_{slot}";
    public static string ClientStatus(int team, int slot) => $"_read_client_status_{team}_{slot}";
}
