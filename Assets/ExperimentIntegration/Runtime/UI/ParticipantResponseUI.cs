using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WalkingEyeExperiment.UI
{
    /// <summary>What the participant sees after they press A: four directions, centred, large.
    ///
    /// Deliberately the least clever screen in the application. Nothing is pointed at, nothing has to be found, and
    /// the four options sit close to the centre so someone with a restricted visual field does not have to search
    /// for them. The thumbstick submits; there is no confirmation step. The chosen option flashes briefly so the
    /// answer is acknowledged, which is feedback, not a second press.</summary>
    public sealed class ParticipantResponseUI : MonoBehaviour
    {
        const float W = 760f, H = 600f, CellW = 180f, CellH = 120f, Gap = 16f;

        Canvas canvas;
        readonly Image[] cells = new Image[4];        // Up, Left, Right, Down
        readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[4];
        TextMeshProUGUI heading, hint;

        /// <summary>The panel's canvas, so the render tool can frame it flat for inspection.</summary>
        public Canvas CanvasRef => canvas;

        public static ParticipantResponseUI Create(Transform head, Camera camera)
        {
            var go = new GameObject("Participant Response");
            var ui = go.AddComponent<ParticipantResponseUI>();
            ui.Build(head, camera);
            ui.SetVisible(false);
            return ui;
        }

        void Build(Transform head, Camera camera)
        {
            var cgo = new GameObject("Canvas", typeof(Canvas));
            canvas = cgo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;
            canvas.overrideSorting = true; canvas.sortingOrder = 700;
            var rt = (RectTransform)cgo.transform;
            rt.SetParent(head ? head : transform, false);
            rt.sizeDelta = new Vector2(W, H);
            rt.localPosition = new Vector3(0f, 0f, 1.3f);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one * .0013f;

            var panel = DesignSystem.Box(rt, "Panel", DesignSystem.Panel, 16);
            DesignSystem.Stretch(panel.rectTransform);

            heading = DesignSystem.Label(panel.transform, "Heading", "What movement did you detect?",
                28f, DesignSystem.TextPrimary, TextAlignmentOptions.Center, FontWeight.SemiBold);
            DesignSystem.Place(heading.rectTransform, 30f, 34f, W - 60f, 40f);

            // A cross, so the layout matches the thumbstick direction exactly.
            float cx = (W - CellW) / 2f, cy = 110f;
            MakeCell(panel.transform, 0, cx, cy, "↑\nStep up");
            MakeCell(panel.transform, 1, cx - CellW - Gap, cy + CellH + Gap, "←\nLeft");
            MakeCell(panel.transform, 2, cx + CellW + Gap, cy + CellH + Gap, "→\nRight");
            MakeCell(panel.transform, 3, cx, cy + (CellH + Gap) * 2f, "↓\nStep down");

            hint = DesignSystem.Label(panel.transform, "Hint", "Right thumbstick, or the arrow keys",
                16f, DesignSystem.TextSecondary, TextAlignmentOptions.Center);
            // Clear of the bottom cell, which ends at cy + 2*(CellH+Gap) + CellH.
            DesignSystem.Place(hint.rectTransform, 30f, H - 48f, W - 60f, 24f);
        }

        void MakeCell(Transform parent, int index, float x, float y, string text)
        {
            var box = DesignSystem.Box(parent, "Cell " + index, DesignSystem.Panel, 12);
            DesignSystem.Place(box.rectTransform, x, y, CellW, CellH);
            var outline = box.gameObject.AddComponent<Outline>();
            outline.effectColor = DesignSystem.Border; outline.effectDistance = new Vector2(2f, -2f);
            var t = DesignSystem.Label(box.transform, "T", text, 24f, DesignSystem.TextPrimary,
                TextAlignmentOptions.Center, FontWeight.Medium);
            DesignSystem.Stretch(t.rectTransform, 8f);
            cells[index] = box; labels[index] = t;
        }

        static int IndexOf(ResponseDirection d)
        {
            switch (d)
            {
                case ResponseDirection.Up: return 0;
                case ResponseDirection.Left: return 1;
                case ResponseDirection.Right: return 2;
                case ResponseDirection.Down: return 3;
                default: return -1;
            }
        }

        public void SetVisible(bool on)
        {
            if (canvas) canvas.gameObject.SetActive(on);
            if (on) Clear();
        }

        void Clear()
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i]) cells[i].color = DesignSystem.Panel;
                if (labels[i]) labels[i].color = DesignSystem.TextPrimary;
            }
        }

        /// <summary>Acknowledge the answer by lighting the chosen cell.</summary>
        public void ShowChosen(ResponseDirection d)
        {
            int i = IndexOf(d);
            if (i < 0) return;
            cells[i].color = DesignSystem.AccentSoft;
            labels[i].color = DesignSystem.Accent;
            var outline = cells[i].GetComponent<Outline>();
            if (outline) outline.effectColor = DesignSystem.Accent;
        }

        void OnDestroy() { if (canvas) Destroy(canvas.gameObject); }
    }
}
