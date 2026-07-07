// Scripts/Buraco/RulesConfig.cs
namespace Buraco
{
    public enum GameVersion { Classic, Professional }
    public enum EndMode { Indirect, Direct } // Professional

    public class RulesConfig
    {
        public GameVersion Version = GameVersion.Classic;

        // Professional options
        public EndMode EndMode = EndMode.Indirect;
        public bool MakartOption = false;

        public int HandSize = 11;
        public int PotSize = 11;

        // Professional uses NO jokers
        public bool IncludeJokers => Version == GameVersion.Classic;

        public bool IsWild(Card c)
        {
            if (Version == GameVersion.Classic) return c.IsWildClassic;
            return c.IsWildProfessional; // Professional: only 2 is wild
        }
    }
}