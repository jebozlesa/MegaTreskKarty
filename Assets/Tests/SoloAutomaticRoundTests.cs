using System;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class SoloAutomaticRoundTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [TestCase("RoyalRumble", 96, "flintlockPistol")]
    [TestCase("RoyalRumble", 30, "siege")]
    [TestCase("CampaignOnline", 96, "flintlockPistol")]
    [TestCase("CampaignOnline", 54, "autoportrait")]
    public void AutomaticAttackSubmitsOncePerServerRoundWhileActionStaysPending(
        string prefix, int attackId, string actionType)
    {
        var root = new GameObject("SoloAutomaticRoundTest");
        root.SetActive(false);
        try
        {
            Type shellType = RuntimeType(prefix + "ShellController");
            var shell = (MonoBehaviour)root.AddComponent(shellType);
            var manager = (Behaviour)root.AddComponent(RuntimeType("ServerFunctionsManager"));
            manager.enabled = false; // The service settles locally without dispatching a request.
            Component service = root.AddComponent(RuntimeType(prefix + "Service"));
            SetField(service, "serverFunctionsManager", manager);
            SetField(shell, prefix == "RoyalRumble" ? "royalRumbleService" : "campaignService", service);
            SetField(shell, "playerId", "solo-auto-player");
            SetField(shell, "autoStart", false);

            var cardObject = new GameObject("Active fighter");
            cardObject.transform.SetParent(root.transform, false);
            cardObject.SetActive(false);
            Component card = cardObject.AddComponent(RuntimeType("Kard"));
            SetField(card, "cardId", "shooter");
            SetField(card, "attack1", attackId);

            string missingUi = prefix == "RoyalRumble"
                ? "RR scene is missing required attack UI references"
                : "Missing required scene references";
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape($"[{shellType.Name}] {missingUi}")));
            root.SetActive(true);
            shellType.GetMethod("PrepareAttackSelectionFlow", Instance).Invoke(shell, null);
            SetField(shell, "renderedPlayerActiveCard", card);

            SetSession("first-session", 1, 1);
            CheckSubmission(expected: true);
            CheckSubmission(expected: false);
            SetSession("first-session", 2, 1);
            CheckSubmission(expected: true);
            CheckSubmission(expected: false);
            SetSession("first-session", 3, 1);
            CheckSubmission(expected: true);

            // A re-render or an older snapshot cannot dispatch a second request.
            SetSession("first-session", 3, 0);
            CheckSubmission(expected: false);
            SetSession("first-session", 2, 1);
            CheckSubmission(expected: false);
            SetSession("next-session", 1, 1);
            CheckSubmission(expected: true);

            if (prefix == "RoyalRumble" && attackId == 96)
            {
                var tutorialObject = new GameObject("RR tutorial");
                tutorialObject.transform.SetParent(root.transform, false);
                tutorialObject.SetActive(false);
                Component tutorial = tutorialObject.AddComponent(RuntimeType("RoyalRumbleTutorialController"));
                SetField(tutorial, "initialized", true);
                SetField(shell, "tutorialController", tutorial);
                object tutorialFlow = tutorial.GetType().GetField("flow", Instance).GetValue(tutorial);
                PropertyInfo stage = tutorialFlow.GetType().GetProperty("Stage");
                PropertyInfo hint = tutorialFlow.GetType().GetProperty("HintIndex");

                SetSession("tutorial-session", 1, 1);
                hint.SetValue(tutorialFlow, 3);
                stage.SetValue(tutorialFlow, Enum.Parse(stage.PropertyType, "AwaitingAction"));
                CheckSubmission(expected: false);
                hint.SetValue(tutorialFlow, 4);
                stage.SetValue(tutorialFlow, Enum.Parse(stage.PropertyType, "Resolving"));
                CheckSubmission(expected: true);
                CheckSubmission(expected: false);
            }

            void SetSession(string sessionId, int battleCount, int turnsRemaining)
            {
                string json =
                    $"{{\"sessionId\":\"{sessionId}\",\"status\":\"awaiting_attack\","
                    + $"\"progress\":{{\"battleCount\":{battleCount}}},"
                    + "\"active\":{\"playerCardId\":\"shooter\",\"enemyCardId\":\"target\"},"
                    + $"\"playerDeck\":{{\"cards\":[{{\"cardId\":\"shooter\",\"attack1\":{attackId},"
                    + $"\"ongoingActions\":[{{\"type\":\"{actionType}\",\"sourceAttackId\":{attackId},"
                    + $"\"targetCardId\":\"target\",\"turnsRemaining\":{turnsRemaining}}}]}}]}}}}";
                SetField(shell, "currentSession", JsonUtility.FromJson(json, RuntimeType(prefix + "SessionDto")));
            }

            void CheckSubmission(bool expected)
            {
                shellType.GetMethod("UpdateAttackButtons", Instance).Invoke(shell, null);
                var busy = shellType.GetField("isBusy", Instance);
                Assert.That(busy.GetValue(shell), Is.EqualTo(expected));
                shell.StopAllCoroutines();
                busy.SetValue(shell, false);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static Type RuntimeType(string name) => Type.GetType($"{name}, Assembly-CSharp", true);

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, Instance).SetValue(target, value);
}
