using System;
using UnityEngine;
using UnityEngine.UI;

namespace KotobaLink
{
    public abstract class KotobaScreen : MonoBehaviour
    {
        private static readonly Color PaperText = new(0.22f, 0.11f, 0.06f);
        private static AudioSource music;
        private AudioSource effects;

        public KotobaMedia Media;
        protected RectTransform Root { get; private set; }
        protected RectTransform Safe { get; private set; }
        private Rect safeArea;
        private Vector2 screenSize;

        protected virtual void Awake()
        {
            Root = (RectTransform)transform;
            Safe = Box(Root, "Safe Area", Vector2.zero, Vector2.one);
            UpdateSafeArea();
            effects = gameObject.AddComponent<AudioSource>();
            effects.playOnAwake = false;
            if (!music)
            {
                var player = new GameObject("KotobaLink BGM");
                DontDestroyOnLoad(player);
                music = player.AddComponent<AudioSource>();
                music.clip = Media.Music;
                music.loop = true;
                ApplyVolume();
                music.Play();
            }
        }

        protected virtual void Update()
        {
            if (safeArea != Screen.safeArea || screenSize != new Vector2(Screen.width, Screen.height))
                UpdateSafeArea();
        }

        private void UpdateSafeArea()
        {
            safeArea = Screen.safeArea;
            screenSize = new Vector2(Screen.width, Screen.height);
            if (screenSize.x <= 0 || screenSize.y <= 0)
                return;
            Safe.anchorMin = safeArea.min / screenSize;
            Safe.anchorMax = safeArea.max / screenSize;
            Safe.offsetMin = Safe.offsetMax = Vector2.zero;
        }

        protected static float MusicVolume => PlayerPrefs.GetFloat("music", 0.65f);
        protected static float EffectVolume => PlayerPrefs.GetFloat("effects", 0.8f);
        protected static void ApplyVolume()
        {
            if (music)
                music.volume = MusicVolume;
            PlayerPrefs.Save();
        }

        protected void Sound(AudioClip clip)
        {
            if (clip)
            {
                effects.pitch = UnityEngine.Random.Range(0.94f, 1.06f);
                effects.PlayOneShot(clip, EffectVolume);
            }
        }

        protected void Background(string asset)
        {
            var background = Image(Box(Root, "Background", Vector2.zero, Vector2.one), Media.Sprite(asset));
            background.transform.SetAsFirstSibling();
        }

        public static RectTransform Box(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        public static RectTransform Fixed(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            var rect = Box(parent, name, anchor, anchor);
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            return rect;
        }

        public static Image Image(RectTransform rect, Sprite sprite = null, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = raycast;
            return image;
        }

        protected Text Label(RectTransform rect, string value, int size, Color color, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            var text = rect.gameObject.AddComponent<Text>();
            text.font = Media.Font;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.text = value;
            text.raycastTarget = false;
            return text;
        }

        protected Button ArtButton(RectTransform rect, string art, Action action)
        {
            var image = Image(rect, Media.Sprite(art), true);
            image.preserveAspect = true;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => action());
            return button;
        }

        protected RectTransform Panel(string name, bool scrollArtwork = true)
        {
            var overlay = Box(Safe, name, Vector2.zero, Vector2.one);
            Image(overlay, raycast: true).color = new Color(0, 0, 0, .68f);
            var panel = Box(overlay, "Panel", new Vector2(.18f, .09f), new Vector2(.82f, .91f));
            if (scrollArtwork)
                Image(panel, Media.Sprite("Help"));
            else
                Image(panel).color = new Color(.96f, .9f, .75f);
            return panel;
        }

        protected Text PaperLabel(RectTransform panel, string name, string value, Vector2 min, Vector2 max,
            int size, TextAnchor alignment = TextAnchor.MiddleCenter) =>
            Label(Box(panel, name, min, max), value, size, PaperText, alignment);

        protected void CloseButton(RectTransform panel) =>
            ArtButton(Box(panel, "Back", new Vector2(.39f, .055f), new Vector2(.61f, .17f)), "BackBtn",
                () => Destroy(panel.parent.gameObject));
    }
}
