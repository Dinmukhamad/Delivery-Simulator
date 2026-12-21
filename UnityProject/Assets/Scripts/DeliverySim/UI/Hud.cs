using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Интерфейс игры на IMGUI — порт hud.gd: главное меню, игровой HUD с мини-картой, доска заказов,
    /// карта города, гараж, стиль курьера, чит-коды, настройки, пауза, итоги смены и всплывающие сообщения.
    /// </summary>
    public sealed partial class Hud : MonoBehaviour
    {
        static readonly string[] VehicleTypes = { "bicycle", "scooter", "car", "airplane" };
        static readonly Dictionary<string, string> VehicleDescriptions = new Dictionary<string, string>
        {
            { "bicycle", "Лёгкий и манёвренный. Для коротких маршрутов и парковых дорожек." },
            { "scooter", "Быстро через весь район. Компактный транспорт для срочных заказов." },
            { "car", "Больше скорости на городских дорогах. Space — ручной тормоз." },
            { "airplane", "Полёт до 60 м. Space — вверх, Ctrl — вниз. ЛКМ — трассеры по курсу. F — выход после посадки." },
        };
        static readonly string[] CosmeticCategories = { "outfit", "backpack", "vehicle_paint" };

        public GameController Game;
        public string SettingsNotice = "";

        readonly MapView _miniMap = new MapView();
        readonly MapView _fullMap = new MapView { Large = true };
        readonly List<int> _displayedOrderIds = new List<int>();
        readonly Queue<string> _pendingNotices = new Queue<string>();
        string _toast = "";
        float _toastUntil;
        Vector2 _ordersScroll;
        Vector2 _cosmeticScroll;
        string _cosmeticCategory = "outfit";
        string _customizationNotice = "";
        bool _customizationError;
        string _nameDraft = "";
        string _cheatCode = "";
        string _cheatNotice = "";
        bool _cheatError;
        bool _focusCheat;
        GameSettings _settingsDraft = new GameSettings();
        int _settingsTab;
        float _toastTop = 105f;
        CosmeticPreview _preview;
        Appearance _candidate = new Appearance();
        Appearance _confirmedAppearance;
        string _previewVehicle = "bicycle";

        public void SetMapLayout(MapLayout layout)
        {
            _miniMap.Layout = layout;
            _fullMap.Layout = layout;
        }

        void Awake()
        {
            UiKit.Click = () =>
            {
                if (Game != null && Game.Audio != null)
                {
                    Game.Audio.Play("ui_click");
                }
            };
        }

        // --- Сообщения ------------------------------------------------------------------------

        bool BlockingOverlay
        {
            get { return Game.Modal.Length > 0 || Game.State != "playing"; }
        }

        public void Notify(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            if (BlockingOverlay)
            {
                if (_pendingNotices.Count == 0 || !_pendingNotices.ToArray()[_pendingNotices.Count - 1].Equals(message))
                {
                    _pendingNotices.Enqueue(message);
                }
                return;
            }
            ShowNotice(message);
        }

        void ShowNotice(string message)
        {
            _toast = message;
            _toastUntil = Time.unscaledTime + 4f;
        }

        void UpdateToast()
        {
            if (_toast.Length > 0 && (Time.unscaledTime >= _toastUntil || BlockingOverlay))
            {
                if (BlockingOverlay && Time.unscaledTime < _toastUntil)
                {
                    _toast = "";
                    return;
                }
                _toast = "";
            }
            if (_toast.Length == 0 && Game.State == "playing" && !BlockingOverlay && _pendingNotices.Count > 0)
            {
                ShowNotice(_pendingNotices.Dequeue());
            }
        }

        public int OrderIdForSlot(int slot)
        {
            return slot >= 0 && slot < _displayedOrderIds.Count ? _displayedOrderIds[slot] : 0;
        }

        public void SetCheatNotice(string message, bool error)
        {
            _cheatNotice = message ?? "";
            _cheatError = error;
        }

        public void SetCustomizationNotice(string message, bool error)
        {
            _customizationNotice = message ?? "";
            _customizationError = error;
        }

        public void OpenCheats()
        {
            _cheatCode = "";
            _cheatNotice = "";
            _focusCheat = true;
        }

        public void OpenCustomization()
        {
            _nameDraft = Game.Profile.PlayerName;
            _customizationNotice = "";
            _confirmedAppearance = null;
            _candidate = CosmeticCatalog.Normalize(Game.Profile.Appearance);
            if (_preview != null)
            {
                _preview.ShowBack(_cosmeticCategory == "backpack");
            }
        }

        public void ReloadSettingsDraft()
        {
            _settingsDraft = Game.Settings.Values.Clone();
        }

        // --- Отрисовка --------------------------------------------------------------------------

        void OnGUI()
        {
            if (Game == null || Game.Profile == null)
            {
                return;
            }
            UiKit.Begin();
            GUI.depth = 0;
            UpdateToast();
            string state = Game.State;
            string modal = Game.Modal;
            if (state == "playing" || state == "paused")
            {
                DrawGameHud();
            }
            if (state == "menu" && modal.Length == 0)
            {
                DrawMenu();
            }
            if ((state == "network_menu" || state == "connecting") && modal.Length == 0)
            {
                DrawLanMenu();
            }
            if (state == "lobby" && modal.Length == 0)
            {
                DrawLobby();
            }
            if (state == "paused" && modal.Length == 0)
            {
                DrawPause();
            }
            if (state == "results")
            {
                DrawResults();
            }
            switch (modal)
            {
                case "orders": DrawOrders(); break;
                case "map": DrawMap(); break;
                case "garage": DrawGarage(); break;
                case "customization": DrawCustomization(); break;
                case "cheats": DrawCheats(); break;
                case "settings": DrawSettings(); break;
            }
            if (_toast.Length > 0 && state == "playing" && !BlockingOverlay)
            {
                DrawToast();
            }
        }

        string ProfileLine()
        {
            Profile p = Game.Profile;
            string summary = string.Format("Курьер: {0}\nУровень {1}   ·   {2} XP   ·   {3} ₸\nВсего доставок: {4}", p.PlayerName, p.Level, p.Xp, GS.Amount(p.Money), p.TotalDeliveries);
            var owned = new List<string>();
            foreach (string type in VehicleTypes)
            {
                if (p.OwnedVehicles.Contains(type))
                {
                    owned.Add(VehicleCatalog.Label(type).ToLowerInvariant());
                }
            }
            if (owned.Count > 0)
            {
                summary += "\nКуплено: " + string.Join(", ", owned.ToArray());
                if (p.OwnedVehicles.Contains(p.SelectedVehicle))
                {
                    summary += "\nВыбран: " + VehicleCatalog.Label(p.SelectedVehicle).ToLowerInvariant();
                }
            }
            CosmeticItem outfit = CosmeticCatalog.GetItem("outfit", p.Appearance.Outfit);
            summary += "\nСтиль: " + (outfit != null ? outfit.Name : "Классический синий");
            return summary;
        }

        void DrawMenu()
        {
            UiKit.Dim(0.35f);
            Rect frame = UiKit.Centered(1040f, 560f);
            Rect left = new Rect(frame.x, frame.y, 470f, frame.height);
            UiKit.Shadowed(left, UiKit.Cream);
            float x = left.x + 36f;
            float width = left.width - 72f;
            UiKit.Label(new Rect(x, left.y + 30f, width, 50f), "DELIVERY", 44, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, left.y + 84f, width, 24f), "Маленький город. Большая карьера.", 18, UiKit.Muted);
            UiKit.Panel(new Rect(x, left.y + 120f, width, 150f), UiKit.Paper, true);
            UiKit.Label(new Rect(x + 16f, left.y + 132f, width - 32f, 130f), ProfileLine(), 14, UiKit.Ink);
            float y = left.y + 286f;
            if (UiKit.Button(new Rect(x, y, width, 46f), "Начать смену"))
            {
                Game.PlaySolo();
            }
            y += 52f;
            if (UiKit.Button(new Rect(x, y, (width - 8f) * 0.5f, 38f), "Мультиплеер / LAN", true))
            {
                _lanFieldsLoaded = false;
                Game.OpenLanMenu();
            }
            if (UiKit.Button(new Rect(x + (width + 8f) * 0.5f, y, (width - 8f) * 0.5f, 38f), "Профиль, ник, стиль", true))
            {
                Game.OpenCustomization();
            }
            y += 44f;
            if (UiKit.Button(new Rect(x, y, (width - 8f) * 0.5f, 38f), "Настройки", true))
            {
                Game.OpenSettings();
            }
            if (UiKit.Button(new Rect(x + (width + 8f) * 0.5f, y, (width - 8f) * 0.5f, 38f), "Чит-коды", true))
            {
                Game.OpenCheats();
            }
            y += 44f;
            if (UiKit.Button(new Rect(x, y, width, 38f), "Выйти", true))
            {
                Game.QuitGame();
            }
            if (Game.MenuNotice.Length > 0)
            {
                UiKit.Label(new Rect(x, left.yMax - 48f, width, 40f), Game.MenuNotice, 12, UiKit.Danger, TextAnchor.LowerLeft, true, true);
            }
            else
            {
                UiKit.Label(new Rect(x, left.yMax - 30f, width, 20f), "Прогресс сохраняется автоматически.", 12, UiKit.Muted);
            }

            Rect right = new Rect(left.xMax + 24f, frame.y, frame.width - left.width - 24f, frame.height);
            UiKit.Shadowed(right, UiKit.Cream);
            float rx = right.x + 30f;
            float rw = right.width - 60f;
            UiKit.Label(new Rect(rx, right.y + 30f, rw, 24f), "КАК ИГРАТЬ", 16, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            string[][] steps =
            {
                new[] { "Выберите заказ", "Tab — доска заказов, цифры 1–6 — быстрый выбор" },
                new[] { "Заберите посылку", "Идите по линии маршрута, E у жёлтой метки" },
                new[] { "Доставьте клиенту", "Быстро и аккуратно — больше звёзд и чаевых" },
            };
            float sy = right.y + 70f;
            for (int index = 0; index < steps.Length; index++)
            {
                UiKit.NumberBadge(new Rect(rx, sy + 2f, 30f, 30f), (index + 1).ToString());
                UiKit.Label(new Rect(rx + 44f, sy, rw - 44f, 22f), steps[index][0], 18, UiKit.Ink, TextAnchor.UpperLeft, false, true);
                UiKit.Label(new Rect(rx + 44f, sy + 24f, rw - 44f, 40f), steps[index][1], 14, UiKit.Muted);
                sy += 74f;
            }
            UiKit.Panel(new Rect(rx, sy + 6f, rw, 70f), UiKit.Paper, true);
            UiKit.Label(new Rect(rx + 14f, sy + 16f, rw - 28f, 56f), "WASD — движение · мышь — камера · Shift — бег\nE — действие и гараж · F — транспорт · M — карта · Esc — пауза", 13, UiKit.Ink);
            UiKit.Label(new Rect(rx, right.yMax - 34f, rw, 20f), "Чит-коды · F2 (на Mac — Fn + F2)", 12, UiKit.Muted);
        }

        void DrawGameHud()
        {
            HudModel m = Game.Model;
            Profile p = Game.Profile;
            // Активный заказ, слева сверху.
            float quality = m.HasTarget && m.OrderType == "fragile" ? 54f : 0f;
            string eventHint = OrderEventHint(m);
            float hintHeight = eventHint.Length > 0 ? 20f : 0f;
            Rect order = new Rect(24f, 24f, 340f, 150f + quality + hintHeight);
            UiKit.Shadowed(order, UiKit.Cream);
            UiKit.Label(new Rect(order.x + 18f, order.y + 14f, 300f, 16f), "АКТИВНЫЙ ЗАКАЗ", 11, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(order.x + 18f, order.y + 32f, 304f, 40f), m.OrderTitle, 16, UiKit.Ink, TextAnchor.UpperLeft, true, true);
            UiKit.Label(new Rect(order.x + 18f, order.y + 74f, 304f, 34f), m.OrderStatus, 13, UiKit.Muted);
            string target = m.TargetName;
            if (target.Length > 0 && m.Navigation.Status == "ok")
            {
                target = string.Format("{0} · {1} м по маршруту", target, Mathf.CeilToInt(m.Distance));
            }
            UiKit.Label(new Rect(order.x + 18f, order.y + 106f, 304f, 18f), target, 13, UiKit.Ink);
            if (m.HasTarget)
            {
                UiKit.Label(new Rect(order.x + 18f, order.y + 124f, 304f, 18f), m.Navigation.Hint, 12, UiKit.Teal);
            }
            float qy = order.y + 146f;
            if (eventHint.Length > 0)
            {
                UiKit.Label(new Rect(order.x + 18f, qy - 2f, 304f, 18f), eventHint, 12, UiKit.EventOrange);
                qy += hintHeight;
            }
            if (quality > 0f)
            {
                DrawQuality(new Rect(order.x + 18f, qy, 304f, 48f), m);
            }
            DrawAirCombat(order.yMax + 10f);

            // Финансы и уровень, справа сверху.
            Rect finance = new Rect(UiKit.Width - 260f, 24f, 236f, 132f);
            UiKit.Shadowed(finance, UiKit.Cream);
            UiKit.Label(new Rect(finance.x + 18f, finance.y + 12f, 200f, 32f), GS.Amount(p.Money) + " ₸", 26, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(finance.x + 18f, finance.y + 46f, 200f, 18f), string.Format("Уровень {0} · {1} XP", p.Level, p.Xp), 13, UiKit.Ink);
            UiKit.Label(new Rect(finance.x + 18f, finance.y + 64f, 200f, 18f), p.Rank, 12, UiKit.Muted);
            string deliveries = "Доставлено: " + Game.Stats.Deliveries;
            if (m.ExpansionLine.Length > 0)
            {
                deliveries += " · " + m.ExpansionLine;
            }
            UiKit.Label(new Rect(finance.x + 18f, finance.y + 82f, 210f, 18f), deliveries, 12, UiKit.Teal);
            UiKit.Label(new Rect(finance.x + 18f, finance.y + 100f, 210f, 30f), VehicleLine(m), 12, UiKit.Ink);
            Rect mini = new Rect(UiKit.Width - 230f, 171f, 204f, 204f);
            UiKit.Shadowed(new Rect(mini.x - 4f, mini.y - 4f, mini.width + 8f, mini.height + 8f), UiKit.Cream);
            _miniMap.Draw(mini, m);

            // Часы смены и событие района.
            Rect clock = new Rect((UiKit.Width - 128f) * 0.5f, 24f, 128f, 55f);
            UiKit.Shadowed(clock, UiKit.Cream);
            Color timerColor = Game.ShiftRemaining >= 0f && Game.ShiftRemaining < 60f ? GS.Darkened(UiKit.Gold, 0.3f) : UiKit.Ink;
            UiKit.Label(clock, Game.ShiftRemaining < 0f ? "∞" : GS.Time(Game.ShiftRemaining), 26, timerColor, TextAnchor.MiddleCenter, false, true);
            float bannerTop = 92f + DrawTeamPanel(92f);
            _toastTop = bannerTop + 13f + DrawEventBanner(m.DistrictEvent, bannerTop);

            // Подсказка действия и строка клавиш.
            if (m.Interaction.Length > 0)
            {
                Rect interaction = new Rect((UiKit.Width - 560f) * 0.5f, UiKit.Height - 104f, 560f, 52f);
                UiKit.Shadowed(interaction, GS.WithAlpha(UiKit.Ink, 0.92f));
                UiKit.Label(new Rect(interaction.x + 16f, interaction.y, interaction.width - 32f, interaction.height), m.Interaction, 15, UiKit.Cream, TextAnchor.MiddleCenter, true, true);
            }
            UiKit.Label(new Rect(24f, UiKit.Height - 36f, UiKit.Width - 48f, 22f), KeysLine(m), 13, GS.WithAlpha(UiKit.Cream, 0.95f), TextAnchor.MiddleCenter, false, true);
            if (m.AimVisible && Game.State == "playing" && Game.Modal.Length == 0)
            {
                DrawCrosshair(m);
                DrawHitFeedback(m);
            }
        }

        string OrderEventHint(HudModel m)
        {
            if (!m.HasTarget || m.OrderEvent == null || string.IsNullOrEmpty(m.OrderEvent.Id))
            {
                return "";
            }
            if (m.OrderEvent.BonusAvailable)
            {
                return string.Format("{0} · {1} · +{2} ₸ вовремя", m.OrderEvent.Name, GS.Time(m.OrderEvent.Remaining), GS.Amount(Mathf.Max(0, m.OrderEvent.BonusMoney)));
            }
            return m.OrderEvent.Name + " завершён · обычная награда";
        }

        static void DrawQuality(Rect rect, HudModel m)
        {
            bool picked = m.TargetPicked;
            float quality = picked ? Mathf.Clamp(m.Quality, 0f, 100f) : 100f;
            Color color = quality >= 80f ? UiKit.Teal : (quality >= 40f ? GS.Darkened(UiKit.Gold, 0.3f) : GS.Hex("c25446"));
            UiKit.Label(new Rect(rect.x, rect.y, rect.width, 16f), picked ? string.Format("Состояние посылки · {0}%", GS.RoundI(quality)) : "Посылка · получите груз", 12, color, TextAnchor.UpperLeft, false, true);
            UiKit.Bar(new Rect(rect.x, rect.y + 18f, rect.width, 8f), quality / 100f, color, UiKit.Paper);
            int maximum = Mathf.Max(0, m.QualityBonusMax);
            int bonus = Mathf.Clamp(m.QualityBonus, 0, maximum);
            UiKit.Label(new Rect(rect.x, rect.y + 30f, rect.width, 16f), picked ? string.Format("За качество: +{0} ₸ из +{1} ₸", GS.Amount(bonus), GS.Amount(maximum)) : string.Format("За качество: до +{0} ₸", GS.Amount(maximum)), 11, UiKit.Muted);
        }

        static string VehicleLine(HudModel m)
        {
            if (m.ActiveVehicle == "walking")
            {
                return "Пешком";
            }
            string text = string.Format("{0} · {1} км/ч", VehicleCatalog.Label(m.ActiveVehicle), GS.RoundI(m.VehicleSpeed * 3.6f));
            if (m.ActiveVehicle == "airplane")
            {
                text += string.Format(" · высота {0} м · {1}", GS.RoundI(m.VehicleAltitude), m.VehicleGrounded ? "на земле" : "в полёте");
            }
            return text;
        }

        static string KeysLine(HudModel m)
        {
            if (m.ActiveVehicle == "airplane")
            {
                return string.Format("W/S тяга · A/D курс · Space ↑ · Ctrl ↓ · ЛКМ огонь · {0} · Tab заказы · M карта · Esc", m.VehicleGrounded ? "F выйти" : "F посадка");
            }
            if (m.ActiveVehicle == "car")
            {
                return "W/S газ / тормоз · A/D поворот · Space ручной тормоз · F выйти · Tab заказы · M карта · Esc пауза";
            }
            if (m.ActiveVehicle != "walking")
            {
                return "W/S газ / тормоз · A/D поворот · F выйти · Tab заказы · M карта · Esc пауза";
            }
            return "WASD движение · Shift бег · Space прыжок · E действие · F транспорт · Tab заказы · M карта · Esc пауза";
        }

        static int EventPercent(float multiplier)
        {
            return GS.Finite(multiplier) ? Mathf.Max(0, GS.RoundI((multiplier - 1f) * 100f)) : 0;
        }

        float DrawEventBanner(DistrictEventRules.Snapshot e, float top)
        {
            if (e == null)
            {
                return 0f;
            }
            bool active = e.Phase == "active";
            bool waiting = (e.Phase == "waiting" || e.Phase == "cooldown") && e.StartsIn > 0f;
            if (!active && !waiting)
            {
                return 0f;
            }
            Rect banner = new Rect((UiKit.Width - 300f) * 0.5f, top, 300f, active ? 68f : 50f);
            UiKit.Shadowed(banner, UiKit.EventPaper);
            string title = active ? string.Format("{0} · {1}", e.Name, GS.Time(e.Remaining)) : "Событие через " + GS.Time(e.StartsIn);
            string detail = active ? e.DistrictName : string.Format("{0} · {1}", e.Name, e.DistrictName);
            UiKit.Label(new Rect(banner.x + 14f, banner.y + 8f, banner.width - 28f, 18f), title, 14, UiKit.EventOrange, TextAnchor.UpperCenter, false, true);
            UiKit.Label(new Rect(banner.x + 14f, banner.y + 27f, banner.width - 28f, 16f), detail, 12, UiKit.Ink, TextAnchor.UpperCenter, false);
            if (active)
            {
                UiKit.Label(new Rect(banner.x + 14f, banner.y + 45f, banner.width - 28f, 16f), string.Format("+{0}% за доставку вовремя · Tab", EventPercent(e.BonusMultiplier)), 12, UiKit.Teal, TextAnchor.UpperCenter, false);
            }
            return banner.height + 10f;
        }

        void DrawCrosshair(HudModel m)
        {
            Vector2 center = m.AimScreen / UiKit.Scale;
            Rect area = new Rect(center.x - 20f, center.y - 20f, 40f, 40f);
            if (!Painter.Begin(area))
            {
                return;
            }
            Color color = m.CanFire ? GS.Hex("fff0c2") : GS.WithAlpha(GS.Hex("fff0c2"), 0.45f);
            Painter.Arc(center, 11f, color, 2f);
            Painter.Line(center + new Vector2(-18f, 0f), center + new Vector2(-6f, 0f), color, 2f);
            Painter.Line(center + new Vector2(6f, 0f), center + new Vector2(18f, 0f), color, 2f);
            Painter.Line(center + new Vector2(0f, -18f), center + new Vector2(0f, -6f), color, 2f);
            Painter.Line(center + new Vector2(0f, 6f), center + new Vector2(0f, 18f), color, 2f);
            Painter.End();
        }

        void DrawToast()
        {
            float width = 550f;
            float height = Mathf.Max(54f, UiKit.TextHeight(_toast, 15, width - 40f, true) + 22f);
            Rect toast = new Rect((UiKit.Width - width) * 0.5f, _toastTop, width, height);
            UiKit.Shadowed(toast, UiKit.Ink);
            UiKit.Label(new Rect(toast.x + 20f, toast.y, width - 40f, height), _toast, 15, UiKit.Cream, TextAnchor.MiddleCenter, true, true);
        }

        // --- Доска заказов ---------------------------------------------------------------------

        void DrawOrders()
        {
            UiKit.Dim();
            Rect panel = UiKit.Centered(1100f, 690f);
            UiKit.Shadowed(panel, UiKit.Cream);
            float x = panel.x + 30f;
            float width = panel.width - 60f;
            UiKit.Label(new Rect(x, panel.y + 22f, 600f, 34f), "Доска заказов", 28, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 58f, 600f, 20f), "1–6 — принять · Tab / Esc — закрыть", 13, UiKit.Muted);
            if (UiKit.Button(new Rect(panel.xMax - 150f, panel.y + 24f, 120f, 38f), "Закрыть", true))
            {
                Game.CloseModal();
                return;
            }
            bool hasActive = Game.ActiveOrder != null;
            string hint = hasActive ? "Активный заказ уже принят. Завершите доставку или откажитесь." : "Выберите маршрут и отправляйтесь к точке получения.";
            if (Game.Model.ExpansionContracts.Count > 0)
            {
                hint += "\nКонтракты смены:   " + string.Join("   ", Game.Model.ExpansionContracts.ToArray());
            }
            float y = panel.y + 86f;
            float hintHeight = UiKit.TextHeight(hint, 14, width);
            UiKit.Label(new Rect(x, y, width, hintHeight), hint, 14, UiKit.Ink);
            y += hintHeight + 8f;
            DistrictEventRules.Snapshot e = Game.Model.DistrictEvent;
            if (e != null && (e.Phase == "active" || ((e.Phase == "waiting" || e.Phase == "cooldown") && e.StartsIn > 0f)))
            {
                string text = e.Phase == "active"
                    ? string.Format("{0} · {1} · осталось {2}\nКафе → офисы: +{3}% к базовой награде, если доставить до конца события.", e.Name, e.DistrictName, GS.Time(e.Remaining), EventPercent(e.BonusMultiplier))
                    : string.Format("{0} начнётся через {1} · {2}. Короткие доставки кафе → офисы с бонусом +{3}%.", e.Name, GS.Time(e.StartsIn), e.DistrictName, EventPercent(e.BonusMultiplier));
                UiKit.Panel(new Rect(x, y, width, 48f), UiKit.EventPaper, true);
                UiKit.Label(new Rect(x + 14f, y + 6f, width - 28f, 40f), text, 13, UiKit.EventOrange);
                y += 56f;
            }
            y += DrawHandoffPanel(x, y, width);
            float bottom = panel.yMax - (hasActive ? 70f : 24f);
            if (hasActive && UiKit.Button(new Rect(x, panel.yMax - 58f, 300f, 38f), "Отказаться от активного заказа", true))
            {
                Game.AbandonOrder();
            }
            // Сначала заказы события с действующим бонусом, затем остальные.
            var displayed = new List<Order>();
            foreach (Order order in Game.Orders)
            {
                if (order.IsEventOrder && order.EventBonusAvailable)
                {
                    displayed.Add(order);
                }
            }
            foreach (Order order in Game.Orders)
            {
                if (!order.IsEventOrder || !order.EventBonusAvailable)
                {
                    displayed.Add(order);
                }
            }
            _displayedOrderIds.Clear();
            if (displayed.Count == 0)
            {
                UiKit.Label(new Rect(x, y + 10f, width, 24f), "Сейчас доступных заказов нет.", 17, UiKit.Muted);
                return;
            }
            float cardWidth = (width - 16f) * 0.5f;
            const float cardHeight = 132f;
            int rows = (displayed.Count + 1) / 2;
            Rect view = new Rect(x, y, width, bottom - y);
            Rect content = new Rect(0f, 0f, width - 18f, rows * (cardHeight + 12f));
            cardWidth = (content.width - 16f) * 0.5f;
            _ordersScroll = GUI.BeginScrollView(view, _ordersScroll, content, false, false);
            for (int slot = 0; slot < displayed.Count; slot++)
            {
                Order order = displayed[slot];
                _displayedOrderIds.Add(order.Id);
                Rect card = new Rect((slot % 2) * (cardWidth + 16f), (slot / 2) * (cardHeight + 12f), cardWidth, cardHeight);
                DrawOrderCard(card, order, slot, hasActive, e);
            }
            GUI.EndScrollView();
        }

        void DrawOrderCard(Rect card, Order order, int slot, bool hasActive, DistrictEventRules.Snapshot e)
        {
            UiKit.Panel(card, order.IsEventOrder ? UiKit.EventPaper : UiKit.Paper, true);
            OrderExpansion expansion = order.Expansion;
            bool mystery = expansion != null && expansion.Modifiers.Contains("mystery");
            UiKit.NumberBadge(new Rect(card.x + 14f, card.y + 12f, 26f, 26f), (slot + 1).ToString());
            string title = mystery ? order.PickupName + " → адрес по подсказке" : order.PickupName + " → " + order.DeliveryName;
            bool fragile = order.IsFragile;
            int baseReward = Mathf.Max(0, order.Reward);
            int qualityBonus = fragile ? Mathf.Max(0, order.QualityBonus) : 0;
            string reward = fragile ? "до " + GS.Amount(baseReward + qualityBonus) + " ₸" : GS.Amount(baseReward) + " ₸";
            UiKit.Label(new Rect(card.x + 50f, card.y + 12f, card.width - 170f, 40f), title, 15, UiKit.Ink, TextAnchor.UpperLeft, true, true);
            UiKit.Label(new Rect(card.xMax - 124f, card.y + 10f, 110f, 26f), reward, 19, UiKit.Ink, TextAnchor.UpperRight, false, true);
            float y = card.y + 52f;
            if (order.IsEventOrder)
            {
                bool current = e != null && e.Phase == "active" && e.Id == order.EventId;
                float remaining = current ? Mathf.Max(0f, e.Remaining) : Mathf.Max(0f, order.EventRemaining);
                bool available = current && remaining > 0f && order.EventBonusAvailable;
                string badge = available ? string.Format("{0} · {1} · +{2} ₸ вовремя", order.EventName, GS.Time(remaining), GS.Amount(Mathf.Max(0, order.EventBonusMoney > 0 ? order.EventBonusMoney : order.EventBonus)))
                    : order.EventName + " · обычная награда после события";
                UiKit.Label(new Rect(card.x + 14f, y, card.width - 28f, 16f), badge, 12, UiKit.EventOrange, TextAnchor.UpperLeft, false);
                y += 18f;
            }
            if (expansion != null && !string.IsNullOrEmpty(expansion.BoardLine))
            {
                UiKit.Label(new Rect(card.x + 14f, y, card.width - 28f, 16f), expansion.BoardLine, 12, expansion.Modifiers.Count > 0 ? UiKit.EventOrange : UiKit.Teal, TextAnchor.UpperLeft, false);
                y += 18f;
            }
            var facts = new List<string> { order.TypeName, (int)order.Distance + " м", order.Xp + " XP" };
            if (!string.IsNullOrEmpty(order.DistrictRoute))
            {
                facts.Add(order.DistrictRoute);
            }
            int preview = expansion != null ? expansion.RewardPreview : 0;
            if (preview > baseReward)
            {
                facts.Add("с бонусами до " + GS.Amount(preview) + " ₸");
            }
            else if (fragile)
            {
                facts.Add("качество до +" + GS.Amount(qualityBonus) + " ₸");
            }
            if (order.RouteBand == "regional")
            {
                facts.Add("удобно на транспорте");
            }
            UiKit.Label(new Rect(card.x + 14f, card.yMax - 48f, card.width - 150f, 40f), string.Join(" · ", facts.ToArray()), 12, UiKit.Muted);
            bool locked = order.Locked || Game.Profile.Level < order.RequiredLevel;
            string label = locked ? "Уровень " + Mathf.Max(1, order.RequiredLevel) : "Принять";
            if (UiKit.Button(new Rect(card.xMax - 126f, card.yMax - 48f, 112f, 38f), label, false, !locked && !hasActive, 15))
            {
                Game.AcceptOrder(order.Id);
            }
        }

        // --- Карта города ---------------------------------------------------------------------------

        void DrawMap()
        {
            UiKit.Dim();
            Rect panel = UiKit.Centered(1180f, 720f);
            UiKit.Shadowed(panel, UiKit.Cream);
            float side = Mathf.Min(560f, panel.height - 80f);
            Rect map = new Rect(panel.x + 30f, panel.y + (panel.height - side) * 0.5f, side, side);
            _fullMap.Draw(map, Game.Model);
            float x = map.xMax + 30f;
            float width = panel.xMax - 30f - x;
            UiKit.Label(new Rect(x, panel.y + 30f, width, 34f), "Карта города", 28, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            HudModel m = Game.Model;
            string route = m.HasTarget ? string.Format("{0} · {1}", m.TargetName.Length > 0 && m.Navigation.Status == "ok" ? string.Format("{0} · {1} м по маршруту", m.TargetName, Mathf.CeilToInt(m.Distance)) : m.TargetName, m.Navigation.Hint) : "Tab — выберите заказ, чтобы увидеть маршрут";
            UiKit.Label(new Rect(x, panel.y + 76f, width, 60f), route, 15, UiKit.Teal, TextAnchor.UpperLeft, true, true);
            UiKit.Label(new Rect(x, panel.y + 140f, width, 24f), "Вы сейчас: " + _fullMap.CurrentDistrict(m.PlayerPosition), 14, UiKit.Ink);
            string legend = "▲ Вы · жёлтая метка — получение · бирюзовая — доставка · домик — гараж · круг «?» — адрес по подсказке · пунктир — пешком · M — закрыть\n";
            DistrictEventRules.Snapshot e = m.DistrictEvent;
            if (e != null && e.Phase == "active")
            {
                legend += string.Format("Оранжевый контур: {0} · {1} · {2} · +{3}% вовремя.", e.Name, e.DistrictName, GS.Time(e.Remaining), EventPercent(e.BonusMultiplier));
            }
            else
            {
                legend += "Мини-карта поворачивается по направлению движения; здесь — весь город, север сверху.";
            }
            UiKit.Label(new Rect(x, panel.y + 176f, width, 200f), legend, 13, UiKit.Muted);
            if (UiKit.Button(new Rect(panel.xMax - 150f, panel.yMax - 62f, 120f, 38f), "Закрыть", true))
            {
                Game.CloseModal();
            }
        }

        // --- Гараж ---------------------------------------------------------------------------------

        void DrawGarage()
        {
            UiKit.Dim();
            Rect panel = UiKit.Centered(1120f, 640f);
            UiKit.Shadowed(panel, UiKit.Cream);
            Profile p = Game.Profile;
            float x = panel.x + 30f;
            float width = panel.width - 60f;
            UiKit.Label(new Rect(x, panel.y + 22f, 400f, 18f), "DELIVERY / ГАРАЖ", 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 42f, 500f, 34f), "Гараж курьера", 28, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 80f, 600f, 20f), string.Format("{0} · уровень {1} · {2} ₸", p.PlayerName, p.Level, GS.Amount(p.Money)), 15, UiKit.Ink);
            if (UiKit.Button(new Rect(panel.xMax - 290f, panel.y + 30f, 120f, 38f), "Стиль", true))
            {
                Game.OpenCustomization();
                return;
            }
            if (UiKit.Button(new Rect(panel.xMax - 150f, panel.y + 30f, 120f, 38f), "Закрыть", true))
            {
                Game.CloseModal();
                return;
            }
            UiKit.Panel(new Rect(x, panel.y + 112f, width, 40f), UiKit.Paper, true);
            UiKit.Label(new Rect(x + 16f, panel.y + 112f, width - 32f, 40f), "Пешком · бесплатно · доступно всегда · F — выйти из транспорта; из самолёта — после посадки", 13, UiKit.Ink, TextAnchor.MiddleLeft);
            float cardWidth = (width - 3f * 14f) / 4f;
            float cardY = panel.y + 166f;
            float cardHeight = panel.height - 166f - 86f;
            for (int index = 0; index < VehicleTypes.Length; index++)
            {
                string type = VehicleTypes[index];
                VehicleDef definition;
                if (!Game.VehicleDefs.TryGetValue(type, out definition))
                {
                    continue;
                }
                Rect card = new Rect(x + index * (cardWidth + 14f), cardY, cardWidth, cardHeight);
                DrawVehicleCard(card, type, definition, p);
            }
            string hint = p.Level == 1
                ? "Начните с пеших доставок. Первый велосипед откроется на уровне 2. Скутер — на уровне 4, автомобиль — на уровне 6, самолёт — на уровне 8."
                : "Покупки сохраняются. Вызовите транспорт и нажмите F рядом. Самолёт: Space ↑, Ctrl ↓, ЛКМ — трассеры по курсу.";
            UiKit.Label(new Rect(x, panel.yMax - 72f, width, 50f), hint, 13, UiKit.Muted);
        }

        void DrawVehicleCard(Rect card, string type, VehicleDef definition, Profile p)
        {
            bool owned = p.OwnedVehicles.Contains(type);
            bool selected = owned && p.SelectedVehicle == type;
            UiKit.Panel(card, selected ? GS.Hex("e0ece0") : UiKit.Paper, true);
            if (selected)
            {
                UiKit.Outline(card, UiKit.Teal, 2f, true);
            }
            float x = card.x + 14f;
            float width = card.width - 28f;
            int level = p.Level;
            int required = Mathf.Max(1, definition.RequiredLevel);
            int price = Mathf.Max(0, definition.Price);
            UiKit.Label(new Rect(x, card.y + 14f, width, 16f), "УРОВЕНЬ " + required, 11, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, card.y + 32f, width, 24f), VehicleCatalog.Label(type), 18, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            DrawVehicleIllustration(new Rect(x, card.y + 62f, width, 90f), type);
            string specs = string.Format("До {0} км/ч\nСтоимость: {1} ₸", GS.RoundI(definition.MaxSpeed * 3.6f), GS.Amount(price));
            if (type == "airplane")
            {
                specs += string.Format("\nВысота: до {0} м", GS.RoundI(definition.MaxAltitude));
            }
            UiKit.Label(new Rect(x, card.y + 160f, width, 54f), specs, 13, UiKit.Ink);
            string description;
            VehicleDescriptions.TryGetValue(type, out description);
            UiKit.Label(new Rect(x, card.y + 216f, width, card.height - 216f - 92f), description, 12, UiKit.Muted);
            string status;
            Color statusColor = owned || level >= required ? UiKit.Teal : GS.Darkened(UiKit.Gold, 0.3f);
            if (level < required) status = "Откроется на уровне " + required;
            else if (owned) status = selected ? "Куплен · выбран" : (type == "airplane" ? "Куплен · готов к полёту" : "Куплен · готов к поездке");
            else if (p.Money < price) status = "Не хватает " + GS.Amount(price - p.Money) + " ₸";
            else status = "Можно купить";
            UiKit.Label(new Rect(x, card.yMax - 88f, width, 18f), status, 12, statusColor, TextAnchor.UpperLeft, false, true);
            Rect button = new Rect(x, card.yMax - 60f, width, 44f);
            if (!owned)
            {
                string label = level < required ? "Нужен уровень " + required : "Купить · " + GS.Amount(price) + " ₸";
                if (UiKit.Button(button, label, false, level >= required && p.Money >= price, 15))
                {
                    Game.BuyVehicle(type);
                }
            }
            else if (UiKit.Button(button, selected ? "Поставить транспорт" : "Поставить / выбрать", false, level >= required, 15))
            {
                Game.SpawnVehicle(type);
            }
        }

        void DrawVehicleIllustration(Rect rect, string type)
        {
            DrawVehicleIllustration(rect, type, Game.Profile.Appearance.VehiclePaint);
        }

        void DrawVehicleIllustration(Rect rect, string type, string paintId)
        {
            if (!Painter.Begin(rect))
            {
                return;
            }
            Dictionary<string, string> palette = CosmeticCatalog.PaintPalette(paintId);
            string html;
            Color paint = Color.clear;
            if (paintId != "factory" && palette.TryGetValue("paint", out html))
            {
                GS.TryHex(html, out paint);
            }
            Vector2 c = rect.center;
            Color dark = GS.Hex("283541");
            Painter.Circle(new Vector2(c.x, rect.yMax - 8f), 4f, Color.clear);
            Painter.Rect(new Rect(c.x - rect.width * 0.36f, rect.yMax - 10f, rect.width * 0.72f, 4f), GS.WithAlpha(dark, 0.12f));
            switch (type)
            {
                case "bicycle":
                {
                    Color frame = paint.a > 0f ? paint : GS.Hex("efb64a");
                    Vector2 rear = new Vector2(c.x - 34f, rect.yMax - 30f);
                    Vector2 front = new Vector2(c.x + 34f, rect.yMax - 30f);
                    foreach (Vector2 wheel in new[] { rear, front })
                    {
                        Painter.Arc(wheel, 20f, dark, 4f);
                    }
                    Vector2 crank = new Vector2(c.x - 4f, rect.yMax - 30f);
                    Vector2 seat = new Vector2(c.x - 14f, rect.yMax - 62f);
                    Vector2 head = new Vector2(c.x + 24f, rect.yMax - 64f);
                    Painter.Line(rear, crank, frame, 4f);
                    Painter.Line(crank, seat, frame, 4f);
                    Painter.Line(seat, head, frame, 4f);
                    Painter.Line(head, crank, frame, 4f);
                    Painter.Line(seat, rear, frame, 3f);
                    Painter.Line(head, front, frame, 4f);
                    Painter.Line(seat + new Vector2(-8f, -4f), seat + new Vector2(8f, -4f), dark, 5f);
                    Painter.Line(head, head + new Vector2(10f, -8f), dark, 4f);
                    break;
                }
                case "scooter":
                {
                    Color body = paint.a > 0f ? paint : GS.Hex("ee806a");
                    Painter.Circle(new Vector2(c.x - 38f, rect.yMax - 26f), 16f, dark);
                    Painter.Circle(new Vector2(c.x + 38f, rect.yMax - 26f), 16f, dark);
                    Painter.Rect(new Rect(c.x - 50f, rect.yMax - 56f, 52f, 26f), body);
                    Painter.Rect(new Rect(c.x - 6f, rect.yMax - 38f, 34f, 8f), dark);
                    Painter.Line(new Vector2(c.x + 30f, rect.yMax - 34f), new Vector2(c.x + 26f, rect.yMax - 78f), body, 8f);
                    Painter.Line(new Vector2(c.x + 16f, rect.yMax - 80f), new Vector2(c.x + 38f, rect.yMax - 80f), dark, 4f);
                    Painter.Rect(new Rect(c.x - 46f, rect.yMax - 64f, 36f, 8f), dark);
                    break;
                }
                case "car":
                {
                    Color body = paint.a > 0f ? paint : GS.Hex("56aabb");
                    Painter.Rect(new Rect(c.x - 64f, rect.yMax - 52f, 128f, 26f), body);
                    Painter.Polygon(new[] { new Vector2(c.x - 40f, rect.yMax - 52f), new Vector2(c.x - 26f, rect.yMax - 76f), new Vector2(c.x + 30f, rect.yMax - 76f), new Vector2(c.x + 46f, rect.yMax - 52f) }, body);
                    Painter.Polygon(new[] { new Vector2(c.x - 30f, rect.yMax - 54f), new Vector2(c.x - 20f, rect.yMax - 70f), new Vector2(c.x + 26f, rect.yMax - 70f), new Vector2(c.x + 36f, rect.yMax - 54f) }, GS.Hex("2a4658"));
                    Painter.Circle(new Vector2(c.x - 38f, rect.yMax - 24f), 13f, dark);
                    Painter.Circle(new Vector2(c.x + 38f, rect.yMax - 24f), 13f, dark);
                    Painter.Circle(new Vector2(c.x - 38f, rect.yMax - 24f), 6f, GS.Hex("b7c6cf"));
                    Painter.Circle(new Vector2(c.x + 38f, rect.yMax - 24f), 6f, GS.Hex("b7c6cf"));
                    break;
                }
                default:
                {
                    Color body = paint.a > 0f ? paint : GS.Hex("ecb248");
                    Painter.Rect(new Rect(c.x - 66f, rect.yMax - 58f, 132f, 22f), body);
                    Painter.Polygon(new[] { new Vector2(c.x - 66f, rect.yMax - 58f), new Vector2(c.x - 80f, rect.yMax - 80f), new Vector2(c.x - 62f, rect.yMax - 80f), new Vector2(c.x - 44f, rect.yMax - 58f) }, body);
                    Painter.Rect(new Rect(c.x - 16f, rect.yMax - 52f, 60f, 8f), GS.Hex("c77735"));
                    Painter.Rect(new Rect(c.x + 66f, rect.yMax - 66f, 6f, 38f), dark);
                    Painter.Circle(new Vector2(c.x - 20f, rect.yMax - 22f), 8f, dark);
                    Painter.Circle(new Vector2(c.x + 30f, rect.yMax - 22f), 8f, dark);
                    break;
                }
            }
            Painter.End();
        }

        // --- Стиль ------------------------------------------------------------------------------------

        void DrawCustomization()
        {
            UiKit.Dim();
            Rect panel = UiKit.Centered(1080f, 660f);
            UiKit.Shadowed(panel, UiKit.Cream);
            Profile p = Game.Profile;
            SyncCandidate(p);
            float x = panel.x + 30f;
            float width = panel.width - 60f;
            UiKit.Label(new Rect(x, panel.y + 22f, 500f, 34f), "Профиль / стиль", 28, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 60f, 600f, 20f), string.Format("{0} · уровень {1} · {2} ₸", p.PlayerName, p.Level, GS.Amount(p.Money)), 15, UiKit.Ink);
            if (UiKit.Button(new Rect(panel.xMax - 150f, panel.y + 24f, 120f, 38f), "Назад", true))
            {
                Game.CloseCustomization();
                return;
            }
            UiKit.Label(new Rect(x, panel.y + 96f, 60f, 38f), "Ник", 15, UiKit.Ink, TextAnchor.MiddleLeft, false, true);
            _nameDraft = UiKit.TextField(new Rect(x + 50f, panel.y + 96f, 300f, 38f), _nameDraft, GameController.MaxPlayerNameLength, "nick");
            if (UiKit.Button(new Rect(x + 362f, panel.y + 96f, 180f, 38f), "Сохранить ник", true))
            {
                Game.RenameCourier(_nameDraft);
            }

            // Примерка слева: 3D-курьер или рисунок транспорта для окраски.
            Rect preview = new Rect(x, panel.y + 150f, 240f, panel.yMax - panel.y - 150f - 64f);
            UiKit.Panel(preview, UiKit.Paper, true);
            CosmeticItem candidateItem = CosmeticCatalog.GetItem(_cosmeticCategory, _candidate.Get(_cosmeticCategory));
            UiKit.Label(new Rect(preview.x + 12f, preview.y + 10f, preview.width - 24f, 40f), candidateItem != null ? candidateItem.Name : "Стиль курьера", 17, UiKit.Ink, TextAnchor.UpperLeft, true, true);
            bool paint = _cosmeticCategory == "vehicle_paint";
            Rect view = new Rect(preview.x + 10f, preview.y + 52f, preview.width - 20f, preview.height - 52f - 130f);
            if (paint)
            {
                DrawVehicleIllustration(view, _previewVehicle, _candidate.VehiclePaint);
                string[] types = { "bicycle", "scooter", "car", "airplane" };
                string[] shortNames = { "Вело", "Скутер", "Авто", "Самолёт" };
                float bw = (view.width - 4f) * 0.5f;
                for (int index = 0; index < types.Length; index++)
                {
                    Rect button = new Rect(view.x + (index % 2) * (bw + 4f), view.yMax + 8f + (index / 2) * 36f, bw, 32f);
                    if (UiKit.Button(button, shortNames[index], types[index] != _previewVehicle, true, 12))
                    {
                        _previewVehicle = types[index];
                    }
                }
            }
            else
            {
                if (_preview == null)
                {
                    _preview = CosmeticPreview.Create();
                }
                _preview.Request(_candidate);
                float aspect = (float)_preview.Texture.width / _preview.Texture.height;
                float drawWidth = Mathf.Min(view.width, view.height * aspect);
                float drawHeight = drawWidth / aspect;
                Rect image = new Rect(view.x + (view.width - drawWidth) * 0.5f, view.y + (view.height - drawHeight) * 0.5f, drawWidth, drawHeight);
                GUI.DrawTexture(image, _preview.Texture, ScaleMode.ScaleToFit, false);
                float half = (view.width - 6f) * 0.5f;
                if (UiKit.Button(new Rect(view.x, view.yMax + 8f, half, 32f), "↶", true, true, 16))
                {
                    _preview.RotateModel(-Mathf.PI * 0.25f);
                }
                if (UiKit.Button(new Rect(view.x + half + 6f, view.yMax + 8f, half, 32f), "↷", true, true, 16))
                {
                    _preview.RotateModel(Mathf.PI * 0.25f);
                }
            }
            bool draft = _candidate.Key != CosmeticCatalog.Normalize(p.Appearance).Key;
            string hint = paint ? "Один цвет для всего транспорта. Транспорт покупается отдельно." : (draft ? "Примерка · ещё не выбрано" : "Ваш выбранный стиль");
            UiKit.Label(new Rect(preview.x + 12f, preview.yMax - 50f, preview.width - 24f, 44f), hint, 12, UiKit.Muted);

            // Вкладки и карточки справа.
            float rx = preview.xMax + 20f;
            float rw = panel.xMax - 30f - rx;
            float tabY = panel.y + 150f;
            float tabWidth = (rw - 16f) / 3f;
            for (int index = 0; index < CosmeticCategories.Length; index++)
            {
                string category = CosmeticCategories[index];
                if (UiKit.Button(new Rect(rx + index * (tabWidth + 8f), tabY, tabWidth, 36f), CosmeticCatalog.CategoryName(category), category != _cosmeticCategory, true, 15))
                {
                    if (category != _cosmeticCategory)
                    {
                        _cosmeticCategory = category;
                        if (_preview != null)
                        {
                            _preview.ShowBack(category == "backpack");
                        }
                    }
                }
            }
            UiKit.Label(new Rect(rx, tabY + 44f, rw, 20f), "Нажмите название, чтобы примерить. Покупка или выбор — отдельной кнопкой.", 13, UiKit.Muted);
            List<CosmeticItem> items = CosmeticCatalog.GetItems(_cosmeticCategory);
            Rect list = new Rect(rx, tabY + 72f, rw, panel.yMax - tabY - 72f - 64f);
            const float cardHeight = 124f;
            int columns = Mathf.Max(1, (int)((list.width - 18f + 12f) / (200f + 12f)));
            float cardWidth = (list.width - 18f - (columns - 1) * 12f) / columns;
            int rows = (items.Count + columns - 1) / columns;
            Rect content = new Rect(0f, 0f, list.width - 18f, rows * (cardHeight + 12f));
            _cosmeticScroll = GUI.BeginScrollView(list, _cosmeticScroll, content, false, false);
            for (int index = 0; index < items.Count; index++)
            {
                Rect card = new Rect((index % columns) * (cardWidth + 12f), (index / columns) * (cardHeight + 12f), cardWidth, cardHeight);
                DrawCosmeticCard(card, items[index], p);
            }
            GUI.EndScrollView();
            if (_customizationNotice.Length > 0)
            {
                UiKit.Label(new Rect(x, panel.yMax - 48f, width, 24f), _customizationNotice, 14, _customizationError ? UiKit.Danger : UiKit.Teal, TextAnchor.MiddleLeft, false, true);
            }
        }

        /// <summary>Подтверждённый выбор заменяет примерку только в своей категории (как в hud.gd).</summary>
        void SyncCandidate(Profile p)
        {
            Appearance appearance = CosmeticCatalog.Normalize(p.Appearance);
            foreach (string category in CosmeticCategories)
            {
                if (_confirmedAppearance == null || _confirmedAppearance.Get(category) != appearance.Get(category))
                {
                    _candidate.Set(category, appearance.Get(category));
                }
            }
            _confirmedAppearance = appearance;
        }

        void DrawCosmeticCard(Rect card, CosmeticItem item, Profile p)
        {
            bool owned = CosmeticCatalog.Owns(p, item.Category, item.Id);
            bool selected = CosmeticCatalog.Normalize(p.Appearance).Get(item.Category) == item.Id;
            bool candidate = _candidate.Get(item.Category) == item.Id;
            UiKit.Panel(card, selected ? GS.Hex("e0ece0") : UiKit.Paper, true);
            if (selected || candidate)
            {
                UiKit.Outline(card, selected ? UiKit.Teal : UiKit.Gold, 2f, true);
            }
            if (UiKit.Button(new Rect(card.x + 8f, card.y + 8f, card.width - 16f, 30f), item.Name, true, true, 14))
            {
                _candidate.Set(item.Category, item.Id);
            }
            int swatch = 0;
            foreach (KeyValuePair<string, string> entry in item.Palette)
            {
                Color color;
                if (swatch < 3 && GS.TryHex(entry.Value, out color))
                {
                    UiKit.Panel(new Rect(card.x + 12f + swatch * 22f, card.y + 44f, 18f, 18f), color, true);
                    swatch++;
                }
            }
            int price = Mathf.Max(0, item.Price);
            string status = selected && price == 0 ? "Выбрано · бесплатно" : (selected ? "Выбрано · куплено" : (price == 0 ? "Бесплатно · доступно" : (owned ? "Куплено · доступно" : "Стоимость: " + GS.Amount(price) + " ₸")));
            UiKit.Label(new Rect(card.x + 12f, card.y + 66f, card.width - 24f, 18f), status, 12, selected ? UiKit.Teal : UiKit.Muted);
            string label = selected ? "Выбрано" : (owned ? "Выбрать" : "Купить · " + GS.Amount(price) + " ₸");
            bool enabled = !selected && (owned || p.Money >= price);
            if (UiKit.Button(new Rect(card.x + 8f, card.yMax - 38f, card.width - 16f, 30f), label, owned, enabled, 13))
            {
                Game.CosmeticAction(item.Category, item.Id, !owned);
            }
        }

        // --- Чит-коды ---------------------------------------------------------------------------------

        void DrawCheats()
        {
            UiKit.Dim();
            Rect panel = UiKit.Centered(640f, 460f);
            UiKit.Shadowed(panel, UiKit.Cream);
            float x = panel.x + 30f;
            float width = panel.width - 60f;
            UiKit.Label(new Rect(x, panel.y + 24f, width, 34f), "Чит-коды", 28, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 62f, width, 20f), "Регистр не важен · F2 / Esc — закрыть · на Mac может понадобиться Fn + F2", 12, UiKit.Muted);
            UiKit.Panel(new Rect(x, panel.y + 92f, width, 76f), UiKit.Paper, true);
            UiKit.Label(new Rect(x + 14f, panel.y + 100f, width - 28f, 66f), "MONEY10000 — +10 000 ₸ · MONEY50000 — +50 000 ₸\nXP1000 — +1 000 XP · LEVELUP — +1 уровень\nDELIVERYMASTER — уровень 10 · ALLVEHICLES — весь транспорт", 13, UiKit.Ink);
            UiKit.Label(new Rect(x, panel.y + 180f, width, 20f), "Введите код · Enter — применить", 13, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            Event e = Event.current;
            bool submit = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && GUI.GetNameOfFocusedControl() == "cheat";
            _cheatCode = UiKit.TextField(new Rect(x, panel.y + 204f, width - 160f, 42f), _cheatCode, CheatCodes.MaxCodeLength, "cheat");
            if (_focusCheat)
            {
                GUI.FocusControl("cheat");
                _focusCheat = false;
            }
            if (UiKit.Button(new Rect(panel.xMax - 170f, panel.y + 204f, 140f, 42f), "Применить") || submit)
            {
                Game.SubmitCheatCode(_cheatCode);
                if (submit)
                {
                    e.Use();
                }
            }
            if (_cheatNotice.Length > 0)
            {
                UiKit.Label(new Rect(x, panel.y + 256f, width, 40f), _cheatNotice, 14, _cheatError ? UiKit.Danger : UiKit.Teal, TextAnchor.UpperLeft, true, true);
            }
            UiKit.Label(new Rect(x, panel.y + 300f, width, 60f), "Начисления сохраняются в профиле. Коды не считаются доставками.\nТранспорт доступен с нужного уровня; код не сажает в него автоматически.", 12, UiKit.Muted);
            if (UiKit.Button(new Rect(panel.xMax - 150f, panel.yMax - 62f, 120f, 38f), "Закрыть", true))
            {
                Game.CloseCheats();
            }
        }

        // --- Настройки ---------------------------------------------------------------------------------

        void DrawSettings()
        {
            UiKit.Dim();
            Rect panel = UiKit.Centered(760f, 600f);
            UiKit.Shadowed(panel, UiKit.Cream);
            float x = panel.x + 30f;
            float width = panel.width - 60f;
            UiKit.Label(new Rect(x, panel.y + 22f, width, 18f), "DELIVERY / НАСТРОЙКИ", 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 42f, width, 34f), "Играйте по-своему.", 28, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            string[] tabs = { "Графика", "Звук", "Управление" };
            for (int index = 0; index < tabs.Length; index++)
            {
                if (UiKit.Button(new Rect(x + index * 170f, panel.y + 88f, 160f, 36f), tabs[index], index != _settingsTab, true, 15))
                {
                    _settingsTab = index;
                }
            }
            float y = panel.y + 146f;
            GameSettings d = _settingsDraft;
            if (_settingsTab == 0)
            {
                UiKit.Label(new Rect(x, y, 240f, 30f), "Размер окна", 15, UiKit.Ink, TextAnchor.MiddleLeft);
                List<Vector2Int> resolutions = Game.Settings.SupportedResolutions();
                for (int index = 0; index < resolutions.Count; index++)
                {
                    Vector2Int r = resolutions[index];
                    bool current = d.Width == r.x && d.Height == r.y;
                    if (UiKit.Button(new Rect(x + 240f + (index % 3) * 150f, y + (index / 3) * 40f, 140f, 32f), r.x + "×" + r.y, !current, !d.Fullscreen, 14))
                    {
                        d.Width = r.x;
                        d.Height = r.y;
                    }
                }
                y += ((resolutions.Count + 2) / 3) * 40f + 8f;
                if (d.Fullscreen)
                {
                    UiKit.Label(new Rect(x + 240f, y - 6f, width - 240f, 18f), "В полноэкранном режиме используется размер экрана.", 12, UiKit.Muted);
                    y += 16f;
                }
                d.Fullscreen = Toggle(new Rect(x, y, width, 32f), "Полноэкранный режим", d.Fullscreen);
                y += 40f;
                d.VSync = Toggle(new Rect(x, y, width, 32f), "Вертикальная синхронизация", d.VSync);
                y += 44f;
                UiKit.Label(new Rect(x, y, 240f, 32f), "Качество графики", 15, UiKit.Ink, TextAnchor.MiddleLeft);
                string[] values = { "low", "medium", "high" };
                string[] names = { "Низкое", "Среднее", "Высокое" };
                for (int index = 0; index < values.Length; index++)
                {
                    if (UiKit.Button(new Rect(x + 240f + index * 150f, y, 140f, 32f), names[index], d.Quality != values[index], true, 14))
                    {
                        d.Quality = values[index];
                    }
                }
            }
            else if (_settingsTab == 1)
            {
                d.MasterVolume = Slider(new Rect(x, y, width, 40f), "Общая громкость", d.MasterVolume, 0f, 1f, true);
                d.MusicVolume = Slider(new Rect(x, y + 56f, width, 40f), "Музыка", d.MusicVolume, 0f, 1f, true);
                d.SfxVolume = Slider(new Rect(x, y + 112f, width, 40f), "Звуковые эффекты", d.SfxVolume, 0f, 1f, true);
            }
            else
            {
                d.MouseSensitivity = Slider(new Rect(x, y, width, 40f), "Чувствительность мыши", d.MouseSensitivity, 0.2f, 3f, false);
                UiKit.Panel(new Rect(x, y + 60f, width, 150f), UiKit.Paper, true);
                UiKit.Label(new Rect(x + 16f, y + 70f, width - 32f, 136f), "WASD — движение · Shift — бег · Space — прыжок\nМышь — камера · E — взаимодействие · F — транспорт\nM — карта · Tab — заказы · Esc — пауза\nСамолёт: Space ↑ · Ctrl ↓ · F — выход после посадки\nЛКМ — трассеры по курсу самолёта. Прицел показывает направление самолёта, мышь вращает только камеру.", 13, UiKit.Ink);
            }
            if (Game.Settings.HasPendingPreview)
            {
                Rect confirm = new Rect(x, panel.yMax - 150f, width, 80f);
                UiKit.Panel(confirm, UiKit.EventPaper, true);
                UiKit.Label(new Rect(confirm.x + 16f, confirm.y + 10f, 400f, 22f), "Сохранить настройки экрана?", 16, UiKit.Ink, TextAnchor.UpperLeft, false, true);
                UiKit.Label(new Rect(confirm.x + 16f, confirm.y + 36f, 400f, 20f), string.Format("Прежние настройки вернутся через {0} с.", Mathf.CeilToInt(Game.Settings.PreviewSecondsRemaining)), 13, UiKit.EventOrange);
                if (UiKit.Button(new Rect(confirm.xMax - 280f, confirm.y + 20f, 124f, 38f), "Оставить"))
                {
                    Game.ConfirmSettingsPreview();
                }
                if (UiKit.Button(new Rect(confirm.xMax - 146f, confirm.y + 20f, 124f, 38f), "Вернуть", true))
                {
                    Game.RevertSettingsPreview();
                }
            }
            string notice = SettingsNotice.Length > 0 ? SettingsNotice : "Выберите удобные настройки и нажмите «Применить».";
            UiKit.Label(new Rect(x, panel.yMax - 58f, width - 420f, 40f), notice, 13, UiKit.Muted);
            if (UiKit.Button(new Rect(panel.xMax - 430f, panel.yMax - 62f, 130f, 38f), "По умолчанию", true))
            {
                _settingsDraft = Game.Settings.Sanitize(new GameSettings());
            }
            if (UiKit.Button(new Rect(panel.xMax - 290f, panel.yMax - 62f, 120f, 38f), "Применить"))
            {
                Game.ApplySettings(_settingsDraft.Clone());
            }
            if (UiKit.Button(new Rect(panel.xMax - 160f, panel.yMax - 62f, 130f, 38f), "Назад", true))
            {
                Game.CloseSettings();
            }
        }

        static bool Toggle(Rect rect, string caption, bool value)
        {
            Rect box = new Rect(rect.x, rect.y + (rect.height - 24f) * 0.5f, 24f, 24f);
            UiKit.Panel(box, value ? UiKit.Teal : UiKit.Paper, true);
            if (value)
            {
                UiKit.Label(box, "✓", 16, UiKit.Cream, TextAnchor.MiddleCenter, false, true);
            }
            UiKit.Label(new Rect(rect.x + 36f, rect.y, rect.width - 36f, rect.height), caption, 15, UiKit.Ink, TextAnchor.MiddleLeft);
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                e.Use();
                if (UiKit.Click != null)
                {
                    UiKit.Click();
                }
                return !value;
            }
            return value;
        }

        static float Slider(Rect rect, string caption, float value, float minimum, float maximum, bool percent)
        {
            UiKit.Label(new Rect(rect.x, rect.y, 240f, rect.height), caption, 15, UiKit.Ink, TextAnchor.MiddleLeft);
            float result = GUI.HorizontalSlider(new Rect(rect.x + 240f, rect.y + rect.height * 0.5f - 6f, rect.width - 340f, 12f), value, minimum, maximum);
            result = Mathf.Round(result * (percent ? 100f : 20f)) / (percent ? 100f : 20f);
            string text = percent ? GS.RoundI(result * 100f) + "%" : "×" + result.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            UiKit.Label(new Rect(rect.xMax - 80f, rect.y, 80f, rect.height), text, 15, UiKit.Ink, TextAnchor.MiddleRight, false, true);
            return result;
        }

        // --- Пауза и итоги -------------------------------------------------------------------------------

        void DrawPause()
        {
            UiKit.Dim();
            Rect panel = UiKit.Centered(520f, 560f);
            UiKit.Shadowed(panel, UiKit.Cream);
            float x = panel.x + 36f;
            float width = panel.width - 72f;
            UiKit.Label(new Rect(x, panel.y + 26f, width, 40f), "ПАУЗА", 32, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 68f, width, 20f), Game.LanActive ? "В LAN время смены продолжается." : "Можно перевести дух.", 15, UiKit.Muted);
            UiKit.Panel(new Rect(x, panel.y + 98f, width, 130f), UiKit.Paper, true);
            UiKit.Label(new Rect(x + 14f, panel.y + 108f, width - 28f, 116f), ProfileLine(), 13, UiKit.Ink);
            float y = panel.y + 244f;
            if (UiKit.Button(new Rect(x, y, width, 44f), "Продолжить смену"))
            {
                Game.Resume();
            }
            y += 52f;
            if (UiKit.Button(new Rect(x, y, (width - 8f) * 0.5f, 38f), "Настройки", true))
            {
                Game.OpenSettings();
            }
            if (UiKit.Button(new Rect(x + (width + 8f) * 0.5f, y, (width - 8f) * 0.5f, 38f), "Чит-коды", true))
            {
                Game.OpenCheats();
            }
            y += 46f;
            string restart = Game.LanActive ? (Game.LanHost ? "В лобби" : "Ожидаем Host") : "Начать новую смену";
            if (UiKit.Button(new Rect(x, y, width, 38f), restart, true, !Game.LanActive || Game.LanHost))
            {
                Game.BeginShift();
            }
            y += 46f;
            if (UiKit.Button(new Rect(x, y, width, 38f), Game.LanActive ? "Покинуть комнату" : "Главное меню", true))
            {
                Game.ReturnToMainMenu();
            }
            y += 46f;
            if (UiKit.Button(new Rect(x, y, width, 38f), "Выйти из игры", true))
            {
                Game.QuitGame();
            }
            UiKit.Label(new Rect(x, panel.yMax - 30f, width, 20f), Game.LanActive ? "В LAN время смены продолжается. Карьерный прогресс сохранён." : "Карьерный прогресс уже сохранён.", 12, UiKit.Muted);
        }

        void DrawResults()
        {
            UiKit.Dim(0.5f);
            ShiftStats stats = Game.Stats;
            string numbers = string.Format("Доставки     {0}\nЗаработано   {1} ₸\nОпыт             +{2} XP\nЛучшая доставка   {3} ₸", stats.Deliveries, GS.Amount(stats.Money), stats.Xp, GS.Amount(stats.BestDelivery));
            if (stats.EventDeliveries > 0)
            {
                numbers += string.Format("\nОбеденный час   {0} доставок · +{1} ₸", stats.EventDeliveries, GS.Amount(stats.EventBonusMoney));
            }
            if (stats.AirKills > 0 || stats.AirLosses > 0)
            {
                numbers += string.Format("\nВоздушный бой   {0} сбито · {1} потерь", stats.AirKills, stats.AirLosses);
            }
            if (stats.ExpansionLines.Count > 0)
            {
                numbers += "\n\n" + string.Join("\n", stats.ExpansionLines.ToArray());
            }
            float numbersHeight = UiKit.TextHeight(numbers, 17, 480f);
            string teamText = TeamResultsText();
            float teamHeight = teamText.Length > 0 ? UiKit.TextHeight(teamText, 13, 452f) + 24f : 0f;
            float boardHeight = Game.LanActive ? LeaderboardHeight() : 0f;
            float extra = (teamHeight > 0f ? teamHeight + 10f : 0f) + (boardHeight > 0f ? boardHeight + 10f : 0f) + (Game.LanActive && !Game.LanHost ? 24f : 0f);
            Rect panel = UiKit.Centered(560f, 300f + numbersHeight + extra);
            UiKit.Shadowed(panel, UiKit.Cream);
            float x = panel.x + 40f;
            float width = panel.width - 80f;
            UiKit.Label(new Rect(x, panel.y + 26f, width, 18f), "ИТОГИ СМЕНЫ", 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 46f, width, 36f), stats.Deliveries > 0 ? "Хорошая работа, курьер!" : "Первый шаг сделан.", 28, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 86f, width, 20f), "Смена завершена · время " + GS.Time(stats.TimeUsed), 14, UiKit.Muted);
            UiKit.Label(new Rect(x, panel.y + 118f, width, numbersHeight), numbers, 17, UiKit.Ink);
            float y = panel.y + 130f + numbersHeight;
            UiKit.Label(new Rect(x, y, width, 20f), "Награды добавлены в ваш профиль.", 13, UiKit.Muted);
            y += 30f;
            if (teamHeight > 0f)
            {
                UiKit.Panel(new Rect(x, y, width, teamHeight), UiKit.Paper, true);
                UiKit.Label(new Rect(x + 14f, y + 12f, width - 28f, teamHeight - 16f), teamText, 13, UiKit.Ink);
                y += teamHeight + 10f;
            }
            if (boardHeight > 0f)
            {
                DrawLeaderboard(new Rect(x, y, width, boardHeight));
                y += boardHeight + 10f;
            }
            if (Game.LanActive && !Game.LanHost)
            {
                UiKit.Label(new Rect(x, y, width, 20f), "Host вернёт всех в лобби для следующей смены.", 13, UiKit.Muted);
                y += 24f;
            }
            string next = Game.LanActive ? (Game.LanHost ? "В лобби" : "Ожидаем Host") : "Следующая смена  →";
            if (UiKit.Button(new Rect(x, y, width, 44f), next, false, !Game.LanActive || Game.LanHost))
            {
                Game.BeginShift();
            }
            y += 52f;
            if (UiKit.Button(new Rect(x, y, (width - 8f) * 0.5f, 38f), Game.LanActive ? "Покинуть комнату" : "Главное меню", true))
            {
                Game.ReturnToMainMenu();
            }
            if (UiKit.Button(new Rect(x + (width + 8f) * 0.5f, y, (width - 8f) * 0.5f, 38f), "Выйти из игры", true))
            {
                Game.QuitGame();
            }
        }
    }
}
