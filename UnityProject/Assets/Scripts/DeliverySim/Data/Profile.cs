using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DeliverySim
{
    public sealed class Appearance
    {
        public string Outfit = "classic_blue";
        public string Backpack = "classic";
        public string VehiclePaint = "factory";

        public Appearance Clone()
        {
            return new Appearance { Outfit = Outfit, Backpack = Backpack, VehiclePaint = VehiclePaint };
        }

        public string Get(string category)
        {
            switch (category)
            {
                case "outfit": return Outfit;
                case "backpack": return Backpack;
                default: return VehiclePaint;
            }
        }

        public void Set(string category, string id)
        {
            switch (category)
            {
                case "outfit": Outfit = id; break;
                case "backpack": Backpack = id; break;
                default: VehiclePaint = id; break;
            }
        }

        public string Key { get { return Outfit + ":" + Backpack + ":" + VehiclePaint; } }
    }

    /// <summary>Карьера курьера. Хранится в persistentDataPath/profile.json в том же формате, что user://profile.json в Godot.</summary>
    public sealed class Profile
    {
        public const int MaxValue = 1000000000;

        public string PlayerName = "Courier";
        public long Money;
        public long Xp;
        public int Level = 1;
        public string Rank = "Rookie Courier";
        public long TotalDeliveries;
        public long ExpressDeliveries;
        public long TotalMoneyEarned;
        public long BestShift;
        public List<string> OwnedVehicles = new List<string>();
        public string SelectedVehicle = "";
        public Appearance Appearance = new Appearance();
        public List<string> OwnedCosmetics = new List<string>();
        public Dictionary<string, object> Expansion;

        public static int LevelForXp(long xp, int step)
        {
            int level = 1;
            step = Mathf.Clamp(step, 1, MaxValue);
            while (level < 10 && xp >= (long)level * level * step)
            {
                level++;
            }
            return level;
        }

        public static string RankForLevel(int level)
        {
            if (level >= 10) return "Delivery Master";
            if (level >= 6) return "Express Pro";
            if (level >= 4) return "Fast Courier";
            if (level >= 2) return "City Courier";
            return "Rookie Courier";
        }

        public static string CleanName(string value)
        {
            string result = (value ?? "").Replace("\n", " ").Replace("\r", " ").Replace("\t", " ").Trim();
            if (result.Length > 32)
            {
                result = result.Substring(0, 32);
            }
            return result.Length == 0 ? "Courier" : result;
        }

        public Dictionary<string, object> ToJson()
        {
            var appearance = new Dictionary<string, object>
            {
                { "outfit", Appearance.Outfit }, { "backpack", Appearance.Backpack }, { "vehicle_paint", Appearance.VehiclePaint },
            };
            var result = new Dictionary<string, object>
            {
                { "version", 1 }, { "player_name", PlayerName }, { "money", Money }, { "xp", Xp }, { "level", Level },
                { "rank", Rank }, { "total_deliveries", TotalDeliveries }, { "express_deliveries", ExpressDeliveries },
                { "total_money_earned", TotalMoneyEarned }, { "best_shift", BestShift },
                { "owned_vehicles", new List<object>(OwnedVehicles.ConvertAll(v => (object)v)) },
                { "selected_vehicle", SelectedVehicle }, { "appearance", appearance },
                { "owned_cosmetics", new List<object>(OwnedCosmetics.ConvertAll(v => (object)v)) },
            };
            if (Expansion != null)
            {
                result["expansion"] = Expansion;
            }
            return result;
        }
    }

    public static class ProfileStore
    {
        public static string SavePath
        {
            get { return Path.Combine(Application.persistentDataPath, "profile.json"); }
        }

        /// <summary>Загружает профиль; notice — сообщение для игрока, если файл был повреждён.</summary>
        public static Profile Load(int levelStep, out string notice)
        {
            notice = "";
            var result = new Profile();
            string path = SavePath;
            string backup = path + ".backup";
            try
            {
                if (!File.Exists(path) && File.Exists(backup))
                {
                    File.Move(backup, path);
                }
                if (!File.Exists(path))
                {
                    return result;
                }
                string text = File.ReadAllText(path);
                Dictionary<string, object> parsed = MiniJson.ParseObject(text);
                if (parsed == null)
                {
                    notice = "Поврежденный профиль сохранен как резервная копия. Создан новый.";
                    string corrupt = Path.Combine(Application.persistentDataPath, "profile.corrupt-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ".json");
                    File.Move(path, corrupt);
                    return result;
                }
                result = FromDictionary(parsed, levelStep, ref notice, true);
            }
            catch (Exception error)
            {
                Debug.LogWarning("DeliverySim: profile load failed: " + error.Message);
                notice = "Не удалось прочитать профиль. Создан временный новый профиль.";
                return new Profile();
            }
            return result;
        }

        /// <summary>Разбирает профиль из словаря (файл или сеть). Сетевая версия не принимает данные расширения.</summary>
        public static Profile FromDictionary(Dictionary<string, object> parsed, int levelStep, ref string notice, bool keepExpansion)
        {
            var result = new Profile();
            if (parsed == null)
            {
                return result;
            }
            result.Money = Number(parsed, "money", ref notice);
            result.Xp = Number(parsed, "xp", ref notice);
            result.TotalDeliveries = Number(parsed, "total_deliveries", ref notice);
            result.ExpressDeliveries = Number(parsed, "express_deliveries", ref notice);
            result.TotalMoneyEarned = Number(parsed, "total_money_earned", ref notice);
            result.BestShift = Number(parsed, "best_shift", ref notice);
            if (Cfg.Get(parsed, "player_name") is string)
            {
                result.PlayerName = Profile.CleanName((string)parsed["player_name"]);
            }
            result.Level = Profile.LevelForXp(result.Xp, levelStep);
            result.Rank = Profile.RankForLevel(result.Level);
            foreach (string vehicle in Cfg.Strings(parsed, "owned_vehicles"))
            {
                if (Array.IndexOf(VehicleCatalog.SupportedIds, vehicle) >= 0 && !result.OwnedVehicles.Contains(vehicle))
                {
                    result.OwnedVehicles.Add(vehicle);
                }
            }
            string selected = Cfg.S(parsed, "selected_vehicle", "");
            result.SelectedVehicle = result.OwnedVehicles.Contains(selected) ? selected : "";
            var appearance = Cfg.D(parsed, "appearance");
            result.Appearance = new Appearance
            {
                Outfit = Cfg.S(appearance, "outfit", "classic_blue"),
                Backpack = Cfg.S(appearance, "backpack", "classic"),
                VehiclePaint = Cfg.S(appearance, "vehicle_paint", "factory"),
            };
            result.OwnedCosmetics = Cfg.Strings(parsed, "owned_cosmetics");
            CosmeticCatalog.SanitizeProfile(result);
            var expansion = Cfg.Get(parsed, "expansion") as Dictionary<string, object>;
            if (keepExpansion && expansion != null)
            {
                result.Expansion = expansion;
            }
            return result;
        }

        static long Number(Dictionary<string, object> source, string key, ref string notice)
        {
            object value = Cfg.Get(source, key);
            if (value == null)
            {
                return 0;
            }
            if (!Cfg.IsNumber(value) || Cfg.Num(value, 0) < 0)
            {
                notice = "Профиль содержит неверные данные. Загружены безопасные значения.";
                return 0;
            }
            return (long)Math.Min(Cfg.Num(value, 0), Profile.MaxValue);
        }

        /// <summary>Сохраняет атомарно: сначала временный файл, затем замена.</summary>
        public static bool Save(Profile profile)
        {
            try
            {
                CosmeticCatalog.SanitizeProfile(profile);
                string path = SavePath;
                string temporary = path + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temporary, MiniJson.Serialize(profile.ToJson()));
                if (File.Exists(path))
                {
                    string backup = path + ".backup";
                    if (File.Exists(backup))
                    {
                        File.Delete(backup);
                    }
                    File.Replace(temporary, path, backup);
                    if (File.Exists(backup))
                    {
                        File.Delete(backup);
                    }
                }
                else
                {
                    File.Move(temporary, path);
                }
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning("DeliverySim: profile save failed: " + error.Message);
                return false;
            }
        }
    }
}
