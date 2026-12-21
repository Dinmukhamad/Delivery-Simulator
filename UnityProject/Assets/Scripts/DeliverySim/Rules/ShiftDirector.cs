using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Порт shift_director.gd: связывает модификаторы, клиентов, серию, репутацию,
    /// контракты и происшествия одиночной смены. Время — секунды от начала смены.
    /// </summary>
    public sealed class ShiftDirector
    {
        public const int ProfileVersion = 1;

        public sealed class ActiveOrder
        {
            public Order Order;
            public List<string> Modifiers;
            public ModifierEffects Effects;
            public Customer Customer;
            public float AcceptedAt;
            public float PickedAt = -1f;
            public float LegStartedAt;
            public float Expected;
            public CityPoint Destination;
            public bool Revealed;
            public List<float> Warned = new List<float>();
            public float FreshWindow;
            public int ChainIndex;
            public int LegReward;
            public List<string> Visited = new List<string>();
        }

        public sealed class ChainStop
        {
            public CityPoint Point;
            public float Distance;
            public int RewardPreview;
            public Customer Customer;
        }

        public sealed class DeliveryResult
        {
            public int Stars;
            public int Streak;
            public float StreakMultiplier;
            public float Freshness;
            public int OrderMoney;
            public int Tip;
            public int ContractMoney;
            public int ContractXp;
            public int GameReward;
            public int TotalMoney;
            public int ExtraMoney;
            public int Xp;
            public int ExtraXp;
            public bool ChainCompleted;
            public ChainStop ContinueTo;
            public List<string> Messages = new List<string>();
        }

        public sealed class DirectorEvent
        {
            public string Kind;
            public string Message;
        }

        public Dictionary<string, object> Config = new Dictionary<string, object>();
        public int ShiftSeed;
        public int Level = 1;

        // Между сменами
        public Dictionary<string, int> DistrictReputation = new Dictionary<string, int>();
        public List<int> RatingHistory = new List<int>();
        public int BestStreakEver;

        // Текущая смена
        public int Streak;
        public int BestStreak;
        public List<Contract> Contracts = new List<Contract>();
        public List<Incident> Incidents = new List<Incident>();
        public ActiveOrder Active;
        int _deliveries;
        int _starsTotal;
        int _tips;
        Dictionary<string, int> _reputationStart = new Dictionary<string, int>();
        string _announcedIncident = "";
        readonly Dictionary<string, string> _districtNames = new Dictionary<string, string>();

        public List<string> StartShift(Dictionary<string, object> config, Dictionary<string, object> profileData, int courierLevel, int seed, float shiftSeconds, List<DistrictDef> districts)
        {
            Config = config;
            ShiftSeed = seed;
            Level = courierLevel;
            ImportProfile(profileData);
            Streak = 0;
            BestStreak = 0;
            Active = null;
            _announcedIncident = "";
            _districtNames.Clear();
            foreach (DistrictDef d in districts)
            {
                _districtNames[d.Id] = d.Name;
            }
            _deliveries = 0;
            _starsTotal = 0;
            _tips = 0;
            _reputationStart = new Dictionary<string, int>(DistrictReputation);
            Contracts = ContractRules.PickForShift(Config, Level, RngFor("contracts"));
            Incidents = IncidentRules.BuildSchedule(Config, shiftSeconds, RngFor("incidents"), districts);
            var lines = new List<string> { "Контракты смены:" };
            foreach (Contract c in Contracts)
            {
                lines.Add(string.Format("• {0} — {1} (+{2} ₸)", c.Title, c.Description, c.RewardMoney));
            }
            return lines;
        }

        public List<string> EndShift()
        {
            float average = _deliveries > 0 ? (float)_starsTotal / _deliveries : 0f;
            BestStreakEver = Math.Max(BestStreakEver, BestStreak);
            var lines = new List<string>();
            if (_deliveries > 0)
            {
                lines.Add(string.Format("Средняя оценка: {0}★ · лучшая серия: {1} · чаевые: {2} ₸", GS.F1(average), BestStreak, _tips));
            }
            foreach (Contract c in Contracts)
            {
                lines.Add(ContractRules.ProgressText(c));
            }
            foreach (KeyValuePair<string, int> pair in DistrictReputation)
            {
                int before;
                _reputationStart.TryGetValue(pair.Key, out before);
                if (pair.Value != before)
                {
                    string name;
                    if (!_districtNames.TryGetValue(pair.Key, out name))
                    {
                        name = pair.Key;
                    }
                    int change = pair.Value - before;
                    lines.Add(string.Format("Репутация «{0}»: {1}{2} ({3})", name, change > 0 ? "+" : "", change, ProgressionRules.Tier(Config, pair.Value).Name));
                }
            }
            return lines;
        }

        /// <summary>Добавляет к заказу модификаторы, клиента и превью награды.</summary>
        public Order Decorate(Order order)
        {
            int points;
            DistrictReputation.TryGetValue(order.DeliveryDistrictId ?? "", out points);
            TierInfo tier = ProgressionRules.Tier(Config, points);
            var context = new OrderModifierRules.Context
            {
                Level = Level,
                DistrictTier = tier.Tier,
                Rating = ProgressionRules.AverageRating(RatingHistory),
                RatingVotes = RatingHistory.Count,
            };
            Rng r = RngFor("order:" + order.Id);
            List<string> mods = OrderModifierRules.Roll(Config, order, context, r);
            Customer customer = CustomerRules.Generate(Config, r);
            ModifierEffects effects = OrderModifierRules.CombinedEffects(Config, mods);
            int preview = GS.RoundI(order.Reward * effects.RewardMultiplier * (1f + tier.RewardBonus));
            string boardLine = string.Format("{0} ({1})", customer.Name, customer.MoodName);
            if (effects.Tags.Count > 0)
            {
                boardLine = string.Join(" · ", effects.Tags.ToArray()) + " · " + boardLine;
            }
            Order decorated = order.Clone();
            decorated.Expansion = new OrderExpansion
            {
                Modifiers = mods,
                Customer = customer,
                Effects = effects,
                RewardPreview = preview,
                DistrictTier = tier,
                Clue = mods.Contains(OrderModifierRules.Mystery) ? OrderModifierRules.MysteryClue(order) : "",
                BoardLine = boardLine,
            };
            return decorated;
        }

        public List<string> Accept(Order order, float now, string vehicle)
        {
            Order decorated = order.Expansion != null ? order : Decorate(order);
            OrderExpansion expansion = decorated.Expansion;
            var destination = new CityPoint
            {
                Id = decorated.DeliveryId,
                Name = decorated.DeliveryName,
                Position = decorated.DeliveryPosition,
                DistrictId = decorated.DeliveryDistrictId,
                DistrictName = decorated.DeliveryDistrict,
            };
            IncidentEffects incident = IncidentRules.EffectsAt(Config, Incidents, now, destination.DistrictId, vehicle);
            float expected = CustomerRules.ExpectedSeconds(Config, decorated.Distance, decorated.SuggestedVehicle, incident.ExpectedTimeMultiplier);
            Active = new ActiveOrder
            {
                Order = decorated,
                Modifiers = expansion.Modifiers,
                Effects = expansion.Effects,
                Customer = expansion.Customer,
                AcceptedAt = now,
                LegStartedAt = now,
                Expected = expected,
                Destination = destination,
                Revealed = !expansion.Effects.HidesDestination,
            };
            Active.Visited.Add(destination.Id);
            Customer customer = expansion.Customer;
            var messages = new List<string> { string.Format("Клиент: {0} ({1}) — «{2}»", customer.Name, customer.MoodName, customer.Request) };
            foreach (string text in expansion.Effects.Descriptions)
            {
                if (!string.IsNullOrEmpty(text))
                {
                    messages.Add(text);
                }
            }
            if (!string.IsNullOrEmpty(expansion.Clue))
            {
                messages.Add(expansion.Clue);
            }
            messages.Add(string.Format("Клиент ждёт около {0} с.", GS.RoundI(expected)));
            return messages;
        }

        public List<string> Pickup(float now)
        {
            var messages = new List<string>();
            if (Active == null)
            {
                return messages;
            }
            Active.PickedAt = now;
            if (Active.Modifiers.Contains(OrderModifierRules.HotFood))
            {
                Active.FreshWindow = OrderModifierRules.FreshWindow(ModDef(OrderModifierRules.HotFood), Active.Order.Distance);
                messages.Add(string.Format("Еда горячая ещё примерно {0} с. Поторопитесь!", GS.RoundI(Active.FreshWindow)));
            }
            return messages;
        }

        /// <summary>Вызывать раз в 0,2–0,5 с. Возвращает события для HUD.</summary>
        public List<DirectorEvent> Update(float now, Vector3 courierPosition)
        {
            var events = new List<DirectorEvent>();
            Incident incident = IncidentRules.ActiveAt(Incidents, now);
            string incidentId = incident != null ? incident.Id : "";
            if (incidentId != _announcedIncident)
            {
                if (incident != null)
                {
                    events.Add(new DirectorEvent { Kind = "incident_started", Message = incident.Announce });
                }
                else if (_announcedIncident.Length > 0)
                {
                    events.Add(new DirectorEvent { Kind = "incident_ended", Message = "Происшествие закончилось. Город снова в обычном режиме." });
                }
                _announcedIncident = incidentId;
            }
            if (Active == null)
            {
                return events;
            }
            float fresh = CurrentFreshness(now);
            if (fresh >= 0f)
            {
                foreach (object threshold in Cfg.L(ModDef(OrderModifierRules.HotFood), "warnings"))
                {
                    float value = (float)Cfg.Num(threshold, 0.0);
                    if (fresh < value && !Active.Warned.Contains(value))
                    {
                        Active.Warned.Add(value);
                        events.Add(new DirectorEvent { Kind = "food_cooling", Message = string.Format("Еда остывает: {0}%", GS.RoundI(fresh * 100f)) });
                    }
                }
            }
            if (!Active.Revealed)
            {
                Vector3 destination = Active.Destination.Position;
                float radius = Cfg.F(ModDef(OrderModifierRules.Mystery), "reveal_radius", 45f);
                if (new Vector2(courierPosition.x - destination.x, courierPosition.z - destination.z).magnitude <= radius)
                {
                    Active.Revealed = true;
                    events.Add(new DirectorEvent { Kind = "mystery_revealed", Message = string.Format("Нашли! Получатель — «{0}».", Active.Destination.Name) });
                }
            }
            return events;
        }

        public bool HasActiveOrder { get { return Active != null; } }

        public bool IsDestinationVisible { get { return Active == null || Active.Revealed; } }

        public float CurrentFreshness(float now)
        {
            if (Active == null || !Active.Modifiers.Contains(OrderModifierRules.HotFood) || Active.PickedAt < 0f)
            {
                return -1f;
            }
            return OrderModifierRules.Freshness(ModDef(OrderModifierRules.HotFood), Active.FreshWindow, now - Active.PickedAt);
        }

        public void MovementConstraints(out float walkMultiplier, out bool canSprint, out bool canJump)
        {
            walkMultiplier = 1f;
            canSprint = true;
            canJump = true;
            if (Active == null || Active.PickedAt < 0f)
            {
                return;
            }
            walkMultiplier = Active.Effects.WalkSpeedMultiplier;
            canSprint = Active.Effects.CanSprint;
            canJump = Active.Effects.CanJump;
        }

        public bool CanUseVehicle(string vehicle)
        {
            if (Active == null || Active.PickedAt < 0f)
            {
                return true;
            }
            return Active.Effects.AllowedVehicles.Contains(vehicle);
        }

        public float VehicleSpeedMultiplier(float now, string vehicle)
        {
            string districtId = Active != null ? Active.Destination.DistrictId : "";
            return IncidentRules.EffectsAt(Config, Incidents, now, districtId, vehicle).VehicleSpeedMultiplier;
        }

        public List<string> ContractsLines()
        {
            return Contracts.ConvertAll(ContractRules.ProgressText);
        }

        /// <summary>
        /// Расчёт доставки. extra_money / extra_xp — сколько добавить к штатной награде.
        /// Если ContinueTo задан, заказ не закрывается: впереди остановка цепочки.
        /// </summary>
        public DeliveryResult Deliver(float now, int baseReward, int baseXp, int quality, string vehicle, List<CityPoint> chainCandidates)
        {
            if (Active == null)
            {
                return null;
            }
            List<string> mods = Active.Modifiers;
            ModifierEffects effects = Active.Effects;
            Customer customer = Active.Customer;
            CityPoint destination = Active.Destination;
            bool firstLeg = Active.ChainIndex == 0;
            int gameReward = firstLeg ? baseReward : 0;
            int legReward = firstLeg ? gameReward : Active.LegReward;
            float modMultiplier = firstLeg ? effects.RewardMultiplier : 1f;

            float fresh = CurrentFreshness(now);
            float elapsed = now - Active.LegStartedAt;
            int stars = CustomerRules.Rate(Config, customer, elapsed, Active.Expected, quality, fresh, effects.TimeToleranceMultiplier);
            ProgressionRules.StreakResult streakResult = ProgressionRules.ApplyStreak(Config, Streak, stars);
            Streak = streakResult.Streak;
            BestStreak = Math.Max(BestStreak, Streak);

            string districtId = destination.DistrictId ?? "";
            int repBefore;
            DistrictReputation.TryGetValue(districtId, out repBefore);
            TierInfo tierBefore = ProgressionRules.Tier(Config, repBefore);
            IncidentEffects incident = IncidentRules.EffectsAt(Config, Incidents, now, districtId, vehicle);
            float freshFactor = fresh < 0f ? 1f : OrderModifierRules.FreshnessRewardFactor(ModDef(OrderModifierRules.HotFood), fresh);

            float priced = legReward * modMultiplier;
            int orderMoney = GS.RoundI(priced * freshFactor * (1f + tierBefore.RewardBonus) * incident.RewardMultiplier * streakResult.Multiplier);
            int tipMoney = CustomerRules.Tip(customer, stars, GS.RoundI(priced), effects.TipMultiplier * incident.TipMultiplier);

            int xp = firstLeg ? baseXp + effects.XpBonus : Cfg.I(ModDef(OrderModifierRules.Chain), "stop_xp", 20);
            if (stars == 5)
            {
                xp += 10;
            }

            if (districtId.Length > 0)
            {
                DistrictReputation[districtId] = ProgressionRules.ReputationAfterStars(Config, repBefore, stars);
            }
            int repAfter;
            DistrictReputation.TryGetValue(districtId, out repAfter);
            TierInfo tierAfter = ProgressionRules.Tier(Config, repAfter);
            RatingHistory = ProgressionRules.PushRating(Config, RatingHistory, stars);

            var result = new DeliveryResult();
            result.Messages.Add(string.Format("{0} {1}: «{2}»", CustomerRules.StarsText(stars), customer.Name, CustomerRules.Reaction(Config, stars)));
            if (tipMoney > 0)
            {
                result.Messages.Add(string.Format("Чаевые +{0} ₸", tipMoney));
            }
            if (streakResult.Broken)
            {
                result.Messages.Add("Серия прервана.");
            }
            else if (Streak >= 2)
            {
                result.Messages.Add(string.Format("Серия {0} · оплата ×{1}", Streak, GS.F1(streakResult.Multiplier)));
            }
            if (freshFactor < 0.999f)
            {
                result.Messages.Add(string.Format("Еда остыла до {0}%: оплата ×{1}", GS.RoundI(fresh * 100f), GS.F2(freshFactor)));
            }
            if (incident.Incident.Length > 0 && incident.RewardMultiplier > 1f)
            {
                result.Messages.Add(string.Format("{0}: оплата ×{1}", incident.Incident, GS.F2(incident.RewardMultiplier)));
            }
            if (tierAfter.Tier > tierBefore.Tier)
            {
                result.Messages.Add(string.Format("Район «{0}»: теперь вы «{1}» (+{2}% к оплате)", destination.DistrictName, tierAfter.Name, GS.RoundI(tierAfter.RewardBonus * 100f)));
            }

            ChainStop continueTo = null;
            bool chainCompleted = false;
            if (mods.Contains(OrderModifierRules.Chain))
            {
                Dictionary<string, object> definition = ModDef(OrderModifierRules.Chain);
                int nextIndex = Active.ChainIndex + 1;
                Rng r = RngFor("chain:" + Active.Order.Id + ":" + nextIndex);
                CityPoint stop = null;
                if (nextIndex <= Cfg.I(definition, "extra_stops", 2))
                {
                    stop = OrderModifierRules.PickChainStop(definition, destination.Position, chainCandidates, Active.Visited, r);
                }
                if (stop == null)
                {
                    chainCompleted = Active.ChainIndex >= 1;
                }
                else
                {
                    float hop = Vector3.Distance(destination.Position, stop.Position);
                    Customer nextCustomer = CustomerRules.Generate(Config, r);
                    continueTo = new ChainStop
                    {
                        Point = stop,
                        Distance = hop,
                        RewardPreview = OrderModifierRules.ChainStopReward(definition, hop, nextIndex),
                        Customer = nextCustomer,
                    };
                    result.Messages.Add(string.Format("Остановка {0} из {1}: {2}, {3} м. Клиент: {4}.", nextIndex + 1, Cfg.I(definition, "extra_stops", 2) + 1, stop.Name, GS.RoundI(hop), nextCustomer.Name));
                }
            }

            var deliveryEvent = new ContractRules.DeliveryEvent
            {
                Stars = stars,
                Modifiers = firstLeg ? mods : new List<string> { OrderModifierRules.Chain },
                Streak = Streak,
                DistrictId = districtId,
                Tip = tipMoney,
                ChainCompleted = chainCompleted,
            };
            List<Contract> completed = ContractRules.Advance(Contracts, deliveryEvent);
            int contractMoney = 0;
            int contractXp = 0;
            foreach (Contract c in completed)
            {
                contractMoney += c.RewardMoney;
                contractXp += c.RewardXp;
                result.Messages.Add(string.Format("Контракт выполнен: {0} · +{1} ₸ · +{2} XP", c.Title, c.RewardMoney, c.RewardXp));
            }

            int totalMoney = orderMoney + tipMoney + contractMoney;
            result.Stars = stars;
            result.Streak = Streak;
            result.StreakMultiplier = streakResult.Multiplier;
            result.Freshness = fresh;
            result.OrderMoney = orderMoney;
            result.Tip = tipMoney;
            result.ContractMoney = contractMoney;
            result.ContractXp = contractXp;
            result.GameReward = gameReward;
            result.TotalMoney = totalMoney;
            result.ExtraMoney = totalMoney - gameReward;
            result.Xp = xp + contractXp;
            result.ExtraXp = xp + contractXp - (firstLeg ? baseXp : 0);
            result.ChainCompleted = chainCompleted;
            result.ContinueTo = continueTo;

            _deliveries++;
            _starsTotal += stars;
            _tips += tipMoney;

            if (continueTo == null)
            {
                Active = null;
            }
            else
            {
                Active.ChainIndex++;
                Active.LegStartedAt = now;
                Active.LegReward = continueTo.RewardPreview;
                Active.Customer = continueTo.Customer;
                float allowance = Cfg.F(Cfg.D(Config, "customers"), "approach_allowance_meters", 60f);
                Active.Expected = CustomerRules.ExpectedSeconds(Config, Mathf.Max(0f, continueTo.Distance - allowance), vehicle);
                Active.Destination = new CityPoint
                {
                    Id = continueTo.Point.Id,
                    Name = continueTo.Point.Name,
                    Position = continueTo.Point.Position,
                    DistrictId = continueTo.Point.DistrictId,
                    DistrictName = continueTo.Point.DistrictName,
                };
                Active.Visited.Add(Active.Destination.Id);
            }
            return result;
        }

        public List<string> Abandon()
        {
            return Fail("Заказ отменён. Серия прервана, клиент разочарован.");
        }

        public List<string> Expire()
        {
            return Fail("Заказ сорван по времени. Серия прервана, репутация района снижена.");
        }

        List<string> Fail(string message)
        {
            var messages = new List<string>();
            if (Active == null)
            {
                return messages;
            }
            int wasStreak = Streak;
            Streak = 0;
            string districtId = Active.Destination.DistrictId ?? "";
            if (districtId.Length > 0)
            {
                int points;
                DistrictReputation.TryGetValue(districtId, out points);
                DistrictReputation[districtId] = ProgressionRules.ReputationAfterAbandon(Config, points);
            }
            Active = null;
            messages.Add(message);
            if (wasStreak >= 2)
            {
                messages.Add(string.Format("Потеряна серия из {0} доставок.", wasStreak));
            }
            return messages;
        }

        public Dictionary<string, object> ExportProfile()
        {
            var reputation = new Dictionary<string, object>();
            foreach (KeyValuePair<string, int> pair in DistrictReputation)
            {
                reputation[pair.Key] = pair.Value;
            }
            return new Dictionary<string, object>
            {
                { "version", ProfileVersion },
                { "district_reputation", reputation },
                { "rating_history", RatingHistory.ConvertAll(v => (object)v) },
                { "best_streak_ever", Math.Max(BestStreakEver, BestStreak) },
            };
        }

        /// <summary>Неверные значения отбрасываются: профиль мог быть повреждён или записан старой версией.</summary>
        public void ImportProfile(Dictionary<string, object> data)
        {
            DistrictReputation = new Dictionary<string, int>();
            RatingHistory = new List<int>();
            BestStreakEver = 0;
            if (data == null)
            {
                return;
            }
            int maxPoints = Cfg.I(Cfg.D(Config, "reputation"), "max_points", 100);
            foreach (KeyValuePair<string, object> pair in Cfg.D(data, "district_reputation"))
            {
                if (Cfg.IsNumber(pair.Value))
                {
                    DistrictReputation[pair.Key] = Mathf.Clamp((int)Cfg.Num(pair.Value, 0), 0, maxPoints);
                }
            }
            foreach (object value in Cfg.L(data, "rating_history"))
            {
                if (Cfg.IsNumber(value))
                {
                    RatingHistory.Add(Mathf.Clamp((int)Cfg.Num(value, 5), 1, 5));
                }
            }
            object best = Cfg.Get(data, "best_streak_ever");
            if (Cfg.IsNumber(best))
            {
                BestStreakEver = Math.Max(0, (int)Cfg.Num(best, 0));
            }
        }

        Dictionary<string, object> ModDef(string id)
        {
            return Cfg.D(Cfg.D(Config, "modifiers"), id);
        }

        Rng RngFor(string salt)
        {
            return Rng.FromString(ShiftSeed + ":" + salt);
        }
    }
}
