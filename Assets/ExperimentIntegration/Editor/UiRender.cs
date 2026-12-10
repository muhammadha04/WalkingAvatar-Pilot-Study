using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WalkingEyeExperiment.UI;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>Renders a researcher screen to a PNG outside Play Mode, so the interface can be looked at and
    /// checked for clipping, overlap and alignment rather than assumed correct from the code.
    ///
    /// Request file: Temp/ui_render.request, one job per line, semicolon-separated:
    ///   screen=Experiment;width=1280;height=900;tag=experiment
    /// Output: Logs/ui_render/&lt;tag&gt;.png and result.txt.</summary>
    [InitializeOnLoad]
    static class UiRender
    {
        const string RequestPath = "Temp/ui_render.request";
        const string OutDir = "Logs/ui_render";
        static double next;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        static UiRender() { EditorApplication.update += Poll; }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < next) return;
            next = EditorApplication.timeSinceStartup + 1;
            if (!File.Exists(RequestPath)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            string arg;
            try { arg = File.ReadAllText(RequestPath).Trim(); File.Delete(RequestPath); } catch { return; }
            foreach (var line in arg.Split('\n')) if (line.Trim().Length > 0) Run(line.Trim());
        }

        static void Run(string job)
        {
            var log = new StringBuilder();
            Directory.CreateDirectory(OutDir);
            Scene scene = default;
            try
            {
                var args = job.Split(';').Select(s => s.Split('=')).Where(kv => kv.Length == 2)
                              .ToDictionary(kv => kv[0].Trim(), kv => kv[1].Trim());
                string Arg(string k, string d) => args.TryGetValue(k, out var v) && v.Length > 0 ? v : d;

                bool participant = Arg("participant", "0") == "1";
                var screen = participant ? ResearcherUI.Screen.Overview
                    : (ResearcherUI.Screen)Enum.Parse(typeof(ResearcherUI.Screen), Arg("screen", "Overview"), true);
                int w = int.Parse(Arg("width", "1280"), C), h = int.Parse(Arg("height", "900"), C);
                string tag = Arg("tag", participant ? "participant" : screen.ToString().ToLowerInvariant());

                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                var camGo = new GameObject("UI Camera");
                SceneManager.MoveGameObjectToScene(camGo, scene);
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = DesignSystem.AppBackground;
                cam.orthographic = true;
                // Only the UI layer: otherwise whatever is in the currently open scene renders behind the interface.
                cam.cullingMask = 1 << 5;

                var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                SceneManager.MoveGameObjectToScene(canvasGo, scene);
                var canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 10f;
                var scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(ResearcherUI.DesignWidth, ResearcherUI.DesignHeight);
                scaler.matchWidthOrHeight = .5f;

                if (participant)
                {
                    // The participant panel is a world-space object in the headset; flatten it onto this camera so
                    // it can be looked at the same way as the researcher screens.
                    var pr = ParticipantResponseUI.Create(null, cam);
                    pr.SetVisible(true);
                    pr.ShowChosen(ResponseDirection.Left);
                    var pc = pr.CanvasRef;
                    pc.renderMode = RenderMode.ScreenSpaceCamera;
                    pc.worldCamera = cam;
                    pc.planeDistance = 10f;
                    var prt = (RectTransform)pc.transform;
                    prt.localScale = Vector3.one;
                    foreach (var t in pc.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 5;
                    Canvas.ForceUpdateCanvases();
                    var prt2 = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
                    cam.targetTexture = prt2; cam.Render();
                    RenderTexture.active = prt2;
                    var pshot = new Texture2D(w, h, TextureFormat.RGB24, false);
                    pshot.ReadPixels(new Rect(0, 0, w, h), 0, 0); pshot.Apply();
                    RenderTexture.active = null; cam.targetTexture = null;
                    File.WriteAllBytes(Path.Combine(OutDir, tag + ".png"), pshot.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(pshot); UnityEngine.Object.DestroyImmediate(prt2);
                    log.AppendLine($"OK participant panel {w}x{h} -> {tag}.png");
                    return;
                }
                var ui = ResearcherUI.Create(canvasGo.transform);
                foreach (var t in canvasGo.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 5;
                // Stand-ins so the screens show their real states rather than every row reading "unknown".
                ui.GetMotionReport = () => MotionValidation.Check(MocapClipLibrary.Load(), PerceptionPilotDemoRunner.DetectionConditions);
                ui.HeadsetConnected = () => false;
                ui.ControllersConnected = () => false;
                ui.GazeConnected = () => false;
                ui.LastSessionSummary = () => "No session recorded yet.";
                ui.StartPractice = () => { }; ui.StartSession = () => { }; ui.OpenMotionInspector = () => { };
                ui.Show(screen);
                foreach (var t in canvasGo.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 5;

                Canvas.ForceUpdateCanvases();
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var shot = new Texture2D(w, h, TextureFormat.RGB24, false);
                shot.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                shot.Apply();
                RenderTexture.active = null;
                cam.targetTexture = null;

                string path = Path.Combine(OutDir, tag + ".png");
                File.WriteAllBytes(path, shot.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(shot);
                UnityEngine.Object.DestroyImmediate(rt);
                log.AppendLine($"OK {screen} {w}x{h} -> {tag}.png");
                log.Append(Audit(ui));
            }
            catch (Exception e) { log.AppendLine("ERROR " + e); }
            finally
            {
                if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
                File.AppendAllText(Path.Combine(OutDir, "result.txt"), DateTime.Now.ToString("o") + " [" + job + "]\n" + log);
            }
        }

        /// <summary>Geometry checks the eye can miss: anything outside the frame, or two texts overlapping.</summary>
        static string Audit(ResearcherUI ui)
        {
            var sb = new StringBuilder();
            var rects = ui.GetComponentsInChildren<RectTransform>(true);
            var frame = new Rect(0, 0, ResearcherUI.DesignWidth, ResearcherUI.DesignHeight);
            var corners = new Vector3[4];
            int outside = 0;
            foreach (var r in rects)
            {
                if (!r.gameObject.activeInHierarchy) continue;
                r.GetWorldCorners(corners);
                var local = new Rect(corners[0].x + ResearcherUI.DesignWidth / 2f,
                                     corners[0].y + ResearcherUI.DesignHeight / 2f,
                                     corners[2].x - corners[0].x, corners[2].y - corners[0].y);
                if (local.xMin < -1f || local.yMin < -1f || local.xMax > frame.width + 1f || local.yMax > frame.height + 1f)
                { sb.AppendLine($"  OUTSIDE  {PathOf(r)}  {local}"); outside++; }
            }
            // Overlap between text blocks: the defect a glance misses and a screenshot shows only once you look.
            var texts = ui.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)
                          .Where(t => t.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(t.text)).ToArray();
            int overlaps = 0;
            for (int a = 0; a < texts.Length; a++)
                for (int b = a + 1; b < texts.Length; b++)
                {
                    if (texts[a].transform.IsChildOf(texts[b].transform) || texts[b].transform.IsChildOf(texts[a].transform)) continue;
                    var ra = WorldRect(texts[a].rectTransform, corners);
                    var rb = WorldRect(texts[b].rectTransform, corners);
                    // Shrink by the usual padding so merely adjacent rows are not reported.
                    ra.min += new Vector2(2f, 2f); ra.max -= new Vector2(2f, 2f);
                    rb.min += new Vector2(2f, 2f); rb.max -= new Vector2(2f, 2f);
                    if (!ra.Overlaps(rb)) continue;
                    sb.AppendLine($"  OVERLAP  \"{Trim(texts[a].text)}\"  x  \"{Trim(texts[b].text)}\"");
                    overlaps++;
                }
            sb.Insert(0, (outside == 0 ? "  layout: nothing outside the frame" : $"  layout: {outside} element(s) outside the frame")
                       + (overlaps == 0 ? ", no overlapping text\n" : $", {overlaps} overlapping text pair(s)\n"));
            return sb.ToString();
        }

        static Rect WorldRect(RectTransform rt, Vector3[] corners)
        {
            rt.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

        static string Trim(string s) => s.Length <= 28 ? s.Replace("\n", " ") : s.Substring(0, 28).Replace("\n", " ") + "…";

        static string PathOf(Transform t)
        {
            var parts = new System.Collections.Generic.List<string>();
            for (var c = t; c != null && parts.Count < 5; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
