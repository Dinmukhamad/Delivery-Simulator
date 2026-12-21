using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Сетевая часть главного сценария — порт LAN-ветки main.gd: меню, лобби, общая смена,
    /// чужие курьеры и транспорт, передача посылок и воздушный бой. Host считает всё через LanAuthority.
    /// </summary>
    public sealed partial class GameController
    {
        public readonly LanSession Lan = new LanSession();
        public readonly LanAuthority Authority = new LanAuthority();
        public readonly Dictionary<int, CourierController> RemotePlayers = new Dictionary<int, CourierController>();
        public readonly Dictionary<int, VehicleController> RemoteVehicles = new Dictionary<int, VehicleController>();

        // Последние данные от Host.
        public Dictionary<string, object> NetTeam = new Dictionary<string, object>();
        public Dictionary<string, object> NetHandoffs = new Dictionary<string, object>();
        public DistrictEventRules.Snapshot NetDistrictEvent;
        public DistrictEventRules.OrderView NetOrderEvent;
        public readonly List<Dictionary<string, object>> NetPlayers = new List<Dictionary<string, object>>();
        public readonly List<Dictionary<string, object>> NetLeaderboard = new List<Dictionary<string, object>>();
        public int NetAirKills;
        public int NetAirLosses;

        // Экран LAN-меню и лобби.
        public Dictionary<string, object> LobbyData = new Dictionary<string, object>();
        public string LanNotice = "";
        public string MenuNotice = "";
        public bool LanConnecting;

        readonly Dictionary<int, int> _generationFloor = new Dictionary<int, int>();
        bool _closingLan;
        bool _hasLanStarted;
        bool _lanDirty;
        bool _lanEventsBound;
        int _lastRevision = -1;
        float _lastPoseTime;
        float _snapshotTime;
        float _snapshotRemaining;
        float _snapshotOrderRemaining;
        int _lastShotId;
        int _soloShotId;
        public float HitFeedbackUntil;
        public bool HitFeedbackDestroyed;

        public bool LanActive { get { return Lan.IsActive; } }
        public bool LanHost { get { return Lan.IsHost; } }
        public bool TeamEnabled { get { return LanActive && Cfg.B(NetTeam, "enabled", false); } }
        int LocalOwner { get { return LanActive ? Lan.LocalId : 0; } }

        void BindLanEvents()
        {
            if (_lanEventsBound)
            {
                return;
            }
            _lanEventsBound = true;
            Lan.LobbyChanged += OnLanLobby;
            Lan.SessionStarted += OnLanStarted;
            Lan.RequestReceived += (peer, action, payload) =>
            {
                if (LanActive && LanHost)
                {
                    Authority.HandleRequest(peer, action, payload);
                }
            };
            Lan.StateReceived += OnLanState;
            Lan.EventReceived += OnLanEvent;
            Lan.PoseReceived += OnLanPose;
            Lan.PeerLeft += OnLanPeerLeft;
            Lan.Disconnected += OnLanDisconnected;
            Lan.MessageReceived += message =>
            {
                if (_closingLan)
                {
                    return;
                }
                if (State == "network_menu" || State == "connecting")
                {
                    LanNotice = message;
                }
                else
                {
                    Hud.Notify(message);
                }
            };
            Authority.Changed += () => _lanDirty = true;
            Authority.EventReady += (peer, data) =>
            {
                if (LanActive && LanHost)
                {
                    Lan.SendEvent(peer, data);
                }
            };
            Authority.PoseReady += (peer, pose) =>
            {
                if (LanActive && LanHost)
                {
                    Lan.PublishPose(peer, pose);
                }
            };
        }

        /// <summary>Сеть и рассылка снимков — в начале и в конце кадра.</summary>
        void PumpLan()
        {
            if (!LanActive)
            {
                return;
            }
            Lan.Tick();
            if (LanActive && LanHost)
            {
                Authority.Tick();
            }
            FlushLanState();
        }

        void FlushLanState()
        {
            if (!_lanDirty)
            {
                return;
            }
            _lanDirty = false;
            if (!LanActive || !LanHost || (Authority.Phase != "playing" && Authority.Phase != "results"))
            {
                return;
            }
            foreach (int peer in new List<int>(Lan.Members.Keys))
            {
                Lan.SendState(peer, Authority.SnapshotFor(peer));
            }
        }

        /// <summary>Кадр сетевой смены: поза 20 раз в секунду и локальный отсчёт часов между снимками.</summary>
        void UpdateLanFrame()
        {
            if ((State != "playing" && State != "paused") || Lan.Phase != "playing")
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (now - _lastPoseTime >= 0.05f)
            {
                _lastPoseTime = now;
                Lan.SendPose(NetworkPose());
            }
            float elapsed = now - _snapshotTime;
            ShiftRemaining = _snapshotRemaining < 0f ? -1f : Mathf.Max(0f, _snapshotRemaining - elapsed);
            if (ActiveOrder != null && ActiveOrder.IsExpress)
            {
                ActiveOrder.Remaining = Mathf.Max(0f, _snapshotOrderRemaining - elapsed);
            }
        }

        Dictionary<string, object> NetworkPose()
        {
            Dictionary<string, object> pose = Player.NetworkPose();
            pose["active_vehicle"] = ActiveVehicleName();
            pose["vehicle_generation"] = Player.IsRiding ? Player.RidingVehicle.Generation : 0;
            return pose;
        }

        // --- Меню и лобби -----------------------------------------------------------------------

        public void OpenLanMenu()
        {
            DismissCheats();
            DismissSettings();
            State = "network_menu";
            Modal = "";
            LanNotice = "";
            MenuNotice = "";
            LanConnecting = false;
            Player.SetControlsEnabled(false);
            Player.SetMouseCaptured(false);
        }

        public void HostLan(string playerName, string roomName, int maxPlayers, int shiftSeconds, string shiftMode)
        {
            if (LanActive)
            {
                return;
            }
            Profile.PlayerName = Profile.CleanName(playerName);
            SaveProfile();
            State = "connecting";
            LanConnecting = true;
            LanNotice = "Создание LAN-комнаты…";
            string error;
            if (!Lan.HostGame(Profile, roomName, maxPlayers, shiftSeconds, shiftMode, LevelStep, out error))
            {
                State = "network_menu";
                LanConnecting = false;
                LanNotice = "Не удалось создать комнату. Возможно, порт 7777 уже занят.";
            }
        }

        public void JoinLan(string playerName, string address)
        {
            if (LanActive)
            {
                return;
            }
            Profile.PlayerName = Profile.CleanName(playerName);
            SaveProfile();
            State = "connecting";
            LanConnecting = true;
            LanNotice = "Подключение к Host…";
            string error;
            if (!Lan.JoinGame(Profile, address, LevelStep, out error))
            {
                State = "network_menu";
                LanConnecting = false;
                LanNotice = error.Length > 0 ? error : "Проверьте IP-адрес Host и наличие активной комнаты.";
            }
        }

        public void SetLanReady(bool ready)
        {
            if (LanActive)
            {
                Lan.SetReady(ready);
            }
        }

        public void StartLanShift()
        {
            if (LanActive && LanHost)
            {
                Lan.StartGame();
            }
        }

        void OnLanLobby(Dictionary<string, object> data)
        {
            if (_closingLan || !LanActive)
            {
                return;
            }
            if (Cfg.S(data, "phase", "lobby") != "lobby")
            {
                return;
            }
            Authority.StopSession();
            DismissCheats();
            DismissSettings();
            LobbyData = data;
            LanConnecting = false;
            State = "lobby";
            Modal = "";
            ActiveOrder = null;
            Navigation.Clear();
            Orders.Clear();
            ClearNetworkViews();
            ClearVehicles();
            City.ClearObjective();
            Player.SetCarrying(false);
            Player.SetControlsEnabled(false);
            Player.SetMouseCaptured(false);
            ClearRemotePlayers();
        }

        void ClearNetworkViews()
        {
            NetTeam = new Dictionary<string, object>();
            NetHandoffs = new Dictionary<string, object>();
            NetDistrictEvent = null;
            NetOrderEvent = null;
            NetLeaderboard.Clear();
            NetAirKills = 0;
            NetAirLosses = 0;
        }

        void OnLanStarted(Dictionary<string, object> data)
        {
            if (_closingLan || !LanActive)
            {
                return;
            }
            DismissCheats();
            DismissSettings();
            _hasLanStarted = true;
            _lastRevision = -1;
            _lastPoseTime = Time.realtimeSinceStartup;
            _snapshotTime = _lastPoseTime;
            _snapshotRemaining = Cfg.F(data, "shift_seconds", 900f);
            ShiftRemaining = _snapshotRemaining;
            ActiveOrder = null;
            Navigation.Clear();
            Orders.Clear();
            ClearNetworkViews();
            ResetShiftStats();
            ClearVehicles();
            ClearRemotePlayers();
            City.ClearObjective();
            Player.SetCarrying(false);
            State = "playing";
            Modal = "";
            List<object> roster = Cfg.L(data, "players");
            for (int index = 0; index < roster.Count; index++)
            {
                var member = roster[index] as Dictionary<string, object>;
                if (member == null)
                {
                    continue;
                }
                int peer = NetCodec.Int(member, "id", 0);
                Vector3 spawn = City.SpawnPosition + new Vector3((index % 2) * 2f, 0f, Mathf.Floor(index / 2f) * 2f);
                string name = Cfg.S(member, "name", "Courier");
                Appearance appearance = NetCodec.ReadAppearance(Cfg.Get(member, "appearance"));
                if (peer == Lan.LocalId)
                {
                    Player.ResetAt(spawn);
                    Player.SetNetworkIdentity(name, index);
                    Player.ApplyAppearance(appearance);
                }
                else
                {
                    SpawnRemotePlayer(peer, name, spawn, index, appearance);
                }
            }
            Player.SetViewDirection(Mathf.PI);
            Player.SetControlsEnabled(true);
            Player.SetMouseCaptured(true);
            if (LanHost)
            {
                Authority.StartSession(data, roster, City, Balance, Cfg.S(data, "session_id", ""));
                FlushLanState();
            }
            UpdateHud();
            OpenOrders();
            Hud.Notify(Cfg.S(data, "shift_mode", "competitive") == "team"
                ? "Командная смена: выполняйте общий план. Tab — передать посылку другу рядом."
                : "Общие заказы: кто первым принял, тот и выполняет доставку.");
        }

        /// <summary>Host возвращает всех в лобби (порт _restart_shift в сетевом режиме).</summary>
        void RestartLanShift()
        {
            if (!LanHost)
            {
                Hud.Notify("Следующую смену запускает Host.");
                return;
            }
            foreach (int peer in new List<int>(Lan.Members.Keys))
            {
                Profile confirmed = Authority.GetProfile(peer);
                if (confirmed != null)
                {
                    Lan.UpdateMemberProfile(peer, NetCodec.Profile(confirmed));
                }
            }
            Authority.StopSession();
            Lan.ReturnToLobby();
        }

        // --- Снимок от Host -------------------------------------------------------------------------

        void OnLanState(Dictionary<string, object> data)
        {
            if (_closingLan || !LanActive || Cfg.S(data, "session_id", "") != Lan.SessionId)
            {
                return;
            }
            int revision = NetCodec.Int(data, "revision", -1);
            if (revision <= _lastRevision)
            {
                return;
            }
            bool hadSnapshot = _lastRevision >= 0;
            int previousDeliveries = Stats.Deliveries;
            int previousLevel = Profile.Level;
            var previousOwned = new List<string>(Profile.OwnedVehicles);
            int previousCosmetics = Profile.OwnedCosmetics.Count;
            _lastRevision = revision;
            Order prior = ActiveOrder;
            Dictionary<string, object> confirmed = Cfg.D(data, "profile");
            if (confirmed.Count > 0)
            {
                Profile incoming = NetCodec.ReadProfile(confirmed, LevelStep);
                incoming.Expansion = Profile.Expansion;
                string before = MiniJson.Serialize(NetCodec.Profile(Profile), false);
                string after = MiniJson.Serialize(NetCodec.Profile(incoming), false);
                if (before != after)
                {
                    // Имя игрока Host подтверждает из профиля; ник в меню не меняется молча.
                    Profile = incoming;
                    ApplyProfileAppearance();
                    if (!ProfileStore.Save(Profile))
                    {
                        Hud.Notify("Награда подтверждена, но файл профиля не удалось записать.");
                    }
                }
            }
            Dictionary<string, object> stats = Cfg.D(data, "shift_stats");
            Stats = new ShiftStats
            {
                Deliveries = NetCodec.Int(stats, "deliveries", 0),
                Money = NetCodec.Long(stats, "money", 0),
                Xp = NetCodec.Long(stats, "xp", 0),
                BestDelivery = NetCodec.Long(stats, "best_delivery", 0),
                TimeUsed = Cfg.F(stats, "time_used", 0f),
                EventDeliveries = NetCodec.Int(stats, "event_deliveries", 0),
                EventBonusMoney = NetCodec.Long(stats, "event_bonus_money", 0),
                TeamBonusMoney = NetCodec.Long(stats, "team_bonus_money", 0),
                TeamBonusXp = NetCodec.Long(stats, "team_bonus_xp", 0),
            };
            NetTeam = Cfg.D(data, "team");
            NetHandoffs = Cfg.D(data, "handoffs");
            NetDistrictEvent = NetCodec.ReadEvent(Cfg.Get(data, "district_event"));
            NetOrderEvent = NetCodec.ReadOrderEvent(Cfg.Get(data, "order_event"));
            Dictionary<string, object> air = Cfg.D(data, "air_combat");
            NetAirKills = NetCodec.Int(air, "kills", 0);
            NetAirLosses = NetCodec.Int(air, "losses", 0);
            Stats.AirKills = NetAirKills;
            Stats.AirLosses = NetAirLosses;
            Orders.Clear();
            foreach (object value in Cfg.L(data, "orders"))
            {
                Order order = NetCodec.ReadOrder(value);
                if (order != null)
                {
                    Orders.Add(order);
                }
            }
            ActiveOrder = NetCodec.ReadOrder(Cfg.Get(data, "active_order"));
            if (hadSnapshot)
            {
                PlayConfirmedLanAudio(prior, previousDeliveries, previousLevel, previousOwned);
                if (previousCosmetics < Profile.OwnedCosmetics.Count)
                {
                    Audio.Play("purchase");
                }
            }
            _snapshotTime = Time.realtimeSinceStartup;
            _snapshotRemaining = Cfg.F(data, "remaining", 900f);
            _snapshotOrderRemaining = ActiveOrder != null ? ActiveOrder.Remaining : 0f;
            ShiftRemaining = _snapshotRemaining;
            NetPlayers.Clear();
            foreach (object value in Cfg.L(data, "players"))
            {
                var entry = value as Dictionary<string, object>;
                if (entry != null)
                {
                    NetPlayers.Add(entry);
                }
            }
            NetLeaderboard.Clear();
            foreach (object value in Cfg.L(data, "leaderboard"))
            {
                var entry = value as Dictionary<string, object>;
                if (entry != null)
                {
                    NetLeaderboard.Add(entry);
                }
            }
            SyncRemoteRoster();
            SyncVehicles(Cfg.L(data, "vehicles"));
            bool carrying = ActiveOrder != null && ActiveOrder.PickedUp;
            Player.SetCarrying(carrying);
            bool changedOrder = (prior == null) != (ActiveOrder == null) || (prior != null && ActiveOrder != null && (prior.Id != ActiveOrder.Id || prior.State != ActiveOrder.State));
            if (changedOrder)
            {
                City.ClearObjective();
                if (ActiveOrder != null)
                {
                    City.SetObjective(TargetPosition(), carrying ? "Доставить: " + ActiveOrder.DeliveryName : "Забрать: " + ActiveOrder.PickupName, carrying ? GS.Hex("42c4b5") : GS.Hex("efb84e"));
                    if (prior == null && Modal == "orders")
                    {
                        CloseModal();
                    }
                }
            }
            UpdateHud();
            if (Cfg.S(data, "phase", "playing") == "results" && State != "results")
            {
                DismissSettings();
                DismissCheats();
                Lan.Phase = "results";
                State = "results";
                Modal = "";
                SetGameplayControls(false);
                Player.SetMouseCaptured(false);
                Stats.DistrictEvent = NetDistrictEvent;
                Stats.ExpansionLines = new List<string>();
            }
        }

        void PlayConfirmedLanAudio(Order prior, int previousDeliveries, int previousLevel, List<string> previousOwned)
        {
            bool same = ActiveOrder != null && prior != null && prior.Id == ActiveOrder.Id;
            if (ActiveOrder != null && ActiveOrder.State == "Accepted" && !same)
            {
                Audio.Play("order_accept");
            }
            else if (ActiveOrder != null && ActiveOrder.PickedUp && (!same || !prior.PickedUp))
            {
                Audio.Play("pickup");
            }
            if (Stats.Deliveries > previousDeliveries)
            {
                Audio.Play("delivery");
            }
            if (Profile.Level > previousLevel)
            {
                Audio.Play("level_up");
            }
            foreach (string owned in Profile.OwnedVehicles)
            {
                if (!previousOwned.Contains(owned))
                {
                    Audio.Play("purchase");
                    break;
                }
            }
        }

        // --- События от Host ------------------------------------------------------------------------

        void OnLanEvent(Dictionary<string, object> data)
        {
            if (_closingLan || !LanActive)
            {
                return;
            }
            if (data.ContainsKey("session_id") && Cfg.S(data, "session_id", "") != Lan.SessionId)
            {
                return;
            }
            string type = Cfg.S(data, "type", "notice");
            switch (type)
            {
                case "aircraft_shot":
                    DisplayAircraftShot(data);
                    return;
                case "aircraft_recovery":
                    {
                        int owner = LocalOwner;
                        int generation = NetCodec.Int(data, "generation", 0);
                        int floor;
                        _generationFloor.TryGetValue(owner, out floor);
                        if (generation < floor || (Vehicle != null && Vehicle.Generation > generation))
                        {
                            return;
                        }
                        _generationFloor[owner] = Mathf.Max(floor, generation);
                        RemoveVehicleFor(owner);
                        _fireArmed = false;
                        Vector3 position;
                        if (NetCodec.TryVec(Cfg.Get(data, "position"), out position))
                        {
                            Player.CorrectNetworkPosition(position);
                        }
                        Hud.Notify(Cfg.S(data, "message", "Самолёт сбит! Ваш курьер спасён у гаража."));
                        UpdateHud();
                    }
                    return;
                case "vehicle_state":
                case "correction":
                    {
                        var vehicle = Cfg.Get(data, "vehicle") as Dictionary<string, object>;
                        if (vehicle != null)
                        {
                            if (vehicle.Count == 0)
                            {
                                RemoveVehicleFor(LocalOwner);
                            }
                            else
                            {
                                UpsertVehicle(LocalOwner, vehicle, true);
                            }
                        }
                        Vector3 position;
                        if (NetCodec.TryVec(Cfg.Get(data, "position"), out position))
                        {
                            Player.CorrectNetworkPosition(position);
                        }
                    }
                    return;
                case "cheat_result":
                    if (Modal == "cheats")
                    {
                        Hud.SetCheatNotice(Cfg.S(data, "message", ""), !Cfg.B(data, "ok", false));
                    }
                    else
                    {
                        Hud.Notify(Cfg.S(data, "message", ""));
                    }
                    return;
                case "cosmetic_result":
                    if (Modal == "customization")
                    {
                        Hud.SetCustomizationNotice(Cfg.S(data, "message", ""), !Cfg.B(data, "ok", false));
                    }
                    else
                    {
                        Hud.Notify(Cfg.S(data, "message", ""));
                    }
                    return;
            }
            if (Cfg.Get(data, "message") is string)
            {
                Hud.Notify((string)data["message"]);
            }
        }

        // --- Чужие курьеры -----------------------------------------------------------------------------

        void SpawnRemotePlayer(int peer, string name, Vector3 position, int colorIndex, Appearance appearance)
        {
            if (peer <= 0 || peer == Lan.LocalId || RemotePlayers.ContainsKey(peer))
            {
                return;
            }
            CourierController avatar = CourierController.CreateRemote(position, name, colorIndex);
            avatar.ApplyAppearance(appearance ?? new Appearance());
            avatar.SetViewDirection(Mathf.PI);
            RemotePlayers[peer] = avatar;
        }

        void SyncRemoteRoster()
        {
            var present = new HashSet<int>();
            for (int index = 0; index < NetPlayers.Count; index++)
            {
                Dictionary<string, object> record = NetPlayers[index];
                int peer = NetCodec.Int(record, "id", 0);
                if (!Cfg.B(record, "connected", true) || peer == Lan.LocalId)
                {
                    continue;
                }
                present.Add(peer);
                SpawnRemotePlayer(peer, Cfg.S(record, "name", "Courier"), NetCodec.V(record, "position", City.SpawnPosition), index, NetCodec.ReadAppearance(Cfg.Get(record, "appearance")));
                CourierController avatar;
                if (RemotePlayers.TryGetValue(peer, out avatar))
                {
                    avatar.ApplyAppearance(NetCodec.ReadAppearance(Cfg.Get(record, "appearance")));
                    avatar.SetCarrying(Cfg.B(record, "carrying", false));
                }
            }
            foreach (int peer in new List<int>(RemotePlayers.Keys))
            {
                if (!present.Contains(peer))
                {
                    RemoveRemotePlayer(peer);
                }
            }
        }

        void OnLanPose(int peer, Dictionary<string, object> pose)
        {
            if (!LanActive || peer == Lan.LocalId || (State != "playing" && State != "paused") || !Lan.Members.ContainsKey(peer))
            {
                return;
            }
            if (!RemotePlayers.ContainsKey(peer))
            {
                SpawnRemotePlayer(peer, Lan.MemberName(peer), NetCodec.V(pose, "position", City.SpawnPosition), Lan.MemberIndex(peer), null);
            }
            CourierController avatar;
            if (!RemotePlayers.TryGetValue(peer, out avatar))
            {
                return;
            }
            var vehicleData = Cfg.Get(pose, "vehicle") as Dictionary<string, object>;
            int floor;
            _generationFloor.TryGetValue(peer, out floor);
            VehicleController existing;
            RemoteVehicles.TryGetValue(peer, out existing);
            if (vehicleData != null && vehicleData.Count > 0)
            {
                int generation = NetCodec.Int(vehicleData, "generation", 0);
                if (generation < floor || (existing != null && generation < existing.Generation))
                {
                    return;
                }
                UpsertVehicle(peer, vehicleData, false);
                if (RemoteVehicles.TryGetValue(peer, out existing))
                {
                    existing.ApplyNetworkState(vehicleData);
                }
            }
            else if (vehicleData != null && Cfg.S(pose, "active_vehicle", "walking") == "walking" && NetCodec.Int(pose, "vehicle_generation", 0) > 0)
            {
                int walking = NetCodec.Int(pose, "vehicle_generation", 0);
                if (walking < floor || (existing != null && existing.Generation > walking))
                {
                    return;
                }
                _generationFloor[peer] = Mathf.Max(floor, walking);
                RemoveVehicleFor(peer);
            }
            avatar.ApplyNetworkPose(pose);
        }

        void RemoveRemotePlayer(int peer)
        {
            RemoveVehicleFor(peer);
            CourierController avatar;
            if (!RemotePlayers.TryGetValue(peer, out avatar))
            {
                return;
            }
            RemotePlayers.Remove(peer);
            if (avatar != null)
            {
                Destroy(avatar.gameObject);
            }
        }

        void ClearRemotePlayers()
        {
            foreach (int peer in new List<int>(RemotePlayers.Keys))
            {
                RemoveRemotePlayer(peer);
            }
            NetPlayers.Clear();
        }

        void OnLanPeerLeft(int peer)
        {
            RemoveRemotePlayer(peer);
            if (LanActive && LanHost)
            {
                Authority.RemovePlayer(peer);
            }
        }

        // --- Транспорт в сети ------------------------------------------------------------------------

        VehicleController VehicleFor(int owner)
        {
            if (owner == LocalOwner)
            {
                return Vehicle;
            }
            VehicleController vehicle;
            return RemoteVehicles.TryGetValue(owner, out vehicle) ? vehicle : null;
        }

        /// <summary>Создать или обновить транспорт владельца по данным Host (порт _upsert_vehicle).</summary>
        void UpsertVehicle(int owner, Dictionary<string, object> data, bool forceTransform)
        {
            string type = Cfg.S(data, "type", "");
            VehicleDef definition;
            if (!VehicleDefs.TryGetValue(type, out definition))
            {
                return;
            }
            int generation = Mathf.Max(0, NetCodec.Int(data, "generation", 0));
            int floor;
            _generationFloor.TryGetValue(owner, out floor);
            if (generation < floor)
            {
                return;
            }
            bool local = owner == LocalOwner;
            VehicleController vehicle = VehicleFor(owner);
            if (vehicle != null)
            {
                if (generation < vehicle.Generation)
                {
                    return;
                }
                if (vehicle.Id != type)
                {
                    RemoveVehicleFor(owner);
                    vehicle = null;
                }
            }
            bool created = vehicle == null;
            Vector3 position = NetCodec.V(data, "position", City.SpawnPosition);
            float yaw = Cfg.F(data, "yaw", Mathf.PI);
            if (created)
            {
                vehicle = VehicleController.Create(definition, position, yaw, null, !local);
                vehicle.OwnerPeerId = owner;
                if (local)
                {
                    Vehicle = vehicle;
                    Vehicle.Impact += OnVehicleImpact;
                }
                else
                {
                    RemoteVehicles[owner] = vehicle;
                }
            }
            bool replaced = generation > vehicle.Generation;
            vehicle.Generation = generation;
            bool previousOccupied = vehicle.Occupied;
            bool occupied = Cfg.B(data, "occupied", false);
            var incoming = new Dictionary<string, object>(data);
            if (occupied && previousOccupied && !forceTransform && !created && !replaced)
            {
                incoming.Remove("position");
                incoming.Remove("yaw");
                incoming.Remove("velocity");
            }
            vehicle.ApplyNetworkState(incoming);
            vehicle.SetCombatHealth(NetCodec.Int(data, "health", AircraftCombat.MaxHealth));
            if (created || forceTransform || replaced || previousOccupied != occupied)
            {
                vehicle.ResetAt(position, yaw);
            }
            vehicle.SetOccupied(occupied);
            vehicle.SetNetworkIdentity(local ? Profile.PlayerName : Lan.MemberName(owner));
            Appearance appearance = data.ContainsKey("appearance") ? NetCodec.ReadAppearance(data["appearance"]) : (local ? Profile.Appearance : new Appearance());
            vehicle.ApplyAppearance(appearance);
            CourierController courier = local ? Player : (RemotePlayers.ContainsKey(owner) ? RemotePlayers[owner] : null);
            if (courier != null)
            {
                courier.SetRidingVehicle(occupied ? vehicle : null);
                vehicle.SetCarrying(courier.IsCarrying);
            }
            vehicle.SetControlsEnabled(local && occupied && State == "playing" && Modal.Length == 0);
        }

        void SyncVehicles(List<object> states)
        {
            var present = new HashSet<int>();
            foreach (object value in states)
            {
                var data = value as Dictionary<string, object>;
                if (data == null)
                {
                    continue;
                }
                int owner = NetCodec.Int(data, "owner_id", -1);
                if (owner < 0 || !Lan.Members.ContainsKey(owner))
                {
                    continue;
                }
                present.Add(owner);
                UpsertVehicle(owner, data, false);
            }
            if (Vehicle != null && !present.Contains(LocalOwner))
            {
                RemoveVehicleFor(LocalOwner);
            }
            foreach (int owner in new List<int>(RemoteVehicles.Keys))
            {
                if (!present.Contains(owner))
                {
                    RemoveVehicleFor(owner);
                }
            }
        }

        void RemoveVehicleFor(int owner)
        {
            if (owner == LocalOwner)
            {
                RemoveVehicle();
                return;
            }
            VehicleController vehicle;
            if (!RemoteVehicles.TryGetValue(owner, out vehicle))
            {
                return;
            }
            RemoteVehicles.Remove(owner);
            foreach (CourierController avatar in RemotePlayers.Values)
            {
                if (avatar != null && avatar.RidingVehicle == vehicle)
                {
                    avatar.SetRidingVehicle(null);
                }
            }
            if (vehicle != null)
            {
                Destroy(vehicle.gameObject);
            }
        }

        /// <summary>Чей транспорт рядом: свой в приоритете, иначе ближайший в радиусе 2,8 м (-1 — никого).</summary>
        int NearestVehicleOwner()
        {
            if (Vehicle != null && Vector3.Distance(Player.GamePosition, Vehicle.GamePosition) <= 2.8f)
            {
                return LocalOwner;
            }
            int nearest = -1;
            float distance = 2.8f;
            foreach (KeyValuePair<int, VehicleController> entry in RemoteVehicles)
            {
                if (entry.Value == null)
                {
                    continue;
                }
                float candidate = Vector3.Distance(Player.GamePosition, entry.Value.GamePosition);
                if (candidate <= distance)
                {
                    distance = candidate;
                    nearest = entry.Key;
                }
            }
            return nearest;
        }

        // --- Передача посылки ---------------------------------------------------------------------------

        /// <summary>Предложения с локальным отсчётом между снимками (порт _handoff_view).</summary>
        public void HandoffView(out List<Dictionary<string, object>> incoming, out Dictionary<string, object> outgoing)
        {
            incoming = new List<Dictionary<string, object>>();
            outgoing = new Dictionary<string, object>();
            if (!TeamEnabled)
            {
                return;
            }
            float elapsed = Mathf.Max(0f, Time.realtimeSinceStartup - _snapshotTime);
            foreach (object value in Cfg.L(NetHandoffs, "incoming"))
            {
                var offer = value as Dictionary<string, object>;
                if (offer == null)
                {
                    continue;
                }
                var copy = new Dictionary<string, object>(offer);
                float remaining = Mathf.Max(0f, Cfg.F(offer, "remaining", 0f) - elapsed);
                copy["remaining"] = (double)remaining;
                if (remaining > 0f)
                {
                    incoming.Add(copy);
                }
            }
            Dictionary<string, object> own = Cfg.D(NetHandoffs, "outgoing");
            if (own.Count > 0)
            {
                var copy = new Dictionary<string, object>(own);
                float remaining = Mathf.Max(0f, Cfg.F(own, "remaining", 0f) - elapsed);
                copy["remaining"] = (double)remaining;
                if (remaining > 0f)
                {
                    outgoing = copy;
                }
            }
        }

        public List<HandoffCandidate> HandoffCandidates()
        {
            var candidates = new List<HandoffCandidate>();
            if (!TeamEnabled || Player.IsRiding || ActiveOrder == null || !ActiveOrder.PickedUp)
            {
                return candidates;
            }
            foreach (Dictionary<string, object> member in NetPlayers)
            {
                int peer = NetCodec.Int(member, "id", 0);
                if (peer == Lan.LocalId || !Cfg.B(member, "connected", false) || Cfg.B(member, "has_order", true))
                {
                    continue;
                }
                if (Cfg.S(member, "active_vehicle", "walking") != "walking")
                {
                    continue;
                }
                CourierController avatar;
                Vector3 position = RemotePlayers.TryGetValue(peer, out avatar) && avatar != null ? avatar.GamePosition : NetCodec.V(member, "position", Vector3.positiveInfinity);
                if (GS.Finite(position) && Vector3.Distance(Player.GamePosition, position) <= 3.2f)
                {
                    candidates.Add(new HandoffCandidate { Id = peer, Name = Cfg.S(member, "name", "Курьер") });
                }
            }
            return candidates;
        }

        void RequestHandoff(string action, Dictionary<string, object> payload)
        {
            if (State != "playing" || !TeamEnabled)
            {
                return;
            }
            Lan.SendPose(NetworkPose());
            Lan.RequestAction(action, payload);
        }

        public void OfferHandoff(int target)
        {
            RequestHandoff("offer_handoff", new Dictionary<string, object> { { "target_id", target } });
        }

        public void AcceptHandoff(int sender, int offer)
        {
            RequestHandoff("accept_handoff", new Dictionary<string, object> { { "sender_id", sender }, { "offer_id", offer } });
        }

        public void DeclineHandoff(int sender, int offer)
        {
            RequestHandoff("decline_handoff", new Dictionary<string, object> { { "sender_id", sender }, { "offer_id", offer } });
        }

        public void CancelHandoff()
        {
            RequestHandoff("cancel_handoff", new Dictionary<string, object>());
        }

        // --- Воздушный бой ----------------------------------------------------------------------------------

        void DisplayAircraftShot(Dictionary<string, object> data)
        {
            if (State != "playing" && State != "paused")
            {
                return;
            }
            int shotId = NetCodec.Int(data, "shot_id", 0);
            if (shotId <= _lastShotId)
            {
                return;
            }
            int shooter = NetCodec.Int(data, "shooter_id", -1);
            if (LanActive && !Lan.Members.ContainsKey(shooter))
            {
                return;
            }
            VehicleController shooterVehicle = VehicleFor(shooter);
            if (shooterVehicle != null && NetCodec.Int(data, "shooter_generation", 0) != shooterVehicle.Generation)
            {
                return;
            }
            Vector3 from;
            Vector3 to;
            if (!NetCodec.TryVec(Cfg.Get(data, "from"), out from) || !NetCodec.TryVec(Cfg.Get(data, "to"), out to))
            {
                return;
            }
            _lastShotId = shotId;
            int target = NetCodec.Int(data, "hit_id", 0);
            bool destroyed = Cfg.B(data, "destroyed", false);
            Tracers.Show(from, to, target > 0, destroyed, NetCodec.V(data, "target_position", to));
            if (shooter == LocalOwner)
            {
                Audio.Play("aircraft_fire");
            }
            if (target <= 0)
            {
                return;
            }
            if (target == LocalOwner || shooter == LocalOwner)
            {
                Audio.Play("aircraft_hit");
            }
            VehicleController targetVehicle = VehicleFor(target);
            int targetGeneration = NetCodec.Int(data, "target_generation", 0);
            if (targetVehicle != null && targetGeneration == targetVehicle.Generation)
            {
                targetVehicle.SetCombatHealth(NetCodec.Int(data, "health", 0));
            }
            if (shooter == LocalOwner)
            {
                HitFeedbackDestroyed = destroyed;
                HitFeedbackUntil = Time.realtimeSinceStartup + (destroyed ? 1.4f : 0.55f);
            }
            if (destroyed)
            {
                int floor;
                _generationFloor.TryGetValue(target, out floor);
                _generationFloor[target] = Mathf.Max(floor, targetGeneration + 1);
                // Запоздавшее событие о старом самолёте не убирает уже поданный новый.
                targetVehicle = VehicleFor(target);
                if (targetVehicle == null || targetVehicle.Generation <= targetGeneration)
                {
                    RemoveVehicleFor(target);
                    if (target == LocalOwner)
                    {
                        _fireArmed = false;
                    }
                }
            }
        }

        // --- Выход ---------------------------------------------------------------------------------------

        public void LeaveLan()
        {
            if (_closingLan)
            {
                return;
            }
            _closingLan = true;
            RecordBestShift();
            Authority.StopSession();
            if (LanActive)
            {
                Lan.Leave();
            }
            FinishReturnToMenu();
            _closingLan = false;
        }

        void OnLanDisconnected(string reason)
        {
            if (_closingLan)
            {
                return;
            }
            bool wasInRoom = _hasLanStarted || State == "lobby" || State == "playing" || State == "paused" || State == "results";
            RecordBestShift();
            Authority.StopSession();
            FinishReturnToMenu();
            if (wasInRoom)
            {
                MenuNotice = reason.Length > 0 ? reason : "Host отключился.";
            }
            else
            {
                State = "network_menu";
                LanConnecting = false;
                LanNotice = reason;
            }
        }
    }
}
