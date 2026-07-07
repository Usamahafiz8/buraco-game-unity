using Game.Models;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI
{
    public class LobbyTableCard : MonoBehaviour
    {
        public TMPro.TMP_Text TitleText;
        public TMPro.TMP_Text StatusText;
        public TMPro.TMP_Text PlayersText;
        public TMPro.TMP_Text EntryFeeText;
        public TMPro.TMP_Text TurnDurationText;

        [Header("Match Format")]
        // Shows the match length: "One Hand" (single round) when targetScore is 0,
        // otherwise the target points, e.g. "2500 Points". Wire the label that was
        // previously hard-coded to "One Hand".
        public TMPro.TMP_Text MatchFormatText;

        [Header("Rule / Mode / Players line (combined)")]
        // Optional. Shows e.g. "Professional - Indirect - 1v1" (or "Classic - 2v2").
        // If you wire a TMP text here it's used as a dedicated descriptor line;
        // if left empty AND none of the separate labels below are wired, the
        // descriptor is appended under the title instead so the rule, mode and
        // players are always visible even on "Table of X" cards.
        public TMPro.TMP_Text InfoText;

        [Header("Separate labels (optional)")]
        // Always shows the rule: "Classic" or "Professional".
        public TMPro.TMP_Text RuleText;
        // Direct / Indirect — Professional only. Hidden entirely for Classic
        // tables (Classic has no end mode), per the rules.
        public TMPro.TMP_Text EndModeText;
        // Players: "1v1" or "2v2".
        public TMPro.TMP_Text VariantText;

        [Header("Makart (Professional only)")]
        // Wire a TMP text on the card to this slot. It shows "Makart" for
        // Professional rooms and is hidden entirely for Classic rooms.
        // Makart is a Professional-only Buraco rule (RulesConfig.MakartOption
        // is only ever consulted on the GameVersion.Professional branch in
        // GameManager.TakeDiscardPile), so the label is meaningless on a
        // Classic card.
        public TMPro.TMP_Text MakartText;

        [Header("Seat Buttons")]
        public LobbySeatButton[] SeatButtons; // 0 bottom, 1 right, 2 top, 3 left

        [Header("1v1 Seat Mode")]
        public bool OneVsOneUsesSeatOneAndThree = false;

        [Header("Debug")]
        [Tooltip("Logs what RuleText / EndModeText receive each refresh, so you can see whether the labels are wired and what room.mode / room.endMode the server returned.")]
        public bool LogLabelDebug = false;

        [Header("Actions")]
        public Button LeaveButton;

        private Room _room;
        private TableLobbyUI _owner;

        public void Populate(Room room, TableLobbyUI owner)
        {
            _room = room;
            _owner = owner;

            EnsureSeatButtons();

            string mode = room.mode ?? "";
            string variant = room.variant ?? "";

            if (LogLabelDebug)
                Debug.Log(
                    $"[LobbyTableCard] Populate id={room.id} mode='{room.mode}' " +
                    $"endMode='{room.endMode}' makart={room.makart} variant='{room.variant}' | " +
                    $"RuleText={(RuleText != null ? "WIRED" : "NULL")} " +
                    $"EndModeText={(EndModeText != null ? "WIRED" : "NULL")} " +
                    $"MakartText={(MakartText != null ? "WIRED" : "NULL")} " +
                    $"VariantText={(VariantText != null ? "WIRED" : "NULL")}"
                );

            // Separate labels (preferred): rule, end mode (Direct/Indirect) and
            // players, each shown/hidden per the rules. MakartText is applied
            // further below via ApplyMakartText.
            ApplyRuleText(room);
            ApplyEndModeText(room);
            ApplyVariantText(room);

            // Combined fallback descriptor, e.g. "Professional - Indirect - 1v1".
            string descriptor = BuildTableDescriptor(room);

            bool hasSeparateLabels =
                RuleText != null || EndModeText != null ||
                VariantText != null || InfoText != null;

            if (InfoText != null)
                InfoText.text = descriptor;

            if (TitleText != null)
            {
                // Only append the combined descriptor under the title when NO
                // dedicated label slots are wired — otherwise it would duplicate
                // what RuleText / EndModeText / VariantText already show.
                if (!hasSeparateLabels && !string.IsNullOrEmpty(descriptor))
                    TitleText.text = $"{GetDisplayTitle(room)}\n{descriptor}";
                else
                    TitleText.text = GetDisplayTitle(room);
            }

            if (StatusText != null)
                StatusText.text = PrettyStatus(room.status);

            if (PlayersText != null)
                PlayersText.text = $"{GetOccupiedSeatCount(room)}/{room.maxPlayers}";

            if (EntryFeeText != null)
                EntryFeeText.text = room.entryFeeCoins > 0 ? $"{room.entryFeeCoins} coins" : "Free";

            if (TurnDurationText != null)
                TurnDurationText.text = $"{room.turnDuration}s";

            if (MatchFormatText != null)
                MatchFormatText.text = PrettyMatchFormat(room);

            ApplyMakartText(room);

            RefreshSeatButtons(room);

            if (LeaveButton != null)
            {
                LeaveButton.onClick.RemoveAllListeners();

                bool currentRoom =
                    Game.Managers.RoomManager.Instance != null &&
                    Game.Managers.RoomManager.Instance.CurrentRoom != null &&
                    Game.Managers.RoomManager.Instance.CurrentRoom.id == room.id;

                LeaveButton.gameObject.SetActive(currentRoom);
                LeaveButton.interactable = currentRoom && IsJoinableRoom(room);
                LeaveButton.onClick.AddListener(() => _owner.LeaveCurrentTable());
            }
        }
        private string GetDisplayTitle(Room room)
        {
            if (room == null)
                return "Table";

            string ownerName = GetTableOwnerName(room);

            if (!string.IsNullOrEmpty(ownerName))
                return $"Table of {ownerName}";

            string mode = room.mode ?? "";
            string variant = room.variant ?? "";

            if (!string.IsNullOrEmpty(room.tableLabel))
                return room.tableLabel;

            return $"{PrettyMode(mode)} {PrettyVariant(variant)}";
        }

        private string GetTableOwnerName(Room room)
        {
            if (room == null)
                return null;

            // Preferred backend field.
            if (!string.IsNullOrEmpty(room.tableOwnerUsername))
                return room.tableOwnerUsername;

            // Fallback 1: find hostId in seatList.
            if (!string.IsNullOrEmpty(room.hostId) && room.seatList != null)
            {
                foreach (var seat in room.seatList)
                {
                    if (seat == null)
                        continue;

                    if (!seat.isConnected)
                        continue;

                    bool isHost =
                        seat.userId == room.hostId ||
                        seat.playerId == room.hostId;

                    if (isHost && !string.IsNullOrEmpty(seat.username))
                        return seat.username;
                }
            }

            // Fallback 2: use first connected occupied seat.
            // This is not perfect join-order logic, but prevents empty title.
            if (room.seatList != null)
            {
                RoomSeat bestSeat = null;

                foreach (var seat in room.seatList)
                {
                    if (seat == null)
                        continue;

                    if (!seat.isConnected)
                        continue;

                    bool occupied =
                        !string.IsNullOrEmpty(seat.userId) ||
                        !string.IsNullOrEmpty(seat.playerId);

                    if (!occupied)
                        continue;

                    if (bestSeat == null || seat.seatIndex < bestSeat.seatIndex)
                        bestSeat = seat;
                }

                if (bestSeat != null && !string.IsNullOrEmpty(bestSeat.username))
                    return bestSeat.username;
            }

            return null;
        }
        private void RefreshSeatButtons(Room room)
        {
            if (SeatButtons == null)
                return;

            for (int i = 0; i < SeatButtons.Length; i++)
            {
                if (SeatButtons[i] != null)
                    SeatButtons[i].gameObject.SetActive(false);
            }

            if (room == null)
                return;

            if (room.variant == "TWO_VS_TWO")
            {
                SetupSeatButton(0, 0, "Bottom\nTeam 1");
                SetupSeatButton(1, 1, "Right\nTeam 2");
                SetupSeatButton(2, 2, "Top\nTeam 1");
                SetupSeatButton(3, 3, "Left\nTeam 2");
                return;
            }

            if (room.variant == "ONE_VS_ONE")
            {
                int leftServerSeat = OneVsOneUsesSeatOneAndThree ? 3 : 0;
                int rightServerSeat = 1;

                // Visual left = element 3
                // Visual right = element 1
                SetupSeatButton(3, leftServerSeat, "Left Seat");
                SetupSeatButton(1, rightServerSeat, "Right Seat");
            }
        }

        private void SetupSeatButton(int visualButtonIndex, int serverSeatIndex, string displayName)
        {
            if (SeatButtons == null)
                return;

            if (visualButtonIndex < 0 || visualButtonIndex >= SeatButtons.Length)
                return;

            var button = SeatButtons[visualButtonIndex];

            if (button == null)
                return;

            button.gameObject.SetActive(true);

            RoomSeat seat = FindSeat(_room, serverSeatIndex);
            button.Setup(_room, serverSeatIndex, seat, OnSeatClicked, displayName);
        }

        private void EnsureSeatButtons()
        {
            if (SeatButtons != null && SeatButtons.Length >= 4)
                return;

            SeatButtons = GetComponentsInChildren<LobbySeatButton>(true);

            if (SeatButtons == null || SeatButtons.Length < 4)
            {
                Debug.LogError(
                    "[LobbyTableCard] Prefab must contain 4 LobbySeatButton children assigned as index 0,1,2,3."
                );
            }
        }

        private void OnSeatClicked(Room room, int serverSeatIndex)
        {
            _owner.JoinSeat(room, serverSeatIndex);
        }

        private RoomSeat FindSeat(Room room, int serverSeatIndex)
        {
            if (room == null)
                return null;

            if (room.seatList != null)
            {
                foreach (var s in room.seatList)
                {
                    if (s != null && s.seatIndex == serverSeatIndex)
                        return s;
                }
            }

            if (room.players != null)
            {
                foreach (var p in room.players)
                {
                    if (p != null && p.seatIndex == serverSeatIndex)
                    {
                        return new RoomSeat
                        {
                            userId = p.id,
                            playerId = p.id,
                            username = p.username,
                            avatarUrl = p.avatarUrl,
                            profilePicUrl = p.profilePicUrl,
                            photoUrl = p.photoUrl,
                            seatIndex = p.seatIndex,

                            // string to string
                            teamId = p.teamId,

                            isConnected = p.isConnected
                        };
                    }
                }
            }

            return null;
        }

        private int GetOccupiedSeatCount(Room room)
        {
            if (room == null)
                return 0;

            if (room.seatList == null)
                return Mathf.Max(0, room.currentPlayers);

            int count = 0;

            foreach (var seat in room.seatList)
            {
                if (seat == null)
                    continue;

                if (!string.IsNullOrEmpty(seat.userId) ||
                    !string.IsNullOrEmpty(seat.playerId))
                {
                    count++;
                }
            }

            return count;
        }

        private bool IsJoinableRoom(Room room)
        {
            if (room == null)
                return false;

            return room.status == "EMPTY" || room.status == "WAITING";
        }

        // Makart is a Professional-only option. Professional tables ALWAYS show
        // the Makart status (On / Off). Classic tables have no Makart option, so
        // the label is hidden entirely.
        private void ApplyMakartText(Room room)
        {
            if (MakartText == null)
                return;

            bool isProfessional = room != null &&
                                  !string.IsNullOrEmpty(room.mode) &&
                                  room.mode.Trim().ToUpperInvariant() == "PROFESSIONAL";

            var go = MakartText.gameObject;
            if (go.activeSelf != isProfessional)
                go.SetActive(isProfessional);

            if (isProfessional)
                MakartText.text = room.makart ? "Makart: On" : "Makart: Off";
        }

        // Builds the "rule · mode · players" descriptor for the card, e.g.
        //   "Professional · Indirect · 1v1"  or  "Classic · 2v2".
        // The Direct/Indirect part is Professional-only and is omitted otherwise.
        private string BuildTableDescriptor(Room room)
        {
            if (room == null)
                return "";

            string rule = PrettyMode(room.mode);          // Professional / Classic
            string variant = PrettyVariant(room.variant); // 1v1 / 2v2
            string endMode = PrettyEndMode(room);         // Direct / Indirect / ""

            if (!string.IsNullOrEmpty(endMode))
                return $"{rule} - {endMode} - {variant}";

            return $"{rule} - {variant}";
        }

        // Direct / Indirect only applies to Professional tables. Returns "" for
        // Classic tables or when the server didn't provide an end mode.
        private string PrettyEndMode(Room room)
        {
            if (room == null)
                return "";

            bool isProfessional =
                !string.IsNullOrEmpty(room.mode) &&
                room.mode.Trim().ToUpperInvariant() == "PROFESSIONAL";

            if (!isProfessional)
                return "";

            string em = (room.endMode ?? "").Trim().ToUpperInvariant();

            return em switch
            {
                "DIRECT" => "Direct",
                "INDIRECT" => "Indirect",
                _ => ""
            };
        }

        // Rule label: always "Classic" or "Professional".
        private void ApplyRuleText(Room room)
        {
            if (RuleText == null)
                return;

            // Force-active in case the label's GameObject was left disabled in
            // the prefab — otherwise setting .text would have no visible effect.
            if (!RuleText.gameObject.activeSelf)
                RuleText.gameObject.SetActive(true);

            RuleText.text = PrettyMode(room?.mode ?? "");
        }

        // Direct / Indirect label. Shown ONLY for Professional tables (Classic
        // has no end mode), and hidden entirely otherwise.
        private void ApplyEndModeText(Room room)
        {
            if (EndModeText == null)
                return;

            string em = PrettyEndMode(room); // "" for Classic / unknown
            bool show = !string.IsNullOrEmpty(em);

            if (EndModeText.gameObject.activeSelf != show)
                EndModeText.gameObject.SetActive(show);

            if (show)
                EndModeText.text = em;
        }

        // Players label: "1v1" or "2v2".
        private void ApplyVariantText(Room room)
        {
            if (VariantText == null)
                return;

            if (!VariantText.gameObject.activeSelf)
                VariantText.gameObject.SetActive(true);

            VariantText.text = PrettyVariant(room?.variant ?? "");
        }

        // "One Hand" for a single-round table (targetScore == 0), otherwise the
        // target points, e.g. "2500 Points".
        private string PrettyMatchFormat(Room room)
        {
            if (room == null || room.targetScore <= 0)
                return "One Hand";

            return $"{room.targetScore} Points";
        }

        private string PrettyMode(string mode)
        {
            return mode == "PROFESSIONAL" ? "Professional" : "Classic";
        }

        private string PrettyVariant(string variant)
        {
            return variant == "TWO_VS_TWO" ? "2v2" : "1v1";
        }

        private string PrettyStatus(string status)
        {
            return status switch
            {
                "EMPTY" => "Open",
                "WAITING" => "Waiting",
                "FULL" => "Full",
                "READY" => "Ready",
                "STARTING" => "Starting",
                "IN_PROGRESS" => "In Progress",
                _ => status
            };
        }
    }
}