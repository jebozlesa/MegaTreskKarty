using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public class SettingsRuntimeRegressionTests
{
    private Scene settingsScene;

    [UnityTearDown]
    public IEnumerator CloseSettingsScene()
    {
        if (settingsScene.IsValid() && settingsScene.isLoaded)
            yield return SceneManager.UnloadSceneAsync(settingsScene);
    }

    [UnityTest]
    public IEnumerator SettingsButtonsAndLogoutConfirmationShowPressedFeedback()
    {
        yield return SceneManager.LoadSceneAsync("Settings", LoadSceneMode.Additive);
        settingsScene = SceneManager.GetSceneByName("Settings");
        Transform canvas = settingsScene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Canvas>()).Single().transform;
        var buttons = canvas.Find("Settings Safe Area").GetComponentsInChildren<Button>(true)
            .Concat(canvas.Find("LogoutConfirmPanel").GetComponentsInChildren<Button>(true)).ToArray();
        var effectType = System.Type.GetType("CustomButton, Assembly-CSharp", true);
        var pointer = new PointerEventData(null) { button = PointerEventData.InputButton.Left };

        foreach (string action in new[]
                 { "ToggleMusic", "ToggleSound", "OpenTerms", "OpenPrivacy", "ShowLogoutConfirmation", "ConfirmLogout", "HideLogoutConfirmation" })
        {
            Button button = buttons.Single(candidate => candidate.onClick.GetPersistentEventCount() > 0
                && candidate.onClick.GetPersistentMethodName(0) == action);
            var dialog = button.transform.GetComponentsInParent<Transform>(true).SingleOrDefault(parent => parent.name == "LogoutConfirmPanel");
            if (dialog != null) dialog.gameObject.SetActive(true);

            Component effect = button.GetComponent(effectType);
            Assert.IsNotNull(effect, action);
            var foreground = (Image)effectType.GetField("innerImage").GetValue(effect);
            Assert.IsNotNull(foreground, action);
            Assert.AreNotSame(button.targetGraphic, foreground, action);
            Assert.AreEqual("ButtonClick", effectType.GetField("soundEffectType").GetValue(effect).ToString(), action);
            Color original = foreground.color;

            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            Assert.AreEqual(Color.yellow, foreground.color, action);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            yield return null;
            yield return null;
            Assert.AreEqual(original, foreground.color, action);

            if (dialog != null) dialog.gameObject.SetActive(false);
        }
    }

    [UnityTest]
    public IEnumerator LogoutConfirmationReceivesPointerClicksAboveTheSettingsList()
    {
        yield return SceneManager.LoadSceneAsync("Settings", LoadSceneMode.Additive);
        settingsScene = SceneManager.GetSceneByName("Settings");
        Assert.IsTrue(settingsScene.isLoaded);
        GameObject[] roots = settingsScene.GetRootGameObjects();
        GraphicRaycaster raycaster = roots.SelectMany(root => root.GetComponentsInChildren<GraphicRaycaster>()).Single();
        Transform dialog = raycaster.transform.Find("LogoutConfirmPanel");
        Assert.IsNotNull(dialog);
        // Keep the entire portrait layout in view when the batch runner provides a landscape screen.
        raycaster.GetComponent<CanvasScaler>().matchWidthOrHeight = 1f;
        yield return null;
        Canvas.ForceUpdateCanvases();

        Button logout = FindButton("ShowLogoutConfirmation");
        Button nah = FindButton("HideLogoutConfirmation");
        Button yeah = FindButton("ConfirmLogout");
        Object controller = logout.onClick.GetPersistentTarget(0);
        Assert.AreSame(controller, nah.onClick.GetPersistentTarget(0));
        Assert.AreSame(controller, yeah.onClick.GetPersistentTarget(0));

        Assert.IsFalse(dialog.gameObject.activeSelf);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Canvas.ForceUpdateCanvases();
            Click(logout);
            Assert.IsTrue(dialog.gameObject.activeSelf);

            yield return null;
            Canvas.ForceUpdateCanvases();
            GameObject cancelHit = Hit(nah);
            Assert.AreSame(nah, cancelHit.GetComponentInParent<Button>(), $"{cancelHit.name} intercepted Nah.");
            Assert.AreSame(yeah, Hit(yeah).GetComponentInParent<Button>(), "Yeah should receive a click without executing logout.");
            Assert.IsTrue(Hit(logout).transform.IsChildOf(dialog), "The open modal should block the underlying Logout button.");
            Click(nah);
            Assert.IsFalse(dialog.gameObject.activeSelf, "Nah should dismiss the confirmation.");
        }

        Button FindButton(string callback)
        {
            return roots.SelectMany(root => root.GetComponentsInChildren<Button>(true))
                .Single(button => button.onClick.GetPersistentEventCount() > 0
                    && button.onClick.GetPersistentMethodName(0) == callback);
        }

        GameObject Hit(Button button)
        {
            var rect = (RectTransform)button.transform;
            var pointer = new PointerEventData(null)
            {
                position = RectTransformUtility.WorldToScreenPoint(raycaster.eventCamera, rect.TransformPoint(rect.rect.center))
            };
            var hits = new List<RaycastResult>();
            raycaster.Raycast(pointer, hits);
            Assert.IsNotEmpty(hits, $"No hit at {pointer.position} for {button.name} in {Screen.width} × {Screen.height}.");
            return hits[0].gameObject;
        }

        void Click(Button button)
        {
            GameObject target = Hit(button);
            Assert.AreSame(button, target.GetComponentInParent<Button>(), $"{target.name} intercepted {button.name}.");
            ExecuteEvents.ExecuteHierarchy(target, new PointerEventData(null) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler);
        }
    }

    [Test]
    public void GameAudioSettingsSource_DefinesReleaseAudioOwnership()
    {
        string source = ReadScript("GameAudioSettings.cs");

        StringAssert.Contains("SoundMutedKey = \"isSoundMuted\"", source);
        StringAssert.Contains("MusicMutedKey = \"isMusicMuted\"", source);
        StringAssert.Contains("AudioListener.volume = IsSoundEnabled ? 1f : 0f", source);
        StringAssert.Contains("ShouldPlaySoundEffect()", source);
    }

    [Test]
    public void SettingsControllerSource_HidesAvatarAndUsesTemporaryGooglePlayLinks()
    {
        string source = ReadScript("SettingsController.cs");

        StringAssert.Contains("https://play.google.com/store", source);
        StringAssert.Contains("avatarEntryObject.SetActive(false)", source);
        StringAssert.Contains("PlayerSessionLogout.LogoutAndLoadLogin", source);
    }

    [Test]
    public void LogoutSource_ClearsLocalSessionKeys()
    {
        string source = ReadScript("PlayerSessionLogout.cs");
        StringAssert.Contains("DeleteKey(\"username\")", source);
        StringAssert.Contains("DeleteKey(\"email\")", source);
        StringAssert.Contains("DeleteKey(\"password\")", source);
        StringAssert.Contains("DeleteKey(\"LoggedInPlayerId\")", source);
        StringAssert.Contains("DeleteKey(\"RoomCode\")", source);
        StringAssert.Contains("DeleteKey(\"IsWaitingForOpponent\")", source);
        StringAssert.Contains("ClearRuntimeLoginState", source);
    }

    private static string ReadScript(string fileName)
    {
        string sourcePath = Path.Combine(Application.dataPath, "Scripts", fileName);
        Assert.IsTrue(File.Exists(sourcePath), fileName + " was not found.");
        return File.ReadAllText(sourcePath);
    }
}
