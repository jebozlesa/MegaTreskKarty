using UnityEngine;
using UnityEngine.EventSystems;

internal static class CardDragPosition
{
    internal static void Move(RectTransform card, PointerEventData pointer)
    {
        if (card.parent is RectTransform dragPlane
            && RectTransformUtility.ScreenPointToWorldPointInRectangle(dragPlane, pointer.position, pointer.pressEventCamera, out Vector3 current)
            && RectTransformUtility.ScreenPointToWorldPointInRectangle(dragPlane, pointer.position - pointer.delta, pointer.pressEventCamera, out Vector3 previous))
        {
            card.position += current - previous;
        }
    }
}
