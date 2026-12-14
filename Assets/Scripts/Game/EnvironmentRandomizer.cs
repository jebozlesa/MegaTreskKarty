using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class EnvironmentRandomizer : MonoBehaviour
{
    private const string BattleArtFolder = "Backgrounds/Battle/Art";
    private const string BattleMusicFolder = "Backgrounds/Battle/Music";

    public Image backgroundImage;
    private AudioSource audioSource;
    private bool tutorialFinalHintReached;

    private void Start()
    {
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.volume = 0.5f;
        audioSource.loop = true;
        TutorialSessionState.StateChanged += UpdateAudioState;

        ApplyRandomEnvironment();
        UpdateAudioState();
    }

    private void ApplyRandomEnvironment()
    {
        var environments = new List<(Sprite background, AudioClip music)>();
        foreach (Sprite background in Resources.LoadAll<Sprite>(BattleArtFolder))
        {
            AudioClip music = Resources.Load<AudioClip>($"{BattleMusicFolder}/{background.name}");
            if (music != null)
            {
                environments.Add((background, music));
            }
            else
            {
                Debug.LogWarning($"Battle background '{background.name}' is missing its matching music clip.");
            }
        }

        if (environments.Count == 0)
        {
            Debug.LogWarning("No paired battle backgrounds and music were found.");
            return;
        }

        var environment = environments[Random.Range(0, environments.Count)];
        if (GameParameters.MissionID <= 0)
        {
            backgroundImage.sprite = environment.background;
        }
        audioSource.clip = environment.music;
    }

    private void UpdateAudioState()
    {
        if (audioSource == null) return;
        GameAudioSettings.ApplyMasterAudioState();

        if (audioSource.clip != null && GameAudioSettings.ShouldPlayBackgroundMusic(tutorialFinalHintReached))
        {
            if (!audioSource.isPlaying) audioSource.Play();
        }
        else if (audioSource.isPlaying)
        {
            audioSource.Stop();
        }
    }

    public void OnTutorialFinalHintShown()
    {
        tutorialFinalHintReached = true;
        UpdateAudioState();
    }

    private void OnDestroy()
    {
        TutorialSessionState.StateChanged -= UpdateAudioState;
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (!pauseStatus)
        {
            AudioSettings.Reset(AudioSettings.GetConfiguration());
            if (audioSource != null) UpdateAudioState();
        }
    }
}
