using System;
using System.Collections.Generic;
using System.Linq;
using Game.Models;
using UnityEngine;

namespace Game.Util
{
    /// <summary>
    /// Parses the server's actual game-state JSON into a GameState object.
    ///
    /// The server uses a very different structure from the GameState model:
    ///
    ///   Move responses wrap state under a "state" key:
    ///     { "state": { <game> }, "result": {...}, "nextTurnPlayerId": "..." }
    ///
    ///   The inner game state uses:
    ///     stockPile[]        instead of stockPileCount
    ///     discardPile[]      instead of topDiscardCard
    ///     hands[userId][]    instead of players[].hand  (dictionary!)
    ///     players[].userId   instead of players[].id
    ///     turnOrder[]+currentTurnIndex  instead of currentPlayerId
    ///
    /// JsonUtility cannot parse dictionaries, so we extract those fields manually.
    /// </summary>
    public static class ServerStateParser
    {
        // Every Extract*/Parse*Field helper below builds a `"key":` lookup
        // pattern from a field name on every call, and the same handful of
        // field names get looked up on every socket push. Cache the built
        // pattern per key instead of re-interpolating a fresh string each time.
        private static readonly Dictionary<string, string> _keyPatternCache = new Dictionary<string, string>();

        private static string KeyPattern(string key)
        {
            if (!_keyPatternCache.TryGetValue(key, out var pattern))
            {
                pattern = $"\"{key}\":";
                _keyPatternCache[key] = pattern;
            }
            return pattern;
        }

        // ── Public entry points ───────────────────────────────────────────────

        /// <summary>
        /// Parse the raw JSON that GameAPIClient receives for a game state or move response.
        /// Handles both flat and "state"-wrapped formats.
        /// </summary>
        public static GameState Parse(string dataJson, string localUserId)
        {
            if (string.IsNullOrEmpty(dataJson)) return null;

            // Move responses: data = { "state": {...}, "result": {...}, ... }
            // Try to extract the nested "state" object first.
            string stateJson = ExtractNestedState(dataJson);

            // If there's no nested state, treat the data itself as the state
            if (string.IsNullOrEmpty(stateJson)) stateJson = dataJson;

            return BuildFromStateJson(stateJson, dataJson, localUserId);
        }

        // ── Core parser ───────────────────────────────────────────────────────

        private static GameState BuildFromStateJson(string stateJson, string fullDataJson, string localUserId)
        {
            var gs = new GameState();

            // ── Setup / toss / phase ─────────────────────────────────────────
            gs.setupComplete = ExtractBool(stateJson, "setupComplete");
            gs.tossComplete = ExtractBool(stateJson, "tossComplete");
            gs.turnPhase = ExtractString(stateJson, "turnPhase") ?? "";

            gs.seatMap = ParseSeatMap(stateJson);
            gs.toss = ParseToss(stateJson);
            gs.lastMove = ParseLastMove(stateJson);
            // ── ID / status / variant ───────────────────────────────────────
            gs.id = ExtractString(stateJson, "gameId") ?? ExtractString(stateJson, "id") ?? "";
            gs.gameId = gs.id;
            gs.status = ExtractString(stateJson, "status") ?? "";
            gs.variant = ExtractString(stateJson, "variant") ?? "";

            // Rule config from the server so the client mirrors the correct mode.
            gs.mode = ExtractString(stateJson, "mode") ?? "";
            gs.endMode = ExtractString(stateJson, "endMode") ?? "";
            gs.makart = ExtractBool(stateJson, "makart");

            // ── Turn order ──────────────────────────────────────────────────
            // IMPORTANT: these lines belong here, not inside ResolveCurrentPlayer().
            string turnOrderJson = ExtractArrayString(stateJson, "turnOrder");
            gs.turnOrder = !string.IsNullOrEmpty(turnOrderJson)
                ? ParseStringArray(turnOrderJson).ToArray()
                : Array.Empty<string>();

            gs.currentTurnIndex = ExtractInt(stateJson, "currentTurnIndex", -1);

            // ── Turn timing / round info ────────────────────────────────────
            // Without these the per-turn timer fell back to DefaultTurnSeconds
            // (30s) regardless of the table's configured turnDuration (e.g. 60),
            // and the timer couldn't re-anchor to the server's remaining time.
            gs.turnDuration      = ExtractInt(stateJson, "turnDuration", 0);
            gs.turnTimeRemaining = ExtractInt(stateJson, "turnTimeRemaining", 0);
            gs.currentRound      = ExtractInt(stateJson, "currentRound", gs.currentRound);
            gs.maxRounds         = ExtractInt(stateJson, "maxRounds", gs.maxRounds);

            // ── Current player ──────────────────────────────────────────────
            gs.currentPlayerId = ExtractString(stateJson, "currentPlayerId")
                              ?? ResolveCurrentPlayer(stateJson, fullDataJson)
                              ?? "";

            // ── Players ─────────────────────────────────────────────────────
            gs.players = ParsePlayersArray(stateJson);
            gs.lastRoundScores =
                ParsePlayerMatchScoreArray(stateJson, "lastRoundScores") ??
                ParsePlayerMatchScoreArray(stateJson, "roundScores") ??
                Array.Empty<PlayerMatchScore>();
            gs.teamMeldsByTeam = ParseTeamMelds(stateJson);
            // ── Stock / draw deck ───────────────────────────────────────────
            gs.stockPileCount = ExtractInt(stateJson, "stockPileCount", 0);

            if (gs.stockPileCount == 0)
                gs.stockPileCount = CountJsonArray(stateJson, "stockPile");

            // ── Discard pile ────────────────────────────────────────────────
            // Best case: backend sends full discardPile array.
            // Fallback: backend sends only topDiscardCard + discardPileCount.
            gs.discardPile = ParseCardArrayFromField(stateJson, "discardPile");

            if (gs.discardPile != null && gs.discardPile.Length > 0)
            {
                gs.discardPileCount = gs.discardPile.Length;
                gs.topDiscardCard = gs.discardPile[gs.discardPile.Length - 1];
            }
            else
            {
                gs.discardPileCount = ExtractInt(stateJson, "discardPileCount", 0);

                gs.topDiscardCard = ParseSingleCardField(stateJson, "topDiscardCard")
                                 ?? ParseLastDiscardCard(stateJson);

                if (gs.discardPileCount == 0 && gs.topDiscardCard != null)
                    gs.discardPileCount = 1;
            }

            // ── Pots ────────────────────────────────────────────────────────
            string potCountsArr = ExtractArrayString(stateJson, "potPileCounts");

            if (!string.IsNullOrEmpty(potCountsArr) && potCountsArr != "[]")
            {
                var potCounts = ParseIntArray(potCountsArr);
                gs.potPileCounts = potCounts.ToArray();
                gs.potPileCount = gs.potPileCounts.Length > 0 ? gs.potPileCounts[0] : 0;
            }
            else
            {
                int potPileArrayCount = CountJsonArray(stateJson, "potPiles");
                gs.potPileCount = potPileArrayCount;
            }

            gs.potAvailable =
                (gs.potPileCounts != null && gs.potPileCounts.Any(x => x > 0)) ||
                gs.potPileCount > 0;

            // ── Local player's hand ─────────────────────────────────────────
            // GET/socket format: "myHand": [...]
            // Older move format: "hands": { "userId": [...] }
            if (!string.IsNullOrEmpty(localUserId))
            {
                gs.localHand = ParseCardArrayFromField(stateJson, "myHand");

                if (gs.localHand == null || gs.localHand.Length == 0)
                    gs.localHand = ParseHandForUser(stateJson, localUserId);
            }

            // ── Opponent hand counts ────────────────────────────────────────
            gs.opponentHandCounts = ParseOpponentCounts(stateJson, localUserId);

            // ── Local player melds ──────────────────────────────────────────
            gs.localMelds = ParseMeldArray(stateJson, "myMelds");

            Debug.Log(
                $"[ServerStateParser] parsed status={gs.status} " +
                $"currentPlayer={gs.currentPlayerId} " +
                $"turnIndex={gs.currentTurnIndex} " +
                $"turnOrder={gs.turnOrder?.Length ?? 0} " +
                $"stock={gs.stockPileCount} " +
                $"discard={gs.discardPileCount} " +
                $"localHand={gs.localHand?.Length ?? 0} " +
                $"potAvail={gs.potAvailable}"
            );

            return gs;
        }
        private static Dictionary<string, MeldData[]> ParseTeamMelds(string json)
        {
            var result = new Dictionary<string, MeldData[]>();

            string obj = ExtractObjectString(json, "teamMelds");

            if (string.IsNullOrEmpty(obj))
                return result;

            // Expected:
            // "teamMelds": { "1": [ ... ], "2": [ ... ] }

            int pos = 1; // skip {
            while (pos < obj.Length - 1)
            {
                while (pos < obj.Length && obj[pos] != '"')
                    pos++;

                if (pos >= obj.Length - 1)
                    break;

                int keyStart = pos + 1;
                int keyEnd = obj.IndexOf('"', keyStart);

                if (keyEnd < 0)
                    break;

                string teamId = obj.Substring(keyStart, keyEnd - keyStart);

                int colon = obj.IndexOf(':', keyEnd);
                if (colon < 0)
                    break;

                int arrStart = colon + 1;
                while (arrStart < obj.Length && char.IsWhiteSpace(obj[arrStart]))
                    arrStart++;

                if (arrStart >= obj.Length || obj[arrStart] != '[')
                {
                    pos = colon + 1;
                    continue;
                }

                string arr = ExtractBrackets(obj, arrStart);

                if (!string.IsNullOrEmpty(arr))
                    result[teamId] = ParseMeldArrayFromArrayJson(arr);

                pos = arrStart + Math.Max(1, arr?.Length ?? 1);
            }

            return result;
        }
        private static LastMoveData ParseLastMove(string json)
        {
            string obj = ExtractObjectString(json, "lastMove");

            if (string.IsNullOrEmpty(obj))
                return null;

            var lm = new LastMoveData
            {
                type = ExtractString(obj, "type") ?? ExtractString(obj, "moveType") ?? ExtractString(obj, "move_type") ?? "",
                source = ExtractString(obj, "source") ?? "",
                playerId = ExtractString(obj, "playerId") ?? ExtractString(obj, "player_id") ?? "",
                teamId = ExtractString(obj, "teamId") ?? ExtractString(obj, "team_id") ?? "",

                cardId = ExtractString(obj, "cardId") ?? ExtractString(obj, "card_id") ?? "",
                drawnCardId = ExtractString(obj, "drawnCardId") ?? ExtractString(obj, "drawn_card_id") ?? "",
                discardedCardId = ExtractString(obj, "discardedCardId") ?? ExtractString(obj, "discarded_card_id") ?? "",
                meldId = ExtractString(obj, "meldId") ?? ExtractString(obj, "meld_id") ?? "",

                cardIds = ParseStringArraySafe(obj, "cardIds", "card_ids"),
                potAwarded = ParsePotAward(obj)
            };

            // Auto-play marker (server turn-timeout / AI). Accept a few likely keys.
            lm.isAuto =
                ExtractBool(obj, "isAuto") ||
                ExtractBool(obj, "auto") ||
                ExtractBool(obj, "isTimeout") ||
                ExtractBool(obj, "byTimeout") ||
                ExtractBool(obj, "autoPlayed");

            return lm;
        }

        private static PotAwardData ParsePotAward(string lastMoveObj)
        {
            string obj = ExtractObjectString(lastMoveObj, "potAwarded");

            if (string.IsNullOrEmpty(obj))
                return null;

            return new PotAwardData
            {
                playerId = ExtractString(obj, "playerId") ?? "",
                teamId = ExtractString(obj, "teamId") ?? ExtractString(obj, "team_id") ?? "",

                potIndex = ExtractInt(obj, "potIndex", ExtractInt(obj, "pot_index", -1)),
                cardCount = ExtractInt(obj, "cardCount", ExtractInt(obj, "card_count", 0)),

                cardIds = ParseStringArraySafe(obj, "cardIds", "card_ids")
            };
        }

        private static string[] ParseStringArraySafe(string json, params string[] keys)
        {
            if (keys == null || keys.Length == 0)
                return Array.Empty<string>();

            string arr = null;

            foreach (var key in keys)
            {
                if (string.IsNullOrEmpty(key))
                    continue;

                arr = ExtractArrayString(json, key);
                if (!string.IsNullOrEmpty(arr) && arr != "[]")
                    break;
            }

            if (string.IsNullOrEmpty(arr) || arr == "[]")
                return Array.Empty<string>();

            return ParseStringArray(arr).ToArray();
        }
        private static string ExtractObjectString(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key))
                return null;

            string pattern = KeyPattern(key);
            int idx = json.IndexOf(pattern, StringComparison.Ordinal);

            if (idx < 0)
                return null;

            int start = idx + pattern.Length;

            while (start < json.Length && char.IsWhiteSpace(json[start]))
                start++;

            if (start >= json.Length || json[start] != '{')
                return null;

            return ExtractBraces(json, start);
        }
        private static List<int> ParseIntArray(string arrJson)
        {
            var result = new List<int>();

            if (string.IsNullOrEmpty(arrJson))
                return result;

            string trimmed = arrJson.Trim();

            if (trimmed.StartsWith("["))
                trimmed = trimmed.Substring(1);

            if (trimmed.EndsWith("]"))
                trimmed = trimmed.Substring(0, trimmed.Length - 1);

            var parts = trimmed.Split(',');

            foreach (var part in parts)
            {
                if (int.TryParse(part.Trim(), out int value))
                    result.Add(value);
            }

            return result;
        }
        private static int ExtractInt(string json, string key, int fallback = 0)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key))
                return fallback;

            string pattern = KeyPattern(key);
            int idx = json.IndexOf(pattern, StringComparison.Ordinal);
            if (idx < 0) return fallback;

            int start = idx + pattern.Length;

            while (start < json.Length && char.IsWhiteSpace(json[start]))
                start++;

            int end = start;
            while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-'))
                end++;

            if (end <= start) return fallback;

            return int.TryParse(json.Substring(start, end - start), out int value)
                ? value
                : fallback;
        }

        // ── Helpers added for GET-format fields ───────────────────────────────

        /// <summary>Parses a single card object at "key": {…}.</summary>
        private static CardData ParseSingleCardField(string json, string key)
        {
            string kq = KeyPattern(key);
            int idx = json.IndexOf(kq, System.StringComparison.Ordinal);
            if (idx < 0) return null;
            int start = idx + kq.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            if (start >= json.Length || json[start] != '{') return null;
            return ParseCardData(ExtractBraces(json, start));
        }

        /// <summary>Parses an array of melds at "key": [{id, type, cards:[{card}]}].</summary>
        private static MeldData[] ParseMeldArray(string json, string key)
        {
            string arr = ExtractArrayString(json, key);

            if (string.IsNullOrEmpty(arr) || arr == "[]")
                return Array.Empty<MeldData>();

            return ParseMeldArrayFromArrayJson(arr);
        }

        private static MeldData[] ParseMeldArrayFromObject(string objJson, string key)
        {
            string arr = ExtractArrayString(objJson, key);

            if (string.IsNullOrEmpty(arr) || arr == "[]")
                return Array.Empty<MeldData>();

            return ParseMeldArrayFromArrayJson(arr);
        }

        private static MeldData[] ParseMeldArrayFromArrayJson(string arr)
        {
            var melds = new List<MeldData>();

            int pos = 1;

            while (pos < arr.Length - 1)
            {
                while (pos < arr.Length && arr[pos] != '{')
                    pos++;

                if (pos >= arr.Length - 1)
                    break;

                string meldObj = ExtractBraces(arr, pos);

                if (!string.IsNullOrEmpty(meldObj))
                {
                    var md = new MeldData
                    {
                        id = ExtractString(meldObj, "id") ?? "",

                        // IMPORTANT:
                        // Do NOT default missing type to SET.
                        // Empty type lets MultiplayerBridge infer using offline rules.
                        type = ExtractString(meldObj, "type") ?? "",

                        teamId = ExtractString(meldObj, "teamId") ?? "",
                        ownerPlayerId = ExtractString(meldObj, "ownerPlayerId") ?? "",

                        isClean =
                            ExtractBool(meldObj, "isClean") ||
                            ExtractBool(meldObj, "isNatural"),

                        isBuraco =
                            ExtractBool(meldObj, "isBuraco") ||
                            ExtractBool(meldObj, "isCanasta")
                    };

                    string cardsArr = ExtractArrayString(meldObj, "cards");

                    md.cards = !string.IsNullOrEmpty(cardsArr) && cardsArr != "[]"
                        ? ParseCardArray(cardsArr)
                        : Array.Empty<CardData>();

                    melds.Add(md);
                }

                pos += Math.Max(1, meldObj?.Length ?? 1);
            }

            return melds.ToArray();
        }

        /// <summary>Parses a card array at "key": [{…},…].</summary>
        private static CardData[] ParseCardArrayFromField(string json, string key)
        {
            string arr = ExtractArrayString(json, key);
            if (string.IsNullOrEmpty(arr) || arr == "[]") return null;
            return ParseCardArray(arr);
        }

        // ── Field extractors ──────────────────────────────────────────────────

        /// <summary>Extracts "state":{...} from move response wrapper.</summary>
        private static string ExtractNestedState(string json)
        {
            const string key = "\"state\":";
            int idx = json.IndexOf(key, System.StringComparison.Ordinal);
            if (idx < 0) return null;

            int start = idx + key.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            if (start >= json.Length || json[start] != '{') return null;

            return ExtractBraces(json, start);
        }

        private static string ExtractString(string json, string key)
        {
            string kq = KeyPattern(key);
            int idx = json.IndexOf(kq, System.StringComparison.Ordinal);
            if (idx < 0) return null;

            int start = idx + kq.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            if (start >= json.Length) return null;

            if (json[start] == '"')
            {
                start++;
                int end = json.IndexOf('"', start);
                return end < 0 ? null : json.Substring(start, end - start);
            }
            if (json[start] == 'n') return null; // null
            return null;
        }

        private static int ExtractInt(string json, string key)
        {
            string kq = KeyPattern(key);
            int idx = json.IndexOf(kq, System.StringComparison.Ordinal);
            if (idx < 0) return 0;

            int start = idx + kq.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            int end = start;
            while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-')) end++;
            return int.TryParse(json.Substring(start, end - start), out int val) ? val : 0;
        }

        /// <summary>Counts array elements by counting the number of '{' at depth 1.</summary>
        private static int CountJsonArray(string json, string key)
        {
            string kq = KeyPattern(key);
            int idx = json.IndexOf(kq, System.StringComparison.Ordinal);
            if (idx < 0) return 0;

            int start = idx + kq.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            if (start >= json.Length || json[start] != '[') return 0;

            string arr = ExtractBrackets(json, start);
            if (string.IsNullOrEmpty(arr) || arr == "[]") return 0;

            // Count direct children: each '{' or '[' that reaches depth 2 is one element.
            // depth=1 is the outer array itself; depth=2 is the first level of items inside it.
            int depth = 0; bool inStr = false; int count = 0;
            foreach (char c in arr)
            {
                if (c == '"') inStr = !inStr;
                if (inStr) continue;
                if (c == '[' || c == '{') { if (++depth == 2) count++; }
                else if (c == ']' || c == '}') depth--;
            }
            return count;
        }

        private static string ResolveCurrentPlayer(string stateJson, string fullDataJson)
        {
            // Move response wrapper may contain nextTurnPlayerId.
            string next = ExtractString(fullDataJson, "nextTurnPlayerId");

            if (!string.IsNullOrEmpty(next))
                return next;

            // Direct field from normal state.
            string current = ExtractString(stateJson, "currentPlayerId");

            if (!string.IsNullOrEmpty(current))
                return current;

            // Fallback: turnOrder[currentTurnIndex].
            string turnOrderJson = ExtractArrayString(stateJson, "turnOrder");
            int currentIdx = ExtractInt(stateJson, "currentTurnIndex", -1);

            if (!string.IsNullOrEmpty(turnOrderJson))
            {
                var ids = ParseStringArray(turnOrderJson);

                if (currentIdx >= 0 && currentIdx < ids.Count)
                    return ids[currentIdx];
            }

            return "";
        }

        private static PlayerGameState[] ParsePlayersArray(string json)
        {
            string kq = "\"players\":";
            int idx = json.IndexOf(kq, StringComparison.Ordinal);

            if (idx < 0)
                return Array.Empty<PlayerGameState>();

            int start = idx + kq.Length;

            while (start < json.Length && char.IsWhiteSpace(json[start]))
                start++;

            if (start >= json.Length || json[start] != '[')
                return Array.Empty<PlayerGameState>();

            string arrJson = ExtractBrackets(json, start);

            if (string.IsNullOrEmpty(arrJson))
                return Array.Empty<PlayerGameState>();

            var result = new List<PlayerGameState>();
            int pos = 1;

            while (pos < arrJson.Length - 1)
            {
                while (pos < arrJson.Length && arrJson[pos] != '{')
                    pos++;

                if (pos >= arrJson.Length - 1)
                    break;

                string obj = ExtractBraces(arrJson, pos);

                if (!string.IsNullOrEmpty(obj))
                {
                    var p = new PlayerGameState();

                    p.id = ExtractString(obj, "id") ?? "";
                    p.userId = ExtractString(obj, "userId") ?? "";
                    // Flat game:toss_result players carry only "playerId" (no id/userId).
                    // Populate the field so PlayerId resolves; do NOT alias it into
                    // id/userId — MultiplayerBridge relies on those being empty to detect
                    // a toss-shaped entry and fall back to seat-based local matching.
                    p.playerId = ExtractString(obj, "playerId") ?? "";

                    if (string.IsNullOrEmpty(p.id))
                        p.id = p.userId;

                    if (string.IsNullOrEmpty(p.userId))
                        p.userId = p.id;

                    p.username = ExtractString(obj, "username") ?? "";
                    p.seatIndex = ExtractInt(obj, "seatIndex", -1);

                    // Use this if teamId is string in your PlayerGameState.
                    p.teamId = ExtractString(obj, "teamId") ?? ExtractInt(obj, "teamId", 0).ToString();

                    p.handCount = ExtractInt(obj, "handCount", 0);
                    p.score = ExtractInt(obj, "score", 0);
                    p.roundScore = ExtractInt(obj, "roundScore", 0);
                    p.hasBuraco = ExtractBool(obj, "hasBuraco");
                    p.isConnected = ExtractBool(obj, "isConnected");
                    p.isAI = ExtractBool(obj, "isAI");

                    p.melds = ParseMeldArrayFromObject(obj, "melds");

                    // Do not parse players[i].hand into opponent visible cards.
                    // Local cards must come from myHand only.
                    result.Add(p);
                }

                pos += Math.Max(1, obj?.Length ?? 1);
            }

            return result.ToArray();
        }

        private static PlayerMatchScore[] ParsePlayerMatchScoreArray(string json, string key)
        {
            string arr = ExtractArrayString(json, key);

            if (string.IsNullOrEmpty(arr) || arr == "[]")
                return null;

            var result = new List<PlayerMatchScore>();
            int pos = 1;

            while (pos < arr.Length - 1)
            {
                while (pos < arr.Length && arr[pos] != '{')
                    pos++;

                if (pos >= arr.Length - 1)
                    break;

                string obj = ExtractBraces(arr, pos);

                if (!string.IsNullOrEmpty(obj))
                {
                    result.Add(new PlayerMatchScore
                    {
                        playerId =
                            ExtractString(obj, "playerId") ??
                            ExtractString(obj, "userId") ??
                            ExtractString(obj, "id") ??
                            "",
                        playerName =
                            ExtractString(obj, "playerName") ??
                            ExtractString(obj, "username") ??
                            ExtractString(obj, "name") ??
                            "",
                        result = ExtractString(obj, "result") ?? "DRAW",
                        boardScore = ExtractInt(obj, "boardScore", 0),
                        cleanBuraco = ExtractInt(obj, "cleanBuraco", 0),
                        semiCleanBuraco = ExtractInt(obj, "semiCleanBuraco", 0),
                        dirtyBuraco = ExtractInt(obj, "dirtyBuraco", 0),
                        potNotTaken = ExtractInt(obj, "potNotTaken", 0),
                        paidCards = ExtractInt(obj, "paidCards", 0),
                        finishBonus = ExtractInt(obj, "finishBonus", 0),
                        roundScore = ExtractInt(obj, "roundScore", 0),
                        matchScore = ExtractInt(obj, "matchScore", 0)
                    });
                }

                pos += Math.Max(1, obj?.Length ?? 1);
            }

            return result.Count > 0 ? result.ToArray() : null;
        }

        private static SeatMapEntry[] ParseSeatMap(string json)
        {
            string arr = ExtractArrayString(json, "seatMap");

            if (string.IsNullOrEmpty(arr) || arr == "[]")
                return Array.Empty<SeatMapEntry>();

            var result = new List<SeatMapEntry>();

            int pos = 1;
            while (pos < arr.Length - 1)
            {
                while (pos < arr.Length && arr[pos] != '{')
                    pos++;

                if (pos >= arr.Length - 1)
                    break;

                string obj = ExtractBraces(arr, pos);

                if (!string.IsNullOrEmpty(obj))
                {
                    result.Add(new SeatMapEntry
                    {
                        playerId = ExtractString(obj, "playerId") ?? ExtractString(obj, "id") ?? "",
                        userId = ExtractString(obj, "userId") ?? "",
                        username = ExtractString(obj, "username") ?? "",
                        seatIndex = ExtractInt(obj, "seatIndex", -1),
                        teamId = ExtractInt(obj, "teamId", 0)
                    });
                }

                pos += Math.Max(1, obj?.Length ?? 1);
            }

            return result.ToArray();
        }

        private static TossData ParseToss(string json)
        {
            string tossObj = ExtractObjectString(json, "toss");

            // FLAT format: the `game:toss_result` event carries the toss fields at
            // the TOP level ({ players, winnerPlayerId, winnerSeatIndex, isTie,
            // round }) instead of nested under "toss". Fall back to the top level
            // when there's no nested "toss" but the toss-only "isTie" marker is
            // present (so a normal state — which also has a top-level "players" —
            // is never misparsed as a toss).
            if (string.IsNullOrEmpty(tossObj))
            {
                if (json != null && json.Contains("\"isTie\""))
                    tossObj = json;
                else
                    return null;
            }

            var toss = new TossData
            {
                winnerPlayerId = ExtractString(tossObj, "winnerPlayerId") ?? "",
                winnerSeatIndex = ExtractInt(tossObj, "winnerSeatIndex", -1),
                reason = ExtractString(tossObj, "reason") ?? "",
                round = ExtractInt(tossObj, "round", 0),
                isTie = ExtractBool(tossObj, "isTie"),
                players = ParseTossPlayers(tossObj)
            };

            return toss;
        }

        private static TossPlayerData[] ParseTossPlayers(string tossObj)
        {
            string arr = ExtractArrayString(tossObj, "players");

            if (string.IsNullOrEmpty(arr) || arr == "[]")
                return Array.Empty<TossPlayerData>();

            var result = new List<TossPlayerData>();

            int pos = 1;
            while (pos < arr.Length - 1)
            {
                while (pos < arr.Length && arr[pos] != '{')
                    pos++;

                if (pos >= arr.Length - 1)
                    break;

                string obj = ExtractBraces(arr, pos);

                if (!string.IsNullOrEmpty(obj))
                {
                    result.Add(new TossPlayerData
                    {
                        playerId = ExtractString(obj, "playerId") ?? "",
                        seatIndex = ExtractInt(obj, "seatIndex", -1),
                        rankValue = ExtractInt(obj, "rankValue", 0),
                        card = ParseSingleCardField(obj, "card")
                    });
                }

                pos += Math.Max(1, obj?.Length ?? 1);
            }

            return result.ToArray();
        }


        private static CardData ParseLastDiscardCard(string json)
        {
            const string key = "\"discardPile\":";
            int idx = json.IndexOf(key, System.StringComparison.Ordinal);
            if (idx < 0) return null;

            int start = idx + key.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            if (start >= json.Length || json[start] != '[') return null;

            string arrJson = ExtractBrackets(json, start);
            if (string.IsNullOrEmpty(arrJson) || arrJson == "[]") return null;

            // The last element of the discard pile is the top card
            int lastBrace = arrJson.LastIndexOf('{');
            if (lastBrace < 0) return null;
            string cardJson = ExtractBraces(arrJson, lastBrace);
            return ParseCardData(cardJson);
        }

        private static CardData[] ParseHandForUser(string json, string userId)
        {
            const string handsKey = "\"hands\":";
            int handsIdx = json.IndexOf(handsKey, System.StringComparison.Ordinal);
            if (handsIdx < 0) return null;

            int handsStart = handsIdx + handsKey.Length;
            while (handsStart < json.Length && char.IsWhiteSpace(json[handsStart])) handsStart++;
            if (handsStart >= json.Length || json[handsStart] != '{') return null;

            string handsJson = ExtractBraces(json, handsStart);
            if (string.IsNullOrEmpty(handsJson)) return null;

            // Find "userId":[ inside the hands object
            string userKey = $"\"{userId}\":";
            int userIdx = handsJson.IndexOf(userKey, System.StringComparison.Ordinal);
            if (userIdx < 0) return null;

            int arrStart = userIdx + userKey.Length;
            while (arrStart < handsJson.Length && char.IsWhiteSpace(handsJson[arrStart])) arrStart++;
            if (arrStart >= handsJson.Length || handsJson[arrStart] != '[') return null;

            string arrJson = ExtractBrackets(handsJson, arrStart);
            return ParseCardArray(arrJson);
        }

        private static Dictionary<string, int> ParseOpponentCounts(string json, string localUserId)
        {
            var counts = new Dictionary<string, int>();
            const string handsKey = "\"hands\":";
            int handsIdx = json.IndexOf(handsKey, System.StringComparison.Ordinal);
            if (handsIdx < 0) return counts;

            int handsStart = handsIdx + handsKey.Length;
            while (handsStart < json.Length && char.IsWhiteSpace(json[handsStart])) handsStart++;
            if (handsStart >= json.Length || json[handsStart] != '{') return counts;

            string handsJson = ExtractBraces(json, handsStart);
            if (string.IsNullOrEmpty(handsJson)) return counts;

            // Find all userId keys in the hands object
            int pos = 1;
            while (pos < handsJson.Length)
            {
                int qStart = handsJson.IndexOf('"', pos);
                if (qStart < 0) break;
                int qEnd = handsJson.IndexOf('"', qStart + 1);
                if (qEnd < 0) break;

                string uid = handsJson.Substring(qStart + 1, qEnd - qStart - 1);
                pos = qEnd + 1;

                // Skip the colon
                while (pos < handsJson.Length && handsJson[pos] != '[' && handsJson[pos] != '{') pos++;
                if (pos >= handsJson.Length || handsJson[pos] != '[') continue;

                string arr = ExtractBrackets(handsJson, pos);
                if (!string.IsNullOrEmpty(arr) && uid != localUserId)
                {
                    counts[uid] = CountJsonArray("{\"x\":" + arr + "}", "x");
                }
                pos += arr?.Length ?? 1;
            }
            return counts;
        }

        private static CardData ParseCardData(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var cd = new CardData();
            cd.id = ExtractString(json, "id") ?? "";
            cd.suit = ExtractString(json, "suit") ?? "";
            cd.rank = ExtractString(json, "rank") ?? "";
            cd.isWild = ExtractBool(json, "isWild");
            cd.isJoker = cd.suit == "JOKER" || cd.rank == "JOKER";
            return cd;
        }

        private static CardData[] ParseCardArray(string arrJson)
        {
            if (string.IsNullOrEmpty(arrJson) || arrJson == "[]")
                return System.Array.Empty<CardData>();

            var cards = new List<CardData>();
            int pos = 1;
            while (pos < arrJson.Length - 1)
            {
                while (pos < arrJson.Length && arrJson[pos] != '{') pos++;
                if (pos >= arrJson.Length - 1) break;
                string obj = ExtractBraces(arrJson, pos);
                if (!string.IsNullOrEmpty(obj)) cards.Add(ParseCardData(obj));
                pos += System.Math.Max(1, obj?.Length ?? 1);
            }
            return cards.ToArray();
        }

        private static List<string> ParseStringArray(string arrJson)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(arrJson)) return result;
            int pos = 0;
            while (pos < arrJson.Length)
            {
                int q1 = arrJson.IndexOf('"', pos);
                if (q1 < 0) break;
                int q2 = arrJson.IndexOf('"', q1 + 1);
                if (q2 < 0) break;
                result.Add(arrJson.Substring(q1 + 1, q2 - q1 - 1));
                pos = q2 + 1;
            }
            return result;
        }

        private static bool ExtractBool(string json, string key)
        {
            string kq = KeyPattern(key);
            int idx = json.IndexOf(kq, System.StringComparison.Ordinal);
            if (idx < 0) return false;
            int start = idx + kq.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            return start < json.Length && json[start] == 't';
        }

        private static string ExtractArrayString(string json, string key)
        {
            string kq = KeyPattern(key);
            int idx = json.IndexOf(kq, System.StringComparison.Ordinal);
            if (idx < 0) return null;
            int start = idx + kq.Length;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            return start < json.Length && json[start] == '[' ? ExtractBrackets(json, start) : null;
        }

        // ── Bracket extractors ────────────────────────────────────────────────

        private static string ExtractBraces(string json, int start)
            => ExtractBalanced(json, start, '{', '}');

        private static string ExtractBrackets(string json, int start)
            => ExtractBalanced(json, start, '[', ']');

        private static string ExtractBalanced(string json, int start, char open, char close)
        {
            if (start < 0 || start >= json.Length || json[start] != open) return null;
            int depth = 0; bool inStr = false;
            for (int i = start; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '"' && (i == 0 || json[i - 1] != '\\')) inStr = !inStr;
                if (inStr) continue;
                if (c == open) depth++;
                else if (c == close) { depth--; if (depth == 0) return json.Substring(start, i - start + 1); }
            }
            return null;
        }
    }
}
