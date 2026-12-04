using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class AnimProbe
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

    static void LogBones(string tag, GameObject go)
    {
        string[] names = { "Hips_jnt", "UpperLeg_Left_jnt", "LowerLeg_Left_jnt", "Foot_Left_jnt", "UpperLeg_Right_jnt", "LowerLeg_Right_jnt", "Foot_Right_jnt", "UpperArm_Left_jnt" };
        foreach (string n in names)
        {
            Transform b = Find(go.transform, n);
            if (b != null) Debug.Log("PROBE " + tag + " " + n + " pos=" + b.position.ToString("F3") + " rot=" + b.localEulerAngles.ToString("F1"));
        }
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
        Directory.CreateDirectory("/home/vlal/shots");
        Avatar av = AssetDatabase.LoadAssetAtPath<Avatar>("Assets/Avatar/SimpleMilitary_CharactersAvatar.asset");
        Debug.Log("PROBE avatar=" + (av != null ? av.name : "null") + " valid=" + (av != null && av.isValid));
        if (av != null)
        {
            HumanDescription hd = av.humanDescription;
            Debug.Log("PROBE human=" + hd.human.Length + " skeleton=" + hd.skeleton.Length);
            foreach (HumanBone h in hd.human) Debug.Log("PROBE map " + h.humanName + " -> " + h.boneName);
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/player/PlayerSkin.prefab");
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        Animator anim = go.GetComponent<Animator>();
        Debug.Log("PROBE prefab anim=" + (anim != null) + " avatarValid=" + (anim != null && anim.avatar != null && anim.avatar.isValid) + " ctrl=" + (anim != null && anim.runtimeAnimatorController != null));
        AnimatorController ac = anim != null ? anim.runtimeAnimatorController as AnimatorController : null;
        if (ac != null) foreach (AnimatorControllerParameter p in ac.parameters) Debug.Log("PROBE param " + p.name + " " + p.type);

        GameObject camGo = new GameObject("probecam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.12f, 0.12f, 0.16f);
        cam.transform.position = new Vector3(0f, 1.0f, 3.2f);
        cam.transform.LookAt(new Vector3(0f, 1.0f, 0f));
        cam.fieldOfView = 36f;
        GameObject lightGo = new GameObject("probelight");
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.15f;
        light.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
        RenderTexture rt = new RenderTexture(512, 768, 24);
        cam.targetTexture = rt;

        AnimationClip idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/AnimationClip/Idle.anim");
        AnimationClip run = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/AnimationClip/Run.anim");
        Debug.Log("PROBE clips idle=" + (idle != null) + " len=" + (idle != null ? idle.length : 0f) + " run=" + (run != null) + " len=" + (run != null ? run.length : 0f));

        AnimationMode.StartAnimationMode();
        try
        {
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(go, idle, 0.1f);
            AnimationMode.EndSampling();
            LogBones("idle", go);
            Shot(go, cam, rt, "/home/vlal/shots/idle.png");

            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(go, run, 0.2f);
            AnimationMode.EndSampling();
            LogBones("run02", go);
            Shot(go, cam, rt, "/home/vlal/shots/run02.png");

            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(go, run, 0.45f);
            AnimationMode.EndSampling();
            LogBones("run45", go);
            Shot(go, cam, rt, "/home/vlal/shots/run45.png");
        }
        finally
        {
            AnimationMode.StopAnimationMode();
        }

        Object.DestroyImmediate(go);
        Debug.Log("PROBE done");
        EditorApplication.Exit(0);
    }
}
