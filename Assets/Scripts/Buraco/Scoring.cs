// Scripts/Buraco/Scoring.cs
using System.Linq;

namespace Buraco
{
    public static class Scoring
    {
        public static int CardPointsClassic(Card c)
        {
            if (c.IsJoker) return 30;
            if (c.Rank == Rank.Two) return 20;
            if (c.Rank == Rank.Ace) return 15;

            int r = (int)c.Rank;
            if (r >= 3 && r <= 7) return 5;
            if (r >= 8 && r <= 13) return 10; // 8-K
            return 0;
        }

        public static int CardPointsProfessional(Card c)
        {
            // Professional: "2,8,9,10,J,Q,K = 10", "3-7 = 5", "A = 15"
            if (c.Rank == Rank.Ace) return 15;
            int r = (int)c.Rank;
            if (r >= 3 && r <= 7) return 5;
            if (c.Rank == Rank.Two) return 10;
            if (r >= 8 && r <= 13) return 10;
            return 0;
        }

        public static int CardPoints(Card c, RulesConfig rules)
            => rules.Version == GameVersion.Classic ? CardPointsClassic(c) : CardPointsProfessional(c);

        public static int BuracoBonus(BuracoType type, RulesConfig rules)
        {
            // Classic: clean 200, dirty 100, semi-clean 150
            if (rules.Version == GameVersion.Classic)
            {
                return type switch
                {
                    BuracoType.Clean => 200,
                    BuracoType.SemiClean => 150,
                    BuracoType.Dirty => 100,
                    _ => 0
                };
            }

            // Professional: clean 200, dirty 100
            return type switch
            {
                BuracoType.Clean => 200,
                BuracoType.Dirty => 100,
                _ => 0
            };
        }

        public static int MeldPoints(Meld meld, RulesConfig rules)
        {
            int cards = meld.Cards.Sum(c => CardPoints(c, rules));
            int bonus = BuracoBonus(meld.BuracoType, rules);
            return cards + bonus;
        }
    }
}