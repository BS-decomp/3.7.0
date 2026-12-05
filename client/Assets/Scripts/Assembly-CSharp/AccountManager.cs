using System;
using System.Collections.Generic;
using Crypto;
using FreeJSON;
using UnityEngine;

public class AccountManager : MonoBehaviour
{
	public AccountData Data = new AccountData();

	public AccountData DefaultData = new AccountData();

	public static CryptoBool isConnect = false;

	public static bool isLocal = false;

	public static CryptoString AccountID;

	public static CryptoString AccountToken;

	private static AccountManager instance;

	public static string PlayerID
	{
		get
		{
			return AccountConvert.ConvertAccountID(AccountID, true);
		}
	}

	public static string AccountName
	{
		get
		{
			return instance.Data.AccountName;
		}
		set
		{
			instance.Data.AccountName = value;
		}
	}

	private static string AccountParent
	{
		get
		{
			return ((string)AccountID).ToUpper()[0].ToString();
		}
	}

	private void OnApplicationPause(bool pause)
	{
		if (pause)
		{
			SaveLocal();
		}
	}

	private void OnApplicationQuit()
	{
		SaveLocal();
	}

	private void Awake()
	{
		if (instance == null)
		{
			instance = this;
			UnityEngine.Object.DontDestroyOnLoad(base.gameObject);
		}
		else
		{
			UnityEngine.Object.Destroy(base.gameObject);
		}
	}

	public static void Init()
	{
		GameObject gameObject = new GameObject("AccountManager");
		gameObject.AddComponent<AccountManager>();
	}

	public static void ApplyServerProfile(string id, string name, long money, long xp, int level,
		int kills, int deaths, int headshots, long gold)
	{
		if (instance == null)
		{
			Init();
		}
		if (instance == null)
		{
			return;
		}
		if (!string.IsNullOrEmpty(id))
		{
			AccountID = id;
		}
		instance.Data.AccountName = name ?? string.Empty;
		instance.Data.Money = ClampToInt(money);
		instance.Data.XP = ClampToInt(xp);
		instance.Data.Level = Mathf.Clamp(level, 1, 100);
		instance.Data.Kills = Mathf.Max(0, kills);
		instance.Data.Deaths = Mathf.Max(0, deaths);
		instance.Data.Headshot = Mathf.Max(0, headshots);
		instance.Data.Gold = ClampToInt(gold);
		if (isLocal)
		{
			SaveLocal();
		}
		EventManager.Dispatch("AccountUpdate");
	}

	private static int ClampToInt(long value)
	{
		if (value <= 0L) return 0;
		return value >= int.MaxValue ? int.MaxValue : (int)value;
	}

	public static void LoginLocal()
	{
		if (instance == null)
		{
			Init();
		}
		string text = AndroidNativeFunctions.GetAndroidID();
		if (string.IsNullOrEmpty(text))
		{
			text = SystemInfo.deviceUniqueIdentifier;
		}
		if (string.IsNullOrEmpty(text))
		{
			text = "localplayer";
		}
		AccountID = text;
		AccountData accountData = null;
		string text2 = PlayerPrefs.GetString("LocalAccountData", string.Empty);
		if (!string.IsNullOrEmpty(text2))
		{
			try
			{
				accountData = AccountConvert.Deserialize(text2);
			}
			catch (Exception e)
			{
				Debug.LogWarning("[Account] local load failed: " + e);
			}
		}
		if (accountData == null || string.IsNullOrEmpty((string)accountData.AccountName))
		{
			accountData = CreateLocalData();
			accountData.AccountName = "Player" + ((text.Length > 4) ? text.Substring(text.Length - 4) : "0000");
		}
		instance.DefaultData = CreateLocalData();
		instance.Data = accountData;
		isLocal = true;
		isConnect = true;
		SaveLocal();
		Debug.Log("[Account] local id=" + text + " name=" + (string)accountData.AccountName);
	}

	private static AccountData CreateLocalData()
	{
		AccountData accountData = new AccountData();
		accountData.Weapons.Add(new AccountWeapon { ID = 12, Buy = true });
		accountData.Weapons.Add(new AccountWeapon { ID = 4, Buy = true });
		accountData.Weapons.Add(new AccountWeapon { ID = 3, Buy = true });
		accountData.GameVersion = VersionManager.bundleVersion;
		accountData.AndroidID = AndroidNativeFunctions.GetAndroidID();
		return accountData;
	}

	public static void SaveLocal()
	{
		if (!isLocal || instance == null)
		{
			return;
		}
		try
		{
			PlayerPrefs.SetString("LocalAccountData", AccountConvert.Serialize(instance.Data, false));
			PlayerPrefs.Save();
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Account] local save failed: " + e);
		}
	}

	public static void Login(Action<bool> complete, Action<string> failed)
	{
		Login(AccountID, complete, failed);
	}

	public static void Login(string id, Action<bool> complete, Action<string> failed)
	{
		AccountID = id;
		if (string.IsNullOrEmpty(AccountToken))
		{
			AccountToken = new FirebaseToken(AesEncryptor.DecryptString("+mlNKsj7XuPKZwdMClu578HutQtE0ILq4zKYIQCKCl0DbUObj8EMYCPVkvEXnAcejgGyxYwderbeUEIBGzSiGQ==")).CreateToken(AccountID);
		}
		Firebase firebase = new Firebase();
		firebase.Auth = AccountToken;
		firebase.Child("Players").Child("Accounts").Child(AccountParent)
			.Child(AccountID)
			.GetValue((string result) =>
			{
				if (result == "null")
				{
					complete(false);
					isConnect = false;
				}
				else
				{
					instance.DefaultData = AccountConvert.Deserialize(result);
					instance.Data = AccountConvert.Deserialize(result);
					complete(true);
					isConnect = true;
					UpdateLastLogin();
				}
			}, (string error) =>
			{
				firebase = new Firebase();
				firebase.Child("Players").Child("AccountsBans").GetValue(FirebaseParam.Default.OrderByKey().EqualTo(AccountID), (string result) =>
				{
					JsonObject jsonObject = JsonObject.Parse(result);
					if (jsonObject.Length != 0)
					{
						failed(jsonObject.Get<string>(AccountID));
					}
					else
					{
						failed(error);
					}
				}, (string text) =>
				{
					failed(error);
				});
				isConnect = false;
			});
	}

	public static void Register(Action complete, Action<string> failed)
	{
		AccountData accountData = new AccountData();
		accountData.Weapons.Add(new AccountWeapon
		{
			ID = 12,
			Buy = true
		});
		accountData.Weapons.Add(new AccountWeapon
		{
			ID = 4,
			Buy = true
		});
		accountData.Weapons.Add(new AccountWeapon
		{
			ID = 3,
			Buy = true
		});
		accountData.GameVersion = VersionManager.bundleVersion;
		accountData.AndroidID = AndroidNativeFunctions.GetAndroidID();
		Register(accountData, complete, failed);
	}

	public static void Register(AccountData data, Action complete, Action<string> failed)
	{
		string json = AccountConvert.Serialize(data, true);
		Firebase firebase = new Firebase();
		firebase.Auth = AccountToken;
		firebase.Child("Players").Child("Accounts").Child(AccountParent)
			.Child(AccountID)
			.UpdateValue(json, (string result) =>
			{
				instance.DefaultData = AccountConvert.Deserialize(result);
				instance.Data = AccountConvert.Deserialize(result);
				complete();
				isConnect = true;
				UpdateLastLogin();
			}, (string error) =>
			{
				failed(error);
				isConnect = false;
			});
	}

	public static void UpdateName(string newName, Action<string> complete, Action<string> failed)
	{
		if (isLocal)
		{
			instance.Data.AccountName = newName;
			SaveLocal();
			complete(newName);
			return;
		}
		Firebase firebase = new Firebase();
		firebase.Child("Players").Child("LockNames").GetValue((string result) =>
		{
			JsonArray jsonArray = JsonArray.Parse(result);
			bool flag = false;
			for (int i = 0; i < jsonArray.Length; i++)
			{
				if (newName.ToLower().Contains(jsonArray.Get<string>(i)))
				{
					flag = true;
					break;
				}
			}
			if (flag)
			{
				failed("Name already taken");
			}
			else
			{
				JsonObject jsonObject = new JsonObject();
				jsonObject.Add("AccountName", newName);
				firebase = new Firebase();
				firebase.Auth = AccountToken;
				firebase.Child("Players").Child("Accounts").Child(AccountParent)
					.Child(AccountID)
					.UpdateValue(jsonObject.ToString(), (string text) =>
					{
						instance.Data.AccountName = newName;
						complete(newName);
					}, (string error) =>
					{
						failed(error);
					});
			}
		}, (string error) =>
		{
			failed(error);
		});
	}

	public static void UpdateLastLogin()
	{
		if (isLocal)
		{
			return;
		}
		Firebase firebase = new Firebase();
		firebase.Auth = AccountToken;
		JsonObject jsonObject = new JsonObject();
		jsonObject.Add("LastLogin", JsonObject.Parse(Firebase.GetTimeStamp()));
		firebase.Child("Players").Child("Accounts").Child(AccountParent)
			.Child(AccountID)
			.UpdateValue(jsonObject.ToString(), (string result) =>
			{
				long result2 = 0L;
				long.TryParse(JsonObject.Parse(result).Get<string>("LastLogin"), out result2);
				EventManager.Dispatch("ServerTime", result2);
			}, null);
	}

	public static void UpdateDefaultData(Action<bool> complete, Action<string> failed)
	{
		JsonObject jsonObject = AccountConvert.CompareDefaultValue(instance.DefaultData, instance.Data);
		if (jsonObject.Length != 0)
		{
			AccountData data = AccountConvert.Copy(instance.Data);
			Firebase firebase = new Firebase();
			firebase.Auth = AccountToken;
			firebase.Child("Players").Child("Accounts").Child(AccountParent)
				.Child(AccountID)
				.UpdateValue(jsonObject.ToString(), (string result) =>
				{
					AccountConvert.CopyDefaultValue(data, instance.DefaultData);
					if (complete != null)
					{
						complete(true);
					}
				}, (string error) =>
				{
					if (failed != null)
					{
						failed(error);
					}
				});
		}
		else if (complete != null)
		{
			complete(false);
		}
	}

	public static void UpdateWeaponsData(Action<bool> complete, Action<string> failed)
	{
		JsonObject jsonObject = AccountConvert.CompareWeaponValue(instance.DefaultData, instance.Data);
		if (jsonObject.Length != 0)
		{
			AccountData data = AccountConvert.Copy(instance.Data);
			Firebase firebase = new Firebase();
			firebase.Auth = AccountToken;
			firebase.Child("Players").Child("Accounts").Child(AccountParent)
				.Child(AccountID)
				.Child("Weapons")
				.UpdateValue(jsonObject.Get<string>("Weapons"), (string result) =>
				{
					AccountConvert.CopyWeaponsValue(data, instance.DefaultData);
					if (complete != null)
					{
						complete(true);
					}
				}, (string error) =>
				{
					if (failed != null)
					{
						failed(error);
					}
				});
		}
		else if (complete != null)
		{
			complete(false);
		}
	}

	public static void SetMoney(int money)
	{
		SetMoney(money, false, null, null);
	}

	public static void SetMoney(int money, bool update)
	{
		SetMoney(money, update, null, null);
	}

	public static void SetMoney(int money, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.Money = money;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static void SetMoney1(int money)
	{
		SetMoney1(money, false, null, null);
	}

	public static void SetMoney1(int money, bool update)
	{
		SetMoney1(money, update, null, null);
	}

	public static void SetMoney1(int money, bool update, Action<bool> complete, Action<string> failed)
	{
		SetMoney(GetMoney() + money, update, complete, failed);
	}

	public static int GetMoney()
	{
		return instance.Data.Money;
	}

	public static void SetGold(int gold)
	{
		SetGold(gold, false, null, null);
	}

	public static void SetGold(int gold, bool update)
	{
		SetGold(gold, update, null, null);
	}

	public static void SetGold(int gold, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.Gold = gold;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static void SetGold1(int gold)
	{
		SetGold1(gold, false, null, null);
	}

	public static void SetGold1(int gold, bool update)
	{
		SetGold1(gold, update, null, null);
	}

	public static void SetGold1(int gold, bool update, Action<bool> complete, Action<string> failed)
	{
		SetGold(GetGold() + gold, update, complete, failed);
	}

	public static int GetGold()
	{
		return instance.Data.Gold;
	}

	public static void SetXP(int xp)
	{
		SetXP(xp, false, null, null);
	}

	public static void SetXP(int xp, bool update)
	{
		SetXP(xp, update, null, null);
	}

	public static void SetXP(int xp, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.XP = xp;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static void SetXP1(int xp)
	{
		int level = GetLevel();
		int num = GetXP() + xp;
		int maxXP = GetMaxXP();
		if (num >= maxXP)
		{
			if (level == 100)
			{
				num = maxXP;
				maxXP = 150 + 150 * level;
			}
			else
			{
				level++;
				num -= maxXP;
				num = Mathf.Max(num, 0);
				maxXP = 150 + 150 * level;
				SetLevel(level);
				if (LevelManager.GetSceneName() == "Menu")
				{
					UIToast.Show(Localization.Get("New Level") + " " + level);
					SetMoney1(150);
					SetGold1(5);
					AchievementsManager.UpdateLevel();
				}
			}
		}
		SetXP(num);
	}

	public static int GetXP()
	{
		if (GetLevel() == 100)
		{
			return GetMaxXP();
		}
		return instance.Data.XP;
	}

	public static int GetMaxXP()
	{
		return 150 + 150 * GetLevel();
	}

	public static void SetLevel(int level)
	{
		SetLevel(level, false, null, null);
	}

	public static void SetLevel(int level, bool update)
	{
		SetLevel(level, update, null, null);
	}

	public static void SetLevel(int level, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.Level = level;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static int GetLevel()
	{
		return instance.Data.Level;
	}

	public static void SetOpenCase(int count)
	{
		SetOpenCase(count, false, null, null);
	}

	public static void SetOpenCase(int count, bool update)
	{
		SetOpenCase(count, update, null, null);
	}

	public static void SetOpenCase(int count, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.OpenCase = count;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static void SetOpenCase1()
	{
		SetOpenCase1(false, null, null);
	}

	public static void SetOpenCase1(bool update)
	{
		SetOpenCase1(update, null, null);
	}

	public static void SetOpenCase1(bool update, Action<bool> complete, Action<string> failed)
	{
		SetOpenCase(GetOpenCase() + 1, update, complete, failed);
	}

	public static int GetOpenCase()
	{
		return instance.Data.OpenCase;
	}

	public static void SetInAppPurchase(string purchase)
	{
		SetInAppPurchase(purchase, false, null, null);
	}

	public static void SetInAppPurchase(string purchase, bool update)
	{
		SetInAppPurchase(purchase, update, null, null);
	}

	public static void SetInAppPurchase(string purchase, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.InAppPurchase.Add(purchase);
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static List<string> GetInAppPurchase()
	{
		List<string> list = new List<string>();
		for (int i = 0; i < instance.Data.InAppPurchase.Count; i++)
		{
			list.Add(instance.Data.InAppPurchase[i]);
		}
		return list;
	}

	public static void SetDeaths(int deaths)
	{
		SetDeaths(deaths, false, null, null);
	}

	public static void SetDeaths(int deaths, bool update)
	{
		SetDeaths(deaths, update, null, null);
	}

	public static void SetDeaths(int deaths, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.Deaths = deaths;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static void SetDeaths1(int deaths)
	{
		SetDeaths1(deaths, false, null, null);
	}

	public static void SetDeaths1(int deaths, bool update)
	{
		SetDeaths1(deaths, update, null, null);
	}

	public static void SetDeaths1(int deaths, bool update, Action<bool> complete, Action<string> failed)
	{
		SetDeaths(GetDeaths() + deaths, update, complete, failed);
	}

	public static int GetDeaths()
	{
		return instance.Data.Deaths;
	}

	public static void SetKills(int kills)
	{
		SetKills(kills, false, null, null);
	}

	public static void SetKills(int kills, bool update)
	{
		SetKills(kills, update, null, null);
	}

	public static void SetKills(int kills, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.Kills = kills;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static void SetKills1(int kills)
	{
		SetKills1(kills, false, null, null);
	}

	public static void SetKills1(int kills, bool update)
	{
		SetKills1(kills, update, null, null);
	}

	public static void SetKills1(int kills, bool update, Action<bool> complete, Action<string> failed)
	{
		SetKills(GetKills() + kills, update, complete, failed);
	}

	public static int GetKills()
	{
		return instance.Data.Kills;
	}

	public static void SetHeadshot(int headshot)
	{
		SetHeadshot(headshot, false, null, null);
	}

	public static void SetHeadshot(int headshot, bool update)
	{
		SetHeadshot(headshot, update, null, null);
	}

	public static void SetHeadshot(int headshot, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.Headshot = headshot;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static void SetHeadshot1(int headshot)
	{
		SetHeadshot1(headshot, false, null, null);
	}

	public static void SetHeadshot1(int headshot, bool update)
	{
		SetHeadshot1(headshot, update, null, null);
	}

	public static void SetHeadshot1(int headshot, bool update, Action<bool> complete, Action<string> failed)
	{
		SetHeadshot(GetHeadshot() + headshot, update, complete, failed);
	}

	public static int GetHeadshot()
	{
		return instance.Data.Headshot;
	}

	public static void SetWeaponSelected(WeaponTypeList weaponType, int weaponID)
	{
		SetWeaponSelected(weaponType, weaponID, false, null, null);
	}

	public static void SetWeaponSelected(WeaponTypeList weaponType, int weaponID, bool update)
	{
		SetWeaponSelected(weaponType, weaponID, update, null, null);
	}

	public static void SetWeaponSelected(WeaponTypeList weaponType, int weaponID, bool update, Action<bool> complete, Action<string> failed)
	{
		switch (weaponType)
		{
		case WeaponTypeList.Knife:
			instance.Data.SelectedKnife = weaponID;
			break;
		case WeaponTypeList.Pistol:
			instance.Data.SelectedPistol = weaponID;
			break;
		case WeaponTypeList.Rifle:
			instance.Data.SelectedRifle = weaponID;
			break;
		}
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static int GetWeaponSelected(WeaponTypeList weaponType)
	{
		switch (weaponType)
		{
		case WeaponTypeList.Knife:
			return instance.Data.SelectedKnife;
		case WeaponTypeList.Pistol:
			return instance.Data.SelectedPistol;
		case WeaponTypeList.Rifle:
			return instance.Data.SelectedRifle;
		default:
			return 0;
		}
	}

	public static void SetPlayerSkinSelected(int id)
	{
		SetPlayerSkinSelected(id, false, null, null);
	}

	public static void SetPlayerSkinSelected(int id, bool update)
	{
		SetPlayerSkinSelected(id, update, null, null);
	}

	public static void SetPlayerSkinSelected(int id, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.SelectedPlayerSkin = id;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static int GetPlayerSkinSelected()
	{
		return instance.Data.SelectedPlayerSkin;
	}

	public static void SetPlayerSkin(int id)
	{
		SetPlayerSkin(id, false, null, null);
	}

	public static void SetPlayerSkin(int id, bool update)
	{
		SetPlayerSkin(id, update, null, null);
	}

	public static void SetPlayerSkin(int id, bool update, Action<bool> complete, Action<string> failed)
	{
		if (!GetPlayerSkin(id))
		{
			instance.Data.PlayerSkins.Add(id);
			if (update)
			{
				UpdateDefaultData(complete, failed);
			}
		}
	}

	public static bool GetPlayerSkin(int id)
	{
		if (id == 0)
		{
			return true;
		}
		return instance.Data.PlayerSkins.Contains(id);
	}

	public static void SetWeapon(int id)
	{
		SetWeapon(id, false, null, null);
	}

	public static void SetWeapon(int id, bool update)
	{
		SetWeapon(id, update, null, null);
	}

	public static void SetWeapon(int id, bool update, Action<bool> complete, Action<string> failed)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				instance.Data.Weapons[i].Buy = true;
				if (update)
				{
					UpdateWeaponsData(complete, failed);
				}
				break;
			}
		}
	}

	public static bool GetWeapon(int id)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				return instance.Data.Weapons[i].Buy;
			}
		}
		return false;
	}

	public static void SetWeaponUpgrade(int id)
	{
		SetWeaponUpgrade(id, false, null, null);
	}

	public static void SetWeaponUpgrade(int id, bool update)
	{
		SetWeaponUpgrade(id, update, null, null);
	}

	public static void SetWeaponUpgrade(int id, bool update, Action<bool> complete, Action<string> failed)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				AccountWeapon accountWeapon = instance.Data.Weapons[i];
				accountWeapon.Upgrade = (int)accountWeapon.Upgrade + 1;
				if (update)
				{
					UpdateWeaponsData(complete, failed);
				}
				break;
			}
		}
	}

	public static int GetWeaponUpgrade(int id)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				return instance.Data.Weapons[i].Upgrade;
			}
		}
		return 0;
	}

	public static void SetWeaponSkin(int id, int skin)
	{
		SetWeaponSkin(id, skin, false, null, null);
	}

	public static void SetWeaponSkin(int id, int skin, bool update)
	{
		SetWeaponSkin(id, skin, update, null, null);
	}

	public static void SetWeaponSkin(int id, int skin, bool update, Action<bool> complete, Action<string> failed)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID != id)
			{
				continue;
			}
			if (!instance.Data.Weapons[i].Skins.Contains(skin))
			{
				instance.Data.Weapons[i].Skins.Add(skin);
				if (update)
				{
					UpdateWeaponsData(complete, failed);
				}
			}
			break;
		}
	}

	public static bool GetWeaponSkin(int id, int skin)
	{
		if (skin == 0)
		{
			return true;
		}
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				return instance.Data.Weapons[i].Skins.Contains(skin);
			}
		}
		return false;
	}

	public static void SetWeaponSkinSelected(int id, int skin)
	{
		SetWeaponSkinSelected(id, skin, false, null, null);
	}

	public static void SetWeaponSkinSelected(int id, int skin, bool update)
	{
		SetWeaponSkinSelected(id, skin, update, null, null);
	}

	public static void SetWeaponSkinSelected(int id, int skin, bool update, Action<bool> complete, Action<string> failed)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				instance.Data.Weapons[i].SelectedSkin = skin;
				if (update)
				{
					UpdateWeaponsData(complete, failed);
				}
				break;
			}
		}
	}

	public static int GetWeaponSkinSelected(int id)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				return instance.Data.Weapons[i].SelectedSkin;
			}
		}
		return 0;
	}

	public static void SetFireStat(int id, int skin)
	{
		SetFireStat(id, skin, false, null, null);
	}

	public static void SetFireStat(int id, int skin, bool update)
	{
		SetFireStat(id, skin, update, null, null);
	}

	public static void SetFireStat(int id, int skin, bool update, Action<bool> complete, Action<string> failed)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID != id)
			{
				continue;
			}
			if (instance.Data.Weapons[i].FireStats.Count > skin)
			{
				if ((int)instance.Data.Weapons[i].FireStats[skin] < 0)
				{
					instance.Data.Weapons[i].FireStats[skin] = 0;
				}
			}
			else
			{
				for (int j = instance.Data.Weapons[i].FireStats.Count - 1; j < skin; j++)
				{
					instance.Data.Weapons[i].FireStats.Add(-1);
				}
				instance.Data.Weapons[i].FireStats[instance.Data.Weapons[i].FireStats.Count - 1] = 0;
			}
			if (update)
			{
				UpdateWeaponsData(complete, failed);
			}
			break;
		}
	}

	public static bool GetFireStat(int id, int skin)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				if (instance.Data.Weapons[i].FireStats.Count > skin && (int)instance.Data.Weapons[i].FireStats[skin] != -1)
				{
					return true;
				}
				return false;
			}
		}
		return false;
	}

	public static void SetFireStatCounter(int id, int skin, int value)
	{
		SetFireStatCounter(id, skin, value, false, null, null);
	}

	public static void SetFireStatCounter(int id, int skin, int value, bool update)
	{
		SetFireStatCounter(id, skin, value, update, null, null);
	}

	public static void SetFireStatCounter(int id, int skin, int value, bool update, Action<bool> complete, Action<string> failed)
	{
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID != id)
			{
				continue;
			}
			if (instance.Data.Weapons[i].FireStats.Count > skin)
			{
				instance.Data.Weapons[i].FireStats[skin] = value;
			}
			else
			{
				for (int j = instance.Data.Weapons[i].FireStats.Count - 1; j < skin; j++)
				{
					instance.Data.Weapons[i].FireStats.Add(-1);
				}
				instance.Data.Weapons[i].FireStats[instance.Data.Weapons[i].FireStats.Count - 1] = value;
			}
			if (update)
			{
				UpdateWeaponsData(complete, failed);
			}
			break;
		}
	}

	public static int GetFireStatCounter(int id, int skin)
	{
		if (skin == 0)
		{
			return -1;
		}
		for (int i = 0; i < instance.Data.Weapons.Count; i++)
		{
			if ((int)instance.Data.Weapons[i].ID == id)
			{
				if (instance.Data.Weapons[i].FireStats.Count > skin)
				{
					return instance.Data.Weapons[i].FireStats[skin];
				}
				return -1;
			}
		}
		return -1;
	}

	public static void SetClan(string clan)
	{
		SetClan(clan, false, null, null);
	}

	public static void SetClan(string clan, bool update)
	{
		SetClan(clan, update, null, null);
	}

	public static void SetClan(string clan, bool update, Action<bool> complete, Action<string> failed)
	{
		instance.Data.Clan = clan;
		if (update)
		{
			UpdateDefaultData(complete, failed);
		}
	}

	public static string GetClan()
	{
		return instance.Data.Clan;
	}
}
