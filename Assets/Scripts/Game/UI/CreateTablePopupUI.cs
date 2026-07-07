using Game.Managers;
using Game.Models;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Game.UI
{
    public class CreateTablePopupUI : MonoBehaviour
    {
        [Header("Owner")]
        public TableLobbyUI Owner;

        [Header("Root")]
        public GameObject PopupRoot;

        [Header("Main Buttons")]
        public Button CloseButton;
        public Button CreateTableButton;

        [Header("Player Buttons")]
        public Button TwoPlayersButton;
        public Button FourPlayersButton;

        [Header("Rule Buttons (Classic / Professional)")]
        public Button ClassicButton;
        public Button ProfessionalButton;

        [Header("Mode Toggles (Direct / Indirect — Professional only)")]
        public Toggle DirectToggle;
        public Toggle IndirectToggle;

        [Header("Makart Option (Professional only)")]
        public Toggle MakartToggle;

        // Optional: a single parent object holding Direct/Indirect/Makart.
        // If assigned, it is shown/hidden as a group for Professional rule.
        // If left empty, the individual toggle objects are shown/hidden instead.
        public GameObject ProfessionalOptionsGroup;

        [Header("Dropdowns")]
        public TMP_Dropdown TurnTimeDropdown;
        public TMP_Dropdown PointsDropdown;

        [Header("Status")]
        public TMP_Text StatusText;

        [Header("Button Sprites")]
        public Sprite SelectedButtonSprite;
        public Sprite NormalButtonSprite;

        [Header("Toggle Sprites Optional")]
        public Sprite ToggleOnSprite;
        public Sprite ToggleOffSprite;

        [Header("Create Room Defaults")]
        public string Mode = "CLASSIC";
        public int EntryFeeCoins = 0;
        public int MinLevel = 0;

        // IMPORTANT:
        // This is player minimum requirement, not game target score.
        public int MinPoints = 0;

        private string _selectedVariant = "ONE_VS_ONE";
        private string _selectedRule = "CLASSIC";
        private string _selectedEndMode = "DIRECT";
        private bool _busy;

        private void Start()
        {
            if (CloseButton != null)
            {
                CloseButton.onClick.RemoveAllListeners();
                CloseButton.onClick.AddListener(Close);
            }

            if (CreateTableButton != null)
            {
                CreateTableButton.onClick.RemoveAllListeners();
                CreateTableButton.onClick.AddListener(CreateTable);
            }

            if (TwoPlayersButton != null)
            {
                TwoPlayersButton.onClick.RemoveAllListeners();
                TwoPlayersButton.onClick.AddListener(() => SelectPlayers("ONE_VS_ONE"));
            }

            if (FourPlayersButton != null)
            {
                FourPlayersButton.onClick.RemoveAllListeners();
                FourPlayersButton.onClick.AddListener(() => SelectPlayers("TWO_VS_TWO"));
            }

            if (ClassicButton != null)
            {
                ClassicButton.onClick.RemoveAllListeners();
                ClassicButton.onClick.AddListener(() => SelectRule("CLASSIC"));
            }

            if (ProfessionalButton != null)
            {
                ProfessionalButton.onClick.RemoveAllListeners();
                ProfessionalButton.onClick.AddListener(() => SelectRule("PROFESSIONAL"));
            }

            if (DirectToggle != null)
            {
                DirectToggle.onValueChanged.RemoveAllListeners();
                DirectToggle.onValueChanged.AddListener(OnDirectToggleChanged);
            }

            if (IndirectToggle != null)
            {
                IndirectToggle.onValueChanged.RemoveAllListeners();
                IndirectToggle.onValueChanged.AddListener(OnIndirectToggleChanged);
            }

            if (MakartToggle != null)
            {
                MakartToggle.onValueChanged.RemoveAllListeners();
                MakartToggle.onValueChanged.AddListener(_ => SetToggleSprite(MakartToggle));
            }

            SetupTurnTimeDropdown();
            SetupPointsDropdown();

            SelectPlayers("ONE_VS_ONE");
            SetEndMode("DIRECT");
            SelectRule(Mode);

            Close();
        }

        private void SetupTurnTimeDropdown()
        {
            if (TurnTimeDropdown == null)
                return;

            TurnTimeDropdown.ClearOptions();
            TurnTimeDropdown.AddOptions(new System.Collections.Generic.List<string>
            {
                "20 secs",
                "25 secs",
                "30 secs",
                "40 secs",
                "45 secs",
                "60 secs"
            });

            TurnTimeDropdown.value = 2; // default 30
            TurnTimeDropdown.RefreshShownValue();
        }

        private void SetupPointsDropdown()
        {
            if (PointsDropdown == null)
                return;

            PointsDropdown.ClearOptions();
            PointsDropdown.AddOptions(new System.Collections.Generic.List<string>
            {
                "One Hand",      // single round (targetScore = 0)
                "100 Points",
                "250 Points",
                "500 Points",
                "1000 Points",
                "2500 Points"
            });

            PointsDropdown.value = 3; // default 500 Points
            PointsDropdown.RefreshShownValue();
        }

        public void Open()
        {
            if (PopupRoot != null)
                PopupRoot.SetActive(true);

            SetStatus("");
        }

        public void Close()
        {
            if (PopupRoot != null)
                PopupRoot.SetActive(false);
        }

        private void SelectPlayers(string variant)
        {
            _selectedVariant = variant;

            SetButtonSprite(TwoPlayersButton, variant == "ONE_VS_ONE");
            SetButtonSprite(FourPlayersButton, variant == "TWO_VS_TWO");
        }

        private void SelectRule(string rule)
        {
            _selectedRule = rule == "PROFESSIONAL" ? "PROFESSIONAL" : "CLASSIC";

            bool professional = _selectedRule == "PROFESSIONAL";

            SetButtonSprite(ClassicButton, !professional);
            SetButtonSprite(ProfessionalButton, professional);

            // Direct / Indirect / Makart are Professional-only options.
            SetProfessionalOptionsVisible(professional);
        }

        private void SetProfessionalOptionsVisible(bool visible)
        {
            if (ProfessionalOptionsGroup != null)
            {
                ProfessionalOptionsGroup.SetActive(visible);
                return;
            }

            if (DirectToggle != null) DirectToggle.gameObject.SetActive(visible);
            if (IndirectToggle != null) IndirectToggle.gameObject.SetActive(visible);
            if (MakartToggle != null) MakartToggle.gameObject.SetActive(visible);
        }

        private void SetEndMode(string endMode)
        {
            _selectedEndMode = endMode;

            bool direct = endMode == "DIRECT";

            if (DirectToggle != null)
                DirectToggle.SetIsOnWithoutNotify(direct);

            if (IndirectToggle != null)
                IndirectToggle.SetIsOnWithoutNotify(!direct);

            RefreshToggleSprites();
        }

        private void OnDirectToggleChanged(bool isOn)
        {
            if (!isOn)
            {
                if (IndirectToggle == null || !IndirectToggle.isOn)
                    DirectToggle.SetIsOnWithoutNotify(true);

                RefreshToggleSprites();
                return;
            }

            _selectedEndMode = "DIRECT";

            if (IndirectToggle != null)
                IndirectToggle.SetIsOnWithoutNotify(false);

            RefreshToggleSprites();
        }

        private void OnIndirectToggleChanged(bool isOn)
        {
            if (!isOn)
            {
                if (DirectToggle == null || !DirectToggle.isOn)
                    IndirectToggle.SetIsOnWithoutNotify(true);

                RefreshToggleSprites();
                return;
            }

            _selectedEndMode = "INDIRECT";

            if (DirectToggle != null)
                DirectToggle.SetIsOnWithoutNotify(false);

            RefreshToggleSprites();
        }

        private void SetButtonSprite(Button button, bool selected)
        {
            if (button == null)
                return;

            Image img = button.GetComponent<Image>();

            if (img == null)
                return;

            if (selected && SelectedButtonSprite != null)
                img.sprite = SelectedButtonSprite;
            else if (!selected && NormalButtonSprite != null)
                img.sprite = NormalButtonSprite;
        }

        private void RefreshToggleSprites()
        {
            SetToggleSprite(DirectToggle);
            SetToggleSprite(IndirectToggle);
            SetToggleSprite(MakartToggle);
        }

        private void SetToggleSprite(Toggle toggle)
        {
            if (toggle == null)
                return;

            Image bg = toggle.targetGraphic as Image;

            if (bg == null)
                bg = toggle.GetComponent<Image>();

            if (bg == null)
                return;

            if (toggle.isOn && ToggleOnSprite != null)
                bg.sprite = ToggleOnSprite;
            else if (!toggle.isOn && ToggleOffSprite != null)
                bg.sprite = ToggleOffSprite;
        }

        private int GetSelectedTurnTime()
        {
            if (TurnTimeDropdown == null)
                return 30;

            return TurnTimeDropdown.value switch
            {
                0 => 20,
                1 => 25,
                2 => 30,
                3 => 40,
                4 => 45,
                5 => 60,
                _ => 30
            };
        }

        // Returns the match target score, or 0 for "One Hand" (single round).
        // The server treats targetScore == 0 as single-round; any positive value
        // means "play rounds until a player/team reaches it" (see
        // docs/backend/multiround-and-gameend-sync.md).
        private int GetSelectedPoints()
        {
            if (PointsDropdown == null)
                return 500;

            return PointsDropdown.value switch
            {
                0 => 0,      // One Hand → single round
                1 => 100,
                2 => 250,
                3 => 500,
                4 => 1000,
                5 => 2500,
                _ => 500
            };
        }

        private async void CreateTable()
        {
            if (_busy)
                return;

            if (RoomManager.Instance == null || !RoomManager.Instance.IsInitialized)
            {
                SetStatus("Room manager is not ready.");
                return;
            }

            _busy = true;
            SetInteractable(false);
            SetStatus("Creating table...");

            try
            {
                if (RoomManager.Instance.CurrentRoom != null)
                    await RoomManager.Instance.LeaveRoomAsync();

                int targetScore = GetSelectedPoints();

                bool professional = _selectedRule == "PROFESSIONAL";

                // Direct/Indirect mode and Makart apply only to Professional rule.
                bool makart = professional && MakartToggle != null && MakartToggle.isOn;

                var room = await RoomManager.Instance.CreateRoomAsync(new CreateRoomRequest
                {
                    mode = _selectedRule,
                    variant = _selectedVariant,
                    turnDuration = GetSelectedTurnTime(),
                    entryFeeCoins = EntryFeeCoins,
                    minLevel = MinLevel,

                    // Do NOT put dropdown score here.
                    // This is only minimum required user points.
                    minPoints = MinPoints,

                    endMode = professional ? _selectedEndMode : null,
                    makart = makart,

                    // Dropdown score goes here.
                    targetScore = targetScore
                });

                if (room == null)
                {
                    SetStatus("Create table failed.");
                    _busy = false;
                    SetInteractable(true);
                    await RoomManager.Instance.RefreshRoomsAsync(null, null);
                    return;
                }

                SetStatus("Table created.");
                Close();

                Owner?.OnTableCreatedFromPopup(room);

                await RoomManager.Instance.RefreshRoomsAsync(null, null);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[CreateTablePopupUI] Create table failed: {ex}");
                SetStatus("Create failed.");
            }

            _busy = false;
            SetInteractable(true);
        }

        private void SetInteractable(bool value)
        {
            if (CloseButton != null) CloseButton.interactable = value;
            if (CreateTableButton != null) CreateTableButton.interactable = value;

            if (TwoPlayersButton != null) TwoPlayersButton.interactable = value;
            if (FourPlayersButton != null) FourPlayersButton.interactable = value;

            if (ClassicButton != null) ClassicButton.interactable = value;
            if (ProfessionalButton != null) ProfessionalButton.interactable = value;

            if (DirectToggle != null) DirectToggle.interactable = value;
            if (IndirectToggle != null) IndirectToggle.interactable = value;
            if (MakartToggle != null) MakartToggle.interactable = value;

            if (TurnTimeDropdown != null) TurnTimeDropdown.interactable = value;
            if (PointsDropdown != null) PointsDropdown.interactable = value;
        }

        private void SetStatus(string message)
        {
            if (StatusText != null)
                StatusText.text = message;
        }
    }
}