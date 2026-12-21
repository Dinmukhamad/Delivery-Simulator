using System;

namespace DeliverySim
{
    /// <summary>Порт cheat_code_rules.gd. Коды меняют только профиль и не считаются доставками.</summary>
    public static class CheatCodes
    {
        public const int MaxCodeLength = 64;
        public const int MaxLevel = 10;

        public static readonly string[][] Catalog =
        {
            new[] { "MONEY10000", "+10 000 ₸" },
            new[] { "MONEY50000", "+50 000 ₸" },
            new[] { "XP1000", "+1 000 XP" },
            new[] { "LEVELUP", "+1 уровень, максимум 10" },
            new[] { "DELIVERYMASTER", "Уровень 10 — Delivery Master" },
            new[] { "ALLVEHICLES", "Выдать весь транспорт; требования к уровню сохраняются" },
        };

        public static string Normalize(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.Length > MaxCodeLength)
            {
                return "";
            }
            foreach (char c in raw)
            {
                if (c < 32 || c == 127)
                {
                    return "";
                }
            }
            return raw.Trim().ToUpperInvariant();
        }

        public sealed class Result
        {
            public bool Ok;
            public bool Changed;
            public string Message;
        }

        public static Result Apply(Profile profile, string raw, int step)
        {
            string code = Normalize(raw);
            if (code.Length == 0)
            {
                return new Result { Message = "Введите код длиной от 1 до 64 символов без переносов строк." };
            }
            bool known = false;
            foreach (string[] entry in Catalog)
            {
                known |= entry[0] == code;
            }
            if (!known)
            {
                return new Result { Message = "Неизвестный чит-код. Выберите код из списка." };
            }
            string before = MiniJson.Serialize(profile.ToJson(), false);
            long money = Math.Max(0, Math.Min(profile.Money, Profile.MaxValue));
            long xp = Math.Max(0, Math.Min(profile.Xp, Profile.MaxValue));
            step = Math.Max(1, Math.Min(step, Profile.MaxValue));
            int level = Profile.LevelForXp(xp, step);
            string message = "";
            switch (code)
            {
                case "MONEY10000":
                case "MONEY50000":
                {
                    long grant = code == "MONEY10000" ? 10000 : 50000;
                    long granted = Math.Min(grant, Profile.MaxValue - money);
                    money += granted;
                    message = granted > 0 ? string.Format("+{0} ₸. Деньги: {1} ₸.", granted, money) : "Деньги уже достигли лимита 1 000 000 000 ₸.";
                    break;
                }
                case "XP1000":
                {
                    long granted = Math.Min(1000, Profile.MaxValue - xp);
                    xp += granted;
                    message = granted > 0 ? string.Format("+{0} XP. Опыт: {1} XP.", granted, xp) : "Опыт уже достиг лимита 1 000 000 000 XP.";
                    break;
                }
                case "LEVELUP":
                    if (level < MaxLevel)
                    {
                        xp = Math.Max(xp, Math.Min(Profile.MaxValue, (long)level * level * step));
                        message = string.Format("Уровень повышен до {0}.", Profile.LevelForXp(xp, step));
                    }
                    else
                    {
                        message = "У вас уже максимальный уровень 10.";
                    }
                    break;
                case "DELIVERYMASTER":
                    xp = Math.Max(xp, Math.Min(Profile.MaxValue, (long)(MaxLevel - 1) * (MaxLevel - 1) * step));
                    message = string.Format("Delivery Master: уровень {0}.", Profile.LevelForXp(xp, step));
                    break;
                case "ALLVEHICLES":
                    foreach (string id in VehicleCatalog.SupportedIds)
                    {
                        if (!profile.OwnedVehicles.Contains(id))
                        {
                            profile.OwnedVehicles.Add(id);
                        }
                    }
                    message = "Весь транспорт получен. Вызовите его в гараже; требования к уровню сохраняются.";
                    break;
            }
            profile.Money = money;
            profile.Xp = xp;
            profile.Level = Profile.LevelForXp(xp, step);
            profile.Rank = Profile.RankForLevel(profile.Level);
            bool changed = MiniJson.Serialize(profile.ToJson(), false) != before;
            return new Result { Ok = true, Changed = changed, Message = message };
        }
    }
}
