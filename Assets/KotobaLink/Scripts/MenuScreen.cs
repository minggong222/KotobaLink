using System;
using System.Collections.Generic;
using System.Linq;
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
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
            BoardScreen.Lesson = false;
            Background("MenuLandscapeHD", .6f);
            // Petals from the plum tree, behind the title and buttons.
            var petals = Box(Root, "Petals", Vector2.zero, Vector2.one);
            petals.SetSiblingIndex(Safe.GetSiblingIndex());
            Petals.Create(petals, Media.Sprite("Petal"), 16);
            // Pinned to the left edge and the vertical centre, so wide and tall screens only add space around it.
            var left = new Vector2(0, .5f);
            var title = Pin(Safe, "Title lockup", left, left, new Vector2(218, -101), new Vector2(1040, 196));
            // The game's seal, the same stamp that marks the result of a match.
            Seal(title, '言', new Vector2(0, .805f), new Vector2(31, 0), 60, -4);
            var mark = Pin(title, "Japanese wordmark", new Vector2(0, .68f), new Vector2(.67f, .93f), new Vector2(76, 0), Vector2.zero);
            Label(mark, "ことばリンク", 35, Vermilion, TextAnchor.MiddleLeft).fontStyle = FontStyle.Bold;
            var wordmark = DisplayLabel(Box(title, "Title", new Vector2(0, .18f), new Vector2(1, .76f)),
                "Kotoba Link", 113, DarkInk, TextAnchor.MiddleLeft);
            wordmark.resizeTextForBestFit = true;
            wordmark.resizeTextMinSize = 65;
            wordmark.resizeTextMaxSize = 113;

            var buttons = Pin(Safe, "Main menu", left, left, new Vector2(218, -225), new Vector2(1246, -130));
            Control(Box(buttons, "Start", Vector2.zero, new Vector2(.2f, 1)), "시작",
                () => SceneManager.LoadScene("Game"), primary: true, fontSize: 34);
            Control(Box(buttons, "Learn", new Vector2(.212f, .09f), new Vector2(.386f, .91f)), "첫걸음",
                () => SceneManager.LoadScene("Learn"), fontSize: 27);
#if UNITY_WEBGL
            // No online play in a browser: the three small buttons move up beside 첫걸음.
            Control(Box(buttons, "Help", new Vector2(.398f, .09f), new Vector2(.528f, .91f)), "도움말", Help, fontSize: 27);
            Control(Box(buttons, "Word book", new Vector2(.54f, .09f), new Vector2(.671f, .91f)), "단어장",
                WordBookPanel, fontSize: 27);
            Control(Box(buttons, "Settings", new Vector2(.683f, .09f), new Vector2(.814f, .91f)), "설정", Settings, fontSize: 27);
#else
            Control(Box(buttons, "Online", new Vector2(.398f, .09f), new Vector2(.572f, .91f)), "온라인 대전", OnlinePanel, fontSize: 27);
            Control(Box(buttons, "Help", new Vector2(.584f, .09f), new Vector2(.714f, .91f)), "도움말", Help, fontSize: 27);
            Control(Box(buttons, "Word book", new Vector2(.726f, .09f), new Vector2(.857f, .91f)), "단어장",
                WordBookPanel, fontSize: 27);
            Control(Box(buttons, "Settings", new Vector2(.869f, .09f), new Vector2(1, .91f)), "설정", Settings, fontSize: 27);
#endif
            // Something new every day, so it says how today stands.
            var due = MyWords.Due.Count;
            var today = DailyWords.Done ? $"오늘의 단어 완료, {DailyWords.Streak}일 연속" : $"오늘의 단어 {DailyWords.Count}개";
            Control(Pin(Safe, "Daily", left, left, new Vector2(218, -322), new Vector2(634, -242)), due > 0 ? $"{today}, 복습 {due}개" : today, () =>
            {
                LearnScreen.OpenDaily = true;
                SceneManager.LoadScene("Learn");
            }, fontSize: 25);
            // Back from an online game whose connection ended: say why.
            if (pendingNotice != null)
            {
                Notice(pendingNotice);
                pendingNotice = null;
            }
        }

        private static string pendingNotice;
        private RectTransform roomPanel;
        private Text roomPlayers;
        private Button roomStart;

        /// <summary>Shown on the next main menu, e.g. when a game ends because the connection dropped.</summary>
        public static void NoticeOnReturn(string message) => pendingNotice = message;

        private void Notice(string message)
        {
            var panel = Panel("Notice");
            PanelTitle(panel, "알림");
            PaperLabel(panel, "Message", message, new Vector2(.13f, .3f), new Vector2(.87f, .7f), 28);
            CloseButton(panel);
        }

        // Make a room, quick match, or join a friend's room by its code.
        private void OnlinePanel()
        {
            var panel = Panel("Online");
            PanelTitle(panel, "온라인 대전");
            PaperLabel(panel, "Name title", "이름", new Vector2(.14f, .62f), new Vector2(.3f, .71f), 27, TextAnchor.MiddleLeft);
            var name = Field(panel, "Name", Online.Nickname, "이름", new Vector2(.3f, .615f), new Vector2(.86f, .715f));
            name.characterLimit = 12;
            var status = PaperLabel(panel, "Status", "2~4명이 함께 할 수 있습니다. 차례마다 60초가 주어집니다.",
                new Vector2(.1f, .165f), new Vector2(.9f, .245f), 22);
            var buttons = new List<Button>();

            async void Go(Online.Entry entry, string code)
            {
                if (entry == Online.Entry.Code && string.IsNullOrWhiteSpace(code))
                {
                    status.text = "방 코드를 입력해 주세요.";
                    return;
                }
                Online.Nickname = string.IsNullOrWhiteSpace(name.text) ? Online.Nickname : name.text.Trim();
                buttons.ForEach(button => button.interactable = false);
                status.text = entry == Online.Entry.Quick ? "상대를 찾는 중…" : "연결하는 중…";
                try
                {
                    var online = await Online.Connect(entry, code, Online.Nickname);
                    if (!this)
                    {
                        online.Close(null);
                        return;
                    }
                    Destroy(panel.parent.gameObject);
                    RoomPanel(online);
                }
                catch (Exception error)
                {
                    if (!this)
                        return;
                    status.text = error.Message;
                    buttons.ForEach(button => button.interactable = true);
                }
            }

            buttons.Add(Control(Box(panel, "Create", new Vector2(.14f, .46f), new Vector2(.49f, .575f)), "방 만들기",
                () => Go(Online.Entry.Create, null), primary: true, fontSize: 25));
            buttons.Add(Control(Box(panel, "Quick", new Vector2(.51f, .46f), new Vector2(.86f, .575f)), "빠른 매칭",
                () => Go(Online.Entry.Quick, null), fontSize: 25));
            var code = Field(panel, "Code", "", "방 코드", new Vector2(.14f, .3f), new Vector2(.6f, .41f));
            code.characterLimit = 10;
            buttons.Add(Control(Box(panel, "Join", new Vector2(.62f, .295f), new Vector2(.86f, .415f)), "입장",
                () => Go(Online.Entry.Code, code.text), fontSize: 25));
            CloseButton(panel);
        }

        private void RoomPanel(Online online)
        {
            var panel = Panel("Room");
            roomPanel = panel;
            PanelTitle(panel, "대기실");
            var code = PaperLabel(panel, "Code", "방 코드  " + (online.Code ?? "-"), new Vector2(.12f, .65f), new Vector2(.88f, .74f), 34);
            code.fontStyle = FontStyle.Bold;
            roomPlayers = PaperLabel(panel, "Players", "", new Vector2(.2f, .3f), new Vector2(.8f, .63f), 28);
            roomPlayers.lineSpacing = 1.15f;
            PaperLabel(panel, "Guide", online.IsHost ? "2명 이상 모이면 시작할 수 있습니다." : "방장이 시작하기를 기다리는 중…",
                new Vector2(.1f, .2f), new Vector2(.9f, .28f), 22);
            if (online.IsHost)
                roomStart = Control(Box(panel, "Start", new Vector2(.2f, .05f), new Vector2(.48f, .16f)), "시작",
                    online.StartGame, primary: true, fontSize: 27);
            Control(Box(panel, "Leave", online.IsHost ? new Vector2(.52f, .05f) : new Vector2(.36f, .05f),
                online.IsHost ? new Vector2(.8f, .16f) : new Vector2(.64f, .16f)), "나가기", () =>
            {
                online.Close(null);
                CloseRoom();
            }, fontSize: 25);
            online.LobbyChanged += ShowPlayers;
            online.Closed += RoomClosed;
            ShowPlayers();
        }

        private void ShowPlayers()
        {
            var online = Online.Instance;
            if (online == null || roomPlayers == null)
                return;
            roomPlayers.text = string.Join("\n", online.Names.Select((name, i) => i == 0 ? name + "  (방장)" : name)) +
                $"\n<size=22>{online.Names.Count} / {Online.MaxPlayers}</size>";
            if (roomStart)
                roomStart.interactable = online.Names.Count >= 2;
        }

        private void RoomClosed(string message)
        {
            CloseRoom();
            Notice(message);
        }

        private void CloseRoom()
        {
            if (roomPanel)
                Destroy(roomPanel.parent.gameObject);
            roomPanel = null;
            roomPlayers = null;
            roomStart = null;
        }

        // A plain text box on the paper panel.
        private InputField Field(RectTransform panel, string name, string value, string placeholder, Vector2 min, Vector2 max)
        {
            var rect = Box(panel, name, min, max);
            var back = Image(rect, raycast: true);
            // Opaque, or its own outline shows through and greys the box.
            back.color = new Color(1, .985f, .94f);
            var outline = rect.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color32(157, 119, 66, 200);
            outline.effectDistance = new Vector2(1.5f, -1.5f);
            var text = Label(Inset(rect, "Text", 16, 4), value, 27, DarkInk, TextAnchor.MiddleLeft);
            text.supportRichText = false;
            var hint = Label(Inset(rect, "Placeholder", 16, 4), placeholder, 27, new Color(DarkInk.r, DarkInk.g, DarkInk.b, .4f),
                TextAnchor.MiddleLeft);
            var field = rect.gameObject.AddComponent<InputField>();
            field.textComponent = text;
            field.placeholder = hint;
            field.targetGraphic = back;
            field.text = value;
            return field;
        }

        private void OnDestroy()
        {
            var online = Online.Instance;
            if (online == null)
                return;
            online.LobbyChanged -= ShowPlayers;
            online.Closed -= RoomClosed;
        }

        // One row per thing the player does. Tiles stand for what is done to tiles, plaques for the button of that name.
        private void Help()
        {
            var panel = Panel("Help");
            PanelTitle(panel, "도움말");
            var y = .695f;
            void Row(string sign, bool tiles, string title, string text)
            {
                if (tiles)
                    for (var i = 0; i < sign.Length; i++)
                    {
                        var tile = Fixed(panel, "Tile " + sign[i], new Vector2(.185f, y), new Vector2(.5f, .5f),
                            new Vector2((i - (sign.Length - 1) / 2f) * 52, 0), new Vector2(50, 50));
                        Image(tile, Media.Sprite("UiTile"));
                        var kana = Label(Box(tile, "Kana", new Vector2(.06f, .17f), new Vector2(.94f, .95f)), sign[i].ToString(), 28, PaperText);
                        kana.fontStyle = FontStyle.Bold;
                        kana.verticalOverflow = VerticalWrapMode.Overflow;
                    }
                else
                {
                    var plaque = Fixed(panel, "Plaque " + sign, new Vector2(.185f, y), new Vector2(.5f, .5f), Vector2.zero, new Vector2(112, 50));
                    Skin(plaque, sign == "검사" ? "UiButtonShu" : "UiButtonKuro", 5.2f);
                    Label(Box(plaque, "Caption", new Vector2(0, .1f), new Vector2(1, .96f)), sign, 19, Ivory).fontStyle = FontStyle.Bold;
                }
                var heading = PaperLabel(panel, title, title, new Vector2(.275f, y - .001f), new Vector2(.9f, y + .045f), 23, TextAnchor.MiddleLeft);
                heading.fontStyle = FontStyle.Bold;
                heading.verticalOverflow = VerticalWrapMode.Overflow;
                PaperLabel(panel, title + " text", text, new Vector2(.275f, y - .042f), new Vector2(.93f, y + .002f), 19, TextAnchor.MiddleLeft)
                    .color = PaperFaint;
                y -= .09f;
            }

            Row("첫걸음", false, "처음이라면", "메뉴의 첫걸음에서 글자와 쉬운 단어부터 익히세요. 한글 발음은 설정에서 켭니다.");
            Row("あき", true, "단어 만들기", "거치대의 타일을 판으로 끌어 옆으로 이으세요. 모두 쓰면 승리합니다.");
            Row("はぱ", true, "글자 바꾸기", "타일을 누르면 탁음, 반탁음, 작은 글자를 고를 수 있습니다.");
            Row("いみ", true, "뜻 보기", "판의 단어를 길게 누르세요. 만든 단어는 단어장에도 모입니다.");
            Row("검사", false, "단어 내기", "타일을 하나 이상 써서 냅니다. 낼 단어가 없으면 타일을 뽑으세요.");
            Row("되돌리기", false, "다시 놓기", "이번 차례에 놓은 타일을 모두 거둡니다. 한 수 취소는 하나만 거둡니다.");
            Control(Box(panel, "Back", new Vector2(.28f, .055f), new Vector2(.49f, .15f)), "닫기",
                () => Destroy(panel.parent.gameObject));
            Control(Box(panel, "Credits", new Vector2(.51f, .055f), new Vector2(.72f, .15f)), "자료 출처", Credits);
        }

        // JMdict's licence asks for this notice inside the app.
        private void Credits()
        {
            var panel = Panel("Credits");
            PanelTitle(panel, "자료 출처");
            PaperLabel(panel, "Dictionary title", "일본어 단어", new Vector2(.13f, .665f), new Vector2(.87f, .725f), 24, TextAnchor.MiddleLeft)
                .fontStyle = FontStyle.Bold;
            PaperLabel(panel, "Dictionary", "단어는 JMdict에서 가져왔고, 한국어 뜻은 JMdict의 영어 뜻을 옮겨 만들었습니다. " +
                "단어와 뜻은 CC BY-SA 4.0 라이선스를 따릅니다.\n" +
                "This app uses the JMdict dictionary files. These files are the property of the Electronic Dictionary Research and " +
                "Development Group, and are used in conformance with the Group's licence (CC BY-SA 4.0).",
                new Vector2(.13f, .42f), new Vector2(.87f, .665f), 19, TextAnchor.UpperLeft).lineSpacing = 1.05f;
            Control(Box(panel, "JMdict", new Vector2(.13f, .33f), new Vector2(.37f, .41f)), "JMdict 보기",
                () => Application.OpenURL("https://www.edrdg.org/jmdict/j_jmdict.html"), fontSize: 20);
            Control(Box(panel, "Licence", new Vector2(.385f, .33f), new Vector2(.625f, .41f)), "라이선스 보기",
                () => Application.OpenURL("https://creativecommons.org/licenses/by-sa/4.0/"), fontSize: 20);
            PaperLabel(panel, "Font title", "글꼴", new Vector2(.13f, .245f), new Vector2(.25f, .305f), 24, TextAnchor.MiddleLeft)
                .fontStyle = FontStyle.Bold;
            PaperLabel(panel, "Fonts", "Noto Sans CJK JP, Noto Serif (SIL Open Font License 1.1)", new Vector2(.13f, .195f), new Vector2(.87f, .25f), 19,
                TextAnchor.MiddleLeft);
            CloseButton(panel);
        }
    }
}
