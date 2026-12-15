using System;
using System.Collections.Generic;
using UnityEngine;

namespace WalkingEyeExperiment
{
    /// <summary>Rendering profile. Controlled: the experiment - identical non-directional (circular, unrotated) soft contact
    /// shadow under all three representations, no cast shadows from the realistic character. PassthroughDemo: the realistic
    /// character also casts real shadows from the scene light (demonstrations only, never for data collection).</summary>
    public enum StimulusProfile { Controlled, PassthroughDemo }

    /// <summary>
    /// Draws one recorded skeleton pose as the realistic character (bones posed from the joints), a 3D point-light figure
    /// (23 dots on recorded joint centres and head landmarks) or a stick figure (16 connected sticks, no dots). All three are
    /// driven by the same joint positions, so only the appearance differs. Head orientation is shown in the point-light and
    /// stick figures by three head landmarks (forehead and both ears) that turn with the recorded head.
    /// Joint transforms are kept for gaze body-region proxies (AvatarRegionRig) and the research logger.
    /// </summary>
    public sealed class MocapFigure : MonoBehaviour
    {
        public enum Mode { Realistic, PointLight, StickFigure }

        [Tooltip("Dot diameter in metres (0.04 m is ~0.57° at 4 m).")] public float pointDiameter = .04f;
        [Tooltip("Stick thickness in metres.")] public float stickWidth = .025f;
        // Black by default: against the light open-space floor it is markedly more legible than white, in both
        // the point-light and the stick-figure condition. Change with SetColour, or dots=white in the renderer.
        public Color color = new Color(.05f, .05f, .06f, 1f);

        public Mode CurrentMode { get; private set; }
        /// <summary>Applies to every figure; set before the session starts (the experiment uses Controlled).</summary>
        public static StimulusProfile Profile = StimulusProfile.Controlled;
        [Tooltip("Diameter (m) of the circular contact shadow, the same for all three representations.")] public float contactShadowDiameter = .45f;
        [Tooltip("Diameter (m) of each per-foot contact shadow.")] public float footShadowDiameter = .26f;
        [Tooltip("Foot height (m) at which a foot's contact shadow has fully faded out.")] public float footLiftRange = .18f;
        /// <summary>World height of the floor the walker stands on (set per trial). NaN: the lowest toe joint is used.</summary>
        [NonSerialized] public float GroundY = float.NaN;
        public Transform[] Joints { get; private set; }
        public readonly Dictionary<HumanBodyBones, Transform> BoneMap = new Dictionary<HumanBodyBones, Transform>();

        // Point-light set (23 points): forehead, both ears and top of head (head position and orientation), neck base
        // (top of thorax), mid-back, pelvis centre, shoulders, elbows, wrists, hands (finger base), hips, knees, ankles, toes.
        static readonly int[] PointJoints =
        {
            MocapClipLibrary.HeadFront, MocapClipLibrary.LEar, MocapClipLibrary.REar, MocapClipLibrary.HeadTop,
            MocapClipLibrary.Spine1, MocapClipLibrary.Spine, MocapClipLibrary.Hips,
            MocapClipLibrary.LShoulder, MocapClipLibrary.RShoulder, MocapClipLibrary.LElbow, MocapClipLibrary.RElbow,
            MocapClipLibrary.LWrist, MocapClipLibrary.RWrist, MocapClipLibrary.LFinger, MocapClipLibrary.RFinger,
            MocapClipLibrary.LHip, MocapClipLibrary.RHip, MocapClipLibrary.LKnee, MocapClipLibrary.RKnee,
            MocapClipLibrary.LAnkle, MocapClipLibrary.RAnkle, MocapClipLibrary.LToe, MocapClipLibrary.RToe
        };
        // Sticks between the same landmarks; -1 = head centre (between the ears), -2 = neck base (mid-shoulders), -3 = mid-hips.
        // The head is a T: ear to ear, and head centre to forehead (points the way the head faces).
        static readonly int[,] Sticks =
        {
            { -2, -1 }, { MocapClipLibrary.LEar, MocapClipLibrary.REar }, { -1, MocapClipLibrary.HeadFront },
            { MocapClipLibrary.LShoulder, MocapClipLibrary.RShoulder }, { -2, -3 }, { MocapClipLibrary.LHip, MocapClipLibrary.RHip },
            { MocapClipLibrary.LShoulder, MocapClipLibrary.LElbow }, { MocapClipLibrary.LElbow, MocapClipLibrary.LWrist },
            { MocapClipLibrary.RShoulder, MocapClipLibrary.RElbow }, { MocapClipLibrary.RElbow, MocapClipLibrary.RWrist },
            { MocapClipLibrary.LHip, MocapClipLibrary.LKnee }, { MocapClipLibrary.LKnee, MocapClipLibrary.LAnkle }, { MocapClipLibrary.LAnkle, MocapClipLibrary.LToe },
            { MocapClipLibrary.RHip, MocapClipLibrary.RKnee }, { MocapClipLibrary.RKnee, MocapClipLibrary.RAnkle }, { MocapClipLibrary.RAnkle, MocapClipLibrary.RToe }
        };

        Transform pointRoot, stickRoot, contactShadow, footShadowL, footShadowR;
        MeshRenderer footShadowRendererL, footShadowRendererR;
        MaterialPropertyBlock shadowProps;
        MocapAvatarDriver avatar;
        public bool HasAvatar => avatar && avatar.Valid;

        /// <summary>Attach the humanoid character used for the Realistic appearance.</summary>
        public void AttachAvatar(MocapAvatarDriver driver)
        {
            avatar = driver;
            if (!avatar) return;
            avatar.transform.SetParent(transform, true);
            avatar.gameObject.SetActive(true);
            avatar.SetVisible(CurrentMode == Mode.Realistic);
        }

        public MocapAvatarDriver Avatar => avatar;
        readonly List<Transform> points = new List<Transform>();
        readonly List<Transform> sticks = new List<Transform>();
        Material material, shadowMaterial;
        Texture2D shadowTexture;
        Vector3[] pose;

        public static MocapFigure Create(Mode mode)
        {
            var go = new GameObject("Mocap Figure");
            var f = go.AddComponent<MocapFigure>();
            f.Build();
            f.SetMode(mode);
            return f;
        }

        void Build()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            material = new Material(shader) { color = color };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);

            Joints = new Transform[MocapClipLibrary.JointNames.Length];
            var jointRoot = new GameObject("Joints").transform; jointRoot.SetParent(transform, false);
            for (int j = 0; j < Joints.Length; j++)
            {
                Joints[j] = new GameObject(MocapClipLibrary.JointNames[j]).transform;
                Joints[j].SetParent(jointRoot, false);
            }
            headCentre = new GameObject("HeadCentre").transform; headCentre.SetParent(jointRoot, false);
            BoneMap[HumanBodyBones.Hips] = Joints[MocapClipLibrary.Hips];
            BoneMap[HumanBodyBones.Spine] = Joints[MocapClipLibrary.Spine];
            BoneMap[HumanBodyBones.Chest] = Joints[MocapClipLibrary.Neck];
            BoneMap[HumanBodyBones.Head] = headCentre;
            BoneMap[HumanBodyBones.LeftShoulder] = Joints[MocapClipLibrary.LShoulder];
            BoneMap[HumanBodyBones.RightShoulder] = Joints[MocapClipLibrary.RShoulder];
            BoneMap[HumanBodyBones.LeftUpperArm] = Joints[MocapClipLibrary.LShoulder];
            BoneMap[HumanBodyBones.RightUpperArm] = Joints[MocapClipLibrary.RShoulder];
            BoneMap[HumanBodyBones.LeftLowerArm] = Joints[MocapClipLibrary.LElbow];
            BoneMap[HumanBodyBones.RightLowerArm] = Joints[MocapClipLibrary.RElbow];
            BoneMap[HumanBodyBones.LeftHand] = Joints[MocapClipLibrary.LWrist];
            BoneMap[HumanBodyBones.RightHand] = Joints[MocapClipLibrary.RWrist];
            BoneMap[HumanBodyBones.LeftUpperLeg] = Joints[MocapClipLibrary.LHip];
            BoneMap[HumanBodyBones.RightUpperLeg] = Joints[MocapClipLibrary.RHip];
            BoneMap[HumanBodyBones.LeftLowerLeg] = Joints[MocapClipLibrary.LKnee];
            BoneMap[HumanBodyBones.RightLowerLeg] = Joints[MocapClipLibrary.RKnee];
            BoneMap[HumanBodyBones.LeftFoot] = Joints[MocapClipLibrary.LAnkle];
            BoneMap[HumanBodyBones.RightFoot] = Joints[MocapClipLibrary.RAnkle];
            BoneMap[HumanBodyBones.LeftToes] = Joints[MocapClipLibrary.LToe];
            BoneMap[HumanBodyBones.RightToes] = Joints[MocapClipLibrary.RToe];

            pointRoot = new GameObject("Point-light figure").transform; pointRoot.SetParent(transform, false);
            for (int i = 0; i < PointJoints.Length; i++) points.Add(MakePrimitive(PrimitiveType.Sphere, pointRoot, "Point " + i));
            stickRoot = new GameObject("Stick figure").transform; stickRoot.SetParent(transform, false);
            for (int i = 0; i < Sticks.GetLength(0); i++) sticks.Add(MakePrimitive(PrimitiveType.Cylinder, stickRoot, "Stick " + i));
            BuildContactShadow();
            pose = new Vector3[Joints.Length];
        }

        /// <summary>Recolour every mark of the figure. Point-light and stick-figure marks share one material, so
        /// contrast against the floor can be set without touching geometry or timing.</summary>
        public void SetColour(Color c)
        {
            color = c;
            if (material == null) return;
            material.color = c;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", c);
        }

        void BuildContactShadow()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent");
            if (!shader) return;
            const int resolution = 64;
            shadowTexture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false, true)
            { name = "Soft Avatar Contact Shadow", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var pixels = new Color[resolution * resolution];
            for (int y = 0; y < resolution; y++)
            for (int x = 0; x < resolution; x++)
            {
                float dx = (x + .5f) / resolution * 2f - 1f;
                float dz = (y + .5f) / resolution * 2f - 1f;
                float r2 = dx * dx + dz * dz;
                float alpha = Mathf.Clamp01((1f - r2) / .48f);
                alpha = alpha * alpha * (3f - 2f * alpha);
                pixels[y * resolution + x] = new Color(1f, 1f, 1f, alpha);
            }
            shadowTexture.SetPixels(pixels); shadowTexture.Apply(false, true);
            shadowMaterial = new Material(shader) { name = "Soft Avatar Contact Shadow", mainTexture = shadowTexture, renderQueue = 3000 };
            var tint = new Color(.015f, .02f, .025f, .40f);
            shadowMaterial.color = tint;
            if (shadowMaterial.HasProperty("_BaseMap")) shadowMaterial.SetTexture("_BaseMap", shadowTexture);
            if (shadowMaterial.HasProperty("_BaseColor")) shadowMaterial.SetColor("_BaseColor", tint);
            if (shadowMaterial.HasProperty("_Surface")) shadowMaterial.SetFloat("_Surface", 1f);
            if (shadowMaterial.HasProperty("_SrcBlend")) shadowMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (shadowMaterial.HasProperty("_DstBlend")) shadowMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (shadowMaterial.HasProperty("_ZWrite")) shadowMaterial.SetInt("_ZWrite", 0);
            shadowMaterial.SetOverrideTag("RenderType", "Transparent");
            shadowMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

            // One faint blob for the body's mass, plus one per foot. The per-foot blobs tighten and darken as a
            // foot comes down and fade as it lifts, which is what makes a step read as planted on the floor rather
            // than hovering. All are circles that never rotate with the body, so they carry no heading information,
            // and they are identical under all three representations.
            contactShadow = MakeShadowQuad("Soft floor contact shadow - body", contactShadowDiameter, out var bodyRenderer);
            footShadowL = MakeShadowQuad("Soft floor contact shadow - left foot", footShadowDiameter, out footShadowRendererL);
            footShadowR = MakeShadowQuad("Soft floor contact shadow - right foot", footShadowDiameter, out footShadowRendererR);
            shadowProps = new MaterialPropertyBlock();
            // The body blob sits under the feet so the pair stays readable.
            SetShadowAlpha(bodyRenderer, .22f);
        }

        Transform MakeShadowQuad(string name, float diameter, out MeshRenderer renderer)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            var t = go.transform; t.SetParent(transform, false);
            t.localPosition = new Vector3(0f, .008f, 0f);
            t.localScale = new Vector3(diameter, 1f, diameter);
            var mesh = new Mesh { name = "Contact Shadow Quad" };
            mesh.vertices = new[] { new Vector3(-.5f,0,-.5f), new Vector3(.5f,0,-.5f), new Vector3(.5f,0,.5f), new Vector3(-.5f,0,.5f) };
            mesh.uv = new[] { new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1) };
            mesh.triangles = new[] { 0,2,1, 0,3,2 };
            mesh.RecalculateNormals();
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = shadowMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return t;
        }

        void SetShadowAlpha(MeshRenderer renderer, float alpha)
        {
            if (!renderer) return;
            shadowProps ??= new MaterialPropertyBlock();
            var c = new Color(.015f, .02f, .025f, Mathf.Clamp01(alpha));
            shadowProps.Clear();
            shadowProps.SetColor("_BaseColor", c);
            shadowProps.SetColor("_Color", c);
            renderer.SetPropertyBlock(shadowProps);
        }

        /// <summary>Place one foot's contact shadow: tight and dark when the foot is down, wide and faint as it lifts.</summary>
        void PlaceFootShadow(Transform quad, MeshRenderer renderer, Vector3 ankle, Vector3 toe, float groundY)
        {
            if (!quad) return;
            float lift = Mathf.Max(0f, Mathf.Min(ankle.y, toe.y) - groundY);
            float t = Mathf.Clamp01(lift / Mathf.Max(.01f, footLiftRange));
            Vector3 centre = (ankle + toe) * .5f;
            quad.position = new Vector3(centre.x, groundY + .006f, centre.z);
            quad.rotation = Quaternion.identity;
            float spread = footShadowDiameter * (1f + .9f * t);
            quad.localScale = new Vector3(spread, 1f, spread);
            SetShadowAlpha(renderer, .50f * Mathf.Pow(1f - t, 1.5f));
        }
        Transform headCentre;

        Transform MakePrimitive(PrimitiveType type, Transform parent, string name)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            if (Application.isPlaying) Destroy(go.GetComponent<Collider>()); else DestroyImmediate(go.GetComponent<Collider>());
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        /// <summary>Show exactly one representation.</summary>
        public void SetMode(Mode mode)
        {
            CurrentMode = mode;
            if (pointRoot) pointRoot.gameObject.SetActive(mode == Mode.PointLight);
            if (stickRoot) stickRoot.gameObject.SetActive(mode == Mode.StickFigure);
            // Same contact shadow under every representation (it adds grounding, not direction).
            if (contactShadow) contactShadow.gameObject.SetActive(true);
            if (footShadowL) footShadowL.gameObject.SetActive(true);
            if (footShadowR) footShadowR.gameObject.SetActive(true);
            if (avatar)
            {
                if (!avatar.gameObject.activeSelf) avatar.gameObject.SetActive(true);
                avatar.SetVisible(mode == Mode.Realistic);
            }
        }

        /// <summary>World-space joint positions in MocapClipLibrary.JointNames order.</summary>
        public void SetPose(Vector3[] world)
            => SetPose(world, true);

        /// <summary>Update the joint renderings, optionally preserving the path-derived figure root and heading.</summary>
        public void SetPose(Vector3[] world, bool updateRoot)
        {
            Vector3 head = (world[MocapClipLibrary.LEar] + world[MocapClipLibrary.REar]) * .5f;
            Vector3 neck = (world[MocapClipLibrary.LShoulder] + world[MocapClipLibrary.RShoulder]) * .5f;
            Vector3 pelvis = (world[MocapClipLibrary.LHip] + world[MocapClipLibrary.RHip]) * .5f;
            // The figure's root follows the pelvis on the ground and its walking heading (used by the research logger).
            Vector3 across = world[MocapClipLibrary.RHip] - world[MocapClipLibrary.LHip]; across.y = 0f;
            Vector3 fwd = Vector3.Cross(across, Vector3.up);
            Vector3 root = world[MocapClipLibrary.Hips];
            // Move the root first; joints and drawn parts are then placed in world space.
            if (updateRoot)
                transform.SetPositionAndRotation(new Vector3(root.x, Mathf.Min(world[MocapClipLibrary.LToe].y, world[MocapClipLibrary.RToe].y), root.z),
                    fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : transform.rotation);
            float groundY = float.IsNaN(GroundY)
                ? Mathf.Min(world[MocapClipLibrary.LToe].y, world[MocapClipLibrary.RToe].y)
                : GroundY;
            if (contactShadow)
            {
                // Under the pelvis on the floor; circular and not rotated with the body, so it carries no heading.
                Vector3 sp = transform.position; sp.y = groundY;
                contactShadow.position = sp + Vector3.up * .008f;
                contactShadow.rotation = Quaternion.identity;
            }
            PlaceFootShadow(footShadowL, footShadowRendererL, world[MocapClipLibrary.LAnkle], world[MocapClipLibrary.LToe], groundY);
            PlaceFootShadow(footShadowR, footShadowRendererR, world[MocapClipLibrary.RAnkle], world[MocapClipLibrary.RToe], groundY);
            for (int j = 0; j < Joints.Length; j++) Joints[j].position = world[j];
            headCentre.position = head;

            // The realistic character is posed from the recorded joint rotations by MocapAvatarDriver (runner calls it).
            if (CurrentMode == Mode.PointLight)
            {
                float s = pointDiameter;
                for (int i = 0; i < PointJoints.Length; i++)
                {
                    points[i].position = world[PointJoints[i]];
                    points[i].rotation = Quaternion.identity;
                    SetWorldScale(points[i], new Vector3(s, s, s));
                }
            }
            else if (CurrentMode == Mode.StickFigure)
            {
                for (int i = 0; i < sticks.Count; i++)
                {
                    Vector3 a = Resolve(Sticks[i, 0], world, head, neck, pelvis), b = Resolve(Sticks[i, 1], world, head, neck, pelvis);
                    Vector3 d = b - a; float len = d.magnitude;
                    sticks[i].position = (a + b) * .5f;
                    sticks[i].rotation = len > 1e-5f ? Quaternion.FromToRotation(Vector3.up, d / len) : Quaternion.identity;
                    // Unity's cylinder is 2 units tall and 1 unit wide.
                    SetWorldScale(sticks[i], new Vector3(stickWidth, len * .5f, stickWidth));
                }
            }
        }

        static Vector3 Resolve(int k, Vector3[] w, Vector3 head, Vector3 neck, Vector3 pelvis)
            => k == -1 ? head : k == -2 ? neck : k == -3 ? pelvis : w[k];

        static void SetWorldScale(Transform t, Vector3 s)
        {
            var p = t.parent ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(s.x / p.x, s.y / p.y, s.z / p.z);
        }

        public Vector3 HipsPosition => Joints[MocapClipLibrary.Hips].position;

        void OnDestroy()
        {
            if (!Application.isPlaying) { if (material) DestroyImmediate(material); if (shadowMaterial) DestroyImmediate(shadowMaterial); if (shadowTexture) DestroyImmediate(shadowTexture); return; }
            if (material) Destroy(material);
            if (shadowMaterial) Destroy(shadowMaterial);
            if (shadowTexture) Destroy(shadowTexture);
        }
    }
}
