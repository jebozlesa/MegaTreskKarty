using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

public class PlayButton : MonoBehaviour
{
    [SerializeField]
    private UnityEngine.Events.UnityEvent<int> onButtonClick;

    [Header("Guarded Mode Entry")]
    [SerializeField] private string deckContextId;
    [SerializeField] private LibraryDeckService libraryDeckService;
    [SerializeField] private ConfirmDialogController missingDeckDialog;
    [SerializeField] private ConfirmDialogController entryCheckUnavailableDialog;

    private static PlayButton entryOwner;
    private int entryVersion;
    private bool entryLoadingVisible;

    public async void LoadSceneWithDeckCheck(string sceneName)
    {
        if (!isActiveAndEnabled || entryOwner != null) return;
        if (string.IsNullOrWhiteSpace(sceneName) || string.IsNullOrWhiteSpace(deckContextId)
            || libraryDeckService == null || missingDeckDialog == null || entryCheckUnavailableDialog == null)
        {
            Debug.LogError("[ModeEntry] Guarded entry references are incomplete.");
            return;
        }
        if (!OnlineActionGate.TryProceed(this)) return;
        if (ShouldReconcileOwnedRoom())
        {
            SceneManager.LoadScene(sceneName);
            return;
        }
        string playerId = PlayFabManagerLogin.Instance?.LoggedInPlayerId;
        if (string.IsNullOrWhiteSpace(playerId))
        {
            entryCheckUnavailableDialog.ShowAuthored(() => { });
            return;
        }
        if (!TryBeginEntryCheck()) return;
        int version = ++entryVersion;
        string contextId = deckContextId;
        Debug.LogWarning($"[ModeEntry] Check requested: player={playerId}, context={contextId}, destination={sceneName}");
        try
        {
            Task<ModeEntryStateResponse> check = OnlineActionGate.AwaitResponseAsync(
                libraryDeckService.GetModeEntryStateAsync(playerId, contextId));
            if (!check.IsCompleted && await Task.WhenAny(check, Task.Delay(500)) != check
                && OwnsEntryCheck(version) && PlayFabManagerLogin.Instance?.LoggedInPlayerId == playerId)
            {
                SceneLoadingOverlay.SetMessage("LOADING...");
                SceneLoadingOverlay.Show();
                entryLoadingVisible = true;
            }
            ModeEntryStateResponse response = await check;
            if (!OwnsEntryCheck(version)) return;
            EndEntryCheck();
            if (PlayFabManagerLogin.Instance?.LoggedInPlayerId != playerId) return;
            if (ApplyEntryResponse(response, playerId, contextId)) SceneManager.LoadScene(sceneName);
        }
        catch (System.Exception error)
        {
            if (!OwnsEntryCheck(version)) return;
            EndEntryCheck();
            Debug.LogError($"[ModeEntry] Check failed: context={contextId}, error={error.Message}");
            if (PlayFabManagerLogin.Instance?.LoggedInPlayerId == playerId) ShowCheckUnavailable();
        }
        finally
        {
            if (OwnsEntryCheck(version)) EndEntryCheck();
        }
    }

    private bool ApplyEntryResponse(ModeEntryStateResponse response, string playerId, string contextId)
    {
        if (response == null || !response.success || !response.canEnter.HasValue || !string.IsNullOrEmpty(response.error)
            || response.playerId != playerId || response.contextId != contextId
            || (response.canEnter == true && !string.IsNullOrEmpty(response.reason))
            || (response.canEnter == false && response.reason != "missing_active_deck"))
        {
            Debug.LogWarning($"[ModeEntry] Check unavailable: player={playerId}, context={contextId}, error={response?.error}, stage={response?.stage}");
            ShowCheckUnavailable();
            return false;
        }
        Debug.LogWarning($"[ModeEntry] Check confirmed: player={playerId}, context={contextId}, canEnter={response.canEnter}");
        if (response.canEnter == true) return true;
        missingDeckDialog.ShowAuthored(() => { });
        return false;
    }

    private bool ShouldReconcileOwnedRoom() => deckContextId == "mp" && !string.IsNullOrEmpty(PlayerPrefs.GetString("RoomCode", ""));

    private void ShowCheckUnavailable()
    {
        if (!OnlineActionGate.ShowUnavailable(this)) entryCheckUnavailableDialog.ShowAuthored(() => { });
    }

    private bool TryBeginEntryCheck()
    {
        if (!isActiveAndEnabled || entryOwner != null) return false;
        entryOwner = this;
        return true;
    }

    private bool OwnsEntryCheck(int version) => this != null && isActiveAndEnabled && entryOwner == this && version == entryVersion;

    private void EndEntryCheck()
    {
        if (entryOwner != this) return;
        if (entryLoadingVisible && gameObject.scene == SceneManager.GetActiveScene()) SceneLoadingOverlay.Hide();
        entryLoadingVisible = false;
        entryOwner = null;
    }

    private void OnDisable()
    {
        entryVersion++;
        EndEntryCheck();
    }

    public void OnButtonClick(int missionID)
    {
        onButtonClick?.Invoke(missionID);
    }

    public void LoadScene(string sceneName)
    {
        SceneManager.LoadScene(sceneName);
    }

    public void LoadOnlineScene(string sceneName)
    {
        if (entryOwner == null && OnlineActionGate.TryProceed(this)) LoadScene(sceneName);
    }

    public void LoadSceneGame(int missionID = 0)
    {
        if (entryOwner != null || !OnlineActionGate.TryProceed(this)) return;
        GameParameters.MissionID = missionID;
        GameParameters.CampaignLevel = ResolveCampaignLevel(
            missionID,
            GameParameters.CampaignCycleStart
        );
        SceneManager.LoadScene("Game");
    }

    private static int ResolveCampaignLevel(int missionID, int cycleStart)
    {
        if (missionID <= 0)
        {
            return 0;
        }

        return Mathf.Max(1, cycleStart) + missionID - 1;
    }

    public void LoadSceneCampaign(int campaignID)
    {
        GameParameters.CampaignID = campaignID;
        SceneManager.LoadScene("Campaign");
    }

    public void LogoutAndLoadSceneLogin()
    {
        PlayerSessionLogout.LogoutAndLoadLogin();
    }
}
