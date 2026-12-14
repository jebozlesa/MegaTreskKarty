using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class BloodthirstAnimationTests
{
    [UnityTest]
    public IEnumerator BloodDropStaysUprightWhenTravelingTowardEitherSide()
    {
        var root = new GameObject("BloodthirstAnimationTest");
        try
        {
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            Transform source = CreateChild(root.transform, "Source");
            Transform target = CreateChild(root.transform, "Target");
            if (Camera.main == null)
            {
                Transform camera = CreateChild(root.transform, "MainCamera");
                camera.tag = "MainCamera";
                camera.gameObject.AddComponent<Camera>();
            }

            Type moveImageType = Type.GetType("MoveImage, Assembly-CSharp", true);
            Component moveImage = root.AddComponent(moveImageType);
            moveImageType.GetField("canvas").SetValue(moveImage, canvas);
            Type animationsType = Type.GetType("AttackAnimations, Assembly-CSharp", true);
            var animations = (MonoBehaviour)root.AddComponent(animationsType);
            animationsType.GetField("moveImageAnimation").SetValue(animations, moveImage);

            yield return VerifyFlight(animations, source, target, Vector3.up);
            yield return VerifyFlight(animations, source, target, Vector3.down);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static IEnumerator VerifyFlight(MonoBehaviour animations, Transform source, Transform target, Vector3 direction)
    {
        source.position = -direction * 300f;
        target.position = direction * 300f;
        var playback = (IEnumerator)animations.GetType().GetMethod("PlayBloodSuckingAnimation")
            .Invoke(animations, new object[] { source, target });
        animations.StartCoroutine(playback);

        Transform drop = animations.transform.Find("MoveImageSprite");
        Assert.That(drop, Is.Not.Null);
        bool movedTowardTarget = false;
        float deadline = Time.realtimeSinceStartup + 5f;
        while (drop != null && Time.realtimeSinceStartup < deadline)
        {
            Assert.That(Vector3.Angle(drop.up, Vector3.up), Is.LessThan(1f), "The drop should stay upright.");
            movedTowardTarget |= Vector3.Dot(drop.position - source.position, direction) > 1f;
            yield return null;
        }

        Assert.That(movedTowardTarget, Is.True, "The drop should move toward the target.");
        Assert.That(drop == null, Is.True, "The drop should be removed after the animation.");
    }

    private static Transform CreateChild(Transform parent, string name)
    {
        Transform child = new GameObject(name).transform;
        child.SetParent(parent, false);
        return child;
    }
}
