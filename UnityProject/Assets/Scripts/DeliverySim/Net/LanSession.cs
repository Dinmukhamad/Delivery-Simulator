using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Комната LAN: лобби, готовность, старт, рассылка снимков и поз — порт lan_session.gd.
    /// Host — источник истины; клиенты присылают только запросы действий и свою позу.
    /// </summary>
    public sealed class LanSession
    {
        public const string GameVersion = GameController.NetworkVersion;
        public const int Port = 7777;
        public const int ServerId = LanTransport.ServerId;
        public const int ConnectTimeoutMs = 8000;
        public const int RejectDelayMs = 250;

        public event Action<Dictionary<string, object>> LobbyChanged;
        public event Action<Dictionary<string, object>> SessionStarted;
        public event Action<int, string, Dictionary<string, object>> RequestReceived;
        public event Action<Dictionary<string, object>> StateReceived;
        public event Action<Dictionary<string, object>> EventReceived;
        public event Action<int, Dictionary<string, object>> PoseReceived;
        public event Action<int> PeerLeft;
        public event Action<string> Disconnected;
        public event Action<string> MessageReceived;

        public string Role = "offline";
        public string Phase = "offline";
        public readonly SortedDictionary<int, Dictionary<string, object>> Members = new SortedDictionary<int, Dictionary<string, object>>();
        public int LocalId;
        public string SessionId = "";
        public readonly Dictionary<string, object> LobbyConfig = new Dictionary<string, object>();

        readonly LanTransport _transport = new LanTransport();
        Dictionary<string, object> _localProfile = new Dictionary<string, object>();
        long _connectingSince;
        int _lobbyEpoch;
        readonly Dictionary<int, long> _pending = new Dictionary<int, long>();
        readonly Dictionary<int, long> _rejections = new Dictionary<int, long>();
        bool _closing;
        int _levelStep = 150;

        public bool IsHost { get { return Role == "host"; } }
        public bool IsActive { get { return Role != "offline"; } }

        static long Now { get { return (long)(Time.realtimeSinceStartup * 1000.0); } }

        // --- Кадр --------------------------------------------------------------------------------

        public void Tick()
        {
            if (!IsActive)
            {
                return;
            }
            foreach (LanTransport.Packet packet in _transport.Poll())
            {
                if (!IsActive)
                {
                    break;
                }
                Handle(packet);
            }
            if (!IsActive)
            {
                return;
            }
            long now = Now;
            if (Role == "client" && Phase == "connecting" && now - _connectingSince >= ConnectTimeoutMs)
            {
                Leave("Время подключения истекло. Проверьте IP-адрес Host и TCP-порт 7777.");
                return;
            }
            if (!IsHost)
            {
                return;
            }
            foreach (int peer in new List<int>(_pending.Keys))
            {
                if (now - _pending[peer] >= ConnectTimeoutMs)
                {
                    RejectPeer(peer, "Регистрация не завершилась вовремя. Подключитесь снова.");
                }
            }
            foreach (int peer in new List<int>(_rejections.Keys))
            {
                if (now < _rejections[peer])
                {
                    continue;
                }
                _rejections.Remove(peer);
                _transport.DisconnectPeer(peer);
            }
        }

        // --- Команды ------------------------------------------------------------------------------

        public bool HostGame(Profile profile, string roomName, int maxPlayers, int shiftSeconds, string shiftMode, int levelStep, out string error)
        {
            ResetTransport();
            _levelStep = levelStep;
            if (!_transport.Host(Port, out error))
            {
                ResetTransport();
                return false;
            }
            Role = "host";
            Phase = "lobby";
            _lobbyEpoch = 1;
            LocalId = ServerId;
            _localProfile = SanitizeProfile(NetCodec.Profile(profile));
            Members[ServerId] = Member(ServerId, _localProfile, true);
            int duration = shiftSeconds == 0 ? -1 : shiftSeconds;
            if (duration != -1 && duration != 600 && duration != 900 && duration != 1200)
            {
                duration = 600;
            }
            LobbyConfig["room_name"] = CleanText(roomName, 40, "Courier room");
            LobbyConfig["host_ip"] = LocalAddress();
            LobbyConfig["max_players"] = Mathf.Clamp(maxPlayers, 1, 4);
            LobbyConfig["shift_seconds"] = duration;
            LobbyConfig["shift_mode"] = TeamShiftRules.NormalizeMode(shiftMode);
            LobbyConfig["team_goal_per_player"] = TeamShiftRules.LoadConfig().DeliveriesPerPlayer;
            BroadcastLobby();
            return true;
        }

        public bool JoinGame(Profile profile, string address, int levelStep, out string error)
        {
            ResetTransport();
            _levelStep = levelStep;
            error = "";
            string valid = NormalizeAddress(address);
            if (valid.Length == 0)
            {
                error = "Введите корректный IPv4-адрес Host, например 192.168.1.10.";
                return false;
            }
            _localProfile = SanitizeProfile(NetCodec.Profile(profile));
            Role = "client";
            Phase = "connecting";
            _connectingSince = Now;
            _transport.Join(valid, Port, ConnectTimeoutMs);
            if (LobbyChanged != null)
            {
                LobbyChanged(LobbyData(0));
            }
            return true;
        }

        public void SetReady(bool ready)
        {
            if (Phase != "lobby" || !Members.ContainsKey(LocalId))
            {
                return;
            }
            if (IsHost)
            {
                Members[ServerId]["ready"] = true;
                BroadcastLobby();
            }
            else if (Role == "client")
            {
                Send(ServerId, "ready", new Dictionary<string, object> { { "epoch", _lobbyEpoch }, { "ready", ready } });
            }
        }

        public void StartGame()
        {
            if (!IsHost || Phase != "lobby" || !CanStart())
            {
                return;
            }
            SessionId = string.Format("{0:x}-{1:x}", DateTime.UtcNow.Ticks, Rng.GlobalInt());
            Phase = "playing";
            foreach (int peer in new List<int>(_pending.Keys))
            {
                RejectPeer(peer, "Смена уже началась. Подключитесь, когда Host вернётся в лобби.");
            }
            Dictionary<string, object> data = StartData();
            foreach (int peer in Members.Keys)
            {
                if (peer != ServerId)
                {
                    Send(peer, "start", data);
                }
            }
            if (SessionStarted != null)
            {
                SessionStarted(MiniJson.ParseObject(MiniJson.Serialize(data, false)));
            }
        }

        public void ReturnToLobby()
        {
            if (!IsHost || (Phase != "playing" && Phase != "results"))
            {
                return;
            }
            Phase = "lobby";
            _lobbyEpoch++;
            SessionId = "";
            foreach (KeyValuePair<int, Dictionary<string, object>> member in Members)
            {
                member.Value["ready"] = member.Key == ServerId;
            }
            foreach (int peer in Members.Keys)
            {
                if (peer != ServerId)
                {
                    Send(peer, "return", LobbyData(peer));
                }
            }
            if (LobbyChanged != null)
            {
                LobbyChanged(LobbyData(ServerId));
            }
        }

        public void Leave(string reason = "")
        {
            if (!IsActive || _closing)
            {
                return;
            }
            ResetTransport();
            if (Disconnected != null)
            {
                Disconnected(reason.Length > 0 ? reason : "Вы покинули комнату.");
            }
        }

        public void RequestAction(string action, Dictionary<string, object> payload = null)
        {
            if (Phase != "playing" || !Members.ContainsKey(LocalId) || string.IsNullOrEmpty(action) || action.Length > 32)
            {
                return;
            }
            payload = payload ?? new Dictionary<string, object>();
            if (IsHost)
            {
                if (RequestReceived != null)
                {
                    RequestReceived(LocalId, action, payload);
                }
            }
            else if (Role == "client")
            {
                Send(ServerId, "action", new Dictionary<string, object> { { "session", SessionId }, { "action", action }, { "payload", payload } });
            }
        }

        public void SendPose(Dictionary<string, object> pose)
        {
            if (Phase != "playing" || !Members.ContainsKey(LocalId))
            {
                return;
            }
            if (IsHost)
            {
                if (RequestReceived != null)
                {
                    RequestReceived(LocalId, "pose", pose);
                }
            }
            else if (Role == "client")
            {
                Send(ServerId, "pose", new Dictionary<string, object> { { "session", SessionId }, { "pose", pose } });
            }
        }

        public void SendState(int peer, Dictionary<string, object> data)
        {
            if (!IsHost || !Members.ContainsKey(peer) || (Phase != "playing" && Phase != "results") || !MatchesSession(data))
            {
                return;
            }
            if (Cfg.S(data, "phase", "") == "results")
            {
                Phase = "results";
            }
            if (peer == ServerId)
            {
                if (StateReceived != null)
                {
                    StateReceived(data);
                }
            }
            else
            {
                Send(peer, "state", data);
            }
        }

        public void SendEvent(int peer, Dictionary<string, object> data)
        {
            if (!IsHost || !Members.ContainsKey(peer))
            {
                return;
            }
            if (peer == ServerId)
            {
                if (EventReceived != null)
                {
                    EventReceived(data);
                }
            }
            else
            {
                Send(peer, "event", data);
            }
        }

        public void PublishPose(int peer, Dictionary<string, object> pose)
        {
            if (!IsHost || Phase != "playing" || !Members.ContainsKey(peer))
            {
                return;
            }
            if (peer != ServerId && PoseReceived != null)
            {
                PoseReceived(peer, pose);
            }
            foreach (int recipient in Members.Keys)
            {
                if (recipient != ServerId && recipient != peer)
                {
                    Send(recipient, "pose", new Dictionary<string, object> { { "session", SessionId }, { "peer", peer }, { "pose", pose } });
                }
            }
        }

        public void UpdateMemberProfile(int peer, Dictionary<string, object> profile)
        {
            if (!IsHost || !Members.ContainsKey(peer))
            {
                return;
            }
            Dictionary<string, object> sanitized = SanitizeProfile(profile);
            Members[peer]["profile"] = sanitized;
            Members[peer]["appearance"] = sanitized["appearance"];
            Members[peer]["name"] = sanitized["player_name"];
            if (peer == ServerId)
            {
                _localProfile = sanitized;
            }
            BroadcastLobby();
        }

        public string MemberName(int peer)
        {
            Dictionary<string, object> member;
            return Members.TryGetValue(peer, out member) ? Cfg.S(member, "name", "Courier") : "Courier";
        }

        /// <summary>Номер цвета курьера: порядок в списке участников, как в Godot.</summary>
        public int MemberIndex(int peer)
        {
            int index = 0;
            foreach (int id in Members.Keys)
            {
                if (id == peer)
                {
                    return index;
                }
                index++;
            }
            return 0;
        }

        // --- Приём ---------------------------------------------------------------------------------

        void Handle(LanTransport.Packet packet)
        {
            switch (packet.Kind)
            {
                case LanTransport.Kind.Connected:
                    if (IsHost)
                    {
                        OnPeerConnected(packet.Peer);
                    }
                    else if (Role == "client" && Phase == "connecting")
                    {
                        Send(ServerId, "register", new Dictionary<string, object> { { "version", GameVersion }, { "profile", _localProfile } });
                    }
                    break;
                case LanTransport.Kind.ConnectFailed:
                    if (Role == "client")
                    {
                        Leave("Не удалось подключиться к Host. Проверьте IP-адрес и TCP-порт 7777.");
                    }
                    break;
                case LanTransport.Kind.Disconnected:
                    if (IsHost)
                    {
                        OnPeerDisconnected(packet.Peer);
                    }
                    else if (Role == "client")
                    {
                        Leave("Host отключился. Комната закрыта.");
                    }
                    break;
                case LanTransport.Kind.Message:
                    if (IsHost)
                    {
                        HandleClientMessage(packet.Peer, packet.Data);
                    }
                    else if (packet.Peer == ServerId)
                    {
                        HandleHostMessage(packet.Data);
                    }
                    break;
            }
        }

        void HandleClientMessage(int sender, Dictionary<string, object> message)
        {
            string type = Cfg.S(message, "t", "");
            Dictionary<string, object> data = Cfg.D(message, "d");
            switch (type)
            {
                case "register":
                    if (sender <= ServerId || !_pending.ContainsKey(sender) || _rejections.ContainsKey(sender))
                    {
                        return;
                    }
                    if (Cfg.S(data, "version", "") != GameVersion)
                    {
                        RejectPeer(sender, "Версии игры не совпадают.");
                        return;
                    }
                    if (Phase != "lobby")
                    {
                        RejectPeer(sender, "Смена уже началась. Подключитесь, когда Host вернётся в лобби.");
                        return;
                    }
                    if (Members.Count >= Cfg.I(LobbyConfig, "max_players", 4))
                    {
                        RejectPeer(sender, "Комната заполнена.");
                        return;
                    }
                    Members[sender] = Member(sender, SanitizeProfile(Cfg.D(data, "profile")), false);
                    _pending.Remove(sender);
                    BroadcastLobby();
                    break;
                case "ready":
                    if (!ApprovedRequest(sender) || Phase != "lobby" || NetCodec.Int(data, "epoch", -1) != _lobbyEpoch)
                    {
                        return;
                    }
                    Members[sender]["ready"] = Cfg.B(data, "ready", false);
                    BroadcastLobby();
                    break;
                case "action":
                    {
                        string action = Cfg.S(data, "action", "");
                        if (!ApprovedRequest(sender) || Phase != "playing" || Cfg.S(data, "session", "") != SessionId || action.Length == 0 || action.Length > 32)
                        {
                            return;
                        }
                        if (RequestReceived != null)
                        {
                            RequestReceived(sender, action, Cfg.D(data, "payload"));
                        }
                    }
                    break;
                case "pose":
                    if (!ApprovedRequest(sender) || Phase != "playing" || Cfg.S(data, "session", "") != SessionId)
                    {
                        return;
                    }
                    if (RequestReceived != null)
                    {
                        RequestReceived(sender, "pose", Cfg.D(data, "pose"));
                    }
                    break;
            }
        }

        void HandleHostMessage(Dictionary<string, object> message)
        {
            if (_closing)
            {
                return;
            }
            string type = Cfg.S(message, "t", "");
            Dictionary<string, object> data = Cfg.D(message, "d");
            switch (type)
            {
                case "lobby":
                    if (Phase != "offline")
                    {
                        ApplyLobby(data);
                    }
                    break;
                case "start":
                    {
                        if (Phase != "lobby" || !Members.ContainsKey(LocalId))
                        {
                            return;
                        }
                        SessionId = Cfg.S(data, "session_id", "");
                        if (SessionId.Length == 0)
                        {
                            return;
                        }
                        Phase = "playing";
                        data["shift_mode"] = TeamShiftRules.NormalizeMode(Cfg.Get(data, "shift_mode"));
                        LobbyConfig["shift_mode"] = data["shift_mode"];
                        if (SessionStarted != null)
                        {
                            SessionStarted(data);
                        }
                    }
                    break;
                case "return":
                    if (Phase != "playing" && Phase != "results")
                    {
                        return;
                    }
                    SessionId = "";
                    ApplyLobby(data);
                    break;
                case "state":
                    if ((Phase != "playing" && Phase != "results") || !MatchesSession(data))
                    {
                        return;
                    }
                    if (Cfg.S(data, "phase", "") == "results")
                    {
                        Phase = "results";
                    }
                    if (StateReceived != null)
                    {
                        StateReceived(data);
                    }
                    break;
                case "event":
                    if (Members.ContainsKey(LocalId) && EventReceived != null)
                    {
                        EventReceived(data);
                    }
                    break;
                case "pose":
                    {
                        int peer = NetCodec.Int(data, "peer", 0);
                        if (Phase != "playing" || Cfg.S(data, "session", "") != SessionId || peer == LocalId || !Members.ContainsKey(peer))
                        {
                            return;
                        }
                        if (PoseReceived != null)
                        {
                            PoseReceived(peer, Cfg.D(data, "pose"));
                        }
                    }
                    break;
                case "reject":
                    Leave(Cfg.S(data, "reason", "Host отклонил подключение."));
                    break;
            }
        }

        void OnPeerConnected(int peer)
        {
            if (_closing || peer <= ServerId)
            {
                return;
            }
            _pending[peer] = Now;
            if (Phase != "lobby")
            {
                RejectPeer(peer, "Смена уже началась. Подключитесь, когда Host вернётся в лобби.");
            }
            else if (Members.Count >= Cfg.I(LobbyConfig, "max_players", 4))
            {
                RejectPeer(peer, "Комната заполнена.");
            }
        }

        void OnPeerDisconnected(int peer)
        {
            if (_closing)
            {
                return;
            }
            _pending.Remove(peer);
            _rejections.Remove(peer);
            if (!Members.ContainsKey(peer))
            {
                return;
            }
            Members.Remove(peer);
            if (PeerLeft != null)
            {
                PeerLeft(peer);
            }
            BroadcastLobby();
        }

        // --- Внутреннее ----------------------------------------------------------------------------

        void Send(int peer, string type, Dictionary<string, object> data)
        {
            _transport.Send(peer, new Dictionary<string, object> { { "t", type }, { "d", data } });
        }

        bool ApprovedRequest(int sender)
        {
            return IsHost && sender > ServerId && Members.ContainsKey(sender) && !_rejections.ContainsKey(sender);
        }

        bool MatchesSession(Dictionary<string, object> data)
        {
            return !data.ContainsKey("session_id") || Cfg.S(data, "session_id", "") == SessionId;
        }

        void RejectPeer(int peer, string reason)
        {
            if (!IsHost || _rejections.ContainsKey(peer))
            {
                return;
            }
            _pending.Remove(peer);
            Send(peer, "reject", new Dictionary<string, object> { { "reason", reason } });
            _rejections[peer] = Now + RejectDelayMs;
        }

        public bool CanStart()
        {
            if (!IsHost || Phase != "lobby" || Members.Count == 0)
            {
                return false;
            }
            foreach (Dictionary<string, object> member in Members.Values)
            {
                if (!Cfg.B(member, "ready", false))
                {
                    return false;
                }
            }
            return true;
        }

        List<object> Roster()
        {
            var result = new List<object>();
            foreach (Dictionary<string, object> member in Members.Values)
            {
                result.Add(new Dictionary<string, object>(member));
            }
            return result;
        }

        Dictionary<string, object> LobbyData(int recipient)
        {
            var data = new Dictionary<string, object>(LobbyConfig);
            data["players"] = Roster();
            data["local_id"] = recipient;
            data["can_start"] = CanStart();
            data["phase"] = Phase;
            data["session_id"] = SessionId;
            data["lobby_epoch"] = _lobbyEpoch;
            return data;
        }

        Dictionary<string, object> StartData()
        {
            var data = new Dictionary<string, object>(LobbyConfig);
            data["session_id"] = SessionId;
            data["players"] = Roster();
            data["phase"] = "playing";
            return data;
        }

        void BroadcastLobby()
        {
            if (!IsHost)
            {
                return;
            }
            foreach (int peer in Members.Keys)
            {
                if (peer != ServerId)
                {
                    Send(peer, "lobby", LobbyData(peer));
                }
            }
            if (LobbyChanged != null)
            {
                LobbyChanged(LobbyData(ServerId));
            }
        }

        void ApplyLobby(Dictionary<string, object> data)
        {
            var approved = new SortedDictionary<int, Dictionary<string, object>>();
            foreach (object entry in Cfg.L(data, "players"))
            {
                var member = entry as Dictionary<string, object>;
                if (member != null)
                {
                    approved[NetCodec.Int(member, "id", 0)] = member;
                }
            }
            // Клиент узнаёт свой номер из поля local_id: Host присылает лобби каждому отдельно.
            int local = NetCodec.Int(data, "local_id", 0);
            if (Role == "client" && LocalId == 0 && local > ServerId)
            {
                LocalId = local;
            }
            if (!approved.ContainsKey(LocalId))
            {
                return;
            }
            var departed = new List<int>();
            foreach (int peer in Members.Keys)
            {
                if (!approved.ContainsKey(peer))
                {
                    departed.Add(peer);
                }
            }
            Members.Clear();
            foreach (KeyValuePair<int, Dictionary<string, object>> member in approved)
            {
                Members[member.Key] = member.Value;
            }
            foreach (string key in new[] { "room_name", "host_ip", "max_players", "shift_seconds", "team_goal_per_player" })
            {
                object value = Cfg.Get(data, key);
                if (value != null)
                {
                    LobbyConfig[key] = value;
                }
            }
            LobbyConfig["shift_mode"] = TeamShiftRules.NormalizeMode(Cfg.Get(data, "shift_mode"));
            Phase = Cfg.S(data, "phase", "lobby");
            SessionId = Cfg.S(data, "session_id", "");
            _lobbyEpoch = NetCodec.Int(data, "lobby_epoch", _lobbyEpoch);
            foreach (int peer in departed)
            {
                if (PeerLeft != null)
                {
                    PeerLeft(peer);
                }
            }
            if (LobbyChanged != null)
            {
                LobbyChanged(data);
            }
        }

        void ResetTransport()
        {
            _closing = true;
            Role = "offline";
            Phase = "offline";
            LocalId = 0;
            SessionId = "";
            Members.Clear();
            LobbyConfig.Clear();
            _pending.Clear();
            _rejections.Clear();
            _localProfile = new Dictionary<string, object>();
            _connectingSince = 0;
            _lobbyEpoch = 0;
            _transport.Close();
            _closing = false;
        }

        Dictionary<string, object> Member(int peer, Dictionary<string, object> profile, bool ready)
        {
            return new Dictionary<string, object>
            {
                { "id", peer }, { "name", profile["player_name"] }, { "profile", profile }, { "ready", ready },
                { "appearance", profile["appearance"] },
            };
        }

        Dictionary<string, object> SanitizeProfile(Dictionary<string, object> source)
        {
            Profile parsed = NetCodec.ReadProfile(source, _levelStep);
            parsed.PlayerName = CleanText(parsed.PlayerName, 32, "Courier");
            return NetCodec.Profile(parsed);
        }

        public static string CleanText(string value, int limit, string fallback)
        {
            value = value ?? "";
            var clean = new System.Text.StringBuilder();
            int scan = Math.Min(value.Length, limit * 4);
            for (int index = 0; index < scan; index++)
            {
                char code = value[index];
                if (code >= 32 && code != 127)
                {
                    clean.Append(code);
                }
                else if (clean.Length == 0 || clean[clean.Length - 1] != ' ')
                {
                    clean.Append(' ');
                }
            }
            string result = clean.ToString().Trim();
            if (result.Length > limit)
            {
                result = result.Substring(0, limit);
            }
            return result.Length == 0 ? fallback : result;
        }

        public static string NormalizeAddress(string address)
        {
            string clean = (address ?? "").Trim();
            if (clean.ToLowerInvariant() == "localhost")
            {
                return "127.0.0.1";
            }
            string[] octets = clean.Split('.');
            if (octets.Length != 4)
            {
                return "";
            }
            var normalized = new string[4];
            for (int index = 0; index < 4; index++)
            {
                string octet = octets[index];
                if (octet.Length == 0 || octet.Length > 3)
                {
                    return "";
                }
                foreach (char code in octet)
                {
                    if (code < '0' || code > '9')
                    {
                        return "";
                    }
                }
                int value = int.Parse(octet);
                if (value > 255)
                {
                    return "";
                }
                normalized[index] = value.ToString();
            }
            string result = string.Join(".", normalized);
            return result == "0.0.0.0" || result == "255.255.255.255" ? "" : result;
        }

        public static string LocalAddress()
        {
            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }
                    foreach (UnicastIPAddressInformation info in adapter.GetIPProperties().UnicastAddresses)
                    {
                        if (info.Address.AddressFamily != AddressFamily.InterNetwork)
                        {
                            continue;
                        }
                        string valid = NormalizeAddress(info.Address.ToString());
                        if (valid.Length > 0 && !valid.StartsWith("127.") && !valid.StartsWith("169.254."))
                        {
                            return valid;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            try
            {
                foreach (IPAddress address in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    if (address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }
                    string valid = NormalizeAddress(address.ToString());
                    if (valid.Length > 0 && !valid.StartsWith("127.") && !valid.StartsWith("169.254."))
                    {
                        return valid;
                    }
                }
            }
            catch (Exception)
            {
            }
            return "127.0.0.1";
        }
    }
}
