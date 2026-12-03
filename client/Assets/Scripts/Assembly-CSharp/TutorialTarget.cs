using DG.Tweening;
using UnityEngine;
using UnityEngine.Events;

public class TutorialTarget : MonoBehaviour
{
	public Vector3 DefaultPosition;

	public Vector3 ActivePosition;

	public float Duration = 1f;

	public UnityEvent DamageCallback;

	private bool Activated;

	private void Awake()
	{
		Debug.Log("[Target] " + base.name + " tag before=" + base.tag);
		if (base.tag != "DamageObject")
		{
			try
			{
				base.gameObject.tag = "DamageObject";
				Debug.Log("[Target] " + base.name + " tag fixed=" + base.tag);
			}
			catch (System.Exception e)
			{
				Debug.LogWarning("[Target] tag fix failed: " + e);
			}
		}
	}

	public void SetActive(bool active)
	{
		Debug.Log("[Target] " + base.name + " setActive=" + active);
		Activated = active;
		Vector3 endValue = ((!Activated) ? DefaultPosition : ActivePosition);
		base.transform.DOLocalRotate(endValue, Duration);
	}

	public bool GetActive()
	{
		return Activated;
	}

	private void Damage(DamageInfo damageInfo)
	{
		Debug.Log("[Target] " + base.name + " damage activated=" + Activated + " dmg=" + damageInfo.Damage);
		if (Activated)
		{
			DamageCallback.Invoke();
		}
	}
}
