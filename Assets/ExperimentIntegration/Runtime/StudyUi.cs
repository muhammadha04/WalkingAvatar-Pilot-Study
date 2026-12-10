using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace WalkingEyeExperiment
{
    /// <summary>
    /// The study's shared UI kit: one restrained palette, one type scale, flat surfaces and hairline rules.
    /// Every world-space screen in the experiment (start menu, room setup, diagnostics) is built from these
    /// pieces so they look like one application. Canvases use 1 px = 1 mm (local scale 0.001), so a 900-wide
    /// panel is 90 cm across and a 22 px label reads like 22 pt at arm's length.
    /// </summary>
    public static class StudyUi
    {
        // ── palette ────────────────────────────────────────────────────────────────
        public static readonly Color Backdrop = Hex("0D1014", .96f);
        public static readonly Color Surface  = Hex("161B22");
        public static readonly Color Raised   = Hex("1D242E");
        public static readonly Color Hairline = Hex("2A323D");
        public static readonly Color Text     = Hex("E9EDF2");
        public static readonly Color Muted    = Hex("98A3B2");
        public static readonly Color Faint    = Hex("5E6977");
        public static readonly Color Accent   = Hex("5B9BFF");
        public static readonly Color Good     = Hex("46CF93");
        public static readonly Color Warn     = Hex("E8A33D");
        public static readonly Color Bad      = Hex("F0776B");

        // ── type scale (px) ────────────────────────────────────────────────────────
        public const int Display = 40, Title = 28, Body = 22, Small = 18, Micro = 15;

        public static Color Hex(string rgb, float a = 1f)
        {
            ColorUtility.TryParseHtmlString("#" + rgb, out var c); c.a = a; return c;
        }

        // ── rounded rectangle sprites (9-sliced, generated once per radius) ────────
        static readonly System.Collections.Generic.Dictionary<int, Sprite> rounded = new System.Collections.Generic.Dictionary<int, Sprite>();

        public static Sprite Rounded(int radius)
        {
            if (rounded.TryGetValue(radius, out var cached) && cached) return cached;
            int size = radius * 2 + 4;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // distance from the nearest corner centre; antialiased over one pixel
                    float cx = Mathf.Min(x + .5f, size - x - .5f), cy = Mathf.Min(y + .5f, size - y - .5f);
                    float a = 1f;
                    if (cx < radius && cy < radius)
                        a = Mathf.Clamp01(radius - Mathf.Sqrt((radius - cx) * (radius - cx) + (radius - cy) * (radius - cy)) + .5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(radius + 1, radius + 1, radius + 1, radius + 1));
            rounded[radius] = sprite;
            return sprite;
        }

        // ── primitives ─────────────────────────────────────────────────────────────
        public static RectTransform Rect(Transform parent, string name, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            return rt;
        }

        public static Image Box(Transform parent, string name, Vector2 pos, Vector2 size, Color color, int radius = 0)
        {
            var image = Rect(parent, name, pos, size).gameObject.AddComponent<Image>();
            image.color = color;
            if (radius > 0) { image.sprite = Rounded(radius); image.type = Image.Type.Sliced; }
            image.raycastTarget = false;
            return image;
        }

        /// <summary>A hairline rule. Width is the full inner width of the panel.</summary>
        public static Image Divider(Transform parent, float y, float width)
            => Box(parent, "Divider", new Vector2(0, y), new Vector2(width, 1f), Hairline);

        public static TextMeshProUGUI Label(Transform parent, string name, Vector2 pos, Vector2 size, string value,
            int fontSize, Color color, TextAlignmentOptions align = TextAlignmentOptions.Left, FontWeight weight = FontWeight.Regular)
        {
            var text = Rect(parent, name, pos, size).gameObject.AddComponent<TextMeshProUGUI>();
            text.text = value; text.fontSize = fontSize; text.color = color;
            text.alignment = align; text.fontWeight = weight;
            text.raycastTarget = false; text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        /// <summary>Section heading: small, letter-spaced, muted. Sits above a group of rows.</summary>
        public static TextMeshProUGUI Section(Transform parent, float y, float width, string value)
        {
            var text = Label(parent, "Section " + value, new Vector2(0, y), new Vector2(width, 24), value.ToUpperInvariant(),
                Micro, Faint, TextAlignmentOptions.Left, FontWeight.Medium);
            text.characterSpacing = 8f;
            return text;
        }

        /// <summary>A small outlined chip carrying a key or button name, right-aligned in a row.</summary>
        public static void Chip(Transform parent, Vector2 pos, string key, Color tint)
        {
            float width = Mathf.Max(34f, key.Length * 11f + 22f);
            var box = Box(parent, "Chip " + key, pos, new Vector2(width, 30), new Color(tint.r, tint.g, tint.b, .14f), 6);
            var frame = Box(box.transform, "Chip frame", Vector2.zero, new Vector2(width, 30), Color.clear, 6);
            var outline = frame.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(tint.r, tint.g, tint.b, .45f); outline.effectDistance = new Vector2(1, -1);
            Label(box.transform, "Chip label", Vector2.zero, new Vector2(width, 30), key, Micro, tint, TextAlignmentOptions.Center, FontWeight.Medium);
        }

        /// <summary>
        /// One settings row: label on the left, value on the right, optional key chip at the far right.
        /// Returns the value text so the caller can keep updating it.
        /// </summary>
        public static TextMeshProUGUI Row(Transform parent, float y, float width, string label, string key = null, Color? keyTint = null)
        {
            var row = Rect(parent, "Row " + label, new Vector2(0, y), new Vector2(width, 54));
            float chipWidth = string.IsNullOrEmpty(key) ? 0f : Mathf.Max(34f, key.Length * 11f + 22f) + 16f;
            Label(row, "Label", new Vector2(-width * .5f + 2, 0), new Vector2(width * .55f, 40), label, Body, Muted,
                TextAlignmentOptions.Left);
            var value = Label(row, "Value", new Vector2(width * .5f - chipWidth - 2, 0), new Vector2(width * .42f, 40), "",
                Body, Text, TextAlignmentOptions.Right, FontWeight.Medium);
            value.rectTransform.anchoredPosition = new Vector2(width * .5f - chipWidth - value.rectTransform.sizeDelta.x * .5f, 0);
            if (!string.IsNullOrEmpty(key))
                Chip(row, new Vector2(width * .5f - chipWidth * .5f + 8, 0), key, keyTint ?? Faint);
            return value;
        }

        /// <summary>A large pickable card: title, one line of explanation, and a selected state.</summary>
        public sealed class Card
        {
            public Image Background, Stripe;
            public TextMeshProUGUI TitleText, BodyText;
            public void SetSelected(bool on)
            {
                Background.color = on ? Raised : Surface;
                Stripe.color = on ? Accent : Hairline;
                TitleText.color = on ? Text : Muted;
            }
        }

        public static Card PickCard(Transform parent, Vector2 pos, Vector2 size, string title, string body)
        {
            var card = new Card();
            card.Background = Box(parent, "Card " + title, pos, size, Surface, 10);
            card.Stripe = Box(card.Background.transform, "Stripe", new Vector2(-size.x * .5f + 3, 0), new Vector2(4, size.y - 20), Hairline, 2);
            card.TitleText = Label(card.Background.transform, "Card title", new Vector2(14, size.y * .5f - 34),
                new Vector2(size.x - 48, 36), title, Title, Muted, TextAlignmentOptions.Left, FontWeight.Medium);
            card.BodyText = Label(card.Background.transform, "Card body", new Vector2(14, -6),
                new Vector2(size.x - 48, size.y - 80), body, Small, Faint, TextAlignmentOptions.TopLeft);
            card.SetSelected(false);
            return card;
        }

        /// <summary>A horizontal track with a filled portion; used for timelines and meters.</summary>
        public sealed class Track
        {
            public RectTransform Root; public Image Fill; public float Width;
            public void SetFill(float fraction01)
            {
                fraction01 = Mathf.Clamp01(fraction01);
                Fill.rectTransform.sizeDelta = new Vector2(Width * fraction01, Fill.rectTransform.sizeDelta.y);
                Fill.rectTransform.anchoredPosition = new Vector2(-Width * .5f + Width * fraction01 * .5f, 0);
            }
            /// <summary>Places a marker at a fraction of the track; returns it so the caller can move it later.</summary>
            public RectTransform Marker(string name, float fraction01, Color color, float widthPx = 2f, float heightPx = 22f)
            {
                var mark = Box(Root, name, new Vector2(-Width * .5f + Width * Mathf.Clamp01(fraction01), 0),
                    new Vector2(widthPx, heightPx), color).rectTransform;
                return mark;
            }
            public void MoveMarker(RectTransform mark, float fraction01)
                => mark.anchoredPosition = new Vector2(-Width * .5f + Width * Mathf.Clamp01(fraction01), mark.anchoredPosition.y);
        }

        public static Track MakeTrack(Transform parent, Vector2 pos, float width, float height, Color fill)
        {
            var track = new Track { Width = width };
            track.Root = Rect(parent, "Track", pos, new Vector2(width, height));
            Box(track.Root, "Track bed", Vector2.zero, new Vector2(width, height), Hairline, Mathf.RoundToInt(height * .5f));
            track.Fill = Box(track.Root, "Track fill", Vector2.zero, new Vector2(0, height), fill, Mathf.RoundToInt(height * .5f));
            track.SetFill(0f);
            return track;
        }

        /// <summary>A world-space canvas that hangs in front of the given head transform.</summary>
        public static Canvas Screen(string name, Transform head, Camera camera, float distance, float yOffset, int sortingOrder)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
            if (head) go.transform.SetParent(head, false);
            go.transform.localPosition = new Vector3(0f, yOffset, distance);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * .001f;
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;
            canvas.overrideSorting = true; canvas.sortingOrder = sortingOrder;
            return canvas;
        }
    }
}
