using System;
using System.Text;
using Auth.Models;
using UnityEngine;

namespace Auth
{
    public class SessionManager
    {
        private const string TokenKey = "auth_token";
        private const string RefreshTokenKey = "auth_refresh_token";
        private const string UserIdKey = "user_id";
        private const string UsernameKey = "user_username";
        private const string UserEmailKey = "user_email";
        private const string UserCoinsKey = "user_coins";
        private const string UserDiamondsKey = "user_diamonds";
        private const string UserLivesKey = "user_lives";

        // ── "Remember me" credentials ─────────────────────────────────────────
        // Stored INDEPENDENTLY of the session so they survive logout / token
        // expiry — the whole point is to pre-fill the login form next time. They
        // are cleared only when the user logs in with "remember me" turned off.
        private const string RememberMeKey = "remember_me_enabled";
        private const string RememberedIdKey = "remembered_login_id";
        private const string RememberedPwKey = "remembered_login_pw";
        private const string CredObfuscationKey = "remembered_cred_key";

        private string _cachedToken;

        public bool IsLoggedIn => !string.IsNullOrEmpty(GetToken());

        public string GetToken()
        {
            // On expiry return null but DO NOT clear the session — keep the stored
            // refresh token (and user) so AuthManager can silently refresh the access
            // token instead of stranding the player on an empty screen after a long
            // match. The session is cleared only on explicit logout / HandleAuthExpired.
            if (!string.IsNullOrEmpty(_cachedToken))
            {
                if (IsJwtExpired(_cachedToken))
                    return null;

                return _cachedToken;
            }

            _cachedToken = PlayerPrefs.GetString(TokenKey, null);

            if (string.IsNullOrEmpty(_cachedToken))
                return null;

            if (IsJwtExpired(_cachedToken))
                return null;

            return _cachedToken;
        }

        public string GetRefreshToken()
        {
            return PlayerPrefs.GetString(RefreshTokenKey, null);
        }

        public UserData GetUser()
        {
            var id = PlayerPrefs.GetString(UserIdKey, null);

            if (string.IsNullOrEmpty(id))
                return null;

            return new UserData
            {
                id = id,
                username = PlayerPrefs.GetString(UsernameKey, null),
                email = PlayerPrefs.GetString(UserEmailKey, null),
                coins = PlayerPrefs.GetInt(UserCoinsKey, 0),
                diamonds = PlayerPrefs.GetInt(UserDiamondsKey, 0),
                lives = PlayerPrefs.GetInt(UserLivesKey, 5)
            };
        }

        public void SaveSession(string token, UserData user, string refreshToken = null)
        {
            _cachedToken = token;
            PlayerPrefs.SetString(TokenKey, token ?? string.Empty);

            if (!string.IsNullOrEmpty(refreshToken))
                PlayerPrefs.SetString(RefreshTokenKey, refreshToken);

            if (user != null)
            {
                PlayerPrefs.SetString(UserIdKey, user.id ?? string.Empty);
                PlayerPrefs.SetString(UsernameKey, user.username ?? string.Empty);
                PlayerPrefs.SetString(UserEmailKey, user.email ?? string.Empty);
                PlayerPrefs.SetInt(UserCoinsKey, user.coins);
                PlayerPrefs.SetInt(UserDiamondsKey, user.diamonds);
                PlayerPrefs.SetInt(UserLivesKey, user.lives);
            }

            PlayerPrefs.Save();

            // Debug.Log(
            //     $"[SessionManager] Session saved — user={user?.username} " +
            //     $"token length={token?.Length}"
            // );
        }

        public void ClearSession()
        {
            _cachedToken = null;

            PlayerPrefs.DeleteKey(TokenKey);
            PlayerPrefs.DeleteKey(RefreshTokenKey);
            PlayerPrefs.DeleteKey(UserIdKey);
            PlayerPrefs.DeleteKey(UsernameKey);
            PlayerPrefs.DeleteKey(UserEmailKey);
            PlayerPrefs.DeleteKey(UserCoinsKey);
            PlayerPrefs.DeleteKey(UserDiamondsKey);
            PlayerPrefs.DeleteKey(UserLivesKey);

            PlayerPrefs.Save();

            Debug.Log("[SessionManager] Session cleared");
        }

        // ── "Remember me" credentials ─────────────────────────────────────────
        // These are deliberately NOT touched by ClearSession()/logout so the
        // login form can be pre-filled after the user logs out or the token
        // expires. Use ClearCredentials() to forget them.

        // Default ON: credentials are remembered unless the user opts out.
        public bool RememberMeEnabled => PlayerPrefs.GetInt(RememberMeKey, 1) == 1;

        public bool HasRememberedCredentials()
            => !string.IsNullOrEmpty(PlayerPrefs.GetString(RememberedIdKey, string.Empty));

        public string GetRememberedIdentifier()
            => PlayerPrefs.GetString(RememberedIdKey, string.Empty);

        public string GetRememberedPassword()
            => DeobfuscatePassword(PlayerPrefs.GetString(RememberedPwKey, string.Empty));

        public void SaveCredentials(string identifier, string password)
        {
            PlayerPrefs.SetInt(RememberMeKey, 1);
            PlayerPrefs.SetString(RememberedIdKey, identifier ?? string.Empty);
            PlayerPrefs.SetString(RememberedPwKey, ObfuscatePassword(password ?? string.Empty));
            PlayerPrefs.Save();
        }

        public void ClearCredentials()
        {
            PlayerPrefs.SetInt(RememberMeKey, 0);
            PlayerPrefs.DeleteKey(RememberedIdKey);
            PlayerPrefs.DeleteKey(RememberedPwKey);
            PlayerPrefs.Save();
        }

        // NOTE: This is light OBFUSCATION, not strong encryption. The key is
        // stored on the same device beside the data, so anyone with file access
        // (rooted device / local backup) can recover the password. It only keeps
        // the password out of plain sight — no literal text in the prefs file or
        // cloud backups. For real security, persist ONLY the refresh token and
        // re-authenticate with it instead of the raw password.
        private string ObfuscatePassword(string plain)
        {
            if (string.IsNullOrEmpty(plain))
                return string.Empty;

            byte[] key = GetOrCreateObfuscationKey();
            byte[] data = Encoding.UTF8.GetBytes(plain);

            for (int i = 0; i < data.Length; i++)
                data[i] ^= key[i % key.Length];

            return Convert.ToBase64String(data);
        }

        private string DeobfuscatePassword(string stored)
        {
            if (string.IsNullOrEmpty(stored))
                return string.Empty;

            try
            {
                byte[] key = GetOrCreateObfuscationKey();
                byte[] data = Convert.FromBase64String(stored);

                for (int i = 0; i < data.Length; i++)
                    data[i] ^= key[i % key.Length];

                return Encoding.UTF8.GetString(data);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SessionManager] Failed to decode remembered password: {ex.Message}");
                return string.Empty;
            }
        }

        // A per-install random key (persisted once). Built from GUIDs to avoid any
        // IL2CPP/AOT concerns with the crypto RNG — sufficient for obfuscation.
        private byte[] GetOrCreateObfuscationKey()
        {
            string stored = PlayerPrefs.GetString(CredObfuscationKey, string.Empty);

            if (!string.IsNullOrEmpty(stored))
            {
                try { return Convert.FromBase64String(stored); }
                catch { /* corrupt — regenerate below */ }
            }

            var key = new byte[32];
            Guid.NewGuid().ToByteArray().CopyTo(key, 0);
            Guid.NewGuid().ToByteArray().CopyTo(key, 16);

            PlayerPrefs.SetString(CredObfuscationKey, Convert.ToBase64String(key));
            PlayerPrefs.Save();
            return key;
        }

        private bool IsJwtExpired(string token)
        {
            if (string.IsNullOrEmpty(token))
                return true;

            try
            {
                string[] parts = token.Split('.');

                if (parts.Length < 2)
                    return false;

                string payload = parts[1];
                string json = DecodeBase64Url(payload);

                long exp = ExtractLongJsonValue(json, "exp");

                if (exp <= 0)
                    return false;

                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                // 15 second safety buffer so we do not use nearly-expired token.
                return now >= exp - 15;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SessionManager] Failed to check JWT expiry: {ex.Message}");
                return false;
            }
        }

        private string DecodeBase64Url(string input)
        {
            string output = input.Replace('-', '+').Replace('_', '/');

            switch (output.Length % 4)
            {
                case 2:
                    output += "==";
                    break;
                case 3:
                    output += "=";
                    break;
            }

            byte[] bytes = Convert.FromBase64String(output);
            return Encoding.UTF8.GetString(bytes);
        }

        private long ExtractLongJsonValue(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key))
                return 0;

            string marker = $"\"{key}\":";
            int index = json.IndexOf(marker, StringComparison.Ordinal);

            if (index < 0)
                return 0;

            index += marker.Length;

            while (index < json.Length && char.IsWhiteSpace(json[index]))
                index++;

            int start = index;

            while (index < json.Length && char.IsDigit(json[index]))
                index++;

            if (index <= start)
                return 0;

            string number = json.Substring(start, index - start);

            return long.TryParse(number, out long value) ? value : 0;
        }
    }
}