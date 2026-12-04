using System;
using UnityEngine;

public class UIDeathScreen : MonoBehaviour
{
	public UIPanel Panel;

	public UILabel PlayerLabel;

	public UILabel WeaponLabel;

	public UILabel DamageLabel;

	public UILabel HeadshotLabel;

	public UITexture WeaponTexture;

	private vp_Timer.Handle Timer = new vp_Timer.Handle();

	private static UIDeathScreen instance;

	private void Start()
	{
		instance = this;
	}

	public static void Show(DamageInfo damageInfo)
	{
		if (damageInfo.PlayerID == -1 || damageInfo.PlayerID == PhotonNetwork.player.ID)
		{
			return;
		}
		PhotonPlayer attacker = PhotonPlayer.Find(damageInfo.PlayerID);
		string attackerName = attacker != null ? attacker.name : "Player";
		Show(attackerName, damageInfo.Damage, damageInfo.HeadShot, damageInfo.WeaponID, damageInfo.AttackPosition);
	}

	public static void Show(string attackerName, int damage, bool headshot, int weaponId, Vector3 attackPosition)
	{
		Show(attackerName, damage, headshot, weaponId, 0, attackPosition);
	}

	public static void Show(string attackerName, int damage, bool headshot, int weaponId, int skinId, Vector3 attackPosition)
	{
		if (instance == null)
		{
			return;
		}
		if (instance.Timer.Active)
		{
			instance.Timer.Cancel();
			instance.Panel.alpha = 0f;
		}
		TweenAlpha.Begin(instance.Panel.cachedGameObject, 0.2f, 1f);
		instance.PlayerLabel.text = attackerName;
		string distance = string.Empty;
		try
		{
			if (attackPosition != Vector3.zero && PlayerInput.instance != null)
			{
				distance = "  [" + (int)Vector3.Distance(attackPosition, PlayerInput.instance.PlayerTransform.position) + "m]";
			}
		}
		catch (Exception)
		{
		}
		instance.DamageLabel.text = Localization.Get("Damage") + ": " + damage + distance;
		instance.HeadshotLabel.text = headshot ? Localization.Get("Headshot") : string.Empty;
		instance.SetWeaponData(weaponId, skinId);
		vp_Timer.In(3f, () =>
		{
			TweenAlpha.Begin(instance.Panel.cachedGameObject, 0.2f, 0f);
		}, instance.Timer);
	}

	private void SetWeaponData(int weaponId, int skinId)
	{
		try
		{
			WeaponType weapon = WeaponManager.GetWeapon(weaponId);
			WeaponShopData.WeaponSkin weaponSkin = WeaponManager.GetWeaponSkin(weaponId, skinId);
			if (weaponSkin == null)
			{
				weaponSkin = WeaponManager.GetWeaponSkin(weaponId, 0);
			}
			WeaponLabel.text = string.Concat(weapon.WeaponName, " | ", weaponSkin.SkinName);
			WeaponLabel.color = GetWeaponSkinRarityColor(weaponSkin.Rarity);
			WeaponTexture.mainTexture = weaponSkin.Source;
			int index = (int)weapon.WeaponID - 1;
			if (index >= 0 && index < GameSettings.instance.CaseSize.Count)
			{
				WeaponTexture.width = (int)GameSettings.instance.CaseSize[index].x;
				WeaponTexture.height = (int)GameSettings.instance.CaseSize[index].y;
				WeaponTexture.uvRect = GameSettings.instance.CaseUVRect[index];
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("[DeathScreen] weapon " + weaponId + "/" + skinId + ": " + e.Message);
			WeaponLabel.text = string.Empty;
		}
	}

	private Color GetWeaponSkinRarityColor(int rarity)
	{
		switch (rarity)
		{
		case 0:
		case 1:
			return new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue);
		case 2:
			return new Color32(54, 189, byte.MaxValue, byte.MaxValue);
		case 3:
			return new Color32(byte.MaxValue, 0, 0, byte.MaxValue);
		case 4:
			return new Color32(byte.MaxValue, 0, byte.MaxValue, byte.MaxValue);
		default:
			return Color.white;
		}
	}
}
