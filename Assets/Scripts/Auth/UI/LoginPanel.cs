#if UNITY_ANDROID || UNITY_IOS
using Google;
#endif

using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace Auth.UI
{
    public class LoginPanel : MonoBehaviour
    {
        [Header("Input Fields")]
        public TMPro.TMP_InputField EmailField;
        public TMPro.TMP_InputField PasswordField;

        [Header("Buttons")]
        public Button LoginButton;
        public Button GoogleLoginButton;
        public Button AppleLoginButton;
        public Button GoToRegisterButton;
        public Button ForgotPasswordButton;

        [Header("Feedback")]
        public TMPro.TMP_Text ErrorText;
        public GameObject LoadingIndicator;

        [Header("Remember Me")]
        [Tooltip("Optional. If assigned, this checkbox decides whether the email/" +
                 "username and password are saved for next time. If left empty, " +
                 "credentials are always remembered.")]
        public Toggle RememberMeToggle;

        [Header("Google Sign-In")]
        public string GoogleWebClientId;

#if UNITY_ANDROID || UNITY_IOS
        // STATIC so it survives the Login-scene reload that logout triggers.
        // GoogleSignIn.Configuration must be set once per process and never
        // re-assigned after the first SignIn(), or a second sign-in throws
        // DeveloperError.
        private static bool _googleConfigured = false;

        private void EnsureGoogleConfigured()
        {
            if (_googleConfigured)
                return;

            GoogleSignIn.Configuration = new GoogleSignInConfiguration
            {
                WebClientId    = GoogleWebClientId,
                RequestIdToken = true,
                RequestEmail   = true
            };

            _googleConfigured = true;
        }
#endif

        private void Start()
        {
         //   Debug.Log("[LoginPanel] Start — wiring listeners");

            if (LoginButton == null)          Debug.LogError("[LoginPanel] LoginButton is not assigned!");
            if (GoToRegisterButton == null)   Debug.LogError("[LoginPanel] GoToRegisterButton is not assigned!");
            if (ForgotPasswordButton == null) Debug.LogError("[LoginPanel] ForgotPasswordButton is not assigned!");
            if (EmailField == null)           Debug.LogError("[LoginPanel] EmailField is not assigned!");
            if (PasswordField == null)        Debug.LogError("[LoginPanel] PasswordField is not assigned!");
            if (AuthUIManager.Instance == null) Debug.LogError("[LoginPanel] AuthUIManager.Instance is NULL");
            if (AuthManager.Instance == null)   Debug.LogError("[LoginPanel] AuthManager.Instance is NULL");

            if (LoginButton != null)          LoginButton.onClick.AddListener(OnLoginClicked);
            if (GoToRegisterButton != null)   GoToRegisterButton.onClick.AddListener(OnGoToRegisterClicked);
            if (ForgotPasswordButton != null) ForgotPasswordButton.onClick.AddListener(OnForgotPasswordClicked);
            if (GoogleLoginButton != null)    GoogleLoginButton.onClick.AddListener(OnGoogleLoginClicked);
           // if (AppleLoginButton != null)     AppleLoginButton.onClick.AddListener(OnAppleLoginClicked);

            if (AuthManager.Instance != null)
                AuthManager.Instance.OnAuthError += OnAuthError;

            ClearError();
            PrefillRememberedCredentials();
        //    Debug.Log("[LoginPanel] Start — done");
        }

        private void OnDestroy()
        {
            if (AuthManager.Instance != null)
                AuthManager.Instance.OnAuthError -= OnAuthError;
        }

        private void OnAuthError(string message)
        {
            SetLoading(false);
            ShowError(string.IsNullOrEmpty(message)
                ? "Login failed. Please try again."
                : message);
        }


        private void OnEnable()
        {
        //    Debug.Log("[LoginPanel] Panel shown");
            ClearError();
            SetLoading(false);
            PrefillRememberedCredentials();
        }

        // Pre-fills the email/username and password fields from the remembered
        // credentials (if "remember me" is on and something was saved). Safe to
        // call before AuthManager has initialised — it simply no-ops.
        private void PrefillRememberedCredentials()
        {
            var session = AuthManager.Instance?.Session;
            if (session == null)
                return;

            bool remember = session.RememberMeEnabled;

            if (RememberMeToggle != null)
                RememberMeToggle.isOn = remember;

            if (!remember || !session.HasRememberedCredentials())
                return;

            if (EmailField != null)
                EmailField.text = session.GetRememberedIdentifier();

            if (PasswordField != null)
                PasswordField.text = session.GetRememberedPassword();
        }

        // ── Email / Password login ────────────────────────────────────────────

        private async void OnLoginClicked()
        {
         //   Debug.Log("[LoginPanel] Login button clicked");

            ClearError();

            // EmailField now accepts EITHER an email or a username.
            var emailOrUsername = EmailField.text.Trim();
            var password = PasswordField.text;

            if (string.IsNullOrEmpty(emailOrUsername) || string.IsNullOrEmpty(password))
            {
           //     Debug.LogWarning("[LoginPanel] Validation failed — empty identifier or password");
                ShowError("Please enter your email or username, and password.");
                return;
            }

            SetLoading(true);
         //   Debug.Log("[LoginPanel] Calling AuthManager.LoginAsync...");
            var ok = await AuthManager.Instance.LoginAsync(emailOrUsername, password);
        //    Debug.Log($"[LoginPanel] LoginAsync returned: {ok}");
            SetLoading(false);

            if (ok)
            {
           //     Debug.Log("[LoginPanel] Login SUCCESS — loading gameplay scene");

                // Remember (or forget) the credentials for next time. With no
                // toggle wired up, default to remembering.
                bool remember = RememberMeToggle == null || RememberMeToggle.isOn;
                var session = AuthManager.Instance?.Session;
                if (session != null)
                {
                    if (remember)
                        session.SaveCredentials(emailOrUsername, password);
                    else
                        session.ClearCredentials();
                }

                AuthUIManager.Instance.LoadGameplayScene();
            }
            else
            {
          //      Debug.LogWarning("[LoginPanel] Login FAILED");
            }
        }

        // ── Navigation ────────────────────────────────────────────────────────

        private void OnGoToRegisterClicked()
        {
         //   Debug.Log("[LoginPanel] Go To Register button clicked");
            if (AuthUIManager.Instance == null) { Debug.LogError("[LoginPanel] AuthUIManager.Instance is NULL"); return; }
            AuthUIManager.Instance.ShowRegister();
        }

        private void OnForgotPasswordClicked()
        {
         //   Debug.Log("[LoginPanel] Forgot Password button clicked");
            if (AuthUIManager.Instance == null) { Debug.LogError("[LoginPanel] AuthUIManager.Instance is NULL"); return; }
            AuthUIManager.Instance.ShowForgotPassword();
        }

        // ── Google Sign-In ────────────────────────────────────────────────────

        private async void OnGoogleLoginClicked()
        {
       //     Debug.Log("[LoginPanel] Google Login button clicked");

#if UNITY_ANDROID || UNITY_IOS
            if (string.IsNullOrEmpty(GoogleWebClientId))
            {
         //       Debug.LogError("[LoginPanel] GoogleWebClientId is not set in the Inspector");
                ShowError("Google Sign-In is not configured.");
                return;
            }

            SetLoading(true);
            string idToken = null;

            try
            {
                // Configure GoogleSignIn EXACTLY ONCE per app process. Re-assigning
                // GoogleSignIn.Configuration after the first SignIn() is what makes
                // a second sign-in (after logout) fail with DeveloperError — the
                // native layer is already initialized and rejects reconfiguration.
                // The guard is STATIC so it survives the Login-scene reload that
                // logout triggers (a fresh LoginPanel instance won't reconfigure).
                EnsureGoogleConfigured();

                // Sign out of Google first so the previous session's cached account
                // is cleared. Without this, the second interactive sign-in reuses a
                // stale/half-torn-down session and throws DeveloperError until the
                // app is killed (which resets the static GoogleSignIn instance).
                try { GoogleSignIn.DefaultInstance.SignOut(); }
                catch (Exception signOutEx)
                {
                    Debug.LogWarning($"[LoginPanel] Google pre-sign-out failed (non-fatal): {signOutEx.Message}");
                }

             //   Debug.Log("[LoginPanel] Calling GoogleSignIn.DefaultInstance.SignIn()...");
                var user = await GoogleSignIn.DefaultInstance.SignIn();
            //    Debug.Log($"[LoginPanel] SignIn complete — user null: {user == null}");

                if (user != null)
                {
             //       Debug.Log($"[LoginPanel] Email={user.Email} | IdToken null={user.IdToken == null}");
                }

                idToken = user?.IdToken;
            }
            catch (GoogleSignIn.SignInException ex)
            {
             //   Debug.LogWarning($"[LoginPanel] Google Sign-In failed: {ex.Status} — {ex.Message}");
                ShowError($"Google Sign-In failed: {ex.Status}");
                SetLoading(false);
                return;
            }
            catch (Exception ex)
            {
             //   Debug.LogError($"[LoginPanel] Google Sign-In unexpected error: {ex.Message}");
                ShowError("Google Sign-In error. Try again.");
                SetLoading(false);
                return;
            }

            if (string.IsNullOrEmpty(idToken))
            {
           //     Debug.LogError("[LoginPanel] idToken null — ensure Web OAuth client ID is set and Android OAuth client with SHA-1 exists in Google Console");
                ShowError("Google Sign-In did not return a token.");
                SetLoading(false);
                return;
            }

        //    Debug.Log("[LoginPanel] Calling AuthManager.LoginWithGoogleAsync...");
            var ok = await AuthManager.Instance.LoginWithGoogleAsync(idToken);
        //    Debug.Log($"[LoginPanel] LoginWithGoogleAsync returned: {ok}");
            SetLoading(false);

            if (ok)
            {
         //       Debug.Log("[LoginPanel] Google Login SUCCESS — loading gameplay scene");
                AuthUIManager.Instance.LoadGameplayScene();
            }
            else
            {
         //       Debug.LogWarning("[LoginPanel] Google Login FAILED — check server error above");
            }
#else
        //    Debug.LogWarning("[LoginPanel] Google Sign-In only supported on Android/iOS");
       //     ShowError("Google Sign-In is not supported on this platform.");
#endif
        }

        // ── Apple Sign-In ─────────────────────────────────────────────────────

        /*private async void OnAppleLoginClicked()
        {
            Debug.Log("[LoginPanel] Apple Login button clicked");

#if UNITY_IOS
            if (_appleAuthManager == null)
            {
                Debug.LogError("[LoginPanel] AppleAuthManager is null — Apple Sign-In not supported on this device");
                ShowError("Apple Sign-In is not available.");
                return;
            }

            SetLoading(true);

            var tcs = new TaskCompletionSource<IAppleIDCredential>();

            var loginArgs = new AppleAuthLoginArgs(
                LoginOptions.IncludeEmail | LoginOptions.IncludeFullName);

            Debug.Log("[LoginPanel] Calling AppleAuthManager.LoginWithAppleId...");

            _appleAuthManager.LoginWithAppleId(
                loginArgs,
                credential =>
                {
                    if (credential is IAppleIDCredential appleCredential)
                    {
                        Debug.Log($"[LoginPanel] Apple Sign-In credential received — user={appleCredential.User}");
                        tcs.TrySetResult(appleCredential);
                    }
                    else
                    {
                        tcs.TrySetException(new Exception("Returned credential is not IAppleIDCredential"));
                    }
                },
                error =>
                {
                    var msg = $"Apple Sign-In error code: {error.Code}";
                    Debug.LogWarning($"[LoginPanel] {msg}");
                    tcs.TrySetException(new Exception(msg));
                });

            IAppleIDCredential appleIdCredential;
            try
            {
                appleIdCredential = await tcs.Task;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LoginPanel] Apple Sign-In failed: {ex.Message}");
                ShowError("Apple Sign-In failed. Try again.");
                SetLoading(false);
                return;
            }

            var identityToken     = Encoding.UTF8.GetString(appleIdCredential.IdentityToken);
            var authorizationCode = Encoding.UTF8.GetString(appleIdCredential.AuthorizationCode);
            var givenName         = appleIdCredential.FullName?.GivenName;
            var familyName        = appleIdCredential.FullName?.FamilyName;

            Debug.Log($"[LoginPanel] identityToken null: {string.IsNullOrEmpty(identityToken)}");
            Debug.Log($"[LoginPanel] authorizationCode null: {string.IsNullOrEmpty(authorizationCode)}");
            Debug.Log($"[LoginPanel] fullName: {givenName} {familyName}");

            Debug.Log("[LoginPanel] Calling AuthManager.LoginWithAppleAsync...");
            var ok = await AuthManager.Instance.LoginWithAppleAsync(
                identityToken, authorizationCode, givenName, familyName);
            Debug.Log($"[LoginPanel] LoginWithAppleAsync returned: {ok}");
            SetLoading(false);

            if (ok)
            {
                Debug.Log("[LoginPanel] Apple Login SUCCESS — loading gameplay scene");
                AuthUIManager.Instance.LoadGameplayScene();
            }
            else
            {
                Debug.LogWarning("[LoginPanel] Apple Login FAILED — check server error above");
            }
#else
            Debug.LogWarning("[LoginPanel] Apple Sign-In is only supported on iOS");
            ShowError("Apple Sign-In is only available on iOS.");
#endif
        }*/

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ShowError(string message)
        {
          //  Debug.LogWarning($"[LoginPanel] ShowError: {message}");
            if (ErrorText == null) return;
            ErrorText.text = message;
            ErrorText.gameObject.SetActive(true);
        }

        private void ClearError()
        {
            if (ErrorText == null) return;
            ErrorText.text = string.Empty;
            ErrorText.gameObject.SetActive(false);
        }

        private void SetLoading(bool loading)
        {
        //    Debug.Log($"[LoginPanel] SetLoading({loading})");
            if (LoginButton != null) LoginButton.interactable = !loading;
            if (LoadingIndicator != null) LoadingIndicator.SetActive(loading);
        }
    }
}
