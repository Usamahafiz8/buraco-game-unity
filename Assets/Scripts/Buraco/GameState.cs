// Scripts/Buraco/GameState.cs
using System.Collections.Generic;
using System.Linq;

namespace Buraco
{


    public enum GameEndType { None, RoundEnd, MatchEnd }

    public class GameEndInfo
    {
        public GameEndType Type = GameEndType.None;
        public int WinnerIndex = -1;          // -1 means tie or no winner
        public string Reason = "";
    }




    public class PlayerState
    {
        public string Name;
        public string ServerPlayerId;
        public string TeamId;
        public int SeatIndex = -1;

        public List<Card> Hand = new List<Card>();
        public List<Meld> Melds = new List<Meld>();
        public int Score = 0;
        public int PotsTaken = 0;
        public bool SeventyFiveRuleActive = false;
        public bool SeventyFiveRuleSatisfiedThisRound = false;
        public int SeventyFiveRuleRequiredScore = 0;
        public int SeventyFiveRuleFailedAttempts = 0;

        public bool HasTakenPot => PotsTaken > 0;
        public bool HasBuraco => Melds.Any(m => m.BuracoType != BuracoType.None);

        public PlayerState(string name)
        {
            Name = name;
        }
    }

    public enum TurnPhase { MustDrawOrTakeDiscard, CanMeld, MustDiscardOrClose }

    public class BuracoGameState
    {



        public GameEndInfo EndInfo = new GameEndInfo();

        // Multi-round (optional)
        public bool MultiRoundMode = false;
        public int TargetScore = 1000;
        public RulesConfig Rules = new RulesConfig();

        public Deck Deck;
        public DiscardPile Discard = new DiscardPile();
        public Pot PotA = new Pot();
        public Pot PotB = new Pot();

        public List<PlayerState> Players = new List<PlayerState>();
        public int CurrentPlayerIndex = 0;
        public TurnPhase Phase = TurnPhase.MustDrawOrTakeDiscard;

        public bool RoundEnded = false;

        public PlayerState Current
        {
            get
            {
                if (Players == null || Players.Count == 0) return null;
                if (CurrentPlayerIndex < 0 || CurrentPlayerIndex >= Players.Count) CurrentPlayerIndex = 0;
                return Players[CurrentPlayerIndex];
            }
        }

        public int DeckStopClassic = 2; // Classic: ends when only two cards left in deck

        public bool ShouldEndBecauseDeckLow()
        {
            if (Rules.Version != GameVersion.Classic) return false;
            return Deck.Count <= DeckStopClassic;
        }
    }
}
