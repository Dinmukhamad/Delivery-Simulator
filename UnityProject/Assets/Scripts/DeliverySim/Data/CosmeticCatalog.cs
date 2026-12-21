using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    public sealed class CosmeticItem
    {
        public string Category;
        public string Id;
        public string Name;
        public int Price;
        public Dictionary<string, string> Palette = new Dictionary<string, string>();

        public string PaletteValue(string key)
        {
            string value;
            return Palette.TryGetValue(key, out value) ? value : "";
        }
    }

    /// <summary>Порт cosmetic_catalog.gd: одежда, рюкзаки и цвет транспорта.</summary>
    public static class CosmeticCatalog
    {
        public static readonly string[] Categories = { "outfit", "backpack", "vehicle_paint" };
        static readonly string[] BackpackStyles = { "classic", "compact", "rolltop", "messenger" };
        static Dictionary<string, List<CosmeticItem>> _items;

        public static string CategoryName(string category)
        {
            switch (category)
            {
                case "outfit": return "Одежда";
                case "backpack": return "Рюкзаки";
                default: return "Цвет транспорта";
            }
        }

        public static string DefaultId(string category)
        {
            switch (category)
            {
                case "outfit": return "classic_blue";
                case "backpack": return "classic";
                default: return "factory";
            }
        }

        static Dictionary<string, List<CosmeticItem>> Items
        {
            get
            {
                if (_items == null)
                {
                    _items = Build();
                }
                return _items;
            }
        }

        static CosmeticItem Item(string category, string id, string name, int price, params string[] palette)
        {
            var item = new CosmeticItem { Category = category, Id = id, Name = name, Price = price };
            for (int i = 0; i + 1 < palette.Length; i += 2)
            {
                item.Palette[palette[i]] = palette[i + 1];
            }
            return item;
        }

        static Dictionary<string, List<CosmeticItem>> Fallback()
        {
            return new Dictionary<string, List<CosmeticItem>>
            {
                {
                    "outfit", new List<CosmeticItem>
                    {
                        Item("outfit", "classic_blue", "Классический синий", 0, "jacket", "#246cdb", "dark", "#164293", "light", "#428ae4", "cap", "#246cdb", "pants", "#213044"),
                        Item("outfit", "mint", "Мятный курьер", 0, "jacket", "#32bca8", "dark", "#17695c", "light", "#a0ecd8", "cap", "#f7df83", "pants", "#293f50"),
                        Item("outfit", "sunshine", "Солнечная смена", 0, "jacket", "#f2b84b", "dark", "#aa6533", "light", "#ffe9a5", "cap", "#f1f4eb", "pants", "#3a4455"),
                        Item("outfit", "night", "Ночной экспресс", 1500, "jacket", "#303b58", "dark", "#1d263e", "light", "#667caa", "cap", "#b8eb91", "pants", "#1b2435"),
                        Item("outfit", "retro", "Ретро доставка", 2000, "jacket", "#dc7659", "dark", "#8b423a", "light", "#ffb395", "cap", "#68c6bc", "pants", "#384f60"),
                        Item("outfit", "express", "Экспресс про", 2500, "jacket", "#8d66cf", "dark", "#4e3784", "light", "#ceb8ff", "cap", "#f7cf60", "pants", "#302947"),
                    }
                },
                {
                    "backpack", new List<CosmeticItem>
                    {
                        Item("backpack", "classic", "Классический рюкзак", 0, "style", "classic", "color", "#164293", "trim", "#246cdb"),
                        Item("backpack", "compact", "Компактный рюкзак", 0, "style", "compact", "color", "#2e8b80", "trim", "#b9dfcc"),
                        Item("backpack", "rolltop", "Рюкзак роллтоп", 750, "style", "rolltop", "color", "#e4ab50", "trim", "#8c5b39"),
                        Item("backpack", "messenger", "Сумка через плечо", 1500, "style", "messenger", "color", "#954e61", "trim", "#f0b1a4"),
                    }
                },
                {
                    "vehicle_paint", new List<CosmeticItem>
                    {
                        Item("vehicle_paint", "factory", "Заводской цвет", 0, "paint", "", "trim", ""),
                        Item("vehicle_paint", "mint", "Мята", 0, "paint", "#54c8ad", "trim", "#173e40"),
                        Item("vehicle_paint", "coral", "Коралл", 0, "paint", "#e98173", "trim", "#5e3442"),
                        Item("vehicle_paint", "amber", "Янтарь", 750, "paint", "#f4bd4c", "trim", "#78542e"),
                        Item("vehicle_paint", "plum", "Слива", 750, "paint", "#946aca", "trim", "#382b61"),
                        Item("vehicle_paint", "night", "Полночь", 1000, "paint", "#334562", "trim", "#b6cf70"),
                    }
                },
            };
        }

        /// <summary>Только ID из встроенного списка; cosmetics.json может менять цены, имена и цвета.</summary>
        static Dictionary<string, List<CosmeticItem>> Build()
        {
            Dictionary<string, List<CosmeticItem>> result = Fallback();
            Dictionary<string, object> categories = Cfg.D(GameData.Load("cosmetics"), "categories");
            foreach (string category in Categories)
            {
                List<object> raw = Cfg.L(categories, category);
                foreach (CosmeticItem item in result[category])
                {
                    foreach (object entry in raw)
                    {
                        var source = entry as Dictionary<string, object>;
                        if (source == null || Cfg.S(source, "id", "") != item.Id)
                        {
                            continue;
                        }
                        object price = Cfg.Get(source, "price");
                        if (Cfg.IsNumber(price))
                        {
                            item.Price = (int)Mathf.Clamp((float)Cfg.Num(price, item.Price), 0f, 100000f);
                        }
                        string label = Cfg.S(source, "name", "").Trim();
                        if (label.Length > 0)
                        {
                            item.Name = label.Length > 48 ? label.Substring(0, 48) : label;
                        }
                        Dictionary<string, object> palette = Cfg.D(source, "palette");
                        foreach (string key in new List<string>(item.Palette.Keys))
                        {
                            string value = Cfg.S(palette, key, null);
                            if (value == null)
                            {
                                continue;
                            }
                            Color ignored;
                            if (key == "style" && System.Array.IndexOf(BackpackStyles, value) >= 0)
                            {
                                item.Palette[key] = value;
                            }
                            else if (key != "style" && GS.TryHex(value, out ignored))
                            {
                                item.Palette[key] = value;
                            }
                        }
                        break;
                    }
                    if (item.Id == DefaultId(category))
                    {
                        item.Price = 0;
                    }
                }
            }
            return result;
        }

        public static List<CosmeticItem> GetItems(string category)
        {
            List<CosmeticItem> items;
            return Items.TryGetValue(category, out items) ? items : new List<CosmeticItem>();
        }

        public static CosmeticItem GetItem(string category, string id)
        {
            foreach (CosmeticItem item in GetItems(category))
            {
                if (item.Id == id)
                {
                    return item;
                }
            }
            return null;
        }

        public static Appearance Normalize(Appearance raw)
        {
            var result = new Appearance();
            if (raw == null)
            {
                return result;
            }
            foreach (string category in Categories)
            {
                string value = raw.Get(category);
                if (GetItem(category, value) != null)
                {
                    result.Set(category, value);
                }
            }
            return result;
        }

        static List<string> OwnedKeys(List<string> raw)
        {
            var result = new List<string>();
            int count = 0;
            foreach (string value in raw)
            {
                if (count++ >= 64)
                {
                    break;
                }
                if (value == null || value.Length > 64)
                {
                    continue;
                }
                string[] parts = value.Split(':');
                if (parts.Length != 2 || GetItem(parts[0], parts[1]) == null || result.Contains(value))
                {
                    continue;
                }
                result.Add(value);
            }
            return result;
        }

        public static void SanitizeProfile(Profile profile)
        {
            profile.OwnedCosmetics = OwnedKeys(profile.OwnedCosmetics);
            Appearance appearance = Normalize(profile.Appearance);
            foreach (string category in Categories)
            {
                string id = appearance.Get(category);
                CosmeticItem item = GetItem(category, id);
                if (item != null && item.Price > 0 && !profile.OwnedCosmetics.Contains(category + ":" + id))
                {
                    appearance.Set(category, DefaultId(category));
                }
            }
            profile.Appearance = appearance;
        }

        public static bool Owns(Profile profile, string category, string id)
        {
            CosmeticItem item = GetItem(category, id);
            if (item == null)
            {
                return false;
            }
            return item.Price == 0 || OwnedKeys(profile.OwnedCosmetics).Contains(category + ":" + id);
        }

        public sealed class Result
        {
            public bool Ok;
            public bool Changed;
            public string Message;
        }

        public static Result Buy(Profile profile, string category, string id)
        {
            CosmeticItem item = GetItem(category, id);
            if (item == null)
            {
                return new Result { Message = "Неизвестный предмет стиля." };
            }
            if (item.Price == 0)
            {
                return Select(profile, category, id);
            }
            SanitizeProfile(profile);
            string key = category + ":" + id;
            if (profile.OwnedCosmetics.Contains(key))
            {
                return new Result { Message = "Уже куплено. Можно выбрать бесплатно." };
            }
            if (profile.Money < item.Price)
            {
                return new Result { Message = string.Format("Недостаточно денег: нужно {0} ₸.", item.Price) };
            }
            profile.OwnedCosmetics.Add(key);
            profile.Appearance.Set(category, id);
            profile.Money -= item.Price;
            return new Result { Ok = true, Changed = true, Message = item.Name + " куплено и выбрано." };
        }

        public static Result Select(Profile profile, string category, string id)
        {
            CosmeticItem item = GetItem(category, id);
            if (item == null)
            {
                return new Result { Message = "Неизвестный предмет стиля." };
            }
            if (!Owns(profile, category, id))
            {
                return new Result { Message = "Сначала купите этот предмет." };
            }
            SanitizeProfile(profile);
            bool changed = profile.Appearance.Get(category) != id;
            profile.Appearance.Set(category, id);
            return new Result { Ok = true, Changed = changed, Message = item.Name + " выбрано." };
        }

        public static Dictionary<string, string> OutfitPalette(string id)
        {
            CosmeticItem item = GetItem("outfit", id) ?? GetItem("outfit", "classic_blue");
            return item.Palette;
        }

        public static Dictionary<string, string> BackpackPalette(string id)
        {
            CosmeticItem item = GetItem("backpack", id) ?? GetItem("backpack", "classic");
            return item.Palette;
        }

        public static Dictionary<string, string> PaintPalette(string id)
        {
            CosmeticItem item = GetItem("vehicle_paint", id) ?? GetItem("vehicle_paint", "factory");
            return item.Palette;
        }
    }
}
