using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

public class BattleCardDragTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [TestCase("MultiplayerCardDrag", "FightSystemMultiplayer")]
    [TestCase("RoyalRumbleCardDrag", "RoyalRumbleShellController")]
    [TestCase("RoyalRumbleCardDrag", "RoyalRumbleBattleCoordinator")]
    [TestCase("CampaignOnlineCardDrag", "CampaignOnlineShellController")]
    public void RejectedDragsLeaveTheHandIntactAndStartedDragsCanReturn(string dragName, string ownerName)
    {
        var root = new GameObject("Battle card drag fixture", typeof(RectTransform));
        try
        {
            var controllerObject = new GameObject("Battle controller");
            controllerObject.SetActive(false);
            controllerObject.transform.SetParent(root.transform, false);
            Type ownerType = Runtime(ownerName);
            var owner = controllerObject.AddComponent(ownerType);
            Type cardType = Runtime("Kard");
            Type dragType = Runtime(dragName);
            FieldInfo status = ownerType.GetField("state");
            FieldInfo sessionField = ownerType.GetField("currentSession", PrivateInstance);
            object session = null;
            if (ownerName == "FightSystemMultiplayer")
            {
                var service = root.AddComponent(Runtime("MultiplayerService"));
                service.GetType().GetField("localPrepared", PrivateInstance).SetValue(service, true);
                service.GetType().GetField("serverStarted", PrivateInstance).SetValue(service, true);
                ownerType.GetField("multiplayerService").SetValue(owner, service);
            }
            else
            {
                session = Activator.CreateInstance(sessionField.FieldType);
                sessionField.SetValue(owner, session);
            }
            void SetFighterSelection(bool allowed)
            {
                if (session == null)
                    status.SetValue(owner, Enum.Parse(status.FieldType, allowed ? "START" : "TURN"));
                else
                    session.GetType().GetField("status").SetValue(session, allowed ? "awaiting_replacement" : "awaiting_attack");
            }

            var hand = new GameObject("Hand", typeof(RectTransform)).transform;
            hand.SetParent(root.transform, false);
            hand.localPosition = new Vector3(80f, -250f, 0f);
            hand.localScale = Vector3.one * 0.6f;
            var cards = new RectTransform[5];
            var slots = new Vector3[cards.Length];
            var handlers = new Component[cards.Length];
            SetFighterSelection(false);
            var pointer = new PointerEventData(null)
            {
                pointerId = 1, position = new Vector2(510, 1000), delta = new Vector2(20, 240),
            };
            for (int i = 0; i < cards.Length; i++)
            {
                var cardObject = new GameObject($"Card {i}", typeof(RectTransform), typeof(CanvasGroup));
                cards[i] = (RectTransform)cardObject.transform;
                cards[i].SetParent(hand, false);
                slots[i] = new Vector3(-180 + i * 90, 35, 0);
                cards[i].localPosition = slots[i];
                var card = cardObject.AddComponent(cardType);
                cardType.GetField("isDragable").SetValue(card, true);
                handlers[i] = cardObject.AddComponent(dragType);
                if (dragName == "CampaignOnlineCardDrag")
                    dragType.GetMethod("Initialize").Invoke(handlers[i], new object[] { owner, card });
                else
                    dragType.GetMethod("Initialize", new[] { ownerType }).Invoke(handlers[i], new object[] { owner });

                if (session != null)
                    ((IList)ownerType.GetField("renderedPlayerHandCards", PrivateInstance).GetValue(owner)).Add(card);

                ((IBeginDragHandler)handlers[i]).OnBeginDrag(pointer);
                ((IDragHandler)handlers[i]).OnDrag(pointer);
                ((IEndDragHandler)handlers[i]).OnEndDrag(pointer);
            }
            for (int i = 0; i < cards.Length; i++)
                Assert.AreEqual(slots[i], cards[i].localPosition, $"Locked card {i} must stay in its slot.");

            var selected = handlers[0];
            var hitbox = cards[0].GetComponent<CanvasGroup>();
            SetFighterSelection(true);
            ((IBeginDragHandler)selected).OnBeginDrag(pointer);
            Assert.IsFalse(hitbox.blocksRaycasts);
            ((IDragHandler)selected).OnDrag(pointer);
            Assert.AreNotEqual(slots[0], cards[0].localPosition);

            ((IEndDragHandler)selected).OnEndDrag(new PointerEventData(null) { pointerId = 2 });
            Assert.IsFalse(hitbox.blocksRaycasts);
            Assert.AreNotEqual(slots[0], cards[0].localPosition);

            SetFighterSelection(false);
            ((IEndDragHandler)selected).OnEndDrag(pointer);
            AssertSlotRestored();

            SetFighterSelection(true);
            ((IBeginDragHandler)selected).OnBeginDrag(pointer);
            ((IDragHandler)selected).OnDrag(pointer);
            ((IEndDragHandler)selected).OnEndDrag(pointer);
            AssertSlotRestored();

            ((IBeginDragHandler)selected).OnBeginDrag(pointer);
            ((IDragHandler)selected).OnDrag(pointer);
            ((Behaviour)selected).enabled = false;
            AssertSlotRestored();
            ((Behaviour)selected).enabled = true;
            ((IBeginDragHandler)selected).OnBeginDrag(pointer);
            Assert.IsFalse(hitbox.blocksRaycasts, "The next permitted drag must still start.");
            ((IEndDragHandler)selected).OnEndDrag(pointer);
            AssertSlotRestored();

            void AssertSlotRestored()
            {
                Assert.AreEqual(slots[0], cards[0].localPosition);
                Assert.IsTrue(hitbox.blocksRaycasts);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static Type Runtime(string name) => Type.GetType($"{name}, Assembly-CSharp", true);
}
