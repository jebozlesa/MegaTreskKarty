using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class SimultaneousDamagePlaybackTests
{
    [UnityTest]
    public IEnumerator PlayerAndOpponentReactTogetherBeforeCarHitEffects()
        => VerifyCollision(attackerIsPlayer: true, startingHealth: 20, recoil: 2, applyEffects: true);

    [UnityTest]
    public IEnumerator EnemyCarHitAnimatesBothLethalHitsTogether()
        => VerifyCollision(attackerIsPlayer: false, startingHealth: 2, recoil: 2, applyEffects: false);

    [UnityTest]
    public IEnumerator CarHitWithoutRecoilAnimatesOnlyItsTarget()
        => VerifyCollision(attackerIsPlayer: true, startingHealth: 20, recoil: 0, applyEffects: false);

    [UnityTest]
    public IEnumerator ExperimentShakesBothCardsTogetherBeforeKnowledgeBuff()
        => VerifyCollision(attackerIsPlayer: true, startingHealth: 20, recoil: 2, applyEffects: false, attackId: 41, impact: 1);

    [UnityTest]
    public IEnumerator ExperimentWithOnlySelfDamageShakesOnlyAttacker()
        => VerifyCollision(attackerIsPlayer: false, startingHealth: 20, recoil: 1, applyEffects: false, attackId: 41, impact: 0);

    [UnityTest]
    public IEnumerator ExperimentWithNoDamageStillAppliesKnowledgeBuff()
        => VerifyCollision(attackerIsPlayer: true, startingHealth: 20, recoil: 0, applyEffects: false, attackId: 41, impact: 0);

    private static IEnumerator VerifyCollision(bool attackerIsPlayer, int startingHealth, int recoil, bool applyEffects,
        int attackId = 7, int impact = 4)
    {
        var root = new GameObject("SimultaneousDamagePlaybackTest");
        var damageFrames = new Dictionary<string, List<int>>
        {
            ["Driver"] = new List<int>(),
            ["Target"] = new List<int>(),
        };
        var effectFrames = new List<(int frame, string effect)>();
        int knowledgeAnimationFrame = -1;
        void RecordPlayback(string message, string stack, LogType type)
        {
            foreach (var card in damageFrames)
            {
                if (message.StartsWith($"[MultiplayerCardAnimator] Effect text spawned: card={card.Key}, text=HP,", StringComparison.Ordinal))
                    card.Value.Add(Time.frameCount);
            }

            if (message.StartsWith("[BLEED] [CARHIT_BLEED]", StringComparison.Ordinal))
                effectFrames.Add((Time.frameCount, "Bleed"));
            if (message.StartsWith("[STAR][HIT] [CARHIT_RECOIL_KO]", StringComparison.Ordinal))
                effectFrames.Add((Time.frameCount, "Knockout"));
            if (message.StartsWith("[MultiplayerCardAnimator] PlayEffectAnimation start: card=Driver, text=KNO,", StringComparison.Ordinal))
                knowledgeAnimationFrame = Time.frameCount;
        }

        Application.logMessageReceived += RecordPlayback;
        try
        {
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            if (Camera.main == null)
            {
                var camera = Child(root.transform, "MainCamera");
                camera.tag = "MainCamera";
                camera.AddComponent<Camera>();
            }
            if (UnityEngine.Object.FindAnyObjectByType<AudioListener>() == null)
                root.AddComponent<AudioListener>();

            var attacker = AddCard(root.transform, "Driver", Vector3.down * 300, startingHealth);
            var target = AddCard(root.transform, "Target", Vector3.up * 300, startingHealth);
            Vector3 attackerStart = attacker.transform.position;
            Vector3 targetStart = target.transform.position;
            var attack = root.AddComponent(RuntimeType("Attack"));
            var animations = (MonoBehaviour)root.AddComponent(RuntimeType("AttackAnimations"));
            var move = root.AddComponent(RuntimeType("MoveImage"));
            var enlarge = root.AddComponent(RuntimeType("EnlargeImage"));
            var dualImage = root.AddComponent(RuntimeType("DualImageAnimation"));
            SetField(move, "canvas", canvas);
            SetField(enlarge, "canvas", canvas);
            SetField(dualImage, "canvas", canvas);
            SetField(animations, "moveImageAnimation", move);
            SetField(animations, "enlargeImageAnimation", enlarge);
            SetField(animations, "dualImageAnimation", dualImage);
            SetField(attack, "attackAnimations", animations);

            var animator = root.AddComponent(RuntimeType("MultiplayerCardAnimator"));
            SetField(animator, "effectAnimationPrefab", Child(root.transform, "FloatingHp"));
            var attackerBar = AddHealthBar(root.transform, attacker);
            var targetBar = AddHealthBar(root.transform, target);
            object context = Activator.CreateInstance(RuntimeType("BattleTimelinePlaybackContext"));
            SetField(context, "PlayerCard", attackerIsPlayer ? attacker : target);
            SetField(context, "EnemyCard", attackerIsPlayer ? target : attacker);
            SetField(context, "PlayerCardId", attackerIsPlayer ? "Driver" : "Target");
            SetField(context, "EnemyCardId", attackerIsPlayer ? "Target" : "Driver");
            SetField(context, "PlayerLifeBar", attackerIsPlayer ? attackerBar : targetBar);
            SetField(context, "EnemyLifeBar", attackerIsPlayer ? targetBar : attackerBar);
            SetField(context, "AttackComponent", attack);
            SetField(context, "CardAnimator", animator);
            SetField(context, "DialogDelaySeconds", 0f);
            SetField(context, "FinalDelaySeconds", 0f);

            Type stepType = RuntimeType("BattleStep");
            Type eventType = RuntimeType("BattleStepType");
            var steps = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(stepType));
            void AddStep(string type, string actor, string receiver, params (string field, object value)[] data)
            {
                object step = Activator.CreateInstance(stepType);
                SetField(step, "Type", Enum.Parse(eventType, type));
                SetField(step, "ActorCardId", actor);
                SetField(step, "TargetCardId", receiver);
                foreach (var (field, value) in data)
                    SetField(step, field, value);
                steps.Add(step);
            }

            if (applyEffects)
            {
                AddStep("Attack", "Driver", "Target", ("AttackId", 7),
                    ("EffectsApplied", Effects(1)), ("AttackerEffectsApplied", Effects(27)));
            }
            else
            {
                AddStep("Attack", "Driver", "Target", ("AttackId", attackId));
            }
            if (impact > 0)
                AddStep("Damage", "Driver", "Target", ("Amount", impact), ("Source", "attack"));
            if (attackId == 41)
                AddStep("StatChange", "Driver", "Driver", ("StatName", "KNO"), ("Amount", 2), ("Source", "attack"));
            if (applyEffects)
            {
                AddStep("EffectApplied", "Driver", "Target", ("AttackId", 7), ("EffectType", 1), ("Duration", 2));
                AddStep("EffectApplied", "Driver", "Driver", ("AttackId", 7), ("EffectType", 27), ("Duration", 2));
            }
            if (recoil > 0)
                AddStep("SelfDamage", "Driver", "Driver", ("Amount", recoil), ("Source", "attack"));
            if (startingHealth <= impact)
                AddStep("Death", "Target", "Target");
            if (startingHealth <= recoil)
                AddStep("Death", "Driver", "Driver");

            var play = (IEnumerator)RuntimeType("BattleTimelinePlayback").GetMethod("Play")
                .Invoke(null, new object[] { context, steps });
            bool finished = false;
            IEnumerator PlayRound()
            {
                yield return play;
                finished = true;
            }
            animations.StartCoroutine(PlayRound());

            int attackerShakeFrame = -1;
            int targetShakeFrame = -1;
            float deadline = Time.realtimeSinceStartup + 8f;
            while (!finished && Time.realtimeSinceStartup < deadline)
            {
                if (attackerShakeFrame == -1 && attacker.transform.position != attackerStart)
                    attackerShakeFrame = Time.frameCount;
                if (targetShakeFrame == -1 && target.transform.position != targetStart)
                    targetShakeFrame = Time.frameCount;
                yield return null;
            }

            Assert.That(finished, Is.True, "The battle playback should finish.");
            Assert.That(targetShakeFrame >= 0, Is.EqualTo(impact > 0));
            Assert.That(attackerShakeFrame >= 0, Is.EqualTo(recoil > 0));
            Assert.That(damageFrames["Target"], Has.Count.EqualTo(impact));
            Assert.That(damageFrames["Driver"], Has.Count.EqualTo(recoil));
            if (recoil > 0 && impact > 0)
            {
                Assert.That(attackerShakeFrame, Is.EqualTo(targetShakeFrame), "The two shakes should start together.");
                Assert.That(damageFrames["Driver"][0], Is.EqualTo(damageFrames["Target"][0]),
                    "The first floating HP from each card should launch together.");
            }

            AssertHealth(attacker, attackerBar, Mathf.Max(0, startingHealth - recoil));
            AssertHealth(target, targetBar, Mathf.Max(0, startingHealth - impact));
            if (attackId == 41)
            {
                Assert.That(attacker.GetType().GetProperty("knowledge").GetValue(attacker), Is.EqualTo(7));
                Assert.That(knowledgeAnimationFrame, Is.GreaterThanOrEqualTo(0));
                Assert.That(damageFrames["Target"], Is.All.LessThan(knowledgeAnimationFrame));
                Assert.That(damageFrames["Driver"], Is.All.LessThan(knowledgeAnimationFrame));
            }
            if (applyEffects)
            {
                Assert.That(effectFrames.ConvertAll(entry => entry.effect), Is.EqualTo(new[] { "Bleed", "Knockout" }));
                Assert.That(effectFrames[0].frame, Is.GreaterThan(damageFrames["Target"][impact - 1]));
                Assert.That(effectFrames[1].frame, Is.GreaterThan(effectFrames[0].frame));
                Assert.That(target.transform.Find("Effects").GetChild(0).name, Does.StartWith("BleedIcon_"));
                Assert.That(attacker.transform.Find("Effects").GetChild(0).name, Does.StartWith("KnockoutIcon_"));
            }
            Assert.That(target.transform.Find("Effects").childCount, Is.EqualTo(applyEffects ? 1 : 0));
            Assert.That(attacker.transform.Find("Effects").childCount, Is.EqualTo(applyEffects ? 1 : 0));
        }
        finally
        {
            Application.logMessageReceived -= RecordPlayback;
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static List<Dictionary<string, object>> Effects(int effectType)
        => new List<Dictionary<string, object>> { new Dictionary<string, object> { ["type"] = effectType } };

    private static Component AddCard(Transform parent, string name, Vector3 position, int health)
    {
        GameObject child = Child(parent, name);
        child.transform.position = position;
        var card = (Behaviour)child.AddComponent(RuntimeType("Kard"));
        card.enabled = false;
        SetField(card, "cardId", name);
        SetField(card, "cardName", name);
        SetField(card, "effectIconContainer", Child(child.transform, "Effects").transform);
        card.GetType().GetProperty("health").SetValue(card, health);
        card.GetType().GetProperty("knowledge").SetValue(card, 5);
        card.GetType().GetProperty("maxHealth").SetValue(card, 20);
        return card;
    }

    private static Component AddHealthBar(Transform parent, Component card)
    {
        Component bar = Child(parent, card.name + "HP").AddComponent(RuntimeType("HealthBar"));
        Type imageType = Type.GetType("UnityEngine.UI.Image, UnityEngine.UI", true);
        SetField(bar, "health", Child(bar.transform, "Fill").AddComponent(imageType));
        bar.GetType().GetMethod("SetBar").Invoke(bar, new object[] { card });
        return bar;
    }

    private static void AssertHealth(Component card, Component bar, int expected)
    {
        Assert.That(card.GetType().GetProperty("health").GetValue(card), Is.EqualTo(expected));
        Assert.That(bar.GetType().GetField("hp").GetValue(bar), Is.EqualTo(expected));
    }

    private static GameObject Child(Transform parent, string name)
    {
        var child = new GameObject(name, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        return child;
    }

    private static Type RuntimeType(string name) => Type.GetType($"{name}, Assembly-CSharp", true);

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name).SetValue(target, value);
}
