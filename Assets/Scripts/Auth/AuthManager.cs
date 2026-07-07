using System;
using System.Threading.Tasks;
using Auth.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Auth
{
    public class AuthManager : MonoBehaviour
    {
        [Header("API Configuration")]
        [SerializeField] private string baseUrl = "https://your-api-base-url.com";

        [Tooltip("Bypass SSL certificate validation. Enable for self-signed/dev certs. Disable in production.")]
        [SerializeField] private bool bypassSslValidation = false;

        [Header("Auto Login")]
        [Tooltip("If OFF, saved token will NOT auto-login on app start. User must login manually again.")]
        [SerializeField] private bool autoLoginEnabled = true;

        [Header("Scenes")]
        [SerializeField] private string loginSceneName = "Login";

        public static AuthManager Instance { get; private set; }

        public SessionManager Session { get; private set; }

        public bool AutoLoginEnabled => autoLoginEnabled;

        private bool _loggedInThisRun;
        private bool _handlingAuthExpired;

        public bool IsLoggedIn
        {
            get
            {
                if (Session == null || !Session.IsLoggedIn)
                    return false;

                // Saved session can be used only if auto-login is enabled
                // OR user manually logged in during this app run.
                return autoLoginEnabled || _loggedInThisRun;
            }
        }

        public UserData CurrentUser
        {
            get
            {
                if (!IsLoggedIn)
                    return null;

                return Session.GetUser();
            }
        }

        public event Action OnLoginSuccess;
        public event Action OnLogoutSuccess;
        public event Action<string> OnAuthError;

        private AuthAPIClient _api;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            Session = new SessionManager();

            _api = new AuthAPIClient(baseUrl, GetUsableAccessToken)
            {
                BypassSslValidation = bypassSslValidation
            };

            // Force expiry check on startup.
            Session.GetToken();

            // if (!autoLoginEnabled)
            //     Debug.Log("[AuthManager] Auto Login is OFF. Saved token will not be used automatically.");
        }

        public string GetUsableAccessToken()
        {
            if (Session == null)
                return null;

            string token = Session.GetToken();

            if (string.IsNullOrEmpty(token))
                return null;

            if (autoLoginEnabled || _loggedInThisRun)
                return token;

            return null;
        }

        public bool HasRefreshToken() =>
            Session != null && !string.IsNullOrEmpty(Session.GetRefreshToken());

        // Silently exchange the stored refresh token for a fresh access token (e.g.
        // when a long match outlasts the JWT). Returns true on success; the caller
        // should route to login (HandleAuthExpired) when this returns false.
        public async System.Threading.Tasks.Task<bool> TryRefreshAccessTokenAsync()
        {
            if (Session == null || _api == null)
                return false;

            string refreshToken = Session.GetRefreshToken();
            if (string.IsNullOrEmpty(refreshToken))
                return false;

            try
            {
                var result = await _api.RefreshAsync(new RefreshRequest { refreshToken = refreshToken });

                if (!result.IsSuccess || result.Data == null)
                    return false;

                string newToken = result.Data.ResolvedToken;
                if (string.IsNullOrEmpty(newToken))
                    return false;

                string newRefresh = result.Data.data != null ? result.Data.data.refreshToken : null;
                UserData user = result.Data.user ?? CurrentUser ?? Session.GetUser();

                Session.SaveSession(newToken, user, newRefresh);
                _loggedInThisRun = true;     // re-validate the session for this run
                _handlingAuthExpired = false;

                Debug.Log("[AuthManager] Access token refreshed.");
                return true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[AuthManager] Token refresh failed: {ex.Message}");
                return false;
            }
        }

        public bool CanAutoLogin()
        {
            return autoLoginEnabled &&
                   Session != null &&
                   Session.IsLoggedIn &&
                   !string.IsNullOrEmpty(Session.GetToken());
        }

        public async Task<bool> RegisterAsync(string email, string password, string username)
        {
            var result = await _api.RegisterAsync(new RegisterRequest
            {
                email = email,
                password = password,
                username = username
            });

            if (!result.IsSuccess)
            {
                OnAuthError?.Invoke(result.ErrorMessage);
                return false;
            }

            HandleAuthResponse(result.Data);
            return true;
        }

        // Accepts EITHER an email or a username as the identifier. Values that
        // contain '@' are sent as the email; everything else is sent as the
        // username. The server accepts a login on whichever field is populated.
        public async Task<bool> LoginAsync(string emailOrUsername, string password)
        {
            var identifier = (emailOrUsername ?? string.Empty).Trim();

            // Send ONLY the relevant field so each request body is clean:
            //   email login    -> { email, password }     (unchanged from before)
            //   username login -> { username, password }
            AuthResult<AuthResponse> result;

            if (identifier.Contains("@"))
                result = await _api.LoginAsync(new LoginRequest { email = identifier, password = password });
            else
                result = await _api.LoginAsync(new UsernameLoginRequest { username = identifier, password = password });

            if (!result.IsSuccess)
            {
                OnAuthError?.Invoke(result.ErrorMessage);
                return false;
            }

            HandleAuthResponse(result.Data);
            return true;
        }

        public async Task<bool> LoginWithGoogleAsync(string idToken)
        {
            var result = await _api.LoginWithGoogleAsync(new GoogleAuthRequest
            {
                idToken = idToken
            });

            if (!result.IsSuccess)
            {
                OnAuthError?.Invoke(result.ErrorMessage);
                return false;
            }

            HandleAuthResponse(result.Data);
            return true;
        }

        public async Task<bool> LoginWithAppleAsync(
            string identityToken,
            string authorizationCode,
            string givenName = null,
            string familyName = null)
        {
            var result = await _api.LoginWithAppleAsync(new AppleAuthRequest
            {
                identityToken = identityToken,
                authorizationCode = authorizationCode,
                fullName = new AppleFullName
                {
                    givenName = givenName,
                    familyName = familyName
                }
            });

            if (!result.IsSuccess)
            {
                OnAuthError?.Invoke(result.ErrorMessage);
                return false;
            }

            HandleAuthResponse(result.Data);
            return true;
        }

        public async Task LogoutAsync()
        {
            if (Session != null && Session.IsLoggedIn)
                await _api.LogoutAsync();

            _loggedInThisRun = false;
            Session?.ClearSession();

            OnLogoutSuccess?.Invoke();
            LoadLoginScene();
        }

        public void HandleAuthExpired(string reason = "Session expired. Please login again.")
        {
            if (_handlingAuthExpired)
                return;

            _handlingAuthExpired = true;
            _loggedInThisRun = false;

        //    Debug.LogWarning($"[AuthManager] Auth expired: {reason}");

            Session?.ClearSession();
            OnAuthError?.Invoke(reason);

            LoadLoginScene();
        }

        public async Task<bool> ForgotPasswordAsync(string email)
        {
            var result = await _api.ForgotPasswordAsync(new ForgotPasswordRequest
            {
                email = email
            });

            if (!result.IsSuccess)
            {
                OnAuthError?.Invoke(result.ErrorMessage);
                return false;
            }

            return true;
        }

        public async Task<bool> ResetPasswordAsync(string otpToken, string newPassword)
        {
            var result = await _api.ResetPasswordAsync(new ResetPasswordRequest
            {
                token = otpToken,
                newPassword = newPassword
            });

            if (!result.IsSuccess)
            {
                OnAuthError?.Invoke(result.ErrorMessage);
                return false;
            }

            return true;
        }

        public async Task<bool> ChangePasswordAsync(string currentPassword, string newPassword)
        {
            var result = await _api.ChangePasswordAsync(new ChangePasswordRequest
            {
                currentPassword = currentPassword,
                newPassword = newPassword
            });

            if (!result.IsSuccess)
            {
                OnAuthError?.Invoke(result.ErrorMessage);
                return false;
            }

            return true;
        }

        private void HandleAuthResponse(AuthResponse response)
        {
            if (response == null)
            {
                OnAuthError?.Invoke("Empty response from server");
                return;
            }

            // Debug.Log(
            //     $"[AuthManager] HandleAuthResponse:" +
            //     $"\n  success={response.success}" +
            //     $"\n  data null={response.data == null}" +
            //     $"\n  accessToken='{response.data?.accessToken}'" +
            //     $"\n  refreshToken='{response.data?.refreshToken}'" +
            //     $"\n  user.id='{response.user?.id}'" +
            //     $"\n  user.email='{response.user?.email}'" +
            //     $"\n  user.username='{response.user?.username}'" +
            //     $"\n  user.coins={response.user?.coins}"
            // );

            string token = response.ResolvedToken;

            if (string.IsNullOrEmpty(token))
            {
               // Debug.LogError("[AuthManager] Server did not return auth token.");
                OnAuthError?.Invoke("Login failed — server did not return an auth token.");
                return;
            }

            _handlingAuthExpired = false;
            _loggedInThisRun = true;

            Session.SaveSession(token, response.user, response.data?.refreshToken);
            OnLoginSuccess?.Invoke();
        }

        private void LoadLoginScene()
        {
            if (string.IsNullOrEmpty(loginSceneName))
            {
            //    Debug.LogError("[AuthManager] Login scene name is empty.");
                return;
            }

            if (SceneManager.GetActiveScene().name == loginSceneName)
                return;

       //     Debug.Log($"[AuthManager] Loading login scene: {loginSceneName}");
            SceneManager.LoadScene(loginSceneName);
        }
    }
}