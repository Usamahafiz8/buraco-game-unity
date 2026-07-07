using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

namespace Game.UI
{
    /// <summary>
    /// Lightweight, Buraco Plus-style toast for in-game instructional feedback
    /// ("Not your turn.", "You cannot leave 1 card without a Buraco.", etc.).
    ///
    /// Messages are queued and shown one at a time with a quick fade in/out.
    /// Wire a UI panel with a CanvasGroup + TMP_Text and assign them in the
    /// Inspector. Keep the GameObject ACTIVE — visibility is driven by the
    /// CanvasGroup alpha, not SetActive, so the queue keeps running.
    /// </summary>
    public class GameToast : MonoBehaviour
    {
        [Header("References")]
        public CanvasGroup CanvasGroup;
        public TMP_Text MessageText;

        [Header("Timing")]
        [Tooltip("How long a message stays fully visible (seconds).")]
        public float VisibleSeconds = 2.0f;
        [Tooltip("Fade in/out duration (seconds).")]
        public float FadeSeconds = 0.25f;
        [Tooltip("Ignore the same message if it repeats within this window (seconds).")]
        public float DuplicateSuppressSeconds = 0.6f;

        private readonly Queue<string> _queue = new Queue<string>();
        private Coroutine _runner;
        private string _lastMessage;
        private float _lastMessageTime = -999f;

        private void Awake()
        {
            if (CanvasGroup == null)
                CanvasGroup = GetComponent<CanvasGroup>();

            // Without a CanvasGroup the fade can't drive visibility — add one so
            // the toast always shows even if the Inspector slot wasn't wired.
            if (CanvasGroup == null)
                CanvasGroup = gameObject.AddComponent<CanvasGroup>();

            CanvasGroup.alpha = 0f;
            CanvasGroup.interactable = false;
            CanvasGroup.blocksRaycasts = false;
        }

        /// <summary>Queue a message to be shown. No-ops on empty input.</summary>
        public void Show(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;

            // Collapse rapid duplicates (the same validation reason firing twice).
            if (message == _lastMessage &&
                Time.unscaledTime - _lastMessageTime < DuplicateSuppressSeconds)
                return;

            _lastMessage = message;
            _lastMessageTime = Time.unscaledTime;

            _queue.Enqueue(message);

            // Coroutines can't run on an inactive GameObject — make sure we're
            // active so the toast actually appears.
            if (!gameObject.activeSelf)
                gameObject.SetActive(true);

            if (isActiveAndEnabled && _runner == null)
                _runner = StartCoroutine(RunQueue());
        }

        private IEnumerator RunQueue()
        {
            var visibleWait = new WaitForSecondsRealtime(Mathf.Max(0.1f, VisibleSeconds));

            while (_queue.Count > 0)
            {
                string msg = _queue.Dequeue();

                if (MessageText != null)
                    MessageText.text = msg;

                yield return Fade(0f, 1f);
                yield return visibleWait;
                yield return Fade(1f, 0f);
            }

            _runner = null;
        }

        private IEnumerator Fade(float from, float to)
        {
            if (CanvasGroup == null)
                yield break;

            float dur = Mathf.Max(0f, FadeSeconds);
            float t = 0f;

            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                CanvasGroup.alpha = Mathf.Lerp(from, to, dur <= 0f ? 1f : t / dur);
                yield return null;
            }

            CanvasGroup.alpha = to;
        }
    }
}
