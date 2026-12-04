using System.Diagnostics;
using System.Runtime.InteropServices;
using VlalStrike.Server;

if (args.Length > 0 && args[0] == "--bot")
    return Bot.Run(args);

Config config = Config.Parse(args);
Room.Verbose = config.Verbose;
Console.WriteLine("VlalStrike.Server protocol=" + Protocol.Version);
Console.WriteLine("maps dir: " + Path.GetFullPath(config.MapsDir));
Console.WriteLine("database: " + Path.GetFullPath(config.DbPath));

Dictionary<string, MapData> maps = MapStore.LoadAll(config.MapsDir);
int uniqueMaps = maps.Values.Distinct().Count();
Console.WriteLine("maps loaded: " + uniqueMaps);
if (uniqueMaps == 0)
{
    Console.WriteLine("no maps found, exit");
    return 1;
}

MapRules rules = MapRules.Load(Path.Combine(config.MapsDir, "modes.json"));

Db db = new(config.DbPath);
NetServer server = new(config, maps, db, rules);
if (!server.Start())
{
    Console.WriteLine("failed to start udp listener on port " + config.Port);
    return 1;
}

Bot.Host? bots = null;
if (config.BotsEnabled)
{
    bots = new Bot.Host(maps, rules, "127.0.0.1", config.Port,
        config.BotsMin, config.BotsMax, config.BotRooms);
    bots.Start();
}

using ManualResetEventSlim stop = new(false);
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Set();
};
using PosixSignalRegistration sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
{
    ctx.Cancel = true;
    stop.Set();
});
using PosixSignalRegistration sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx =>
{
    ctx.Cancel = true;
    stop.Set();
});

double step = 1.0 / config.TickRate;
double last = 0;
double accumulator = 0;
double nextStats = 15;

while (!stop.IsSet)
{
    server.Poll();

    double now = server.Now;
    accumulator += now - last;
    last = now;
    if (accumulator > 0.5) accumulator = 0.5;

    while (accumulator >= step)
    {
        server.Tick((float)now, (float)step);
        accumulator -= step;
    }

    if (now >= nextStats)
    {
        nextStats = now + 30;
        Console.WriteLine($"stats rooms={server.Rooms.Count} players={server.Rooms.PlayerCount} uptime={(int)now}s" +
                          (bots != null ? " bots=" + bots.Status : ""));
        Console.WriteLine("rooms " + server.Rooms.Describe());
    }

    Thread.Sleep(1);
}

bots?.Stop();
server.Stop();
Console.WriteLine("server stopped");
return 0;
