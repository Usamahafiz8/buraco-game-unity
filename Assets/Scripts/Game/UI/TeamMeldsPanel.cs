using System.Collections.Generic;
using System.Linq;
using Game.Managers;
using Game.Models;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI
{
    /// <summary>
    /// Displays all team melds for the local player's team.
    /// In 2v2 both teammates see the same shared meld pool and can add to any meld.
    /// Attach to a panel visible during gameplay.
    /// </summary>
    public class TeamMeldsPanel : MonoBehaviour
    {
        [Header("Layout")]
        public Transform  MeldContainer;
        public GameObject MeldGroupPrefab;

        [Header("Info")]
        public TMPro.TMP_Text TeamNameLabel;
        public TMPro.TMP_Text TeamScoreLabel;

        private string _localTeamId;
        private readonly List<MeldGroupUI> _meldRowPool = new List<MeldGroupUI>();

        private void Start()
        {
            GameSyncManager.Instance.OnStateUpdated += HandleStateUpdate;
        }

        private void OnDestroy()
        {
            if (GameSyncManager.Instance != null)
                GameSyncManager.Instance.OnStateUpdated -= HandleStateUpdate;
        }

        private void HandleStateUpdate(GameState state)
        {
            if (state?.teams == null) return;

            // Find local player's team
            if (string.IsNullOrEmpty(_localTeamId))
            {
                var localId = GameSyncManager.Instance.LocalPlayerId;
                foreach (var team in state.teams)
                    if (team.playerIds != null && team.playerIds.Contains(localId))
                    { _localTeamId = team.id; break; }
            }

            var myTeam = state.teams.FirstOrDefault(t => t.id == _localTeamId);
            if (myTeam == null) return;

            if (TeamScoreLabel) TeamScoreLabel.text = $"Score: {myTeam.score}";

            PopulateMelds(myTeam, state);
        }

        private void PopulateMelds(TeamGameState team, GameState state)
        {
            int count = team.melds?.Length ?? 0;
            bool canAdd = CanAddToMeld(state);

            for (int i = 0; i < count; i++)
            {
                var row = i < _meldRowPool.Count ? _meldRowPool[i] : CreateMeldRow();
                if (row == null) continue;
                row.gameObject.SetActive(true);
                row.Populate(team.melds[i], canAdd);
            }

            for (int i = count; i < _meldRowPool.Count; i++)
                if (_meldRowPool[i] != null)
                    _meldRowPool[i].gameObject.SetActive(false);
        }

        private MeldGroupUI CreateMeldRow()
        {
            var go = Instantiate(MeldGroupPrefab, MeldContainer);
            var group = go.GetComponent<MeldGroupUI>();
            _meldRowPool.Add(group); // keep index alignment even if the prefab is missing MeldGroupUI
            return group;
        }

        private bool CanAddToMeld(GameState state) =>
            state.currentPlayerId == GameSyncManager.Instance.LocalPlayerId;
    }

    // ── One meld group (a row of cards) ──────────────────────────────────────

    public class MeldGroupUI : MonoBehaviour
    {
        [Header("Cards")]
        public Transform  CardContainer;
        public GameObject CardChipPrefab;

        [Header("Info")]
        public TMPro.TMP_Text MeldTypeLabel;
        public TMPro.TMP_Text OwnerLabel;
        public Button         AddToMeldButton;

        private MeldData _meld;
        private readonly List<GameObject> _cardChipPool = new List<GameObject>();

        public void Populate(MeldData meld, bool canAdd)
        {
            _meld = meld;

            if (MeldTypeLabel) MeldTypeLabel.text = meld.type;
            if (OwnerLabel)    OwnerLabel.text    = $"by {meld.ownerPlayerId?[..6]}";

            if (AddToMeldButton)
            {
                AddToMeldButton.gameObject.SetActive(canAdd);
                AddToMeldButton.onClick.RemoveAllListeners();
                AddToMeldButton.onClick.AddListener(OnAddToMeldClicked);
            }

            int count = meld.cards?.Length ?? 0;
            for (int i = 0; i < count; i++)
            {
                var chip = i < _cardChipPool.Count ? _cardChipPool[i] : CreateChip();
                chip.SetActive(true);
                var label = chip.GetComponentInChildren<TMPro.TMP_Text>();
                var card = meld.cards[i];
                if (label) label.text = $"{card.rank[..1]}{SuitSymbol(card.suit)}";
            }

            for (int i = count; i < _cardChipPool.Count; i++)
                _cardChipPool[i].SetActive(false);
        }

        private GameObject CreateChip()
        {
            var chip = Instantiate(CardChipPrefab, CardContainer);
            _cardChipPool.Add(chip);
            return chip;
        }

        private void OnAddToMeldClicked()
        {
            // Selection is handled by the main game HUD — it passes selected card IDs here.
            // Wire via GameHUD.Instance.RequestAddToMeld(_meld.id)
            Debug.Log($"[MeldGroupUI] Add-to-meld requested for meld {_meld.id}");
            GameHUDEvents.RequestAddToMeld?.Invoke(_meld.id);
        }

        private static string SuitSymbol(string suit) => suit switch
        {
            "HEARTS"   => "♥",
            "DIAMONDS" => "♦",
            "CLUBS"    => "♣",
            "SPADES"   => "♠",
            _          => "?"
        };
    }

    // ── Simple event bus for HUD ↔ meld panel communication ──────────────────

    public static class GameHUDEvents
    {
        public static System.Action<string> RequestAddToMeld;
    }
}
