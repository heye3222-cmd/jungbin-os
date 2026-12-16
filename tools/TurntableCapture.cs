// Renders a 360° turntable (N frames) of the avatar for each outfit animation.
// Run: Unity -batchmode -projectPath <copy> -executeMethod TurntableCapture.Run -quit
//      -scene Assets/x.unity -clips "a.anim|b.anim" -keys "base|shirt" -out <dir> -frames 72 -w 1200 -h 1800 -bg 0F1119
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class TurntableCapture
{
    static string Arg(string name, string def = null)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
    }

    public static void Run()
    {
        try { Capture(); }
        catch (Exception e) { Debug.LogError("[TT] FAILED " + e); EditorApplication.Exit(1); }
    }

    // write a humanoid clip's first-frame muscle values straight into the avatar's bones
    static void ApplyHumanClip(Animator an, AnimationClip clip)
    {
        var h = new HumanPoseHandler(an.avatar, an.transform);
        var hp = new HumanPose();
        h.GetHumanPose(ref hp);
        var names = HumanTrait.MuscleName;
        int n = 0;
        foreach (var b in AnimationUtility.GetCurveBindings(clip))
        {
            string nm = b.propertyName;
            if (nm.StartsWith("LeftHand.")) nm = "Left " + nm.Substring(9).Replace('.', ' ');
            else if (nm.StartsWith("RightHand.")) nm = "Right " + nm.Substring(10).Replace('.', ' ');
            int idx = Array.IndexOf(names, nm);
            if (idx < 0) continue;
            hp.muscles[idx] = AnimationUtility.GetEditorCurve(clip, b).Evaluate(0);
            n++;
        }
        var la = an.GetBoneTransform(HumanBodyBones.LeftLowerArm); var lh = an.GetBoneTransform(HumanBodyBones.LeftHand);
        Debug.Log($"[TT] before: lowerArm {la.position} hand {lh.position} ({lh.name} under {lh.parent.name})");
        h.SetHumanPose(ref hp);
        Debug.Log($"[TT] after: lowerArm {la.position} hand {lh.position}");
        Debug.Log($"[TT] pose {clip.name}: {n} muscles (human {an.isHuman}, avatar {an.avatar?.name})");
    }

    // outfit clips only switch objects on/off and set body blendshapes
    static void ApplyToggles(Transform root, AnimationClip clip)
    {
        foreach (var b in AnimationUtility.GetCurveBindings(clip))
        {
            var tr = string.IsNullOrEmpty(b.path) ? root : root.Find(b.path);
            if (tr == null) { Debug.LogWarning("[TT] missing " + b.path); continue; }
            float v = AnimationUtility.GetEditorCurve(clip, b).Evaluate(0);
            if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive") tr.gameObject.SetActive(v > 0.5f);
            else if (b.type == typeof(SkinnedMeshRenderer) && b.propertyName.StartsWith("blendShape."))
            {
                var smr = tr.GetComponent<SkinnedMeshRenderer>();
                int i = smr.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring(11));
                if (i >= 0) smr.SetBlendShapeWeight(i, v);
                else Debug.Log($"[TT] shape not on {b.path}: {b.propertyName} (has: {string.Join(",", Enumerable.Range(0, smr.sharedMesh.blendShapeCount).Select(smr.sharedMesh.GetBlendShapeName).Where(n => n.ToLower().Contains(b.propertyName.Substring(11).ToLower().Split('_')[0].ToLower())).Take(12))})");
            }
            else Debug.Log("[TT] skipped " + b.path + " " + b.propertyName);
        }
    }

    static int Depth(Transform x) { int d = 0; while (x.parent) { d++; x = x.parent; } return d; }

    static void Capture()
    {
        string scene = Arg("-scene");
        string[] clipPaths = Arg("-clips").Split('|');
        string[] keys = Arg("-keys").Split('|');
        string outDir = Arg("-out");
        int frames = int.Parse(Arg("-frames", "72"));
        int W = int.Parse(Arg("-w", "1200")), H = int.Parse(Arg("-h", "1800"));
        int SS = int.Parse(Arg("-ss", "2"));
        float fov = float.Parse(Arg("-fov", "16"));
        ColorUtility.TryParseHtmlString("#" + Arg("-bg", "0F1119"), out Color bg);
        bg.a = 1;

        // -prefab: stand an untouched prefab in an empty scene (base models that ship without a scene)
        if (Arg("-prefab") != null)
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            if (Arg("-reimport") != null) AssetDatabase.ImportAsset(Path.GetDirectoryName(Arg("-prefab")).Replace((char)92, (char)47), ImportAssetOptions.ForceUpdate | ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceSynchronousImport);
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(Arg("-prefab")); if (!pf) throw new Exception("prefab not found");
            var go0 = UnityEngine.Object.Instantiate(pf, Vector3.zero, Quaternion.identity); go0.name = pf.name;
            foreach (Transform k in go0.transform) Debug.Log($"[TT] child {k.name} active={k.gameObject.activeSelf}");
        }
        else EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);

        // avatar root = the object that holds both the closet ("옷장") and Body_base
        var all = UnityEngine.Object.FindObjectsOfType<Transform>(true);
        Transform BodyOf(Transform t) => t.Find("Body_base") ?? t.Find("Body_2") ?? t.Find("Body");   // Shinano, Sio, Minase
        var root = all.FirstOrDefault(t => t.Find("옷장") != null && BodyOf(t) != null && t.GetComponent<Animator>())
            ?? all.First(t => BodyOf(t) != null && t.GetComponent<Animator>() && t.gameObject.activeInHierarchy);   // base model: no closet
        Debug.Log("[TT] root " + root.name);

        foreach (var c in UnityEngine.Object.FindObjectsOfType<Camera>(true)) c.enabled = false;
        var light = UnityEngine.Object.FindObjectsOfType<Light>(true).FirstOrDefault(l => l.type == LightType.Directional && l.isActiveAndEnabled);
        // only the avatar is drawn: photo backdrops, canvases and other props in the scene stay out
        foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>()) if (!r.transform.IsChildOf(root)) r.enabled = false;
        foreach (var c in UnityEngine.Object.FindObjectsOfType<Canvas>()) if (!c.transform.IsChildOf(root)) c.enabled = false;
        // -studio: one plain white light from the front instead of the scene's own (too dark / tinted scenes)
        if (Arg("-studio") != null)
        {
            foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>()) l.enabled = false;
            light = new GameObject("TT_Light").AddComponent<Light>(); light.type = LightType.Directional; light.color = Color.white;
            light.intensity = float.Parse(Arg("-studio"), System.Globalization.CultureInfo.InvariantCulture); light.shadows = LightShadows.None;
            light.transform.rotation = root.rotation * Quaternion.Euler(38, 180 - 28, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(.42f, .43f, .47f); RenderSettings.fog = false;
            LightmapSettings.lightProbes = null;
        }
        Quaternion lightRot0 = light ? light.transform.rotation : Quaternion.identity;
        Quaternion rot0 = root.rotation;
        Vector3 pivot = root.position;

        // "-clips none": render the scene as it is (base model)
        var clips = clipPaths.Select(p => p == "none" ? null : AssetDatabase.LoadAssetAtPath<AnimationClip>(p)).ToArray();
        string[] posePaths = (Arg("-poses", "") ?? "").Split(new[]{'|'}, StringSplitOptions.RemoveEmptyEntries);
        var poses = posePaths.Select(p => AssetDatabase.LoadAssetAtPath<AnimationClip>(p)).ToArray();
        for (int k = 0; k < poses.Length; k++) if (poses[k] == null) throw new Exception("pose not found " + posePaths[k]);
        bool poseTest = Arg("-posetest") != null;
        // jobs: (pose, outfit, folder)
        var jobs = new System.Collections.Generic.List<(AnimationClip pose, AnimationClip outfit, string key)>();
        if (poseTest) for (int k = 0; k < poses.Length; k++) jobs.Add((poses[k], clips[0], "pose" + k));
        else for (int k = 0; k < clips.Length; k++) jobs.Add((poses.Length > 0 ? poses[0] : null, clips[k], keys[k]));
        Vector3 pos0 = root.localPosition;
        // outfit armatures follow the body like Modular Avatar's merge: keep each outfit bone's
        // offset to the body bone of the same name, measured in the scene as saved
        var baseArm = root.Find("Armature");
        var baseBones = baseArm.GetComponentsInChildren<Transform>(true).GroupBy(x => x.name).ToDictionary(g => g.Key, g => g.First());
        var follow = root.GetComponentsInChildren<Transform>(true)
            .Where(x => !x.IsChildOf(baseArm) && baseBones.ContainsKey(x.name) && x.name != "Armature")
            .Select(x => (bone: x, target: baseBones[x.name], depth: Depth(x),
                          off: Matrix4x4.Inverse(baseBones[x.name].localToWorldMatrix) * x.localToWorldMatrix))
            .OrderBy(x => x.depth).ToList();
        // outfit bones named differently from the body: pair them with the humanoid body bone at the same spot
        var anim = root.GetComponent<Animator>();
        var human = Enum.GetValues(typeof(HumanBodyBones)).Cast<HumanBodyBones>()
            .Where(h => h != HumanBodyBones.LastBone).Select(h => anim.GetBoneTransform(h)).Where(x => x).ToList();
        var taken = new HashSet<Transform>(follow.Select(x => x.bone));
        int byPos = 0;
        foreach (var arm in root.GetComponentsInChildren<Transform>(true).Where(x => x.name == "Armature" && x != baseArm))
            foreach (var x in arm.GetComponentsInChildren<Transform>(true))
            {
                if (x == arm || taken.Contains(x)) continue;
                var hb = human.OrderBy(h => (h.position - x.position).sqrMagnitude).First();
                if ((hb.position - x.position).magnitude > 0.004f) continue;
                // only if no ancestor already follows the same body bone (that ancestor carries it along)
                bool covered = false;
                for (var a = x.parent; a && a != arm; a = a.parent) if (taken.Contains(a) && follow.Any(f => f.bone == a && f.target == hb)) { covered = true; break; }
                if (covered) continue;
                follow.Add((x, hb, Depth(x), Matrix4x4.Inverse(hb.localToWorldMatrix) * x.localToWorldMatrix));
                taken.Add(x); byPos++;
            }
        follow = follow.OrderBy(x => x.depth).ToList();
        // scene state to return to before each outfit (VRChat resets what an outfit clip doesn't set)
        var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(s => s.sharedMesh).ToList();
        var shapes0 = smrs.Select(s => Enumerable.Range(0, s.sharedMesh.blendShapeCount).Select(s.GetBlendShapeWeight).ToArray()).ToList();
        var gos = root.GetComponentsInChildren<Transform>(true).Select(x => x.gameObject).ToList();
        var active0 = gos.Select(g => g.activeSelf).ToList();
        if (Arg("-listshapes") != null) foreach (var sm in smrs) Debug.Log("[TT] shapes " + sm.name + ": " + string.Join(",", Enumerable.Range(0, sm.sharedMesh.blendShapeCount).Select(sm.sharedMesh.GetBlendShapeName).Where(n => n.ToLower().Contains("breast") || n.ToLower().Contains("bust"))));
        // PhysBone chains hang by gravity in game; without physics keep each chain bone's saved world rotation
        var humanSet = new HashSet<Transform>(human);
        var pbBones = new List<(Transform t, Quaternion rot, int depth)>();
        var claimed = new HashSet<Transform>();
        var chains = new List<(Transform r, Transform tip, List<(Transform x, Quaternion rot, int d)> bones)>();
        foreach (var c in root.GetComponentsInChildren<Component>(true).Where(k => k && k.GetType().Name == "VRCPhysBone"))
        {
            var f = c.GetType().GetField("rootTransform");
            var rt = f?.GetValue(c) as Transform;
            var r = rt ? rt : c.transform;               // Unity's "missing" reference isn't C# null
            if (Arg("-nopb") != null) break;
            // a chain that holds body bones or outfit bones that follow the body would freeze limbs: skip it
            if (r.GetComponentsInChildren<Transform>(true).Any(x => humanSet.Contains(x) || taken.Contains(x))) { Debug.Log($"[TT] physbone skipped (holds body bones): {r.name}"); continue; }
            if (claimed.Contains(r)) continue;
            var bones = r.GetComponentsInChildren<Transform>(true).Where(x => !humanSet.Contains(x) && !taken.Contains(x) && claimed.Add(x))
                         .Select(x => (x, x.rotation, Depth(x))).OrderBy(x => x.Item3).ToList();
            if (bones.Count == 0) continue;
            var tip = bones.OrderByDescending(b => b.Item3).First().x;
            chains.Add((r, tip, bones));
            pbBones.AddRange(bones);
            if (Arg("-listpb") != null) Debug.Log($"[TT] chain {r.name} n={bones.Count} y={(tip.position - r.position).normalized.y:F2}");
        }
        chains = chains.OrderBy(ch => Depth(ch.r)).ToList();
        Debug.Log($"[TT] physbone bones kept hanging: {pbBones.Count} in {chains.Count} chains");
        Debug.Log($"[TT] outfit bones following the body: {follow.Count} ({byPos} matched by position)");
        System.Action<AnimationClip, AnimationClip> apply = (pose, outfit) => {
            root.localPosition = pos0; root.rotation = rot0;
            for (int s = 0; s < smrs.Count; s++) for (int b = 0; b < shapes0[s].Length; b++) smrs[s].SetBlendShapeWeight(b, shapes0[s][b]);
            for (int g = 0; g < gos.Count; g++) if (gos[g].activeSelf != active0[g]) gos[g].SetActive(active0[g]);
            if (outfit) ApplyToggles(root, outfit);
            foreach (var kv in (Arg("-shapeall", "") ?? "").Split(new[]{(char)44}, StringSplitOptions.RemoveEmptyEntries)) { var q = kv.Split((char)61); foreach (var sm in smrs) { int ix = sm.sharedMesh.GetBlendShapeIndex(q[0]); if (ix >= 0) sm.SetBlendShapeWeight(ix, float.Parse(q[1])); } }
            foreach (var pth in (Arg("-on", "") ?? "").Split(new[]{(char)124}, StringSplitOptions.RemoveEmptyEntries)) { var o = root.Find(pth); if (o) o.gameObject.SetActive(true); else Debug.Log("[TT] on not found " + pth); }
            foreach (var pth in (Arg("-off", "") ?? "").Split(new[]{'|'}, StringSplitOptions.RemoveEmptyEntries)) { var o = root.Find(pth); if (o) o.gameObject.SetActive(false); else Debug.Log("[TT] off not found " + pth); }
            // -extra "Body_base:Shape=100,Shape2=50" : extra shape values on top of the outfit clip
            var ex = Arg("-extra");
            if (ex != null) { var sp = ex.Split(':'); var sm = root.Find(sp[0])?.GetComponent<SkinnedMeshRenderer>();
                foreach (var kv in sp[1].Split(',')) { var q = kv.Split('='); int ix = sm.sharedMesh.GetBlendShapeIndex(q[0]); if (ix >= 0) sm.SetBlendShapeWeight(ix, float.Parse(q[1])); else Debug.Log("[TT] extra shape missing " + q[0]); } }   // never SampleAnimation here: it resets the humanoid pose
            if (pose) ApplyHumanClip(root.GetComponent<Animator>(), pose);
            root.localPosition = pos0; root.rotation = rot0;
            foreach (var f in follow)
            {
                var m = f.target.localToWorldMatrix * f.off;
                f.bone.SetPositionAndRotation(m.GetColumn(3), m.rotation);
            }
            // each chain: keep it at its saved world rotation, or let it follow its parent, whichever hangs lower
            int kept = 0;
            foreach (var ch in chains)
            {
                var locals = ch.bones.Select(b => b.x.localRotation).ToList();
                float followY = (ch.tip.position - ch.r.position).normalized.y;
                foreach (var b in ch.bones) b.x.rotation = b.rot;
                float restY = (ch.tip.position - ch.r.position).normalized.y;
                if (ch.tip == ch.r || restY <= followY + 0.02f) { kept++; continue; }
                for (int i = 0; i < ch.bones.Count; i++) ch.bones[i].x.localRotation = locals[i];
            }
            var hang = (Arg("-hang", "") ?? "").Split(new[]{','}, StringSplitOptions.RemoveEmptyEntries);
            foreach (var ch in chains.Where(ch => hang.Any(h => ch.r.name.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                var down = (Vector3.down - root.forward * float.Parse(Arg("-hangback", "0.15"))).normalized;
                foreach (var b in ch.bones)
                {
                    var kid = ch.bones.FirstOrDefault(k => k.x.parent == b.x).x;
                    if (!kid) continue;
                    var dir = kid.position - b.x.position;
                    if (dir.sqrMagnitude < 1e-8f) continue;
                    b.x.rotation = Quaternion.FromToRotation(dir, down) * b.x.rotation;
                }
            }
            foreach (var f in follow)   // again, for outfit bones that sit on a chain kept above
            {
                var m = f.target.localToWorldMatrix * f.off;
                f.bone.SetPositionAndRotation(m.GetColumn(3), m.rotation);
            }

        };
        for (int k = 0; k < clips.Length; k++) if (clips[k] == null && clipPaths[k] != "none") throw new Exception("clip not found " + clipPaths[k]);

        // one framing for every outfit, so switching outfits keeps the same scale
        float yMin = float.MaxValue, yMax = float.MinValue, radius = 0;
        var baked = new Mesh();
        var radii = new List<float>();
        // the body's own height sets the limits, so props parked far away don't widen the shot
        apply(jobs[0].pose, jobs[0].outfit);
        var body = BodyOf(root).GetComponent<SkinnedMeshRenderer>();
        body.BakeMesh(baked, true);
        var bm = body.transform.localToWorldMatrix;
        float bTop = baked.vertices.Max(v => bm.MultiplyPoint3x4(v).y), bBot = baked.vertices.Min(v => bm.MultiplyPoint3x4(v).y);
        float bodyH = bTop - bBot;
        Debug.Log($"[TT] body {bBot:F3}..{bTop:F3}");
        foreach (var job in jobs)
        {
            apply(job.pose, job.outfit);
            foreach (var r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                Vector3[] vs; Matrix4x4 m;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh) {
                    smr.BakeMesh(baked, true); vs = baked.vertices; m = smr.transform.localToWorldMatrix;
                } else if (r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh) {
                    vs = mf.sharedMesh.vertices; m = r.transform.localToWorldMatrix;
                } else continue;
                foreach (var v0 in vs) {
                    var v = m.MultiplyPoint3x4(v0);
                    if (v.y > bTop + bodyH * 0.25f || v.y < bBot - bodyH * 0.05f || new Vector2(v.x - pivot.x, v.z - pivot.z).magnitude > bodyH * 0.6f) continue;
                    yMin = Mathf.Min(yMin, v.y); yMax = Mathf.Max(yMax, v.y);
                    radii.Add(new Vector2(v.x - pivot.x, v.z - pivot.z).magnitude);
                }
            }
        }
        radii.Sort();
        radius = radii.Count > 0 ? radii[(int)(radii.Count * float.Parse(Arg("-rp", "0.995")))] : 0.3f;   // ignore a few stray vertices
        float height = (yMax - yMin) * float.Parse(Arg("-pad", "1.08"));
        Debug.Log($"[TT] bounds y {yMin:F3}..{yMax:F3} radius {radius:F3}");

        var camGo = new GameObject("TT_Cam");
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = fov;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = bg;
        cam.nearClipPlane = 0.05f; cam.farClipPlane = 100;
        cam.allowMSAA = true;
        float aspect = (float)W / H;
        float vHalf = fov * 0.5f * Mathf.Deg2Rad;
        float hHalf = Mathf.Atan(Mathf.Tan(vHalf) * aspect);
        float dist = Mathf.Max(height * 0.5f / Mathf.Tan(vHalf), radius * 1.05f / Mathf.Tan(hHalf)) + radius * 0.5f;
        Vector3 fwd = rot0 * Vector3.forward; fwd.y = 0; fwd.Normalize();
        Vector3 center = new Vector3(pivot.x, (yMin + yMax) * 0.5f, pivot.z);
        cam.transform.position = center + fwd * dist;
        cam.transform.rotation = Quaternion.LookRotation(-fwd, Vector3.up);

        var big = new RenderTexture(W * SS, H * SS, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
        var small = new RenderTexture(W, H, 0, RenderTextureFormat.ARGB32);
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        cam.targetTexture = big;

        foreach (var job in jobs)
        {
            apply(job.pose, job.outfit);
            string dir = Path.Combine(outDir, job.key);
            Directory.CreateDirectory(dir);
            for (int i = 0; i < frames; i++)
            {
                // the avatar turns; the light turns with it so every side is lit the same way
                var turn = Quaternion.Euler(0, -360f * i / frames, 0);
                root.rotation = turn * rot0;
                root.position = pivot;
                if (light && Arg("-studio") == null) light.transform.rotation = turn * lightRot0;   // the studio light stays by the camera
                cam.Render();
                // supersampled render -> halve with box filter steps
                RenderTexture src = big;
                int w = big.width, h = big.height;
                RenderTexture tmp = null;
                while (w > W * 1.01f)
                {
                    w = Mathf.Max(W, w / 2); h = Mathf.Max(H, h / 2);
                    var next = (w == W) ? small : RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                    next.filterMode = FilterMode.Bilinear; src.filterMode = FilterMode.Bilinear;
                    Graphics.Blit(src, next);
                    if (tmp != null) RenderTexture.ReleaseTemporary(tmp);
                    tmp = next == small ? null : next;
                    src = next;
                }
                RenderTexture.active = src;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, i.ToString("00") + ".jpg"), tex.EncodeToJPG(90));
            }
            Debug.Log("[TT] done " + job.key);
        }
        root.rotation = rot0;
        if (light) light.transform.rotation = lightRot0;
        Debug.Log("[TT] ALL DONE");
        // never save the scene: the copy stays as it was
        EditorApplication.Exit(0);
    }
}
