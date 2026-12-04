using System.Text.Json;

namespace VlalStrike.Server;

/// <summary>
/// Map whitelists taken from the client's Resources/others/SceneManager.json.
/// A room is only allowed on a map that the game itself lists for that mode.
/// </summary>
public sealed class MapRules
{
    private static readonly string[] DefaultTdm =
    {
        "Bust", "Office", "Rast", "Nauts", "Tecaza", "Bust 2x2", "Pool", "Villa",
        "Skyline", "Turbine", "Compact", "Upload", "Bust 2", "Apache", "Harage",
        "Storage", "Casta"
    };

    private static readonly string[] DefaultZombie =
    {
        "Battleforce", "Playground", "Bust", "Office", "Nauts", "Turbine"
    };

    public IReadOnlyList<string> Tdm { get; }
    public IReadOnlyList<string> Zombie { get; }

    private readonly HashSet<string> _tdmSet;
    private readonly HashSet<string> _zombieSet;

    private MapRules(IReadOnlyList<string> tdm, IReadOnlyList<string> zombie)
    {
        Tdm = tdm;
        Zombie = zombie;
        _tdmSet = new HashSet<string>(tdm, StringComparer.OrdinalIgnoreCase);
        _zombieSet = new HashSet<string>(zombie, StringComparer.OrdinalIgnoreCase);
    }

    public static MapRules Default => new(DefaultTdm, DefaultZombie);

    public static MapRules Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                Console.WriteLine("modes file not found, using built-in whitelist: " + path);
                return Default;
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            List<string> tdm = ReadList(doc.RootElement, "tdm", DefaultTdm);
            List<string> zombie = ReadList(doc.RootElement, "zombie", DefaultZombie);
            MapRules rules = new(tdm, zombie);
            Console.WriteLine($"map whitelist: tdm={tdm.Count} zombie={zombie.Count} ({path})");
            return rules;
        }
        catch (Exception ex)
        {
            Console.WriteLine("modes file error, using built-in whitelist: " + ex.Message);
            return Default;
        }
    }

    private static List<string> ReadList(JsonElement root, string name, string[] fallback)
    {
        if (root.TryGetProperty(name, out JsonElement element) && element.ValueKind == JsonValueKind.Array)
        {
            List<string> list = new();
            foreach (JsonElement item in element.EnumerateArray())
            {
                string? value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value)) list.Add(value.Trim());
            }
            if (list.Count > 0) return list;
        }
        return fallback.ToList();
    }

    public bool Allows(GameMode mode, string mapName)
    {
        if (string.IsNullOrWhiteSpace(mapName)) return false;
        return mode == GameMode.Zombie ? _zombieSet.Contains(mapName) : _tdmSet.Contains(mapName);
    }

    public IReadOnlyList<string> For(GameMode mode) => mode == GameMode.Zombie ? Zombie : Tdm;
}
