using UnityEngine;
using UnityEngine.UI;
using System.Data;
using Mono.Data.Sqlite;
using System.IO;
using System;
using System.Collections;
using System.Collections.Generic;
using PlayFab;
using PlayFab.ClientModels;
using TMPro;

public class Album : MonoBehaviour
{
    public GameObject kartaPrefab;
    public GameObject album;
    public GameObject zoomedCardHolder;
    public AttackDescriptions attackDescriptions;
    public GameObject content;
    public GameObject tutorial;
    public GameObject cardTutorial;
    private string connectionString;
    public GameObject deckPanel;
    public TMP_Text loveValue;
    public LibraryDeckController libraryDeckController;
    public DeckManager deckManager;
    public CardRecycleService cardRecycleService;
    public ConfirmDialogController recycleConfirmationDialog;
    public TutorialService tutorialService;
    public LibraryTutorialController libraryTutorialController;
    public GameObject blockedRecycleDeckPrompt;
    public GameObject backButton;
    public GameObject tutorialHelpButton;
    private Coroutine libraryCardsRenderCoroutine;
    private int libraryCardsRenderVersion;
    private TutorialStateResponse tutorialState;
    private readonly List<Card> renderedCards = new List<Card>();

    void Start()
    {
        Debug.Log("Album.Start -- Start");

        connectionString = $"URI=file:{Database.Instance.GetDatabasePath()}";
        SetTutorialVisible(false);
        if (backButton != null) backButton.SetActive(false);
        if (tutorialHelpButton != null) tutorialHelpButton.SetActive(false);
        if (!OnlineActionGate.TryProceed(this, OnlineActionGate.ReturnToMain)) return;
        SceneLoadingOverlay.Show();
        if (cardTutorial != null)
        {
            cardTutorial.SetActive(false);
        }
        if (blockedRecycleDeckPrompt != null)
        {
            blockedRecycleDeckPrompt.SetActive(false);
        }

        deckPanel.SetActive(false);
        if (cardRecycleService == null)
        {
            Debug.LogWarning("[Album] cardRecycleService is not assigned; card recycling will be blocked.");
        }
        if (recycleConfirmationDialog == null)
        {
            Debug.LogWarning("[Album] recycleConfirmationDialog is not assigned; card recycling will be blocked.");
        }

        if (PlayFabManagerLogin.Instance != null && PlayFabManagerLogin.IsLoggedIn)
        {
            StartCoroutine(VytvorKartyPlayFab());
        }
        else
        {
            TryLoginAgain();
        }

    }

    void TryLoginAgain()
    {
        string email = PlayerPrefs.GetString("email");
        string password = PlayerPrefs.GetString("password");

        if (!string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(password))
        {
            var request = new LoginWithEmailAddressRequest
            {
                Email = email,
                Password = password
            };

            PlayFabClientAPI.LoginWithEmailAddress(request, OnLoginSuccess, OnLoginError);
        }
        else
        {
            Debug.LogError("Album.Start -- Prihlasovacie údaje nie sú dostupné!");
        }
    }

    void OnLoginSuccess(LoginResult result)
    {
        Debug.Log("Album.Start -- Prihlásenie úspešné");
        StartCoroutine(VytvorKartyPlayFab());
    }

    void OnLoginError(PlayFabError error)
    {
        if (this == null) return;
        SceneLoadingOverlay.Hide();
        OnlineActionGate.ShowUnavailable(this, OnlineActionGate.ReturnToMain);
        Debug.LogError("Album.Start -- Chyba pri prihlásení: " + error.GenerateErrorReport());
    }

    string LoadStory(int cardID)
    {
        string cardStory = "";
        IDbConnection dbConnection = new SqliteConnection(connectionString);
        dbConnection.Open();

        IDbCommand dbCommand = dbConnection.CreateCommand();
        dbCommand.CommandText = "SELECT * FROM CardStories WHERE StyleID = " + cardID;
        IDataReader reader = dbCommand.ExecuteReader();

        if (reader.Read())
        {
            cardStory = reader.GetString(2);
        }

        reader.Close();
        dbCommand.Dispose();
        dbConnection.Close();

        return cardStory;
    }

    public IEnumerator RefreshPlayerCurrencyBalance()
    {
        if (!OnlineActionGate.TryProceed(this)) yield break;
        var request = new GetUserInventoryRequest();
        bool isCompleted = false;
        bool failed = false;

        PlayFabClientAPI.GetUserInventory(request, result =>
        {
            if (isCompleted || this == null) return;
            if (result.VirtualCurrency.ContainsKey("SK"))
            {
                Debug.Log("Množstvo meny SK: " + result.VirtualCurrency["SK"]);
                loveValue.text = result.VirtualCurrency["SK"].ToString();
            }
            else
            {
                Debug.Log("Hráč nemá žiadnu menu SK na účte.");
            }
            isCompleted = true;
        }, error =>
        {
            if (isCompleted || this == null) return;
            failed = true;
            Debug.LogError("Chyba pri získavaní zostatku meny: " + error.GenerateErrorReport());
            isCompleted = true;
        });

        float deadline = Time.realtimeSinceStartup + OnlineActionGate.ResponseWaitSeconds;
        yield return new WaitUntil(() => isCompleted || Time.realtimeSinceStartup >= deadline);
        if (!isCompleted || failed)
        {
            isCompleted = true;
            OnlineActionGate.ShowUnavailable(this);
        }
    }

    private IEnumerator VytvorKartyPlayFab()
    {
        string playerId = PlayFabManagerLogin.Instance != null
            ? PlayFabManagerLogin.Instance.LoggedInPlayerId
            : string.Empty;
        Debug.LogWarning($"[Album] Library state load requested: isLoggedIn={PlayFabManagerLogin.IsLoggedIn}, playerId={playerId}");

        if (libraryDeckController == null)
        {
            Debug.LogError("[Album] libraryDeckController is not assigned");
            yield break;
        }

        EnsureTutorialService();
        yield return StartCoroutine(libraryDeckController.LoadForCurrentPlayer());
        if (libraryDeckController.CurrentState == null)
        {
            SceneLoadingOverlay.Hide();
            OnlineActionGate.ShowUnavailable(this, OnlineActionGate.ReturnToMain);
            yield break;
        }
        yield return new WaitUntil(() => libraryCardsRenderCoroutine == null);
        yield return StartCoroutine(LoadLibraryTutorialState());
        SceneLoadingOverlay.Hide();
        if (tutorialState?.success == true) StartCoroutine(RefreshPlayerCurrencyBalance());
    }

    public void RenderLibraryCards(
        List<GeneratedCard> data,
        HashSet<string> eligibleCardIds,
        bool useCardRenderDelay = false,
        bool showTransitionFrame = false
    )
    {
        if (libraryCardsRenderCoroutine != null)
        {
            StopCoroutine(libraryCardsRenderCoroutine);
            Debug.LogWarning($"[Album] Previous library cards render cancelled: nextRender={libraryCardsRenderVersion + 1}");
        }

        int renderVersion = ++libraryCardsRenderVersion;
        libraryCardsRenderCoroutine = StartCoroutine(SpracujKarty(
            data ?? new List<GeneratedCard>(),
            eligibleCardIds,
            useCardRenderDelay,
            showTransitionFrame,
            renderVersion
        ));
    }

    private IEnumerator SpracujKarty(
        List<GeneratedCard> data,
        HashSet<string> eligibleCardIds,
        bool useCardRenderDelay,
        bool showTransitionFrame,
        int renderVersion
    )
    {
        Debug.LogWarning($"[Album] Library cards render requested: render={renderVersion}, cards={data.Count}, eligibleCards={eligibleCardIds?.Count ?? 0}, delay={useCardRenderDelay}, transition={showTransitionFrame}");

        if (showTransitionFrame)
        {
            content.SetActive(false);
        }

        foreach (Transform child in content.transform)
        {
            Destroy(child.gameObject);
        }
        renderedCards.Clear();

        if (showTransitionFrame)
        {
            Debug.LogWarning($"[Album] Library cards transition frame: render={renderVersion}, oldCardsHidden=True");
            yield return null;
        }

        if (renderVersion != libraryCardsRenderVersion)
        {
            yield break;
        }

        content.SetActive(true);

        foreach (GeneratedCard cardData in data)
        {
            if (renderVersion != libraryCardsRenderVersion)
            {
                yield break;
            }

            GameObject novaKarta = Instantiate(kartaPrefab, transform);
            novaKarta.GetComponent<Card>().cardId = cardData.CardID;
            novaKarta.GetComponent<Card>().createdAt = cardData.CreatedAt;
            novaKarta.GetComponent<Card>().styleId = cardData.StyleID;
            novaKarta.GetComponent<Card>().styleId = cardData.StyleID;
            novaKarta.GetComponent<Card>().level = cardData.Level;
            novaKarta.GetComponent<Card>().experience = cardData.Experience;
            novaKarta.GetComponent<Card>().cardName = cardData.PersonName;
            novaKarta.GetComponent<Card>().health = cardData.Health;
            novaKarta.GetComponent<Card>().strength = cardData.Strength;
            novaKarta.GetComponent<Card>().speed = cardData.Speed;
            novaKarta.GetComponent<Card>().attack = cardData.Attack;
            novaKarta.GetComponent<Card>().defense = cardData.Defense;
            novaKarta.GetComponent<Card>().knowledge = cardData.Knowledge;
            novaKarta.GetComponent<Card>().charisma = cardData.Charisma;
            novaKarta.GetComponent<Card>().image = cardData.CardPicture;
            Color32 cardColor = new Color32((byte)cardData.Color[0], (byte)cardData.Color[1], (byte)cardData.Color[2], 255);
            novaKarta.GetComponent<Card>().color = cardColor;
            novaKarta.GetComponent<Card>().attack1 = cardData.Attack1;
            novaKarta.GetComponent<Card>().countAttack1 = attackDescriptions.LoadAttackCount(novaKarta.GetComponent<Card>(), cardData.Attack1);
            novaKarta.GetComponent<Card>().attack2 = cardData.Attack2;
            novaKarta.GetComponent<Card>().countAttack2 = attackDescriptions.LoadAttackCount(novaKarta.GetComponent<Card>(), cardData.Attack2);
            novaKarta.GetComponent<Card>().attack3 = cardData.Attack3;
            novaKarta.GetComponent<Card>().countAttack3 = attackDescriptions.LoadAttackCount(novaKarta.GetComponent<Card>(), cardData.Attack3);
            novaKarta.GetComponent<Card>().attack4 = cardData.Attack4;
            novaKarta.GetComponent<Card>().countAttack4 = attackDescriptions.LoadAttackCount(novaKarta.GetComponent<Card>(), cardData.Attack4);
            novaKarta.GetComponent<Card>().story = LoadStory(cardData.StyleID);
            novaKarta.GetComponent<Card>().zoomedCardHolder = zoomedCardHolder;
            novaKarta.GetComponent<Card>().transform.SetParent(content.transform);
            novaKarta.GetComponent<Card>().transform.localScale = Vector3.one;
            novaKarta.GetComponent<Card>().Initialize(deckPanel, this);
            novaKarta.GetComponent<Card>().deckManager = deckManager;
            novaKarta.GetComponent<Card>().cardRecycleService = cardRecycleService;
            novaKarta.GetComponent<Card>().recycleConfirmationDialog = recycleConfirmationDialog;
            novaKarta.GetComponent<Card>().libraryTutorialController = libraryTutorialController;
            novaKarta.GetComponent<Card>().blockedRecycleDeckPrompt = blockedRecycleDeckPrompt;
            renderedCards.Add(novaKarta.GetComponent<Card>());

            if (useCardRenderDelay)
            {
                yield return new WaitForSeconds(0.05f);
            }
        }

        if (renderVersion == libraryCardsRenderVersion)
        {
            libraryCardsRenderCoroutine = null;
            libraryTutorialController?.SetRenderedCards(renderedCards);
            Debug.LogWarning($"[Album] Library cards rendered: render={renderVersion}, cards={data.Count}, delay={useCardRenderDelay}, transition={showTransitionFrame}");
        }
    }

    private IEnumerator LoadLibraryTutorialState()
    {
        TutorialService service = EnsureTutorialService();
        if (service == null)
        {
            Debug.LogError("[Album] Cannot load tutorial state: TutorialService is not assigned.");
            yield break;
        }

        if (!OnlineActionGate.TryProceed(this, OnlineActionGate.ReturnToMain)) yield break;
        string playerId = PlayFabManagerLogin.Instance?.LoggedInPlayerId;
        bool verifyPendingTutorial = TutorialSessionState.TryGet(playerId, out TutorialStateResponse cached)
            && LibraryTutorialActivationPolicy.ShouldRun(cached);
        System.Threading.Tasks.Task<TutorialStateResponse> stateTask = OnlineActionGate.AwaitResponseAsync(
            verifyPendingTutorial ? service.RefreshCurrentPlayerStateAsync() : service.GetCurrentPlayerStateAsync());
        yield return new WaitUntil(() => stateTask.IsCompleted);

        tutorialState = stateTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? stateTask.Result : null;
        if (tutorialState == null || !tutorialState.success)
        {
            Debug.LogError(
                $"[Album] Tutorial state load failed: stage={tutorialState?.stage}, error={tutorialState?.error}"
            );
            OnlineActionGate.ShowUnavailable(this, OnlineActionGate.ReturnToMain);
            yield break;
        }

        libraryTutorialController.Begin(tutorialState);
        bool needsLibraryTutorial = libraryTutorialController.IsActive;

        Debug.LogWarning(
            $"[Album] Tutorial state applied: needsLibraryTutorial={needsLibraryTutorial}, route={tutorialState.recommendedRoute}, blockNavigation={tutorialState.blockNavigation}"
        );

    }

    private TutorialService EnsureTutorialService()
    {
        if (tutorialService == null)
        {
            tutorialService = GetComponent<TutorialService>();
        }

        if (tutorialService == null)
        {
            tutorialService = FindFirstObjectByType<TutorialService>(FindObjectsInactive.Include);
        }

        if (tutorialService == null)
        {
            tutorialService = gameObject.AddComponent<TutorialService>();
        }

        if (
            tutorialService.serverFunctionsManager == null
            && libraryDeckController?.libraryDeckService?.serverFunctionsManager != null
        )
        {
            tutorialService.serverFunctionsManager =
                libraryDeckController.libraryDeckService.serverFunctionsManager;
        }

        if (libraryTutorialController == null)
        {
            libraryTutorialController = GetComponent<LibraryTutorialController>();
        }
        if (libraryTutorialController == null)
        {
            libraryTutorialController = gameObject.AddComponent<LibraryTutorialController>();
        }
        libraryTutorialController.Configure(
            tutorialService,
            libraryDeckController,
            deckManager,
            tutorial,
            cardTutorial,
            backButton,
            tutorialHelpButton
        );

        if (deckManager != null)
        {
            deckManager.libraryTutorialController = libraryTutorialController;
        }

        return tutorialService;
    }

    private void SetTutorialVisible(bool visible)
    {
        if (tutorial != null)
        {
            tutorial.SetActive(visible);
        }
    }

}
