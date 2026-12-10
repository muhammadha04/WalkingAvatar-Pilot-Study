using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

namespace WalkingEyeExperiment.UI
{
    /// <summary>One interactive control, with every state the specification asks for made visible.
    ///
    /// It answers to three drivers without caring which: the mouse (desktop Play Mode, through the EventSystem),
    /// the keyboard or thumbstick (focus moves, Enter or A activates), and the VR laser (which sets focus and
    /// activates directly). A control is never silently inert: disabled is drawn differently and refuses activation.</summary>
    [RequireComponent(typeof(Image))]
    public sealed class UiControl : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        public enum Kind { Primary, Secondary, Row, NavItem, Chip }

        public Kind kind = Kind.Secondary;
        public Action OnActivate;

        Image surface;
        Image focusRing;
        TextMeshProUGUI label;
        bool hovered, pressed, focused, selected, interactable = true;

        public bool Selected { get => selected; set { if (selected == value) return; selected = value; Apply(); } }
        public bool Focused { get => focused; set { if (focused == value) return; focused = value; Apply(); } }
        public bool Interactable { get => interactable; set { if (interactable == value) return; interactable = value; Apply(); } }
        public TextMeshProUGUI Label => label;
        public RectTransform Rect => (RectTransform)transform;

        public static UiControl Attach(Image surface, TextMeshProUGUI label, Kind kind, Action onActivate)
        {
            var c = surface.gameObject.AddComponent<UiControl>();
            c.surface = surface; c.label = label; c.kind = kind; c.OnActivate = onActivate;
            surface.raycastTarget = true;
            // The ring must be drawn UNDER the surface so it only peeks out at the edges. uGUI draws children above
            // their parent, so it goes in as a sibling placed just before the surface, matching its rect inflated by 3.
            var srt = surface.rectTransform;
            var ring = DesignSystem.Box(srt.parent, "Focus ring " + surface.name, Color.clear, (int)DesignSystem.Radius + 2);
            var rrt = ring.rectTransform;
            rrt.anchorMin = srt.anchorMin; rrt.anchorMax = srt.anchorMax; rrt.pivot = srt.pivot;
            rrt.anchoredPosition = srt.anchoredPosition + new Vector2(-3f, 3f);
            rrt.sizeDelta = srt.sizeDelta + new Vector2(6f, 6f);
            ring.raycastTarget = false;
            rrt.SetSiblingIndex(srt.GetSiblingIndex());
            c.focusRing = ring;
            c.Apply();
            return c;
        }

        /// <summary>Resolve the six states in priority order and paint them.</summary>
        void Apply()
        {
            if (!surface) return;
            Color fill, text;
            if (!interactable)
            {
                fill = kind == Kind.Primary ? DesignSystem.Disabled : DesignSystem.DisabledSurface;
                text = kind == Kind.Primary ? DesignSystem.Panel : DesignSystem.Disabled;
            }
            else switch (kind)
            {
                case Kind.Primary:
                    fill = pressed ? DesignSystem.AccentPressed : DesignSystem.Accent;
                    if (hovered && !pressed) fill = Color.Lerp(DesignSystem.Accent, DesignSystem.AccentPressed, .5f);
                    text = DesignSystem.Panel;
                    break;
                case Kind.NavItem:
                    fill = selected ? DesignSystem.AccentSoft : pressed ? DesignSystem.RowHover
                         : hovered ? DesignSystem.RowHover : Color.clear;
                    text = selected ? DesignSystem.Accent : DesignSystem.TextSecondary;
                    break;
                case Kind.Chip:
                    fill = selected ? DesignSystem.AccentSoft : pressed ? DesignSystem.RowHover
                         : hovered ? DesignSystem.RowHover : DesignSystem.Panel;
                    text = selected ? DesignSystem.Accent : DesignSystem.TextPrimary;
                    break;
                case Kind.Row:
                    fill = pressed ? DesignSystem.AccentSoft : hovered ? DesignSystem.RowHover : Color.clear;
                    text = DesignSystem.TextPrimary;
                    break;
                default:
                    fill = pressed ? DesignSystem.RowHover : hovered ? DesignSystem.AccentSoft : DesignSystem.Panel;
                    text = DesignSystem.TextPrimary;
                    break;
            }
            surface.color = fill;
            if (label) label.color = text;
            if (focusRing) focusRing.color = focused && interactable ? DesignSystem.Accent : Color.clear;
        }

        public void Activate()
        {
            if (!interactable) return;
            OnActivate?.Invoke();
        }

        public void OnPointerEnter(PointerEventData _) { hovered = true; Apply(); }
        public void OnPointerExit(PointerEventData _) { hovered = false; pressed = false; Apply(); }
        public void OnPointerDown(PointerEventData _) { pressed = true; Apply(); }
        public void OnPointerUp(PointerEventData _) { pressed = false; Apply(); }
        public void OnPointerClick(PointerEventData _) { Activate(); }
    }
}
