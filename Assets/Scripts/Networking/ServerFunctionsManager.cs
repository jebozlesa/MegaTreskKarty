using System;
using System.Collections;
using PlayFab;
using PlayFab.CloudScriptModels;
using UnityEngine;

public class ServerFunctionsManager : MonoBehaviour
{
    private const string MatchStateFunctionMissingMessage =
        "No function named getMatchState was found to execute";
    private const string AttackCountsNotInitializedMessage =
        "Attack counts not initialized - select card first!";
    private static bool VerboseFunctionLogs => false;
    private static readonly Action<ExecuteFunctionResult> NoOpCallback = _ => { };

    [Header("Network Error Indicator")]
    [Tooltip("GameObject ktorý sa zobrazí pri network error (napr. Image s error ikonou)")]
    public GameObject networkErrorIndicator;

    [Header("Retry Settings")]
    [Tooltip("Počet pokusov pri network error")]
    public int maxRetries = 3;

    [Tooltip("Delay medzi pokusmi v sekundách")]
    public float retryDelay = 1f;

    private bool isShuttingDown;
    private bool CanProcessCallbacks => this != null && !isShuttingDown && isActiveAndEnabled;

    private static void LogVerbose(string message)
    {
        if (VerboseFunctionLogs)
        {
            Debug.Log(message);
        }
    }

    private static void LogVerboseWarning(string message)
    {
        if (VerboseFunctionLogs)
        {
            Debug.LogWarning(message);
        }
    }

    private static bool ShouldAlwaysLogFunction(string functionName)
    {
        return string.Equals(functionName, "leaveRoom", StringComparison.OrdinalIgnoreCase)
            || string.Equals(functionName, "getMatchState", StringComparison.OrdinalIgnoreCase)
            || string.Equals(functionName, "cancelMatchmaking", StringComparison.OrdinalIgnoreCase);
    }

    // Nová funkcia: načítanie balíčkov hráčov do miestnosti
    public async System.Threading.Tasks.Task<ExecuteFunctionResult> LoadPlayerDecksIntoRoomAsync(
        string playerId,
        string roomCode
    )
    {
        var tcs = new System.Threading.Tasks.TaskCompletionSource<ExecuteFunctionResult>();
        var parameters = new { playerId = playerId, roomCode = roomCode };
        CallFunction(
            "loadPlayerDecksIntoRoom",
            parameters,
            result =>
            {
                tcs.SetResult(result);
            }
        );
        return await tcs.Task;
    }

    // Univerzálne volanie PlayFab funkcie
    public void CallFunction(
        string functionName,
        object parameters,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;
        if (!CanProcessCallbacks)
        {
            callback(null);
            return;
        }

        LogVerboseWarning(
            $"CallFunction: {functionName}, parameters: {Newtonsoft.Json.JsonConvert.SerializeObject(parameters)}"
        );
        if (ShouldAlwaysLogFunction(functionName))
        {
            Debug.Log(
                $"[ServerFunctionsManager] ExecuteFunction request: {functionName}, parameters={Newtonsoft.Json.JsonConvert.SerializeObject(parameters)}"
            );
        }

        var request = new ExecuteFunctionRequest
        {
            FunctionName = functionName,
            FunctionParameter = parameters,
            GeneratePlayStreamEvent = true,
        };

        PlayFabCloudScriptAPI.ExecuteFunction(
            request,
            result => HandleFunctionSuccess(functionName, result, callback),
            error => HandleFunctionError(functionName, error, callback)
        );
    }

    private void HandleFunctionSuccess(
        string functionName,
        ExecuteFunctionResult result,
        Action<ExecuteFunctionResult> callback
    )
    {
        if (!CanProcessCallbacks)
        {
            callback?.Invoke(null);
            return;
        }

        LogVerboseWarning(
            $"ExecuteFunction result: {Newtonsoft.Json.JsonConvert.SerializeObject(result.FunctionResult)}"
        );
        if (ShouldAlwaysLogFunction(functionName))
        {
            Debug.Log(
                $"[ServerFunctionsManager] ExecuteFunction success: {functionName}, result={Newtonsoft.Json.JsonConvert.SerializeObject(result.FunctionResult)}"
            );
        }

        HideNetworkError();
        callback?.Invoke(result);
    }

    private void HandleFunctionError(
        string functionName,
        PlayFabError error,
        Action<ExecuteFunctionResult> callback
    )
    {
        if (!CanProcessCallbacks)
        {
            callback?.Invoke(null);
            return;
        }

        // Transient cloud/network failures are often resolved by retry.
        string errorReport = error?.GenerateErrorReport() ?? string.Empty;
        Debug.LogWarning(errorReport);
        if (ShouldAlwaysLogFunction(functionName))
        {
            Debug.LogError(
                $"[ServerFunctionsManager] ExecuteFunction error: {functionName}, error={errorReport}"
            );
        }

        if (ShouldShowNetworkError(functionName, errorReport))
        {
            ShowNetworkError($"Server error: {functionName}");
        }
        else
        {
            HideNetworkError();
            Debug.LogWarning(
                $"[ServerFunctionsManager] Suppressed network indicator for expected {functionName} error"
            );
        }

        callback?.Invoke(null);
    }

    public void JoinOrCreateRoom(
        string playerId,
        string username,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;
        LogVerboseWarning(
            $"JoinOrCreateRoom called with playerId: {playerId}, username: {username}"
        );
        var parameters = new { playerId = playerId, username = username };
        CallFunction("joinOrCreateRoom", parameters, callback);
    }

    public void GetActiveMatchCount(Action<ExecuteFunctionResult> callback)
    {
        if (!CanProcessCallbacks)
        {
            callback(null);
            return;
        }

        // The lobby count is optional and must not affect the shared network indicator.
        var request = new ExecuteFunctionRequest
        {
            FunctionName = "getActiveMatchCount",
            FunctionParameter = new { },
            GeneratePlayStreamEvent = false,
        };
        PlayFabCloudScriptAPI.ExecuteFunction(request, result =>
        {
            if (result?.Error != null)
            {
                Debug.LogWarning($"[Lobby] Active fights unavailable: getActiveMatchCount returned {result.Error.Error}");
                callback(null);
                return;
            }
            callback(result);
        }, error =>
        {
            Debug.LogWarning($"[Lobby] Active fights unavailable: getActiveMatchCount failed with {error.Error}");
            callback(null);
        });
    }

    public void GetMatchState(
        string roomCode,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        if (string.IsNullOrEmpty(roomCode) || string.IsNullOrEmpty(playerId))
        {
            Debug.LogError("GetMatchState: roomCode and playerId are required!");
            callback?.Invoke(null);
            return;
        }

        Debug.Log(
            $"[ServerFunctionsManager] GetMatchState requested: roomCode={roomCode}, playerId={playerId}"
        );
        var parameters = new { roomCode, playerId };

        CallMatchStateFunction(parameters, callback, maxRetries);
    }

    public void CancelMatchmaking(
        string playerId,
        string roomCode,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        Debug.Log(
            $"[ServerFunctionsManager] CancelMatchmaking requested: playerId={playerId}, roomCode={roomCode}"
        );
        var parameters = new { playerId, roomCode };

        CallFunctionWithRetry("cancelMatchmaking", parameters, callback);
    }

    // Nová funkcia: aktualizácia informácií o hráčovi
    public void UpdatePlayerInfo(
        string playerId,
        string username,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;
        LogVerboseWarning(
            $"UpdatePlayerInfo called with playerId: {playerId}, username: {username}"
        );
        var parameters = new { playerId = playerId, username = username };
        CallFunction("updatePlayerInfo", parameters, callback);
    }

    public void LeaveRoom(string playerId, string roomCode, Action<ExecuteFunctionResult> callback = null)
    {
        Debug.LogWarning($"[ServerFunctionsManager] LeaveRoom requested: playerId={playerId}, roomCode={roomCode}");
        var parameters = new { playerId, roomCode };
        CallFunctionWithRetry("leaveRoom", parameters, callback ?? NoOpCallback);
    }

    public void Heartbeat(string playerId, string roomCode, Action<ExecuteFunctionResult> callback = null)
    {
        LogVerbose($"Heartbeat: playerId={playerId}, roomCode={roomCode}");
        var parameters = new { playerId, roomCode };
        CallFunction(
            "heartbeat",
            parameters,
            callback
                ?? (
                    result =>
                    {
                        // Tichý callback - heartbeat nemusí mať výstup
                        if (result == null)
                        {
                            Debug.LogWarning("Heartbeat failed");
                        }
                    }
                )
        );
    }

    // Nová funkcia: cleanup starých miestností
    public void CleanupRooms(Action<ExecuteFunctionResult> callback = null)
    {
        Debug.Log("CleanupRooms called");
        var parameters = new { }; // Prázdne parametre
        CallFunction(
            "cleanupRooms",
            parameters,
            callback
                ?? (
                    result =>
                    {
                        if (result != null && result.FunctionResult != null)
                        {
                            Debug.Log($"Cleanup result: {result.FunctionResult}");
                        }
                    }
                )
        );
    }

    // Nová funkcia: získanie deckov v miestnosti cez getRoomDecks
    public void GetRoomDecks(string roomCode, string playerId, Action<ExecuteFunctionResult> callback)
    {
        callback ??= NoOpCallback;
        LogVerboseWarning($"GetRoomDecks called with roomCode: {roomCode}");
        var parameters = new { roomCode, playerId };
        CallFunction("getRoomDecks", parameters, callback);
    }

    public void MarkMatchStartupReady(string roomCode, string playerId, Action<ExecuteFunctionResult> callback)
    {
        Debug.LogWarning($"[ServerFunctionsManager] Startup ready requested: room={roomCode}, player={playerId}");
        CallFunctionWithRetry("markMatchStartupReady", new { roomCode, playerId }, callback);
    }

    public void SetSelectedCard(
        string roomCode,
        string playerId,
        SelectedCardData cardData,
        string inputWindowToken,
        Action<ExecuteFunctionResult> callback
    )
    {
        if (cardData == null)
        {
            Debug.LogError("SetSelectedCard: cardData is null!");
            callback?.Invoke(null);
            return;
        }

        if (string.IsNullOrEmpty(roomCode) || string.IsNullOrEmpty(playerId))
        {
            Debug.LogError("SetSelectedCard: roomCode or playerId missing!");
            callback?.Invoke(null);
            return;
        }

        LogVerboseWarning(
            $"SetSelectedCard called with roomCode: {roomCode}, playerId: {playerId}, cardId: {cardData.cardId}"
        );
        var parameters = new
        {
            roomCode,
            playerId,
            inputWindowToken,
            card = new
            {
                cardId = cardData.cardId,
                name = cardData.name,
                image = cardData.image,
                level = cardData.level,
                health = cardData.health,
                maxHealth = cardData.maxHealth,
                styleId = cardData.styleId,
                strength = cardData.strength,
                speed = cardData.speed,
                attack = cardData.attack,
                defense = cardData.defense,
                knowledge = cardData.knowledge,
                charisma = cardData.charisma,
                experience = cardData.experience,
                attack1 = cardData.attack1,
                attack2 = cardData.attack2,
                attack3 = cardData.attack3,
                attack4 = cardData.attack4,
                color = cardData.color ?? new int[] { 255, 255, 255 },
            },
        };

        // Use retry for this request because it can fail when a player leaves the room.
        CallFunctionWithRetry("setSelectedCard", parameters, callback);
    }

    // Legacy note: selected-card refresh and replacement flow now use getMatchState.
    // Do not add new client flow-control calls to getSelectedCards/clearSelectedCards/clearBattleData.

    // ============================================================
    // V8: Attack counts (server auto-init and auto-decrement)
    // ============================================================
    // Removed: CalculateAttackCounts() because the server auto-initializes counts in setSelectedCard.
    // Removed: DecrementAttackCount() because the server auto-decrements counts in executeBattle.

    /// <summary>
    /// Načíta persisted attack counts z MongoDB (read-only)
    /// Server automaticky inicializuje counts pri setSelectedCard
    /// Server automaticky decrementuje counts pri executeBattle
    /// </summary>
    public void GetAttackCounts(
        string roomCode,
        string playerId,
        string cardId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"[ServerFunctionsManager] GetAttackCounts: roomCode={roomCode}, playerId={playerId}, cardId={cardId}"
        );
        var parameters = new
        {
            roomCode = roomCode,
            playerId = playerId,
            cardId = cardId,
        };
        // Retry because attack counts are critical for the UI.
        CallFunctionWithRetry("getAttackCounts", parameters, callback);
    }

    /// <summary>
    /// Odošle útok na server a vráti výsledok battle
    /// </summary>
    public void ExecuteBattle(
        string roomCode,
        string playerId,
        AttackSubmission attackData,
        string inputWindowToken,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning($"ExecuteBattle called for room: {roomCode}, player: {playerId}");

        var parameters = new
        {
            roomCode = roomCode,
            playerId = playerId,
            attackData = attackData,
            inputWindowToken,
        };

        // Retry because executeBattle is the most critical battle request.
        CallFunctionWithRetry("executeBattle", parameters, callback);
    }

    /// <summary>
    /// Polling status po submitnuti utoku cez dedicated getBattleStatus endpoint.
    /// </summary>
    public void GetBattleStatus(
        string roomCode,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning($"GetBattleStatus called for room: {roomCode}, player: {playerId}");

        var parameters = new { roomCode = roomCode, playerId = playerId };

        CallFunctionWithRetry("getBattleStatus", parameters, callback);
    }

    /// <summary>
    /// Označí hráča ako ready pre ďalší turn
    /// </summary>
    public void MarkReadyForNextTurn(
        string roomCode,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning($"MarkReadyForNextTurn called for room: {roomCode}, player: {playerId}");

        var parameters = new { roomCode = roomCode, playerId = playerId };

        // Retry because turn synchronization is critical.
        CallFunctionWithRetry("markReadyForNextTurn", parameters, callback);
    }

    public void MarkReplacementReady(string roomCode, string playerId, string inputWindowToken,
        Action<ExecuteFunctionResult> callback)
    {
        CallFunctionWithRetry("markReplacementReady", new { roomCode, playerId, inputWindowToken }, callback);
    }

    // Legacy note: next-turn readiness polling now uses getMatchState.

    /// <summary>
    /// Zobraz network error indikátor
    /// </summary>
    public void CreateRoyalRumbleSession(
        string playerId,
        string username,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning($"CreateRoyalRumbleSession called for player: {playerId}");
        var parameters = new { playerId = playerId, username = username };

        CallFunctionWithRetry("createRoyalRumbleSession", parameters, callback);
    }

    public void GetRoyalRumbleSession(
        string sessionId,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"GetRoyalRumbleSession called for session: {sessionId}, player: {playerId}"
        );
        var parameters = new { sessionId = sessionId, playerId = playerId };

        CallFunctionWithRetry("getRoyalRumbleSession", parameters, callback);
    }

    public void LoadRoyalRumblePlayerDeck(
        string sessionId,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"LoadRoyalRumblePlayerDeck called for session: {sessionId}, player: {playerId}"
        );
        var parameters = new { sessionId = sessionId, playerId = playerId };

        CallFunctionWithRetry("loadRoyalRumblePlayerDeck", parameters, callback);
    }

    public void LoadRoyalRumbleEnemyDeck(
        string sessionId,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"LoadRoyalRumbleEnemyDeck called for session: {sessionId}, player: {playerId}"
        );
        var parameters = new { sessionId = sessionId, playerId = playerId };

        CallFunctionWithRetry("loadRoyalRumbleEnemyDeck", parameters, callback);
    }

    public void SelectRoyalRumbleCard(
        string sessionId,
        string playerId,
        string cardId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"SelectRoyalRumbleCard called for session: {sessionId}, player: {playerId}, card: {cardId}"
        );
        var parameters = new
        {
            sessionId = sessionId,
            playerId = playerId,
            cardId = cardId,
        };

        CallFunctionWithRetry("selectRoyalRumbleCard", parameters, callback);
    }

    public void SubmitRoyalRumbleAttack(
        string sessionId,
        string playerId,
        int attackSlot,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"SubmitRoyalRumbleAttack called for session: {sessionId}, player: {playerId}, slot: {attackSlot}"
        );
        var parameters = new
        {
            sessionId = sessionId,
            playerId = playerId,
            attackSlot = attackSlot,
        };

        CallFunctionWithRetry("submitRoyalRumbleAttack", parameters, callback);
    }

    public void CreateCampaignSession(
        string playerId,
        string campaignId,
        int campaignLevel,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"CreateCampaignSession called for player: {playerId}, campaign: {campaignId}, level: {campaignLevel}"
        );
        var parameters = new
        {
            playerId = playerId,
            campaignId = campaignId,
            campaignLevel = campaignLevel,
        };

        CallFunctionWithRetry("createCampaignSession", parameters, callback);
    }

    public void GetCampaignProgress(
        string playerId,
        string campaignId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"GetCampaignProgress called for player: {playerId}, campaign: {campaignId}"
        );
        var parameters = new { playerId = playerId, campaignId = campaignId };

        CallFunctionWithRetry("getCampaignProgress", parameters, callback);
    }

    public void LoadCampaignPlayerDeck(
        string sessionId,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"LoadCampaignPlayerDeck called for session: {sessionId}, player: {playerId}"
        );
        var parameters = new { sessionId = sessionId, playerId = playerId };

        CallFunctionWithRetry("loadCampaignPlayerDeck", parameters, callback);
    }

    public void LoadCampaignEnemyDeck(
        string sessionId,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"LoadCampaignEnemyDeck called for session: {sessionId}, player: {playerId}"
        );
        var parameters = new { sessionId = sessionId, playerId = playerId };

        CallFunctionWithRetry("loadCampaignEnemyDeck", parameters, callback);
    }

    public void SelectCampaignCard(
        string sessionId,
        string playerId,
        string cardId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"SelectCampaignCard called for session: {sessionId}, player: {playerId}, card: {cardId}"
        );
        var parameters = new
        {
            sessionId = sessionId,
            playerId = playerId,
            cardId = cardId,
        };

        CallFunctionWithRetry("selectCampaignCard", parameters, callback);
    }

    public void SubmitCampaignAttack(
        string sessionId,
        string playerId,
        int attackSlot,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"SubmitCampaignAttack called for session: {sessionId}, player: {playerId}, slot: {attackSlot}"
        );
        var parameters = new
        {
            sessionId = sessionId,
            playerId = playerId,
            attackSlot = attackSlot,
        };

        CallFunctionWithRetry("submitCampaignAttack", parameters, callback);
    }

    public void AbandonRoyalRumbleSession(
        string sessionId,
        string playerId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        LogVerboseWarning(
            $"AbandonRoyalRumbleSession called for session: {sessionId}, player: {playerId}"
        );
        var parameters = new { sessionId = sessionId, playerId = playerId };

        CallFunctionWithRetry("abandonRoyalRumbleSession", parameters, callback);
    }

    public void GetLibraryDeckState(string playerId, Action<ExecuteFunctionResult> callback)
    {
        callback ??= NoOpCallback;

        var parameters = new { playerId = playerId };
        CallFunctionWithRetry("getLibraryDeckState", parameters, callback);
    }

    public void GetModeEntryState(string playerId, string contextId, Action<ExecuteFunctionResult> callback)
    {
        Debug.LogWarning($"[ServerFunctionsManager] GetModeEntryState: player={playerId}, context={contextId}");
        CallFunctionWithRetry("getModeEntryState", new { playerId, contextId }, callback);
    }

    public void GetLeaderboardState(
        string playerId,
        string mode,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;
        Debug.LogWarning($"[ServerFunctionsManager] GetLeaderboardState: player={playerId}, mode={mode}");
        CallFunctionWithRetry("getLeaderboardState", new { playerId, mode }, callback);
    }

    public void CreateLibraryDeck(
        string playerId,
        string contextId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        var parameters = new { playerId = playerId, contextId = contextId };
        CallFunction("createLibraryDeck", parameters, callback);
    }

    public void SetActiveLibraryDeck(
        string playerId,
        string contextId,
        string deckId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        var parameters = new
        {
            playerId = playerId,
            contextId = contextId,
            deckId = deckId,
        };
        CallFunction("setActiveLibraryDeck", parameters, callback);
    }

    public void SwapLibraryDeckCard(
        string playerId,
        string contextId,
        string deckId,
        string oldCardId,
        string newCardId,
        string tutorialRequestId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        var parameters = new
        {
            playerId = playerId,
            contextId = contextId,
            deckId = deckId,
            oldCardId = oldCardId,
            newCardId = newCardId,
            tutorialRequestId = tutorialRequestId,
        };
        CallFunction("swapLibraryDeckCard", parameters, callback);
    }

    private void ShowNetworkError(string errorMessage = "Network error")
    {
        if (networkErrorIndicator != null)
        {
            networkErrorIndicator.SetActive(true);
            Debug.LogWarning($"[ServerFunctionsManager] Network error shown: {errorMessage}");
        }
    }

    public void ShowNetworkErrorIndicator(string errorMessage = "Network error")
    {
        ShowNetworkError(errorMessage);
    }

    /// <summary>
    /// Skry network error indikátor
    /// </summary>
    private void HideNetworkError()
    {
        if (networkErrorIndicator != null && networkErrorIndicator.activeSelf)
        {
            networkErrorIndicator.SetActive(false);
            Debug.LogWarning("[ServerFunctionsManager] Network error hidden - connection OK");
        }
    }

    public void HideNetworkErrorIndicator()
    {
        HideNetworkError();
    }

    /// <summary>
    /// Zavolá funkciu s retry mechanikou pri network error
    /// </summary>
    public void CallFunctionWithRetry(
        string functionName,
        object parameters,
        Action<ExecuteFunctionResult> callback,
        int retriesLeft = -1
    )
    {
        if (!CanProcessCallbacks)
        {
            callback?.Invoke(null);
            return;
        }

        if (retriesLeft == -1)
            retriesLeft = maxRetries;

        CallFunction(
            functionName,
            parameters,
            result =>
            {
                if (!CanProcessCallbacks)
                {
                    callback?.Invoke(null);
                    return;
                }

                if (result != null)
                {
                    // Úspech!
                    callback?.Invoke(result);
                }
                else if (retriesLeft > 0)
                {
                    // Neúspech - skús znova
                    Debug.LogWarning(
                        $"[ServerFunctionsManager] Retrying {functionName} ({retriesLeft} attempts left)..."
                    );
                    StartCoroutine(
                        RetryAfterDelay(functionName, parameters, callback, retriesLeft - 1)
                    );
                }
                else
                {
                    // Vyčerpané pokusy
                    Debug.LogError(
                        $"[ServerFunctionsManager] Failed: {functionName} failed after {maxRetries} retries!"
                    );
                    callback?.Invoke(null);
                }
            }
        );
    }

    /// <summary>
    /// Počká a potom retry
    /// </summary>
    private IEnumerator RetryAfterDelay(
        string functionName,
        object parameters,
        Action<ExecuteFunctionResult> callback,
        int retriesLeft
    )
    {
        yield return new WaitForSeconds(retryDelay);
        if (!CanProcessCallbacks)
        {
            callback?.Invoke(null);
            yield break;
        }

        CallFunctionWithRetry(functionName, parameters, callback, retriesLeft);
    }

    private void CallMatchStateFunction(
        object parameters,
        Action<ExecuteFunctionResult> callback,
        int retriesLeft
    )
    {
        if (!CanProcessCallbacks)
        {
            callback?.Invoke(null);
            return;
        }

        Debug.Log(
            $"[ServerFunctionsManager] ExecuteFunction request: getMatchState, parameters={Newtonsoft.Json.JsonConvert.SerializeObject(parameters)}, retriesLeft={retriesLeft}"
        );
        var request = new ExecuteFunctionRequest
        {
            FunctionName = "getMatchState",
            FunctionParameter = parameters,
            GeneratePlayStreamEvent = true,
        };

        PlayFabCloudScriptAPI.ExecuteFunction(
            request,
            result => HandleFunctionSuccess("getMatchState", result, callback),
            error => HandleMatchStateError(parameters, callback, retriesLeft, error)
        );
    }

    private void HandleMatchStateError(
        object parameters,
        Action<ExecuteFunctionResult> callback,
        int retriesLeft,
        PlayFabError error
    )
    {
        if (!CanProcessCallbacks)
        {
            callback?.Invoke(null);
            return;
        }

        string errorReport = error?.GenerateErrorReport() ?? string.Empty;
        bool isMissingFunction =
            errorReport.IndexOf(
                MatchStateFunctionMissingMessage,
                StringComparison.OrdinalIgnoreCase
            ) >= 0;

        if (isMissingFunction)
        {
            Debug.LogError(
                "[ServerFunctionsManager] getMatchState is not registered in PlayFab."
            );
        }

        Debug.LogWarning(errorReport);
        Debug.LogError(
            $"[ServerFunctionsManager] ExecuteFunction error: getMatchState, error={errorReport}"
        );
        ShowNetworkError("Server error: getMatchState");

        if (retriesLeft > 0)
        {
            Debug.LogWarning(
                $"[ServerFunctionsManager] Retrying getMatchState ({retriesLeft} attempts left)..."
            );
            StartCoroutine(RetryMatchStateAfterDelay(parameters, callback, retriesLeft - 1));
        }
        else
        {
            Debug.LogError(
                $"[ServerFunctionsManager] Failed: getMatchState failed after {maxRetries} retries!"
            );
            callback?.Invoke(null);
        }
    }

    private static bool ShouldShowNetworkError(string functionName, string errorReport)
    {
        if (string.IsNullOrEmpty(errorReport))
        {
            return true;
        }

        if (
            string.Equals(functionName, "getAttackCounts", StringComparison.OrdinalIgnoreCase)
            && errorReport.IndexOf(
                AttackCountsNotInitializedMessage,
                StringComparison.OrdinalIgnoreCase
            ) >= 0
        )
        {
            return false;
        }

        return true;
    }

    private IEnumerator RetryMatchStateAfterDelay(
        object parameters,
        Action<ExecuteFunctionResult> callback,
        int retriesLeft
    )
    {
        yield return new WaitForSeconds(retryDelay);
        if (!CanProcessCallbacks)
        {
            callback?.Invoke(null);
            yield break;
        }

        CallMatchStateFunction(parameters, callback, retriesLeft);
    }

    private void OnDestroy()
    {
        isShuttingDown = true;
        StopAllCoroutines();
    }

    // ====================================
    // SERVER-OWNED CARD PACK PURCHASE
    // ====================================

    public void PurchaseCardPack(
        string playerId,
        int packIndex,
        string requestId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        Debug.LogWarning(
            $"[ServerFunctionsManager] PurchaseCardPack: playerId={playerId}, packIndex={packIndex}, requestId={requestId}"
        );

        var parameters = new
        {
            playerId,
            packIndex,
            requestId,
        };

        CallFunction("purchaseCardPack", parameters, callback);
    }

    public void RecyclePlayerCard(
        string playerId,
        string cardId,
        string requestId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        Debug.LogWarning(
            $"[ServerFunctionsManager] RecyclePlayerCard: playerId={playerId}, cardId={cardId}, requestId={requestId}"
        );

        var parameters = new
        {
            playerId,
            cardId,
            requestId,
        };

        CallFunction("recyclePlayerCard", parameters, callback);
    }

    public void GetTutorialState(string playerId, Action<ExecuteFunctionResult> callback)
    {
        callback ??= NoOpCallback;

        Debug.LogWarning($"[ServerFunctionsManager] GetTutorialState: playerId={playerId}");

        var parameters = new
        {
            playerId,
        };

        CallFunctionWithRetry("getTutorialState", parameters, callback);
    }

    public void CompleteTutorialStep(
        string playerId,
        string tutorialId,
        string stepId,
        string requestId,
        Action<ExecuteFunctionResult> callback
    )
    {
        callback ??= NoOpCallback;

        Debug.LogWarning(
            $"[ServerFunctionsManager] CompleteTutorialStep: playerId={playerId}, tutorialId={tutorialId}, stepId={stepId}, requestId={requestId}"
        );

        var parameters = new
        {
            playerId,
            tutorialId,
            stepId,
            requestId,
        };

        CallFunctionWithRetry("completeTutorialStep", parameters, callback);
    }
}
