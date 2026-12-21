using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    public sealed class DistrictDef
    {
        public string Id;
        public string Name;
        /// <summary>Прямоугольник в игровом пространстве: x — X, y — Z.</summary>
        public Rect Rect;
        public Color Color;
    }

    public sealed class BuildingDef
    {
        public string Id;
        public string Name;
        public Vector3 Position;
        public Vector3 Size;
        public string Kind;
        public string District;
        public Color Color;
        public bool Pickup;
        public bool Delivery;
        public string Sign;
    }

    /// <summary>Размеры и каталог города. Порт city_layout.gd; координаты игровые (север = -Z).</summary>
    public static class CityLayout
    {
        public const float SIZE = 516f;
        public const float HALF_SIZE = 258f;
        public static readonly Rect PlayableBounds = new Rect(-255.5f, -255.5f, 511f, 511f);
        public static readonly float[] RoadAxes = { -240f, -200f, -160f, -120f, -84f, -40f, 0f, 40f, 84f, 120f, 160f, 200f, 240f };
        public static readonly Rect NorthPark = new Rect(-233f, -233f, 146f, 146f);
        public static readonly Rect SouthPark = new Rect(87f, 127f, 146f, 106f);
        public static readonly Rect OriginalPark = new Rect(48f, -82f, 34f, 34f);

        public static Rect Bounds
        {
            get { return new Rect(-HALF_SIZE, -HALF_SIZE, SIZE, SIZE); }
        }

        public static bool ContainsPosition(Vector3 position, float margin = 0f)
        {
            if (!GS.Finite(position) || !GS.Finite(margin))
            {
                return false;
            }
            Rect safe = PlayableBounds.Grow(-Mathf.Max(margin, 0f));
            return position.x >= safe.xMin && position.x <= safe.xMax && position.z >= safe.yMin && position.z <= safe.yMax;
        }

        static List<DistrictDef> _districts;

        public static List<DistrictDef> Districts
        {
            get
            {
                if (_districts == null)
                {
                    _districts = new List<DistrictDef>
                    {
                        D("parks", "Городской парк", new Rect(-240, -240, 156, 156), "a4ca90"),
                        D("business", "Деловой центр", new Rect(-240, -84, 156, 168), "a9bfce"),
                        D("civic", "Торговый и общественный район", new Rect(-84, -240, 168, 156), "e7c18b"),
                        D("industrial", "Логистический район", new Rect(84, -240, 156, 156), "c8b5a4"),
                        D("residential", "Жилые кварталы", new Rect(-240, 84, 480, 156), "d8c4a4"),
                        D("old_town", "Старый город", new Rect(-84, -84, 324, 168), "eed7b2"),
                    };
                }
                return _districts;
            }
        }

        static DistrictDef D(string id, string name, Rect rect, string color)
        {
            return new DistrictDef { Id = id, Name = name, Rect = rect, Color = GS.Hex(color) };
        }

        public static string DistrictId(Vector3 position)
        {
            Vector2 flat = GS.Flat(position);
            if (NorthPark.HasPoint(flat) || SouthPark.HasPoint(flat))
            {
                return "parks";
            }
            foreach (DistrictDef district in Districts)
            {
                if (district.Rect.HasPoint(flat))
                {
                    return district.Id;
                }
            }
            return "old_town";
        }

        public static string DistrictName(Vector3 position)
        {
            if (SouthPark.HasPoint(GS.Flat(position)))
            {
                return "Парк «Лесной»";
            }
            string wanted = DistrictId(position);
            foreach (DistrictDef district in Districts)
            {
                if (district.Id == wanted)
                {
                    return district.Name;
                }
            }
            return "Старый город";
        }

        static BuildingDef B(string id, string name, float x, float z, float sx, float sy, float sz, string kind, string district, string color, bool pickup, bool delivery, string sign = "")
        {
            return new BuildingDef
            {
                Id = id, Name = name, Position = new Vector3(x, 0f, z), Size = new Vector3(sx, sy, sz),
                Kind = kind, District = district, Color = GS.Hex(color), Pickup = pickup, Delivery = delivery, Sign = sign,
            };
        }

        /// <summary>Фиксированный каталог кварталов. Это не случайная генерация, а размеченный город.</summary>
        public static List<BuildingDef> ExtensionBuildings()
        {
            return new List<BuildingDef>
            {
                B("northstar", "Northstar Tower", -220, -60, 24, 36, 22, "office", "business", "8eafbf", false, true),
                B("metro", "Metro Business", -180, -60, 24, 45, 22, "office", "business", "b8c7cb", false, true),
                B("vertex", "Vertex Offices", -140, -60, 22, 28, 22, "office", "business", "82afa9", false, false),
                B("courier_hub", "Офис городских сервисов", -102, -60, 22, 24, 22, "office", "business", "a8b4c9", false, true),
                B("riverbank", "Riverbank Offices", -220, -20, 24, 24, 24, "office", "business", "8eafbf", false, true),
                B("city_bank", "Городской банк", -140, -20, 26, 18, 22, "civic", "business", "a7c1ba", false, true),
                B("espresso", "Кофейня делового центра", -102, -20, 22, 8, 18, "shop", "business", "d7ae8b", true, false, "COFFEE"),
                B("hotel", "Отель Skyline", -220, 20, 24, 30, 22, "office", "business", "a8b4c9", false, true),
                B("summit", "Summit Tower", -180, 20, 24, 54, 24, "office", "business", "8eafbf", false, true),
                B("innovation", "Innovation Hub", -140, 20, 24, 36, 22, "office", "business", "b8c7cb", false, false),
                B("insurance", "Страховой центр", -102, 20, 22, 21, 22, "office", "business", "82afa9", false, true),
                B("deli", "Гастроном «Площадь»", -220, 60, 24, 8, 18, "shop", "business", "dcb3aa", true, false, "DELI"),
                B("print", "Типография «Печать»", -180, 60, 24, 9, 18, "shop", "business", "d7ae8b", true, false, "PRINT"),
                B("clinic", "Медицинский центр", -140, 60, 24, 12, 22, "civic", "business", "ccbaa1", false, false),
                B("media", "Media House", -102, 60, 22, 24, 22, "office", "business", "82afa9", false, false),
                B("mall", "Торговый дом", -60, -220, 26, 12, 22, "shop", "civic", "d7ae8b", true, false, "MALL"),
                B("foodcourt", "Ресторан «Север»", -20, -220, 24, 9, 22, "shop", "civic", "9bbeb3", true, false, "BISTRO"),
                B("grocer", "Северный супермаркет", 20, -220, 26, 9, 22, "shop", "civic", "dcb3aa", true, false, "MARKET"),
                B("sports", "Спортивный центр", 60, -220, 24, 13, 24, "civic", "civic", "e8d6b1", false, true),
                B("library", "Городская библиотека", -60, -180, 26, 15, 22, "civic", "civic", "ccbaa1", false, true),
                B("book_store", "Книжная лавка", -20, -180, 24, 8, 20, "shop", "civic", "dcb3aa", false, false, "BOOKS"),
                B("hospital", "Городская больница", 60, -180, 24, 20, 24, "civic", "civic", "e8d6b1", false, true),
                B("cinema", "Кинотеатр «Луч»", -60, -140, 26, 14, 22, "civic", "civic", "ccbaa1", false, true),
                B("municipal", "Городская администрация", 20, -140, 26, 18, 24, "civic", "civic", "a7c1ba", false, true),
                B("pharmacy_north", "Аптека «Здоровье»", 60, -140, 24, 8, 20, "shop", "civic", "d7ae8b", true, false, "PHARMACY"),
                B("bakery_north", "Северная пекарня", -60, -102, 24, 9, 20, "shop", "civic", "9bbeb3", false, false, "BAKERY"),
                B("gallery", "Галерея современного искусства", -20, -102, 24, 13, 22, "civic", "civic", "a7c1ba", false, true),
                B("civic_office", "Общественный центр", 20, -102, 24, 12, 22, "civic", "civic", "e8d6b1", false, false),
                B("music", "Музыкальный магазин", 60, -102, 24, 8, 20, "shop", "civic", "9bbeb3", false, false, "MUSIC"),
                B("logistics_north", "Северный логистический склад", 102, -220, 26, 9, 22, "warehouse", "industrial", "c79c80", true, true),
                B("parcel_east", "Сортировочный центр", 140, -220, 26, 10, 22, "warehouse", "industrial", "a7b8ba", true, false),
                B("cold_store", "Холодильный склад", 180, -220, 26, 8, 22, "warehouse", "industrial", "c7b29b", false, true),
                B("factory", "Мастерская «Восток»", 220, -220, 26, 10, 22, "warehouse", "industrial", "c79c80", false, true),
                B("furniture", "Мебельный склад", 102, -180, 26, 9, 22, "warehouse", "industrial", "a7b8ba", true, false),
                B("printing_east", "Печатный цех", 180, -180, 26, 8, 22, "warehouse", "industrial", "c7b29b", false, true),
                B("service_east", "Технический центр", 220, -180, 26, 10, 22, "warehouse", "industrial", "c79c80", false, false),
                B("packaging", "Упаковочный цех", 102, -140, 26, 8, 22, "warehouse", "industrial", "a7b8ba", false, false),
                B("warehouse_blue", "Склад Blue Cargo", 140, -140, 26, 8, 22, "warehouse", "industrial", "c7b29b", false, true),
                B("wholesale", "Оптовый склад", 180, -140, 26, 10, 22, "warehouse", "industrial", "c79c80", false, false),
                B("repair", "Ремонтная мастерская", 140, -102, 26, 8, 20, "warehouse", "industrial", "a7b8ba", false, false),
                B("textiles", "Текстильный склад", 180, -102, 26, 9, 20, "warehouse", "industrial", "c7b29b", false, false),
                B("dispatch", "Диспетчерский центр", 220, -102, 24, 13, 22, "office", "industrial", "b8c7cb", false, false),
                B("apartment_01", "Жилой корпус 1", -220, 102, 26, 18, 22, "apartment", "residential", "ddbf9c", false, true),
                B("apartment_02", "Жилой корпус 2", -180, 102, 26, 21, 22, "apartment", "residential", "abc5bf", false, false),
                B("apartment_03", "Жилой корпус 3", -140, 102, 26, 24, 22, "apartment", "residential", "d6b2a3", false, true),
                B("apartment_04", "Жилой корпус 4", -102, 102, 26, 15, 22, "apartment", "residential", "ddbf9c", false, false),
                B("apartment_05", "Жилой корпус 5", -60, 102, 26, 18, 22, "apartment", "residential", "abc5bf", false, true),
                B("apartment_06", "Жилой корпус 6", -20, 102, 26, 21, 22, "apartment", "residential", "d6b2a3", false, false),
                B("apartment_07", "Жилой корпус 7", -220, 140, 26, 24, 22, "apartment", "residential", "ddbf9c", false, true),
                B("apartment_08", "Жилой корпус 8", -180, 140, 26, 15, 22, "apartment", "residential", "abc5bf", false, false),
                B("apartment_09", "Жилой корпус 9", -102, 140, 26, 18, 22, "apartment", "residential", "d6b2a3", false, true),
                B("apartment_10", "Жилой корпус 10", -60, 140, 26, 21, 22, "apartment", "residential", "ddbf9c", false, false),
                B("apartment_11", "Жилой корпус 11", -220, 180, 26, 24, 22, "apartment", "residential", "abc5bf", false, false),
                B("apartment_12", "Жилой корпус 12", -140, 180, 26, 15, 22, "apartment", "residential", "d6b2a3", false, true),
                B("apartment_13", "Жилой корпус 13", -102, 180, 26, 18, 22, "apartment", "residential", "ddbf9c", false, false),
                B("apartment_14", "Жилой корпус 14", -20, 180, 26, 21, 22, "apartment", "residential", "abc5bf", false, false),
                B("apartment_15", "Жилой корпус 15", -180, 220, 26, 24, 22, "apartment", "residential", "d6b2a3", false, true),
                B("apartment_16", "Жилой корпус 16", -140, 220, 26, 15, 22, "apartment", "residential", "ddbf9c", false, false),
                B("apartment_17", "Жилой корпус 17", -60, 220, 26, 18, 22, "apartment", "residential", "abc5bf", false, false),
                B("apartment_18", "Жилой корпус 18", -20, 220, 26, 21, 22, "apartment", "residential", "d6b2a3", false, true),
                B("garden_house_1", "House 11", 20, 102, 11, 6.4f, 15, "house", "residential", "e9c48f", false, true),
                B("garden_house_2", "House 12", 60, 102, 11, 6.4f, 15, "house", "residential", "c3cfad", false, false),
                B("garden_house_3", "House 13", 102, 102, 11, 6.4f, 15, "house", "residential", "d8b4a3", false, true),
                B("garden_house_4", "House 14", 140, 102, 11, 6.4f, 15, "house", "residential", "e9c48f", false, false),
                B("garden_house_5", "House 15", 180, 102, 11, 6.4f, 15, "house", "residential", "c3cfad", false, true),
                B("garden_house_6", "House 16", 220, 102, 11, 6.4f, 15, "house", "residential", "d8b4a3", false, false),
                B("garden_house_7", "House 17", 20, 140, 11, 6.4f, 15, "house", "residential", "e9c48f", false, true),
                B("garden_house_8", "House 18", 60, 140, 11, 6.4f, 15, "house", "residential", "c3cfad", false, false),
                B("garden_house_9", "House 19", 20, 180, 11, 6.4f, 15, "house", "residential", "d8b4a3", false, true),
                B("garden_house_10", "House 20", 60, 180, 11, 6.4f, 15, "house", "residential", "e9c48f", false, false),
                B("garden_house_11", "House 21", 20, 220, 11, 6.4f, 15, "house", "residential", "c3cfad", false, true),
                B("garden_house_12", "House 22", 60, 220, 11, 6.4f, 15, "house", "residential", "d8b4a3", false, false),
                B("tech_store", "Магазин техники", 102, -60, 24, 9, 20, "shop", "old_town", "d7ae8b", true, false, "TECH"),
                B("artisan", "Мастерская ремесленников", 140, -60, 24, 12, 22, "civic", "old_town", "ccbaa1", false, true),
                B("food_east", "Кафе «Восточный двор»", 180, -20, 24, 8, 20, "shop", "old_town", "dcb3aa", true, false, "CAFE"),
                B("school", "Начальная школа", 220, -20, 24, 13, 22, "civic", "old_town", "e8d6b1", false, true),
                B("creative", "Creative Studios", 102, 20, 24, 18, 22, "office", "old_town", "8eafbf", false, true),
                B("local_store", "Районный магазин", 140, 20, 24, 8, 20, "shop", "old_town", "dcb3aa", false, false, "STORE"),
                B("community", "Культурный центр", 180, 60, 24, 13, 22, "civic", "old_town", "e8d6b1", false, true),
                B("flowers_east", "Цветочный магазин «Сад»", 220, 60, 24, 8, 20, "shop", "old_town", "9bbeb3", false, false, "FLOWERS"),
                B("park_cafe", "Кафе городского парка", -102, -224, 14, 6, 14, "shop", "parks", "dcb3aa", true, false, "PARK CAFE"),
                B("park_station", "Служба городского парка", -224, -102, 14, 6, 14, "civic", "parks", "e8d6b1", false, true),
                B("forest_kiosk", "Павильон парка «Лесной»", 102, 140, 14, 6, 14, "shop", "parks", "9bbeb3", false, true, "PARK"),
                B("residential_grocery", "Магазин «У дома»", -140, 140, 24, 8, 20, "shop", "residential", "aac0a2", true, false, "GROCERY"),
            };
        }
    }
}
