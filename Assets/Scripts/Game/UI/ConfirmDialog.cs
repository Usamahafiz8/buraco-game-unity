using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.UI
{
    /// <summary>
    /// Lightweight, self-contained Yes/No confirmation dialog built entirely at
    /// runtime — no prefab or Inspector wiring needed. Put up a modal that blocks
    /// the game underneath and calls back on the player's choice:
    ///
    ///     ConfirmDialog.Show("Are you sure you want to exit the game?",
    ///                        onYes: () => DoTheThing());
    ///
    /// It creates its own top-most Canvas (and an EventSystem if the scene lacks
    /// one), so it works from any scene. Restyle by editing the colors/sizes in
    /// <see cref="Build"/>.
    /// </summary>
    public class ConfirmDialog : MonoBehaviour
    {
        private Action _onYes;
        private Action _onNo;
        private bool _answered;

        // Only one confirm dialog at a time — a second request replaces the first.
        private static ConfirmDialog _current;

        public static ConfirmDialog Show(
            string message,
            Action onYes,
            Action onNo = null,
            string title = null,
            string yesText = "Yes",
            string noText = "No")
        {
            if (_current != null)
                _current.Close();

            EnsureEventSystem();

            var go = new GameObject("ConfirmDialog");
            var dialog = go.AddComponent<ConfirmDialog>();
            dialog._onYes = onYes;
            dialog._onNo = onNo;
            dialog.Build(title, message, yesText, noText);

            _current = dialog;
            return dialog;
        }

        private void Build(string title, string message, string yesText, string noText)
        {
            // Top-most overlay canvas so the dialog sits above all game UI.
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            // Full-screen dim backdrop. raycastTarget = true swallows clicks so the
            // player can't interact with the game behind the dialog.
            var backdrop = CreateChild("Backdrop", transform);
            Stretch(backdrop);
            var backdropImg = backdrop.gameObject.AddComponent<Image>();
            backdropImg.color = new Color(0f, 0f, 0f, 0.6f);

            // Centered card.
            var panel = CreateChild("Panel", backdrop);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(760f, 340f);
            var panelImg = panel.gameObject.AddComponent<Image>();
            panelImg.color = new Color(0.13f, 0.15f, 0.20f, 1f);

            // Message (optionally with a bold title line above it).
            var msg = CreateChild("Message", panel);
            msg.anchorMin = new Vector2(0.06f, 0.38f);
            msg.anchorMax = new Vector2(0.94f, 0.94f);
            msg.offsetMin = Vector2.zero;
            msg.offsetMax = Vector2.zero;
            var msgText = msg.gameObject.AddComponent<TextMeshProUGUI>();
            msgText.text = string.IsNullOrEmpty(title) ? message : $"{title}\n\n{message}";
            msgText.alignment = TextAlignmentOptions.Center;
            msgText.fontSize = 38f;
            msgText.color = Color.white;

            // No (cancel) on the left, Yes (confirm) on the right.
            CreateButton("NoButton", panel, noText, new Color(0.45f, 0.20f, 0.20f, 1f),
                new Vector2(0.08f, 0.10f), new Vector2(0.46f, 0.30f), OnNo);

            CreateButton("YesButton", panel, yesText, new Color(0.18f, 0.45f, 0.25f, 1f),
                new Vector2(0.54f, 0.10f), new Vector2(0.92f, 0.30f), OnYes);
        }

        private void OnYes()
        {
            if (_answered) return;
            _answered = true;
            var cb = _onYes;
            Close();
            cb?.Invoke();
        }

        private void OnNo()
        {
            if (_answered) return;
            _answered = true;
            var cb = _onNo;
            Close();
            cb?.Invoke();
        }

        private void Close()
        {
            if (_current == this)
                _current = null;

            _onYes = null;
            _onNo = null;

            if (this != null && gameObject != null)
                Destroy(gameObject);
        }

        // ── UI building helpers ───────────────────────────────────────────────

        private static RectTransform CreateChild(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void CreateButton(
            string name, Transform parent, string label, Color color,
            Vector2 anchorMin, Vector2 anchorMax, UnityEngine.Events.UnityAction onClick)
        {
            var rt = CreateChild(name, parent);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;

            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);

            var textRt = CreateChild("Text", rt);
            Stretch(textRt);
            var txt = textRt.gameObject.AddComponent<TextMeshProUGUI>();
            txt.text = label;
            txt.alignment = TextAlignmentOptions.Center;
            txt.fontSize = 34f;
            txt.color = Color.white;
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null)
                return;

            if (FindFirstObjectByType<EventSystem>() != null)
                return;

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }
    }
}
