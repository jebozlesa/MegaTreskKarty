using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

public class SafeAreaLayoutTests
{
    private GameObject canvasObject;
    private RectTransform root;
    private RectTransform content;
    private Component layout;

    [SetUp]
    public void SetUp()
    {
        canvasObject = new GameObject("Viewport", typeof(RectTransform));
        canvasObject.SetActive(false);
        ((RectTransform)canvasObject.transform).sizeDelta = new Vector2(1080, 2400);
        root = CreateRect("Safe Area", canvasObject.transform);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.sizeDelta = Vector2.zero;

        content = CreateRect("Authored UI", root);
        content.sizeDelta = new Vector2(1920, 2400 / 0.5625f);
        Type type = Type.GetType("SafeAreaLayout, Assembly-CSharp", true);
        layout = root.gameObject.AddComponent(type);
        type.GetField("fittedContent", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(layout, content);
    }

    [TearDown]
    public void TearDown() => UnityEngine.Object.DestroyImmediate(canvasObject);

    [Test]
    public void FitsOriginalCoordinatesWithinTheInsetAndRecalculatesAfterResize()
    {
        Apply(new Rect(18, 28, 684, 1514), new Vector2Int(720, 1600));
        Assert.That(root.anchorMin.x, Is.EqualTo(18f / 720).Within(0.0001f));
        Assert.That(root.anchorMin.y, Is.EqualTo(28f / 1600).Within(0.0001f));
        Assert.That(root.anchorMax.x, Is.EqualTo(702f / 720).Within(0.0001f));
        Assert.That(root.anchorMax.y, Is.EqualTo(1542f / 1600).Within(0.0001f));
        AssertFits(0.5322656f);

        ((RectTransform)canvasObject.transform).sizeDelta = new Vector2(1080, 1920);
        Apply(new Rect(0, 0, 1080, 1920), new Vector2Int(1080, 1920));
        Assert.AreEqual(Vector2.zero, root.anchorMin);
        Assert.AreEqual(Vector2.one, root.anchorMax);
        AssertFits(0.45f);
    }

    [Test]
    public void InvalidViewportDoesNotCollapseTheLastValidSafeArea()
    {
        Apply(new Rect(0, 120, 1080, 2160), new Vector2Int(1080, 2400));
        Vector2 previousMin = root.anchorMin;
        Vector2 previousMax = root.anchorMax;
        Vector3 previousScale = content.localScale;
        Apply(Rect.zero, Vector2Int.zero);
        Assert.AreEqual(previousMin, root.anchorMin);
        Assert.AreEqual(previousMax, root.anchorMax);
        Assert.AreEqual(previousScale, content.localScale);
    }

    [Test]
    public void BattleCardFollowsThePointerInsideTheScaledBattleArea()
    {
        content.localScale = Vector3.one * 0.6f;
        var card = CreateRect("Card", content);
        var drag = Type.GetType("CardDragPosition, Assembly-CSharp", true)
            .GetMethod("Move", BindingFlags.NonPublic | BindingFlags.Static);
        var delta = new Vector2(90, -35);
        var pointer = new PointerEventData(null) { position = new Vector2(410, 620), delta = delta };
        Vector3 originalPosition = card.position;
        drag.Invoke(null, new object[] { card, pointer });
        Vector3 movement = card.position - originalPosition;
        Assert.That(movement.x, Is.EqualTo(delta.x).Within(0.0001f));
        Assert.That(movement.y, Is.EqualTo(delta.y).Within(0.0001f));
    }

    private void AssertFits(float scale)
    {
        Assert.That(content.localScale.x, Is.EqualTo(scale).Within(0.0001f));
        Assert.AreEqual(content.localScale.x, content.localScale.y);
        Vector2 scaledSize = content.rect.size * content.localScale.x;
        Assert.LessOrEqual(scaledSize.x, root.rect.width + 0.01f);
        Assert.LessOrEqual(scaledSize.y, root.rect.height + 0.01f);
    }

    private void Apply(Rect safeArea, Vector2Int viewport) => layout.GetType()
        .GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Instance)
        .Invoke(layout, new object[] { safeArea, viewport });

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        return rect;
    }
}
