using System;
using System.Collections.Generic;
using UnityEngine;

namespace Buraco
{
    [CreateAssetMenu(menuName = "Buraco/Card Sprite Database")]
    public class CardSpriteDatabase : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public Suit suit;
            public Rank rank;
            public Sprite sprite;
        }

        public Sprite backSprite;      // optional
        public Sprite jokerSprite;     // if you have 1 joker sprite

        public List<Entry> entries = new List<Entry>();

        private Dictionary<(Suit, Rank), Sprite> _map;

        private void OnEnable()
        {
            BuildMap();
        }

        private void BuildMap()
        {
            _map = new Dictionary<(Suit, Rank), Sprite>();

            foreach (var e in entries)
            {
                if (e.sprite == null) continue;
                _map[(e.suit, e.rank)] = e.sprite;
            }
        }

        public Sprite Get(Card c)
        {
            if (c == null) return null;

            if (c.Rank == Rank.Joker)
                return jokerSprite;

            if (_map == null || _map.Count == 0)
                BuildMap();

            return _map.TryGetValue((c.Suit, c.Rank), out var s) ? s : null;
        }
    }
}