using System;

namespace Game.Models
{
    /// <summary>
    /// One player's end-of-match score breakdown, mirroring the Buraco Plus
    /// scoreboard rows. Field names match the JSON the backend's resign /
    /// game-result endpoint is expected to return for each player.
    ///
    /// Expected server JSON (per player):
    /// {
    ///   "playerId": "...",
    ///   "playerName": "Ab296993",
    ///   "boardScore": 220,
    ///   "cleanBuraco": 200,
    ///   "semiCleanBuraco": 0,
    ///   "dirtyBuraco": 0,
    ///   "potNotTaken": 0,
    ///   "paidCards": 0,
    ///   "finishBonus": 100,
    ///   "roundScore": 520,
    ///   "matchScore": 520
    /// }
    /// </summary>
    [Serializable]
    public class PlayerMatchScore
    {
        public string playerId;
        public string playerName;
        public string result; // "WIN" / "LOSS" / "DRAW" when the server or local leave fallback knows it.

        public int boardScore;
        public int cleanBuraco;
        public int semiCleanBuraco;
        public int dirtyBuraco;
        public int potNotTaken;
        public int paidCards;
        public int finishBonus;
        public int roundScore;
        public int matchScore;
    }

    /// <summary>
    /// Final match result returned by the resign / game-result endpoint and
    /// used to populate the end-of-match scoreboard for BOTH players.
    ///
    /// Expected server JSON:
    /// {
    ///   "gameId": "...",
    ///   "winnerTeam": 0,
    ///   "reason": "resigned" | "finished" | "player_abandoned",
    ///   "players": [ { ...PlayerMatchScore... }, { ... } ]
    /// }
    /// </summary>
    [Serializable]
    public class MatchResult
    {
        public string gameId;
        public int winnerTeam = -1;     // -1 = tie / unknown
        public string[] winnerIds;
        public string reason;
        public PlayerMatchScore[] players;

        // True when this is an INTER-ROUND summary (the match continues) rather
        // than the final result. The scoreboard then shows "ROUND N COMPLETE"
        // and hides EXIT/REMATCH so the player can't leave the live match during
        // the brief result hold.
        public bool isRoundSummary;
        public int roundNumber;         // the round that just finished (for the title)
    }

    // ── Adapter: backend's actual /result response shape ─────────────────────
    //
    // The current backend returns a different shape than PlayerMatchScore
    // (userId / user.username / score, instead of playerId / playerName /
    // matchScore). The bridge re-parses RawJson into these DTOs and overlays
    // the authoritative fields (winner, names, total) onto the locally-computed
    // per-category breakdown. Used purely as a parsing target; the panel never
    // sees these directly.

    [Serializable]
    public class ServerMatchResult
    {
        public string id;
        public string gameId;
        public string mode;
        public string variant;
        public int winnerTeam = -1;
        public string[] winnerIds;
        public string reason;
        public int duration;
        public ServerMatchPlayer[] players;
    }

    [Serializable]
    public class ServerMatchPlayer
    {
        public string userId;
        public int teamId;
        public int score;               // total / matchScore on the server side
        public string result;           // "WIN" / "LOSS" / "DRAW"
        public ServerMatchUser user;    // nested { username, avatarUrl }
    }

    [Serializable]
    public class ServerMatchUser
    {
        public string username;
        public string avatarUrl;
    }
}
