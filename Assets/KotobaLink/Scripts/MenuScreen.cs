using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KotobaLink
{
    public sealed class MenuScreen : KotobaScreen
    {
        protected override void Awake()
        {
            base.Awake();
            Background("Main");
            var buttons = Box(Safe, "Main menu", new Vector2(.13f, .07f), new Vector2(.87f, .2f));
            ArtButton(Box(buttons, "Help", Vector2.zero, new Vector2(.29f, 1)), "HelpBtn", Help);
            ArtButton(Box(buttons, "Start", new Vector2(.33f, 0), new Vector2(.67f, 1)), "StartBtn",
                () => SceneManager.LoadScene("Game"));
            ArtButton(Box(buttons, "Settings", new Vector2(.71f, 0), Vector2.one), "SettingBtn", Settings);
        }

        private void Help()
        {
            var panel = Panel("Help");
            PaperLabel(panel, "Title", "도움말", new Vector2(.18f, .78f), new Vector2(.82f, .9f), 50);
            PaperLabel(panel, "Rules",
                "거치대의 타일을 보드에 드래그하여 일본어 단어를 만드세요. 예를 들어 あき 또는 おか를 만들 수 있습니다.\n\n" +
                "타일을 누르면 작은 글자나 탁음으로 바뀝니다. 단어를 길게 누르면 뜻을 볼 수 있습니다.\n\n" +
                "검사를 누르면 단어를 제출합니다. 낼 단어가 없으면 타일 뽑기로 차례를 넘기세요.\n\n" +
                "거치대의 타일을 모두 쓰면 승리합니다.",
                new Vector2(.18f, .20f), new Vector2(.82f, .75f), 26, TextAnchor.MiddleLeft);
            CloseButton(panel);
        }

        private void Settings()
        {
            var panel = Panel("Settings");
            PaperLabel(panel, "Title", "설정", new Vector2(.2f, .77f), new Vector2(.8f, .9f), 50);
            AddVolume(panel, "배경 음악", "music", MusicVolume, .61f);
            AddVolume(panel, "효과음", "effects", EffectVolume, .38f);
            CloseButton(panel);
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
                Media.Sprite("Tile_PNG"), true);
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
    }
}
