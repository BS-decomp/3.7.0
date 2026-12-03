using System.Collections.Generic;
using CodeStage.AntiCheat.ObscuredTypes;
using UnityEngine;

public class ShootingRangeFreeFire : MonoBehaviour
{
	public List<ShootingRangeTarget> Targets;

	private List<ShootingRangeTarget> ActivateTarget = new List<ShootingRangeTarget>();

	private List<ShootingRangeTarget> DeactiveTarget = new List<ShootingRangeTarget>();

	public int MaxTargets = 5;

	public ObscuredInt Score;

	private bool Activated;

	private void Start()
	{
		Debug.Log("[RangeFreeFire] targets=" + Targets.Count + " max=" + MaxTargets);
		for (int i = 0; i < Targets.Count; i++)
		{
			DeactiveTarget.Add(Targets[i]);
		}
		SetActive(true);
	}

	private void SetActive(bool active)
	{
		if (Activated == active)
		{
			return;
		}
		Activated = !Activated;
		if (Activated)
		{
			int count = Mathf.Min(MaxTargets, DeactiveTarget.Count);
			for (int i = 0; i < count; i++)
			{
				ShootingRangeTarget shootingRangeTarget = DeactiveTarget[Random.Range(0, DeactiveTarget.Count)];
				shootingRangeTarget.SetActive(true);
				DeactiveTarget.Remove(shootingRangeTarget);
				ActivateTarget.Add(shootingRangeTarget);
			}
		}
		else
		{
			ActivateTarget.Clear();
			DeactiveTarget.Clear();
			for (int j = 0; j < Targets.Count; j++)
			{
				Targets[j].SetActive(false);
				DeactiveTarget.Add(Targets[j]);
			}
		}
	}

	public void DeadTarget(ShootingRangeTarget target)
	{
		if (DeactiveTarget.Count == 0)
		{
			Debug.LogWarning("[RangeFreeFire] no deactive targets");
			return;
		}
		ShootingRangeTarget shootingRangeTarget = DeactiveTarget[Random.Range(0, DeactiveTarget.Count)];
		shootingRangeTarget.SetActive(true);
		DeactiveTarget.Remove(shootingRangeTarget);
		ActivateTarget.Add(shootingRangeTarget);
		if (ActivateTarget.Contains(target))
		{
			ActivateTarget.Remove(target);
			DeactiveTarget.Add(target);
		}
	}
}
