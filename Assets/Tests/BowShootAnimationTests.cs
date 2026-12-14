using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class BowShootAnimationTests
{
    private GameObject root;
    private Canvas canvas;
    private MonoBehaviour animations;
    private Transform attacker;
    private Transform defender;
    private UnityEngine.Random.State randomState;

    [SetUp]
    public void SetUp()
    {
        randomState = UnityEngine.Random.state;
        UnityEngine.Random.InitState(36);
        root = new GameObject("BowShootAnimationTest");
        canvas = CreateChild("Canvas").gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        attacker = CreateChild("Attacker");
        defender = CreateChild("Defender");
        if (Camera.main == null)
        {
            GameObject camera = CreateChild("MainCamera").gameObject;
            camera.tag = "MainCamera";
            camera.AddComponent<Camera>();
        }

        Type bowType = Type.GetType("BowShootAnimation, Assembly-CSharp", true);
        Type animationType = Type.GetType("AttackAnimations, Assembly-CSharp", true);
        Component bow = root.AddComponent(bowType);
        bowType.GetField("canvas").SetValue(bow, canvas);
        animations = (MonoBehaviour)root.AddComponent(animationType);
        animationType.GetField("bowShootAnimation").SetValue(animations, bow);
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(root);
        UnityEngine.Random.state = randomState;
    }

    [UnityTest]
    public IEnumerator GuerillaKeepsTheTreeUprightWhenKnivesFlyDown()
        => VerifyShot("PlayGuerillaAnimation", Vector3.down, aimSource: false, aimProjectile: true, projectileCount: 3);

    [UnityTest]
    public IEnumerator GuerillaKeepsTheTreeUprightWhenKnivesFlyUp()
        => VerifyShot("PlayGuerillaAnimation", Vector3.up, aimSource: false, aimProjectile: true, projectileCount: 3);

    [UnityTest]
    public IEnumerator RecurveBowAimsBothTheBowAndArrow()
        => VerifyShot("PlayRecurveBowAnimation", Vector3.down, aimSource: true, aimProjectile: true, projectileCount: 1, hit: true);

    [UnityTest]
    public IEnumerator TeslaCoilMovesItsProjectilesWithoutRotatingEitherImage()
        => VerifyShot("PlayTeslaCoilAnimation", Vector3.down, aimSource: false, aimProjectile: false, projectileCount: 10);

    private IEnumerator VerifyShot(string method, Vector3 travelDirection, bool aimSource, bool aimProjectile,
        int projectileCount, bool? hit = null)
    {
        attacker.position = -travelDirection * 300f;
        defender.position = travelDirection * 300f;
        object[] args = hit.HasValue
            ? new object[] { attacker, defender, hit.Value }
            : new object[] { attacker, defender };
        var playback = (IEnumerator)animations.GetType().GetMethod(method).Invoke(animations, args);

        var launched = new HashSet<int>();
        var moved = new HashSet<int>();
        bool sawSource = false;
        float deadline = Time.realtimeSinceStartup + 5f;
        animations.StartCoroutine(playback);
        do
        {
            Transform source = canvas.transform.Find("BowImage");
            if (source != null)
            {
                sawSource = true;
                AssertDirection(aimSource ? travelDirection : Vector3.up, source.up, "Source image");
            }

            foreach (Transform child in canvas.transform)
            {
                if (child.name != "ArrowImage") continue;

                int id = child.GetInstanceID();
                launched.Add(id);
                Vector3 displacement = child.position - attacker.position;
                if (displacement.sqrMagnitude < 0.01f) continue;

                moved.Add(id);
                Assert.Greater(Vector3.Dot(travelDirection, displacement.normalized), 0.9f,
                    "Projectile should move toward the defender.");
                AssertDirection(aimProjectile ? displacement.normalized : Vector3.up, child.up, "Projectile image");
            }

            yield return null;
        }
        while ((!sawSource || canvas.transform.childCount > 0) && Time.realtimeSinceStartup < deadline);

        Assert.IsTrue(sawSource, "Expected the source image to appear.");
        Assert.AreEqual(projectileCount, launched.Count, "Each projectile should launch once.");
        Assert.IsTrue(launched.SetEquals(moved), "Every launched projectile should travel.");
        Assert.AreEqual(0, canvas.transform.childCount, "Animation images should be removed after playback.");
    }

    private Transform CreateChild(string name)
    {
        Transform child = new GameObject(name).transform;
        child.SetParent(root.transform, false);
        return child;
    }

    private static void AssertDirection(Vector3 expected, Vector3 actual, string image)
    {
        Assert.Less(Vector3.Angle(expected, actual), 1f, $"{image} faces the wrong direction.");
    }
}
