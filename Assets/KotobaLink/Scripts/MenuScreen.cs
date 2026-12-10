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
            Control(Box(buttons, "Start", Vector2.zero, new Vector2(.25f, 1)), "시작",
                () => SceneManager.LoadScene("Game"), primary: true, fontSize: 34);
            Control(Box(buttons, "Online", new Vector2(.265f, .09f), new Vector2(.475f, .91f)), "온라인 대전", OnlinePanel, fontSize: 27);
            Control(Box(buttons, "Help", new Vector2(.49f, .09f), new Vector2(.66f, .91f)), "도움말", Help, fontSize: 27);
            Control(Box(buttons, "Word book", new Vector2(.675f, .09f), new Vector2(.845f, .91f)), "단어장",
                WordBookPanel, fontSize: 27);
            Control(Box(buttons, "Settings", new Vector2(.86f, .09f), new Vector2(1, .91f)), "설정", Settings, fontSize: 27);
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
            PaperLabel(panel, "Title", "알림", new Vector2(.13f, .77f), new Vector2(.87f, .94f), 43);
            PaperLabel(panel, "Message", message, new Vector2(.13f, .3f), new Vector2(.87f, .7f), 28);
            CloseButton(panel);
        }

        // Make a room, quick match, or join a friend's room by its code.
        private void OnlinePanel()
        {
            var panel = Panel("Online");
            PaperLabel(panel, "Title", "온라인 대전", new Vector2(.13f, .77f), new Vector2(.87f, .94f), 43);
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
            PaperLabel(panel, "Title", "대기실", new Vector2(.13f, .77f), new Vector2(.87f, .94f), 43);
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
            back.color = new Color(1, .98f, .93f, .75f);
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

        private void Help()
        {
            var panel = Panel("Help");
            PaperLabel(panel, "Title", "도움말", new Vector2(.13f, .77f), new Vector2(.87f, .94f), 43);
            var rules = PaperLabel(panel, "Rules",
                "거치대의 타일을 보드에 드래그하여 일본어 단어를 만드세요. 예를 들어 あき 또는 おか를 만들 수 있습니다.\n\n" +
                "타일을 누르면 탁음·반탁음·작은 글자를 고르는 창이 뜹니다. 단어를 길게 누르면 뜻을 볼 수 있습니다.\n\n" +
                "검사를 누르면 단어를 제출합니다. 거치대의 타일을 하나 이상 써야 하며, 낼 단어가 없으면 타일 뽑기로 차례를 넘기세요.\n\n" +
                "한 수 취소는 방금 한 조작만, 되돌리기는 이번 차례 전체를 되돌립니다. 정렬은 거치대를 あいう 순으로 정리합니다.\n\n" +
                "만든 단어는 뜻과 함께 단어장에 모입니다. 상대 난이도와 상대 수는 설정에서 바꿀 수 있습니다.\n\n" +
                "온라인 대전에서는 방 코드로 친구를 부르거나 빠른 매칭으로 2~4명이 함께 합니다. 차례마다 60초가 주어집니다.\n\n" +
                "거치대의 타일을 모두 쓰면 승리합니다.",
                new Vector2(.13f, .2f), new Vector2(.87f, .74f), 25, TextAnchor.MiddleLeft);
            rules.resizeTextForBestFit = true;
            rules.resizeTextMinSize = 15;
            rules.resizeTextMaxSize = 25;
            CloseButton(panel);
        }
    }
}
