using System.Collections.Generic;
using UnityEngine;

namespace WalkingEyeExperiment
{
    /// <summary>Which scene the participant sits in.</summary>
    public enum SceneEnvironment
    {
        /// <summary>Open ground plane under a plain sky. The default for development and pilot testing.</summary>
        OpenSpace,
        /// <summary>The original CGTrader corridor, kept as an alternative.</summary>
        Corridor,
        /// <summary>Headset passthrough (demonstration profile only).</summary>
        Passthrough
    }

    /// <summary>
    /// The open experimental space: one large ground plane with a seamless square-tile material under a plain sky.
    ///
    /// Why it is built this way
    /// -----------------------
    /// The participant has to judge a change of walking direction from the walker alone. Anything in the scene that
    /// correlates with where or when the turn happens is a confound, so this environment deliberately contains no
    /// walls, doors, corners, furniture or landmarks: the tile grid is the only spatial reference, and it is uniform
    /// everywhere, so it supports depth perception and optic flow without marking any location.
    ///
    /// The floor is a single mesh with a repeating material rather than many tile objects, so the tile count costs
    /// nothing on Quest. It is created at the world origin and never parented to the rig or the walker, because a
    /// floor that moved with the camera would cancel exactly the optic flow it is there to provide.
    ///
    /// Shadows: the directional light casts no shadow by default. A cast body shadow would render the walker's
    /// silhouette on the floor, which in the point-light condition would reinstate the shape information that the
    /// condition exists to remove, and would not be equivalent across the three representations. Per-foot contact
    /// shadows, which MocapFigure draws identically in all three, provide ground contact instead.
    /// </summary>
    [DefaultExecutionOrder(-150)]
    public sealed class OpenSpaceEnvironment : MonoBehaviour
    {
        // ---- researcher-configurable (see the Environment panel in the researcher interface) ----
        public static float TileSizeMeters = 1.0f;          // edge length of one square tile
        public static Color FloorColour = new Color(0.655f, 0.645f, 0.620f);  // neutral light beige-grey
        public static float TileContrast = 0.26f;           // 0 = seams invisible, 1 = strong seams
        public static float LightIntensity = 0.85f;
        public static float AmbientIntensity = 0.85f;
        public static bool CastBodyShadow;                  // off by default; see the class note
        public static string SkyboxResource = "Environment/OpenSky";

        /// <summary>Half-size of the ground mesh. Large enough that its edge is far beyond the fade distance.</summary>
        public const float GroundHalfExtent = 1000f;

        const int TileTextureRes = 512;

        static OpenSpaceEnvironment instance;
        GameObject ground;
        Material floorMaterial;
        Texture2D tileTexture;
        Light sun;
        Material previousSkybox;
        bool previousFog;
        readonly List<GameObject> hiddenObjects = new List<GameObject>();
        readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        readonly List<Light> hiddenLights = new List<Light>();
        readonly List<(Camera cam, CameraClearFlags flags, Color bg)> cameraClear = new List<(Camera, CameraClearFlags, Color)>();
        Vector3 anchorPosition;

        public static bool Active => instance != null;
        public static Transform Ground => instance ? instance.ground.transform : null;

        /// <summary>Builds the open space if it is not already there, and returns it.</summary>
        public static OpenSpaceEnvironment Ensure()
        {
            if (instance) return instance;
            var go = new GameObject("Open Space Environment");
            instance = go.AddComponent<OpenSpaceEnvironment>();
            instance.Build();
            return instance;
        }

        /// <summary>Removes the open space and restores the sky and fog that were there before.</summary>
        public static void Teardown()
        {
            if (!instance) return;
            instance.Restore();
            if (Application.isPlaying) Destroy(instance.gameObject); else DestroyImmediate(instance.gameObject);
            instance = null;
        }

        /// <summary>Re-applies the configuration above without rebuilding the mesh. Safe to call every frame.</summary>
        public static void Apply()
        {
            if (instance) instance.ApplySettings();
        }

        void Build()
        {
            previousSkybox = RenderSettings.skybox;
            previousFog = RenderSettings.fog;

            // One mesh, not a grid of tiles. Unity's Plane primitive is 10x10 units and carries a MeshCollider,
            // which the pilot runner's ground raycast needs to find the floor.
            ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Open Ground";
            ground.transform.SetParent(transform, false);
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(GroundHalfExtent / 5f, 1f, GroundHalfExtent / 5f);
            anchorPosition = ground.transform.position;

            var sunGo = new GameObject("Open Space Sun");
            sunGo.transform.SetParent(transform, false);
            sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            // High and slightly off-axis: even illumination with no strong directional cue on the ground.
            sunGo.transform.rotation = Quaternion.Euler(62f, 35f, 0f);

            HideSceneScenery();
            ApplySettings();
        }

        /// <summary>
        /// Switch off the corridor that is built into the scene.
        ///
        /// The open space is created at runtime and sits at the world origin, but the scene itself contains a
        /// hand-placed corridor - wall planes, a ceiling and a 30 x 30 floor - and the scene's own lights. Those
        /// stay visible on top of the open space, so pressing Play still showed the corridor. Everything switched
        /// off here is recorded and switched back on by Teardown, so choosing Corridor in the researcher interface
        /// returns the scene exactly as it was. The scene asset is never modified.
        /// </summary>
        void HideSceneScenery()
        {
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || r.transform.IsChildOf(transform)) continue;
                string n = r.gameObject.name;
                bool wall  = n.StartsWith("Plane");
                bool floor = n == "Seated Experiment Floor";
                if (!wall && !floor) continue;
                if (floor)
                {
                    // Keep its collider: the pilot runner raycasts down to find the ground.
                    if (r.enabled) { r.enabled = false; hiddenRenderers.Add(r); }
                }
                else if (r.gameObject.activeSelf)
                {
                    r.gameObject.SetActive(false); hiddenObjects.Add(r.gameObject);
                }
            }
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l == null || l.transform.IsChildOf(transform) || !l.enabled) continue;
                l.enabled = false; hiddenLights.Add(l);
            }
            Debug.Log($"[OpenSpace] hid {hiddenObjects.Count} scene objects, {hiddenRenderers.Count} renderers and {hiddenLights.Count} lights so the open space is what the participant sees");
        }

        void RestoreSceneScenery()
        {
            foreach (var g in hiddenObjects) if (g) g.SetActive(true);
            foreach (var r in hiddenRenderers) if (r) r.enabled = true;
            foreach (var l in hiddenLights) if (l) l.enabled = true;
            foreach (var e in cameraClear) if (e.cam) { e.cam.clearFlags = e.flags; e.cam.backgroundColor = e.bg; }
            cameraClear.Clear();
            hiddenObjects.Clear(); hiddenRenderers.Clear(); hiddenLights.Clear();
        }

        void ApplySettings()
        {
            EnsureTileTexture();

            if (floorMaterial) { if (Application.isPlaying) Destroy(floorMaterial); else DestroyImmediate(floorMaterial); }
            floorMaterial = CreateFloorMaterial(tileTexture, GroundHalfExtent);
            if (floorMaterial == null) return;
            if (ground) ground.GetComponent<MeshRenderer>().sharedMaterial = floorMaterial;

            if (sun)
            {
                sun.intensity = LightIntensity;
                sun.color = Color.white;
                sun.shadows = CastBodyShadow ? LightShadows.Soft : LightShadows.None;
            }

            var sky = CreateSkyInstance();
            if (sky) RenderSettings.skybox = sky;
            RenderSettings.ambientMode = sky
                ? UnityEngine.Rendering.AmbientMode.Skybox
                : UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientIntensity = AmbientIntensity;
            if (!sky)
            {
                // No skybox material available: a flat sky colour plus the fog below still gives a seamless horizon.
                RenderSettings.ambientSkyColor = new Color(0.72f, 0.76f, 0.82f);
                RenderSettings.ambientEquatorColor = new Color(0.62f, 0.64f, 0.66f);
                RenderSettings.ambientGroundColor = new Color(0.42f, 0.41f, 0.39f);
            }
            DynamicGI.UpdateEnvironment();

            // The passthrough teardown sets the participant camera to clear to a near-black solid colour, which
            // hides the sky completely however the skybox is configured. Point every camera at the skybox while
            // the open space is up, remembering what each had so Teardown can put it back.
            foreach (var cam in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                if (cam == null) continue;
                if (!cameraClear.Exists(e => e.cam == cam)) cameraClear.Add((cam, cam.clearFlags, cam.backgroundColor));
                if (sky != null) cam.clearFlags = CameraClearFlags.Skybox;
                else { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = FloorColour; }
            }
            if (sky == null)
                Debug.LogWarning("[OpenSpace] Environment/OpenSky.mat did not load, so the sky is a flat colour. Run Walking Study > Environment > Build open-space assets.");

            // No fog. A plane of half-extent 1000 m seen from a seated eye height of about 1.2 m presents its far
            // edge at atan(1.2/1000) = 0.07 deg below the true horizon, which is not resolvable, so the plane already
            // reads as unbounded. Matching the sky's lower hemisphere to the floor colour removes the remaining step
            // at the horizon. Dropping fog also returns fill rate on Quest, where it is not free.
            RenderSettings.fog = false;
        }

        /// <summary>
        /// Builds one seamless square tile. Repeating this texture is what makes the grid; the grout line sits on two
        /// edges only, so neighbouring copies share a single line of the stated width rather than doubling it.
        /// </summary>
        void EnsureTileTexture()
        {
            if (tileTexture) { if (Application.isPlaying) Destroy(tileTexture); else DestroyImmediate(tileTexture); }
            tileTexture = CreateTileTexture();
        }

        /// <summary>One seamless square tile, built from the current settings. Shared with the stimulus renderer so
        /// that a preview frame shows the same floor the participant will see, not an approximation of it.</summary>
        public static Texture2D CreateTileTexture()
        {
            int n = TileTextureRes;
            var tileTexture = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                name = "OpenFloor Tile",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                // Anisotropy keeps the grid readable at the grazing angles this floor is mostly seen at, which is
                // what makes it useful for optic flow; a small positive mip bias takes the edge off shimmer in
                // motion without softening the near field, where the depth cue actually matters.
                anisoLevel = 8,
                mipMapBias = 0.3f
            };

            float contrast = Mathf.Clamp01(TileContrast);
            // The grout line is centred ON the tile boundary and symmetric about it, so one line of the stated
            // width is shared between neighbouring copies and looks the same from either side. The earlier version
            // put the line at x<grout with a soft shoulder only on its inner side; wrapped, that gave every line a
            // hard edge on one side and a soft edge on the other, which reads as an irregular grid in the distance.
            float groutPx = Mathf.Max(2f, n * 0.030f);
            float softPx  = Mathf.Max(1f, groutPx * 0.9f);
            Color face = FloorColour;
            Color line = Color.Lerp(FloorColour, FloorColour * 0.45f, contrast);
            var px = new Color32[n * n];
            var rnd = new System.Random(20261211);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    // distance to the nearest tile boundary, measured periodically on each axis
                    float dx = Mathf.Min(x + 0.5f, n - (x + 0.5f));
                    float dy = Mathf.Min(y + 0.5f, n - (y + 0.5f));
                    float d = Mathf.Min(dx, dy);
                    float t = 1f - Mathf.Clamp01((d - groutPx * 0.5f) / softPx);
                    Color c = Color.Lerp(face, line, Mathf.Clamp01(t));
                    float n01 = (float)rnd.NextDouble() - 0.5f;
                    c += new Color(n01, n01, n01) * 0.012f;
                    px[y * n + x] = c;
                }
            }
            tileTexture.SetPixels32(px);
            tileTexture.Apply(true, false);
            return tileTexture;
        }

        /// <summary>The matte tiled floor material, tiled so one texture repeat equals TileSizeMeters.</summary>
        public static Material CreateFloorMaterial(Texture2D tile, float halfExtent)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) { Debug.LogError("[OpenSpace] URP/Lit shader not found."); return null; }
            var m = new Material(lit) { name = "OpenFloor" };
            float tiles = (halfExtent * 2f) / Mathf.Max(0.05f, TileSizeMeters);
            m.SetTexture("_BaseMap", tile);
            m.SetTextureScale("_BaseMap", new Vector2(tiles, tiles));
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Smoothness", 0f);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_SpecularHighlights", 0f);
            return m;
        }

        /// <summary>The sky, with its lower hemisphere tinted to the floor colour so the two meet without a step.
        /// Returns an instance, never the asset, so the researcher's settings do not edit a file on disk.</summary>
        public static Material CreateSkyInstance()
        {
            var asset = string.IsNullOrEmpty(SkyboxResource) ? null : Resources.Load<Material>(SkyboxResource);
            if (asset == null) return null;
            var m = new Material(asset) { name = "OpenSky (instance)" };
            if (m.HasProperty("_GroundColor")) m.SetColor("_GroundColor", FloorColour);
            return m;
        }

        void LateUpdate()
        {
            // The floor must stay put in world coordinates. If anything ever parents it to the rig or the walker, the
            // optic flow it provides would be cancelled and the manipulation silently weakened, so catch it here.
            if (!ground) return;
            if (ground.transform.parent != transform)
            {
                Debug.LogError("[OpenSpace] The ground was re-parented; restoring it. The floor must not follow the camera or the avatar.");
                ground.transform.SetParent(transform, true);
            }
            if ((ground.transform.position - anchorPosition).sqrMagnitude > 1e-6f)
            {
                Debug.LogError($"[OpenSpace] The ground moved to {ground.transform.position}; restoring it to {anchorPosition}.");
                ground.transform.position = anchorPosition;
            }
        }

        void Restore()
        {
            RestoreSceneScenery();
            RenderSettings.skybox = previousSkybox;
            RenderSettings.fog = previousFog;
            if (tileTexture) { if (Application.isPlaying) Destroy(tileTexture); else DestroyImmediate(tileTexture); }
            if (floorMaterial) { if (Application.isPlaying) Destroy(floorMaterial); else DestroyImmediate(floorMaterial); }
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }
    }
}
