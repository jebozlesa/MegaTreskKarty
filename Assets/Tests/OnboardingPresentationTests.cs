using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class OnboardingPresentationTests
{
    private static readonly string[] BattleEnvironmentNames =
    {
        "jungle", "postapocalyptic", "romanarena", "space", "steampunk", "urbancity", "wildwest",
    };

    [Test]
    public void BattleArtworkAndMusicArePairedOutsideTheLibraryPool()
    {
        CollectionAssert.AreEquivalent(BattleEnvironmentNames,
            Resources.LoadAll<Sprite>("Backgrounds/Battle/Art").Select(sprite => sprite.name));
        CollectionAssert.AreEquivalent(BattleEnvironmentNames,
            Resources.LoadAll<AudioClip>("Backgrounds/Battle/Music").Select(clip => clip.name));
        CollectionAssert.AreEquivalent(new[] { "libraryRR_0", "libraryMP_0", "libraryBushido_0" },
            Resources.LoadAll<Sprite>("Backgrounds/Library").Select(sprite => sprite.name));
    }

    [Test]
    public void RoyalRumbleDrawsPairedEnvironmentsAndCampaignKeepsTheMissionArtwork()
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var root = new GameObject("Battle environment", typeof(RectTransform), typeof(Image), typeof(AudioSource));
        root.SetActive(false);
        Type type = RuntimeType("EnvironmentRandomizer");
        var environment = root.AddComponent(type);
        var background = root.GetComponent<Image>();
        var audio = root.GetComponent<AudioSource>();
        type.GetField("backgroundImage").SetValue(environment, background);
        type.GetField("audioSource", privateInstance).SetValue(environment, audio);
        MethodInfo apply = type.GetMethod("ApplyRandomEnvironment", privateInstance);
        PropertyInfo mission = RuntimeType("GameParameters").GetProperty("MissionID");
        object originalMission = mission.GetValue(null);
        var randomState = UnityEngine.Random.state;
        try
        {
            UnityEngine.Random.InitState(410);
            mission.SetValue(null, 0);
            var selected = new HashSet<string>();
            for (int i = 0; i < 80; i++)
            {
                apply.Invoke(environment, null);
                Assert.IsNotNull(background.sprite);
                CollectionAssert.Contains(BattleEnvironmentNames, background.sprite.name);
                Assert.IsNotNull(audio.clip);
                Assert.AreEqual(background.sprite.name, audio.clip.name);
                selected.Add(background.sprite.name);
            }
            CollectionAssert.AreEquivalent(BattleEnvironmentNames, selected);

            var missionArtwork = Resources.Load<Sprite>("Campaign/bushido1");
            Assert.IsNotNull(missionArtwork);
            background.sprite = missionArtwork;
            mission.SetValue(null, 1);
            apply.Invoke(environment, null);
            Assert.AreSame(missionArtwork, background.sprite);
            CollectionAssert.Contains(BattleEnvironmentNames, audio.clip.name);
        }
        finally
        {
            UnityEngine.Random.state = randomState;
            mission.SetValue(null, originalMission);
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void AuthoredBattlefieldOutsideGameDoesNotReadThePreviousCampaignMission()
    {
        var root = new GameObject("Battlefield", typeof(RectTransform), typeof(Image));
        root.SetActive(false);
        Type type = RuntimeType("BackgroundManager");
        var manager = root.AddComponent(type);
        var background = root.GetComponent<Image>();
        type.GetField("backgroundImage").SetValue(manager, background);
        PropertyInfo mission = RuntimeType("GameParameters").GetProperty("MissionID");
        object originalMission = mission.GetValue(null);
        try
        {
            Assert.AreNotEqual("Game", root.scene.name);
            var artwork = Resources.Load<Sprite>("Campaign/bushido1");
            Assert.IsNotNull(artwork);
            background.sprite = artwork;
            mission.SetValue(null, 1);
            type.GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, null);
            Assert.AreSame(artwork, background.sprite);
        }
        finally
        {
            mission.SetValue(null, originalMission);
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [TestCase(1920)]
    [TestCase(2408)]
    public void TutorialDimmerCoversCanvasAroundFittedControls(int height)
    {
        var root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
        try
        {
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var viewport = (RectTransform)root.transform;
            viewport.sizeDelta = new Vector2(1080, height);
            var content = new GameObject("Fitted content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.sizeDelta = new Vector2(930, 1740);
            content.anchoredPosition = new Vector2(12, -30);

            var hint = new GameObject("Hint", typeof(RectTransform));
            hint.transform.SetParent(content, false);
            hint.SetActive(false);
            Type imageType = Type.GetType("UnityEngine.UI.Image, UnityEngine.UI", true);
            var panelImage = (Behaviour)hint.AddComponent(imageType);
            var panel = (RectTransform)hint.transform;
            panel.localScale = Vector3.one * 0.8f;
            var button = new GameObject("OK", typeof(RectTransform)).GetComponent<RectTransform>();
            button.SetParent(panel, false);
            button.anchoredPosition = new Vector2(20, -40);
            Vector3 buttonWorldPosition = button.position;

            MethodInfo attach = RuntimeType("TutorialViewportBackdrop").GetMethod("Attach");
            attach.Invoke(null, new object[] { hint });
            attach.Invoke(null, new object[] { hint });
            hint.SetActive(true);
            Canvas.ForceUpdateCanvases();

            var dimmer = (RectTransform)panel.GetChild(0);
            Assert.AreEqual("Fullscreen Dimmer", dimmer.name);
            Assert.AreEqual(2, panel.childCount);
            Assert.IsFalse(panelImage.enabled);
            Assert.That(Vector3.Distance(buttonWorldPosition, button.position), Is.LessThan(0.01f));
            AssertViewportCoverage();

            viewport.sizeDelta = new Vector2(1080, 2520);
            content.anchoredPosition = new Vector2(-14, 45);
            Canvas.ForceUpdateCanvases();
            AssertViewportCoverage();

            void AssertViewportCoverage()
            {
                var viewportCorners = new Vector3[4];
                var dimmerCorners = new Vector3[4];
                viewport.GetWorldCorners(viewportCorners);
                dimmer.GetWorldCorners(dimmerCorners);
                for (int i = 0; i < viewportCorners.Length; i++)
                {
                    Assert.That(Vector3.Distance(viewportCorners[i], dimmerCorners[i]), Is.LessThan(0.01f));
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void NewAccountDefaultsOnAndMusicRespectsLoginAndRrTutorial()
    {
        const string playerKey = "LoggedInPlayerId";
        const string newPlayer = "onboarding-audio-test-new";
        const string returningPlayer = "onboarding-audio-test-returning";
        const string soundKey = "isSoundMuted";
        const string musicKey = "isMusicMuted";
        bool hadPlayer = PlayerPrefs.HasKey(playerKey);
        string previousPlayer = PlayerPrefs.GetString(playerKey);
        float previousVolume = AudioListener.volume;
        Type settings = RuntimeType("GameAudioSettings");
        Type cache = RuntimeType("TutorialSessionState");
        FieldInfo cachedPlayer = cache.GetField("cachedPlayerId", BindingFlags.NonPublic | BindingFlags.Static);
        FieldInfo cachedState = cache.GetField("cachedState", BindingFlags.NonPublic | BindingFlags.Static);
        object originalCachedPlayer = cachedPlayer.GetValue(null);
        object originalCachedState = cachedState.GetValue(null);
        try
        {
            PlayerPrefs.SetString(playerKey, returningPlayer);
            PlayerPrefs.SetInt($"{soundKey}:{returningPlayer}", 1);
            PlayerPrefs.SetInt($"{musicKey}:{returningPlayer}", 1);
            Assert.IsFalse(ShouldPlay("ShouldPlaySoundEffect"));

            PlayerPrefs.SetString(playerKey, newPlayer);
            settings.GetMethod("EnableDefaultsForNewPlayer").Invoke(null, null);
            Assert.IsTrue(ShouldPlay("ShouldPlaySoundEffect"));
            Assert.IsTrue((bool)settings.GetProperty("IsMusicEnabled").GetValue(null));
            Assert.IsFalse(ShouldPlay("ShouldPlayBackgroundMusic", false));
            StoreTutorialState(completed: false);
            Assert.IsTrue(ShouldPlay("ShouldPlayBackgroundMusic", true));
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Login"));
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Main"));
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Marketplace"));
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Cards"));
            Assert.IsTrue(ShouldPlay("ShouldPlaySoundEffect"));

            StoreTutorialState(completed: true);
            Assert.IsTrue(ShouldPlay("ShouldPlayBackgroundMusic", false));
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Login"));
            string[] menuScenes = { "Main", "Settings", "Cards", "Campaign", "Marketplace",
                "Leaderboard", "MultiplayerLobby" };
            foreach (string scene in menuScenes)
                Assert.IsTrue(ShouldPlay("ShouldPlayMusicInScene", scene), scene);
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Game"), "RR and Bushido play battle audio.");
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Multiplayer"), "MP plays battle audio.");

            VerifyMenuPlaylistTransitions(menuScenes);

            PlayerPrefs.SetString(playerKey, returningPlayer);
            Assert.IsFalse(ShouldPlay("ShouldPlaySoundEffect"));
            Assert.IsFalse((bool)settings.GetProperty("IsMusicEnabled").GetValue(null));
            Assert.IsFalse(ShouldPlay("ShouldPlayBackgroundMusic", true));
            Assert.IsFalse(ShouldPlay("ShouldPlayMusicInScene", "Login"));
        }
        finally
        {
            foreach (string account in new[] { newPlayer, returningPlayer })
            {
                PlayerPrefs.DeleteKey($"{soundKey}:{account}");
                PlayerPrefs.DeleteKey($"{musicKey}:{account}");
            }
            if (hadPlayer) PlayerPrefs.SetString(playerKey, previousPlayer);
            else PlayerPrefs.DeleteKey(playerKey);
            PlayerPrefs.Save();
            cachedPlayer.SetValue(null, originalCachedPlayer);
            cachedState.SetValue(null, originalCachedState);
            var manager = RuntimeType("MusicManager").GetField("Instance").GetValue(null);
            manager?.GetType().GetMethod("RefreshMusicState").Invoke(manager, null);
            AudioListener.volume = previousVolume;
        }

        bool ShouldPlay(string method, params object[] arguments)
            => (bool)settings.GetMethod(method).Invoke(null, arguments);

        void StoreTutorialState(bool completed)
        {
            object state = Activator.CreateInstance(RuntimeType("TutorialStateResponse"));
            object progress = Activator.CreateInstance(RuntimeType("TutorialProgressDto"));
            object rrFlow = Activator.CreateInstance(RuntimeType("TutorialFlowProgressDto"));
            rrFlow.GetType().GetField("completed").SetValue(rrFlow, completed);
            FieldInfo flows = progress.GetType().GetField("flows");
            var values = (IDictionary)Activator.CreateInstance(flows.FieldType);
            values.Add("royal_rumble_first_battle", rrFlow);
            flows.SetValue(progress, values);
            state.GetType().GetField("progress").SetValue(state, progress);
            state.GetType().GetField("success").SetValue(state, true);
            cache.GetMethod("Store").Invoke(null, new[] { newPlayer, state });
        }
    }

    [Test]
    public void MenuPlaylistWaitsBeforePlaybackAndShufflesWithoutRepeats()
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var root = new GameObject("Inactive music manager");
        root.SetActive(false);
        Type type = RuntimeType("MusicManager");
        var manager = root.AddComponent(type);
        var audioObject = new GameObject("Playlist audio", typeof(AudioSource));
        var source = audioObject.GetComponent<AudioSource>();
        var tracks = new[] { "One", "Two", "Three" }
            .Select(name => AudioClip.Create(name, 441, 1, 44100, false)).ToArray();
        var randomState = UnityEngine.Random.state;
        try
        {
            type.GetField("audioSource", privateInstance).SetValue(manager, source);
            type.GetField("tracks", privateInstance).SetValue(manager, tracks.Clone());
            type.GetField("tracksRemaining", privateInstance).SetValue(manager, tracks.Length);
            var playback = (IEnumerator)type.GetMethod("PlayPlaylist", privateInstance).Invoke(manager, null);

            AssertSilence(10f);
            AudioClip previous = null;
            for (int cycle = 0; cycle < 2; cycle++)
            {
                var played = new List<AudioClip>();
                foreach (var _ in tracks)
                {
                    Assert.IsTrue(playback.MoveNext());
                    Assert.IsNull(playback.Current);
                    Assert.IsNotNull(source.clip);
                    Assert.AreNotSame(previous, source.clip);
                    previous = source.clip;
                    played.Add(previous);

                    Assert.IsTrue(playback.MoveNext());
                    Assert.IsInstanceOf<WaitWhile>(playback.Current);
                    source.Stop();
                    AssertSilence(15f);
                }
                CollectionAssert.AreEquivalent(tracks, played);
            }

            void AssertSilence(float seconds)
            {
                Assert.IsTrue(playback.MoveNext());
                Assert.That(playback.Current, Is.TypeOf<WaitForSecondsRealtime>());
                Assert.AreEqual(seconds, ((WaitForSecondsRealtime)playback.Current).waitTime);
                Assert.IsNull(source.clip);
            }
        }
        finally
        {
            UnityEngine.Random.state = randomState;
            UnityEngine.Object.DestroyImmediate(audioObject);
            UnityEngine.Object.DestroyImmediate(root);
            foreach (AudioClip track in tracks)
                UnityEngine.Object.DestroyImmediate(track);
        }
    }

    [Test]
    public void MenuMusicAssetsUseStreaming()
    {
        AudioClip[] tracks = Resources.LoadAll<AudioClip>("Sounds/MenuMusic");
        Assert.IsNotEmpty(tracks);
        foreach (AudioClip track in tracks)
            Assert.AreEqual(AudioClipLoadType.Streaming, track.loadType, track.name);
    }

    private static void VerifyMenuPlaylistTransitions(string[] menuScenes)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = RuntimeType("MusicManager");
        var manager = (Component)type.GetField("Instance").GetValue(null);
        Assert.IsNotNull(manager, "The manager must exist from app startup.");
        MethodInfo changeScene = type.GetMethod("UpdateMusicStateBasedOnScene", privateInstance);
        FieldInfo playlist = type.GetField("playlist", privateInstance);
        var source = manager.GetComponent<AudioSource>();

        changeScene.Invoke(manager, new object[] { "Game" });
        changeScene.Invoke(manager, new object[] { "Login" });
        Assert.IsNull(playlist.GetValue(manager));
        Assert.IsNull(source.clip);
        changeScene.Invoke(manager, new object[] { "Main" });
        object firstPlaylist = playlist.GetValue(manager);
        Assert.IsNotNull(firstPlaylist);
        Assert.IsNull(source.clip, "The first track is delayed.");

        foreach (string scene in menuScenes)
        {
            changeScene.Invoke(manager, new object[] { scene });
            Assert.AreSame(firstPlaylist, playlist.GetValue(manager), scene);
        }

        changeScene.Invoke(manager, new object[] { "Multiplayer" });
        Assert.IsNull(playlist.GetValue(manager));
        Assert.IsNull(source.clip);
        changeScene.Invoke(manager, new object[] { "MultiplayerLobby" });
        Assert.IsNotNull(playlist.GetValue(manager));
        Assert.AreNotSame(firstPlaylist, playlist.GetValue(manager));
        Assert.IsNull(source.clip, "Returning from battle starts a new delay.");
        changeScene.Invoke(manager, new object[] { "Login" });
        Assert.IsNull(playlist.GetValue(manager));
        Assert.IsNull(source.clip);
    }

    private static Type RuntimeType(string name) => Type.GetType($"{name}, Assembly-CSharp", true);
}
