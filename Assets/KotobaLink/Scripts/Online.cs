using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KotobaLink
{
    /// <summary>
    /// Online play: a Relay session from Unity Multiplayer Services carries Netcode messages, and the host's device
    /// keeps the real <see cref="Match"/> and decides every turn. Lives across scenes; <see cref="Instance"/> is null offline.
    /// </summary>
    public sealed class Online : MonoBehaviour
    {
        public enum Entry { Create, Code, Quick }

        [Serializable]
        public sealed class Submission
        {
            public bool Draw;
            public PlacedTile[] Board;
        }

        [Serializable]
        private sealed class Lobby
        {
            public string[] Names;
        }

        [Serializable]
        private sealed class Preview
        {
            public int Seat;
            public PlacedTile[] Board;
        }

        public const int MaxPlayers = 4;
        public const float TurnSeconds = 60;
        private const string Channel = "kotoba";
        // Message kinds, the first character of every message.
        private const char Hello = 'H', LobbyList = 'L', Start = 'S', State = 'G', Move = 'M', Error = 'E', Placing = 'P';
        private const ulong Gone = ulong.MaxValue;

        public static Online Instance { get; private set; }

        private ISession session;
        private NetworkManager network;
        private readonly List<(ulong client, string name)> players = new();
        private ulong[] seatClients = Array.Empty<ulong>();
        private string nickname;
        private bool closing;

        public bool IsHost => network != null && network.IsServer;
        public string Code => session?.Code;
        public bool Playing { get; private set; }
        /// <summary>Names in seat order: the host first, then players in the order they joined.</summary>
        public IReadOnlyList<string> Names { get; private set; } = Array.Empty<string>();
        /// <summary>This device's seat once a game has started.</summary>
        public int Seat { get; private set; } = -1;
        /// <summary>The newest state from the host, kept for a game screen that is still loading.</summary>
        public MatchState LatestState { get; private set; }

        public event Action LobbyChanged;
        public event Action<MatchState> StateReceived;
        public event Action<string> ErrorReceived;
        /// <summary>Host only: a seat sent its turn.</summary>
        public event Action<int, Submission> SubmissionReceived;
        /// <summary>The board as the seat whose turn it is is arranging it right now, before it is submitted.</summary>
        public event Action<int, PlacedTile[]> PreviewReceived;
        /// <summary>Host only: a seat's player disconnected during the game.</summary>
        public event Action<int> SeatLeft;
        /// <summary>The connection ended; the message says why.</summary>
        public event Action<string> Closed;

        public static string Nickname
        {
            get
            {
                var name = PlayerPrefs.GetString("nickname", "");
                if (name.Length == 0)
                {
                    name = "플레이어" + UnityEngine.Random.Range(100, 1000);
                    PlayerPrefs.SetString("nickname", name);
                }
                return name;
            }
            set
            {
                PlayerPrefs.SetString("nickname", value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>Signs in, then creates, joins by code or quick-joins a room. Throws with a message to show on failure.</summary>
        public static async Task<Online> Connect(Entry entry, string code, string name)
        {
            Instance?.Close(null);
            var online = new GameObject("Online").AddComponent<Online>();
            try
            {
                await online.Open(entry, code, name);
                return online;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                online.Close(null);
                throw new InvalidOperationException(Explain(error), error);
            }
        }

        private static string Explain(Exception error) => error switch
        {
            SessionException { Error: SessionError.SessionNotFound or SessionError.SessionDeleted } => "그 코드의 방을 찾을 수 없습니다.",
            SessionException => "방에 들어갈 수 없습니다. 가득 찼거나 이미 게임이 시작된 방일 수 있습니다.",
            RequestFailedException => "온라인 서비스에 연결할 수 없습니다. 인터넷 연결과 Unity 프로젝트 연결을 확인해 주세요.",
            _ => "연결하지 못했습니다. 잠시 후 다시 시도해 주세요."
        };

        private void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private async Task Open(Entry entry, string code, string name)
        {
            nickname = string.IsNullOrWhiteSpace(name) ? Nickname : name.Trim();
            await SignIn();
            CreateNetwork();
            var options = new SessionOptions { MaxPlayers = MaxPlayers }.WithRelayNetwork();
            session = entry switch
            {
                Entry.Create => await MultiplayerService.Instance.CreateSessionAsync(options),
                Entry.Code => await MultiplayerService.Instance.JoinSessionByCodeAsync(code.Trim().ToUpperInvariant()),
                _ => await MultiplayerService.Instance.MatchmakeSessionAsync(
                    new QuickJoinOptions { CreateSession = true, Timeout = TimeSpan.FromSeconds(4) }, options)
            };
            session.RemovedFromSession += () => Close("방에서 나가게 되었습니다.");
            session.Deleted += () => Close("방이 사라졌습니다.");
            if (IsHost)
            {
                players.Add((network.LocalClientId, nickname));
                SendLobby();
            }
            else if (network.IsConnectedClient)
                SendHello();
        }

        private static async Task SignIn()
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                var options = new InitializationOptions();
#if UNITY_EDITOR
                // Editor windows used for multiplayer testing would otherwise share one account and see each other as one player.
                options.SetProfile("editor" + UnityEngine.Random.Range(0, 1000000));
#endif
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        // Built in code so no scene needs a NetworkManager. Scenes are loaded by each device itself, not by Netcode.
        private void CreateNetwork()
        {
            // Netcode requires its NetworkManager on a root object, so it lives beside this one, not under it.
            var host = new GameObject("Network");
            DontDestroyOnLoad(host);
            host.SetActive(false);
            network = host.AddComponent<NetworkManager>();
            var transport = host.AddComponent<UnityTransport>();
            network.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                EnableSceneManagement = false,
                ConnectionApproval = false
            };
            network.OnServerStarted += Listen;
            network.OnClientStarted += Listen;
            network.OnClientConnectedCallback += Connected;
            network.OnClientDisconnectCallback += Disconnected;
            network.OnTransportFailure += () => Close("네트워크 연결이 끊겼습니다.");
            host.SetActive(true);
        }

        private void Listen() => network.CustomMessagingManager.RegisterNamedMessageHandler(Channel, Receive);

        private void Connected(ulong client)
        {
            if (!IsHost && client == network.LocalClientId)
                SendHello();
        }

        private void Disconnected(ulong client)
        {
            if (closing)
                return;
            if (!IsHost)
            {
                if (client == network.LocalClientId || client == NetworkManager.ServerClientId)
                    Close("방장과의 연결이 끊겼습니다.");
                return;
            }
            if (Playing)
            {
                var seat = Array.IndexOf(seatClients, client);
                if (seat >= 0)
                {
                    seatClients[seat] = Gone;
                    SeatLeft?.Invoke(seat);
                }
                return;
            }
            players.RemoveAll(player => player.client == client);
            SendLobby();
        }

        private void SendHello() => SendToHost(Hello, nickname);

        private void Receive(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out string message);
            if (string.IsNullOrEmpty(message))
                return;
            var body = message.Substring(1);
            switch (message[0])
            {
                case Hello when IsHost && !Playing:
                    if (players.All(player => player.client != sender) && players.Count < MaxPlayers)
                        players.Add((sender, body.Length > 12 ? body.Substring(0, 12) : body));
                    SendLobby();
                    break;
                case LobbyList when !IsHost:
                    Names = JsonUtility.FromJson<Lobby>(body).Names;
                    LobbyChanged?.Invoke();
                    break;
                case Start when !IsHost:
                    Seat = int.Parse(body);
                    Playing = true;
                    SceneManager.LoadScene("Game");
                    break;
                case State when !IsHost:
                    LatestState = JsonUtility.FromJson<MatchState>(body);
                    StateReceived?.Invoke(LatestState);
                    break;
                case Error when !IsHost:
                    ErrorReceived?.Invoke(body);
                    break;
                case Placing when IsHost && Playing:
                    var placing = Array.IndexOf(seatClients, sender);
                    if (placing > 0)
                    {
                        var preview = JsonUtility.FromJson<Preview>(body);
                        preview.Seat = placing;
                        PreviewReceived?.Invoke(placing, preview.Board);
                        SendPreviewToGuests(preview, sender);
                    }
                    break;
                case Placing when !IsHost:
                    var shown = JsonUtility.FromJson<Preview>(body);
                    PreviewReceived?.Invoke(shown.Seat, shown.Board);
                    break;
                case Move when IsHost && Playing:
                    var seat = Array.IndexOf(seatClients, sender);
                    if (seat > 0)
                        SubmissionReceived?.Invoke(seat, JsonUtility.FromJson<Submission>(body));
                    break;
            }
        }

        private void SendLobby()
        {
            Names = players.Select(player => player.name).ToArray();
            Broadcast(LobbyList, JsonUtility.ToJson(new Lobby { Names = Names.ToArray() }));
            LobbyChanged?.Invoke();
        }

        /// <summary>Host only: locks the room, gives every player a seat and opens the game on every device.</summary>
        public async void StartGame()
        {
            if (!IsHost || Playing || players.Count < 2)
                return;
            Playing = true;
            Seat = 0;
            seatClients = players.Select(player => player.client).ToArray();
            Names = players.Select(player => player.name).ToArray();
            for (var seat = 1; seat < seatClients.Length; seat++)
                Send(seatClients[seat], Start, seat.ToString());
            SceneManager.LoadScene("Game");
            try
            {
                var host = session.AsHost();
                host.IsLocked = true;
                await host.SavePropertiesAsync();
            }
            catch (Exception error)
            {
                // Only quick join is affected: a newcomer would be refused by the host anyway.
                Debug.LogWarning("Could not lock the session: " + error.Message);
            }
        }

        /// <summary>Host only: sends every seat its own view of the match.</summary>
        public void SendStates(Match match, float timeLeft)
        {
            for (var seat = 1; seat < seatClients.Length; seat++)
            {
                if (match.Seats[seat].Kind != Match.SeatKind.Remote || seatClients[seat] == Gone)
                    continue;
                var state = match.Capture(seat);
                state.TimeLeft = timeLeft;
                Send(seatClients[seat], State, JsonUtility.ToJson(state));
            }
        }

        /// <summary>Shows this device's board, as arranged so far this turn, to everyone else.</summary>
        public void SendPreview(PlacedTile[] board)
        {
            var preview = new Preview { Seat = Seat, Board = board };
            if (IsHost)
                SendPreviewToGuests(preview, network.LocalClientId);
            else
                SendToHost(Placing, JsonUtility.ToJson(preview));
        }

        private void SendPreviewToGuests(Preview preview, ulong from)
        {
            var body = JsonUtility.ToJson(preview);
            for (var seat = 1; seat < seatClients.Length; seat++)
                if (seatClients[seat] != Gone && seatClients[seat] != from)
                    Send(seatClients[seat], Placing, body);
        }

        /// <summary>Host only: tells one seat why its turn was refused.</summary>
        public void SendError(int seat, string message)
        {
            if (seatClients[seat] != Gone)
                Send(seatClients[seat], Error, message);
        }

        /// <summary>Guest only: sends this device's turn to the host.</summary>
        public void Submit(Submission submission) => SendToHost(Move, JsonUtility.ToJson(submission));

        private void SendToHost(char kind, string body) => Send(NetworkManager.ServerClientId, kind, body);

        private void Broadcast(char kind, string body)
        {
            foreach (var (client, _) in players)
                if (client != network.LocalClientId)
                    Send(client, kind, body);
        }

        private void Send(ulong client, char kind, string body)
        {
            if (network == null || network.CustomMessagingManager == null)
                return;
            var message = kind + body;
            using var writer = new FastBufferWriter(FastBufferWriter.GetWriteSize(message) + 16, Allocator.Temp);
            writer.WriteValueSafe(message);
            network.CustomMessagingManager.SendNamedMessage(Channel, client, writer, NetworkDelivery.ReliableFragmentedSequenced);
        }

        /// <summary>Leaves the room and shuts the connection down. A message is passed on to <see cref="Closed"/>.</summary>
        public async void Close(string message)
        {
            if (closing)
                return;
            closing = true;
            if (Instance == this)
                Instance = null;
            if (message != null)
                Closed?.Invoke(message);
            // Leaving the session first lets it stop its own network; shutting Netcode down first breaks the leave.
            var leaving = session;
            session = null;
            if (leaving != null)
            {
                try
                {
                    await leaving.LeaveAsync();
                }
                catch (Exception error)
                {
                    Debug.LogWarning("Leaving the session failed: " + error.Message);
                }
            }
            if (network != null)
            {
                if (network.IsListening)
                    network.Shutdown();
                Destroy(network.gameObject);
            }
            if (this)
                Destroy(gameObject);
        }

        private void OnApplicationQuit() => Close(null);
    }
}
