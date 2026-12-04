using System.Diagnostics;
using System.Net;
using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;

namespace VlalStrike.Server;

public static class Bot
{
    private const float Rad2Deg = 180f / MathF.PI;
    public static double PathMs;
    public static long PathCalls;
    public static int PathFails;

    private sealed class Shared
    {
        public int RoomId;
        public MapRules? Rules;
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
        public byte RoundPhase;
        public byte JoinedMode;
        public string JoinedMap = "";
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
        public string Host = "127.0.0.1";
        public int Port = 14883;
        public float NextConnectAt;
        public bool NetStarted;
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
        public readonly List<byte> PathKinds = new();
        public bool PathClimbing;
        public Vector3 PathClimbTarget;
        public float PathClimbPitch;
        public float AimSkill;
        public float ReactionTime;
        public float NextScanAt;
        public float ScanYaw;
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
        public float NextThinkAt;
        public bool OutFire;
        public bool OutJump;
        public Vector3 OutWish;
        public double AiMs;
        public int AiCalls;
        public float NextStuckAt;
        public Vector3 StuckPos;
        public int Stuck;
        public float NextJumpAt;
        public bool JumpQueued;
        public int TargetId = -1;
        public float TargetSeenAt;
        public float LastTargetSeenAt;
        public float AcquiredAt;
        public bool ShotLogged;
        public double ReactMs;
        public long ReactCount;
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
        public int JumpIndex = -1;
        public bool DefenseGoal;
        public bool CampSet;
        public bool CampReached;
        public int CampRank = -1;
        public int CampNode = -1;
        public Vector3 CampPos;
        public readonly HashSet<int> BadCamps = new();
        public float NextCampTryAt;
        public float NextPeekAt;
        public Vector3 TravelFrom;
        public float TravelAt;
        public float Traveled;
        public int Jumps;
        public int Inputs;
        public int StuckEvents;
        public int StuckStreak;

        public BotClient(string name, Shared shared, int accountIndex = 0)
        {
            Name = name;
            Shared = shared;
            Rng = new Random(name.GetHashCode() ^ Environment.TickCount ^ accountIndex);
            AimSkill = 0.62f + (float)Rng.NextDouble() * 0.34f;
            ReactionTime = 0.06f + (float)Rng.NextDouble() * 0.05f;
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
            Listener.PeerDisconnectedEvent += (peer, info) =>
            {
                Console.WriteLine($"[{Name}] disconnected: {info.Reason}");
                Peer = null;
                Joined = false;
                JoinedRoomId = 0;
                DesiredRoom = -1;
                JoinRoom = -1;
                CreateRoom = -1;
                AutoCreatedRoom = false;
                Path.Clear();
                PathJumps.Clear();
                PathKinds.Clear();
                PathIndex = 0;
                HasGoal = false;
                Firing = false;
                NextConnectAt = ClockNow + 2f + (float)Rng.NextDouble() * 3f;
            };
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
                        JoinedMode = mode;
                        JoinedMap = map;
                        RoundPhase = state;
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
                PathKinds.Clear();
                        PathIndex = 0;
                        PathAt = 0f;
                        JumpIndex = -1;
                        DefenseGoal = false;
                        CampSet = false;
                        CampReached = false;
                        CampRank = -1;
                        CampNode = -1;
                        BadCamps.Clear();
                        TravelFrom = MyPos;
                        TravelAt = ClockNow;
                        Traveled = 0f;
                        Jumps = 0;
                        StuckEvents = 0;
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
                        RoundPhase = state;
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
                                CampSet = false;
                                CampRank = -1;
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
                PathKinds.Clear();
                                PathIndex = 0;
                                PathAt = 0f;
                                JumpIndex = -1;
                                DefenseGoal = false;
                                CampSet = false;
                                CampReached = false;
                                CampRank = -1;
                                CampNode = -1;
                                TravelFrom = MyPos;
                                TravelAt = ClockNow;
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
                            RoundPhase = state;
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
            if (Shared.Navs.TryGetValue(map.Key, out NavMesh? nav)) return nav;
            long started = Environment.TickCount64;
            nav = NavMesh.LoadOrBuild(map);
            Shared.Navs[map.Key] = nav;
            Console.WriteLine($"[{Name}] nav {map.Key}: {nav.Nodes.Length} nodes in {Environment.TickCount64 - started} ms");
            return nav;
        }

        private bool SetPath(Vector3 goal, float now, bool force = false)
        {
            long pathStart = Stopwatch.GetTimestamp();
            bool ok = false;
            try
            {
                if (Nav == null) return false;
                if (!force && Path.Count > 0 && now - PathAt < 0.6f && HorizontalDist(goal, PathGoal) < 3f)
                {
                    ok = true;
                    return true;
                }

                Path.Clear();
                PathJumps.Clear();
                PathKinds.Clear();
                PathGoal = goal;
                PathAt = now;
                PathIndex = 0;
                JumpIndex = -1;
                if (!Nav.FindPath(MyPos, goal, Path, PathJumps, PathKinds) || Path.Count == 0) return false;
                ok = true;
                return true;
            }
            finally
            {
                PathMs += (Stopwatch.GetTimestamp() - pathStart) * 1000.0 / Stopwatch.Frequency;
                PathCalls++;
                if (!ok)
                {
                    PathFails++;
                    if (PathFails % 200 == 1)
                        Console.WriteLine($"[path] fail {Name} map={Map?.Key ?? "?"} from=({MyPos.X:F1},{MyPos.Y:F1},{MyPos.Z:F1}) to=({goal.X:F1},{goal.Y:F1},{goal.Z:F1})");
                }
            }
        }

        private byte PathKindAt(int index)
        {
            if (PathKinds.Count == 0) return (byte)NavMesh.LinkKind.Walk;
            if (index < 0 || index >= PathKinds.Count) return (byte)NavMesh.LinkKind.Walk;
            return PathKinds[index];
        }

        private bool FollowPath(float now, out Vector3 wish, out bool jump)
        {
            wish = Vector3.Zero;
            jump = false;
            PathClimbing = false;
            if (Path.Count == 0 || PathIndex >= Path.Count) return false;
            if (now - PathAt > 12f) return false;

            // A jump/climb/teleport link is stored on its landing waypoint.
            // Walk to the takeoff node first, otherwise bots jump two metres
            // early and smash into the wall they wanted to climb.
            for (int guard = 0; guard < 6 && PathIndex < Path.Count; guard++)
            {
                Vector3 wp = Path[PathIndex];
                byte kind = PathKindAt(PathIndex);
                bool climbing = kind == (byte)NavMesh.LinkKind.Climb;
                float dist = (MyPos - wp).Length();
                bool nextJump = PathJumps.Count > PathIndex + 1 && PathJumps[PathIndex + 1];

                if (nextJump && JumpIndex != PathIndex + 1)
                {
                    if (dist > 0.85f) break;
                    if (now >= NextJumpAt)
                    {
                        jump = true;
                        JumpIndex = PathIndex + 1;
                        PathIndex++;
                    }
                    break;
                }

                float reach = climbing ? 1.15f : 1.0f;
                if (dist > reach) break;
                PathIndex++;
            }
            if (PathIndex >= Path.Count) return false;

            Vector3 target = Path[PathIndex];
            byte segKind = PathKindAt(PathIndex);
            bool jumpSegment = PathJumps.Count > PathIndex && PathJumps[PathIndex];
            bool approachJump = PathJumps.Count > PathIndex + 1 && PathJumps[PathIndex + 1] &&
                                JumpIndex != PathIndex + 1;
            bool teleportSegment = segKind == (byte)NavMesh.LinkKind.Teleport;
            bool climbSegment = segKind == (byte)NavMesh.LinkKind.Climb;

            // The server teleports whoever walks into the trigger, so the next
            // node is the destination. Steer to the node inside the trigger
            // and wait there for the teleport to happen.
            if (teleportSegment && PathIndex > 0)
                target = Path[PathIndex - 1];

            if (climbSegment)
            {
                PathClimbing = true;
                PathClimbTarget = Path[PathIndex];
                float cdy = PathClimbTarget.Y - MyPos.Y;
                float chd = HorizontalDist(MyPos, PathClimbTarget);
                PathClimbPitch = -MathF.Atan2(cdy, MathF.Max(0.05f, chd)) * Rad2Deg;

                // The climb volume starts at the takeoff node. Steering at
                // the landing node while still metres below it just pushes
                // into the wall under the camp.
                if (PathIndex > 0)
                {
                    Vector3 takeoff = Path[PathIndex - 1];
                    if (HorizontalDist(MyPos, takeoff) > 0.9f ||
                        MathF.Abs(MyPos.Y - takeoff.Y) > 1.0f)
                        target = takeoff;
                }
            }

            Vector3 to = target - MyPos;
            to.Y = 0f;
            if (to.LengthSquared() < 0.0001f)
            {
                if (teleportSegment) return true;
                if (climbSegment)
                {
                    float yawRad = Yaw * MathF.PI / 180f;
                    wish = new Vector3(MathF.Sin(yawRad), 0f, MathF.Cos(yawRad));
                    return true;
                }
                return false;
            }
            wish = Vector3.Normalize(to);

            // If we are already on the landing waypoint without having jumped,
            // step back to the takeoff edge instead of walking into the gap.
            if (jumpSegment && JumpIndex != PathIndex)
            {
                Vector3 takeoff = PathIndex > 0 ? Path[PathIndex - 1] : MyPos;
                if (HorizontalDist(MyPos, takeoff) > 0.85f)
                {
                    Vector3 back = takeoff - MyPos;
                    back.Y = 0f;
                    if (back.LengthSquared() > 0.0001f) wish = Vector3.Normalize(back);
                }
                else if (now >= NextJumpAt)
                {
                    jump = true;
                    JumpIndex = PathIndex;
                }
            }

            // Do not steer around the wall when the next move is a scripted
            // jump or when we are lining up the takeoff.
            if (!jumpSegment && !approachJump && !teleportSegment && !climbSegment)
                wish = ChooseDirection(wish, 1.15f);

            return true;
        }

        private bool TrySetRoamPath(float now)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                int index = ChooseRoamNode(attempt);
                if (index < 0) continue;
                Vector3 goal = Nav.Nodes[index].Pos;
                if (HorizontalDist(goal, MyPos) < 5f) continue;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                GoalIsClimb = goal.Y > MyPos.Y + 0.4f;
                return true;
            }
            return false;
        }

        // Bots should not wander like headless chickens: mix in high ground,
        // teleport destinations, climb volumes and dead-end cover.
        private int ChooseRoamNode(int attempt)
        {
            if (Nav == null) return -1;
            if (attempt >= 7) return Nav.RandomNode(Rng);

            double roll = Rng.NextDouble();
            if (roll < 0.28)
                return Nav.RandomNodeAbove(Rng, MyPos.Y + 2.5f);

            if (roll < 0.48 && Map != null && Map.Teleports.Length > 0)
            {
                TeleportTrigger tp = Map.Teleports[Rng.Next(Map.Teleports.Length)];
                // Half of the trips aim for the entrance so bots actually
                // cross the trigger. When its room has no navmesh nodes
                // (single rooms served by a lift), head for the landing.
                if (Rng.Next(2) == 0)
                {
                    int inside = Nav.RandomNodeInBox(Rng, tp.Box);
                    if (inside >= 0) return inside;
                }
                return Nav.RandomNodeNear(Rng, tp.To, 7f);
            }

            if (roll < 0.64 && Map != null && Map.Climbs.Length > 0)
            {
                ClimbVolume cl = Map.Climbs[Rng.Next(Map.Climbs.Length)];
                Vector3 top = new(
                    (cl.Box.Min.X + cl.Box.Max.X) * 0.5f,
                    cl.Box.Max.Y,
                    (cl.Box.Min.Z + cl.Box.Max.Z) * 0.5f);
                return Nav.RandomNodeNear(Rng, top, 7f);
            }

            if (roll < 0.80) return Nav.RandomNodeHide(Rng);
            return Nav.RandomNode(Rng);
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

        /// <summary>Camp spots ordered for this room: good cover plus a mild
        /// preference for spots on the survivors' half of the map.</summary>
        private List<(int Node, Vector3 Pos, float Score)> CampCandidates()
        {
            List<(int Node, Vector3 Pos, float Score)> list = new();
            if (Nav == null || Nav.Camps.Length == 0) return list;

            Vector3 anchor = MyPos;
            if (Map != null && Map.BlueIndex >= 0 && Map.BlueIndex < Map.Spawns.Length)
                anchor = Map.Spawns[Map.BlueIndex].Position;

            foreach (NavMesh.CampSpot camp in Nav.Camps)
            {
                Vector3 p = Nav.Nodes[camp.Node].Pos;
                float dist = HorizontalDist(p, anchor);
                float score = camp.Score - dist * 0.035f;
                if (dist < 7f) score -= 3f;
                if (dist > 70f) score -= 2f;
                list.Add((camp.Node, p, score));
            }
            list.Sort((a, b) => b.Score.CompareTo(a.Score));
            return list;
        }

        private int CampSeed(int count)
        {
            int hash = 17;
            hash = hash * 31 + JoinedRoomId;
            string key = Map?.Key ?? "";
            for (int i = 0; i < key.Length; i++) hash = hash * 31 + key[i];
            hash &= 0x7fffffff;
            return hash % Math.Min(3, count);
        }

        private Vector3 GuardOffset()
        {
            float a = (MyId * 2.399963f + (float)Rng.NextDouble() * 0.5f) % (MathF.PI * 2f);
            float r = 0.8f + (MyId % 3) * 0.55f;
            return new Vector3(MathF.Sin(a) * r, 0f, MathF.Cos(a) * r);
        }

        /// <summary>Full 3D distance to the hold spot. Horizontal-only distance
        /// made bots "arrive" at the floor underneath a raised camp.</summary>
        private float CampDist()
        {
            Vector3 d = MyPos - CampPos;
            return MathF.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
        }

        /// <summary>Paths to one of the mined hold spots. Every survivor in a
        /// room picks the same camp; small per-bot offsets keep them from
        /// stacking on a single nav node.</summary>
        private bool TrySetCampPath(float now, int alternate, bool force)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;
            List<(int Node, Vector3 Pos, float Score)> camps = CampCandidates();
            if (camps.Count == 0) return false;

            if (CampRank < 0 || CampRank >= camps.Count) CampRank = CampSeed(camps.Count);
            if (alternate > 0) CampRank = (CampRank + alternate) % camps.Count;
            if (force && CampRank < 0) CampRank = 0;

            int limit = Math.Min(camps.Count, 5);
            int myComp = Nav.ComponentAt(MyPos);
            for (int attempt = 0; attempt < limit; attempt++)
            {
                int rank = (CampRank + attempt) % limit;
                (int node, Vector3 basePos, float score) = camps[rank];
                if (BadCamps.Contains(node)) continue;
                // A camp in another component cannot be walked to from here;
                // skip it before paying for a doomed A* query.
                if (myComp >= 0 && Nav.ComponentOf(node) != myComp) continue;

                int guard = Nav.NearestNode(basePos + GuardOffset(), 3.0f, 1.8f);
                Vector3 goal = guard >= 0 ? Nav.Nodes[guard].Pos : basePos;
                if (MathF.Abs(goal.Y - basePos.Y) > 1.4f) goal = basePos;
                if (!SetPath(goal, now, true)) continue;

                // The route must actually end on the camp level. A path that
                // stops at the floor under the spot used to leave survivors
                // piled against the wall while the game thought they arrived.
                if (Path.Count == 0 ||
                    MathF.Abs(Path[^1].Y - goal.Y) > 0.6f ||
                    HorizontalDist(Path[^1], goal) > 1.0f)
                    continue;

                if (!CampSet)
                    Console.WriteLine($"[{Name}] camp rank={rank} ({basePos.X:F1},{basePos.Y:F1},{basePos.Z:F1}) score={score:F1}");
                CampRank = rank;
                CampNode = node;
                CampPos = basePos;
                CampSet = true;
                CampReached = false;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                DefenseGoal = true;
                GoalIsClimb = goal.Y > MyPos.Y + 0.4f;
                return true;
            }

            CampSet = false;
            return false;
        }

        /// <summary>When a zombie has no human in sight it sweeps the likely
        /// survivor camps instead of picking a random nav node.</summary>
        private bool TrySetCampHuntPath(float now)
        {
            if (Nav == null) return false;
            List<(int Node, Vector3 Pos, float Score)> camps = CampCandidates();
            int limit = Math.Min(camps.Count, 4);
            for (int i = 0; i < limit; i++)
            {
                Vector3 goal = camps[i].Pos;
                if (SetPath(goal, now, true))
                {
                    Goal = goal;
                    GoalAt = now;
                    HasGoal = true;
                    DefenseGoal = false;
                    GoalIsClimb = goal.Y > MyPos.Y + 0.4f;
                    return true;
                }
                if (TrySetClimbPath(now, goal)) return true;
            }
            return false;
        }

        private MapData? ResolveMap(string map, string category)
        {
            return MapLookup.Find(Shared.Maps, map, category, Mode == (byte)GameMode.Zombie);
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
                PathKinds.Clear();
            PathIndex = 0;
        }

        public void Start(string host, int port)
        {
            Host = host;
            Port = port;
            NextConnectAt = 0f;
            Connect();
        }

        public void Connect()
        {
            if (Peer != null) return;
            if (!NetStarted)
            {
                if (!Net.Start()) return;
                NetStarted = true;
            }
            Net.Connect(Host, Port, Protocol.ConnectionKey);
            NextConnectAt = ClockNow + 4f;
        }

        public void Poll(float dt, float now)
        {
            ClockNow = now;
            if (NetStarted) Net.PollEvents();
            if (Peer == null)
            {
                if (now >= NextConnectAt) Connect();
                return;
            }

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
            NextInputAt = now + 1f / 30f;

            if (now >= NextWeaponAt)
            {
                SendWeapon();
                NextWeaponAt = now + 30f;
            }

            // The input heartbeat runs every tick; the expensive AI runs at
            // 10 Hz. With 120 bots on one thread the old 30 Hz AI starved the
            // input, the server dropped everyone as AFK and they entered a
            // respawn/death loop.
            if (now >= NextThinkAt)
            {
                NextThinkAt = now + 0.05f + (float)Rng.NextDouble() * 0.03f;
                float aiDt = MathF.Max(0.01f, now - LastAiAt);
                LastAiAt = now;
                long aiStart = Stopwatch.GetTimestamp();
                UpdateAi(now, MathF.Min(aiDt, 0.35f));
                AiMs += (Stopwatch.GetTimestamp() - aiStart) * 1000.0 / Stopwatch.Frequency;
                AiCalls++;
            }

            SendInput(now);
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

            if (now >= TravelAt)
            {
                Traveled += HorizontalDist(MyPos, TravelFrom);
                TravelFrom = MyPos;
                TravelAt = now + 1f;
            }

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
                    // A one-tick line-of-sight flicker must not restart the
                    // reaction timer; keep it if the same enemy was seen
                    // within the last 1.2 seconds.
                    if (now - LastTargetSeenAt > 1.2f)
                    {
                        TargetSeenAt = now;
                        AcquiredAt = now;
                        ShotLogged = false;
                    }
                    TargetId = visibleId;
                }
                LastTargetSeenAt = now;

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
                    spread *= 1.9f - AimSkill;
                    AimJitterYaw = ((float)Rng.NextDouble() - 0.5f) * spread;
                    AimJitterPitch = ((float)Rng.NextDouble() - 0.5f) * spread * 0.7f;
                }
            }
            else
            {
                Firing = false;
                // Keep TargetId as short-term memory: reacquiring the same
                // enemy within 1.2 s should not look like a brand-new target.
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
            bool tdm = !survivor && !zombie;

            if (survivor)
            {
                // Survivors hold a mined camp spot instead of drifting around
                // the map. Only a zombie that actually climbs into the spot
                // forces them to relocate.
                bool breached = hasThreat && threatDist < 4.2f && threat.Y > MyPos.Y - 1.2f;

                if (breached)
                {
                    if (now >= NextRepathAt && (!CampSet || now - GoalAt > 6f))
                    {
                        NextRepathAt = now + 0.9f + (float)Rng.NextDouble() * 0.5f;
                        CampSet = false;
                        if (!TrySetCampPath(now, 1, true))
                        {
                            if (!TrySetFleePath(now, threat)) HasGoal = false;
                        }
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
                        if (wish.LengthSquared() < 0.0001f) jumpNow = true;
                    }
                    sprint = true;
                }
                else
                {
                    bool noPath = Path.Count == 0 || PathIndex >= Path.Count;
                    bool needCamp = !CampSet || !HasGoal || noPath ||
                                    (now - GoalAt > 10f && CampDist() > 5f);
                    if (needCamp && now >= NextCampTryAt)
                    {
                        // A missing route is retried soon; a failed camp is
                        // blacklisted by the stuck handler, not by waiting.
                        NextCampTryAt = now + (noPath ? 1.2f : 3.5f);
                        if (!TrySetCampPath(now, 0, false))
                        {
                            if (!TrySetDefensePath(now)) TrySetPatrolPath(now);
                        }
                    }

                    if (FollowPath(now, out wish, out bool pathJump))
                    {
                        if (pathJump) jumpNow = true;
                    }
                    else if (CampSet && !CampReached)
                    {
                        // The route vanished. Keep closing on the hold spot
                        // directly; the stuck handler will blacklist a camp
                        // that is truly unreachable.
                        Vector3 to = CampPos - MyPos;
                        to.Y = 0f;
                        if (to.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(to), 2.2f);
                    }
                    else if (HasGoal && !CampSet)
                    {
                        Vector3 to = Goal - MyPos;
                        to.Y = 0f;
                        if (to.LengthSquared() > 0.01f)
                            wish = ChooseDirection(Vector3.Normalize(to), 2.2f);
                        if (wish.LengthSquared() < 0.0001f) jumpNow = true;
                    }

                    float campDist = CampSet ? CampDist() : 999f;
                    float campDy = CampSet ? MathF.Abs(MyPos.Y - CampPos.Y) : 0f;
                    bool atPost = CampSet && HasGoal
                        ? HorizontalDist(MyPos, Goal) < 1.5f && MathF.Abs(MyPos.Y - Goal.Y) < 1.2f
                        : campDist < 3.2f && campDy < 1.2f;
                    if (atPost)
                    {
                        if (CampSet && !CampReached)
                        {
                            CampReached = true;
                            Console.WriteLine($"[{Name}] camp reached ({CampPos.X:F1},{CampPos.Y:F1},{CampPos.Z:F1}) at y={MyPos.Y:F1}");
                        }
                        // On the spot: stop pacing, watch the approach.
                        wish = Vector3.Zero;
                        GoalAt = now;
                        if (hasThreat)
                        {
                            float ty = MathF.Atan2(threat.X - MyPos.X, threat.Z - MyPos.Z) * Rad2Deg;
                            if (!hasVisible) Yaw = MoveAngle(Yaw, ty, 150f * dt);
                        }
                        else if (now >= NextScanAt)
                        {
                            NextScanAt = now + 2.4f + (float)Rng.NextDouble() * 2.8f;
                            ScanYaw = Yaw + ((float)Rng.NextDouble() - 0.5f) * 110f;
                        }
                        if (!hasVisible && !hasThreat) Yaw = MoveAngle(Yaw, ScanYaw, 55f * dt);

                        // Shift to another point inside the spot now and then
                        // instead of standing frozen for the whole round.
                        if (now >= NextPeekAt && !hasVisible)
                        {
                            NextPeekAt = now + 3.2f + (float)Rng.NextDouble() * 4f;
                            if (Nav != null)
                            {
                                Vector3 jitter = new(
                                    ((float)Rng.NextDouble() - 0.5f) * 3.2f, 0f,
                                    ((float)Rng.NextDouble() - 0.5f) * 3.2f);
                                int guard = Nav.NearestNode(CampPos + jitter, 2.6f, 1.6f);
                                if (guard >= 0)
                                {
                                    Vector3 gp = Nav.Nodes[guard].Pos;
                                    if (SetPath(gp, now, true))
                                    {
                                        Goal = gp;
                                        GoalAt = now;
                                        HasGoal = true;
                                        DefenseGoal = true;
                                    }
                                }
                            }
                        }
                    }
                    else if (CampSet && !CampReached && !PathClimbing &&
                             campDist < 4.5f && campDy > 1.6f)
                    {
                        // Standing on the floor under the hold spot and the
                        // route ends there: this camp cannot be entered from
                        // this side. Drop it instead of staring at the wall.
                        BadCamps.Add(CampNode);
                        Console.WriteLine($"[{Name}] camp unreachable below node={CampNode} dy={campDy:F1}");
                        CampSet = false;
                        CampRank = -1;
                        CampNode = -1;
                        CampReached = false;
                        NextCampTryAt = 0f;
                        HasGoal = false;
                        DefenseGoal = false;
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
                    if (!HasGoal || now - GoalAt > 12f || HorizontalDist(MyPos, Goal) < 2.0f)
                    {
                        if (!TrySetCampHuntPath(now) && !TrySetRoamPath(now)) TryPickGoal(now);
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
            else if (tdm && TryNearestOpponent(400f, out Vector3 enemyPos, out float enemyDist))
            {
                // TDM bots must look for fights. The snapshots carry every
                // player position, so without a line of sight they head for
                // the nearest enemy instead of hiding in a random corner.
                if (now >= NextRepathAt || !HasGoal ||
                    HorizontalDist(Goal, enemyPos) > 10f || now - GoalAt > 6f)
                {
                    NextRepathAt = now + 2.2f + (float)Rng.NextDouble() * 1.2f;
                    if (!TrySetChasePath(now, enemyPos))
                    {
                        HasGoal = false;
                        // No route to the enemy: take a real navmesh route
                        // instead of walking into the nearest wall.
                        if (!TrySetAdvancePath(now, enemyPos) && Nav == null) TryPickGoal(now);
                    }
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
                else
                {
                    Vector3 to = enemyPos - MyPos;
                    to.Y = 0f;
                    if (to.LengthSquared() > 0.01f)
                        wish = ChooseDirection(Vector3.Normalize(to), 2.2f);
                }
                sprint = enemyDist > 12f;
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
            // slow, so a fleeing player naturally looks where they run, except
            // a survivor with a visible zombie: that one kites and shoots.
            // TDM bots used to skip this branch entirely and stared at the
            // horizon while strafing sideways.
            if ((survivor || zombie || tdm) && wish.LengthSquared() > 0.01f)
            {
                bool faceTarget = (zombie && hasVisible && threatDist < 3.6f) ||
                                  (survivor && hasVisible) ||
                                  (tdm && hasVisible);
                if (!faceTarget)
                {
                    float moveYaw = MathF.Atan2(wish.X, wish.Z) * Rad2Deg;
                    float turn = zombie ? 300f : tdm ? 250f : 240f;
                    Yaw = MoveAngle(Yaw, moveYaw, turn * dt);
                }
            }

            if (survivor)
            {
                if (hasVisible)
                {
                    float targetYaw = MathF.Atan2(visiblePos.X - MyPos.X, visiblePos.Z - MyPos.Z) * Rad2Deg;
                    Yaw = MoveAngle(Yaw, targetYaw, 420f * dt);
                    Pitch = MoveValue(Pitch, visiblePitch, 340f * dt);
                    float err = MathF.Abs(AngleDelta(Yaw, targetYaw)) + MathF.Abs(Pitch - visiblePitch);
                    fireNow = UpdateBurst(now, err, 9f + (1f - AimSkill) * 6f, ReactionTime + 0.1f);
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
                        Yaw = MoveAngle(Yaw, targetYaw, 460f * dt);
                        Pitch = MoveValue(Pitch, visiblePitch, 380f * dt);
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
                // Human-like tracking: fast turn, short reaction and an aim
                // cone that tightens with skill instead of an instant lock.
                float turnRate = 900f + AimSkill * 400f;
                float aimYaw = visibleYaw + AimJitterYaw;
                float aimPitch = visiblePitch + AimJitterPitch;
                Yaw = MoveAngle(Yaw, aimYaw, turnRate * dt);
                Pitch = MoveValue(Pitch, aimPitch, (700f + AimSkill * 300f) * dt);
                float err = MathF.Abs(AngleDelta(Yaw, aimYaw)) + MathF.Abs(Pitch - aimPitch);
                float threshold = 6f + (1f - AimSkill) * 5f;
                fireNow = UpdateBurst(now, err, threshold, ReactionTime);
            }
            else if (tdm)
            {
                // Nobody stands perfectly still staring at one pixel. Idle
                // bots scan slowly, and their pitch settles back to level.
                if (wish.LengthSquared() < 0.01f)
                {
                    if (now >= NextScanAt)
                    {
                        NextScanAt = now + 2.2f + (float)Rng.NextDouble() * 3.2f;
                        ScanYaw = Yaw + ((float)Rng.NextDouble() - 0.5f) * 130f;
                    }
                    Yaw = MoveAngle(Yaw, ScanYaw, 45f * dt);
                }
                Pitch = MoveValue(Pitch, 0f, 55f * dt);
            }

            // Perceived reaction: time from first sight of a new enemy to the
            // first shot. This is what the player actually feels, including
            // aim settling and the AI tick granularity.
            if (hasVisible && fireNow && !ShotLogged && now >= AcquiredAt)
            {
                ShotLogged = true;
                double ms = (now - AcquiredAt) * 1000.0;
                ReactMs += ms;
                ReactCount++;
                if (ReactCount % 50 == 1)
                    Console.WriteLine($"[react] {Name} {ms:F0}ms dist={visibleDist:F1} skill={AimSkill:F2}");
            }

            // Climb links: pitch at the landing node and let the free-fly
            // volume carry us. Shooting while flying is not human-like, so
            // suspend it for the climb.
            if (PathClimbing && Path.Count > PathIndex)
            {
                Vector3 cto = PathClimbTarget - MyPos;
                float chd = MathF.Sqrt(cto.X * cto.X + cto.Z * cto.Z);
                float cyaw = chd > 0.08f ? MathF.Atan2(cto.X, cto.Z) * Rad2Deg : Yaw;
                Yaw = MoveAngle(Yaw, cyaw, 240f * dt);
                Pitch = MoveValue(Pitch, PathClimbPitch, 170f * dt);
                fireNow = false;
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
                if (Move && wish.LengthSquared() > 0.01f && moved < 0.18f)
                {
                    Stuck++;
                    StuckStreak++;
                }
                else
                {
                    Stuck = 0;
                    StuckStreak = 0;
                }
                StuckPos = MyPos;
                if (Stuck >= 2)
                {
                    Stuck = 0;
                    StuckEvents++;
                    if (StuckEvents % 50 == 1)
                        Console.WriteLine($"[stuck] {Name} map={Map?.Key ?? "?"} at=({MyPos.X:F1},{MyPos.Y:F1},{MyPos.Z:F1}) goal=({Goal.X:F1},{Goal.Y:F1},{Goal.Z:F1}) path={Path.Count - PathIndex} camp={CampSet} def={DefenseGoal}");
                    StrafeDir = -StrafeDir;
                    Path.Clear();
                    PathJumps.Clear();
                PathKinds.Clear();
                    PathIndex = 0;
                    JumpIndex = -1;
                    NextRepathAt = 0f;

                    // Stuck on the way into the hold spot: this camp is not
                    // reachable for this bot. Blacklist it for the map and
                    // move to the next candidate instead of grinding the wall.
                    float stuckCampDist = CampSet ? CampDist() : 999f;
                    if (DefenseGoal && CampSet && CampNode >= 0 &&
                        stuckCampDist > 0.5f && stuckCampDist < 6f)
                    {
                        BadCamps.Add(CampNode);
                        Console.WriteLine($"[{Name}] camp unreachable node={CampNode} dist={stuckCampDist:F1}");
                        CampSet = false;
                        CampRank = -1;
                        CampNode = -1;
                        CampReached = false;
                        NextCampTryAt = 0f;
                        HasGoal = false;
                        DefenseGoal = false;
                    }
                    else if (!CampSet && HasGoal &&
                             HorizontalDist(MyPos, Goal) < 2.5f &&
                             MathF.Abs(MyPos.Y - Goal.Y) < 1.0f)
                    {
                        // The last couple of metres are blocked by a prop or
                        // railing. Treat the point as reached and pick a new
                        // objective instead of headbutting it.
                        HasGoal = false;
                        GoalAt = 0f;
                    }

                    // Keep the current objective: a chase or a flee goal is
                    // still valid, the route to it was not.
                    if (StuckStreak <= 2 && HasGoal)
                    {
                        if (!SetPath(Goal, now, true)) HasGoal = false;
                    }
                    else
                    {
                        HasGoal = false;
                        DefenseGoal = false;
                        StuckStreak = 0;
                        if (Nav != null) TrySetRoamPath(now);
                        else if (Map != null) TryPickGoal(now);
                    }
                }
            }

            OutWish = wish;
            OutFire = fireNow;
            if (jumpNow || JumpQueued)
            {
                OutJump = true;
                JumpQueued = false;
            }
        }

        /// <summary>Sends the cached control state at 30 Hz. Pathfinding and
        /// target scanning run on a slower clock, so a heavy AI tick cannot
        /// starve the server's AFK check.</summary>
        private void SendInput(float now)
        {
            if (Peer == null || !Joined) return;

            bool jump = OutJump;
            OutJump = false;
            if (jump)
            {
                Jumps++;
                NextJumpAt = now + 2.5f + (float)Rng.NextDouble() * 3f;
            }

            float yawRad = Yaw * MathF.PI / 180f;
            Vector3 forward = new(MathF.Sin(yawRad), 0f, MathF.Cos(yawRad));
            Vector3 right = new(MathF.Cos(yawRad), 0f, -MathF.Sin(yawRad));
            float mx = Vector3.Dot(OutWish, right);
            float mz = Vector3.Dot(OutWish, forward);

            byte buttons = 0;
            if (OutFire) buttons |= Protocol.BtnFire;
            if (jump) buttons |= Protocol.BtnJump;

            Seq++;
            Inputs++;
            NetDataWriter w = new();
            w.Put(Protocol.CInput);
            w.Put(Seq);
            w.Put(mx);
            w.Put(mz);
            w.Put(Yaw);
            w.Put(Pitch);
            w.Put(buttons);
            Peer.Send(w, DeliveryMethod.Unreliable);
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
                int index = ChooseRoamNode(attempt);
                if (index < 0) continue;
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

        private bool TrySetDefensePath(float now)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;

            // First choice: a raised spot close to the spawn, so survivors have
            // height and a wall behind them when the infestation starts.
            List<(int Index, float Score)> high = new();
            for (int i = 0; i < Nav.Nodes.Length; i++)
            {
                Vector3 p = Nav.Nodes[i].Pos;
                float dMe = HorizontalDist(p, MyPos);
                if (dMe < 2.5f || dMe > 22f) continue;
                float height = p.Y - MyPos.Y;
                if (height < 0.30f || height > 8f) continue;
                float score = height * 9f - dMe * 0.45f;
                high.Add((i, score));
            }
            high.Sort((a, b) => b.Score.CompareTo(a.Score));
            int tries = Math.Min(10, high.Count);
            for (int k = 0; k < tries; k++)
            {
                Vector3 goal = Nav.Nodes[high[k].Index].Pos;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                DefenseGoal = true;
                GoalIsClimb = true;
                return true;
            }

            // No ledge nearby: take any reachable position a few metres from
            // the spawn instead of running randomly across the whole map.
            List<(int Index, float Score)> flat = new();
            for (int i = 0; i < Nav.Nodes.Length; i++)
            {
                Vector3 p = Nav.Nodes[i].Pos;
                float dMe = HorizontalDist(p, MyPos);
                if (dMe < 4f || dMe > 16f) continue;
                float height = p.Y - MyPos.Y;
                if (height < -1.5f || height > 3f) continue;
                flat.Add((i, -MathF.Abs(dMe - 8f) + height * 2f));
            }
            flat.Sort((a, b) => b.Score.CompareTo(a.Score));
            tries = Math.Min(8, flat.Count);
            for (int k = 0; k < tries; k++)
            {
                Vector3 goal = Nav.Nodes[flat[k].Index].Pos;
                if (!SetPath(goal, now, true)) continue;
                Goal = goal;
                GoalAt = now;
                HasGoal = true;
                DefenseGoal = true;
                GoalIsClimb = goal.Y > MyPos.Y + 0.3f;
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

        /// <summary>Greedy step along the navmesh toward a target when the
        /// full route is unavailable. Keeps bots advancing cover to cover
        /// instead of standing at the base and pushing into a wall.</summary>
        private bool TrySetAdvancePath(float now, Vector3 target)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;
            float current = HorizontalDist(MyPos, target);
            int best = -1;
            float bestDist = current;
            foreach (int i in Nav.NearestNodes(MyPos, 16f, 4f, 32))
            {
                Vector3 p = Nav.Nodes[i].Pos;
                float d = HorizontalDist(p, target);
                if (d < bestDist - 1.5f)
                {
                    bestDist = d;
                    best = i;
                }
            }
            if (best < 0) return false;

            Vector3 goal = Nav.Nodes[best].Pos;
            if (!SetPath(goal, now, true)) return false;
            Goal = goal;
            GoalAt = now;
            HasGoal = true;
            DefenseGoal = false;
            GoalIsClimb = goal.Y > MyPos.Y + 0.4f;
            return true;
        }

        private bool TrySetClimbPath(float now, Vector3 target)
        {
            if (Nav == null || Nav.Nodes.Length == 0) return false;

            List<(int Index, float Score)> candidates = new();
            foreach (int i in Nav.NearestNodes(target, 5.5f, 4.0f, 32))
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
            foreach (int i in Nav.NearestNodes(MyPos, 7f, 6f, 24))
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

        /// <summary>Nearest alive player on the other team, seen or not.</summary>
        private bool TryNearestOpponent(float maxDist, out Vector3 position, out float distance)
        {
            position = Vector3.Zero;
            distance = float.MaxValue;
            foreach (KeyValuePair<int, (Vector3 Pos, byte Team, bool Alive)> kv in Targets)
            {
                if (kv.Key == MyId || !kv.Value.Alive) continue;
                if (kv.Value.Team == MyTeam || kv.Value.Team == 0) continue;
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
            // Check knees and chest, not just the middle of the capsule.
            Vector3 low = MyPos + new Vector3(0f, 0.38f, 0f);
            if (Map.Bvh.Raycast(low, dir, probe, out _, out _)) return false;
            Vector3 high = MyPos + new Vector3(0f, 1.05f, 0f);
            return !Map.Bvh.Raycast(high, dir, probe, out _, out _);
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
        private readonly Dictionary<int, string> _botRoomMaps = new();
        private readonly Dictionary<int, byte> _botRoomModes = new();
        private readonly Queue<string> _tdmQueue = new();
        private readonly Queue<string> _zombieQueue = new();
        private readonly int _minTarget;
        private readonly int _maxTarget;
        private readonly int _targetRooms;
        private readonly int _tdmRooms;
        private readonly int _zombieRooms;
        private float _nextTargetAt = 600f;
        private float _nextRoomsAt = 2f;
        private float _nextTickAt;
        private float _nextListAt;
        private float _lastListNow = -100f;
        private int _lastListVersion = -1;
        private int _listIndex;
        private int _target;
        private string _lastPickedMap = "";
        public volatile int AssignedNow;
        public volatile int TargetNow;
        public int BotRoomCount => _botRooms.Count;

        public AutoManager(Shared shared, List<BotClient> clients, int minTarget, int maxTarget, int rooms)
        {
            _shared = shared;
            _clients = clients;
            _minTarget = Math.Max(1, minTarget);
            _maxTarget = Math.Max(_minTarget, Math.Min(maxTarget, Math.Max(1, clients.Count)));
            _targetRooms = Math.Clamp(rooms, 1, 64);
            _zombieRooms = Math.Clamp((int)MathF.Round(_targetRooms * 0.4f), 1, _targetRooms);
            _tdmRooms = _targetRooms - _zombieRooms;
            _target = _minTarget + _rng.Next(_maxTarget - _minTarget + 1);
            TargetNow = _target;
            RefillQueue(_tdmQueue, ModeMaps(GameMode.Tdm));
            RefillQueue(_zombieQueue, ModeMaps(GameMode.Zombie));
            Console.WriteLine($"[auto] target {_target} bots, {_targetRooms} rooms ({_tdmRooms} tdm + {_zombieRooms} zombie), {_maxTarget} clients");
        }

        private IReadOnlyList<string> ModeMaps(GameMode mode)
        {
            return _shared.Rules?.For(mode) ??
                   (mode == GameMode.Zombie ? MapRules.Default.Zombie : MapRules.Default.Tdm);
        }

        public void Tick(float now)
        {
            if (now < _nextTickAt) return;
            _nextTickAt = now + 0.40f;

            if (now >= _nextListAt)
            {
                _nextListAt = now + 1.5f;
                RequestRoomList();
            }

            int listVersion = _shared.RoomsVersion;
            if (listVersion != _lastListVersion)
            {
                _lastListVersion = listVersion;
                _lastListNow = now;
            }
            bool freshList = _lastListVersion >= 0 && now - _lastListNow <= 8f;

            HashSet<int> live = new();
            foreach (RoomEntry room in _shared.Rooms)
            {
                live.Add(room.Id);
                _lastSeen[room.Id] = now;
            }

            foreach (BotClient bot in _clients)
            {
                if (!bot.AutoCreatedRoom) continue;
                bot.AutoCreatedRoom = false;
                if (bot.JoinedRoomId <= 0) continue;
                _botRooms.Add(bot.JoinedRoomId);
                _lastSeen[bot.JoinedRoomId] = now;
                _firstSeen.TryAdd(bot.JoinedRoomId, now);
                if (!string.IsNullOrEmpty(bot.JoinedMap)) _botRoomMaps[bot.JoinedRoomId] = bot.JoinedMap;
                _botRoomModes[bot.JoinedRoomId] = bot.JoinedMode;
                Console.WriteLine($"[auto] bot room {bot.JoinedRoomId} {bot.JoinedMap} mode={bot.JoinedMode}");
            }

            if (freshList && live.Count > 0)
            {
                foreach (int id in new List<int>(_firstSeen.Keys))
                    if (!live.Contains(id) && now - SeenAt(id) > 12f) _firstSeen.Remove(id);
                foreach (int id in new List<int>(_botRooms))
                {
                    if (!live.Contains(id) && now - SeenAt(id) > 12f)
                    {
                        _botRooms.Remove(id);
                        _botRoomMaps.Remove(id);
                        _botRoomModes.Remove(id);
                    }
                }
                foreach (int id in new List<int>(_lastSeen.Keys))
                    if (now - _lastSeen[id] > 120f) _lastSeen.Remove(id);
            }

            // A room disappeared: drop its assignment so the bot can reconnect.
            foreach (BotClient bot in _clients)
            {
                if (bot.DesiredRoom > 0 && freshList && !live.Contains(bot.DesiredRoom) &&
                    now - SeenAt(bot.DesiredRoom) > 12f)
                {
                    bot.DesiredRoom = -1;
                    bot.JoinRoom = -1;
                    bot.CreateRoom = -1;
                }
                if (bot.Joined && bot.JoinedRoomId > 0 && freshList && !live.Contains(bot.JoinedRoomId) &&
                    now - SeenAt(bot.JoinedRoomId) > 12f)
                {
                    bot.LeaveRoom();
                }
            }

            if (now >= _nextTargetAt)
            {
                _nextTargetAt = now + 600f;
                _target = _minTarget + _rng.Next(_maxTarget - _minTarget + 1);
                TargetNow = _target;
                Console.WriteLine($"[auto] target bots now {_target}");
            }

            int pendingTdm = 0, pendingZombie = 0, pendingCreates = 0;
            foreach (BotClient bot in _clients)
            {
                if (bot.CreateRoom < 0) continue;
                pendingCreates++;
                if (bot.CreateRoom == (int)GameMode.Zombie) pendingZombie++;
                else pendingTdm++;
            }

            int liveTdm = 0, liveZombie = 0;
            foreach (RoomEntry room in _shared.Rooms)
            {
                if (room.Mode == (byte)GameMode.Zombie) liveZombie++;
                else liveTdm++;
            }
            int botTdm = 0, botZombie = 0;
            foreach (int id in _botRooms)
            {
                if (_botRoomModes.TryGetValue(id, out byte m) && m == (byte)GameMode.Zombie) botZombie++;
                else botTdm++;
            }

            int tdmCount = Math.Max(liveTdm, botTdm) + pendingTdm;
            int zombieCount = Math.Max(liveZombie, botZombie) + pendingZombie;
            int knownRooms = Math.Max(_shared.Rooms.Count, _botRooms.Count) + pendingCreates;

            bool needTdm = tdmCount < _tdmRooms;
            bool needZombie = zombieCount < _zombieRooms;
            bool needTotal = knownRooms < _targetRooms;

            if ((needTdm || needZombie || needTotal) && now >= _nextRoomsAt)
            {
                bool makeZombie;
                if (needZombie && needTdm)
                {
                    float zDef = (_zombieRooms - zombieCount) / (float)_zombieRooms;
                    float tDef = (_tdmRooms - tdmCount) / (float)_tdmRooms;
                    makeZombie = zDef >= tDef;
                }
                else if (needZombie) makeZombie = true;
                else if (needTdm) makeZombie = false;
                else makeZombie = _rng.NextDouble() < 0.4;

                BotClient? creator = FindFreeClient();
                if (creator != null)
                {
                    if (CreateBotRoom(creator, makeZombie ? (byte)GameMode.Zombie : (byte)GameMode.Tdm, now))
                        _nextRoomsAt = now + (knownRooms < _targetRooms ? 1.0f : 6f) + (float)_rng.NextDouble();
                    else
                        _nextRoomsAt = now + 3f;
                }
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

            List<RoomEntry> rooms = new(_shared.Rooms);
            rooms.Sort((a, b) =>
            {
                int ha = _botRooms.Contains(a.Id) ? 0 : 1;
                int hb = _botRooms.Contains(b.Id) ? 0 : 1;
                if (ha != hb) return ha.CompareTo(hb);
                return a.Id.CompareTo(b.Id);
            });

            foreach (RoomEntry room in rooms)
            {
                if (room.Max <= 0) continue;

                int ourJoined = 0;
                foreach (BotClient bot in _clients)
                    if (bot.Joined && bot.JoinedRoomId == room.Id) ourJoined++;

                int humans = Math.Max(0, room.Players - ourJoined);
                int desired = DesiredBots(room, humans);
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
                        // Keep at least one bot in an auto room or it closes.
                        if (_botRooms.Contains(room.Id) && current - extra <= 0) break;
                        Unassign(bot);
                        extra--;
                        assignedTotal--;
                    }
                }
            }

            int over = assignedTotal - _target;
            if (over > 0)
            {
                for (int i = _clients.Count - 1; i >= 0 && over > 0; i--)
                {
                    BotClient bot = _clients[i];
                    if (bot.DesiredRoom <= 0) continue;
                    Unassign(bot);
                    over--;
                    assignedTotal--;
                }
            }

            AssignedNow = assignedTotal;
        }

        private float SeenAt(int roomId)
        {
            return _lastSeen.TryGetValue(roomId, out float t) ? t : 0f;
        }

        private int DesiredBots(RoomEntry room, int humans)
        {
            int perRoom = Math.Clamp(_target / Math.Max(1, _targetRooms), 6, 8);
            int extra = Math.Max(0, _target - perRoom * _targetRooms);
            int jitter = room.Id % Math.Max(1, _targetRooms);
            int want = perRoom + (jitter < extra ? 1 : 0);
            return Math.Clamp(want - humans, 0, 8);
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

        private bool CreateBotRoom(BotClient creator, byte mode, float now)
        {
            MapData? map = PickMap(mode);
            if (map == null)
            {
                Console.WriteLine($"[auto] no whitelisted map for mode {mode}");
                return false;
            }

            creator.CreateRoom = mode;
            creator.CreateRoomName = "Auto " + (mode == (byte)GameMode.Zombie ? "Zombie " : "TDM ") + map.Name;
            creator.RequestedMap = map.Name;
            creator.DesiredRoom = 0;
            creator.LastJoinTry = 0f;
            creator.AutoCreatedRoom = false;
            Console.WriteLine($"[auto] {creator.Name} creates {(mode == (byte)GameMode.Zombie ? "zombie" : "tdm")} room on {map.Name}");
            return true;
        }

        private MapData? PickMap(byte mode)
        {
            Queue<string> queue = mode == (byte)GameMode.Zombie ? _zombieQueue : _tdmQueue;
            IReadOnlyList<string> names = ModeMaps(mode == (byte)GameMode.Zombie ? GameMode.Zombie : GameMode.Tdm);

            HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
            foreach (RoomEntry room in _shared.Rooms) used.Add(room.Map);
            foreach (string usedMap in _botRoomMaps.Values) used.Add(usedMap);
            foreach (BotClient bot in _clients)
                if (bot.CreateRoom >= 0 && !string.IsNullOrEmpty(bot.RequestedMap)) used.Add(bot.RequestedMap);

            for (int attempt = 0; attempt < names.Count * 2; attempt++)
            {
                if (queue.Count == 0) RefillQueue(queue, names);
                if (queue.Count == 0) break;
                string name = queue.Dequeue();
                if (used.Contains(name)) continue;
                string key = mode == (byte)GameMode.Zombie ? name + "#zombie" : name;
                if (!_shared.Maps.TryGetValue(key, out MapData? map)) continue;
                _lastPickedMap = name;
                return map;
            }

            // All whitelisted maps are already in use: recycle, but avoid the
            // map we picked last time so the same room is not recreated twice.
            List<string> fallback = new();
            foreach (string name in names)
            {
                string key = mode == (byte)GameMode.Zombie ? name + "#zombie" : name;
                if (!name.Equals(_lastPickedMap, StringComparison.OrdinalIgnoreCase) &&
                    _shared.Maps.ContainsKey(key))
                    fallback.Add(name);
            }
            if (fallback.Count == 0) fallback.AddRange(names);
            if (fallback.Count == 0) return null;

            string pick = fallback[_rng.Next(fallback.Count)];
            _lastPickedMap = pick;
            string pickKey = mode == (byte)GameMode.Zombie ? pick + "#zombie" : pick;
            return _shared.Maps.TryGetValue(pickKey, out MapData? chosen) ? chosen : null;
        }

        private void RefillQueue(Queue<string> queue, IReadOnlyList<string> names)
        {
            HashSet<string> zombieMaps = new(ModeMaps(GameMode.Zombie), StringComparer.OrdinalIgnoreCase);
            List<string> preferred = new();
            List<string> reserved = new();

            bool zombieQueue = queue == _zombieQueue;
            foreach (string name in names)
            {
                string key = zombieQueue ? name + "#zombie" : name;
                if (!_shared.Maps.ContainsKey(key)) continue;
                if (preferred.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                    reserved.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (queue == _tdmQueue && zombieMaps.Contains(name)) reserved.Add(name);
                else preferred.Add(name);
            }

            Shuffle(preferred);
            Shuffle(reserved);
            preferred.AddRange(reserved);

            if (preferred.Count > 1 && preferred[0].Equals(_lastPickedMap, StringComparison.OrdinalIgnoreCase))
                (preferred[0], preferred[^1]) = (preferred[^1], preferred[0]);

            foreach (string name in preferred) queue.Enqueue(name);
        }

        private void Shuffle(List<string> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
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

    /// <summary>
    /// Owns the bot clients inside the server process. No --bot process and no
    /// external supervisor: a server restart brings all rooms back by itself.
    /// </summary>
    public sealed class Host
    {
        private readonly Shared _shared;
        private readonly List<BotClient> _clients;
        private readonly AutoManager _manager;
        private readonly string _host;
        private readonly int _port;
        private Thread? _thread;
        private volatile bool _stop;
        private volatile int _connected;
        private volatile int _joined;

        public string Status =>
            $"connected={_connected} joined={_joined} assigned={_manager.AssignedNow} target={_manager.TargetNow} botrooms={_manager.BotRoomCount}";

        public Host(Dictionary<string, MapData> maps, MapRules rules, string host, int port, int min, int max, int rooms)
        {
            _shared = new Shared { Rules = rules };
            foreach (KeyValuePair<string, MapData> kv in maps) _shared.Maps[kv.Key] = kv.Value;
            _host = host;
            _port = port;
            _clients = new List<BotClient>(Math.Max(1, max));

            for (int i = 0; i < Math.Max(1, max); i++)
            {
                BotClient bot = new(AutoName(i), _shared, i)
                {
                    Auto = true,
                    Move = true,
                    CanFire = true,
                    Aim = true,
                    Host = host,
                    Port = port,
                    NextConnectAt = i * 0.08f
                };
                _clients.Add(bot);
            }

            _manager = new AutoManager(_shared, _clients, min, max, rooms);
        }

        public void Start()
        {
            WarmNavs();
            _thread = new Thread(Loop) { IsBackground = true, Name = "VlalBots" };
            _thread.Start();
            Console.WriteLine($"[bots] in-process host: {_clients.Count} clients -> {_host}:{_port}");
        }

        private void WarmNavs()
        {
            MapRules rules = _shared.Rules ?? MapRules.Default;
            List<string> keys = new();
            foreach (string name in rules.Tdm) keys.Add(name);
            foreach (string name in rules.Zombie) keys.Add(name + "#zombie");

            List<MapData> maps = new();
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            foreach (string key in keys)
            {
                if (!_shared.Maps.TryGetValue(key, out MapData? map)) continue;
                if (seen.Add(map.Key)) maps.Add(map);
            }

            Console.WriteLine($"[bots] warming {maps.Count} navmeshes");
            long started = Environment.TickCount64;
            Parallel.ForEach(maps, map =>
            {
                NavMesh nav = NavMesh.LoadOrBuild(map);
                lock (_shared.Navs) _shared.Navs[map.Key] = nav;
            });
            Console.WriteLine($"[bots] navmeshes ready in {Environment.TickCount64 - started} ms");
        }

        private void Loop()
        {
            Stopwatch sw = Stopwatch.StartNew();
            float last = 0f;
            float nextStatus = 0f;

            while (!_stop)
            {
                float now = (float)sw.Elapsed.TotalSeconds;
                float dt = now - last;
                last = now;

                foreach (BotClient bot in _clients) bot.Poll(dt, now);
                _manager.Tick(now);

                if (now >= nextStatus)
                {
                    nextStatus = now + 5f;
                    int connected = 0, joined = 0;
                    int moved = 0, jumps = 0, stuck = 0, inputs = 0, aiCalls = 0;
                    double aiMs = 0, reactMs = 0;
                    long reactCount = 0;
                    float travel = 0f;
                    foreach (BotClient bot in _clients)
                    {
                        if (bot.Peer != null) connected++;
                        if (!bot.Joined) continue;
                        joined++;
                        if (bot.Traveled > 3f) moved++;
                        travel += bot.Traveled;
                        jumps += bot.Jumps;
                        stuck += bot.StuckEvents;
                        inputs += bot.Inputs;
                        aiMs += bot.AiMs;
                        aiCalls += bot.AiCalls;
                        reactMs += bot.ReactMs;
                        reactCount += bot.ReactCount;
                    }
                    _connected = connected;
                    _joined = joined;
                    Console.WriteLine($"[bots] connected={connected}/{_clients.Count} joined={joined} assigned={_manager.AssignedNow} target={_manager.TargetNow} botrooms={_manager.BotRoomCount} moved={moved} travel={(joined > 0 ? travel / joined : 0f):F0}m jumps={jumps} stuck={stuck} ai={(aiCalls > 0 ? aiMs / aiCalls : 0):F2}ms in={(joined > 0 && now > 1f ? inputs / (joined * now) : 0f):F0}/s path={(PathCalls > 0 ? PathMs / PathCalls : 0):F1}ms/{PathCalls}/{PathFails} nav={NavMesh.DiagNearMs:F0}/{NavMesh.DiagAstarMs:F0}/{NavMesh.DiagSmoothMs:F0} pf={NavMesh.FailStart}/{NavMesh.FailGoal}/{NavMesh.FailAstar}/{NavMesh.FailCap}/{NavMesh.FailComp} react={(reactCount > 0 ? reactMs / reactCount : 0):F0}ms/{reactCount}");
                }

                Thread.Sleep(10);
            }

            foreach (BotClient bot in _clients)
            {
                try
                {
                    bot.Net.DisconnectAll();
                    bot.Net.Stop();
                }
                catch
                {
                    // shutdown
                }
            }
        }

        public void Stop()
        {
            _stop = true;
            _thread?.Join(5000);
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
        int minTarget = 90;
        int maxTarget = 120;
        int autoRooms = 15;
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
                case "--rooms": autoRooms = int.Parse(args[++i]); break;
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
            shared.Rules = MapRules.Load(Path.Combine(mapsDir, "modes.json"));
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
                Auto = auto,
                Host = host,
                Port = port,
                NextConnectAt = auto ? i * 0.08f : 0f
            };
            clients.Add(bot);
            if (!auto)
            {
                bot.Start(host, port);
                Thread.Sleep(150);
            }
        }

        AutoManager? manager = auto ? new AutoManager(shared, clients, minTarget, maxTarget, autoRooms) : null;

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
