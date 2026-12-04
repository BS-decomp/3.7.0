using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class AnimPlayTest
{
    static GameObject go;
    static Animator anim;
    static Camera cam;
    static RenderTexture rt;
    static int frame;

    static double began;

    public static void Run()
    {
        Directory.CreateDirectory("/home/vlal/shots3");
        PlayerSettings.runInBackground = true;
        EditorApplication.playModeStateChanged += st => Debug.Log("PLAYTEST state " + st);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        began = EditorApplication.timeSinceStartup;
        EditorApplication.isPlaying = true;
        EditorApplication.update += Tick;
    }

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

    static void Setup()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/player/PlayerSkin.prefab");
        go = Object.Instantiate(prefab);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        anim = go.GetComponent<Animator>();
        anim.applyRootMotion = false;
        foreach (MonoBehaviour mb in go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;

        GameObject camGo = new GameObject("testcam");
        cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.12f, 0.12f, 0.16f);
        cam.orthographic = true;
        cam.orthographicSize = 0.55f;
        cam.transform.position = new Vector3(0f, 0.42f, 2f);
        cam.transform.LookAt(new Vector3(0f, 0.42f, 0f));
        cam.targetTexture = rt = new RenderTexture(480, 640, 24);
        GameObject lightGo = new GameObject("testlight");
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.15f;
        light.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
        Debug.Log("PLAYTEST setup anim=" + (anim != null) + " human=" + (anim.avatar != null && anim.avatar.isHuman) + " ctrl=" + (anim.runtimeAnimatorController != null));
    }

    static void Legs(string tag)
    {
        AnimatorStateInfo si = anim.GetCurrentAnimatorStateInfo(0);
        string s = "PLAYTEST " + tag + " frame=" + frame + " run=" + si.IsName("Run") + " idle=" + si.IsName("Idle") + " norm=" + si.normalizedTime.ToString("F2") + " move=" + anim.GetFloat("Move").ToString("F2");
        foreach (string n in new[] { "UpperLeg_Left_jnt", "LowerLeg_Left_jnt", "UpperLeg_Right_jnt", "LowerLeg_Right_jnt" })
        {
            Transform b = Find(go.transform, n);
            if (b != null) s += " | " + n + " " + b.localEulerAngles.ToString("F1");
        }
        Debug.Log(s);
    }

    static void Shot(string tag)
    {
        Legs(tag);
        cam.Render();
        RenderTexture.active = rt;
        Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes("/home/vlal/shots3/" + tag + ".png", tex.EncodeToPNG());
        Object.Destroy(tex);
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup - began > 150.0)
        {
            Debug.LogError("PLAYTEST watchdog timeout playing=" + EditorApplication.isPlaying + " frame=" + frame);
            EditorApplication.Exit(2);
            return;
        }
        if (!EditorApplication.isPlaying) return;
        if (go == null) { Setup(); return; }
        frame++;
        if (frame == 20) Shot("a_idle");
        if (frame == 40) { anim.SetFloat("Move", 1f); Shot("b_walkstart"); }
        if (frame == 55) Shot("c_run1");
        if (frame == 70) Shot("d_run2");
        if (frame == 85) { anim.SetInteger("Weapon", 3); Shot("e_rifle"); }
        if (frame == 100)
        {
            Debug.Log("PLAYTEST done");
            EditorApplication.Exit(0);
        }
    }
}
