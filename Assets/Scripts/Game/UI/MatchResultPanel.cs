using System;
using Game.Managers;
using Game.Models;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

namespace Game.UI
{
    /// <summary>
    /// Buraco Plus-style end-of-match scoreboard. Shows a per-category score
    /// breakdown for the local player (left column) and the opponent (right
    /// column), with EXIT (back to the table list) and REMATCH buttons.
    ///
    /// Populated from a <see cref="MatchResult"/> on game end. The same panel
    /// is shown on BOTH clients so each player sees the final scores before
    /// returning to the lobby.
    ///
    /// Wire the TMP_Text slots and buttons in the Inspector. Any slot left
    /// empty is simply skipped, so you can start with a subset of rows.
    /// </summary>
    public class MatchResultPanel : MonoBehaviour
    {
        [Header("Root")]
        public GameObject PanelRoot;

        [Header("Header")]
        public TMP_Text TitleText;          // YOU WIN! / YOU LOSE! / TIE!

        [Header("Local Player (left column)")]
        public TMP_Text LocalNameText;
        public TMP_Text LocalBoardScoreText;
        public TMP_Text LocalCleanBuracoText;
        public TMP_Text LocalSemiCleanBuracoText;
        public TMP_Text LocalDirtyBuracoText;
        public TMP_Text LocalPotNotTakenText;
        public TMP_Text LocalPaidCardsText;
        public TMP_Text LocalFinishBonusText;
        public TMP_Text LocalRoundScoreText;
        public TMP_Text LocalMatchScoreText;

        [Header("Opponent (right column)")]
        public TMP_Text OpponentNameText;
        public TMP_Text OpponentBoardScoreText;
        public TMP_Text OpponentCleanBuracoText;
        public TMP_Text OpponentSemiCleanBuracoText;
        public TMP_Text OpponentDirtyBuracoText;
        public TMP_Text OpponentPotNotTakenText;
        public TMP_Text OpponentPaidCardsText;
        public TMP_Text OpponentFinishBonusText;
        public TMP_Text OpponentRoundScoreText;
        public TMP_Text OpponentMatchScoreText;

        [Header("Buttons")]
        public Button ExitButton;
        public Button RematchButton;
        [Tooltip("Shown ONLY on the inter-round scoreboard. Tapping it ends the result hold and starts the next round immediately, without waiting out the timer.")]
        public Button NextRoundButton;

        [Header("Navigation")]
        [Tooltip("Scene that hosts the table list / lobby. EXIT returns here.")]
        public string TableListSceneName = "Menu";

        // Raised when the player taps REMATCH. A higher-level system (lobby /
        // matchmaking) can listen and start a fresh game. If nobody handles it,
        // REMATCH falls back to returning to the table list.
        public event Action OnRematchRequested;

        // Raised when the player taps NEXT ROUND on the inter-round scoreboard.
        // MultiplayerBridge listens and ends the result hold immediately.
        public event Action OnNextRoundRequested;

        private bool _routing;

        private void Awake()
        {
            if (PanelRoot == null)
                PanelRoot = gameObject;

            if (ExitButton != null)
            {
                ExitButton.onClick.RemoveAllListeners();
                ExitButton.onClick.AddListener(OnExitClicked);
            }

            if (RematchButton != null)
            {
                RematchButton.onClick.RemoveAllListeners();
                RematchButton.onClick.AddListener(OnRematchClicked);
            }

            if (NextRoundButton != null)
            {
                NextRoundButton.onClick.RemoveAllListeners();
                NextRoundButton.onClick.AddListener(OnNextRoundClicked);
            }

            Hide();
        }

        public void Hide()
        {
            if (PanelRoot != null)
                PanelRoot.SetActive(false);
        }

        /// <summary>
        /// Show the scoreboard for the given result. <paramref name="localPlayerId"/>
        /// decides which entry is rendered in the local (left) column.
        /// </summary>
        public void Show(MatchResult result, string localPlayerId)
        {
            if (PanelRoot != null)
                PanelRoot.SetActive(true);

            if (result == null || result.players == null || result.players.Length == 0)
            {
                if (TitleText != null)
                    TitleText.text = "GAME OVER";
                return;
            }

            // During an inter-round summary the match is still live — hide EXIT /
            // REMATCH so a tap during the brief result hold can't abandon the
            // game. They are restored for the final result.
            bool roundSummary = result.isRoundSummary;
            if (ExitButton != null)
                ExitButton.gameObject.SetActive(!roundSummary);
            if (RematchButton != null)
                RematchButton.gameObject.SetActive(!roundSummary);
            // NEXT ROUND is the inverse — only meaningful on the inter-round scoreboard.
            if (NextRoundButton != null)
                NextRoundButton.gameObject.SetActive(roundSummary);

            PlayerMatchScore local = FindLocal(result.players, localPlayerId);
            PlayerMatchScore opponent = FindOther(result.players, local);

            ApplyColumn(local,
                LocalNameText, LocalBoardScoreText, LocalCleanBuracoText,
                LocalSemiCleanBuracoText, LocalDirtyBuracoText, LocalPotNotTakenText,
                LocalPaidCardsText, LocalFinishBonusText, LocalRoundScoreText,
                LocalMatchScoreText);

            ApplyColumn(opponent,
                OpponentNameText, OpponentBoardScoreText, OpponentCleanBuracoText,
                OpponentSemiCleanBuracoText, OpponentDirtyBuracoText, OpponentPotNotTakenText,
                OpponentPaidCardsText, OpponentFinishBonusText, OpponentRoundScoreText,
                OpponentMatchScoreText);

            if (TitleText != null)
                TitleText.text = roundSummary
                    ? BuildRoundSummaryTitle(local, result.roundNumber)
                    : BuildTitle(local, opponent, result.reason);
        }

        // Inter-round scoreboard heading. Never says "YOU WIN!"/"YOU LOSE!" (which
        // would read as the whole match ending) — it states the round outcome while
        // the cumulative MATCH SCORE column shows where the match actually stands.
        private static string BuildRoundSummaryTitle(PlayerMatchScore local, int roundNumber)
        {
            int n = roundNumber > 0 ? roundNumber : 1;

            if (IsWin(local))
                return $"ROUND {n} COMPLETE\nYou won the round";

            if (IsLoss(local))
                return $"ROUND {n} COMPLETE\nYou lost the round";

            return $"ROUND {n} COMPLETE";
        }

        private string BuildTitle(PlayerMatchScore local, PlayerMatchScore opponent, string reason)
        {
            if (local == null || opponent == null)
                return "GAME OVER";

            bool leftGame = IsLeaveReason(reason);

            // 1) Honor a DECISIVE per-player result when one was set — by the
            //    server's match result, or by MultiplayerBridge's forfeit resolver
            //    which makes the player who LEFT lose and the one who STAYED win.
            //    BuildLocalMatchResult uses "DRAW" as a "not computed" placeholder,
            //    so DRAW is treated as undecided and falls through to the board
            //    score comparison below (preserving normal-finish behavior).
            if (IsWin(local))
                return leftGame
                    ? $"YOU WIN!\n({DisplayName(opponent, "Opponent")} left)"
                    : "YOU WIN!";

            if (IsLoss(local))
                return leftGame
                    ? "YOU LOSE!\n(You left)"
                    : "YOU LOSE!";

            // 2) No decisive result — winner is decided by Board Score.
            if (local.boardScore == opponent.boardScore)
                return "TIE!";

            bool localWon = local.boardScore > opponent.boardScore;

            if (leftGame)
                return localWon
                    ? $"YOU WIN!\n({DisplayName(opponent, "Opponent")} left)"
                    : "YOU LOSE!\n(You left)";

            return localWon ? "YOU WIN!" : "YOU LOSE!";
        }

        private static bool IsLeaveReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return false;

            string r = reason.ToLowerInvariant();
            return r.Contains("abandon") ||
                   r.Contains("left") ||
                   r.Contains("leave") ||
                   r.Contains("resign") ||
                   r.Contains("quit") ||
                   r.Contains("disconnect") ||
                   r.Contains("forfeit");
        }

        private static bool IsLoss(PlayerMatchScore score)
        {
            return score != null &&
                   string.Equals(score.result, "LOSS", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsWin(PlayerMatchScore score)
        {
            return score != null &&
                   string.Equals(score.result, "WIN", StringComparison.OrdinalIgnoreCase);
        }

        private static string DisplayName(PlayerMatchScore score, string fallback)
        {
            return score != null && !string.IsNullOrEmpty(score.playerName)
                ? score.playerName
                : fallback;
        }

        private static PlayerMatchScore FindLocal(PlayerMatchScore[] players, string localPlayerId)
        {
            if (!string.IsNullOrEmpty(localPlayerId))
            {
                foreach (var p in players)
                {
                    if (p != null && p.playerId == localPlayerId)
                        return p;
                }
            }

            // Fall back to the first entry if we can't match the id.
            return players[0];
        }

        private static PlayerMatchScore FindOther(PlayerMatchScore[] players, PlayerMatchScore local)
        {
            foreach (var p in players)
            {
                if (p != null && p != local)
                    return p;
            }

            return null;
        }

        private static void ApplyColumn(
            PlayerMatchScore s,
            TMP_Text name, TMP_Text board, TMP_Text clean, TMP_Text semiClean,
            TMP_Text dirty, TMP_Text potNotTaken, TMP_Text paidCards,
            TMP_Text finishBonus, TMP_Text roundScore, TMP_Text matchScore)
        {
            SetText(name, s != null && !string.IsNullOrEmpty(s.playerName) ? s.playerName : "Player");
            SetText(board, s?.boardScore);
            SetText(clean, s?.cleanBuraco);
            SetText(semiClean, s?.semiCleanBuraco);
            SetText(dirty, s?.dirtyBuraco);
            SetText(potNotTaken, s?.potNotTaken);
            SetText(paidCards, s?.paidCards);
            SetText(finishBonus, s?.finishBonus);
            SetText(roundScore, s?.roundScore);
            SetText(matchScore, s?.matchScore);
        }

        private static void SetText(TMP_Text label, string value)
        {
            if (label != null)
                label.text = value;
        }

        private static void SetText(TMP_Text label, int? value)
        {
            if (label != null)
                label.text = (value ?? 0).ToString();
        }

        private void OnExitClicked()
        {
            ReturnToTableList();
        }

        private void OnNextRoundClicked()
        {
            OnNextRoundRequested?.Invoke();
        }

        private void OnRematchClicked()
        {
            if (OnRematchRequested != null)
            {
                OnRematchRequested.Invoke();
                return;
            }

            // No rematch handler wired — safest fallback is the table list,
            // where the player can re-create or join a table.
            ReturnToTableList();
        }

        private void ReturnToTableList()
        {
            if (_routing)
                return;

            _routing = true;

            // Clean up any lingering game session so the lobby starts fresh.
            GameSyncManager.Instance?.ClearGame();
            PlayerPrefs.DeleteKey("activeGameId");
            PlayerPrefs.Save();

            if (string.IsNullOrEmpty(TableListSceneName))
            {
                Debug.LogError("[MatchResultPanel] TableListSceneName is empty — set it in the Inspector.");
                _routing = false;
                return;
            }

            // Open the Menu scene on the table list (Lobby), not the home screen.
            MenuStartupRouter.RequestOpenLobby();

            SceneManager.LoadScene(TableListSceneName);
        }
    }
}
