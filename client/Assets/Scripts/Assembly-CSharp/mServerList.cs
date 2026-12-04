using System;
using System.Collections.Generic;
using MovementEffects;
using UnityEngine;

public class mServerList : MonoBehaviour
{
	private int SelectMode = -1;

	public UILabel ServerInfoLabel;

	public UIPopupList ModePopupList;

	public GameObject ServerListElement;

	public GameObject ServerListSwitch;

	public UILabel ServerListSwitchLabel;

	public GameObject ServerListSwitch2;

	public UILabel ServerListSwitchLabel2;

	public GameObject ServerListParent;

	private List<GameObject> ServerList = new List<GameObject>();

	private List<GameObject> ServerListPool = new List<GameObject>();

	private bool isCreatingServerList;

	private int MaxPlayers;

	private int MaxServers;

	private RoomInfo[] RoomList = new RoomInfo[0];

	private int SelectAllModeList = 1;

	private int MaxAllModeList;

	private float NextRefresh;

	private void OnEnable()
	{
		if (NetClient.Instance != null)
		{
			NetClient.Instance.RoomsUpdated += OnRoomsUpdated;
			NetClient.Instance.RequestRooms();
		}
		UpdateServerList();
	}

	private void OnDisable()
	{
		if (NetClient.Instance != null)
		{
			NetClient.Instance.RoomsUpdated -= OnRoomsUpdated;
		}
	}

	private void OnRoomsUpdated()
	{
		VlalLog.Info("slist:update active=" + base.gameObject.activeInHierarchy + " busy=" + isCreatingServerList);
		if (base.gameObject.activeInHierarchy && !isCreatingServerList)
		{
			Timing.RunCoroutine(CreateServerList(true), "CreateServerList");
		}
	}

	public void Open()
	{
		ModePopupList.Clear();
		ModePopupList.AddItem("All", -1);
		ModePopupList.AddItem(GameMode.TeamDeathmatch.ToString(), (int)GameMode.TeamDeathmatch);
		ModePopupList.AddItem(GameMode.ZombieSurvival.ToString(), (int)GameMode.ZombieSurvival);
		ModePopupList.value = "All";
	}

	public void UpdateServerList()
	{
		MaxAllModeList = 0;
		SelectAllModeList = 1;
		if (!isCreatingServerList)
		{
			ServerListParent.GetComponent<UIScrollView>().ResetPosition();
			Timing.RunCoroutine(CreateServerList(true), "CreateServerList");
		}
	}

	private IEnumerator<float> CreateServerList(bool updateRoomList)
	{
		isCreatingServerList = true;
		yield return Timing.WaitForSeconds(0.01f);
		ClearServerList();
		MaxPlayers = 0;
		MaxServers = 0;
		if (updateRoomList)
		{
			RoomList = NetClient.Instance != null ? NetClient.Instance.Rooms : new RoomInfo[0];
		}
		VlalLog.Info("slist:create n=" + RoomList.Length + " active=" + base.gameObject.activeInHierarchy);
		int count = 0;
		for (int i = 0; i < RoomList.Length; i++)
		{
			if (SelectMode == -1 || SelectMode == (int)RoomList[i].GetGameMode())
			{
				MaxServers++;
				MaxPlayers += RoomList[i].playerCount;
			}
		}
		UpdateServerInfo();

		bool paged = SelectMode == -1 && RoomList.Length / 30 >= 1;
		if (paged)
		{
			if (MaxAllModeList == 0)
			{
				MaxAllModeList = Mathf.CeilToInt((float)RoomList.Length / 30f);
			}
			ServerListSwitch.SetActive(true);
			ServerListSwitch.transform.localPosition = Vector3.up * 150f;
			int startIndex = (SelectAllModeList - 1) * 30;
			int maxLength = 30;
			if (SelectAllModeList * 30 > RoomList.Length)
			{
				maxLength = RoomList.Length - (SelectAllModeList - 1) * 30;
			}
			ServerListSwitchLabel.text = startIndex + 1 + "-" + (startIndex + maxLength);
			ServerListSwitchLabel2.text = startIndex + 1 + "-" + (startIndex + maxLength);
			for (int j = startIndex; j < startIndex + maxLength; j++)
			{
				Transform element = GetElement();
				count++;
				element.GetComponent<mServerInfo>().SetData(RoomList[j]);
				element.localPosition = Vector3.up * (102 - 48 * count);
				element.gameObject.SetActive(true);
				ServerList.Add(element.gameObject);
				yield return Timing.WaitForSeconds(0.01f);
			}
			ServerListSwitch2.SetActive(true);
			ServerListSwitch2.transform.localPosition = Vector3.up * (102 - 48 * (count + 1));
		}
		else
		{
			ServerListSwitch.SetActive(false);
			ServerListSwitch2.SetActive(false);
			for (int k = 0; k < RoomList.Length; k++)
			{
				if (SelectMode != -1 && SelectMode != (int)RoomList[k].GetGameMode())
				{
					continue;
				}
				VlalLog.Info("slist:el " + k + " name=" + RoomList[k].name);
				Transform element = GetElement();
				count++;
				element.GetComponent<mServerInfo>().SetData(RoomList[k]);
				VlalLog.Info("slist:el-data " + k);
				element.localPosition = Vector3.up * (150 - 48 * count);
				element.gameObject.SetActive(true);
				ServerList.Add(element.gameObject);
				VlalLog.Info("slist:el-done " + k);
				yield return Timing.WaitForSeconds(0.01f);
			}
		}
		isCreatingServerList = false;
		VlalLog.Info("slist:done");
	}

	private Transform GetElement()
	{
		GameObject gameObject = null;
		if (ServerListPool.Count != 0)
		{
			gameObject = ServerListPool[0];
			ServerListPool.RemoveAt(0);
			VlalLog.Info("slist:pool");
		}
		else
		{
			VlalLog.Info("slist:addchild");
			gameObject = NGUITools.AddChild(ServerListParent, ServerListElement);
			VlalLog.Info("slist:addchild-done");
		}
		return gameObject.transform;
	}

	private void ClearServerList()
	{
		for (int i = 0; i < ServerList.Count; i++)
		{
			ServerList[i].SetActive(false);
			ServerListPool.Add(ServerList[i]);
		}
		ServerList.Clear();
	}

	private void UpdateServerInfo()
	{
		int ping = NetClient.Instance != null ? NetClient.Instance.PingMs : 0;
		string text = Localization.Get("Players") + ": " + MaxPlayers + "\n" + Localization.Get("Servers") + ": " + MaxServers + "\n" + Localization.Get("Ping") + ": " + ping;
		VlalLog.Info("slist:info");
		ServerInfoLabel.text = text;
		VlalLog.Info("slist:info-done");
	}

	public void OnSelectMode()
	{
		if (SelectMode != (int)ModePopupList.data)
		{
			SelectMode = (int)ModePopupList.data;
			MaxAllModeList = 0;
			SelectAllModeList = 1;
			if (isCreatingServerList)
			{
				isCreatingServerList = false;
				Timing.KillCoroutines("CreateServerList");
			}
			ServerListParent.GetComponent<UIScrollView>().ResetPosition();
			Timing.RunCoroutine(CreateServerList(true), "CreateServerList");
		}
	}

	public void RightSwitch()
	{
		SelectAllModeList++;
		if (SelectAllModeList > MaxAllModeList)
		{
			SelectAllModeList = 1;
		}
		if (isCreatingServerList)
		{
			isCreatingServerList = false;
			Timing.KillCoroutines("CreateServerList");
		}
		ServerListParent.GetComponent<UIScrollView>().ResetPosition();
		Timing.RunCoroutine(CreateServerList(false), "CreateServerList");
	}

	public void LeftSwitch()
	{
		SelectAllModeList--;
		if (SelectAllModeList <= 0)
		{
			SelectAllModeList = MaxAllModeList;
		}
		if (isCreatingServerList)
		{
			isCreatingServerList = false;
			Timing.KillCoroutines("CreateServerList");
		}
		ServerListParent.GetComponent<UIScrollView>().ResetPosition();
		Timing.RunCoroutine(CreateServerList(false), "CreateServerList");
	}
}
