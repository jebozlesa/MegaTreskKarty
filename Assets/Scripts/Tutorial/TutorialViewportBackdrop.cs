using UnityEngine;
using UnityEngine.UI;

// Keep the panel's authored controls inside the safe area while its dimmer covers the root canvas.
public sealed class TutorialViewportBackdrop : MonoBehaviour
{
    private RectTransform viewport;
    private RectTransform panel;
    private RectTransform backdrop;

    public static void Attach(GameObject hintPanel)
    {
        if (hintPanel == null || !hintPanel.TryGetComponent(out Image source) || !source.enabled)
        {
            return;
        }

        Canvas canvas = source.GetComponentInParent<Canvas>(true)?.rootCanvas;
        if (canvas == null) return;

        var overlay = new GameObject("Fullscreen Dimmer", typeof(RectTransform), typeof(Image));
        overlay.layer = hintPanel.layer;
        var rect = (RectTransform)overlay.transform;
        rect.SetParent(source.rectTransform, false);
        rect.SetAsFirstSibling();

        Image image = overlay.GetComponent<Image>();
        image.color = source.color;
        image.raycastTarget = source.raycastTarget;
        source.enabled = false;

        var fitter = overlay.AddComponent<TutorialViewportBackdrop>();
        fitter.viewport = (RectTransform)canvas.transform;
        fitter.panel = source.rectTransform;
        fitter.backdrop = rect;
        fitter.MatchViewport();
    }

    private void OnEnable() => Canvas.willRenderCanvases += MatchViewport;

    private void OnDisable() => Canvas.willRenderCanvases -= MatchViewport;

    private void MatchViewport()
    {
        if (viewport == null) return;

        Vector3 min = panel.InverseTransformPoint(viewport.TransformPoint(viewport.rect.min));
        Vector3 max = panel.InverseTransformPoint(viewport.TransformPoint(viewport.rect.max));
        Vector2 size = max - min;
        Vector3 center = (max + min) * 0.5f;
        if (backdrop.sizeDelta != size) backdrop.sizeDelta = size;
        if (backdrop.localPosition != center) backdrop.localPosition = center;
    }
}
