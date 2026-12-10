using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace WalkingEyeExperiment.UI
{
    /// <summary>The one place the researcher interface's colours, spacing, type and components are defined.
    ///
    /// Light mode, to the supplied specification. Every control carries the six states a research tool needs
    /// (normal, hover, pressed, selected, focused, disabled) so a researcher can always tell what is active and
    /// what is unavailable. Nothing here touches the stimulus environment: this palette is for interface surfaces
    /// only, and the experiment's own lighting and background are unaffected by it.</summary>
    public static class DesignSystem
    {
        // ── palette ───────────────────────────────────────────────────────────────
        public static readonly Color AppBackground = Hex("F5F7FA");
        public static readonly Color Panel = Hex("FFFFFF");
        public static readonly Color TextPrimary = Hex("172033");
        public static readonly Color TextSecondary = Hex("596579");
        public static readonly Color Border = Hex("DDE3EB");
        public static readonly Color Accent = Hex("2563EB");
        public static readonly Color Success = Hex("15803D");
        public static readonly Color Warning = Hex("B45309");
        public static readonly Color Error = Hex("DC2626");

        // Derived, used only for interaction states so the six states are visibly distinct.
        public static readonly Color AccentSoft = Hex("EFF4FE");
        public static readonly Color AccentPressed = Hex("1D4FD7");
        public static readonly Color RowHover = Hex("F2F5F9");
        public static readonly Color Disabled = Hex("A7B0BE");
        public static readonly Color DisabledSurface = Hex("F7F8FA");

        public static Color Hex(string rrggbb)
        {
            ColorUtility.TryParseHtmlString("#" + rrggbb, out var c);
            return c;
        }

        // ── type scale ────────────────────────────────────────────────────────────
        // One scale, used everywhere. Sizes are in canvas units; the XR canvas scales the whole thing down.
        public const float Display = 34f;   // screen title
        public const float Title = 22f;     // card heading
        public const float Body = 17f;      // default
        public const float Small = 15f;     // field labels, secondary
        public const float Micro = 13f;     // captions, status strips

        // ── spacing ───────────────────────────────────────────────────────────────
        public const float Gutter = 24f;
        public const float CardPadding = 20f;
        public const float RowHeight = 44f;
        public const float FieldHeight = 40f;
        public const float Radius = 10f;

        // ── sprites ───────────────────────────────────────────────────────────────
        static Sprite rounded, roundedSmall;

        /// <summary>A white rounded-rectangle sprite, sliced so one texture serves every corner radius.</summary>
        public static Sprite Rounded(int radius = 10)
        {
            ref Sprite cache = ref (radius <= 6 ? ref roundedSmall : ref rounded);
            if (cache) return cache;
            int r = Mathf.Max(2, radius), size = r * 2 + 4;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { name = "RoundedRect", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // Distance to the nearest corner centre gives a smooth, non-aliased edge.
                    float cx = Mathf.Min(x, size - 1 - x), cy = Mathf.Min(y, size - 1 - y);
                    float a = 1f;
                    if (cx < r && cy < r)
                    {
                        float d = Mathf.Sqrt((r - cx) * (r - cx) + (r - cy) * (r - cy));
                        a = Mathf.Clamp01(r - d + .5f);
                    }
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            tex.SetPixels(px); tex.Apply();
            cache = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(r, r, r, r));
            return cache;
        }

        // ── primitives ────────────────────────────────────────────────────────────
        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>A filled box. Set <paramref name="radius"/> to 0 for a hard-edged divider or strip.</summary>
        public static Image Box(Transform parent, string name, Color color, int radius = 10)
        {
            var rt = Rect(parent, name);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            if (radius > 0) { img.sprite = Rounded(radius); img.type = Image.Type.Sliced; }
            return img;
        }

        /// <summary>A panel: white card on the app background, with the specification's one-pixel border.</summary>
        public static RectTransform Card(Transform parent, string name)
        {
            var border = Box(parent, name, Border, (int)Radius);
            var fill = Box(border.transform, "Fill", Panel, (int)Radius);
            Stretch(fill.rectTransform, 1f);
            return border.rectTransform;
        }

        public static TextMeshProUGUI Label(Transform parent, string name, string text, float size, Color color,
                                            TextAlignmentOptions align = TextAlignmentOptions.Left, FontWeight weight = FontWeight.Regular)
        {
            var rt = Rect(parent, name);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.text = text; t.fontSize = size; t.color = color; t.alignment = align;
            t.fontWeight = weight;
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Truncate;   // never spill outside its rect
            t.raycastTarget = false;
            return t;
        }

        /// <summary>Stretch a rect to fill its parent, inset by <paramref name="inset"/> on every side.</summary>
        public static void Stretch(RectTransform rt, float inset = 0f)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
        }

        /// <summary>Place a rect by its top-left corner in a top-left origin coordinate space, which is how the
        /// screens are laid out: y grows downward, so a column of cards reads top to bottom in the code too.</summary>
        public static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }
    }
}
