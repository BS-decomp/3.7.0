using System.Text;
using UnityEngine;

public class UISelectTeam : MonoBehaviour
{
	public UILabel BluePlayersLabel;

	public UILabel RedPlayersLabel;

	public UILabel BlueCountLabel;

	public UILabel RedCountLabel;

	private int redPlayersCount;

	private int bluePlayersCount;

	private vp_Timer.Handle Timer = new vp_Timer.Handle();

	private static UISelectTeam instance;

	private void Awake()
	{
		instance = this;
	}

	public static void OnStart()
	{
		UIPanelManager.ShowPanel("SelectTeam");
		instance.UpdateList();
	}

	private void UpdateList()
	{
		NetClient client = NetClient.Instance;
		if (client == null)
		{
			return;
		}
		redPlayersCount = 0;
		bluePlayersCount = 0;
		StringBuilder stringBuilder = new StringBuilder();
		StringBuilder stringBuilder2 = new StringBuilder();
		for (int i = 0; i < client.Players.Count; i++)
		{
			NetClient.PlayerInfo info = client.Players[i];
			if (info.Id == client.PlayerId)
			{
				continue;
			}
			if (info.Team == (byte)Team.Blue)
			{
				stringBuilder2.AppendLine(info.Name);
				bluePlayersCount++;
			}
			else if (info.Team == (byte)Team.Red)
			{
				stringBuilder.AppendLine(info.Name);
				redPlayersCount++;
			}
		}
		int maxPlayers = MaxPlayers(client);
		BluePlayersLabel.text = stringBuilder2.ToString();
		RedPlayersLabel.text = stringBuilder.ToString();
		BlueCountLabel.text = bluePlayersCount + "/" + maxPlayers / 2;
		RedCountLabel.text = redPlayersCount + "/" + maxPlayers / 2;
		if (!Timer.Active)
		{
			vp_Timer.In(0.1f, UpdateList, -1, 0.1f, Timer);
		}
	}

	public void SelectTeam(int team)
	{
		if (!HasConnectTeam((Team)team))
		{
			return;
		}
		NetClient client = NetClient.Instance;
		if (client != null && client.IsReady)
		{
			client.SendTeam((byte)team);
			Timer.Cancel();
			Debug.Log("[UI] team selected " + team + ", waiting for server respawn");
			return;
		}
		GameManager.OnSelectTeam((Team)team);
		Timer.Cancel();
	}

	private bool HasConnectTeam(Team team)
	{
		int maxPlayers = MaxPlayers(NetClient.Instance);
		switch (team)
		{
		case Team.Blue:
			if (bluePlayersCount - redPlayersCount >= 1)
			{
				return false;
			}
			if (maxPlayers / 2 == bluePlayersCount)
			{
				return false;
			}
			return true;
		case Team.Red:
			if (redPlayersCount - bluePlayersCount >= 1)
			{
				return false;
			}
			if (maxPlayers / 2 == redPlayersCount)
			{
				return false;
			}
			return true;
		default:
			return false;
		}
	}

	private static int MaxPlayers(NetClient client)
	{
		if (client != null && client.RoomMaxPlayers > 0)
		{
			return client.RoomMaxPlayers;
		}
		if (PhotonNetwork.room != null && PhotonNetwork.room.maxPlayers > 0)
		{
			return PhotonNetwork.room.maxPlayers;
		}
		return 12;
	}
}
