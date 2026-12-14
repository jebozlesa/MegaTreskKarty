using System;
using System.Collections;
using System.Linq;
using System.Net.Mail;
using System.Threading.Tasks;
using PlayFab;
using PlayFab.ClientModels;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class PlayFabManagerLogin : MonoBehaviour
{
    public GameObject loadingImage;
    public GameObject messageGandhiBubble;
    public GameObject messageStalinBubble;
    public GameObject messageEinsteinBubble;
    public GameObject controlPanel;
    public TMP_Text messageGandhiText;
    public TMP_Text messageStalinText;
    public TMP_Text messageEinsteinText;
    public TMP_InputField usernameInput;
    public TMP_InputField emailInput;
    public TMP_InputField passwordInput;

    [Header("Tutorial / Onboarding")]
    public TutorialService tutorialService;
    public ServerFunctionsManager serverFunctionsManager;
    public string mainSceneName = "Main";

    public static PlayFabManagerLogin Instance { get; private set; }

    public static bool IsLoggedIn { get; private set; } = false;
    public string LoggedInPlayerId { get; private set; }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            IsLoggedIn = false;
            LoggedInPlayerId = string.Empty;
        }
    }

    public static void ClearRuntimeLoginState()
    {
        IsLoggedIn = false;

        if (Instance != null)
        {
            Instance.LoggedInPlayerId = string.Empty;
        }
    }

    // Start is called before the first frame update
    void Start()
    {
        loadingImage.SetActive(true);

        string email = PlayerPrefs.GetString("email");
        string password = PlayerPrefs.GetString("password");

        if (!string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(password))
        {
            var request = new LoginWithEmailAddressRequest { Email = email, Password = password };
            PlayFabClientAPI.LoginWithEmailAddress(request, OnLoginSuccess, OnError);
        }
        else
        {
            loadingImage.SetActive(false);
            messageGandhiBubble.SetActive(true);
            messageStalinBubble.SetActive(true);
            controlPanel.SetActive(true);
        }
    }

    public void RegisterButton()
    {
        AudioManager.Instance.PlayButtonClickSound();
        messageGandhiBubble.SetActive(false);

        string email = emailInput.text.Trim();
        string username = usernameInput.text;
        string password = passwordInput.text;
        string inputError = GetRegistrationInputError(email, username, password);
        if (inputError != null)
        {
            ShowRegistrationError(inputError);
            return;
        }

        messageStalinBubble.SetActive(false);
        controlPanel.SetActive(false);
        loadingImage.SetActive(true);
        var request = new RegisterPlayFabUserRequest
        {
            Email = email,
            Username = username,
            Password = password,
            RequireBothUsernameAndEmail = false,
        };
        PlayFabClientAPI.RegisterPlayFabUser(request, result => OnRegisterSuccess(result, request), OnRegisterError);
    }

    private static string GetRegistrationInputError(string email, string username, string password)
    {
        if (string.IsNullOrEmpty(email)) return "Enter your email.";
        if (!IsBareEmailAddress(email)) return "Enter a valid email address.";
        if (string.IsNullOrWhiteSpace(username)) return "Enter a username.";
        if (username.Any(char.IsWhiteSpace)) return "no spaces!";
        if (username.Length < 3 || username.Length > 20) return "Username needs 3-20 characters.";
        if (string.IsNullOrEmpty(password)) return "Enter a password.";
        if (password.Length < 6 || password.Length > 100) return "Password needs 6-100 characters.";
        return null;
    }

    private static bool IsBareEmailAddress(string email)
    {
        try
        {
            return string.Equals(new MailAddress(email).Address, email, StringComparison.Ordinal);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void OnRegisterError(PlayFabError error)
    {
        Debug.LogWarning($"[Registration] Failed: code={error.Error}, http={error.HttpCode}");
        ShowRegistrationError(GetRegistrationFailureMessage(error));
    }

    private static string GetRegistrationFailureMessage(PlayFabError error)
    {
        switch (error.Error)
        {
            case PlayFabErrorCode.EmailAddressNotAvailable:
                return "Email already in use. Log in or reset your password.";
            case PlayFabErrorCode.UsernameNotAvailable:
            case PlayFabErrorCode.NameNotAvailable:
                return "Username taken. Try another.";
            case PlayFabErrorCode.InvalidEmailAddress:
                return "Enter a valid email address.";
            case PlayFabErrorCode.InvalidUsername:
                return "Username has invalid characters. Try letters and numbers.";
            case PlayFabErrorCode.InvalidPassword:
                return "Choose another password (6-100 characters).";
            case PlayFabErrorCode.InvalidParams:
                if (error.ErrorDetails != null)
                {
                    foreach (string field in error.ErrorDetails.Keys)
                    {
                        switch (field.ToUpperInvariant())
                        {
                            case "EMAIL": return "Enter a valid email address.";
                            case "USERNAME": return "Username has invalid characters. Try letters and numbers.";
                            case "PASSWORD": return "Choose another password (6-100 characters).";
                        }
                    }
                }
                return "Check your email, username and password.";
            case PlayFabErrorCode.ConnectionError:
                return "Check your connection and try again.";
            default:
                return "Couldn't register. Try again.";
        }
    }

    private void ShowRegistrationError(string message)
    {
        loadingImage.SetActive(false);
        messageStalinText.enableAutoSizing = true;
        messageStalinText.text = message;
        messageStalinBubble.SetActive(true);
        controlPanel.SetActive(true);
    }

    void OnRegisterSuccess(RegisterPlayFabUserResult result, RegisterPlayFabUserRequest request)
    {
        loadingImage.SetActive(false);

        messageEinsteinBubble.SetActive(true);
        messageEinsteinText.text = "Welcome " + request.Username;

        PlayerPrefs.SetString("username", request.Username);
        PlayerPrefs.SetString("email", request.Email);
        PlayerPrefs.SetString("password", request.Password);
        PlayerPrefs.SetString("LoggedInPlayerId", result.PlayFabId);
        GameAudioSettings.EnableDefaultsForNewPlayer();

        IsLoggedIn = true;

        LoggedInPlayerId = result.PlayFabId;

        UpdateUserTitleDisplayName(request.Username);

        StartCoroutine(LoadTutorialRouteAfterDelay(2));
    }

    void UpdateUserTitleDisplayName(string displayName)
    {
        var request = new UpdateUserTitleDisplayNameRequest { DisplayName = displayName };
        PlayFabClientAPI.UpdateUserTitleDisplayName(request, OnDisplayNameUpdated, OnError);
    }

    void OnDisplayNameUpdated(UpdateUserTitleDisplayNameResult result)
    {
        Debug.Log("DisplayName updated successfully");
    }

    public void LoginButton()
    {
        AudioManager.Instance.PlayButtonClickSound();
        messageGandhiBubble.SetActive(false);
        messageStalinBubble.SetActive(false);
        controlPanel.SetActive(false);

        loadingImage.SetActive(true);

        var request = new LoginWithEmailAddressRequest
        {
            Email = emailInput.text,
            Password = passwordInput.text,
        };
        PlayFabClientAPI.LoginWithEmailAddress(request, OnLoginSuccess, OnError);
    }

    void OnLoginSuccess(LoginResult result)
    {
        if (!string.IsNullOrEmpty(emailInput.text) && !string.IsNullOrEmpty(passwordInput.text))
        {
            PlayerPrefs.SetString("email", emailInput.text);
            PlayerPrefs.SetString("password", passwordInput.text);
        }

        PlayerPrefs.SetString("LoggedInPlayerId", result.PlayFabId);
        PlayerPrefs.Save();
        IsLoggedIn = true;
        LoggedInPlayerId = result.PlayFabId;

        // Get the username
        PlayFabClientAPI.GetAccountInfo(
            new GetAccountInfoRequest { PlayFabId = result.PlayFabId },
            resultAccountInfo =>
            {
                string username = resultAccountInfo.AccountInfo.Username;
                PlayerPrefs.SetString("username", username);

                loadingImage.SetActive(false);
                Debug.Log("Sicko dobre");
                messageEinsteinBubble.SetActive(true);
                messageEinsteinText.text = "Welcome " + username;
                StartCoroutine(LoadTutorialRouteAfterDelay(2));
            },
            error =>
            {
                Debug.LogError(error.GenerateErrorReport());
            }
        );
    }


    IEnumerator LoadTutorialRouteAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);

        messageEinsteinBubble.SetActive(false);
        loadingImage.SetActive(true);

        TutorialService service = EnsureTutorialService();
        Task<TutorialStateResponse> stateTask = service.GetTutorialStateAsync(LoggedInPlayerId);
        yield return new WaitUntil(() => stateTask.IsCompleted);

        loadingImage.SetActive(false);

        TutorialStateResponse state = stateTask.Result;
        if (state == null || !state.success)
        {
            messageStalinBubble.SetActive(true);
            controlPanel.SetActive(true);
            messageStalinText.text = "Could not load tutorial state.";
            Debug.LogError(
                $"[PlayFabManagerLogin] Tutorial route failed: stage={state?.stage}, error={state?.error}"
            );
            yield break;
        }

        if (!string.Equals(state.recommendedRoute, "Main", StringComparison.OrdinalIgnoreCase))
        {
            messageStalinBubble.SetActive(true);
            controlPanel.SetActive(true);
            messageStalinText.text = "Invalid tutorial route.";
            Debug.LogError(
                $"[PlayFabManagerLogin] Unexpected tutorial route: {state.recommendedRoute}"
            );
            yield break;
        }

        Debug.LogWarning(
            $"[PlayFabManagerLogin] Tutorial route resolved: player={LoggedInPlayerId}, route={state.recommendedRoute}, scene={mainSceneName}, "
                + $"safe={state.gates?.safeCardDeckState}, needsFirstPack={state.gates?.needsFirstPack}, "
                + $"needsLibrarySwap={state.gates?.needsLibraryDeckSwap}"
        );
        SceneManager.LoadScene(mainSceneName);
    }

    private TutorialService EnsureTutorialService()
    {
        if (tutorialService == null)
        {
            tutorialService = GetComponent<TutorialService>();
        }

        if (serverFunctionsManager == null)
        {
            serverFunctionsManager = GetComponent<ServerFunctionsManager>();
        }

        if (serverFunctionsManager == null)
        {
            serverFunctionsManager = gameObject.AddComponent<ServerFunctionsManager>();
        }

        if (tutorialService == null)
        {
            tutorialService = gameObject.AddComponent<TutorialService>();
        }

        if (tutorialService.serverFunctionsManager == null)
        {
            tutorialService.serverFunctionsManager = serverFunctionsManager;
        }

        return tutorialService;
    }

    public void ResetPasswordButton()
    {
        AudioManager.Instance.PlayButtonClickSound();
        var request = new SendAccountRecoveryEmailRequest
        {
            Email = emailInput.text,
            TitleId = "9AEA7",
        };
        PlayFabClientAPI.SendAccountRecoveryEmail(request, OnPasswordReset, OnError);
    }

    void OnPasswordReset(SendAccountRecoveryEmailResult result)
    {
        messageGandhiText.text = "toto hovno robi";
    }

    void OnError(PlayFabError error)
    {
        messageStalinBubble.SetActive(true);
        controlPanel.SetActive(true);

        loadingImage.SetActive(false);

        messageStalinText.text = error.ErrorMessage;
        IsLoggedIn = false;
        Debug.Log("Nahovno daco");
        Debug.Log(error.GenerateErrorReport());
    }
}
