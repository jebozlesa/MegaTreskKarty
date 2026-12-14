using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

public class MultiplayerScoreLimitRegressionTests
{
    private GameObject root;
    private string previousRoom;
    private bool hadRoom;

    [SetUp]
    public void SetUp()
    {
        hadRoom = PlayerPrefs.HasKey("RoomCode");
        previousRoom = PlayerPrefs.GetString("RoomCode");
        root = new GameObject("ScoreLimitTest");
        root.SetActive(false);
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(root);
        PlayerPrefs.DeleteKey("RoomCode");
        if (hadRoom) PlayerPrefs.SetString("RoomCode", previousRoom);
    }

    [Test]
    public void MatchStateMapperPreservesServerScore()
    {
        object state = RuntimeType("BattleContractMapper")
            .GetMethod("ParseMatchStateResult", BindingFlags.Static | BindingFlags.Public)
            .Invoke(null, new object[]
            {
                "{\"success\":true,\"matchState\":{\"roomCode\":\"ROOM\",\"viewerPlayerId\":\"p1\"," +
                "\"score\":{\"version\":1,\"target\":3,\"byPlayerId\":{\"p1\":2,\"p2\":1}}}}"
            });

        object score = state.GetType().GetField("score").GetValue(state);
        Assert.IsNotNull(score);
        Assert.AreEqual(3, score.GetType().GetField("target").GetValue(score));
        object byPlayer = score.GetType().GetField("byPlayerId").GetValue(score);
        Assert.AreEqual(2, byPlayer.GetType().GetProperty("Item").GetValue(byPlayer, new object[] { "p1" }));
    }

    [Test]
    public void ScoreLimitCompletionWaitsForFinalTimelinePlayback()
    {
        Component service = root.AddComponent(RuntimeType("MultiplayerService"));
        Component fight = root.AddComponent(RuntimeType("FightSystemMultiplayer"));
        ((Behaviour)fight).enabled = false;
        Set(service, "roomCode", "ROOM");
        Set(service, "myPlayerId", "p1");
        Set(service, "localPrepared", true);
        Set(service, "serverStarted", true);
        Set(service, "fightSystem", fight);
        Set(fight, "multiplayerService", service);
        PlayerPrefs.SetString("RoomCode", "ROOM");
        root.SetActive(true);

        object completed = ScoreLimitState();
        Invoke(service, "ObserveBattleSnapshot", completed);

        Assert.IsFalse((bool)service.GetType().GetProperty("CanInteractWithBattle").GetValue(service));
        Assert.IsTrue((bool)service.GetType().GetProperty("CanReceiveBattleResult").GetValue(service));
        Assert.IsTrue((bool)service.GetType().GetProperty("HasStagedScoreLimitCompletion").GetValue(service));
        Assert.IsTrue(PlayerPrefs.HasKey("RoomCode"), "Room ownership must survive until playback finishes.");
        Assert.AreNotEqual("WON", fight.GetType().GetField("state").GetValue(fight).ToString());

        Assert.IsTrue((bool)Invoke(service, "CompleteStagedScoreLimitAfterPlayback"));
        Assert.IsFalse(PlayerPrefs.HasKey("RoomCode"));
        Assert.AreEqual("WON", fight.GetType().GetField("state").GetValue(fight).ToString());
        Assert.IsFalse((bool)service.GetType().GetProperty("CanReceiveBattleResult").GetValue(service));
    }

    [TestCase("score_limit", "p1", "p2", "Leaderboard")]
    [TestCase("score_limit", "p2", "p1", "Leaderboard")]
    [TestCase("input_timeout", "p1", "p2", "Leaderboard")]
    [TestCase("input_timeout", "p2", "p1", "Leaderboard")]
    [TestCase("opponent_left", "p1", "p2", "Leaderboard")]
    [TestCase("surrender", "p1", "p2", "Leaderboard")]
    [TestCase("timeout", "p1", "p2", "Leaderboard")]
    [TestCase("timeout", "p2", "p1", "Lobby")]
    [TestCase("cancelled", null, null, "Lobby")]
    public void CompletedMatchChoosesApprovedDestination(
        string reason,
        string winner,
        string loser,
        string expectedDestination)
    {
        Component service = root.AddComponent(RuntimeType("MultiplayerService"));
        Component fight = root.AddComponent(RuntimeType("FightSystemMultiplayer"));
        ((Behaviour)fight).enabled = false;
        Set(service, "roomCode", "ROOM");
        Set(service, "myPlayerId", "p1");
        Set(service, "fightSystem", fight);
        PlayerPrefs.SetString("RoomCode", "ROOM");
        root.SetActive(true);

        object completed = CompletedState(reason, winner, loser);
        object destination = Invoke(service, "PrepareRemoteMatchCompletion", completed);

        Assert.AreEqual(expectedDestination, destination.ToString());
    }

    [Test]
    public void MultiplayerServiceUsesLeaderboardRouteAfterResultDelay()
    {
        string source = System.IO.File.ReadAllText(System.IO.Path.Combine(
            Application.dataPath,
            "Scripts",
            "Multiplayer",
            "MultiplayerService.cs"
        ));

        int route = source.IndexOf("private IEnumerator ReturnToLeaderboardAfterResultDelay()", System.StringComparison.Ordinal);
        Assert.GreaterOrEqual(route, 0);
        int delay = source.IndexOf("yield return new WaitForSeconds(2f);", route, System.StringComparison.Ordinal);
        int preference = source.IndexOf("LeaderboardController.QueueInitialMode(\"mp\")", route, System.StringComparison.Ordinal);
        int sceneLoad = source.IndexOf("SceneManager.LoadScene(LeaderboardScene);", route, System.StringComparison.Ordinal);
        Assert.Greater(delay, route);
        Assert.Greater(preference, delay);
        Assert.Greater(sceneLoad, preference);
        StringAssert.DoesNotContain("ReturnToMainAfterCompletedPlayback", source);
    }

    [TestCase("p1", false)]
    [TestCase("p2", false)]
    [TestCase("p2", true)]
    public void MatchHeaderShowsTheSameSeatsAndScoreForBothViewers(string viewer, bool reverseSeatList)
    {
        var header = CreateMatchHeader(viewer);
        Invoke(header.Service, "ProcessPlayersInfo", ActiveMatchState(viewer, reverseSeatList));

        Assert.AreEqual("Home", header.LeftName.GetType().GetProperty("text").GetValue(header.LeftName));
        Assert.AreEqual("Guest", header.RightName.GetType().GetProperty("text").GetValue(header.RightName));
        AssertIndicatorCount(header.LeftIndicators, 2);
        AssertIndicatorCount(header.RightIndicators, 1);
    }

    [UnityTest]
    public IEnumerator GuestSeesTheHomeWinningPointAfterFinalPlayback()
    {
        var header = CreateMatchHeader("p2");
        yield return null;
        Invoke(header.Service, "ProcessPlayersInfo", ActiveMatchState("p2", false));

        object completed = CompletedState("score_limit", "p1", "p2", true, "p2");
        object finalScore = completed.GetType().GetField("score").GetValue(completed);
        Set(finalScore, "byPlayerId", new Dictionary<string, int> { ["p1"] = 3, ["p2"] = 2 });
        Invoke(header.Service, "ObserveBattleSnapshot", completed);
        Assert.IsFalse(IndicatorDead(header.LeftIndicators, 2), "The winning point waits for playback.");

        var steps = Activator.CreateInstance(typeof(List<>).MakeGenericType(RuntimeType("BattleStep")));
        var playback = (IEnumerator)Invoke(header.Processor, "PlayTimelineAndRefresh", null, null, "guest-card", "home-card", steps);
        Assert.IsTrue(playback.MoveNext());
        Assert.IsFalse(IndicatorDead(header.LeftIndicators, 2));
        yield return playback.Current;
        Assert.IsFalse(playback.MoveNext(), "The completed match does not start another round.");

        AssertIndicatorCount(header.LeftIndicators, 3);
        AssertIndicatorCount(header.RightIndicators, 2);
    }

    [Test]
    public void KillCounterRendersServerScoreWithoutOwningMatchResult()
    {
        Component manager = root.AddComponent(RuntimeType("MultiplayerKillCounterManager"));
        Array playerIndicators = CreateIndicators("Player");
        Array enemyIndicators = CreateIndicators("Enemy");
        Set(manager, "playerKillIndicators", playerIndicators);
        Set(manager, "enemyKillIndicators", enemyIndicators);
        root.SetActive(true);

        object score = Activator.CreateInstance(RuntimeType("MatchScoreDto"));
        Set(score, "version", 1);
        Set(score, "target", 3);
        Set(score, "byPlayerId", new Dictionary<string, int>
        {
            ["p1"] = 2,
            ["p2"] = 1,
        });
        Invoke(manager, "RenderServerScore", score, "p1", "p2");

        Assert.AreEqual(2, manager.GetType().GetProperty("PlayerKillCount").GetValue(manager));
        Assert.AreEqual(1, manager.GetType().GetProperty("EnemyKillCount").GetValue(manager));
        Assert.IsTrue(IndicatorDead(playerIndicators, 0));
        Assert.IsTrue(IndicatorDead(playerIndicators, 1));
        Assert.IsFalse(IndicatorDead(playerIndicators, 2));
        Assert.IsTrue(IndicatorDead(enemyIndicators, 0));
        Assert.IsFalse(IndicatorDead(enemyIndicators, 1));
        Assert.IsNull(manager.GetType().GetMethod("OnPlayerKilledEnemyCard"));
        Assert.IsNull(manager.GetType().GetMethod("OnEnemyKilledPlayerCard"));
    }

    private Array CreateIndicators(string prefix)
    {
        Type indicatorType = RuntimeType("KillCounterUI");
        Array indicators = Array.CreateInstance(indicatorType, 3);
        for (int index = 0; index < 3; index++)
        {
            GameObject item = new GameObject(prefix + index);
            item.transform.SetParent(root.transform);
            item.AddComponent<Image>();
            indicators.SetValue(item.AddComponent(indicatorType), index);
        }
        return indicators;
    }

    private (Component Service, Component Processor, Component LeftName, Component RightName,
        Array LeftIndicators, Array RightIndicators) CreateMatchHeader(string viewer)
    {
        Component service = root.AddComponent(RuntimeType("MultiplayerService"));
        Component fight = root.AddComponent(RuntimeType("FightSystemMultiplayer"));
        Component processor = root.AddComponent(RuntimeType("BattleResultProcessor"));
        Component manager = root.AddComponent(RuntimeType("MultiplayerKillCounterManager"));
        ((Behaviour)fight).enabled = false;
        ((Behaviour)processor).enabled = false;
        Set(service, "roomCode", "ROOM");
        Set(service, "myPlayerId", viewer);
        Set(service, "fightSystem", fight);
        Set(fight, "multiplayerService", service);
        Set(fight, "battleResultProcessor", processor);
        Set(processor, "fightSystem", fight);
        Set(processor, "multiplayerService", service);
        Set(processor, "killCounterManager", manager);
        PlayerPrefs.SetString("RoomCode", "ROOM");

        Type textType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro", true);
        var leftLabel = new GameObject("LeftName", typeof(RectTransform));
        var rightLabel = new GameObject("RightName", typeof(RectTransform));
        leftLabel.transform.SetParent(root.transform);
        rightLabel.transform.SetParent(root.transform);
        Component leftName = leftLabel.AddComponent(textType);
        Component rightName = rightLabel.AddComponent(textType);
        Set(service, "playerNameText", leftName);
        Set(service, "enemyNameText", rightName);

        Array leftIndicators = CreateIndicators("Left");
        Array rightIndicators = CreateIndicators("Right");
        Set(manager, "playerKillIndicators", leftIndicators);
        Set(manager, "enemyKillIndicators", rightIndicators);
        root.SetActive(true);
        return (service, processor, leftName, rightName, leftIndicators, rightIndicators);
    }

    private static object ActiveMatchState(string viewer, bool reverseSeatList)
    {
        const string home = "{\"seat\":\"player1\",\"playerId\":\"p1\",\"username\":\"Home\"}";
        const string guest = "{\"seat\":\"player2\",\"playerId\":\"p2\",\"username\":\"Guest\"}";
        string seats = reverseSeatList ? guest + "," + home : home + "," + guest;
        return RuntimeType("BattleContractMapper").GetMethod("ParseMatchStateResult", BindingFlags.Static | BindingFlags.Public)
            .Invoke(null, new object[]
            {
                "{\"success\":true,\"matchState\":{\"roomCode\":\"ROOM\",\"viewerPlayerId\":\"" + viewer + "\"," +
                "\"status\":\"active\",\"phase\":\"waiting_for_attacks\",\"seats\":[" + seats + "]," +
                "\"score\":{\"version\":1,\"target\":3,\"byPlayerId\":{\"p2\":1,\"p1\":2}}}}"
            });
    }

    private static void AssertIndicatorCount(Array indicators, int count)
    {
        for (int index = 0; index < indicators.Length; index++)
        {
            Assert.AreEqual(index < count, IndicatorDead(indicators, index), $"Indicator {index} for score {count}");
        }
    }

    private static bool IndicatorDead(Array indicators, int index)
    {
        object indicator = indicators.GetValue(index);
        return (bool)indicator.GetType().GetProperty("IsDead").GetValue(indicator);
    }

    private static object ScoreLimitState()
    {
        return CompletedState("score_limit", "p1", "p2", true);
    }

    private static object CompletedState(
        string reason,
        string winner,
        string loser,
        bool hasLastResult = false,
        string viewer = "p1")
    {
        return JsonUtility.FromJson(
            "{\"schemaVersion\":2,\"roomCode\":\"ROOM\",\"viewerPlayerId\":\"" + viewer + "\"," +
            "\"status\":\"completed\",\"phase\":\"completed\",\"playersCount\":2," +
            "\"battle\":{\"hasLastResult\":" + (hasLastResult ? "true" : "false") + "}," +
            "\"score\":{\"version\":1,\"target\":3,\"byPlayerId\":{\"p1\":3,\"p2\":2}}," +
            "\"matchResult\":{\"reason\":\"" + reason + "\",\"winnerPlayerId\":" +
            (winner == null ? "null" : "\"" + winner + "\"") + ",\"loserPlayerId\":" +
            (loser == null ? "null" : "\"" + loser + "\"") + "}}",
            RuntimeType("MatchStateDto")
        );
    }

    private static Type RuntimeType(string name)
    {
        Type type = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(type, "Type " + name + " was not found in Assembly-CSharp.");
        return type;
    }

    private static object Invoke(object target, string method, params object[] args)
    {
        MethodInfo info = target.GetType().GetMethod(method,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(info, "Method " + method + " was not found.");
        return info.Invoke(target, args);
    }

    private static void Set(object target, string field, object value)
    {
        FieldInfo info = target.GetType().GetField(field,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(info, "Field " + field + " was not found.");
        info.SetValue(target, value);
    }
}
