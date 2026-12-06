namespace VlalStrike.Server;

public static class Protocol
{
    public const int Version = 6;

    // client -> server
    public const byte CHello = 1;
    public const byte CRoomList = 2;
    public const byte CCreateRoom = 3;
    public const byte CJoinRoom = 4;
    public const byte CLeaveRoom = 5;
    public const byte CInput = 6;
    public const byte CSelectWeapon = 7;
    public const byte CTeam = 8;
    public const byte CChat = 9;
    public const byte CPing = 10;
    public const byte CReady = 11;
    public const byte CProfile = 12;
    public const byte CSetName = 13;
    public const byte CPos = 14;
    public const byte CDiag = 15;
    // Оружие по запросу: старый клиент эти пакеты не знает и просто шлёт
    // прежний набор, версия протокола не меняется.
    public const byte CWeaponQuery = 16;

    // server -> client
    public const byte SHello = 101;
    public const byte SRoomList = 102;
    public const byte SJoinOk = 103;
    public const byte SJoinDeny = 104;
    public const byte SSnapshot = 105;
    public const byte SEvent = 106;
    public const byte SPong = 107;
    public const byte SProfile = 108;
    public const byte SServerInfo = 109;
    public const byte SLeft = 110;
    public const byte SNameOk = 111;
    public const byte SNameDeny = 112;
    public const byte SCorrect = 113;
    public const byte SPlayers = 114;
    public const byte SMapChange = 115;
    public const byte SMatchResult = 116;
    public const byte SWeaponState = 117;

    // event kinds
    public const byte EShot = 1;
    public const byte EDeath = 2;
    public const byte ERespawn = 3;
    public const byte EChat = 4;
    public const byte ERound = 5;
    public const byte EDamage = 6;
    public const byte EWeapon = 7;

    public const byte BtnJump = 1;
    public const byte BtnCrouch = 2;
    public const byte BtnFire = 4;
    public const byte BtnReload = 8;

    public const string ConnectionKey = "vlalstrike";
    public const string DiscoveryRequest = "VLSQ1";
    public const string DiscoveryReply = "VLSR1";
}
