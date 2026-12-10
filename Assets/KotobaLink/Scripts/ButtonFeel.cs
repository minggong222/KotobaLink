using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KotobaLink
{
    /// <summary>Grows a button slightly under the pointer and presses it in while held.</summary>
    public sealed class ButtonFeel : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler
    {
        private const float Hover = 1.04f;
        private const float Pressed = .95f;
        private Selectable selectable;
        private bool over;
        private bool down;

        private void Awake() => selectable = GetComponent<Selectable>();

        private void OnDisable()
        {
            over = down = false;
            transform.localScale = Vector3.one;
        }

        private void Update()
        {
            var active = !selectable || selectable.interactable;
            var goal = !active ? 1 : down ? Pressed : over ? Hover : 1;
            var scale = Mathf.Lerp(transform.localScale.x, goal, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 18));
            transform.localScale = new Vector3(scale, scale, 1);
        }

        // Keep the plaque frame the same proportion at every button height, like the menu buttons scaled down.
        private void OnRectTransformDimensionsChange()
        {
            var height = ((RectTransform)transform).rect.height;
            if (height > 1 && GetComponent<Image>() is Image image && image.type == Image.Type.Sliced)
                image.pixelsPerUnitMultiplier = 256f / height;
        }

        private void Start() => OnRectTransformDimensionsChange();

        public void OnPointerEnter(PointerEventData eventData) => over = true;
        public void OnPointerExit(PointerEventData eventData) => over = down = false;
        public void OnPointerDown(PointerEventData eventData) => down = eventData.button == PointerEventData.InputButton.Left;
        public void OnPointerUp(PointerEventData eventData) => down = false;
    }
}
