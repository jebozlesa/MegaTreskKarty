using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(AudioSource))]
public class MusicManager : MonoBehaviour
{
    private const string MenuMusicPath = "Sounds/MenuMusic";
    private const float EntrySilenceSeconds = 10f;
    private const float BetweenTracksSilenceSeconds = 15f;
    private const float MusicVolume = 0.5f;

    public static MusicManager Instance;
    private AudioSource audioSource;
    private AudioClip[] tracks;
    private int tracksRemaining;
    private Coroutine playlist;
    private bool applicationPaused;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        if (Instance == null)
            new GameObject(nameof(MusicManager)).AddComponent<MusicManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        audioSource = GetComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.volume = MusicVolume;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TutorialSessionState.StateChanged += RefreshMusicState;
        RefreshMusicState();
    }

    private void UpdateMusicStateBasedOnScene(string sceneName)
    {
        if (audioSource == null)
        {
            return;
        }

        GameAudioSettings.ApplyMasterAudioState();
        if (GameAudioSettings.ShouldPlayMusicInScene(sceneName))
        {
            if (!applicationPaused)
                PlayMusic();
        }
        else
        {
            StopMusic();
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        UpdateMusicStateBasedOnScene(scene.name);
    }

    public void RefreshMusicState()
    {
        UpdateMusicStateBasedOnScene(SceneManager.GetActiveScene().name);
    }

    private void PlayMusic()
    {
        if (playlist != null) return;
        if (tracks == null)
        {
            tracks = Resources.LoadAll<AudioClip>(MenuMusicPath);
            tracksRemaining = tracks.Length;
            if (tracks.Length == 0)
                Debug.LogWarning($"[MusicManager] No tracks in Resources/{MenuMusicPath}.");
        }

        if (tracks.Length > 0)
            playlist = StartCoroutine(PlayPlaylist());
    }

    private IEnumerator PlayPlaylist()
    {
        yield return new WaitForSecondsRealtime(EntrySilenceSeconds);
        while (true)
        {
            if (applicationPaused)
                yield return new WaitUntil(() => !applicationPaused);

            AudioClip track = DrawTrack();
            audioSource.clip = track;
            audioSource.Play();
            yield return null;
            yield return new WaitWhile(() => applicationPaused || audioSource.isPlaying
                || track.loadState == AudioDataLoadState.Loading);
            audioSource.clip = null;
            yield return new WaitForSecondsRealtime(BetweenTracksSilenceSeconds);
        }
    }

    private AudioClip DrawTrack()
    {
        int firstIndex = 0;
        if (tracksRemaining == 0)
        {
            tracksRemaining = tracks.Length;
            // The previous cycle's final track is at index zero.
            if (tracks.Length > 1)
                firstIndex = 1;
        }

        int index = Random.Range(firstIndex, tracksRemaining);
        AudioClip track = tracks[index];
        tracksRemaining--;
        tracks[index] = tracks[tracksRemaining];
        tracks[tracksRemaining] = track;
        return track;
    }

    private void StopMusic()
    {
        if (playlist == null) return;
        StopCoroutine(playlist);
        playlist = null;
        audioSource.Stop();
        audioSource.clip = null;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        TutorialSessionState.StateChanged -= RefreshMusicState;
        Instance = null;
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (audioSource == null) return;
        applicationPaused = pauseStatus;
        if (pauseStatus)
        {
            audioSource.Pause();
            return;
        }
        RefreshMusicState();
        audioSource.UnPause();
    }
}
