using UnityEngine;
using UnityEngine.SceneManagement;

namespace KotobaLink
{
    public sealed class MenuScreen : KotobaScreen
    {
        protected override void Awake()
        {
            base.Awake();
            Background("MenuLandscapeHD", .6f);
            // Pinned to the left edge and the vertical centre, so wide and tall screens only add space around it.
            var left = new Vector2(0, .5f);
            var title = Pin(Safe, "Title lockup", left, left, new Vector2(218, -101), new Vector2(1040, 196));
            var mark = Box(title, "Japanese wordmark", new Vector2(0, .68f), new Vector2(.67f, .93f));
            Label(mark, "ことばリンク", 35, Vermilion, TextAnchor.MiddleLeft).fontStyle = FontStyle.Bold;
            var wordmark = DisplayLabel(Box(title, "Title", new Vector2(0, .18f), new Vector2(1, .76f)),
                "Kotoba Link", 113, DarkInk, TextAnchor.MiddleLeft);
            wordmark.resizeTextForBestFit = true;
            wordmark.resizeTextMinSize = 65;
            wordmark.resizeTextMaxSize = 113;
            Image(Fixed(title, "Vermilion rule", new Vector2(0, .09f), new Vector2(0, .5f),
                Vector2.zero, new Vector2(78, 3))).color = Vermilion;

            var buttons = Pin(Safe, "Main menu", left, left, new Vector2(218, -225), new Vector2(1056, -130));
            Control(Box(buttons, "Start", Vector2.zero, new Vector2(.31f, 1)), "시작",
                () => SceneManager.LoadScene("Game"), primary: true, fontSize: 34);
            Control(Box(buttons, "Help", new Vector2(.33f, .09f), new Vector2(.54f, .91f)), "도움말", Help, fontSize: 30);
            Control(Box(buttons, "Word book", new Vector2(.56f, .09f), new Vector2(.77f, .91f)), "단어장",
                WordBookPanel, fontSize: 30);
            Control(Box(buttons, "Settings", new Vector2(.79f, .09f), new Vector2(1, .91f)), "설정", Settings, fontSize: 30);
        }

        private void Help()
        {
            var panel = Panel("Help");
            PaperLabel(panel, "Title", "도움말", new Vector2(.13f, .77f), new Vector2(.87f, .94f), 43);
            var rules = PaperLabel(panel, "Rules",
                "거치대의 타일을 보드에 드래그하여 일본어 단어를 만드세요. 예를 들어 あき 또는 おか를 만들 수 있습니다.\n\n" +
                "타일을 누르면 탁음·반탁음·작은 글자를 고르는 창이 뜹니다. 단어를 길게 누르면 뜻을 볼 수 있습니다.\n\n" +
                "검사를 누르면 단어를 제출합니다. 거치대의 타일을 하나 이상 써야 하며, 낼 단어가 없으면 타일 뽑기로 차례를 넘기세요.\n\n" +
                "한 수 취소는 방금 한 조작만, 되돌리기는 이번 차례 전체를 되돌립니다. 정렬은 거치대를 あいう 순으로 정리합니다.\n\n" +
                "만든 단어는 뜻과 함께 단어장에 모입니다. 상대 난이도는 설정에서 바꿀 수 있습니다.\n\n" +
                "거치대의 타일을 모두 쓰면 승리합니다.",
                new Vector2(.13f, .2f), new Vector2(.87f, .74f), 25, TextAnchor.MiddleLeft);
            rules.resizeTextForBestFit = true;
            rules.resizeTextMinSize = 15;
            rules.resizeTextMaxSize = 25;
            CloseButton(panel);
        }
    }
}
