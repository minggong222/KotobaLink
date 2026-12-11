using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace KotobaLink
{
    public abstract class KotobaScreen : MonoBehaviour
    {
        protected static readonly Color Ivory = new Color32(251, 237, 206, 255);
        protected static readonly Color Gold = new Color32(225, 187, 123, 255);
        protected static readonly Color Brass = new Color32(159, 119, 72, 255);
        protected static readonly Color DarkInk = new Color32(23, 33, 37, 255);
        protected static readonly Color Vermilion = new Color32(151, 55, 44, 255);
        private static readonly Color PaperText = new Color32(51, 34, 24, 255);
        private static AudioSource music;
        private AudioSource effects;

        public KotobaMedia Media;
        protected RectTransform Root { get; private set; }
        protected RectTransform Safe { get; private set; }
        private Rect safeArea;
        private Vector2 screenSize;
        // Popups opened on this screen, newest last, so the phone's back button closes the top one.
        private readonly List<GameObject> popups = new();
        private float lastBack = -10;
        private GameObject toast;

        protected virtual void Awake()
        {
            Root = (RectTransform)transform;
            // Phones default to 30 frames a second, which makes tile animations stutter.
            Application.targetFrameRate = 60;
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
            // Android's back button arrives as Escape.
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                Back();
        }

        // Back closes the top popup the way its own close button would. With none open, a second press within two
        // seconds leaves the screen, so a stray tap never throws away a game.
        private void Back()
        {
            popups.RemoveAll(popup => !popup);
            if (popups.Count > 0)
            {
                var buttons = popups[^1].GetComponentsInChildren<Button>();
                foreach (var name in new[] { "Back", "Leave", "Main menu" })
                {
                    var button = buttons.FirstOrDefault(candidate => candidate.name == name && candidate.interactable);
                    if (button != null)
                    {
                        button.onClick.Invoke();
                        return;
                    }
                }
                return;
            }
            if (Time.unscaledTime - lastBack < 2)
            {
                OnBack();
                return;
            }
            lastBack = Time.unscaledTime;
            Toast(BackHint);
        }

        /// <summary>Shown after the first back press with no popup open.</summary>
        protected virtual string BackHint => "한 번 더 누르면 종료합니다";

        /// <summary>The second back press: leaves the screen.</summary>
        protected virtual void OnBack() => Application.Quit();

        // A short note in the middle of the screen (clear of the rack and buttons) that fades on its own.
        protected void Toast(string text)
        {
            if (toast)
                Destroy(toast);
            var center = new Vector2(.5f, .5f);
            var rect = Fixed(Safe, "Toast", center, center, Vector2.zero, new Vector2(560, 64));
            Image(rect).color = new Color(.02f, .04f, .05f, .85f);
            Label(Box(rect, "Text", Vector2.zero, Vector2.one), text, 22, Ivory);
            toast = rect.gameObject;
            StartCoroutine(FadeToast(rect.gameObject.AddComponent<CanvasGroup>()));
        }

        private static IEnumerator FadeToast(CanvasGroup group)
        {
            for (var time = 0f; time < 2f && group; time += Time.unscaledDeltaTime)
            {
                group.alpha = Mathf.Clamp01((2f - time) / .4f);
                yield return null;
            }
            if (group)
                Destroy(group.gameObject);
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

        protected static readonly string[] DifficultyNames = { "쉬움", "보통", "어려움" };
        protected static int Difficulty => Mathf.Clamp(PlayerPrefs.GetInt("difficulty", 1), 0, DifficultyNames.Length - 1);
        /// <summary>How many AI seats join a new game (1 to 3).</summary>
        protected static int Opponents => Mathf.Clamp(PlayerPrefs.GetInt("opponents", 1), 1, 3);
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

        protected void Background(string asset, float verticalPivot = .5f)
        {
            var rect = Box(Root, "Background", Vector2.zero, Vector2.one);
            rect.pivot = new Vector2(.5f, verticalPivot);
            var background = Image(rect, Media.Sprite(asset));
            var aspect = rect.gameObject.AddComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            aspect.aspectRatio = background.sprite.rect.width / background.sprite.rect.height;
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

        /// <summary>
        /// Pins a rect to its anchors with offsets in reference pixels (1600x900 design).
        /// The canvas expands past 1600x900 on every screen, so pinned parts keep their size and only gaps grow.
        /// </summary>
        public static RectTransform Pin(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 offsetMin, Vector2 offsetMax)
        {
            var rect = Box(parent, name, anchorMin, anchorMax);
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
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

        protected static RectTransform Inset(RectTransform parent, string name, float horizontal, float vertical)
        {
            var inner = Box(parent, name, Vector2.zero, Vector2.one);
            inner.offsetMin = new Vector2(horizontal, vertical);
            inner.offsetMax = -inner.offsetMin;
            return inner;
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

        protected Text DisplayLabel(RectTransform rect, string value, int size, Color color, TextAnchor alignment)
        {
            var title = Label(rect, value, size, color, alignment);
            title.font = Media.DisplayFont ? Media.DisplayFont : Media.Font;
            return title;
        }

        protected Image Frame(RectTransform rect, string art, float borderScale, bool raycast = false)
        {
            if (raycast)
                Image(rect, raycast: true).color = Color.clear;
            // The lacquer sprite has transparent padding above and below the tray.
            // A raycast frame already put an Image on rect, so the artwork needs its own child.
            var artworkRect = art == "LacquerFrameV3" ? Inset(rect, "Frame", 0, -76 / borderScale)
                : raycast ? Inset(rect, "Frame", 0, 0) : rect;
            var image = Image(artworkRect, Media.Sprite(art));
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = borderScale;
            return image;
        }

        /// <summary>A 9-sliced UI sprite; a larger multiplier draws thinner borders and smaller corners.</summary>
        protected Image Skin(RectTransform rect, string art, float multiplier, bool raycast = false)
        {
            var image = Image(rect, Media.Sprite(art), raycast);
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = multiplier;
            return image;
        }

        private static readonly Color PlaqueText = new Color32(240, 214, 150, 255);

        /// <summary>Gold-framed plaque buttons: vermilion for the main action, dark lacquer for everything else.</summary>
        protected Button Control(RectTransform rect, string caption, Action action, bool primary = false, int fontSize = 25)
        {
            var face = Skin(rect, primary ? "UiButtonShu" : "UiButtonKuro", 4f, true);
            // The plaque's 3D lip sits below the face, so centre the caption on the face itself.
            var captionRect = Box(rect, "Caption", new Vector2(.1f, .16f), new Vector2(.9f, .92f));
            var text = Label(captionRect, caption, fontSize, primary ? Ivory : PlaqueText);
            text.fontStyle = FontStyle.Bold;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 14;
            text.resizeTextMaxSize = fontSize;
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(.08f, .03f, .01f, .85f);
            shadow.effectDistance = new Vector2(0, -2f);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(1.06f, 1.04f, 1f),
                selectedColor = Color.white,
                pressedColor = new Color(.86f, .84f, .82f),
                disabledColor = new Color(.6f, .58f, .56f, 1f),
                colorMultiplier = 1,
                fadeDuration = .1f
            };
            button.onClick.AddListener(() => action());
            rect.gameObject.AddComponent<ButtonFeel>();
            return button;
        }

        protected RectTransform Panel(string name)
        {
            var overlay = Box(Root, name, Vector2.zero, Vector2.one);
            popups.Add(overlay.gameObject);
            Image(overlay, raycast: true).color = new Color(0.02f, .04f, .05f, .77f);
            // Fixed size, centred, so popups look the same on wide phones and tablets.
            var center = new Vector2(.5f, .5f);
            var panel = Fixed(overlay, "Panel", center, center, Vector2.zero, new Vector2(928, 693));
            Frame(panel, "WashiPanelV3", 2f);
            var rule = Box(panel, "Header rule", new Vector2(.13f, .76f), new Vector2(.87f, .76f));
            rule.sizeDelta = new Vector2(0, 2);
            Image(rule).color = new Color32(157, 119, 66, 160);
            return panel;
        }

        /// <summary>
        /// "word  ·  meaning" with each sense on its own line, starting exactly under the first sense.
        /// <paramref name="lead"/> is plain text shown before the word on the same line, so the senses clear it too.
        /// For centred text, where an indent cannot line up, <paramref name="inline"/> keeps the senses on one line.
        /// </summary>
        protected string Describe(string word, string meaning, string lead = "", bool inline = false)
        {
            if (string.IsNullOrWhiteSpace(meaning) || meaning == word)
                return word;
            var head = word + "  ·  ";
            if (inline)
                return head + string.Join("  /  ", WordDictionary.Senses(meaning));
            var indent = "\n" + Spaces(Advance(lead + head));
            return head + string.Join(indent, WordDictionary.Senses(meaning));
        }

        // Widths measured at one size: Text scales glyphs evenly, so the ratio holds at any size, best fit included.
        private const int MeasureSize = 64;
        private static readonly char[] Blanks = { '　', ' ', ' ', ' ' };

        private float Advance(string text)
        {
            var font = Media.Font;
            font.RequestCharactersInTexture(text, MeasureSize);
            var width = 0f;
            foreach (var c in text)
                width += font.GetCharacterInfo(c, out var info, MeasureSize) ? info.advance : MeasureSize * .5f;
            return width;
        }

        // Blank characters, widest first, that add up as closely as the font allows to the given width.
        private string Spaces(float width)
        {
            var text = new System.Text.StringBuilder();
            var smallest = float.MaxValue;
            foreach (var blank in Blanks)
            {
                if (!Media.Font.HasCharacter(blank))
                    continue;
                var advance = Advance(blank.ToString());
                if (advance <= 0)
                    continue;
                smallest = advance;
                var count = (int)(width / advance);
                text.Append(blank, count);
                width -= count * advance;
            }
            if (smallest < float.MaxValue && width > smallest / 2)
                text.Append(text.Length > 0 ? text[text.Length - 1] : ' ');
            return text.ToString();
        }

        protected Text PaperLabel(RectTransform panel, string name, string value, Vector2 min, Vector2 max,
            int size, TextAnchor alignment = TextAnchor.MiddleCenter) =>
            Label(Box(panel, name, min, max), value, size, PaperText, alignment);

        protected void CloseButton(RectTransform panel) =>
            Control(Box(panel, "Back", new Vector2(.38f, .05f), new Vector2(.62f, .145f)), "닫기",
                () => Destroy(panel.parent.gameObject));

        protected void Settings()
        {
            var panel = Panel("Settings");
            PaperLabel(panel, "Title", "설정", new Vector2(.13f, .8f), new Vector2(.87f, .95f), 43);
            AddVolume(panel, "배경 음악", "music", MusicVolume, .69f);
            AddVolume(panel, "효과음", "effects", EffectVolume, .555f);
            Choice(panel, "상대 난이도", .41f, DifficultyNames, Difficulty, "difficulty", 0);
            // Read when a game starts, so a change made mid-game applies from the next game.
            Choice(panel, "상대 수 (다음 판부터)", .255f, new[] { "1명", "2명", "3명" }, Opponents - 1, "opponents", 1);
            CloseButton(panel);
        }

        // A row of three buttons under a title; the chosen one is shown as the primary (vermilion) button.
        private void Choice(RectTransform panel, string title, float y, string[] names, int selected, string key, int offset)
        {
            PaperLabel(panel, title + " title", title, new Vector2(.2f, y), new Vector2(.8f, y + .065f), 28);
            for (var i = 0; i < names.Length; i++)
            {
                var value = i + offset;
                var left = .17f + i * .225f;
                Control(Box(panel, title + " " + names[i], new Vector2(left, y - .085f), new Vector2(left + .21f, y - .01f)),
                    names[i], () =>
                    {
                        PlayerPrefs.SetInt(key, value);
                        PlayerPrefs.Save();
                        Sound(Media.Tile);
                        // Rebuild the panel so the choice shows as selected.
                        Destroy(panel.parent.gameObject);
                        Settings();
                    }, primary: i == selected, fontSize: 21);
            }
        }

        private void AddVolume(RectTransform panel, string title, string key, float value, float y)
        {
            PaperLabel(panel, title, title, new Vector2(.2f, y), new Vector2(.8f, y + .08f), 30);
            var bar = Box(panel, key, new Vector2(.25f, y - .065f), new Vector2(.75f, y - .01f));
            Image(Box(bar, "Track", new Vector2(0, .38f), new Vector2(1, .62f))).color = new Color(.35f, .23f, .12f);
            var area = Box(bar, "Handle area", Vector2.zero, Vector2.one);
            area.offsetMin = new Vector2(15, 0);
            area.offsetMax = new Vector2(-15, 0);
            var handle = Image(Fixed(area, "Handle", Vector2.zero, new Vector2(.5f, .5f), Vector2.zero, new Vector2(35, 32)),
                Media.Sprite("MapleTileV2"), true);
            var slider = bar.gameObject.AddComponent<Slider>();
            slider.targetGraphic = handle;
            slider.handleRect = handle.rectTransform;
            slider.value = value;
            slider.onValueChanged.AddListener(newValue =>
            {
                PlayerPrefs.SetFloat(key, newValue);
                ApplyVolume();
                if (key == "effects")
                    Sound(Media.Tile);
            });
        }

        protected void WordBookPanel()
        {
            var entries = WordBook.Entries;
            var panel = Panel("Word book");
            PaperLabel(panel, "Title", entries.Count == 0 ? "단어장" : $"단어장 · {entries.Count}개",
                new Vector2(.13f, .77f), new Vector2(.87f, .94f), 43);
            var viewport = Box(panel, "Words viewport", new Vector2(.12f, .2f), new Vector2(.88f, .74f));
            viewport.gameObject.AddComponent<RectMask2D>();
            Image(viewport, raycast: true).color = Color.clear;
            var content = Box(viewport, "Words", new Vector2(0, 1), Vector2.one);
            content.pivot = new Vector2(.5f, 1);
            // One row per word with a faint rule between, so a word's senses read as one block.
            var rows = content.gameObject.AddComponent<VerticalLayoutGroup>();
            rows.childControlWidth = rows.childControlHeight = true;
            rows.childForceExpandWidth = true;
            rows.childForceExpandHeight = false;
            rows.spacing = 9;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (entries.Count == 0)
                Label(Box(content, "Empty", Vector2.zero, Vector2.one),
                    "아직 모은 단어가 없습니다.\n게임에서 나와 상대가 만든 단어가 뜻과 함께 여기에 쌓입니다.",
                    24, PaperText, TextAnchor.UpperCenter).lineSpacing = 1.15f;
            for (var i = 0; i < entries.Count; i++)
            {
                if (i > 0)
                {
                    var rule = Box(content, "Rule", Vector2.zero, Vector2.one);
                    Image(rule).color = new Color(PaperText.r, PaperText.g, PaperText.b, .22f);
                    rule.gameObject.AddComponent<LayoutElement>().minHeight = 1.5f;
                }
                Label(Box(content, "Word", Vector2.zero, Vector2.one),
                    Describe(entries[i].word, entries[i].meaning), 24, PaperText, TextAnchor.UpperLeft).lineSpacing = 1.15f;
            }
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            CloseButton(panel);
        }
    }
}
