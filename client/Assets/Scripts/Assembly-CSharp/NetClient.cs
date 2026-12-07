using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ExitGames.Client.Photon;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;
using UnityEngine.Profiling;

public sealed class NetClient : MonoBehaviour
{
	public enum State
	{
		Idle,
		Searching,
		Connecting,
		Authenticating,
		Ready,
		Reconnecting
	}

	public static NetClient Instance { get; private set; }

	public State CurrentState { get; private set; }
	public bool IsReady => CurrentState == State.Ready;
	public bool LocalSession { get; private set; }
	public string StatusText = "";

	public string AccountId = "";
	public string AccountName = "";
	public long Currency;
	public long Xp;
	public int Level = 1;
	public int Kills;
	public int Deaths;
	public int Headshots;
	public long Gold;
	public int PingMs;
	public int ItemsCount;

	public bool HasMatchResult;
	public int MatchKills;
	public int MatchDeaths;
	public int MatchHeadshots;
	public long MatchMoney;
	public long MatchXp;

	public RoomInfo[] Rooms = new RoomInfo[0];

	public ushort PlayerId;
	public int RoomId = -1;
	public string RoomMap = "";
	public string RoomCategory = "";
	public byte RoomMode;
	public byte MyTeam;
	public Vector3 Spawn;
	public float SpawnYaw;
	public int TickRate = 30;

	public event Action Ready;
	public event Action RoomsUpdated;
	public event Action Joined;
	public event Action Left;
	public event Action Disconnected;
	public event Action NameRequired;
	public event Action<string> Denied;
	public event Action<string> NameAccepted;
	public event Action<string> NameDenied;

	private EventBasedNetListener _listener;
	private NetManager _net;
	private NetPeer _peer;
	private IPEndPoint _sessionEndpoint;
	private string _token = "";

	private float _searchUntil;
	private float _nextBroadcast;
	private float _nextExternal;
	private float _nextReconnect;
	private float _nextPing;
	private float _nextRooms;
	private float _nextDiag;
	private float _reconnectDelay = 1f;
	private bool _discoveryRunning;
	private string _roomsSignature = "";
	private string _playersSignature = "";

	public byte RoomState;
	public byte RoomMaxPlayers = 12;
	public readonly List<PlayerInfo> Players = new List<PlayerInfo>();

	private RespawnInfo _pendingLocalRespawn;
	private bool _localDead;
	private float _nextStateLog;

	public sealed class PlayerInfo
	{
		public ushort Id;
		public string Name = "";
		public byte Team;
		public bool Alive;
		public bool Zombie;
		public int Kills;
		public int Deaths;
	}

	private struct RespawnInfo
	{
		public ushort Id;
		public byte Team;
		public bool Zombie;
		public ushort Health;
		public ushort MaxHealth;
		public byte Slot;
		public Vector3 Position;
		public float Yaw;
		public bool Valid;
	}

	public static NetClient Ensure()
	{
		if (Instance != null)
		{
			return Instance;
		}
		GameObject go = new GameObject("NetClient");
		UnityEngine.Object.DontDestroyOnLoad(go);
		Instance = go.AddComponent<NetClient>();
		return Instance;
	}

	public static void EnsureNetPlayers()
	{
		if (NetPlayers.Instance == null)
		{
			GameObject go = new GameObject("NetPlayers");
			UnityEngine.Object.DontDestroyOnLoad(go);
			go.AddComponent<NetPlayers>();
		}
	}

	private void Awake()
	{
		VlalLog.Init();
		if (Instance != null && Instance != this)
		{
			UnityEngine.Object.Destroy(base.gameObject);
			return;
		}
		Instance = this;
		UnityEngine.Object.DontDestroyOnLoad(base.gameObject);

		_token = LoadToken();

		_listener = new EventBasedNetListener();
		_net = new NetManager(_listener)
		{
			UnconnectedMessagesEnabled = true,
			BroadcastReceiveEnabled = true,
			AutoRecycle = true,
			UpdateTime = 15,
			DisconnectTimeout = 15000
		};

		_listener.PeerConnectedEvent += OnPeerConnected;
		_listener.PeerDisconnectedEvent += OnPeerDisconnected;
		_listener.NetworkReceiveEvent += OnReceive;
		_listener.NetworkReceiveUnconnectedEvent += OnReceiveUnconnected;

		if (!_net.Start())
		{
			Debug.LogError("[Net] failed to start udp socket");
			StatusText = "UDP error";
		}
		else
		{
			Debug.Log("[Net] socket started, token=" + _token.Substring(0, 8) + "...");
		}
		EnsureNetPlayers();
	}

	private void OnDestroy()
	{
		if (_net != null)
		{
			_net.Stop();
		}
		if (Instance == this)
		{
			Instance = null;
		}
	}

	private void Update()
	{
		if (_net == null)
		{
			return;
		}

		if (Time.frameCount < 900)
		{
			VlalLog.Info("s " + Time.frameCount);
		}
		_net.PollEvents();

		float now = Time.unscaledTime;
		if (Time.frameCount < 900)
		{
			VlalLog.Info("f " + Time.frameCount + " t=" + now.ToString("F1") + " a=" + (Profiler.GetTotalAllocatedMemoryLong() / 1048576L) + " r=" + (Profiler.GetTotalReservedMemoryLong() / 1048576L) + " g=" + (GC.GetTotalMemory(false) / 1024L) + "k load=" + Application.isLoadingLevel + " state=" + CurrentState);
		}
		else if (now >= _nextDiag)
		{
			_nextDiag = now + 5f;
			VlalLog.Info("hb f=" + Time.frameCount + " a=" + (Profiler.GetTotalAllocatedMemoryLong() / 1048576L) + " r=" + (Profiler.GetTotalReservedMemoryLong() / 1048576L) + " state=" + CurrentState);
		}

		if (CurrentState == State.Searching)
		{
			if (now >= _nextBroadcast)
			{
				_nextBroadcast = now + 0.75f;
				SendDiscovery();
			}
			if (now >= _nextExternal)
			{
				_nextExternal = now + 4f;
				TryExternal();
			}
			if (now >= _searchUntil)
			{
				CurrentState = State.Reconnecting;
				_reconnectDelay = 2f;
				_nextReconnect = now;
				StatusText = "Server not found";
				Debug.Log("[Net] search window over, keep trying in background");
			}
		}
		else if (CurrentState == State.Reconnecting && _peer == null)
		{
			if (now >= _nextReconnect)
			{
				_nextReconnect = now + _reconnectDelay;
				_reconnectDelay = Mathf.Min(_reconnectDelay + 1f, 5f);
				if (_sessionEndpoint != null)
				{
					ConnectTo(_sessionEndpoint);
				}
				else
				{
					CurrentState = State.Searching;
					_searchUntil = now + 20f;
					_nextBroadcast = now;
					_nextExternal = now;
				}
			}
		}

		if (_peer != null && CurrentState == State.Ready)
		{
			if (now >= _nextPing)
			{
				_nextPing = now + 1f;
				NetDataWriter w = new NetDataWriter();
				w.Put(NetProtocol.CPing);
				w.Put(now);
				_peer.Send(w, DeliveryMethod.Unreliable);
				PingMs = _peer.RoundTripTime;
			}
			if (now >= _nextRooms)
			{
				_nextRooms = now + 2f;
				RequestRooms();
			}
		}
		if (Time.frameCount < 900)
		{
			VlalLog.Info("e " + Time.frameCount);
		}
	}

	public void AutoConnect()
	{
		if (CurrentState == State.Ready || CurrentState == State.Authenticating || CurrentState == State.Connecting)
		{
			return;
		}
		if (_peer != null)
		{
			return;
		}
		if (_sessionEndpoint != null)
		{
			ConnectTo(_sessionEndpoint);
			return;
		}
		StartSearch();
	}

	public void ConnectNow()
	{
		if (IsReady)
		{
			return;
		}
		if (_sessionEndpoint != null)
		{
			ConnectTo(_sessionEndpoint);
			return;
		}
		StartSearch();
	}

	private void StartSearch()
	{
		CurrentState = State.Searching;
		float now = Time.unscaledTime;
		_searchUntil = now + 20f;
		_nextBroadcast = now;
		_nextExternal = now;
		StatusText = "Searching...";
		Debug.Log("[Net] search started: lan + " + NetProtocol.ExternalHost + ":" + NetProtocol.Port);
	}

	private void TryExternal()
	{
		if (_peer != null)
		{
			return;
		}
		Debug.Log("[Net] connecting to " + NetProtocol.ExternalHost + ":" + NetProtocol.Port);
		_net.Connect(NetProtocol.ExternalHost, NetProtocol.Port, NetProtocol.ConnectionKey);
	}

	private void ConnectTo(IPEndPoint endpoint)
	{
		if (_peer != null)
		{
			return;
		}
		CurrentState = State.Connecting;
		StatusText = "Connecting " + endpoint;
		Debug.Log("[Net] connecting to " + endpoint);
		_net.Connect(endpoint, NetProtocol.ConnectionKey);
	}

	private void SendDiscovery()
	{
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.DiscoveryRequest);
		foreach (IPAddress address in BroadcastAddresses())
		{
			try
			{
				_net.SendUnconnectedMessage(w, new IPEndPoint(address, NetProtocol.Port));
			}
			catch (Exception e)
			{
				Debug.LogWarning("[Net] broadcast " + address + " failed: " + e.Message);
			}
		}
	}

	private static List<IPAddress> BroadcastAddresses()
	{
		List<IPAddress> list = new List<IPAddress>();
		list.Add(IPAddress.Broadcast);
		try
		{
			NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
			for (int i = 0; i < interfaces.Length; i++)
			{
				NetworkInterface ni = interfaces[i];
				if (ni.OperationalStatus != OperationalStatus.Up)
				{
					continue;
				}
				UnicastIPAddressInformationCollection addresses = ni.GetIPProperties().UnicastAddresses;
				for (int j = 0; j < addresses.Count; j++)
				{
					UnicastIPAddressInformation ua = addresses[j];
					if (ua.Address.AddressFamily != AddressFamily.InterNetwork)
					{
						continue;
					}
					byte[] mask = ua.IPv4Mask != null ? ua.IPv4Mask.GetAddressBytes() : null;
					if (mask == null || mask.Length != 4)
					{
						continue;
					}
					byte[] ip = ua.Address.GetAddressBytes();
					byte[] broadcast = new byte[4];
					for (int k = 0; k < 4; k++)
					{
						broadcast[k] = (byte)(ip[k] | (mask[k] ^ 255));
					}
					list.Add(new IPAddress(broadcast));
				}
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] interfaces: " + e.Message);
		}
		return list;
	}

	private void OnPeerConnected(NetPeer peer)
	{
		if (_peer != null)
		{
			peer.Disconnect();
			return;
		}
		_peer = peer;
		_sessionEndpoint = new IPEndPoint(peer.Address, peer.Port);
		CurrentState = State.Authenticating;
		StatusText = "Auth " + _sessionEndpoint;
		VlalLog.SendDeviceInfo();
		Debug.Log("[Net] connected to " + _sessionEndpoint + ", hello");
		SendHello();
	}

	private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
	{
		if (peer != _peer)
		{
			return;
		}
		Debug.Log("[Net] disconnected: " + info.Reason);
		_peer = null;
		CurrentState = State.Reconnecting;
		_reconnectDelay = 1f;
		_nextReconnect = Time.unscaledTime + 1f;
		StatusText = "Disconnected";
		Action handler = Disconnected;
		if (handler != null)
		{
			handler();
		}
	}

	private void OnReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
	{
		try
		{
			if (reader.GetString() != NetProtocol.DiscoveryReply)
			{
				return;
			}
			string name = reader.GetString();
			int port = reader.GetInt();
			ushort rooms = reader.GetUShort();
			ushort players = reader.GetUShort();
			int version = reader.GetInt();
			Debug.Log("[Net] lan reply from " + remoteEndPoint + " name=" + name + " rooms=" + rooms + " players=" + players + " v=" + version);
			if (version != NetProtocol.Version || _peer != null)
			{
				return;
			}
			ConnectTo(new IPEndPoint(remoteEndPoint.Address, port));
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] discovery packet: " + e.Message);
		}
		finally
		{
			reader.Recycle();
		}
	}

	private void OnReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod deliveryMethod)
	{
		try
		{
			if (peer != _peer)
			{
				return;
			}
			byte type = reader.GetByte();
			if (LocalSession && IsGameplayPacket(type))
			{
				return;
			}
			switch (type)
			{
			case NetProtocol.SHello:
				HandleHello(reader);
				break;
			case NetProtocol.SRoomList:
				HandleRoomList(reader);
				break;
			case NetProtocol.SJoinOk:
				HandleJoinOk(reader);
				break;
			case NetProtocol.SJoinDeny:
				HandleDeny(reader);
				break;
			case NetProtocol.SProfile:
				HandleProfile(reader);
				break;
			case NetProtocol.SMatchResult:
				HandleMatchResult(reader);
				break;
			case NetProtocol.SMapChange:
				HandleMapChange(reader);
				break;
			case NetProtocol.SNameOk:
				HandleNameOk(reader);
				break;
			case NetProtocol.SNameDeny:
				HandleNameDeny(reader);
				break;
			case NetProtocol.SSnapshot:
				if (NetPlayers.Instance != null)
				{
					NetPlayers.Instance.OnSnapshot(reader);
				}
				break;
			case NetProtocol.SCorrect:
			{
				float cx = reader.GetFloat();
				float cy = reader.GetFloat();
				float cz = reader.GetFloat();
				float cyaw = reader.GetFloat();
				bool hasPitch = reader.AvailableBytes >= 4;
				float cpitch = hasPitch ? reader.GetFloat() : 0f;
				bool hasAck = reader.AvailableBytes >= 4;
				uint ack = hasAck ? reader.GetUInt() : 0u;
				if (NetPlayers.Instance != null)
				{
					NetPlayers.Instance.OnCorrection(new Vector3(cx, cy, cz), cyaw, hasPitch, cpitch, hasAck, ack);
				}
				break;
			}
			case NetProtocol.SWeaponState:
			{
				byte wslot = reader.GetByte();
				ushort mag = reader.GetUShort();
				ushort reserve = reader.GetUShort();
				ushort magMax = reader.GetUShort();
				bool reloading = reader.GetByte() != 0;
				ushort reloadMs = reader.GetUShort();
				ushort weaponId = reader.GetUShort();
				if (NetPlayers.Instance != null)
				{
					NetPlayers.Instance.OnWeaponState(wslot, mag, reserve, magMax, reloading, reloadMs, weaponId);
				}
				break;
			}
			case NetProtocol.SLeft:
				RoomId = -1;
				RoomMap = "";
				Players.Clear();
				_playersSignature = "";
				_pendingLocalRespawn.Valid = false;
				_localDead = false;
				if (NetPlayers.Instance != null)
				{
					NetPlayers.Instance.ClearRemotes();
				}
				if (HasMatchResult)
				{
					HasMatchResult = false;
					PlayerRoundManager.ShowServerResult(MatchKills, MatchDeaths, MatchHeadshots, MatchMoney, MatchXp);
				}
				Action leftHandler = Left;
				if (leftHandler != null)
				{
					leftHandler();
				}
				if (PhotonNetwork.room != null)
				{
					PhotonNetwork.LeaveRoom();
				}
				break;
			case NetProtocol.SPong:
			{
				float sent = reader.GetFloat();
				float serverTime = reader.GetFloat();
				PingMs = Mathf.Max(0, Mathf.RoundToInt((Time.unscaledTime - sent) * 1000f));
				break;
			}
			case NetProtocol.SEvent:
				HandleEvent(reader);
				break;
			case NetProtocol.SPlayers:
				HandlePlayers(reader);
				break;
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] packet error: " + e.Message);
		}
		finally
		{
			reader.Recycle();
		}
	}

	private void HandleHello(NetPacketReader reader)
	{
		VlalLog.Info("hello:begin");
		try
		{
			ushort id = reader.GetUShort();
			string serverName = reader.GetString();
			int version = reader.GetInt();
			float time = reader.GetFloat();
			AccountId = reader.GetString();
			AccountName = reader.GetString();
			Currency = reader.GetLong();
			Xp = reader.GetLong();
			Level = reader.GetInt();
			Kills = reader.GetInt();
			Deaths = reader.GetInt();
			Headshots = reader.GetInt();
			Gold = reader.GetLong();
			ItemsCount = reader.GetUShort();
			for (int i = 0; i < ItemsCount; i++)
			{
				reader.GetString();
			}

			CurrentState = State.Ready;
			StatusText = serverName;
			_reconnectDelay = 1f;
			ApplyProfileToAccount();
			Debug.Log("[Net] hello from " + serverName + " v" + version + " id=" + id + " account=" + AccountId + " name=\"" + AccountName + "\" money=" + Currency + " xp=" + Xp + " level=" + Level + " kd=" + Kills + "/" + Deaths + " hs=" + Headshots + " gold=" + Gold);
			VlalLog.Info("hello id=" + id + " account=" + AccountId + " name=\"" + AccountName + "\"");

			VlalLog.Info("hello:parsed");
			Action readyHandler = Ready;
			if (readyHandler != null)
			{
				VlalLog.Info("hello:ready-call");
				readyHandler();
				VlalLog.Info("hello:ready-done");
			}
			if (string.IsNullOrEmpty(AccountName))
			{
				VlalLog.Info("hello:name-required");
				Action nameHandler = NameRequired;
				if (nameHandler != null)
				{
					nameHandler();
				}
				VlalLog.Info("hello:name-handler-done");
			}
		}
		catch (Exception e)
		{
			Debug.LogError("[Net] hello failed: " + e);
			VlalLog.Info("hello:error " + e);
		}
		finally
		{
			VlalLog.Info("hello:finally");
			_nextRooms = Time.unscaledTime + 2.5f;
		}
	}

	public void ApplyProfileToAccount()
	{
		if (string.IsNullOrEmpty(AccountId)) return;
		AccountManager.ApplyServerProfile(AccountId, AccountName, Currency, Xp, Level, Kills, Deaths, Headshots, Gold);
	}

	private void HandleProfile(NetPacketReader reader)
	{
		AccountId = reader.GetString();
		AccountName = reader.GetString();
		Currency = reader.GetLong();
		Xp = reader.GetLong();
		Level = reader.GetInt();
		Kills = reader.GetInt();
		Deaths = reader.GetInt();
		Headshots = reader.GetInt();
		Gold = reader.GetLong();
		ItemsCount = reader.GetUShort();
		for (int i = 0; i < ItemsCount; i++)
		{
			reader.GetString();
		}
		ApplyProfileToAccount();
		Debug.Log("[Net] profile money=" + Currency + " xp=" + Xp + " level=" + Level + " kd=" + Kills + "/" + Deaths + " hs=" + Headshots + " gold=" + Gold);
	}

	private void HandleMatchResult(NetPacketReader reader)
	{
		MatchKills = reader.GetInt();
		MatchDeaths = reader.GetInt();
		MatchHeadshots = reader.GetInt();
		MatchMoney = reader.GetLong();
		MatchXp = reader.GetLong();
		HasMatchResult = MatchKills > 0 || MatchDeaths > 0 || MatchHeadshots > 0 || MatchMoney > 0 || MatchXp > 0;
		Debug.Log("[Net] match result kd=" + MatchKills + "/" + MatchDeaths + " hs=" + MatchHeadshots + " money=" + MatchMoney + " xp=" + MatchXp);
	}

	private void HandleMapChange(NetPacketReader reader)
	{
		string map = reader.GetString();
		string category = reader.GetString();
		float x = reader.GetFloat();
		float y = reader.GetFloat();
		float z = reader.GetFloat();
		float yaw = reader.GetFloat();

		RoomMap = map;
		RoomCategory = category;
		Spawn = new Vector3(x, y, z);
		SpawnYaw = yaw;
		_pendingLocalRespawn.Valid = false;
		_localDead = false;
		Players.Clear();
		_playersSignature = "";

		Debug.Log("[Net] map change to " + category + "/" + map + " spawn=" + Spawn);
		VlalLog.Info("map change " + category + "/" + map + " spawn=" + Spawn);
		StartCoroutine(MapChangeRoutine(map));
	}

	private System.Collections.IEnumerator MapChangeRoutine(string map)
	{
		if (LocalSession)
		{
			yield break;
		}
		try
		{
			mPopUp.ShowText(Localization.Get("Loading") + "...");
		}
		catch (Exception)
		{
		}
		if (NetPlayers.Instance != null)
		{
			NetPlayers.Instance.ClearRemotes();
		}
		Room room = PhotonNetwork.room;
		if (room != null)
		{
			room.name = map;
			ExitGames.Client.Photon.Hashtable props = new ExitGames.Client.Photon.Hashtable();
			props["curScn"] = map;
			room.SetCustomProperties(props);
		}
		LevelManager.LoadLevel(map);
		yield return null;
		yield return null;
		if (LocalSession)
		{
			yield break;
		}
		SpawnLocalPlayer();
	}

	private void HandleRoomList(NetPacketReader reader)
	{
		int count = reader.GetUShort();
		VlalLog.Info("roomlist:start n=" + count);
		List<RoomInfo> list = new List<RoomInfo>(count);
		StringBuilder signature = new StringBuilder();
		for (int i = 0; i < count; i++)
		{
			int id = reader.GetInt();
			string name = reader.GetString();
			byte mode = reader.GetByte();
			string map = reader.GetString();
			byte players = reader.GetByte();
			byte max = reader.GetByte();
			bool hasPassword = reader.GetBool();
			byte state = reader.GetByte();

			ExitGames.Client.Photon.Hashtable props = new ExitGames.Client.Photon.Hashtable();
			props["mode"] = (int)mode;
			props["curScn"] = map;
			props["password"] = hasPassword ? "1" : "";
			props["roomId"] = id;
			props["roundstate"] = (int)state;
			list.Add(RoomInfo.Create(name, max, players, props));
			signature.Append(id).Append(':').Append(players).Append(';');
		}
		Rooms = list.ToArray();
		string sig = signature.ToString();
		VlalLog.Info("roomlist:done changed=" + (sig != _roomsSignature));
		if (sig != _roomsSignature)
		{
			_roomsSignature = sig;
			Action handler = RoomsUpdated;
			if (handler != null)
			{
				handler();
			}
		}
	}

	private void HandlePlayers(NetPacketReader reader)
	{
		int count = reader.GetByte();
		List<PlayerInfo> list = new List<PlayerInfo>(count);
		StringBuilder signature = new StringBuilder();
		StringBuilder names = new StringBuilder();
		for (int i = 0; i < count; i++)
		{
			PlayerInfo info = new PlayerInfo();
			info.Id = reader.GetUShort();
			info.Name = reader.GetString();
			info.Team = reader.GetByte();
			byte flags = reader.GetByte();
			info.Alive = (flags & 1) != 0;
			info.Zombie = (flags & 2) != 0;
			info.Kills = reader.GetUShort();
			info.Deaths = reader.GetUShort();
			list.Add(info);
			signature.Append(info.Id).Append(':').Append(info.Team).Append(':').Append(info.Alive ? 1 : 0).Append(':').Append(info.Zombie ? 1 : 0).Append(';');
			if (names.Length > 0)
			{
				names.Append(", ");
			}
			names.Append(info.Name).Append('#').Append(info.Id);
			if (info.Id == PlayerId)
			{
				MyTeam = info.Team;
			}
		}
		Players.Clear();
		Players.AddRange(list);
		EnsureNetPlayers();
		if (NetPlayers.Instance != null)
		{
			NetPlayers.Instance.SyncPlayers(Players);
		}
		string sig = signature.ToString();
		if (sig != _playersSignature)
		{
			_playersSignature = sig;
			VlalLog.Info("players online=" + Players.Count + " [" + names + "]");
		}
	}

	private void HandleEvent(NetPacketReader reader)
	{
		byte kind = reader.GetByte();
		switch (kind)
		{
		case NetProtocol.EShot:
			HandleShotEvent(reader);
			break;
		case NetProtocol.EDeath:
			HandleDeathEvent(reader);
			break;
		case NetProtocol.ERespawn:
			HandleRespawnEvent(reader);
			break;
		case NetProtocol.EChat:
			HandleChatEvent(reader);
			break;
		case NetProtocol.ERound:
			HandleRoundEvent(reader);
			break;
		case NetProtocol.EDamage:
			HandleDamageEvent(reader);
			break;
		case NetProtocol.EWeapon:
			HandleWeaponEvent(reader);
			break;
		default:
			VlalLog.Info("event unknown " + kind);
			break;
		}
	}

	private void HandleShotEvent(NetPacketReader reader)
	{
		ushort id = reader.GetUShort();
		byte slot = reader.GetByte();
		float ex = reader.GetFloat();
		float ey = reader.GetFloat();
		float ez = reader.GetFloat();
		float dx = reader.GetFloat();
		float dy = reader.GetFloat();
		float dz = reader.GetFloat();
		float tx = reader.GetFloat();
		float ty = reader.GetFloat();
		float tz = reader.GetFloat();
		reader.GetUShort();
		reader.GetByte();
		reader.GetByte();
		int weaponId = reader.GetUShort();
		int skinId = reader.GetUShort();
		if (id != PlayerId && NetPlayers.Instance != null)
		{
			NetPlayers.Instance.OnShot(id, slot, new Vector3(ex, ey, ez), new Vector3(dx, dy, dz), new Vector3(tx, ty, tz), weaponId, skinId);
		}
	}

	private void HandleDeathEvent(NetPacketReader reader)
	{
		if (GameManager.Instance == null)
		{
			return;
		}
		ushort victimId = reader.GetUShort();
		string victimName = reader.GetString();
		byte victimTeam = reader.GetByte();
		ushort killerId = reader.GetUShort();
		string killerName = reader.GetString();
		byte killerTeam = reader.GetByte();
		byte slot = reader.GetByte();
		bool headshot = reader.GetByte() != 0;
		int weaponId = reader.GetUShort();
		int skinId = reader.GetUShort();
		int damage = reader.GetUShort();
		Vector3 hitPoint = new Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());

		string line;
		if (killerId != 0 && !string.IsNullOrEmpty(killerName))
		{
			line = Utils.GetTeamHexColor(killerName, (Team)killerTeam) + " [" + WeaponName(weaponId, skinId, slot);
			if (headshot)
			{
				line += " +Head";
			}
			line += "] " + Utils.GetTeamHexColor(victimName, (Team)victimTeam);
		}
		else
		{
			line = Utils.GetTeamHexColor(victimName, (Team)victimTeam) + " died";
		}
		UIGameManager.NewStatusLine(line);

		if (victimId == PlayerId)
		{
			_localDead = true;
			OnLocalDeath(killerId, killerName, slot, headshot, weaponId, skinId, damage, hitPoint);
		}
		else if (NetPlayers.Instance != null)
		{
			NetPlayers.Instance.OnDeath(victimId);
		}
	}

	private void OnLocalDeath(ushort killerId, string killerName, byte slot, bool headshot, int weaponId, int skinId, int damage, Vector3 hitPoint)
	{
		ControllerManager controller = null;
		try
		{
			controller = GameManager.GetController();
		}
		catch (Exception)
		{
		}
		if (controller != null && controller.PlayerInput != null)
		{
			try
			{
				Vector3 force = Utils.GetRagdollForce(controller.PlayerInput.PlayerTransform.position, controller.PlayerInput.PlayerTransform.position);
				CameraManager.ActiveDeadCamera(controller.PlayerInput.FPCamera.Transform.position, controller.PlayerInput.FPCamera.Transform.eulerAngles, force * 100f);
				controller.DeactivePlayer(force, headshot);
			}
			catch (Exception e)
			{
				Debug.LogWarning("[Net] local death: " + e.Message);
			}
		}
		if (killerId != 0)
		{
			UIDeathScreen.Show(killerName, damage, headshot, weaponId, skinId, hitPoint);
		}
		VlalLog.Info("death victim=me killer=" + killerName + " slot=" + slot + " weapon=" + weaponId + "/" + skinId + " dmg=" + damage + " head=" + headshot);
	}

	private void HandleRespawnEvent(NetPacketReader reader)
	{
		RespawnInfo info = new RespawnInfo();
		info.Id = reader.GetUShort();
		info.Team = reader.GetByte();
		info.Zombie = reader.GetByte() != 0;
		info.Health = reader.GetUShort();
		info.MaxHealth = reader.GetUShort();
		info.Slot = reader.GetByte();
		info.Position = new Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
		info.Yaw = reader.GetFloat();
		info.Valid = true;

		if (info.Id == PlayerId)
		{
			_pendingLocalRespawn = info;
			ApplyLocalRespawn(info);
		}
		else if (NetPlayers.Instance != null)
		{
			NetPlayers.Instance.OnRespawn(info.Id, info.Team, info.Zombie, info.Health, info.MaxHealth, info.Slot, info.Position, info.Yaw);
		}
	}

	private void ApplyLocalRespawn(RespawnInfo info)
	{
		if (!info.Valid || GameManager.Instance == null)
		{
			return;
		}
		ControllerManager controller = null;
		try
		{
			controller = GameManager.GetController();
		}
		catch (Exception)
		{
		}
		if (controller == null || controller.PlayerInput == null)
		{
			return;
		}

		PlayerInput input = controller.PlayerInput;
		MyTeam = info.Team;
		input.PlayerTeam = (Team)info.Team;
		input.Zombie = info.Zombie;
		if (info.Zombie)
		{
			input.MaxHealth = 1000;
			input.SetHealth(info.Health > 0 ? info.Health : 1000);
			input.UpdatePlayerSpeed(0.2f);
			if (input.FPCamera != null)
			{
				input.FPCamera.RenderingFieldOfView = 100f;
			}
			WeaponManager.SetKnifeType(17);
			WeaponManager.SetPistolType(0);
			WeaponManager.SetRifleType(0);
			if (input.PlayerWeapon != null)
			{
				input.PlayerWeapon.UpdateWeaponAll(WeaponTypeList.Knife);
			}
		}
		else
		{
			input.MaxHealth = 100;
			input.SetHealth(info.Health > 0 ? info.Health : 100);
			input.UpdatePlayerSpeed(0.18f);
			if (input.FPCamera != null)
			{
				input.FPCamera.RenderingFieldOfView = 60f;
			}
			WeaponManager.SetKnifeType(AccountManager.GetWeaponSelected(WeaponTypeList.Knife));
			WeaponManager.SetPistolType(AccountManager.GetWeaponSelected(WeaponTypeList.Pistol));
			WeaponManager.SetRifleType(AccountManager.GetWeaponSelected(WeaponTypeList.Rifle));
			if (input.PlayerWeapon != null)
			{
				input.PlayerWeapon.UpdateWeaponAll(WeaponTypeList.Rifle);
			}
		}

		try
		{
			CameraManager.DeactiveAll();
		}
		catch (Exception)
		{
		}
		controller.ActivePlayer(info.Position, new Vector3(0f, info.Yaw, 0f));
		UIPanelManager.ShowPanel("Display");
		_localDead = false;
		_pendingLocalRespawn.Valid = false;
		Debug.Log("[Net] local respawn team=" + info.Team + " zombie=" + info.Zombie + " hp=" + info.Health + " pos=" + info.Position);
		VlalLog.Info("respawn local team=" + info.Team + " zombie=" + info.Zombie + " hp=" + info.Health + " pos=" + info.Position);
	}

	private void HandleChatEvent(NetPacketReader reader)
	{
		if (GameManager.Instance == null)
		{
			return;
		}
		reader.GetUShort();
		string name = reader.GetString();
		byte team = reader.GetByte();
		string text = reader.GetString();
		if (UIGameManager.ChatPlayersIgnore.Contains(name))
		{
			return;
		}
		string line = Utils.GetTeamHexColor(name, (Team)team) + ": " + text;
		UIGameManager.NewChatLine(line);
		VlalLog.Info("chat " + name + ": " + text);
	}

	private void HandleRoundEvent(NetPacketReader reader)
	{
		if (GameManager.Instance == null)
		{
			return;
		}
		RoomState = reader.GetByte();
		ushort blue = reader.GetUShort();
		ushort red = reader.GetUShort();
		float timer = reader.GetFloat();
		string message = reader.GetString();

		GameManager.NetSetRoundState((RoundState)RoomState);
		int max = RoomMode == (byte)GameMode.ZombieSurvival ? 20 : 100;
		UIGameManager.SetActiveScore(true, max);
		UIGameManager.UpdateScoreLabel(max, blue, red);
		UIGameManager.StartScoreTimer(timer, null);
		if (!string.IsNullOrEmpty(message))
		{
			UIGameManager.ShowMainStatusText(message, 4f);
		}
		VlalLog.Info("round state=" + RoomState + " blue=" + blue + " red=" + red + " t=" + timer.ToString("F1") + " msg=" + message);
	}

	private void HandleDamageEvent(NetPacketReader reader)
	{
		ushort targetId = reader.GetUShort();
		ushort attackerId = reader.GetUShort();
		ushort amount = reader.GetUShort();
		ushort health = reader.GetUShort();
		reader.GetFloat();
		reader.GetFloat();
		reader.GetFloat();
		if (targetId == PlayerId)
		{
			ControllerManager controller = null;
			try
			{
				controller = GameManager.GetController();
			}
			catch (Exception)
			{
			}
			if (controller != null && controller.PlayerInput != null)
			{
				controller.PlayerInput.SetHealth(health);
			}
			VlalLog.Info("damage me amount=" + amount + " hp=" + health);
		}
		else if (attackerId == PlayerId)
		{
			try
			{
				UICrosshair.Hit();
			}
			catch (Exception)
			{
			}
		}
	}

	private void HandleWeaponEvent(NetPacketReader reader)
	{
		ushort id = reader.GetUShort();
		byte slot = reader.GetByte();
		int weaponId = reader.GetUShort();
		int skinId = reader.GetUShort();
		if (id != PlayerId && NetPlayers.Instance != null)
		{
			NetPlayers.Instance.OnWeapon(id, slot, weaponId, skinId);
		}
	}

	private static string WeaponName(int weaponId, int skinId, byte slot)
	{
		try
		{
			if (weaponId > 0)
			{
				WeaponType weapon = WeaponManager.GetWeapon(weaponId);
				if (weapon != null && !string.IsNullOrEmpty(weapon.WeaponName))
				{
					string text = weapon.WeaponName;
					WeaponShopData.WeaponSkin skin = WeaponManager.GetWeaponSkin(weaponId, skinId);
					if (skin != null && !string.IsNullOrEmpty(skin.SkinName))
					{
						text = text + " | " + skin.SkinName;
					}
					return text;
				}
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] weapon name " + weaponId + ": " + e.Message);
		}
		return WeaponName(slot);
	}

	private static string WeaponName(byte slot)
	{
		if (slot == 0)
		{
			return "Knife";
		}
		if (slot == 1)
		{
			return "Pistol";
		}
		return "Rifle";
	}

	private static int WeaponIdFromSlot(byte slot)
	{
		if (slot == 0)
		{
			return 17;
		}
		if (slot == 1)
		{
			return 1;
		}
		return 2;
	}

	private void HandleJoinOk(NetPacketReader reader)
	{
		PlayerId = reader.GetUShort();
		RoomId = reader.GetInt();
		RoomMode = reader.GetByte();
		RoomMap = reader.GetString();
		RoomCategory = reader.GetString();
		MyTeam = reader.GetByte();
		float x = reader.GetFloat();
		float y = reader.GetFloat();
		float z = reader.GetFloat();
		SpawnYaw = reader.GetFloat();
		TickRate = reader.GetByte();
		RoomState = reader.GetByte();
		RoomMaxPlayers = reader.GetByte();
		ushort blue = reader.GetUShort();
		ushort red = reader.GetUShort();
		float timer = reader.GetFloat();
		Spawn = new Vector3(x, y, z);
		_pendingLocalRespawn.Valid = false;
		_localDead = false;
		_playersSignature = "";
		Players.Clear();
		EnsureNetPlayers();
		PhotonNetwork.playerName = AccountName;
		Debug.Log("[Net] joined room=" + RoomId + " player=" + PlayerId + " mode=" + RoomMode + " map=" + RoomCategory + "/" + RoomMap + " team=" + MyTeam + " spawn=" + Spawn + " tick=" + TickRate + " max=" + RoomMaxPlayers);
		VlalLog.Info("join ok room=" + RoomId + " player=" + PlayerId + " mode=" + RoomMode + " map=" + RoomMap + " team=" + MyTeam + " spawn=" + Spawn + " max=" + RoomMaxPlayers);
		Action handler = Joined;
		if (handler != null)
		{
			handler();
		}
	}

	private void HandleDeny(NetPacketReader reader)
	{
		string reason = reader.GetString();
		StatusText = reason;
		Debug.LogWarning("[Net] denied: " + reason);
		Action<string> handler = Denied;
		if (handler != null)
		{
			handler(reason);
		}
	}

	private void HandleNameOk(NetPacketReader reader)
	{
		AccountName = reader.GetString();
		Debug.Log("[Net] name accepted: " + AccountName);
		Action<string> handler = NameAccepted;
		if (handler != null)
		{
			handler(AccountName);
		}
	}

	private void HandleNameDeny(NetPacketReader reader)
	{
		string reason = reader.GetString();
		Debug.LogWarning("[Net] name denied: " + reason);
		Action<string> handler = NameDenied;
		if (handler != null)
		{
			handler(reason);
		}
	}

	private void SendHello()
	{
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CHello);
		w.Put(NetProtocol.Version);
		w.Put(_token);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
	}

	public void SendInput(uint seq, byte dtTicks, float moveX, float moveZ, float yaw, float pitch, byte buttons)
	{
		if (LocalSession || _peer == null || !IsReady)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CInput);
		w.Put(seq);
		w.Put(dtTicks);
		w.Put(moveX);
		w.Put(moveZ);
		w.Put(yaw);
		w.Put(pitch);
		w.Put(buttons);
		_peer.Send(w, DeliveryMethod.Unreliable);
	}

	public void SendWeaponQuery()
	{
		if (LocalSession || _peer == null || !IsReady)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CWeaponQuery);
		_peer.Send(w, DeliveryMethod.Unreliable);
	}

	public void SendChat(string text)
	{
		if (_peer == null || !IsReady || string.IsNullOrEmpty(text))
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CChat);
		w.Put(text);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
	}

	public void SendTeam(byte team)
	{
		if (_peer == null || !IsReady)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CTeam);
		w.Put(team);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
		Debug.Log("[Net] select team " + team);
	}

	public void SendWeapon(byte slot, int weaponId, int skinId)
	{
		if (_peer == null || !IsReady)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CSelectWeapon);
		w.Put(slot);
		w.Put((ushort)Mathf.Clamp(weaponId, 0, 65535));
		w.Put((ushort)Mathf.Clamp(skinId, 0, 65535));
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
		VlalLog.Info("select weapon slot=" + slot + " id=" + weaponId + " skin=" + skinId);
	}

	public void Diag(string message)
	{
		NetPeer peer = _peer;
		if (peer == null)
		{
			return;
		}
		try
		{
			NetDataWriter w = new NetDataWriter();
			w.Put(NetProtocol.CDiag);
			w.Put(message != null && message.Length > 350 ? message.Substring(0, 350) : (message ?? ""));
			peer.Send(w, DeliveryMethod.ReliableOrdered);
		}
		catch (Exception)
		{
		}
	}

	public void RequestRooms()
	{
		if (_peer == null || CurrentState != State.Ready)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CRoomList);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
	}

	public void CreateRoom(string name, string password, byte mode, string map, byte maxPlayers)
	{
		if (_peer == null)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CCreateRoom);
		w.Put(name);
		w.Put(password);
		w.Put(mode);
		w.Put(map);
		w.Put(maxPlayers);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
		Debug.Log("[Net] create room \"" + name + "\" mode=" + mode + " map=" + map + " max=" + maxPlayers);
	}

	public void JoinRoom(int roomId, string password)
	{
		if (_peer == null)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CJoinRoom);
		w.Put(roomId);
		w.Put(password);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
		Debug.Log("[Net] join room " + roomId);
	}

	public void LeaveRoom()
	{
		if (_peer == null)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CLeaveRoom);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
	}

	public void BeginLocalSession()
	{
		if (LocalSession)
		{
			return;
		}
		LocalSession = true;
		if (_peer != null && RoomId >= 0)
		{
			LeaveRoom();
		}
		ResetMatchState();
		Debug.Log("[Net] local session started: gameplay sync disabled");
		VlalLog.Info("local session started");
	}

	public void EndLocalSession()
	{
		if (!LocalSession)
		{
			return;
		}
		LocalSession = false;
		Debug.Log("[Net] local session ended: gameplay sync enabled");
		VlalLog.Info("local session ended");
	}

	private void ResetMatchState()
	{
		RoomId = -1;
		RoomMap = "";
		RoomCategory = "";
		Players.Clear();
		_playersSignature = "";
		_pendingLocalRespawn.Valid = false;
		_localDead = false;
		HasMatchResult = false;
		if (NetPlayers.Instance != null)
		{
			NetPlayers.Instance.ClearRemotes();
		}
	}

	private static bool IsGameplayPacket(byte type)
	{
		return type == NetProtocol.SJoinOk || type == NetProtocol.SSnapshot ||
			type == NetProtocol.SEvent || type == NetProtocol.SCorrect ||
			type == NetProtocol.SPlayers || type == NetProtocol.SMapChange ||
			type == NetProtocol.SLeft || type == NetProtocol.SMatchResult ||
			type == NetProtocol.SWeaponState;
	}

	public void SetName(string name)
	{
		if (_peer == null)
		{
			return;
		}
		NetDataWriter w = new NetDataWriter();
		w.Put(NetProtocol.CSetName);
		w.Put(name);
		_peer.Send(w, DeliveryMethod.ReliableOrdered);
		Debug.Log("[Net] set name \"" + name + "\"");
	}

	private static string LoadToken()
	{
		string token = PlayerPrefs.GetString(NetProtocol.TokenPrefsKey, string.Empty);
		if (IsToken(token))
		{
			return token;
		}
		token = NewToken();
		PlayerPrefs.SetString(NetProtocol.TokenPrefsKey, token);
		PlayerPrefs.Save();
		return token;
	}

	private static bool IsToken(string token)
	{
		if (string.IsNullOrEmpty(token) || token.Length != 64)
		{
			return false;
		}
		for (int i = 0; i < token.Length; i++)
		{
			char c = token[i];
			bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
			if (!hex)
			{
				return false;
			}
		}
		return true;
	}

	private static string NewToken()
	{
		byte[] bytes = new byte[32];
		using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
		{
			rng.GetBytes(bytes);
		}
		StringBuilder sb = new StringBuilder(64);
		for (int i = 0; i < bytes.Length; i++)
		{
			sb.Append(bytes[i].ToString("x2"));
		}
		return sb.ToString();
	}

	public void SpawnLocalPlayer()
	{
		StartCoroutine(SpawnRoutine());
	}

	private System.Collections.IEnumerator SpawnRoutine()
	{
		if (LocalSession)
		{
			yield break;
		}
		EnsureNetPlayers();
		float wait = 0f;
		while (wait < 10f)
		{
			if (Application.loadedLevelName != "Menu" && GameManager.Instance != null)
			{
				break;
			}
			wait += Time.unscaledDeltaTime;
			yield return null;
		}

		yield return new WaitForSecondsRealtime(0.4f);

		ControllerManager controller = null;
		wait = 0f;
		while (wait < 6f)
		{
			try
			{
				controller = GameManager.GetController();
			}
			catch (Exception)
			{
				controller = null;
			}
			if (controller != null && controller.PlayerInput != null)
			{
				break;
			}
			wait += Time.unscaledDeltaTime;
			yield return null;
		}

		if (controller == null || controller.PlayerInput == null)
		{
			Debug.LogError("[Net] spawn failed: no controller");
			yield break;
		}

		if (LocalSession)
		{
			yield break;
		}
		PlayerInput input = controller.PlayerInput;
		input.PlayerTeam = (Team)MyTeam;
		input.SetHealth(100);
		try
		{
			CameraManager.DeactiveAll();
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] camera: " + e.Message);
		}
		controller.ActivePlayer(Spawn, new Vector3(0f, SpawnYaw, 0f));
		input.PlayerWeapon.UpdateWeaponAll(WeaponTypeList.Rifle);
		UIPanelManager.ShowPanel("Display");
		InputManager.Init();
		WeaponManager.Init();
		UIGameManager.SetActiveScore(true, (RoomMode == (byte)GameMode.ZombieSurvival) ? 20 : 100);
		if (NetPlayers.Instance != null)
		{
			NetPlayers.Instance.SyncPlayers(Players);
		}
		if (_pendingLocalRespawn.Valid)
		{
			ApplyLocalRespawn(_pendingLocalRespawn);
		}
		Debug.Log("[Net] local player spawned at " + Spawn + " team=" + MyTeam);
		VlalLog.Info("local spawned at " + Spawn + " team=" + MyTeam + " pending=" + _pendingLocalRespawn.Valid);
	}
}
