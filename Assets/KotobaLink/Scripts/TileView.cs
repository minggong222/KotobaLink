using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KotobaLink
{
    public sealed class TileView : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public Image Artwork;
        public Text Letter;
        private BoardScreen screen;
        private Match.Cell? cell;
        private Match.Tile tile;
        private bool held;
        private bool inspected;
        private float pressedAt;
        private int pointerId;
        private bool highlight;

        public void Bind(BoardScreen controller, Match.Tile value, Match.Cell? position, bool hinted)
        {
            screen = controller;
            tile = value;
            cell = position;
            highlight = hinted;
            Letter.text = tile.Letter.ToString();
        }

        private void Update()
        {
            if (highlight)
                Artwork.color = Color.Lerp(Color.white, new Color(1, .84f, .28f),
                    Mathf.PingPong(Time.unscaledTime * 2, 1));
            if (held && !inspected && Time.unscaledTime - pressedAt >= .5f)
            {
                inspected = true;
                screen.Inspect(cell);
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || held)
                return;
            pointerId = eventData.pointerId;
            held = true;
            inspected = false;
            pressedAt = Time.unscaledTime;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (pointerId == eventData.pointerId)
                held = false;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Right)
                screen.Inspect(cell);
            else if (!inspected && pointerId == eventData.pointerId)
                screen.Cycle(tile, cell);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || pointerId != eventData.pointerId)
                return;
            held = false;
            if (inspected)
                return;
            screen.BeginTileDrag(tile, eventData);
        }

        public void OnDrag(PointerEventData eventData) => screen.UpdateTileDrag(tile, eventData);

        public void OnEndDrag(PointerEventData eventData) => screen.FinishTileDrag(tile, cell, eventData);
    }
}
