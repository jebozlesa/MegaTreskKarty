using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class LibraryAttackCatalogTests
{
    private const int ReservedSportSkillsId = 122;
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private const string UsesSeparator = "\n\nUses: ";

    [Test]
    public void BundledCatalogCoversPlayableAttacksWithUniqueCopyAndExistingIcons()
    {
        Type registry = RuntimeType("AttackRegistry");
        var definitions = (IDictionary)registry.GetField("Definitions", BindingFlags.NonPublic | BindingFlags.Static)
            .GetValue(null);
        Assert.IsTrue(definitions.Contains(ReservedSportSkillsId), "Update the catalog expectation when this ID is replaced.");

        Entry[] entries = LoadEntries();
        CollectionAssert.AreEquivalent(
            definitions.Keys.Cast<int>().Where(id => id != ReservedSportSkillsId),
            entries.Select(entry => entry.id));
        Assert.AreEqual(entries.Length, entries.Select(entry => entry.id).Distinct().Count());
        foreach (Entry entry in entries)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(entry.description), $"Attack {entry.id} has no description.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(entry.icon), $"Attack {entry.id} has no icon key.");
            Assert.IsNotNull(Resources.Load<Sprite>($"Game/Animations/{entry.icon}"), $"Attack {entry.id} has no sprite.");
        }
    }

    [Test]
    public void EveryAttackUsesWordedEffectsAndEndsWithOneUsesLine()
    {
        foreach (Entry entry in LoadEntries())
        {
            string[] parts = entry.description.Split(new[] { UsesSeparator }, StringSplitOptions.None);
            Assert.AreEqual(2, parts.Length, $"Attack {entry.id} needs one Uses line after its effect.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(parts[0]), $"Attack {entry.id} has no effect copy.");
            StringAssert.DoesNotMatch("[0-9%]", entry.description, $"Attack {entry.id} should use words.");
            StringAssert.IsMatch("^[A-Z][^\\r\\n]+[.]$", parts[1], $"Attack {entry.id} needs a complete Uses sentence.");
        }
    }

    [TestCase(16, "Few, rising slowly with Speed.")]
    [TestCase(34, "Many, rising quickly with Speed.")]
    [TestCase(56, "Once.")]
    [TestCase(61, "Few, rising slowly with Charisma.")]
    [TestCase(67, "Eleven (fixed).")]
    [TestCase(71, "One per point of Charisma, at least one.")]
    [TestCase(107, "Very few, rising steadily with Knowledge.")]
    public void UsesCopyDistinguishesFixedAndStatBasedSupplies(int id, string uses)
    {
        Entry entry = LoadEntries().Single(candidate => candidate.id == id);
        StringAssert.EndsWith(UsesSeparator + uses, entry.description);
    }

    [TestCase(50, "Naval Blockade")]
    [TestCase(102, "Lightning Offensive")]
    public void LibraryAndBattleControlsUseTheSameAttackName(int id, string name)
    {
        var root = new GameObject("Attack labels");
        root.SetActive(false);
        try
        {
            Type registry = RuntimeType("AttackRegistry");
            Type descriptions = RuntimeType("AttackDescriptions");
            var labels = root.AddComponent(descriptions);
            Assert.AreEqual(name, registry.GetMethod("GetAttackName").Invoke(null, new object[] { id }));
            Assert.AreEqual(name, descriptions.GetMethod("GetAttackName").Invoke(labels, new object[] { id }));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void AuthoredAttackFaceFitsEveryDescriptionAtItsExistingFontSize()
    {
        Component text = GetDescription(LoadCardPrefab().GetComponent(RuntimeType("Card")));
        var bounds = ((RectTransform)text.transform).rect;
        MethodInfo measure = text.GetType().GetMethod("GetPreferredValues", new[] { typeof(string), typeof(float), typeof(float) });
        foreach (Entry entry in LoadEntries())
        {
            var size = (Vector2)measure.Invoke(text, new object[] { entry.description, bounds.width, 0f });
            Assert.LessOrEqual(size.x, bounds.width + 0.1f, $"Attack {entry.id} exceeds the description width.");
            Assert.LessOrEqual(size.y, bounds.height, $"Attack {entry.id} exceeds the description height.");
        }
    }

    [Test]
    public void AttackFaceReturnsToFirstSlotWrapsAndUsesSameViewForTutorial()
    {
        var root = new GameObject("LibraryAttackDetailsTest");
        root.SetActive(false);
        Type audioType = RuntimeType("AudioManager");
        FieldInfo audioInstance = audioType.GetField("Instance");
        object originalAudio = audioInstance.GetValue(null);
        try
        {
            audioInstance.SetValue(null, root.AddComponent(audioType));
            Type cardType = RuntimeType("Card");
            Component card = Object.Instantiate(LoadCardPrefab(), root.transform).GetComponent(cardType);
            cardType.GetField("isZoomed", PrivateInstance).SetValue(card, true);
            cardType.GetField("attack1").SetValue(card, 10);
            cardType.GetField("attack2").SetValue(card, 34);
            cardType.GetField("attack3").SetValue(card, 37);
            cardType.GetField("attack4").SetValue(card, 96);
            cardType.GetField("currentAttackIndex").SetValue(card, 3);

            void Gesture(string method) => cardType.GetMethod(method).Invoke(card, null);
            Gesture("OnSwipeUp");
            AssertTitle(card, "Scratch");
            Gesture("OnSwipeLeft");
            AssertTitle(card, "Recurve Bow");
            Gesture("OnSwipeLeft");
            AssertTitle(card, "Famine");
            Gesture("OnSwipeDown");
            Gesture("OnSwipeUp");
            AssertTitle(card, "Scratch");
            Gesture("OnSwipeRight");
            AssertTitle(card, "Flintlock Pistol");
            cardType.GetMethod("RestoreTutorialView").Invoke(card, new object[] { "browse_card_attacks" });
            AssertTitle(card, "Scratch");
            Gesture("OnSwipeLeft");
            AssertTitle(card, "Recurve Bow");
        }
        finally
        {
            audioInstance.SetValue(null, originalAudio);
            Object.DestroyImmediate(root);
        }
    }

    [TestCase(ReservedSportSkillsId)]
    [TestCase(999)]
    public void MissingDetailClearsPreviousCopyAndSpriteAndTheNextAttackRestoresThem(int missingId)
    {
        var root = new GameObject("LibraryAttackDetailsTest");
        root.SetActive(false);
        try
        {
            Type cardType = RuntimeType("Card");
            Component card = Object.Instantiate(LoadCardPrefab(), root.transform).GetComponent(cardType);
            MethodInfo load = cardType.GetMethod("LoadAttackData");
            var icon = (Behaviour)cardType.GetField("attackIcon").GetValue(card);
            PropertyInfo sprite = icon.GetType().GetProperty("sprite");
            load.Invoke(card, new object[] { 10 });
            AssertTitle(card, "Scratch");
            StringAssert.Contains("May inflict a brief Bleed.", ReadText(GetDescription(card)));
            Assert.IsNotNull(sprite.GetValue(icon));

            load.Invoke(card, new object[] { missingId });
            AssertTitle(card, "Attack unavailable");
            Assert.AreEqual("No details for this attack.", ReadText(GetDescription(card)));
            Assert.IsNull(sprite.GetValue(icon));
            Assert.IsFalse(icon.enabled);

            load.Invoke(card, new object[] { 34 });
            AssertTitle(card, "Recurve Bow");
            StringAssert.Contains("moderate damage", ReadText(GetDescription(card)));
            StringAssert.EndsWith(UsesSeparator + "Many, rising quickly with Speed.", ReadText(GetDescription(card)));
            Assert.IsNotNull(sprite.GetValue(icon));
            Assert.IsTrue(icon.enabled);
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static Entry[] LoadEntries()
    {
        var asset = Resources.Load<TextAsset>("Library/AttackDetails");
        Assert.IsNotNull(asset);
        return JsonUtility.FromJson<CatalogData>(asset.text).entries;
    }

    private static GameObject LoadCardPrefab()
    {
        Type assetDatabase = Type.GetType("UnityEditor.AssetDatabase, UnityEditor.CoreModule", true);
        var load = assetDatabase.GetMethod("LoadAssetAtPath", new[] { typeof(string), typeof(Type) });
        var prefab = (GameObject)load.Invoke(null, new object[] { "Assets/Prefabs/AlbumKard.prefab", typeof(GameObject) });
        Assert.IsNotNull(prefab);
        return prefab;
    }

    private static Type RuntimeType(string name) => Type.GetType($"{name}, Assembly-CSharp", true);
    private static Component GetDescription(Component card) => (Component)card.GetType().GetField("attDescriptionText").GetValue(card);
    private static string ReadText(Component label) => (string)label.GetType().GetProperty("text").GetValue(label);

    private static void AssertTitle(Component card, string title)
    {
        var label = (Component)card.GetType().GetField("attNameText").GetValue(card);
        Assert.AreEqual(title, ReadText(label));
    }

    [Serializable]
    private sealed class CatalogData
    {
        public Entry[] entries;
    }

    [Serializable]
    private sealed class Entry
    {
        public int id;
        public string icon;
        public string description;
    }
}
