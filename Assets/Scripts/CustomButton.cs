using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.EventSystems;

[RequireComponent(typeof(Button))]
public class CustomButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    public enum SoundEffectType
    {
        ButtonClick,
        Purchase,
        None,
        // MoneyAdded,
        // CardAcquired,
        // ... pridajte ďalšie typy zvukových efektov
    }

    public SoundEffectType soundEffectType = SoundEffectType.ButtonClick;
    public Color pressedColor = Color.yellow;
    public Image innerImage;
    public float delay = 0f;
    public UnityEvent onDelayedClick = new UnityEvent();

    private Button button;
    private Color originalColor;
    private bool hasPressedColor;

    private void Awake()
    {
        button = GetComponent<Button>();
    }

    private void OnDisable()
    {
        RestoreOriginalColor();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || button == null || !button.IsActive() || !button.IsInteractable()) return;
        if (innerImage != null && !hasPressedColor)
        {
            originalColor = innerImage.color;
            innerImage.color = pressedColor;
            hasPressedColor = true;
        }
        PlaySoundEffect();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        if (button == null || !button.IsActive() || !button.IsInteractable())
        {
            RestoreOriginalColor();
            return;
        }
        StartCoroutine(ExecuteActionAfterDelay());
    }

    private IEnumerator ExecuteActionAfterDelay()
    {
        yield return new WaitForSeconds(delay);
        RestoreOriginalColor();
        if (button == null || !button.IsActive() || !button.IsInteractable()) yield break;
        onDelayedClick.Invoke();
    }

    private void RestoreOriginalColor()
    {
        if (hasPressedColor && innerImage != null)
        {
            innerImage.color = originalColor;
        }
        hasPressedColor = false;
    }

    private void PlaySoundEffect()
    {
        AudioManager audio = AudioManager.Instance;
        if (audio == null) return;

        switch (soundEffectType)
        {
            case SoundEffectType.ButtonClick:
                audio.PlayButtonClickSound();
                break;
            case SoundEffectType.Purchase:
                audio.PlayPurchaseSound();
                break;
                // ... pridajte ďalšie prípady
        }
    }
}
