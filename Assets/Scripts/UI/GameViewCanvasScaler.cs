using UnityEngine;
using UnityEngine.UI;

[ExecuteAlways]
public sealed class GameViewCanvasScaler : CanvasScaler
{
    [SerializeField] private RectTransform previewContent;

    protected override void HandleScaleWithScreenSize()
    {
        if (!Application.IsPlaying(gameObject) && previewContent != null)
        {
            Vector2 viewport = GetComponent<Canvas>().renderingDisplaySize;
            Vector2 content = previewContent.rect.size;
            if (viewport.x > 0f && viewport.y > 0f && content.x > 0f && content.y > 0f)
            {
                SetScaleFactor(Mathf.Min(viewport.x / content.x, viewport.y / content.y));
                return;
            }
        }

        base.HandleScaleWithScreenSize();
    }
}
