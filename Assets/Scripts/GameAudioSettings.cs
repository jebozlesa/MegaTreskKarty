using UnityEngine;

public static class GameAudioSettings
{
    public const string SoundMutedKey = "isSoundMuted";
    public const string MusicMutedKey = "isMusicMuted";

    public static bool IsSoundEnabled => IsEnabled(SoundMutedKey);
    public static bool IsMusicEnabled => IsEnabled(MusicMutedKey);

    public static void SetSoundEnabled(bool enabled)
    {
        PlayerPrefs.SetInt(GetPreferenceKey(SoundMutedKey), enabled ? 0 : 1);
        PlayerPrefs.Save();
        ApplyMasterAudioState();
        RefreshMusic();
    }

    public static void SetMusicEnabled(bool enabled)
    {
        PlayerPrefs.SetInt(GetPreferenceKey(MusicMutedKey), enabled ? 0 : 1);
        PlayerPrefs.Save();
        RefreshMusic();
    }

    public static void ApplyStoredSettings()
    {
        ApplyMasterAudioState();
        RefreshMusic();
    }

    public static void EnableDefaultsForNewPlayer()
    {
        PlayerPrefs.SetInt(GetPreferenceKey(SoundMutedKey), 0);
        PlayerPrefs.SetInt(GetPreferenceKey(MusicMutedKey), 0);
        PlayerPrefs.Save();
        ApplyStoredSettings();
    }

    public static void ApplyMasterAudioState()
    {
        AudioListener.volume = IsSoundEnabled ? 1f : 0f;
    }

    public static bool ShouldPlaySoundEffect()
    {
        return IsSoundEnabled;
    }

    public static bool ShouldPlayMusicInScene(string sceneName)
    {
        return !string.IsNullOrEmpty(sceneName)
            && sceneName != "Login" && sceneName != "Game" && sceneName != "Multiplayer"
            && IsSoundEnabled && IsMusicEnabled
            && HasFinishedOnboarding();
    }

    public static bool ShouldPlayBackgroundMusic(bool tutorialFinalHintReached)
    {
        return IsSoundEnabled && IsMusicEnabled && (tutorialFinalHintReached || HasFinishedOnboarding());
    }

    public static bool HasFinishedOnboarding()
    {
        string playerId = PlayerPrefs.GetString("LoggedInPlayerId", string.Empty);
        return string.IsNullOrEmpty(playerId)
            || (TutorialSessionState.TryGet(playerId, out TutorialStateResponse state)
                && state.IsFlowCompleted(TutorialConstants.RoyalRumbleFirstBattle));
    }

    private static bool IsEnabled(string key)
    {
        return PlayerPrefs.GetInt(GetPreferenceKey(key), PlayerPrefs.GetInt(key, 0)) == 0;
    }

    private static string GetPreferenceKey(string key)
    {
        string playerId = PlayerPrefs.GetString("LoggedInPlayerId", string.Empty);
        return string.IsNullOrEmpty(playerId) ? key : $"{key}:{playerId}";
    }

    private static void RefreshMusic()
    {
        if (MusicManager.Instance != null)
        {
            MusicManager.Instance.RefreshMusicState();
        }
    }
}
