using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class SafeAreaLayout : MonoBehaviour
{
    [SerializeField] private RectTransform fittedContent;

    private RectTransform layoutRoot;

    private void OnEnable()
    {
        layoutRoot = (RectTransform)transform;
        UpdateLayout();
    }

    private void LateUpdate() => UpdateLayout();

    private void UpdateLayout() => Apply(Screen.safeArea, new Vector2Int(Screen.width, Screen.height));

    // The parent covers the viewport. The optional fixed-size child keeps its authored proportions.
    internal void Apply(Rect safeArea, Vector2Int viewport)
    {
        if (viewport.x <= 0 || viewport.y <= 0 || safeArea.width <= 0 || safeArea.height <= 0)
        {
            return;
        }

        layoutRoot ??= (RectTransform)transform;
        Vector2 min = new Vector2(Mathf.Clamp01(safeArea.xMin / viewport.x), Mathf.Clamp01(safeArea.yMin / viewport.y));
        Vector2 max = new Vector2(Mathf.Clamp01(safeArea.xMax / viewport.x), Mathf.Clamp01(safeArea.yMax / viewport.y));
        if (max.x <= min.x || max.y <= min.y)
        {
            return;
        }

        if (layoutRoot.anchorMin != min) layoutRoot.anchorMin = min;
        if (layoutRoot.anchorMax != max) layoutRoot.anchorMax = max;

        if (fittedContent == null) return;
        Vector2 size = fittedContent.rect.size;
        Vector2 available = layoutRoot.rect.size;
        if (size.x <= 0 || size.y <= 0 || available.x <= 0 || available.y <= 0) return;

        float scale = Mathf.Min(available.x / size.x, available.y / size.y);
        Vector3 uniformScale = Vector3.one * scale;
        if (fittedContent.localScale != uniformScale) fittedContent.localScale = uniformScale;
    }
}
