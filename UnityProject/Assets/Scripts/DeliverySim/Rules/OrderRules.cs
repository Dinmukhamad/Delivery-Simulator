using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Порт fragile_rules.gd.</summary>
    public static class FragileRules
    {
        public static int RequiredLevel(Dictionary<string, object> balance)
        {
            return Math.Max(1, Cfg.I(balance, "fragile_required_level", 5));
        }

        public static void Initialize(Order order, Dictionary<string, object> balance)
        {
            int maximum = Math.Max(0, GS.RoundI(Cfg.F(balance, "fragile_quality_bonus", 100f)));
            order.Quality = 100f;
            order.QualityBonusMax = maximum;
            order.QualityBonus = maximum;
            order.LastImpactMsec = -1;
        }

        public static int QualityBonus(Order order)
        {
            if (order == null)
            {
                return 0;
            }
            float maximum = Mathf.Max(0f, order.QualityBonusMax);
            float quality = Mathf.Clamp(order.Quality, 0f, 100f);
            return GS.RoundI(maximum * quality / 100f);
        }

        public static bool ApplyImpact(Order order, float normalSpeed, long nowMsec, Dictionary<string, object> balance)
        {
            if (order == null || !order.IsFragile || !order.PickedUp || !GS.Finite(normalSpeed) || nowMsec < 0)
            {
                return false;
            }
            float threshold = Mathf.Max(0f, Cfg.F(balance, "fragile_impact_threshold", 4f));
            if (normalSpeed < threshold || normalSpeed <= 0f)
            {
                return false;
            }
            long cooldown = Math.Max(0, Cfg.I(balance, "fragile_impact_cooldown_msec", 1000));
            if (order.LastImpactMsec >= 0 && nowMsec - order.LastImpactMsec < cooldown)
            {
                return false;
            }
            float quality = Mathf.Clamp(order.Quality, 0f, 100f);
            float damage = Mathf.Clamp(normalSpeed * Mathf.Max(0f, Cfg.F(balance, "fragile_damage_per_mps", 4f)), 0f, 100f);
            if (quality <= 0f || damage <= 0f)
            {
                return false;
            }
            order.Quality = Mathf.Max(0f, quality - damage);
            order.QualityBonus = QualityBonus(order);
            order.LastImpactMsec = nowMsec;
            return true;
        }
    }

    /// <summary>Порт city_order_rules.gd: какие заказы появляются на доске.</summary>
    public static class CityOrderRules
    {
        public sealed class Config
        {
            public int MinimumLocalOrders = 2;
            public float RegionalChance = 0.65f;
            public float MinimumDeliveryDistance = 8f;
            public float ExpressReferenceSpeed = 4.5f;
            public float ExpressTimeFactor = 1.7f;
            public float ExpressHandlingSeconds = 18f;
            public float ExpressMinimumSeconds = 45f;
            public Dictionary<string, float> RouteCap = new Dictionary<string, float>();
            public Dictionary<string, float> PickupAccess = new Dictionary<string, float>();
        }

        static readonly Dictionary<string, float> DefaultCaps = new Dictionary<string, float> { { "walk", 130f }, { "bicycle", 220f }, { "scooter", 380f }, { "car", 700f } };
        static readonly Dictionary<string, float> DefaultAccess = new Dictionary<string, float> { { "walk", 95f }, { "bicycle", 180f }, { "scooter", 300f }, { "car", 520f } };

        public static Config LoadConfig()
        {
            Dictionary<string, object> source = GameData.Load("city_orders");
            var config = new Config
            {
                MinimumLocalOrders = Mathf.Clamp(Cfg.I(source, "minimum_local_orders", 2), 2, 4),
                RegionalChance = Mathf.Clamp01(Cfg.F(source, "regional_chance", 0.65f)),
                MinimumDeliveryDistance = Mathf.Clamp(Cfg.F(source, "minimum_delivery_distance", 8f), 2f, 20f),
                ExpressReferenceSpeed = Mathf.Clamp(Cfg.F(source, "express_reference_speed", 4.5f), 2f, 10f),
                ExpressTimeFactor = Mathf.Clamp(Cfg.F(source, "express_time_factor", 1.7f), 1f, 3f),
                ExpressHandlingSeconds = Mathf.Clamp(Cfg.F(source, "express_handling_seconds", 18f), 10f, 60f),
                ExpressMinimumSeconds = Mathf.Clamp(Cfg.F(source, "express_minimum_seconds", 45f), 30f, 120f),
            };
            Dictionary<string, object> caps = Cfg.D(source, "route_cap_meters");
            Dictionary<string, object> access = Cfg.D(source, "pickup_access_meters");
            foreach (KeyValuePair<string, float> pair in DefaultCaps)
            {
                config.RouteCap[pair.Key] = Mathf.Clamp(Cfg.F(caps, pair.Key, pair.Value), 40f, 800f);
                config.PickupAccess[pair.Key] = Mathf.Clamp(Cfg.F(access, pair.Key, DefaultAccess[pair.Key]), 30f, 600f);
            }
            // Пешие заказы остаются местными, даже если баланс случайно раздуть.
            config.RouteCap["walk"] = Mathf.Min(150f, config.RouteCap["walk"]);
            config.PickupAccess["walk"] = Mathf.Min(110f, config.PickupAccess["walk"]);
            return config;
        }

        public static int LocalOrderCount(List<Order> orders, Config config)
        {
            int count = 0;
            float limit = config.RouteCap["walk"];
            foreach (Order order in orders)
            {
                if (order.Type == "standard" && order.Distance <= limit)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>Кварталы и прямые улицы: оценка «по Манхэттену». Точный путь даёт навигация.</summary>
        public static float EstimateDistance(Vector3 from, Vector3 to)
        {
            return Mathf.Abs(from.x - to.x) + Mathf.Abs(from.z - to.z);
        }

        public static string MobilityForProfile(Profile profile, Dictionary<string, VehicleDef> definitions)
        {
            string selected = "walk";
            foreach (string id in new[] { "bicycle", "scooter", "car" })
            {
                VehicleDef definition;
                if (definitions.TryGetValue(id, out definition) && profile.OwnedVehicles.Contains(id) && profile.Level >= definition.RequiredLevel)
                {
                    selected = id;
                }
            }
            return selected;
        }

        sealed class Candidate
        {
            public CityPoint Pickup;
            public List<CityPoint> Destinations;
        }

        /// <summary>Курьер, для которого подбирается заказ: профиль и позиция (порт словаря couriers из city_order_rules.gd).</summary>
        public struct Courier
        {
            public Profile Profile;
            public Vector3 Position;
        }

        sealed class CourierOption
        {
            public string Vehicle;
            public int Level;
            public Vector3 Position;
            public float Cap;
            public float Access;
        }

        public static Order MakeOrder(int orderId, List<CityPoint> pickups, List<CityPoint> destinations, Dictionary<string, object> balance,
            Profile profile, Vector3 courierPosition, Dictionary<string, VehicleDef> definitions, Config config, bool first, bool localOnly)
        {
            var couriers = new List<Courier> { new Courier { Profile = profile, Position = courierPosition } };
            return MakeOrder(orderId, pickups, destinations, balance, couriers, definitions, config, first, localOnly);
        }

        /// <summary>Заказ для нескольких курьеров (LAN): маршрут подбирается под транспорт одного из них.</summary>
        public static Order MakeOrder(int orderId, List<CityPoint> pickups, List<CityPoint> destinations, Dictionary<string, object> balance,
            List<Courier> couriers, Dictionary<string, VehicleDef> definitions, Config config, bool first, bool localOnly)
        {
            if (pickups.Count == 0 || destinations.Count == 0)
            {
                return null;
            }
            var options = new List<CourierOption>();
            int highestLevel = 1;
            foreach (Courier courier in couriers)
            {
                if (courier.Profile == null || !GS.Finite(courier.Position))
                {
                    continue;
                }
                string mobility = MobilityForProfile(courier.Profile, definitions);
                options.Add(new CourierOption { Vehicle = mobility, Level = courier.Profile.Level, Position = courier.Position, Cap = config.RouteCap[mobility], Access = config.PickupAccess[mobility] });
                highestLevel = Math.Max(highestLevel, courier.Profile.Level);
            }
            if (options.Count == 0)
            {
                options.Add(new CourierOption { Vehicle = "walk", Level = 1, Position = new Vector3(-23f, 0f, 4f), Cap = config.RouteCap["walk"], Access = config.PickupAccess["walk"] });
            }
            var preferred = new List<CourierOption>();
            float bestCap = localOnly ? float.PositiveInfinity : float.NegativeInfinity;
            foreach (CourierOption candidate in options)
            {
                if ((localOnly && candidate.Cap < bestCap) || (!localOnly && candidate.Cap > bestCap))
                {
                    preferred.Clear();
                    bestCap = candidate.Cap;
                }
                if (Mathf.Approximately(candidate.Cap, bestCap))
                {
                    preferred.Add(candidate);
                }
            }
            CourierOption chosen = Rng.Pick(preferred);
            string vehicle = chosen.Vehicle;
            Vector3 courierPosition = chosen.Position;
            float chosenCap = chosen.Cap;
            float chosenAccess = chosen.Access;
            float localCap = config.RouteCap["walk"];
            float cap = chosenCap;
            bool regional = !first && !localOnly && cap > localCap && Rng.GlobalRandf() < config.RegionalChance;
            if (!regional)
            {
                cap = localCap;
            }
            CityPoint pickup = null;
            CityPoint destination = null;
            if (first && ValidPair(pickups[0], destinations[0], config.MinimumDeliveryDistance, localCap))
            {
                pickup = pickups[0];
                destination = destinations[0];
            }
            else
            {
                float accessLimit = regional ? chosenAccess : config.PickupAccess["walk"];
                ChoosePair(pickups, destinations, courierPosition, config.MinimumDeliveryDistance, cap, accessLimit, regional ? localCap : 0f, out pickup, out destination);
                if (pickup == null && regional)
                {
                    // Новый велосипед всё равно получает местную работу, если средний маршрут не нашёлся.
                    regional = false;
                    ChoosePair(pickups, destinations, courierPosition, config.MinimumDeliveryDistance, localCap, config.PickupAccess["walk"], 0f, out pickup, out destination);
                }
            }
            if (pickup == null)
            {
                return null;
            }
            float distance = EstimateDistance(pickup.Position, destination.Position);
            float approach = EstimateDistance(courierPosition, pickup.Position);
            bool fragile = !first && !localOnly && highestLevel >= FragileRules.RequiredLevel(balance) && Rng.GlobalRandf() < Mathf.Clamp01(Cfg.F(balance, "fragile_chance", 0.25f));
            int expressLevel = Math.Max(1, Cfg.I(balance, "express_required_level", 3));
            bool express = !first && !localOnly && !fragile && highestLevel >= expressLevel && Rng.GlobalRandf() < 0.3f;
            int minimum = Math.Max(0, Cfg.I(balance, "base_reward_min", 110));
            int maximum = Math.Max(minimum, Cfg.I(balance, "base_reward_max", 160));
            int baseReward = Rng.GlobalRange(minimum, maximum) + GS.RoundI(distance * Mathf.Max(0f, Cfg.F(balance, "distance_reward", 3.5f)));
            float multiplier = fragile ? Cfg.F(balance, "fragile_multiplier", 1.3f) : (express ? Cfg.F(balance, "express_multiplier", 1.5f) : 1f);
            var order = new Order
            {
                Id = orderId,
                Title = pickup.Name + " → " + destination.Name,
                Type = fragile ? "fragile" : (express ? "express" : "standard"),
                TypeName = fragile ? "Хрупкий груз" : (express ? "Экспресс" : "Стандарт"),
                PickupName = pickup.Name,
                DeliveryName = destination.Name,
                PickupPosition = pickup.Position,
                DeliveryPosition = destination.Position,
                PickupId = pickup.Id,
                DeliveryId = destination.Id,
                PickupDistrict = pickup.DistrictName,
                DeliveryDistrict = destination.DistrictName,
                PickupDistrictId = pickup.DistrictId,
                DeliveryDistrictId = destination.DistrictId,
                DistrictRoute = pickup.DistrictName == destination.DistrictName ? pickup.DistrictName : pickup.DistrictName + " → " + destination.DistrictName,
                RouteBand = regional ? "regional" : "local",
                SuggestedVehicle = regional ? vehicle : "walk",
                Distance = distance,
                BaseReward = baseReward,
                Reward = GS.RoundI(baseReward * Mathf.Max(0f, multiplier)),
                RequiredLevel = fragile ? FragileRules.RequiredLevel(balance) : (express ? expressLevel : 1),
                Xp = fragile ? Cfg.I(balance, "fragile_xp", 75) : (express ? Cfg.I(balance, "express_xp", 75) : Cfg.I(balance, "standard_xp", 50)),
                TimeLimit = Mathf.Max(config.ExpressMinimumSeconds, (approach + distance) / config.ExpressReferenceSpeed * config.ExpressTimeFactor + config.ExpressHandlingSeconds),
                State = "Available",
            };
            if (fragile)
            {
                FragileRules.Initialize(order, balance);
            }
            return order;
        }

        static void ChoosePair(List<CityPoint> pickups, List<CityPoint> destinations, Vector3 origin, float minimum, float cap, float access, float minimumTrip,
            out CityPoint pickup, out CityPoint destination)
        {
            pickup = null;
            destination = null;
            var nearby = new List<Candidate>();
            var fallback = new List<Candidate>();
            float nearest = float.PositiveInfinity;
            foreach (CityPoint candidatePickup in pickups)
            {
                var choices = new List<CityPoint>();
                foreach (CityPoint candidateDestination in destinations)
                {
                    if (ValidPair(candidatePickup, candidateDestination, Mathf.Max(minimum, minimumTrip + 0.01f), cap))
                    {
                        choices.Add(candidateDestination);
                    }
                }
                if (choices.Count == 0)
                {
                    continue;
                }
                float approach = EstimateDistance(origin, candidatePickup.Position);
                var entry = new Candidate { Pickup = candidatePickup, Destinations = choices };
                if (approach <= access)
                {
                    nearby.Add(entry);
                }
                if (approach < nearest - 0.01f)
                {
                    nearest = approach;
                    fallback.Clear();
                }
                if (Mathf.Abs(approach - nearest) <= 0.01f)
                {
                    fallback.Add(entry);
                }
            }
            List<Candidate> pool = nearby.Count > 0 ? nearby : fallback;
            if (pool.Count == 0)
            {
                return;
            }
            Candidate selected = Rng.Pick(pool);
            pickup = selected.Pickup;
            destination = Rng.Pick(selected.Destinations);
        }

        static bool ValidPair(CityPoint pickup, CityPoint destination, float minimum, float cap)
        {
            if (pickup == null || destination == null || pickup.Id == destination.Id)
            {
                return false;
            }
            float distance = EstimateDistance(pickup.Position, destination.Position);
            return distance >= minimum && distance <= cap;
        }
    }

    /// <summary>Порт district_event_rules.gd: событие «Обеденный час».</summary>
    public static class DistrictEventRules
    {
        public const string EventKey = "lunch_rush";
        public const string EventName = "Обеденный час";
        public const string DistrictId = "business";
        public const string DistrictNameValue = "Деловой центр";
        static readonly string[] DefaultPickups = { "pickup_espresso" };
        static readonly string[] DefaultDeliveries = { "delivery_northstar", "delivery_metro", "delivery_courier_hub", "delivery_riverbank", "delivery_summit", "delivery_insurance" };

        public sealed class Config
        {
            public float FirstStart = 45f;
            public float Duration = 180f;
            public float Cooldown = 300f;
            public int AvailableOrders = 3;
            public float BonusMultiplier = 1.5f;
            public float MaximumRoute = 130f;
            public List<string> PickupIds = new List<string>(DefaultPickups);
            public List<string> DeliveryIds = new List<string>(DefaultDeliveries);
        }

        public sealed class Snapshot
        {
            public string Id = "";
            public string Phase = "ended";
            public string Name = EventName;
            public string DistrictId = DistrictEventRules.DistrictId;
            public string DistrictName = DistrictNameValue;
            public float StartsIn;
            public float Remaining;
            public float StartsAt;
            public float EndsAt;
            public float Elapsed;
            public float BonusMultiplier = 1.5f;
            public int Delivered;
            public int BonusMoney;

            public Snapshot Clone()
            {
                return (Snapshot)MemberwiseClone();
            }
        }

        public sealed class OrderView
        {
            public string Id;
            public string Name;
            public float Remaining;
            public float BonusMultiplier;
            public int BonusMoney;
            public bool BonusAvailable;
        }

        public static Config LoadConfig()
        {
            Dictionary<string, object> source = GameData.Load("district_events");
            return new Config
            {
                FirstStart = Mathf.Clamp(Cfg.F(source, "first_start_seconds", 45f), 5f, 300f),
                Duration = Mathf.Clamp(Cfg.F(source, "duration_seconds", 180f), 30f, 600f),
                Cooldown = Mathf.Clamp(Cfg.F(source, "cooldown_seconds", 300f), 30f, 1800f),
                AvailableOrders = (int)Mathf.Clamp(Cfg.F(source, "available_orders", 3f), 1f, 3f),
                BonusMultiplier = Mathf.Clamp(Cfg.F(source, "bonus_multiplier", 1.5f), 1f, 2f),
                MaximumRoute = Mathf.Clamp(Cfg.F(source, "maximum_route_meters", 130f), 40f, 130f),
                PickupIds = AddressIds(Cfg.Strings(source, "pickup_ids"), DefaultPickups),
                DeliveryIds = AddressIds(Cfg.Strings(source, "delivery_ids"), DefaultDeliveries),
            };
        }

        static List<string> AddressIds(List<string> value, string[] fallback)
        {
            var result = new List<string>();
            foreach (string entry in value)
            {
                if (Array.IndexOf(fallback, entry) >= 0 && !result.Contains(entry))
                {
                    result.Add(entry);
                }
            }
            return result.Count == 0 ? new List<string>(fallback) : result;
        }

        public static Snapshot Take(float elapsedSeconds, bool running, Config config)
        {
            float elapsed = GS.Finite(elapsedSeconds) ? Mathf.Max(0f, elapsedSeconds) : 0f;
            float cycleSeconds = config.Duration + config.Cooldown;
            int cycle = elapsed < config.FirstStart ? 0 : Mathf.FloorToInt((elapsed - config.FirstStart) / cycleSeconds);
            float startsAt = config.FirstStart + cycle * cycleSeconds;
            float endsAt = startsAt + config.Duration;
            string phase = "waiting";
            if (!running)
            {
                phase = "ended";
            }
            else if (elapsed >= config.FirstStart)
            {
                phase = elapsed < endsAt ? "active" : "cooldown";
            }
            float nextStart = elapsed < config.FirstStart ? startsAt : (phase == "cooldown" ? startsAt + cycleSeconds : startsAt);
            return new Snapshot
            {
                Id = EventKey + ":" + (cycle + 1),
                Phase = phase,
                StartsIn = running ? Mathf.Max(0f, nextStart - elapsed) : 0f,
                Remaining = phase == "active" ? Mathf.Max(0f, endsAt - elapsed) : 0f,
                StartsAt = startsAt,
                EndsAt = endsAt,
                Elapsed = elapsed,
                BonusMultiplier = config.BonusMultiplier,
            };
        }

        public static List<Order> NormalOrders(List<Order> orders)
        {
            return orders.FindAll(o => !o.IsEventOrder);
        }

        public static bool CanAccept(Order order, Snapshot snapshot)
        {
            if (!order.IsEventOrder)
            {
                return true;
            }
            return snapshot.Phase == "active" && order.EventId == snapshot.Id && snapshot.Elapsed < order.EventEndsAt;
        }

        public static Order MakeOrder(int orderId, List<CityPoint> pickups, List<CityPoint> destinations, Dictionary<string, object> balance,
            Snapshot snapshot, Config config, List<Order> existing)
        {
            if (snapshot.Phase != "active" || orderId <= 0)
            {
                return null;
            }
            var usedPairs = new HashSet<string>();
            foreach (Order order in existing)
            {
                if (order.EventId == snapshot.Id)
                {
                    usedPairs.Add(order.PickupId + "|" + order.DeliveryId);
                }
            }
            var pairs = new List<KeyValuePair<CityPoint, CityPoint>>();
            foreach (CityPoint pickup in pickups)
            {
                if (!config.PickupIds.Contains(pickup.Id) || pickup.DistrictId != DistrictId)
                {
                    continue;
                }
                foreach (CityPoint destination in destinations)
                {
                    if (!config.DeliveryIds.Contains(destination.Id) || destination.DistrictId != DistrictId)
                    {
                        continue;
                    }
                    float distance = CityOrderRules.EstimateDistance(pickup.Position, destination.Position);
                    if (pickup.Id == destination.Id || usedPairs.Contains(pickup.Id + "|" + destination.Id) || distance < 8f || distance > config.MaximumRoute)
                    {
                        continue;
                    }
                    pairs.Add(new KeyValuePair<CityPoint, CityPoint>(pickup, destination));
                }
            }
            if (pairs.Count == 0)
            {
                return null;
            }
            KeyValuePair<CityPoint, CityPoint> selected = Rng.Pick(pairs);
            CityPoint from = selected.Key;
            CityPoint to = selected.Value;
            float routeDistance = CityOrderRules.EstimateDistance(from.Position, to.Position);
            int minimum = Math.Max(0, Cfg.I(balance, "base_reward_min", 110));
            int maximum = Math.Max(minimum, Cfg.I(balance, "base_reward_max", 160));
            int baseReward = Rng.GlobalRange(minimum, maximum) + GS.RoundI(routeDistance * Mathf.Max(0f, Cfg.F(balance, "distance_reward", 3.5f)));
            int bonus = Mathf.FloorToInt(baseReward * (snapshot.BonusMultiplier - 1f));
            return new Order
            {
                Id = orderId,
                Title = from.Name + " → " + to.Name,
                Type = "standard",
                TypeName = EventName,
                PickupName = from.Name,
                DeliveryName = to.Name,
                PickupPosition = from.Position,
                DeliveryPosition = to.Position,
                PickupId = from.Id,
                DeliveryId = to.Id,
                PickupDistrict = DistrictNameValue,
                DeliveryDistrict = DistrictNameValue,
                PickupDistrictId = DistrictId,
                DeliveryDistrictId = DistrictId,
                DistrictRoute = DistrictNameValue,
                RouteBand = "local",
                SuggestedVehicle = "walk",
                Distance = routeDistance,
                BaseReward = baseReward,
                Reward = baseReward,
                RequiredLevel = 1,
                Xp = Math.Max(0, Cfg.I(balance, "standard_xp", 50)),
                TimeLimit = 0f,
                EventId = snapshot.Id,
                EventName = EventName,
                EventStartsAt = snapshot.StartsAt,
                EventEndsAt = snapshot.EndsAt,
                EventBonusMultiplier = snapshot.BonusMultiplier,
                EventBonus = bonus,
                EventRemaining = snapshot.Remaining,
                EventBonusMoney = bonus,
                EventBonusAvailable = true,
            };
        }

        public static int BonusForDelivery(Order order, int normalMoney, float elapsedSeconds, Config config)
        {
            if (!order.IsEventOrder || normalMoney <= 0 || !GS.Finite(elapsedSeconds))
            {
                return 0;
            }
            Snapshot snapshot = Take(elapsedSeconds, true, config);
            if (!CanAccept(order, snapshot) || order.Type != "standard")
            {
                return 0;
            }
            // Срок бонуса берётся из расписания, а не из полей заказа.
            if (!Mathf.Approximately(order.EventStartsAt, snapshot.StartsAt) || !Mathf.Approximately(order.EventEndsAt, snapshot.EndsAt))
            {
                return 0;
            }
            return Mathf.FloorToInt(normalMoney * (snapshot.BonusMultiplier - 1f));
        }

        public static OrderView View(Order order, float elapsedSeconds, bool running, Config config)
        {
            if (order == null || !order.IsEventOrder)
            {
                return null;
            }
            float remaining = Mathf.Max(0f, order.EventEndsAt - elapsedSeconds);
            int bonus = running ? BonusForDelivery(order, order.Reward, elapsedSeconds, config) : 0;
            return new OrderView
            {
                Id = order.EventId,
                Name = string.IsNullOrEmpty(order.EventName) ? EventName : order.EventName,
                Remaining = running ? remaining : 0f,
                BonusMultiplier = order.EventBonusMultiplier,
                BonusMoney = bonus,
                BonusAvailable = bonus > 0,
            };
        }

        public static void PublishOrderFields(Order order, float elapsedSeconds, bool running, Config config)
        {
            OrderView view = View(order, elapsedSeconds, running, config);
            if (view == null)
            {
                return;
            }
            order.EventRemaining = view.Remaining;
            order.EventBonusMoney = view.BonusMoney;
            order.EventBonusAvailable = view.BonusAvailable;
        }
    }
}
