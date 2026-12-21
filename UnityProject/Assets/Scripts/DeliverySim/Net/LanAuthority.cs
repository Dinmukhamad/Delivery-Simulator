using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Логика общей смены на стороне Host — порт lan_authority.gd.
    /// Host один считает заказы, награды, транспорт, передачу посылок и попадания.
    /// Клиент присылает только запрос действия и свою позу; Host проверяет каждую позу.
    /// </summary>
    public sealed class LanAuthority
    {
        public const int AvailableOrderCount = 6;
        public const int ExpressRequiredLevel = 3;
        public const int MaxProfileValue = 1000000000;
        public const int MaxPeerId = int.MaxValue;
        public const float InteractionDistance = 3.2f;
        public const float MaxMoveSpeed = 10.5f;
        public const float InitialMoveCredit = 2f;
        public const float MaxMoveCredit = 2.5f;
        public const int ClockBroadcastMsec = 500;
        public const int PoseBroadcastMsec = 50;
        public const float VehicleEnterDistance = 2.8f;
        public const float VehicleExitSpeed = 1.5f;
        public const float MaxFlightAltitude = 60f;
        public const float FlightVerticalExitSpeed = 0.75f;
        public const float FlightInitialVerticalCredit = 0.65f;
        public const float FlightInitialTurnCredit = 0.25f;
        public const int ImpactHistoryMsec = 250;
        public const float CheatRequestBurst = 6f;
        public const float CheatRequestsPerSecond = 3f;

        public sealed class VehicleState
        {
            public int OwnerId;
            public string Type = "bicycle";
            public int Generation;
            public Vector3 Position;
            public float Yaw = Mathf.PI;
            public bool Occupied;
            public Vector3 Velocity;
            public bool Grounded = true;
            public bool Carrying;
            public Appearance Appearance = new Appearance();
            public int Health = AircraftCombat.MaxHealth;
            public int MaxHealth = AircraftCombat.MaxHealth;

            public Dictionary<string, object> ToDict()
            {
                var result = new Dictionary<string, object>
                {
                    { "owner_id", OwnerId }, { "type", Type }, { "generation", Generation }, { "position", NetCodec.Vec(Position) },
                    { "yaw", (double)Yaw }, { "occupied", Occupied }, { "velocity", NetCodec.Vec(Velocity) }, { "grounded", Grounded },
                    { "carrying", Carrying }, { "appearance", NetCodec.Appearance(Appearance) },
                };
                if (Type == "airplane")
                {
                    result["health"] = Health;
                    result["max_health"] = MaxHealth;
                }
                return result;
            }
        }

        public sealed class Record
        {
            public int Id;
            public string Name = "Courier";
            public Profile Profile = new Profile();
            public Order ActiveOrder;
            public ShiftStats Stats = new ShiftStats();
            public bool Connected = true;
            public Vector3 Position;
            public float Yaw = Mathf.PI;
            public Vector3 Velocity;
            public bool Grounded = true;
            public bool Carrying;
            public int AirKills;
            public int AirLosses;
            public Vector3 RecoveryPosition;
            public VehicleState Vehicle;
            public float VehicleSpeed;
            public int VehicleGeneration;
            public float MoveCredit = InitialMoveCredit;
            public long PoseTickMsec;
            public float FlightAscentCredit = FlightInitialVerticalCredit;
            public float FlightDescentCredit = FlightInitialVerticalCredit;
            public float FlightTurnCredit = FlightInitialTurnCredit;
            public long PoseEmitMsec;
            public Vector3 DisplacementVelocity;
            public long ImpactPoseMsec;
        }

        sealed class HandoffOffer
        {
            public int OfferId;
            public int SenderId;
            public int TargetId;
            public int OrderId;
            public long DeadlineMsec;
        }

        sealed class CheatBudget
        {
            public float Tokens = CheatRequestBurst;
            public long UpdatedMsec;
            public long DeniedMsec = -1000;
        }

        public event Action Changed;
        public event Action<int, Dictionary<string, object>> EventReady;
        public event Action<int, Dictionary<string, object>> PoseReady;

        public readonly SortedDictionary<int, Record> Records = new SortedDictionary<int, Record>();
        public string Phase = "offline";
        public string SessionId = "";
        public int Revision;
        public readonly List<Order> Orders = new List<Order>();
        public int NextOrderId = 1;

        CityWorld _world;
        Dictionary<string, object> _balance = new Dictionary<string, object>();
        CityOrderRules.Config _cityOrderConfig;
        DistrictEventRules.Config _eventConfig;
        string _eventPhase = "ended";
        string _eventId = "";
        int _eventDelivered;
        int _eventBonusMoney;
        long _startedAtMsec;
        long _deadlineMsec = -1;
        float _shiftSeconds = -1f;
        long _lastBroadcastMsec;
        Dictionary<string, VehicleDef> _vehicleDefinitions = new Dictionary<string, VehicleDef>();
        TeamShiftRules.Config _teamConfig = new TeamShiftRules.Config();
        bool _teamEnabled;
        int _teamTarget;
        int _teamDelivered;
        bool _teamCompleted;
        readonly HashSet<int> _teamAwarded = new HashSet<int>();
        readonly Dictionary<int, HandoffOffer> _handoffOffers = new Dictionary<int, HandoffOffer>();
        int _nextOfferId = 1;
        readonly Dictionary<int, CheatBudget> _cheatBudgets = new Dictionary<int, CheatBudget>();
        readonly Dictionary<int, long> _aircraftLastFireMsec = new Dictionary<int, long>();
        int _nextAircraftShotId = 1;

        public static long Now { get { return (long)(Time.realtimeSinceStartup * 1000.0); } }

        int LevelStep { get { return Mathf.Max(1, Cfg.I(_balance, "level_xp_step", 150)); } }

        // --- Начало и конец смены --------------------------------------------------------------

        public void StartSession(Dictionary<string, object> config, List<object> roster, CityWorld world, Dictionary<string, object> balance, string newSessionId)
        {
            _world = world;
            _balance = balance != null ? new Dictionary<string, object>(balance) : new Dictionary<string, object>();
            _cityOrderConfig = CityOrderRules.LoadConfig();
            _eventConfig = DistrictEventRules.LoadConfig();
            _eventPhase = "waiting";
            _eventId = "lunch_rush:1";
            _eventDelivered = 0;
            _eventBonusMoney = 0;
            _vehicleDefinitions = VehicleCatalog.Definitions;
            _teamConfig = TeamShiftRules.LoadConfig();
            _teamEnabled = TeamShiftRules.NormalizeMode(Cfg.Get(config, "shift_mode")) == "team";
            _teamTarget = 0;
            _teamDelivered = 0;
            _teamCompleted = false;
            _teamAwarded.Clear();
            _handoffOffers.Clear();
            _nextOfferId = 1;
            _cheatBudgets.Clear();
            _aircraftLastFireMsec.Clear();
            _nextAircraftShotId = 1;
            SessionId = newSessionId;
            Phase = "playing";
            Records.Clear();
            Orders.Clear();
            NextOrderId = 1;
            _startedAtMsec = Now;
            _lastBroadcastMsec = _startedAtMsec;
            _shiftSeconds = Mathf.Min(86400f, Cfg.F(config, "shift_seconds", 600f));
            _deadlineMsec = _shiftSeconds > 0f ? _startedAtMsec + (long)(_shiftSeconds * 1000f) : -1;
            Vector3 spawn = world != null ? world.SpawnPosition : new Vector3(-23f, 0.15f, 4f);
            int spawnIndex = 0;
            foreach (object value in roster)
            {
                var member = value as Dictionary<string, object>;
                if (member == null)
                {
                    continue;
                }
                int peer = NetCodec.Int(member, "id", 0);
                if (peer <= 0 || Records.ContainsKey(peer))
                {
                    continue;
                }
                string displayName = LanSession.CleanText(Cfg.S(member, "name", "Courier"), 32, "Courier");
                Profile profile = NetCodec.ReadProfile(Cfg.D(member, "profile"), LevelStep);
                profile.PlayerName = displayName;
                int row = spawnIndex / 2;
                Vector3 position = spawn + new Vector3((spawnIndex % 2) * 2f, 0f, row * 2f);
                Records[peer] = new Record
                {
                    Id = peer, Name = displayName, Profile = profile, Position = position, RecoveryPosition = position,
                    PoseTickMsec = _startedAtMsec, PoseEmitMsec = _startedAtMsec - PoseBroadcastMsec, ImpactPoseMsec = _startedAtMsec,
                };
                spawnIndex++;
            }
            _teamTarget = _teamEnabled ? Records.Count * _teamConfig.DeliveriesPerPlayer : 0;
            foreach (Record record in Records.Values)
            {
                string selected = record.Profile.SelectedVehicle;
                VehicleDef definition = Definition(selected);
                if (OwnsVehicle(record, selected) && definition != null && record.Profile.Level >= definition.RequiredLevel)
                {
                    SpawnRecordVehicle(record.Id, selected, false);
                }
            }
            FillOrders(true, Now);
            MarkChanged();
        }

        public void HandleRequest(int peer, string action, Dictionary<string, object> payload)
        {
            Record record;
            if (Phase != "playing" || !Records.TryGetValue(peer, out record) || !record.Connected)
            {
                return;
            }
            payload = payload ?? new Dictionary<string, object>();
            AdvanceClock(Now);
            if (Phase != "playing")
            {
                return;
            }
            switch (action)
            {
                case "accept": AcceptOrder(peer, payload); break;
                case "interact": Interact(peer); break;
                case "abandon": AbandonOrder(peer); break;
                case "pose": AcceptPose(peer, payload); break;
                case "cheat_code": CheatRequest(peer, payload); break;
                case "cosmetic_buy": CosmeticRequest(peer, payload, true); break;
                case "cosmetic_select": CosmeticRequest(peer, payload, false); break;
                case "vehicle_buy": BuyVehicle(peer, payload); break;
                case "vehicle_spawn": SpawnVehicle(peer, payload); break;
                case "vehicle_toggle": ToggleVehicle(peer, payload); break;
                case "aircraft_fire": AircraftFire(peer, payload); break;
                case "offer_handoff": OfferHandoff(peer, payload); break;
                case "accept_handoff": AcceptHandoff(peer, payload); break;
                case "decline_handoff": DeclineHandoff(peer, payload); break;
                case "cancel_handoff": CancelHandoff(peer); break;
            }
        }

        public void RemovePlayer(int peer)
        {
            Record record;
            if (!Records.TryGetValue(peer, out record) || !record.Connected)
            {
                return;
            }
            ClearHandoffsFor(peer);
            _cheatBudgets.Remove(peer);
            _aircraftLastFireMsec.Remove(peer);
            record.Connected = false;
            record.ActiveOrder = null;
            record.Carrying = false;
            record.Velocity = Vector3.zero;
            record.Vehicle = null;
            ResetImpactHistory(record);
            record.Stats.TimeUsed = ElapsedSeconds(Now);
            if (Phase == "playing")
            {
                for (int index = Orders.Count - 1; index >= 0; index--)
                {
                    if ((Orders[index].IsExpress && !ExpressUnlocked()) || (Orders[index].IsFragile && !FragileUnlocked()))
                    {
                        Orders.RemoveAt(index);
                    }
                }
                FillOrders(false, Now);
            }
            MarkChanged();
        }

        public void StopSession()
        {
            if (Phase == "offline")
            {
                return;
            }
            Phase = "offline";
            _eventPhase = "ended";
            _handoffOffers.Clear();
            foreach (Record record in Records.Values)
            {
                record.ActiveOrder = null;
                record.Carrying = false;
                record.Velocity = Vector3.zero;
                ParkVehicle(record);
                RecordBestShift(record);
            }
            Orders.Clear();
            MarkChanged();
        }

        public Profile GetProfile(int peer)
        {
            Record record;
            return Records.TryGetValue(peer, out record) ? record.Profile : null;
        }

        // --- Снимок для одного игрока -------------------------------------------------------------

        public Dictionary<string, object> SnapshotFor(int peer)
        {
            long now = Now;
            Record record;
            Records.TryGetValue(peer, out record);
            float elapsed = ElapsedSeconds(now);
            bool running = Phase == "playing";
            Dictionary<string, object> active = new Dictionary<string, object>();
            if (record != null && record.ActiveOrder != null)
            {
                Order copy = record.ActiveOrder.Clone();
                copy.Remaining = OrderRemaining(copy, now);
                DistrictEventRules.PublishOrderFields(copy, elapsed, running, _eventConfig);
                active = NetCodec.Order(copy);
            }
            var stats = new Dictionary<string, object>();
            if (record != null)
            {
                ShiftStats source = record.Stats;
                float timeUsed = running && record.Connected ? elapsed : source.TimeUsed;
                stats = StatsDict(source, timeUsed);
            }
            var visible = new List<object>();
            int level = record != null ? record.Profile.Level : 1;
            foreach (Order order in Orders)
            {
                Order copy = order.Clone();
                copy.Locked = level < OrderRequiredLevel(order);
                DistrictEventRules.PublishOrderFields(copy, elapsed, running, _eventConfig);
                visible.Add(NetCodec.Order(copy));
            }
            return new Dictionary<string, object>
            {
                { "session_id", SessionId }, { "revision", Revision }, { "phase", Phase },
                { "remaining", (double)RemainingSeconds(now) }, { "orders", visible },
                { "active_order", active }, { "profile", record != null ? NetCodec.Profile(record.Profile) : new Dictionary<string, object>() },
                { "shift_stats", stats }, { "players", PublicPlayers() }, { "vehicles", PublicVehicles() }, { "leaderboard", Leaderboard() },
                { "team", TeamSnapshot(peer) }, { "handoffs", HandoffSnapshot(peer, now) },
                { "district_event", NetCodec.Event(EventSnapshot(now)) },
                { "air_combat", new Dictionary<string, object> { { "kills", record != null ? record.AirKills : 0 }, { "losses", record != null ? record.AirLosses : 0 } } },
                { "order_event", NetCodec.OrderEvent(record != null ? DistrictEventRules.View(record.ActiveOrder, elapsed, running, _eventConfig) : null) },
            };
        }

        static Dictionary<string, object> StatsDict(ShiftStats stats, float timeUsed)
        {
            return new Dictionary<string, object>
            {
                { "deliveries", stats.Deliveries }, { "money", stats.Money }, { "xp", stats.Xp }, { "best_delivery", stats.BestDelivery },
                { "time_used", (double)timeUsed }, { "team_bonus_money", stats.TeamBonusMoney }, { "team_bonus_xp", stats.TeamBonusXp },
                { "event_deliveries", stats.EventDeliveries }, { "event_bonus_money", stats.EventBonusMoney },
            };
        }

        // --- Часы ------------------------------------------------------------------------------------

        public void Tick()
        {
            if (Phase != "playing")
            {
                return;
            }
            long now = Now;
            bool clockChanged = AdvanceClock(now);
            if (Phase == "playing" && !clockChanged && now - _lastBroadcastMsec >= ClockBroadcastMsec)
            {
                MarkChanged();
            }
        }

        bool AdvanceClock(long now)
        {
            if (Phase != "playing")
            {
                return false;
            }
            if (_deadlineMsec >= 0 && now >= _deadlineMsec)
            {
                FinishShift(now);
                return true;
            }
            bool expired = AdvanceDistrictEvent(now);
            expired = CleanupHandoffs(now) || expired;
            foreach (Record record in Records.Values)
            {
                if (record.ActiveOrder == null || !record.ActiveOrder.IsExpress)
                {
                    continue;
                }
                if (OrderRemaining(record.ActiveOrder, now) <= 0f)
                {
                    ClearHandoffsFor(record.Id);
                    record.ActiveOrder = null;
                    record.Carrying = false;
                    if (record.Vehicle != null)
                    {
                        record.Vehicle.Carrying = false;
                    }
                    Notice(record.Id, "Время экспресс-заказа вышло. Возьмите новый заказ.");
                    expired = true;
                }
            }
            if (expired)
            {
                MarkChanged();
            }
            return expired;
        }

        void FinishShift(long now)
        {
            if (Phase != "playing")
            {
                return;
            }
            Phase = "results";
            _eventPhase = "ended";
            RemoveStaleEventOrders(EventSnapshot(now));
            _handoffOffers.Clear();
            foreach (Record record in Records.Values)
            {
                record.ActiveOrder = null;
                record.Carrying = false;
                record.Velocity = Vector3.zero;
                ParkVehicle(record);
                if (record.Connected)
                {
                    record.Stats.TimeUsed = ElapsedSeconds(now);
                }
                RecordBestShift(record);
            }
            MarkChanged();
        }

        // --- Заказы ------------------------------------------------------------------------------------

        void AcceptOrder(int peer, Dictionary<string, object> payload)
        {
            Record record = Records[peer];
            if (record.ActiveOrder != null)
            {
                Notice(peer, "Сначала завершите текущий заказ или отмените его.");
                return;
            }
            object requested = Cfg.Get(payload, "id");
            if (!NetCodec.IsInt(requested) || Cfg.Num(requested, 0) <= 0)
            {
                Notice(peer, "Неверный номер заказа.");
                return;
            }
            int requestedId = (int)Cfg.Num(requested, 0);
            long now = Now;
            for (int index = 0; index < Orders.Count; index++)
            {
                Order order = Orders[index];
                if (order.Id != requestedId)
                {
                    continue;
                }
                if (!DistrictEventRules.CanAccept(order, EventSnapshot(now)))
                {
                    Orders.RemoveAt(index);
                    Notice(peer, "Обеденный час завершен. Выберите другой заказ.");
                    MarkChanged();
                    return;
                }
                int requiredLevel = OrderRequiredLevel(order);
                if (record.Profile.Level < requiredLevel)
                {
                    Notice(peer, string.Format("{0}: требуется уровень {1}.", string.IsNullOrEmpty(order.TypeName) ? "Этот заказ" : order.TypeName, requiredLevel));
                    return;
                }
                Orders.RemoveAt(index);
                Order accepted = order.Clone();
                accepted.State = "Accepted";
                accepted.OwnerId = peer;
                accepted.AcceptedMsec = now;
                accepted.HandoffHistory = new List<long[]>();
                if (accepted.IsFragile)
                {
                    FragileRules.Initialize(accepted, _balance);
                }
                accepted.Remaining = accepted.TimeLimit;
                if (accepted.IsExpress)
                {
                    accepted.DeadlineMsec = now + (long)(accepted.TimeLimit * 1000f);
                }
                ClearHandoffsFor(peer);
                record.ActiveOrder = accepted;
                FillOrders(false, now);
                Notice(peer, "Заказ принят. Идите к золотому маркеру и нажмите E.");
                MarkChanged();
                return;
            }
            Notice(peer, "Этот заказ уже принят другим курьером. Выберите другой.");
        }

        void Interact(int peer)
        {
            Record record = Records[peer];
            if (IsRiding(record))
            {
                Notice(peer, "Сначала остановитесь и выйдите из транспорта клавишей F.");
                return;
            }
            if (!VehiclePlacement.IsNearFloor(record.Position))
            {
                return;
            }
            Order active = record.ActiveOrder;
            if (active == null || active.OwnerId != peer)
            {
                return;
            }
            if (active.State != "Accepted" && active.State != "PickedUp")
            {
                return;
            }
            Vector3 target = active.State == "PickedUp" ? active.DeliveryPosition : active.PickupPosition;
            if (Vector3.Distance(record.Position, target) > InteractionDistance || !VehiclePlacement.HasLineOfSight(record.Position, target))
            {
                Notice(peer, "Подойдите к маркеру, чтобы передать коробку.");
                return;
            }
            if (active.State == "Accepted")
            {
                active.State = "PickedUp";
                active.PickupMsec = Now;
                ResetImpactHistory(record);
                record.Carrying = true;
                Notice(peer, "Коробка у вас. Доставьте ее к бирюзовому маркеру.");
            }
            else
            {
                CompleteDelivery(peer, Now);
            }
            MarkChanged();
        }

        void CompleteDelivery(int peer, long now)
        {
            Record record = Records[peer];
            Order active = record.ActiveOrder;
            if (active == null || active.State != "PickedUp" || active.OwnerId != peer)
            {
                return;
            }
            float remaining = OrderRemaining(active, now);
            if (active.IsExpress && remaining <= 0f)
            {
                ClearHandoffsFor(peer);
                record.ActiveOrder = null;
                record.Carrying = false;
                Notice(peer, "Время экспресс-заказа вышло. Возьмите новый заказ.");
                return;
            }
            ClearHandoffsFor(peer);
            Order completed = active.Clone();
            completed.State = "Delivered";
            record.ActiveOrder = null;
            record.Carrying = false;
            long money = completed.Reward;
            int xp = completed.Xp;
            Profile profile = record.Profile;
            ShiftStats stats = record.Stats;
            int previousLevel = profile.Level;
            if (completed.IsExpress)
            {
                money += GS.RoundI(remaining / Mathf.Max(completed.TimeLimit, 0.001f) * 80f);
                profile.ExpressDeliveries++;
            }
            else if (completed.IsFragile)
            {
                money += FragileRules.QualityBonus(completed);
            }
            float elapsed = ElapsedSeconds(now);
            int eventBonus = DistrictEventRules.BonusForDelivery(completed, (int)money, elapsed, _eventConfig);
            money += eventBonus;
            if (completed.IsEventOrder)
            {
                _eventDelivered++;
                _eventBonusMoney += eventBonus;
                stats.EventDeliveries++;
                stats.EventBonusMoney += eventBonus;
            }
            profile.Money = Math.Min(MaxProfileValue, profile.Money + money);
            profile.Xp = Math.Min(MaxProfileValue, profile.Xp + xp);
            profile.TotalDeliveries++;
            profile.TotalMoneyEarned += money;
            profile.Level = Profile.LevelForXp(profile.Xp, LevelStep);
            profile.Rank = Profile.RankForLevel(profile.Level);
            stats.Deliveries++;
            stats.Money += money;
            stats.Xp += xp;
            stats.BestDelivery = Math.Max(stats.BestDelivery, money);
            RecordBestShift(record);
            if (_teamEnabled)
            {
                _teamDelivered++;
                if (_teamTarget > 0 && _teamDelivered >= _teamTarget)
                {
                    _teamCompleted = true;
                }
                AwardTeamBonuses();
            }
            string levelNotice = profile.Level > previousLevel ? string.Format(" · Новый уровень {0}!", profile.Level) : "";
            string eventNotice = eventBonus > 0 ? string.Format(" · Бонус обеденного часа +{0} ₸", eventBonus) : (completed.IsEventOrder ? " · Заказ события: обычная награда" : "");
            Notice(peer, string.Format("Доставка завершена! +{0} ₸ · +{1} XP{2}{3}", money, xp, eventNotice, levelNotice));
        }

        void AbandonOrder(int peer)
        {
            Record record = Records[peer];
            if (record.ActiveOrder == null)
            {
                return;
            }
            ClearHandoffsFor(peer);
            record.ActiveOrder = null;
            record.Carrying = false;
            if (record.Vehicle != null)
            {
                record.Vehicle.Carrying = false;
            }
            Notice(peer, "Заказ отменен. За завершенные доставки прогресс сохранен.");
            MarkChanged();
        }

        // --- Передача посылки (командная смена) ---------------------------------------------------
        // У отправителя не больше одного предложения, у получателя — не больше одного входящего.

        void OfferHandoff(int peer, Dictionary<string, object> payload)
        {
            int target = RequestPeerId(Cfg.Get(payload, "target_id"));
            long now = Now;
            if (!HandoffPairValid(peer, target, now))
            {
                Notice(peer, "Передать посылку можно свободному курьеру рядом: оба должны быть пешком.");
                return;
            }
            if (_handoffOffers.ContainsKey(peer) || HasIncomingHandoff(target))
            {
                Notice(peer, "У вас или у получателя уже есть предложение передачи.");
                return;
            }
            Order order = Records[peer].ActiveOrder;
            _handoffOffers[peer] = new HandoffOffer
            {
                OfferId = _nextOfferId, SenderId = peer, TargetId = target, OrderId = order.Id,
                DeadlineMsec = now + (long)(_teamConfig.OfferSeconds * 1000f),
            };
            _nextOfferId++;
            Notice(peer, "Предложение отправлено. Получатель должен подтвердить передачу.");
            Notice(target, string.Format("{0} предлагает передать вам посылку.", Records[peer].Name));
            MarkChanged();
        }

        void AcceptHandoff(int peer, Dictionary<string, object> payload)
        {
            int senderId = RequestPeerId(Cfg.Get(payload, "sender_id"));
            int offerId = RequestPeerId(Cfg.Get(payload, "offer_id"));
            if (!MatchingHandoff(peer, senderId, offerId))
            {
                Notice(peer, "Предложение передачи уже недоступно.");
                return;
            }
            long now = Now;
            HandoffOffer offer = _handoffOffers[senderId];
            bool valid = now < offer.DeadlineMsec && HandoffPairValid(senderId, peer, now);
            if (valid)
            {
                Order senderOrder = Records[senderId].ActiveOrder;
                valid = senderOrder != null && senderOrder.Id == offer.OrderId;
            }
            if (!valid)
            {
                _handoffOffers.Remove(senderId);
                Notice(peer, "Передача отменена. Подойдите к курьеру пешком и попробуйте снова.");
                MarkChanged();
                return;
            }
            // Сначала погашаем предложение — повтор запроса не передаст посылку второй раз.
            ClearHandoffsFor(senderId);
            ClearHandoffsFor(peer);
            Record sender = Records[senderId];
            Record recipient = Records[peer];
            Order active = sender.ActiveOrder;
            active.HandoffHistory.Add(new long[] { senderId, peer, now });
            active.OwnerId = peer;
            // Номер, тип, срок, время приёма, качество и пауза между ударами сохраняются.
            sender.ActiveOrder = null;
            sender.Carrying = false;
            recipient.ActiveOrder = active;
            recipient.Carrying = true;
            if (sender.Vehicle != null)
            {
                sender.Vehicle.Carrying = false;
            }
            if (recipient.Vehicle != null)
            {
                recipient.Vehicle.Carrying = true;
            }
            ResetImpactHistory(sender);
            ResetImpactHistory(recipient);
            Notice(senderId, string.Format("Посылка передана курьеру {0}.", recipient.Name));
            Notice(peer, string.Format("Посылка получена от {0}. Доставьте её к бирюзовому маркеру.", sender.Name));
            MarkChanged();
        }

        void DeclineHandoff(int peer, Dictionary<string, object> payload)
        {
            int senderId = RequestPeerId(Cfg.Get(payload, "sender_id"));
            int offerId = RequestPeerId(Cfg.Get(payload, "offer_id"));
            if (!MatchingHandoff(peer, senderId, offerId))
            {
                return;
            }
            _handoffOffers.Remove(senderId);
            Notice(senderId, "Получатель отказался от передачи посылки.");
            MarkChanged();
        }

        void CancelHandoff(int peer)
        {
            if (!_handoffOffers.ContainsKey(peer))
            {
                return;
            }
            _handoffOffers.Remove(peer);
            Notice(peer, "Предложение передачи отменено.");
            MarkChanged();
        }

        static int RequestPeerId(object value)
        {
            return NetCodec.IsInt(value) && Cfg.Num(value, 0) > 0 ? (int)Cfg.Num(value, 0) : 0;
        }

        bool MatchingHandoff(int receiverId, int senderId, int offerId)
        {
            if (!_teamEnabled || Phase != "playing" || receiverId == senderId || offerId <= 0)
            {
                return false;
            }
            HandoffOffer offer;
            return _handoffOffers.TryGetValue(senderId, out offer) && offer.TargetId == receiverId && offer.OfferId == offerId;
        }

        bool HandoffPairValid(int senderId, int receiverId, long now)
        {
            if (!_teamEnabled || Phase != "playing" || senderId == receiverId || senderId <= 0 || receiverId <= 0)
            {
                return false;
            }
            Record sender;
            Record receiver;
            if (!Records.TryGetValue(senderId, out sender) || !Records.TryGetValue(receiverId, out receiver))
            {
                return false;
            }
            if (!sender.Connected || !receiver.Connected || IsRiding(sender) || IsRiding(receiver) || receiver.ActiveOrder != null)
            {
                return false;
            }
            Order active = sender.ActiveOrder;
            if (active == null || active.State != "PickedUp" || active.OwnerId != senderId)
            {
                return false;
            }
            if (active.IsExpress && OrderRemaining(active, now) <= 0f)
            {
                return false;
            }
            return GS.Finite(sender.Position) && GS.Finite(receiver.Position)
                && Vector3.Distance(sender.Position, receiver.Position) <= _teamConfig.HandoffDistance
                && VehiclePlacement.HasLineOfSight(sender.Position, receiver.Position);
        }

        bool HasIncomingHandoff(int peer)
        {
            foreach (HandoffOffer offer in _handoffOffers.Values)
            {
                if (offer.TargetId == peer)
                {
                    return true;
                }
            }
            return false;
        }

        void ClearHandoffsFor(int peer)
        {
            foreach (int sender in new List<int>(_handoffOffers.Keys))
            {
                if (sender == peer || _handoffOffers[sender].TargetId == peer)
                {
                    _handoffOffers.Remove(sender);
                }
            }
        }

        bool CleanupHandoffs(long now)
        {
            bool removed = false;
            foreach (int sender in new List<int>(_handoffOffers.Keys))
            {
                HandoffOffer offer = _handoffOffers[sender];
                bool valid = now < offer.DeadlineMsec && HandoffPairValid(sender, offer.TargetId, now);
                if (valid)
                {
                    Order order = Records[sender].ActiveOrder;
                    valid = order != null && order.Id == offer.OrderId;
                }
                if (!valid)
                {
                    _handoffOffers.Remove(sender);
                    removed = true;
                }
            }
            return removed;
        }

        Dictionary<string, object> HandoffSnapshot(int peer, long now)
        {
            var incoming = new List<object>();
            var outgoing = new Dictionary<string, object>();
            foreach (HandoffOffer offer in _handoffOffers.Values)
            {
                float remaining = Mathf.Max(0f, (offer.DeadlineMsec - now) / 1000f);
                if (remaining <= 0f)
                {
                    continue;
                }
                Order order = Records[offer.SenderId].ActiveOrder;
                var visible = new Dictionary<string, object>
                {
                    { "offer_id", offer.OfferId }, { "sender_id", offer.SenderId }, { "target_id", offer.TargetId },
                    { "order_id", offer.OrderId }, { "title", order != null ? order.Title : "Посылка" }, { "remaining", (double)remaining },
                };
                if (offer.TargetId == peer)
                {
                    visible["name"] = Records[offer.SenderId].Name;
                    incoming.Add(visible);
                }
                if (offer.SenderId == peer)
                {
                    var own = new Dictionary<string, object>(visible);
                    own["name"] = Records[offer.TargetId].Name;
                    outgoing = own;
                }
            }
            return new Dictionary<string, object> { { "incoming", incoming }, { "outgoing", outgoing } };
        }

        Dictionary<string, object> TeamSnapshot(int peer)
        {
            Record record;
            Records.TryGetValue(peer, out record);
            int contributions = record != null ? record.Stats.Deliveries : 0;
            return new Dictionary<string, object>
            {
                { "enabled", _teamEnabled }, { "target", _teamTarget }, { "delivered", _teamDelivered }, { "completed", _teamCompleted },
                { "bonus_money", _teamConfig.BonusMoney }, { "bonus_xp", _teamConfig.BonusXp },
                { "eligible", _teamEnabled && record != null && record.Connected && contributions > 0 },
                { "bonus_awarded", _teamAwarded.Contains(peer) }, { "contributions", contributions },
            };
        }

        void AwardTeamBonuses()
        {
            if (!_teamEnabled || !_teamCompleted)
            {
                return;
            }
            foreach (Record record in Records.Values)
            {
                if (!record.Connected || record.Stats.Deliveries <= 0 || _teamAwarded.Contains(record.Id))
                {
                    continue;
                }
                _teamAwarded.Add(record.Id);
                int money = _teamConfig.BonusMoney;
                int xp = _teamConfig.BonusXp;
                Profile profile = record.Profile;
                profile.Money = Math.Min(MaxProfileValue, profile.Money + money);
                profile.TotalMoneyEarned += money;
                profile.Xp = Math.Min(MaxProfileValue, profile.Xp + xp);
                profile.Level = Profile.LevelForXp(profile.Xp, LevelStep);
                profile.Rank = Profile.RankForLevel(profile.Level);
                record.Stats.Money += money;
                record.Stats.Xp += xp;
                record.Stats.TeamBonusMoney = money;
                record.Stats.TeamBonusXp = xp;
                RecordBestShift(record);
                Notice(record.Id, string.Format("Командный план выполнен! Ваш бонус: +{0} ₸ · +{1} XP.", money, xp));
            }
        }

        // --- Читы и стиль ---------------------------------------------------------------------------

        void CheatRequest(int peer, Dictionary<string, object> payload)
        {
            long now = Now;
            if (!AllowCheatRequest(peer, now))
            {
                return;
            }
            CheatCodes.Result result;
            object code = Cfg.Get(payload, "code");
            if (payload.Count != 1 || !(code is string))
            {
                result = new CheatCodes.Result { Message = "Запрос должен содержать только строку чит-кода." };
            }
            else
            {
                result = CheatCodes.Apply(Records[peer].Profile, (string)code, LevelStep);
                if (result.Changed)
                {
                    // Начисление идёт только автору запроса и не считается доставкой, заработком смены или командным планом.
                    MarkChanged();
                }
            }
            SendCheatResult(peer, result.Ok, result.Changed, result.Message);
        }

        bool AllowCheatRequest(int peer, long now)
        {
            CheatBudget budget;
            if (!_cheatBudgets.TryGetValue(peer, out budget))
            {
                budget = new CheatBudget { UpdatedMsec = now };
                _cheatBudgets[peer] = budget;
            }
            float elapsed = Mathf.Max(0f, (now - budget.UpdatedMsec) / 1000f);
            budget.Tokens = Mathf.Min(CheatRequestBurst, budget.Tokens + elapsed * CheatRequestsPerSecond);
            budget.UpdatedMsec = now;
            if (budget.Tokens < 1f)
            {
                if (now - budget.DeniedMsec >= 1000)
                {
                    budget.DeniedMsec = now;
                    SendCheatResult(peer, false, false, "Слишком много чит-кодов. Подождите секунду и повторите.");
                }
                return false;
            }
            budget.Tokens -= 1f;
            return true;
        }

        void SendCheatResult(int peer, bool ok, bool changed, string message)
        {
            Emit(peer, new Dictionary<string, object>
            {
                { "type", "cheat_result" }, { "session_id", SessionId }, { "ok", ok }, { "changed", changed }, { "message", message ?? "" },
            });
        }

        void CosmeticRequest(int peer, Dictionary<string, object> payload, bool purchasing)
        {
            Record record = Records[peer];
            CosmeticCatalog.Result result;
            if (IsRiding(record) || !VehiclePlacement.CanUseGarage(record.Position))
            {
                result = new CosmeticCatalog.Result { Message = "Для смены стиля подойдите к гаражу пешком." };
            }
            else
            {
                string category = Cfg.Get(payload, "category") as string ?? "";
                string id = Cfg.Get(payload, "id") as string ?? "";
                result = purchasing ? CosmeticCatalog.Buy(record.Profile, category, id) : CosmeticCatalog.Select(record.Profile, category, id);
            }
            if (result.Changed)
            {
                if (record.Vehicle != null)
                {
                    record.Vehicle.Appearance = record.Profile.Appearance.Clone();
                }
                MarkChanged();
            }
            Emit(peer, new Dictionary<string, object>
            {
                { "type", "cosmetic_result" }, { "session_id", SessionId }, { "ok", result.Ok }, { "changed", result.Changed }, { "message", result.Message ?? "" },
            });
        }

        // --- Транспорт -------------------------------------------------------------------------------

        void BuyVehicle(int peer, Dictionary<string, object> payload)
        {
            Record record = Records[peer];
            string vehicleId = RequestedVehicleId(peer, payload);
            if (vehicleId.Length == 0 || !AtGarage(record))
            {
                return;
            }
            VehicleDef definition = Definition(vehicleId);
            string vehicleName = definition.Name;
            if (OwnsVehicle(record, vehicleId))
            {
                Notice(peer, string.Format("{0} уже куплен. Выберите его подачу в гараже.", vehicleName));
                return;
            }
            Profile profile = record.Profile;
            int requiredLevel = Mathf.Max(1, definition.RequiredLevel);
            int price = Mathf.Max(0, definition.Price);
            if (profile.Level < requiredLevel)
            {
                Notice(peer, string.Format("{0} доступен с уровня {1}.", vehicleName, requiredLevel));
                return;
            }
            if (profile.Money < price)
            {
                Notice(peer, string.Format("Недостаточно денег. {0} стоит {1} ₸.", vehicleName, price));
                return;
            }
            Vector3? placement = FindVehiclePlacement(peer, vehicleId);
            if (!placement.HasValue)
            {
                Notice(peer, "Нет свободного места для транспорта. Отойдите от стены и попробуйте снова.");
                return;
            }
            profile.OwnedVehicles.Add(vehicleId);
            profile.SelectedVehicle = vehicleId;
            profile.Money -= price;
            record.Vehicle = NewVehicle(peer, vehicleId, placement.Value, record.Yaw);
            EmitVehicleState(peer);
            Notice(peer, string.Format("{0} куплен! Подойдите к нему и нажмите F.", vehicleName));
            MarkChanged();
        }

        void SpawnVehicle(int peer, Dictionary<string, object> payload)
        {
            Record record = Records[peer];
            string vehicleId = RequestedVehicleId(peer, payload);
            if (vehicleId.Length == 0 || !AtGarage(record))
            {
                return;
            }
            VehicleDef definition = Definition(vehicleId);
            if (!OwnsVehicle(record, vehicleId))
            {
                Notice(peer, "Сначала купите этот транспорт в гараже.");
                return;
            }
            if (record.Profile.Level < definition.RequiredLevel)
            {
                Notice(peer, "Ваш уровень пока не позволяет использовать этот транспорт.");
                return;
            }
            if (SpawnRecordVehicle(peer, vehicleId, true))
            {
                record.Profile.SelectedVehicle = vehicleId;
                EmitVehicleState(peer);
                Notice(peer, string.Format("{0} подан. Подойдите к нему и нажмите F.", definition.Name));
                MarkChanged();
            }
        }

        string RequestedVehicleId(int peer, Dictionary<string, object> payload)
        {
            object supplied = Cfg.Get(payload, "type");
            if (supplied == null)
            {
                supplied = "bicycle";
            }
            if (!(supplied is string) || !_vehicleDefinitions.ContainsKey((string)supplied))
            {
                Notice(peer, "Этот транспорт пока недоступен.");
                return "";
            }
            return (string)supplied;
        }

        bool AtGarage(Record record)
        {
            if (IsRiding(record))
            {
                Notice(record.Id, "Сначала остановитесь и выйдите из транспорта клавишей F.");
                return false;
            }
            if (!VehiclePlacement.CanUseGarage(record.Position))
            {
                Notice(record.Id, "Подойдите к гаражу, чтобы купить или подать транспорт.");
                return false;
            }
            return true;
        }

        void ToggleVehicle(int peer, Dictionary<string, object> payload)
        {
            Record record = Records[peer];
            object requestedOwner = Cfg.Get(payload, "owner_id");
            if (requestedOwner != null && (!NetCodec.IsInt(requestedOwner) || (int)Cfg.Num(requestedOwner, 0) != peer))
            {
                Notice(peer, "Можно использовать только свой транспорт.");
                return;
            }
            VehicleState vehicle = record.Vehicle;
            if (vehicle == null || !OwnsVehicle(record, vehicle.Type))
            {
                Notice(peer, "У вас пока нет транспорта. Купите его в гараже.");
                return;
            }
            VehicleDef definition = Definition(vehicle.Type);
            if (record.Profile.Level < definition.RequiredLevel)
            {
                Notice(peer, "Ваш уровень пока не позволяет использовать этот транспорт.");
                return;
            }
            if (IsRiding(record))
            {
                if (!VehicleAtFloor(vehicle, record.Velocity))
                {
                    Notice(peer, "Для выхода сначала приземлитесь на свободную площадку и остановитесь.");
                    return;
                }
                if (Mathf.Max(new Vector2(record.Velocity.x, record.Velocity.z).magnitude, record.VehicleSpeed) > VehicleExitSpeed)
                {
                    Notice(peer, "Остановитесь перед выходом из транспорта.");
                    return;
                }
                Vector3? exit = VehiclePlacement.FindExit(vehicle.Position, vehicle.Yaw, BlockedPositions(peer), definition);
                if (!exit.HasValue)
                {
                    Notice(peer, "Недостаточно места для выхода. Отъедьте от стены.");
                    return;
                }
                vehicle.Occupied = false;
                record.Position = exit.Value;
            }
            else
            {
                if (!VehicleAtFloor(vehicle, vehicle.Velocity))
                {
                    Notice(peer, "Сесть в транспорт можно после его приземления.");
                    return;
                }
                if (Vector3.Distance(record.Position, vehicle.Position) > VehicleEnterDistance || !VehiclePlacement.HasLineOfSight(record.Position, vehicle.Position))
                {
                    Notice(peer, "Подойдите ближе к своему транспорту.");
                    return;
                }
                if (!VehiclePlacement.VehicleIsFree(vehicle.Position, vehicle.Yaw, definition))
                {
                    Notice(peer, "Транспорт заблокирован. Подайте его снова в гараже.");
                    return;
                }
                vehicle.Occupied = true;
                record.Position = vehicle.Position;
                record.Yaw = vehicle.Yaw;
            }
            ClearHandoffsFor(peer);
            AdvanceVehicleGeneration(record);
            record.Velocity = Vector3.zero;
            record.VehicleSpeed = 0f;
            record.Grounded = true;
            vehicle.Velocity = Vector3.zero;
            vehicle.Grounded = true;
            vehicle.Carrying = IsRiding(record) && record.Carrying;
            record.MoveCredit = InitialMoveCredit;
            ResetFlightCredit(record);
            record.PoseTickMsec = Now;
            ResetImpactHistory(record);
            EmitVehicleState(peer);
            MarkChanged();
        }

        bool VehicleAtFloor(VehicleState vehicle, Vector3 velocity)
        {
            if (!VehiclePlacement.IsNearFloor(vehicle.Position))
            {
                return false;
            }
            return vehicle.Type != "airplane" || (vehicle.Grounded && Mathf.Abs(velocity.y) <= FlightVerticalExitSpeed);
        }

        static void ResetFlightCredit(Record record)
        {
            record.FlightAscentCredit = FlightInitialVerticalCredit;
            record.FlightDescentCredit = FlightInitialVerticalCredit;
            record.FlightTurnCredit = FlightInitialTurnCredit;
        }

        bool OwnsVehicle(Record record, string vehicleId)
        {
            return !string.IsNullOrEmpty(vehicleId) && _vehicleDefinitions.ContainsKey(vehicleId) && record.Profile.OwnedVehicles.Contains(vehicleId);
        }

        static bool IsRiding(Record record)
        {
            return record.Vehicle != null && record.Vehicle.Occupied;
        }

        static string ActiveVehicleType(Record record)
        {
            return IsRiding(record) ? record.Vehicle.Type : "walking";
        }

        VehicleDef Definition(string vehicleId)
        {
            VehicleDef definition;
            return vehicleId != null && _vehicleDefinitions.TryGetValue(vehicleId, out definition) ? definition : null;
        }

        VehicleState NewVehicle(int peer, string vehicleId, Vector3 position, float yaw)
        {
            Record record = Records[peer];
            record.VehicleGeneration++;
            ResetImpactHistory(record);
            return new VehicleState
            {
                OwnerId = peer, Type = vehicleId, Generation = record.VehicleGeneration, Position = position, Yaw = yaw,
                Appearance = record.Profile.Appearance.Clone(),
            };
        }

        bool SpawnRecordVehicle(int peer, string vehicleId, bool notifyFailure)
        {
            Vector3? placement = FindVehiclePlacement(peer, vehicleId);
            if (!placement.HasValue)
            {
                if (notifyFailure)
                {
                    Notice(peer, "Нет свободного места для транспорта. Отойдите от стены и попробуйте снова.");
                }
                return false;
            }
            Record record = Records[peer];
            record.Vehicle = NewVehicle(peer, vehicleId, placement.Value, record.Yaw);
            record.VehicleSpeed = 0f;
            ResetImpactHistory(record);
            return true;
        }

        Vector3? FindVehiclePlacement(int peer, string vehicleId)
        {
            VehicleDef definition = Definition(vehicleId);
            if (definition == null)
            {
                return null;
            }
            Record record = Records[peer];
            return VehiclePlacement.FindSpawn(record.Position, record.Yaw, BlockedPositions(peer), definition);
        }

        List<Vector3> BlockedPositions(int peer)
        {
            var positions = new List<Vector3>();
            foreach (Record other in Records.Values)
            {
                if (other.Id == peer || !other.Connected)
                {
                    continue;
                }
                positions.Add(other.Position);
                if (other.Vehicle == null)
                {
                    continue;
                }
                VehicleDef definition = Definition(other.Vehicle.Type);
                float width = definition != null ? definition.CollisionWidth : 0.8f;
                float length = definition != null ? definition.CollisionLength : 2.2f;
                int columns = Mathf.Max(1, Mathf.CeilToInt(width / 0.6f));
                int rows = Mathf.Max(1, Mathf.CeilToInt(length / 0.6f));
                for (int column = 0; column <= columns; column++)
                {
                    for (int row = 0; row <= rows; row++)
                    {
                        var local = new Vector3(Mathf.Lerp(-width * 0.5f, width * 0.5f, (float)column / columns), 0f, Mathf.Lerp(-length * 0.5f, length * 0.5f, (float)row / rows));
                        positions.Add(other.Vehicle.Position + AircraftCombat.RotateY(local, other.Vehicle.Yaw));
                    }
                }
            }
            return positions;
        }

        void ParkVehicle(Record record)
        {
            VehicleState vehicle = record.Vehicle;
            if (vehicle != null)
            {
                if (vehicle.Occupied)
                {
                    AdvanceVehicleGeneration(record);
                }
                vehicle.Occupied = false;
                vehicle.Velocity = Vector3.zero;
                vehicle.Grounded = record.Grounded;
                vehicle.Carrying = false;
            }
            record.VehicleSpeed = 0f;
            ResetImpactHistory(record);
        }

        static void AdvanceVehicleGeneration(Record record)
        {
            if (record.Vehicle == null)
            {
                return;
            }
            int generation = Mathf.Max(record.VehicleGeneration, record.Vehicle.Generation) + 1;
            record.VehicleGeneration = generation;
            record.Vehicle.Generation = generation;
        }

        void EmitVehicleState(int peer)
        {
            Record record = Records[peer];
            Emit(peer, new Dictionary<string, object>
            {
                { "type", "vehicle_state" }, { "session_id", SessionId },
                { "vehicle", record.Vehicle != null ? record.Vehicle.ToDict() : new Dictionary<string, object>() },
                { "position", NetCodec.Vec(record.Position) }, { "active_vehicle", ActiveVehicleType(record) },
            });
        }

        // --- Воздушный бой ---------------------------------------------------------------------------

        void AircraftFire(int peer, Dictionary<string, object> payload)
        {
            // Номер отправителя даёт транспорт. От клиента принимается только поколение его самолёта.
            object generationValue = Cfg.Get(payload, "generation");
            if (payload.Count != 1 || !NetCodec.IsInt(generationValue))
            {
                return;
            }
            Record record = Records[peer];
            VehicleState vehicle = record.Vehicle;
            if (vehicle == null || !AircraftCombat.Eligible(vehicle.Type, vehicle.Occupied, vehicle.Health, vehicle.Position) || !OwnsVehicle(record, "airplane") || (int)Cfg.Num(generationValue, 0) != vehicle.Generation)
            {
                return;
            }
            long now = Now;
            long last;
            if (_aircraftLastFireMsec.TryGetValue(peer, out last) && now - last < AircraftCombat.CooldownMsec)
            {
                return;
            }
            _aircraftLastFireMsec[peer] = now;
            Vector3 position = vehicle.Position;
            float yaw = vehicle.Yaw;
            Vector3 origin = AircraftCombat.Muzzle(position, yaw);
            Vector3 direction = AircraftCombat.ShotDirection(yaw);
            if (!GS.Finite(origin) || direction == Vector3.zero)
            {
                return;
            }
            Vector3 center = position + Vector3.up * AircraftCombat.MuzzleHeight;
            float nearest = AircraftCombat.Range;
            RaycastHit hit;
            // Нос самолёта в стене не позволяет стрелять с другой стороны стены.
            if (Physics.Linecast(GS.U(center), GS.U(origin), out hit, Layers.SolidMask, QueryTriggerInteraction.Ignore))
            {
                origin = GS.G(hit.point);
                nearest = 0f;
            }
            else if (Physics.Raycast(GS.U(origin), GS.U(direction), out hit, nearest, Layers.SolidMask, QueryTriggerInteraction.Ignore))
            {
                nearest = hit.distance;
            }
            int hitId = 0;
            VehicleDef airplane = Definition("airplane");
            foreach (Record candidate in Records.Values)
            {
                if (candidate.Id == peer || !candidate.Connected || candidate.Vehicle == null)
                {
                    continue;
                }
                VehicleState target = candidate.Vehicle;
                if (!AircraftCombat.Eligible(target.Type, target.Occupied, target.Health, target.Position))
                {
                    continue;
                }
                float distance = AircraftCombat.RayHitDistance(origin, direction, target.Position, target.Yaw, airplane);
                // Стена побеждает при равенстве; из пересекающихся самолётов выбирается ближайший.
                if (distance < nearest - 0.0001f || (hitId > 0 && Mathf.Approximately(distance, nearest) && candidate.Id < hitId))
                {
                    nearest = distance;
                    hitId = candidate.Id;
                }
            }
            int health = 0;
            bool destroyed = false;
            Vector3 targetPosition = Vector3.zero;
            int targetGeneration = 0;
            if (hitId > 0)
            {
                VehicleState target = Records[hitId].Vehicle;
                health = Mathf.Max(0, target.Health - AircraftCombat.Damage);
                target.Health = health;
                destroyed = health == 0;
                targetPosition = target.Position;
                targetGeneration = target.Generation;
            }
            var shot = new Dictionary<string, object>
            {
                { "type", "aircraft_shot" }, { "session_id", SessionId }, { "shot_id", _nextAircraftShotId },
                { "shooter_id", peer }, { "shooter_generation", vehicle.Generation },
                { "from", NetCodec.Vec(origin) }, { "to", NetCodec.Vec(origin + direction * nearest) },
                { "hit_id", hitId }, { "health", health }, { "destroyed", destroyed },
                { "target_position", NetCodec.Vec(targetPosition) }, { "target_generation", targetGeneration },
            };
            _nextAircraftShotId++;
            foreach (Record recipient in Records.Values)
            {
                if (recipient.Connected)
                {
                    Emit(recipient.Id, new Dictionary<string, object>(shot));
                }
            }
            if (destroyed)
            {
                record.AirKills++;
                RecoverAircraftPilot(hitId, peer);
            }
            if (hitId > 0)
            {
                MarkChanged();
            }
        }

        void RecoverAircraftPilot(int peer, int attackerId)
        {
            Record record = Records[peer];
            int oldGeneration = record.Vehicle != null ? record.Vehicle.Generation : 0;
            ClearHandoffsFor(peer);
            record.AirLosses++;
            record.VehicleGeneration = Mathf.Max(record.VehicleGeneration, oldGeneration) + 1;
            record.Vehicle = null;
            record.Position = AircraftRecoveryPosition(peer);
            record.Velocity = Vector3.zero;
            record.VehicleSpeed = 0f;
            record.Grounded = true;
            record.Yaw = Mathf.PI;
            record.MoveCredit = InitialMoveCredit;
            record.PoseTickMsec = Now;
            record.PoseEmitMsec = record.PoseTickMsec - PoseBroadcastMsec;
            record.Carrying = record.ActiveOrder != null && record.ActiveOrder.State == "PickedUp";
            ResetFlightCredit(record);
            ResetImpactHistory(record);
            // Профиль и принятая посылка не меняются. Свой самолёт можно бесплатно подать снова в гараже.
            Emit(peer, new Dictionary<string, object>
            {
                { "type", "aircraft_recovery" }, { "session_id", SessionId }, { "attacker_id", attackerId },
                { "position", NetCodec.Vec(record.Position) }, { "generation", record.VehicleGeneration },
                { "message", "Самолёт сбит! Вы у гаража. Ваш самолёт и прогресс сохранены: подайте его снова бесплатно." },
            });
            EmitVehicleState(peer);
            if (PoseReady != null)
            {
                PoseReady(peer, new Dictionary<string, object>
                {
                    { "position", NetCodec.Vec(record.Position) }, { "yaw", (double)record.Yaw }, { "velocity", NetCodec.Vec(Vector3.zero) },
                    { "grounded", true }, { "carrying", record.Carrying }, { "active_vehicle", "walking" },
                    { "vehicle", new Dictionary<string, object>() }, { "vehicle_generation", record.VehicleGeneration },
                });
            }
        }

        Vector3 AircraftRecoveryPosition(int peer)
        {
            // Площадка у гаража защищена от огня. Проверяется настоящая улица и место для курьера.
            Vector3 garage = VehiclePlacement.GaragePosition;
            var candidates = new List<Vector3> { garage };
            foreach (Vector3 offset in new[] { new Vector3(2f, 0f, 0f), new Vector3(-2f, 0f, 0f), new Vector3(0f, 0f, 2f), new Vector3(0f, 0f, -2f), new Vector3(3f, 0f, 2f), new Vector3(-3f, 0f, -2f) })
            {
                candidates.Add(garage + offset);
            }
            foreach (Vector3 candidate in candidates)
            {
                Vector3? ground = VehiclePlacement.GroundedPosition(candidate);
                if (ground.HasValue && VehiclePlacement.CourierIsFree(ground.Value))
                {
                    return ground.Value;
                }
            }
            return Records[peer].RecoveryPosition;
        }

        // --- Проверка позы ------------------------------------------------------------------------------

        void AcceptPose(int peer, Dictionary<string, object> payload)
        {
            Record record = Records[peer];
            string expected = ActiveVehicleType(record);
            bool airplane = expected == "airplane";
            VehicleDef definition = Definition(expected);
            object activeVehicle = Cfg.Get(payload, "active_vehicle");
            if ((airplane && activeVehicle == null) || (activeVehicle != null && !(activeVehicle is string && (string)activeVehicle == expected)))
            {
                CorrectPosition(peer);
                return;
            }
            object suppliedGeneration = Cfg.Get(payload, "vehicle_generation");
            if (airplane && suppliedGeneration == null)
            {
                CorrectPosition(peer);
                return;
            }
            if (IsRiding(record) && suppliedGeneration != null && (!NetCodec.IsInt(suppliedGeneration) || (int)Cfg.Num(suppliedGeneration, 0) != record.Vehicle.Generation))
            {
                CorrectPosition(peer);
                return;
            }
            Vector3 position;
            Vector3 velocity;
            object yawValue = Cfg.Get(payload, "yaw");
            if (!NetCodec.TryVec(Cfg.Get(payload, "position"), out position) || !NetCodec.TryVec(Cfg.Get(payload, "velocity"), out velocity) || !Cfg.IsNumber(yawValue))
            {
                CorrectPosition(peer);
                return;
            }
            if (!(Cfg.Get(payload, "grounded") is bool) || !(Cfg.Get(payload, "carrying") is bool))
            {
                CorrectPosition(peer);
                return;
            }
            float yaw = (float)Cfg.Num(yawValue, 0);
            float maximumHeight = airplane ? Mathf.Min(MaxFlightAltitude, definition != null ? definition.MaxAltitude : MaxFlightAltitude) : 6f;
            if (!GS.Finite(yaw) || !InsideBounds(position, maximumHeight))
            {
                CorrectPosition(peer);
                return;
            }
            long now = Now;
            Vector3 previous = record.Position;
            float elapsed = Mathf.Max(0f, (now - record.PoseTickMsec) / 1000f);
            bool riding = IsRiding(record);
            float allowedSpeed = riding ? Mathf.Max(1f, definition != null ? definition.MaxSpeed : 13f) + 2f : MaxMoveSpeed;
            if (airplane)
            {
                allowedSpeed = Mathf.Min(30f, definition != null ? definition.MaxSpeed : 30f) + 0.5f;
            }
            float maximumCredit = riding ? 3.5f : MaxMoveCredit;
            float credit = Mathf.Min(maximumCredit, record.MoveCredit + elapsed * allowedSpeed);
            record.PoseTickMsec = now;
            record.MoveCredit = credit;
            float travelled = Vector3.Distance(previous, position);
            float horizontal = new Vector2(position.x - previous.x, position.z - previous.z).magnitude;
            if (airplane)
            {
                if (!ValidateFlightMotion(record, position, velocity, yaw, elapsed, credit, definition))
                {
                    CorrectPosition(peer);
                    return;
                }
            }
            else if (peer != LanSession.ServerId && travelled > credit)
            {
                CorrectPosition(peer);
                return;
            }
            if (!airplane && travelled > 0.001f && !VehiclePlacement.HasLineOfSight(previous, position))
            {
                CorrectPosition(peer);
                return;
            }
            if (riding && !airplane && (position.y > 0.8f || !VehiclePlacement.VehicleIsFree(position, yaw, definition)))
            {
                CorrectPosition(peer);
                return;
            }
            bool impactChanged = riding && ApplyValidatedImpact(record, position, yaw, now, allowedSpeed);
            if (peer != LanSession.ServerId || airplane)
            {
                record.MoveCredit = Mathf.Max(0f, credit - (airplane ? horizontal : travelled));
            }
            record.Position = position;
            record.Yaw = GS.Wrap(yaw);
            record.Velocity = airplane ? velocity : Vector3.ClampMagnitude(velocity, riding ? allowedSpeed + 1f : 16f);
            record.Grounded = airplane ? FlightGrounded(position, velocity) : (bool)payload["grounded"];
            if (riding)
            {
                record.Vehicle.Position = position;
                record.Vehicle.Yaw = record.Yaw;
                record.VehicleSpeed = peer != LanSession.ServerId ? horizontal / Mathf.Max(elapsed, 0.001f) : new Vector2(velocity.x, velocity.z).magnitude;
            }
            else
            {
                record.VehicleSpeed = 0f;
            }
            bool carrying = record.ActiveOrder != null && record.ActiveOrder.State == "PickedUp";
            record.Carrying = carrying;
            if (riding)
            {
                record.Vehicle.Velocity = record.Velocity;
                record.Vehicle.Grounded = record.Grounded;
                record.Vehicle.Carrying = carrying;
            }
            if (CleanupHandoffs(now))
            {
                MarkChanged();
            }
            if (impactChanged)
            {
                Notice(peer, string.Format("Хрупкая посылка повреждена: качество {0}% · бонус {1} ₸.", (int)record.ActiveOrder.Quality, FragileRules.QualityBonus(record.ActiveOrder)));
                MarkChanged();
            }
            if (now - record.PoseEmitMsec < PoseBroadcastMsec)
            {
                return;
            }
            record.PoseEmitMsec = now;
            if (PoseReady != null)
            {
                PoseReady(peer, new Dictionary<string, object>
                {
                    { "position", NetCodec.Vec(position) }, { "yaw", (double)record.Yaw }, { "velocity", NetCodec.Vec(record.Velocity) },
                    { "grounded", record.Grounded }, { "carrying", carrying }, { "active_vehicle", ActiveVehicleType(record) },
                    { "vehicle", record.Vehicle != null ? record.Vehicle.ToDict() : new Dictionary<string, object>() },
                    { "vehicle_generation", record.VehicleGeneration },
                });
            }
        }

        bool ValidateFlightMotion(Record record, Vector3 position, Vector3 velocity, float yaw, float elapsed, float horizontalCredit, VehicleDef definition)
        {
            float ascendRate = Mathf.Min(8f, definition.AscendRate);
            float descendRate = Mathf.Min(6f, definition.DescendRate);
            float turnRate = definition.SteerRate;
            float ascent = Mathf.Min(ascendRate * 0.2f + 0.1f, record.FlightAscentCredit + elapsed * ascendRate);
            float descent = Mathf.Min(descendRate * 0.2f + 0.1f, record.FlightDescentCredit + elapsed * descendRate);
            float turnCredit = Mathf.Min(0.45f, record.FlightTurnCredit + elapsed * turnRate);
            // Накопленный запас сохраняется даже при отказе; частые пакеты не дают лишнего набора высоты.
            record.FlightAscentCredit = ascent;
            record.FlightDescentCredit = descent;
            record.FlightTurnCredit = turnCredit;
            Vector3 displacement = position - record.Position;
            float turn = Mathf.Abs(GS.AngleDifference(record.Yaw, yaw));
            if (position.y < -0.001f || new Vector2(velocity.x, velocity.z).magnitude > Mathf.Min(30f, definition.MaxSpeed) + 0.5f || velocity.y > ascendRate + 0.1f || velocity.y < -descendRate - 0.1f)
            {
                return false;
            }
            if (new Vector2(displacement.x, displacement.z).magnitude > horizontalCredit || displacement.y > ascent || -displacement.y > descent || turn > turnCredit)
            {
                return false;
            }
            if (!LanPhysics.FlightPathIsFree(record.Position, record.Yaw, position, yaw, definition))
            {
                return false;
            }
            record.FlightAscentCredit = Mathf.Max(0f, ascent - Mathf.Max(0f, displacement.y));
            record.FlightDescentCredit = Mathf.Max(0f, descent - Mathf.Max(0f, -displacement.y));
            record.FlightTurnCredit = Mathf.Max(0f, turnCredit - turn);
            return true;
        }

        bool FlightGrounded(Vector3 position, Vector3 velocity)
        {
            if (Mathf.Abs(velocity.y) > FlightVerticalExitSpeed || !VehiclePlacement.IsNearFloor(position))
            {
                return false;
            }
            Vector3? ground = VehiclePlacement.GroundedPosition(position);
            return ground.HasValue && Mathf.Abs(position.y - (ground.Value.y - 0.1f)) <= 0.15f;
        }

        void ResetImpactHistory(Record record)
        {
            record.DisplacementVelocity = Vector3.zero;
            record.ImpactPoseMsec = Now;
        }

        bool ApplyValidatedImpact(Record record, Vector3 position, float yaw, long now, float allowedSpeed)
        {
            long gap = now - record.ImpactPoseMsec;
            Vector3 previousVelocity = record.DisplacementVelocity;
            Vector3 displacement = position - record.Position;
            bool airplane = ActiveVehicleType(record) == "airplane";
            if (!airplane)
            {
                displacement.y = 0f;
            }
            Vector3 velocity = Vector3.zero;
            if (gap > 0 && gap <= ImpactHistoryMsec)
            {
                float limit = airplane ? Mathf.Sqrt(allowedSpeed * allowedSpeed + 64f) : allowedSpeed;
                velocity = Vector3.ClampMagnitude(displacement / Mathf.Max(0.025f, gap / 1000f), limit);
            }
            else
            {
                previousVelocity = Vector3.zero;
            }
            record.DisplacementVelocity = velocity;
            record.ImpactPoseMsec = now;
            Order active = record.ActiveOrder;
            if (active == null || !active.IsFragile || active.State != "PickedUp")
            {
                return false;
            }
            VehicleDef definition = Definition(ActiveVehicleType(record));
            Vector3 normal = LanPhysics.WallNormal(definition, position, yaw);
            float normalSpeed = Mathf.Max(0f, Mathf.Max(-Vector3.Dot(velocity, normal), -Vector3.Dot(previousVelocity, normal)));
            if (airplane)
            {
                Vector3 vertical = LanPhysics.VerticalContactNormal(definition, position, yaw);
                normalSpeed = Mathf.Max(normalSpeed, Mathf.Max(-Vector3.Dot(velocity, vertical), -Vector3.Dot(previousVelocity, vertical)));
            }
            return FragileRules.ApplyImpact(active, normalSpeed, now, _balance);
        }

        void CorrectPosition(int peer)
        {
            Record record = Records[peer];
            Emit(peer, new Dictionary<string, object>
            {
                { "type", "correction" }, { "session_id", SessionId }, { "position", NetCodec.Vec(record.Position) },
                { "active_vehicle", ActiveVehicleType(record) }, { "vehicle", record.Vehicle != null ? record.Vehicle.ToDict() : new Dictionary<string, object>() },
            });
        }

        static bool InsideBounds(Vector3 position, float maximumHeight)
        {
            return CityLayout.ContainsPosition(position) && position.y >= -1f && position.y <= maximumHeight;
        }

        // --- Событие района и заполнение заказов ------------------------------------------------------

        DistrictEventRules.Snapshot EventSnapshot(long now)
        {
            DistrictEventRules.Snapshot snapshot = DistrictEventRules.Take(ElapsedSeconds(now), Phase == "playing", _eventConfig);
            snapshot.Delivered = _eventDelivered;
            snapshot.BonusMoney = _eventBonusMoney;
            return snapshot;
        }

        bool RemoveStaleEventOrders(DistrictEventRules.Snapshot snapshot)
        {
            bool removed = false;
            for (int index = Orders.Count - 1; index >= 0; index--)
            {
                if (Orders[index].IsEventOrder && !DistrictEventRules.CanAccept(Orders[index], snapshot))
                {
                    Orders.RemoveAt(index);
                    removed = true;
                }
            }
            return removed;
        }

        bool AdvanceDistrictEvent(long now)
        {
            DistrictEventRules.Snapshot snapshot = EventSnapshot(now);
            bool transition = snapshot.Phase != _eventPhase || snapshot.Id != _eventId;
            _eventPhase = snapshot.Phase;
            _eventId = snapshot.Id;
            bool changedEvent = RemoveStaleEventOrders(snapshot);
            if (transition)
            {
                FillOrders(false, now);
                if (snapshot.Phase == "active")
                {
                    foreach (Record record in Records.Values)
                    {
                        if (record.Connected)
                        {
                            Notice(record.Id, string.Format("Обеденный час! Кофейня → офисы делового центра: +{0}% к деньгам за доставку в следующие {1} с.",
                                GS.RoundI((snapshot.BonusMultiplier - 1f) * 100f), Mathf.CeilToInt(snapshot.Remaining)));
                        }
                    }
                }
            }
            return transition || changedEvent;
        }

        void FillOrders(bool first, long now)
        {
            if (_world == null || _world.PickupPoints.Count == 0 || _world.DeliveryPoints.Count == 0)
            {
                return;
            }
            DistrictEventRules.Snapshot snapshot = EventSnapshot(now);
            RemoveStaleEventOrders(snapshot);
            List<Order> normal = DistrictEventRules.NormalOrders(Orders);
            while (normal.Count < AvailableOrderCount)
            {
                bool localOnly = CityOrderRules.LocalOrderCount(normal, _cityOrderConfig) < _cityOrderConfig.MinimumLocalOrders;
                Order order = MakeOrder(first && normal.Count == 0, localOnly);
                if (order == null)
                {
                    break;
                }
                Orders.Add(order);
                normal.Add(order);
            }
            if (snapshot.Phase == "active")
            {
                int eventCount = Orders.Count - normal.Count;
                while (eventCount < _eventConfig.AvailableOrders)
                {
                    Order order = DistrictEventRules.MakeOrder(NextOrderId, _world.PickupPoints, _world.DeliveryPoints, _balance, snapshot, _eventConfig, Orders);
                    if (order == null)
                    {
                        break;
                    }
                    NextOrderId++;
                    Orders.Add(order);
                    eventCount++;
                }
            }
        }

        Order MakeOrder(bool first, bool localOnly)
        {
            var couriers = new List<CityOrderRules.Courier>();
            foreach (Record record in Records.Values)
            {
                if (record.Connected)
                {
                    couriers.Add(new CityOrderRules.Courier { Profile = record.Profile, Position = record.Position });
                }
            }
            Order order = CityOrderRules.MakeOrder(NextOrderId, _world.PickupPoints, _world.DeliveryPoints, _balance, couriers, _vehicleDefinitions, _cityOrderConfig, first, localOnly);
            if (order != null)
            {
                NextOrderId++;
            }
            return order;
        }

        bool ExpressUnlocked()
        {
            int required = Mathf.Max(1, Cfg.I(_balance, "express_required_level", ExpressRequiredLevel));
            foreach (Record record in Records.Values)
            {
                if (record.Connected && record.Profile.Level >= required)
                {
                    return true;
                }
            }
            return false;
        }

        bool FragileUnlocked()
        {
            foreach (Record record in Records.Values)
            {
                if (record.Connected && record.Profile.Level >= FragileRules.RequiredLevel(_balance))
                {
                    return true;
                }
            }
            return false;
        }

        int OrderRequiredLevel(Order order)
        {
            if (order.IsExpress)
            {
                return Mathf.Max(1, Cfg.I(_balance, "express_required_level", ExpressRequiredLevel));
            }
            if (order.IsFragile)
            {
                return FragileRules.RequiredLevel(_balance);
            }
            return 1;
        }

        // --- Публичные списки -------------------------------------------------------------------------

        List<object> PublicPlayers()
        {
            var players = new List<object>();
            foreach (Record record in Records.Values)
            {
                players.Add(new Dictionary<string, object>
                {
                    { "id", record.Id }, { "name", record.Name }, { "level", record.Profile.Level }, { "rank", record.Profile.Rank },
                    { "position", NetCodec.Vec(record.Position) }, { "yaw", (double)record.Yaw }, { "carrying", record.Carrying }, { "connected", record.Connected },
                    { "active_vehicle", ActiveVehicleType(record) }, { "air_kills", record.AirKills }, { "air_losses", record.AirLosses },
                    { "appearance", NetCodec.Appearance(record.Profile.Appearance) },
                    { "has_order", record.ActiveOrder != null }, { "order_state", record.ActiveOrder != null ? record.ActiveOrder.State : "" },
                });
            }
            return players;
        }

        List<object> PublicVehicles()
        {
            var vehicles = new List<object>();
            foreach (Record record in Records.Values)
            {
                if (record.Connected && record.Vehicle != null)
                {
                    record.Vehicle.Appearance = record.Profile.Appearance.Clone();
                    vehicles.Add(record.Vehicle.ToDict());
                }
            }
            return vehicles;
        }

        List<object> Leaderboard()
        {
            var rows = new List<Record>(Records.Values);
            rows.Sort((a, b) =>
            {
                if (a.Stats.Money != b.Stats.Money)
                {
                    return b.Stats.Money.CompareTo(a.Stats.Money);
                }
                if (a.Stats.Deliveries != b.Stats.Deliveries)
                {
                    return b.Stats.Deliveries.CompareTo(a.Stats.Deliveries);
                }
                return a.Id.CompareTo(b.Id);
            });
            var result = new List<object>();
            foreach (Record record in rows)
            {
                ShiftStats stats = record.Stats;
                result.Add(new Dictionary<string, object>
                {
                    { "id", record.Id }, { "name", record.Name }, { "money", stats.Money }, { "xp", stats.Xp }, { "deliveries", stats.Deliveries },
                    { "best_delivery", stats.BestDelivery }, { "connected", record.Connected },
                    { "team_bonus_money", stats.TeamBonusMoney }, { "team_bonus_xp", stats.TeamBonusXp },
                    { "event_deliveries", stats.EventDeliveries }, { "event_bonus_money", stats.EventBonusMoney },
                    { "air_kills", record.AirKills }, { "air_losses", record.AirLosses },
                });
            }
            return result;
        }

        // --- Время ------------------------------------------------------------------------------------------

        float RemainingSeconds(long now)
        {
            if (_deadlineMsec < 0)
            {
                return -1f;
            }
            if (Phase == "results")
            {
                return 0f;
            }
            return Mathf.Max(0f, (_deadlineMsec - now) / 1000f);
        }

        float ElapsedSeconds(long now)
        {
            float elapsed = Mathf.Max(0f, (now - _startedAtMsec) / 1000f);
            return _shiftSeconds > 0f ? Mathf.Min(elapsed, _shiftSeconds) : elapsed;
        }

        static float OrderRemaining(Order order, long now)
        {
            if (!order.IsExpress)
            {
                return order.TimeLimit;
            }
            return Mathf.Max(0f, (order.DeadlineMsec - now) / 1000f);
        }

        static void RecordBestShift(Record record)
        {
            record.Profile.BestShift = Math.Max(record.Profile.BestShift, record.Stats.Money);
        }

        void Notice(int peer, string message)
        {
            Emit(peer, new Dictionary<string, object> { { "type", "notice" }, { "message", message }, { "session_id", SessionId } });
        }

        void Emit(int peer, Dictionary<string, object> data)
        {
            if (EventReady != null)
            {
                EventReady(peer, data);
            }
        }

        void MarkChanged()
        {
            Revision++;
            _lastBroadcastMsec = Now;
            if (Changed != null)
            {
                Changed();
            }
        }
    }
}
