// Scripts/Buraco/MeldLogic.cs
using System;
using System.Collections.Generic;
using System.Linq;

namespace Buraco
{
    public enum MeldType { Run, Set }
    public enum BuracoType { None, Dirty, SemiClean, Clean }

    public class Meld
    {
        public MeldType Type;
        public List<Card> Cards = new List<Card>();

        public BuracoType BuracoType = BuracoType.None;

        // Professional rule: once dirty, always dirty
        public bool EverDirty = false;

        // Professional special win: Buraco of 2
        public bool IsBuracoOf2 = false;

        public override string ToString()
            => $"{Type} ({Cards.Count}) [{string.Join(", ", Cards.Select(c => c.ToString()))}] - {BuracoType}";
    }

    public static class MeldValidator
    {
        private enum RunDirection
        {
            DescHighAce, // A,K,Q,J,10,...,2
            DescLowAce   // K,Q,...,4,3,2,A
        }

        // =========================================================
        // RUN WILD HELPERS
        // =========================================================

        // Picks the single NATURAL 2 in a Classic run, or null if none.
        // A 2 is natural when the run's natural (non-joker, non-2) cards are a
        // single suit AND contain a 3 of that suit — i.e. the 2 sits after the 3
        // at the low end of the run (…4,3,2). Only the first same-suit 2 is
        // natural; any additional 2 (and any joker) is treated as the wild by
        // IsRunWild. Contiguity / wild-gap placement is validated separately by
        // IsValidRunDirection, so this picker only needs the 3-anchor.
        private static Card GetClassicNaturalTwoInRun(List<Card> cards)
        {
            if (cards == null)
                return null;

            // Natural framework = real ranked cards (exclude jokers and 2s).
            var framework = cards
                .Where(c => c != null && !c.IsJoker && c.Rank != Rank.Two && c.Suit != Suit.None)
                .ToList();

            if (framework.Count == 0)
                return null;

            Suit suit = framework[0].Suit;
            if (framework.Any(c => c.Suit != suit))
                return null;

            // A 2 can only be natural if there's a same-suit 3 for it to follow.
            if (!framework.Any(c => c.Rank == Rank.Three))
                return null;

            // The natural 2 is a same-suit 2; pick the first one. Extras are wild.
            return cards.FirstOrDefault(c => c != null && c.Rank == Rank.Two && c.Suit == suit);
        }

        private static bool IsRunWild(Card card, List<Card> cards, RulesConfig rules)
        {
            if (card == null) return false;

            // IMPORTANT:
            // In an A-K-Q-J-10-...-3-2 same-suit run, the 2 is NATURAL,
            // not a wildcard. This must be checked before Classic/Professional
            // wildcard logic.
            if (card.Rank == Rank.Two && IsTwoNaturalInHighAceRun(card, cards))
                return false;

            if (rules.Version == GameVersion.Classic)
            {
                if (card.IsJoker) return true;

                if (card.Rank == Rank.Two)
                {
                    // The 2 is NATURAL (not wild) when it sits after a same-suit 3
                    // — the low end of the run (…4,3,2). It does NOT require an Ace
                    // below it. Only ONE same-suit 2 is natural; any additional 2
                    // is wild. This lets a Classic run keep a natural 2 AND still
                    // take a separate wildcard (a Joker or another 2). Classic-only
                    // — Professional uses its own natural-2 rule below.
                    var classicNaturalTwo = GetClassicNaturalTwoInRun(cards);
                    return card != classicNaturalTwo;
                }

                return false;
            }

            // Professional:
            // A 2 is natural only if it is the same-suit 2 used after a 3,
            // or if it is part of the high-Ace A..2 run checked above.
            if (card.Rank == Rank.Two)
            {
                var naturalTwo = GetProfessionalNaturalTwoInRun(cards);
                return card != naturalTwo;
            }

            return false;
        }
        private static bool IsTwoNaturalInHighAceRun(Card two, List<Card> cards)
        {
            if (two == null || two.Rank != Rank.Two || cards == null || cards.Count < 3)
                return false;

            if (two.IsJoker || two.Suit == Suit.None)
                return false;

            // Ignore jokers here. We are only deciding whether this 2 can be natural.
            var sameSuitNaturals = cards
                .Where(c =>
                    c != null &&
                    !c.IsJoker &&
                    c.Suit == two.Suit &&
                    c.Suit != Suit.None)
                .ToList();

            // All non-joker natural cards must be same suit.
            var nonJokers = cards.Where(c => c != null && !c.IsJoker).ToList();
            if (nonJokers.Any(c => c.Suit != two.Suit || c.Suit == Suit.None))
                return false;

            bool hasAce = sameSuitNaturals.Any(c => c.Rank == Rank.Ace);
            bool hasThree = sameSuitNaturals.Any(c => c.Rank == Rank.Three);
            bool hasTwo = sameSuitNaturals.Any(c => c.Rank == Rank.Two);

            if (!hasAce || !hasThree || !hasTwo)
                return false;

            int Value(Card c)
            {
                return c.Rank == Rank.Ace ? 14 : (int)c.Rank;
            }

            var values = sameSuitNaturals
                .Select(Value)
                .Distinct()
                .OrderByDescending(v => v)
                .ToList();

            // For a natural high-Ace run ending at 2, it must be:
            // A,K,Q,J,10,9,8,7,6,5,4,3,2
            if (values[0] != 14 || values[values.Count - 1] != 2)
                return false;

            for (int i = 1; i < values.Count; i++)
            {
                if (values[i - 1] - values[i] != 1)
                    return false;
            }

            return true;
        }
        private static bool IsPureNaturalHighAceRun(List<Card> cards)
        {
            if (cards == null || cards.Count < 3)
                return false;

            if (cards.Any(c => c == null || c.IsJoker || c.Suit == Suit.None))
                return false;

            Suit suit = cards[0].Suit;

            if (cards.Any(c => c.Suit != suit))
                return false;

            int Value(Card c)
            {
                return c.Rank == Rank.Ace ? 14 : (int)c.Rank;
            }

            var values = cards
                .Select(Value)
                .OrderByDescending(v => v)
                .ToList();

            if (values.Distinct().Count() != values.Count)
                return false;

            if (values[0] != 14)
                return false;

            for (int i = 1; i < values.Count; i++)
            {
                if (values[i - 1] - values[i] != 1)
                    return false;
            }

            return true;
        }

        private static List<Card> SortPureNaturalHighAceRun(List<Card> cards)
        {
            return cards
                .OrderByDescending(c => c.Rank == Rank.Ace ? 14 : (int)c.Rank)
                .ToList();
        }
        private static int GetRankValueForDirection(Card c, RunDirection direction)
        {
            if (direction == RunDirection.DescHighAce)
            {
                // A above K
                return c.Rank == Rank.Ace ? 14 : (int)c.Rank;
            }

            // DescLowAce: A below 2
            return c.Rank == Rank.Ace ? 1 : (int)c.Rank;
        }

        private static List<Card> SortNaturalsForDirection(List<Card> naturals, RunDirection direction)
        {
            return naturals
                .OrderByDescending(c => GetRankValueForDirection(c, direction))
                .ToList();
        }

        private static bool IsValidRunDirection(List<Card> cards, RulesConfig rules, RunDirection direction, out string reason)
        {
            reason = "";

            var naturals = cards.Where(c => !IsRunWild(c, cards, rules)).ToList();
            if (naturals.Count == 0)
            {
                reason = "Cannot make a run of only wild cards.";
                return false;
            }

            var values = naturals
                .Select(c => GetRankValueForDirection(c, direction))
                .ToList();

            if (values.Distinct().Count() != values.Count)
            {
                reason = "Duplicate natural ranks in run.";
                return false;
            }

            var sortedValues = values.OrderByDescending(x => x).ToList();

            int gaps = 0;
            for (int i = 1; i < sortedValues.Count; i++)
            {
                int diff = sortedValues[i - 1] - sortedValues[i];

                if (diff <= 0)
                {
                    reason = "Run ranks not in valid sequence.";
                    return false;
                }

                gaps += (diff - 1);
            }

            int wildCountTotal = cards.Count(c => IsRunWild(c, cards, rules));

            if (gaps == 0 && wildCountTotal == 0) return true;
            if (gaps == 1 && wildCountTotal == 1) return true;
            if (gaps == 0 && wildCountTotal == 1) return true; // extend one end

            reason = "Run ranks not contiguous (wild can cover only one missing or extend ends).";
            return false;
        }

        private static List<Card> BuildOrderedRun(List<Card> cards, RulesConfig rules, RunDirection direction)
        {
            var naturals = cards.Where(c => !IsRunWild(c, cards, rules)).ToList();
            var wilds = cards.Where(c => IsRunWild(c, cards, rules)).ToList();

            var sortedNaturals = SortNaturalsForDirection(naturals, direction);

            if (wilds.Count == 0)
                return sortedNaturals;

            // Professional: keep existing special 2-twos behavior


            var wild = wilds[0];

            // Put wild into a single missing gap if present
            for (int i = 1; i < sortedNaturals.Count; i++)
            {
                int prev = GetRankValueForDirection(sortedNaturals[i - 1], direction);
                int cur = GetRankValueForDirection(sortedNaturals[i], direction);
                int diff = prev - cur;

                if (diff == 2)
                {
                    var result = new List<Card>();
                    result.AddRange(sortedNaturals.Take(i));
                    result.Add(wild);
                    result.AddRange(sortedNaturals.Skip(i));
                    return result;
                }
            }

            // No internal gap: extend one end.
            // Keep current project behavior of placing the wild at the front/top.
            // No internal gap: extend one end.
            // For your display/order rules, extend at the end:
            // A K Joker, 5 4 3 Joker, etc.
            var extended = new List<Card>(sortedNaturals);
            extended.Add(wild);
            return extended;
        }

        // =========================================================
        // PUBLIC API
        // =========================================================

        public static bool TryCreateMeld(List<Card> input, RulesConfig rules, out Meld meld, out string reason)
        {
            meld = null;
            reason = "";

            if (input == null || input.Count < 3)
            {
                reason = "Need at least 3 cards.";
                return false;
            }

            if (IsValidSet(input, rules, out var setReason))
            {
                meld = new Meld
                {
                    Type = MeldType.Set,
                    Cards = input.ToList()
                };
                ApplyBuracoFlags(meld, rules);
                return true;
            }

            if (IsValidRun(input, rules, out var runReason))
            {
                meld = new Meld
                {
                    Type = MeldType.Run,
                    Cards = SortRun(input, rules)
                };
                ApplyBuracoFlags(meld, rules);
                return true;
            }

            reason = $"Invalid combination. Set: {setReason}. Run: {runReason}.";
            return false;
        }

        public static bool TryAddCard(Meld meld, Card card, RulesConfig rules, out string reason)
        {
            reason = "";

            var newCards = meld.Cards.ToList();
            newCards.Add(card);

            if (meld.Type == MeldType.Set)
            {
                if (!IsValidSet(newCards, rules, out reason))
                    return false;

                meld.Cards = newCards;
            }
            else
            {
                if (!IsValidRun(newCards, rules, out reason))
                    return false;

                meld.Cards = SortRun(newCards, rules);
            }

            ApplyBuracoFlags(meld, rules);
            return true;
        }

        // =========================================================
        // SET
        // =========================================================

        private static bool IsValidSet(List<Card> cards, RulesConfig rules, out string reason)
        {
            reason = "";

            if (rules.Version == GameVersion.Professional &&
                cards.All(c => c != null && c.Rank == Rank.Two))
            {
                return true;
            }

            int wildCount = cards.Count(c => rules.IsWild(c));
            if (wildCount > 1)
            {
                reason = "Too many wild cards (max 1).";
                return false;
            }

            var naturals = cards.Where(c => !rules.IsWild(c)).ToList();
            if (naturals.Count == 0)
            {
                reason = "Cannot make a set of only wild cards.";
                return false;
            }

            Rank target = naturals[0].Rank;
            if (naturals.Any(c => c.Rank != target))
            {
                reason = "Natural cards not same rank.";
                return false;
            }

            return true;
        }

        // =========================================================
        // RUN
        // =========================================================

        private static bool IsValidRun(List<Card> cards, RulesConfig rules, out string reason)
        {
            reason = "";
            // Hard override before any 2/wildcard logic.
            // Allows A K Q J 10 9 8 7 6 5 4 3 2 as a natural run.
            if (IsPureNaturalHighAceRun(cards))
                return true;
            if (rules.Version == GameVersion.Professional)
            {
                int twos = cards.Count(c => c.Rank == Rank.Two);
                if (twos > 1)
                {
                    reason = "Professional run can contain only one 2.";
                    return false;
                }
            }
            else
            {
                int wildCount = cards.Count(c => IsRunWild(c, cards, rules));
                if (wildCount > 1)
                {
                    reason = "Too many wild cards (max 1).";
                    return false;
                }
            }

            var naturals = cards.Where(c => !IsRunWild(c, cards, rules)).ToList();
            if (naturals.Count == 0)
            {
                reason = "Cannot make a run of only wild cards.";
                return false;
            }

            Suit suit = naturals[0].Suit;
            if (naturals.Any(c => c.Suit != suit))
            {
                reason = "Natural cards must be same suit for a run.";
                return false;
            }
            // Force natural high-Ace run support:
            // A K Q J 10 9 8 7 6 5 4 3 2
            // This prevents the 2 from being treated as a wildcard in this exact natural run.
            if (IsPureNaturalHighAceRun(cards))
                return true;
            if (rules.Version != GameVersion.Classic &&
                WouldAddWildToCompleteAceToTwoRun(cards, rules))
            {
                reason = "A completed Ace-to-2 run cannot take an extra wild card.";
                return false;
            }

            bool hasAce = naturals.Any(c => c.Rank == Rank.Ace);

            if (hasAce)
            {
                if (IsValidRunDirection(cards, rules, RunDirection.DescHighAce, out _))
                    return true;

                if (IsValidRunDirection(cards, rules, RunDirection.DescLowAce, out _))
                    return true;

                reason = "Run is not valid in either A-K-Q-J... or ...4-3-2-A order.";
                return false;
            }

            if (IsValidRunDirection(cards, rules, RunDirection.DescLowAce, out var dirReason))
                return true;

            reason = dirReason;
            return false;
        }




        private static bool IsCompleteAceToTwoRun(List<Card> cards, RulesConfig rules, RunDirection direction)
        {
            if (cards == null || cards.Count == 0) return false;

            var naturals = cards.Where(c => !IsRunWild(c, cards, rules)).ToList();
            if (naturals.Count == 0) return false;

            var sorted = SortNaturalsForDirection(naturals, direction);
            if (sorted.Count == 0) return false;

            int top = GetRankValueForDirection(sorted[0], direction);
            int bottom = GetRankValueForDirection(sorted[sorted.Count - 1], direction);

            // Endpoints alone are not enough: the naturals must actually span the
            // full range with no gaps. Without this, a short run like A-K-Q-J-10
            // reads as top=K bottom=A in DescLowAce and is mistaken for a complete
            // K..A run, which wrongly blocks adding a wild 2 to it.
            for (int i = 1; i < sorted.Count; i++)
            {
                int diff = GetRankValueForDirection(sorted[i - 1], direction)
                         - GetRankValueForDirection(sorted[i], direction);
                if (diff != 1)
                    return false;
            }

            // DescHighAce => A down to 2  => 14 down to 2
            if (direction == RunDirection.DescHighAce)
                return top == 14 && bottom == 2;

            // DescLowAce => K down to A  => 13 down to 1
            return top == 13 && bottom == 1;
        }
        private static bool WouldAddWildToCompleteAceToTwoRun(List<Card> cards, RulesConfig rules)
        {
            if (cards == null || cards.Count == 0) return false;

            int wildCount = cards.Count(c => IsRunWild(c, cards, rules));
            if (wildCount == 0) return false;

            // We only care about the case where a full A..2 run already exists
            // and then a wild is also present.
            bool highAceComplete = IsCompleteAceToTwoRun(cards, rules, RunDirection.DescHighAce);
            bool lowAceComplete = IsCompleteAceToTwoRun(cards, rules, RunDirection.DescLowAce);

            return highAceComplete || lowAceComplete;
        }
        private static List<Card> SortRun(List<Card> cards, RulesConfig rules)
        {
            if (IsPureNaturalHighAceRun(cards))
                return SortPureNaturalHighAceRun(cards);
            var naturals = cards.Where(c => !IsRunWild(c, cards, rules)).ToList();
            var wilds = cards.Where(c => IsRunWild(c, cards, rules)).ToList();

            bool hasAce = naturals.Any(c => c.Rank == Rank.Ace);

            RunDirection chosenDirection = RunDirection.DescLowAce;

            if (hasAce)
            {
                // Prefer A-K-Q-J... when valid
                if (IsValidRunDirection(cards, rules, RunDirection.DescHighAce, out _))
                    chosenDirection = RunDirection.DescHighAce;
                else
                    chosenDirection = RunDirection.DescLowAce;
            }

            naturals = SortNaturalsForDirection(naturals, chosenDirection);

            if (wilds.Count == 0)
                return naturals;

            // Professional special case: two twos appended after naturals


            var wild = wilds[0];

            // Insert into one missing gap if present
            for (int i = 1; i < naturals.Count; i++)
            {
                int prev = GetRankValueForDirection(naturals[i - 1], chosenDirection);
                int cur = GetRankValueForDirection(naturals[i], chosenDirection);
                int diff = prev - cur;

                if (diff == 2)
                {
                    var result = new List<Card>();
                    result.AddRange(naturals.Take(i));
                    result.Add(wild);
                    result.AddRange(naturals.Skip(i));
                    return result;
                }
            }

            // No internal gap: extend the END THAT'S STILL VALID. The naturals are
            // sorted descending, so [0] is the highest and [last] is the lowest.
            // You can't extend below the minimum rank (Ace=1 in DescLowAce, 2 in
            // DescHighAce) — so when the low end is already at that minimum, the
            // wild must extend the HIGH end instead of dangling past the Ace.
            // (Matches the server's sortRunCards: e.g. A-2-3 + 2♣ → 4(2♣)-3-2-A,
            // not 3-2-A-2♣.)
            int topVal = GetRankValueForDirection(naturals[0], chosenDirection);
            int bottomVal = GetRankValueForDirection(naturals[naturals.Count - 1], chosenDirection);
            int minVal = (chosenDirection == RunDirection.DescHighAce) ? 2 : 1;
            int maxVal = (chosenDirection == RunDirection.DescHighAce) ? 14 : 13;

            var extended = new List<Card>();
            if (bottomVal <= minVal && topVal < maxVal)
            {
                // Low end is at the floor — extend the top (wild goes before the
                // highest natural).
                extended.Add(wild);
                extended.AddRange(naturals);
            }
            else
            {
                // Default: extend the low end (wild after the lowest natural).
                extended.AddRange(naturals);
                extended.Add(wild);
            }
            return extended;
        }
        private static Card GetProfessionalNaturalTwoInRun(List<Card> cards)
        {
            if (cards == null) return null;

            var nonTwoCards = cards
                .Where(c => c != null && c.Rank != Rank.Two)
                .ToList();

            if (nonTwoCards.Count == 0)
                return null;

            Suit suit = nonTwoCards[0].Suit;

            if (nonTwoCards.Any(c => c.Suit != suit))
                return null;

            var candidateTwo = cards.FirstOrDefault(c => c != null && c.Rank == Rank.Two && c.Suit == suit);
            if (candidateTwo == null)
                return null;

            bool hasThree = nonTwoCards.Any(c => c.Rank == Rank.Three);
            if (!hasThree)
                return null;

            var naturalCandidateCards = new List<Card>(nonTwoCards) { candidateTwo };

            if (IsNaturallyContiguousProfessionalRun(naturalCandidateCards, RunDirection.DescHighAce) ||
                IsNaturallyContiguousProfessionalRun(naturalCandidateCards, RunDirection.DescLowAce))
            {
                return candidateTwo;
            }

            return null;
        }
        private static bool IsNaturallyContiguousProfessionalRun(List<Card> naturals, RunDirection direction)
        {
            if (naturals == null || naturals.Count == 0)
                return false;

            var ordered = naturals
                .OrderByDescending(c => GetRankValueForDirection(c, direction))
                .ToList();

            var values = ordered
                .Select(c => GetRankValueForDirection(c, direction))
                .ToList();

            if (values.Distinct().Count() != values.Count)
                return false;

            for (int i = 1; i < values.Count; i++)
            {
                if (values[i - 1] - values[i] != 1)
                    return false;
            }

            return true;
        }
        // =========================================================
        // BURACO FLAGS
        // =========================================================

        private static void ApplyBuracoFlags(Meld meld, RulesConfig rules)
        {
            meld.IsBuracoOf2 =
                (rules.Version == GameVersion.Professional &&
                 meld.Cards.Count >= 7 &&
                 meld.Cards.All(c => c.Rank == Rank.Two));

            meld.BuracoType = ComputeBuracoType(meld, rules);
        }

        public static BuracoType ComputeBuracoType(Meld meld, RulesConfig rules)
        {
            if (meld.Cards.Count < 7)
                return BuracoType.None;

            if (rules.Version == GameVersion.Classic)
            {
                if (meld.Type == MeldType.Run)
                {
                    bool hasWild = meld.Cards.Any(c => IsRunWild(c, meld.Cards, rules));
                    if (!hasWild) return BuracoType.Clean;

                    int wildIndex = meld.Cards.FindIndex(c => IsRunWild(c, meld.Cards, rules));
                    if (wildIndex == 0 || wildIndex == meld.Cards.Count - 1)
                        return BuracoType.SemiClean;

                    return BuracoType.Dirty;
                }
                else
                {
                    bool hasWild = meld.Cards.Any(c => rules.IsWild(c));
                    return hasWild ? BuracoType.Dirty : BuracoType.Clean;
                }
            }

            // Professional
            bool dirtyNow = HasProfessionalWildSubstitution(meld, rules);

            if (meld.EverDirty) return BuracoType.Dirty;

            if (dirtyNow)
            {
                meld.EverDirty = true;
                return BuracoType.Dirty;
            }

            return BuracoType.Clean;
        }

        private static bool HasProfessionalWildSubstitution(Meld meld, RulesConfig rules)
        {
            if (rules.Version != GameVersion.Professional)
                return false;

            if (meld.Type == MeldType.Set)
            {
                if (meld.Cards.All(c => c != null && c.Rank == Rank.Two))
                    return false;

                var naturals = meld.Cards.Where(c => !rules.IsWild(c)).ToList();
                if (naturals.Count > 0 && naturals.All(c => c.Rank == Rank.Two))
                    return false;

                return meld.Cards.Any(c => c.Rank == Rank.Two);
            }

            // Run: a 2 is natural only if immediately after a 3 of same suit
            for (int i = 0; i < meld.Cards.Count; i++)
            {
                var c = meld.Cards[i];
                if (c.Rank != Rank.Two) continue;

                bool natural2 = false;

                if (i > 0)
                {
                    var prev = meld.Cards[i - 1];
                    if (prev.Rank == Rank.Three && prev.Suit == c.Suit)
                        natural2 = true;
                }

                if (!natural2)
                    return true;
            }

            return false;
        }
    }
}
