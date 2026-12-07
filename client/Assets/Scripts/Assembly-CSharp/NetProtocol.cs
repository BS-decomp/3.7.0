public static class NetProtocol
{
	public const int Version = 7;
	public const int Port = 14883;
	public const string ExternalHost = "212.164.115.37";
	public const string ConnectionKey = "vlalstrike";
	public const string DiscoveryRequest = "VLSQ1";
	public const string DiscoveryReply = "VLSR1";
	public const string TokenPrefsKey = "vlal.token";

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
	public const byte CWeaponQuery = 16;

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

	public const int NameMin = 3;
	public const int NameMax = 12;

	public static bool IsAllowedNameChar(char c)
	{
		if (c >= 'a' && c <= 'z') return true;
		if (c >= 'A' && c <= 'Z') return true;
		if (c >= 'а' && c <= 'я') return true;
		if (c >= 'А' && c <= 'Я') return true;
		if (c == 'ё' || c == 'Ё') return true;
		if (c >= '0' && c <= '9') return true;
		return c == '-' || c == '_' || c == '#' || c == '@' || c == '$' || c == '&' || c == '!' || c == '?';
	}

	public static string FilterName(string text)
	{
		if (string.IsNullOrEmpty(text)) return string.Empty;
		System.Text.StringBuilder sb = new System.Text.StringBuilder(text.Length);
		for (int i = 0; i < text.Length; i++)
		{
			if (IsAllowedNameChar(text[i])) sb.Append(text[i]);
		}
		return sb.ToString();
	}

	public static string ValidateName(string name)
	{
		if (string.IsNullOrEmpty(name)) return "Введите ник";
		if (name.Length < NameMin) return "Ник короче " + NameMin + " символов";
		if (name.Length > NameMax) return "Ник длиннее " + NameMax + " символов";
		for (int i = 0; i < name.Length; i++)
		{
			if (!IsAllowedNameChar(name[i])) return "Недопустимый символ";
		}
		return null;
	}
}
