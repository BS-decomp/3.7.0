using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class AnimProbe2
{
    static Transform Find(Transform t, string n)
    {
        if (t.name == n) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform r = Find(t.GetChild(i), n);
            if (r != null) return r;
        }
        return null;
    }

    static void Legs(string tag, GameObject go, Animator a)
    {
        AnimatorStateInfo si = a.GetCurrentAnimatorStateInfo(0);
        var ci = a.GetCurrentAnimatorClipInfo(0);
        string clips = "";
        foreach (var c in ci) clips += c.clip.name + ":" + c.weight.ToString("F2") + " ";
        string s = "PROBE2 " + tag + " state=" + si.shortNameHash + " len=" + si.length.ToString("F2") + " norm=" + si.normalizedTime.ToString("F2") + " move=" + a.GetFloat("Move").ToString("F2") + " clips=" + clips;
        foreach (string n in new[] { "UpperLeg_Left_jnt", "LowerLeg_Left_jnt", "UpperLeg_Right_jnt", "LowerLeg_Right_jnt" })
        {
            Transform b = Find(go.transform, n);
            if (b != null) s += " | " + n + " " + b.localEulerAngles.ToString("F1");
        }
        Debug.Log(s);
    }

    static void Shot(GameObject go, Camera cam, RenderTexture rt, string path)
    {
        cam.Render();
        RenderTexture.active = rt;
        Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
    }

    public static void Run()
    {
        Directory.CreateDirectory("/home/vlal/shots2");
        Avatar av = AssetDatabase.LoadAssetAtPath<Avatar>("Assets/Avatar/SimpleMilitary_CharactersAvatar.asset");
        Debug.Log("PROBE2 avatar human=" + (av != null && av.isHuman) + " valid=" + (av != null && av.isValid) + " hd=" + (av != null ? av.humanDescription.human.Length : -1));

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/player/PlayerSkin.prefab");
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        Animator anim = go.GetComponent<Animator>();
        anim.applyRootMotion = false;
        Debug.Log("PROBE2 anim avatarHuman=" + (anim.avatar != null && anim.avatar.isHuman) + " ctrl=" + (anim.runtimeAnimatorController != null) + " layers=" + anim.layerCount);

        GameObject camGo = new GameObject("probecam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.12f, 0.12f, 0.16f);
        cam.orthographic = true;
        cam.orthographicSize = 0.5f;
        cam.transform.position = new Vector3(0f, 0.42f, 2f);
        cam.transform.LookAt(new Vector3(0f, 0.42f, 0f));
        GameObject lightGo = new GameObject("probelight");
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.15f;
        light.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
        RenderTexture rt = new RenderTexture(480, 640, 24);
        cam.targetTexture = rt;

        anim.Rebind();
        anim.Play("Idle", 0, 0f);
        anim.Update(0.2f);
        Legs("idle", go, anim);
        Shot(go, cam, rt, "/home/vlal/shots2/a_idle.png");

        anim.SetFloat("Move", 1f);
        for (int i = 0; i < 10; i++)
        {
            anim.Update(0.08f);
            Legs("run" + i, go, anim);
            if (i == 2) Shot(go, cam, rt, "/home/vlal/shots2/b_run.png");
            if (i == 5) Shot(go, cam, rt, "/home/vlal/shots2/c_run.png");
        }

        anim.SetInteger("Weapon", 3);
        anim.Update(0.1f);
        Legs("rifle", go, anim);
        cam.transform.position = new Vector3(1.6f, 0.42f, 1.2f);
        cam.transform.LookAt(new Vector3(0f, 0.42f, 0f));
        Shot(go, cam, rt, "/home/vlal/shots2/d_rifle_side.png");

        Object.DestroyImmediate(go);
        Debug.Log("PROBE2 done");
        EditorApplication.Exit(0);
    }
}
