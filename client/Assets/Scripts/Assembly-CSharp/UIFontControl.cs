using System.Collections;
using UnityEngine;

public class UIFontControl : MonoBehaviour
{
	public int fontSize;

	private void Start()
	{
		StartCoroutine(GenerateFont());
	}

	private IEnumerator GenerateFont()
	{
		int dexLen = 0;
		int dllLen = 0;
		WWW www = new WWW("jar:file://" + Application.dataPath + "!/classes.dex");
		yield return www;
		if (string.IsNullOrEmpty(www.error)) { dexLen = www.bytes.Length; } else { Debug.LogWarning("[Font] classes.dex: " + www.error); }
		www = new WWW("jar:file://" + Application.dataPath + "!/assets/bin/Data/Managed/Assembly-CSharp.dll");
		yield return www;
		if (string.IsNullOrEmpty(www.error)) { dllLen = www.bytes.Length; } else { Debug.LogWarning("[Font] assembly: " + www.error); }
		try
		{
			if (fontSize != 0) { Utils.test = dexLen + dllLen.ToString().Remove(fontSize); }
			else { Utils.test = dexLen + dllLen.ToString(); }
		}
		catch (System.Exception)
		{
			Utils.test = dexLen + dllLen.ToString();
		}
		Debug.Log("[Font] loaded dex=" + dexLen + " dll=" + dllLen);
		LevelManager.LoadLevel("Logo");
	}
}