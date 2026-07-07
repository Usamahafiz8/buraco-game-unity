using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Buraco
{
    public enum BuracoAIDifficulty
    {
        Easy,
        Normal,
        Hard
    }

    public class BuracoAIController : MonoBehaviour
    {
        [Header("Refs")]
        public GameManager GM;
        public SimpleUIController UI;

        [Header("AI Enable")]
        public bool UseComputerAI = true;
        public int AIPlayerIndex = 1;

        [Header("Difficulty")]
        public BuracoAIDifficulty Difficulty = BuracoAIDifficulty.Normal;

        [Header("Timing")]
        public float ThinkDelayBeforeTurn = 0.8f;
        public float DelayAfterDraw = 0.5f;
        public float DelayBetweenMelds = 0.45f;
        public float DelayBeforeDiscard = 0.6f;

        [Header("Decision Settings")]
        [Range(0f, 1f)] public float EasyMistakeChance = 0.35f;
        [Range(0f, 1f)] public float NormalMistakeChance = 0.12f;
        [Range(0f, 1f)] public float HardMistakeChance = 0.02f;

        [Range(0f, 1f)] public float EasyTakeDiscardChance = 0.25f;
        [Range(0f, 1f)] public float NormalTakeDiscardChance = 0.55f;
        [Range(0f, 1f)] public float HardTakeDiscardChance = 0.85f;

        [Header("Discard Brain")]
        public bool PreferDiscardHighPenaltyCards = true;
        public bool AvoidDiscardWildCards = true;
        public bool AvoidDiscardCardsThatCanExtendOwnMelds = true;

        private bool isRunningTurn;
        private Coroutine aiCo;
        private AIPlay _pendingPlay;

        private void OnEnable()
        {
            if (GM != null)
                GM.StateChanged += HandleStateChanged;
        }

        private void OnDisable()
        {
            if (GM != null)
                GM.StateChanged -= HandleStateChanged;

            if (aiCo != null)
                StopCoroutine(aiCo);

            aiCo = null;
            isRunningTurn = false;
        }

        public void SetAIEnabled(bool enabled)
        {
            UseComputerAI = enabled;
            isRunningTurn = false;

            if (aiCo != null)
            {
                StopCoroutine(aiCo);
                aiCo = null;
            }

            TryStartTurn();
        }

        private void HandleStateChanged()
        {
            TryStartTurn();
        }

        private void TryStartTurn()
        {
            if (!UseComputerAI) return;
            if (isRunningTurn) return;
            if (GM == null || GM.S == null) return;
            if (GM.S.RoundEnded) return;
            if (GM.S.CurrentPlayerIndex != AIPlayerIndex) return;

            aiCo = StartCoroutine(AITurnCoroutine());
        }

        private IEnumerator AITurnCoroutine()
        {
            isRunningTurn = true;

            yield return new WaitForSecondsRealtime(ThinkDelayBeforeTurn);

            if (!IsStillAITurn())
            {
                isRunningTurn = false;
                yield break;
            }

            // 1) Draw or take discard.
            if (GM.S.Phase == TurnPhase.MustDrawOrTakeDiscard)
            {
                bool takeDiscard = ShouldTakeDiscardPile();

                if (takeDiscard)
                    yield return UI.AI_TakeDiscardPileAnimated(AIPlayerIndex);
                else
                    yield return UI.AI_DrawFromDeckAnimated(AIPlayerIndex);

                yield return new WaitForSecondsRealtime(DelayAfterDraw);
            }

            if (!IsStillAITurn())
            {
                isRunningTurn = false;
                yield break;
            }

            // 2) Play as many good melds / add-ons as possible.
            int safety = 0;
            while (IsStillAITurn() && safety < 8)
            {
                safety++;

                yield return FindBestMeldOrExtensionCoroutine();
                var play = _pendingPlay;
                if (play == null)
                    break;

                if (play.TargetMeldIndex >= 0)
                {
                    yield return UI.AI_AddCardsToMeldAnimated(
                        AIPlayerIndex,
                        play.Cards,
                        play.TargetMeldIndex
                    );
                }
                else
                {
                    yield return UI.AI_CreateMeldAnimated(
                        AIPlayerIndex,
                        play.Cards
                    );
                }

                yield return new WaitForSecondsRealtime(DelayBetweenMelds);
            }

            if (!IsStillAITurn())
            {
                isRunningTurn = false;
                yield break;
            }

            // 3) Discard one card if needed.
            if (GM.S.Phase == TurnPhase.CanMeld || GM.S.Phase == TurnPhase.MustDiscardOrClose)
            {
                Card discard = ChooseDiscardCard();
                if (discard != null)
                {
                    yield return new WaitForSecondsRealtime(DelayBeforeDiscard);
                    yield return UI.AI_DiscardAnimated(AIPlayerIndex, discard);
                }
            }

            isRunningTurn = false;

            // In case pot pickup kept AI turn alive.
            yield return null;
            TryStartTurn();
        }

        private bool IsStillAITurn()
        {
            return UseComputerAI &&
                   GM != null &&
                   GM.S != null &&
                   !GM.S.RoundEnded &&
                   GM.S.CurrentPlayerIndex == AIPlayerIndex;
        }

        private bool ShouldTakeDiscardPile()
        {
            if (GM.S.Discard == null || GM.S.Discard.Count == 0)
                return false;

            float takeChance = Difficulty switch
            {
                BuracoAIDifficulty.Easy => EasyTakeDiscardChance,
                BuracoAIDifficulty.Normal => NormalTakeDiscardChance,
                BuracoAIDifficulty.Hard => HardTakeDiscardChance,
                _ => 0.5f
            };

            bool hasUsefulTopCard = false;
            Card top = GM.S.Discard.Top;

            if (top != null)
            {
                hasUsefulTopCard = CanUseCardInExistingMeld(top) || CanTopDiscardMakeMeld(top);
            }

            bool mistake = Random.value < GetMistakeChance();

            if (mistake)
                return Random.value < takeChance;

            if (hasUsefulTopCard)
                return Random.value < takeChance;

            // Hard AI may still take a small pile if it creates many options.
            if (Difficulty == BuracoAIDifficulty.Hard && GM.S.Discard.Count <= 3)
                return Random.value < 0.25f;

            return false;
        }

        private float GetMistakeChance()
        {
            return Difficulty switch
            {
                BuracoAIDifficulty.Easy => EasyMistakeChance,
                BuracoAIDifficulty.Normal => NormalMistakeChance,
                BuracoAIDifficulty.Hard => HardMistakeChance,
                _ => 0.1f
            };
        }

        private bool CanTopDiscardMakeMeld(Card top)
        {
            var hand = GM.S.Players[AIPlayerIndex].Hand;
            var test = hand.ToList();
            test.Add(top);

            foreach (var combo in GetCombinations(test, 3))
            {
                if (!combo.Contains(top)) continue;

                if (MeldValidator.TryCreateMeld(combo, GM.S.Rules, out _, out _))
                    return true;
            }

            return false;
        }

        private bool CanUseCardInExistingMeld(Card card)
        {
            var p = GM.S.Players[AIPlayerIndex];

            foreach (var meld in p.Melds)
            {
                var copy = CloneMeld(meld);
                if (MeldValidator.TryAddCard(copy, card, GM.S.Rules, out _))
                    return true;
            }

            return false;
        }

        // Combination count on Hard difficulty can exceed 10,000 for a full hand,
        // each running MeldValidator's LINQ-heavy validation — enough to hitch a
        // frame if run to completion synchronously. Yielding periodically spreads
        // the search across frames while preserving the exact search space,
        // scoring, and mistake-chance semantics of the original synchronous method.
        private const int MaxMeldSearchEvaluationsPerFrame = 200;

        private IEnumerator FindBestMeldOrExtensionCoroutine()
        {
            _pendingPlay = null;

            var p = GM.S.Players[AIPlayerIndex];
            if (p == null || p.Hand == null || p.Hand.Count == 0)
                yield break;

            // Hard/Normal: first extend existing melds with single cards.
            if (Difficulty != BuracoAIDifficulty.Easy)
            {
                AIPlay bestExtension = null;

                for (int i = 0; i < p.Melds.Count; i++)
                {
                    foreach (var card in p.Hand.ToList())
                    {
                        var copy = CloneMeld(p.Melds[i]);
                        if (!MeldValidator.TryAddCard(copy, card, GM.S.Rules, out _))
                            continue;

                        int score = ScoreExtension(card, copy);

                        if (bestExtension == null || score > bestExtension.Score)
                        {
                            bestExtension = new AIPlay
                            {
                                Cards = new List<Card> { card },
                                TargetMeldIndex = i,
                                Score = score
                            };
                        }
                    }
                }

                if (bestExtension != null && Random.value >= GetMistakeChance())
                {
                    _pendingPlay = bestExtension;
                    yield break;
                }
            }

            // Create new meld.
            AIPlay best = null;
            var hand = p.Hand.ToList();

            int maxComboSize = Difficulty == BuracoAIDifficulty.Hard ? Mathf.Min(7, hand.Count) : Mathf.Min(4, hand.Count);
            int evaluatedThisFrame = 0;

            for (int size = 3; size <= maxComboSize; size++)
            {
                foreach (var combo in GetCombinations(hand, size))
                {
                    if (MeldValidator.TryCreateMeld(combo, GM.S.Rules, out var meld, out _))
                    {
                        // Avoid throwing entire hand too recklessly. GameManager will still block illegal cases.
                        int score = ScoreNewMeld(meld);

                        if (best == null || score > best.Score)
                        {
                            best = new AIPlay
                            {
                                Cards = combo,
                                TargetMeldIndex = -1,
                                Score = score
                            };
                        }
                    }

                    evaluatedThisFrame++;
                    if (evaluatedThisFrame >= MaxMeldSearchEvaluationsPerFrame)
                    {
                        evaluatedThisFrame = 0;
                        yield return null;

                        if (!IsStillAITurn())
                            yield break; // turn ended mid-search; leave _pendingPlay null
                    }
                }
            }

            if (best == null)
                yield break;

            if (Random.value < GetMistakeChance())
                yield break;

            _pendingPlay = best;
        }

        private int ScoreExtension(Card card, Meld resultingMeld)
        {
            int score = Scoring.CardPoints(card, GM.S.Rules);

            if (resultingMeld.BuracoType != BuracoType.None)
                score += 1000;

            if (card.IsJoker || card.IsTwo)
                score -= AvoidDiscardWildCards ? 20 : 0;

            return score;
        }

        private int ScoreNewMeld(Meld meld)
        {
            int score = Scoring.MeldPoints(meld, GM.S.Rules);

            if (meld.BuracoType == BuracoType.Clean) score += 500;
            if (meld.BuracoType == BuracoType.SemiClean) score += 350;
            if (meld.BuracoType == BuracoType.Dirty) score += 250;

            // Prefer longer melds.
            score += meld.Cards.Count * 15;

            // Easy AI undervalues clean strategy.
            if (Difficulty == BuracoAIDifficulty.Easy && meld.Cards.Any(c => GM.S.Rules.IsWild(c)))
                score += 30;

            return score;
        }

        private Card ChooseDiscardCard()
        {
            var p = GM.S.Players[AIPlayerIndex];
            if (p == null || p.Hand == null || p.Hand.Count == 0)
                return null;

            Card best = null;
            int bestScore = int.MinValue;

            foreach (var card in p.Hand)
            {
                int score = 0;

                if (PreferDiscardHighPenaltyCards)
                    score += Scoring.CardPoints(card, GM.S.Rules);

                if (AvoidDiscardWildCards && GM.S.Rules.IsWild(card))
                    score -= 1000;

                if (AvoidDiscardCardsThatCanExtendOwnMelds && CanUseCardInExistingMeld(card))
                    score -= 500;

                // Avoid discarding cards that help form a near meld.
                score -= CountSameRankFriends(card, p.Hand) * 20;
                score -= CountSameSuitNeighbors(card, p.Hand) * 15;

                if (Difficulty == BuracoAIDifficulty.Easy)
                    score += Random.Range(-50, 51);
                else if (Difficulty == BuracoAIDifficulty.Normal)
                    score += Random.Range(-15, 16);

                if (best == null || score > bestScore)
                {
                    best = card;
                    bestScore = score;
                }
            }

            return best;
        }

        private int CountSameRankFriends(Card card, List<Card> hand)
        {
            return hand.Count(c => c != card && c.Rank == card.Rank);
        }

        private int CountSameSuitNeighbors(Card card, List<Card> hand)
        {
            if (card.IsJoker) return 0;

            int value = card.Rank == Rank.Ace ? 14 : (int)card.Rank;

            return hand.Count(c =>
            {
                if (c == card || c.IsJoker || c.Suit != card.Suit) return false;
                int other = c.Rank == Rank.Ace ? 14 : (int)c.Rank;
                return Mathf.Abs(other - value) <= 2;
            });
        }

        private static Meld CloneMeld(Meld source)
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

        private static IEnumerable<List<Card>> GetCombinations(List<Card> cards, int size)
        {
            int count = cards.Count;
            if (size <= 0 || size > count)
                yield break;

            int[] indices = Enumerable.Range(0, size).ToArray();

            while (true)
            {
                var result = new List<Card>(size);
                for (int i = 0; i < size; i++)
                    result.Add(cards[indices[i]]);

                yield return result;

                int k = size - 1;
                while (k >= 0 && indices[k] == count - size + k)
                    k--;

                if (k < 0)
                    break;

                indices[k]++;
                for (int i = k + 1; i < size; i++)
                    indices[i] = indices[i - 1] + 1;
            }
        }

        private class AIPlay
        {
            public List<Card> Cards;
            public int TargetMeldIndex = -1;
            public int Score;
        }
    }
}