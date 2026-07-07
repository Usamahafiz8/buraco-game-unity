using UnityEngine;

namespace Game.Managers
{
    public static class GameModeManager
    {
        public enum GameMode
        {
            AI,
            Multiplayer
        }

        public static GameMode CurrentMode { get; private set; } = GameMode.AI;

        public static string ActiveGameId { get; private set; }
        public static string ActiveVariant { get; private set; } = "ONE_VS_ONE";
        public static string ActiveRulesMode { get; private set; } = "CLASSIC";

        public static int PlayerCount => ActiveVariant == "TWO_VS_TWO" ? 4 : 2;

        public static bool IsMultiplayer => CurrentMode == GameMode.Multiplayer;
        public static bool IsPractice => CurrentMode == GameMode.AI;
        public static bool IsTwoVsTwo => ActiveVariant == "TWO_VS_TWO";
        public static bool IsOneVsOne => ActiveVariant == "ONE_VS_ONE";
        public static bool IsProfessional => ActiveRulesMode == "PROFESSIONAL";
        public static bool IsClassic => ActiveRulesMode == "CLASSIC";

        public static void SetAIMode()
        {
            SetPracticeMode("ONE_VS_ONE", "CLASSIC");
        }

        public static void SetPracticeMode(string variant, string rulesMode = "CLASSIC")
        {
            CurrentMode = GameMode.AI;
            ActiveGameId = null;
            ActiveVariant = string.IsNullOrEmpty(variant) ? "ONE_VS_ONE" : variant;
            ActiveRulesMode = string.IsNullOrEmpty(rulesMode) ? "CLASSIC" : rulesMode;

            Debug.Log(
                $"[GameModeManager] Mode = Practice " +
                $"variant={ActiveVariant} rules={ActiveRulesMode} players={PlayerCount}"
            );
        }

        public static void SetPractice1v1Classic()
        {
            SetPracticeMode("ONE_VS_ONE", "CLASSIC");
        }

        public static void SetPractice2v2Classic()
        {
            SetPracticeMode("TWO_VS_TWO", "CLASSIC");
        }

        public static void SetPractice1v1Professional()
        {
            SetPracticeMode("ONE_VS_ONE", "PROFESSIONAL");
        }

        public static void SetPractice2v2Professional()
        {
            SetPracticeMode("TWO_VS_TWO", "PROFESSIONAL");
        }

        public static void SetMultiplayerMode(string gameId, string variant, string rulesMode = null)
        {
            CurrentMode = GameMode.Multiplayer;
            ActiveGameId = gameId;
            ActiveVariant = string.IsNullOrEmpty(variant) ? "ONE_VS_ONE" : variant;

            // Set the rules mode from the room if the caller knows it (so
            // IsProfessional is correct immediately at launch). If omitted, keep
            // the previous value until the authoritative server state arrives and
            // SetActiveRulesMode() corrects it (see MultiplayerBridge).
            if (!string.IsNullOrEmpty(rulesMode))
                ActiveRulesMode = rulesMode.Trim().ToUpperInvariant() == "PROFESSIONAL"
                    ? "PROFESSIONAL"
                    : "CLASSIC";

            Debug.Log(
                $"[GameModeManager] Mode = Multiplayer " +
                $"gameId={gameId} variant={ActiveVariant} rules={ActiveRulesMode}"
            );
        }

        // Authoritative update from the server game state. MultiplayerBridge calls
        // this on every state push so IsProfessional / IsClassic always match the
        // mode the server is actually running, regardless of how the game launched.
        public static void SetActiveRulesMode(string rulesMode)
        {
            if (string.IsNullOrEmpty(rulesMode))
                return;

            ActiveRulesMode = rulesMode.Trim().ToUpperInvariant() == "PROFESSIONAL"
                ? "PROFESSIONAL"
                : "CLASSIC";
        }
    }
}