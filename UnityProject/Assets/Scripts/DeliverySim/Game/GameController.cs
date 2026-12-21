using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeliverySim
{
    public sealed class ShiftStats
    {
        public int Deliveries;
        public long Money;
        public long Xp;
        public long BestDelivery;
        public float TimeUsed;
        public int EventDeliveries;
        public long EventBonusMoney;
        public long TeamBonusMoney;
        public long TeamBonusXp;
        public int AirKills;
        public int AirLosses;
        public List<string> ExpansionLines = new List<string>();
        public DistrictEventRules.Snapshot DistrictEvent;
    }

    /// <summary>Другой курьер на карте (LAN).</summary>
    public sealed class OtherPlayer
    {
        public int Id;
        public string Name = "Courier";
        public Vector3 Position;
        public float Yaw;
        public string ActiveVehicle = "walking";
        public bool Connected = true;
    }

    /// <summary>Всё, что показывает игровой HUD (порт словаря из _update_hud в main.gd).</summary>
    public sealed class HudModel
    {
        public string OrderTitle = "Готовы к следующей доставке?";
        public string OrderStatus = "Tab — выберите заказ";
        public string TargetName = "";
        public float Distance;
        public string Interaction = "";
        public RouteResult Navigation = new RouteResult();
        public float PlayerYaw;
        public float MapHeading;
        public Vector3 PlayerPosition;
        public Vector3 TargetPosition;
        public bool HasTarget;
        public bool TargetFuzzy;
        public bool TargetPicked;
        public string ActiveVehicle = "walking";
        public float VehicleSpeed;
        public float VehicleAltitude;
        public bool VehicleGrounded = true;
        public string OrderType = "";
        public float Quality = 100f;
        public int QualityBonus;
        public int QualityBonusMax;
        public string ExpansionLine = "";
        public List<string> ExpansionContracts = new List<string>();
        public DistrictEventRules.Snapshot DistrictEvent;
        public DistrictEventRules.OrderView OrderEvent;
        public bool AimVisible;
        public Vector2 AimScreen;
        public bool CanFire;
        public readonly List<OtherPlayer> OtherPlayers = new List<OtherPlayer>();
        public int VehicleHealth = AircraftCombat.MaxHealth;
        public int AirKills;
        public int AirLosses;
        public List<HandoffCandidate> HandoffCandidates = new List<HandoffCandidate>();
    }

    public sealed class HandoffCandidate
    {
        public int Id;
        public string Name;
    }

    /// <summary>Главный сценарий игры — порт одиночного режима main.gd: смена, заказы, транспорт, гараж, стиль, читы, настройки.</summary>
    public sealed partial class GameController : MonoBehaviour
    {
        public const string Version = "0.16.0-unity";
        /// <summary>Версия протокола LAN: Unity-сборки играют только друг с другом.</summary>
        public const string NetworkVersion = "0.16.0-unity";
        public const int MaxPlayerNameLength = 20;

        public CityWorld City;
        public CourierController Player;
        public Hud Hud;
        public NavigationService Navigation;
        public AudioManager Audio;
        public SettingsService Settings;
        public CombatEffects Tracers;
        public ShiftDirector Director = new ShiftDirector();

        public Profile Profile;
        public Dictionary<string, object> Balance;
        public CityOrderRules.Config CityOrderConfig;
        public DistrictEventRules.Config EventConfig;
        public Dictionary<string, object> ExpansionConfig;
        public bool ExpansionEnabled;
        public Dictionary<string, VehicleDef> VehicleDefs;

        public readonly List<Order> Orders = new List<Order>();
        public Order ActiveOrder;
        public string State = "menu";
        public string Modal = "";
        public float ShiftRemaining = 900f;
        public ShiftStats Stats = new ShiftStats();
        public VehicleController Vehicle;
        public readonly HudModel Model = new HudModel();

        string _customizationReturnModal = "";
        string _cheatReturnModal = "";
        string _cheatReturnCustomizationModal = "";
        int _nextOrderId = 1;
        float _soloElapsed;
        string _soloEventPhase = "ended";
        string _soloEventId = "";
        int _soloEventDelivered;
        int _soloEventBonusMoney;
        bool _expansionRunning;
        float _expansionTick;
        bool _fireArmed;
        float _lastFireTime = -10f;
        float _hudTick;

        int LevelStep { get { return Mathf.Max(1, Cfg.I(Balance, "level_xp_step", 150)); } }

        // --- Запуск -------------------------------------------------------------------------

        public void Boot()
        {
            Physics.IgnoreLayerCollision(Layers.Player, Layers.Vehicle, true);
            // Сетевая смена не должна замирать, когда окно Host не в фокусе (Godot тоже работает в фоне).
            Application.runInBackground = true;
            Balance = GameData.Balance;
            CityOrderConfig = CityOrderRules.LoadConfig();
            EventConfig = DistrictEventRules.LoadConfig();
            ExpansionConfig = GameData.Load("gameplay_expansion");
            ExpansionEnabled = ExpansionConfig != null && ExpansionConfig.Count > 0;
            VehicleDefs = VehicleCatalog.Definitions;
            string loadNotice;
            Profile = ProfileStore.Load(LevelStep, out loadNotice);

            var cityObject = new GameObject("City");
            City = cityObject.AddComponent<CityWorld>();
            City.Build();
            Navigation = new NavigationService();
            Navigation.Configure(City.Layout);
            Player = CourierController.Create(City.SpawnPosition);
            Player.SetNetworkIdentity(Profile.PlayerName, 0);
            if (Player.Rig != null && Player.Rig.Camera != null)
            {
                Player.Rig.Camera.cullingMask &= ~(1 << Layers.Preview);
            }
            ApplyProfileAppearance();
            Player.SetViewDirection(Mathf.PI);
            Audio = AudioManager.Create();
            Settings = new SettingsService();
            Settings.Initialize(City.Sun, Player, Audio);
            Tracers = CombatEffects.Create();
            Hud = gameObject.AddComponent<Hud>();
            Hud.Game = this;
            Hud.SetMapLayout(City.Layout);
            BindLanEvents();
            ResetShiftStats();
            Player.SetControlsEnabled(false);
            Player.SetMouseCaptured(false);
            if (loadNotice.Length > 0)
            {
                Hud.Notify(loadNotice);
            }
            if (Settings.LoadNotice.Length > 0)
            {
                Hud.Notify(Settings.LoadNotice);
            }
        }

        // --- Кадр --------------------------------------------------------------------------

        void Update()
        {
            if (Player == null)
            {
                return;
            }
            if (Settings.Tick() && Modal == "settings")
            {
                Hud.SettingsNotice = "Настройки экрана возвращены.";
                Hud.ReloadSettingsDraft();
            }
            Audio.SetContext(State == "playing" && Modal.Length == 0, State == "paused", Player, Player.RidingVehicle);
            if (LanActive)
            {
                PumpLan();
                HandleKeys();
                UpdateAircraftFire();
                UpdateLanFrame();
                if (State == "playing" || State == "paused")
                {
                    UpdateHud();
                }
                FlushLanState();
                return;
            }
            HandleKeys();
            UpdateAircraftFire();
            if (State == "playing")
            {
                float delta = Time.deltaTime;
                _soloElapsed += Mathf.Min(Mathf.Max(delta, 0f), Mathf.Max(ShiftRemaining, 0f));
                ShiftRemaining = Mathf.Max(0f, ShiftRemaining - delta);
                AdvanceSoloEvent();
                ExpansionProcess(delta);
                if (ActiveOrder != null && ActiveOrder.IsExpress)
                {
                    ActiveOrder.Remaining = Mathf.Max(0f, ActiveOrder.Remaining - delta);
                    if (ActiveOrder.Remaining <= 0f)
                    {
                        AbandonOrder(true);
                    }
                }
                if (ShiftRemaining <= 0f)
                {
                    EndShift();
                }
            }
            if (State == "playing" || State == "paused")
            {
                UpdateHud();
            }
        }

        void HandleKeys()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (Modal == "cheats") CloseCheats();
                else if (Modal == "customization") CloseCustomization();
                else if (Modal == "settings") CloseSettings();
                else if (State == "network_menu" || State == "connecting" || State == "lobby") LeaveLanOrMainMenu();
                else if (State == "paused") Resume();
                else if (State == "playing")
                {
                    if (Modal.Length > 0) CloseModal();
                    else Pause();
                }
                return;
            }
            if (Input.GetKeyDown(KeyCode.F2))
            {
                if (Modal == "cheats") CloseCheats();
                else OpenCheats();
                return;
            }
            if (Modal == "cheats" || Modal == "customization" || Modal == "settings")
            {
                return;
            }
            if (State == "playing" && Modal == "orders")
            {
                for (int slot = 0; slot < 9; slot++)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1 + slot) || Input.GetKeyDown(KeyCode.Keypad1 + slot))
                    {
                        int id = Hud.OrderIdForSlot(slot);
                        if (id > 0)
                        {
                            AcceptOrder(id);
                        }
                        return;
                    }
                }
            }
            if (State == "playing" && Input.GetKeyDown(KeyCode.Tab))
            {
                if (Modal == "orders") CloseModal();
                else OpenOrders();
            }
            else if (State == "playing" && Input.GetKeyDown(KeyCode.M))
            {
                if (Modal == "map") CloseModal();
                else OpenMap();
            }
            else if (State == "playing" && Modal.Length == 0 && Input.GetKeyDown(KeyCode.E))
            {
                Interact();
            }
            else if (State == "playing" && Modal.Length == 0 && Input.GetKeyDown(KeyCode.F))
            {
                ToggleVehicle();
            }
            if (Input.GetMouseButtonUp(0))
            {
                _fireArmed = false;
            }
            else if (Input.GetMouseButtonDown(0) && State == "playing" && Modal.Length == 0)
            {
                if (Cursor.lockState != CursorLockMode.Locked)
                {
                    // Щелчок, который захватывает мышь, никогда не стреляет.
                    _fireArmed = false;
                    Player.SetMouseCaptured(true);
                }
                else
                {
                    _fireArmed = CanFireAircraft();
                    if (_fireArmed)
                    {
                        RequestAircraftFire();
                    }
                }
            }
        }

        void OnApplicationFocus(bool focused)
        {
            if (focused || Player == null)
            {
                return;
            }
            if (State == "playing")
            {
                Pause();
            }
            else if (Modal == "cheats")
            {
                CloseCheats();
            }
            else if (Modal == "customization")
            {
                CloseCustomization();
            }
        }

        void OnApplicationQuit()
        {
            if (Profile != null)
            {
                RecordBestShift();
            }
            CloseLanOnExit();
        }

        void OnDestroy()
        {
            // В редакторе остановка игры не завершает потоки сети: порт 7777 нужно освободить явно.
            CloseLanOnExit();
        }

        void CloseLanOnExit()
        {
            if (LanActive)
            {
                _closingLan = true;
                Lan.Leave(LanHost ? "Host отключился." : "");
            }
        }

        // --- Смена ---------------------------------------------------------------------------

        public void PlaySolo()
        {
            if (LanActive)
            {
                LeaveLan();
            }
            MenuNotice = "";
            // В одиночной смене ник виден над своим курьером.
            Player.SetNetworkIdentity(Profile.PlayerName, 0);
            BeginShift();
        }

        public void LeaveLanOrMainMenu()
        {
            if (LanActive)
            {
                LeaveLan();
            }
            else
            {
                FinishReturnToMenu();
            }
        }

        public void BeginShift()
        {
            DismissSettings();
            DismissCheats();
            if (LanActive)
            {
                RestartLanShift();
                return;
            }
            if (State == "playing" || State == "paused")
            {
                RecordBestShift();
            }
            ClearVehicles();
            ShiftRemaining = Cfg.F(Balance, "shift_seconds", 900f);
            _soloElapsed = 0f;
            _soloEventPhase = "waiting";
            _soloEventId = "lunch_rush:1";
            _soloEventDelivered = 0;
            _soloEventBonusMoney = 0;
            ResetShiftStats();
            ActiveOrder = null;
            Navigation.Clear();
            Orders.Clear();
            Player.SetCarrying(false);
            Player.ResetAt(City.SpawnPosition);
            SpawnOwnedVehicleAtStart();
            Player.SetViewDirection(Mathf.PI);
            City.ClearObjective();
            State = "playing";
            Modal = "";
            List<string> intro = ExpansionBegin();
            FillOrders(true);
            UpdateHud();
            OpenOrders();
            Hud.Notify("Выберите заказ, заберите коробку и доставьте её по адресу.");
            if (intro.Count > 0)
            {
                Hud.Notify(Lines(intro));
            }
        }

        void ResetShiftStats()
        {
            Stats = new ShiftStats();
        }

        Order MakeOrder(bool first, bool localOnly)
        {
            Order order = CityOrderRules.MakeOrder(_nextOrderId, City.PickupPoints, City.DeliveryPoints, Balance, Profile, Player.GamePosition, VehicleDefs, CityOrderConfig, first, localOnly);
            if (order != null)
            {
                _nextOrderId++;
            }
            return order;
        }

        public DistrictEventRules.Snapshot DistrictEventView()
        {
            if (LanActive)
            {
                if (NetDistrictEvent == null)
                {
                    return null;
                }
                // Предсказание клиента меняет только отображение; фазы переключает Host.
                float elapsed = Mathf.Max(0f, Time.realtimeSinceStartup - _snapshotTime);
                DistrictEventRules.Snapshot view = NetDistrictEvent.Clone();
                if (view.Phase == "active")
                {
                    view.Remaining = Mathf.Max(0f, view.Remaining - elapsed);
                }
                else if (view.Phase == "waiting" || view.Phase == "cooldown")
                {
                    view.StartsIn = Mathf.Max(0f, view.StartsIn - elapsed);
                }
                return view;
            }
            DistrictEventRules.Snapshot snapshot = DistrictEventRules.Take(_soloElapsed, State == "playing" || State == "paused", EventConfig);
            snapshot.Delivered = _soloEventDelivered;
            snapshot.BonusMoney = _soloEventBonusMoney;
            return snapshot;
        }

        DistrictEventRules.OrderView OrderEventView()
        {
            if (LanActive)
            {
                if (NetOrderEvent == null || string.IsNullOrEmpty(NetOrderEvent.Id))
                {
                    return null;
                }
                float elapsed = Mathf.Max(0f, Time.realtimeSinceStartup - _snapshotTime);
                var view = new DistrictEventRules.OrderView
                {
                    Id = NetOrderEvent.Id, Name = NetOrderEvent.Name, BonusMultiplier = NetOrderEvent.BonusMultiplier,
                    Remaining = Mathf.Max(0f, NetOrderEvent.Remaining - elapsed), BonusMoney = NetOrderEvent.BonusMoney, BonusAvailable = NetOrderEvent.BonusAvailable,
                };
                if (view.Remaining <= 0f)
                {
                    view.BonusAvailable = false;
                    view.BonusMoney = 0;
                }
                return view;
            }
            return ActiveOrder == null ? null : DistrictEventRules.View(ActiveOrder, _soloElapsed, State == "playing" || State == "paused", EventConfig);
        }

        void AdvanceSoloEvent()
        {
            if (State != "playing")
            {
                return;
            }
            DistrictEventRules.Snapshot snapshot = DistrictEventView();
            bool transition = snapshot.Phase != _soloEventPhase || snapshot.Id != _soloEventId;
            _soloEventPhase = snapshot.Phase;
            _soloEventId = snapshot.Id;
            bool removed = false;
            for (int index = Orders.Count - 1; index >= 0; index--)
            {
                if (Orders[index].IsEventOrder && !DistrictEventRules.CanAccept(Orders[index], snapshot))
                {
                    Orders.RemoveAt(index);
                    removed = true;
                }
            }
            if (transition || removed)
            {
                FillOrders(false);
                if (snapshot.Phase == "active")
                {
                    Hud.Notify(string.Format("Обеденный час! Кофейня → офисы делового центра: +{0}% к деньгам за доставку в следующие {1} с.",
                        GS.RoundI((snapshot.BonusMultiplier - 1f) * 100f), Mathf.CeilToInt(snapshot.Remaining)));
                }
            }
        }

        void FillOrders(bool first)
        {
            DistrictEventRules.Snapshot snapshot = DistrictEventView();
            for (int index = Orders.Count - 1; index >= 0; index--)
            {
                if (Orders[index].IsEventOrder && !DistrictEventRules.CanAccept(Orders[index], snapshot))
                {
                    Orders.RemoveAt(index);
                }
            }
            int count = Mathf.Clamp(Cfg.I(Balance, "available_orders", 6), 1, 6);
            List<Order> normal = DistrictEventRules.NormalOrders(Orders);
            while (normal.Count < count)
            {
                bool localOnly = CityOrderRules.LocalOrderCount(normal, CityOrderConfig) < CityOrderConfig.MinimumLocalOrders;
                Order order = MakeOrder(first && normal.Count == 0, localOnly);
                if (order == null)
                {
                    break;
                }
                order = ExpansionDecorate(order);
                Orders.Add(order);
                normal.Add(order);
            }
            if (snapshot.Phase == "active")
            {
                int eventCount = Orders.Count - normal.Count;
                while (eventCount < EventConfig.AvailableOrders)
                {
                    Order order = DistrictEventRules.MakeOrder(_nextOrderId, City.PickupPoints, City.DeliveryPoints, Balance, snapshot, EventConfig, Orders);
                    if (order == null)
                    {
                        break;
                    }
                    _nextOrderId++;
                    Orders.Add(ExpansionDecorate(order));
                    eventCount++;
                }
            }
            foreach (Order order in Orders)
            {
                DistrictEventRules.PublishOrderFields(order, _soloElapsed, State == "playing", EventConfig);
            }
        }

        public void AcceptOrder(int orderId)
        {
            if (State != "playing")
            {
                return;
            }
            if (LanActive)
            {
                Lan.RequestAction("accept", new Dictionary<string, object> { { "id", orderId } });
                return;
            }
            if (ActiveOrder != null)
            {
                Hud.Notify("Сначала завершите текущий заказ или отмените его.");
                return;
            }
            for (int index = 0; index < Orders.Count; index++)
            {
                Order order = Orders[index];
                if (order.Id != orderId)
                {
                    continue;
                }
                if (!DistrictEventRules.CanAccept(order, DistrictEventView()))
                {
                    Orders.RemoveAt(index);
                    Hud.Notify("Обеденный час завершен. Выберите другой заказ.");
                    FillOrders(false);
                    return;
                }
                if (Profile.Level < order.RequiredLevel)
                {
                    Hud.Notify(string.Format("Этот тип заказа доступен с уровня {0}.", order.RequiredLevel));
                    return;
                }
                ActiveOrder = order.Clone();
                ActiveOrder.State = "Accepted";
                ActiveOrder.Remaining = ActiveOrder.TimeLimit;
                Audio.Play("order_accept");
                Orders.RemoveAt(index);
                FillOrders(false);
                City.SetObjective(ActiveOrder.PickupPosition, "Забрать: " + ActiveOrder.PickupName, GS.Hex("efb84e"));
                CloseModal();
                var lines = new List<string> { "Заказ принят. Идите к золотому маркеру и нажмите E." };
                lines.AddRange(ExpansionAccept());
                Hud.Notify(Lines(lines));
                UpdateHud();
                return;
            }
        }

        Vector3 TargetPosition()
        {
            if (ActiveOrder == null)
            {
                return Player.GamePosition;
            }
            return ActiveOrder.PickedUp ? ActiveOrder.DeliveryPosition : ActiveOrder.PickupPosition;
        }

        bool CanInteract()
        {
            if (ActiveOrder == null || State != "playing" || Modal.Length > 0 || Player.IsRiding)
            {
                return false;
            }
            if (!VehiclePlacement.IsNearFloor(Player.GamePosition))
            {
                return false;
            }
            Vector3 target = TargetPosition();
            Vector3 position = Player.GamePosition;
            if (new Vector2(position.x - target.x, position.z - target.z).magnitude > Cfg.F(Balance, "interaction_distance", 3.2f))
            {
                return false;
            }
            return !Physics.Linecast(GS.U(position + Vector3.up), GS.U(target + Vector3.up), Layers.WorldMask, QueryTriggerInteraction.Ignore);
        }

        void Interact()
        {
            if (State == "playing" && Modal.Length == 0 && !Player.IsRiding && NearGarage())
            {
                OpenGarage();
                return;
            }
            if (Player.IsRiding)
            {
                Hud.Notify("Остановитесь и нажмите F, чтобы слезть перед передачей коробки.");
                return;
            }
            if (!CanInteract())
            {
                return;
            }
            if (LanActive)
            {
                Lan.SendPose(NetworkPose());
                Lan.RequestAction("interact");
                return;
            }
            if (ActiveOrder.State == "Accepted")
            {
                ActiveOrder.State = "PickedUp";
                Audio.Play("pickup");
                Player.SetCarrying(true);
                var lines = new List<string> { !ExpansionHidden() ? "Коробка у вас. Доставьте её к бирюзовому маркеру." : "Коробка у вас. Ищите получателя по подсказке." };
                lines.AddRange(ExpansionPickup());
                SetDeliveryObjective();
                Hud.Notify(Lines(lines));
            }
            else if (ActiveOrder.State == "PickedUp")
            {
                CompleteDelivery();
            }
            UpdateHud();
        }

        void CompleteDelivery()
        {
            if (Player.IsRiding || ActiveOrder == null || !ActiveOrder.PickedUp)
            {
                return;
            }
            Order completed = ActiveOrder.Clone();
            int chainLeg = completed.ChainLeg;
            int money = 0;
            int xp = 0;
            int eventBonus = 0;
            if (chainLeg == 0)
            {
                money = completed.Reward;
                xp = completed.Xp;
                if (completed.IsExpress)
                {
                    money += GS.RoundI(completed.Remaining / Mathf.Max(0.01f, completed.TimeLimit) * 80f);
                    Profile.ExpressDeliveries++;
                }
                else if (completed.IsFragile)
                {
                    money += FragileRules.QualityBonus(completed);
                }
                eventBonus = DistrictEventRules.BonusForDelivery(completed, money, _soloElapsed, EventConfig);
                money += eventBonus;
                if (completed.IsEventOrder)
                {
                    _soloEventDelivered++;
                    _soloEventBonusMoney += eventBonus;
                    Stats.EventDeliveries++;
                    Stats.EventBonusMoney += eventBonus;
                }
            }
            ShiftDirector.DeliveryResult expansion = ExpansionDeliver(completed, money, xp);
            if (expansion != null)
            {
                money = Mathf.Max(0, money + expansion.ExtraMoney);
                xp = Mathf.Max(0, xp + expansion.ExtraXp);
            }
            ShiftDirector.ChainStop nextStop = expansion != null ? expansion.ContinueTo : null;
            if (nextStop == null)
            {
                ActiveOrder = null;
                Navigation.Clear();
            }
            int previousLevel = Profile.Level;
            Profile.Money = System.Math.Min(Profile.MaxValue, Profile.Money + money);
            Profile.Xp = System.Math.Min(Profile.MaxValue, Profile.Xp + xp);
            Profile.TotalDeliveries++;
            Profile.TotalMoneyEarned += money;
            Profile.Level = Profile.LevelForXp(Profile.Xp, LevelStep);
            Profile.Rank = Profile.RankForLevel(Profile.Level);
            Stats.Deliveries++;
            Stats.Money += money;
            Stats.Xp += xp;
            Stats.BestDelivery = System.Math.Max(Stats.BestDelivery, money);
            Profile.BestShift = System.Math.Max(Profile.BestShift, Stats.Money);
            if (nextStop == null)
            {
                Player.SetCarrying(false);
                City.ClearObjective();
            }
            else
            {
                ContinueChain(nextStop);
            }
            bool saved = SaveProfile();
            Audio.Play("delivery");
            if (Profile.Level > previousLevel)
            {
                Audio.Play("level_up");
            }
            string eventNotice = eventBonus > 0 ? string.Format(" · Бонус обеденного часа +{0} ₸", eventBonus)
                : (completed.IsEventOrder && chainLeg == 0 ? " · Заказ события: обычная награда" : "");
            var lines = new List<string>
            {
                string.Format("Доставка завершена! +{0} ₸ · +{1} XP{2}{3}", money, xp, eventNotice,
                    Profile.Level > previousLevel ? string.Format(" · Новый уровень {0}!", Profile.Level) : ""),
            };
            if (expansion != null)
            {
                lines.AddRange(expansion.Messages);
            }
            Hud.Notify(Lines(lines));
            if (!saved)
            {
                Hud.Notify("Доставка засчитана, но файл прогресса не удалось записать.");
            }
            FillOrders(false);
            UpdateHud();
        }

        public void AbandonOrder(bool expired = false)
        {
            if (LanActive)
            {
                if (State == "playing")
                {
                    Lan.RequestAction("abandon");
                }
                return;
            }
            if (ActiveOrder == null)
            {
                return;
            }
            var lines = new List<string> { expired ? "Время экспресс-заказа вышло. Возьмите новый заказ." : "Заказ отменён. За завершённые доставки прогресс сохранён." };
            lines.AddRange(ExpansionFail(expired));
            ActiveOrder = null;
            Navigation.Clear();
            Player.SetCarrying(false);
            City.ClearObjective();
            Hud.Notify(Lines(lines));
            UpdateHud();
        }

        void UpdateHud()
        {
            HudModel m = Model;
            m.OrderTitle = "Готовы к следующей доставке?";
            m.OrderStatus = "Откройте заказы клавишей Tab";
            m.TargetName = "";
            m.Interaction = "Tab — выбрать заказ";
            m.Distance = 0f;
            Vector3 guidance = GuidanceTarget();
            if (ActiveOrder != null)
            {
                m.OrderTitle = ActiveOrder.TypeName + " · " + (!ExpansionIsMystery() ? ActiveOrder.Title : ActiveOrder.PickupName + " → адрес по подсказке");
                bool picked = ActiveOrder.PickedUp;
                m.OrderStatus = picked ? "Доставьте коробку клиенту" : "Заберите коробку";
                if (ExpansionOn() && Director.HasActiveOrder && Director.Active.Customer != null)
                {
                    string customer = Director.Active.Customer.Name;
                    m.OrderStatus = picked ? "Вручите: " + customer : "Заберите коробку · " + customer;
                }
                m.TargetName = picked ? ActiveOrder.DeliveryName : ActiveOrder.PickupName;
                if (picked && ExpansionHidden())
                {
                    m.TargetName = string.Format("Где-то в районе «{0}»", string.IsNullOrEmpty(ActiveOrder.DeliveryDistrict) ? "города" : ActiveOrder.DeliveryDistrict);
                }
                if (ActiveOrder.IsExpress)
                {
                    m.OrderStatus += string.Format(" · осталось {0} с", Mathf.CeilToInt(ActiveOrder.Remaining));
                }
                m.OrderStatus += ExpansionStatus();
                m.Interaction = CanInteract() ? (picked ? "E — передать коробку" : "E — забрать коробку") : "Идите к маркеру · M — карта";
            }
            string vehicleName = ActiveVehicleName();
            if (Player.IsRiding)
            {
                m.Interaction = "W/S — газ / тормоз · A/D — поворот · F — выйти после остановки";
                if (vehicleName == "car")
                {
                    m.Interaction += " · Space — ручной тормоз";
                }
                else if (vehicleName == "airplane")
                {
                    m.Interaction = "WASD — полёт · Space ↑ · Ctrl ↓";
                    m.Interaction += Player.RidingVehicle.CanDisembark() && Mathf.Abs(Player.RidingVehicle.Speed) <= 1.5f ? " · F — выйти" : " · F — после посадки";
                }
            }
            else if (NearGarage())
            {
                m.Interaction = "E — открыть гараж";
            }
            else
            {
                int nearest = NearestVehicleOwner();
                if (nearest >= 0)
                {
                    m.Interaction = nearest == LocalOwner ? "F — сесть в свой транспорт" : "Этот транспорт принадлежит другому курьеру";
                }
            }
            string routeKey = ActiveOrder == null ? "" : ActiveOrder.Id + ":" + ActiveOrder.State + ":" + guidance.ToString("F1");
            m.Navigation = Navigation.Guidance(Player.GamePosition, guidance, routeKey, vehicleName);
            if (ActiveOrder != null)
            {
                m.Distance = m.Navigation.Distance;
            }
            List<Dictionary<string, object>> incoming;
            Dictionary<string, object> outgoing;
            HandoffView(out incoming, out outgoing);
            m.HandoffCandidates = HandoffCandidates();
            if (incoming.Count > 0 && !Player.IsRiding)
            {
                m.Interaction = "Tab — друг предлагает посылку · подтвердите передачу";
            }
            else if (m.HandoffCandidates.Count > 0)
            {
                m.Interaction += " · Tab — передать другу";
            }
            m.OtherPlayers.Clear();
            foreach (KeyValuePair<int, CourierController> entry in RemotePlayers)
            {
                if (entry.Value == null)
                {
                    continue;
                }
                CourierController avatar = entry.Value;
                m.OtherPlayers.Add(new OtherPlayer
                {
                    Id = entry.Key, Name = Lan.MemberName(entry.Key), Position = avatar.GamePosition,
                    Yaw = avatar.IsRiding ? avatar.RidingVehicle.Yaw : avatar.FacingYaw,
                    ActiveVehicle = avatar.IsRiding ? avatar.RidingVehicle.Id : "walking",
                });
            }
            m.VehicleHealth = Player.IsRiding ? Player.RidingVehicle.CombatHealth : AircraftCombat.MaxHealth;
            m.AirKills = NetAirKills;
            m.AirLosses = NetAirLosses;
            m.PlayerYaw = Player.IsRiding ? Player.RidingVehicle.Yaw : Player.FacingYaw;
            m.MapHeading = CameraHeading();
            m.PlayerPosition = Player.GamePosition;
            m.TargetPosition = guidance;
            m.HasTarget = ActiveOrder != null;
            m.TargetFuzzy = ExpansionHidden();
            m.TargetPicked = ActiveOrder != null && ActiveOrder.PickedUp;
            m.ActiveVehicle = vehicleName;
            m.VehicleSpeed = Player.IsRiding ? Mathf.Abs(Player.RidingVehicle.Speed) : 0f;
            m.VehicleAltitude = Player.IsRiding ? Mathf.Max(0f, Player.RidingVehicle.GamePosition.y) : 0f;
            m.VehicleGrounded = !Player.IsRiding || (Player.RidingVehicle.CanDisembark() && VehiclePlacement.IsNearFloor(Player.RidingVehicle.GamePosition));
            m.OrderType = ActiveOrder != null ? ActiveOrder.Type : "";
            m.Quality = ActiveOrder != null ? ActiveOrder.Quality : 100f;
            m.QualityBonus = ActiveOrder != null ? FragileRules.QualityBonus(ActiveOrder) : 0;
            m.QualityBonusMax = ActiveOrder != null ? ActiveOrder.QualityBonusMax : 0;
            m.DistrictEvent = DistrictEventView();
            m.OrderEvent = OrderEventView();
            m.ExpansionLine = "";
            m.ExpansionContracts.Clear();
            if (ExpansionOn())
            {
                float rating = ProgressionRules.AverageRating(Director.RatingHistory);
                m.ExpansionLine = string.Format("Серия {0} · рейтинг {1}★", Director.Streak, rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                m.ExpansionContracts.AddRange(Director.ContractsLines());
            }
            AircraftAim(out m.AimVisible, out m.AimScreen);
            m.CanFire = CanFireAircraft();
        }

        // --- Окна -----------------------------------------------------------------------------

        public void OpenOrders()
        {
            if (State != "playing" || Modal == "cheats" || Modal == "customization" || Modal == "settings")
            {
                return;
            }
            Modal = "orders";
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
            if (!LanActive)
            {
                foreach (Order order in Orders)
                {
                    DistrictEventRules.PublishOrderFields(order, _soloElapsed, State == "playing", EventConfig);
                }
            }
        }

        public void OpenMap()
        {
            if (State != "playing" || Modal == "cheats" || Modal == "customization" || Modal == "settings")
            {
                return;
            }
            Modal = "map";
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
            UpdateHud();
        }

        public void CloseModal()
        {
            DismissCheats();
            _customizationReturnModal = "";
            Modal = "";
            if (State == "playing")
            {
                SetGameplayControls(true);
                Player.SetMouseCaptured(true);
            }
        }

        public void Pause()
        {
            if (State != "playing")
            {
                return;
            }
            DismissCheats();
            _customizationReturnModal = "";
            Modal = "";
            State = "paused";
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
        }

        public void Resume()
        {
            if (State != "paused" || Modal.Length > 0)
            {
                return;
            }
            State = "playing";
            SetGameplayControls(true);
            Player.SetMouseCaptured(true);
        }

        void EndShift()
        {
            DismissSettings();
            DismissCheats();
            State = "results";
            _soloEventPhase = "ended";
            for (int index = Orders.Count - 1; index >= 0; index--)
            {
                if (Orders[index].IsEventOrder)
                {
                    Orders.RemoveAt(index);
                }
            }
            Modal = "";
            Stats.TimeUsed = Cfg.F(Balance, "shift_seconds", 900f) - ShiftRemaining;
            RecordBestShift();
            ActiveOrder = null;
            Navigation.Clear();
            Player.SetCarrying(false);
            City.ClearObjective();
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
            Stats.DistrictEvent = DistrictEventView();
            Stats.ExpansionLines = ExpansionEnd();
        }

        void RecordBestShift()
        {
            Profile.BestShift = System.Math.Max(Profile.BestShift, Stats.Money);
            SaveProfile();
        }

        public void ReturnToMainMenu()
        {
            if (LanActive)
            {
                LeaveLan();
                return;
            }
            DismissSettings();
            DismissCheats();
            if (State == "playing" || State == "paused")
            {
                RecordBestShift();
            }
            FinishReturnToMenu();
        }

        void FinishReturnToMenu()
        {
            DismissSettings();
            DismissCheats();
            State = "menu";
            Modal = "";
            _hasLanStarted = false;
            _lastRevision = -1;
            LanConnecting = false;
            ActiveOrder = null;
            Navigation.Clear();
            Orders.Clear();
            ClearNetworkViews();
            ClearVehicles();
            ClearRemotePlayers();
            City.ClearObjective();
            Player.SetCarrying(false);
            Player.SetNetworkIdentity(Profile.PlayerName, 0);
            ApplyProfileAppearance();
            Player.ResetAt(City.SpawnPosition);
            Player.SetViewDirection(Mathf.PI);
            Player.SetControlsEnabled(false);
            Player.SetMouseCaptured(false);
        }

        public void QuitGame()
        {
            DismissSettings();
            DismissCheats();
            RecordBestShift();
            if (LanActive)
            {
                _closingLan = true;
                Lan.Leave(LanHost ? "Host отключился." : "");
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // --- Настройки ------------------------------------------------------------------------

        public void OpenSettings()
        {
            if (Modal == "cheats" || Modal == "customization")
            {
                return;
            }
            if (State == "playing")
            {
                Pause();
            }
            if ((State != "menu" && State != "paused") || Modal == "settings")
            {
                return;
            }
            Modal = "settings";
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
            Hud.SettingsNotice = "";
            Hud.ReloadSettingsDraft();
        }

        public void ApplySettings(GameSettings candidate)
        {
            if (Modal != "settings")
            {
                return;
            }
            bool pending = Settings.ApplyCandidate(candidate);
            if (Settings.LastError.Length > 0)
            {
                Hud.SettingsNotice = Settings.LastError;
            }
            else if (!pending)
            {
                Hud.ReloadSettingsDraft();
                Hud.SettingsNotice = "Настройки сохранены.";
            }
        }

        public void ConfirmSettingsPreview()
        {
            if (Modal != "settings" || !Settings.HasPendingPreview)
            {
                return;
            }
            bool saved = Settings.ConfirmPreview();
            string message = saved ? "Настройки сохранены." : Settings.LastError;
            Hud.SettingsNotice = message.Length > 0 ? message : "Время подтверждения вышло. Настройки экрана возвращены.";
            Hud.ReloadSettingsDraft();
        }

        public void RevertSettingsPreview()
        {
            if (Modal != "settings" || !Settings.HasPendingPreview)
            {
                return;
            }
            Settings.CancelPreview();
            Hud.ReloadSettingsDraft();
            Hud.SettingsNotice = "Настройки экрана возвращены.";
        }

        public void CloseSettings()
        {
            if (Modal != "settings")
            {
                return;
            }
            DismissSettings();
        }

        void DismissSettings()
        {
            if (Settings != null && Settings.HasPendingPreview)
            {
                Settings.CancelPreview();
            }
            if (Modal == "settings")
            {
                Modal = "";
            }
        }

        // --- Профиль ----------------------------------------------------------------------------

        bool SaveProfile()
        {
            if (_expansionRunning && Director != null)
            {
                Profile.Expansion = Director.ExportProfile();
            }
            return ProfileStore.Save(Profile);
        }

        public string ActiveVehicleName()
        {
            return Player.IsRiding ? Player.RidingVehicle.Id : "walking";
        }

        bool NearGarage()
        {
            return VehiclePlacement.CanUseGarage(Player.GamePosition);
        }

        bool NearOwnVehicle()
        {
            return Vehicle != null && Vector3.Distance(Player.GamePosition, Vehicle.GamePosition) <= 2.8f;
        }

        void SetGameplayControls(bool enabled)
        {
            if (!enabled)
            {
                _fireArmed = false;
                Audio.StopGameplay();
            }
            Player.SetControlsEnabled(enabled);
            if (Vehicle != null)
            {
                Vehicle.SetControlsEnabled(enabled && Vehicle.Occupied);
            }
        }

        // --- Чит-коды ---------------------------------------------------------------------------

        bool CanUseCheats()
        {
            if (!LanActive)
            {
                return State == "menu" || State == "playing" || State == "paused";
            }
            return (State == "playing" || State == "paused") && Lan.Phase == "playing";
        }

        public void OpenCheats()
        {
            if (Modal == "cheats")
            {
                return;
            }
            if (!CanUseCheats())
            {
                Hud.Notify("Чит-коды доступны в профиле перед подключением и во время активной смены.");
                return;
            }
            if (Modal == "settings" || Settings.HasPendingPreview)
            {
                Hud.Notify("Сначала закройте настройки и подтвердите или отмените изменения экрана.");
                return;
            }
            _cheatReturnModal = Modal;
            _cheatReturnCustomizationModal = _customizationReturnModal;
            Modal = "cheats";
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
            Hud.OpenCheats();
        }

        public void CloseCheats()
        {
            if (Modal != "cheats")
            {
                return;
            }
            string previous = _cheatReturnModal;
            string previousCustomization = _cheatReturnCustomizationModal;
            DismissCheats();
            if (previous == "customization" && CanEditCosmetics())
            {
                Modal = "customization";
                _customizationReturnModal = previousCustomization;
            }
            else if (State == "playing")
            {
                if (previous == "garage" && !Player.IsRiding && NearGarage()) OpenGarage();
                else if (previous == "orders") OpenOrders();
                else if (previous == "map") OpenMap();
                else CloseModal();
            }
        }

        void DismissCheats()
        {
            if (Modal == "cheats")
            {
                Modal = "";
            }
            _cheatReturnModal = "";
            _cheatReturnCustomizationModal = "";
        }

        public void SubmitCheatCode(string raw)
        {
            if (Modal != "cheats" || !CanUseCheats())
            {
                return;
            }
            if (LanActive)
            {
                if (CheatCodes.Normalize(raw).Length == 0)
                {
                    Hud.SetCheatNotice("Введите код длиной от 1 до 64 символов без переносов строк.", true);
                    return;
                }
                Hud.SetCheatNotice("Код отправлен Host…", false);
                // Клиент отправляет только сам код; суммы и цели Host не принимает.
                Lan.RequestAction("cheat_code", new Dictionary<string, object> { { "code", raw ?? "" } });
                return;
            }
            int previousLevel = Profile.Level;
            CheatCodes.Result result = CheatCodes.Apply(Profile, raw, LevelStep);
            string message = result.Message;
            if (result.Changed)
            {
                bool saved = SaveProfile();
                if (Profile.Level > previousLevel)
                {
                    Audio.Play("level_up");
                }
                if (!saved)
                {
                    message += " Профиль не удалось записать: проверьте папку сохранений.";
                }
            }
            Hud.SetCheatNotice(message, !result.Ok);
        }

        // --- Стиль ---------------------------------------------------------------------------------

        public bool CanEditCosmetics()
        {
            if (!LanActive && State == "menu")
            {
                return true;
            }
            return (State == "playing" || State == "paused") && !Player.IsRiding && NearGarage() && (!LanActive || Lan.Phase == "playing");
        }

        public void OpenCustomization()
        {
            if (Modal == "cheats" || Modal == "settings")
            {
                return;
            }
            if (!CanEditCosmetics())
            {
                Hud.Notify("Стиль доступен в профиле перед подключением или в гараже пешком.");
                return;
            }
            _customizationReturnModal = Modal;
            Modal = "customization";
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
            Hud.OpenCustomization();
        }

        public void CloseCustomization()
        {
            if (Modal != "customization")
            {
                return;
            }
            string previous = _customizationReturnModal;
            _customizationReturnModal = "";
            Modal = "";
            if (State == "playing" && previous == "garage" && NearGarage() && !Player.IsRiding)
            {
                OpenGarage();
            }
            else if (State == "playing")
            {
                CloseModal();
            }
        }

        public void CosmeticAction(string category, string id, bool purchasing)
        {
            if (Modal != "customization" || !CanEditCosmetics())
            {
                return;
            }
            if (LanActive)
            {
                Lan.RequestAction(purchasing ? "cosmetic_buy" : "cosmetic_select", new Dictionary<string, object> { { "category", category }, { "id", id } });
                return;
            }
            CosmeticCatalog.Result result = purchasing ? CosmeticCatalog.Buy(Profile, category, id) : CosmeticCatalog.Select(Profile, category, id);
            string message = result.Message;
            if (result.Changed)
            {
                ApplyProfileAppearance();
                bool saved = SaveProfile();
                CosmeticItem item = CosmeticCatalog.GetItem(category, id);
                if (purchasing && result.Ok && item != null && item.Price > 0)
                {
                    Audio.Play("purchase");
                }
                if (!saved)
                {
                    message += " Профиль не удалось записать: проверьте папку сохранений.";
                }
            }
            Hud.SetCustomizationNotice(message, !result.Ok);
        }

        void ApplyProfileAppearance()
        {
            CosmeticCatalog.SanitizeProfile(Profile);
            Player.ApplyAppearance(Profile.Appearance);
            if (Vehicle != null)
            {
                Vehicle.ApplyAppearance(Profile.Appearance);
            }
        }

        public void RenameCourier(string raw)
        {
            if (LanActive)
            {
                Hud.SetCustomizationNotice("Ник меняется вне сетевой комнаты: выйдите в главное меню или впишите имя при входе в комнату.", true);
                return;
            }
            string cleaned = (raw ?? "").Replace("\n", " ").Replace("\r", " ").Replace("\t", " ").Trim();
            while (cleaned.Contains("  "))
            {
                cleaned = cleaned.Replace("  ", " ");
            }
            if (cleaned.Length < 2 || cleaned.Length > MaxPlayerNameLength)
            {
                Hud.SetCustomizationNotice(string.Format("Ник — от 2 до {0} символов.", MaxPlayerNameLength), true);
                return;
            }
            if (cleaned == Profile.PlayerName)
            {
                Hud.SetCustomizationNotice("Этот ник уже выбран.", false);
                return;
            }
            Profile.PlayerName = cleaned;
            bool saved = SaveProfile();
            Player.SetNetworkIdentity(cleaned, 0);
            if (Vehicle != null)
            {
                Vehicle.SetNetworkIdentity(cleaned);
            }
            Hud.SetCustomizationNotice(saved ? "Ник сохранён: " + cleaned : "Ник изменён, но профиль не удалось записать. Проверьте папку сохранений.", !saved);
        }

        // --- Гараж и транспорт ---------------------------------------------------------------------

        void OpenGarage()
        {
            if (State != "playing" || Modal == "cheats" || Modal == "customization" || Modal == "settings" || Player.IsRiding || !NearGarage())
            {
                return;
            }
            Modal = "garage";
            SetGameplayControls(false);
            Player.SetMouseCaptured(false);
        }

        public void BuyVehicle(string type)
        {
            if (State != "playing")
            {
                return;
            }
            if (LanActive)
            {
                Lan.RequestAction("vehicle_buy", new Dictionary<string, object> { { "type", type } });
                return;
            }
            VehicleDef definition;
            if (Player.IsRiding || !NearGarage() || !VehicleDefs.TryGetValue(type, out definition))
            {
                Hud.Notify("Для покупки подойдите к гаражу пешком и нажмите E.");
                return;
            }
            string label = VehicleCatalog.Label(type);
            if (Profile.OwnedVehicles.Contains(type))
            {
                Hud.Notify(label + " уже куплен.");
                return;
            }
            if (Profile.Level < definition.RequiredLevel)
            {
                Hud.Notify(string.Format("{0} открывается на уровне {1}.", label, definition.RequiredLevel));
                return;
            }
            if (Profile.Money < definition.Price)
            {
                Hud.Notify(string.Format("Недостаточно денег: {0} стоит {1} ₸.", label.ToLowerInvariant(), definition.Price));
                return;
            }
            float yaw = Player.FacingYaw;
            Vector3? parking = VehiclePlacement.FindSpawn(Player.GamePosition, yaw, null, definition);
            if (!parking.HasValue)
            {
                Hud.Notify("Рядом нет места для транспорта. Отойдите от стены.");
                return;
            }
            Profile.OwnedVehicles.Add(type);
            Profile.SelectedVehicle = type;
            Profile.Money -= definition.Price;
            PlaceVehicle(type, parking.Value, yaw);
            bool saved = SaveProfile();
            Audio.Play("purchase");
            Hud.Notify(saved ? label + " куплен! Закройте гараж и нажмите F возле него." : label + " куплен, но профиль не удалось записать. Проверьте доступ к папке сохранений.");
            UpdateHud();
        }

        public void SpawnVehicle(string type)
        {
            if (State != "playing")
            {
                return;
            }
            if (LanActive)
            {
                Lan.RequestAction("vehicle_spawn", new Dictionary<string, object> { { "type", type } });
                return;
            }
            VehicleDef definition;
            if (Player.IsRiding || !NearGarage() || !VehicleDefs.TryGetValue(type, out definition) || !Profile.OwnedVehicles.Contains(type))
            {
                Hud.Notify("Купленный транспорт можно вызвать у гаража пешком.");
                return;
            }
            if (Profile.Level < definition.RequiredLevel)
            {
                Hud.Notify("Ваш уровень пока не позволяет использовать этот транспорт.");
                return;
            }
            float yaw = Player.FacingYaw;
            Vector3? parking = VehiclePlacement.FindSpawn(Player.GamePosition, yaw, null, definition);
            if (!parking.HasValue)
            {
                Hud.Notify("Нет свободного места возле курьера.");
                return;
            }
            Profile.SelectedVehicle = type;
            PlaceVehicle(type, parking.Value, yaw);
            bool saved = SaveProfile();
            Hud.Notify(saved ? VehicleCatalog.Label(type) + " рядом. Закройте гараж и нажмите F." : "Транспорт подан, но профиль не удалось записать.");
            UpdateHud();
        }

        void PlaceVehicle(string type, Vector3 position, float yaw)
        {
            if (Vehicle != null && Vehicle.Id != type)
            {
                RemoveVehicle();
            }
            if (Vehicle == null)
            {
                Vehicle = VehicleController.Create(VehicleDefs[type], position, yaw, Profile.Appearance);
                Vehicle.Impact += OnVehicleImpact;
                Vehicle.SetNetworkIdentity(Profile.PlayerName);
            }
            else
            {
                Vehicle.ResetAt(position, yaw);
            }
            Vehicle.SetOccupied(false);
            Vehicle.SetControlsEnabled(false);
        }

        void ToggleVehicle()
        {
            if (State != "playing" || Modal.Length > 0)
            {
                return;
            }
            if (LanActive)
            {
                int requested = Player.IsRiding ? LocalOwner : NearestVehicleOwner();
                if (requested < 0)
                {
                    Hud.Notify("Подойдите к своему транспорту. Его можно купить у гаража.");
                    return;
                }
                Lan.SendPose(NetworkPose());
                Lan.RequestAction("vehicle_toggle", new Dictionary<string, object> { { "owner_id", requested } });
                return;
            }
            if (!Player.IsRiding && !NearOwnVehicle())
            {
                Hud.Notify("Подойдите к своему транспорту. Его можно купить у гаража.");
                return;
            }
            VehicleController vehicle = Vehicle;
            if (!Player.IsRiding && Profile.Level < vehicle.Definition.RequiredLevel)
            {
                Hud.Notify("Ваш уровень пока не позволяет использовать этот транспорт.");
                return;
            }
            if (Player.IsRiding)
            {
                if (!vehicle.CanDisembark() || !VehiclePlacement.IsNearFloor(vehicle.GamePosition))
                {
                    Hud.Notify("Для выхода сначала приземлитесь на свободную площадку и остановитесь.");
                    return;
                }
                if (Mathf.Abs(vehicle.Speed) > 1.5f)
                {
                    Hud.Notify("Сначала остановите транспорт клавишей S.");
                    return;
                }
                Vector3? exit = VehiclePlacement.FindExit(vehicle.GamePosition, vehicle.Yaw, null, vehicle.Definition);
                if (!exit.HasValue)
                {
                    Hud.Notify("Рядом нет безопасного места для выхода. Отъедьте от стены.");
                    return;
                }
                Player.SetRidingVehicle(null);
                vehicle.SetOccupied(false);
                vehicle.SetControlsEnabled(false);
                Player.Teleport(exit.Value);
            }
            else
            {
                if (ExpansionOn() && !Director.CanUseVehicle(vehicle.Id))
                {
                    Hud.Notify("Тяжёлую посылку на этом транспорте не увезти. Несите пешком или возьмите скутер или автомобиль.");
                    return;
                }
                if (!vehicle.CanDisembark() || !VehiclePlacement.IsNearFloor(vehicle.GamePosition))
                {
                    Hud.Notify("Сесть в транспорт можно после его приземления.");
                    return;
                }
                if (Vector3.Distance(Player.GamePosition, vehicle.GamePosition) > 2.8f || !VehiclePlacement.HasLineOfSight(Player.GamePosition, vehicle.GamePosition))
                {
                    Hud.Notify("Подойдите ближе к своему транспорту.");
                    return;
                }
                if (!VehiclePlacement.VehicleIsFree(vehicle.GamePosition, vehicle.Yaw, vehicle.Definition))
                {
                    Hud.Notify("Транспорт заблокирован. Подайте его снова в гараже.");
                    return;
                }
                vehicle.SetOccupied(true);
                Player.SetRidingVehicle(vehicle);
            }
            SetGameplayControls(true);
            UpdateHud();
        }

        void SpawnOwnedVehicleAtStart()
        {
            string type = Profile.SelectedVehicle;
            VehicleDef definition;
            if (string.IsNullOrEmpty(type) || !VehicleDefs.TryGetValue(type, out definition) || !Profile.OwnedVehicles.Contains(type) || Profile.Level < definition.RequiredLevel)
            {
                return;
            }
            Vector3? parking = VehiclePlacement.FindSpawn(City.SpawnPosition, Mathf.PI, null, definition);
            if (parking.HasValue)
            {
                PlaceVehicle(type, parking.Value, Mathf.PI);
            }
        }

        void OnVehicleImpact(float normalSpeed)
        {
            if (LanActive || State != "playing" || Modal.Length > 0 || !Player.IsRiding || ActiveOrder == null)
            {
                return;
            }
            long now = (long)(Time.realtimeSinceStartup * 1000f);
            if (FragileRules.ApplyImpact(ActiveOrder, normalSpeed, now, Balance))
            {
                Hud.Notify(string.Format("Хрупкий груз: состояние {0}% · бонус {1} ₸", GS.RoundI(ActiveOrder.Quality), FragileRules.QualityBonus(ActiveOrder)));
                UpdateHud();
            }
        }

        void RemoveVehicle()
        {
            if (Vehicle == null)
            {
                return;
            }
            if (Player.RidingVehicle == Vehicle)
            {
                Player.SetRidingVehicle(null);
            }
            Vehicle.Impact -= OnVehicleImpact;
            Destroy(Vehicle.gameObject);
            Vehicle = null;
        }

        void ClearVehicles()
        {
            _fireArmed = false;
            _lastFireTime = -10f;
            _lastShotId = 0;
            _soloShotId = 0;
            _generationFloor.Clear();
            NetAirKills = 0;
            NetAirLosses = 0;
            Tracers.Clear();
            Audio.StopGameplay();
            RemoveVehicle();
            foreach (int owner in new List<int>(RemoteVehicles.Keys))
            {
                RemoveVehicleFor(owner);
            }
        }

        // --- Самолёт: стрельба трассерами (одиночный режим) -----------------------------------------

        bool CanFireAircraft()
        {
            if (State != "playing" || Modal.Length > 0 || !Player.IsRiding || Cursor.lockState != CursorLockMode.Locked)
            {
                return false;
            }
            VehicleController vehicle = Player.RidingVehicle;
            return vehicle.IsAirplane && vehicle == Vehicle && vehicle.ControlsEnabled && vehicle.Occupied && vehicle.GamePosition.y >= AircraftCombat.MinCombatAltitude && vehicle.CombatHealth > 0;
        }

        void UpdateAircraftFire()
        {
            if (!CanFireAircraft())
            {
                _fireArmed = false;
                return;
            }
            if (_fireArmed && Keys.Fire())
            {
                RequestAircraftFire();
            }
        }

        void RequestAircraftFire()
        {
            if (!CanFireAircraft())
            {
                return;
            }
            float now = Time.time;
            if (now - _lastFireTime < AircraftCombat.Cooldown)
            {
                return;
            }
            _lastFireTime = now;
            VehicleController vehicle = Player.RidingVehicle;
            if (LanActive)
            {
                // Host сначала получает свежую позу. Цель, урон и направление клиент не передаёт.
                Lan.SendPose(NetworkPose());
                Lan.RequestAction("aircraft_fire", new Dictionary<string, object> { { "generation", vehicle.Generation } });
                return;
            }
            Vector3 origin = AircraftCombat.Muzzle(vehicle.GamePosition, vehicle.Yaw);
            Vector3 endpoint = origin + AircraftCombat.ShotDirection(vehicle.Yaw) * AircraftCombat.Range;
            RaycastHit hit;
            if (Physics.Linecast(GS.U(origin), GS.U(endpoint), out hit, Layers.SolidMask, QueryTriggerInteraction.Ignore))
            {
                endpoint = GS.G(hit.point);
            }
            Vector3 nose = vehicle.GamePosition + Vector3.up * AircraftCombat.MuzzleHeight;
            if (Physics.Linecast(GS.U(nose), GS.U(origin), out hit, Layers.SolidMask, QueryTriggerInteraction.Ignore))
            {
                origin = GS.G(hit.point);
                endpoint = origin;
            }
            _soloShotId++;
            if (Tracers.Show(origin, endpoint))
            {
                Audio.Play("aircraft_fire");
            }
        }

        void AircraftAim(out bool visible, out Vector2 screen)
        {
            visible = false;
            screen = Vector2.zero;
            if (!Player.IsRiding || !Player.RidingVehicle.IsAirplane || Player.Rig == null)
            {
                return;
            }
            VehicleController vehicle = Player.RidingVehicle;
            Vector3 muzzle = AircraftCombat.Muzzle(vehicle.GamePosition, vehicle.Yaw);
            Vector3 direction = AircraftCombat.ShotDirection(vehicle.Yaw);
            float distance = AircraftCombat.Range;
            RaycastHit hit;
            if (Physics.Raycast(GS.U(muzzle), GS.U(direction), out hit, distance, Layers.SolidMask, QueryTriggerInteraction.Ignore))
            {
                distance = hit.distance;
            }
            // Прицел ставится на первое видимое попадание; урон всё равно проверяет Host.
            foreach (VehicleController other in RemoteVehicles.Values)
            {
                if (other == null || !other.IsAirplane || !other.Occupied || other.GamePosition.y < AircraftCombat.MinCombatAltitude || other.CombatHealth <= 0)
                {
                    continue;
                }
                distance = Mathf.Min(distance, AircraftCombat.RayHitDistance(muzzle, direction, other.GamePosition, other.Yaw, other.Definition));
            }
            Vector3 point = Player.Rig.Camera.WorldToScreenPoint(GS.U(muzzle + direction * distance));
            if (point.z <= 0f)
            {
                return;
            }
            screen = new Vector2(point.x, Screen.height - point.y);
            visible = new Rect(24f, 24f, Screen.width - 48f, Screen.height - 48f).Contains(screen);
        }

        float CameraHeading()
        {
            if (Player.Rig == null)
            {
                return 0f;
            }
            Vector3 forward = GS.G(Player.Rig.transform.forward);
            if (new Vector2(forward.x, forward.z).magnitude < 0.001f)
            {
                return 0f;
            }
            return Mathf.Atan2(-forward.x, -forward.z);
        }

        // --- Расширенная смена (клиенты, серии, контракты, происшествия) ---------------------------

        bool ExpansionOn()
        {
            return _expansionRunning && Director != null && !LanActive;
        }

        static string Lines(List<string> values)
        {
            var builder = new StringBuilder();
            foreach (string value in values)
            {
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }
                if (builder.Length > 0)
                {
                    builder.Append('\n');
                }
                builder.Append(value);
            }
            return builder.ToString();
        }

        List<string> ExpansionBegin()
        {
            _expansionRunning = false;
            _expansionTick = 0f;
            Player.Limits = MovementLimits.Default;
            if (!ExpansionEnabled)
            {
                return new List<string>();
            }
            List<string> messages = Director.StartShift(ExpansionConfig, Profile.Expansion ?? new Dictionary<string, object>(), Profile.Level,
                Random.Range(int.MinValue, int.MaxValue), Cfg.F(Balance, "shift_seconds", 900f), CityLayout.Districts);
            _expansionRunning = true;
            return messages;
        }

        List<string> ExpansionEnd()
        {
            if (!ExpansionOn())
            {
                _expansionRunning = false;
                return new List<string>();
            }
            List<string> lines = Director.EndShift();
            Profile.Expansion = Director.ExportProfile();
            SaveProfile();
            _expansionRunning = false;
            Player.Limits = MovementLimits.Default;
            return lines.Count > 8 ? lines.GetRange(0, 8) : lines;
        }

        Order ExpansionDecorate(Order order)
        {
            return ExpansionOn() ? Director.Decorate(order) : order;
        }

        List<string> ExpansionAccept()
        {
            return ExpansionOn() ? Director.Accept(ActiveOrder, _soloElapsed, ActiveVehicleName()) : new List<string>();
        }

        List<string> ExpansionPickup()
        {
            return ExpansionOn() ? Director.Pickup(_soloElapsed) : new List<string>();
        }

        ShiftDirector.DeliveryResult ExpansionDeliver(Order completed, int money, int xp)
        {
            if (!ExpansionOn() || !Director.HasActiveOrder)
            {
                return null;
            }
            int quality = completed.IsFragile ? GS.RoundI(completed.Quality) : -1;
            return Director.Deliver(_soloElapsed, money, xp, quality, "walking", City.DeliveryPoints);
        }

        List<string> ExpansionFail(bool expired)
        {
            if (!ExpansionOn() || !Director.HasActiveOrder)
            {
                return new List<string>();
            }
            return expired ? Director.Expire() : Director.Abandon();
        }

        void ExpansionProcess(float delta)
        {
            if (!ExpansionOn())
            {
                return;
            }
            _expansionTick -= delta;
            if (_expansionTick > 0f)
            {
                return;
            }
            _expansionTick = 0.25f;
            float walk;
            bool sprint;
            bool jump;
            Director.MovementConstraints(out walk, out sprint, out jump);
            Player.Limits = new MovementLimits { WalkSpeedMultiplier = walk, CanSprint = sprint, CanJump = jump };
            if (Vehicle != null)
            {
                Vehicle.SpeedMultiplier = Director.VehicleSpeedMultiplier(_soloElapsed, Vehicle.Id);
            }
            var notices = new List<string>();
            foreach (ShiftDirector.DirectorEvent e in Director.Update(_soloElapsed, Player.GamePosition))
            {
                if (e.Kind == "mystery_revealed" && ActiveOrder != null && ActiveOrder.PickedUp)
                {
                    SetDeliveryObjective();
                }
                notices.Add(e.Message);
            }
            if (notices.Count > 0)
            {
                Hud.Notify(Lines(notices));
            }
        }

        bool ExpansionIsMystery()
        {
            return ExpansionOn() && Director.HasActiveOrder && !Director.IsDestinationVisible;
        }

        bool ExpansionHidden()
        {
            return ExpansionIsMystery() && ActiveOrder != null && ActiveOrder.PickedUp;
        }

        void SetDeliveryObjective()
        {
            if (ActiveOrder == null)
            {
                return;
            }
            if (ExpansionHidden())
            {
                City.ClearObjective();
            }
            else
            {
                City.SetObjective(ActiveOrder.DeliveryPosition, "Доставить: " + ActiveOrder.DeliveryName, GS.Hex("42c4b5"));
            }
        }

        Vector3 GuidanceTarget()
        {
            if (!ExpansionHidden())
            {
                return TargetPosition();
            }
            if (ActiveOrder.HasExpansionAnchor)
            {
                return ActiveOrder.ExpansionAnchor;
            }
            string districtId = ActiveOrder.DeliveryDistrictId;
            Vector3 center = TargetPosition();
            foreach (DistrictDef district in CityLayout.Districts)
            {
                if (district.Id == districtId)
                {
                    center = new Vector3(district.Rect.center.x, 0f, district.Rect.center.y);
                }
            }
            Vector3 anchor = center;
            float best = float.PositiveInfinity;
            foreach (CityPoint point in City.DeliveryPoints)
            {
                if (point.DistrictId != districtId || point.Id == ActiveOrder.DeliveryId)
                {
                    continue;
                }
                float distance = Vector3.Distance(point.Position, center);
                if (distance < best)
                {
                    best = distance;
                    anchor = point.Position;
                }
            }
            ActiveOrder.HasExpansionAnchor = true;
            ActiveOrder.ExpansionAnchor = anchor;
            return anchor;
        }

        void ContinueChain(ShiftDirector.ChainStop stop)
        {
            CityPoint point = stop.Point;
            ActiveOrder.ChainLeg++;
            ActiveOrder.DeliveryId = point.Id;
            ActiveOrder.DeliveryName = point.Name;
            ActiveOrder.DeliveryPosition = point.Position;
            ActiveOrder.DeliveryDistrictId = point.DistrictId ?? "";
            ActiveOrder.DeliveryDistrict = point.DistrictName ?? "";
            ActiveOrder.Title = "Цепочка → " + point.Name;
            ActiveOrder.HasExpansionAnchor = false;
            Navigation.Clear();
            SetDeliveryObjective();
        }

        string ExpansionStatus()
        {
            if (!ExpansionOn() || !Director.HasActiveOrder)
            {
                return "";
            }
            string text = "";
            float fresh = Director.CurrentFreshness(_soloElapsed);
            if (fresh >= 0f)
            {
                text += string.Format(" · еда {0}%", GS.RoundI(fresh * 100f));
            }
            float walk;
            bool sprint;
            bool jump;
            Director.MovementConstraints(out walk, out sprint, out jump);
            if (!sprint)
            {
                text += " · тяжёлая";
            }
            return text;
        }
    }
}
