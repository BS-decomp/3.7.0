namespace VlalStrike.Server;

public readonly record struct RoomInfo(int Id, string Name, GameMode Mode, string Map, int Players, int Max, bool HasPassword, RoundState State);

public sealed class RoomManager
{
    private readonly Dictionary<string, MapData> _maps;
    private readonly Dictionary<int, Room> _rooms = new();
    private readonly int _maxRooms;
    private int _nextId = 1;

    public RoomManager(Dictionary<string, MapData> maps, int maxRooms)
    {
        _maps = maps;
        _maxRooms = maxRooms;
    }

    public int Count => _rooms.Count;

    public int PlayerCount
    {
        get
        {
            int total = 0;
            foreach (Room room in _rooms.Values) total += room.Players.Count;
            return total;
        }
    }

    public Room? Get(int id) => _rooms.TryGetValue(id, out Room? room) ? room : null;

    public List<RoomInfo> Snapshot()
    {
        List<RoomInfo> list = new(_rooms.Count);
        foreach (Room room in _rooms.Values)
        {
            list.Add(new RoomInfo(room.Id, room.Name, room.Mode, room.Map.Name,
                room.Players.Count, room.MaxPlayers, !string.IsNullOrEmpty(room.Password), room.State));
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        return list;
    }

    public Room? Create(string name, string password, GameMode mode, string mapKey, int maxPlayers, float now)
    {
        if (_rooms.Count >= _maxRooms) return null;
        MapData? map = FindMap(mapKey, mode);
        if (map == null) return null;

        int id = _nextId++;
        if (_nextId > 1_000_000) _nextId = 1;
        if (string.IsNullOrWhiteSpace(name)) name = "Room #" + id;
        name = name.Trim();
        if (name.Length > 32) name = name[..32];

        Room room = new(id, name, password ?? "", mode, map, maxPlayers, now);
        _rooms[id] = room;
        Console.WriteLine($"room {id} created \"{name}\" mode={mode} map={map.Category}/{map.Name} max={room.MaxPlayers}");
        return room;
    }

    public void Tick(float now, float dt)
    {
        List<int>? remove = null;
        foreach (Room room in _rooms.Values)
        {
            room.Tick(now, dt);
            if (room.Players.Count == 0 && now - room.LastActivity > 60f)
            {
                remove ??= new List<int>();
                remove.Add(room.Id);
            }
        }
        if (remove != null)
        {
            foreach (int id in remove)
            {
                _rooms.Remove(id);
                Console.WriteLine($"room {id} closed (empty)");
            }
        }
    }

    private MapData? FindMap(string key, GameMode mode)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            if (_maps.TryGetValue(key, out MapData? exact)) return exact;
            foreach (KeyValuePair<string, MapData> kv in _maps)
            {
                if (kv.Key.EndsWith("/" + key, StringComparison.OrdinalIgnoreCase) ||
                    kv.Value.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            }
        }

        List<MapData> candidates = new();
        HashSet<MapData> seen = new();
        foreach (MapData map in _maps.Values)
        {
            if (!seen.Add(map)) continue;
            if (mode == GameMode.Zombie && map.Category.StartsWith("Zombie", StringComparison.OrdinalIgnoreCase))
                candidates.Add(map);
        }
        if (candidates.Count == 0)
        {
            seen.Clear();
            foreach (MapData map in _maps.Values)
            {
                if (!seen.Add(map)) continue;
                candidates.Add(map);
            }
        }
        if (candidates.Count == 0) return null;
        return candidates[Random.Shared.Next(candidates.Count)];
    }
}
