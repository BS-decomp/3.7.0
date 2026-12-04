using System.Numerics;
using System.Text;
using System.Text.Json;

namespace VlalStrike.Server;

public struct SpawnPoint
{
    public Vector3 Position;
    public Vector3 Euler;
    public Vector3 Size;
    public byte Team;
    public byte Flags;
}

public struct Tri
{
    public Vector3 A, B, C;
    public Vector3 Normal;
    public Vector3 Min, Max;
}

public struct BlockDef
{
    public int Id;
    public int Button;
    public int Hp;
    public string Name;
    public Vector3 Min;
    public Vector3 Max;

    public TriggerBox Box => new() { Min = Min, Max = Max };
}

public struct ButtonDef
{
    public int Button;
    public byte Team;
    public string Name;
    public Vector3 Min;
    public Vector3 Max;

    public TriggerBox Box => new() { Min = Min, Max = Max };
}

public sealed class MapData
{
    public string Name = "";
    public string Category = "";
    public string FilePath = "";
    public string Variant = "default";
    public string Key = "";
    public Vector3 Min;
    public Vector3 Max;
    public SpawnPoint[] Spawns = Array.Empty<SpawnPoint>();
    public int BlueIndex = -1;
    public int RedIndex = -1;
    public int[] RandomIndices = Array.Empty<int>();
    public int[] ValidSpawns = Array.Empty<int>();
    public Tri[] Solid = Array.Empty<Tri>();
    public Tri[] Triggers = Array.Empty<Tri>();
    public TeleportTrigger[] Teleports = Array.Empty<TeleportTrigger>();
    public ClimbVolume[] Climbs = Array.Empty<ClimbVolume>();
    public BlockDef[] Blocks = Array.Empty<BlockDef>();
    public ButtonDef[] Buttons = Array.Empty<ButtonDef>();
    public Bvh Bvh = null!;

    public bool IsZombie => Variant == "zombie";

    public static MapData Load(string path)
    {
        using BinaryReader br = new(File.OpenRead(path), Encoding.UTF8);
        string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
        if (magic != "VLMAP001")
            throw new InvalidDataException("bad map magic in " + path);
        uint version = br.ReadUInt32();
        if (version != 1 && version != 2)
            throw new InvalidDataException("unsupported map version " + version);

        MapData map = new()
        {
            Name = br.ReadString(),
            Category = br.ReadString(),
            FilePath = path,
            Variant = version >= 2 ? br.ReadString() : "default"
        };
        map.Min = ReadVec3(br);
        map.Max = ReadVec3(br);

        int spawnCount = checked((int)br.ReadUInt32());
        map.Spawns = new SpawnPoint[spawnCount];
        for (int i = 0; i < spawnCount; i++)
        {
            map.Spawns[i] = new SpawnPoint
            {
                Position = ReadVec3(br),
                Euler = ReadVec3(br),
                Size = ReadVec3(br),
                Team = br.ReadByte(),
                Flags = br.ReadByte()
            };
        }

        map.BlueIndex = br.ReadInt32();
        map.RedIndex = br.ReadInt32();
        int randomCount = checked((int)br.ReadUInt32());
        map.RandomIndices = new int[randomCount];
        for (int i = 0; i < randomCount; i++) map.RandomIndices[i] = br.ReadInt32();

        int solidCount = checked((int)br.ReadUInt32());
        map.Solid = new Tri[solidCount];
        for (int i = 0; i < solidCount; i++)
        {
            Vector3 a = ReadVec3(br);
            Vector3 b = ReadVec3(br);
            Vector3 c = ReadVec3(br);
            map.Solid[i] = MakeTri(a, b, c);
        }

        int triggerCount = checked((int)br.ReadUInt32());
        map.Triggers = new Tri[triggerCount];
        for (int i = 0; i < triggerCount; i++)
        {
            Vector3 a = ReadVec3(br);
            Vector3 b = ReadVec3(br);
            Vector3 c = ReadVec3(br);
            map.Triggers[i] = MakeTri(a, b, c);
        }

        map.Bvh = new Bvh(map.Solid);

        // Some exported maps contain placeholder spawns at (0,0,0) and list
        // them in RandomIndices. Using those puts players inside the floor or
        // on top of the ceiling, so keep only spawns that lie inside the map.
        List<int> valid = new();
        for (int i = 0; i < map.Spawns.Length; i++)
        {
            Vector3 p = map.Spawns[i].Position;
            if (p.X < map.Min.X - 1f || p.X > map.Max.X + 1f) continue;
            if (p.Y < map.Min.Y - 2f || p.Y > map.Max.Y + 2f) continue;
            if (p.Z < map.Min.Z - 1f || p.Z > map.Max.Z + 1f) continue;
            if (p.LengthSquared() < 0.25f && map.Spawns.Length > 1) continue;
            valid.Add(i);
        }
        if (valid.Count == 0)
            for (int i = 0; i < map.Spawns.Length; i++) valid.Add(i);
        map.ValidSpawns = valid.ToArray();

        return map;
    }

    public int[] SpawnOrder(int team)
    {
        List<int> order = new();
        int first = team == 1 ? BlueIndex : team == 2 ? RedIndex : -1;
        if (first >= 0 && Array.IndexOf(ValidSpawns, first) >= 0) order.Add(first);
        if (team == 0)
        {
            foreach (int i in RandomIndices)
                if (Array.IndexOf(ValidSpawns, i) >= 0 && !order.Contains(i)) order.Add(i);
        }
        foreach (int i in ValidSpawns)
            if (!order.Contains(i)) order.Add(i);
        if (order.Count == 0)
            for (int i = 0; i < Spawns.Length; i++) order.Add(i);
        return order.ToArray();
    }

    public SpawnPoint GetSpawnByIndex(int index, Random rng)
    {
        if (index < 0 || index >= Spawns.Length)
            return new SpawnPoint { Position = new Vector3(0, 1, 0), Euler = Vector3.Zero };

        SpawnPoint s = Spawns[index];
        Vector3 p = s.Position;
        if (s.Size.X > 0.01f) p.X += ((float)rng.NextDouble() - 0.5f) * s.Size.X;
        if (s.Size.Z > 0.01f) p.Z += ((float)rng.NextDouble() - 0.5f) * s.Size.Z;
        return new SpawnPoint { Position = p, Euler = s.Euler, Size = s.Size, Team = s.Team };
    }

    public SpawnPoint GetSpawn(int team, Random rng)
    {
        int[] order = SpawnOrder(team);
        int idx = order.Length > 0 ? order[rng.Next(order.Length)] : -1;

        if (idx < 0 || idx >= Spawns.Length)
            return new SpawnPoint { Position = new Vector3(0, 1, 0), Euler = Vector3.Zero };

        return GetSpawnByIndex(idx, rng);
    }

    public float GroundHeight(Vector3 position, float fromHeight, float downDistance)
    {
        Vector3 origin = position + new Vector3(0, fromHeight, 0);
        if (Bvh.Raycast(origin, -Vector3.UnitY, downDistance, out float t, out _))
            return origin.Y - t;
        return position.Y;
    }

    public bool TryGroundHeight(Vector3 position, float fromHeight, float downDistance, out float height)
    {
        Vector3 origin = position + new Vector3(0, fromHeight, 0);
        if (Bvh.Raycast(origin, -Vector3.UnitY, downDistance, out float t, out _))
        {
            height = origin.Y - t;
            return true;
        }
        height = position.Y;
        return false;
    }

    private static Tri MakeTri(Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 n = Vector3.Cross(b - a, c - a);
        if (n.LengthSquared() > 1e-12f) n = Vector3.Normalize(n);
        return new Tri
        {
            A = a,
            B = b,
            C = c,
            Normal = n,
            Min = Vector3.Min(a, Vector3.Min(b, c)),
            Max = Vector3.Max(a, Vector3.Max(b, c))
        };
    }

    private static Vector3 ReadVec3(BinaryReader br)
    {
        return new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
    }
}

public static class MapStore
{
    public static Dictionary<string, MapData> LoadAll(string root)
    {
        Dictionary<string, MapData> maps = new(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("maps directory not found: " + root);

        foreach (string path in Directory.EnumerateFiles(root, "*.vlmap", SearchOption.AllDirectories))
        {
            try
            {
                MapData map = MapData.Load(path);
                bool zombie = path.EndsWith(".zombie.vlmap", StringComparison.OrdinalIgnoreCase);
                map.Variant = zombie ? "zombie" : "default";
                map.Key = Key(map.Category, map.Name, zombie);
                LoadProps(map, path);
                maps[map.Key] = map;
                if (!zombie)
                {
                    maps[map.Name] = map;
                    if (map.Category.Length > 0) maps[map.Category + "/" + map.Name] = map;
                }
                else
                {
                    maps[map.Name + "#zombie"] = map;
                    if (map.Category.Length > 0) maps[map.Category + "/" + map.Name + "#zombie"] = map;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("map load failed " + path + ": " + ex.Message);
            }
        }
        MapTriggers.Load(root, maps);
        return maps;
    }

    public static string Key(string category, string name, bool zombie)
    {
        string key = category.Length > 0 ? category + "/" + name : name;
        return zombie ? key + "#zombie" : key;
    }

    private static void LoadProps(MapData map, string mapPath)
    {
        string propsPath = PropsPath(mapPath);
        if (!File.Exists(propsPath)) return;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(propsPath));
            List<BlockDef> blocks = new();
            List<ButtonDef> buttons = new();
            if (doc.RootElement.TryGetProperty("blocks", out JsonElement bs))
            {
                foreach (JsonElement e in bs.EnumerateArray())
                {
                    blocks.Add(new BlockDef
                    {
                        Id = e.GetProperty("id").GetInt32(),
                        Button = e.GetProperty("button").GetInt32(),
                        Hp = e.TryGetProperty("hp", out JsonElement hp) ? hp.GetInt32() : 50,
                        Name = e.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "",
                        Min = Vec(e.GetProperty("min")),
                        Max = Vec(e.GetProperty("max"))
                    });
                }
            }
            if (doc.RootElement.TryGetProperty("buttons", out JsonElement btns))
            {
                foreach (JsonElement e in btns.EnumerateArray())
                {
                    buttons.Add(new ButtonDef
                    {
                        Button = e.GetProperty("button").GetInt32(),
                        Team = e.TryGetProperty("team", out JsonElement t) ? (byte)t.GetInt32() : (byte)1,
                        Name = e.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "",
                        Min = Vec(e.GetProperty("min")),
                        Max = Vec(e.GetProperty("max"))
                    });
                }
            }
            map.Blocks = blocks.ToArray();
            map.Buttons = buttons.ToArray();
            Console.WriteLine($"props {map.Key}: {map.Blocks.Length} blocks, {map.Buttons.Length} buttons");
        }
        catch (Exception ex)
        {
            Console.WriteLine("props load failed " + propsPath + ": " + ex.Message);
        }
    }

    private static string PropsPath(string mapPath)
    {
        if (mapPath.EndsWith(".zombie.vlmap", StringComparison.OrdinalIgnoreCase))
            return mapPath[..^".zombie.vlmap".Length] + ".props.json";
        return Path.ChangeExtension(mapPath, ".props.json");
    }

    private static Vector3 Vec(JsonElement e)
    {
        return new Vector3(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
    }
}

public static class MapLookup
{
    public static MapData? Find(Dictionary<string, MapData> maps, string key, string category, bool zombie)
    {
        string suffix = zombie ? "#zombie" : "";
        if (!string.IsNullOrWhiteSpace(key))
        {
            string wanted = key.EndsWith("#zombie", StringComparison.OrdinalIgnoreCase) ? key : key + suffix;
            if (maps.TryGetValue(wanted, out MapData? direct)) return direct;
            if (!string.IsNullOrWhiteSpace(category) && maps.TryGetValue(category + "/" + wanted, out MapData? nested)) return nested;

            foreach (KeyValuePair<string, MapData> kv in maps)
            {
                MapData map = kv.Value;
                if (map.IsZombie != zombie) continue;
                if (map.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) return map;
                if (!string.IsNullOrWhiteSpace(category) &&
                    map.Name.Equals(key, StringComparison.OrdinalIgnoreCase) &&
                    map.Category.Equals(category, StringComparison.OrdinalIgnoreCase)) return map;
            }
        }
        return null;
    }

    public static MapData? FindAny(Dictionary<string, MapData> maps, string key, bool zombie)
    {
        return Find(maps, key, "", zombie);
    }
}
