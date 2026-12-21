using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Сетевые экраны и панели — порт LAN-частей hud.gd: меню «Смена с друзьями», лобби,
    /// командный план, передача посылки, воздушный бой и таблица лидеров в итогах.
    /// </summary>
    public sealed partial class Hud
    {
        static readonly int[] LanShiftOptions = { 600, 900, 1200, 0 };
        static readonly string[] LanShiftNames = { "10 минут", "15 минут", "20 минут", "Без ограничения" };

        string _lanName = "";
        string _lanRoom = "";
        string _lanAddress = "";
        int _lanMaxPlayers = 4;
        int _lanShift = 1;
        bool _lanTeamMode;
        bool _lanFieldsLoaded;

        // --- Меню LAN ---------------------------------------------------------------------------

        void DrawLanMenu()
        {
            if (!_lanFieldsLoaded)
            {
                _lanFieldsLoaded = true;
                _lanName = Game.Profile.PlayerName;
            }
            UiKit.Dim(0.35f);
            Rect panel = UiKit.Centered(900f, 600f);
            UiKit.Shadowed(panel, UiKit.Cream);
            float x = panel.x + 30f;
            float width = panel.width - 60f;
            bool connecting = Game.State == "connecting";
            UiKit.Label(new Rect(x, panel.y + 22f, width, 16f), "DELIVERY / LAN", 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 40f, width, 38f), "Смена с друзьями", 30, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 80f, width, 20f), "Одна сеть · до четырёх курьеров · общий город и заказы", 14, UiKit.Muted);
            UiKit.Label(new Rect(x, panel.y + 112f, 110f, 40f), "Ваше имя", 14, UiKit.Ink, TextAnchor.MiddleLeft);
            if (connecting)
            {
                UiKit.Panel(new Rect(x + 110f, panel.y + 112f, width - 110f, 40f), UiKit.Paper, true);
                UiKit.Label(new Rect(x + 122f, panel.y + 112f, width - 130f, 40f), _lanName, 15, UiKit.Muted, TextAnchor.MiddleLeft);
            }
            else
            {
                _lanName = UiKit.TextField(new Rect(x + 110f, panel.y + 112f, width - 110f, 40f), _lanName, 32, "lan_name");
            }
            float cardY = panel.y + 168f;
            float cardWidth = (width - 16f) * 0.5f;
            float cardHeight = 330f;
            Rect host = new Rect(x, cardY, cardWidth, cardHeight);
            UiKit.Panel(host, UiKit.Paper, true);
            float hx = host.x + 16f;
            float hw = host.width - 32f;
            UiKit.Label(new Rect(hx, host.y + 12f, hw, 28f), "Создать комнату", 22, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(hx, host.y + 46f, hw, 16f), "Название комнаты", 13, UiKit.Muted);
            if (connecting)
            {
                UiKit.Label(new Rect(hx, host.y + 64f, hw, 36f), _lanRoom.Length > 0 ? _lanRoom : "Курьерская смена", 15, UiKit.Muted, TextAnchor.MiddleLeft);
            }
            else
            {
                _lanRoom = UiKit.TextField(new Rect(hx, host.y + 64f, hw, 36f), _lanRoom, 32, "lan_room");
            }
            UiKit.Label(new Rect(hx, host.y + 108f, hw, 16f), "Игроков", 13, UiKit.Muted);
            float option = (hw - 18f) / 4f;
            for (int count = 1; count <= 4; count++)
            {
                if (UiKit.Button(new Rect(hx + (count - 1) * (option + 6f), host.y + 126f, option, 32f), count.ToString(), count != _lanMaxPlayers, !connecting, 14))
                {
                    _lanMaxPlayers = count;
                }
            }
            UiKit.Label(new Rect(hx, host.y + 166f, hw, 16f), "Длительность", 13, UiKit.Muted);
            float shiftOption = (hw - 6f) / 2f;
            for (int index = 0; index < LanShiftOptions.Length; index++)
            {
                Rect button = new Rect(hx + (index % 2) * (shiftOption + 6f), host.y + 184f + (index / 2) * 36f, shiftOption, 30f);
                if (UiKit.Button(button, LanShiftNames[index], index != _lanShift, !connecting, 13))
                {
                    _lanShift = index;
                }
            }
            UiKit.Label(new Rect(hx, host.y + 258f, hw, 16f), "Режим смены", 13, UiKit.Muted);
            if (UiKit.Button(new Rect(hx, host.y + 276f, shiftOption, 30f), "Соревнование", _lanTeamMode, !connecting, 13))
            {
                _lanTeamMode = false;
            }
            if (UiKit.Button(new Rect(hx + shiftOption + 6f, host.y + 276f, shiftOption, 30f), "Командная смена", !_lanTeamMode, !connecting, 13))
            {
                _lanTeamMode = true;
            }
            Rect join = new Rect(host.xMax + 16f, cardY, cardWidth, cardHeight);
            UiKit.Panel(join, UiKit.Paper, true);
            float jx = join.x + 16f;
            float jw = join.width - 32f;
            UiKit.Label(new Rect(jx, join.y + 12f, jw, 28f), "Войти в комнату", 22, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(jx, join.y + 46f, jw, 16f), "IP-адрес Host", 13, UiKit.Muted);
            if (connecting)
            {
                UiKit.Label(new Rect(jx, join.y + 64f, jw, 36f), _lanAddress, 15, UiKit.Muted, TextAnchor.MiddleLeft);
            }
            else
            {
                _lanAddress = UiKit.TextField(new Rect(jx, join.y + 64f, jw, 36f), _lanAddress, 64, "lan_address");
            }
            UiKit.Label(new Rect(jx, join.y + 108f, jw, 20f), "TCP · порт 7777", 14, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(jx, join.y + 132f, jw, 90f), "Попросите IP у Host, например 192.168.1.20. Компьютеры должны быть в одной локальной сети, а брандмауэр Host — разрешать входящие подключения к игре.", 13, UiKit.Muted);
            string modeNote = _lanTeamMode
                ? "Командная смена: общий план и личный бонус за вклад. Можно передать посылку другу с его согласия."
                : "Соревнование: общие заказы — кто первым принял, тот и выполняет доставку.";
            UiKit.Label(new Rect(jx, join.y + 226f, jw, 60f), modeNote + " Host запускает смену, когда все готовы.", 12, UiKit.Muted);
            float buttonY = cardY + cardHeight + 14f;
            if (UiKit.Button(new Rect(x, buttonY, cardWidth, 42f), "Создать · Host", false, !connecting))
            {
                string room = _lanRoom.Trim().Length > 0 ? _lanRoom.Trim() : "Курьерская смена";
                string name = _lanName.Trim().Length > 0 ? _lanName.Trim() : "Курьер";
                Game.HostLan(name, room, _lanMaxPlayers, LanShiftOptions[_lanShift] == 0 ? -1 : LanShiftOptions[_lanShift], _lanTeamMode ? "team" : "competitive");
            }
            if (UiKit.Button(new Rect(host.xMax + 16f, buttonY, cardWidth, 42f), "Подключиться · Join", false, !connecting))
            {
                string name = _lanName.Trim().Length > 0 ? _lanName.Trim() : "Курьер";
                Game.JoinLan(name, _lanAddress.Trim());
            }
            float statusY = buttonY + 50f;
            if (Game.LanNotice.Length > 0)
            {
                UiKit.Label(new Rect(x, statusY, width - 230f, 40f), Game.LanNotice, 14, UiKit.Teal, TextAnchor.MiddleLeft, true, true);
            }
            if (UiKit.Button(new Rect(panel.xMax - 250f, statusY, 220f, 38f), connecting ? "Отменить подключение" : "Главное меню", true))
            {
                Game.LeaveLanOrMainMenu();
            }
        }

        // --- Лобби ---------------------------------------------------------------------------------

        void DrawLobby()
        {
            Dictionary<string, object> data = Game.LobbyData;
            bool isHost = Game.LanHost;
            UiKit.Dim(0.35f);
            Rect panel = UiKit.Centered(900f, 580f);
            UiKit.Shadowed(panel, UiKit.Cream);
            float x = panel.x + 30f;
            float width = panel.width - 60f;
            UiKit.Label(new Rect(x, panel.y + 22f, width, 16f), "DELIVERY / КОМНАТА", 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 40f, width, 38f), Cfg.S(data, "room_name", "Курьерская смена"), 30, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            UiKit.Label(new Rect(x, panel.y + 82f, width, 20f), "Host IP: " + Cfg.S(data, "host_ip", "—") + " · TCP 7777", 15, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            List<object> players = Cfg.L(data, "players");
            int shiftSeconds = NetCodec.Int(data, "shift_seconds", 900);
            string duration = shiftSeconds < 0 ? "без ограничения" : (shiftSeconds / 60) + " мин";
            bool team = Cfg.S(data, "shift_mode", "competitive") == "team";
            string details = string.Format("{0} / {1} игроков · смена {2} · {3}", players.Count, NetCodec.Int(data, "max_players", 4), duration, team ? "Командная смена" : "Соревнование");
            if (team)
            {
                details += string.Format("\nОбщий план — {0} доставки на каждого участника старта. Личный бонус: завершите хотя бы одну доставку.", NetCodec.Int(data, "team_goal_per_player", 4));
            }
            UiKit.Label(new Rect(x, panel.y + 106f, width, 40f), details, 14, UiKit.Muted);
            Rect roster = new Rect(x, panel.y + 152f, width, 240f);
            UiKit.Panel(roster, UiKit.Paper, true);
            float[] widths = { 220f, 120f, 230f, width - 32f - 570f };
            string[] headings = { "Игрок", "Готовность", "Уровень / ранг", "Курьер / транспорт" };
            float cx = roster.x + 16f;
            for (int index = 0; index < headings.Length; index++)
            {
                UiKit.Label(new Rect(cx, roster.y + 10f, widths[index], 18f), headings[index], 12, UiKit.Muted, TextAnchor.UpperLeft, false);
                cx += widths[index];
            }
            int localId = NetCodec.Int(data, "local_id", isHost ? 1 : 0);
            bool ownReady = false;
            bool ownFound = false;
            float rowY = roster.y + 36f;
            foreach (object value in players)
            {
                var member = value as Dictionary<string, object>;
                if (member == null)
                {
                    continue;
                }
                Dictionary<string, object> profile = Cfg.D(member, "profile");
                int peer = NetCodec.Int(member, "id", 0);
                string name = Cfg.S(member, "name", "Курьер");
                bool ready = Cfg.B(member, "ready", false);
                if (peer == localId)
                {
                    name += " · вы";
                    ownReady = ready;
                    ownFound = true;
                }
                else if (peer == 1)
                {
                    name += " · Host";
                }
                string career = string.Format("{0} · {1}", NetCodec.Int(profile, "level", 1), Cfg.S(profile, "rank", "Rookie Courier"));
                Appearance appearance = NetCodec.ReadAppearance(Cfg.Get(member, "appearance"));
                CosmeticItem outfit = CosmeticCatalog.GetItem("outfit", appearance.Outfit);
                CosmeticItem backpack = CosmeticCatalog.GetItem("backpack", appearance.Backpack);
                string selected = Cfg.S(profile, "selected_vehicle", "");
                bool owns = Cfg.Strings(profile, "owned_vehicles").Contains(selected);
                string character = (outfit != null ? outfit.Name : "Курьер") + "\n" + (backpack != null ? backpack.Name : "Рюкзак") + " · " + (owns ? VehicleCatalog.Label(selected).ToLowerInvariant() : "пешком");
                string[] cells = { name, ready ? "Готов" : "Ожидает", career, character };
                cx = roster.x + 16f;
                for (int index = 0; index < cells.Length; index++)
                {
                    Color color = index == 1 ? (ready ? UiKit.Teal : UiKit.Muted) : UiKit.Ink;
                    UiKit.Label(new Rect(cx, rowY, widths[index] - 8f, 44f), cells[index], index == 3 ? 12 : 14, color, TextAnchor.UpperLeft, true, index == 0);
                    cx += widths[index];
                }
                rowY += 48f;
            }
            float y = roster.yMax + 14f;
            if (UiKit.Button(new Rect(x, y, 260f, 38f), ownReady ? "✓ Я готов к смене" : "Я готов к смене", !ownReady, ownFound, 15))
            {
                Game.SetLanReady(!ownReady);
            }
            bool canStart = Cfg.B(data, "can_start", false);
            string wait = isHost && canStart ? "Все курьеры готовы — можно начинать." : (isHost ? "Отметьте готовность. Для старта нужны все курьеры." : "Ожидаем Host: он начнёт смену, когда все будут готовы.");
            UiKit.Label(new Rect(x + 276f, y, width - 276f, 38f), wait, 14, UiKit.Muted, TextAnchor.MiddleLeft);
            y += 54f;
            float half = (width - 12f) * 0.5f;
            if (isHost && UiKit.Button(new Rect(x, y, half, 44f), "Начать общую смену", false, canStart))
            {
                Game.StartLanShift();
            }
            if (UiKit.Button(new Rect(x + half + 12f, y, half, 44f), "Выйти из комнаты", true))
            {
                Game.LeaveLan();
            }
        }

        // --- Командная смена в игре -------------------------------------------------------------------

        static string TeamGoalText(Dictionary<string, object> team)
        {
            return string.Format("Общий план: {0} / {1} доставок{2}", NetCodec.Int(team, "delivered", 0), NetCodec.Int(team, "target", 0), Cfg.B(team, "completed", false) ? " — выполнен!" : "");
        }

        static string TeamPersonalText(Dictionary<string, object> team)
        {
            int contribution = NetCodec.Int(team, "contributions", 0);
            string reward = string.Format("+{0} ₸ · +{1} XP", GS.Amount(NetCodec.Int(team, "bonus_money", 0)), NetCodec.Int(team, "bonus_xp", 0));
            if (Cfg.B(team, "bonus_awarded", false))
            {
                return string.Format("Ваш вклад: {0} доставок. Командный бонус получен: {1}.", contribution, reward);
            }
            if (contribution < 1)
            {
                return string.Format("Для личного бонуса {0} завершите хотя бы одну доставку. Получение и передача посылки не считаются доставкой.", reward);
            }
            return string.Format("Ваш вклад: {0} доставок. Бонус {1} начисляется один раз после общего плана, пока вы в сессии.", contribution, reward);
        }

        /// <summary>Небольшая панель командного плана под часами. Возвращает её высоту.</summary>
        float DrawTeamPanel(float top)
        {
            if (!Game.TeamEnabled)
            {
                return 0f;
            }
            Dictionary<string, object> team = Game.NetTeam;
            List<Dictionary<string, object>> incoming;
            Dictionary<string, object> outgoing;
            Game.HandoffView(out incoming, out outgoing);
            string message = incoming.Count > 0 ? "Вам предлагают посылку · Tab" : (outgoing.Count > 0 ? "Передача ожидает друга · Tab" : "");
            float height = message.Length > 0 ? 82f : 62f;
            Rect panel = new Rect((UiKit.Width - 260f) * 0.5f, top, 260f, height);
            UiKit.Shadowed(panel, UiKit.Cream);
            UiKit.Label(new Rect(panel.x + 12f, panel.y + 8f, 236f, 18f), string.Format("КОМАНДА · {0} / {1}", NetCodec.Int(team, "delivered", 0), NetCodec.Int(team, "target", 0)), 14, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            string status = Cfg.B(team, "bonus_awarded", false) ? "План выполнен · бонус получен"
                : (Cfg.B(team, "eligible", false) ? string.Format("Ваш вклад: {0} · ждём общий план", NetCodec.Int(team, "contributions", 0)) : "Доставьте 1 заказ для личного бонуса");
            UiKit.Label(new Rect(panel.x + 12f, panel.y + 30f, 236f, 30f), status, 12, UiKit.Muted);
            if (message.Length > 0)
            {
                UiKit.Label(new Rect(panel.x + 12f, panel.y + 56f, 236f, 18f), message, 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            }
            return height + 10f;
        }

        /// <summary>Передача посылки на доске заказов. Возвращает занятую высоту.</summary>
        float DrawHandoffPanel(float x, float y, float width)
        {
            if (!Game.TeamEnabled)
            {
                return 0f;
            }
            List<Dictionary<string, object>> incoming;
            Dictionary<string, object> outgoing;
            Game.HandoffView(out incoming, out outgoing);
            List<HandoffCandidate> candidates = Game.Model.HandoffCandidates;
            bool picked = Game.ActiveOrder != null && Game.ActiveOrder.PickedUp;
            Dictionary<string, object> team = Game.NetTeam;
            const float line = 22f;
            float height = 104f + incoming.Count * 70f + (outgoing.Count > 0 ? 80f : (candidates.Count > 0 ? 28f + candidates.Count * 40f : 24f));
            Rect panel = new Rect(x, y, width, height);
            UiKit.Panel(panel, UiKit.Paper, true);
            float px = x + 14f;
            float pw = width - 28f;
            float cy = y + 10f;
            UiKit.Label(new Rect(px, cy, pw, 16f), "КОМАНДНАЯ СМЕНА", 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            cy += 18f;
            UiKit.Label(new Rect(px, cy, pw, line), TeamGoalText(team), 16, UiKit.Ink, TextAnchor.UpperLeft, false, true);
            cy += line;
            UiKit.Label(new Rect(px, cy, pw, 34f), TeamPersonalText(team) + " Передача: оба пешком и рядом, у получателя нет заказа; деньги и XP получает тот, кто доставит.", 12, UiKit.Muted);
            cy += 40f;
            foreach (Dictionary<string, object> offer in incoming)
            {
                int sender = NetCodec.Int(offer, "sender_id", 0);
                int offerId = NetCodec.Int(offer, "offer_id", 0);
                float remaining = Cfg.F(offer, "remaining", 0f);
                UiKit.Label(new Rect(px, cy, pw, 20f), string.Format("Посылка от {0}: {1}", Cfg.S(offer, "name", "Курьер"), Cfg.S(offer, "title", "Доставка")), 15, UiKit.Teal, TextAnchor.UpperLeft, false, true);
                UiKit.Label(new Rect(px, cy + 20f, 200f, 18f), string.Format("Ответьте за {0} с", Mathf.CeilToInt(remaining)), 12, UiKit.Muted);
                float half = (pw - 220f - 8f) * 0.5f;
                if (UiKit.Button(new Rect(px + 220f, cy + 18f, half, 34f), "Принять посылку", false, remaining > 0f, 14))
                {
                    Game.AcceptHandoff(sender, offerId);
                }
                if (UiKit.Button(new Rect(px + 228f + half, cy + 18f, half, 34f), "Отказаться", true, remaining > 0f, 14))
                {
                    Game.DeclineHandoff(sender, offerId);
                }
                cy += 70f;
            }
            if (outgoing.Count > 0)
            {
                float remaining = Cfg.F(outgoing, "remaining", 0f);
                UiKit.Label(new Rect(px, cy, pw, 20f), string.Format("Предложено {0}: {1}", Cfg.S(outgoing, "name", "Курьер"), Cfg.S(outgoing, "title", "Посылка")), 15, UiKit.Ink, TextAnchor.UpperLeft, false, true);
                UiKit.Label(new Rect(px, cy + 20f, pw, 18f), string.Format("Ожидаем согласия · {0} с", Mathf.CeilToInt(remaining)), 12, UiKit.Muted);
                if (UiKit.Button(new Rect(px, cy + 40f, 240f, 32f), "Отменить предложение", true, remaining > 0f, 14))
                {
                    Game.CancelHandoff();
                }
            }
            else if (candidates.Count > 0)
            {
                UiKit.Label(new Rect(px, cy, pw, 20f), "Передать вашу посылку:", 14, UiKit.Ink);
                cy += 24f;
                foreach (HandoffCandidate candidate in candidates)
                {
                    if (UiKit.Button(new Rect(px, cy, 320f, 34f), "Предложить · " + candidate.Name, true, true, 14))
                    {
                        Game.OfferHandoff(candidate.Id);
                    }
                    cy += 40f;
                }
            }
            else
            {
                UiKit.Label(new Rect(px, cy, pw, 20f), picked ? "Подойдите пешком к свободному другу, чтобы предложить посылку." : "Сначала заберите посылку. Затем её можно предложить свободному другу.", 12, UiKit.Muted);
            }
            return height + 8f;
        }

        // --- Воздушный бой -----------------------------------------------------------------------------

        /// <summary>Панель самолёта: здоровье, счёт и подсказка по стрельбе (порт _update_air_combat).</summary>
        float DrawAirCombat(float top)
        {
            HudModel m = Game.Model;
            bool airplane = m.ActiveVehicle == "airplane";
            int kills = Mathf.Max(0, m.AirKills);
            int losses = Mathf.Max(0, m.AirLosses);
            if (!airplane && kills == 0 && losses == 0)
            {
                return 0f;
            }
            float height = airplane ? 92f : 36f;
            Rect panel = new Rect(24f, top, 288f, height);
            UiKit.Shadowed(panel, UiKit.Cream);
            float y = panel.y + 10f;
            if (airplane)
            {
                int health = Mathf.Clamp(m.VehicleHealth, 0, AircraftCombat.MaxHealth);
                Color color = health > 50 ? UiKit.Teal : (health > 25 ? GS.Darkened(UiKit.Gold, 0.25f) : GS.Hex("c25446"));
                UiKit.Label(new Rect(panel.x + 14f, y, 260f, 18f), string.Format("Самолёт · {0} / 100 HP", health), 14, color, TextAnchor.UpperLeft, false, true);
                UiKit.Bar(new Rect(panel.x + 14f, y + 22f, 260f, 8f), health / 100f, color, UiKit.Paper);
                y += 34f;
            }
            UiKit.Label(new Rect(panel.x + 14f, y, 260f, 18f), string.Format("Сбито: {0} · Потери: {1}", kills, losses), 12, UiKit.Muted);
            if (airplane)
            {
                string hint = m.CanFire && m.AimVisible ? "ЛКМ — огонь · держите высоту цели" : (m.CanFire ? "Разверните камеру за самолёт" : "Огонь — в воздухе от 2 м");
                UiKit.Label(new Rect(panel.x + 14f, y + 18f, 260f, 18f), hint, 12, UiKit.Muted);
            }
            return height + 10f;
        }

        void DrawHitFeedback(HudModel m)
        {
            if (Time.realtimeSinceStartup >= Game.HitFeedbackUntil || !m.AimVisible || m.ActiveVehicle != "airplane")
            {
                return;
            }
            Vector2 aim = m.AimScreen / UiKit.Scale;
            Rect label = new Rect(Mathf.Clamp(aim.x - 80f, 8f, UiKit.Width - 168f), Mathf.Clamp(aim.y + 24f, 8f, UiKit.Height - 32f), 160f, 24f);
            string text = Game.HitFeedbackDestroyed ? "Самолёт сбит!" : "Попадание!";
            UiKit.Label(new Rect(label.x + 1f, label.y + 1f, label.width, label.height), text, 15, UiKit.Ink, TextAnchor.MiddleCenter, false, true);
            UiKit.Label(label, text, 15, UiKit.Gold, TextAnchor.MiddleCenter, false, true);
        }

        // --- Итоги LAN ------------------------------------------------------------------------------------

        float LeaderboardHeight()
        {
            int rows = Mathf.Min(4, Game.NetLeaderboard.Count);
            return rows == 0 ? 0f : 50f + rows * 24f;
        }

        void DrawLeaderboard(Rect rect)
        {
            List<Dictionary<string, object>> entries = Game.NetLeaderboard;
            if (entries.Count == 0)
            {
                return;
            }
            UiKit.Panel(rect, UiKit.Paper, true);
            UiKit.Label(new Rect(rect.x + 14f, rect.y + 8f, rect.width - 28f, 16f), "ТАБЛИЦА СМЕНЫ", 12, UiKit.Teal, TextAnchor.UpperLeft, false, true);
            float[] widths = { 170f, 50f, 90f, 60f, rect.width - 28f - 370f };
            string[] headings = { "Игрок", "Дост.", "₸", "XP", "Лучшая" };
            float y = rect.y + 28f;
            float x = rect.x + 14f;
            for (int index = 0; index < headings.Length; index++)
            {
                UiKit.Label(new Rect(x, y, widths[index], 16f), headings[index], 11, UiKit.Muted, index == 0 ? TextAnchor.UpperLeft : TextAnchor.UpperRight, false);
                x += widths[index];
            }
            y += 20f;
            for (int row = 0; row < Mathf.Min(4, entries.Count); row++)
            {
                Dictionary<string, object> entry = entries[row];
                bool connected = Cfg.B(entry, "connected", true);
                string name = Cfg.S(entry, "name", "Курьер");
                if (!connected)
                {
                    name = "Вышел · " + name;
                }
                string[] cells =
                {
                    name, NetCodec.Int(entry, "deliveries", 0).ToString(), GS.Amount(NetCodec.Long(entry, "money", 0)),
                    NetCodec.Long(entry, "xp", 0).ToString(), GS.Amount(NetCodec.Long(entry, "best_delivery", 0)),
                };
                x = rect.x + 14f;
                for (int index = 0; index < cells.Length; index++)
                {
                    UiKit.Label(new Rect(x, y, widths[index] - 4f, 20f), cells[index], 13, connected ? UiKit.Ink : UiKit.Muted, index == 0 ? TextAnchor.UpperLeft : TextAnchor.UpperRight, false, index == 0);
                    x += widths[index];
                }
                y += 24f;
            }
        }

        string TeamResultsText()
        {
            Dictionary<string, object> team = Game.NetTeam;
            if (!Game.TeamEnabled)
            {
                return "";
            }
            long money = Game.Stats.TeamBonusMoney;
            long xp = Game.Stats.TeamBonusXp;
            string outcome = string.Format("Ваш командный бонус: +{0} ₸ · +{1} XP (уже включён в итоги).", GS.Amount(money), xp);
            if (money <= 0 && xp <= 0)
            {
                outcome = NetCodec.Int(team, "contributions", 0) < 1 ? "Командный бонус не получен: вы не завершили личную доставку." : "Командный бонус не получен: общий план не выполнен.";
            }
            return string.Format("{0}\nДоставлено вами: {1}. {2}", TeamGoalText(team), NetCodec.Int(team, "contributions", 0), outcome);
        }
    }
}
