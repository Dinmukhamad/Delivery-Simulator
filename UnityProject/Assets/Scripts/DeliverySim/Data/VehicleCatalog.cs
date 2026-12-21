using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    public sealed class VehicleDef
    {
        public string Id;
        public string Name;
        public int Price;
        public int RequiredLevel;
        public float MaxSpeed;
        public float ReverseSpeed;
        public float Acceleration;
        public float Braking;
        public float SteerRate;
        public float Handbrake = 28f;
        public float AscendRate = 8f;
        public float DescendRate = 6f;
        public float MaxAltitude = 60f;
        public float CollisionWidth;
        public float CollisionHeight;
        public float CollisionLength;
        public float CameraDistance;
        public float CameraHeight;

        public bool IsAirplane { get { return Id == "airplane"; } }

        public Vector3 CollisionSize { get { return new Vector3(CollisionWidth, CollisionHeight, CollisionLength); } }
    }

    /// <summary>Порт vehicle_catalog.gd: значения по умолчанию, границы и чтение vehicles.json.</summary>
    public static class VehicleCatalog
    {
        public static readonly string[] SupportedIds = { "bicycle", "scooter", "car", "airplane" };

        static readonly Dictionary<string, float[]> Bounds = new Dictionary<string, float[]>
        {
            { "price", new[] { 0f, 1000000f } }, { "required_level", new[] { 1f, 10f } },
            { "max_speed", new[] { 1f, 40f } }, { "reverse_speed", new[] { 0.5f, 10f } },
            { "acceleration", new[] { 0.5f, 30f } }, { "braking", new[] { 1f, 40f } },
            { "steer_rate", new[] { 0.25f, 6f } }, { "handbrake", new[] { 1f, 60f } },
            { "collision_width", new[] { 0.5f, 4f } }, { "collision_height", new[] { 0.5f, 3f } },
            { "collision_length", new[] { 1f, 8f } }, { "camera_distance", new[] { 3f, 12f } },
            { "camera_height", new[] { 0.8f, 4f } },
            { "ascend_rate", new[] { 1f, 12f } }, { "descend_rate", new[] { 1f, 10f } }, { "max_altitude", new[] { 5f, 60f } },
        };

        static readonly Dictionary<string, float> AirplaneLimits = new Dictionary<string, float>
        {
            { "max_speed", 30f }, { "ascend_rate", 8f }, { "descend_rate", 6f }, { "max_altitude", 60f },
        };

        static Dictionary<string, VehicleDef> _definitions;

        public static Dictionary<string, VehicleDef> Definitions
        {
            get
            {
                if (_definitions == null)
                {
                    _definitions = Load(GameData.Load("vehicles"));
                }
                return _definitions;
            }
        }

        static Dictionary<string, float> Defaults(string id)
        {
            switch (id)
            {
                case "scooter":
                    return new Dictionary<string, float>
                    {
                        { "price", 5000 }, { "required_level", 4 }, { "max_speed", 17 }, { "reverse_speed", 3 }, { "acceleration", 10 },
                        { "braking", 12 }, { "steer_rate", 2 }, { "collision_width", 0.95f }, { "collision_height", 1.75f },
                        { "collision_length", 2.45f }, { "camera_distance", 6.5f }, { "camera_height", 1.9f },
                    };
                case "car":
                    return new Dictionary<string, float>
                    {
                        { "price", 15000 }, { "required_level", 6 }, { "max_speed", 23 }, { "reverse_speed", 5 }, { "acceleration", 8 },
                        { "braking", 14 }, { "steer_rate", 1.35f }, { "handbrake", 28 }, { "collision_width", 2 }, { "collision_height", 1.55f },
                        { "collision_length", 4 }, { "camera_distance", 7.5f }, { "camera_height", 1.7f },
                    };
                case "airplane":
                    return new Dictionary<string, float>
                    {
                        { "price", 30000 }, { "required_level", 8 }, { "max_speed", 30 }, { "reverse_speed", 4 }, { "acceleration", 9 },
                        { "braking", 14 }, { "steer_rate", 1.2f }, { "ascend_rate", 8 }, { "descend_rate", 6 }, { "max_altitude", 60 },
                        { "collision_width", 6 }, { "collision_height", 2.45f }, { "collision_length", 5.3f },
                        { "camera_distance", 10 }, { "camera_height", 2.3f },
                    };
                default:
                    return new Dictionary<string, float>
                    {
                        { "price", 1500 }, { "required_level", 2 }, { "max_speed", 13 }, { "reverse_speed", 3 }, { "acceleration", 8 },
                        { "braking", 12 }, { "steer_rate", 2.2f }, { "collision_width", 0.8f }, { "collision_height", 1.65f },
                        { "collision_length", 2.2f }, { "camera_distance", 6 }, { "camera_height", 1.7f },
                    };
            }
        }

        static string DefaultName(string id)
        {
            switch (id)
            {
                case "scooter": return "Scooter";
                case "car": return "Car";
                case "airplane": return "Самолёт Air Courier";
                default: return "Bicycle";
            }
        }

        public static Dictionary<string, VehicleDef> Load(Dictionary<string, object> source)
        {
            var result = new Dictionary<string, VehicleDef>();
            foreach (string id in SupportedIds)
            {
                Dictionary<string, float> values = Defaults(id);
                string name = DefaultName(id);
                var saved = Cfg.Get(source, id) as Dictionary<string, object>;
                if (saved != null)
                {
                    string displayName = Cfg.S(saved, "name", name).Trim();
                    if (displayName.Length > 0)
                    {
                        name = displayName.Length > 40 ? displayName.Substring(0, 40) : displayName;
                    }
                    foreach (string key in new List<string>(values.Keys))
                    {
                        float[] bounds = Bounds[key];
                        float maximum = bounds[1];
                        if (id == "airplane")
                        {
                            float limit;
                            maximum = key == "collision_width" ? 7f : (AirplaneLimits.TryGetValue(key, out limit) ? Mathf.Min(maximum, limit) : maximum);
                        }
                        object supplied = Cfg.Get(saved, key);
                        if (Cfg.IsNumber(supplied))
                        {
                            values[key] = Mathf.Clamp((float)Cfg.Num(supplied, values[key]), bounds[0], maximum);
                        }
                    }
                }
                float handbrake;
                float ascend;
                float descend;
                float altitude;
                var definition = new VehicleDef
                {
                    Id = id,
                    Name = name,
                    Price = (int)values["price"],
                    RequiredLevel = (int)values["required_level"],
                    MaxSpeed = values["max_speed"],
                    ReverseSpeed = values["reverse_speed"],
                    Acceleration = values["acceleration"],
                    Braking = values["braking"],
                    SteerRate = values["steer_rate"],
                    CollisionWidth = values["collision_width"],
                    CollisionHeight = values["collision_height"],
                    CollisionLength = values["collision_length"],
                    CameraDistance = values["camera_distance"],
                    CameraHeight = values["camera_height"],
                };
                if (values.TryGetValue("handbrake", out handbrake))
                {
                    definition.Handbrake = handbrake;
                }
                if (values.TryGetValue("ascend_rate", out ascend))
                {
                    definition.AscendRate = Mathf.Min(ascend, 8f);
                }
                if (values.TryGetValue("descend_rate", out descend))
                {
                    definition.DescendRate = Mathf.Min(descend, 6f);
                }
                if (values.TryGetValue("max_altitude", out altitude))
                {
                    definition.MaxAltitude = Mathf.Min(altitude, 60f);
                }
                if (id == "airplane")
                {
                    definition.MaxSpeed = Mathf.Min(definition.MaxSpeed, 30f);
                }
                result[id] = definition;
            }
            return result;
        }

        public static string Label(string type)
        {
            switch (type)
            {
                case "bicycle": return "Велосипед";
                case "scooter": return "Скутер";
                case "car": return "Автомобиль";
                case "airplane": return "Самолёт Air Courier";
                case "walking": return "Пешком";
                default: return "Транспорт";
            }
        }

        public static string DisplayName(string type)
        {
            VehicleDef definition;
            if (!Definitions.TryGetValue(type, out definition) || string.IsNullOrEmpty(definition.Name) || definition.Name.ToLowerInvariant() == type)
            {
                return Label(type);
            }
            // В vehicles.json английские имена Bicycle/Scooter/Car — в интерфейсе показываем русские.
            if (definition.Name == "Bicycle" || definition.Name == "Scooter" || definition.Name == "Car")
            {
                return Label(type);
            }
            return definition.Name;
        }
    }
}
