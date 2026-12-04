namespace VlalStrike.Server;

public sealed class Config
{
    public int Port = 14883;
    public string MapsDir = "maps";
    public string DbPath = "data/vlalstrike.db";
    public string Name = "VlalStrike";
    public int MaxRooms = 512;
    public int TickRate = 30;
    public bool Verbose;

    public static Config Parse(string[] args)
    {
        Config config = new();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string? value = null;
            int eq = arg.IndexOf('=');
            if (eq > 0)
            {
                value = arg[(eq + 1)..];
                arg = arg[..eq];
            }

            string Next()
            {
                if (value != null) return value;
                if (i + 1 < args.Length) return args[++i];
                return "";
            }

            switch (arg)
            {
                case "--port": config.Port = int.TryParse(Next(), out int port) ? port : config.Port; break;
                case "--maps": config.MapsDir = Next(); break;
                case "--db": config.DbPath = Next(); break;
                case "--name": config.Name = Next(); break;
                case "--max-rooms": config.MaxRooms = int.TryParse(Next(), out int maxRooms) ? maxRooms : config.MaxRooms; break;
                case "--tick": config.TickRate = Math.Clamp(int.TryParse(Next(), out int tick) ? tick : config.TickRate, 10, 60); break;
                case "--verbose": config.Verbose = true; break;
                case "--help":
                case "-h":
                    Console.WriteLine("VlalStrike.Server --port 14883 --maps maps --db data/vlalstrike.db --name VlalStrike --max-rooms 512 --tick 30 --verbose");
                    Environment.Exit(0);
                    break;
            }
        }
        return config;
    }
}
