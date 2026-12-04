using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Exports teleport and climb trigger volumes from Unity scenes into a JSON
// sidecar the server can load. The .vlmap already carries collision geometry,
// but not which trigger does what or where it sends the player.
public static class MapTriggersExporter
{
    const string MapsRoot = "Assets/Levels/Maps";
    const string OutputName = "triggers.json";

    public static void Run()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string serverRoot = Path.GetFullPath(Path.Combine(projectRoot, "..", "server", "maps"));
        HashSet<string> wanted = ReadWhitelist(Path.Combine(serverRoot, "modes.json"));
        Debug.Log("TRIGGEREXPORT whitelist=" + wanted.Count);

        List<string> scenes = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { MapsRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(path);
            if (wanted.Contains(name)) scenes.Add(path);
        }
        scenes.Sort(StringComparer.Ordinal);

        StringBuilder sb = new StringBuilder();
        sb.Append("{\n  \"version\": 1,\n  \"maps\": {\n");
        int mapCount = 0, teleports = 0, climbs = 0;
        foreach (string path in scenes)
        {
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            List<string> tp = new List<string>();
            List<string> cl = new List<string>();

            foreach (TriggerTeleport t in Resources.FindObjectsOfTypeAll<TriggerTeleport>())
            {
                if (t == null || t.gameObject.scene != scene) continue;
                if (!TryBounds(t.gameObject, out Bounds b)) continue;
                bool hasDest = t.Position != Vector3.zero || t.Target != null;
                if (!hasDest) continue;
                Vector3 to = t.Position;
                float yaw = 0f;
                if (to == Vector3.zero && t.Target != null)
                {
                    to = t.Target.position;
                    yaw = t.Target.eulerAngles.y;
                }
                tp.Add("        {\"name\":\"" + Escape(t.gameObject.name) + "\",\"min\":[" + F(b.min) + "],\"max\":[" + F(b.max) + "],\"to\":[" + F(to) + "],\"yaw\":" + F(yaw) + "}");
            }

            foreach (ClimbSystem c in Resources.FindObjectsOfTypeAll<ClimbSystem>())
            {
                if (c == null || c.gameObject.scene != scene) continue;
                if (!TryBounds(c.gameObject, out Bounds b)) continue;
                if (b.size.y < 0.8f) continue;
                cl.Add("        {\"name\":\"" + Escape(c.gameObject.name) + "\",\"min\":[" + F(b.min) + "],\"max\":[" + F(b.max) + "]}");
            }

            string rel = path.Substring(MapsRoot.Length + 1);
            rel = Path.ChangeExtension(rel, null).Replace("\\", "/");
            if (mapCount > 0) sb.Append(",\n");
            sb.Append("    \"").Append(Escape(rel)).Append("\": {\n");
            sb.Append("      \"teleports\": [");
            sb.Append(tp.Count > 0 ? "\n" + string.Join(",\n", tp) + "\n      " : "");
            sb.Append("],\n");
            sb.Append("      \"climbs\": [");
            sb.Append(cl.Count > 0 ? "\n" + string.Join(",\n", cl) + "\n      " : "");
            sb.Append("]\n    }");
            mapCount++;
            teleports += tp.Count;
            climbs += cl.Count;
            Debug.Log("TRIGGEREXPORT " + rel + " tp=" + tp.Count + " climb=" + cl.Count);
        }
        sb.Append("\n  }\n}\n");

        string outPath = Path.Combine(serverRoot, OutputName);
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("TRIGGEREXPORT done maps=" + mapCount + " teleports=" + teleports + " climbs=" + climbs + " out=" + outPath);
        EditorApplication.Exit(0);
    }

    static HashSet<string> ReadWhitelist(string path)
    {
        HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return set;
        string json = File.ReadAllText(path);
        foreach (Match section in Regex.Matches(json, "\"(tdm|zombie)\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline))
        {
            foreach (Match m in Regex.Matches(section.Groups[2].Value, "\"([^\"]+)\""))
                set.Add(m.Groups[1].Value);
        }
        return set;
    }

    static bool TryBounds(GameObject go, out Bounds bounds)
    {
        bounds = new Bounds();
        bool first = true;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
        {
            if (c == null) continue;
            if (first) { bounds = c.bounds; first = false; }
            else bounds.Encapsulate(c.bounds);
        }
        if (first) return false;

        // A few authored triggers use a zero-size BoxCollider as a marker.
        // The client still fires when a player capsule crosses that point, so
        // give the exported volume enough room to be walked into.
        if (bounds.size.x < 0.3f && bounds.size.y < 0.3f && bounds.size.z < 0.3f)
            bounds.Expand(new Vector3(1.6f, 2.2f, 1.6f));
        else
        {
            Vector3 size = bounds.size;
            if (size.x < 0.3f) size.x = 0.3f;
            if (size.y < 0.3f) size.y = 0.3f;
            if (size.z < 0.3f) size.z = 0.3f;
            bounds.size = size;
        }
        return bounds.size.sqrMagnitude > 0.0001f;
    }

    static string F(float v) { return v.ToString("F3", CultureInfo.InvariantCulture); }
    static string F(Vector3 v) { return F(v.x) + "," + F(v.y) + "," + F(v.z); }
    static string Escape(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }
}
