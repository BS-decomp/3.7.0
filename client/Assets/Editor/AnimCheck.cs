using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class AnimCheck
{
    public static void Run()
    {
        foreach (string path in new[] { "Assets/AnimatorController/MenuController.controller", "Assets/AnimatorController/PlayerController.controller" })
        {
            AnimatorController c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (c == null) { Debug.Log("ANIMCHECK missing " + path); continue; }
            for (int i = 0; i < c.layers.Length; i++)
                Debug.Log($"ANIMCHECK ctrl={c.name} layer={i} name={c.layers[i].name} weight={c.layers[i].defaultWeight} states={c.layers[i].stateMachine.states.Length}");
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/player/PlayerSkin.prefab");
        if (prefab == null) { Debug.Log("ANIMCHECK prefab missing"); return; }
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        Animator a = go.GetComponent<Animator>();
        Debug.Log($"ANIMCHECK prefab animator={a != null} layers={a?.layerCount} w0={a?.GetLayerWeight(0)} w1={a?.GetLayerWeight(1)} ctrl={(a?.runtimeAnimatorController != null)} avatar={(a?.avatar != null && a.avatar.isValid)}");
        if (a != null)
        {
            a.Rebind();
            a.Update(0.5f);
            AnimatorStateInfo info = a.GetCurrentAnimatorStateInfo(0);
            Debug.Log($"ANIMCHECK play len={info.length} norm={info.normalizedTime} clips={a.GetCurrentAnimatorClipInfo(0).Length} w0={a.GetLayerWeight(0)}");
            Transform head = Find(go.transform, "Head_jnt");
            Transform foot = Find(go.transform, "Foot_Left_jnt");
            Debug.Log($"ANIMCHECK pose head={(head != null ? head.position.ToString("F3") : "none")} foot={(foot != null ? foot.position.ToString("F3") : "none")}");
        }
        Object.DestroyImmediate(go);
    }

    static Transform Find(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform r = Find(t.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
