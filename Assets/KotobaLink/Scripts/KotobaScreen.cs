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
        protected static readonly Color PaperText = new Color32(51, 34, 24, 255);
        /// <summary>Second-level text on paper: still clearly readable, but steps back from the main ink.</summary>
        protected static readonly Color PaperFaint = new Color32(104, 78, 56, 255);
        private static readonly Color SealInk = new Color32(176, 46, 35, 255);
        private static readonly Color SealPaper = new Color32(252, 240, 214, 255);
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
        /// <summary>A back press that arrives from outside the game, such as a web host's back key.</summary>
        public void BackPressed() => Back();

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
        protected virtual void OnBack()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebHost.Quit();
#else
            Application.Quit();
#endif
        }

        // A short note in the middle of the screen (clear of the rack and buttons) that fades on its own.
        protected void Toast(string text)
        {
            if (toast)
                Destroy(toast);
            var center = new Vector2(.5f, .5f);
            var rect = Fixed(Safe, "Toast", center, center, Vector2.zero, new Vector2(560, 64));
            Skin(rect, "UiPill", 2.4f);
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
        protected static readonly string[] ReadingNames = { "끔", "단어 맞추기만", "항상" };
        /// <summary>Where tiles show their sound in hangul: nowhere, in the first-steps lessons, or everywhere.</summary>
        protected static int Readings => Mathf.Clamp(PlayerPrefs.GetInt("readings", 1), 0, ReadingNames.Length - 1);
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

        /// <param name="animate">False when a panel replaces itself, so it changes in place instead of opening again.</param>
        protected RectTransform Panel(string name, bool animate = true)
        {
            var overlay = Box(Root, name, Vector2.zero, Vector2.one);
            popups.Add(overlay.gameObject);
            Image(overlay, raycast: true).color = new Color(0.02f, .04f, .05f, .77f);
            // Fixed size, centred, so popups look the same on wide phones and tablets.
            var center = new Vector2(.5f, .5f);
            var panel = Fixed(overlay, "Panel", center, center, Vector2.zero, new Vector2(928, 693));
            DropShadow(panel, 46, .75f);
            var paper = Box(panel, "Paper", Vector2.zero, Vector2.one);
            Frame(paper, "WashiPanelV3", 2f);
            // Two lines meeting at a small diamond, like the divider on a printed title page.
            var ink = new Color32(157, 119, 66, 170);
            foreach (var (from, to) in new[] { (.13f, .483f), (.517f, .87f) })
            {
                var rule = Box(panel, "Header rule", new Vector2(from, .765f), new Vector2(to, .765f));
                rule.sizeDelta = new Vector2(0, 2);
                Image(rule).color = ink;
            }
            var diamond = Fixed(panel, "Header diamond", new Vector2(.5f, .765f), center, Vector2.zero, new Vector2(10, 10));
            diamond.localRotation = Quaternion.Euler(0, 0, 45);
            Image(diamond).color = Vermilion;
            if (animate)
                PopIn.Play(overlay.gameObject, panel, .93f);
            return panel;
        }

        protected Text PanelTitle(RectTransform panel, string title)
        {
            var text = PaperLabel(panel, "Title", title, new Vector2(.13f, .79f), new Vector2(.87f, .94f), 42);
            text.fontStyle = FontStyle.Bold;
            return text;
        }

        /// <summary>A soft shadow under a sheet of paper, drawn first so everything on the sheet covers it.</summary>
        protected void DropShadow(RectTransform sheet, float spread, float strength)
        {
            var shadow = Inset(sheet, "Shadow", -spread, -spread);
            shadow.anchoredPosition += Vector2.down * (spread * .3f);
            // The blur takes up the sprite's whole border, so draw the border as wide as the shadow reaches in and out.
            Skin(shadow, "SoftShadow", 26f / spread).color = new Color(.02f, .01f, 0, strength);
        }

        /// <summary>A vermilion stamp with one character cut out of it.</summary>
        protected RectTransform Seal(RectTransform parent, char letter, Vector2 anchor, Vector2 position, float size, float tilt)
        {
            var seal = Fixed(parent, "Seal", anchor, new Vector2(.5f, .5f), position, new Vector2(size, size));
            seal.localRotation = Quaternion.Euler(0, 0, tilt);
            Image(seal, Media.Sprite("Seal")).color = SealInk;
            var text = Label(Box(seal, "Character", Vector2.zero, Vector2.one), letter.ToString(), Mathf.RoundToInt(size * .62f), SealPaper);
            text.fontStyle = FontStyle.Bold;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return seal;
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
            var senses = Senses(word, meaning);
            if (inline)
                return head + string.Join("  /  ", senses);
            var indent = "\n" + Spaces(Advance(lead + head));
            return head + string.Join(indent, senses);
        }

        // A word written only in kana has itself as its spelling: "いい ： 좋다" next to いい just says it twice.
        private static IEnumerable<string> Senses(string word, string meaning) => WordDictionary.Senses(meaning)
            .Select(sense => sense.StartsWith(word + " ： ", StringComparison.Ordinal) ? sense.Substring(word.Length + 3) : sense);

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
            Control(Box(panel, "Back", new Vector2(.38f, .055f), new Vector2(.62f, .15f)), "닫기",
                () => Destroy(panel.parent.gameObject));

        protected void Settings() => Settings(true);

        /// <summary>A choice in the settings was just changed.</summary>
        protected virtual void SettingsChanged()
        {
        }

        private void Settings(bool animate)
        {
            var panel = Panel("Settings", animate);
            PanelTitle(panel, "설정");
            AddVolume(panel, "배경 음악", "music", MusicVolume, .69f);
            AddVolume(panel, "효과음", "effects", EffectVolume, .59f);
            Choice(panel, "한글 발음", .485f, ReadingNames, Readings, "readings", 0);
            Choice(panel, "상대 난이도", .38f, DifficultyNames, Difficulty, "difficulty", 0);
            // Read when a game starts, so a change made mid-game applies from the next game.
            Choice(panel, "상대 수", .275f, new[] { "1명", "2명", "3명" }, Opponents - 1, "opponents", 1);
            PaperLabel(panel, "Opponents note", "상대 수는 다음 판부터 바뀝니다.", new Vector2(.37f, .172f), new Vector2(.88f, .222f), 19,
                TextAnchor.MiddleLeft).color = PaperFaint;
            CloseButton(panel);
        }

        // Every setting is one line: its name on the left, its control on the right, centred on y.
        private void SettingName(RectTransform panel, string title, float y) =>
            PaperLabel(panel, title + " title", title, new Vector2(.13f, y - .05f), new Vector2(.36f, y + .05f), 27, TextAnchor.MiddleLeft);

        // A row of three buttons; the chosen one is shown as the primary (vermilion) button.
        private void Choice(RectTransform panel, string title, float y, string[] names, int selected, string key, int offset)
        {
            SettingName(panel, title, y);
            for (var i = 0; i < names.Length; i++)
            {
                var value = i + offset;
                var left = .37f + i * .17f;
                Control(Box(panel, title + " " + names[i], new Vector2(left, y - .046f), new Vector2(left + .16f, y + .046f)),
                    names[i], () =>
                    {
                        PlayerPrefs.SetInt(key, value);
                        PlayerPrefs.Save();
                        Sound(Media.Tile);
                        SettingsChanged();
                        // Rebuild the panel so the choice shows as selected.
                        Destroy(panel.parent.gameObject);
                        Settings(false);
                    }, primary: i == selected, fontSize: 23);
            }
        }

        // A lacquer groove that fills with vermilion up to a game tile used as the handle.
        private void AddVolume(RectTransform panel, string title, string key, float value, float y)
        {
            SettingName(panel, title, y);
            var bar = Box(panel, key, new Vector2(.37f, y - .045f), new Vector2(.77f, y + .045f));
            // The whole bar takes the touch, not just the thin groove.
            Image(bar, raycast: true).color = Color.clear;
            var track = Pin(bar, "Track", new Vector2(0, .5f), new Vector2(1, .5f), new Vector2(-4, -11), new Vector2(4, 9));
            Skin(track, "UiPill", 9f);
            var area = Box(bar, "Handle area", Vector2.zero, Vector2.one);
            area.offsetMin = new Vector2(22, 0);
            area.offsetMax = new Vector2(-22, 0);
            var fillArea = Pin(bar, "Fill area", new Vector2(0, .5f), new Vector2(1, .5f), new Vector2(4, -4), new Vector2(-22, 3));
            var fill = Box(fillArea, "Fill", Vector2.zero, Vector2.one);
            Image(fill).color = new Color32(196, 62, 46, 255);
            var handle = Image(Pin(area, "Handle", Vector2.zero, Vector2.up, new Vector2(-24, 5), new Vector2(24, -9)),
                Media.Sprite("UiTile"), true);
            var amount = PaperLabel(panel, title + " amount", "", new Vector2(.785f, y - .05f), new Vector2(.87f, y + .05f), 24,
                TextAnchor.MiddleRight);
            amount.horizontalOverflow = HorizontalWrapMode.Overflow;
            void Show(float volume) => amount.text = Mathf.RoundToInt(volume * 100) + "%";
            var slider = bar.gameObject.AddComponent<Slider>();
            slider.targetGraphic = handle;
            slider.fillRect = fill;
            slider.handleRect = handle.rectTransform;
            slider.value = value;
            Show(value);
            slider.onValueChanged.AddListener(newValue =>
            {
                PlayerPrefs.SetFloat(key, newValue);
                Show(newValue);
                ApplyVolume();
                if (key == "effects")
                    Sound(Media.Tile);
            });
        }

        private const int WordColumn = 190;

        protected void WordBookPanel()
        {
            var entries = WordBook.Entries;
            var panel = Panel("Word book");
            PanelTitle(panel, entries.Count == 0 ? "단어장" : $"단어장 <size=26>{entries.Count}개</size>");
            var viewport = Box(panel, "Words viewport", new Vector2(.12f, .19f), new Vector2(.88f, .74f));
            viewport.gameObject.AddComponent<RectMask2D>();
            Image(viewport, raycast: true).color = Color.clear;
            var content = Box(viewport, "Words", new Vector2(0, 1), Vector2.one);
            content.pivot = new Vector2(.5f, 1);
            // One row per word with a faint rule between, so a word's senses read as one block.
            var rows = content.gameObject.AddComponent<VerticalLayoutGroup>();
            rows.childControlWidth = rows.childControlHeight = true;
            rows.childForceExpandWidth = true;
            rows.childForceExpandHeight = false;
            rows.spacing = 10;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (entries.Count == 0)
            {
                rows.padding.top = 100;
                Label(Box(content, "Empty", Vector2.zero, Vector2.one),
                    "아직 모은 단어가 없습니다.\n게임에서 나와 상대가 만든 단어가 뜻과 함께 여기에 쌓입니다.",
                    24, PaperText, TextAnchor.UpperCenter).lineSpacing = 1.15f;
            }
            // The word itself stands in a column of its own, so the eye can run down the words alone.
            var shown = 0;
            void ShowMore()
            {
                for (var end = Mathf.Min(shown + 40, entries.Count); shown < end; shown++)
                {
                    if (shown > 0)
                    {
                        var gap = Box(content, "Gap", Vector2.zero, Vector2.one);
                        gap.gameObject.AddComponent<LayoutElement>().minHeight = 1.5f;
                        var rule = Pin(gap, "Rule", Vector2.zero, Vector2.one, new Vector2(-WordColumn, 0), Vector2.zero);
                        Image(rule).color = new Color(PaperText.r, PaperText.g, PaperText.b, .22f);
                    }
                    var (word, meaning) = entries[shown];
                    var known = !string.IsNullOrWhiteSpace(meaning) && meaning != word;
                    var row = Box(content, "Word", Vector2.zero, Vector2.one);
                    var text = Label(row, known ? string.Join("\n", Senses(word, meaning)) : "뜻이 아직 없습니다", 23,
                        known ? PaperText : PaperFaint, TextAnchor.UpperLeft);
                    text.lineSpacing = 1.15f;
                    // Rows are as tall as their meaning; the word hangs beside its first line.
                    text.gameObject.AddComponent<LayoutElement>().minHeight = 48;
                    var name = Label(Pin(row, "Kana", Vector2.up, Vector2.up, new Vector2(-WordColumn, -36), new Vector2(-14, 1)), word, 26,
                        PaperText, TextAnchor.UpperLeft);
                    name.fontStyle = FontStyle.Bold;
                    name.resizeTextForBestFit = true;
                    name.resizeTextMinSize = 13;
                    name.resizeTextMaxSize = 26;
                    // Puts a word the player wants to learn into their own book, which brings it back for review.
                    var keep = known ? MyWords.FromDictionary(word, meaning) : null;
                    if (keep == null)
                        continue;
                    var kept = MyWords.Has(word);
                    Button button = null;
                    button = Control(Pin(row, "Keep " + word, Vector2.one, Vector2.one, new Vector2(6, -46), new Vector2(124, 0)), kept ? "복습 중" : "복습 추가", () =>
                    {
                        MyWords.Add(keep);
                        Sound(Media.Tile);
                        button.interactable = false;
                        button.GetComponentInChildren<Text>().text = "복습 중";
                    }, fontSize: 20);
                    button.interactable = !kept;
                }
            }
            if (entries.Count > 0)
            {
                rows.padding.left = WordColumn;
                rows.padding.right = 130;
            }
            ShowMore();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            // A full book holds a thousand words; rows are added as the reader nears the end of the ones made so far.
            scroll.onValueChanged.AddListener(_ =>
            {
                if (shown < entries.Count && content.rect.height - content.anchoredPosition.y < viewport.rect.height * 2)
                    ShowMore();
            });
            CloseButton(panel);
        }
    }
}
