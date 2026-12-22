using System;
using UnityEngine;
using UnityEngine.UI;

namespace KotobaLink
{
    public static class Ease
    {
        /// <summary>Goes slightly past the end and comes back.</summary>
        public static float OutBack(float t)
        {
            const float overshoot = 1.5f;
            t = Mathf.Clamp01(t) - 1;
            return 1 + (overshoot + 1) * t * t * t + overshoot * t * t;
        }

        public static float OutCubic(float t)
        {
            t = 1 - Mathf.Clamp01(t);
            return 1 - t * t * t;
        }
    }

    /// <summary>Opens a popup, picker or note: fades it in while its body grows to full size, then switches itself off.</summary>
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class PopIn : MonoBehaviour
    {
        private const float Duration = .22f;
        private CanvasGroup group;
        private Transform body;
        private float from;
        private float time;

        public static void Play(GameObject target, Transform body, float from)
        {
            var pop = target.AddComponent<PopIn>();
            pop.group = target.GetComponent<CanvasGroup>();
            pop.body = body;
            pop.from = from;
            pop.Apply(0);
        }

        private void Update()
        {
            // The first frame can be long while the popup's text is built; never skip the motion because of it.
            time += Mathf.Min(Time.unscaledDeltaTime, .034f);
            Apply(time / Duration);
            if (time >= Duration)
                enabled = false;
        }

        private void Apply(float t)
        {
            group.alpha = Mathf.Clamp01(t * 1.8f);
            var scale = t >= 1 ? 1 : Mathf.LerpUnclamped(from, 1, Ease.OutBack(t));
            body.localScale = new Vector3(scale, scale, 1);
        }
    }

    /// <summary>The result's seal: comes down fast from above, lands with a thump and nudges the paper under it.</summary>
    public sealed class StampDown : MonoBehaviour
    {
        private const float Delay = .4f;
        private const float Fall = .15f;
        private const float Settle = .25f;
        private CanvasGroup group;
        private RectTransform paper;
        private Vector2 paperRest;
        private Action landed;
        private float time;

        public static void Play(RectTransform seal, RectTransform paper, Action landed)
        {
            var stamp = seal.gameObject.AddComponent<StampDown>();
            stamp.group = seal.gameObject.AddComponent<CanvasGroup>();
            stamp.group.alpha = 0;
            stamp.paper = paper;
            stamp.paperRest = paper.anchoredPosition;
            stamp.landed = landed;
        }

        private void Update()
        {
            time += Mathf.Min(Time.unscaledDeltaTime, .034f);
            var fall = Mathf.Clamp01((time - Delay) / Fall);
            group.alpha = Mathf.Clamp01(fall * 2);
            transform.localScale = Vector3.one * Mathf.Lerp(2.1f, 1, fall * fall);
            if (fall < 1)
                return;
            landed?.Invoke();
            landed = null;
            var after = Mathf.Clamp01((time - Delay - Fall) / Settle);
            paper.anchoredPosition = paperRest + Vector2.down * (7 * (1 - after) * Mathf.Cos(after * Mathf.PI * 3));
            if (after >= 1)
            {
                paper.anchoredPosition = paperRest;
                enabled = false;
            }
        }
    }

    /// <summary>Plum petals drifting across a layer, turning over as they fall.</summary>
    public sealed class Petals : MonoBehaviour
    {
        private struct Petal
        {
            public RectTransform Rect;
            public Vector2 Position;
            public float Size, Fall, Drift, Sway, Phase, Spin;
        }

        private Petal[] petals;
        private RectTransform area;

        public static void Create(RectTransform area, Sprite sprite, int count)
        {
            // A canvas of its own, so moving petals never make the rest of the screen redraw.
            area.gameObject.AddComponent<Canvas>();
            var layer = area.gameObject.AddComponent<Petals>();
            layer.area = area;
            layer.petals = new Petal[count];
            for (var i = 0; i < count; i++)
            {
                var size = UnityEngine.Random.Range(13f, 27f);
                var rect = KotobaScreen.Fixed(area, "Petal", Vector2.zero, new Vector2(.5f, .5f), Vector2.zero, new Vector2(size, size));
                // Small petals read as far away: paler and slower.
                KotobaScreen.Image(rect, sprite).color = new Color(1, 1, 1, Mathf.InverseLerp(6, 27, size));
                layer.petals[i] = new Petal
                {
                    Rect = rect,
                    Position = new Vector2(UnityEngine.Random.value, UnityEngine.Random.value),
                    Size = size,
                    Fall = size * UnityEngine.Random.Range(1.5f, 2.3f),
                    Drift = size * UnityEngine.Random.Range(.8f, 1.7f),
                    Sway = UnityEngine.Random.Range(14f, 34f),
                    Phase = UnityEngine.Random.Range(0f, 6.28f),
                    Spin = UnityEngine.Random.Range(-38f, 38f)
                };
            }
            layer.Update();
        }

        private void Update()
        {
            var size = area.rect.size;
            if (size.x <= 0 || size.y <= 0)
                return;
            var step = Mathf.Min(Time.unscaledDeltaTime, .05f);
            var now = Time.unscaledTime;
            for (var i = 0; i < petals.Length; i++)
            {
                ref var petal = ref petals[i];
                petal.Position += new Vector2(petal.Drift / size.x, -petal.Fall / size.y) * step;
                if (petal.Position.y < -.05f)
                    petal.Position = new Vector2(UnityEngine.Random.Range(-.25f, .9f), 1.05f);
                if (petal.Position.x > 1.05f)
                    petal.Position.x -= 1.1f;
                var turn = now * .9f + petal.Phase;
                petal.Rect.anchoredPosition = Vector2.Scale(petal.Position, size) + Vector2.right * (Mathf.Sin(turn) * petal.Sway);
                petal.Rect.localRotation = Quaternion.Euler(0, 0, petal.Phase * 57 + now * petal.Spin + Mathf.Sin(turn) * 25);
                petal.Rect.localScale = new Vector3(Mathf.Lerp(.35f, 1, .5f + .5f * Mathf.Cos(turn * 1.7f)), 1, 1);
            }
        }
    }

    /// <summary>The tile held under the finger: raised off the table, leaning into the direction it moves.</summary>
    public sealed class DragLift : MonoBehaviour
    {
        private RectTransform rect;
        private RectTransform shadow;
        private Vector2 last;
        private float lift;
        private float lean;

        public static void Play(RectTransform tile, Sprite shadowSprite)
        {
            var drag = tile.gameObject.AddComponent<DragLift>();
            drag.rect = tile;
            drag.last = tile.anchoredPosition;
            var center = new Vector2(.5f, .5f);
            drag.shadow = KotobaScreen.Fixed(tile.parent, "Tile shadow", center, center, tile.anchoredPosition, tile.sizeDelta * 1.45f);
            drag.shadow.SetSiblingIndex(tile.GetSiblingIndex());
            var image = KotobaScreen.Image(drag.shadow, shadowSprite);
            image.color = new Color(.02f, .05f, .03f, .6f);
            drag.LateUpdate();
        }

        private void LateUpdate()
        {
            var step = Mathf.Max(Time.unscaledDeltaTime, .001f);
            lift = Mathf.MoveTowards(lift, 1, step / .12f);
            var speed = (rect.anchoredPosition.x - last.x) / step;
            last = rect.anchoredPosition;
            lean = Mathf.Lerp(lean, Mathf.Clamp(-speed * .012f, -14, 14), 1 - Mathf.Exp(-step * 14));
            rect.localRotation = shadow.localRotation = Quaternion.Euler(0, 0, lean);
            rect.localScale = Vector3.one * Mathf.Lerp(.9f, 1.1f, Ease.OutCubic(lift));
            shadow.anchoredPosition = rect.anchoredPosition + new Vector2(5, -13) * lift;
        }

        private void OnDestroy()
        {
            if (shadow)
                Destroy(shadow.gameObject);
        }
    }
}
