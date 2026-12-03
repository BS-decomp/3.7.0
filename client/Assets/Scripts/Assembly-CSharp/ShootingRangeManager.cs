using System.Collections;
using UnityEngine;

public class ShootingRangeManager : MonoBehaviour
{
	public Transform Spawn;

	public GameObject ChatButton;

	public GameObject StatsButton;

	public static bool ShowDamage;

	private void Start()
	{
		Debug.Log("[Range] start offline=" + PhotonNetwork.offlineMode + " room=" + ((PhotonNetwork.room == null) ? "null" : PhotonNetwork.room.name) + " scene=" + Application.loadedLevelName + " timescale=" + Time.timeScale);
		try
		{
			CameraManager.ActiveStaticCamera();
			Debug.Log("[Range] static camera ok");
		}
		catch (System.Exception e)
		{
			Debug.LogError("[Range] static camera failed: " + e);
		}
		StartCoroutine(InitRoutine());
	}

	private IEnumerator InitRoutine()
	{
		yield return new WaitForSecondsRealtime(0.05f);
		ControllerManager controller = null;
		float wait = 0f;
		while (wait < 3f)
		{
			try
			{
				controller = GameManager.GetController();
			}
			catch (System.Exception)
			{
				controller = null;
			}
			if (controller != null)
			{
				break;
			}
			wait += Time.unscaledDeltaTime;
			yield return null;
		}
		Debug.Log("[Range] controller wait=" + wait.ToString("0.00") + " ok=" + (controller != null));
		if (controller == null)
		{
			GameObject gameObject = PhotonNetwork.Instantiate("Player/ControllerManager", Vector3.zero, Quaternion.identity, 0);
			Debug.Log("[Range] fallback instantiate=" + ((gameObject == null) ? "null" : gameObject.name));
			if (gameObject != null)
			{
				controller = gameObject.GetComponent<ControllerManager>();
				if (GameManager.Instance != null && controller != null)
				{
					GameManager.Instance.Controller = controller;
				}
			}
		}
		if (controller == null)
		{
			Debug.LogError("[Range] controller is null, cannot spawn");
			yield break;
		}
		try
		{
			ShowDamage = Settings.ShowDamage;
			UIPanelManager.ShowPanel("Display");
			InputManager.Init();
			WeaponManager.Init();
			CreatePlayer(controller);
			UISelectWeapon.AllWeapons = true;
			UISelectWeapon.SelectedUpdateWeaponManager = true;
			UIGameManager.SetActiveScore(false, 0);
			ChatButton.SetActive(false);
			StatsButton.SetActive(false);
			Debug.Log("[Range] player spawned pos=" + Spawn.position + " cameras=" + Object.FindObjectsOfType<Camera>().Length);
		}
		catch (System.Exception e)
		{
			Debug.LogError("[Range] failed: " + e);
		}
	}

	private void CreatePlayer(ControllerManager controller)
	{
		PlayerInput playerInput = controller.PlayerInput;
		playerInput.SetHealth(0);
		CameraManager.DeactiveAll();
		controller.ActivePlayer(Spawn.position, Spawn.eulerAngles);
		playerInput.PlayerWeapon.UpdateWeaponAll(WeaponTypeList.Rifle);
		Debug.Log("[Range] ActivePlayer done");
	}
}
