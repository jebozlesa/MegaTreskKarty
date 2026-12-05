using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class OnlineActionGate : MonoBehaviour
{
    public const float ResponseWaitSeconds = 15f;
    private const string OfflineMessage = "YOU'RE OFFLINE. CONNECT TO THE INTERNET AND TRY AGAIN.";
    private const string UnavailableMessage = "CAN'T CONNECT RIGHT NOW. TRY AGAIN IN A MOMENT.";
    private const int NoticeSortingOffset = 200;

    [SerializeField] private ConfirmDialogController dialog;
    private static OnlineActionGate active;
    private Func<bool> isOffline = () => Application.internetReachability == NetworkReachability.NotReachable;

    private void OnEnable() => active = this;

    private void OnDisable()
    {
        if (active == this) active = null;
    }

    public static bool TryProceed(Component owner, Action acknowledge = null)
    {
        OnlineActionGate gate = FindFor(owner);
        if (gate == null) return true;
        if (gate.dialog.gameObject.activeSelf) return false;
        if (!gate.isOffline()) return true;

        gate.Show(OfflineMessage, acknowledge);
        return false;
    }

    public static bool ShowUnavailable(Component owner, Action acknowledge = null, string message = null)
    {
        OnlineActionGate gate = FindFor(owner);
        if (gate == null) return false;
        gate.Show(message ?? (gate.isOffline() ? OfflineMessage : UnavailableMessage), acknowledge);
        return true;
    }

    public static async Task<T> AwaitResponseAsync<T>(Task<T> request) where T : class
    {
        if (!request.IsCompleted && await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(ResponseWaitSeconds))) != request)
            return null;
        return await request;
    }

    public static void ReturnToMain() => SceneManager.LoadScene("Main");

    private void Show(string message, Action acknowledge)
    {
        if (dialog.gameObject.activeSelf) return;
        dialog.Show(message, acknowledge ?? (() => { }));
        if (dialog.TryGetComponent(out Canvas noticeCanvas) && TryGetComponent(out Canvas sceneCanvas))
        {
            // The Main and Library tutorials use nested canvases to raise their highlighted buttons.
            noticeCanvas.overrideSorting = true;
            noticeCanvas.sortingLayerID = sceneCanvas.sortingLayerID;
            noticeCanvas.sortingOrder = sceneCanvas.sortingOrder + NoticeSortingOffset;
        }
    }

    private static OnlineActionGate FindFor(Component owner)
    {
        if (owner == null || active == null || active.dialog == null) return null;
        Scene scene = owner.gameObject.scene;
        return scene == active.gameObject.scene && scene == SceneManager.GetActiveScene() ? active : null;
    }
}
