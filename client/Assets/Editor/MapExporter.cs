using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Exports every map scene into a compact binary the .NET server can load:
// world-space collision triangles, spawn areas, bounds. No Unity needed on the server.
//
// A map has two variants:
//   <Name>.vlmap        - default geometry (TDM and every non-zombie mode)
//   <Name>.zombie.vlmap - default geometry + objects that ModeObject enables for
//                         GameMode.ZombieSurvival (parkour blocks, extra cover).
// ZombieBlock / ZombieButton are not baked into either variant: they are dynamic
// props written to <Name>.props.json and simulated by the server.
public static class MapExporter
{
    private const string MapsRoot = "Assets/Levels/Maps";
    private const string Magic = "VLMAP001";
    private const uint Version = 2;
    private const int ZombieMode = 7;

    [MenuItem("BlockStrike/Export All Maps")]
    public static void ExportAll()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string outRoot = Path.GetFullPath(Path.Combine(projectRoot, "..", "server", "maps"));
        Directory.CreateDirectory(outRoot);

        string[] guids = AssetDatabase.FindAssets("t:Scene", new[] { MapsRoot });
        List<string> paths = new List<string>();
        foreach (string guid in guids)
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                paths.Add(p);
        }
        paths.Sort(StringComparer.Ordinal);

        StringBuilder manifest = new StringBuilder();
        manifest.Append("{\n  \"version\": ").Append(Version).Append(",\n  \"maps\": [\n");
        bool first = true;
        int ok = 0;
        int failed = 0;

        foreach (string path in paths)
        {
            try
            {
                string rel = path.Substring(MapsRoot.Length + 1);
                string noExt = Path.ChangeExtension(rel, null);

                ExportResult def = ExportScene(path, 0);
                if (def == null)
                {
                    failed++;
                    continue;
                }

                string defRel = noExt + ".vlmap";
                string defDst = Path.Combine(outRoot, defRel);
                Directory.CreateDirectory(Path.GetDirectoryName(defDst));
                File.WriteAllBytes(defDst, def.Data);
                WriteProps(outRoot, noExt, def.PropsJson);

                ExportResult zomb = ExportScene(path, ZombieMode);
                if (zomb != null)
                {
                    string zombRel = noExt + ".zombie.vlmap";
                    string zombDst = Path.Combine(outRoot, zombRel);
                    Directory.CreateDirectory(Path.GetDirectoryName(zombDst));
                    File.WriteAllBytes(zombDst, zomb.Data);
                    AppendManifest(manifest, ref first, zomb, zombRel);
                    ok++;
                    Debug.Log("MAPEXPORT ok " + zombRel + " tris=" + zomb.Triangles + " spawns=" + zomb.Spawns);
                }

                AppendManifest(manifest, ref first, def, defRel);
                ok++;
                Debug.Log("MAPEXPORT ok " + defRel + " tris=" + def.Triangles + " spawns=" + def.Spawns +
                          " zombieProps=" + def.BlockCount + "/" + def.ButtonCount);
            }
            catch (Exception ex)
            {
                Debug.LogError("MAPEXPORT failed " + path + " :: " + ex);
                failed++;
            }
        }

        manifest.Append("\n  ]\n}\n");
        File.WriteAllText(Path.Combine(outRoot, "manifest.json"), manifest.ToString());
        Debug.Log("MAPEXPORT done ok=" + ok + " failed=" + failed + " out=" + outRoot);
    }

    private static void AppendManifest(StringBuilder manifest, ref bool first, ExportResult result, string rel)
    {
        if (!first) manifest.Append(",\n");
        first = false;
        manifest.Append("    ").Append(result.Json);
    }

    private static void WriteProps(string outRoot, string noExt, string props)
    {
        if (string.IsNullOrEmpty(props)) return;
        string path = Path.Combine(outRoot, noExt + ".props.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, props);
    }

    [MenuItem("BlockStrike/Debug Office Map")]
    public static void DebugMap()
    {
        Scene scene = EditorSceneManager.OpenScene("Assets/Levels/Maps/Others/Office/Office.unity", OpenSceneMode.Single);
        int total = 0, active = 0, disabled = 0, box = 0, mesh = 0, meshNull = 0, meshVerts = 0, meshTris = 0;
        foreach (Collider c in Resources.FindObjectsOfTypeAll<Collider>())
        {
            if (c == null || c.gameObject.scene != scene) continue;
            total++;
            if (!c.enabled || !c.gameObject.activeInHierarchy) { disabled++; continue; }
            active++;
            BoxCollider b = c as BoxCollider;
            if (b != null) { box++; continue; }
            MeshCollider mc = c as MeshCollider;
            if (mc != null)
            {
                mesh++;
                if (mc.sharedMesh == null) { meshNull++; continue; }
                meshVerts += mc.sharedMesh.vertexCount;
                int[] t = mc.sharedMesh.triangles;
                meshTris += t == null ? 0 : t.Length / 3;
            }
        }
        Debug.Log("MAPDEBUG total=" + total + " active=" + active + " disabled=" + disabled +
                  " box=" + box + " mesh=" + mesh + " meshNull=" + meshNull +
                  " meshVerts=" + meshVerts + " meshTris=" + meshTris);
    }

    private class ExportResult
    {
        public byte[] Data;
        public string Json;
        public string PropsJson;
        public int Triangles;
        public int Spawns;
        public int BlockCount;
        public int ButtonCount;
    }

    private static ExportResult ExportScene(string path, int variant)
    {
        Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);

        HashSet<GameObject> allModeTargets = new HashSet<GameObject>();
        HashSet<GameObject> activeModeTargets = new HashSet<GameObject>();
        foreach (ModeObject modeObject in Resources.FindObjectsOfTypeAll<ModeObject>())
        {
            if (modeObject == null || modeObject.gameObject.scene != scene || modeObject.Targets == null) continue;
            foreach (GameObject target in modeObject.Targets)
            {
                if (target == null) continue;
                allModeTargets.Add(target);
                if ((int)modeObject.Mode == variant) activeModeTargets.Add(target);
            }
        }

        HashSet<GameObject> dynamicRoots = new HashSet<GameObject>();
        List<ZombieBlock> blocks = new List<ZombieBlock>();
        foreach (ZombieBlock block in Resources.FindObjectsOfTypeAll<ZombieBlock>())
        {
            if (block == null || block.gameObject.scene != scene) continue;
            blocks.Add(block);
            dynamicRoots.Add(block.gameObject);
            if (block.ActiveBlock != null) dynamicRoots.Add(block.ActiveBlock);
        }

        List<ZombieButton> buttons = new List<ZombieButton>();
        foreach (ZombieButton button in Resources.FindObjectsOfTypeAll<ZombieButton>())
        {
            if (button == null || button.gameObject.scene != scene) continue;
            buttons.Add(button);
            dynamicRoots.Add(button.gameObject);
        }

        GameManager gm = null;
        foreach (GameManager g in Resources.FindObjectsOfTypeAll<GameManager>())
        {
            if (g != null && g.gameObject.scene == scene) { gm = g; break; }
        }

        List<DrawElements> spawns = new List<DrawElements>();
        foreach (DrawElements d in Resources.FindObjectsOfTypeAll<DrawElements>())
        {
            if (d == null || d.gameObject.scene != scene) continue;
            if (IsExcluded(d.gameObject, allModeTargets, activeModeTargets, dynamicRoots)) continue;
            spawns.Add(d);
        }
        spawns.Sort((a, b) => string.CompareOrdinal(PathOf(a.transform), PathOf(b.transform)));

        int blueIndex = -1;
        int redIndex = -1;
        List<int> randomIndices = new List<int>();
        if (gm != null)
        {
            if (gm.BlueSpawn != null) blueIndex = spawns.IndexOf(gm.BlueSpawn);
            if (gm.RedSpawn != null) redIndex = spawns.IndexOf(gm.RedSpawn);
            if (gm.RandomSpawn != null)
            {
                foreach (DrawElements d in gm.RandomSpawn)
                {
                    int i = spawns.IndexOf(d);
                    if (i >= 0 && !randomIndices.Contains(i)) randomIndices.Add(i);
                }
            }
        }
        if (randomIndices.Count == 0 && blueIndex < 0 && redIndex < 0)
        {
            for (int i = 0; i < spawns.Count; i++) randomIndices.Add(i);
        }

        List<Vector3> solid = new List<Vector3>(1 << 16);
        List<Vector3> triggers = new List<Vector3>(1 << 12);
        int skipped = 0;

        foreach (Collider c in Resources.FindObjectsOfTypeAll<Collider>())
        {
            if (c == null || c.gameObject.scene != scene) continue;
            if (IsExcluded(c.gameObject, allModeTargets, activeModeTargets, dynamicRoots)) continue;

            // Map geometry is often left disabled in the scene and enabled on load.
            // Export every remaining collider so the server sees the complete map.
            List<Vector3> target = c.isTrigger ? triggers : solid;
            int before = target.Count;

            BoxCollider box = c as BoxCollider;
            if (box != null)
            {
                AddBox(target, box.transform, box.center, box.size);
            }
            else
            {
                MeshCollider mesh = c as MeshCollider;
                if (mesh != null)
                {
                    if (mesh.sharedMesh != null) AddMesh(target, mesh.transform, mesh.sharedMesh);
                }
                else
                {
                    SphereCollider sphere = c as SphereCollider;
                    if (sphere != null)
                    {
                        AddSphere(target, sphere.transform, sphere.center, sphere.radius);
                    }
                    else
                    {
                        CapsuleCollider capsule = c as CapsuleCollider;
                        if (capsule != null)
                        {
                            AddCapsule(target, capsule.transform, capsule.center, capsule.radius, capsule.height, capsule.direction);
                        }
                        else
                        {
                            skipped++;
                        }
                    }
                }
            }

            if (target.Count == before) skipped++;
        }

        Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        for (int i = 0; i < solid.Count; i++)
        {
            min = Vector3.Min(min, solid[i]);
            max = Vector3.Max(max, solid[i]);
        }
        if (solid.Count == 0)
        {
            min = Vector3.zero;
            max = Vector3.zero;
        }

        string rel = path.Substring(MapsRoot.Length + 1);
        string noExt = Path.ChangeExtension(rel, null);
        string name = Path.GetFileName(noExt);
        string category = Path.GetDirectoryName(noExt);
        if (category == null) category = string.Empty;
        category = category.Replace('\\', '/');
        string variantName = variant == ZombieMode ? "zombie" : "default";

        byte[] data;
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8))
        {
            w.Write(Encoding.ASCII.GetBytes(Magic));
            w.Write(Version);
            w.Write(name);
            w.Write(category);
            w.Write(variantName);
            WriteVec3(w, min);
            WriteVec3(w, max);

            w.Write((uint)spawns.Count);
            for (int i = 0; i < spawns.Count; i++)
            {
                DrawElements d = spawns[i];
                WriteVec3(w, d.transform.position);
                WriteVec3(w, d.transform.eulerAngles);
                WriteVec3(w, d.Size);
                byte team = 0;
                if (i == blueIndex) team = 1;
                else if (i == redIndex) team = 2;
                byte flags = randomIndices.Contains(i) ? (byte)1 : (byte)0;
                w.Write(team);
                w.Write(flags);
            }

            w.Write(blueIndex);
            w.Write(redIndex);
            w.Write((uint)randomIndices.Count);
            foreach (int i in randomIndices) w.Write(i);

            w.Write((uint)(solid.Count / 3));
            foreach (Vector3 v in solid) WriteVec3(w, v);

            w.Write((uint)(triggers.Count / 3));
            foreach (Vector3 v in triggers) WriteVec3(w, v);

            data = ms.ToArray();
        }

        string json = string.Format(CultureInfo.InvariantCulture,
            "{{\"name\":\"{0}\",\"category\":\"{1}\",\"variant\":\"{2}\",\"file\":\"{3}\",\"spawns\":{4},\"triangles\":{5},\"triggers\":{6},\"bounds\":[{7},{8},{9},{10},{11},{12}],\"hasGameManager\":{13}}}",
            Escape(name), Escape(category), variantName, Escape(Path.ChangeExtension(noExt + (variant == ZombieMode ? ".zombie" : ""), ".vlmap")), spawns.Count,
            solid.Count / 3, triggers.Count / 3,
            min.x, min.y, min.z, max.x, max.y, max.z, gm != null ? "true" : "false");

        Debug.Log("MAPEXPORT " + name + " " + variantName + " colliders skipped=" + skipped + " spawns=" + spawns.Count +
                  " random=" + randomIndices.Count + " tris=" + (solid.Count / 3) + " triggers=" + (triggers.Count / 3) +
                  " modeTargets=" + activeModeTargets.Count + "/" + allModeTargets.Count);

        return new ExportResult
        {
            Data = data,
            Json = json,
            PropsJson = variant == ZombieMode ? null : BuildProps(name, category, blocks, buttons),
            Triangles = solid.Count / 3,
            Spawns = spawns.Count,
            BlockCount = blocks.Count,
            ButtonCount = buttons.Count
        };
    }

    private static bool IsExcluded(GameObject go, HashSet<GameObject> allModeTargets, HashSet<GameObject> activeModeTargets, HashSet<GameObject> dynamicRoots)
    {
        if (IsUnder(go, dynamicRoots)) return true;
        if (IsUnder(go, allModeTargets) && !IsUnder(go, activeModeTargets)) return true;
        return false;
    }

    private static bool IsUnder(GameObject go, HashSet<GameObject> roots)
    {
        if (roots.Count == 0) return false;
        Transform t = go.transform;
        while (t != null)
        {
            if (roots.Contains(t.gameObject)) return true;
            t = t.parent;
        }
        return false;
    }

    private static string BuildProps(string name, string category, List<ZombieBlock> blocks, List<ZombieButton> buttons)
    {
        if (blocks.Count == 0 && buttons.Count == 0) return null;

        StringBuilder sb = new StringBuilder();
        sb.Append("{\n  \"version\": 1,\n");
        sb.Append("  \"map\": \"").Append(Escape(name)).Append("\",\n");
        sb.Append("  \"category\": \"").Append(Escape(category)).Append("\",\n");

        sb.Append("  \"blocks\": [");
        for (int i = 0; i < blocks.Count; i++)
        {
            ZombieBlock block = blocks[i];
            if (i > 0) sb.Append(',');
            Bounds b = WorldBounds(block.gameObject);
            sb.Append("\n    {\"id\":").Append(block.ID)
              .Append(",\"button\":").Append(block.Button)
              .Append(",\"hp\":").Append((int)block.CountAttack)
              .Append(",\"name\":\"").Append(Escape(block.gameObject.name)).Append('"')
              .Append(",\"min\":[").Append(F(b.min)).Append("],\"max\":[").Append(F(b.max)).Append("]}");
        }
        sb.Append(blocks.Count > 0 ? "\n  ],\n" : "],\n");

        sb.Append("  \"buttons\": [");
        for (int i = 0; i < buttons.Count; i++)
        {
            ZombieButton button = buttons[i];
            if (i > 0) sb.Append(',');
            Bounds b = WorldBounds(button.gameObject);
            sb.Append("\n    {\"button\":").Append(button.Button)
              .Append(",\"team\":").Append((int)button.PlayerTeam)
              .Append(",\"name\":\"").Append(Escape(button.gameObject.name)).Append('"')
              .Append(",\"min\":[").Append(F(b.min)).Append("],\"max\":[").Append(F(b.max)).Append("]}");
        }
        sb.Append(buttons.Count > 0 ? "\n  ]\n" : "]\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    private static Bounds WorldBounds(GameObject go)
    {
        bool first = true;
        Bounds bounds = new Bounds(go.transform.position, Vector3.zero);
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
        {
            if (c == null) continue;
            if (first) { bounds = c.bounds; first = false; }
            else bounds.Encapsulate(c.bounds);
        }
        if (first)
        {
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (first) { bounds = r.bounds; first = false; }
                else bounds.Encapsulate(r.bounds);
            }
        }
        if (bounds.size.sqrMagnitude < 0.01f)
            bounds = new Bounds(go.transform.position, new Vector3(1f, 1f, 1f));
        return bounds;
    }

    private static string PathOf(Transform t)
    {
        StringBuilder sb = new StringBuilder(t.name);
        while (t.parent != null)
        {
            t = t.parent;
            sb.Insert(0, t.name + "/");
        }
        return sb.ToString();
    }

    private static string Escape(string s)
    {
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static string F(float v)
    {
        return v.ToString("F3", CultureInfo.InvariantCulture);
    }

    private static string F(Vector3 v)
    {
        return F(v.x) + "," + F(v.y) + "," + F(v.z);
    }

    private static void WriteVec3(BinaryWriter w, Vector3 v)
    {
        w.Write(v.x);
        w.Write(v.y);
        w.Write(v.z);
    }

    private static void AddBox(List<Vector3> tris, Transform t, Vector3 center, Vector3 size)
    {
        Vector3 h = size * 0.5f;
        Vector3[] c = new Vector3[8];
        c[0] = t.TransformPoint(center + new Vector3(-h.x, -h.y, -h.z));
        c[1] = t.TransformPoint(center + new Vector3(h.x, -h.y, -h.z));
        c[2] = t.TransformPoint(center + new Vector3(h.x, h.y, -h.z));
        c[3] = t.TransformPoint(center + new Vector3(-h.x, h.y, -h.z));
        c[4] = t.TransformPoint(center + new Vector3(-h.x, -h.y, h.z));
        c[5] = t.TransformPoint(center + new Vector3(h.x, -h.y, h.z));
        c[6] = t.TransformPoint(center + new Vector3(h.x, h.y, h.z));
        c[7] = t.TransformPoint(center + new Vector3(-h.x, h.y, h.z));

        AddQuad(tris, c[0], c[2], c[1], c[3]);
        AddQuad(tris, c[4], c[5], c[6], c[7]);
        AddQuad(tris, c[0], c[1], c[5], c[4]);
        AddQuad(tris, c[3], c[7], c[6], c[2]);
        AddQuad(tris, c[0], c[4], c[7], c[3]);
        AddQuad(tris, c[1], c[2], c[6], c[5]);
    }

    private static void AddQuad(List<Vector3> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        tris.Add(a); tris.Add(b); tris.Add(c);
        tris.Add(a); tris.Add(c); tris.Add(d);
    }

    private static void AddMesh(List<Vector3> tris, Transform t, Mesh mesh)
    {
        Vector3[] verts = mesh.vertices;
        int[] indices = mesh.triangles;
        if (verts == null || indices == null || indices.Length < 3) return;

        Matrix4x4 m = t.localToWorldMatrix;
        Vector3[] world = new Vector3[verts.Length];
        for (int i = 0; i < verts.Length; i++) world[i] = m.MultiplyPoint3x4(verts[i]);

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            tris.Add(world[indices[i]]);
            tris.Add(world[indices[i + 1]]);
            tris.Add(world[indices[i + 2]]);
        }
    }

    private static void AddSphere(List<Vector3> tris, Transform t, Vector3 center, float radius)
    {
        const int segments = 12;
        const int rings = 6;
        Vector3[] grid = new Vector3[(rings + 1) * (segments + 1)];
        for (int y = 0; y <= rings; y++)
        {
            float v = (float)y / rings;
            float phi = Mathf.PI * v;
            for (int x = 0; x <= segments; x++)
            {
                float u = (float)x / segments;
                float theta = Mathf.PI * 2f * u;
                Vector3 p = new Vector3(
                    Mathf.Sin(phi) * Mathf.Cos(theta),
                    Mathf.Cos(phi),
                    Mathf.Sin(phi) * Mathf.Sin(theta)) * radius;
                grid[y * (segments + 1) + x] = t.TransformPoint(center + p);
            }
        }
        for (int y = 0; y < rings; y++)
        {
            for (int x = 0; x < segments; x++)
            {
                Vector3 a = grid[y * (segments + 1) + x];
                Vector3 b = grid[y * (segments + 1) + x + 1];
                Vector3 c = grid[(y + 1) * (segments + 1) + x];
                Vector3 d = grid[(y + 1) * (segments + 1) + x + 1];
                AddQuad(tris, a, b, d, c);
            }
        }
    }

    private static void AddCapsule(List<Vector3> tris, Transform t, Vector3 center, float radius, float height, int direction)
    {
        float half = Mathf.Max(0f, height * 0.5f - radius);
        Vector3 axis = direction == 0 ? Vector3.right : (direction == 2 ? Vector3.forward : Vector3.up);
        AddSphere(tris, t, center + axis * half, radius);
        AddSphere(tris, t, center - axis * half, radius);
        Vector3 size;
        if (direction == 0) size = new Vector3(half * 2f, radius * 2f, radius * 2f);
        else if (direction == 2) size = new Vector3(radius * 2f, radius * 2f, half * 2f);
        else size = new Vector3(radius * 2f, half * 2f, radius * 2f);
        AddBox(tris, t, center, size);
    }
}
