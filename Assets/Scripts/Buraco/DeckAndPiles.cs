// Scripts/Buraco/DeckAndPiles.cs
using System.Collections.Generic;

namespace Buraco
{
    public class Deck
    {
        private readonly Stack<Card> _cards = new Stack<Card>();
        public int Count => _cards.Count;

        public Deck(List<Card> cardsShuffled)
        {
            RefillFrom(cardsShuffled);
        }

        public Card Draw()
        {
            return _cards.Count > 0 ? _cards.Pop() : null;
        }

        public void RefillFrom(List<Card> cardsShuffled)
        {
            if (cardsShuffled == null) return;

            _cards.Clear();
            for (int i = 0; i < cardsShuffled.Count; i++)
                _cards.Push(cardsShuffled[i]);
        }
    }

    public class DiscardPile
    {
        private readonly List<Card> _cards = new List<Card>();
        public int Count => _cards.Count;
        public Card Top => _cards.Count > 0 ? _cards[^1] : null;
        public IReadOnlyList<Card> Cards => _cards;

        public void Add(Card c) => _cards.Add(c);

        public List<Card> TakeAll()
        {
            var all = new List<Card>(_cards);
            _cards.Clear();
            return all;
        }
    }

    public class Pot
    {
        public readonly List<Card> Cards = new List<Card>();
        public bool Taken = false;

        public List<Card> TakeAll()
        {
            var all = new List<Card>(Cards);
            Cards.Clear();
            Taken = true;
            return all;
        }
    }
}