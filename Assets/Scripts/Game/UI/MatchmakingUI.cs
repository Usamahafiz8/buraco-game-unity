using Game.Managers;
using Game.Models;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI
{
    /// <summary>
    /// Matchmaking waiting screen.
    /// Attach to the Matchmaking panel root.
    /// </summary>
    public class MatchmakingUI : MonoBehaviour
    {
        [Header("Mode Selection")]
        public Button ClassicButton;
        public Button ProfessionalButton;
        public Button OneVsOneButton;
        public Button TwoVsTwoButton;

        [Header("Status")]
        public TMPro.TMP_Text StatusLabel;
        public TMPro.TMP_Text WaitTimeLabel;
        public TMPro.TMP_Text QueuePositionLabel;
        public GameObject     SearchingIndicator;

        [Header("Actions")]
        public Button FindMatchButton;
        public Button CancelButton;
        public Button BackButton;

        private string _mode    = "CLASSIC";
        private string _variant = "ONE_VS_ONE";
        private bool   _searching;

        private void Start()
        {
            ClassicButton?.onClick.AddListener(() => SelectMode("CLASSIC"));
            ProfessionalButton?.onClick.AddListener(() => SelectMode("PROFESSIONAL"));
            OneVsOneButton?.onClick.AddListener(() => SelectVariant("ONE_VS_ONE"));
            TwoVsTwoButton?.onClick.AddListener(() => SelectVariant("TWO_VS_TWO"));

            FindMatchButton?.onClick.AddListener(OnFindMatchClicked);
            CancelButton?.onClick.AddListener(OnCancelClicked);
            BackButton?.onClick.AddListener(() => gameObject.SetActive(false));

            MatchmakingManager.Instance.OnStatusUpdated   += HandleStatus;
            MatchmakingManager.Instance.OnMatchFound      += HandleMatchFound;
            MatchmakingManager.Instance.OnLeftQueue       += HandleLeftQueue;
            MatchmakingManager.Instance.OnError           += HandleMatchmakingError;

            SelectMode("CLASSIC");
            SelectVariant("ONE_VS_ONE");
            SetSearchingState(false);
        }

        private void OnDestroy()
        {
            if (MatchmakingManager.Instance == null) return;
            MatchmakingManager.Instance.OnStatusUpdated -= HandleStatus;
            MatchmakingManager.Instance.OnMatchFound    -= HandleMatchFound;
            MatchmakingManager.Instance.OnLeftQueue     -= HandleLeftQueue;
            MatchmakingManager.Instance.OnError         -= HandleMatchmakingError;
        }

        private void HandleMatchmakingError(string msg) => SetStatus($"Error: {msg}");

        private void OnEnable() => SetSearchingState(false);

        private void SelectMode(string mode)
        {
            _mode = mode;
            HighlightButton(ClassicButton,      mode == "CLASSIC");
            HighlightButton(ProfessionalButton, mode == "PROFESSIONAL");
        }

        private void SelectVariant(string variant)
        {
            _variant = variant;
            HighlightButton(OneVsOneButton, variant == "ONE_VS_ONE");
            HighlightButton(TwoVsTwoButton, variant == "TWO_VS_TWO");
        }

        private async void OnFindMatchClicked()
        {
            Debug.Log($"[MatchmakingUI] Find match mode={_mode} variant={_variant}");
            var ok = await MatchmakingManager.Instance.JoinQueueAsync(_mode, _variant);
            if (ok) SetSearchingState(true);
        }

        private async void OnCancelClicked()
        {
            Debug.Log("[MatchmakingUI] Cancel matchmaking");
            await MatchmakingManager.Instance.LeaveQueueAsync();
        }

        private void HandleStatus(MatchmakingStatus status)
        {
            SetStatus("Searching for players...");
            if (QueuePositionLabel) QueuePositionLabel.text = $"Position: #{status.position}";
            if (WaitTimeLabel)
            {
                var mins = status.estimatedWaitSeconds / 60;
                var secs = status.estimatedWaitSeconds % 60;
                WaitTimeLabel.text = mins > 0 ? $"~{mins}m {secs}s" : $"~{secs}s";
            }
        }

        private void HandleMatchFound(string roomId)
        {
            Debug.Log($"[MatchmakingUI] Match found: room {roomId}");
            SetStatus("Match found! Loading...");
            SetSearchingState(false);
            _ = RoomManager.Instance.JoinRoomAsync(roomId);
        }

        private void HandleLeftQueue()
        {
            SetSearchingState(false);
            SetStatus("Search cancelled.");
        }

        private void SetSearchingState(bool searching)
        {
            _searching = searching;
            if (FindMatchButton)    FindMatchButton.gameObject.SetActive(!searching);
            if (CancelButton)       CancelButton.gameObject.SetActive(searching);
            if (SearchingIndicator) SearchingIndicator.SetActive(searching);
            if (ClassicButton)      ClassicButton.interactable      = !searching;
            if (ProfessionalButton) ProfessionalButton.interactable = !searching;
            if (OneVsOneButton)     OneVsOneButton.interactable     = !searching;
            if (TwoVsTwoButton)     TwoVsTwoButton.interactable     = !searching;
            if (!searching)
            {
                if (QueuePositionLabel) QueuePositionLabel.text = "";
                if (WaitTimeLabel)      WaitTimeLabel.text      = "";
            }
        }

        private void SetStatus(string msg)
        {
            if (StatusLabel) StatusLabel.text = msg;
        }

        private static void HighlightButton(Button btn, bool selected)
        {
            if (btn == null) return;
            var c = btn.colors;
            c.normalColor = selected ? Color.green : Color.white;
            btn.colors = c;
        }
    }
}
