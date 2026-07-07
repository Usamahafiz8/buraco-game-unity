using Buraco;
using Game.Managers;
using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// Adds P3 and P4 panel support for 2v2 without modifying SimpleUIController.
    /// Attach to the same GameObject as SimpleUIController.
    ///
    /// In 2v2 layout:
    ///   P1 (local)   = Bottom  — HandPanelP1 / MeldsPanelP1 (already in SimpleUIController)
    ///   P2 (teammate)= Top     — HandPanelP2 / MeldsPanelP2 (already in SimpleUIController)
    ///   P3 (opponent)= Left    — HandPanelP3 / MeldsPanelP3 (new)
    ///   P4 (opponent)= Right   — HandPanelP4 / MeldsPanelP4 (new)
    /// </summary>
    public class TwoVsTwoUIExtension : MonoBehaviour
    {
        [Header("2v2 Extra Panels (leave empty for 1v1)")]
        public Transform HandPanelP3;
        public Transform HandPanelP4;
        public Transform MeldsPanelP3;
        public Transform MeldsPanelP4;

        [Header("Team Labels")]
        public TMPro.TMP_Text TeamALabel;
        public TMPro.TMP_Text TeamBLabel;

        [Header("Root Objects — toggle per variant")]
        public GameObject TwoPlayerLayout;
        public GameObject FourPlayerLayout;

        private Buraco.GameManager _gm;

        private void Start()
        {
            _gm = FindFirstObjectByType<Buraco.GameManager>();
            if (_gm != null)
                _gm.StateChanged += OnStateChanged;

            ApplyLayout();
        }

        private void OnDestroy()
        {
            if (_gm != null) _gm.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged() => ApplyLayout();

        private void ApplyLayout()
        {
            bool isTwoVsTwo = GameModeManager.IsTwoVsTwo;

            if (TwoPlayerLayout)  TwoPlayerLayout.SetActive(!isTwoVsTwo);
            if (FourPlayerLayout) FourPlayerLayout.SetActive(isTwoVsTwo);

            if (!isTwoVsTwo)
            {
                HidePanel(HandPanelP3);
                HidePanel(HandPanelP4);
                HidePanel(MeldsPanelP3);
                HidePanel(MeldsPanelP4);
                if (TeamALabel) TeamALabel.gameObject.SetActive(false);
                if (TeamBLabel) TeamBLabel.gameObject.SetActive(false);
                return;
            }

            // 2v2 — show all 4 panels
            ShowPanel(HandPanelP3);
            ShowPanel(HandPanelP4);
            ShowPanel(MeldsPanelP3);
            ShowPanel(MeldsPanelP4);

            if (TeamALabel)
            {
                TeamALabel.gameObject.SetActive(true);
                TeamALabel.text = "Team A";
            }
            if (TeamBLabel)
            {
                TeamBLabel.gameObject.SetActive(true);
                TeamBLabel.text = "Team B";
            }

            // Sync P3/P4 hand and meld display from BuracoGameState
            if (_gm?.S?.Players == null) return;

            SyncHandCount(HandPanelP3, 2);
            SyncHandCount(HandPanelP4, 3);
        }

        private void SyncHandCount(Transform panel, int playerIndex)
        {
            if (panel == null || _gm?.S == null) return;
            if (playerIndex >= _gm.S.Players.Count) return;

            var count = _gm.S.Players[playerIndex].Hand.Count;
            var label = panel.GetComponentInChildren<TMPro.TMP_Text>();
            if (label) label.text = $"{count} cards";
        }

        private static void HidePanel(Transform t) { if (t) t.gameObject.SetActive(false); }
        private static void ShowPanel(Transform t) { if (t) t.gameObject.SetActive(true); }
    }
}
