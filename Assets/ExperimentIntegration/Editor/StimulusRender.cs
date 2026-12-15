using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>
    /// Renders the experiment's stimuli as the participant sees them: the same MocapFigure (point-light, stick figure) and
    /// MocapAvatarDriver (realistic character) the runner uses, placed the way the runner places a trial (T0 at the junction
    /// cutoffDistance ahead of the participant), seen from the participant's eye position, for a list of times relative to T0.
    /// Also measures each image's figure silhouette (centroid, extent) so left- and right-turn stimuli can be compared before
    /// the cutoff, where they must not differ by anything but the motion.
    /// Trigger: Temp/stimulus_render.request, one job per line:
    ///   clip=&lt;id&gt;;profile=controlled|demo;eye=1.20;dist=4;times=-1,-0.6,-0.3,-0.1,0.4;tag=&lt;prefix&gt;
    /// Output: Logs/stimulus_render/&lt;tag&gt;_grid.png, &lt;tag&gt;_&lt;mode&gt;_&lt;t&gt;.png, silhouettes.csv, result.txt.
    /// </summary>
    [InitializeOnLoad]
    static class StimulusRender
    {
        const string RequestPath = "Temp/stimulus_render.request";
        const string OutDir = "Logs/stimulus_render";
        const int W = 640, H = 480;
        static double next;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        static StimulusRender() { EditorApplication.update += Poll; }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < next) return;
            next = EditorApplication.timeSinceStartup + 1;
            if (!File.Exists(RequestPath)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            string arg = "";
            try { arg = File.ReadAllText(RequestPath).Trim(); File.Delete(RequestPath); } catch { return; }
            foreach (var line in arg.Split('\n')) if (line.Trim().Length > 0) Run(line.Trim());
        }

        static void Run(string job)
        {
            var log = new StringBuilder();
            Directory.CreateDirectory(OutDir);
            Scene scene = default;
            var created = new List<GameObject>();
            var prevProfile = MocapFigure.Profile;
            try
            {
                var args = job.Split(';').Select(s => s.Split('=')).Where(kv => kv.Length == 2).ToDictionary(kv => kv[0].Trim(), kv => kv[1].Trim());
                string Arg(string k, string d) => args.TryGetValue(k, out var v) && v.Length > 0 ? v : d;
                MocapClipLibrary.ClearCache();
                var lib = MocapClipLibrary.Load();
                var clip = lib.Clips.FirstOrDefault(c => c.info.id == Arg("clip", "")) ?? throw new Exception("clip not found: " + Arg("clip", "") +
                    "  | library " + MocapClipLibrary.Folder + " loaded " + lib.Clips.Count + " clips: " +
                    string.Join(", ", lib.Clips.Select(c => c.info.id)) +
                    (string.IsNullOrEmpty(lib.Error) ? "" : "  | error: " + lib.Error));
                MocapFigure.Profile = Arg("profile", "controlled") == "demo" ? StimulusProfile.PassthroughDemo : StimulusProfile.Controlled;
                // Optional simulated retinitis pigmentosa, using the project's own overlay rather than a mock-up.
                Material rpMaterial = null;
                string rp = Arg("rp", "none");
                if (rp != "none")
                {
                    rpMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/ExperimentIntegration/RP/LowVisionOverlayMat.mat");
                    if (rpMaterial)
                    {
                        var ctrlGo = new GameObject("RP Overlay");
                        created.Add(ctrlGo);
                        var ctrl = ctrlGo.AddComponent<PassthroughCameraSamples.MultiObjectDetection.LowVisionOverlayController>();
                        ctrl.overlayMaterial = rpMaterial;
                        ctrl.tunnelFovDegrees = float.Parse(Arg("fov", "15"), C);
                        ctrl.ApplyInspectorSettings();
                        ctrl.ApplySettings(rp == "glaucoma"
                            ? PassthroughCameraSamples.MultiObjectDetection.VisionType.Glaucoma
                            : PassthroughCameraSamples.MultiObjectDetection.VisionType.Severe);
                        log.AppendLine($"  RP simulation: {rp}, tunnel {ctrl.tunnelFovDegrees:0.#} deg");
                    }
                    else log.AppendLine("  RP material not found; rendered without the simulation");
                }
                float eye = float.Parse(Arg("eye", "1.20"), C), dist = float.Parse(Arg("dist", "4"), C);
                float[] times = Arg("times", "-1,-0.6,-0.3,-0.1,0.4").Split(',').Select(x => float.Parse(x, C)).ToArray();
                string tag = Arg("tag", clip.info.id);

                // Character: the one the open scene's platform uses, else the guide clip set's.
                var platform = UnityEngine.Object.FindFirstObjectByType<SeatedWalkingPlatform>(FindObjectsInactive.Include);
                GameObject prefab = platform ? platform.avatarPrefab : null; Avatar rig = platform ? platform.avatarRigAsset : null;
                if (args.TryGetValue("prefab", out var pp)) { prefab = AssetDatabase.LoadAssetAtPath<GameObject>(pp); var an = prefab ? prefab.GetComponentInChildren<Animator>() : null; rig = an ? an.avatar : rig; }
                if (!prefab && MocapClipLibrary.ClipSet) { prefab = MocapClipLibrary.ClipSet.character; rig = MocapClipLibrary.ClipSet.avatar; }
                log.AppendLine($"clip {clip.info.id} maneuver {clip.maneuver} T0 {clip.T0:0.000} source {clip.info.sourceTake} mirrored {clip.info.mirrored} profile {MocapFigure.Profile} character {(prefab ? AssetDatabase.GetAssetPath(prefab) : "none")}");

                scene = EditorSceneManager.NewPreviewScene();
                var figure = MocapFigure.Create(MocapFigure.Mode.PointLight);
                string dots = Arg("dots", "");
                if (dots == "black") figure.SetColour(new Color(.05f, .05f, .06f, 1f));
                else if (dots == "white") figure.SetColour(new Color(.96f, .98f, 1f, 1f));
                created.Add(figure.gameObject);
                SceneManager.MoveGameObjectToScene(figure.gameObject, scene);
                var driver = MocapAvatarDriver.Create(prefab, rig);
                if (driver) { created.Add(driver.gameObject); SceneManager.MoveGameObjectToScene(driver.gameObject, scene); figure.AttachAvatar(driver); }
                if (driver && !driver.Prepare(clip)) log.AppendLine("WARNING realistic avatar cannot play the clip");

                // Controlled environment: uniform grey floor and background, one light from behind the participant along the
                // walking axis (left-right symmetric), so mirrored trials are lit identically.
                // env=open renders the open experimental space the participant actually sits in; env=flat keeps the
                // original uniform grey backdrop, which the silhouette measurement below depends on.
                bool openEnv = Arg("env", "flat") == "open";
                var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); created.Add(floor);
                UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
                Material fm; Texture2D tileTex = null;
                if (openEnv)
                {
                    float half = OpenSpaceEnvironment.GroundHalfExtent;
                    floor.transform.localScale = new Vector3(half / 5f, 1, half / 5f);
                    floor.transform.position = Vector3.zero;
                    tileTex = OpenSpaceEnvironment.CreateTileTexture();
                    fm = OpenSpaceEnvironment.CreateFloorMaterial(tileTex, half);
                }
                else
                {
                    floor.transform.localScale = new Vector3(4, 1, 4); floor.transform.position = new Vector3(0, 0, 8);
                    fm = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color")) { color = new Color(.42f, .43f, .45f) };
                    if (fm.HasProperty("_BaseColor")) fm.SetColor("_BaseColor", new Color(.42f, .43f, .45f));
                }
                floor.GetComponent<MeshRenderer>().sharedMaterial = fm;
                SceneManager.MoveGameObjectToScene(floor, scene);
                var lightGo = new GameObject("Key light"); created.Add(lightGo);
                var light = lightGo.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.2f;
                light.shadows = MocapFigure.Profile == StimulusProfile.PassthroughDemo ? LightShadows.Soft : LightShadows.None;
                lightGo.transform.rotation = MocapFigure.Profile == StimulusProfile.PassthroughDemo ? Quaternion.Euler(55, 35, 0) : Quaternion.Euler(50, 0, 0);
                SceneManager.MoveGameObjectToScene(lightGo, scene);
                var camGo = new GameObject("Participant eye"); created.Add(camGo);
                var cam = camGo.AddComponent<Camera>(); cam.enabled = false; cam.scene = scene;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.30f, .31f, .33f);
                cam.fieldOfView = 60f; cam.nearClipPlane = .05f; cam.farClipPlane = 60f;
                if (openEnv)
                {
                    // A preview scene does not use the global RenderSettings skybox, so the sky is attached to this
                    // camera instead. The far plane has to clear the ground mesh or its edge would show.
                    cam.farClipPlane = OpenSpaceEnvironment.GroundHalfExtent * 2.5f;
                    var skyMat = OpenSpaceEnvironment.CreateSkyInstance();
                    if (skyMat != null)
                    {
                        camGo.AddComponent<Skybox>().material = skyMat;
                        cam.clearFlags = CameraClearFlags.Skybox;
                    }
                    else
                    {
                        cam.backgroundColor = OpenSpaceEnvironment.FloorColour;
                        log.AppendLine("WARNING open environment: Environment/OpenSky.mat is missing, so a flat sky colour was used. Run Walking Study > Environment > Build open-space assets.");
                    }
                    light.intensity = OpenSpaceEnvironment.LightIntensity;
                    light.shadows = OpenSpaceEnvironment.CastBodyShadow ? LightShadows.Soft : LightShadows.None;
                    lightGo.transform.rotation = Quaternion.Euler(62f, 35f, 0f);
                }
                camGo.transform.SetPositionAndRotation(new Vector3(0, eye, 0), Quaternion.Euler(8f, 0, 0));
                SceneManager.MoveGameObjectToScene(camGo, scene);
                // follow=<metres> reproduces LeaderFollowCamera instead of leaving the camera at the origin. Without
                // it a frame well before T0 shows the walker on top of the participant, because a static camera does
                // not hold the following distance the real trial holds; such a frame is not the participant's view.
                float followDist = float.Parse(Arg("follow", "0"), C);
                bool camSeeded = false; float camZLast = 0f;

                // Trial placement exactly as PerceptionPilotDemoRunner.RunTrial: T0 hips at the junction dist ahead.
                var pose = new Vector3[MocapClipLibrary.JointNames.Length];
                var world = new Vector3[pose.Length];
                clip.Sample(clip.T0 + times.Min(), pose);
                float groundOffset = clip.animation ? clip.info.startLevel : clip.info.startLevel - Mathf.Min(pose[MocapClipLibrary.LToe].y, pose[MocapClipLibrary.RToe].y);
                clip.Sample(clip.T0, pose);
                Vector3 atTurn = pose[MocapClipLibrary.Hips];
                bool turning = ManeuverInfoTurn(clip.maneuver);
                Vector3 target = new Vector3(0, 0, turning ? dist : dist - .75f);
                Vector3 origin = target - new Vector3(atTurn.x, 0f, atTurn.z) + Vector3.up * groundOffset;
                figure.GroundY = clip.animation ? clip.info.startLevel : 0f;

                var modes = new[] { MocapFigure.Mode.Realistic, MocapFigure.Mode.PointLight, MocapFigure.Mode.StickFigure };
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                var grid = new Texture2D(W * times.Length, H * modes.Length, TextureFormat.RGB24, false);
                var shot = new Texture2D(W, H, TextureFormat.RGB24, false);
                string csv = Path.Combine(OutDir, "silhouettes.csv");
                if (!File.Exists(csv)) File.WriteAllText(csv, "tag,clip,maneuver,source_take,mirrored,profile,mode,t_rel_T0_s,centroid_x_px,centroid_y_px,min_x_px,max_x_px,min_y_px,max_y_px,pixels\n");
                var bg = cam.backgroundColor;
                for (int m = 0; m < modes.Length; m++)
                {
                    figure.SetMode(modes[m]);
                    // The forward-only clamp is per playback, not per render job: without this reset the second
                    // and third representations inherit the camera position the first one ended at, and their
                    // early frames come out empty.
                    camSeeded = false; camZLast = 0f;
                    for (int i = 0; i < times.Length; i++)
                    {
                        float t = clip.T0 + times[i];
                        clip.Sample(t, pose);
                        if (followDist > 0f)
                        {
                            // One scalar only: distance along the trial's initial walking axis (+Z here). Yaw, pitch,
                            // roll, lateral position and height stay locked, and the camera never moves backwards,
                            // exactly as the runtime camera behaves.
                            float hipsZ = (origin + pose[MocapClipLibrary.Hips]).z;
                            // No clamp at z=0. Clamping there put the camera at the origin whenever the walker
                            // started nearer than followDist, so the first frame showed the walker on top of the
                            // participant and cropped. The runtime camera holds the distance from wherever the rig
                            // actually starts, so the preview must too.
                            float camZ = hipsZ - followDist;
                            if (camSeeded) camZ = Mathf.Max(camZLast, camZ);   // forward-only, as LeaderFollowCamera is
                            camSeeded = true; camZLast = camZ;
                            camGo.transform.position = new Vector3(0f, eye, camZ);
                        }
                        for (int k = 0; k < pose.Length; k++) world[k] = origin + pose[k];
                        figure.SetPose(world);
                        List<GameObject> baked = null;
                        if (modes[m] == MocapFigure.Mode.Realistic && driver)
                        {
                            driver.SetPose(clip, t, origin, Quaternion.identity, world);
                            baked = Bake(driver.gameObject, scene);
                        }
                        cam.targetTexture = rt; cam.Render();
                        if (rpMaterial)
                        {
                            // The participant's view: the project's own low-vision shader over this stimulus.
                            var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0);
                            Graphics.Blit(rt, tmp, rpMaterial);
                            Graphics.Blit(tmp, rt);
                            RenderTexture.ReleaseTemporary(tmp);
                        }
                        var prev = RenderTexture.active; RenderTexture.active = rt;
                        shot.ReadPixels(new Rect(0, 0, W, H), 0, 0); shot.Apply();
                        RenderTexture.active = prev; cam.targetTexture = null;
                        if (baked != null) foreach (var g in baked) { var mf = g.GetComponent<MeshFilter>(); if (mf) UnityEngine.Object.DestroyImmediate(mf.sharedMesh); UnityEngine.Object.DestroyImmediate(g); }
                        if (driver && modes[m] == MocapFigure.Mode.Realistic) foreach (var smr in driver.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.enabled = true;
                        grid.SetPixels(i * W, (modes.Length - 1 - m) * H, W, H, shot.GetPixels());
                        File.WriteAllBytes(Path.Combine(OutDir, $"{tag}_{modes[m]}_{times[i] * 1000:+0;-0}ms.png"), shot.EncodeToPNG());
                        // Silhouette: pixels clearly different from the background and the floor (figure + its contact shadow).
                        var px = shot.GetPixels(); double sx = 0, sy = 0; int cnt = 0, x0 = W, x1 = -1, y0 = H, y1 = -1;
                        // Against the tiled floor there is no single background colour, so the silhouette statistic is
                        // not defined; the frames are still written, the measurement is skipped.
                        if (openEnv) { File.AppendAllText(csv, string.Join(",", tag, clip.info.id, clip.maneuver, clip.info.sourceTake, clip.info.mirrored ? 1 : 0, MocapFigure.Profile, modes[m], times[i].ToString("0.000", C), "", "", "", "", "", "", "") + "\n"); continue; }
                        var floorCol = fm.HasProperty("_BaseColor") ? fm.GetColor("_BaseColor") : fm.color;
                        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
                        {
                            var c = px[y * W + x];
                            float dB = Mathf.Abs(c.r - bg.r) + Mathf.Abs(c.g - bg.g) + Mathf.Abs(c.b - bg.b);
                            float dF = Mathf.Abs(c.r - floorCol.r) + Mathf.Abs(c.g - floorCol.g) + Mathf.Abs(c.b - floorCol.b);
                            if (dB > .12f && dF > .12f) { sx += x; sy += y; cnt++; x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y); }
                        }
                        File.AppendAllText(csv, string.Join(",", tag, clip.info.id, clip.maneuver, clip.info.sourceTake, clip.info.mirrored ? 1 : 0, MocapFigure.Profile, modes[m],
                            times[i].ToString("0.000", C), cnt > 0 ? (sx / cnt).ToString("0.00", C) : "", cnt > 0 ? (sy / cnt).ToString("0.00", C) : "", x0, x1, y0, y1, cnt) + "\n");
                    }
                }
                grid.Apply();
                File.WriteAllBytes(Path.Combine(OutDir, tag + "_grid.png"), grid.EncodeToPNG());
                rt.Release();
                UnityEngine.Object.DestroyImmediate(grid); UnityEngine.Object.DestroyImmediate(shot);
                log.AppendLine($"OK {modes.Length} representations x {times.Length} times -> {tag}_grid.png");
            }
            catch (Exception e) { log.AppendLine("ERROR " + e); Debug.LogError("[StimulusRender] " + e); }
            finally
            {
                MocapFigure.Profile = prevProfile;
                foreach (var g in created) if (g) UnityEngine.Object.DestroyImmediate(g);
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                File.AppendAllText(Path.Combine(OutDir, "result.txt"), DateTime.Now.ToString("o") + " [" + job + "]\n" + log);
            }
        }

        static bool ManeuverInfoTurn(PerceptionPilot.ManeuverType m) => PerceptionPilot.ManeuverInfo.IsTurn(m);

        static List<GameObject> Bake(GameObject avatar, Scene scene)
        {
            var list = new List<GameObject>();
            foreach (var smr in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!smr.enabled || !smr.gameObject.activeInHierarchy) continue;
                smr.enabled = false;
                var mesh = new Mesh();
                smr.BakeMesh(mesh, true);
                var g = new GameObject("baked " + smr.name);
                SceneManager.MoveGameObjectToScene(g, scene);
                g.transform.SetPositionAndRotation(smr.transform.position, smr.transform.rotation);
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = g.AddComponent<MeshRenderer>(); mr.sharedMaterials = smr.sharedMaterials;
                mr.shadowCastingMode = smr.shadowCastingMode; mr.receiveShadows = smr.receiveShadows;
                list.Add(g);
            }
            return list;
        }
    }
}
