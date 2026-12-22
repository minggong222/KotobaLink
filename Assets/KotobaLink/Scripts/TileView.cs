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

    /// <summary>The screen a tile lies on, which decides what touching it does.</summary>
    public interface ITileTable
    {
        /// <summary>Whether tiles also show how their letter sounds, in hangul.</summary>
        bool ShowReadings { get; }
        void Inspect(Match.Tile tile, Match.Cell? cell);
        /// <summary>A tap.</summary>
        void ChooseVariant(Match.Tile tile, Match.Cell? cell, RectTransform source);
        void BeginTileDrag(Match.Tile tile, PointerEventData data);
        void UpdateTileDrag(Match.Tile tile, PointerEventData data);
        void FinishTileDrag(Match.Tile tile, Match.Cell? from, PointerEventData data);
    }

    public sealed class TileView : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public Image Artwork;
        public Text Letter;
        private ITileTable screen;
        private Text reading;
        private float scale = 1;
        private int letterSize;
        private Match.Cell? cell;
        private Match.Tile tile;
        private bool held;
        private bool inspected;
        private float pressedAt;
        private int pointerId;
        private Color? glow;
        private TileEffect effect;
        private float effectStart;

        public void Bind(ITileTable controller, Match.Tile value, Match.Cell? position, Color? glowColor)
        {
            screen = controller;
            tile = value;
            cell = position;
            glow = glowColor;
            Letter.text = tile.Letter.ToString();
            Layout();
        }

        /// <summary>Sizes the lettering for a tile drawn larger or smaller than the prefab.</summary>
        public void ScaleLetters(float value)
        {
            scale = value;
            Layout();
        }

        private void Layout()
        {
            if (letterSize == 0)
                letterSize = Letter.fontSize;
            var shown = screen.ShowReadings;
            if (shown && !reading)
                reading = AddReading(Letter);
            if (reading)
            {
                reading.gameObject.SetActive(shown);
                reading.text = Hangul.Of(tile.Letter);
                reading.fontSize = Mathf.RoundToInt(14 * scale);
            }
            Letter.fontSize = Mathf.RoundToInt(letterSize * scale * (shown ? ReadingShrink : 1));
            Letter.rectTransform.anchorMin = new Vector2(.06f, shown ? ReadingFoot : .17f);
            Letter.rectTransform.anchorMax = new Vector2(.94f, shown ? ReadingTop : .95f);
        }

        /// <summary>How much smaller a letter is drawn, and between which heights, when its sound stands above it.</summary>
        public const float ReadingShrink = .8f;
        public const float ReadingFoot = .16f;
        public const float ReadingTop = .76f;

        /// <summary>A small line for the sound along the top of a tile, where the rack's lip never covers it.</summary>
        public static Text AddReading(Text letter)
        {
            var text = KotobaScreen.Box(letter.transform.parent, "Reading", new Vector2(0, .71f), new Vector2(1, .95f))
                .gameObject.AddComponent<Text>();
            text.font = letter.font;
            text.fontStyle = FontStyle.Bold;
            text.color = new Color(.56f, .17f, .12f);
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        private void Update()
        {
            Artwork.color = glow is Color color ? Color.Lerp(Color.white, color, Mathf.PingPong(Time.unscaledTime * 2, 1)) : Color.white;
            if (effect != TileEffect.None)
                Animate();
            if (held && !inspected && Time.unscaledTime - pressedAt >= .5f)
            {
                inspected = true;
                screen.Inspect(tile, cell);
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
                screen.Inspect(tile, cell);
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
