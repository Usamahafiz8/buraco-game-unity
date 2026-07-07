using Game.Managers;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.UI
{
    public class PracticeMatchUI : MonoBehaviour
    {
        [Header("Local AI Practice Buttons")]
        public Button Practice1v1ClassicButton;
        public Button Practice1v1ProfessionalButton;
        public Button Practice2v2ClassicButton;
        public Button Practice2v2ProfessionalButton;

        [Header("Scene")]
        public string GameSceneName = "Game";

        private bool _loading;

        private void Start()
        {
            if (Practice1v1ClassicButton != null)
                Practice1v1ClassicButton.onClick.AddListener(StartPractice1v1Classic);

            if (Practice1v1ProfessionalButton != null)
                Practice1v1ProfessionalButton.onClick.AddListener(StartPractice1v1Professional);

            if (Practice2v2ClassicButton != null)
                Practice2v2ClassicButton.onClick.AddListener(StartPractice2v2Classic);

            if (Practice2v2ProfessionalButton != null)
                Practice2v2ProfessionalButton.onClick.AddListener(StartPractice2v2Professional);
        }

        public void StartPractice1v1Classic()
        {
            StartPractice("ONE_VS_ONE", "CLASSIC");
        }

        public void StartPractice1v1Professional()
        {
            StartPractice("ONE_VS_ONE", "PROFESSIONAL");
        }

        public void StartPractice2v2Classic()
        {
            StartPractice("TWO_VS_TWO", "CLASSIC");
        }

        public void StartPractice2v2Professional()
        {
            StartPractice("TWO_VS_TWO", "PROFESSIONAL");
        }

        private async void StartPractice(string variant, string rulesMode)
        {
            if (_loading)
                return;

            _loading = true;
            SetButtonsInteractable(false);

            try
            {
                // Leave online lobby seat before starting offline/local AI.
                if (RoomManager.Instance != null && RoomManager.Instance.IsInitialized)
                {
                    await RoomManager.Instance.LeaveAllLobbyRoomsAsync();
                    RoomManager.Instance.ClearCurrentRoom();
                }

                GameModeManager.SetPracticeMode(variant, rulesMode);

                Debug.Log(
                    $"[PracticeMatchUI] Starting LOCAL AI practice " +
                    $"variant={variant} rules={rulesMode}"
                );

                SceneManager.LoadScene(GameSceneName);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[PracticeMatchUI] Failed to start practice: {ex}");
                _loading = false;
                SetButtonsInteractable(true);
            }
        }

        private void SetButtonsInteractable(bool interactable)
        {
            if (Practice1v1ClassicButton != null)
                Practice1v1ClassicButton.interactable = interactable;

            if (Practice1v1ProfessionalButton != null)
                Practice1v1ProfessionalButton.interactable = interactable;

            if (Practice2v2ClassicButton != null)
                Practice2v2ClassicButton.interactable = interactable;

            if (Practice2v2ProfessionalButton != null)
                Practice2v2ProfessionalButton.interactable = interactable;
        }
    }
}