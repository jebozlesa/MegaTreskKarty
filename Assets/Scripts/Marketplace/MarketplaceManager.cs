using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using PlayFab;
using PlayFab.ClientModels;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class MarketplaceManager : MonoBehaviour
{
    private const string MainCurrencyCode = "SK";
    private const int DefaultPackPrice = 10;
    private const string PendingPurchasePrefix = "PendingPackPurchase:";
    private const string PendingPurchaseMessage = "A PURCHASE IS PENDING. SELECT THE SAME PACK AGAIN TO CHECK IT.";

    [Serializable]
    public class ClientPackPrice
    {
        public int packIndex;
        public int price = DefaultPackPrice;
        public Image shopArtwork;
    }

    public GameObject insolvencyPanel;
    public CardGenerator cardGenerator;
    public TMP_Text loveValue;

    [Header("Server-Owned Pack Purchase")]
    public ServerFunctionsManager serverFunctionsManager;
    public TutorialService tutorialService;
    public MarketplaceTutorialController marketplaceTutorialController;
    public GameObject purchaseConfirmationPanel;
    [SerializeField] private Image purchasePackPreview;
    public GameObject backButton;
    public string postTutorialSceneName = "Main";
    public List<ClientPackPrice> clientPackPrices = new List<ClientPackPrice>
    {
        new ClientPackPrice { packIndex = 0, price = DefaultPackPrice },
        new ClientPackPrice { packIndex = 1, price = DefaultPackPrice },
        new ClientPackPrice { packIndex = 2, price = DefaultPackPrice },
        new ClientPackPrice { packIndex = 3, price = DefaultPackPrice },
    };

    [Header("Intro/Shop Screens")]
    public GameObject introScreen;
    public GameObject shopScreen;

    private bool isPurchasingPack;
    private int pendingPackIndex = -1;
    private int currentCurrencyBalance;
    private bool hasCurrencyBalance;
    private TutorialStateResponse tutorialState;
    private bool firstPackTutorialActive;

    private void Awake()
    {
        marketplaceTutorialController?.Hide();
    }

    private IEnumerator Start()
    {
        SetPurchaseConfirmationVisible(false);
        SetMarketplaceContentVisible(showIntro: false, showShop: false);
        SetBackBlocked(true);
        if (!OnlineActionGate.TryProceed(this, OnlineActionGate.ReturnToMain)) yield break;
        SceneLoadingOverlay.Show();

        if (tutorialService == null || marketplaceTutorialController == null)
        {
            FailClosed("Marketplace tutorial references are not assigned.");
            yield break;
        }

        if (!marketplaceTutorialController.Configure(tutorialService))
        {
            FailClosed("Marketplace tutorial references are not assigned.");
            yield break;
        }
        yield return StartCoroutine(LoadMarketplaceTutorialState());
        if (tutorialState == null || !tutorialState.success)
        {
            yield break;
        }

        ApplyResolvedTutorialPresentation(tutorialState);
        yield return StartCoroutine(GetPlayerCurrencyBalance());

        marketplaceTutorialController.Begin(tutorialState);
        SceneLoadingOverlay.Hide();

        Debug.LogWarning(
            $"[MarketplaceManager] Bootstrap complete: firstPackActive={firstPackTutorialActive}, "
                + $"route={tutorialState.recommendedRoute}, stateResolved=true"
        );
    }

    public void ShowShopScreen()
    {
        SetMarketplaceContentVisible(showIntro: false, showShop: true);
    }

    public void StartGenerateCardPack(int packIndex)
    {
        if (!CanSelectPack(packIndex))
        {
            Debug.LogWarning(
                $"[MarketplaceManager] Pack selection blocked: packIndex={packIndex}"
            );
            return;
        }

        if (isPurchasingPack)
        {
            Debug.LogWarning($"[MarketplaceManager] Pack purchase ignored while busy: packIndex={packIndex}");
            return;
        }

        if (pendingPackIndex >= 0 && IsPurchaseConfirmationVisible())
        {
            Debug.LogWarning(
                $"[MarketplaceManager] Pack purchase ignored while confirmation is open: "
                    + $"currentPackIndex={pendingPackIndex}, requestedPackIndex={packIndex}"
            );
            return;
        }

        if (!OnlineActionGate.TryProceed(this)) return;
        string playerId = PlayFabSettings.staticPlayer?.PlayFabId;
        bool isPendingPurchase = TryGetPendingPurchase(playerId, out int savedPack, out _);
        if (isPendingPurchase && savedPack != packIndex)
        {
            if (FindClientPack(savedPack) == null)
                BeginPackPurchase(savedPack, openLibraryAfterPurchase: false);
            else
                OnlineActionGate.ShowUnavailable(this, message: PendingPurchaseMessage);
            return;
        }

        if (!isPendingPurchase && !HasEnoughClientCurrencyForPack(packIndex))
        {
            int packPrice = GetClientPackPrice(packIndex);
            Debug.LogWarning(
                $"[MarketplaceManager] Pack purchase blocked by client balance check: "
                    + $"packIndex={packIndex}, balance={currentCurrencyBalance} {MainCurrencyCode}, "
                    + $"price={packPrice} {MainCurrencyCode}"
            );

            SetInsolvencyPanelVisible(true);
            return;
        }

        CloseInsolvencyPanel();
        pendingPackIndex = packIndex;
        Debug.LogWarning($"[MarketplaceManager] Pack purchase confirmation requested: packIndex={packIndex}");

        if (purchaseConfirmationPanel == null)
        {
            Debug.LogError("[MarketplaceManager] Cannot confirm pack purchase: purchaseConfirmationPanel is not assigned.");
            pendingPackIndex = -1;
            return;
        }

        SetPurchaseConfirmationVisible(true);
    }

    public void ConfirmPendingPackPurchase()
    {
        if (isPurchasingPack)
        {
            Debug.LogWarning("[MarketplaceManager] Pack purchase confirmation ignored while busy.");
            return;
        }

        if (pendingPackIndex < 0)
        {
            Debug.LogWarning("[MarketplaceManager] Pack purchase confirmation ignored: no pending pack.");
            SetPurchaseConfirmationVisible(false);
            return;
        }

        if (!CanSelectPack(pendingPackIndex))
        {
            CancelPendingPackPurchase();
            return;
        }
        if (!OnlineActionGate.TryProceed(this)) return;

        int packIndex = pendingPackIndex;
        bool openLibraryAfterPurchase = ShouldOpenLibraryAfterPurchase();

        Debug.LogWarning(
            $"[MarketplaceManager] Pack purchase confirmed: packIndex={packIndex}, "
                + $"openLibraryAfterPurchase={openLibraryAfterPurchase}"
        );

        BeginPackPurchase(packIndex, openLibraryAfterPurchase);
    }

    public void CancelPendingPackPurchase()
    {
        Debug.LogWarning($"[MarketplaceManager] Pack purchase cancelled: packIndex={pendingPackIndex}");
        pendingPackIndex = -1;
        SetPurchaseConfirmationVisible(false);
    }

    private void BeginPackPurchase(int packIndex, bool openLibraryAfterPurchase)
    {
        isPurchasingPack = true;
        pendingPackIndex = -1;
        SetPurchaseConfirmationVisible(false);
        StartCoroutine(HandleCardPackPurchase(packIndex, openLibraryAfterPurchase));
    }

    private IEnumerator HandleCardPackPurchase(int packIndex, bool openLibraryAfterPurchase)
    {
        SceneLoadingOverlay.Show();

        yield return StartCoroutine(PurchaseCardPackFromServer(packIndex, openLibraryAfterPurchase));

        SceneLoadingOverlay.Hide();
        isPurchasingPack = false;
        RefreshTutorialPurchaseUi();
    }

    private IEnumerator PurchaseCardPackFromServer(int packIndex, bool openLibraryAfterPurchase)
    {
        string playerId = PlayFabSettings.staticPlayer?.PlayFabId;
        if (string.IsNullOrWhiteSpace(playerId))
        {
            Debug.LogError("[MarketplaceManager] Cannot purchase pack: missing PlayFab player id.");
            yield break;
        }

        if (serverFunctionsManager == null)
        {
            Debug.LogError("[MarketplaceManager] Cannot purchase pack: ServerFunctionsManager is not assigned.");
            yield break;
        }

        if (cardGenerator == null)
        {
            Debug.LogError("[MarketplaceManager] Cannot purchase pack: CardGenerator animation reference is not assigned.");
            yield break;
        }

        bool previewDebit = hasCurrencyBalance && !TryGetPendingPurchase(playerId, out _, out _);
        string requestId = GetOrBeginPurchase(playerId, packIndex);
        if (requestId == null)
        {
            OnlineActionGate.ShowUnavailable(this, message: PendingPurchaseMessage);
            yield break;
        }

        AudioManager.Instance?.PlayPurchaseSound();
        if (previewDebit)
        {
            ShowCurrencyBalance(currentCurrencyBalance - GetClientPackPrice(packIndex));
        }

        bool isComplete = false;
        OpenCardPackResponse response = null;
        string errorMessage = null;

        Debug.LogWarning(
            $"[MarketplaceManager] Pack purchase requested: player={playerId}, packIndex={packIndex}, requestId={requestId}"
        );

        serverFunctionsManager.PurchaseCardPack(
            playerId,
            packIndex,
            requestId,
            result =>
            {
                if (isComplete) return;
                if (result == null || result.FunctionResult == null)
                {
                    errorMessage = "Server returned no result";
                    isComplete = true;
                    return;
                }

                try
                {
                    string jsonResponse = JsonConvert.SerializeObject(result.FunctionResult);
                    response = JsonConvert.DeserializeObject<OpenCardPackResponse>(jsonResponse);
                }
                catch (Exception exception)
                {
                    errorMessage = $"Invalid server response: {exception.Message}";
                }
                finally
                {
                    isComplete = true;
                }
            }
        );

        float deadline = Time.realtimeSinceStartup + OnlineActionGate.ResponseWaitSeconds;
        yield return new WaitUntil(() => isComplete || Time.realtimeSinceStartup >= deadline);
        isComplete = true;
        if (PlayFabSettings.staticPlayer?.PlayFabId != playerId) yield break;

        bool matchingResponse = response != null && response.playerId == playerId
            && response.packIndex == packIndex && response.requestId == requestId;
        if (previewDebit)
        {
            bool confirmedDebit = matchingResponse && response.success && !response.requiresManualReview
                && response.cards != null && response.cards.Count > 0;
            ShowCurrencyBalance(currentCurrencyBalance - (confirmedDebit ? response.price : 0));
        }

        if (!matchingResponse)
        {
            Debug.LogWarning($"[MarketplaceManager] Pack purchase unconfirmed: {errorMessage ?? "incomplete response"}");
            OnlineActionGate.ShowUnavailable(this);
            yield break;
        }

        Debug.LogWarning(
            $"[MarketplaceManager] Pack purchase response: success={response.success}, "
                + $"stage={response.stage}, error={response.error}, packIndex={response.packIndex}, "
                + $"requestId={response.requestId}, price={response.price} {response.currencyCode}, "
                + $"cards={response.cards?.Count ?? 0}, firstDeckEnsured={response.firstDeckEnsured}, "
                + $"requiresManualReview={response.requiresManualReview}"
        );

        if (!response.success)
        {
            if (response.error == "insufficient_currency")
            {
                ClearPendingPurchase(playerId);
                SetInsolvencyPanelVisible(true);
            }
            else if (response.stage == "validate_request" || response.stage == "validate_pack")
            {
                ClearPendingPurchase(playerId);
                string message = response.error switch
                {
                    "first_pack_requires_warriors" => "CHOOSE THE WARRIORS PACK TO CONTINUE.",
                    "pack_unavailable" => "THIS PACK IS CURRENTLY UNAVAILABLE.",
                    _ => null
                };
                OnlineActionGate.ShowUnavailable(this, message: message);
            }
            else OnlineActionGate.ShowUnavailable(this);

            yield break;
        }

        if (response.requiresManualReview)
        {
            OnlineActionGate.ShowUnavailable(this, message: "THIS PURCHASE COULDN'T BE CONFIRMED. TRY THE SAME PACK AGAIN LATER.");
            yield break;
        }

        if (response.cards == null || response.cards.Count == 0)
        {
            Debug.LogError("[MarketplaceManager] Pack purchase returned no cards.");
            OnlineActionGate.ShowUnavailable(this);
            yield break;
        }

        if (!openLibraryAfterPurchase) ClearPendingPurchase(playerId);
        SceneLoadingOverlay.Hide();
        yield return StartCoroutine(AnimateCards(response.cards));
        yield return StartCoroutine(GetPlayerCurrencyBalance());

        Debug.LogWarning(
            $"[MarketplaceManager] Pack opening complete: packIndex={response.packIndex}, "
                + $"requestId={response.requestId}, cards={response.cards.Count}"
        );

        if (openLibraryAfterPurchase)
        {
            if (!OnlineActionGate.TryProceed(this)) yield break;
            SceneLoadingOverlay.Show();

            System.Threading.Tasks.Task<TutorialStateResponse> stateTask =
                OnlineActionGate.AwaitResponseAsync(tutorialService.RefreshCurrentPlayerStateAsync());
            yield return new WaitUntil(() => stateTask.IsCompleted);

            TutorialStateResponse verifiedState = stateTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                ? stateTask.Result : null;
            bool tutorialPurchaseVerified = verifiedState != null
                && verifiedState.success
                && verifiedState.gates?.safeCardDeckState == true
                && verifiedState.gates.needsFirstPack == false;
            if (!tutorialPurchaseVerified)
            {
                Debug.LogWarning($"[MarketplaceManager] First pack verification failed: stage={verifiedState?.stage}, error={verifiedState?.error}");
                OnlineActionGate.ShowUnavailable(this);
                yield break;
            }

            ClearPendingPurchase(playerId);
            tutorialState = verifiedState;
            firstPackTutorialActive = false;
            marketplaceTutorialController.Begin(tutorialState);
            SetBackBlocked(false);
            Debug.LogWarning(
                $"[MarketplaceManager] Tutorial pack purchase complete; returning to Main scene '{postTutorialSceneName}'."
            );
            SceneLoadingOverlay.Hide();
            SceneManager.LoadScene(postTutorialSceneName);
        }
        else
        {
            Debug.LogWarning("[MarketplaceManager] Pack purchase complete; staying in Marketplace.");
        }
    }

    private IEnumerator AnimateCards(List<GeneratedCard> generatedCards)
    {
        for (int index = 0; index < generatedCards.Count; index++)
        {
            GeneratedCard card = generatedCards[index];
            Debug.LogWarning($"[MarketplaceManager] Showing purchased card: {card.PersonName} ({card.CardID})");

            yield return StartCoroutine(
                cardGenerator.ShowCardOnScreen(
                    card.StyleID,
                    card.PersonName,
                    card.CardPicture,
                    ResolveCardColor(card),
                    card.Level
                )
            );

            if (index < generatedCards.Count - 1)
            {
                yield return new WaitForSeconds(0.5f);
            }
        }
    }

    private static Color32 ResolveCardColor(GeneratedCard card)
    {
        if (card?.Color == null || card.Color.Length < 3)
        {
            return new Color32(255, 255, 255, 255);
        }

        return new Color32(
            (byte)Mathf.Clamp(card.Color[0], 0, 255),
            (byte)Mathf.Clamp(card.Color[1], 0, 255),
            (byte)Mathf.Clamp(card.Color[2], 0, 255),
            255
        );
    }

    public void CloseInsolvencyPanel()
    {
        SetInsolvencyPanelVisible(false);
    }

    private void SetInsolvencyPanelVisible(bool visible)
    {
        if (insolvencyPanel != null)
        {
            insolvencyPanel.SetActive(visible);
        }
        RefreshTutorialPurchaseUi();
    }

    private IEnumerator GetPlayerCurrencyBalance()
    {
        if (!OnlineActionGate.TryProceed(this))
        {
            hasCurrencyBalance = false;
            yield break;
        }
        var request = new GetUserInventoryRequest();
        bool isCompleted = false;
        bool failed = false;

        PlayFabClientAPI.GetUserInventory(
            request,
            result =>
            {
                if (isCompleted) return;
                currentCurrencyBalance = result.VirtualCurrency != null
                    && result.VirtualCurrency.TryGetValue(MainCurrencyCode, out int balance) ? balance : 0;
                hasCurrencyBalance = true;
                ShowCurrencyBalance(currentCurrencyBalance);

                isCompleted = true;
            },
            error =>
            {
                if (isCompleted) return;
                Debug.LogWarning("[MarketplaceManager] Currency balance unavailable: " + error.GenerateErrorReport());
                failed = true;
                isCompleted = true;
            }
        );

        float deadline = Time.realtimeSinceStartup + OnlineActionGate.ResponseWaitSeconds;
        yield return new WaitUntil(() => isCompleted || Time.realtimeSinceStartup >= deadline);
        if (!isCompleted || failed)
        {
            isCompleted = true;
            hasCurrencyBalance = false;
            OnlineActionGate.ShowUnavailable(this);
        }
    }

    private void ShowCurrencyBalance(int balance)
    {
        if (loveValue != null)
        {
            loveValue.text = Mathf.Max(0, balance).ToString();
        }
    }

    private static bool TryGetPendingPurchase(string playerId, out int packIndex, out string requestId)
    {
        packIndex = -1;
        requestId = null;
        if (string.IsNullOrEmpty(playerId)) return false;
        string saved = PlayerPrefs.GetString(PendingPurchasePrefix + playerId);
        int separator = saved.IndexOf(':');
        if (separator <= 0 || !int.TryParse(saved.Substring(0, separator), out packIndex)) return false;
        requestId = saved.Substring(separator + 1);
        return !string.IsNullOrEmpty(requestId);
    }

    private static string GetOrBeginPurchase(string playerId, int packIndex)
    {
        if (TryGetPendingPurchase(playerId, out int savedPack, out string savedId))
            return savedPack == packIndex ? savedId : null;
        string requestId = Guid.NewGuid().ToString();
        PlayerPrefs.SetString(PendingPurchasePrefix + playerId, $"{packIndex}:{requestId}");
        PlayerPrefs.Save();
        return requestId;
    }

    private static void ClearPendingPurchase(string playerId)
    {
        PlayerPrefs.DeleteKey(PendingPurchasePrefix + playerId);
        PlayerPrefs.Save();
    }

    private void SetPurchaseConfirmationVisible(bool visible)
    {
        if (purchaseConfirmationPanel != null)
        {
            if (purchasePackPreview != null)
            {
                Image artwork = visible ? FindClientPack(pendingPackIndex)?.shopArtwork : null;
                purchasePackPreview.sprite = artwork != null ? artwork.sprite : null;
                purchasePackPreview.enabled = purchasePackPreview.sprite != null;
            }
            purchaseConfirmationPanel.SetActive(visible);
        }
        RefreshTutorialPurchaseUi();
    }

    private void RefreshTutorialPurchaseUi()
    {
        bool insolvencyVisible = insolvencyPanel != null && insolvencyPanel.activeInHierarchy;
        marketplaceTutorialController?.SetPurchaseUiVisible(isPurchasingPack || IsPurchaseConfirmationVisible() || insolvencyVisible);
    }

    private bool CanSelectPack(int packIndex) => FindClientPack(packIndex) != null
        && (!firstPackTutorialActive
            || (marketplaceTutorialController?.CanSelectPack == true && tutorialState?.gates?.requiredFirstPackIndex == packIndex));

    private bool ShouldOpenLibraryAfterPurchase()
    {
        return firstPackTutorialActive || tutorialState?.gates?.needsFirstPack == true;
    }

    private bool IsPurchaseConfirmationVisible()
    {
        return purchaseConfirmationPanel != null && purchaseConfirmationPanel.activeInHierarchy;
    }

    private bool HasEnoughClientCurrencyForPack(int packIndex)
    {
        return !hasCurrencyBalance || currentCurrencyBalance >= GetClientPackPrice(packIndex);
    }

    private int GetClientPackPrice(int packIndex)
    {
        ClientPackPrice pack = FindClientPack(packIndex);
        return pack != null && pack.price > 0 ? pack.price : DefaultPackPrice;
    }

    private ClientPackPrice FindClientPack(int packIndex) =>
        clientPackPrices?.Find(pack => pack != null && pack.packIndex == packIndex);

    private IEnumerator LoadMarketplaceTutorialState()
    {
        System.Threading.Tasks.Task<TutorialStateResponse> stateTask =
            OnlineActionGate.AwaitResponseAsync(tutorialService.GetCurrentPlayerStateAsync());
        if (!stateTask.IsCompleted)
        {
            yield return new WaitUntil(() => stateTask.IsCompleted);
        }

        tutorialState = stateTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? stateTask.Result : null;
        if (tutorialState == null || !tutorialState.success
            || (tutorialState.gates?.needsFirstPack == true && !tutorialState.gates.requiredFirstPackIndex.HasValue))
        {
            FailClosed(
                $"Tutorial state load failed: stage={tutorialState?.stage}, error={tutorialState?.error}"
            );
            tutorialState = null;
            yield break;
        }
    }

    private void ApplyResolvedTutorialPresentation(TutorialStateResponse state)
    {
        firstPackTutorialActive = state?.gates?.needsFirstPack == true;
        SetBackBlocked(firstPackTutorialActive);
        SetMarketplaceContentVisible(
            showIntro: !firstPackTutorialActive,
            showShop: firstPackTutorialActive
        );
    }

    private void SetMarketplaceContentVisible(bool showIntro, bool showShop)
    {
        if (introScreen != null) introScreen.SetActive(showIntro);
        if (shopScreen != null) shopScreen.SetActive(showShop);
    }

    private void FailClosed(string reason)
    {
        SetMarketplaceContentVisible(showIntro: false, showShop: false);
        SetBackBlocked(true);
        marketplaceTutorialController?.Hide();
        if (OnlineActionGate.ShowUnavailable(this, OnlineActionGate.ReturnToMain)) SceneLoadingOverlay.Hide();
        else
        {
            SceneLoadingOverlay.ShowWithMessage("CONNECTION ERROR");
        }
        Debug.LogError($"[MarketplaceManager] {reason}");
    }

    private void SetBackBlocked(bool blocked)
    {
        if (backButton != null)
        {
            backButton.SetActive(!blocked);
        }
    }
}
