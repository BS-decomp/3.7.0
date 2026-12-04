using System.Diagnostics;
using System.Net;
using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;

namespace VlalStrike.Server;

public static class Bot
{
    private const float Rad2Deg = 180f / MathF.PI;

    private sealed class Shared
    {
        public int RoomId;
        public readonly Dictionary<string, MapData> Maps = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, NavMesh> Navs = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<RoomEntry> Rooms = new();
        public float RoomsAt;
        public int RoomsVersion;
    }

    private readonly record struct RoomEntry(
        int Id, string Name, byte Mode, string Map, int Players, int Max, bool HasPassword, byte State);

    private sealed class BotClient
    {
        public readonly NetManager Net;
        public readonly EventBasedNetListener Listener;
        public NetPeer? Peer;
        public string Name = "";
        public string Token = "";
        public readonly Shared Shared;
        public int JoinedRoomId;
        public ushort MyId;
        public byte MyTeam;
        public bool Zombie;
        public byte Mode;
        public Vector3 MyPos;
        public bool Joined;
        public uint Seq;
        public int SnapshotCount;
        public int CreateRoom = -1;
        public int JoinRoom = -1;
        public string RequestedMap = "Office";
        public string CreateRoomName = "";
        public bool Auto;
        public int DesiredRoom = -1;
        public bool AutoCreatedRoom;
        public float JoinedAt;
        public float LastRoomListAt;
        public float ClockNow;
        public float LastPingAt;
        public float Yaw;
        public float Pitch;
        public bool CanFire;
        public bool Move;
        public bool Aim;
        public float LastJoinTry;
        public readonly Dictionary<int, (Vector3 Pos, byte Team, bool Alive)> Targets = new();

        // AI state
        public readonly Random Rng;
        public MapData? Map;
        public NavMesh? Nav;
        public readonly List<Vector3> Path = new();
        public readonly List<bool> PathJumps = new();
        public int PathIndex;
        public float PathAt;
        public Vector3 PathGoal;
        public float NextPathAt;
        public readonly List<int> FitCache = new();
        public Vector3 Goal;
        public bool HasGoal;
        public float GoalAt;
        public float NextInputAt;
        public float LastAiAt;
        public float NextStuckAt;
        public Vector3 StuckPos;
        public int Stuck;
        public float NextJumpAt;
        public bool JumpQueued;
        public int TargetId = -1;
        public float TargetSeenAt;
        public bool Firing;
        public float FireUntil;
        public float NextBurstAt;
        public float AimJitterYaw;
        public float AimJitterPitch;
        public float NextJitterAt;
        public int StrafeDir = 1;
        public float NextStrafeAt;
        public float NextWeaponAt;
        public int WeaponSlot = 2;
        public int WeaponId = 12;
        public int WeaponSkinId = 0;
        public Vector3 HeldWish;
        public float NextDecisionAt;
        public float NextWalkAt;
        public float WalkUntil;
        public float NextFleeGoalAt;
        public Vector3 LastThreat;
        public float LastThreatAt;
        public bool HasLastThreat;
        public float NextRepathAt;
        public float CampUntil;
        public bool GoalIsClimb;

        public BotClient(string name, Shared shared, int accountIndex = 0)
        {
            Name = name;
            Shared = shared;
            Rng = new Random(name.GetHashCode() ^ Environment.TickCount ^ accountIndex);
            Token = NameRules.Sha256Hex("vlal-bot-token-" + name + "-" + accountIndex);
            Listener = new EventBasedNetListener();
            Net = new NetManager(Listener) { UnconnectedMessagesEnabled = true, AutoRecycle = true };
            Listener.PeerConnectedEvent += peer =>
            {
                Peer = peer;
                NetDataWriter w = new();
                w.Put(Protocol.CHello);
                w.Put(Protocol.Version);
                w.Put(Token);
                peer.Send(w, DeliveryMethod.ReliableOrdered);
                Console.WriteLine($"[{Name}] connected, hello sent");
            };
            Listener.NetworkReceiveEvent += OnReceive;
            Listener.PeerDisconnectedEvent += (peer, info) => Console.WriteLine($"[{Name}] disconnected: {info.Reason}");
        }

        private void OnReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod delivery)
        {
            try
            {
                byte type = reader.GetByte();
                switch (type)
                {
                    case Protocol.SHello:
                    {
                        ushort id = reader.GetUShort();
                        string serverName = reader.GetString();
                        int version = reader.GetInt();
                        float time = reader.GetFloat();
                        string account = reader.GetString();
                        string name = reader.GetString();
                        long currency = reader.GetLong();
                        long xp = reader.GetLong();
                        int kills = reader.GetInt();
                        int deaths = reader.GetInt();
                        int items = reader.GetUShort();
                        MyId = id;
                        Console.WriteLine($"[{Name}] hello from {serverName} v{version} id={id} account={account} name=\"{name}\" money={currency} xp={xp} kd={kills}/{deaths} items={items}");
                        if (string.IsNullOrEmpty(name))
                        {
                            NetDataWriter w = new();
                            w.Put(Protocol.CSetName);
                            w.Put(Name);
                            peer.Send(w, DeliveryMethod.ReliableOrdered);
                            Console.WriteLine($"[{Name}] name empty, set name sent");
                        }
                        else
                        {
                            CreateOrJoin(peer);
                        }
                        break;
                    }
                    case Protocol.SNameOk:
                    {
                        string name = reader.GetString();
                        Console.WriteLine($"[{Name}] name accepted: {name}");
                        CreateOrJoin(peer);
                        break;
                    }
                    case Protocol.SNameDeny:
                    {
                        string reason = reader.GetString();
                        Console.WriteLine($"[{Name}] name denied: {reason}");
                        break;
                    }
                    case Protocol.SJoinOk:
                    {
                        ushort id = reader.GetUShort();
                        int roomId = reader.GetInt();
                        byte mode = reader.GetByte();
                        string map = reader.GetString();
                        string category = reader.GetString();
                        byte team = reader.GetByte();
                        float x = reader.GetFloat();
                        float y = reader.GetFloat();
                        float z = reader.GetFloat();
                        float yaw = reader.GetFloat();
                        byte tick = reader.GetByte();
                        byte state = reader.GetByte();
                        reader.GetByte(); // max players
                        ushort blue = reader.GetUShort();
                        ushort red = reader.GetUShort();
                        float timer = reader.GetFloat();
                        bool wasCreate = CreateRoom >= 0;
                        Joined = true;
                        JoinedRoomId = roomId;
                        JoinedAt = (float)Environment.TickCount64 / 1000f;
                        if (!Auto) Shared.RoomId = roomId;
                        if (Auto && wasCreate) AutoCreatedRoom = true;
                        CreateRoom = -1;
                        JoinRoom = -1;
                        DesiredRoom = roomId;
                        MyTeam = team;
                        Zombie = false;
                        Mode = mode;
                        MyPos = new Vector3(x, y, z);
                        Yaw = yaw;
                        Pitch = 0f;
                        RequestedMap = map;
                        Map = ResolveMap(map, category);
                        Nav = Map != null ? GetNav(Map) : null;
                        HasGoal = false;
                        GoalAt = 0f;
                        NextWeaponAt = 0f;
                        NextInputAt = 0f;
                        Path.Clear();
                        PathJumps.Clear();
                        PathIndex = 0;
                        PathAt = 0f;
                        Console.WriteLine($"[{Name}] joined room={roomId} mode={mode} map={category}/{map} team={team} spawn=({x:F1},{y:F1},{z:F1}) yaw={yaw:F1} tick={tick} state={state} score={blue}:{red} timer={timer:F0} navmap={(Map != null ? "yes" : "no")} navnodes={Nav?.Nodes.Length ?? 0}");
                        SendWeapon();
                        break;
                    }
                    case Protocol.SJoinDeny:
                        Console.WriteLine($"[{Name}] denied: {reader.GetString()}");
                        if (Auto)
                        {
                            DesiredRoom = -1;
                            JoinRoom = -1;
                            CreateRoom = -1;
                            LastJoinTry = 0f;
                        }
                        break;
                    case Protocol.SSnapshot:
                    {
                        uint tick = reader.GetUInt();
                        float time = reader.GetFloat();
                        byte state = reader.GetByte();
                        ushort blue = reader.GetUShort();
                        ushort red = reader.GetUShort();
                        float timer = reader.GetFloat();
                        int count = reader.GetByte();
                        string players = "";
                        for (int i = 0; i < count; i++)
                        {
                            ushort id = reader.GetUShort();
                            byte flags = reader.GetByte();
                            byte team = reader.GetByte();
                            float x = reader.GetFloat();
                            float y = reader.GetFloat();
                            float z = reader.GetFloat();
                            float yaw = reader.GetFloat();
                            float pitch = reader.GetFloat();
                            ushort health = reader.GetUShort();
                            byte slot = reader.GetByte();
                            reader.GetUShort(); // weapon id
                            reader.GetUShort(); // weapon skin
                            ushort kills = reader.GetUShort();
                            ushort deaths = reader.GetUShort();
                            Vector3 pos = new(x, y, z);
                            if (id == MyId)
                            {
                                MyPos = pos;
                                MyTeam = team;
                            }
                            Targets[id] = (pos, team, (flags & 1) != 0);
                            if (i < 4)
                                players += $" [{id} t{team} h{health} p({x:F1},{y:F1},{z:F1}) f{flags}]";
                        }
                        SnapshotCount++;
                        if (SnapshotCount % 30 == 0)
                            Console.WriteLine($"[{Name}] snap {SnapshotCount} tick={tick} state={state} score={blue}:{red} timer={timer:F0}{players}");
                        break;
                    }
                    case Protocol.SEvent:
                    {
                        byte kind = reader.GetByte();
                        if (kind == Protocol.EShot)
                        {
                            ushort shooter = reader.GetUShort();
                            byte weapon = reader.GetByte();
                            float x = reader.GetFloat(); float y = reader.GetFloat(); float z = reader.GetFloat();
                            float dx = reader.GetFloat(); float dy = reader.GetFloat(); float dz = reader.GetFloat();
                            float ex = reader.GetFloat(); float ey = reader.GetFloat(); float ez = reader.GetFloat();
                            ushort hitId = reader.GetUShort();
                            byte hit = reader.GetByte();
                            byte head = reader.GetByte();
                            reader.GetUShort(); // weapon id
                            reader.GetUShort(); // weapon skin
                            if (hit == 1) Console.WriteLine($"[{Name}] shot by {shooter} hit={hitId} head={head}");
                        }
                        else if (kind == Protocol.EDeath)
                        {
                            ushort victim = reader.GetUShort();
                            string victimName = reader.GetString();
                            byte victimTeam = reader.GetByte();
                            ushort killer = reader.GetUShort();
                            string killerName = reader.GetString();
                            byte killerTeam = reader.GetByte();
                            byte slot = reader.GetByte();
                            byte head = reader.GetByte();
                            ushort weaponId = reader.GetUShort();
                            ushort skinId = reader.GetUShort();
                            ushort damage = reader.GetUShort();
                            float px = reader.GetFloat(); float py = reader.GetFloat(); float pz = reader.GetFloat();
                            Console.WriteLine($"[{Name}] death {killerName}#{killer} -> {victimName}#{victim} weapon={weaponId}/{skinId} slot={slot} head={head} dmg={damage} at=({px:F1},{py:F1},{pz:F1})");
                            if (victim == MyId)
                            {
                                HasGoal = false;
                                Firing = false;
                                NextWeaponAt = 0f;
                            }
                        }
                        else if (kind == Protocol.ERespawn)
                        {
                            ushort id = reader.GetUShort();
                            byte team = reader.GetByte();
                            byte zombie = reader.GetByte();
                            ushort health = reader.GetUShort();
                            ushort maxHealth = reader.GetUShort();
                            byte slot = reader.GetByte();
                            float x = reader.GetFloat(); float y = reader.GetFloat(); float z = reader.GetFloat();
                            float yaw = reader.GetFloat();
                            if (id == MyId)
                            {
                                MyPos = new Vector3(x, y, z);
                                MyTeam = team;
                                Zombie = zombie == 1;
                                Yaw = yaw;
                                Pitch = 0f;
                                HasGoal = false;
                                Firing = false;
                                Stuck = 0;
                                NextWeaponAt = 0f;
                                Path.Clear();
                                PathJumps.Clear();
                                PathIndex = 0;
                                PathAt = 0f;
                                Console.WriteLine($"[{Name}] respawn me at ({x:F1},{y:F1},{z:F1}) team={team} zombie={zombie} hp={health}/{maxHealth} slot={slot}");
                            }
                        }
                        else if (kind == Protocol.ERound)
                        {
                            byte state = reader.GetByte();
                            ushort blue = reader.GetUShort();
                            ushort red = reader.GetUShort();
                            float timer = reader.GetFloat();
                            string msg = reader.GetString();
                            Console.WriteLine($"[{Name}] round state={state} score={blue}:{red} timer={timer:F0} msg={msg}");
                        }
                        else if (kind == Protocol.EDamage)
                        {
                            ushort target = reader.GetUShort();
                            ushort attacker = reader.GetUShort();
                            ushort damage = reader.GetUShort();
                            ushort health = reader.GetUShort();
                            float x = reader.GetFloat(); float y = reader.GetFloat(); float z = reader.GetFloat();
                            if (attacker == MyId || target == MyId) Console.WriteLine($"[{Name}] damage target={target} attacker={attacker} dmg={damage} hp={health}");
                        }
                        else if (kind == Protocol.EWeapon)
                        {
                            reader.GetUShort(); // player id
                            reader.GetByte();   // slot
                            reader.GetUShort(); // weapon id
                            reader.GetUShort(); // skin
                        }
                        else if (kind == Protocol.EChat)
                        {
                            reader.GetUShort();
                            reader.GetString();
                            reader.GetByte();
                            reader.GetString();
                        }
                        break;
                    }
                    case Protocol.SCorrect:
                    {
                        float cx = reader.GetFloat();
                        float cy = reader.GetFloat();
                        float cz = reader.GetFloat();
                        float cyaw = reader.GetFloat();
                        MyPos = new Vector3(cx, cy, cz);
                        Yaw = cyaw;
                        HasGoal = false;
                        break;
                    }
                    case Protocol.SPlayers:
                    {
                        int count = reader.GetByte();
                        for (int i = 0; i < count; i++)
                        {
                            reader.GetUShort();
                            reader.GetString();
                            reader.GetByte();
                            reader.GetByte();
                            reader.GetUShort();
                            reader.GetUShort();
                        }
                        break;
                    }
                    case Protocol.SPong:
                        break;
                    case Protocol.SRoomList:
                    {
                        int count = reader.GetUShort();
                        Shared.Rooms.Clear();
                        for (int i = 0; i < count; i++)
                        {
                            int id = reader.GetInt();
                            string name = reader.GetString();
                            byte mode = reader.GetByte();
                            string map = reader.GetString();
                            int players = reader.GetByte();
                            int max = reader.GetByte();
                            bool password = reader.GetBool();
                            byte state = reader.GetByte();
                            Shared.Rooms.Add(new RoomEntry(id, name, mode, map, players, max, password, state));
                        }
                        Shared.RoomsAt = (float)Environment.TickCount64 / 1000f;
                        Shared.RoomsVersion++;
                        break;
                    }
                    case Protocol.SLeft:
                        Console.WriteLine($"[{Name}] left room");
                        Joined = false;
                        JoinedRoomId = 0;
                        DesiredRoom = -1;
                        JoinRoom = -1;
                        CreateRoom = -1;
                        if (!Auto) Shared.RoomId = 0;
                        break;
                    default:
                        Console.WriteLine($"[{Name}] packet {type}");
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{Name}] packet error {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                reader.Recycle();
            }
        }

        private NavMesh? GetNav(MapData map)
        {
            if (Shared.Navs.TryGetValue(map.Name, out NavMesh? nav)) return nav;
            long started = Environment.TickCount64;
            nav = NavMesh.Build(map);
            Shared.Navs[map.Name] = nav;
            Console.WriteLine($"[{Name}] nav {map.Name}: {nav.Nodes.Length} nodes in {Environment.TickCount64 - started} ms");
            return nav;
        }

        private bool SetPath(Vector3 goal, float now, bool force = false)
        {
            if (Nav == null) return false;
            if (!force && Path.Count > 0 && now - PathAt < 0.6f && HorizontalDist(goal, PathGoal) < 3f)
                return true;

            Path.Clear();
            PathJumps.Clear();
            PathGoal = goal;
            PathAt = now;
            PathIndex = 0;
            if (!Nav.FindPath(MyPos, goal, Path, PathJumps) || Path.Count == 0) return false;
            return true;
        }

        private bool FollowPath(float now, out Vector3 wish, out bool jump)
        {
            wish = Vector3.Zero;
            jump = false;
            if (Path.Count == 0 || PathIndex >= Path.Count) return false;
            if (now - PathAt > 12f) return false;

            for (int guard = 0; guard < 5 && PathIndex < Path.Count; guard++)
            {
                Vector3 wp = Path[PathIndex];
                float dx = wp.X - MyPos.X;
                float dz = wp.Z - MyPos.Z;
                if (dx * dx + dz * dz > 0.64f) break;
                PathIndex++;
            }
            if (PathIndex >= Path.Count) return false;

            Vector3 target = Path[PathIndex];
            Vector3 to = target - MyPos;
            to.Y = 0f;
            if (to.LengthSquared() < 0.0001f) return false;

            wish = Vector3.Normalize(to);
            if (PathJumps.Count > PathIndex && PathJumps[PathIndex])
                jump = true;
            else if (target.Y > MyPos.Y + 0.5f && HorizontalDist(MyPos, target) < 1.25f)
                jump = true;
            return true;
        }

        private bool TrySetRoamPath(float now)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                int index = Nav.RandomNode(Rng);
                Vector3 goal = Nav.Nodes[index].Pos;
                if (HorizontalDist(goal, MyPos) < 5f) continue;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                return true;
            }
            return false;
        }

        private bool TrySetFleePath(float now, Vector3 threat)
        {
            HasGoal = false;
            if (Nav == null || Nav.Nodes.Length == 0) return false;

            float current = HorizontalDist(MyPos, threat);
            List<(int Index, float Score)> candidates = new();

            for (int i = 0; i < Nav.Nodes.Length; i++)
            {
                Vector3 p = Nav.Nodes[i].Pos;
                float dThreat = HorizontalDist(p, threat);
                if (dThreat < current + 2.5f || dThreat < 12f) continue;

                float height = p.Y - MyPos.Y;
                if (height < -0.8f) continue;

                float dMe = HorizontalDist(p, MyPos);
                if (dMe < 5f || dMe > 45f) continue;

                float score = dThreat * 0.9f + MathF.Max(0f, height) * 12f -
                              MathF.Abs(dMe - 16f) * 0.5f;
                if (height > 0.35f) score += 5f;
                if (p.Y > MyPos.Y + 2.5f) score += 4f;
                candidates.Add((i, score));
            }

            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            int tries = Math.Min(6, candidates.Count);
            for (int k = 0; k < tries; k++)
            {
                Vector3 goal = Nav.Nodes[candidates[k].Index].Pos;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                GoalIsClimb = goal.Y > MyPos.Y + 0.4f;
                return true;
            }

            for (int attempt = 0; attempt < 24; attempt++)
            {
                int index = Nav.RandomNode(Rng);
                Vector3 goal = Nav.Nodes[index].Pos;
                if (HorizontalDist(goal, threat) < current + 2f) continue;
                if (HorizontalDist(goal, MyPos) < 4f) continue;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                GoalIsClimb = goal.Y > MyPos.Y + 0.4f;
                return true;
            }
            return false;
        }

        private MapData? ResolveMap(string map, string category)
        {
            if (Shared.Maps.TryGetValue(map, out MapData? found)) return found;
            if (!string.IsNullOrEmpty(category) && Shared.Maps.TryGetValue(category + "/" + map, out found)) return found;
            return null;
        }

        private void CreateOrJoin(NetPeer peer)
        {
            if (CreateRoom >= 0)
            {
                NetDataWriter w = new();
                w.Put(Protocol.CCreateRoom);
                w.Put(string.IsNullOrEmpty(CreateRoomName) ? Name + " room" : CreateRoomName);
                w.Put("");
                w.Put((byte)CreateRoom);
                w.Put(RequestedMap);
                w.Put((byte)12);
                peer.Send(w, DeliveryMethod.ReliableOrdered);
                LastJoinTry = ClockNow;
                Console.WriteLine($"[{Name}] create room map={RequestedMap} mode={CreateRoom}");
            }
            else if (JoinRoom >= 0)
            {
                NetDataWriter w = new();
                w.Put(Protocol.CJoinRoom);
                w.Put(JoinRoom);
                w.Put("");
                peer.Send(w, DeliveryMethod.ReliableOrdered);
                LastJoinTry = ClockNow;
            }
        }

        public void RequestRoomList()
        {
            if (Peer == null) return;
            NetDataWriter w = new();
            w.Put(Protocol.CRoomList);
            Peer.Send(w, DeliveryMethod.ReliableOrdered);
        }

        public void LeaveRoom()
        {
            if (Peer != null)
            {
                NetDataWriter w = new();
                w.Put(Protocol.CLeaveRoom);
                Peer.Send(w, DeliveryMethod.ReliableOrdered);
            }
            Joined = false;
            JoinedRoomId = 0;
            DesiredRoom = -1;
            JoinRoom = -1;
            CreateRoom = -1;
            AutoCreatedRoom = false;
            Path.Clear();
            PathJumps.Clear();
            PathIndex = 0;
        }

        public void Start(string host, int port)
        {
            Net.Start();
            Net.Connect(host, port, Protocol.ConnectionKey);
        }

        public void Poll(float dt, float now)
        {
            ClockNow = now;
            Net.PollEvents();
            if (Peer == null) return;

            if (!Joined)
            {
                if (!Auto && JoinRoom < 0 && CreateRoom < 0 && Shared.RoomId > 0)
                    JoinRoom = Shared.RoomId;

                if (now - LastPingAt > 2f)
                {
                    LastPingAt = now;
                    NetDataWriter ping = new();
                    ping.Put(Protocol.CPing);
                    ping.Put(now);
                    Peer.Send(ping, DeliveryMethod.Unreliable);
                }

                if (now - LastJoinTry > 0.8f)
                {
                    if (CreateRoom >= 0)
                    {
                        LastJoinTry = now;
                        NetDataWriter w = new();
                        w.Put(Protocol.CCreateRoom);
                        w.Put(string.IsNullOrEmpty(CreateRoomName) ? Name + " room" : CreateRoomName);
                        w.Put("");
                        w.Put((byte)CreateRoom);
                        w.Put(RequestedMap);
                        w.Put((byte)12);
                        Peer.Send(w, DeliveryMethod.ReliableOrdered);
                    }
                    else if (JoinRoom >= 0)
                    {
                        LastJoinTry = now;
                        NetDataWriter j = new();
                        j.Put(Protocol.CJoinRoom);
                        j.Put(JoinRoom);
                        j.Put("");
                        Peer.Send(j, DeliveryMethod.ReliableOrdered);
                    }
                }
                return;
            }

            if (now < NextInputAt) return;
            float aiDt = MathF.Max(0.005f, now - LastAiAt);
            LastAiAt = now;
            NextInputAt = now + 1f / 30f;

            if (now >= NextWeaponAt)
            {
                SendWeapon();
                NextWeaponAt = now + 30f;
            }

            UpdateAi(now, MathF.Min(aiDt, 0.1f));
        }

        private void SendWeapon()
        {
            if (Peer == null) return;
            int slot = Zombie ? 0 : WeaponSlot;
            int id = Zombie ? 17 : WeaponId;
            int skin = Zombie ? 0 : WeaponSkinId;
            NetDataWriter w = new();
            w.Put(Protocol.CSelectWeapon);
            w.Put((byte)slot);
            w.Put((ushort)id);
            w.Put((ushort)skin);
            Peer.Send(w, DeliveryMethod.ReliableOrdered);
            Console.WriteLine($"[{Name}] select weapon slot={slot} id={id}");
        }

        private void UpdateAi(float now, float dt)
        {
            bool zombieMode = Mode == 7;
            bool survivor = zombieMode && !Zombie;
            bool zombie = zombieMode && Zombie;

            bool hasVisible = false;
            int visibleId = -1;
            float visibleDist = 0f;
            if (Aim) hasVisible = TryFindTarget(out visibleId, out visibleDist);
            Vector3 visiblePos = hasVisible ? Targets[visibleId].Pos : Vector3.Zero;
            float visibleYaw = 0f;
            float visiblePitch = 0f;

            if (hasVisible)
            {
                if (visibleId != TargetId)
                {
                    TargetId = visibleId;
                    TargetSeenAt = now;
                }

                Vector3 aimPoint = visiblePos + new Vector3(0f, 1.15f, 0f);
                Vector3 eye = MyPos + new Vector3(0f, 1.62f, 0f);
                Vector3 delta = aimPoint - eye;
                float horiz = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
                visibleYaw = MathF.Atan2(delta.X, delta.Z) * Rad2Deg;
                visiblePitch = -MathF.Atan2(delta.Y, MathF.Max(0.01f, horiz)) * Rad2Deg;

                if (now >= NextJitterAt)
                {
                    NextJitterAt = now + 0.35f + (float)Rng.NextDouble() * 0.4f;
                    float spread = 1.2f + MathF.Min(3.5f, visibleDist * 0.07f);
                    AimJitterYaw = ((float)Rng.NextDouble() - 0.5f) * spread;
                    AimJitterPitch = ((float)Rng.NextDouble() - 0.5f) * spread * 0.7f;
                }
            }
            else
            {
                TargetId = -1;
                Firing = false;
            }

            Vector3 threat = Vector3.Zero;
            float threatDist = 0f;
            bool hasThreat = false;
            if (survivor) hasThreat = TryNearestThreat(2, 48f, out threat, out threatDist);
            else if (zombie) hasThreat = TryNearestThreat(1, 140f, out threat, out threatDist);

            if (hasThreat)
            {
                LastThreat = threat;
                LastThreatAt = now;
                HasLastThreat = true;
            }

            Vector3 wish = Vector3.Zero;
            bool fireNow = false;
            bool sprint = false;
            bool jumpNow = false;

            if (survivor)
            {
                if (hasThreat)
                {
                    if (now >= NextRepathAt || !HasGoal || now - GoalAt > 3.5f ||
                        HorizontalDist(MyPos, Goal) < 1.6f)
                    {
                        NextRepathAt = now + 0.8f + (float)Rng.NextDouble() * 0.5f;
                        TrySetFleePath(now, threat);
                    }

                    if (FollowPath(now, out wish, out bool pathJump))
                    {
                        if (pathJump) jumpNow = true;
                    }
                    else
                    {
                        Vector3 away = MyPos - threat;
                        away.Y = 0f;
                        if (away.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(away), 2.2f);
                        if (wish.LengthSquared() < 0.0001f) jumpNow = true;
                    }
                    sprint = true;
                }
                else
                {
                    if (now < CampUntil)
                    {
                        wish = Vector3.Zero;
                    }
                    else
                    {
                        if (!HasGoal || now - GoalAt > 18f || HorizontalDist(MyPos, Goal) < 1.6f)
                            TrySetPatrolPath(now);

                        if (FollowPath(now, out wish, out bool pathJump))
                        {
                            if (pathJump) jumpNow = true;
                        }
                        else if (HasGoal)
                        {
                            Vector3 to = Goal - MyPos;
                            to.Y = 0f;
                            if (to.LengthSquared() > 0.01f)
                                wish = ChooseDirection(Vector3.Normalize(to), 2.2f);
                            if (wish.LengthSquared() < 0.0001f) jumpNow = true;
                        }

                        if (IsHighGround()) CampUntil = now + 5f + (float)Rng.NextDouble() * 8f;
                    }
                }
            }
            else if (zombie)
            {
                if (hasThreat)
                {
                    if (now >= NextRepathAt || !HasGoal || now - GoalAt > 2.5f ||
                        HorizontalDist(threat, PathGoal) > 2.6f)
                    {
                        NextRepathAt = now + 0.50f + (float)Rng.NextDouble() * 0.35f;
                        if (!TrySetChasePath(now, threat)) HasGoal = false;
                    }

                    if (FollowPath(now, out wish, out bool pathJump))
                    {
                        if (pathJump) jumpNow = true;
                    }
                    else if (HasGoal)
                    {
                        Vector3 to = Goal - MyPos;
                        to.Y = 0f;
                        if (to.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(to), 2.0f);
                    }
                    else
                    {
                        Vector3 to = threat - MyPos;
                        to.Y = 0f;
                        if (to.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(to), 2.0f);
                    }

                    float hd = HorizontalDist(MyPos, threat);
                    if (threat.Y > MyPos.Y + 0.45f && hd < 3.4f)
                    {
                        Vector3 up = threat - MyPos;
                        up.Y = 0f;
                        if (up.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(up), 2.0f);
                        if (wish.LengthSquared() < 0.0001f || hd < 2.3f) jumpNow = true;
                    }
                    sprint = true;
                }
                else if (HasLastThreat && now - LastThreatAt < 12f)
                {
                    if (now >= NextRepathAt || !HasGoal ||
                        HorizontalDist(LastThreat, PathGoal) > 3f)
                    {
                        NextRepathAt = now + 0.8f;
                        if (!TrySetChasePath(now, LastThreat)) HasGoal = false;
                    }

                    if (FollowPath(now, out wish, out bool pathJump))
                    {
                        if (pathJump) jumpNow = true;
                    }
                    else if (HasGoal)
                    {
                        Vector3 to = Goal - MyPos;
                        to.Y = 0f;
                        if (to.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(to), 2.0f);
                    }
                    sprint = true;
                }
                else if (Move)
                {
                    if (!HasGoal || now - GoalAt > 16f || HorizontalDist(MyPos, Goal) < 1.6f)
                        TrySetRoamPath(now);

                    if (FollowPath(now, out wish, out bool pathJump))
                    {
                        if (pathJump) jumpNow = true;
                    }
                    else if (HasGoal)
                    {
                        Vector3 to = Goal - MyPos;
                        to.Y = 0f;
                        if (to.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(to), 2.0f);
                    }
                }
            }
            else if (hasVisible)
            {
                if (visibleDist > 26f)
                {
                    if (now >= NextRepathAt || !HasGoal ||
                        HorizontalDist(visiblePos, PathGoal) > 3f)
                    {
                        NextRepathAt = now + 0.6f;
                        if (!TrySetChasePath(now, visiblePos)) HasGoal = false;
                    }

                    if (FollowPath(now, out wish, out bool pathJump))
                    {
                        if (pathJump) jumpNow = true;
                    }
                    else
                    {
                        Vector3 to = visiblePos - MyPos;
                        to.Y = 0f;
                        if (to.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(to), 2.2f);
                    }
                    sprint = true;
                }
                else
                {
                    if (now >= NextStrafeAt)
                    {
                        NextStrafeAt = now + 1.2f + (float)Rng.NextDouble() * 1.6f;
                        if (Rng.NextDouble() < 0.5) StrafeDir = -StrafeDir;
                    }

                    Vector3 to = visiblePos - MyPos;
                    to.Y = 0f;
                    to = to.LengthSquared() > 0.0001f ? Vector3.Normalize(to) : new Vector3(0f, 0f, 1f);
                    Vector3 side = new Vector3(-to.Z, 0f, to.X) * StrafeDir;
                    if (visibleDist < 7f) wish = -to * 0.6f + side * 0.8f;
                    else wish = side * 0.8f + to * 0.2f;
                    wish = ChooseDirection(wish, 2.2f);
                    sprint = true;
                }
            }
            else if (Move)
            {
                if (!HasGoal || now - GoalAt > 20f || HorizontalDist(MyPos, Goal) < 1.6f)
                {
                    if (!TrySetRoamPath(now) && Nav == null) TryPickGoal(now);
                }

                if (FollowPath(now, out wish, out bool pathJump))
                {
                    if (pathJump) jumpNow = true;
                }
                else if (HasGoal)
                {
                    Vector3 to = Goal - MyPos;
                    to.Y = 0f;
                    if (to.LengthSquared() > 0.01f)
                        wish = ChooseDirection(Vector3.Normalize(to), 2.2f);
                }
            }

            // Face the direction of travel. Running backwards in this game is
            // slow, so a fleeing player naturally looks where they run.
            if ((survivor || zombie) && wish.LengthSquared() > 0.01f)
            {
                bool faceTarget = zombie && hasVisible && threatDist < 3.6f;
                if (!faceTarget)
                {
                    float moveYaw = MathF.Atan2(wish.X, wish.Z) * Rad2Deg;
                    Yaw = MoveAngle(Yaw, moveYaw, (zombie ? 300f : 240f) * dt);
                }
            }

            if (survivor)
            {
                if (hasVisible)
                {
                    float targetYaw = MathF.Atan2(visiblePos.X - MyPos.X, visiblePos.Z - MyPos.Z) * Rad2Deg;
                    float angle = MathF.Abs(AngleDelta(Yaw, targetYaw));
                    if (angle < 65f)
                    {
                        Yaw = MoveAngle(Yaw, targetYaw + AimJitterYaw * 0.5f, 220f * dt);
                        Pitch = MoveValue(Pitch, visiblePitch + AimJitterPitch * 0.5f, 180f * dt);
                        float err = MathF.Abs(AngleDelta(Yaw, targetYaw)) + MathF.Abs(Pitch - visiblePitch);
                        fireNow = UpdateBurst(now, err, 8.5f, 0.36f);
                    }
                    else
                    {
                        Firing = false;
                    }
                }
                else if (!hasThreat)
                {
                    Pitch = MoveValue(Pitch, 0f, 120f * dt);
                }
            }
            else if (zombie)
            {
                if (hasVisible)
                {
                    float targetYaw = MathF.Atan2(visiblePos.X - MyPos.X, visiblePos.Z - MyPos.Z) * Rad2Deg;
                    if (threatDist < 4.2f)
                    {
                        Yaw = MoveAngle(Yaw, targetYaw, 360f * dt);
                        Pitch = MoveValue(Pitch, visiblePitch, 260f * dt);
                    }
                    float angle = MathF.Abs(AngleDelta(Yaw, targetYaw));
                    float vdiff = MathF.Abs(visiblePos.Y + 1.0f - MyPos.Y);
                    fireNow = CanFire && visibleDist < 2.5f && vdiff < 1.9f && angle < 40f;
                }
                else
                {
                    fireNow = false;
                }
            }
            else if (hasVisible)
            {
                Yaw = MoveAngle(Yaw, visibleYaw + AimJitterYaw, 300f * dt);
                Pitch = MoveValue(Pitch, visiblePitch + AimJitterPitch, 220f * dt);
                float err = MathF.Abs(AngleDelta(Yaw, visibleYaw)) + MathF.Abs(Pitch - visiblePitch);
                fireNow = UpdateBurst(now, err, 6.5f, 0.32f);
            }

            // Humans do not change movement direction every server tick.
            if (now >= NextDecisionAt)
            {
                NextDecisionAt = now + 0.09f + (float)Rng.NextDouble() * 0.10f;
                HeldWish = wish;
            }
            wish = HeldWish;

            if (!sprint && now >= NextWalkAt)
            {
                NextWalkAt = now + 7f + (float)Rng.NextDouble() * 9f;
                if (Rng.NextDouble() < 0.3) WalkUntil = now + 1f + (float)Rng.NextDouble() * 2f;
            }
            if (!sprint && now < WalkUntil) wish *= 0.55f;

            // Stuck detection: re-route, and try a jump only when the route is blocked.
            if (now >= NextStuckAt)
            {
                NextStuckAt = now + 0.7f;
                float moved = HorizontalDist(MyPos, StuckPos);
                if (Move && wish.LengthSquared() > 0.01f && moved < 0.18f) Stuck++;
                else Stuck = 0;
                StuckPos = MyPos;
                if (Stuck >= 2)
                {
                    Stuck = 0;
                    HasGoal = false;
                    JumpQueued = true;
                    StrafeDir = -StrafeDir;
                    Path.Clear();
                    PathJumps.Clear();
                    PathIndex = 0;
                    NextRepathAt = 0f;
                    if (Nav != null) TrySetRoamPath(now);
                    else if (Map != null) TryPickGoal(now);
                }
            }

            bool jump = jumpNow || JumpQueued;
            JumpQueued = false;
            if (jump) NextJumpAt = now + 2.5f + (float)Rng.NextDouble() * 3f;

            float yawRad = Yaw * MathF.PI / 180f;
            Vector3 forward = new(MathF.Sin(yawRad), 0f, MathF.Cos(yawRad));
            Vector3 right = new(MathF.Cos(yawRad), 0f, -MathF.Sin(yawRad));
            float mx = Vector3.Dot(wish, right);
            float mz = Vector3.Dot(wish, forward);

            byte buttons = 0;
            if (fireNow) buttons |= Protocol.BtnFire;
            if (jump) buttons |= Protocol.BtnJump;

            Seq++;
            NetDataWriter w = new();
            w.Put(Protocol.CInput);
            w.Put(Seq);
            w.Put(mx);
            w.Put(mz);
            w.Put(Yaw);
            w.Put(Pitch);
            w.Put(buttons);
            Peer!.Send(w, DeliveryMethod.Unreliable);
        }

        private bool UpdateBurst(float now, float err, float threshold, float reaction)
        {
            bool ready = CanFire && now >= TargetSeenAt + reaction && err < threshold;
            if (ready)
            {
                if (!Firing && now >= NextBurstAt)
                {
                    Firing = true;
                    FireUntil = now + 0.28f + (float)Rng.NextDouble() * 0.40f;
                    NextBurstAt = FireUntil + 0.30f + (float)Rng.NextDouble() * 0.55f;
                }
            }
            else
            {
                Firing = false;
            }
            if (Firing && now > FireUntil) Firing = false;
            return Firing;
        }

        private bool IsHighGround()
        {
            if (Map == null) return false;
            float range = Map.Max.Y - Map.Min.Y;
            return MyPos.Y > Map.Min.Y + range * 0.34f;
        }

        private bool TrySetPatrolPath(float now)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;
            bool high = IsHighGround();

            for (int attempt = 0; attempt < 24; attempt++)
            {
                int index = Nav.RandomNode(Rng);
                Vector3 goal = Nav.Nodes[index].Pos;
                float dist = HorizontalDist(goal, MyPos);
                if (dist < 6f) continue;
                if (high && goal.Y > MyPos.Y + 0.8f) continue;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                GoalIsClimb = goal.Y > MyPos.Y + 0.4f;
                return true;
            }
            return false;
        }

        private bool TrySetChasePath(float now, Vector3 target)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;

            if (SetPath(target, now, true))
            {
                if (Path.Count > 0)
                {
                    Vector3 end = Path[^1];
                    if (end.Y < target.Y - 1.0f && HorizontalDist(end, target) < 4.5f)
                    {
                        if (TrySetClimbPath(now, target)) return true;
                    }
                }
                Goal = target;
                GoalAt = now;
                HasGoal = true;
                GoalIsClimb = false;
                return true;
            }

            return TrySetClimbPath(now, target);
        }

        private bool TrySetClimbPath(float now, Vector3 target)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;

            List<(int Index, float Score)> candidates = new();
            for (int i = 0; i < Nav.Nodes.Length; i++)
            {
                Vector3 p = Nav.Nodes[i].Pos;
                float hd = HorizontalDist(p, target);
                if (hd > 5.5f) continue;
                if (p.Y < MyPos.Y + 0.35f) continue;
                if (p.Y > target.Y + 1.2f) continue;
                float score = MathF.Abs(p.Y - target.Y) * 2.2f + hd * 0.5f;
                candidates.Add((i, score));
            }

            candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
            int tries = Math.Min(6, candidates.Count);
            for (int k = 0; k < tries; k++)
            {
                Vector3 goal = Nav.Nodes[candidates[k].Index].Pos;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                GoalIsClimb = true;
                return true;
            }

            // No route to the target's level: at least get onto a nearby higher ledge.
            List<(int Index, float Score)> higher = new();
            for (int i = 0; i < Nav.Nodes.Length; i++)
            {
                Vector3 p = Nav.Nodes[i].Pos;
                if (p.Y < MyPos.Y + 0.5f) continue;
                float hd = HorizontalDist(p, MyPos);
                if (hd > 7f) continue;
                higher.Add((i, p.Y * 2f - hd));
            }
            higher.Sort((a, b) => b.Score.CompareTo(a.Score));
            tries = Math.Min(4, higher.Count);
            for (int k = 0; k < tries; k++)
            {
                Vector3 goal = Nav.Nodes[higher[k].Index].Pos;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                GoalIsClimb = true;
                return true;
            }

            return false;
        }

        private bool TryNearestThreat(byte team, float maxDist, out Vector3 position, out float distance)
        {
            position = Vector3.Zero;
            distance = float.MaxValue;
            foreach (KeyValuePair<int, (Vector3 Pos, byte Team, bool Alive)> kv in Targets)
            {
                if (kv.Key == MyId || !kv.Value.Alive || kv.Value.Team != team) continue;
                float d = HorizontalDist(MyPos, kv.Value.Pos);
                if (d > maxDist || d >= distance) continue;
                distance = d;
                position = kv.Value.Pos;
            }
            return distance < float.MaxValue;
        }

        private bool TryPickFleeGoal(float now, Vector3 threat)
        {
            HasGoal = false;
            if (Map == null) return false;

            Vector3 away = MyPos - threat;
            away.Y = 0f;
            if (away.LengthSquared() < 0.0001f) away = new Vector3(1f, 0f, 0f);
            away = Vector3.Normalize(away);
            float baseAngle = MathF.Atan2(away.X, away.Z) * Rad2Deg;
            float currentDist = HorizontalDist(MyPos, threat);

            Vector3 best = Vector3.Zero;
            float bestScore = float.MinValue;
            for (int attempt = 0; attempt < 56; attempt++)
            {
                float angle = baseAngle + ((float)Rng.NextDouble() - 0.5f) * 150f;
                float dist = 8f + (float)Rng.NextDouble() * 18f;
                float rad = angle * MathF.PI / 180f;
                float x = MyPos.X + MathF.Sin(rad) * dist;
                float z = MyPos.Z + MathF.Cos(rad) * dist;
                if (x < Map.Min.X + 1f || x > Map.Max.X - 1f) continue;
                if (z < Map.Min.Z + 1f || z > Map.Max.Z - 1f) continue;

                Vector3 start = new(x, MyPos.Y + 3.5f, z);
                if (!Map.Bvh.Raycast(start, -Vector3.UnitY, 12f, out float t, out _)) continue;
                float ground = start.Y - t;
                if (ground < MyPos.Y - 2.5f) continue;
                if (ground > MyPos.Y + 4.5f) continue;

                Vector3 feet = new(x, ground + 0.08f, z);
                Vector3 probe = feet;
                if (!Collision.TryFit(Map, ref probe, FitCache, 0.6f)) continue;

                float newDist = HorizontalDist(feet, threat);
                if (newDist < currentDist + 2.5f) continue;

                float score = (ground - MyPos.Y) * 2.2f + newDist;
                if (score <= bestScore) continue;
                bestScore = score;
                best = feet;
            }

            if (bestScore == float.MinValue) return TryPickGoal(now);
            Goal = best;
            GoalAt = now;
            HasGoal = true;
            return true;
        }

        private bool TryFindTarget(out int bestId, out float bestDist)
        {
            bestId = -1;
            bestDist = float.MaxValue;
            Vector3 eye = MyPos + new Vector3(0f, 1.62f, 0f);

            foreach (KeyValuePair<int, (Vector3 Pos, byte Team, bool Alive)> kv in Targets)
            {
                if (kv.Key == MyId || !kv.Value.Alive || kv.Value.Team == MyTeam) continue;
                Vector3 target = kv.Value.Pos;
                float d2 = (target - MyPos).LengthSquared();
                if (d2 > 95f * 95f) continue;

                Vector3 aim = target + new Vector3(0f, 1.15f, 0f);
                Vector3 delta = aim - eye;
                float len = delta.Length();
                if (len < 0.6f) continue;
                if (Map != null && Map.Bvh.Raycast(eye, delta / len, len - 0.35f, out _, out _)) continue;

                if (d2 < bestDist)
                {
                    bestDist = d2;
                    bestId = kv.Key;
                }
            }

            bestDist = MathF.Sqrt(bestDist);
            return bestId >= 0;
        }

        private bool TryPickGoal(float now)
        {
            HasGoal = false;
            if (Map == null) return false;

            for (int attempt = 0; attempt < 32; attempt++)
            {
                float angle = (float)Rng.NextDouble() * MathF.PI * 2f;
                float dist = 7f + (float)Rng.NextDouble() * 25f;
                float x = MyPos.X + MathF.Cos(angle) * dist;
                float z = MyPos.Z + MathF.Sin(angle) * dist;
                if (x < Map.Min.X + 1f || x > Map.Max.X - 1f) continue;
                if (z < Map.Min.Z + 1f || z > Map.Max.Z - 1f) continue;

                Vector3 start = new(x, MyPos.Y + 1.0f, z);
                if (!Map.Bvh.Raycast(start, -Vector3.UnitY, 25f, out float t, out _)) continue;
                float ground = start.Y - t;
                if (MathF.Abs(ground - MyPos.Y) > 3.5f) continue;

                Vector3 feet = new(x, ground + 0.08f, z);
                Vector3 probe = feet;
                if (!Collision.TryFit(Map, ref probe, FitCache, 0.5f)) continue;

                Goal = feet;
                GoalAt = now;
                HasGoal = true;
                return true;
            }

            return false;
        }

        private Vector3 ChooseDirection(Vector3 desired, float probe)
        {
            if (desired.LengthSquared() < 0.0001f) return Vector3.Zero;
            desired = Vector3.Normalize(desired);
            if (Map == null) return desired;

            float[] angles = { 0f, 25f, -25f, 50f, -50f, 75f, -75f, 100f, -100f, 135f, -135f, 180f };
            for (int i = 0; i < angles.Length; i++)
            {
                Vector3 dir = RotateY(desired, angles[i]);
                if (PathClear(dir, probe)) return dir;
            }
            return Vector3.Zero;
        }

        private bool PathClear(Vector3 dir, float probe)
        {
            if (Map == null) return true;
            Vector3 origin = MyPos + new Vector3(0f, 0.9f, 0f);
            return !Map.Bvh.Raycast(origin, dir, probe, out _, out _);
        }

        private static Vector3 RotateY(Vector3 dir, float degrees)
        {
            float rad = degrees * MathF.PI / 180f;
            float c = MathF.Cos(rad);
            float s = MathF.Sin(rad);
            return new Vector3(dir.X * c - dir.Z * s, 0f, dir.X * s + dir.Z * c);
        }

        private static float HorizontalDist(Vector3 a, Vector3 b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        private static float AngleDelta(float from, float to)
        {
            float d = (to - from) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        private static float MoveAngle(float from, float to, float maxStep)
        {
            float d = AngleDelta(from, to);
            if (MathF.Abs(d) <= maxStep) return to;
            return from + MathF.Sign(d) * maxStep;
        }

        private static float MoveValue(float from, float to, float maxStep)
        {
            float d = to - from;
            if (MathF.Abs(d) <= maxStep) return to;
            return from + MathF.Sign(d) * maxStep;
        }
    }

    private sealed class AutoManager
    {
        private readonly Shared _shared;
        private readonly List<BotClient> _clients;
        private readonly Random _rng = new();
        private readonly Dictionary<int, float> _firstSeen = new();
        private readonly Dictionary<int, float> _lastSeen = new();
        private readonly HashSet<int> _botRooms = new();
        private readonly int _maxClients;
        private readonly int _minTarget;
        private readonly int _maxTarget;
        private float _nextTargetAt = 600f;
        private float _nextRoomsAt = 2f;
        private float _nextTickAt;
        private float _nextListAt;
        private float _lastListNow = -100f;
        private int _lastListVersion = -1;
        private int _listIndex;
        private int _target;

        public AutoManager(Shared shared, List<BotClient> clients, int minTarget, int maxTarget)
        {
            _shared = shared;
            _clients = clients;
            _maxClients = clients.Count;
            _minTarget = Math.Max(1, minTarget);
            _maxTarget = Math.Max(_minTarget, Math.Min(maxTarget, Math.Max(1, _maxClients)));
            _target = _minTarget + _rng.Next(_maxTarget - _minTarget + 1);
            Console.WriteLine($"[auto] starting with target {_target} bots, max clients {_maxClients}");
        }

        public void Tick(float now)
        {
            if (now < _nextTickAt) return;
            _nextTickAt = now + 0.40f;

            if (now >= _nextListAt)
            {
                _nextListAt = now + 2f;
                RequestRoomList();
            }

            int listVersion = _shared.RoomsVersion;
            if (listVersion != _lastListVersion)
            {
                _lastListVersion = listVersion;
                _lastListNow = now;
            }
            bool freshList = _lastListVersion >= 0 && now - _lastListNow <= 6f;

            HashSet<int> live = new();
            foreach (RoomEntry room in _shared.Rooms)
            {
                live.Add(room.Id);
                _lastSeen[room.Id] = now;
            }

            foreach (BotClient bot in _clients)
            {
                if (!bot.AutoCreatedRoom) continue;
                if (bot.JoinedRoomId > 0)
                {
                    _botRooms.Add(bot.JoinedRoomId);
                    _lastSeen[bot.JoinedRoomId] = now;
                    _firstSeen.TryAdd(bot.JoinedRoomId, now);
                }
                bot.AutoCreatedRoom = false;
            }

            if (freshList && live.Count > 0)
            {
                foreach (int id in new List<int>(_firstSeen.Keys))
                    if (!live.Contains(id) && now - SeenAt(id) > 10f) _firstSeen.Remove(id);
                foreach (int id in new List<int>(_botRooms))
                    if (!live.Contains(id) && now - SeenAt(id) > 10f) _botRooms.Remove(id);
                foreach (int id in new List<int>(_lastSeen.Keys))
                    if (now - _lastSeen[id] > 120f) _lastSeen.Remove(id);

                foreach (BotClient bot in _clients)
                {
                    if (bot.DesiredRoom > 0 && !live.Contains(bot.DesiredRoom) &&
                        now - SeenAt(bot.DesiredRoom) > 10f)
                    {
                        bot.DesiredRoom = -1;
                        bot.JoinRoom = -1;
                        bot.CreateRoom = -1;
                    }
                    if (bot.Joined && bot.JoinedRoomId > 0 && !live.Contains(bot.JoinedRoomId) &&
                        now - SeenAt(bot.JoinedRoomId) > 10f)
                    {
                        bot.Joined = false;
                        bot.JoinedRoomId = 0;
                        bot.DesiredRoom = -1;
                    }
                }
            }

            if (now >= _nextTargetAt)
            {
                _nextTargetAt = now + 600f;
                _target = _minTarget + _rng.Next(_maxTarget - _minTarget + 1);
                Console.WriteLine($"[auto] target bots now {_target}");
            }

            Dictionary<int, int> assigned = new();
            int assignedTotal = 0;
            foreach (BotClient bot in _clients)
            {
                if (bot.DesiredRoom <= 0) continue;
                assigned.TryGetValue(bot.DesiredRoom, out int count);
                assigned[bot.DesiredRoom] = count + 1;
                assignedTotal++;
            }

            int pendingCreates = 0;
            foreach (BotClient bot in _clients)
                if (bot.CreateRoom >= 0) pendingCreates++;

            int humanRooms = 0;
            foreach (RoomEntry room in _shared.Rooms)
                if (!_botRooms.Contains(room.Id)) humanRooms++;

            int wantRooms = Math.Clamp((_target + 11) / 12, 3, 4);
            int wantBotRooms = Math.Max(2, wantRooms - Math.Min(humanRooms, 2));
            if (_botRooms.Count + pendingCreates < wantBotRooms && now >= _nextRoomsAt)
            {
                BotClient? creator = FindFreeClient();
                if (creator != null)
                {
                    CreateBotRoom(creator);
                    bool more = _botRooms.Count + pendingCreates + 1 < wantBotRooms;
                    _nextRoomsAt = now + (more ? 3.5f : 18f) + (float)_rng.NextDouble() * 2f;
                }
            }

            List<RoomEntry> rooms = new(_shared.Rooms);
            rooms.Sort((a, b) =>
            {
                int ha = _botRooms.Contains(a.Id) ? 1 : 0;
                int hb = _botRooms.Contains(b.Id) ? 1 : 0;
                if (ha != hb) return ha.CompareTo(hb);
                return a.Id.CompareTo(b.Id);
            });

            foreach (RoomEntry room in rooms)
            {
                if (room.Max <= 0) continue;

                if (!_firstSeen.TryGetValue(room.Id, out float first))
                {
                    first = now;
                    _firstSeen[room.Id] = now;
                }
                float age = MathF.Max(0f, now - first);

                int ourJoined = 0;
                foreach (BotClient bot in _clients)
                    if (bot.Joined && bot.JoinedRoomId == room.Id) ourJoined++;

                int humans = Math.Max(0, room.Players - ourJoined);
                int desired = DesiredBots(room, age);
                desired = Math.Min(desired, Math.Max(0, room.Max - humans));

                assigned.TryGetValue(room.Id, out int current);
                if (current < desired && assignedTotal < _target)
                {
                    int need = desired - current;
                    foreach (BotClient bot in _clients)
                    {
                        if (need <= 0 || assignedTotal >= _target) break;
                        if (!CanAssign(bot)) continue;
                        Assign(bot, room.Id);
                        need--;
                        assignedTotal++;
                    }
                }
                else if (current > desired)
                {
                    int extra = current - desired;
                    foreach (BotClient bot in _clients)
                    {
                        if (extra <= 0) break;
                        if (bot.DesiredRoom != room.Id) continue;
                        if (_botRooms.Contains(room.Id) && current <= 1) break;
                        Unassign(bot);
                        extra--;
                    }
                }
            }

            // Target shrank: park the excess bots without killing the rooms.
            int over = assignedTotal - _target;
            if (over > 0)
            {
                for (int i = _clients.Count - 1; i >= 0 && over > 0; i--)
                {
                    BotClient bot = _clients[i];
                    if (bot.DesiredRoom <= 0) continue;
                    Unassign(bot);
                    over--;
                }
            }
        }

        private float SeenAt(int roomId)
        {
            return _lastSeen.TryGetValue(roomId, out float t) ? t : 0f;
        }

        private int DesiredBots(RoomEntry room, float age)
        {
            int jitter = room.Id % 3;
            if (age < 15f) return 3 + jitter;
            if (age < 120f) return 6 + jitter;
            if (age < 300f)
            {
                float t = (age - 120f) / 180f;
                int value = 8 + (int)(t * 4f);
                if (jitter == 2) value++;
                return Math.Clamp(value, 8, 12);
            }
            return 12;
        }

        private bool CanAssign(BotClient bot)
        {
            return bot.Peer != null && bot.DesiredRoom <= 0 && bot.CreateRoom < 0 && bot.JoinRoom < 0;
        }

        private void Assign(BotClient bot, int roomId)
        {
            if (bot.Joined && bot.JoinedRoomId == roomId)
            {
                bot.DesiredRoom = roomId;
                return;
            }
            if (bot.Joined) bot.LeaveRoom();
            bot.DesiredRoom = roomId;
            bot.JoinRoom = roomId;
            bot.CreateRoom = -1;
            bot.CreateRoomName = "";
            bot.LastJoinTry = 0f;
        }

        private void Unassign(BotClient bot)
        {
            if (bot.Joined) bot.LeaveRoom();
            else
            {
                bot.DesiredRoom = -1;
                bot.JoinRoom = -1;
                bot.CreateRoom = -1;
                bot.CreateRoomName = "";
            }
        }

        private BotClient? FindFreeClient()
        {
            foreach (BotClient bot in _clients)
            {
                if (bot.Peer == null || bot.Joined || bot.DesiredRoom > 0) continue;
                if (bot.CreateRoom >= 0 || bot.JoinRoom >= 0) continue;
                return bot;
            }
            return null;
        }

        private void CreateBotRoom(BotClient creator)
        {
            byte mode = _botRooms.Count % 2 == 0 ? (byte)7 : (byte)0;
            MapData? map = PickMap(mode);
            if (map == null) return;

            creator.CreateRoom = mode;
            creator.CreateRoomName = creator.Name + " room";
            creator.RequestedMap = map.Name;
            creator.DesiredRoom = 0;
            creator.LastJoinTry = 0f;
            Console.WriteLine($"[auto] {creator.Name} creates {(mode == 7 ? "zombie" : "tdm")} room on {map.Name}");
        }

        private MapData? PickMap(byte mode)
        {
            List<MapData> preferred = new();
            List<MapData> fallback = new();
            HashSet<MapData> seen = new();
            foreach (MapData map in _shared.Maps.Values)
            {
                if (!seen.Add(map)) continue;
                fallback.Add(map);
                bool zombie = map.Category.StartsWith("Zombie", StringComparison.OrdinalIgnoreCase);
                if (mode == 7 ? zombie : !zombie) preferred.Add(map);
            }
            List<MapData> list = preferred.Count > 0 ? preferred : fallback;
            if (list.Count == 0) return null;
            return list[_rng.Next(list.Count)];
        }

        private void RequestRoomList()
        {
            for (int k = 0; k < _clients.Count; k++)
            {
                BotClient bot = _clients[(_listIndex + k) % _clients.Count];
                if (bot.Peer == null) continue;
                _listIndex = (_listIndex + k + 1) % _clients.Count;
                bot.RequestRoomList();
                return;
            }
        }
    }

    public static int Run(string[] args)
    {
        string host = "127.0.0.1";
        int port = 14883;
        int bots = 1;
        bool botsSet = false;
        int createMode = 0;
        int joinRoom = -1;
        string map = "Office";
        string mapsDir = "maps";
        float seconds = 10f;
        bool secondsSet = false;
        bool move = true;
        bool fire = false;
        bool aim = false;
        bool auto = false;
        int minTarget = 23;
        int maxTarget = 48;
        string prefix = "Bot";

        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--host": host = args[++i]; break;
                case "--port": port = int.Parse(args[++i]); break;
                case "--bots": bots = int.Parse(args[++i]); botsSet = true; break;
                case "--mode": createMode = int.Parse(args[++i]); break;
                case "--join": joinRoom = int.Parse(args[++i]); break;
                case "--map": map = args[++i]; break;
                case "--maps": mapsDir = args[++i]; break;
                case "--seconds": seconds = float.Parse(args[++i]); secondsSet = true; break;
                case "--move": move = bool.Parse(args[++i]); break;
                case "--fire": fire = bool.Parse(args[++i]); break;
                case "--aim": aim = bool.Parse(args[++i]); break;
                case "--auto": auto = true; break;
                case "--min": minTarget = int.Parse(args[++i]); break;
                case "--max": maxTarget = int.Parse(args[++i]); break;
                case "--prefix": prefix = args[++i]; break;
            }
        }

        if (auto)
        {
            if (!botsSet) bots = maxTarget;
            if (bots < minTarget) bots = minTarget;
            if (!secondsSet) seconds = 86400f;
            move = true;
            fire = true;
            aim = true;
        }

        Shared shared = new();
        try
        {
            Dictionary<string, MapData> loaded = MapStore.LoadAll(mapsDir);
            foreach (KeyValuePair<string, MapData> kv in loaded)
                shared.Maps[kv.Key] = kv.Value;
            Console.WriteLine($"bot maps loaded: {loaded.Values.Distinct().Count()}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("bot maps not loaded: " + ex.Message);
        }

        List<BotClient> clients = new();
        for (int i = 0; i < bots; i++)
        {
            string name = auto ? AutoName(i) : prefix + i;
            BotClient bot = new(name, shared, i)
            {
                CreateRoom = !auto && i == 0 && joinRoom < 0 ? createMode : -1,
                JoinRoom = auto ? -1 : joinRoom,
                RequestedMap = map,
                Move = move,
                CanFire = fire,
                Aim = aim,
                Auto = auto
            };
            clients.Add(bot);
            bot.Start(host, port);
            Thread.Sleep(auto ? 80 : 150);
        }

        AutoManager? manager = auto ? new AutoManager(shared, clients, minTarget, maxTarget) : null;

        Stopwatch sw = Stopwatch.StartNew();
        float last = 0;
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            float now = (float)sw.Elapsed.TotalSeconds;
            float dt = now - last;
            last = now;
            foreach (BotClient bot in clients) bot.Poll(dt, now);
            manager?.Tick(now);
            Thread.Sleep(10);
        }

        foreach (BotClient bot in clients)
        {
            bot.Net.DisconnectAll();
            bot.Net.Stop();
        }
        Console.WriteLine("bot done");
        return 0;
    }

    private static string AutoName(int index)
    {
        string[] pool =
        {
            "Vlad", "Sniper", "Kaban", "Misha", "Ghost", "Rex", "Tosha", "Lexa",
            "Frost", "Bandit", "Krot", "Shaman", "Ded", "Pchel", "Volk", "Zheka",
            "Timokha", "Sanya", "Kostya", "Dima", "Artem", "Max", "Ilya", "Nikita",
            "Egor", "Vova", "Slava", "Roma", "Pasha", "Gena", "Boris", "Kirill",
            "Oleg", "Yura", "Grisha", "Stepan", "Fedor", "Matvey", "Denis", "Anton",
            "Semen", "Taras", "Naik", "Pro", "Skill", "Noob", "Kek", "Zevs",
            "Loki", "Tank", "Dron", "Kot", "Lis", "Mrak", "Nord", "Voron"
        };
        string name = pool[index % pool.Length];
        int round = index / pool.Length;
        if (round > 0) name += (round + 1).ToString();
        return name;
    }
}
