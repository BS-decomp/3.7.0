using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class TrigDebug
{
    public static void Run()
    {
        Scene scene = EditorSceneManager.OpenScene("Assets/Levels/Maps/Others/Turbine/Turbine.unity", OpenSceneMode.Single);
        int all = 0, roots = 0;
        foreach (TriggerTeleport t in Resources.FindObjectsOfTypeAll<TriggerTeleport>())
        {
            all++;
            Debug.Log("TRIGDBG all i=" + all + " name=" + t.gameObject.name + " activeSelf=" + t.gameObject.activeSelf + " activeHierarchy=" + t.gameObject.activeInHierarchy + " scene=" + t.gameObject.scene.name + " pos=" + t.Position.ToString("F2") + " target=" + (t.Target != null ? t.Target.name + "@" + t.Target.position.ToString("F2") : "null"));
        }
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (TriggerTeleport t in root.GetComponentsInChildren<TriggerTeleport>(true))
            {
                roots++;
                Collider[] cs = t.GetComponentsInChildren<Collider>(true);
                string b = "nobounds";
                if (cs.Length > 0) { Bounds bb = cs[0].bounds; for (int i = 1; i < cs.Length; i++) bb.Encapsulate(cs[i].bounds); b = bb.min.ToString("F2") + ".." + bb.max.ToString("F2"); }
                Debug.Log("TRIGDBG root#" + roots + " name=" + t.gameObject.name + " activeSelf=" + t.gameObject.activeSelf + " scene=" + t.gameObject.scene.name + " pos=" + t.Position.ToString("F2") + " target=" + (t.Target != null ? t.Target.name + "@" + t.Target.position.ToString("F2") : "null") + " col=" + cs.Length + " b=" + b);
            }
        }
        Debug.Log("TRIGDBG done all=" + all + " roots=" + roots);
        EditorApplication.Exit(0);
    }
}
