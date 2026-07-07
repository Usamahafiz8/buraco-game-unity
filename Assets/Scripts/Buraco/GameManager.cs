// Scripts/Buraco/GameManager.cs
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Buraco
{
    public class GameManager : MonoBehaviour
    {
        [Header("Match Mode")]
        public bool SingleRoundMode = true;
        public bool UseTargetScoreMode = false;
        public int TargetScore = 500;

        public event Action<GameEndInfo> GameEnded;
        public BuracoGameState S = new BuracoGameState();

        public event Action StateChanged;
        private string _lastRoundScoreDetails = "";
        public event Action<string> Log;
        public event Action<int, Card> CardDiscarded;

        private System.Random rng = new System.Random();
        public const int SeventyFiveRuleTriggerScore = 1000;
        public const int SeventyFiveRuleBaseRequirement = 75;
        public const int SeventyFiveRulePenaltyIncrement = 20;

        public event Action<bool, int> ProfessionalPotMovedToDeck;
        public int LastAffectedMeldIndex { get; private set; } = -1;

        /// <summary>When true, all player input is blocked (used by MultiplayerBridge during opponent's turn).</summary>
        public bool InputLocked { get; set; } = false;

        /// <summary>Fires StateChanged so subscribers (MultiplayerInputBlocker etc.) update.</summary>
        public void NotifyStateChanged() => StateChanged?.Invoke();

        void Start()
        {
            Application.targetFrameRate = 60;

            // Perf: Player Settings ships stack traces = ScriptOnly for ALL log
            // types, so every Debug.Log/Warning walks + allocates a managed stack
            // trace. Gameplay fires hundreds of logs per move/animation, making
            // that walk a real mobile hitch source. Drop traces for the two
            // high-frequency, low-value types; keep them for Error/Exception/Assert
            // so crash diagnostics still carry a stack.
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            Application.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
        }

        public void Activate75RuleForPlayer(PlayerState player)
        {
            if (player == null) return;

            player.SeventyFiveRuleActive = true;
            player.SeventyFiveRuleSatisfiedThisRound = false;
            player.SeventyFiveRuleRequiredScore = SeventyFiveRuleBaseRequirement;
            player.SeventyFiveRuleFailedAttempts = 0;
        }

        public void Clear75RuleForPlayer(PlayerState player)
        {
            if (player == null) return;

            player.SeventyFiveRuleActive = false;
            player.SeventyFiveRuleSatisfiedThisRound = false;
            player.SeventyFiveRuleRequiredScore = 0;
            player.SeventyFiveRuleFailedAttempts = 0;
        }

        public void Initialize75RuleForNewRound()
        {
            if (S == null || S.Players == null) return;

            foreach (var player in S.Players)
            {
                if (player == null) continue;

                if (player.Score >= SeventyFiveRuleTriggerScore)
                    Activate75RuleForPlayer(player);
                else
                    Clear75RuleForPlayer(player);
            }
        }

        private int ScoreCardsFor75Rule(List<Card> selected)
        {
            if (selected == null || S == null || S.Rules == null) return 0;
            return selected.Where(c => c != null).Sum(c => Scoring.CardPoints(c, S.Rules));
        }

        private bool Validate75RuleAttempt(List<Card> selected, out string reason)
        {
            reason = "";

            var player = S?.Current;
            if (player == null ||
                !player.SeventyFiveRuleActive ||
                player.SeventyFiveRuleSatisfiedThisRound)
            {
                return true;
            }

            int required = player.SeventyFiveRuleRequiredScore > 0
                ? player.SeventyFiveRuleRequiredScore
                : SeventyFiveRuleBaseRequirement;
            int selectedScore = ScoreCardsFor75Rule(selected);

            if (selectedScore >= required)
                return true;

            int shortBy = required - selectedScore;
            player.SeventyFiveRuleFailedAttempts++;
            player.SeventyFiveRuleRequiredScore = required + SeventyFiveRulePenaltyIncrement;

            reason =
                $"75-rule: minimum {required} points required. " +
                $"Selected cards are {selectedScore} points, {shortBy} short. " +
                $"Penalty applied; next minimum is {player.SeventyFiveRuleRequiredScore} points.";

            StateChanged?.Invoke();
            return false;
        }

        private void Mark75RuleSatisfiedIfNeeded(List<Card> selected)
        {
            var player = S?.Current;
            if (player == null ||
                !player.SeventyFiveRuleActive ||
                player.SeventyFiveRuleSatisfiedThisRound)
            {
                return;
            }

            int required = player.SeventyFiveRuleRequiredScore > 0
                ? player.SeventyFiveRuleRequiredScore
                : SeventyFiveRuleBaseRequirement;

            if (ScoreCardsFor75Rule(selected) < required)
                return;

            player.SeventyFiveRuleActive = false;
            player.SeventyFiveRuleSatisfiedThisRound = true;
            player.SeventyFiveRuleRequiredScore = 0;

            Emit($"{player.Name} satisfied the 75-rule.");
        }

        // =========================================================
        // Classic helpers
        // =========================================================
        private bool WouldLeaveExactlyOneCardAfterPlay(int selectedCount)
            => (S.Current.Hand.Count - selectedCount) == 1;

        private bool WouldEmptyHandAfterPlay(int selectedCount)
            => (S.Current.Hand.Count - selectedCount) == 0;

        /// <summary>
        /// Classic AFTER POT:
        /// - cannot finish by flyer to 0
        /// - if no Buraco, cannot leave 1 card (would try to close without buraco)
        /// </summary>
        private bool Classic_BlockFlyerCloseAfterPot(int selectedCount, bool willHaveBuracoAfterPlay, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Classic) return false;
            if (!S.Current.HasTakenPot) return false;

            if (WouldEmptyHandAfterPlay(selectedCount))
            {
                reason = "You can't finish by melding all your cards — discard one valid card to finish.";
                return true;
            }

            // Being left with exactly 1 card is only legal when a Buraco will
            // exist AFTER this play — and that explicitly includes the case where
            // THIS meld is the one that creates the Buraco. We therefore check
            // willHaveBuracoAfterPlay (post-play) rather than the pre-play
            // HasBuraco, so a buraco-creating meld is allowed through and the
            // player can then legally discard their remaining card.
            if (!willHaveBuracoAfterPlay && WouldLeaveExactlyOneCardAfterPlay(selectedCount))
            {
                reason = "You can't be left with 1 card before making a Buraco.";
                return true;
            }

            return false;
        }

        /// <summary>
        /// Classic last discard rule:
        /// - BEFORE POT: discarding last card is allowed (it triggers pot pickup, not closing)
        /// - AFTER POT: last discard = closing attempt -> must have buraco, cannot discard wild (Joker/2)
        /// </summary>
        private bool Classic_BlockInvalidLastDiscard(Card card, out string reason)
        {
            reason = "";
            if (S.Rules.Version != GameVersion.Classic) return false;

            bool wouldEmpty = (S.Current.Hand.Count == 1);
            if (!wouldEmpty) return false;

            if (!S.Current.HasTakenPot) return false; // before pot: allowed

            if (!S.Current.HasBuraco)
            {
                reason = "Classic: you must have at least one Buraco (7+) before closing.";
                return true;
            }

            if (card.IsJoker || card.IsTwo)
            {
                reason = "Classic: last discarding card can't be a wildcard (Joker or 2).";
                return true;
            }

            return false;
        }

        /// <summary>
        /// Pre-check used by the UI BEFORE starting any discard animation, so a
        /// discard the rules forbid is rejected with NO animation. Mirrors the
        /// validation inside <see cref="DiscardSelected"/> and works in both
        /// offline and multiplayer (the client mirrors the authoritative state).
        ///
        /// Key Classic rule: after a pot has been taken, discarding the last
        /// card is a CLOSE attempt and is illegal without a Buraco — so the
        /// player can never be left stuck on a 1-card hand they can't play.
        /// </summary>
        public bool CanDiscard(Card card, out string reason)
        {
            reason = "";

            if (S == null || S.Current == null) { reason = "No current player."; return false; }
            if (S.RoundEnded) { reason = "Round already ended."; return false; }
            if (S.Phase == TurnPhase.MustDrawOrTakeDiscard) { reason = "You must draw or take discard first."; return false; }
            if (card == null) { reason = "No card selected."; return false; }
            if (!S.Current.Hand.Contains(card)) { reason = "Card not in hand."; return false; }

            if (S.Rules.Version == GameVersion.Classic &&
                Classic_BlockInvalidLastDiscard(card, out var classicReason))
            {
                reason = classicReason;
                return false;
            }

            if (S.Rules.Version == GameVersion.Professional &&
                Professional_BlockInvalidLastDiscard(card, out var proReason))
            {
                reason = proReason;
                return false;
            }

            return true;
        }

        // =========================================================
        // Hand sorting
        // =========================================================
        private void SortHand(PlayerState player)
        {
            player.Hand = player.Hand
                .OrderBy(c => c.IsJoker ? 99 : (int)c.Suit) // jokers last (professional deck has none)
                .ThenBy(c => c.Rank == Rank.Ace ? 14 : (int)c.Rank) // Ace sorts high (after King), not low
                .ToList();
        }

        // =========================================================
        // Round setup
        // =========================================================
        public void StartNewRound(GameVersion version)
        {
            var prevEndMode = S?.Rules?.EndMode ?? EndMode.Indirect;
            var prevMakart = S?.Rules?.MakartOption ?? false;

            S = new BuracoGameState();

            // Practice buttons decide rules.
            if (Game.Managers.GameModeManager.IsPractice)
            {
                version = Game.Managers.GameModeManager.IsProfessional
                    ? GameVersion.Professional
                    : GameVersion.Classic;
            }

            S.Rules.Version = version;

            if (version == GameVersion.Professional)
            {
                S.Rules.EndMode = prevEndMode;
                S.Rules.MakartOption = prevMakart;
            }
            else
            {
                S.Rules.EndMode = EndMode.Indirect;
                S.Rules.MakartOption = false;
            }

            SetupPracticePlayers();

            BuildAndShuffleDeck();

            S.Phase = TurnPhase.MustDrawOrTakeDiscard;
            S.RoundEnded = false;
            S.CurrentPlayerIndex = 0;

            Emit(
                $"New round prepared. " +
                $"mode={S.Rules.Version} variant={Game.Managers.GameModeManager.ActiveVariant} " +
                $"players={S.Players.Count}"
            );

            StateChanged?.Invoke();
        }
        private void SetupPracticePlayers()
        {
            if (S == null)
                S = new BuracoGameState();

            if (S.Players == null)
                S.Players = new List<PlayerState>();

            S.Players.Clear();

            int playerCount = Game.Managers.GameModeManager.PlayerCount;

            for (int i = 0; i < playerCount; i++)
            {
                string name;

                if (playerCount == 4)
                {
                    name = i switch
                    {
                        0 => "You",
                        1 => "AI Opponent 1",
                        2 => "AI Partner",
                        3 => "AI Opponent 2",
                        _ => $"Player {i + 1}"
                    };
                }
                else
                {
                    name = i == 0 ? "You" : "AI Opponent";
                }

                var player = new PlayerState(name);

                player.SeatIndex = i;

                if (playerCount == 4)
                {
                    // 2v2:
                    // player 0 + player 2 = team "1"
                    // player 1 + player 3 = team "2"
                    player.TeamId = (i == 0 || i == 2) ? "1" : "2";
                }
                else
                {
                    // 1v1:
                    // each player has separate team
                    player.TeamId = (i + 1).ToString();
                }

                S.Players.Add(player);
            }

            Debug.Log(
                $"[GameManager] Practice players ready. " +
                $"count={S.Players.Count} variant={Game.Managers.GameModeManager.ActiveVariant}"
            );
        }


        public Card DealCardToPlayer(int playerIndex, bool sortAfter = false)
        {
            if (S == null || S.Deck == null) return null;
            if (playerIndex < 0 || playerIndex >= S.Players.Count) return null;

            var c = S.Deck.Draw();
            if (c == null) return null;

            S.Players[playerIndex].Hand.Add(c);

            if (sortAfter)
                SortHand(S.Players[playerIndex]);

            StateChanged?.Invoke();
            return c;
        }

        public Card DealCardToPot(bool potA)
        {
            if (S == null || S.Deck == null) return null;

            var c = S.Deck.Draw();
            if (c == null) return null;

            if (potA) S.PotA.Cards.Add(c);
            else S.PotB.Cards.Add(c);

            StateChanged?.Invoke();
            return c;
        }

        public Card CreateInitialDiscard()
        {
            if (S == null || S.Deck == null) return null;

            var c = S.Deck.Draw();
            if (c == null) return null;

            S.Discard.Add(c);
            StateChanged?.Invoke();
            return c;
        }

        public void SetStartingPlayer(int playerIndex)
        {
            if (Game.Managers.GameModeManager.IsMultiplayer) return;
            if (S == null || S.Players == null || S.Players.Count == 0) return;

            // In multiplayer the server decides who goes first; ignore the local toss result.
            // MultiplayerBridge will set CurrentPlayerIndex correctly via ApplyToLocal().
            if (Game.Managers.GameModeManager.IsMultiplayer) return;

            S.CurrentPlayerIndex = Mathf.Clamp(playerIndex, 0, S.Players.Count - 1);
            Emit($"First player: {S.Current.Name}");
            StateChanged?.Invoke();
        }


        public Card DrawRawCard()
        {
            if (S == null || S.Deck == null) return null;
            return S.Deck.Draw();
        }



        public int CompareCardsForOpening(Card a, Card b)
        {
            int Value(Card c)
            {
                if (c == null) return -1;
                if (c.Rank == Rank.Joker) return 15;
                if (c.Rank == Rank.Ace) return 14;
                return (int)c.Rank;
            }

            return Value(a).CompareTo(Value(b));
        }


        private void BuildAndShuffleDeck()
        {
            var cards = new List<Card>();

            // Two decks
            for (int d = 0; d < 2; d++)
            {
                foreach (Suit suit in new[] { Suit.Clubs, Suit.Diamonds, Suit.Hearts, Suit.Spades })
                {
                    for (int r = 1; r <= 13; r++)
                        cards.Add(new Card(suit, (Rank)r));
                }

                // Professional uses NO jokers; Classic includes jokers
                if (S.Rules.IncludeJokers)
                {
                    cards.Add(new Card(Suit.None, Rank.Joker));
                    cards.Add(new Card(Suit.None, Rank.Joker));
                }
            }

            cards = cards.OrderBy(_ => rng.Next()).ToList();
            S.Deck = new Deck(cards);
        }

        private void Deal()
        {
            for (int i = 0; i < S.Rules.HandSize; i++)
            {
                foreach (var p in S.Players)
                    p.Hand.Add(S.Deck.Draw());
            }

            foreach (var p in S.Players) SortHand(p);

            for (int i = 0; i < S.Rules.PotSize; i++) S.PotA.Cards.Add(S.Deck.Draw());
            for (int i = 0; i < S.Rules.PotSize; i++) S.PotB.Cards.Add(S.Deck.Draw());

            S.Discard.Add(S.Deck.Draw());

            Emit($"Dealt hands. Deck now: {S.Deck.Count}. Discard top: {S.Discard.Top}");
        }

        // =========================================================
        // Turn actions
        // =========================================================
        public Card DrawFromDeck()
        {
            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                if (InputLocked)
                {
                    Emit("Not your turn.");
                    return null;
                }

                if (S == null || S.Current == null)
                {
                    Emit("No current player.");
                    return null;
                }

                if (S.Phase != TurnPhase.MustDrawOrTakeDiscard)
                {
                    Emit("You already drew. Meld or discard.");
                    return null;
                }

                if (S.Deck == null || S.Deck.Count <= 0)
                {
                    Emit("Deck empty.");
                    return null;
                }

                // DO NOT mutate local phase here. Server is authoritative.
                // Only lock input AFTER we know the emit actually went out — otherwise
                // a silently-dropped emit (socket disconnected/recreating right after
                // game join) leaves the player frozen with no server response coming.
                bool emitted = Game.Managers.GameSyncManager.Instance?.DrawFromStock() ?? false;

                if (!emitted)
                {
                    // The move was parked and will auto-send the moment the socket
                    // reconnects (see GameSocketClient.EmitMoveOrQueue), so this is
                    // a soft "hang on" rather than a hard failure.
                    Emit("Connection dropped — reconnecting, your draw will retry automatically.");
                    return null;
                }

                InputLocked = true;
                StateChanged?.Invoke();
                return null;
            }

            // keep your existing offline code below this line
            if (S.RoundEnded) return null;
            if (S.Phase != TurnPhase.MustDrawOrTakeDiscard)
            {
                Emit("You must finish your turn actions first.");
                return null;
            }

            if (!EnsureProfessionalDeckAvailableForDraw())
            {
                if (Professional_TryEndRoundIfNoCardsRemain())
                    return null;

                Emit("Deck empty.");
                return null;
            }

            var c = S.Deck.Draw();
            if (c == null)
            {
                if (Professional_TryEndRoundIfNoCardsRemain())
                    return null;

                Emit("Deck empty.");
                return null;
            }

            S.Current.Hand.Add(c);

            Emit($"{S.Current.Name} drew {c}");
            S.Phase = TurnPhase.CanMeld;

            CheckClassicDeckEnd();

            // In case this draw emptied the last available stock source
            if (!S.RoundEnded)
                Professional_TryEndRoundIfNoCardsRemain();

            StateChanged?.Invoke();
            return c;
        }

        public bool TakeDiscardPile()
        {
            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                if (InputLocked)
                {
                    Emit("Not your turn.");
                    return false;
                }

                if (S == null || S.Current == null)
                {
                    Emit("No current player.");
                    return false;
                }

                if (S.Phase != TurnPhase.MustDrawOrTakeDiscard)
                {
                    Emit("You already drew. Meld or discard.");
                    return false;
                }

                if (S.Discard == null || S.Discard.Count == 0)
                {
                    Emit("Discard is empty.");
                    return false;
                }

                // DO NOT mutate local phase here. Server is authoritative.
                // Only lock input AFTER the emit actually goes out (see DrawFromDeck).
                bool emitted = Game.Managers.GameSyncManager.Instance?.DrawFromDiscard() ?? false;

                if (!emitted)
                {
                    // Parked for auto-send on reconnect (see EmitMoveOrQueue).
                    Emit("Connection dropped — reconnecting, your move will retry automatically.");
                    return false;
                }

                InputLocked = true;
                StateChanged?.Invoke();
                return true;
            }

            if (S.RoundEnded) return false;

            if (S.Phase != TurnPhase.MustDrawOrTakeDiscard)
            {
                Emit("You must finish your turn actions first.");
                return false;
            }

            if (S.Rules.Version == GameVersion.Professional && S.Rules.MakartOption)
            {
                if (S.Current.Hand.Count == 1 && S.Discard.Count == 1)
                {
                    Emit("MAKART: You must draw from deck (both you and discard have 1 card).");
                    return false;
                }
            }

            var cards = S.Discard.TakeAll();
            if (cards.Count == 0)
            {
                Emit("Discard is empty.");
                return false;
            }

            S.Current.Hand.AddRange(cards);

            Emit($"{S.Current.Name} took discard pile ({cards.Count} cards).");
            S.Phase = TurnPhase.CanMeld;

            if (!S.RoundEnded)
                Professional_TryEndRoundIfNoCardsRemain();

            StateChanged?.Invoke();
            return true;
        }

        public bool MeldSelected(List<Card> selected, out string reason)
        {
            reason = "";
            LastAffectedMeldIndex = -1;

            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                if (InputLocked)
                {
                    reason = "Not your turn.";
                    return false;
                }

                if (S == null || S.Current == null)
                {
                    reason = "No current player.";
                    return false;
                }

                if (S.Phase == TurnPhase.MustDrawOrTakeDiscard)
                {
                    reason = "Draw from deck or take discard pile first.";
                    return false;
                }

                if (S.Phase != TurnPhase.CanMeld &&
                    S.Phase != TurnPhase.MustDiscardOrClose)
                {
                    reason = "You cannot meld right now.";
                    return false;
                }

                if (selected == null || selected.Count < 3)
                {
                    reason = "Select at least 3 cards.";
                    return false;
                }

                foreach (var c in selected)
                {
                    if (c == null || !S.Current.Hand.Contains(c))
                    {
                        reason = $"Card {c} is not in your hand.";
                        return false;
                    }
                }

                if (!MeldValidator.TryCreateMeld(selected, S.Rules, out var testMeld, out reason))
                {
                    return false;
                }

                // Auto-merge into an existing meld of the same shape:
                //   - same-rank set       (e.g. "9 9 9" + new 9s → extend)
                //   - same-suit run that  (e.g. "3♠4♠5♠" + new 6♠7♠8♠ → extend)
                //     combines into a single valid run.
                // Without this, a 3+-card play always created a NEW meld even
                // when it clearly belonged on an existing one. Adding 1–2 cards
                // worked because the UI routes those through AddSelectedToMeld
                // with an explicit meld; 3+ cards comes through here.
                int mpMergeIntoIndex = FindExistingExtendableMeldIndex(S.Current, testMeld);
                if (mpMergeIntoIndex >= 0)
                {
                    return AddSelectedToMeld(selected, mpMergeIntoIndex, out reason);
                }

                // Classic: you cannot leave a lone Joker/2 as your last card
                // (mirror offline). Checked before the flyer/leave guards.
                if (Classic_BlockLeavingSingleWildcardAfterPlay(selected, out var mpClassicWildReason))
                {
                    reason = mpClassicWildReason;
                    return false;
                }

                // Classic: after a pot is taken you cannot meld in a way that
                // empties your hand (flyer close) or leaves exactly 1 card
                // without a Buraco — otherwise you'd be stuck on a last card you
                // can't legally discard. A meld that ITSELF creates a Buraco is
                // allowed, so feed in the post-play Buraco state. Enforce locally
                // so the move is rejected BEFORE any animation / server send.
                bool mpWillHaveBuracoAfterPlay =
                    S.Current.HasBuraco || testMeld.BuracoType != BuracoType.None;

                if (S.Rules.Version == GameVersion.Classic &&
                    Classic_BlockFlyerCloseAfterPot(selected.Count, mpWillHaveBuracoAfterPlay, out var mpClassicLeaveReason))
                {
                    reason = mpClassicLeaveReason;
                    return false;
                }

                // Professional pre-checks (mirror the offline branch) so a meld
                // that would strand the player in an illegal near-empty state is
                // rejected BEFORE it's sent. In particular, Professional DIRECT:
                // you may not be left with 1 card you can't finish on the fly
                // (the last card can't be discarded in Direct mode), so melding
                // down to a dead 1-card hand must be blocked here — otherwise the
                // player gets stuck / the game wrongly ends on a last discard.
                if (Professional_BlockIllegalPostPlayState(selected.Count, mpWillHaveBuracoAfterPlay, out var mpProReason))
                {
                    reason = mpProReason;
                    return false;
                }

                if (ProDirect_BlockLeaveOneCard(selected, mpWillHaveBuracoAfterPlay, out var mpProDirectReason))
                {
                    reason = mpProDirectReason;
                    return false;
                }

                if (ProIndirect_BlockLeaveOneCard(selected, mpWillHaveBuracoAfterPlay, out var mpProIndirectReason))
                {
                    reason = mpProIndirectReason;
                    return false;
                }

                // Professional DIRECT only: if this play takes the hand to ≤ 1
                // card, verify the resulting hand can actually be finished on the
                // fly (no dead end). Mirrors the offline dead-hand guard.
                int mpRemainingAfterPlay = S.Current.Hand.Count - selected.Count;
                if (mpRemainingAfterPlay <= 1 &&
                    S.Rules.Version == GameVersion.Professional &&
                    S.Rules.EndMode == EndMode.Direct)
                {
                    var mpResultingMelds = S.Current.Melds.Select(CloneMeld).ToList();
                    mpResultingMelds.Add(CloneMeld(testMeld));

                    if (ProfessionalDirect_WouldLeaveDeadHand(selected, mpResultingMelds, out var mpDeadHandReason))
                    {
                        reason = mpDeadHandReason;
                        return false;
                    }
                }

                if (!Validate75RuleAttempt(selected, out reason))
                    return false;

                var cardIds = selected
                    .Select(c => Game.Managers.MultiplayerBridge.GetCardId(c))
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToArray();

                if (cardIds.Length != selected.Count)
                {
                    reason = "Some selected cards have no server ID.";
                    return false;
                }

                Debug.Log($"[GM] MP MeldSelected request only cards=[{string.Join(",", cardIds)}]");

                Game.Managers.MultiplayerBridge.MarkPendingCreateMeld(cardIds);
                Game.Managers.GameSyncManager.Instance?.PlayMeld(cardIds);
                Mark75RuleSatisfiedIfNeeded(selected);

                S.Phase = TurnPhase.CanMeld;
                return true;
            }

            if (S.RoundEnded) { reason = "Round already ended."; return false; }
            if (S.Current == null) { reason = "No current player."; return false; }
            if (S.Phase == TurnPhase.MustDrawOrTakeDiscard) { reason = "You must draw/take discard first."; return false; }
            if (selected == null || selected.Count < 3) { reason = "Select at least 3 cards."; return false; }

            foreach (var c in selected)
            {
                if (c == null) { reason = "Selected card is null."; return false; }
                if (!S.Current.Hand.Contains(c)) { reason = "Selected cards must all be in your hand."; return false; }
            }

            bool wouldEmptyHand = selected.Count == S.Current.Hand.Count;

            if (S.Rules.Version == GameVersion.Classic &&
                wouldEmptyHand &&
                !S.Current.HasTakenPot &&
                S.PotA.Taken && S.PotB.Taken)
            {
                reason = "No pot available. You cannot empty your hand.";
                return false;
            }

            if (!MeldValidator.TryCreateMeld(selected, S.Rules, out var meld, out reason))
                return false;

            if (Classic_BlockLeavingSingleWildcardAfterPlay(selected, out var classicWildcardReason))
            {
                reason = classicWildcardReason;
                return false;
            }

            // Check whether this "new meld" should merge into an existing meld of
            // the same shape — same-rank set (e.g. 9 9 9 + 9 9 9) OR same-suit
            // contiguous run (e.g. 3♠4♠5♠ + 6♠7♠8♠). Without this, 3+ cards
            // always created a new meld even when they clearly extended one.
            int mergeIntoIndex = FindExistingExtendableMeldIndex(S.Current, meld);

            // PRE-VALIDATE THE MERGE ON A COPY FIRST
            // This prevents partial commits like adding the Qs but failing on the extra 2.
            Meld simulatedMergedMeld = null;
            if (mergeIntoIndex >= 0)
            {
                var target = S.Current.Melds[mergeIntoIndex];

                if (target.Type == MeldType.Set)
                {
                    // Per-card simulation for sets — produces the precise error
                    // message ("You cannot create another 9 set...") if a card
                    // refuses (e.g. a second wild in the combined set).
                    var targetCopy = CloneMeld(target);

                    foreach (var c in meld.Cards)
                    {
                        if (!MeldValidator.TryAddCard(targetCopy, c, S.Rules, out var mergeReason))
                        {
                            reason = $"You cannot create another {targetCopy.Cards.FirstOrDefault(x => !S.Rules.IsWild(x))?.Rank} set. Add only valid card(s) to the existing set. {mergeReason}";
                            return false;
                        }
                    }

                    simulatedMergedMeld = targetCopy;
                }
                else // Run
                {
                    // Runs need the whole combined card list validated at once —
                    // an out-of-order incremental add (e.g. 7 before bridging 6
                    // arrives) would falsely fail the per-card check. The
                    // candidate index was already vetted by
                    // FindExistingExtendableRunIndex, so this should succeed; if
                    // it doesn't, surface the rule's reason directly.
                    var combined = target.Cards
                        .Concat(meld.Cards)
                        .Where(c => c != null)
                        .ToList();

                    if (!MeldValidator.TryCreateMeld(combined, S.Rules, out simulatedMergedMeld, out reason))
                        return false;

                    // Preserve the professional "once dirty, always dirty" flag
                    // across the merge.
                    if (simulatedMergedMeld != null)
                        simulatedMergedMeld.EverDirty = target.EverDirty || simulatedMergedMeld.EverDirty;
                }
            }

            bool willHaveBuracoAfterPlay =
                S.Current.HasBuraco ||
                (mergeIntoIndex >= 0
                    ? simulatedMergedMeld != null && simulatedMergedMeld.BuracoType != BuracoType.None
                    : meld.BuracoType != BuracoType.None);

            // Classic: after a pot is taken, don't allow a play that empties the
            // hand or leaves exactly 1 card unless a Buraco exists after the play
            // (including a Buraco created by THIS meld). Checked here, after the
            // post-play Buraco state is known, so a buraco-creating meld is allowed.
            if (S.Rules.Version == GameVersion.Classic &&
                Classic_BlockFlyerCloseAfterPot(selected.Count, willHaveBuracoAfterPlay, out var classicReason))
            {
                reason = classicReason;
                return false;
            }

            if (Professional_BlockIllegalPostPlayState(selected.Count, willHaveBuracoAfterPlay, out var proReason))
            {
                reason = proReason;
                return false;
            }

            if (ProDirect_BlockLeaveOneCard(selected, willHaveBuracoAfterPlay, out var proDirectReason))
            {
                reason = proDirectReason;
                return false;
            }

            if (ProIndirect_BlockLeaveOneCard(selected, willHaveBuracoAfterPlay, out var proIndirectReason))
            {
                reason = proIndirectReason;
                return false;
            }

            int remainingAfterPlay = S.Current.Hand.Count - selected.Count;

            if (remainingAfterPlay <= 1 &&
                S.Rules.Version == GameVersion.Professional &&
                S.Rules.EndMode == EndMode.Direct)
            {
                var resultingMelds = S.Current.Melds
                    .Select(CloneMeld)
                    .ToList();

                if (mergeIntoIndex >= 0)
                {
                    resultingMelds[mergeIntoIndex] = CloneMeld(simulatedMergedMeld);
                }
                else
                {
                    resultingMelds.Add(CloneMeld(meld));
                }

                if (ProfessionalDirect_WouldLeaveDeadHand(selected, resultingMelds, out var deadHandReason))
                {
                    reason = deadHandReason;
                    return false;
                }
            }

            if (!Validate75RuleAttempt(selected, out reason))
                return false;

            // COMMIT ONLY AFTER EVERYTHING IS VALID
            foreach (var c in selected)
                S.Current.Hand.Remove(c);

            SortHand(S.Current);

            if (mergeIntoIndex >= 0)
            {
                S.Current.Melds[mergeIntoIndex] = simulatedMergedMeld;
                meld = S.Current.Melds[mergeIntoIndex];
                LastAffectedMeldIndex = mergeIntoIndex;

                string kind = meld.Type == MeldType.Run ? "run" : "set";
                Emit($"{S.Current.Name} automatically added cards to existing {kind} #{mergeIntoIndex}: {meld}");
            }
            else
            {
                S.Current.Melds.Add(meld);
                LastAffectedMeldIndex = S.Current.Melds.Count - 1;

                Emit($"{S.Current.Name} created meld: {meld}");
            }

            Mark75RuleSatisfiedIfNeeded(selected);

            if (S.Rules.Version == GameVersion.Professional && meld.IsBuracoOf2)
            {
                Emit("Professional: BURACO OF 2! Game ends immediately.");
                EndRound(
                    closedByPlayerIndex: S.CurrentPlayerIndex,
                    forceWinnerIndex: S.CurrentPlayerIndex,
                    forceReason: "Buraco of 2");
                StateChanged?.Invoke();
                return true;
            }

            if (S.Current.Hand.Count == 0)
                HandleHandEmptyAfterAction(discardHappened: false);
            else
                S.Phase = TurnPhase.MustDiscardOrClose;

            StateChanged?.Invoke();
            return true;
        }

        public bool AddSelectedToMeld(List<Card> selected, int meldIndex, out string reason)
        {
            reason = "";

            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                Debug.Log($"[GM] MP AddSelectedToMeld request meldIndex={meldIndex} selected={selected?.Count ?? 0}");

                if (InputLocked)
                {
                    reason = "Not your turn.";
                    return false;
                }

                if (S == null || S.Current == null)
                {
                    reason = "No current player.";
                    return false;
                }

                if (S.Phase == TurnPhase.MustDrawOrTakeDiscard)
                {
                    reason = "Draw from deck or take discard pile first.";
                    return false;
                }

                if (S.Phase != TurnPhase.CanMeld &&
                    S.Phase != TurnPhase.MustDiscardOrClose)
                {
                    reason = "You cannot add to meld right now.";
                    return false;
                }

                if (selected == null || selected.Count == 0)
                {
                    reason = "No cards selected.";
                    return false;
                }

                if (meldIndex < 0 || meldIndex >= S.Current.Melds.Count)
                {
                    reason = $"Invalid meld index. index={meldIndex}, count={S.Current.Melds.Count}";
                    return false;
                }

                foreach (var c in selected)
                {
                    if (c == null || !S.Current.Hand.Contains(c))
                    {
                        reason = $"Selected card {c} is not in your hand.";
                        return false;
                    }
                }

                var targetMeld = S.Current.Melds[meldIndex];

                if (targetMeld == null)
                {
                    reason = "Target meld is null.";
                    return false;
                }

                // Build the final meld exactly as it would exist after adding the selected cards.
                var combinedCards = targetMeld.Cards
                    .Concat(selected)
                    .Where(c => c != null)
                    .ToList();

                if (!MeldValidator.TryCreateMeld(combinedCards, S.Rules, out var normalizedCombinedMeld, out reason))
                {
                    Debug.LogWarning(
                        $"[GM] MP AddSelectedToMeld combined validation failed. " +
                        $"targetType={targetMeld.Type} cards=[{string.Join(",", combinedCards)}] reason={reason}"
                    );
                    return false;
                }

                // If backend/Unity previously mis-classified a run as Set,
                // the combined validation corrects it here.
                Debug.Log(
                    $"[GM] MP AddSelectedToMeld normalized final meld " +
                    $"type={normalizedCombinedMeld.Type} cards=[{string.Join(",", normalizedCombinedMeld.Cards)}]"
                );

                // Classic: adding cards that would leave you with exactly 1 card
                // (or empty your hand) without a Buraco after taking a pot is
                // illegal — it strands you on a last card you can't legally
                // discard. A play that pushes this meld to a Buraco is allowed, so
                // use the post-play Buraco state of the combined meld. Block
                // locally so the player gets a clear toast and the move isn't sent.
                bool mpWillHaveBuracoAfterAdd =
                    S.Current.HasBuraco || normalizedCombinedMeld.BuracoType != BuracoType.None;

                // Classic: you cannot leave a lone Joker/2 as your last card.
                if (Classic_BlockLeavingSingleWildcardAfterPlay(selected, out var mpClassicWildAddReason))
                {
                    reason = mpClassicWildAddReason;
                    return false;
                }

                if (S.Rules.Version == GameVersion.Classic &&
                    Classic_BlockFlyerCloseAfterPot(selected.Count, mpWillHaveBuracoAfterAdd, out var mpClassicAddReason))
                {
                    reason = mpClassicAddReason;
                    return false;
                }

                // Professional pre-checks (mirror the offline branch) so adding
                // cards can't strand the player in an illegal near-empty state —
                // in particular Professional DIRECT must never leave a 1-card
                // hand that can't be finished on the fly.
                if (Professional_BlockIllegalPostPlayState(selected.Count, mpWillHaveBuracoAfterAdd, out var mpProAddReason))
                {
                    reason = mpProAddReason;
                    return false;
                }

                if (ProDirect_BlockLeaveOneCard(selected, mpWillHaveBuracoAfterAdd, out var mpProDirectAddReason))
                {
                    reason = mpProDirectAddReason;
                    return false;
                }

                if (ProIndirect_BlockLeaveOneCard(selected, mpWillHaveBuracoAfterAdd, out var mpProIndirectAddReason))
                {
                    reason = mpProIndirectAddReason;
                    return false;
                }

                int mpRemainingAfterAdd = S.Current.Hand.Count - selected.Count;
                if (mpRemainingAfterAdd <= 1 &&
                    S.Rules.Version == GameVersion.Professional &&
                    S.Rules.EndMode == EndMode.Direct)
                {
                    var mpResultingMelds = S.Current.Melds.Select(CloneMeld).ToList();
                    mpResultingMelds[meldIndex] = CloneMeld(normalizedCombinedMeld);

                    if (ProfessionalDirect_WouldLeaveDeadHand(selected, mpResultingMelds, out var mpDeadHandAddReason))
                    {
                        reason = mpDeadHandAddReason;
                        return false;
                    }
                }

                if (!Validate75RuleAttempt(selected, out reason))
                    return false;

                string meldId = Game.Managers.MultiplayerBridge.GetMeldId(targetMeld);

                if (string.IsNullOrEmpty(meldId))
                {
                    reason = "This meld has no server ID yet. Wait for sync, then try again.";
                    return false;
                }

                var cardIds = selected
                    .Select(c => Game.Managers.MultiplayerBridge.GetCardId(c))
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToArray();

                if (cardIds.Length != selected.Count)
                {
                    reason = "Some selected cards have no server ID.";
                    return false;
                }

                Debug.Log(
                    $"[GM] MP AddSelectedToMeld request only meldId={meldId} " +
                    $"cards=[{string.Join(",", cardIds)}]"
                );

                Game.Managers.MultiplayerBridge.MarkPendingAddToMeld(meldId, cardIds);
                Game.Managers.GameSyncManager.Instance?.AddToMeld(meldId, cardIds);
                Mark75RuleSatisfiedIfNeeded(selected);

                S.Phase = TurnPhase.CanMeld;
                return true;
            }

            // KEEP YOUR EXISTING OFFLINE CODE BELOW THIS POINT.
            // Do not delete the offline branch.

            if (S.RoundEnded) { reason = "Round already ended."; return false; }
            if (S.Current == null) { reason = "No current player."; return false; }
            if (S.Phase == TurnPhase.MustDrawOrTakeDiscard) { reason = "You must draw/take discard first."; return false; }
            if (selected == null || selected.Count == 0) { reason = "No cards selected."; return false; }
            if (meldIndex < 0 || meldIndex >= S.Current.Melds.Count) { reason = "Invalid meld index."; return false; }

            foreach (var c in selected)
            {
                if (c == null) { reason = "Selected card is null."; return false; }
                if (!S.Current.Hand.Contains(c)) { reason = "Selected cards must all be in your hand."; return false; }
            }

            bool wouldEmptyHand = selected.Count == S.Current.Hand.Count;

            if (S.Rules.Version == GameVersion.Classic &&
                wouldEmptyHand &&
                !S.Current.HasTakenPot &&
                S.PotA.Taken && S.PotB.Taken)
            {
                reason = "No pot available. You cannot empty your hand.";
                return false;
            }

            var meld = S.Current.Melds[meldIndex];

            var testMeld = new Meld
            {
                Type = meld.Type,
                Cards = meld.Cards.ToList(),
                BuracoType = meld.BuracoType,
                EverDirty = meld.EverDirty,
                IsBuracoOf2 = meld.IsBuracoOf2
            };

            foreach (var c in selected)
            {
                if (!MeldValidator.TryAddCard(testMeld, c, S.Rules, out reason))
                    return false;
            }

            if (Classic_BlockLeavingSingleWildcardAfterPlay(selected, out var classicWildcardReason))
            {
                reason = classicWildcardReason;
                return false;
            }

            bool otherBuracoExists = S.Current.Melds
                .Where((m, idx) => idx != meldIndex)
                .Any(m => m.BuracoType != BuracoType.None);

            bool willHaveBuracoAfterPlay =
                otherBuracoExists || testMeld.BuracoType != BuracoType.None;

            // Classic: after a pot is taken, don't allow an add that empties the
            // hand or leaves exactly 1 card unless a Buraco exists after the play
            // (including a Buraco created by pushing this meld to 7+). Checked here,
            // after the post-play Buraco state is known.
            if (S.Rules.Version == GameVersion.Classic &&
                Classic_BlockFlyerCloseAfterPot(selected.Count, willHaveBuracoAfterPlay, out var classicReason))
            {
                reason = classicReason;
                return false;
            }

            if (Professional_BlockIllegalPostPlayState(selected.Count, willHaveBuracoAfterPlay, out var proReason))
            {
                reason = proReason;
                return false;
            }

            if (ProDirect_BlockLeaveOneCard(selected, willHaveBuracoAfterPlay, out var proDirectReason))
            {
                reason = proDirectReason;
                return false;
            }

            if (ProIndirect_BlockLeaveOneCard(selected, willHaveBuracoAfterPlay, out var proIndirectReason))
            {
                reason = proIndirectReason;
                return false;
            }

            int remainingAfterAdd = S.Current.Hand.Count - selected.Count;

            if (remainingAfterAdd <= 1 &&
                S.Rules.Version == GameVersion.Professional &&
                S.Rules.EndMode == EndMode.Direct)
            {
                var resultingMelds = S.Current.Melds
                    .Select(CloneMeld)
                    .ToList();

                resultingMelds[meldIndex] = CloneMeld(testMeld);

                if (ProfessionalDirect_WouldLeaveDeadHand(selected, resultingMelds, out var deadHandReason))
                {
                    reason = deadHandReason;
                    return false;
                }
            }

            if (!Validate75RuleAttempt(selected, out reason))
                return false;

            foreach (var c in selected)
            {
                if (!MeldValidator.TryAddCard(meld, c, S.Rules, out reason))
                    return false;
            }

            foreach (var c in selected)
                S.Current.Hand.Remove(c);

            SortHand(S.Current);

            Emit($"{S.Current.Name} added {selected.Count} card(s) to meld #{meldIndex}. Now: {meld}");
            Mark75RuleSatisfiedIfNeeded(selected);

            if (S.Rules.Version == GameVersion.Professional && meld.IsBuracoOf2)
            {
                Emit("Professional: BURACO OF 2! Game ends immediately.");
                EndRound(
                    closedByPlayerIndex: S.CurrentPlayerIndex,
                    forceWinnerIndex: S.CurrentPlayerIndex,
                    forceReason: "Buraco of 2");
                StateChanged?.Invoke();
                return true;
            }

            if (S.Current.Hand.Count == 0)
                HandleHandEmptyAfterAction(discardHappened: false);
            else
                S.Phase = TurnPhase.MustDiscardOrClose;

            StateChanged?.Invoke();
            return true;
        }

        public void DiscardSelected(Card card)
        {
            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                if (InputLocked)
                {
                    Emit("Not your turn.");
                    return;
                }

                if (S == null || S.Current == null)
                {
                    Emit("No current player.");
                    return;
                }

                if (S.Phase == TurnPhase.MustDrawOrTakeDiscard)
                {
                    Emit("You must draw or take discard first.");
                    return;
                }

                if (card == null)
                {
                    Emit("No card selected.");
                    return;
                }

                if (!S.Current.Hand.Contains(card))
                {
                    Emit("Selected card is not in your hand.");
                    return;
                }

                // Enforce the close/last-card rules locally too, so an illegal
                // discard is blocked BEFORE it's sent to the server (and before
                // any animation). Classic: can't discard the last card to close
                // without a Buraco after taking a pot.
                if (S.Rules.Version == GameVersion.Classic &&
                    Classic_BlockInvalidLastDiscard(card, out var mpClassicDiscardReason))
                {
                    Emit(mpClassicDiscardReason);
                    return;
                }

                if (S.Rules.Version == GameVersion.Professional &&
                    Professional_BlockInvalidLastDiscard(card, out var mpProDiscardReason))
                {
                    Emit(mpProDiscardReason);
                    return;
                }

                string cardId = Game.Managers.MultiplayerBridge.GetCardId(card);

                if (string.IsNullOrEmpty(cardId))
                {
                    Emit("Card has no server ID yet.");
                    return;
                }

                // DO NOT mutate hand / discard / phase locally.
                // Server is authoritative; only lock input AFTER the emit actually
                // goes out — see DrawFromDeck for the rationale.
                bool emitted = Game.Managers.GameSyncManager.Instance?.DiscardCard(cardId) ?? false;

                if (!emitted)
                {
                    Emit("Could not send discard — connection not ready. Try again.");
                    return;
                }

                InputLocked = true;
                StateChanged?.Invoke();
                return;
            }

            if (S.RoundEnded) return;

            if (S.Phase == TurnPhase.MustDrawOrTakeDiscard)
            {
                Emit("You must draw or take discard first.");
                return;
            }

            if (!S.Current.Hand.Contains(card))
            {
                Emit("Card not in hand.");
                return;
            }

            if (S.Rules.Version == GameVersion.Classic)
            {
                if (Classic_BlockInvalidLastDiscard(card, out var classicReason))
                {
                    Emit(classicReason);
                    return;
                }
            }

            if (S.Rules.Version == GameVersion.Professional)
            {
                if (Professional_BlockInvalidLastDiscard(card, out var proReason))
                {
                    Emit(proReason);
                    return;
                }
            }

            int discardingPlayerIndex = S.CurrentPlayerIndex;

            S.Current.Hand.Remove(card);
            SortHand(S.Current);

            S.Discard.Add(card);
            Emit($"{S.Current.Name} discarded {card}");

            CardDiscarded?.Invoke(discardingPlayerIndex, card);

            bool handIsNowEmpty = S.Current.Hand.Count == 0;

            if (handIsNowEmpty)
            {
                HandleHandEmptyAfterAction(discardHappened: true);
            }
            else
            {
                NextTurn();
            }

            StateChanged?.Invoke();
        }


        public void AttemptClose()
        {
            if (S.RoundEnded) return;

            // Professional Direct: close when hand is empty (no discard)
            if (S.Rules.Version == GameVersion.Professional && S.Rules.EndMode == EndMode.Direct)
            {
                if (S.Current.Hand.Count != 0)
                {
                    Emit("Direct close requires finishing all cards on the fly (hand empty).");
                    return;
                }

                if (!CanCloseNow(out var reason))
                {
                    Emit("Cannot close: " + reason);
                    return;
                }

                EndRound(closedByPlayerIndex: S.CurrentPlayerIndex);
            }
            else
            {
                Emit("Close is checked when you discard last card (Indirect) or Classic rules.");
            }
        }

        // =========================================================
        // Pot / close logic
        // =========================================================
        private void HandleHandEmptyAfterAction(bool discardHappened)
        {
            if (S.Current.Hand.Count != 0)
                return;

            // ------------------------------
            // CLASSIC MODE
            // ------------------------------
            if (S.Rules.Version == GameVersion.Classic)
            {
                if (!S.Current.HasTakenPot)
                {
                    if (S.PotA.Taken && S.PotB.Taken)
                    {
                        Emit("No pot available. Round ends.");
                        EndRound(closedByPlayerIndex: -1);
                        return;
                    }

                    bool potByDiscard = discardHappened;

                    // Classic:
                    // Discarding last card to get pot ends the turn.
                    // Emptying hand by meld/flyer to get pot continues the turn.
                    TakePotForCurrent(endTurnAfterTakingPot: potByDiscard);
                    return;
                }

                if (!discardHappened)
                {
                    Emit("Classic: You must discard a final card to close.");
                    S.Phase = TurnPhase.MustDiscardOrClose;
                    return;
                }

                if (!CanCloseNow(out var reason))
                {
                    Emit("Cannot close: " + reason);
                    return;
                }

                EndRound(S.CurrentPlayerIndex);
                return;
            }

            // ------------------------------
            // PROFESSIONAL MODE (per your pasted rules)
            // ------------------------------
            // PlayerState MUST have:
            //   int PotsTaken (0/1/2)
            //   bool HasTakenPot => PotsTaken > 0
            //
            // First pot:
            //  - MUST already have Buraco
            //  - Indirect: can be taken by discard-last OR on-the-fly
            //  - Direct: can ONLY be taken on-the-fly (no discard)
            //
            // Second pot:
            //  - ONLY on-the-fly (no discard)
            //
            // Closing:
            //  - Direct: ends when hand empty on-the-fly (no discard)
            //  - Indirect: ends when last card is discarded
            //  - Discarding 2 to close is allowed

            // Must have Buraco before first pot
            if (S.Current.PotsTaken == 0 && !S.Current.HasBuraco)
            {
                Emit("Professional: You must have at least one Buraco before taking the first pot.");
                return;
            }

            // Take FIRST pot
            if (S.Current.PotsTaken == 0)
            {
                if (S.Rules.EndMode == EndMode.Direct && discardHappened)
                {
                    Emit("Professional Direct: first pot can only be taken on the fly (no discard).");
                    return;
                }

                TakePotForCurrent(); // gives pot A
                return;
            }

            // Take SECOND pot
            if (S.Current.PotsTaken == 1)
            {
                if (discardHappened)
                {
                    Emit("Professional: second pot can only be taken on the fly (no discard).");
                    return;
                }

                TakePotForCurrent(); // gives pot B
                return;
            }

            // PotsTaken >= 2 -> now this is "end the game" situation depending on mode
            if (S.Current.PotsTaken >= 2)
            {
                if (S.Rules.EndMode == EndMode.Direct)
                {
                    if (!CanCloseNow(out var reasonD))
                    {
                        Emit("Cannot close: " + reasonD);
                        return;
                    }
                    EndRound(S.CurrentPlayerIndex);
                    return;
                }
                else
                {
                    if (!discardHappened)
                    {
                        Emit("Professional Indirect: you must discard the last card to end the game.");
                        S.Phase = TurnPhase.MustDiscardOrClose;
                        return;
                    }

                    if (!CanCloseNow(out var reasonI))
                    {
                        Emit("Cannot close: " + reasonI);
                        return;
                    }

                    EndRound(S.CurrentPlayerIndex);
                    return;
                }
            }
        }
        private bool Classic_BlockLeavingSingleWildcardAfterPlay(List<Card> cardsBeingPlayed, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Classic) return false;
            if (S.Current == null) return false;

            // Before the FIRST pot is taken, leaving a lone wildcard (2/Joker) is
            // legal — it is simply discarded next turn to grab the pot. This mirrors
            // Classic_BlockInvalidLastDiscard and Classic_BlockFlyerCloseAfterPot,
            // which are both gated on HasTakenPot. The "can't leave a lone Joker/2
            // as your last card" restriction only applies once a pot is taken.
            if (!S.Current.HasTakenPot) return false;

            var remaining = S.Current.Hand.ToList();

            foreach (var c in cardsBeingPlayed)
                remaining.Remove(c);

            if (remaining.Count != 1)
                return false;

            var lastCard = remaining[0];
            if (lastCard == null) return false;

            if (lastCard.IsJoker || lastCard.IsTwo)
            {
                reason = "Classic: you cannot leave a Joker or 2 as your last card. Keep more cards or finish differently.";
                return true;
            }

            return false;
        }

        // =========================================================
        // Professional DIRECT anti-stuck rule
        // =========================================================
        private bool ProDirect_BlockLeaveOneCard(List<Card> cardsBeingPlayed, bool willHaveBuracoAfterPlay, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Professional) return false;
            if (S.Rules.EndMode != EndMode.Direct) return false;
            if (S.Current == null) return false;

            var remaining = S.Current.Hand.ToList();
            foreach (var c in cardsBeingPlayed)
                remaining.Remove(c);

            if (remaining.Count != 1)
                return false;

            Card lastCard = remaining[0];
            if (lastCard == null)
            {
                reason = "Professional Direct: invalid last card state.";
                return true;
            }

            // Prevent the stuck state:
            // last card cannot be discarded in Direct mode, so player must already
            // have a valid Buraco state before being allowed to go down to 1 card.
            if (!willHaveBuracoAfterPlay)
            {
                reason = "Professional Direct: you cannot leave 1 card in hand unless you already have a Buraco.";
                return true;
            }

            // If player still needs pots, the last card must be immediately playable.
            if (S.Current.PotsTaken < 2)
            {
                bool canPlayLastCardNow = S.Current.Melds.Any(m =>
                {
                    var copy = CloneMeld(m);
                    return MeldValidator.TryAddCard(copy, lastCard, S.Rules, out _);
                });

                if (!canPlayLastCardNow)
                {
                    reason = "Professional Direct: you cannot leave 1 last card in hand unless it can be melded immediately.";
                    return true;
                }
            }

            return false;
        }

        // Professional INDIRECT counterpart of ProDirect_BlockLeaveOneCard.
        // After the FIRST pot, the SECOND pot must be taken "on the fly" (by melding
        // EVERY card to empty) — you cannot discard your last card to take it
        // (Professional_BlockInvalidLastDiscard, PotsTaken == 1). So if a meld/add
        // would leave you with exactly ONE card that you can neither add to an
        // existing meld NOR legally discard, the turn can't be ended legally and you
        // are DEADLOCKED. This is the "should have been blocked BEFORE" guard that
        // was missing for Pro/Indirect after a pot (it existed for Classic and for
        // Pro/Direct). Block the play before it strands the player.
        private bool ProIndirect_BlockLeaveOneCard(List<Card> cardsBeingPlayed, bool willHaveBuracoAfterPlay, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Professional) return false;
            if (S.Rules.EndMode != EndMode.Indirect) return false;
            if (S.Current == null) return false;

            var remaining = S.Current.Hand.ToList();
            foreach (var c in cardsBeingPlayed)
                remaining.Remove(c);

            if (remaining.Count != 1)
                return false;

            Card lastCard = remaining[0];
            if (lastCard == null)
            {
                reason = "Professional: invalid last card state.";
                return true;
            }

            // (1) Can the lone card be added to an existing meld right now? Then
            //     it's not stranded — allow.
            bool canMeldLastCardNow = S.Current.Melds.Any(m =>
            {
                var copy = CloneMeld(m);
                return MeldValidator.TryAddCard(copy, lastCard, S.Rules, out _);
            });
            if (canMeldLastCardNow)
                return false;

            // (2) Can the lone card be legally DISCARDED after this play? Mirror
            //     Professional_BlockInvalidLastDiscard for the resulting hand-of-one:
            //       0 pots : discarding takes the FIRST pot  -> needs a Buraco
            //       1 pot  : the SECOND pot must be on the fly -> NEVER discardable
            //       2 pots : discarding CLOSES                -> needs a Buraco
            bool canDiscardLastCard =
                (S.Current.PotsTaken == 1) ? false : willHaveBuracoAfterPlay;
            if (canDiscardLastCard)
                return false;

            reason = (S.Current.PotsTaken == 1)
                ? "Professional: you can't be left with 1 card after taking a pot — the next pot must be taken by melding ALL your cards (you can't discard your last card to take it)."
                : "Professional: you can't leave yourself with 1 card you can't meld or legally discard.";
            return true;
        }


        private void TakePotForCurrent(bool endTurnAfterTakingPot = false)
        {
            Pot potToTake = null;

            if (S.Rules.Version == GameVersion.Classic)
            {
                if (!S.PotA.Taken) potToTake = S.PotA;
                else if (!S.PotB.Taken) potToTake = S.PotB;
            }
            else
            {
                if (!S.PotA.Taken) potToTake = S.PotA;
                else if (!S.PotB.Taken) potToTake = S.PotB;
            }

            if (potToTake == null)
            {
                Emit("No pot available. Round ends.");
                EndRound(closedByPlayerIndex: -1);
                return;
            }

            potToTake.Taken = true;

            if (S.Rules.Version == GameVersion.Classic)
                S.Current.PotsTaken = 1;
            else
                S.Current.PotsTaken++;

            S.Current.Hand.AddRange(potToTake.Cards);
            potToTake.Cards.Clear();

            SortHand(S.Current);

            Emit($"{S.Current.Name} took a POT and received {S.Rules.PotSize} cards.");

            if (endTurnAfterTakingPot)
            {
                NextTurn();
                StateChanged?.Invoke();
                return;
            }

            // On-the-fly pot continues current turn.
            S.Phase = TurnPhase.CanMeld;

            StateChanged?.Invoke();
        }

        private bool CanCloseNow(out string reason)
        {
            reason = "";

            if (!S.Current.HasBuraco)
            {
                reason = "You must have at least one Buraco (7+).";
                return false;
            }

            if (!S.Current.HasTakenPot)
            {
                reason = "You must have collected a POT.";
                return false;
            }

            // Classic: last discarded card cannot be wild
            if (S.Rules.Version == GameVersion.Classic)
            {
                var last = S.Discard.Top;
                if (last == null) { reason = "No last discard found."; return false; }
                if (last.IsJoker || last.IsTwo)
                {
                    reason = "Classic: cannot close by discarding Joker or Pinella(2).";
                    return false;
                }
            }

            // Professional: discarding 2 to close is allowed => no restriction here

            return true;
        }

        // =========================================================
        // End round / scoring
        // =========================================================
        private void EndRound(int closedByPlayerIndex, int? forceWinnerIndex = null, string forceReason = null)
        {
            S.RoundEnded = true;

            var scoreLines = new List<string>();

            for (int i = 0; i < S.Players.Count; i++)
            {
                var p = S.Players[i];

                int meldPoints = p.Melds.Sum(m => Scoring.MeldPoints(m, S.Rules));
                int handPenalty = p.Hand.Sum(c => Scoring.CardPoints(c, S.Rules));
                int potPenalty = p.HasTakenPot ? 0 : 100;
                int closeBonus = (i == closedByPlayerIndex) ? 100 : 0;

                int total = meldPoints + closeBonus - potPenalty - handPenalty;
                p.Score += total;

                string line =
                    $"{p.Name}: round {total}, total {p.Score}\n" +
                    $"  Meld points: {meldPoints}\n" +
                    $"  Close bonus: {closeBonus}\n" +
                    $"  Pot penalty: -{potPenalty}\n" +
                    $"  Hand penalty: -{handPenalty}\n" +
                    $"  Cards left: {p.Hand.Count}\n" +
                    $"  Buraco: {(p.HasBuraco ? "Yes" : "No")}\n" +
                    $"  Pots taken: {p.PotsTaken}";

                scoreLines.Add(line);

                Emit($"{p.Name} round score: {total} | New Total Score: {p.Score}");
            }

            _lastRoundScoreDetails = string.Join("\n\n", scoreLines);

            int winnerIndex;
            bool tie;

            if (forceWinnerIndex.HasValue)
            {
                winnerIndex = forceWinnerIndex.Value;
                tie = false;
            }
            else
            {
                winnerIndex = GetLeaderIndex(out tie);
            }

            if (SingleRoundMode)
            {
                TriggerGameEnd(winnerIndex, tie, forceReason ?? "Single round completed.");
                return;
            }

            if (UseTargetScoreMode)
            {
                if (!tie && S.Players[winnerIndex].Score >= TargetScore)
                {
                    TriggerGameEnd(winnerIndex, false, forceReason ?? $"Reached target score {TargetScore}");
                    return;
                }

                StartNextRoundKeepScores();
                return;
            }

            TriggerGameEnd(winnerIndex, tie, forceReason ?? "Round finished.");
        }

        public void ConfigureMatchMode(bool singleRound, int targetScore)
        {
            SingleRoundMode = singleRound;

            if (singleRound)
            {
                UseTargetScoreMode = false;
                TargetScore = 0;
            }
            else
            {
                UseTargetScoreMode = true;
                TargetScore = targetScore;
            }
        }
        private void TriggerGameEnd(int winnerIndex, bool tie, string reason)
        {
            string winnerText = tie
                ? "Tie"
                : (winnerIndex >= 0 && winnerIndex < S.Players.Count ? S.Players[winnerIndex].Name : "Unknown");

            string fullReason =
                $"{reason}\n\n" +
                $"Winner: {winnerText}\n" +
                $"Rules: {S.Rules.Version}" +
                (S.Rules.Version == GameVersion.Professional ? $" / {S.Rules.EndMode}" : "") + "\n" +
                $"Deck cards left: {(S.Deck != null ? S.Deck.Count : 0)}\n" +
                $"Discard cards: {(S.Discard != null ? S.Discard.Count : 0)}\n" +
                $"Pot A: {(S.PotA.Taken ? "Taken" : "Available")} ({S.PotA.Cards.Count})\n" +
                $"Pot B: {(S.PotB.Taken ? "Taken" : "Available")} ({S.PotB.Cards.Count})\n\n" +
                _lastRoundScoreDetails;

            S.EndInfo = new GameEndInfo
            {
                Type = GameEndType.MatchEnd,
                WinnerIndex = tie ? -1 : winnerIndex,
                Reason = fullReason
            };

            Emit(tie ? "Game ended in a TIE." : $"Winner: {S.Players[winnerIndex].Name}");

            GameEnded?.Invoke(S.EndInfo);
            StateChanged?.Invoke();
        }

        private void StartNextRoundKeepScores()
        {
            Emit("Starting next round...");

            var scores = S.Players.Select(p => p.Score).ToList();
            var version = S.Rules.Version;

            var prevEndMode = S.Rules.EndMode;
            var prevMakart = S.Rules.MakartOption;

            S = new BuracoGameState();
            S.Rules.Version = version;
            S.Rules.EndMode = prevEndMode;
            S.Rules.MakartOption = prevMakart;

            for (int i = 0; i < scores.Count; i++)
                S.Players.Add(new PlayerState($"Player {i + 1}") { Score = scores[i] });

            Initialize75RuleForNewRound();

            BuildAndShuffleDeck();
            Deal();

            S.Phase = TurnPhase.MustDrawOrTakeDiscard;
            S.RoundEnded = false;

            Emit("New round started (scores carried).");
            StateChanged?.Invoke();
        }

        private int GetLeaderIndex(out bool tie)
        {
            tie = false;
            int bestIndex = 0;
            int bestScore = S.Players[0].Score;

            for (int i = 1; i < S.Players.Count; i++)
            {
                if (S.Players[i].Score > bestScore)
                {
                    bestScore = S.Players[i].Score;
                    bestIndex = i;
                    tie = false;
                }
                else if (S.Players[i].Score == bestScore)
                {
                    tie = true;
                }
            }
            return bestIndex;
        }

        private void NextTurn()
        {
            if (Professional_TryEndRoundIfNoCardsRemain())
                return;

            S.CurrentPlayerIndex = (S.CurrentPlayerIndex + 1) % S.Players.Count;
            S.Phase = TurnPhase.MustDrawOrTakeDiscard;
            Emit($"Turn: {S.Current.Name}");
        }
        private void CheckClassicDeckEnd()
        {
            if (S.ShouldEndBecauseDeckLow())
            {
                Emit("Classic: Deck reached 2 cards left. Round ends now.");
                EndRound(closedByPlayerIndex: -1);
            }
        }

        private void Emit(string msg)
        {
            Debug.Log(msg);
            Log?.Invoke(msg);
        }




        private int FindExistingSameRankSetIndex(PlayerState player, Meld newMeld)
        {
            if (player == null || newMeld == null) return -1;
            if (newMeld.Type != MeldType.Set) return -1;

            if (S.Rules.Version == GameVersion.Professional &&
                newMeld.Cards.All(c => c != null && c.Rank == Rank.Two))
            {
                for (int i = 0; i < player.Melds.Count; i++)
                {
                    var existing = player.Melds[i];
                    if (existing == null) continue;
                    if (existing.Type != MeldType.Set) continue;
                    if (existing.Cards.All(c => c != null && c.Rank == Rank.Two))
                        return i;
                }

                return -1;
            }

            var newNaturals = newMeld.Cards.Where(c => c != null && !S.Rules.IsWild(c)).ToList();
            if (newNaturals.Count == 0) return -1;

            Rank targetRank = newNaturals[0].Rank;

            for (int i = 0; i < player.Melds.Count; i++)
            {
                var existing = player.Melds[i];
                if (existing == null) continue;
                if (existing.Type != MeldType.Set) continue;

                var naturals = existing.Cards.Where(c => c != null && !S.Rules.IsWild(c)).ToList();
                if (naturals.Count == 0) continue;

                if (naturals[0].Rank == targetRank)
                    return i;
            }

            return -1;
        }

        // Finds an existing same-suit run that CAN absorb the new run — i.e. the
        // combined cards still form a valid run. Lets a "Create Meld" of e.g.
        // 6♠7♠8♠ extend an existing 3♠4♠5♠ into 3♠4♠5♠6♠7♠8♠ instead of
        // creating a second run of the same suit.
        //
        // Validation is done by trying TryCreateMeld on the combined card list:
        // if it's still a valid run, the merge is allowed; otherwise we leave it
        // alone and the new meld is created separately (e.g. 9♠10♠J♠ with no
        // bridging card to an existing 3♠4♠5♠ would not merge).
        private int FindExistingExtendableRunIndex(PlayerState player, Meld newMeld)
        {
            if (player == null || newMeld == null) return -1;
            if (newMeld.Type != MeldType.Run) return -1;

            var newNaturals = newMeld.Cards.Where(c => c != null && !S.Rules.IsWild(c)).ToList();
            if (newNaturals.Count == 0) return -1;

            Suit newSuit = newNaturals[0].Suit;

            for (int i = 0; i < player.Melds.Count; i++)
            {
                var existing = player.Melds[i];
                if (existing == null) continue;
                if (existing.Type != MeldType.Run) continue;

                var existingNaturals = existing.Cards.Where(c => c != null && !S.Rules.IsWild(c)).ToList();
                if (existingNaturals.Count == 0) continue;
                if (existingNaturals[0].Suit != newSuit) continue;

                var combined = existing.Cards.Concat(newMeld.Cards).Where(c => c != null).ToList();

                if (MeldValidator.TryCreateMeld(combined, S.Rules, out var test, out _) &&
                    test != null && test.Type == MeldType.Run)
                {
                    return i;
                }
            }

            return -1;
        }

        // Unified lookup: returns the index of an existing meld the new meld
        // should be merged into, considering both same-rank sets and same-suit
        // contiguous runs. Returns -1 when the new meld should stand alone.
        private int FindExistingExtendableMeldIndex(PlayerState player, Meld newMeld)
        {
            if (newMeld == null) return -1;

            int idx = FindExistingSameRankSetIndex(player, newMeld);
            if (idx >= 0) return idx;

            return FindExistingExtendableRunIndex(player, newMeld);
        }

        // Public version the UI calls BEFORE MeldSelected to decide whether to
        // animate cards to a NEW meld slot or to an EXISTING one. Without this,
        // a 3+-card play that will actually merge (e.g. 6♠7♠8♠ added to an
        // existing 3♠4♠5♠) first animates to a new slot for a frame, then
        // snaps to the existing meld when the server confirms add-to-meld —
        // looking like the cards briefly appear in the wrong place.
        public int FindMergeTargetMeldIndex(List<Card> selected)
        {
            if (selected == null || selected.Count == 0) return -1;
            if (S == null || S.Current == null) return -1;

            if (!MeldValidator.TryCreateMeld(selected, S.Rules, out var testMeld, out _))
                return -1;

            return FindExistingExtendableMeldIndex(S.Current, testMeld);
        }



        private bool ProfessionalDirect_WouldLeaveDeadHand(List<Card> cardsBeingPlayed, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Professional) return false;
            if (S.Rules.EndMode != EndMode.Direct) return false;
            if (S.Current == null) return false;

            var remaining = S.Current.Hand.ToList();

            foreach (var c in cardsBeingPlayed)
                remaining.Remove(c);

            // Perfect finish on the fly is always allowed
            if (remaining.Count == 0)
                return false;

            // If any legal continuation exists, hand is not dead
            if (ProfessionalDirect_HasAnyLegalContinuation(remaining))
                return false;

            reason = "Professional Direct: you cannot make this play because your remaining card(s) cannot be finished on the fly.";
            return true;
        }

        private bool ProfessionalDirect_HasAnyLegalContinuation(List<Card> remainingHand)
        {
            if (remainingHand == null || remainingHand.Count == 0)
                return true;

            var meldCopies = S.Current.Melds
                .Select(CloneMeld)
                .ToList();

            return ProfessionalDirect_CanFinishHand(remainingHand, meldCopies);
        }

        private bool ProfessionalDirect_CanFinishHand(List<Card> hand, List<Meld> melds)
        {
            if (hand == null || hand.Count == 0)
                return melds != null && melds.Any(m => m.BuracoType != BuracoType.None);

            // Try adding one card to an existing meld
            for (int c = 0; c < hand.Count; c++)
            {
                var card = hand[c];

                for (int m = 0; m < melds.Count; m++)
                {
                    var meldCopy = CloneMeld(melds[m]);
                    if (!MeldValidator.TryAddCard(meldCopy, card, S.Rules, out _))
                        continue;

                    var nextHand = hand.ToList();
                    nextHand.RemoveAt(c);

                    var nextMelds = melds.Select(CloneMeld).ToList();
                    nextMelds[m] = meldCopy;

                    if (ProfessionalDirect_CanFinishHand(nextHand, nextMelds))
                        return true;
                }
            }

            // Try creating a new meld from the current hand
            if (hand.Count >= 3)
            {
                for (int size = 3; size <= hand.Count; size++)
                {
                    foreach (var combo in GetCardCombinations(hand, size))
                    {
                        if (!MeldValidator.TryCreateMeld(combo, S.Rules, out var newMeld, out _))
                            continue;

                        var nextHand = hand.ToList();
                        foreach (var card in combo)
                            nextHand.Remove(card);

                        var nextMelds = melds.Select(CloneMeld).ToList();
                        nextMelds.Add(newMeld);

                        if (ProfessionalDirect_CanFinishHand(nextHand, nextMelds))
                            return true;
                    }
                }
            }

            return false;
        }
        private bool ProfessionalDirect_WouldLeaveDeadHand(List<Card> cardsBeingPlayed, List<Meld> resultingMelds, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Professional) return false;
            if (S.Rules.EndMode != EndMode.Direct) return false;
            if (S.Current == null) return false;

            var remaining = S.Current.Hand.ToList();

            foreach (var c in cardsBeingPlayed)
                remaining.Remove(c);

            if (remaining.Count == 0)
                return false;

            if (ProfessionalDirect_CanFinishHand(remaining, resultingMelds.Select(CloneMeld).ToList()))
                return false;

            reason = "Professional Direct: you cannot make this play because your remaining card(s) cannot be finished on the fly.";
            return true;
        }
        private Meld CloneMeld(Meld source)
        {
            return new Meld
            {
                Type = source.Type,
                Cards = source.Cards.ToList(),
                BuracoType = source.BuracoType,
                EverDirty = source.EverDirty,
                IsBuracoOf2 = source.IsBuracoOf2
            };
        }

        private IEnumerable<List<Card>> GetCardCombinations(List<Card> cards, int choose)
        {
            if (cards == null || choose <= 0 || choose > cards.Count)
                yield break;

            int[] idx = Enumerable.Range(0, choose).ToArray();

            while (true)
            {
                var combo = new List<Card>(choose);
                for (int i = 0; i < choose; i++)
                    combo.Add(cards[idx[i]]);
                yield return combo;

                int t = choose - 1;
                while (t >= 0 && idx[t] == cards.Count - choose + t)
                    t--;

                if (t < 0)
                    yield break;

                idx[t]++;
                for (int i = t + 1; i < choose; i++)
                    idx[i] = idx[i - 1] + 1;
            }
        }


        private bool Professional_NoMoreStockCardsAnywhere()
        {
            if (S == null || S.Rules == null) return false;
            if (S.Rules.Version != GameVersion.Professional) return false;

            bool deckEmpty = (S.Deck == null || S.Deck.Count == 0);
            bool potAEmpty = (S.PotA == null || S.PotA.Taken || S.PotA.Cards.Count == 0);
            bool potBEmpty = (S.PotB == null || S.PotB.Taken || S.PotB.Cards.Count == 0);

            return deckEmpty && potAEmpty && potBEmpty;
        }
        private bool Professional_TryEndRoundIfNoCardsRemain()
        {
            if (!Professional_NoMoreStockCardsAnywhere())
                return false;

            Emit("Professional: deck and both pots are empty. Round ends now.");
            EndRound(closedByPlayerIndex: -1, forceReason: "No cards left in deck or pots");
            StateChanged?.Invoke();
            return true;
        }




        private bool Professional_BlockInvalidLastDiscard(Card card, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Professional)
                return false;

            bool wouldEmpty = (S.Current.Hand.Count == 1);
            if (!wouldEmpty)
                return false;

            // Direct mode: never discard the last card
            if (S.Rules.EndMode == EndMode.Direct)
            {
                reason = "Professional Direct: you cannot discard your last card. You must finish on the fly.";
                return true;
            }

            // First pot requires at least one buraco already
            if (S.Current.PotsTaken == 0 && !S.Current.HasBuraco)
            {
                reason = "Professional: you must have at least one Buraco before taking the first pot.";
                return true;
            }

            // Second pot can only be taken on the fly
            if (S.Current.PotsTaken == 1)
            {
                reason = "Professional: second pot can only be taken on the fly (no discard).";
                return true;
            }

            // After both pots, indirect close requires valid closing state
            if (S.Current.PotsTaken >= 2)
            {
                if (!S.Current.HasBuraco)
                {
                    reason = "Professional Indirect: you must have at least one Buraco (7+) before discarding your last card to end the game.";
                    return true;
                }
            }

            return false;
        }





        // =========================================================
        // Professional pre-commit end-state validation
        // Blocks illegal near-empty states BEFORE cards leave hand
        // =========================================================
        private bool Professional_BlockIllegalPostPlayState(int selectedCount, bool willHaveBuracoAfterPlay, out string reason)
        {
            reason = "";

            if (S.Rules.Version != GameVersion.Professional)
                return false;

            int remaining = S.Current.Hand.Count - selectedCount;
            if (remaining < 0)
            {
                reason = "Invalid remaining hand count.";
                return true;
            }

            // ------------------------------
            // PROFESSIONAL INDIRECT
            // ------------------------------
            if (S.Rules.EndMode == EndMode.Indirect)
            {
                // First pot requires Buraco already created.
                // If player has no Buraco after this play, do not allow:
                // - empty hand on the fly
                // - leaving exactly 1 card (would create stuck / invalid finish path)
                if (S.Current.PotsTaken == 0 && !willHaveBuracoAfterPlay)
                {
                    if (remaining == 0)
                    {
                        reason = "Professional Indirect: you must have at least one Buraco before taking the first pot.";
                        return true;
                    }

                    if (remaining == 1)
                    {
                        reason = "Professional Indirect: without a Buraco, you cannot meld and leave yourself with 1 card.";
                        return true;
                    }
                }

                return false;
            }

            // ------------------------------
            // PROFESSIONAL DIRECT
            // ------------------------------
            if (S.Rules.EndMode == EndMode.Direct)
            {
                // First pot in Direct can only be taken on the fly,
                // and only if player has at least one Buraco.
                if (S.Current.PotsTaken == 0 && remaining == 0 && !willHaveBuracoAfterPlay)
                {
                    reason = "Professional Direct: you must have at least one Buraco before taking the first pot on the fly.";
                    return true;
                }

                return false;
            }

            return false;
        }

        private bool TryRefillProfessionalDeckFromNextPot()
        {
            if (S == null || S.Rules == null) return false;
            if (S.Rules.Version != GameVersion.Professional) return false;

            Pot potToUse = null;
            bool fromPotA = false;

            if (!S.PotA.Taken && S.PotA.Cards.Count > 0)
            {
                potToUse = S.PotA;
                fromPotA = true;
            }
            else if (!S.PotB.Taken && S.PotB.Cards.Count > 0)
            {
                potToUse = S.PotB;
                fromPotA = false;
            }

            if (potToUse == null)
                return false;

            var cards = potToUse.TakeAll();
            if (cards == null || cards.Count == 0)
                return false;

            // Optional shuffle before becoming the new deck
            cards = cards.OrderBy(_ => rng.Next()).ToList();

            if (S.Deck == null)
                S.Deck = new Deck(cards);
            else
                S.Deck.RefillFrom(cards);

            Emit($"Professional: {(fromPotA ? "Pot A" : "Pot B")} moved to deck ({cards.Count} cards).");

            ProfessionalPotMovedToDeck?.Invoke(fromPotA, cards.Count);
            StateChanged?.Invoke();
            return true;
        }

        private bool EnsureProfessionalDeckAvailableForDraw()
        {
            if (S == null || S.Deck == null) return false;

            if (S.Rules.Version != GameVersion.Professional)
                return S.Deck.Count > 0;

            if (S.Deck.Count > 0)
                return true;

            // Deck empty -> try next available pot
            if (TryRefillProfessionalDeckFromNextPot())
                return S.Deck.Count > 0;

            return false;
        }


















        ///////////////////////////////////////////---------------------------------AI---------------------------------///////////////////////////////////////////
        /// 
        /// 
        public bool AddCardToMeld(Card card, int meldIndex, out string reason)
        {
            reason = "";
            LastAffectedMeldIndex = -1;

            if (S.RoundEnded) { reason = "Round already ended."; return false; }
            if (S.Current == null) { reason = "No current player."; return false; }
            if (S.Phase == TurnPhase.MustDrawOrTakeDiscard)
            {
                reason = "You must draw/take discard first.";
                return false;
            }

            if (card == null)
            {
                reason = "Card is null.";
                return false;
            }

            if (!S.Current.Hand.Contains(card))
            {
                reason = "Card must be in current player's hand.";
                return false;
            }

            if (meldIndex < 0 || meldIndex >= S.Current.Melds.Count)
            {
                reason = "Invalid meld index.";
                return false;
            }

            var target = S.Current.Melds[meldIndex];

            var copy = new Meld
            {
                Type = target.Type,
                Cards = target.Cards.ToList(),
                BuracoType = target.BuracoType,
                EverDirty = target.EverDirty,
                IsBuracoOf2 = target.IsBuracoOf2
            };

            if (!MeldValidator.TryAddCard(copy, card, S.Rules, out reason))
                return false;

            S.Current.Hand.Remove(card);
            S.Current.Melds[meldIndex] = copy;

            LastAffectedMeldIndex = meldIndex;

            HandleHandEmptyAfterAction(discardHappened: false);

            if (!S.RoundEnded && S.Phase == TurnPhase.CanMeld)
                S.Phase = TurnPhase.MustDiscardOrClose;

            StateChanged?.Invoke();
            return true;
        }



    }
}
