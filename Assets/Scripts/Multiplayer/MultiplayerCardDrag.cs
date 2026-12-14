using UnityEngine;
using UnityEngine.EventSystems;

public class MultiplayerCardDrag : MonoBehaviour, IDragHandler, IBeginDragHandler, IEndDragHandler
{
    private RectTransform rectTransform;
    private CanvasGroup canvasGroup;
    private Vector3 originalPosition;
    private Vector3 originalLocalPosition;
    private int? dragPointerId;
    private FightSystemMultiplayer fightSystem;
    private Kard kard;
    public MultiplayerBoardManager multiplayerBoardManager;

    public void Initialize(FightSystemMultiplayer fightSystem)
    {
        this.fightSystem = fightSystem;
        rectTransform = GetComponent<RectTransform>();
        canvasGroup = GetComponent<CanvasGroup>();
        kard = GetComponent<Kard>();

        if (kard == null)
        {
            Debug.LogError("[MultiplayerCardDrag] Kard component not found on card prefab.");
        }
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (dragPointerId.HasValue || !CanDrag())
        {
            return;
        }

        dragPointerId = eventData.pointerId;
        originalPosition = rectTransform.position;
        originalLocalPosition = rectTransform.localPosition;

        if (canvasGroup != null)
        {
            canvasGroup.blocksRaycasts = false;
        }
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (dragPointerId != eventData.pointerId || !CanDrag())
        {
            return;
        }

        CardDragPosition.Move(rectTransform, eventData);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (dragPointerId != eventData.pointerId)
        {
            return;
        }

        ClearDrag();

        if (!CanDrag())
        {
            ResetToOriginalPosition();
            return;
        }

        if (!IsOverBattleArea())
        {
            ResetToOriginalPosition();
            return;
        }

        if (fightSystem != null && kard != null)
        {
            fightSystem.OnCardDropped(kard, this);
        }
        else
        {
            Debug.LogError("[MultiplayerCardDrag] Missing fight system or card reference when ending drag.");
            ResetToOriginalPosition();
        }
    }

    public void ResetToOriginalPosition()
    {
        rectTransform.position = originalPosition;
        rectTransform.localPosition = originalLocalPosition;
    }

    public Vector3 GetOriginalLocalPosition()
    {
        return originalLocalPosition;
    }

    private void OnDisable()
    {
        if (!dragPointerId.HasValue)
        {
            return;
        }

        ClearDrag();
        ResetToOriginalPosition();
    }

    private void ClearDrag()
    {
        dragPointerId = null;
        if (canvasGroup != null)
        {
            canvasGroup.blocksRaycasts = true;
        }
    }

    private bool CanDrag()
    {
        if (fightSystem == null || kard == null)
        {
            return false;
        }

        return fightSystem.CanInteractWithBattle
            && (fightSystem.state == FightStateMultiplayer.PLAYERDEATH || fightSystem.state == FightStateMultiplayer.START) && kard.isDragable;
    }

    private bool IsOverBattleArea()
    {
        if (kard == null || kard.battleArea == null)
        {
            return false;
        }

        Collider2D cardCollider = GetComponent<Collider2D>();
        Collider2D battleAreaCollider = kard.battleArea.GetComponent<Collider2D>();

        if (cardCollider == null || battleAreaCollider == null)
        {
            Debug.LogWarning("[MultiplayerCardDrag] Missing collider references for drag detection.");
            return false;
        }

        return cardCollider.bounds.Intersects(battleAreaCollider.bounds);
    }

    public void OnCardDropped(Kard card, MultiplayerCardDrag dragHandler)
    {
        if (fightSystem == null || !fightSystem.CanInteractWithBattle) return;
        if (card == null)
        {
            Debug.LogWarning("[FightSystemMultiplayer] OnCardDropped called with null card");
            dragHandler?.ResetToOriginalPosition();
            return;
        }

        if (multiplayerBoardManager != null && multiplayerBoardManager.IsProcessingSelection)
        {
            Debug.LogWarning("[FightSystemMultiplayer] Already submitting a card selection");
            dragHandler?.ResetToOriginalPosition();
            return;
        }

        if (multiplayerBoardManager != null)
        {
            _ = multiplayerBoardManager.HandleCardSelectedAsync(card, dragHandler);
        }
        else
        {
            Debug.LogError("[FightSystemMultiplayer] MultiplayerBoardManager missing when card dropped.");
            dragHandler?.ResetToOriginalPosition();
        }
    }
}
