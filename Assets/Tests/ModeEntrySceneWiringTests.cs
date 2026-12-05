using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class ModeEntrySceneWiringTests
{
    [TestCase("MpDeckUnavailableDialog", "MP DECK")]
    [TestCase("BushidoDeckUnavailableDialog", "BUSHIDO DECK")]
    [TestCase("EntryCheckUnavailableDialog", "CHECK YOUR DECK")]
    [TestCase("ConnectivityNotice", "CAN'T CONNECT")]
    public void AuthoredNoticeHasOneVisibleOkAndNoFullScreenDismissal(string name, string expectedCopy)
    {
        Type database = Type.GetType("UnityEditor.AssetDatabase, UnityEditor.CoreModule", true);
        MethodInfo load = database.GetMethod("LoadAssetAtPath", new[] { typeof(string), typeof(Type) });
        var prefab = (GameObject)load.Invoke(null, new object[] { "Assets/Prefabs/ModeEntry/" + name + ".prefab", typeof(GameObject) });
        Assert.IsNotNull(prefab, "Expected authored mode-entry prefab.");
        Assert.IsFalse(prefab.activeSelf);
        var rect = prefab.GetComponent<RectTransform>();
        Assert.AreEqual(Vector2.zero, rect.anchorMin);
        Assert.AreEqual(Vector2.one, rect.anchorMax);
        Assert.AreEqual(Vector3.one, rect.localScale);
        Component dialog = prefab.GetComponent(Type.GetType("ConfirmDialogController, Assembly-CSharp", true));
        Assert.IsNotNull(dialog);
        var text = (Component)Field(dialog, "messageText");
        StringAssert.Contains(expectedCopy, (string)text.GetType().GetProperty("text").GetValue(text));
        Button[] buttons = prefab.GetComponentsInChildren<Button>(true);
        Assert.AreEqual(1, buttons.Length);
        Component custom = buttons[0].GetComponent(Type.GetType("CustomButton, Assembly-CSharp", true));
        Assert.IsNotNull(custom);
        var click = (UnityEvent)custom.GetType().GetField("onDelayedClick").GetValue(custom);
        Assert.AreEqual(1, click.GetPersistentEventCount());
        Assert.AreEqual("Confirm", click.GetPersistentMethodName(0));
        Assert.AreSame(dialog, click.GetPersistentTarget(0));
        Assert.AreEqual(0, buttons[0].onClick.GetPersistentEventCount());
    }

    [Test]
    public void MainGatesOnlineDestinationsAndKeepsSettingsLocal()
    {
        string scene = File.ReadAllText(Path.Combine(Application.dataPath, "Scenes", "Main.unity"));
        Assert.AreEqual(2, Regex.Matches(scene, "m_MethodName: LoadSceneWithDeckCheck").Count);
        StringAssert.Contains("deckContextId: mp", scene);
        StringAssert.Contains("deckContextId: campaign:bushido", scene);
        foreach (Match match in Regex.Matches(scene, @"m_MethodName: (\w+)(?:(?!m_MethodName:)[\s\S])*?m_StringArgument: (MultiplayerLobby|Campaign)\r?\n"))
            Assert.AreEqual("LoadSceneWithDeckCheck", match.Groups[1].Value);
        foreach (Match match in Regex.Matches(scene, @"m_MethodName: (\w+)(?:(?!m_MethodName:)[\s\S])*?m_StringArgument: (Cards|Marketplace|Leaderboard|Settings)\r?\n"))
            Assert.AreEqual(match.Groups[2].Value == "Settings" ? "LoadScene" : "LoadOnlineScene", match.Groups[1].Value);
        Assert.AreEqual(3, Regex.Matches(scene, "m_MethodName: LoadOnlineScene").Count);
        Assert.AreEqual(1, Regex.Matches(scene, "m_MethodName: LoadSceneGame").Count);
    }

    [Test]
    public void TheSixNonMatchScenesUseOneNoticeAndTheCampaignMissionsEnterThroughPlayButton()
    {
        string meta = File.ReadAllText(Path.Combine(Application.dataPath, "Prefabs/ModeEntry/ConnectivityNotice.prefab.meta"));
        string guid = Regex.Match(meta, @"guid: (\w+)").Groups[1].Value;
        foreach (string name in new[] { "Main", "Campaign", "Cards", "Marketplace", "Leaderboard", "MultiplayerLobby" })
        {
            string scene = File.ReadAllText(Path.Combine(Application.dataPath, "Scenes", name + ".unity"));
            Assert.AreEqual(1, Regex.Matches(scene, @"m_SourcePrefab: \{fileID: 100100000, guid: " + guid).Count, name);
            StringAssert.IsMatch(@"dialog: \{fileID: [1-9]\d*\}", scene, name);
        }
        foreach (string name in new[] { "Login", "Settings", "Game", "Multiplayer" })
        {
            string scene = File.ReadAllText(Path.Combine(Application.dataPath, "Scenes", name + ".unity"));
            StringAssert.DoesNotContain(guid, scene, name);
        }

        string map = File.ReadAllText(Path.Combine(Application.dataPath, "Scenes", "Campaign.unity"));
        Assert.AreEqual(10, Regex.Matches(map, @"value: LoadSceneGame\r?\n").Count);
        StringAssert.DoesNotContain("CampaignProgressUnavailableDialog", map);
    }

    [TestCase(1080, 1920)]
    [TestCase(1080, 2400)]
    public void ConnectivityCopyFitsTheAuthoredDialog(int width, int height)
    {
        Type database = Type.GetType("UnityEditor.AssetDatabase, UnityEditor.CoreModule", true);
        MethodInfo load = database.GetMethod("LoadAssetAtPath", new[] { typeof(string), typeof(Type) });
        var prefab = (GameObject)load.Invoke(null, new object[]
        {
            "Assets/Prefabs/ModeEntry/ConnectivityNotice.prefab", typeof(GameObject),
        });
        Canvas modalCanvas = prefab.GetComponent<Canvas>();
        Assert.IsNotNull(modalCanvas);
        Assert.IsNotNull(prefab.GetComponent<GraphicRaycaster>());
        var root = new GameObject("Notice test canvas", typeof(RectTransform), typeof(Canvas));
        try
        {
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            GameObject instance = UnityEngine.Object.Instantiate(prefab, root.transform, false);
            var dialog = instance.GetComponent(Type.GetType("ConfirmDialogController, Assembly-CSharp", true));
            Type gateType = Type.GetType("OnlineActionGate, Assembly-CSharp", true);
            Component gate = root.AddComponent(gateType);
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            gateType.GetField("dialog", privateInstance).SetValue(gate, dialog);
            var text = (Component)Field(dialog, "messageText");
            MethodInfo forceMesh = text.GetType().GetMethod("ForceMeshUpdate", new[] { typeof(bool), typeof(bool) });
            foreach (bool offline in new[] { false, true })
            {
                gateType.GetField("isOffline", privateInstance).SetValue(gate, (Func<bool>)(() => offline));
                gateType.GetMethod("ShowUnavailable").Invoke(null, new object[] { gate, null, null });
                Canvas instanceCanvas = instance.GetComponent<Canvas>();
                Assert.IsTrue(instanceCanvas.overrideSorting);
                Assert.Greater(instanceCanvas.sortingOrder, 100, "The notice must cover highlighted tutorial controls.");
                Canvas.ForceUpdateCanvases();
                forceMesh.Invoke(text, new object[] { true, true });
                string message = (string)text.GetType().GetProperty("text").GetValue(text);
                StringAssert.StartsWith(offline ? "YOU'RE OFFLINE." : "CAN'T CONNECT RIGHT NOW.", message);
                Assert.IsFalse((bool)text.GetType().GetProperty("isTextOverflowing").GetValue(text), message);
                Assert.Greater(((RectTransform)text.transform).rect.width, 0f);
                dialog.GetType().GetMethod("Confirm").Invoke(dialog, null);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void RoyalRumbleUsesTheSameAuthoredRetryAndBackInGameAndLeaderboard()
    {
        const string relativePath = "Prefabs/ModeEntry/ServiceUnavailableRetryDialog.prefab";
        Type database = Type.GetType("UnityEditor.AssetDatabase, UnityEditor.CoreModule", true);
        MethodInfo load = database.GetMethod("LoadAssetAtPath", new[] { typeof(string), typeof(Type) });
        var prefab = (GameObject)load.Invoke(null, new object[] { "Assets/" + relativePath, typeof(GameObject) });
        Assert.IsNotNull(prefab);
        Assert.IsFalse(prefab.activeSelf);
        Component dialog = prefab.GetComponent(Type.GetType("ConfirmDialogController, Assembly-CSharp", true));
        Assert.AreSame(prefab, Field(dialog, "panelRoot"));
        var actions = new System.Collections.Generic.List<string>();
        foreach (Button button in prefab.GetComponentsInChildren<Button>(true))
        {
            Component custom = button.GetComponent(Type.GetType("CustomButton, Assembly-CSharp", true));
            var click = (UnityEvent)custom.GetType().GetField("onDelayedClick").GetValue(custom);
            Assert.AreEqual(1, click.GetPersistentEventCount());
            Assert.AreSame(dialog, click.GetPersistentTarget(0));
            actions.Add(click.GetPersistentMethodName(0));
        }
        CollectionAssert.AreEquivalent(new[] { "Confirm", "Cancel" }, actions);

        string meta = File.ReadAllText(Path.Combine(Application.dataPath, relativePath + ".meta"));
        string prefabGuid = Regex.Match(meta, @"guid: (\w+)").Groups[1].Value;
        foreach (string sceneName in new[] { "Game", "Leaderboard" })
        {
            string scene = File.ReadAllText(Path.Combine(Application.dataPath, "Scenes", sceneName + ".unity"));
            StringAssert.Contains("guid: " + prefabGuid, scene);
            StringAssert.IsMatch(@"serviceUnavailableDialog: \{fileID: [1-9]\d*\}", scene);
        }
    }

    [Test]
    public void RoyalRumbleRecordFailureLocksTheAttackAndShowsRetry()
    {
        var root = new GameObject("RR test", typeof(RectTransform), typeof(Canvas));
        root.SetActive(false);
        try
        {
            Type shellType = Type.GetType("RoyalRumbleShellController, Assembly-CSharp", true);
            var shell = root.AddComponent(shellType);
            var buttonObject = new GameObject("Attack", typeof(RectTransform), typeof(Button));
            buttonObject.transform.SetParent(root.transform, false);
            var button = buttonObject.GetComponent<Button>();
            shellType.GetField("attackButton1").SetValue(shell, button);

            var panel = new GameObject("Recovery", typeof(RectTransform));
            panel.transform.SetParent(root.transform, false);
            var dialog = panel.AddComponent(Type.GetType("ConfirmDialogController, Assembly-CSharp", true));
            panel.SetActive(false);
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            shellType.GetField("serviceUnavailableDialog", privateInstance).SetValue(shell, dialog);

            shellType.GetMethod("ShowRecordRetry", privateInstance).Invoke(shell, null);
            Assert.IsFalse(button.interactable);
            Assert.AreEqual(true, shellType.GetField("isBusy", privateInstance).GetValue(shell));
            Assert.IsTrue(panel.activeSelf);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static object Field(Component component, string name) => component.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(component);
}
