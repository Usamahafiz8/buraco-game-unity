using System;
using System.Collections.Generic;

namespace Game.Models
{
    // ── Enums ─────────────────────────────────────────────────────────────────
    [Serializable]
    public class LastMoveData
    {
        public string type;
        public string source;
        public string playerId;

        public string[] cardIds;

        public string drawnCardId;
        public string discardedCardId;
        public string meldId;

        public PotAwardData potAwarded;


        public string teamId;

        // True when this move was made by the server's turn-timeout / AI auto-play
        // (not a manual action by the player). Lets the client animate the local
        // player's auto-played moves too, without double-animating real clicks.
        public bool isAuto;

        // Server may send one of these.
        public string cardId;




        public string PrimaryCardId
        {
            get
            {
                if (!string.IsNullOrEmpty(cardId)) return cardId;
                if (!string.IsNullOrEmpty(drawnCardId)) return drawnCardId;
                if (!string.IsNullOrEmpty(discardedCardId)) return discardedCardId;

                if (cardIds != null && cardIds.Length > 0)
                    return cardIds[0];

                return null;
            }
        }
    }

    [Serializable]
    public class PotAwardData
    {
        public string playerId;
        public string teamId;

        public int potIndex;
        public int cardCount;

        public string[] cardIds;

    }
    // ── Room Models ───────────────────────────────────────────────────────────

    [System.Serializable]
    public class CreateRoomRequest
    {
        public string mode;
        public string variant;
        public int turnDuration;
        public int entryFeeCoins;
        public int minLevel;

        // Minimum required user/player points to enter table.
        // Keep this 0 unless you really want to block low-point users.
        public int minPoints;

        // Mode from Direct / Indirect toggles (Professional rule only).
        public string endMode;

        // Makart option (Professional rule only).
        public bool makart;

        // Game/table target points from PointsDropdown.
        // Backend should support this field.
        public int targetScore;
    }

    [Serializable]
    public class RoomListRequest
    {
        public string mode;
        public string variant;
    }

    [System.Serializable]
    public class Room
    {
        public string id;
        public string hostId;
        public string mode;
        public string variant;
        public string status;

        public int currentPlayers;
        public int maxPlayers;
        public int turnDuration;
        public int entryFeeCoins;
        public int minLevel;
        public int minPoints;

        public string gameId;

        public bool isDefaultTable;
        public string tableLabel;

        // End mode for this table: "DIRECT" / "INDIRECT" (Professional rule only).
        // Mirrors CreateRoomRequest.endMode. Populated from the server room JSON;
        // null/empty for Classic tables (or if the backend omits it).
        public string endMode;

        // Professional-only Makart option for this table.
        public bool makart;

        // Match target score. 0 = "One Hand" (single round); a positive value
        // means play rounds until a team reaches it. Mirrors
        // CreateRoomRequest.targetScore; populated from the server room JSON.
        public int targetScore;

        public int seatIndex = -1;

        // IMPORTANT: string
        public string teamId = "";

        public string tableOwnerUserId;
        public string tableOwnerUsername;

        public RoomPlayer[] players;
        public RoomSeat[] seatList;
    }

    [System.Serializable]
    public class RoomPlayer
    {
        public string id;
        public string userId;
        public string username;

        public string avatarUrl;
        public string profilePicUrl;
        public string photoUrl;

        public int seatIndex = -1;

        // IMPORTANT: string
        public string teamId = "";

        public bool isConnected;
    }

    [Serializable]
    public class RoomListResponse
    {
        public Room[] rooms;
    }

    // ── Matchmaking Models ────────────────────────────────────────────────────

    [Serializable]
    public class MatchmakingJoinRequest
    {
        public string mode;
        public string variant;
    }

    [Serializable]
    public class MatchmakingStatus
    {
        public string status;
        public int position;
        public int estimatedWaitSeconds;
        public string roomId;
    }

    // ── Game State Models ─────────────────────────────────────────────────────

    [Serializable]
    public class GameState
    {
        public string turnPhase;
        
        public Dictionary<string, MeldData[]> teamMeldsByTeam;
        [System.NonSerialized] public CardData[] discardPile;

        public int DiscardCount =>
            discardPileCount > 0 ? discardPileCount :
            (discardPile != null && discardPile.Length > 0 ? discardPile.Length :
            (TopDiscard != null ? 1 : 0));

        public string id;
        public string gameId;   // server uses gameId in game state responses
        public string roomId;
        public string status;
        public string variant;  // ONE_VS_ONE / TWO_VS_TWO

        // Rule config the server is running this game under. The client applies
        // these to its local RulesConfig so the in-game display, local pre-checks,
        // and the local scoreboard fallback use the correct mode (Professional
        // scores the 2 as 10 and has no semi-clean buraco; Classic scores it as 20
        // and has jokers). Without these the client wrongly assumed Classic.
        public string mode;     // CLASSIC / PROFESSIONAL
        public string endMode;  // DIRECT / INDIRECT  (Professional only)
        public bool makart;     // Professional MAKART option

        // Server may use either name for the current player
        // Server may use either name for the current player
        public string currentPlayerId;
        public string currentUserId;

        // Server turn metadata
        public string[] turnOrder;
        public int currentTurnIndex = -1;

        public int currentRound;
        public int maxRounds;
        public float turnTimeRemaining;
        public int turnDuration;
        public PlayerGameState[] players;
        public TeamGameState[] teams;

        // Server may use various names for pile counts
        public int stockPileCount;
        public int deckCount;
        public int stockCount;

        public CardData topDiscardCard;
        public CardData discardTop;

        // Server discard pile count
        public int discardPileCount;

        // Server may send either a single pot count or an array [potA, potB]
        public int potPileCount;
        public int[] potPileCounts;

        public bool potAvailable;
        public string winnerId;
        public string winnerTeamId;
        public PlayerMatchScore[] lastRoundScores;

        public LastMoveData lastMove;
        public bool setupComplete;
        public bool tossComplete;

        public SeatMapEntry[] seatMap;
        public TossData toss;

        // already added / existing

        // ── Fields set by ServerStateParser (not from JSON) ──────────────────
        [System.NonSerialized] public CardData[] localHand;
        [System.NonSerialized] public MeldData[] localMelds;
        [System.NonSerialized] public System.Collections.Generic.Dictionary<string, int> opponentHandCounts;
        // ── Resolved helpers ─────────────────────────────────────────────────
        public string CurrentPlayerId =>
            !string.IsNullOrEmpty(currentPlayerId) ? currentPlayerId : "";

        public int StockCount =>
            stockPileCount > 0 ? stockPileCount : (deckCount > 0 ? deckCount : stockCount);

        public CardData TopDiscard =>
            topDiscardCard ?? discardTop;
        public int PotACount =>
     potPileCounts != null && potPileCounts.Length > 0
         ? potPileCounts[0]
         : potPileCount;

        public int PotBCount =>
            potPileCounts != null && potPileCounts.Length > 1
                ? potPileCounts[1]
                : 0;




    }

    [Serializable]
    public class SeatMapEntry
    {
        public string playerId;
        public string userId;
        public string username;
        public int seatIndex;
        public int teamId;

        public string PlayerId =>
            !string.IsNullOrEmpty(playerId) ? playerId :
            !string.IsNullOrEmpty(userId) ? userId : "";
    }

    [Serializable]
    public class TossData
    {
        public TossPlayerData[] players;
        public string winnerPlayerId;
        public int winnerSeatIndex;
        public string reason;
        public int round;
        public bool isTie;
    }

    [Serializable]
    public class TossPlayerData
    {
        public string playerId;
        public int seatIndex;
        public CardData card;
        public int rankValue;
    }
    [Serializable]
    public class PlayerGameState
    {
        // Server may send "id", "userId", or "playerId"
        public string id;
        public string userId;      // actual field name in server game state
        public string playerId;    // alias

        public string username;
        public string teamId;
        public CardData[] hand;
        public int handCount;
        public int score;
        public int roundScore;
        public bool hasBuraco;
        public bool isConnected;
        public bool isAI;
        public int seatIndex;

        public MeldData[] melds;
        // Resolved helper — always use this in code
        public string PlayerId =>
            !string.IsNullOrEmpty(id) ? id :
            !string.IsNullOrEmpty(userId) ? userId :
            !string.IsNullOrEmpty(playerId) ? playerId : "";

        // Set by ServerStateParser (not from JSON — computed from hands dict)
        [System.NonSerialized] public CardData[] parsedHand;
        [System.NonSerialized] public int parsedHandCount;
    }

    [Serializable]
    public class TeamGameState
    {
        public string id;
        public string[] playerIds;
        public MeldData[] melds;
        public int score;
        public int roundScore;
        public bool hasBuraco;
    }


    [Serializable]
    public class MeldData
    {
        public string id;
        public string type; // "SET" or "RUN"
        public CardData[] cards;

        public bool isClean;
        public bool isBuraco;

        // backend aliases
        public bool isNatural;
        public bool isCanasta;

        public string teamId;
        public string ownerPlayerId;

    }

    [System.Serializable]
    public class RoomSeat
    {
        public string userId;
        public string playerId;
        public string username;

        public string avatarUrl;
        public string profilePicUrl;
        public string photoUrl;

        public int seatIndex;

        // IMPORTANT: string
        public string teamId = "";

        public bool isConnected;

        public bool IsOccupied =>
            (
                !string.IsNullOrEmpty(userId) ||
                !string.IsNullOrEmpty(playerId)
            ) && isConnected;

        public string DisplayName =>
            !string.IsNullOrEmpty(username) ? username : "Occupied";

        public string DisplayAvatarUrl
        {
            get
            {
                if (!string.IsNullOrEmpty(avatarUrl)) return avatarUrl;
                if (!string.IsNullOrEmpty(profilePicUrl)) return profilePicUrl;
                if (!string.IsNullOrEmpty(photoUrl)) return photoUrl;
                return null;
            }
        }
    }

    [Serializable]
    public class JoinRoomRequest
    {
        public int requestedSeatIndex;
    }


    [Serializable]
    public class CardData
    {
        public string id;
        public string suit;
        public string rank;
        public bool isJoker;
        public bool isWild;
    }

    // ── Move Requests ─────────────────────────────────────────────────────────

    [Serializable]
    public class DrawMoveRequest
    {
        public string source;
    }

    [Serializable]
    public class MeldMoveRequest
    {
        public string[] cardIds;
        public string meldType;
    }

    [Serializable]
    public class AddToMeldRequest
    {
        public string meldId;
        public string[] cardIds;
    }

    [Serializable]
    public class DiscardRequest
    {
        public string cardId;
    }

    // ── WebSocket Event Payloads ──────────────────────────────────────────────

    [Serializable]
    public class SocketEvent
    {
        public string type;
        public string payload;
    }

    [Serializable]
    public class RoomUpdateEvent
    {
        public string eventType;
        public Room room;
        public string gameId;
        public string message;
    }

    [Serializable]
    public class GameStateEvent
    {
        public string eventType;
        public GameState gameState;
        public string lastAction;
        public string actingPlayerId;
    }

    [Serializable]
    public class PlayerConnectionEvent
    {
        public string playerId;
        public string username;
        public bool connected;
        public bool aiTakeover;
    }

    // ── Socket Move Events (server → client) ─────────────────────────────────

    [Serializable]
    public class MovePlayed
    {
        public string gameId;
        public string playerId;
        public string moveType;        // "DRAW" | "DISCARD" | "MELD" | "PICKUP_DISCARD"
        public string nextTurnPlayerId;
        // result is flexible — trigger a FetchState instead of parsing
    }

    [Serializable]
    public class MoveInvalid
    {
        public string gameId;
        public string reason;          // human-readable error e.g. "NOT_YOUR_TURN"
    }

    [Serializable]
    public class GameEndEvent
    {
        public string gameId;
        public int winnerTeam;
        public string[] winnerIds;
        public float duration;
        // Optional explanation from the server for WHY the game ended.
        // Known values:
        //   "player_abandoned" — a player disconnected / left a 1v1 match,
        //                        the backend awarded the win to the
        //                        remaining team via abandonGame(). The
        //                        client should treat this as an immediate
        //                        force-evict back to the menu.
        // Anything else (or null/empty) is a normal game end (someone won
        // legitimately) and the client should fall through to the regular
        // game-over UI.
        public string reason;
        // scores is a dict — not directly serializable, fetch via REST if needed
    }

    [Serializable]
    public class PlayerDisconnected
    {
        public string gameId;
        public string playerId;
        public int reconnectWindowSeconds;
    }

    [Serializable]
    public class PlayerReconnected
    {
        public string gameId;
        public string playerId;
    }

    // ── Result Wrapper ────────────────────────────────────────────────────────

    public class GameResult<T>
    {
        public bool IsSuccess { get; }
        public T Data { get; }
        public string ErrorMessage { get; }
        public int StatusCode { get; }
        public string RawJson { get; private set; }  // raw server response for custom parsers

        private GameResult(bool success, T data, string error, int code)
        {
            IsSuccess = success;
            Data = data;
            ErrorMessage = error;
            StatusCode = code;
        }

        public GameResult<T> WithRaw(string raw) { RawJson = raw; return this; }

        public static GameResult<T> Success(T data, int code = 200) =>
            new GameResult<T>(true, data, null, code);
        public static GameResult<T> Failure(string error, int code = 0) =>
            new GameResult<T>(false, default, error, code);
    }
}
