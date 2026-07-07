using System;
using System.Collections;
using Game.Models;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace Game.UI
{
    public class LobbySeatButton : MonoBehaviour
    {
        [Header("Button")]
        public Button Button;

        [Header("Occupied Seat UI")]
        public TMPro.TMP_Text PlayerNameText;
        public Image ProfileImage;
        public GameObject OccupiedBg;

        [Header("Optional")]
        public GameObject MySeatMarker;

        private Room _room;
        private int _serverSeatIndex;
        private Action<Room, int> _onClick;

        private Coroutine _avatarRoutine;
        private int _avatarVersion;
        private Sprite _defaultProfileSprite;

        // The URL currently shown by THIS seat's ProfileImage. If a refresh
        // tries to apply the same URL, we short-circuit and avoid touching the
        // image at all — that alone removes a huge amount of per-refresh work.
        private string _currentAvatarUrl;

        // Process-wide cache: avatar URL → Sprite. Without this, every lobby
        // refresh (every ~5 s) re-downloads the same avatars and creates a
        // fresh Texture2D + Sprite each time. Native Unity objects aren't
        // freed by GC, so memory grew unbounded and the lobby became
        // unresponsive after a few minutes. Bounded so a long session can't
        // grow indefinitely. Past the limit we just stop caching new entries
        // (still no leak — old refreshes hit the cache hot path).
        private static readonly System.Collections.Generic.Dictionary<string, Sprite> s_avatarCache =
            new System.Collections.Generic.Dictionary<string, Sprite>();

        private const int MaxAvatarCacheEntries = 128;

        private void Awake()
        {
            if (ProfileImage != null)
                _defaultProfileSprite = ProfileImage.sprite;
        }

        public void Setup(
            Room room,
            int serverSeatIndex,
            RoomSeat seat,
            Action<Room, int> onClick,
            string displaySeatName = null)
        {
            _room = room;
            _serverSeatIndex = serverSeatIndex;
            _onClick = onClick;

            _avatarVersion++;

            bool occupied = seat != null && seat.IsOccupied;
            bool mine = IsMySeat(seat);
            bool joinable = IsJoinableRoom(room);

            if (occupied)
                ShowOccupiedSeat(seat, mine);
            else
                HideOccupiedSeat();

            if (Button != null)
            {
                Button.onClick.RemoveAllListeners();

                // Empty seats can be clicked.
                // Own occupied seat can also be clicked safely.
                // Other occupied seats cannot be clicked.
                Button.interactable = joinable && (!occupied || mine);

                Button.onClick.AddListener(() =>
                {
                    _onClick?.Invoke(_room, _serverSeatIndex);
                });
            }
        }

        private void ShowOccupiedSeat(RoomSeat seat, bool mine)
        {
            if (OccupiedBg != null)
                OccupiedBg.SetActive(true);

            if (PlayerNameText != null)
            {
                PlayerNameText.gameObject.SetActive(true);
                PlayerNameText.text =  GetSeatPlayerName(seat);
            }

            if (MySeatMarker != null)
                MySeatMarker.SetActive(mine);

            if (ProfileImage != null)
                ProfileImage.gameObject.SetActive(true);

            ApplyAvatarUrl(GetSeatAvatarUrl(seat));
        }

        private void HideOccupiedSeat()
        {
            if (_avatarRoutine != null)
            {
                StopCoroutine(_avatarRoutine);
                _avatarRoutine = null;
            }

            // Clear so a re-occupied seat re-applies via cache.
            _currentAvatarUrl = null;

            if (OccupiedBg != null)
                OccupiedBg.SetActive(false);

            if (PlayerNameText != null)
            {
                PlayerNameText.text = "";
                PlayerNameText.gameObject.SetActive(false);
            }

            if (ProfileImage != null)
            {
                if (_defaultProfileSprite != null)
                    ProfileImage.sprite = _defaultProfileSprite;

                ProfileImage.gameObject.SetActive(false);
            }

            if (MySeatMarker != null)
                MySeatMarker.SetActive(false);
        }

        // Routes an avatar URL through the URL→Sprite cache. Hits avoid both
        // the network call AND the texture/sprite allocation; same-URL refreshes
        // are a complete no-op (this is the key fix for the lobby slowdown).
        private void ApplyAvatarUrl(string avatarUrl)
        {
            if (ProfileImage == null)
                return;

            // No avatar — reset to the placeholder once.
            if (string.IsNullOrEmpty(avatarUrl))
            {
                _currentAvatarUrl = null;
                if (_defaultProfileSprite != null)
                    ProfileImage.sprite = _defaultProfileSprite;
                return;
            }

            // Same URL already applied → nothing to do.
            if (avatarUrl == _currentAvatarUrl && ProfileImage.sprite != null)
                return;

            // Cache hit → set the sprite directly, no download, no allocation.
            if (s_avatarCache.TryGetValue(avatarUrl, out var cached) && cached != null)
            {
                ProfileImage.sprite = cached;
                _currentAvatarUrl = avatarUrl;
                return;
            }

            // Cold path: show the placeholder while we fetch this URL for the
            // first time (and cache it on success).
            if (_defaultProfileSprite != null)
                ProfileImage.sprite = _defaultProfileSprite;
            _currentAvatarUrl = null;

            if (_avatarRoutine != null)
                StopCoroutine(_avatarRoutine);

            int version = _avatarVersion;
            _avatarRoutine = StartCoroutine(LoadAvatar(avatarUrl, version));
        }

        private IEnumerator LoadAvatar(string avatarUrl, int version)
        {
            using (UnityWebRequest req = UnityWebRequestTexture.GetTexture(avatarUrl))
            {
                yield return req.SendWebRequest();

                if (version != _avatarVersion)
                    yield break;

                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[LobbySeatButton] Avatar load failed: {req.error}");
                    yield break;
                }

                Texture2D tex = DownloadHandlerTexture.GetContent(req);

                if (tex == null)
                    yield break;

                Sprite avatarSprite = Sprite.Create(
                    tex,
                    new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f)
                );

                // Cache so future seats with the same URL (and future refreshes
                // of THIS seat) skip the download + allocation entirely.
                if (s_avatarCache.Count < MaxAvatarCacheEntries)
                    s_avatarCache[avatarUrl] = avatarSprite;

                if (ProfileImage != null)
                {
                    ProfileImage.sprite = avatarSprite;
                    _currentAvatarUrl = avatarUrl;
                }
            }
        }

        private string GetSeatPlayerName(RoomSeat seat)
        {
            if (seat == null)
                return "Player";

            if (!string.IsNullOrEmpty(seat.username))
                return seat.username;

            return "Player";
        }

        private string GetSeatAvatarUrl(RoomSeat seat)
        {
            if (seat == null)
                return null;

            if (!string.IsNullOrEmpty(seat.avatarUrl))
                return seat.avatarUrl;

            if (!string.IsNullOrEmpty(seat.profilePicUrl))
                return seat.profilePicUrl;

            if (!string.IsNullOrEmpty(seat.photoUrl))
                return seat.photoUrl;

            return null;
        }

        private bool IsMySeat(RoomSeat seat)
        {
            if (seat == null || !seat.IsOccupied)
                return false;

            string myUserId = GetLocalUserId();

            if (string.IsNullOrEmpty(myUserId))
                return false;

            return seat.userId == myUserId || seat.playerId == myUserId;
        }

        private bool IsJoinableRoom(Room room)
        {
            if (room == null)
                return false;

            return room.status == "EMPTY" || room.status == "WAITING";
        }

        private string GetLocalUserId()
        {
            if (Auth.AuthManager.Instance != null &&
                Auth.AuthManager.Instance.CurrentUser != null)
                return Auth.AuthManager.Instance.CurrentUser.id;

            return null;
        }
    }
}