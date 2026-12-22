using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KotobaLink
{
    public enum TileEffect
    {
        None,
        /// <summary>A new tile appears in the hand.</summary>
        Deal,
        /// <summary>A tile was put down: it presses into the table and springs back.</summary>
        Settle,
        /// <summary>Part of an accepted word: a small jump, one tile after another.</summary>
        Hop,
        /// <summary>Part of a word the dictionary does not have: shakes its head and blushes.</summary>
        Refuse
    }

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
        private Color? glow;
        private TileEffect effect;
        private float effectStart;

        public void Bind(BoardScreen controller, Match.Tile value, Match.Cell? position, Color? glowColor)
        {
            screen = controller;
            tile = value;
            cell = position;
            glow = glowColor;
            Letter.text = tile.Letter.ToString();
        }

        private void Update()
        {
            Artwork.color = glow is Color color ? Color.Lerp(Color.white, color, Mathf.PingPong(Time.unscaledTime * 2, 1)) : Color.white;
            if (effect != TileEffect.None)
                Animate();
            if (held && !inspected && Time.unscaledTime - pressedAt >= .5f)
            {
                inspected = true;
                screen.Inspect(cell);
            }
        }

        /// <summary>Plays an effect from a moment in unscaled time, so a tile rebuilt halfway through carries on where it was.</summary>
        public void Play(TileEffect value, float start)
        {
            effect = value;
            effectStart = start;
            Animate();
        }

        public static float Duration(TileEffect effect) => effect switch
        {
            TileEffect.Deal => .24f,
            TileEffect.Settle => .22f,
            TileEffect.Hop => .3f,
            TileEffect.Refuse => .8f,
            _ => 0
        };

        private void Animate()
        {
            var t = Mathf.Clamp01((Time.unscaledTime - effectStart) / Duration(effect));
            var scale = Vector2.one;
            var angle = 0f;
            switch (effect)
            {
                case TileEffect.Deal:
                    scale = Vector2.one * Mathf.Max(0, Ease.OutBack(t));
                    break;
                case TileEffect.Settle:
                    var spring = Ease.OutBack(t);
                    scale = new Vector2(Mathf.LerpUnclamped(1.16f, 1, spring), Mathf.LerpUnclamped(.86f, 1, spring));
                    break;
                case TileEffect.Hop:
                    scale = Vector2.one * (1 + .2f * Mathf.Sin(t * Mathf.PI));
                    break;
                case TileEffect.Refuse:
                    angle = Mathf.Sin(t * Mathf.PI * 7) * 7 * (1 - t);
                    Artwork.color = Color.Lerp(Refused, Color.white, t * t);
                    break;
            }
            if (t >= 1)
            {
                effect = TileEffect.None;
                scale = Vector2.one;
                angle = 0;
            }
            transform.localScale = new Vector3(scale.x, scale.y, 1);
            transform.localRotation = Quaternion.Euler(0, 0, angle);
        }

        private static readonly Color Refused = new(1f, .58f, .5f);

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
                screen.ChooseVariant(tile, cell, (RectTransform)transform);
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
