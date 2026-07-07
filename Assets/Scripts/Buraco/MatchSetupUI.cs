using UnityEngine;
using UnityEngine.UI;

namespace Buraco
{
    public class MatchSetupUI : MonoBehaviour
    {
        public GameManager GM;

        [Header("Panel")]
        public GameObject SetupPanel;

        [Header("Version")]
        public Button ClassicButton;
        public Button ProfessionalButton;

        [Header("Professional Options")]
        public Toggle DirectModeToggle;   // On = Direct
        public Toggle MakartToggle;

        [Header("Match Mode")]
        public Button SingleRoundButton;
        public Button Target500Button;
        public Button Target1000Button;

        [Header("Start")]
        public Button StartMatchButton;


        [Header("Game Info Display")]
        public TMPro.TMP_Text GameModeText;
        private GameVersion selectedVersion = GameVersion.Classic;

        private enum MatchMode
        {
            SingleRound,
            Target500,
            Target1000
        }


        public SimpleUIController UIController;

        private MatchMode selectedMatchMode = MatchMode.SingleRound;

        [Header("Computer AI")]
        public Toggle ComputerAIToggle;
        public BuracoAIController AIController;

        void Start()
        {
            SelectClassic();
            SelectSingleRound();
            if (ComputerAIToggle != null)
                ComputerAIToggle.isOn = true;
            ClassicButton.onClick.AddListener(SelectClassic);
            ProfessionalButton.onClick.AddListener(SelectProfessional);

            SingleRoundButton.onClick.AddListener(SelectSingleRound);
            Target500Button.onClick.AddListener(Select500);
            Target1000Button.onClick.AddListener(Select1000);

            StartMatchButton.onClick.AddListener(StartMatch);

        }

        void SelectClassic()
        {
            selectedVersion = GameVersion.Classic;
            HighlightButton(ClassicButton);

            if (DirectModeToggle != null)
            {
                DirectModeToggle.isOn = false;
                DirectModeToggle.interactable = false;
            }

            if (MakartToggle != null)
            {
                MakartToggle.isOn = false;
                MakartToggle.interactable = false;
            }
        }

        void SelectProfessional()
        {
            selectedVersion = GameVersion.Professional;
            HighlightButton(ProfessionalButton);

            if (DirectModeToggle != null) DirectModeToggle.interactable = true;
            if (MakartToggle != null) MakartToggle.interactable = true;
        }


        void SelectSingleRound()
        {
            selectedMatchMode = MatchMode.SingleRound;
            HighlightMatchButton(SingleRoundButton);
        }

        void Select500()
        {
            selectedMatchMode = MatchMode.Target500;
            HighlightMatchButton(Target500Button);
        }

        void Select1000()
        {
            selectedMatchMode = MatchMode.Target1000;
            HighlightMatchButton(Target1000Button);
        }

        void HighlightButton(Button active)
        {
            SetButtonSelected(ClassicButton, active == ClassicButton);
            SetButtonSelected(ProfessionalButton, active == ProfessionalButton);
        }

        void HighlightMatchButton(Button active)
        {
            SetButtonSelected(SingleRoundButton, active == SingleRoundButton);
            SetButtonSelected(Target500Button, active == Target500Button);
            SetButtonSelected(Target1000Button, active == Target1000Button);
        }


        void SetButtonSelected(Button button, bool selected)
        {
            if (button == null) return;

            var colors = button.colors;

            if (selected)
            {
                colors.normalColor = Color.green;
                colors.selectedColor = Color.green;
                colors.highlightedColor = Color.green;
                colors.pressedColor = new Color(0.75f, 0.95f, 0.75f, 1f);
            }
            else
            {
                colors.normalColor = Color.white;
                colors.selectedColor = Color.white;
                colors.highlightedColor = Color.white;
                colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            }

            button.colors = colors;
        }
        void ResetVersionButtons()
        {
            SetButtonSelected(ClassicButton, false);
            SetButtonSelected(ProfessionalButton, false);
        }

        void ResetMatchButtons()
        {
            SetButtonSelected(SingleRoundButton, false);
            SetButtonSelected(Target500Button, false);
            SetButtonSelected(Target1000Button, false);
        }

        void StartMatch()
        {
            if (GM == null) return;

            string matchModeText = "";
            string versionText = selectedVersion.ToString();
            string endModeText = "";

            switch (selectedMatchMode)
            {
                case MatchMode.SingleRound:
                    GM.ConfigureMatchMode(true, 0);
                    matchModeText = "Single Round";
                    break;

                case MatchMode.Target500:
                    GM.ConfigureMatchMode(false, 500);
                    matchModeText = "Target 500";
                    break;

                case MatchMode.Target1000:
                    GM.ConfigureMatchMode(false, 1000);
                    matchModeText = "Target 1000";
                    break;
            }

            GM.StartNewRound(selectedVersion);
            bool useAI = ComputerAIToggle == null || ComputerAIToggle.isOn;

            if (AIController != null)
            {
                AIController.GM = GM;
                AIController.UI = UIController;
                AIController.SetAIEnabled(useAI);
            }

            if (GM.S != null && GM.S.Players != null && GM.S.Players.Count > 1)
            {
                GM.S.Players[1].Name = useAI ? "Computer" : "Player 2";
            }


            string opponentText = useAI ? "Computer AI" : "Local Player 2";

            if (GameModeText != null)
            {
                if (selectedVersion == GameVersion.Classic)
                    GameModeText.text = $"Mode: Classic | Match: {matchModeText} | Opponent: {opponentText}";
                else
                    GameModeText.text = $"Mode: Professional ({endModeText}) | Match: {matchModeText} | Opponent: {opponentText}";
            }
            if (selectedVersion == GameVersion.Professional)
            {
                GM.S.Rules.EndMode =
                    (DirectModeToggle != null && DirectModeToggle.isOn)
                    ? EndMode.Direct
                    : EndMode.Indirect;

                GM.S.Rules.MakartOption =
                    (MakartToggle != null && MakartToggle.isOn);
            }

            if (selectedVersion == GameVersion.Professional)
            {
                endModeText = (DirectModeToggle != null && DirectModeToggle.isOn)
                    ? "Direct"
                    : "Indirect";
            }

            if (GameModeText != null)
            {
                if (selectedVersion == GameVersion.Classic)
                    GameModeText.text = $"Mode: Classic | Match: {matchModeText}";
                else
                    GameModeText.text = $"Mode: Professional ({endModeText}) | Match: {matchModeText}";
            }

            SetupPanel.SetActive(false);

            if (UIController != null)
                UIController.StartOpeningDeal();
        }
    }
}