using Buraco;
using Game.Managers;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI
{
    /// <summary>
    /// Blocks all UI input during the opponent's turn in multiplayer
    /// by enabling a transparent fullscreen raycast-blocker Image.
    ///
    /// Setup: create a Canvas (Sort Order = 999) with a child Image
    /// set to Color alpha=0 and Raycast Target=true. Assign it here.
    /// Attach to the Game scene root.
    /// </summary>
    public class MultiplayerInputBlocker : MonoBehaviour
    {
        [Tooltip("A transparent fullscreen Image on a high-sort-order Canvas that blocks all clicks.")]
        public Image BlockerOverlay;

        [Header("Turn Indicator (optional)")]
        public GameObject WaitingForOpponentPanel;
        public TMPro.TMP_Text WaitingLabel;

        [Header("Always Interactive (clickable even during opponent's turn)")]
        [Tooltip("UI elements that must remain clickable even while the blocker is active — e.g. the hand Sort buttons. " +
                 "Sorting only reorders your own hand visually, so it should always work whether or not it's your turn. " +
                 "Each is lifted onto its own high-sort-order Canvas so the blocker can't intercept its clicks. " +
                 "Wire the Sort-by-Rank / Sort-by-Sequence buttons here.")]
        public GameObject[] AlwaysInteractive;

        [Tooltip("Canvas sort order for the always-interactive elements. MUST be higher than the blocker overlay's canvas sort order (default blocker = 999).")]
        public int AlwaysInteractiveSortOrder = 1000;

        [Header("Local Hand (selectable during opponent's turn)")]
        [Tooltip("The LOCAL player's hand panel. Taps that land on it pass THROUGH the blocker so the player can SELECT / arrange their own cards even when it's not their turn — committing a move out of turn is still blocked elsewhere. Auto-found from SimpleUIController.HandPanelP1 if left empty.")]
        public RectTransform LocalHandPanel;

        private Buraco.GameManager _gm;

        private void Start()
        {
            if (!GameModeManager.IsMultiplayer)
            {
                enabled = false;
                return;
            }

            _gm = FindFirstObjectByType<Buraco.GameManager>();
            if (_gm != null)
                _gm.StateChanged += Refresh;

            LiftAlwaysInteractiveAboveBlocker();
            WireHandPassThrough();

            SetBlocked(true);
        }

        // Lets taps on the LOCAL hand pass through the otherwise-fullscreen blocker so
        // the player can select / arrange their own cards during the opponent's turn,
        // while the blocker keeps blocking every other part of the board. Committing a
        // move out of turn stays blocked by CanAttemptMultiplayerMeldAction / the draw
        // / take-discard gates, so this enables SELECTION only, never an out-of-turn move.
        private void WireHandPassThrough()
        {
            if (BlockerOverlay == null)
                return;

            EnsureLocalHandPanel();
            if (LocalHandPanel == null)
                return;

            var pass = BlockerOverlay.GetComponent<BlockerHandPassThrough>();
            if (pass == null)
                pass = BlockerOverlay.gameObject.AddComponent<BlockerHandPassThrough>();

            pass.HandRegion = LocalHandPanel;
        }

        private void EnsureLocalHandPanel()
        {
            if (LocalHandPanel != null)
                return;

            var ui = FindFirstObjectByType<SimpleUIController>();
            if (ui != null && ui.HandPanelP1 != null)
                LocalHandPanel = ui.HandPanelP1 as RectTransform;
        }

        // Gives each always-interactive element its own Canvas (overrideSorting,
        // above the blocker) + a GraphicRaycaster, so the fullscreen blocker
        // never sits on top of it and its clicks always land. Done once.
        private void LiftAlwaysInteractiveAboveBlocker()
        {
            if (AlwaysInteractive == null)
                return;

            foreach (var go in AlwaysInteractive)
            {
                if (go == null)
                    continue;

                var canvas = go.GetComponent<Canvas>();
                if (canvas == null)
                    canvas = go.AddComponent<Canvas>();

                canvas.overrideSorting = true;
                canvas.sortingOrder = AlwaysInteractiveSortOrder;

                // A canvas with overrideSorting needs its own raycaster to keep
                // receiving pointer events above the blocker.
                if (go.GetComponent<GraphicRaycaster>() == null)
                    go.AddComponent<GraphicRaycaster>();
            }
        }

        private void OnDestroy()
        {
            if (_gm != null) _gm.StateChanged -= Refresh;
        }

        private void Refresh()
        {
            bool myTurn = !(_gm?.InputLocked ?? true);
            SetBlocked(!myTurn);
        }

        private void SetBlocked(bool blocked)
        {
            if (BlockerOverlay) BlockerOverlay.raycastTarget = blocked;
            if (WaitingForOpponentPanel) WaitingForOpponentPanel.SetActive(blocked);
            if (WaitingLabel && blocked) WaitingLabel.text = "Waiting for opponent...";
        }
    }

    /// <summary>
    /// Raycast filter placed on the fullscreen blocker overlay Image. Returns false
    /// ("not blocked here") for taps over the local player's hand region, so those taps
    /// fall through the blocker to the hand cards — letting the player SELECT / arrange
    /// their own cards during the opponent's turn. Every other tap is still blocked.
    /// The EventSystem aggregates raycasts across canvases, so dropping the blocker at
    /// this point lets the hand card (on the main canvas, below the blocker) get the tap.
    /// </summary>
    [DisallowMultipleComponent]
    public class BlockerHandPassThrough : MonoBehaviour, ICanvasRaycastFilter
    {
        public RectTransform HandRegion;

        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            if (HandRegion == null || !HandRegion.gameObject.activeInHierarchy)
                return true; // nothing to pass through — block normally

            // The hand panel itself can be ZERO-height (no layout group on it), so we
            // can't derive a band from its rect. Instead test the actual CARD child
            // rects: a tap over any card in the local hand passes through the blocker to
            // that card. This auto-adapts to one-/two-row layouts and to lifted/selected
            // cards (whose RectTransform moves with them).
            int childCount = HandRegion.childCount;
            for (int i = 0; i < childCount; i++)
            {
                var child = HandRegion.GetChild(i) as RectTransform;
                if (child == null || !child.gameObject.activeInHierarchy)
                    continue;

                if (RectTransformUtility.RectangleContainsScreenPoint(child, screenPoint, eventCamera))
                    return false; // let the tap fall through to the hand card
            }

            // Fallback for any config where the panel itself has real height.
            if (RectTransformUtility.RectangleContainsScreenPoint(HandRegion, screenPoint, eventCamera))
                return false;

            return true; // block everywhere else
        }
    }
}
