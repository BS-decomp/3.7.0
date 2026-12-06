using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;

namespace VlalStrike.Server;

public enum GameMode : byte
{
    Tdm = 0,
    Zombie = 7
}

public enum RoundState : byte
{
    Waiting = 0,
    StartRound = 1,
    PlayRound = 2,
    EndRound = 3
}

public readonly struct WeaponDef
{
    public readonly string Name;
    public readonly int Damage;
    public readonly float Interval;
    public readonly int Magazine;
    public readonly float Range;
    public readonly float Spread;
    public readonly bool Automatic;

    public WeaponDef(string name, int damage, float interval, int magazine, float range, float spread, bool automatic)
    {
        Name = name;
        Damage = damage;
        Interval = interval;
        Magazine = magazine;
        Range = range;
        Spread = spread;
        Automatic = automatic;
    }
}

public readonly record struct MatchSummary(int Kills, int Deaths, int Headshots, long Money, long Xp)
{
    public bool HasResult => Kills > 0 || Deaths > 0 || Headshots > 0 || Money > 0 || Xp > 0;
}

public sealed class Player
{
    public int Id;
    public NetPeer Peer = null!;
    public string AccountId = "";
    public string Name = "";
    public bool IsBot;
    public int Team;
    public bool Zombie;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Yaw;
    public float Pitch;
    public bool Grounded;
    public bool Alive;
    public int Health;
    public int MaxHealth = 100;
    public int WeaponSlot = 2;
    public int WeaponId;
    public int WeaponSkinId;
    public readonly int[] WeaponIds = new int[3];
    public readonly int[] WeaponSkinIds = new int[3];
    // Ammo is tracked per weapon slot (0 knife, 1 pistol, 2 primary). The
    // server is the only source of truth: switching slots never refills.
    public readonly int[] Mag = new int[3];
    public readonly int[] Reserve = new int[3];
    public readonly float[] NextFire = new float[3];
    public readonly float[] ReloadEnd = new float[3];
    public float NextSwitch;
    // Окно запросов CWeaponQuery: не чаще 10 раз в секунду с игрока.
    public float WeaponQueryWindow;
    public int WeaponQueryCount;
    public float NextTeamAt;
    public int Kills;
    public int Deaths;
    public int Headshots;
    public long PendingMoney;
    public long PendingXp;
    public int SessionKills;
    public int SessionDeaths;
    public int SessionHeadshots;
    public long SessionMoney;
    public long SessionXp;
    public float RespawnAt;
    public float SpawnProtect;
    public uint LastInputSeq;
    public float LastInputTime;
    public float MoveX;
    public float MoveZ;
    public byte Buttons;
    public bool Crouch;
    public readonly List<int> Cache = new();
    public float JoinedAt;
    public float LastChatAt;
    public bool Ready;
    public float LastPosTime;
    public bool PosDriven;
    public int Rejects;
    public float LastPosLog;
    public float LastCorrectAt;
    public float NextTeleportAt;
    public Vector3 LastStuckPos;
    public float LastStuckCheck;
    public int StuckChecks;

    public bool IsZombieNow => Zombie;
}

public sealed class Room
{
    public const int TdmMaxScore = 100;
    public const int ZombieMaxScore = 20;
    public const float TdmRoundTime = 900f;
    public const float ZombieRoundTime = 300f;
    public const float InfestationDelay = 20f;
    public const float MatchEndDelay = 5f;
    public const float MapChangeDelay = 5f;
    public const float RoundEndDelay = 8f;
    public const float SwitchCooldown = 0.35f;
    public const float TeamSwitchCooldown = 1f;
    public const float RespawnDelay = 3f;

    // A client that stops sending positions for this long has its body taken
    // over by the server, so a frozen app cannot hover in the air.
    public const float InputLostAfter = 2f;

    // Preferred distance from a living enemy when the server picks a spawn.
    public const float SpawnMinEnemyDistance = 8f;

    public static bool Verbose;

    public static readonly WeaponDef[] Weapons =
    {
        new("Knife", 55, 0.45f, -1, 2.2f, 0f, false),
        new("Pistol", 26, 0.22f, 12, 120f, 0.012f, false),
        new("Rifle", 33, 0.105f, 30, 200f, 0.018f, true)
    };

    private readonly Random _rng;
    private readonly Db _db;
    private readonly IReadOnlyList<MapData> _rotation;
    private bool _matchOver;
    private float _rotationUntil;

    public int Id { get; }
    public string Name { get; }
    public string Password { get; }
    public GameMode Mode { get; }
    public MapData Map { get; private set; }
    public int MaxPlayers { get; }
    public Dictionary<int, Player> Players { get; } = new();
    public RoundState State { get; private set; }
    public int ScoreBlue { get; private set; }
    public int ScoreRed { get; private set; }
    public float RoundTimer { get; private set; }
    public float StateUntil { get; private set; }
    public uint TickCount { get; private set; }
    public float CreatedAt { get; }
    public float LastActivity { get; private set; }
    public string LastMessage { get; private set; } = "";
    private float _nextPlayersAt;

    public Room(int id, string name, string password, GameMode mode, MapData map, int maxPlayers,
        float now, Db db, IReadOnlyList<MapData> rotation)
    {
        Id = id;
        Name = name;
        Password = password;
        Mode = mode;
        Map = map;
        MaxPlayers = Math.Clamp(maxPlayers, 2, 32);
        CreatedAt = now;
        LastActivity = now;
        _rng = new Random(id * 7919 + Environment.TickCount);
        State = RoundState.Waiting;
        _db = db;
        _rotation = rotation;
    }

    public int PlayerCount => Players.Count;

    public bool CheckPassword(string password) => string.IsNullOrEmpty(Password) || Password == password;

    public void AddPlayer(Player player, float now)
    {
        player.JoinedAt = now;
        player.LastInputTime = now;
        player.LastPosTime = now;
        player.LastInputSeq = 0;
        player.Kills = 0;
        player.Deaths = 0;
        player.Headshots = 0;
        player.PendingMoney = 0;
        player.PendingXp = 0;
        player.SessionKills = 0;
        player.SessionDeaths = 0;
        player.SessionHeadshots = 0;
        player.SessionMoney = 0;
        player.SessionXp = 0;
        player.Velocity = Vector3.Zero;
        player.Grounded = false;

        if (Mode == GameMode.Tdm)
        {
            int blue = 0, red = 0;
            foreach (Player p in Players.Values)
            {
                if (p.Team == 1) blue++;
                else if (p.Team == 2) red++;
            }
            player.Team = blue <= red ? 1 : 2;
            player.Zombie = false;
        }
        else
        {
            player.Team = 1;
            player.Zombie = false;
        }

        Players[player.Id] = player;
        Respawn(player, now);

        if (now >= _rotationUntil)
        {
            if (Mode == GameMode.Tdm && State == RoundState.Waiting)
                BeginRound(now);
            else if (Mode == GameMode.Zombie && State == RoundState.Waiting && Players.Count >= 2)
                BeginRound(now);
        }

        LastActivity = now;
        SendPlayers();
    }

    public MatchSummary? RemovePlayer(int playerId, float now)
    {
        if (!Players.Remove(playerId, out Player? player)) return null;
        MatchSummary summary = Settle(player);
        LastActivity = now;
        if (Mode == GameMode.Zombie && State == RoundState.PlayRound && Players.Count > 0)
        {
            if (HumansAlive() == 0) EndRound(2, now, "Zombies win");
        }
        if (Players.Count == 0)
        {
            State = RoundState.Waiting;
            ScoreBlue = 0;
            ScoreRed = 0;
            _matchOver = false;
            _rotationUntil = 0f;
        }
        if (Players.Count > 0) SendPlayers();
        return summary.HasResult ? summary : null;
    }

    private MatchSummary Settle(Player p)
    {
        if (p.Kills > 0 || p.Deaths > 0 || p.Headshots > 0 || p.PendingMoney > 0 || p.PendingXp > 0)
        {
            if (!p.IsBot && !string.IsNullOrEmpty(p.AccountId))
                _db.AddMatch(p.AccountId, p.Kills, p.Deaths, p.Headshots, p.PendingMoney, p.PendingXp);
            p.SessionKills += p.Kills;
            p.SessionDeaths += p.Deaths;
            p.SessionHeadshots += p.Headshots;
            p.SessionMoney += p.PendingMoney;
            p.SessionXp += p.PendingXp;
            p.Kills = 0;
            p.Deaths = 0;
            p.Headshots = 0;
            p.PendingMoney = 0;
            p.PendingXp = 0;
        }
        return new MatchSummary(p.SessionKills, p.SessionDeaths, p.SessionHeadshots, p.SessionMoney, p.SessionXp);
    }

    private void SettleMatch()
    {
        foreach (Player p in Players.Values) Settle(p);
    }

    public void Tick(float now, float dt)
    {
        TickCount++;

        switch (State)
        {
            case RoundState.Waiting:
                if (now >= _rotationUntil)
                {
                    if (Mode == GameMode.Tdm && Players.Count >= 1) BeginRound(now);
                    else if (Mode == GameMode.Zombie && Players.Count >= 2) BeginRound(now);
                }
                break;
            case RoundState.StartRound:
                if (now >= StateUntil) StartPlay(now);
                break;
            case RoundState.PlayRound:
                RoundTimer -= dt;
                if (RoundTimer <= 0f)
                {
                    if (Mode == GameMode.Tdm)
                        EndRound(ScoreBlue == ScoreRed ? 0 : (ScoreBlue > ScoreRed ? 1 : 2), now, "Time", true);
                    else
                        EndRound(1, now, "Survivors win");
                }
                break;
            case RoundState.EndRound:
                if (now >= StateUntil)
                {
                    if (_matchOver)
                    {
                        SettleMatch();
                        RotateMap(now);
                    }
                    else
                    {
                        BeginRound(now);
                    }
                }
                break;
        }

        if (State == RoundState.PlayRound || State == RoundState.StartRound)
        {
            foreach (Player p in Players.Values)
            {
                if (!p.Alive)
                {
                    if (now >= p.RespawnAt) Respawn(p, now);
                    continue;
                }

                // No AFK kill: standing still or losing input must never
                // count as a death. Bots and players stay alive until an
                // actual enemy, the void or the round timer kills them.

                // A frozen or minimised client sends no CPos: instead of
                // letting the body hang where the last packet left it, the
                // server takes it over. Gravity, falling, death and respawn
                // keep running on server time, so freezing the app is never
                // a way to become untouchable.
                if (p.PosDriven && now - p.LastPosTime > InputLostAfter)
                {
                    p.PosDriven = false;
                    p.MoveX = 0f;
                    p.MoveZ = 0f;
                    p.Buttons = 0;
                }

                if (!p.PosDriven) ApplyMovement(p, now, dt);

                int slot = SlotOf(p);
                if ((p.Buttons & Protocol.BtnFire) != 0) TryFire(p, now);
                if ((p.Buttons & Protocol.BtnReload) != 0) StartReload(p, now);

                // Only the slot the player is holding can finish a reload:
                // a holstered reload is dropped in SelectWeapon and death
                // clears every timer, so a dead or switched player can never
                // get a free magazine from a stale ReloadEnd.
                if (p.ReloadEnd[slot] > 0f && now >= p.ReloadEnd[slot]) FinishReload(p, slot);
            }
        }

        if (now >= _nextPlayersAt)
        {
            _nextPlayersAt = now + 1f;
            SendPlayers();
        }

        SendSnapshot(now);
    }

    private void BeginRound(float now)
    {
        LastMessage = "";
        if (Mode == GameMode.Tdm)
        {
            State = RoundState.PlayRound;
            RoundTimer = TdmRoundTime;
            foreach (Player p in Players.Values)
            {
                p.Zombie = false;
                p.Team = p.Team == 0 ? 1 : p.Team;
                Respawn(p, now);
            }
            BroadcastRound("Round started");
        }
        else
        {
            State = RoundState.StartRound;
            RoundTimer = ZombieRoundTime;
            StateUntil = now + InfestationDelay;
            foreach (Player p in Players.Values)
            {
                p.Zombie = false;
                p.Team = 1;
                Respawn(p, now);
            }
            BroadcastRound("Infestation will start in 20 seconds");
        }
        SendPlayers();
    }

    private void StartPlay(float now)
    {
        if (Mode == GameMode.Zombie)
        {
            int count = Players.Count >= 8 ? 2 : 1;
            List<Player> list = Players.Values.ToList();
            for (int i = 0; i < count && list.Count > 0; i++)
            {
                int index = _rng.Next(list.Count);
                Player p = list[index];
                list.RemoveAt(index);
                p.Zombie = true;
                p.Team = 2;
                p.MaxHealth = 1000;
                p.WeaponSlot = 0;
                Respawn(p, now);
            }
        }

        State = RoundState.PlayRound;
        RoundTimer = Mode == GameMode.Zombie ? ZombieRoundTime : TdmRoundTime;
        BroadcastRound(Mode == GameMode.Zombie ? "Infestation started" : "Round started");
        SendPlayers();
    }

    private void EndRound(int winner, float now, string message, bool matchOver = false)
    {
        if (State == RoundState.EndRound) return;
        State = RoundState.EndRound;

        // TDM scores are kill counts, so the round winner does not add a point.
        // Zombie scores are round wins, so the winning team gets one.
        if (Mode == GameMode.Zombie)
        {
            if (winner == 1) ScoreBlue++;
            else if (winner == 2) ScoreRed++;
        }

        bool over = matchOver ||
                    (Mode == GameMode.Zombie && (ScoreBlue >= ZombieMaxScore || ScoreRed >= ZombieMaxScore));
        _matchOver = over;
        StateUntil = now + (over ? MatchEndDelay : RoundEndDelay);

        if (over)
        {
            if (Mode == GameMode.Tdm)
                message = winner == 1 ? "Blue wins the match" : winner == 2 ? "Red wins the match" : "Match draw";
            else
                message = ScoreBlue >= ZombieMaxScore ? "Survivors win the match" : "Zombies win the match";
        }

        LastMessage = message;
        BroadcastRound(message);
        SendPlayers();
    }

    private void RotateMap(float now)
    {
        ScoreBlue = 0;
        ScoreRed = 0;
        _matchOver = false;

        MapData next = PickNextMap();
        if (!ReferenceEquals(next, Map))
        {
            Map = next;
            Console.WriteLine($"[room {Id}] map changed to {Map.Category}/{Map.Name}");
        }

        foreach (Player p in Players.Values) Respawn(p, now);

        State = RoundState.Waiting;
        _rotationUntil = now + MapChangeDelay;
        LastMessage = "Next map: " + Map.Name;
        BroadcastRound(LastMessage);
        BroadcastMapChange();
        SendPlayers();
    }

    private MapData PickNextMap()
    {
        if (_rotation.Count <= 1) return Map;
        int candidates = 0;
        foreach (MapData map in _rotation)
            if (!ReferenceEquals(map, Map)) candidates++;
        if (candidates == 0) return Map;

        int pick = _rng.Next(candidates);
        foreach (MapData map in _rotation)
        {
            if (ReferenceEquals(map, Map)) continue;
            if (pick-- == 0) return map;
        }
        return Map;
    }

    private void BroadcastMapChange()
    {
        foreach (Player p in Players.Values)
        {
            NetDataWriter w = new();
            w.Put(Protocol.SMapChange);
            w.Put(Map.Name);
            w.Put(Map.Category);
            w.Put(p.Position.X);
            w.Put(p.Position.Y);
            w.Put(p.Position.Z);
            w.Put(p.Yaw);
            p.Peer.Send(w, DeliveryMethod.ReliableOrdered);
        }
    }

    /// <summary>
    /// One full magazine in the gun plus three spare magazines per firearm,
    /// given once per spawn. The numbers come from the weapon table above:
    /// rifle 30 + 3x30 = 30/90, pistol 12 + 3x12 = 12/36, knife has no ammo.
    /// The magazine size must be exactly Weapons[slot].Magazine, otherwise
    /// CanReload/FinishReload and the magazine limits disagree: with 90 in a
    /// 30-round rifle the reload was refused until 61 rounds were fired and
    /// then only topped the rifle up to 30.
    /// </summary>
    private static void GiveLoadout(Player p, float now)
    {
        for (int slot = 0; slot < Weapons.Length; slot++)
        {
            int magazine = Weapons[slot].Magazine;
            p.Mag[slot] = magazine > 0 ? magazine : -1;
            p.Reserve[slot] = magazine > 0 ? magazine * 3 : 0;
            p.ReloadEnd[slot] = 0f;
            p.NextFire[slot] = now;
        }
        p.NextSwitch = now;
    }

    private static void CancelReload(Player p)
    {
        for (int slot = 0; slot < p.ReloadEnd.Length; slot++) p.ReloadEnd[slot] = 0f;
    }

    public void Respawn(Player p, float now)
    {
        p.Alive = true;
        p.Velocity = Vector3.Zero;
        GiveLoadout(p, now);
        p.SpawnProtect = now + 2f;
        // A fresh spawn gives the client a full grace window to send input.
        // Without this, a player whose timer already expired is killed on the
        // next tick and loops respawn -> dead -> respawn.
        p.LastInputTime = now;
        p.Buttons = 0;
        p.Crouch = false;
        p.Grounded = false;
        p.MoveX = 0f;
        p.MoveZ = 0f;
        p.PosDriven = false;

        if (Mode == GameMode.Zombie && p.Zombie)
        {
            p.Team = 2;
            p.MaxHealth = 1000;
            p.Health = 1000;
            p.WeaponSlot = 0;
            p.WeaponIds[0] = 17;
            p.WeaponSkinIds[0] = 0;
            p.WeaponId = 17;
            p.WeaponSkinId = 0;
        }
        else
        {
            p.MaxHealth = 100;
            p.Health = 100;
            p.WeaponSlot = 2;
            if (p.WeaponIds[2] <= 0) p.WeaponIds[2] = 12;
            p.WeaponId = p.WeaponIds[2];
            p.WeaponSkinId = p.WeaponSkinIds[2];
        }

        SpawnPoint spawn = Map.GetSpawn(p.Team, _rng);
        Vector3 pos;
        float spawnYaw;
        if (!TryFindSpawn(p.Team, p.Cache, out pos, out spawnYaw, p))
        {
            pos = spawn.Position;
            spawnYaw = spawn.Euler.Y;
            Vector3 fallbackVelocity = Vector3.Zero;
            Collision.Resolve(Map, ref pos, ref fallbackVelocity, p.Cache);
            if (Map.TryGroundHeight(pos, 0.4f, 8f, out float fallbackGround) && pos.Y - fallbackGround < 8f)
                pos.Y = fallbackGround + 0.02f;
            if (Verbose)
                Console.WriteLine($"[spawn] fallback {p.Name}#{p.Id} at ({pos.X:F1},{pos.Y:F1},{pos.Z:F1})");
        }
        p.Position = pos;
        p.Yaw = spawnYaw;
        p.Pitch = 0f;
        p.LastPosTime = now;
        p.LastStuckPos = pos;
        p.LastStuckCheck = now;
        p.StuckChecks = 0;

        NetDataWriter w = new();
        w.Put(Protocol.SEvent);
        w.Put(Protocol.ERespawn);
        w.Put((ushort)p.Id);
        w.Put((byte)p.Team);
        w.Put((byte)(p.Zombie ? 1 : 0));
        w.Put((ushort)Math.Clamp(p.Health, 0, 65535));
        w.Put((ushort)Math.Clamp(p.MaxHealth, 0, 65535));
        w.Put((byte)Math.Clamp(p.WeaponSlot, 0, 2));
        w.Put(p.Position.X);
        w.Put(p.Position.Y);
        w.Put(p.Position.Z);
        w.Put(p.Yaw);
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);
        BroadcastWeapon(p);
    }

    private bool TryFindSpawn(int team, List<int> cache, out Vector3 position, out float yaw, Player? self = null)
    {
        position = Vector3.Zero;
        yaw = 0f;
        int[] order = Map.SpawnOrder(team);
        if (order.Length == 0) return false;

        // The server owns spawn choice. Pass 0 uses only the player's own team
        // spawns (or shared ones) and prefers a spot that is not right next to
        // a living enemy; pass 1 falls back to any authored spawn on the map.
        // A player is therefore never left dead or spawned inside geometry.
        Vector3 bestPos = Vector3.Zero;
        float bestYaw = 0f;
        float bestEnemyDist = -1f;
        bool hasBest = false;

        for (int pass = 0; pass < 2; pass++)
        {
            hasBest = false;
            bestEnemyDist = -1f;
            for (int attempt = 0; attempt < 160; attempt++)
            {
                int index = order[attempt % order.Length];
                SpawnPoint spawn = Map.GetSpawnByIndex(index, _rng);
                if (pass == 0 && spawn.Team != 0 && spawn.Team != team) continue;
                Vector3 raw = spawn.Position;

                Vector3 probe = raw;
                Vector3 zero = Vector3.Zero;
                Collision.Resolve(Map, ref probe, ref zero, cache);
                if ((probe - raw).LengthSquared() > 1.0f) continue;

                // The authored spawn height is usually 1-1.5 m above the floor
                // (capsule centre). Never search far below it: that is how bots
                // ended up on top of roofs and inside ceilings.
                if (!Map.TryGroundHeight(probe, 0.45f, 3.0f, out float ground)) continue;
                float drop = probe.Y - ground;
                if (drop < -0.12f || drop > 2.5f) continue;

                probe.Y = ground + 0.02f;
                if (!Collision.TryFit(Map, ref probe, cache, 0.30f)) continue;
                if (!Collision.CheckGround(Map, probe)) continue;

                Vector3 head = probe + new Vector3(0f, 0.12f, 0f);
                if (Map.Bvh.Raycast(head, Vector3.UnitY, 2.1f, out _, out _)) continue;

                float enemyDist = self != null ? NearestEnemyDistance(self, probe) : float.MaxValue;
                if (enemyDist >= SpawnMinEnemyDistance)
                {
                    position = probe;
                    yaw = spawn.Euler.Y;
                    return true;
                }
                if (enemyDist > bestEnemyDist)
                {
                    bestEnemyDist = enemyDist;
                    bestPos = probe;
                    bestYaw = spawn.Euler.Y;
                    hasBest = true;
                }
            }

            if (hasBest)
            {
                position = bestPos;
                yaw = bestYaw;
                return true;
            }
        }

        // Last resort: a valid authored spawn with the floor resolved below it.
        foreach (int index in order)
        {
            SpawnPoint spawn = Map.GetSpawnByIndex(index, _rng);
            Vector3 probe = spawn.Position;
            if (!Map.TryGroundHeight(probe, 0.5f, 4f, out float ground)) continue;
            if (probe.Y - ground < -0.2f || probe.Y - ground > 3.5f) continue;
            probe.Y = ground + 0.02f;
            Vector3 zero = Vector3.Zero;
            Collision.Resolve(Map, ref probe, ref zero, cache);
            if (!Collision.TryFit(Map, ref probe, cache, 0.6f)) continue;
            if (!Collision.CheckGround(Map, probe)) continue;
            position = probe;
            yaw = spawn.Euler.Y;
            return true;
        }
        return false;
    }

    private void ApplyMovement(Player p, float now, float dt)
    {
        Vector3 wish = new(p.MoveX, 0f, p.MoveZ);
        float len = wish.Length();
        if (len > 1f) wish /= len;
        if (p.MoveZ < 0f) wish *= 0.65f;

        float speed = p.Zombie ? 5.9f : 5.3f;
        if (p.Crouch) speed *= 0.55f;

        float yaw = p.Yaw * MathF.PI / 180f;
        Vector3 forward = new(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
        Vector3 right = new(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));

        bool climbing = IsClimbVolume(p.Position);
        if (climbing)
        {
            // ClimbSystem is a free-fly volume: gravity is off and movement
            // follows the camera, including its pitch. Fly slower than a run.
            float pitchRad = p.Pitch * MathF.PI / 180f;
            float cp = MathF.Cos(pitchRad);
            Vector3 fly = new(MathF.Sin(yaw) * cp, -MathF.Sin(pitchRad), MathF.Cos(yaw) * cp);
            Vector3 target = (fly * wish.Z + right * wish.X) * (speed * 0.42f);
            float kf = 1f - MathF.Exp(-5f * dt);
            p.Velocity = Vector3.Lerp(p.Velocity, target, kf);
            p.Grounded = false;
            Collision.Move(Map, ref p.Position, ref p.Velocity, dt, p.Cache, out _);
        }
        else
        {
            Vector3 target = (forward * wish.Z + right * wish.X) * speed;

            // Match the client controller: about 0.13s response on ground, 0.35s in air.
            float accel = p.Grounded ? 7.8f : 2.9f;
            float k = 1f - MathF.Exp(-accel * dt);
            p.Velocity.X += (target.X - p.Velocity.X) * k;
            p.Velocity.Z += (target.Z - p.Velocity.Z) * k;

            if ((p.Buttons & Protocol.BtnJump) != 0 && p.Grounded)
            {
                // Match the client's jump: ~1.45 m peak, ~0.76 s air time.
                p.Velocity.Y = 7.6f;
                p.Grounded = false;
            }

            p.Velocity.Y -= 20f * dt;
            if (p.Velocity.Y < -50f) p.Velocity.Y = -50f;

            Collision.Move(Map, ref p.Position, ref p.Velocity, dt, p.Cache, out bool grounded);
            p.Grounded = grounded;
        }

        // Client controllers have a step offset; the server simulation needs one too,
        // otherwise bots cannot use stairs and get stuck on every small ledge.
        if (p.Grounded)
        {
            float stepSpeed = MathF.Sqrt(p.Velocity.X * p.Velocity.X + p.Velocity.Z * p.Velocity.Z);
            if (stepSpeed > 1.0f)
            {
                Vector3 dir = new(p.Velocity.X / stepSpeed, 0f, p.Velocity.Z / stepSpeed);
                Vector3 stepPos = p.Position + dir * 0.28f + new Vector3(0f, Collision.MaxStep + 0.09f, 0f);
                if (Collision.TryFit(Map, ref stepPos, p.Cache, 0.08f) &&
                    Map.TryGroundHeight(stepPos, 0.10f, 0.55f, out float stepGround) &&
                    stepGround > p.Position.Y + 0.06f &&
                    stepGround <= p.Position.Y + 0.46f)
                {
                    stepPos.Y = stepGround + 0.02f;
                    p.Position = stepPos;
                    p.Grounded = true;
                }
            }
        }

        // Server-driven players (bots) need the same depenetration that client
        // position validation applies to real players, otherwise a bad spawn or
        // a collision glitch leaves them stuck inside geometry forever.
        Vector3 fixedPos = p.Position;
        Vector3 fixedVelocity = Vector3.Zero;
        Collision.Resolve(Map, ref fixedPos, ref fixedVelocity, p.Cache);
        if ((fixedPos - p.Position).LengthSquared() > 1e-6f)
        {
            p.Position = fixedPos;
            if (Verbose && now - p.LastPosLog > 0.5f)
            {
                p.LastPosLog = now;
                Console.WriteLine($"[pos] depenetrate {p.Name}#{p.Id} -> ({fixedPos.X:F2},{fixedPos.Y:F2},{fixedPos.Z:F2})");
            }
        }
        p.Grounded = p.Grounded || Collision.CheckGround(Map, p.Position);

        if (!float.IsFinite(p.Position.X) || !float.IsFinite(p.Position.Y) || !float.IsFinite(p.Position.Z) ||
            !float.IsFinite(p.Velocity.X) || !float.IsFinite(p.Velocity.Y) || !float.IsFinite(p.Velocity.Z))
        {
            Vector3 safe;
            float safeYaw;
            if (TryFindSpawn(p.Team, p.Cache, out safe, out safeYaw, p)) p.Position = safe;
            else p.Position = new Vector3(0f, Map.Max.Y, 0f);
            p.Velocity = Vector3.Zero;
            p.Grounded = false;
            if (Verbose) Console.WriteLine($"[pos] nan reset {p.Name}#{p.Id}");
        }

        float horizontal = MathF.Sqrt(p.Velocity.X * p.Velocity.X + p.Velocity.Z * p.Velocity.Z);
        float maxSpeed = (p.Zombie ? 5.9f : 5.3f) * 1.35f;
        if (horizontal > maxSpeed)
        {
            float scale = maxSpeed / horizontal;
            p.Velocity.X *= scale;
            p.Velocity.Z *= scale;
        }

        if (p.Position.Y < Map.Min.Y - 60f || p.Position.Y > Map.Max.Y + 200f)
        {
            p.Health = 0;
            Kill(p, null, false, 0, 0, 0, 0, p.Position, now);
            return;
        }

        if (now >= p.LastStuckCheck + 1f)
        {
            bool wantsMove = p.MoveX * p.MoveX + p.MoveZ * p.MoveZ > 0.04f;
            float moved = (p.Position - p.LastStuckPos).Length();
            if (wantsMove && moved < 0.3f) p.StuckChecks++;
            else p.StuckChecks = 0;
            p.LastStuckPos = p.Position;
            p.LastStuckCheck = now;
            if (p.StuckChecks >= 3)
            {
                p.StuckChecks = 0;
                // Pressing against a wall, railing or prop is normal
                // movement, not a death sentence. Only a capsule that is
                // actually embedded in geometry needs help: push it to the
                // nearest free spot without killing the player.
                Vector3 probe = p.Position;
                Vector3 probeVelocity = Vector3.Zero;
                Collision.Resolve(Map, ref probe, ref probeVelocity, p.Cache);
                if ((probe - p.Position).LengthSquared() > 0.0025f)
                {
                    p.Position = probe;
                    p.Velocity = probeVelocity;
                    p.Grounded = false;
                    if (Verbose)
                        Console.WriteLine($"[pos] unstuck move {p.Name}#{p.Id} -> ({probe.X:F2},{probe.Y:F2},{probe.Z:F2})");
                }
            }
        }

        if (now >= p.NextTeleportAt) TryTriggerTeleport(p, now);
    }

    private bool IsClimbVolume(Vector3 position)
    {
        foreach (ClimbVolume volume in Map.Climbs)
        {
            if (volume.Box.Contains(position, 0.15f)) return true;
        }
        return false;
    }

    /// <summary>Server-driven players (bots) walk into triggers, not teleport packets.</summary>
    private void TryTriggerTeleport(Player p, float now)
    {
        foreach (TeleportTrigger trigger in Map.Teleports)
        {
            // A destination inside its own volume would bounce forever.
            if (trigger.Box.Contains(trigger.To, 0.8f)) continue;
            if (!trigger.Box.Contains(p.Position, 0.35f)) continue;
            ApplyTeleport(p, trigger, now);
            return;
        }
    }

    /// <summary>Accepts a client teleport only from the matching trigger volume.</summary>
    private bool TryAcceptTeleport(Player p, Vector3 target, float now)
    {
        foreach (TeleportTrigger trigger in Map.Teleports)
        {
            if (trigger.Box.Contains(trigger.To, 0.8f)) continue;
            if (!trigger.Box.Contains(p.Position, 0.6f)) continue;
            float dx = target.X - trigger.To.X;
            float dz = target.Z - trigger.To.Z;
            if (dx * dx + dz * dz > 9f) continue;
            if (MathF.Abs(target.Y - trigger.To.Y) > 3f) continue;
            ApplyTeleport(p, trigger, now);
            return true;
        }
        return false;
    }

    private void ApplyTeleport(Player p, TeleportTrigger trigger, float now)
    {
        p.Position = trigger.To;
        p.Velocity = Vector3.Zero;
        p.Grounded = false;
        if (MathF.Abs(trigger.Yaw) > 0.01f) p.Yaw = trigger.Yaw;
        p.LastPosTime = now;
        p.NextTeleportAt = now + 1.5f;
        p.PosDriven = false;
        SendCorrection(p);
        if (Verbose)
            Console.WriteLine($"[pos] teleport {p.Name}#{p.Id} trigger=\"{trigger.Name}\" to=({trigger.To.X:F2},{trigger.To.Y:F2},{trigger.To.Z:F2})");
    }

    private void TryFire(Player p, float now)
    {
        // Strict order: nothing below may spend ammo or broadcast a shot
        // before every gate has passed. No ammo, no EShot.
        if (!p.Alive) return;

        int slot = SlotOf(p);
        WeaponDef weapon = Weapons[slot];

        // (b) mid-reload: the trigger does nothing at all.
        if (p.ReloadEnd[slot] > 0f) return;

        // (c/d) empty magazine: start a reload instead of firing, and never
        // send a shot event for it.
        if (weapon.Magazine > 0 && p.Mag[slot] <= 0)
        {
            StartReload(p, now);
            return;
        }

        // (e) the previous shot's cooldown has not expired.
        if (now < p.NextFire[slot]) return;

        // (f) spend the round, only for weapons that use ammo left after (c).
        if (weapon.Magazine > 0) p.Mag[slot]--;

        // (g) from here on the shot is committed.
        p.NextFire[slot] = now + weapon.Interval;

        Vector3 eye = p.Position + new Vector3(0f, Collision.EyeHeight, 0f);
        Vector3 dir = Collision.DirectionFromAngles(p.Yaw, p.Pitch);
        if (weapon.Spread > 0f)
        {
            dir.X += ((float)_rng.NextDouble() - 0.5f) * weapon.Spread;
            dir.Y += ((float)_rng.NextDouble() - 0.5f) * weapon.Spread;
            dir.Z += ((float)_rng.NextDouble() - 0.5f) * weapon.Spread;
            dir = Vector3.Normalize(dir);
        }

        float maxDist = weapon.Range;
        bool worldHit = Map.Bvh.Raycast(eye, dir, maxDist, out float worldDist, out _);
        if (worldHit) maxDist = worldDist;

        List<(int Id, Vector3 Feet, float Radius, float Height)> candidates = new();
        foreach (Player other in Players.Values)
        {
            if (other.Id == p.Id || !other.Alive) continue;
            if (IsFriendly(p, other)) continue;
            candidates.Add((other.Id, other.Position, Collision.Radius, Collision.Height));
        }

        bool playerHit = Collision.RayPlayers(eye, dir, maxDist, candidates, out int hitId, out float hitDist, out Vector3 hitPoint);
        Vector3 end = playerHit ? hitPoint : eye + dir * maxDist;
        bool headshot = false;

        if (playerHit && Players.TryGetValue(hitId, out Player? target))
        {
            headshot = hitPoint.Y > target.Position.Y + Collision.Height - 0.35f;
            int damage = Math.Max(1, (int)(weapon.Damage * (headshot ? 2.5f : 1f)));
            Damage(target, p, damage, headshot, hitPoint, now);
        }

        NetDataWriter w = new();
        w.Put(Protocol.SEvent);
        w.Put(Protocol.EShot);
        w.Put((ushort)p.Id);
        w.Put((byte)slot);
        w.Put(eye.X); w.Put(eye.Y); w.Put(eye.Z);
        w.Put(dir.X); w.Put(dir.Y); w.Put(dir.Z);
        w.Put(end.X); w.Put(end.Y); w.Put(end.Z);
        w.Put((ushort)(playerHit ? hitId : 0));
        w.Put((byte)(playerHit ? 1 : 0));
        w.Put((byte)(headshot ? 1 : 0));
        w.Put((ushort)Math.Clamp(p.WeaponId, 0, 65535));
        w.Put((ushort)Math.Clamp(p.WeaponSkinId, 0, 65535));
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);
    }

    private bool IsFriendly(Player a, Player b)
    {
        if (Mode == GameMode.Tdm) return a.Team == b.Team;
        return a.Zombie == b.Zombie;
    }

    /// <summary>Squared-free distance to the closest living enemy, for spawn choice.</summary>
    private float NearestEnemyDistance(Player self, Vector3 point)
    {
        float best = float.MaxValue;
        foreach (Player other in Players.Values)
        {
            if (other.Id == self.Id || !other.Alive) continue;
            if (IsFriendly(self, other)) continue;
            float dist = (other.Position - point).Length();
            if (dist < best) best = dist;
        }
        return best;
    }

    private void Damage(Player target, Player? attacker, int amount, bool headshot, Vector3 point, float now)
    {
        if (!target.Alive) return;
        if (target.SpawnProtect > now) return;

        target.Health -= amount;

        NetDataWriter w = new();
        w.Put(Protocol.SEvent);
        w.Put(Protocol.EDamage);
        w.Put((ushort)target.Id);
        w.Put((ushort)(attacker != null ? attacker.Id : 0));
        w.Put((ushort)Math.Max(0, amount));
        w.Put((ushort)Math.Max(0, target.Health));
        w.Put(point.X); w.Put(point.Y); w.Put(point.Z);
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);

        if (target.Health <= 0)
            Kill(target, attacker, headshot, attacker != null ? attacker.WeaponSlot : 0,
                attacker != null ? attacker.WeaponId : 0, attacker != null ? attacker.WeaponSkinId : 0, amount, point, now);
    }

    private void Kill(Player victim, Player? killer, bool headshot, int weaponSlot, int weaponId, int weaponSkinId, int damage, Vector3 point, float now)
    {
        if (!victim.Alive) return;
        victim.Alive = false;
        victim.Health = 0;
        victim.Deaths++;
        victim.RespawnAt = now + RespawnDelay;
        victim.Buttons = 0;
        CancelReload(victim);

        if (killer != null && killer.Id != victim.Id)
        {
            killer.Kills++;
            if (headshot) killer.Headshots++;
            (long money, long xp) = KillReward(killer.Zombie, headshot);
            killer.PendingMoney += money;
            killer.PendingXp += xp;
            if (Mode == GameMode.Tdm)
            {
                if (killer.Team == 1) ScoreBlue++;
                else if (killer.Team == 2) ScoreRed++;
            }
        }

        NetDataWriter w = new();
        w.Put(Protocol.SEvent);
        w.Put(Protocol.EDeath);
        w.Put((ushort)victim.Id);
        w.Put(victim.Name ?? "");
        w.Put((byte)victim.Team);
        w.Put((ushort)(killer != null ? killer.Id : 0));
        w.Put(killer != null ? (killer.Name ?? "") : "");
        w.Put((byte)(killer != null ? killer.Team : 0));
        w.Put((byte)weaponSlot);
        w.Put((byte)(headshot ? 1 : 0));
        w.Put((ushort)Math.Clamp(weaponId, 0, 65535));
        w.Put((ushort)Math.Clamp(weaponSkinId, 0, 65535));
        w.Put((ushort)Math.Clamp(damage, 0, 65535));
        w.Put(point.X); w.Put(point.Y); w.Put(point.Z);
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);

        if (Mode == GameMode.Zombie && victim.Team == 1)
        {
            victim.Zombie = true;
            victim.Team = 2;
            if (HumansAlive() == 0) EndRound(2, now, "Zombies win");
        }
        else if (Mode == GameMode.Tdm)
        {
            if (ScoreBlue >= TdmMaxScore) EndRound(1, now, "Blue win", true);
            else if (ScoreRed >= TdmMaxScore) EndRound(2, now, "Red win", true);
        }
        SendPlayers();
    }

    private (long money, long xp) KillReward(bool killerZombie, bool headshot)
    {
        if (Mode == GameMode.Tdm)
            return headshot ? (7, 10) : (3, 5);

        // Zombie survival, same values the client used locally:
        // human -> zombie 5 XP / 4 money, headshot 10 / 5;
        // zombie -> human 10 XP / 8 money, headshot 15 / 10.
        if (killerZombie)
            return headshot ? (10, 15) : (8, 10);
        return headshot ? (5, 10) : (4, 5);
    }

    private int HumansAlive()
    {
        int count = 0;
        foreach (Player p in Players.Values)
            if (p.Team == 1 && p.Alive) count++;
        return count;
    }

    /// <summary>Slot and archetype the server actually uses for this player.</summary>
    private static int SlotOf(Player p)
    {
        if (p.Zombie) return 0;
        return Math.Clamp(p.WeaponSlot, 0, Weapons.Length - 1);
    }

    private static float ReloadTime(int slot) => slot == 1 ? 1.6f : 2.2f;

    private static bool CanReload(Player p, int slot)
    {
        WeaponDef weapon = Weapons[Math.Clamp(slot, 0, Weapons.Length - 1)];
        if (weapon.Magazine <= 0) return false;
        if (p.Mag[slot] >= weapon.Magazine) return false;
        return p.Reserve[slot] > 0;
    }

    /// <summary>
    /// Starts a reload for the held slot. Idempotent: pressing the reload
    /// button (or firing with an empty magazine) while a reload is already
    /// running does not restart or shorten the timer.
    /// </summary>
    private void StartReload(Player p, float now)
    {
        if (!p.Alive) return;
        int slot = SlotOf(p);
        if (p.ReloadEnd[slot] > 0f) return;
        if (!CanReload(p, slot)) return;
        p.ReloadEnd[slot] = now + ReloadTime(slot);
        p.Buttons = 0;
    }

    private void FinishReload(Player p, int slot)
    {
        p.ReloadEnd[slot] = 0f;
        WeaponDef weapon = Weapons[Math.Clamp(slot, 0, Weapons.Length - 1)];
        if (weapon.Magazine <= 0) return;
        int need = weapon.Magazine - p.Mag[slot];
        if (need <= 0) return;
        int take = Math.Min(need, p.Reserve[slot]);
        if (take <= 0) return;
        p.Mag[slot] += take;
        p.Reserve[slot] -= take;
    }

    public void SetInput(Player p, uint seq, float moveX, float moveZ, float yaw, float pitch, byte buttons, float now)
    {
        if (!p.Alive) return;
        if (seq != 0 && seq <= p.LastInputSeq) return;
        p.LastInputSeq = seq;
        p.LastInputTime = now;
        p.MoveX = Math.Clamp(moveX, -1f, 1f);
        p.MoveZ = Math.Clamp(moveZ, -1f, 1f);
        if (float.IsFinite(yaw)) p.Yaw = yaw % 360f;
        if (float.IsFinite(pitch)) p.Pitch = Math.Clamp(pitch, -89f, 89f);
        p.Buttons = buttons;
        p.Crouch = (buttons & Protocol.BtnCrouch) != 0;
    }

    public void SetPosition(Player p, float x, float y, float z, float yaw, float pitch, float now)
    {
        if (!p.Alive) return;
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return;

        Vector3 pos = new(x, y, z);
        if (pos.Y < Map.Min.Y - 60f || pos.Y > Map.Max.Y + 200f) return;

        // The client teleports locally when it crosses a TriggerTeleport. The
        // old code saw a 14 m jump, rejected it and corrected the player back,
        // which produced hundreds of rejects in a row. Accept it only when the
        // previous position is inside the matching trigger volume.
        if (now >= p.NextTeleportAt && TryAcceptTeleport(p, pos, now)) return;

        float dt = Math.Clamp(now - p.LastPosTime, 0.001f, 0.5f);

        float speed = p.Zombie ? 6.2f : 5.6f;
        float maxHorizontal = speed * 1.4f * dt + 0.4f;
        Vector3 delta = pos - p.Position;
        float horizontal = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
        float up = delta.Y;

        bool reject = false;
        if (horizontal > maxHorizontal) reject = true;
        else if (up > 9.5f * dt + 0.6f) reject = true;
        else if (-up > 58f * dt + 0.8f) reject = true;
        else if (!Collision.TryFit(Map, ref pos, p.Cache, 0.45f)) reject = true;

        if (reject)
        {
            p.Rejects++;
            if (now - p.LastCorrectAt > 0.2f)
            {
                p.LastCorrectAt = now;
                SendCorrection(p);
            }
            if (Verbose && now - p.LastPosLog > 0.2f)
            {
                p.LastPosLog = now;
                Console.WriteLine($"[pos] reject {p.Name}#{p.Id} server=({p.Position.X:F2},{p.Position.Y:F2},{p.Position.Z:F2}) client=({x:F2},{y:F2},{z:F2}) h={horizontal:F2} v={up:F2} dt={dt:F3} rejects={p.Rejects}");
            }
            return;
        }

        Vector3 old = p.Position;
        p.Position = pos;
        p.Velocity = delta / dt;
        p.Grounded = Collision.CheckGround(Map, pos);
        p.PosDriven = true;
        p.LastPosTime = now;
        if (float.IsFinite(yaw)) p.Yaw = yaw % 360f;
        if (float.IsFinite(pitch)) p.Pitch = Math.Clamp(pitch, -89f, 89f);

        float moved = (pos - old).Length();
        if (Verbose && now - p.LastPosLog > 0.2f && moved > 0.15f)
        {
            p.LastPosLog = now;
            Console.WriteLine($"[pos] move {p.Name}#{p.Id} server=({old.X:F2},{old.Y:F2},{old.Z:F2}) client=({x:F2},{y:F2},{z:F2}) d={moved:F2} h={horizontal:F2} v={up:F2} dt={dt:F3} rejects={p.Rejects}");
        }
    }

    private void SendCorrection(Player p)
    {
        NetDataWriter w = new();
        w.Put(Protocol.SCorrect);
        w.Put(p.Position.X);
        w.Put(p.Position.Y);
        w.Put(p.Position.Z);
        w.Put(p.Yaw);
        SendTo(p, w.CopyData(), DeliveryMethod.ReliableOrdered);
        if (Verbose)
            Console.WriteLine($"[pos] correct {p.Name}#{p.Id} to=({p.Position.X:F2},{p.Position.Y:F2},{p.Position.Z:F2})");
    }

    public void SelectWeapon(Player p, byte slot, int weaponId, int weaponSkinId, float now)
    {
        if (!p.Alive) return;

        // (1) slot validation: this is the only thing that decides damage,
        // ammo and the archetype.
        if (slot > 2) return;
        if (Mode == GameMode.Zombie && p.Zombie)
        {
            slot = 0;
            weaponId = 17;
            weaponSkinId = 0;
        }

        // (2) the visual id belongs to the client item database, so the
        // server only keeps it in range and substitutes a per-slot default
        // when the client sends nothing usable (knife 17, pistol 1, rifle 12).
        weaponId = Math.Clamp(weaponId, 0, 65535);
        weaponSkinId = Math.Clamp(weaponSkinId, 0, 65535);
        if (weaponId <= 0) weaponId = slot == 0 ? 17 : slot == 1 ? 1 : 12;

        if (p.WeaponSlot == slot)
        {
            // Same slot (bots re-send it every 30 s): refresh the model only,
            // never touch ammo or timers.
            p.WeaponId = weaponId;
            p.WeaponSkinId = weaponSkinId;
            p.WeaponIds[slot] = weaponId;
            p.WeaponSkinIds[slot] = weaponSkinId;
            BroadcastWeapon(p);
            return;
        }

        // (3) rate limit. 2 -> 1 -> 2 used to hand out a full magazine on
        // every tap; now a switch that comes too early is simply refused.
        if (now < p.NextSwitch) return;

        int oldSlot = Math.Clamp(p.WeaponSlot, 0, 2);
        // A holstered reload is cancelled, and nothing is refunded: the
        // magazine keeps what it had and the reserve stays untouched, so a
        // switch can never create ammo.
        p.ReloadEnd[oldSlot] = 0f;

        p.WeaponSlot = slot;
        p.WeaponId = weaponId;
        p.WeaponSkinId = weaponSkinId;
        p.WeaponIds[slot] = weaponId;
        p.WeaponSkinIds[slot] = weaponSkinId;
        p.NextSwitch = now + SwitchCooldown;
        BroadcastWeapon(p);
    }

    private void BroadcastWeapon(Player p)
    {
        NetDataWriter w = new();
        w.Put(Protocol.SEvent);
        w.Put(Protocol.EWeapon);
        w.Put((ushort)p.Id);
        w.Put((byte)Math.Clamp(p.WeaponSlot, 0, 2));
        w.Put((ushort)Math.Clamp(p.WeaponId, 0, 65535));
        w.Put((ushort)Math.Clamp(p.WeaponSkinId, 0, 65535));
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);
    }

    public void SetTeam(Player p, int team, float now)
    {
        if (Mode != GameMode.Tdm) return;
        if (team != 1 && team != 2) return;

        // Picking the team you already have used to force a respawn: that was
        // a free heal, full ammo and a teleport, spammable from the team menu.
        if (p.Team == team) return;
        if (now < p.NextTeamAt) return;

        int maxPerTeam = Math.Max(1, MaxPlayers / 2);
        int blue = TeamCount(1);
        int red = TeamCount(2);
        if (team == 1 && (blue >= maxPerTeam || blue > red)) return;
        if (team == 2 && (red >= maxPerTeam || red > blue)) return;

        // A team change never respawns, heals or moves a living player; a
        // dead one stays on the server timer and gets the new team's spawn
        // when the server raises him.
        p.Team = team;
        p.Zombie = false;
        p.NextTeamAt = now + TeamSwitchCooldown;
        SendPlayers();
    }

    private int TeamCount(int team)
    {
        int count = 0;
        foreach (Player p in Players.Values)
            if (p.Team == team) count++;
        return count;
    }

    public void SendChat(Player p, string text, float now)
    {
        if (now - p.LastChatAt < 0.7f) return;
        text = text.Trim();
        if (text.Length == 0) return;
        if (text.Length > 160) text = text[..160];
        p.LastChatAt = now;

        NetDataWriter w = new();
        w.Put(Protocol.SEvent);
        w.Put(Protocol.EChat);
        w.Put((ushort)p.Id);
        w.Put(p.Name ?? "");
        w.Put((byte)p.Team);
        w.Put(text);
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);
    }

    private void BroadcastRound(string message)
    {
        LastMessage = message;
        NetDataWriter w = new();
        w.Put(Protocol.SEvent);
        w.Put(Protocol.ERound);
        w.Put((byte)State);
        w.Put((ushort)ScoreBlue);
        w.Put((ushort)ScoreRed);
        w.Put(MathF.Max(0f, RoundTimer));
        w.Put(message);
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);
    }

    public void SendPlayers()
    {
        NetDataWriter w = new();
        w.Put(Protocol.SPlayers);
        w.Put((byte)Math.Min(Players.Count, 255));
        foreach (Player p in Players.Values)
        {
            byte flags = 0;
            if (p.Alive) flags |= 1;
            if (p.Zombie) flags |= 2;

            w.Put((ushort)p.Id);
            w.Put(p.Name ?? "");
            w.Put((byte)p.Team);
            w.Put(flags);
            w.Put((ushort)Math.Min(p.Kills, 65535));
            w.Put((ushort)Math.Min(p.Deaths, 65535));
        }
        Broadcast(w.CopyData(), DeliveryMethod.ReliableOrdered);
    }

    private void SendSnapshot(float now)
    {
        NetDataWriter w = new();
        w.Put(Protocol.SSnapshot);
        w.Put(TickCount);
        w.Put(now);
        w.Put((byte)State);
        w.Put((ushort)ScoreBlue);
        w.Put((ushort)ScoreRed);
        w.Put(MathF.Max(0f, RoundTimer));
        w.Put((byte)Players.Count);

        foreach (Player p in Players.Values)
        {
            byte flags = 0;
            if (p.Alive) flags |= 1;
            if (p.Zombie) flags |= 2;
            if (p.Grounded) flags |= 4;
            if (p.Crouch) flags |= 8;
            if (p.ReloadEnd[SlotOf(p)] > now) flags |= 16;

            w.Put((ushort)p.Id);
            w.Put(flags);
            w.Put((byte)p.Team);
            w.Put(p.Position.X);
            w.Put(p.Position.Y);
            w.Put(p.Position.Z);
            w.Put(p.Yaw);
            w.Put(p.Pitch);
            w.Put((ushort)Math.Clamp(p.Health, 0, 65535));
            w.Put((byte)Math.Clamp(p.WeaponSlot, 0, 2));
            w.Put((ushort)Math.Clamp(p.WeaponId, 0, 65535));
            w.Put((ushort)Math.Clamp(p.WeaponSkinId, 0, 65535));
            w.Put((ushort)Math.Min(p.Kills, 65535));
            w.Put((ushort)Math.Min(p.Deaths, 65535));
        }

        Broadcast(w.CopyData(), DeliveryMethod.Unreliable);
    }

    /// <summary>Server-side view of a weapon, for in-process bots and for
    /// the SWeaponState reply. ReloadEnd is the absolute server time.</summary>
    public readonly record struct WeaponState(int Slot, int Mag, int Reserve, int MagMax,
        bool Reloading, float ReloadEnd, int WeaponId);

    public WeaponState GetWeaponState(Player p)
    {
        int slot = SlotOf(p);
        int magMax = Math.Max(0, Weapons[slot].Magazine);
        return new WeaponState(slot, Math.Max(0, p.Mag[slot]), Math.Max(0, p.Reserve[slot]), magMax,
            p.ReloadEnd[slot] > 0f, p.ReloadEnd[slot], p.WeaponId);
    }

    /// <summary>
    /// CWeaponQuery gate: at most 10 answers per second per player, the
    /// rest are dropped silently so a broken client cannot turn a cheap
    /// query into a packet flood.
    /// </summary>
    public bool TryWeaponQuery(Player p, float now, out WeaponState state)
    {
        if (now - p.WeaponQueryWindow >= 1f)
        {
            p.WeaponQueryWindow = now;
            p.WeaponQueryCount = 0;
        }
        if (p.WeaponQueryCount >= 10)
        {
            state = default;
            return false;
        }
        p.WeaponQueryCount++;
        state = GetWeaponState(p);
        return true;
    }

    public bool TryGetWeaponState(int playerId, out WeaponState state)
    {
        if (!Players.TryGetValue(playerId, out Player? p))
        {
            state = default;
            return false;
        }
        state = GetWeaponState(p);
        return true;
    }

    private void Broadcast(byte[] data, DeliveryMethod delivery)
    {
        foreach (Player p in Players.Values)
            p.Peer.Send(data, delivery);
    }

    public void SendTo(Player p, byte[] data, DeliveryMethod delivery)
    {
        p.Peer.Send(data, delivery);
    }
}
