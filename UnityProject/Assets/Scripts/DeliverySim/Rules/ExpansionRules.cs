using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    public sealed class Customer
    {
        public string Name = "Клиент";
        public string Mood = "regular";
        public string MoodName = "";
        public string Request = "";
        public float TimeTolerance = 1f;
        public float TipRate;
        public int QualityStrict;
    }

    public sealed class ModifierEffects
    {
        public float RewardMultiplier = 1f;
        public int XpBonus;
        public float WalkSpeedMultiplier = 1f;
        public bool CanSprint = true;
        public bool CanJump = true;
        public List<string> AllowedVehicles = new List<string>(OrderModifierRules.AllVehicles);
        public float TipMultiplier = 1f;
        public float TimeToleranceMultiplier = 1f;
        public bool HidesDestination;
        public List<string> Tags = new List<string>();
        public List<string> Descriptions = new List<string>();
    }

    public sealed class TierInfo
    {
        public int Tier;
        public string Name = "";
        public float RewardBonus;
        public string NextName = "";
        public int NextAt = -1;
    }

    public sealed class OrderExpansion
    {
        public List<string> Modifiers = new List<string>();
        public Customer Customer;
        public ModifierEffects Effects;
        public int RewardPreview;
        public TierInfo DistrictTier;
        public string Clue = "";
        public string BoardLine = "";
    }

    public sealed class Contract
    {
        public string Id;
        public string Title;
        public string Description;
        public string Metric;
        public int Target = 1;
        public int RequiredLevel = 1;
        public int RewardMoney;
        public int RewardXp;
        public int Progress;
        public bool Done;
        public List<string> Seen = new List<string>();
    }

    public sealed class Incident
    {
        public string Id;
        public string Type;
        public string Name;
        public float Start;
        public float End;
        public string Scope = "city";
        public string DistrictId = "";
        public string DistrictName = "";
        public string Announce = "";
    }

    public sealed class IncidentEffects
    {
        public string Incident = "";
        public float VehicleSpeedMultiplier = 1f;
        public float ExpectedTimeMultiplier = 1f;
        public float TipMultiplier = 1f;
        public float RewardMultiplier = 1f;
    }

    static class WeightedPick
    {
        public static string Pick(Dictionary<string, object> table, Rng rng, string avoid, string fallback)
        {
            List<string> keys = Cfg.SortedKeys(table);
            if (avoid != null && keys.Count > 1 && keys.Contains(avoid))
            {
                keys.Remove(avoid);
            }
            float total = 0f;
            foreach (string key in keys)
            {
                total += Mathf.Max(0f, Cfg.F(Cfg.D(table, key), "weight", 1f));
            }
            if (keys.Count == 0 || total <= 0f)
            {
                return fallback ?? (keys.Count > 0 ? keys[keys.Count - 1] : "");
            }
            float roll = rng.Randf() * total;
            foreach (string key in keys)
            {
                roll -= Mathf.Max(0f, Cfg.F(Cfg.D(table, key), "weight", 1f));
                if (roll < 0f)
                {
                    return key;
                }
            }
            return keys[keys.Count - 1];
        }
    }

    /// <summary>Порт customer_rules.gd: клиенты, ожидаемое время, звёзды и чаевые.</summary>
    public static class CustomerRules
    {
        public static Customer Generate(Dictionary<string, object> config, Rng rng)
        {
            Dictionary<string, object> c = Cfg.D(config, "customers");
            List<string> names = Cfg.Strings(c, "names");
            Dictionary<string, object> moods = Cfg.D(c, "moods");
            string moodId = WeightedPick.Pick(moods, rng, null, "regular");
            Dictionary<string, object> mood = Cfg.D(moods, moodId);
            return new Customer
            {
                Name = names.Count > 0 ? names[rng.RandiRange(0, names.Count - 1)] : "Клиент",
                Mood = moodId,
                MoodName = Cfg.S(mood, "name", ""),
                Request = Cfg.S(mood, "request", ""),
                TimeTolerance = Cfg.F(mood, "time_tolerance", 1f),
                TipRate = Cfg.F(mood, "tip_rate", 0f),
                QualityStrict = Cfg.I(mood, "quality_strict", 0),
            };
        }

        /// <summary>Сколько секунд клиент считает нормой: от принятия заказа до вручения.</summary>
        public static float ExpectedSeconds(Dictionary<string, object> config, float distance, string suggestedVehicle, float timeMultiplier = 1f)
        {
            Dictionary<string, object> c = Cfg.D(config, "customers");
            Dictionary<string, object> speeds = Cfg.D(c, "reference_speeds");
            float walking = Cfg.F(speeds, "walking", 4.5f);
            float speed = Mathf.Max(0.5f, Cfg.F(speeds, suggestedVehicle, walking));
            float travel = (distance + Cfg.F(c, "approach_allowance_meters", 60f)) / speed;
            float seconds = (travel + Cfg.F(c, "handling_seconds", 20f)) * timeMultiplier;
            return Mathf.Max(Cfg.F(c, "min_expected_seconds", 40f), seconds);
        }

        public static int Rate(Dictionary<string, object> config, Customer customer, float elapsed, float expected, int quality = -1, float fresh = -1f, float toleranceMultiplier = 1f)
        {
            Dictionary<string, object> c = Cfg.D(config, "customers");
            List<object> thresholds = Cfg.L(c, "star_thresholds");
            if (thresholds.Count == 0)
            {
                thresholds = new List<object> { 0.8, 1.0, 1.3, 1.7 };
            }
            float patience = Mathf.Max(1f, expected * customer.TimeTolerance * toleranceMultiplier);
            float ratio = elapsed / patience;
            int stars = 1;
            for (int i = 0; i < thresholds.Count; i++)
            {
                if (ratio <= (float)Cfg.Num(thresholds[i], 1.0))
                {
                    stars = 5 - i;
                    break;
                }
            }
            if (quality >= 0)
            {
                if (quality < 40)
                {
                    stars -= 2;
                }
                else if (quality < 70)
                {
                    stars -= 1;
                }
                if (customer.QualityStrict > 0 && quality < customer.QualityStrict)
                {
                    stars -= 1;
                }
            }
            if (fresh >= 0f)
            {
                if (fresh < 0.2f)
                {
                    stars -= 2;
                }
                else if (fresh < 0.5f)
                {
                    stars -= 1;
                }
            }
            return Mathf.Clamp(stars, 1, 5);
        }

        /// <summary>Чаевые только за 4★ (×1) и 5★ (×2).</summary>
        public static int Tip(Customer customer, int stars, int reward, float tipMultiplier = 1f)
        {
            if (stars < 4)
            {
                return 0;
            }
            float factor = stars >= 5 ? 2f : 1f;
            return Math.Max(0, GS.RoundI(reward * customer.TipRate * factor * tipMultiplier));
        }

        public static string Reaction(Dictionary<string, object> config, int stars)
        {
            return Cfg.S(Cfg.D(Cfg.D(config, "customers"), "reactions"), stars.ToString(), "");
        }

        public static string StarsText(int stars)
        {
            int clamped = Mathf.Clamp(stars, 0, 5);
            return new string('★', clamped) + new string('☆', 5 - clamped);
        }
    }

    /// <summary>Порт progression_rules.gd: серия, репутация районов и рейтинг курьера.</summary>
    public static class ProgressionRules
    {
        public sealed class StreakResult
        {
            public int Streak;
            public float Multiplier;
            public bool Broken;
        }

        public static StreakResult ApplyStreak(Dictionary<string, object> config, int streak, int stars)
        {
            Dictionary<string, object> s = Cfg.D(config, "streak");
            int growAt = Cfg.I(s, "min_stars_to_grow", 4);
            int breakAt = Cfg.I(s, "max_stars_to_break", 2);
            int next = streak;
            bool broken = false;
            if (stars >= growAt)
            {
                next = streak + 1;
            }
            else if (stars <= breakAt)
            {
                next = 0;
                broken = streak > 0;
            }
            return new StreakResult { Streak = next, Multiplier = StreakMultiplier(config, next), Broken = broken };
        }

        public static float StreakMultiplier(Dictionary<string, object> config, int streak)
        {
            Dictionary<string, object> s = Cfg.D(config, "streak");
            int steps = Mathf.Clamp(streak - 1, 0, Cfg.I(s, "max_steps", 5));
            return 1f + Cfg.F(s, "step", 0.1f) * steps;
        }

        public static int ReputationAfterStars(Dictionary<string, object> config, int points, int stars)
        {
            Dictionary<string, object> r = Cfg.D(config, "reputation");
            Dictionary<string, object> table = Cfg.D(r, "star_points");
            return Mathf.Clamp(points + Cfg.I(table, stars.ToString(), 0), 0, Cfg.I(r, "max_points", 100));
        }

        public static int ReputationAfterAbandon(Dictionary<string, object> config, int points)
        {
            Dictionary<string, object> r = Cfg.D(config, "reputation");
            return Mathf.Clamp(points + Cfg.I(r, "abandon_points", -5), 0, Cfg.I(r, "max_points", 100));
        }

        public static TierInfo Tier(Dictionary<string, object> config, int points)
        {
            List<object> tiers = Cfg.L(Cfg.D(config, "reputation"), "tiers");
            var info = new TierInfo();
            for (int i = 0; i < tiers.Count; i++)
            {
                var t = tiers[i] as Dictionary<string, object>;
                if (t == null)
                {
                    continue;
                }
                if (points >= Cfg.I(t, "min_points", 0))
                {
                    info.Tier = i;
                    info.Name = Cfg.S(t, "name", "");
                    info.RewardBonus = Cfg.F(t, "reward_bonus", 0f);
                }
                else if (info.NextAt < 0)
                {
                    info.NextName = Cfg.S(t, "name", "");
                    info.NextAt = Cfg.I(t, "min_points", 0);
                }
            }
            return info;
        }

        public static List<int> PushRating(Dictionary<string, object> config, List<int> history, int stars)
        {
            int window = Cfg.I(Cfg.D(config, "reputation"), "rating_window", 20);
            var next = new List<int>(history);
            next.Add(Mathf.Clamp(stars, 1, 5));
            while (next.Count > window)
            {
                next.RemoveAt(0);
            }
            return next;
        }

        /// <summary>Средняя оценка; без оценок курьер считается пятизвёздочным.</summary>
        public static float AverageRating(List<int> history)
        {
            if (history.Count == 0)
            {
                return 5f;
            }
            float total = 0f;
            foreach (int s in history)
            {
                total += s;
            }
            return total / history.Count;
        }
    }

    /// <summary>Порт contract_rules.gd: три цели на смену.</summary>
    public static class ContractRules
    {
        public static List<Contract> PickForShift(Dictionary<string, object> config, int level, Rng rng)
        {
            Dictionary<string, object> c = Cfg.D(config, "contracts");
            int count = Cfg.I(c, "per_shift", 3);
            var pool = new List<Dictionary<string, object>>();
            foreach (object item in Cfg.L(c, "pool"))
            {
                var definition = item as Dictionary<string, object>;
                if (definition != null && level >= Cfg.I(definition, "required_level", 1))
                {
                    pool.Add(definition);
                }
            }
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = rng.RandiRange(0, i);
                Dictionary<string, object> swap = pool[i];
                pool[i] = pool[j];
                pool[j] = swap;
            }
            var picked = new List<Contract>();
            for (int i = 0; i < Mathf.Min(count, pool.Count); i++)
            {
                Dictionary<string, object> definition = pool[i];
                picked.Add(new Contract
                {
                    Id = Cfg.S(definition, "id", ""),
                    Title = Cfg.S(definition, "title", ""),
                    Description = Cfg.S(definition, "description", ""),
                    Metric = Cfg.S(definition, "metric", ""),
                    Target = Cfg.I(definition, "target", 1),
                    RequiredLevel = Cfg.I(definition, "required_level", 1),
                    RewardMoney = Cfg.I(definition, "reward_money", 0),
                    RewardXp = Cfg.I(definition, "reward_xp", 0),
                });
            }
            return picked;
        }

        public sealed class DeliveryEvent
        {
            public int Stars;
            public List<string> Modifiers = new List<string>();
            public int Streak;
            public string DistrictId = "";
            public int Tip;
            public bool ChainCompleted;
        }

        public static List<Contract> Advance(List<Contract> contracts, DeliveryEvent e)
        {
            var completed = new List<Contract>();
            foreach (Contract c in contracts)
            {
                if (c.Done)
                {
                    continue;
                }
                switch (c.Metric)
                {
                    case "hot_good":
                        if (e.Modifiers.Contains("hot_food") && e.Stars >= 4) c.Progress++;
                        break;
                    case "streak":
                        c.Progress = Math.Max(c.Progress, e.Streak);
                        break;
                    case "districts":
                        if (!string.IsNullOrEmpty(e.DistrictId) && !c.Seen.Contains(e.DistrictId)) c.Seen.Add(e.DistrictId);
                        c.Progress = c.Seen.Count;
                        break;
                    case "five_stars":
                        if (e.Stars == 5) c.Progress++;
                        break;
                    case "mystery":
                        if (e.Modifiers.Contains("mystery")) c.Progress++;
                        break;
                    case "tips_money":
                        c.Progress += e.Tip;
                        break;
                    case "chain_complete":
                        if (e.ChainCompleted) c.Progress++;
                        break;
                    case "vip_five":
                        if (e.Modifiers.Contains("vip") && e.Stars == 5) c.Progress++;
                        break;
                }
                if (c.Progress >= c.Target)
                {
                    c.Progress = c.Target;
                    c.Done = true;
                    completed.Add(c);
                }
            }
            return completed;
        }

        /// <summary>«• Весь город — 2 / 4».</summary>
        public static string ProgressText(Contract contract)
        {
            return string.Format("{0} {1} — {2} / {3}", contract.Done ? "✓" : "•", contract.Title, contract.Progress, contract.Target);
        }
    }

    /// <summary>Порт city_incident_rules.gd: ливень, ремонт дорог, час пик.</summary>
    public static class IncidentRules
    {
        public static List<Incident> BuildSchedule(Dictionary<string, object> config, float shiftSeconds, Rng rng, List<DistrictDef> districts)
        {
            Dictionary<string, object> c = Cfg.D(config, "incidents");
            Dictionary<string, object> types = Cfg.D(c, "types");
            float horizon = shiftSeconds > 0f ? shiftSeconds : Cfg.F(c, "unlimited_horizon_seconds", 3600f);
            var schedule = new List<Incident>();
            float t = Cfg.F(c, "first_start_seconds", 150f);
            string lastType = "";
            while (types.Count > 0)
            {
                string typeId = WeightedPick.Pick(types, rng, lastType, null);
                Dictionary<string, object> definition = Cfg.D(types, typeId);
                float duration = Cfg.F(definition, "duration_seconds", 120f);
                if (t + duration > horizon)
                {
                    break;
                }
                var incident = new Incident
                {
                    Id = typeId + ":" + (int)t,
                    Type = typeId,
                    Name = Cfg.S(definition, "name", typeId),
                    Start = t,
                    End = t + duration,
                    Scope = Cfg.S(definition, "scope", "city"),
                };
                if (incident.Scope == "district" && districts.Count > 0)
                {
                    DistrictDef d = districts[rng.RandiRange(0, districts.Count - 1)];
                    incident.DistrictId = d.Id;
                    incident.DistrictName = d.Name;
                }
                string announce = Cfg.S(definition, "announce", "");
                incident.Announce = incident.Scope == "district" ? announce.Replace("%%", "\u0001").Replace("%s", incident.DistrictName).Replace("\u0001", "%") : announce;
                schedule.Add(incident);
                lastType = typeId;
                t += duration + rng.RandfRange(Cfg.F(c, "gap_min_seconds", 180f), Cfg.F(c, "gap_max_seconds", 260f));
            }
            return schedule;
        }

        public static Incident ActiveAt(List<Incident> schedule, float t)
        {
            foreach (Incident incident in schedule)
            {
                if (t >= incident.Start && t < incident.End)
                {
                    return incident;
                }
            }
            return null;
        }

        /// <summary>Эффекты для конкретной доставки: район назначения и транспорт курьера.</summary>
        public static IncidentEffects EffectsAt(Dictionary<string, object> config, List<Incident> schedule, float t, string districtId, string vehicle)
        {
            var effects = new IncidentEffects();
            Incident incident = ActiveAt(schedule, t);
            if (incident == null || (incident.Scope == "district" && incident.DistrictId != districtId))
            {
                return effects;
            }
            Dictionary<string, object> definition = Cfg.D(Cfg.D(Cfg.D(config, "incidents"), "types"), incident.Type);
            effects.Incident = incident.Name;
            effects.VehicleSpeedMultiplier = Cfg.F(Cfg.D(definition, "vehicle_speed_multiplier"), vehicle, 1f);
            effects.ExpectedTimeMultiplier = Cfg.F(definition, "expected_time_multiplier", 1f);
            effects.TipMultiplier = Cfg.F(definition, "tip_multiplier", 1f);
            effects.RewardMultiplier = Cfg.F(definition, "reward_multiplier", 1f);
            return effects;
        }
    }

    /// <summary>Порт order_modifier_rules.gd: горячее, тяжёлое, VIP, цепочка, загадка.</summary>
    public static class OrderModifierRules
    {
        public const string HotFood = "hot_food";
        public const string Heavy = "heavy";
        public const string Vip = "vip";
        public const string Chain = "chain";
        public const string Mystery = "mystery";
        public static readonly string[] AllVehicles = { "walking", "bicycle", "scooter", "car", "airplane" };

        public sealed class Context
        {
            public int Level = 1;
            public int DistrictTier;
            public float Rating = 5f;
            public int RatingVotes;
        }

        public static List<string> Roll(Dictionary<string, object> config, Order order, Context context, Rng rng)
        {
            Dictionary<string, object> defs = Cfg.D(config, "modifiers");
            int maxCount = Cfg.I(config, "max_modifiers_per_order", 1);
            List<string> ids = Cfg.SortedKeys(defs);
            for (int i = ids.Count - 1; i > 0; i--)
            {
                int j = rng.RandiRange(0, i);
                string swap = ids[i];
                ids[i] = ids[j];
                ids[j] = swap;
            }
            var picked = new List<string>();
            foreach (string id in ids)
            {
                if (picked.Count >= maxCount)
                {
                    break;
                }
                Dictionary<string, object> definition = Cfg.D(defs, id);
                if (!IsEligible(id, definition, order, context))
                {
                    continue;
                }
                if (rng.Randf() < Cfg.F(definition, "chance", 0f))
                {
                    picked.Add(id);
                }
            }
            return picked;
        }

        public static bool IsEligible(string id, Dictionary<string, object> definition, Order order, Context context)
        {
            if (context.Level < Cfg.I(definition, "required_level", 1))
            {
                return false;
            }
            if (Cfg.Strings(definition, "excluded_order_types").Contains(order.Type))
            {
                return false;
            }
            if (id == Vip)
            {
                if (context.DistrictTier < Cfg.I(definition, "min_district_tier", 0))
                {
                    return false;
                }
                if (context.RatingVotes >= Cfg.I(definition, "min_rating_votes", 0) && context.Rating < Cfg.F(definition, "min_rating", 0f))
                {
                    return false;
                }
            }
            if (id == Mystery && order.Distance < Cfg.F(definition, "min_distance", 0f))
            {
                return false;
            }
            return true;
        }

        public static ModifierEffects CombinedEffects(Dictionary<string, object> config, List<string> ids)
        {
            Dictionary<string, object> defs = Cfg.D(config, "modifiers");
            var effects = new ModifierEffects();
            foreach (string id in ids)
            {
                Dictionary<string, object> definition = Cfg.D(defs, id);
                effects.RewardMultiplier *= Cfg.F(definition, "reward_multiplier", 1f);
                effects.XpBonus += Cfg.I(definition, "xp_bonus", 0);
                effects.TipMultiplier *= Cfg.F(definition, "tip_multiplier", 1f);
                effects.TimeToleranceMultiplier *= Cfg.F(definition, "time_tolerance_multiplier", 1f);
                effects.Tags.Add(Cfg.S(definition, "tag", id));
                effects.Descriptions.Add(Cfg.S(definition, "description", ""));
                if (id == Heavy)
                {
                    effects.WalkSpeedMultiplier = Mathf.Min(effects.WalkSpeedMultiplier, Cfg.F(definition, "walk_speed_multiplier", 1f));
                    effects.CanSprint = false;
                    effects.CanJump = false;
                    List<string> allowed = Cfg.Strings(definition, "allowed_vehicles");
                    if (allowed.Count == 0)
                    {
                        allowed = new List<string>(AllVehicles);
                    }
                    effects.AllowedVehicles = effects.AllowedVehicles.FindAll(v => allowed.Contains(v));
                }
                if (id == Mystery)
                {
                    effects.HidesDestination = true;
                }
            }
            return effects;
        }

        public static float FreshWindow(Dictionary<string, object> definition, float distance)
        {
            return Mathf.Max(Cfg.F(definition, "fresh_min_seconds", 45f), distance / 100f * Cfg.F(definition, "fresh_seconds_per_100m", 35f));
        }

        public static float Freshness(Dictionary<string, object> definition, float window, float secondsSincePickup)
        {
            if (secondsSincePickup <= window)
            {
                return 1f;
            }
            float cooling = Mathf.Max(1f, window * Cfg.F(definition, "cooling_ratio", 1f));
            return Mathf.Clamp01(1f - (secondsSincePickup - window) / cooling);
        }

        public static float FreshnessRewardFactor(Dictionary<string, object> definition, float fresh)
        {
            return Mathf.Lerp(Cfg.F(definition, "min_reward_factor", 0.6f), 1f, Mathf.Clamp01(fresh));
        }

        /// <summary>Подсказка без точного названия: район, направление, расстояние и первая буква.</summary>
        public static string MysteryClue(Order order)
        {
            string name = order.DeliveryName ?? "";
            string district = string.IsNullOrEmpty(order.DeliveryDistrict) ? "город" : order.DeliveryDistrict;
            var parts = new List<string> { string.Format("Получатель где-то в районе «{0}».", district) };
            Vector3 delta = order.DeliveryPosition - order.PickupPosition;
            int meters = GS.RoundI(new Vector2(delta.x, delta.z).magnitude / 10f) * 10;
            parts.Add(string.Format("Примерно {0} м {1} от точки получения.", meters, CompassWord(delta)));
            if (name.Length > 0)
            {
                parts.Add(string.Format("Вывеска начинается на «{0}».", name.Substring(0, 1)));
            }
            return string.Join(" ", parts.ToArray());
        }

        /// <summary>Направление по сторонам света. Север = -Z игрового пространства.</summary>
        public static string CompassWord(Vector3 delta)
        {
            string[] words = { "к северу", "к северо-востоку", "к востоку", "к юго-востоку", "к югу", "к юго-западу", "к западу", "к северо-западу" };
            float angle = Mathf.Atan2(delta.x, -delta.z);
            int index = GS.PosMod(GS.RoundI(angle / (Mathf.PI / 4f)), 8);
            return words[index];
        }

        public static CityPoint PickChainStop(Dictionary<string, object> definition, Vector3 from, List<CityPoint> candidates, List<string> visited, Rng rng)
        {
            float maxHop = Cfg.F(definition, "max_hop_meters", 160f);
            var options = new List<CityPoint>();
            foreach (CityPoint candidate in candidates)
            {
                if (visited.Contains(candidate.Id))
                {
                    continue;
                }
                float d = Vector3.Distance(from, candidate.Position);
                if (d >= 8f && d <= maxHop)
                {
                    options.Add(candidate);
                }
            }
            if (options.Count == 0)
            {
                return null;
            }
            return options[rng.RandiRange(0, options.Count - 1)];
        }

        public static int ChainStopReward(Dictionary<string, object> definition, float hopDistance, int stopIndex)
        {
            float baseReward = Cfg.F(definition, "stop_base_reward", 90f) + hopDistance * Cfg.F(definition, "stop_distance_reward", 2.5f);
            return GS.RoundI(baseReward * (1f + Cfg.F(definition, "stop_growth", 0.25f) * stopIndex));
        }
    }
}
