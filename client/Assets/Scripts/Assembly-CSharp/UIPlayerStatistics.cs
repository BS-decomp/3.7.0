using System.Collections.Generic;
using UnityEngine;

public class UIPlayerStatistics : MonoBehaviour
{
	[Header("Parents")]
	public Transform BlueTeamParent;

	public Transform RedTeamParent;

	[Header("Panel Labels")]
	public UILabel BlueLabel;

	public UILabel RedLabel;

	public UILabel SpectatorsLabel;

	[Header("Server")]
	public UILabel ServerNameLabel;

	public UILabel ModeLabel;

	public UILabel MapLabel;

	public UILabel PlayersLabel;

	[Header("Player Info")]
	public GameObject PlayerInfoPanel;

	public UILabel PlayerInfoNameLabel;

	public UILabel PlayerInfoPlayfabLabel;

	public UISprite PlayerInfoKickButton;

	public UILabel PlayerChatLabel;

	[Header("Others")]
	public GameObject Container;

	public GameObject Root;

	public static PhotonPlayer SelectPlayer;

	private NetClient.PlayerInfo SelectedNetPlayer;

	private List<UIPlayerStatisticsElement> PlayerList = new List<UIPlayerStatisticsElement>();

	private List<UIPlayerStatisticsElement> PlayerListPool = new List<UIPlayerStatisticsElement>();

	private void OnEnable()
	{
		InputManager.GetButtonDownEvent += GetButtonDown;
	}

	private void OnDisable()
	{
		InputManager.GetButtonDownEvent -= GetButtonDown;
	}

	private void GetButtonDown(string name)
	{
		if (name == "Statistics")
		{
			Show();
		}
	}

	private void Show()
	{
		NetClient client = NetClient.Instance;
		if (client == null)
		{
			return;
		}
		UIPanelManager.ShowPanel("Statistics");
		ClearList();

		ServerNameLabel.text = ((PhotonNetwork.room != null) ? PhotonNetwork.room.name : "vlalStrike");
		int maxPlayers = ((client.RoomMaxPlayers > 0) ? client.RoomMaxPlayers : ((PhotonNetwork.room != null) ? PhotonNetwork.room.maxPlayers : 12));
		PlayersLabel.text = Localization.Get("Players") + ": " + client.Players.Count + "/" + maxPlayers;
		MapLabel.text = Localization.Get("Map") + ": " + client.RoomMap;
		ModeLabel.text = Localization.Get("Mode") + ": " + Localization.Get(client.RoomMode == (byte)GameMode.ZombieSurvival ? "ZombieSurvival" : "TeamDeathmatch");

		List<NetClient.PlayerInfo> blue = new List<NetClient.PlayerInfo>();
		List<NetClient.PlayerInfo> red = new List<NetClient.PlayerInfo>();
		List<string> spectators = new List<string>();
		for (int i = 0; i < client.Players.Count; i++)
		{
			NetClient.PlayerInfo info = client.Players[i];
			if (info.Team == (byte)Team.Blue)
			{
				blue.Add(info);
			}
			else if (info.Team == (byte)Team.Red)
			{
				red.Add(info);
			}
			else
			{
				spectators.Add(info.Name);
			}
		}
		blue.Sort(ComparePlayers);
		red.Sort(ComparePlayers);

		if (client.RoomMode == (byte)GameMode.ZombieSurvival)
		{
			BlueLabel.text = Localization.Get("Survivors");
			RedLabel.text = Localization.Get("Zombie");
		}
		else
		{
			BlueLabel.text = Localization.Get("Blue Team");
			RedLabel.text = Localization.Get("Red Team");
		}
		SpectatorsLabel.text = Localization.Get("Spectators") + ": " + string.Join(",", spectators.ToArray());

		FillList(blue, BlueTeamParent, client.PlayerId);
		FillList(red, RedTeamParent, client.PlayerId);
	}

	private void FillList(List<NetClient.PlayerInfo> players, Transform parent, ushort localId)
	{
		for (int i = 0; i < players.Count; i++)
		{
			UIPlayerStatisticsElement element = GetPlayerContainer();
			element.SetData(players[i], players[i].Id == localId);
			element.Transform.SetParent(parent);
			element.Transform.localPosition = Vector3.down * 25f * i;
			PlayerList.Add(element);
		}
	}

	private static int ComparePlayers(NetClient.PlayerInfo a, NetClient.PlayerInfo b)
	{
		if (a.Kills != b.Kills)
		{
			return b.Kills.CompareTo(a.Kills);
		}
		if (a.Deaths != b.Deaths)
		{
			return a.Deaths.CompareTo(b.Deaths);
		}
		return string.CompareOrdinal(a.Name, b.Name);
	}

	public void Close()
	{
		UIPanelManager.ShowPanel("Display");
		ClearList();
	}

	private UIPlayerStatisticsElement GetPlayerContainer()
	{
		if (PlayerListPool.Count != 0)
		{
			UIPlayerStatisticsElement element = PlayerListPool[0];
			PlayerListPool.RemoveAt(0);
			return element;
		}
		GameObject gameObject = NGUITools.AddChild(Root, Container);
		return gameObject.GetComponent<UIPlayerStatisticsElement>();
	}

	private void ClearList()
	{
		if (PlayerList.Count != 0)
		{
			for (int i = 0; i < PlayerList.Count; i++)
			{
				PlayerListPool.Add(PlayerList[i]);
			}
			PlayerList.Clear();
		}
		for (int j = 0; j < PlayerListPool.Count; j++)
		{
			PlayerListPool[j].Widget.alpha = 0f;
		}
	}

	public static int SortByKills(PhotonPlayer a, PhotonPlayer b)
	{
		if (a.GetKills() == b.GetKills())
		{
			if (a.GetDeaths() == b.GetDeaths())
			{
				if (a.GetLevel() == b.GetLevel())
				{
					return b.name.CompareTo(a.name);
				}
				return b.GetLevel().CompareTo(a.GetLevel());
			}
			return a.GetDeaths().CompareTo(b.GetDeaths());
		}
		return b.GetKills().CompareTo(a.GetKills());
	}

	public static int GetPlayerStatsPosition(PhotonPlayer player)
	{
		List<PhotonPlayer> list = new List<PhotonPlayer>();
		for (int i = 0; i < PhotonNetwork.playerList.Length; i++)
		{
			if (PhotonNetwork.playerList[i].GetTeam() == player.GetTeam())
			{
				list.Add(PhotonNetwork.playerList[i]);
			}
		}
		list.Sort(SortByKills);
		for (int j = 0; j < list.Count; j++)
		{
			if (list[j] == player)
			{
				return j + 1;
			}
		}
		return 1;
	}

	public void OnSelectPlayer(UIPlayerStatisticsElement player)
	{
		if (player == null || player.NetInfo == null)
		{
			return;
		}
		NetClient client = NetClient.Instance;
		if (client != null && player.NetInfo.Id == client.PlayerId)
		{
			return;
		}
		SelectedNetPlayer = player.NetInfo;
		SelectPlayer = null;
		PlayerInfoPanel.SetActive(true);
		PlayerInfoNameLabel.text = SelectedNetPlayer.Name;
		PlayerInfoPlayfabLabel.text = "#" + SelectedNetPlayer.Id;
		if (PlayerInfoKickButton != null)
		{
			PlayerInfoKickButton.alpha = 0f;
		}
		if (UIGameManager.ChatPlayersIgnore.Contains(SelectedNetPlayer.Name))
		{
			PlayerChatLabel.text = Localization.Get("Chat") + ": " + Localization.Get("Off");
		}
		else
		{
			PlayerChatLabel.text = Localization.Get("Chat") + ": " + Localization.Get("On");
		}
	}

	public void OnChatIgnore()
	{
		if (SelectedNetPlayer == null)
		{
			return;
		}
		if (UIGameManager.ChatPlayersIgnore.Contains(SelectedNetPlayer.Name))
		{
			UIGameManager.ChatPlayersIgnore.Remove(SelectedNetPlayer.Name);
			PlayerChatLabel.text = Localization.Get("Chat") + ": " + Localization.Get("On");
		}
		else
		{
			UIGameManager.ChatPlayersIgnore.Add(SelectedNetPlayer.Name);
			PlayerChatLabel.text = Localization.Get("Chat") + ": " + Localization.Get("Off");
		}
	}
}
