using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Перевод игровых данных в JSON-словари для LAN и обратно.
    /// Сеть передаёт только числа, строки и идентификаторы каталога, никаких цветов или материалов.
    /// Позиции — в осях Godot-версии (x, y, z), как и вся игровая логика.
    /// </summary>
    public static class NetCodec
    {
        public static List<object> Vec(Vector3 value)
        {
            return new List<object> { (double)value.x, (double)value.y, (double)value.z };
        }

        public static bool TryVec(object value, out Vector3 result)
        {
            result = Vector3.zero;
            var list = value as List<object>;
            if (list == null || list.Count != 3 || !Cfg.IsNumber(list[0]) || !Cfg.IsNumber(list[1]) || !Cfg.IsNumber(list[2]))
            {
                return false;
            }
            result = new Vector3((float)Cfg.Num(list[0], 0), (float)Cfg.Num(list[1], 0), (float)Cfg.Num(list[2], 0));
            return GS.Finite(result);
        }

        public static Vector3 V(Dictionary<string, object> source, string key, Vector3 fallback)
        {
            Vector3 result;
            return TryVec(Cfg.Get(source, key), out result) ? result : fallback;
        }

        public static bool IsInt(object value)
        {
            if (!Cfg.IsNumber(value))
            {
                return false;
            }
            double number = Cfg.Num(value, double.NaN);
            return !double.IsNaN(number) && !double.IsInfinity(number) && Math.Floor(number) == number && Math.Abs(number) <= int.MaxValue;
        }

        public static int Int(Dictionary<string, object> source, string key, int fallback)
        {
            object value = Cfg.Get(source, key);
            return IsInt(value) ? (int)Cfg.Num(value, fallback) : fallback;
        }

        public static long Long(Dictionary<string, object> source, string key, long fallback)
        {
            object value = Cfg.Get(source, key);
            if (!Cfg.IsNumber(value))
            {
                return fallback;
            }
            double number = Cfg.Num(value, fallback);
            return double.IsNaN(number) || double.IsInfinity(number) ? fallback : (long)number;
        }

        public static Dictionary<string, object> Appearance(Appearance appearance)
        {
            Appearance normal = CosmeticCatalog.Normalize(appearance);
            return new Dictionary<string, object> { { "outfit", normal.Outfit }, { "backpack", normal.Backpack }, { "vehicle_paint", normal.VehiclePaint } };
        }

        public static Appearance ReadAppearance(object value)
        {
            var source = value as Dictionary<string, object>;
            if (source == null)
            {
                return new Appearance();
            }
            return CosmeticCatalog.Normalize(new Appearance
            {
                Outfit = Cfg.S(source, "outfit", "classic_blue"),
                Backpack = Cfg.S(source, "backpack", "classic"),
                VehiclePaint = Cfg.S(source, "vehicle_paint", "factory"),
            });
        }

        // --- Профиль ----------------------------------------------------------------------------

        /// <summary>Публичная часть профиля: без данных расширенной одиночной смены.</summary>
        public static Dictionary<string, object> Profile(Profile profile)
        {
            Dictionary<string, object> result = profile.ToJson();
            result.Remove("expansion");
            return result;
        }

        public static Profile ReadProfile(object value, int levelStep)
        {
            string notice = "";
            return ProfileStore.FromDictionary(value as Dictionary<string, object>, levelStep, ref notice, false);
        }

        // --- Заказ ----------------------------------------------------------------------------------

        public static Dictionary<string, object> Order(Order order)
        {
            if (order == null)
            {
                return new Dictionary<string, object>();
            }
            var result = new Dictionary<string, object>
            {
                { "id", order.Id }, { "title", order.Title }, { "type", order.Type }, { "type_name", order.TypeName },
                { "pickup_name", order.PickupName }, { "delivery_name", order.DeliveryName },
                { "pickup_position", Vec(order.PickupPosition) }, { "delivery_position", Vec(order.DeliveryPosition) },
                { "pickup_id", order.PickupId }, { "delivery_id", order.DeliveryId },
                { "pickup_district", order.PickupDistrict }, { "delivery_district", order.DeliveryDistrict },
                { "pickup_district_id", order.PickupDistrictId }, { "delivery_district_id", order.DeliveryDistrictId },
                { "district_route", order.DistrictRoute }, { "route_band", order.RouteBand }, { "suggested_vehicle", order.SuggestedVehicle },
                { "distance", (double)order.Distance }, { "base_reward", order.BaseReward }, { "reward", order.Reward },
                { "required_level", order.RequiredLevel }, { "xp", order.Xp }, { "time_limit", (double)order.TimeLimit },
                { "state", order.State }, { "locked", order.Locked }, { "remaining", (double)order.Remaining },
                { "owner_id", order.OwnerId }, { "handoffs", order.HandoffHistory.Count },
            };
            if (order.IsFragile)
            {
                result["quality"] = (double)order.Quality;
                result["quality_bonus_max"] = order.QualityBonusMax;
                result["quality_bonus"] = FragileRules.QualityBonus(order);
            }
            if (order.IsEventOrder)
            {
                result["event_id"] = order.EventId;
                result["event_name"] = order.EventName;
                result["event_starts_at"] = (double)order.EventStartsAt;
                result["event_ends_at"] = (double)order.EventEndsAt;
                result["event_bonus_multiplier"] = (double)order.EventBonusMultiplier;
                result["event_bonus"] = order.EventBonus;
                result["event_remaining"] = (double)order.EventRemaining;
                result["event_bonus_money"] = order.EventBonusMoney;
                result["event_bonus_available"] = order.EventBonusAvailable;
            }
            return result;
        }

        public static Order ReadOrder(object value)
        {
            var source = value as Dictionary<string, object>;
            if (source == null || source.Count == 0 || !IsInt(Cfg.Get(source, "id")))
            {
                return null;
            }
            var order = new Order
            {
                Id = Int(source, "id", 0),
                Title = Cfg.S(source, "title", ""),
                Type = Cfg.S(source, "type", "standard"),
                TypeName = Cfg.S(source, "type_name", "Стандарт"),
                PickupName = Cfg.S(source, "pickup_name", ""),
                DeliveryName = Cfg.S(source, "delivery_name", ""),
                PickupPosition = V(source, "pickup_position", Vector3.zero),
                DeliveryPosition = V(source, "delivery_position", Vector3.zero),
                PickupId = Cfg.S(source, "pickup_id", ""),
                DeliveryId = Cfg.S(source, "delivery_id", ""),
                PickupDistrict = Cfg.S(source, "pickup_district", ""),
                DeliveryDistrict = Cfg.S(source, "delivery_district", ""),
                PickupDistrictId = Cfg.S(source, "pickup_district_id", ""),
                DeliveryDistrictId = Cfg.S(source, "delivery_district_id", ""),
                DistrictRoute = Cfg.S(source, "district_route", ""),
                RouteBand = Cfg.S(source, "route_band", "local"),
                SuggestedVehicle = Cfg.S(source, "suggested_vehicle", "walk"),
                Distance = Cfg.F(source, "distance", 0f),
                BaseReward = Int(source, "base_reward", 0),
                Reward = Int(source, "reward", 0),
                RequiredLevel = Int(source, "required_level", 1),
                Xp = Int(source, "xp", 0),
                TimeLimit = Cfg.F(source, "time_limit", 0f),
                State = Cfg.S(source, "state", "Available"),
                Locked = Cfg.B(source, "locked", false),
                Remaining = Cfg.F(source, "remaining", 0f),
                OwnerId = Int(source, "owner_id", 0),
                Quality = Cfg.F(source, "quality", 100f),
                QualityBonusMax = Int(source, "quality_bonus_max", 0),
                QualityBonus = Int(source, "quality_bonus", 0),
                EventId = Cfg.S(source, "event_id", ""),
                EventName = Cfg.S(source, "event_name", ""),
                EventStartsAt = Cfg.F(source, "event_starts_at", 0f),
                EventEndsAt = Cfg.F(source, "event_ends_at", 0f),
                EventBonusMultiplier = Cfg.F(source, "event_bonus_multiplier", 1.5f),
                EventBonus = Int(source, "event_bonus", 0),
                EventRemaining = Cfg.F(source, "event_remaining", 0f),
                EventBonusMoney = Int(source, "event_bonus_money", 0),
                EventBonusAvailable = Cfg.B(source, "event_bonus_available", false),
            };
            int handoffs = Mathf.Clamp(Int(source, "handoffs", 0), 0, 64);
            for (int index = 0; index < handoffs; index++)
            {
                order.HandoffHistory.Add(new long[3]);
            }
            return order;
        }

        /// <summary>Сравнение списков заказов без счётчиков, которые меняются каждые полсекунды.</summary>
        public static string OrderSignature(List<Order> orders)
        {
            var parts = new System.Text.StringBuilder();
            foreach (Order order in orders)
            {
                parts.Append(order.Id).Append(':').Append(order.State).Append(':').Append(order.Locked ? 1 : 0).Append(':').Append(order.Reward).Append('|');
            }
            return parts.ToString();
        }

        // --- Событие района ----------------------------------------------------------------------

        public static Dictionary<string, object> Event(DistrictEventRules.Snapshot snapshot)
        {
            if (snapshot == null)
            {
                return new Dictionary<string, object>();
            }
            return new Dictionary<string, object>
            {
                { "id", snapshot.Id }, { "phase", snapshot.Phase }, { "name", snapshot.Name }, { "district_id", snapshot.DistrictId },
                { "district_name", snapshot.DistrictName }, { "starts_in", (double)snapshot.StartsIn }, { "remaining", (double)snapshot.Remaining },
                { "starts_at", (double)snapshot.StartsAt }, { "ends_at", (double)snapshot.EndsAt }, { "elapsed", (double)snapshot.Elapsed },
                { "bonus_multiplier", (double)snapshot.BonusMultiplier }, { "delivered", snapshot.Delivered }, { "bonus_money", snapshot.BonusMoney },
            };
        }

        public static DistrictEventRules.Snapshot ReadEvent(object value)
        {
            var source = value as Dictionary<string, object>;
            if (source == null || source.Count == 0)
            {
                return null;
            }
            return new DistrictEventRules.Snapshot
            {
                Id = Cfg.S(source, "id", ""),
                Phase = Cfg.S(source, "phase", "ended"),
                Name = Cfg.S(source, "name", DistrictEventRules.EventName),
                DistrictId = Cfg.S(source, "district_id", DistrictEventRules.DistrictId),
                DistrictName = Cfg.S(source, "district_name", DistrictEventRules.DistrictNameValue),
                StartsIn = Cfg.F(source, "starts_in", 0f),
                Remaining = Cfg.F(source, "remaining", 0f),
                StartsAt = Cfg.F(source, "starts_at", 0f),
                EndsAt = Cfg.F(source, "ends_at", 0f),
                Elapsed = Cfg.F(source, "elapsed", 0f),
                BonusMultiplier = Cfg.F(source, "bonus_multiplier", 1.5f),
                Delivered = Int(source, "delivered", 0),
                BonusMoney = Int(source, "bonus_money", 0),
            };
        }

        public static Dictionary<string, object> OrderEvent(DistrictEventRules.OrderView view)
        {
            if (view == null)
            {
                return new Dictionary<string, object>();
            }
            return new Dictionary<string, object>
            {
                { "id", view.Id }, { "name", view.Name }, { "remaining", (double)view.Remaining },
                { "bonus_multiplier", (double)view.BonusMultiplier }, { "bonus_money", view.BonusMoney }, { "bonus_available", view.BonusAvailable },
            };
        }

        public static DistrictEventRules.OrderView ReadOrderEvent(object value)
        {
            var source = value as Dictionary<string, object>;
            if (source == null || source.Count == 0)
            {
                return null;
            }
            return new DistrictEventRules.OrderView
            {
                Id = Cfg.S(source, "id", ""),
                Name = Cfg.S(source, "name", DistrictEventRules.EventName),
                Remaining = Cfg.F(source, "remaining", 0f),
                BonusMultiplier = Cfg.F(source, "bonus_multiplier", 1.5f),
                BonusMoney = Int(source, "bonus_money", 0),
                BonusAvailable = Cfg.B(source, "bonus_available", false),
            };
        }
    }
}
