using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class MultiplayerLobbyUI : MonoBehaviour
{
    private enum MatchmakingState { Idle, Connecting, Waiting, Reconciling, Cancelling, Error, Starting }

    public Button joinButton;
    public ServerFunctionsManager serverFunctionsManager;

    [Header("Missing Room Recovery")]
    [SerializeField]
    private ConfirmDialogController matchUnavailableDialog;

    [Header("Mode Entry Rejection")]
    [SerializeField] private ConfirmDialogController mpDeckUnavailableDialog;
    [SerializeField] private ConfirmDialogController entryCheckUnavailableDialog;

    [Header("Matchmaking Timer")]
    [SerializeField] private GameObject waitingTimerPanel;
    [SerializeField] private TMP_Text waitingTimerText;

    [Header("Active Matches")]
    [SerializeField] private GameObject activeMatchCountPanel;
    [SerializeField] private TMP_Text activeMatchCountText;

    private string playerId;
    private string ownedRoomCode;
    private Coroutine waitForOpponentCoroutine;
    private Coroutine waitingHeartbeatCoroutine;
    private const float WaitingHeartbeatInterval = 5f;
    private const float ActiveMatchCountInterval = 30f;
    private Coroutine activeMatchCountCoroutine;
    private bool activeMatchCountPending;
    private double waitingStartedAt;
    private int displayedWaitingSeconds = -1;
    private int waitingPresenceVersion;
    private bool applicationPaused;
    private bool waitingResumeRequired;
    private TMP_Text joinButtonLabel;
    private MatchmakingState matchmakingState;
    private int matchmakingRequestVersion;
    private bool cancelRequested;
    private bool retryReconciliation;

    private void Start()
    {
        playerId = PlayFabManagerLogin.Instance?.LoggedInPlayerId;
        if (joinButton == null || serverFunctionsManager == null || string.IsNullOrEmpty(playerId))
        {
            Debug.LogError("[Lobby] Missing button, server manager or authenticated player.");
            if (joinButton != null) joinButton.interactable = false;
            return;
        }
        joinButtonLabel = joinButton.GetComponentInChildren<TMP_Text>();
        joinButton.onClick.AddListener(OnJoinClicked);
        ownedRoomCode = PlayerPrefs.GetString("RoomCode", "");
        if (string.IsNullOrEmpty(ownedRoomCode)) ResetMatchmakingUi();
        else ReconcileExistingRoom();
        TryShowPendingMissingRoomNotice();
        serverFunctionsManager.CleanupRooms();
        StartActiveMatchCountRefresh();
    }

    private void OnDestroy()
    {
        matchmakingRequestVersion++;
        if (joinButton != null) joinButton.onClick.RemoveListener(OnJoinClicked);
        StopWaiting();
    }

    private void Update()
    {
        if (waitingTimerPanel != null && waitingTimerPanel.activeSelf)
            RefreshWaitingTimer();
    }

    private void StartActiveMatchCountRefresh()
    {
        if (activeMatchCountCoroutine == null && activeMatchCountText != null && activeMatchCountPanel != null
            && serverFunctionsManager != null && isActiveAndEnabled && !applicationPaused && !string.IsNullOrEmpty(playerId)
            && matchmakingState != MatchmakingState.Starting)
            activeMatchCountCoroutine = StartCoroutine(RefreshActiveMatchCount());
    }

    private void StopActiveMatchCountRefresh()
    {
        if (activeMatchCountCoroutine != null)
        {
            StopCoroutine(activeMatchCountCoroutine);
            activeMatchCountCoroutine = null;
        }
        if (activeMatchCountPanel != null) activeMatchCountPanel.SetActive(false);
    }

    private IEnumerator RefreshActiveMatchCount()
    {
        var interval = new WaitForSecondsRealtime(ActiveMatchCountInterval);
        while (matchmakingState != MatchmakingState.Starting)
        {
            if (!activeMatchCountPending && Application.internetReachability != NetworkReachability.NotReachable)
            {
                activeMatchCountPending = true;
                serverFunctionsManager.GetActiveMatchCount(result => ApplyActiveMatchCount(result?.FunctionResult));
            }
            else if (!activeMatchCountPending)
                activeMatchCountPanel.SetActive(false);
            yield return interval;
        }
    }

    private void ApplyActiveMatchCount(object response)
    {
        activeMatchCountPending = false;
        if (this == null || !isActiveAndEnabled || applicationPaused || matchmakingState == MatchmakingState.Starting) return;

        JObject data = ParseResponse(response);
        JToken count = data?["activeMatchCount"];
        if (data?["success"]?.Type == JTokenType.Boolean && data["success"].Value<bool>()
            && count?.Type == JTokenType.Integer && int.TryParse(count.ToString(), out int total) && total >= 0)
        {
            activeMatchCountText.text = $"ACTIVE MATCHES: {total}";
            activeMatchCountPanel.SetActive(true);
        }
        else activeMatchCountPanel.SetActive(false);
    }

    private void OnEnable() => StartActiveMatchCountRefresh();

    private void OnDisable() => StopActiveMatchCountRefresh();

    private void RefreshWaitingTimer()
    {
        if (waitingTimerText == null) return;
        int elapsedSeconds = (int)System.Math.Max(0, Time.realtimeSinceStartupAsDouble - waitingStartedAt);
        if (elapsedSeconds == displayedWaitingSeconds) return;

        displayedWaitingSeconds = elapsedSeconds;
        waitingTimerText.text = $"{elapsedSeconds / 60:00}:{elapsedSeconds % 60:00}";
    }

    private void SetJoinButtonText(string text)
    {
        if (joinButtonLabel != null) joinButtonLabel.text = text;
    }

    private bool OwnsRequest(int version, string expectedRoom = null)
    {
        return this != null && isActiveAndEnabled && version == matchmakingRequestVersion
            && (expectedRoom == null || (ownedRoomCode == expectedRoom
                && PlayerPrefs.GetString("RoomCode", "") == expectedRoom));
    }

    private void OnJoinClicked()
    {
        switch (matchmakingState)
        {
            case MatchmakingState.Idle: StartMatchmaking(); break;
            case MatchmakingState.Connecting:
            case MatchmakingState.Waiting: RequestCancelMatchmaking(); break;
            case MatchmakingState.Error:
                if (retryReconciliation) ReconcileExistingRoom();
                else if (!string.IsNullOrEmpty(ownedRoomCode)) BeginCancellation();
                else StartMatchmaking();
                break;
        }
    }

    private void ReconcileExistingRoom()
    {
        int version = ++matchmakingRequestVersion;
        string expectedRoom = ownedRoomCode;
        retryReconciliation = true;
        if (!OnlineActionGate.TryProceed(this)) { SetError("Room reconciliation unavailable"); return; }
        SetBusy(MatchmakingState.Reconciling, false);
        StartCoroutine(WatchRequest(version, expectedRoom));
        Debug.LogWarning($"[Lobby] Reconciling room={expectedRoom}, request={version}");
        serverFunctionsManager.GetMatchState(expectedRoom, playerId, result =>
        {
            if (!OwnsRequest(version, expectedRoom)) return;
            object response = result?.FunctionResult;
            if (TryHandleMissingRoom(response, expectedRoom)) return;
            MatchStateDto state = ParseOwnedState(response, expectedRoom);
            if (state == null) { SetError("Room reconciliation failed"); return; }
            if (TryHandleCompletedRoom(state, expectedRoom)) return;
            else if (state.status == "active" && !HasPendingStartupCancellation(expectedRoom)) StartConfirmedBattle(version);
            else { retryReconciliation = false; BeginCancellation(); }
        });
    }

    private void StartMatchmaking()
    {
        if (!OnlineActionGate.TryProceed(this)) return;
        // Keep cancellation intent when retrying a CONNECT whose response was lost.
        int version = ++matchmakingRequestVersion;
        retryReconciliation = false;
        SetBusy(cancelRequested ? MatchmakingState.Cancelling : MatchmakingState.Connecting, !cancelRequested);
        StartCoroutine(WatchRequest(version, null));
        Debug.LogWarning($"[Lobby] CONNECT requested: player={playerId}, request={version}");
        serverFunctionsManager.JoinOrCreateRoom(playerId, PlayerPrefs.GetString("username", playerId), result =>
        {
            if (!OwnsRequest(version)) return;
            JObject response = ParseResponse(result?.FunctionResult);
            if (TryHandleAdmissionRejection(response)) return;
            MatchStateDto state = ParseOwnedState(response, null);
            if (response?["success"]?.Value<bool>() != true || state == null)
            {
                SetError("CONNECT failed; retry will reconcile server membership");
                return;
            }
            ownedRoomCode = state.roomCode;
            PlayerPrefs.SetString("RoomCode", ownedRoomCode);
            PlayerPrefs.SetString("IsWaitingForOpponent", state.status == "waiting" ? "true" : "false");
            Debug.LogWarning($"[Lobby] CONNECT confirmed: room={ownedRoomCode}, status={state.status}");
            if (TryHandleCompletedRoom(state, ownedRoomCode)) return;
            if (cancelRequested) { BeginCancellation(); return; }
            if (state.status == "active") { StartConfirmedBattle(version); return; }
            BeginWaiting(true);
        });
    }

    private bool TryHandleAdmissionRejection(JObject response)
    {
        if (response?["success"]?.Value<bool>() != false
            || response?["playerId"]?.Value<string>() != playerId
            || response?["contextId"]?.Value<string>() != "mp") return false;
        string error = response["error"]?.Value<string>();
        if (error != "deck_unavailable" && error != "mode_entry_check_failed") return false;
        ResetMatchmakingUi();
        Debug.LogWarning($"[Lobby] Admission rejected: player={playerId}, context=mp, error={error}");
        if (error == "mode_entry_check_failed" && OnlineActionGate.ShowUnavailable(this)) return true;
        ConfirmDialogController dialog = error == "deck_unavailable" ? mpDeckUnavailableDialog : entryCheckUnavailableDialog;
        if (dialog != null) dialog.ShowAuthored(() => { });
        else Debug.LogError("[Lobby] Mode-entry rejection popup is not assigned.");
        return true;
    }

    private void RequestCancelMatchmaking()
    {
        cancelRequested = true;
        StopWaiting();
        if (string.IsNullOrEmpty(ownedRoomCode))
        {
            // CONNECT is still in flight. Its callback must supply the exact room to cancel.
            SetBusy(MatchmakingState.Cancelling, false);
            return;
        }
        BeginCancellation();
    }

    private void BeginCancellation()
    {
        StopWaiting();
        waitingResumeRequired = false;
        cancelRequested = true;
        retryReconciliation = false;
        int version = ++matchmakingRequestVersion;
        string expectedRoom = ownedRoomCode;
        if (!OnlineActionGate.TryProceed(this)) { SetError("CANCEL unavailable; room retained for retry"); return; }
        SetBusy(MatchmakingState.Cancelling, false);
        StartCoroutine(WatchRequest(version, expectedRoom));
        Debug.LogWarning($"[Lobby] CANCEL requested: room={expectedRoom}, request={version}");
        if (HasPendingStartupCancellation(expectedRoom))
            serverFunctionsManager.LeaveRoom(playerId, expectedRoom,
                result => ApplyCancellationResponse(result?.FunctionResult, expectedRoom, version));
        else serverFunctionsManager.CancelMatchmaking(playerId, expectedRoom,
            result => ApplyCancellationResponse(result?.FunctionResult, expectedRoom, version));
    }

    private void ApplyCancellationResponse(object response, string expectedRoom, int version)
    {
        if (!OwnsRequest(version, expectedRoom)) return;
        if (TryHandleMissingRoom(response, expectedRoom)) return;
        MatchStateDto state = ParseOwnedState(response, expectedRoom);
        if (state == null) { SetError("CANCEL failed; room retained for retry"); return; }
        if (TryHandleCompletedRoom(state, expectedRoom)) return;
        else if (state.status == "active" && !HasPendingStartupCancellation(expectedRoom)
            && !string.IsNullOrEmpty(state.startup?.startedAt))
        {
            Debug.LogWarning($"[Lobby] CANCEL lost to a match: room={expectedRoom}");
            StartConfirmedBattle(version);
        }
        else SetError("CANCEL not confirmed; room retained for retry", showConnectionNotice: false);
    }

    private static bool HasPendingStartupCancellation(string room)
    {
        return PlayerPrefs.GetString(MultiplayerService.PendingStartupCancellationKey, "") == room;
    }

    private IEnumerator WaitForOpponent(int version, string expectedRoom)
    {
        int presenceVersion = waitingPresenceVersion;
        while (OwnsWaitingPresence(version, expectedRoom, presenceVersion))
        {
            yield return new WaitForSecondsRealtime(1f);
            if (!OwnsWaitingPresence(version, expectedRoom, presenceVersion)) yield break;
            double responseDeadline = Time.realtimeSinceStartupAsDouble + OnlineActionGate.ResponseWaitSeconds;
            bool received = false;
            object response = null;
            serverFunctionsManager.GetMatchState(expectedRoom, playerId, result =>
            {
                response = result?.FunctionResult;
                received = true;
            });
            yield return new WaitUntil(() => received || !OwnsWaitingPresence(version, expectedRoom, presenceVersion)
                || Time.realtimeSinceStartupAsDouble >= responseDeadline);
            if (!OwnsWaitingPresence(version, expectedRoom, presenceVersion)) yield break;
            if (TryHandleMissingRoom(response, expectedRoom))
            {
                waitForOpponentCoroutine = null;
                yield break;
            }
            MatchStateDto state = ParseOwnedState(response, expectedRoom);
            if (state == null)
            {
                waitForOpponentCoroutine = null;
                SetError("Queue poll failed; room retained for cancellation");
                yield break;
            }
            if (state.status != "waiting")
            {
                waitForOpponentCoroutine = null;
                if (TryHandleCompletedRoom(state, expectedRoom)) yield break;
                else StartConfirmedBattle(version);
                yield break;
            }
        }
        waitForOpponentCoroutine = null;
    }

    private void BeginWaiting(bool newSearch)
    {
        StopWaiting();
        if (newSearch) waitingStartedAt = Time.realtimeSinceStartupAsDouble;
        SetBusy(MatchmakingState.Waiting, true);
        waitingResumeRequired = applicationPaused;
        if (applicationPaused) return;
        Debug.LogWarning($"[Lobby] Waiting presence started: room={ownedRoomCode}");
        waitForOpponentCoroutine = StartCoroutine(WaitForOpponent(matchmakingRequestVersion, ownedRoomCode));
        waitingHeartbeatCoroutine = StartCoroutine(WaitingHeartbeatLoop(matchmakingRequestVersion, ownedRoomCode, waitingPresenceVersion));
    }

    private bool OwnsWaitingPresence(int version, string expectedRoom, int presenceVersion)
    {
        return OwnsRequest(version, expectedRoom) && presenceVersion == waitingPresenceVersion
            && matchmakingState == MatchmakingState.Waiting && !cancelRequested && !applicationPaused;
    }

    private IEnumerator WaitingHeartbeatLoop(int version, string expectedRoom, int presenceVersion)
    {
        // Let the coroutine handle be stored before a potentially synchronous failure stops waiting.
        yield return null;
        while (OwnsWaitingPresence(version, expectedRoom, presenceVersion))
        {
            double responseDeadline = Time.realtimeSinceStartupAsDouble + OnlineActionGate.ResponseWaitSeconds;
            bool received = false;
            object response = null;
            serverFunctionsManager.Heartbeat(playerId, expectedRoom, result =>
            {
                response = result?.FunctionResult;
                received = true;
            });
            yield return new WaitUntil(() => received || !OwnsWaitingPresence(version, expectedRoom, presenceVersion)
                || Time.realtimeSinceStartupAsDouble >= responseDeadline);
            if (!OwnsWaitingPresence(version, expectedRoom, presenceVersion)) yield break;
            if (!ApplyWaitingHeartbeatResponse(response, version, expectedRoom, presenceVersion))
            {
                waitingHeartbeatCoroutine = null;
                yield break;
            }
            yield return new WaitForSecondsRealtime(WaitingHeartbeatInterval);
        }
        waitingHeartbeatCoroutine = null;
    }

    private bool ApplyWaitingHeartbeatResponse(object response, int version, string expectedRoom, int presenceVersion)
    {
        if (!OwnsWaitingPresence(version, expectedRoom, presenceVersion)) return false;
        if (TryHandleMissingRoom(response, expectedRoom))
        {
            return false;
        }
        JObject data = ParseResponse(response);
        if (data?["success"]?.Value<bool>() != true || (string)data["roomCode"] != expectedRoom)
        {
            SetError("Waiting heartbeat failed; room retained for cancellation");
            return false;
        }
        if (data["roomCompleted"]?.Value<bool>() == true)
        {
            Debug.LogWarning($"[Lobby] Waiting presence ended; awaiting canonical state: room={expectedRoom}");
            return false;
        }
        return true;
    }

    private void OnApplicationPause(bool paused)
    {
        applicationPaused = paused;
        if (paused) StopActiveMatchCountRefresh();
        else StartActiveMatchCountRefresh();
        if (paused)
        {
            if (matchmakingState != MatchmakingState.Waiting && !waitingResumeRequired) return;
            waitingResumeRequired = true;
            matchmakingRequestVersion++;
            StopWaiting();
            Debug.LogWarning($"[Lobby] Waiting presence paused: room={ownedRoomCode}");
        }
        else if (waitingResumeRequired && !string.IsNullOrEmpty(ownedRoomCode))
        {
            int version = ++matchmakingRequestVersion;
            string expectedRoom = ownedRoomCode;
            retryReconciliation = true;
            SetBusy(MatchmakingState.Reconciling, false);
            StartCoroutine(WatchRequest(version, expectedRoom));
            Debug.LogWarning($"[Lobby] Waiting resume verification: room={expectedRoom}, request={version}");
            serverFunctionsManager.GetMatchState(expectedRoom, playerId,
                result => ApplyWaitingResumeResponse(result?.FunctionResult, expectedRoom, version));
        }
    }

    private void ApplyWaitingResumeResponse(object response, string expectedRoom, int version)
    {
        if (!OwnsRequest(version, expectedRoom) || applicationPaused || matchmakingState != MatchmakingState.Reconciling) return;
        waitingResumeRequired = false;
        if (TryHandleMissingRoom(response, expectedRoom)) return;
        MatchStateDto state = ParseOwnedState(response, expectedRoom);
        if (state == null) { SetError("Waiting resume verification failed; room retained for cancellation"); return; }
        retryReconciliation = false;
        if (TryHandleCompletedRoom(state, expectedRoom)) return;
        else if (state.status == "active") StartConfirmedBattle(version);
        else BeginWaiting(false);
    }

    private static JObject ParseResponse(object response)
    {
        if (response == null) return null;
        try { return response as JObject ?? (response is string text ? JObject.Parse(text) : JObject.FromObject(response)); }
        catch (System.Exception) { return null; }
    }

    private static bool IsMissingRoom(object response, string expectedRoom)
    {
        return BattleContractMapper.IsMissingRoomResult(response, expectedRoom);
    }

    private bool TryHandleMissingRoom(object response, string expectedRoom)
    {
        if (!IsMissingRoom(response, expectedRoom))
        {
            return false;
        }

        ClearOwnedRoom(expectedRoom);
        ShowMissingRoomNotice();
        return true;
    }

    private bool TryHandleCompletedRoom(MatchStateDto state, string expectedRoom)
    {
        if (state?.status != "completed" || state.phase != "completed"
            || state.roomCode != expectedRoom || state.viewerPlayerId != playerId
            || ownedRoomCode != expectedRoom || PlayerPrefs.GetString("RoomCode", "") != expectedRoom)
            return false;

        ClearOwnedRoom(expectedRoom);
        if (state.matchResult?.reason == "timeout" && state.matchResult.winnerPlayerId != playerId)
            ShowMissingRoomNotice();
        return true;
    }

    private bool TryShowPendingMissingRoomNotice()
    {
        if (!MultiplayerMissingRoomNoticeState.Consume(playerId))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(ownedRoomCode))
        {
            Debug.LogWarning(
                $"[Lobby] Discarded pending missing-room notice because another room is owned: room={ownedRoomCode}"
            );
            return false;
        }

        return ShowMissingRoomNotice();
    }

    private bool ShowMissingRoomNotice()
    {
        if (matchUnavailableDialog == null)
        {
            Debug.LogError(
                "[Lobby] matchUnavailableDialog is not assigned; missing-room notice cannot be shown."
            );
            return false;
        }

        matchUnavailableDialog.ShowAuthored(() => { });
        return true;
    }

    private MatchStateDto ParseOwnedState(object response, string expectedRoom)
    {
        try
        {
            MatchStateDto state = BattleContractMapper.ParseMatchStateResult(response);
            if (state == null || string.IsNullOrEmpty(state.roomCode)
                || (expectedRoom != null && state.roomCode != expectedRoom)
                || state.viewerPlayerId != playerId || state.seats == null
                || !state.seats.Any(seat => seat?.playerId == playerId)
                || state.seats.Count != state.playersCount
                || state.seats.Any(seat => string.IsNullOrEmpty(seat?.playerId))
                || state.seats.Select(seat => seat.playerId).Distinct().Count() != state.playersCount)
                return null;
            if (state.status == "active" && state.playersCount == 2 && state.phase != "completed"
                && state.schemaVersion == 2 && state.startup != null
                && System.DateTimeOffset.TryParse(state.startup.matchedAt, out _)) return state;
            if (state.status == "waiting" && state.playersCount == 1 && state.phase == "waiting_for_players") return state;
            if (state.status == "completed" && state.phase == "completed") return state;
            return null;
        }
        catch (System.Exception) { return null; }
    }

    private void ClearOwnedRoom(string expectedRoom)
    {
        if (ownedRoomCode != expectedRoom || PlayerPrefs.GetString("RoomCode", "") != expectedRoom) return;
        PlayerPrefs.DeleteKey("RoomCode");
        PlayerPrefs.DeleteKey("IsWaitingForOpponent");
        if (HasPendingStartupCancellation(expectedRoom))
            PlayerPrefs.DeleteKey(MultiplayerService.PendingStartupCancellationKey);
        PlayerPrefs.Save();
        Debug.LogWarning($"[Lobby] Terminal/missing room acknowledged: room={expectedRoom}");
        ownedRoomCode = null;
        ResetMatchmakingUi();
    }

    private void ResetMatchmakingUi()
    {
        StopWaiting();
        SceneLoadingOverlay.Hide();
        matchmakingState = MatchmakingState.Idle;
        cancelRequested = false;
        retryReconciliation = false;
        waitingResumeRequired = false;
        if (joinButton != null) joinButton.interactable = true;
        SetJoinButtonText("CONNECT");
    }

    private IEnumerator WatchRequest(int version, string expectedRoom)
    {
        yield return new WaitForSecondsRealtime(OnlineActionGate.ResponseWaitSeconds);
        if (OwnsRequest(version, expectedRoom) && (matchmakingState == MatchmakingState.Connecting
            || matchmakingState == MatchmakingState.Reconciling || matchmakingState == MatchmakingState.Cancelling))
        {
            matchmakingRequestVersion++;
            SetError("Request timed out; room intent retained");
        }
    }

    private void SetError(string reason, bool showConnectionNotice = true)
    {
        StopWaiting();
        waitingResumeRequired = false;
        SceneLoadingOverlay.Hide();
        matchmakingState = MatchmakingState.Error;
        if (joinButton != null) joinButton.interactable = true;
        SetJoinButtonText(retryReconciliation || string.IsNullOrEmpty(ownedRoomCode) ? "RETRY" : "RETRY CANCEL");
        if (showConnectionNotice && !OnlineActionGate.ShowUnavailable(this))
            serverFunctionsManager?.ShowNetworkErrorIndicator(reason);
        Debug.LogWarning($"[Lobby] {reason}; room={ownedRoomCode}");
    }

    private void StopWaiting()
    {
        waitingPresenceVersion++;
        if (waitingTimerPanel != null) waitingTimerPanel.SetActive(false);
        displayedWaitingSeconds = -1;
        if (waitForOpponentCoroutine != null)
        {
            StopCoroutine(waitForOpponentCoroutine);
            waitForOpponentCoroutine = null;
        }
        if (waitingHeartbeatCoroutine != null)
        {
            StopCoroutine(waitingHeartbeatCoroutine);
            waitingHeartbeatCoroutine = null;
            Debug.LogWarning($"[Lobby] Waiting presence stopped: room={ownedRoomCode}");
        }
    }

    private void SetBusy(MatchmakingState state, bool canCancel)
    {
        matchmakingState = state;
        bool isWaiting = state == MatchmakingState.Waiting;
        if (waitingTimerPanel != null)
        {
            bool showTimer = isWaiting && !applicationPaused;
            if (showTimer) RefreshWaitingTimer();
            waitingTimerPanel.SetActive(showTimer);
        }
        SetJoinButtonText("CANCEL");
        SceneLoadingOverlay.ShowWithMessage(isWaiting
            ? "SEARCHING FOR PREY..."
            : SceneLoadingOverlay.WaitMessage);
        if (joinButton == null) return;
        joinButton.interactable = canCancel;
        if (canCancel)
        {
            SafeAreaLayout layout = joinButton.GetComponentInParent<SafeAreaLayout>();
            Transform buttonLayer = layout != null ? layout.transform : joinButton.transform;
            buttonLayer.SetAsLastSibling();
        }
    }

    private void StartConfirmedBattle(int version)
    {
        StopWaiting();
        StopActiveMatchCountRefresh();
        waitingResumeRequired = false;
        cancelRequested = false;
        retryReconciliation = false;
        PlayerPrefs.SetString("IsWaitingForOpponent", "false");
        SetBusy(MatchmakingState.Starting, false);
        Debug.LogWarning($"[Lobby] Match confirmed: room={ownedRoomCode}");
        StartCoroutine(StartBattleWithDelay(version, ownedRoomCode));
    }

    private IEnumerator StartBattleWithDelay(int version, string expectedRoom)
    {
        yield return new WaitForSecondsRealtime(1f);
        if (OwnsRequest(version, expectedRoom)) SceneManager.LoadScene("Multiplayer");
    }
}
