// Scripts/Buraco/CardModel.cs
using System;

namespace Buraco
{
    public enum Suit { Clubs, Diamonds, Hearts, Spades, None }
    public enum Rank
    {
        Joker = 0,
        Ace = 1,
        Two = 2,
        Three = 3,
        Four = 4,
        Five = 5,
        Six = 6,
        Seven = 7,
        Eight = 8,
        Nine = 9,
        Ten = 10,
        Jack = 11,
        Queen = 12,
        King = 13
    }

    [Serializable]
    public class Card
    {
        public Suit Suit;
        public Rank Rank;

        public Card(Suit suit, Rank rank)
        {
            Suit = suit;
            Rank = rank;
        }

        public bool IsJoker => Rank == Rank.Joker;
        public bool IsTwo => Rank == Rank.Two;
        public bool IsWildClassic => IsJoker || IsTwo;           // Classic: Joker + 2 are wild
        public bool IsWildProfessional => IsTwo;                 // Professional: only 2 is wild
        public override string ToString()
        {
            if (IsJoker) return "Joker";
            string r = Rank switch
            {
                Rank.Ace => "A",
                Rank.Jack => "J",
                Rank.Queen => "Q",
                Rank.King => "K",
                Rank.Ten => "10",
                _ => ((int)Rank).ToString()
            };
            string s = Suit switch
            {
                Suit.Clubs => "♣",
                Suit.Diamonds => "♦",
                Suit.Hearts => "♥",
                Suit.Spades => "♠",
                _ => ""
            };
            return $"{r}{s}";
        }
    }
}