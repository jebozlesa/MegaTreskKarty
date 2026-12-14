using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class MultiplayerService : MonoBehaviour
{
    private const string MatchPhaseCompleted = "completed";
    private const string MultiplayerLobbyScene = "MultiplayerLobby";
    private const string LeaderboardScene = "Leaderboard";
    private const float MatchStateMonitorIntervalSeconds = 2f;

    private enum MatchCompletionDestination
    {
        None,
        Lobby,
        Leaderboard,
    }

    // Vytvorenie kariet v ruke hraca v multiplayeri podla udajov z miestnosti

    [Header("UI References")]
    public TMP_Text playerNameText;
    public TMP_Text enemyNameText;
    public TMP_Text statusText;

    [Header("Server Manager")]
    public ServerFunctionsManager serverFunctionsManager;

    private string myPlayerId;
    private string roomCode;

    // [OK] Public getters pre BattleResultProcessor a ostatne komponenty
    public string RoomCode => roomCode;
    public string MyPlayerId => myPlayerId;
    public string HomePlayerId { get; private set; }
    public string GuestPlayerId { get; private set; }

    private Coroutine heartbeatCoroutine;
    private Coroutine matchStateMonitorCoroutine;
    private bool leaveRequested;
    private bool matchCompletionHandled;
    private bool leaveConfirmed;
    private bool missingRoomHandled;
    private int lifecycleVersion;
    public const string PendingStartupCancellationKey = "PendingStartupCancellationRoomCode";
    private bool localPrepared;
    private bool serverStarted;
    private bool startupAborted;
    private bool applicationPaused;
    private bool applicationFocused = true;
    private double startupDeadline;
    private MatchInputWindowDto inputWindow;
    private MatchScoreDto latestMatchScore;
    private MatchStateDto stagedScoreLimitCompletion;
    private double inputDeadline;
    private int inputStateVersion = -1;
    private const int DisplayedInputWindowMilliseconds = 30000;
    public int InputRemainingMilliseconds => inputWindow == null || string.IsNullOrEmpty(inputWindow.openedAt)
        ? 0 : Mathf.Max(0, (int)((inputDeadline - Time.realtimeSinceStartupAsDouble) * 1000));
    public int InputDisplayRemainingMilliseconds => ClampInputDisplayMilliseconds(InputRemainingMilliseconds);
    public bool HasInputCountdown => CanContinueStartup && IsWindowPendingForPlayer(inputWindow, myPlayerId)
        && !string.IsNullOrEmpty(inputWindow.openedAt);
    public string CurrentInputToken(string kind) => CanContinueStartup
        && IsWindowActionable(inputWindow, myPlayerId, kind, InputRemainingMilliseconds)
            ? inputWindow.token : null;
    private static bool IsWindowActionable(MatchInputWindowDto window, string playerId,
        string kind, int remainingMs)
    {
        return window?.kind == kind && !string.IsNullOrEmpty(window.token)
            && !string.IsNullOrEmpty(window.openedAt) && remainingMs > 0
            && IsWindowPendingForPlayer(window, playerId);
    }

    private static int ClampInputDisplayMilliseconds(int remainingMs)
    {
        return Mathf.Clamp(remainingMs, 0, DisplayedInputWindowMilliseconds);
    }

    private static bool IsWindowPendingForPlayer(MatchInputWindowDto window, string playerId)
    {
        return window?.requiredPlayerIds != null && window.requiredPlayerIds.Contains(playerId)
            && (window.acceptedByPlayerId == null
                || !window.acceptedByPlayerId.TryGetValue(playerId, out bool accepted) || !accepted);
    }

    public void ApplyInputWindowSnapshot(MatchStateDto state)
    {
        if (state == null || state.roomCode != roomCode || state.viewerPlayerId != myPlayerId
            || state.version < inputStateVersion) return;
        inputStateVersion = state.version;
        if (state.status == "completed" || state.inputWindow == null)
        {
            inputWindow = null;
            inputDeadline = 0;
            return;
        }

        MatchInputWindowDto snapshot = state.inputWindow;
        if (string.IsNullOrEmpty(snapshot.openedAt))
        {
            inputWindow = snapshot;
            inputDeadline = 0;
            return;
        }

        if (!snapshot.remainingMs.HasValue)
        {
            Debug.LogError(
                $"[MultiplayerService] Open input window is missing remainingMs: room={roomCode}, token={snapshot.token}, kind={snapshot.kind}"
            );
            inputWindow = null;
            inputDeadline = 0;
            return;
        }

        double candidate = Time.realtimeSinceStartupAsDouble + snapshot.remainingMs.Value / 1000.0;
        bool sameOpenedWindow = inputWindow?.token == snapshot.token
            && !string.IsNullOrEmpty(inputWindow.openedAt);
        inputDeadline = sameOpenedWindow
            ? System.Math.Min(inputDeadline, candidate) : candidate;
        inputWindow = snapshot;
    }
    public MatchScoreDto LatestMatchScore => latestMatchScore;
    public bool HasStagedScoreLimitCompletion => stagedScoreLimitCompletion != null;
    public bool CanReceiveBattleResult => CanContinueStartup && localPrepared && serverStarted;
    public bool CanInteractWithBattle => CanReceiveBattleResult && !HasStagedScoreLimitCompletion;
    public bool CanAcknowledgeStartup => CanContinueStartup && localPrepared && !applicationPaused && applicationFocused
        && StartupRemainingMilliseconds > 0;
    public int StartupRemainingMilliseconds => Mathf.Max(0,
        (int)((startupDeadline - Time.realtimeSinceStartupAsDouble) * 1000));
    public bool CanContinueStartup => this != null && isActiveAndEnabled && !leaveRequested
        && !leaveConfirmed && !matchCompletionHandled && !missingRoomHandled && !startupAborted;

    public void ObserveBattleSnapshot(MatchStateDto state)
    {
        ApplyInputWindowSnapshot(state);
        if (state == null || state.roomCode != roomCode || state.viewerPlayerId != myPlayerId)
        {
            return;
        }

        if (state.score != null)
        {
            latestMatchScore = state.score;
        }

        if (state.status != "completed" || state.phase != MatchPhaseCompleted)
        {
            return;
        }

        if (IsScoreLimitCompletionWithFinalResult(state))
        {
            stagedScoreLimitCompletion = state;
            inputWindow = null;
            inputDeadline = 0;
            StopHeartbeat();
            StopMatchStateMonitor();
            Debug.LogWarning(
                $"[MultiplayerService] Score-limit completion staged until final playback: room={roomCode}"
            );
            return;
        }

        HandleRemoteMatchCompletion(state);
    }

    public bool CompleteStagedScoreLimitAfterPlayback()
    {
        MatchStateDto completion = stagedScoreLimitCompletion;
        if (completion == null)
        {
            return false;
        }

        stagedScoreLimitCompletion = null;
        MatchCompletionDestination destination = PrepareRemoteMatchCompletion(completion);
        if (destination != MatchCompletionDestination.Leaderboard)
        {
            Debug.LogError(
                $"[MultiplayerService] Score-limit completion chose unexpected destination: {destination}"
            );
            RouteCompletedMatch(destination);
            return true;
        }

        RouteCompletedMatch(destination);
        return true;
    }

    private static bool IsScoreLimitCompletionWithFinalResult(MatchStateDto state)
    {
        return state?.matchResult?.reason == "score_limit"
            && state.battle?.hasLastResult == true;
    }

    private IEnumerator ReturnToLeaderboardAfterResultDelay()
    {
        yield return new WaitForSeconds(2f);
        if (!LeaderboardController.QueueInitialMode("mp"))
        {
            Debug.LogError("[MultiplayerService] Failed to queue the MP leaderboard mode.");
            yield break;
        }
        SceneManager.LoadScene(LeaderboardScene);
    }

    [Header("Heartbeat Settings")]
    [SerializeField]
    private float heartbeatInterval = 10f;

    public MultiplayerHandManager handManager;
    public FightSystemMultiplayer fightSystem;

    public async Task InitGame(System.Action onGameInitialized = null)
    {
        myPlayerId = PlayFabManagerLogin.Instance?.LoggedInPlayerId;
        roomCode = PlayerPrefs.GetString("RoomCode", "");
        startupDeadline = Time.realtimeSinceStartupAsDouble + 30;
        int version = ++lifecycleVersion;
        if (serverFunctionsManager == null || string.IsNullOrEmpty(roomCode) || string.IsNullOrEmpty(myPlayerId))
            throw new System.InvalidOperationException("Missing authenticated player, room or server manager");
        Debug.LogWarning($"[MultiplayerService] Startup requested: player={myPlayerId}, room={roomCode}");
        await AwaitStartupAsync(LoadPlayersInfoAsync());
        EnsureStartupCurrent(version);
        StartHeartbeat();
        StartMatchStateMonitor();
        Debug.LogWarning($"[MultiplayerService] Startup confirmed: room={roomCode}");
        onGameInitialized?.Invoke();
    }

    public async Task LoadPlayersInfoAsync()
    {
        int version = lifecycleVersion;
        double requestedAt = Time.realtimeSinceStartupAsDouble;
        MatchStateDto state = await AwaitStartupAsync(GetMatchStateAsync(roomCode, myPlayerId));
        EnsureStartupCurrent(version);
        ValidateStartupState(state, roomCode, myPlayerId);
        ApplyStartupSnapshot(state, requestedAt);
        ApplyInputWindowSnapshot(state);
        ProcessPlayersInfo(state);
        requestedAt = Time.realtimeSinceStartupAsDouble;
        var result = await AwaitStartupAsync(serverFunctionsManager.LoadPlayerDecksIntoRoomAsync(myPlayerId, roomCode));
        EnsureStartupCurrent(version);
        JObject response = result?.FunctionResult == null ? null
            : result.FunctionResult is string text ? JObject.Parse(text) : JObject.FromObject(result.FunctionResult);
        if (response?["success"]?.Value<bool>() != true)
            throw new System.InvalidOperationException("Room deck load failed: " + response?["error"]);
        state = BattleContractMapper.ParseMatchStateResult(response);
        ValidateStartupState(state, roomCode, myPlayerId);
        ApplyStartupSnapshot(state, requestedAt);
        ApplyInputWindowSnapshot(state);
        Debug.LogWarning($"[MultiplayerService] Deck load confirmed: room={roomCode}, alreadyLoaded={response["alreadyLoaded"]}");
    }

    private void EnsureStartupCurrent(int version)
    {
        if (!CanContinueStartup || version != lifecycleVersion)
            throw new System.OperationCanceledException("Multiplayer startup no longer owns this scene");
    }

    private static void ValidateStartupState(MatchStateDto state, string expectedRoom, string expectedPlayer)
    {
        if (state == null || state.roomCode != expectedRoom || state.viewerPlayerId != expectedPlayer
            || state.status != "active" || state.phase == MatchPhaseCompleted
            || state.schemaVersion != 2 || state.startup == null
            || !System.DateTimeOffset.TryParse(state.startup.matchedAt, out _)
            || state.playersCount != 2 || state.seats == null || state.seats.Count != 2
            || state.seats.Any(seat => string.IsNullOrEmpty(seat?.playerId))
            || state.seats.Select(seat => seat.playerId).Distinct().Count() != 2
            || !state.seats.Any(seat => seat.playerId == expectedPlayer))
            throw new System.InvalidOperationException("Room is not the requested active two-player match");
    }

    private void ApplyStartupSnapshot(MatchStateDto state, double requestedAt)
    {
        ValidateStartupState(state, roomCode, myPlayerId);
        serverStarted = !string.IsNullOrEmpty(state.startup.startedAt) && state.startup.bothReady;
        if (!serverStarted)
        {
            double remaining = state.startup.remainingMs / 1000.0;
            startupDeadline = System.Math.Min(startupDeadline, requestedAt + remaining);
        }
    }

    public async Task AwaitStartupAsync(Task task)
    {
        int version = lifecycleVersion;
        int remaining = StartupRemainingMilliseconds;
        if (remaining <= 0) throw new System.TimeoutException("Startup deadline reached");
        if (await Task.WhenAny(task, Task.Delay(remaining)) != task)
        {
            _ = task.ContinueWith(failed => { _ = failed.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            throw new System.TimeoutException("Startup deadline reached");
        }
        EnsureStartupCurrent(version);
        await task;
    }

    public async Task<T> AwaitStartupAsync<T>(Task<T> task)
    {
        await AwaitStartupAsync((Task)task);
        return await task;
    }

    public async Task<MatchStateDto> PollStartupAsync()
    {
        double requestedAt = Time.realtimeSinceStartupAsDouble;
        var state = await AwaitStartupAsync(GetMatchStateAsync(roomCode, myPlayerId));
        if (state?.status == "completed")
        {
            HandleRemoteMatchCompletion(state);
            throw new System.OperationCanceledException("Startup ended on server");
        }
        ApplyStartupSnapshot(state, requestedAt);
        ApplyInputWindowSnapshot(state);
        return state;
    }

    public async Task ConfirmLocalStartupAsync()
    {
        localPrepared = true;
        while (CanContinueStartup && (applicationPaused || !applicationFocused))
            await AwaitStartupAsync(Task.Delay(100));
        if (!CanAcknowledgeStartup) throw new System.OperationCanceledException("Startup is not current/foreground");
        var ready = new TaskCompletionSource<object>();
        double requestedAt = Time.realtimeSinceStartupAsDouble;
        serverFunctionsManager.MarkMatchStartupReady(roomCode, myPlayerId, result => ready.TrySetResult(result?.FunctionResult));
        var response = await AwaitStartupAsync(ready.Task);
        var state = BattleContractMapper.ParseMatchStateResult(response);
        if (state?.status == "completed")
        {
            HandleRemoteMatchCompletion(state);
            throw new System.OperationCanceledException("Startup cancelled before readiness");
        }
        JObject envelope = response is string text ? JObject.Parse(text) : response == null ? null : JObject.FromObject(response);
        if (envelope?["success"]?.Value<bool>() != true) throw new System.InvalidOperationException("Readiness was not confirmed");
        ApplyStartupSnapshot(state, requestedAt);
        ApplyInputWindowSnapshot(state);
        while (!serverStarted)
        {
            await AwaitStartupAsync(Task.Delay(250));
            await PollStartupAsync();
        }
        Debug.LogWarning($"[MultiplayerService] Both clients prepared; game started: room={roomCode}");
    }

    public async Task AbortStartupAsync(string reason)
    {
        if (this == null || leaveRequested || leaveConfirmed || matchCompletionHandled || startupAborted) return;
        startupAborted = true;
        lifecycleVersion++;
        fightSystem?.multiplayerBoardManager?.CancelPendingSelection();
        fightSystem?.battleSubmitter?.CancelPendingBattle();
        handManager?.CancelPreparation();
        StopHeartbeat(); StopMatchStateMonitor();
        if (PlayerPrefs.GetString("RoomCode", "") == roomCode)
        {
            PlayerPrefs.SetString(PendingStartupCancellationKey, roomCode);
            PlayerPrefs.Save();
        }
        Debug.LogWarning($"[MultiplayerService] Startup aborted: room={roomCode}, reason={reason}");
        var left = new TaskCompletionSource<bool>();
        LeaveMultiplayerRoom(success => left.TrySetResult(success));
        await Task.WhenAny(left.Task, Task.Delay(10000));
        if (missingRoomHandled) return;
        if (this != null && gameObject.scene == SceneManager.GetActiveScene())
            SceneManager.LoadScene(MultiplayerLobbyScene);
    }

    private void OnDestroy()
    {
        lifecycleVersion++;
        StopHeartbeat();
        StopMatchStateMonitor();
        if (serverFunctionsManager != null && !string.IsNullOrEmpty(myPlayerId)
            && !string.IsNullOrEmpty(roomCode) && !leaveRequested && !leaveConfirmed
            && !matchCompletionHandled && !missingRoomHandled)
        {
            Debug.LogWarning($"[MultiplayerService] Emergency leave: room={roomCode}");
            serverFunctionsManager.LeaveRoom(myPlayerId, roomCode);
        }
    }

    private void ProcessPlayersInfo(MatchStateDto state)
    {
        MatchSeatDto home = state.seats.FirstOrDefault(seat => seat.seat == "player1");
        MatchSeatDto guest = state.seats.FirstOrDefault(seat => seat.seat == "player2");
        if (home == null || guest == null)
            throw new System.InvalidOperationException("Room is missing the home or guest seat");

        HomePlayerId = home.playerId;
        GuestPlayerId = guest.playerId;
        playerNameText.text = home.username;
        enemyNameText.text = guest.username;
        fightSystem?.battleResultProcessor?.RenderMatchScore(state.score);
    }

    // === HEARTBEAT SYSTEM ===

    void StartHeartbeat()
    {
        if (heartbeatCoroutine != null)
        {
            StopCoroutine(heartbeatCoroutine);
        }
        heartbeatCoroutine = StartCoroutine(HeartbeatLoop());
        Debug.Log("Heartbeat system started");
    }

    void StopHeartbeat()
    {
        if (heartbeatCoroutine != null)
        {
            StopCoroutine(heartbeatCoroutine);
            heartbeatCoroutine = null;
            Debug.Log("Heartbeat system stopped");
        }
    }

    private void StartMatchStateMonitor()
    {
        if (matchStateMonitorCoroutine != null)
        {
            Debug.Log("[MultiplayerService] Restarting existing MatchState monitor");
            StopCoroutine(matchStateMonitorCoroutine);
        }

        matchStateMonitorCoroutine = StartCoroutine(MatchStateMonitorLoop());
        Debug.Log(
            $"[MultiplayerService] MatchState monitor started: playerId={myPlayerId}, roomCode={roomCode}, interval={MatchStateMonitorIntervalSeconds}s"
        );
    }

    private void StopMatchStateMonitor()
    {
        if (matchStateMonitorCoroutine != null)
        {
            StopCoroutine(matchStateMonitorCoroutine);
            matchStateMonitorCoroutine = null;
            Debug.Log("[MultiplayerService] MatchState monitor stopped");
        }
    }

    private IEnumerator MatchStateMonitorLoop()
    {
        while (CanContinueStartup)
        {
            yield return new WaitForSeconds(MatchStateMonitorIntervalSeconds);

            if (string.IsNullOrEmpty(roomCode) || string.IsNullOrEmpty(myPlayerId))
            {
                Debug.LogWarning(
                    $"[MultiplayerService] MatchState monitor skipped poll: roomCode={roomCode}, playerId={myPlayerId}"
                );
                continue;
            }

            Debug.Log(
                $"[MultiplayerService] MatchState monitor poll request: roomCode={roomCode}, playerId={myPlayerId}"
            );
            int version = lifecycleVersion;
            string expectedRoom = roomCode;
            var matchStateTask = GetMatchStateReadAsync(expectedRoom, myPlayerId);
            yield return new WaitUntil(() => matchStateTask.IsCompleted);

            if (
                matchStateTask.Status != TaskStatus.RanToCompletion
                || matchStateTask.Result == null
            )
            {
                Debug.LogWarning(
                    $"[MultiplayerService] MatchState monitor poll returned no state: taskStatus={matchStateTask.Status}"
                );
                continue;
            }

            if (!CanContinueStartup || version != lifecycleVersion || roomCode != expectedRoom)
                yield break;

            MatchStateReadResult readResult = matchStateTask.Result;
            if (readResult.outcome == MatchStateReadOutcome.Unavailable)
            {
                Debug.LogWarning(
                    $"[MultiplayerService] MatchState monitor poll was unavailable: roomCode={expectedRoom}"
                );
                continue;
            }

            if (readResult.outcome == MatchStateReadOutcome.MissingExactRoom)
            {
                matchStateMonitorCoroutine = null;
                HandleMissingOwnedRoom(expectedRoom);
                yield break;
            }

            MatchStateDto matchState = readResult.state;
            Debug.Log(
                $"[MultiplayerService] MatchState monitor poll result: roomCode={matchState.roomCode}, status={matchState.status}, phase={matchState.phase}, playersCount={matchState.playersCount}, reason={matchState.matchResult?.reason}, winner={matchState.matchResult?.winnerPlayerId}, loser={matchState.matchResult?.loserPlayerId}"
            );

            if (
                string.Equals(
                    matchState.phase,
                    MatchPhaseCompleted,
                    System.StringComparison.OrdinalIgnoreCase
                )
            )
            {
                matchStateMonitorCoroutine = null;
                ObserveBattleSnapshot(matchState);
                yield break;
            }

            ObserveBattleSnapshot(matchState);
        }
    }

    private void HandleMissingOwnedRoom(string expectedRoom)
    {
        if (!PrepareMissingOwnedRoomRecovery(expectedRoom))
        {
            return;
        }

        Debug.LogWarning(
            $"[MultiplayerService] Missing room recovery prepared: room={expectedRoom}, destination={MultiplayerLobbyScene}"
        );
        SceneManager.LoadScene(MultiplayerLobbyScene);
    }

    private bool PrepareMissingOwnedRoomRecovery(string expectedRoom)
    {
        string storedRoom = PlayerPrefs.GetString("RoomCode", "");
        if (missingRoomHandled || matchCompletionHandled || roomCode != expectedRoom)
        {
            Debug.LogWarning(
                $"[MultiplayerService] Ignored missing-room result outside current ownership: expected={expectedRoom}, current={roomCode}, stored={storedRoom}"
            );
            return false;
        }

        missingRoomHandled = true;
        StopCurrentBattleLifecycle();

        if (!string.IsNullOrEmpty(storedRoom) && storedRoom != expectedRoom)
        {
            Debug.LogWarning(
                $"[MultiplayerService] Stopped superseded room lifecycle without touching newer ownership: old={expectedRoom}, stored={storedRoom}"
            );
            return false;
        }

        ClearOwnedRoomKeys();
        MultiplayerMissingRoomNoticeState.Queue(myPlayerId);
        return true;
    }

    private void StopCurrentBattleLifecycle(bool discardPreparedCards = true)
    {
        lifecycleVersion++;
        fightSystem?.multiplayerBoardManager?.CancelPendingSelection();
        fightSystem?.battleSubmitter?.CancelPendingBattle();
        if (discardPreparedCards) handManager?.CancelPreparation();
        StopHeartbeat();
        StopMatchStateMonitor();
    }

    private void HandleRemoteMatchCompletion(MatchStateDto matchState)
    {
        RouteCompletedMatch(PrepareRemoteMatchCompletion(matchState));
    }

    private MatchCompletionDestination PrepareRemoteMatchCompletion(MatchStateDto matchState)
    {
        if (matchCompletionHandled || missingRoomHandled || matchState == null
            || matchState.roomCode != roomCode || matchState.viewerPlayerId != myPlayerId
            || matchState.status != "completed" || matchState.phase != MatchPhaseCompleted
            || matchState.matchResult == null) return MatchCompletionDestination.None;

        string winnerPlayerId = matchState.matchResult.winnerPlayerId;
        string loserPlayerId = matchState.matchResult.loserPlayerId;
        string reason = matchState.matchResult.reason;
        bool iWon = !string.IsNullOrEmpty(winnerPlayerId) && winnerPlayerId == myPlayerId;
        bool iLost = !string.IsNullOrEmpty(loserPlayerId) && loserPlayerId == myPlayerId;
        matchCompletionHandled = true;
        inputWindow = null;
        if (reason == "timeout")
        {
            StopCurrentBattleLifecycle(!iWon || !localPrepared || string.IsNullOrEmpty(matchState.startup?.startedAt));
        }
        else
        {
            // Normal battle completion retains its existing result-playback owner.
            lifecycleVersion++;
            if (string.IsNullOrEmpty(matchState.startup?.startedAt)) handManager?.CancelPreparation();
            StopHeartbeat();
        }

        string storedRoom = PlayerPrefs.GetString("RoomCode", "");
        if (!string.IsNullOrEmpty(storedRoom) && storedRoom != roomCode)
        {
            Debug.LogWarning($"[MultiplayerService] Ignored completion UI for superseded room: old={roomCode}, stored={storedRoom}");
            return MatchCompletionDestination.None;
        }

        ClearOwnedRoomKeys();
        Debug.LogWarning($"[MultiplayerService] Match completed: room={roomCode}, reason={reason}, winner={winnerPlayerId}, loser={loserPlayerId}");

        if (reason == "timeout" && !iWon)
        {
            MultiplayerMissingRoomNoticeState.Queue(myPlayerId);
            Debug.LogWarning($"[MultiplayerService] Timeout recovery prepared: room={roomCode}, destination={MultiplayerLobbyScene}");
            return MatchCompletionDestination.Lobby;
        }

        if (reason == "cancelled" && !iWon && !iLost)
        {
            Debug.LogWarning($"[MultiplayerService] Startup cancelled without result: room={roomCode}");
            return MatchCompletionDestination.Lobby;
        }

        if (fightSystem != null)
        {
            if (iWon)
            {
                fightSystem.state = FightStateMultiplayer.WON;
            }
            else if (iLost || reason == "input_timeout")
            {
                fightSystem.state = FightStateMultiplayer.LOST;
            }
        }

        string message = BuildMatchCompletedMessage(reason, iWon, iLost);
        if (statusText != null) statusText.text = message;
        fightSystem?.multiplayerUI?.ShowStatus(message);
        return ResolveMatchCompletionDestination(reason, iWon, iLost);
    }

    private static MatchCompletionDestination ResolveMatchCompletionDestination(
        string reason,
        bool iWon,
        bool iLost)
    {
        if ((reason == "score_limit" && (iWon || iLost)) || reason == "input_timeout")
        {
            return MatchCompletionDestination.Leaderboard;
        }

        if (iWon && (reason == "opponent_left" || reason == "surrender" || reason == "timeout"))
        {
            return MatchCompletionDestination.Leaderboard;
        }

        return MatchCompletionDestination.None;
    }

    private void RouteCompletedMatch(MatchCompletionDestination destination)
    {
        if (destination == MatchCompletionDestination.Lobby)
        {
            SceneManager.LoadScene(MultiplayerLobbyScene);
        }
        else if (destination == MatchCompletionDestination.Leaderboard)
        {
            StartCoroutine(ReturnToLeaderboardAfterResultDelay());
        }
    }

    private void ClearOwnedRoomKeys()
    {
        string storedRoom = PlayerPrefs.GetString("RoomCode", "");
        if (!string.IsNullOrEmpty(storedRoom) && storedRoom != roomCode) return;
        if (storedRoom == roomCode) PlayerPrefs.DeleteKey("RoomCode");
        PlayerPrefs.DeleteKey("IsWaitingForOpponent");
        if (PlayerPrefs.GetString(PendingStartupCancellationKey, "") == roomCode)
            PlayerPrefs.DeleteKey(PendingStartupCancellationKey);
        PlayerPrefs.Save();
    }

    private static string BuildMatchCompletedMessage(string reason, bool iWon, bool iLost)
    {
        if (reason == "opponent_left")
        {
            return iWon ? "Opponent left. You win!" : "You left the match.";
        }

        if (reason == "timeout")
        {
            return iWon ? "Opponent timed out. You win!" : "Connection timed out. You lose.";
        }

        if (reason == "input_timeout")
        {
            return iWon ? "Opponent ran out of time. You win!" : "Time's up. You lose.";
        }

        if (reason == "surrender")
        {
            return iWon ? "Opponent surrendered. You win!" : "You surrendered.";
        }

        if (reason == "cancelled")
        {
            return "Matchmaking cancelled.";
        }

        if (iWon)
        {
            return "You win!";
        }

        if (iLost)
        {
            return "You lose.";
        }

        return "Match completed.";
    }

    IEnumerator HeartbeatLoop()
    {
        while (CanContinueStartup)
        {
            yield return new WaitForSecondsRealtime(heartbeatInterval);

            // Posli heartbeat na server
            if (CanContinueStartup && serverFunctionsManager != null && !string.IsNullOrEmpty(myPlayerId) && !string.IsNullOrEmpty(roomCode))
            {
                Debug.Log(
                    $"[MultiplayerService] Heartbeat request: playerId={myPlayerId}, roomCode={roomCode}"
                );
                serverFunctionsManager.Heartbeat(myPlayerId, roomCode);
            }
        }
    }

    // === CLEANUP PRI OPUSTENI ===

    void OnApplicationPause(bool pauseStatus)
    {
        applicationPaused = pauseStatus;
        Debug.Log(
            $"[MultiplayerService] OnApplicationPause: pauseStatus={pauseStatus}, playerId={myPlayerId}, roomCode={roomCode}"
        );
        if (pauseStatus)
        {
            // Aplikacia sa pozastavuje - posli heartbeat
            if (CanContinueStartup && serverFunctionsManager != null && !string.IsNullOrEmpty(myPlayerId) && !string.IsNullOrEmpty(roomCode))
            {
                serverFunctionsManager.Heartbeat(myPlayerId, roomCode);
            }
        }
    }

    void OnApplicationFocus(bool hasFocus)
    {
        applicationFocused = hasFocus;
        Debug.Log(
            $"[MultiplayerService] OnApplicationFocus: hasFocus={hasFocus}, playerId={myPlayerId}, roomCode={roomCode}"
        );
        if (!hasFocus)
        {
            // Aplikacia straca focus - posli heartbeat
            if (CanContinueStartup && serverFunctionsManager != null && !string.IsNullOrEmpty(myPlayerId) && !string.IsNullOrEmpty(roomCode))
            {
                serverFunctionsManager.Heartbeat(myPlayerId, roomCode);
            }
        }
    }

    public void LeaveMultiplayerRoom(System.Action<bool> onCompleted = null)
    {
        if (leaveConfirmed || matchCompletionHandled || missingRoomHandled)
        {
            // The server-confirmed terminal snapshot already ended our membership.
            onCompleted?.Invoke(true);
            return;
        }
        if (leaveRequested || serverFunctionsManager == null
            || string.IsNullOrEmpty(myPlayerId) || string.IsNullOrEmpty(roomCode))
        {
            onCompleted?.Invoke(false);
            return;
        }
        leaveRequested = true;
        int version = ++lifecycleVersion;
        string expectedRoom = roomCode;
        StopHeartbeat();
        StopMatchStateMonitor();
        if (statusText != null) statusText.text = "Leaving room...";
        Debug.LogWarning($"[MultiplayerService] Leave requested: room={expectedRoom}");
        serverFunctionsManager.LeaveRoom(myPlayerId, expectedRoom, result =>
        {
            if (this == null || version != lifecycleVersion || roomCode != expectedRoom) return;
            bool succeeded = false;
            bool missingExactRoom = false;
            try
            {
                JObject response = result?.FunctionResult == null ? null
                    : result.FunctionResult is string text ? JObject.Parse(text) : JObject.FromObject(result.FunctionResult);
                MatchStateReadResult readResult = BattleContractMapper.ParseMatchStateReadResult(
                    response,
                    expectedRoom,
                    myPlayerId
                );
                MatchStateDto state = readResult.state;
                missingExactRoom = readResult.outcome == MatchStateReadOutcome.MissingExactRoom;
                succeeded = response?["success"]?.Value<bool>() == true
                    && (string)response["roomCode"] == expectedRoom
                    && state?.roomCode == expectedRoom && state.viewerPlayerId == myPlayerId
                    && state.status == "completed" && state.phase == MatchPhaseCompleted;
            }
            catch (System.Exception ex) { Debug.LogWarning("[MultiplayerService] Leave response invalid: " + ex.Message); }
            leaveRequested = false;
            if (missingExactRoom)
            {
                HandleMissingOwnedRoom(expectedRoom);
                onCompleted?.Invoke(true);
                return;
            }
            if (!succeeded)
            {
                if (statusText != null) statusText.text = "Leave failed";
                serverFunctionsManager.ShowNetworkErrorIndicator("Leave failed");
                Debug.LogWarning($"[MultiplayerService] Leave failed; room retained: {expectedRoom}");
                onCompleted?.Invoke(false);
                return;
            }
            leaveConfirmed = true;
            ClearOwnedRoomKeys();
            Debug.LogWarning($"[MultiplayerService] Leave confirmed: room={expectedRoom}");
            onCompleted?.Invoke(true);
        });
    }

    // === EXIT FUNKCIONALITA ===

    public void OnExitToLobby()
    {
        // Volaj tuto metodu z UI tlacidla "Exit"
        Debug.Log(
            $"[MultiplayerService] OnExitToLobby pressed: playerId={myPlayerId}, roomCode={roomCode}"
        );

        LeaveMultiplayerRoom(success =>
        {
            Debug.Log($"[MultiplayerService] OnExitToLobby leave completed: success={success}");
            if (success && !missingRoomHandled)
            {
                Debug.Log(
                    "[MultiplayerService] Loading MultiplayerLobby scene after successful leave"
                );
                SceneManager.LoadScene(MultiplayerLobbyScene);
            }
        });
    }

    public void OnExitToMainMenu()
    {
        // Alternativna metoda pre exit do hlavneho menu
        Debug.Log(
            $"[MultiplayerService] OnExitToMainMenu pressed: playerId={myPlayerId}, roomCode={roomCode}"
        );

        LeaveMultiplayerRoom(success =>
        {
            Debug.Log($"[MultiplayerService] OnExitToMainMenu leave completed: success={success}");
            if (success && !missingRoomHandled)
            {
                Debug.Log("[MultiplayerService] Loading Main scene after successful leave");
                SceneManager.LoadScene("Main");
            }
        });
    }

    public async Task<bool> SubmitSelectedCardAsync(
        string roomCode,
        string playerId,
        SelectedCardData cardData
    )
    {
        if (serverFunctionsManager == null)
        {
            Debug.LogError("SubmitSelectedCardAsync: serverFunctionsManager is null");
            return false;
        }

        string token = CurrentInputToken(inputWindow?.kind == "replacement" ? "replacement" : "fighter");
        if (string.IsNullOrEmpty(token)) return false;

        var tcs = new TaskCompletionSource<bool>();
        bool isCompleted = false;

        serverFunctionsManager.SetSelectedCard(
            roomCode,
            playerId,
            cardData,
            token,
            result =>
            {
                if (isCompleted)
                    return; // Ignore late responses
                isCompleted = true;

                JObject response = null;
                try
                {
                    response = result?.FunctionResult is string text ? JObject.Parse(text)
                        : result?.FunctionResult == null ? null : JObject.FromObject(result.FunctionResult);
                }
                catch (System.Exception ex) { Debug.LogWarning("[MultiplayerService] Selection response invalid: " + ex.Message); }
                bool success = response?["success"]?.Value<bool>() == true;
                if (!success)
                {
                    Debug.LogWarning("[MultiplayerService] Selection rejected: " + response?["error"]);
                }
                else
                {
                    ApplyInputWindowSnapshot(BattleContractMapper.ParseMatchStateResult(response));
                    Debug.LogWarning($"[MultiplayerService] Card selected: {cardData?.cardId}");
                }
                tcs.TrySetResult(success);
            }
        );

        // Add 15-second timeout
        _ = Task.Delay(15000)
            .ContinueWith(_ =>
            {
                if (!isCompleted)
                {
                    isCompleted = true;
                    Debug.LogWarning(
                        $"SubmitSelectedCardAsync: Timeout for player {playerId}, card {cardData?.cardId}"
                    );
                    tcs.TrySetResult(false);
                }
            });

        return await tcs.Task;
    }

    public async Task<bool> MarkReplacementReadyAsync()
    {
        if (!CanContinueStartup) return false;
        if (inputWindow?.kind != "replacement")
            await GetMatchStateAsync(roomCode, myPlayerId);
        if (!CanContinueStartup || inputWindow?.kind != "replacement") return false;
        string token = inputWindow.token;
        var tcs = new TaskCompletionSource<object>();
        serverFunctionsManager.MarkReplacementReady(roomCode, myPlayerId, token,
            result => tcs.TrySetResult(result?.FunctionResult));
        object raw = await tcs.Task;
        JObject response = raw is string text ? JObject.Parse(text)
            : raw == null ? null : JObject.FromObject(raw);
        MatchStateDto state = BattleContractMapper.ParseMatchStateResult(response);
        ApplyInputWindowSnapshot(state);
        return response?["success"]?.Value<bool>() == true;
    }

    public async Task<Dictionary<string, SelectedCardData>> GetSelectedCardsFromMatchStateAsync(
        string roomCode,
        string playerId
    )
    {
        var tcs = new TaskCompletionSource<Dictionary<string, SelectedCardData>>();

        if (serverFunctionsManager == null)
        {
            Debug.LogError("GetSelectedCardsFromMatchStateAsync: serverFunctionsManager is null");
            tcs.TrySetResult(new Dictionary<string, SelectedCardData>());
            return await tcs.Task;
        }

        serverFunctionsManager.GetMatchState(
            roomCode,
            playerId,
            result =>
            {
                if (result?.FunctionResult != null)
                {
                    try
                    {
                        var matchState = BattleContractMapper.ParseMatchStateResult(
                            result.FunctionResult
                        );
                        tcs.TrySetResult(
                            matchState?.selectedCards ?? new Dictionary<string, SelectedCardData>()
                        );
                        return;
                    }
                    catch (System.Exception ex)
                    {
                        Debug.LogError(
                            $"GetSelectedCardsFromMatchStateAsync: Error parsing response - {ex.Message}"
                        );
                    }
                }
                else
                {
                    Debug.LogWarning(
                        "GetSelectedCardsFromMatchStateAsync: No result returned from server"
                    );
                }

                tcs.TrySetResult(new Dictionary<string, SelectedCardData>());
            }
        );

        return await tcs.Task;
    }

    public async Task<MatchStateDto> GetMatchStateAsync(string roomCode, string playerId)
    {
        int version = lifecycleVersion;
        MatchStateReadResult result = await GetMatchStateReadAsync(roomCode, playerId);
        if (CanContinueStartup && version == lifecycleVersion && result.outcome == MatchStateReadOutcome.State)
        {
            ObserveBattleSnapshot(result.state);
        }
        return result.outcome == MatchStateReadOutcome.State ? result.state : null;
    }

    private async Task<MatchStateReadResult> GetMatchStateReadAsync(
        string roomCode,
        string playerId
    )
    {
        var tcs = new TaskCompletionSource<MatchStateReadResult>();

        if (serverFunctionsManager == null)
        {
            Debug.LogError("GetMatchStateReadAsync: serverFunctionsManager is null");
            tcs.TrySetResult(new MatchStateReadResult
            {
                outcome = MatchStateReadOutcome.Unavailable,
            });
            return await tcs.Task;
        }

        serverFunctionsManager.GetMatchState(
            roomCode,
            playerId,
            result =>
            {
                if (result?.FunctionResult == null)
                {
                    Debug.LogWarning("GetMatchStateReadAsync: No result returned from server");
                    tcs.TrySetResult(new MatchStateReadResult
                    {
                        outcome = MatchStateReadOutcome.Unavailable,
                    });
                    return;
                }

                MatchStateReadResult readResult = BattleContractMapper.ParseMatchStateReadResult(
                    result.FunctionResult,
                    roomCode,
                    playerId
                );
                if (readResult.outcome == MatchStateReadOutcome.Unavailable)
                {
                    Debug.LogWarning(
                        $"GetMatchStateReadAsync: Response unavailable for room {roomCode}"
                    );
                }
                else if (readResult.outcome == MatchStateReadOutcome.MissingExactRoom)
                {
                    Debug.LogWarning(
                        $"GetMatchStateReadAsync: Exact room no longer exists: {roomCode}"
                    );
                }

                tcs.TrySetResult(readResult);
            }
        );

        return await tcs.Task;
    }

}
