// Exports a VRChat world for a small WebGL walk-through:
//   world.json + world.bin (meshes merged per material/lightmap, positions, uv, lightmap uv, per-vertex probe light, indices),
//   t*.jpg/png (albedo), lm*.png (decoded lightmaps, sqrt(L/4) encoded), sky.jpg (equirect), thumb.jpg, walkable grid.
// Unity -batchmode -executeMethod WorldExport.Run -scene "Assets/x.unity" -out <dir> [-tex 1024] [-step 0.25] [-eye 1.45]
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class WorldExport
{
    static string Arg(string name, string def = null)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
    }
    static float F(string n, float d) => float.Parse(Arg(n, d.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
    static string N(float v) => float.IsNaN(v) ? "null" : v.ToString("0.####", CultureInfo.InvariantCulture);

    public static void Run()
    {
        try { Go(); EditorApplication.Exit(0); }
        catch (Exception e) { Debug.LogError("[WE] FAILED " + e); EditorApplication.Exit(1); }
    }

    class Group { public int mat, lm, it = -1; public List<Vector3> p = new(), n = new(); public List<Vector2> uv = new(), uv2 = new(); public List<Color> c = new(); public List<int> idx = new(); }
    class Mat { public int tex = -1, emTex = -1; public Color color = Color.white, emis = Color.black; public int mode; public float cut = 0.5f; public bool twoSided, glass; public string name; }

    // -items <file>: lines "movable|kind|regex on the hierarchy path"; every distinct match becomes its own object in the export
    static readonly List<(bool mv, string kind, System.Text.RegularExpressions.Regex rx)> rules = new();
    static readonly List<(string key, string kind, bool mv)> items = new();
    static string PathOf(Transform t) { var s = t.name; while (t.parent) { t = t.parent; s = t.name + "/" + s; } return s; }
    static int ItemOf(Transform t)
    {
        if (rules.Count == 0) return -1;
        var p = PathOf(t);
        foreach (var r in rules)
        {
            var m = r.rx.Match(p); if (!m.Success) continue;
            var key = r.mv ? m.Value : r.kind;
            int i = items.FindIndex(x => x.key == key); if (i < 0) { i = items.Count; items.Add((key, r.kind, r.mv)); }
            return i;
        }
        return -1;
    }

    static Vector2 Oct(Vector3 n)
    {
        n /= Mathf.Abs(n.x) + Mathf.Abs(n.y) + Mathf.Abs(n.z);
        return n.y >= 0 ? new Vector2(n.x, n.z) : new Vector2((1 - Mathf.Abs(n.z)) * (n.x >= 0 ? 1 : -1), (1 - Mathf.Abs(n.x)) * (n.z >= 0 ? 1 : -1));
    }
    static Color Floor(Color c, float m) => new Color(Mathf.Max(c.r, m), Mathf.Max(c.g, m), Mathf.Max(c.b, m));
    static string outDir; static int texMax;
    static readonly Dictionary<Texture, (int id, bool alpha)> texIds = new();
    static readonly List<string> texFiles = new();

    static int ExportTex(Texture t, bool alpha)
    {
        if (!t) return -1;
        if (texIds.TryGetValue(t, out var e) && (e.alpha || !alpha)) return e.id;
        int w = Mathf.Clamp(Mathf.ClosestPowerOfTwo(t.width), 4, texMax), h = Mathf.Clamp(Mathf.ClosestPowerOfTwo(t.height), 4, texMax);   // power of two: WebGL1 tiling + mipmaps
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(t, rt);
        var tx = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
        RenderTexture.active = rt; tx.ReadPixels(new Rect(0, 0, w, h), 0, 0); tx.Apply(); RenderTexture.active = null; RenderTexture.ReleaseTemporary(rt);
        int id = texIds.ContainsKey(t) ? e.id : texFiles.Count;
        string f = $"t{id}." + (alpha ? "png" : "jpg");
        File.WriteAllBytes(Path.Combine(outDir, f), alpha ? tx.EncodeToPNG() : tx.EncodeToJPG(86));
        if (id == texFiles.Count) texFiles.Add(f); else texFiles[id] = f;
        texIds[t] = (id, alpha);
        UnityEngine.Object.DestroyImmediate(tx);
        return id;
    }

    static void Go()
    {
        outDir = Arg("-out"); Directory.CreateDirectory(outDir);
        texMax = int.Parse(Arg("-tex", "1024"));
        float step = F("-step", 0.25f), eye = F("-eye", 1.45f);
        bool v1 = Arg("-nonormal") != null;   // smaller file: no normals, no realtime lights
        if (Arg("-items") != null) foreach (var ln in File.ReadAllLines(Arg("-items"), Encoding.UTF8)) { var q = ln.Trim('\uFEFF', ' ').Split(new[] { '|' }, 3); if (q.Length == 3) rules.Add((q[0] == "1", q[1], new System.Text.RegularExpressions.Regex(q[2]))); }
        EditorSceneManager.OpenScene(Arg("-scene"), OpenSceneMode.Single);
        if (Arg("-rawlm") != null)
        {
            // working copy only: re-import the lightmaps as uncompressed half floats (the shipped ones are DXT5)
            var paths = LightmapSettings.lightmaps.Select(l => l.lightmapColor ? AssetDatabase.GetAssetPath(l.lightmapColor) : null).Where(x => x != null).ToList();
            foreach (var path in paths)
            {
                var ti = (TextureImporter)AssetImporter.GetAtPath(path);
                ti.textureCompression = TextureImporterCompression.Uncompressed; ti.mipmapEnabled = false; ti.streamingMipmaps = false; ti.isReadable = true;
                foreach (var plat in new[] { "Standalone", "Android", "iPhone", "WebGL" })
                {
                    var ps = ti.GetPlatformTextureSettings(plat); ps.overridden = true; ps.format = TextureImporterFormat.RGBAHalf; ps.textureCompression = TextureImporterCompression.Uncompressed; ti.SetPlatformTextureSettings(ps);
                }
                var dps = ti.GetDefaultPlatformTextureSettings(); dps.format = TextureImporterFormat.RGBAHalf; dps.textureCompression = TextureImporterCompression.Uncompressed; ti.SetPlatformTextureSettings(dps);
                ti.SaveAndReimport();
            }
            EditorSceneManager.OpenScene(Arg("-scene"), OpenSceneMode.Single);
            foreach (var l in LightmapSettings.lightmaps) if (l.lightmapColor) Debug.Log($"[WE] lightmap now {l.lightmapColor.graphicsFormat} {l.lightmapColor.width}");
        }
        Physics.SyncTransforms();

        // ---------- materials + geometry ----------
        var mats = new List<Mat>(); var matIds = new Dictionary<Material, int>();
        var groups = new Dictionary<(int, int, int), Group>();
        int nR = 0, nSkip = 0, nLm = 0;
        var probeFallback = RenderSettings.ambientProbe;
        foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer) || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) continue;
            if (r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) { nSkip++; continue; }
            Mesh mesh; Matrix4x4 m;
            if (r is SkinnedMeshRenderer sk) { if (!sk.sharedMesh) continue; mesh = new Mesh(); sk.BakeMesh(mesh, true); m = sk.transform.localToWorldMatrix; }
            else { var mf = r.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue; mesh = mf.sharedMesh; m = r.localToWorldMatrix; }
            if (r.bounds.size.magnitude > 300) { nSkip++; continue; }
            var V = mesh.vertices; var Nn = mesh.normals; var U0 = mesh.uv; var U1 = mesh.uv2;
            if (V.Length == 0) continue;
            bool lmapped = r.lightmapIndex >= 0 && r.lightmapIndex < 65534 && LightmapSettings.lightmaps.Length > r.lightmapIndex;
            var so = r.lightmapScaleOffset;
            // probe lighting for everything not in a lightmap
            Color[] vlight = null;
            if (!lmapped)
            {
                var at = r.probeAnchor ? r.probeAnchor.position : r.bounds.center;
                SphericalHarmonicsL2 sh;
                try { LightProbes.GetInterpolatedProbe(at, r, out sh); } catch { sh = probeFallback; }
                var dirs = new Vector3[V.Length];
                for (int i = 0; i < V.Length; i++) dirs[i] = Nn.Length == V.Length ? m.MultiplyVector(Nn[i]).normalized : Vector3.up;
                vlight = new Color[V.Length]; sh.Evaluate(dirs, vlight);
            }
            else nLm++;
            if (Arg("-dbg") != null) Debug.Log($"[WE] R {r.name} lm={(lmapped ? r.lightmapIndex : -1)} so={so} uv2={U1.Length == V.Length} v={V.Length} mats={string.Join("|", r.sharedMaterials.Select(x => x ? x.name + ":" + x.shader.name + ":" + (x.HasProperty("_MainTex") ? x.GetTextureScale("_MainTex").ToString() : "") : "null"))} c={r.bounds.center} b={r.bounds.size}");
            var sms = r.sharedMaterials; int item = ItemOf(r.transform);
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var mat = s < sms.Length ? sms[s] : sms.LastOrDefault();
                if (!mat || !mat.shader) continue;
                var sn = mat.shader.name;
                if (sn.Contains("TextMeshPro") || sn.StartsWith("UI/") || (sn.StartsWith("Hidden/") && !sn.Contains("lilToon")) || sn.Contains("Mirror")) continue;
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                if (!matIds.TryGetValue(mat, out int mi))
                {
                    var M = new Mat { name = mat.name };
                    int q = mat.renderQueue;
                    float smode = mat.HasProperty("_Mode") ? mat.GetFloat("_Mode") : -1;
                    M.mode = q >= 2900 || smode >= 2 ? 2 : (q >= 2450 || smode == 1) ? 1 : 0;
                    if (mat.HasProperty("_Cutoff")) M.cut = mat.GetFloat("_Cutoff");
                    if (mat.HasProperty("_Color")) M.color = mat.GetColor("_Color");
                    else if (mat.HasProperty("_BaseColor")) M.color = mat.GetColor("_BaseColor");
                    if (mat.HasProperty("_Colour")) M.emis = M.color = mat.GetColor("_Colour");   // liquid shader
                    M.glass = sn.Contains("Crystal") || (M.mode == 2 && M.color.a < 0.2f && !(mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex")));
                    if (M.glass) M.mode = 2;
                    var mt = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
                    M.tex = ExportTex(mt, M.mode > 0);
                    bool emOn = mat.IsKeywordEnabled("_EMISSION") || (mat.HasProperty("_UseEmission") && mat.GetFloat("_UseEmission") > 0.5f) || sn.Contains("Emissive");
                    if (emOn && mat.HasProperty("_EmissionColor"))
                    {
                        M.emis = mat.GetColor("_EmissionColor");
                        if (mat.HasProperty("_EmissionMap")) M.emTex = ExportTex(mat.GetTexture("_EmissionMap"), false);
                    }
                    if (mat.HasProperty("_Cull")) M.twoSided = mat.GetFloat("_Cull") < 0.5f;
                    mi = mats.Count; mats.Add(M); matIds[mat] = mi;
                }
                var st = mat.HasProperty("_MainTex") ? mat.GetTextureScale("_MainTex") : Vector2.one;
                var of = mat.HasProperty("_MainTex") ? mat.GetTextureOffset("_MainTex") : Vector2.zero;
                int lmi = lmapped ? r.lightmapIndex : -1;
                if (!groups.TryGetValue((mi, lmi, item), out var g)) groups[(mi, lmi, item)] = g = new Group { mat = mi, lm = lmi, it = item };
                float minL = sn.Contains("lilToon") && mat.HasProperty("_LightMinLimit") ? mat.GetFloat("_LightMinLimit") : 0;   // lilToon never goes darker than this
                var tris = mesh.GetTriangles(s);
                var remap = new Dictionary<int, int>();
                foreach (var vi in tris)
                {
                    if (!remap.TryGetValue(vi, out int ni))
                    {
                        ni = g.p.Count; remap[vi] = ni;
                        g.p.Add(m.MultiplyPoint3x4(V[vi]));
                        var u = U0.Length == V.Length ? U0[vi] : Vector2.zero;
                        g.uv.Add(new Vector2(u.x * st.x + of.x, u.y * st.y + of.y));
                        var l = U1.Length == V.Length ? U1[vi] : u;
                        g.uv2.Add(lmapped ? new Vector2(l.x * so.x + so.z, l.y * so.y + so.w) : mats[mi].glass && Nn.Length == V.Length ? Oct(m.MultiplyVector(Nn[vi]).normalized) : Vector2.zero);   // glass carries its normal here
                        g.c.Add(vlight != null ? Floor(vlight[vi], minL) : Color.black);
                        g.n.Add(Nn.Length == V.Length ? m.MultiplyVector(Nn[vi]).normalized : Vector3.up);
                    }
                    g.idx.Add(ni);
                }
            }
            nR++;
        }
        Debug.Log($"[WE] renderers {nR} (lightmapped {nLm}, skipped {nSkip}), materials {mats.Count}, textures {texFiles.Count}, groups {groups.Count}, verts {groups.Values.Sum(g => g.p.Count)}, tris {groups.Values.Sum(g => g.idx.Count) / 3}");

        // ---------- lightmaps ----------
        var lmFiles = new List<string>(); var lmScale = new List<float>();
        var dec = new Material(Shader.Find("Hidden/LMDecode"));
        for (int i = 0; i < LightmapSettings.lightmaps.Length; i++)
        {
            var t = LightmapSettings.lightmaps[i].lightmapColor; if (!t) { lmFiles.Add(null); continue; }
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            Graphics.Blit(t, rt, dec);
            var tx = new Texture2D(t.width, t.height, TextureFormat.RGBAFloat, false, true);
            RenderTexture.active = rt; tx.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0); tx.Apply(); RenderTexture.active = null; RenderTexture.ReleaseTemporary(rt);
            var px = tx.GetPixels(); var o = new Color32[px.Length]; float mx = 0.001f;
            foreach (var c in px) mx = Mathf.Max(mx, c.maxColorComponent);
            // RGBM: alpha = sqrt(brightness / max), rgb = sqrt(colour / brightness) — keeps precision in the very dark parts
            for (int k = 0; k < px.Length; k++)
            {
                var c = px[k]; float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / mx;
                if (m <= 1e-7f) { o[k] = new Color32(0, 0, 0, 0); continue; }
                float A = Mathf.Ceil(Mathf.Sqrt(Mathf.Clamp01(m)) * 255f) / 255f, M = A * A * mx;
                o[k] = new Color32((byte)(Mathf.Sqrt(Mathf.Clamp01(c.r / M)) * 255 + .5f), (byte)(Mathf.Sqrt(Mathf.Clamp01(c.g / M)) * 255 + .5f), (byte)(Mathf.Sqrt(Mathf.Clamp01(c.b / M)) * 255 + .5f), (byte)(A * 255 + .5f));
            }
            lmScale.Add(mx);
            var ot = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false, true); ot.SetPixels32(o); ot.Apply();
            string f = $"lm{i}.png"; File.WriteAllBytes(Path.Combine(outDir, f), ot.EncodeToPNG()); lmFiles.Add(f);
            Debug.Log($"[WE] lightmap {i} {t.width}x{t.height} max {mx:F2}");
        }

        // movable things don't block the walking grid: the viewer collides with the big ones itself
        foreach (var col in UnityEngine.Object.FindObjectsOfType<Collider>()) { int ci = ItemOf(col.transform); if (ci >= 0 && items[ci].mv) col.enabled = false; }
        Physics.SyncTransforms();
        // ---------- walkable grid from the spawn ----------
        Vector3 spawn = Vector3.zero; float spawnYaw = 0;
        var desc = UnityEngine.Object.FindObjectsOfType<Component>(true).FirstOrDefault(c => c && c.GetType().Name == "VRCSceneDescriptor");
        if (desc)
        {
            var sp = desc.GetType().GetField("spawns")?.GetValue(desc) as Transform[];
            var t = sp != null && sp.Length > 0 && sp[0] ? sp[0] : desc.transform;
            spawn = t.position; spawnYaw = t.eulerAngles.y;
        }
        if (Arg("-spawn") != null)   // the scene's spawn can sit in the air; start from a given floor spot instead
        {
            var v = Arg("-spawn").Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            spawn = new Vector3(v[0], v[1], v[2]); spawnYaw = v.Length > 3 ? v[3] : spawnYaw;
        }
        var rends = UnityEngine.Object.FindObjectsOfType<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy && r.bounds.size.magnitude < 200).ToList();
        var B = rends[0].bounds; foreach (var r in rends) B.Encapsulate(r.bounds);
        int nx = Mathf.CeilToInt(B.size.x / step) + 1, nz = Mathf.CeilToInt(B.size.z / step) + 1;
        var cells = new Dictionary<(int, int), List<float>>();
        for (int ix = 0; ix < nx; ix++)
        for (int iz = 0; iz < nz; iz++)
        {
            var o = new Vector3(B.min.x + ix * step, B.max.y + 1, B.min.z + iz * step);
            foreach (var h in Physics.RaycastAll(o, Vector3.down, B.size.y + 2, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (h.normal.y < 0.7f) continue;
                var f = h.point;
                if (Physics.Raycast(f + Vector3.up * 0.05f, Vector3.up, 1.9f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Physics.CheckCapsule(f + Vector3.up * 0.45f, f + Vector3.up * (eye + 0.1f), 0.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (!cells.TryGetValue((ix, iz), out var l)) cells[(ix, iz)] = l = new List<float>();
                l.Add(f.y);
            }
        }
        Vector3 P((int x, int z) c, float y) => new Vector3(B.min.x + c.x * step, y, B.min.z + c.z * step);
        var start = cells.Keys.OrderBy(c => cells[c].Min(y => (P(c, y) - spawn).sqrMagnitude)).First();
        var reach = new Dictionary<(int, int), float> { [start] = cells[start].OrderBy(y => Mathf.Abs(y - spawn.y)).First() };
        var q2 = new Queue<(int, int)>(); q2.Enqueue(start);
        while (q2.Count > 0)
        {
            var c = q2.Dequeue(); float y = reach[c];
            foreach (var d in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var n = (c.Item1 + d.Item1, c.Item2 + d.Item2);
                if (reach.ContainsKey(n) || !cells.TryGetValue(n, out var ys)) continue;
                var ny = ys.Where(v => Mathf.Abs(v - y) < 0.35f).Select(v => (float?)v).FirstOrDefault();
                if (ny == null) continue;
                if (Physics.Linecast(P(c, y) + Vector3.up * 0.5f, P(n, ny.Value) + Vector3.up * 0.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                reach[n] = ny.Value; q2.Enqueue(n);
            }
        }
        Debug.Log($"[WE] walkable cells {reach.Count} of {cells.Count}");
        var start3 = P(start, reach[start]);

        // ---------- sky + thumbnail ----------
        foreach (var c in UnityEngine.Object.FindObjectsOfType<Camera>(true)) c.enabled = false;
        var go = new GameObject("ExpCam"); var cam = go.AddComponent<Camera>(); cam.enabled = false;
        cam.clearFlags = CameraClearFlags.Skybox; cam.nearClipPlane = 0.03f; cam.farClipPlane = 1000; cam.allowHDR = true;
        cam.cullingMask = 0;
        var cube = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGBHalf) { dimension = TextureDimension.Cube };
        var eq = new RenderTexture(2048, 1024, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        go.transform.SetPositionAndRotation(start3 + Vector3.up * eye, Quaternion.identity);
        cam.RenderToCubemap(cube, 63); cube.ConvertToEquirect(eq, Camera.MonoOrStereoscopicEye.Mono);
        var stx = new Texture2D(2048, 1024, TextureFormat.RGB24, false);
        RenderTexture.active = eq; stx.ReadPixels(new Rect(0, 0, 2048, 1024), 0, 0); stx.Apply(); RenderTexture.active = null;
        File.WriteAllBytes(Path.Combine(outDir, "sky.jpg"), stx.EncodeToJPG(88));

        // thumbnail: from the walkable cell farthest from the middle, looking at the middle
        var tharg = Arg("-thumb");
        if (!string.IsNullOrEmpty(tharg))
        {
            cam.cullingMask = ~0; cam.fieldOfView = F("-thumbfov", 70);
            var trt2 = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
            var ttx2 = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            int k = 0;
            foreach (var s in tharg.Split(';'))
            {
                var v = s.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                cam.transform.SetPositionAndRotation(new Vector3(v[0], v[1], v[2]), Quaternion.Euler(v[4], v[3], 0));
                cam.targetTexture = trt2; cam.Render(); cam.targetTexture = null;
                RenderTexture.active = trt2; ttx2.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); ttx2.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(outDir, $"thumb{k++}.jpg"), ttx2.EncodeToJPG(88));
            }
        }
        if (Arg("-lmview") != null)
        {
            var v = Arg("-lmview").Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            cam.cullingMask = ~0; cam.fieldOfView = 70; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
            cam.transform.SetPositionAndRotation(new Vector3(v[0], v[1], v[2]), Quaternion.Euler(v[4], v[3], 0));
            var sh = Shader.Find("Hidden/LMView");
            var lrt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var ltx = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            var lmx = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            lmx.LoadImage(File.ReadAllBytes(Arg("-lmpng")));
            Shader.SetGlobalTexture("_LMX", lmx);
            for (int mode = 0; mode < 2; mode++)
            {
                Shader.SetGlobalFloat("_LMSrc", mode);
                cam.targetTexture = lrt; cam.RenderWithShader(sh, ""); cam.targetTexture = null;
                RenderTexture.active = lrt; ltx.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); ltx.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(outDir, $"lmview{mode}.jpg"), ltx.EncodeToJPG(90));
            }
            cam.clearFlags = CameraClearFlags.Skybox;
        }
        var mid = reach.Aggregate(Vector3.zero, (a, kv) => a + P(kv.Key, kv.Value)) / reach.Count;
        var far = reach.OrderByDescending(kv => (P(kv.Key, kv.Value) - mid).sqrMagnitude).First();
        var from = P(far.Key, far.Value) + Vector3.up * 1.6f;
        cam.cullingMask = ~0; cam.fieldOfView = 70;
        cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(new Vector3(mid.x, from.y - 0.35f, mid.z) - from));
        var trt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
        cam.targetTexture = trt; cam.Render(); cam.targetTexture = null;
        var ttx = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        RenderTexture.active = trt; ttx.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); ttx.Apply(); RenderTexture.active = null;
        File.WriteAllBytes(Path.Combine(outDir, "thumb.jpg"), ttx.EncodeToJPG(88));

        // ---------- binary + json ----------
        var sb = new StringBuilder();
        using (var bw = new BinaryWriter(File.Create(Path.Combine(outDir, "world.bin"))))
        {
            var gj = new List<string>();
            foreach (var g in groups.Values.OrderBy(g => mats[g.mat].mode))
            {
                long off = bw.BaseStream.Position;
                foreach (var v in g.p) { bw.Write(v.x); bw.Write(v.y); bw.Write(v.z); }
                foreach (var v in g.uv) { bw.Write(v.x); bw.Write(v.y); }
                foreach (var v in g.uv2) { bw.Write(v.x); bw.Write(v.y); }
                foreach (var c in g.c) { bw.Write(c.r); bw.Write(c.g); bw.Write(c.b); }
                if (!v1) foreach (var v in g.n) { bw.Write(v.x); bw.Write(v.y); bw.Write(v.z); }
                foreach (var i in g.idx) bw.Write((uint)i);
                var bc = new Vector3(g.p.Average(v => v.x), g.p.Average(v => v.y), g.p.Average(v => v.z));
                gj.Add($"{{\"m\":{g.mat},\"lm\":{g.lm},\"it\":{g.it},\"o\":{off},\"vc\":{g.p.Count},\"ic\":{g.idx.Count},\"c\":[{N(bc.x)},{N(bc.y)},{N(bc.z)}]}}");
            }
            sb.Append("{\"groups\":[").Append(string.Join(",", gj)).Append("]");
        }
        sb.Append(",\"mats\":[").Append(string.Join(",", mats.Select(M =>
        {
            var c = M.color.linear; var e = M.emis.linear;
            return $"{{\"t\":{M.tex},\"et\":{M.emTex},\"c\":[{N(c.r)},{N(c.g)},{N(c.b)},{N(M.color.a)}],\"e\":[{N(e.r)},{N(e.g)},{N(e.b)}],\"mode\":{M.mode},\"cut\":{N(M.cut)},\"two\":{(M.twoSided ? 1 : 0) + (M.glass ? ",\u0022g\u0022:1" : "")}}}";
        }))).Append("]");
        sb.Append(",\"tex\":[").Append(string.Join(",", texFiles.Select(f => $"\"{f}\""))).Append("]");
        sb.Append(",\"lm\":[").Append(string.Join(",", lmFiles.Select(f => f == null ? "null" : $"\"{f}\""))).Append("]");
        sb.Append(",\"lms\":[").Append(string.Join(",", lmScale.Select(N))).Append("]");
        var hs = new string[nx * nz];
        for (int iz = 0; iz < nz; iz++) for (int ix = 0; ix < nx; ix++) hs[iz * nx + ix] = reach.TryGetValue((ix, iz), out var y) ? N(y) : "null";
        sb.Append($",\"grid\":{{\"x0\":{N(B.min.x)},\"z0\":{N(B.min.z)},\"step\":{N(step)},\"nx\":{nx},\"nz\":{nz},\"h\":[{string.Join(",", hs)}]}}");
        // realtime lights (baked ones are already in the lightmaps); colour as Unity's linear-space lighting uses it
        var lj = new List<string>();
        foreach (var L in UnityEngine.Object.FindObjectsOfType<Light>())
        {
            if (!L.enabled || !L.gameObject.activeInHierarchy || L.lightmapBakeType == LightmapBakeType.Baked || L.type == LightType.Area) continue;
            var cc = L.color * L.intensity;
            if (!GraphicsSettings.lightsUseLinearIntensity) cc = new Color(Mathf.GammaToLinearSpace(cc.r), Mathf.GammaToLinearSpace(cc.g), Mathf.GammaToLinearSpace(cc.b));
            else cc = L.color.linear * L.intensity;
            var pp = L.transform.position; var dd = L.transform.forward;
            int ty = L.type == LightType.Directional ? 0 : L.type == LightType.Point ? 1 : 2;
            float co = Mathf.Cos(L.spotAngle * .5f * Mathf.Deg2Rad), ci = Mathf.Cos(L.innerSpotAngle * .5f * Mathf.Deg2Rad);
            lj.Add($"{{\"t\":{ty},\"p\":[{N(pp.x)},{N(pp.y)},{N(pp.z)}],\"d\":[{N(dd.x)},{N(dd.y)},{N(dd.z)}],\"c\":[{N(cc.r)},{N(cc.g)},{N(cc.b)}],\"r\":{N(L.range)},\"co\":{N(co)},\"ci\":{N(ci)}}}");
            Debug.Log($"[WE] realtime light {L.name} {L.type} I={L.intensity} range={L.range} mode={L.lightmapBakeType}");
        }
        if (!v1) sb.Append(",\"v\":2,\"lights\":[").Append(string.Join(",", lj)).Append("]");
        if (items.Count > 0) sb.Append(",\"items\":[").Append(string.Join(",", items.Select(x => $"{{\"k\":\"{x.kind}\",\"mv\":{(x.mv ? 1 : 0)}}}"))).Append("]");
        sb.Append($",\"spawn\":[{N(start3.x)},{N(start3.y)},{N(start3.z)},{N(spawnYaw)}],\"eye\":{N(eye)}}}");
        File.WriteAllText(Path.Combine(outDir, "world.json"), sb.ToString());
        Debug.Log("[WE] ALL DONE");
    }
}
