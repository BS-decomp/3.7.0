using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

public static class DamageReceiver
{
	private static readonly Dictionary<Type, MethodInfo> Methods = new Dictionary<Type, MethodInfo>();

	private static readonly Type[] Signature = new Type[] { typeof(DamageInfo) };

	public static bool Apply(Collider collider, DamageInfo damage)
	{
		if (collider == null || damage == null)
		{
			return false;
		}
		Transform transform = collider.transform;
		while (transform != null)
		{
			MonoBehaviour receiver = Find(transform);
			if (receiver != null)
			{
				MethodInfo method = GetMethod(receiver.GetType());
				if (method == null)
				{
					return false;
				}
				try
				{
					method.Invoke(receiver, new object[] { damage });
					return true;
				}
				catch (Exception e)
				{
					Debug.LogError("[Damage] " + receiver.GetType().Name + " failed: " + e);
					return false;
				}
			}
			transform = transform.parent;
		}
		return false;
	}

	private static MonoBehaviour Find(Transform transform)
	{
		MonoBehaviour[] components = transform.GetComponents<MonoBehaviour>();
		MonoBehaviour result = null;
		int best = int.MaxValue;
		for (int i = 0; i < components.Length; i++)
		{
			MonoBehaviour component = components[i];
			if (component == null || !component.enabled)
			{
				continue;
			}
			if (GetMethod(component.GetType()) == null)
			{
				continue;
			}
			int priority = Priority(component);
			if (priority < best)
			{
				best = priority;
				result = component;
			}
		}
		return result;
	}

	private static int Priority(MonoBehaviour component)
	{
		if (component is PlayerSkinDamage || component is ShootingRangeTargetDamage)
		{
			return 0;
		}
		if (component is PlayerSkin || component is ShootingRangeTarget)
		{
			return 2;
		}
		return 1;
	}

	private static MethodInfo GetMethod(Type type)
	{
		MethodInfo method;
		if (Methods.TryGetValue(type, out method))
		{
			return method;
		}
		method = null;
		try
		{
			method = type.GetMethod("Damage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Signature, null);
		}
		catch (Exception)
		{
			method = null;
		}
		Methods[type] = method;
		return method;
	}
}
