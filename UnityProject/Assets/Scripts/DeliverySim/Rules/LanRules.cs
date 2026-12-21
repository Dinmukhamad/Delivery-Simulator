using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Командная смена — порт team_shift_rules.gd. Значения задаёт только Host.</summary>
    public static class TeamShiftRules
    {
        public sealed class Config
        {
            public int DeliveriesPerPlayer = 4;
            public int BonusMoney = 500;
            public int BonusXp = 100;
            public float OfferSeconds = 10f;
            public float HandoffDistance = 3.2f;
        }

        public static string NormalizeMode(object value)
        {
            return value is string && (string)value == "team" ? "team" : "competitive";
        }

        public static Config LoadConfig()
        {
            Dictionary<string, object> source = GameData.Load("team_shift");
            var result = new Config();
            if (source == null)
            {
                return result;
            }
            result.DeliveriesPerPlayer = (int)Bounded(source, "deliveries_per_player", 4f, 1f, 25f);
            result.BonusMoney = (int)Bounded(source, "bonus_money", 500f, 0f, 100000f);
            result.BonusXp = (int)Bounded(source, "bonus_xp", 100f, 0f, 10000f);
            result.OfferSeconds = Bounded(source, "offer_seconds", 10f, 2f, 30f);
            result.HandoffDistance = Bounded(source, "handoff_distance", 3.2f, 1f, 3.2f);
            return result;
        }

        static float Bounded(Dictionary<string, object> source, string key, float fallback, float minimum, float maximum)
        {
            object value = Cfg.Get(source, key);
            if (!Cfg.IsNumber(value))
            {
                return fallback;
            }
            double number = Cfg.Num(value, fallback);
            if (double.IsNaN(number) || double.IsInfinity(number))
            {
                return fallback;
            }
            return Mathf.Clamp((float)number, minimum, maximum);
        }
    }

    /// <summary>
    /// Аркадный воздушный бой — порт aircraft_combat_rules.gd.
    /// Запрос выстрела не может передать урон, цель или направление: всё считает Host.
    /// </summary>
    public static class AircraftCombat
    {
        public const int MaxHealth = 100;
        public const int Damage = 25;
        public const int CooldownMsec = 250;
        public const float Cooldown = 0.25f;
        public const float Range = 160f;
        public const float MinCombatAltitude = 2f;
        public const float MuzzleHeight = 1.25f;
        public const float MuzzleForward = 2.8f;

        public static Vector3 ShotDirection(float yaw)
        {
            return GS.Finite(yaw) ? new Vector3(-Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw)) : Vector3.zero;
        }

        public static Vector3 Muzzle(Vector3 position, float yaw)
        {
            return position + Vector3.up * MuzzleHeight + ShotDirection(yaw) * MuzzleForward;
        }

        public static bool Eligible(string type, bool occupied, int health, Vector3 position)
        {
            return type == "airplane" && occupied && health > 0 && GS.Finite(position) && position.y >= MinCombatAltitude;
        }

        /// <summary>Пересечение луча с повёрнутым корпусом самолёта (метод плит). Inf — промах.</summary>
        public static float RayHitDistance(Vector3 origin, Vector3 direction, Vector3 position, float yaw, VehicleDef definition, float maximumDistance = Range)
        {
            if (!GS.Finite(origin) || !GS.Finite(direction) || !GS.Finite(position) || !GS.Finite(yaw) || !GS.Finite(maximumDistance) || maximumDistance <= 0f || direction.sqrMagnitude < 0.0001f)
            {
                return float.PositiveInfinity;
            }
            // Поворот вокруг оси Y в осях Godot: basis(UP, yaw). Обратный поворот — на -yaw.
            Vector3 localOrigin = RotateY(origin - position, -yaw);
            Vector3 localDirection = RotateY(direction.normalized, -yaw);
            float width = Mathf.Clamp(definition != null ? definition.CollisionWidth : 6f, 0.5f, 7f);
            float height = Mathf.Clamp(definition != null ? definition.CollisionHeight : 2.45f, 0.5f, 3f);
            float length = Mathf.Clamp(definition != null ? definition.CollisionLength : 5.3f, 0.5f, 7f);
            var minimum = new Vector3(-width * 0.5f, 0f, -length * 0.5f);
            var maximum = new Vector3(width * 0.5f, height, length * 0.5f);
            float entry = 0f;
            float exit = maximumDistance;
            for (int axis = 0; axis < 3; axis++)
            {
                if (Mathf.Abs(localDirection[axis]) < 0.000001f)
                {
                    if (localOrigin[axis] < minimum[axis] || localOrigin[axis] > maximum[axis])
                    {
                        return float.PositiveInfinity;
                    }
                    continue;
                }
                float first = (minimum[axis] - localOrigin[axis]) / localDirection[axis];
                float last = (maximum[axis] - localOrigin[axis]) / localDirection[axis];
                entry = Mathf.Max(entry, Mathf.Min(first, last));
                exit = Mathf.Min(exit, Mathf.Max(first, last));
                if (entry > exit)
                {
                    return float.PositiveInfinity;
                }
            }
            return entry <= maximumDistance && exit >= 0f ? entry : float.PositiveInfinity;
        }

        /// <summary>Поворот вектора в осях Godot вокруг оси Y (как Basis(Vector3.UP, angle) * v).</summary>
        public static Vector3 RotateY(Vector3 value, float angle)
        {
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);
            return new Vector3(cos * value.x + sin * value.z, value.y, -sin * value.x + cos * value.z);
        }
    }

    /// <summary>Физические проверки Host для LAN: нормаль стены и просвет для пролёта самолёта.</summary>
    public static class LanPhysics
    {
        static BoxCollider _probe;

        static BoxCollider Probe
        {
            get
            {
                if (_probe == null)
                {
                    var go = new GameObject("LanPhysicsProbe");
                    go.hideFlags = HideFlags.HideAndDontSave;
                    go.layer = Layers.Preview;
                    _probe = go.AddComponent<BoxCollider>();
                    _probe.isTrigger = true;
                }
                return _probe;
            }
        }

        /// <summary>Порт fragile_rules.gd wall_normal: горизонтальная нормаль стены, которой касается корпус.</summary>
        public static Vector3 WallNormal(VehicleDef definition, Vector3 position, float yaw)
        {
            if (!GS.Finite(position) || !GS.Finite(yaw))
            {
                return Vector3.zero;
            }
            float width = definition != null ? definition.CollisionWidth : 0.8f;
            float height = definition != null ? definition.CollisionHeight : 1.65f;
            float length = definition != null ? definition.CollisionLength : 2.2f;
            if (width <= 0f || height <= 0f || length <= 0f)
            {
                return Vector3.zero;
            }
            Vector3 size = new Vector3(width + 0.1f, height, length + 0.1f);
            Vector3 contact = Contact(size, position + Vector3.up * height * 0.5f, yaw, Layers.WorldMask);
            if (contact == Vector3.zero || Mathf.Abs(contact.y) > 0.5f)
            {
                return Vector3.zero;
            }
            var horizontal = new Vector3(contact.x, 0f, contact.z);
            return horizontal.sqrMagnitude > 0.01f ? horizontal.normalized : Vector3.zero;
        }

        /// <summary>Вертикальная нормаль касания (крыша/земля) для самолёта.</summary>
        public static Vector3 VerticalContactNormal(VehicleDef definition, Vector3 position, float yaw)
        {
            float height = definition != null ? definition.CollisionHeight : 2.45f;
            Vector3 size = new Vector3(definition != null ? definition.CollisionWidth : 6f, height + 0.12f, definition != null ? definition.CollisionLength : 5.3f);
            Vector3 contact = Contact(size, position + Vector3.up * height * 0.5f, yaw, Layers.SolidMask);
            return Mathf.Abs(contact.y) >= 0.6f ? contact.normalized : Vector3.zero;
        }

        /// <summary>Нормаль (в осях игры) самого глубокого касания коробки с миром.</summary>
        static Vector3 Contact(Vector3 size, Vector3 gameCenter, float yaw, int mask)
        {
            Vector3 center = GS.U(gameCenter);
            Quaternion rotation = GS.Yaw(yaw);
            Collider[] hits = Physics.OverlapBox(center, size * 0.5f, rotation, mask, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0)
            {
                return Vector3.zero;
            }
            BoxCollider probe = Probe;
            probe.size = size;
            probe.center = Vector3.zero;
            float deepest = -1f;
            Vector3 best = Vector3.zero;
            foreach (Collider hit in hits)
            {
                Vector3 direction;
                float distance;
                if (Physics.ComputePenetration(probe, center, rotation, hit, hit.transform.position, hit.transform.rotation, out direction, out distance) && distance > deepest)
                {
                    deepest = distance;
                    best = GS.G(direction);
                }
            }
            return GS.Finite(best) ? best : Vector3.zero;
        }

        /// <summary>Порт flight_path_is_free: корпус самолёта не задевает стены и крыши между двумя позами.</summary>
        public static bool FlightPathIsFree(Vector3 from, float fromYaw, Vector3 to, float toYaw, VehicleDef definition)
        {
            if (definition == null || !definition.IsAirplane || !VehiclePlacement.VehicleIsFree(from, fromYaw, definition) || !VehiclePlacement.VehicleIsFree(to, toYaw, definition))
            {
                return false;
            }
            float yawDelta = GS.AngleDifference(fromYaw, toYaw);
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(yawDelta) / 0.04f));
            Vector3 size = definition.CollisionSize;
            float radius = new Vector2(size.x, size.z).magnitude * 0.5f;
            for (int index = 0; index < steps; index++)
            {
                float startFraction = (float)index / steps;
                float endFraction = (float)(index + 1) / steps;
                Vector3 start = Vector3.Lerp(from, to, startFraction);
                Vector3 finish = Vector3.Lerp(from, to, endFraction);
                float midYaw = fromYaw + yawDelta * (startFraction + endFraction) * 0.5f;
                float padding = radius * Mathf.Abs(yawDelta) / steps * 0.5f;
                Vector3 halfExtents = (size + new Vector3(padding * 2f, 0f, padding * 2f)) * 0.5f;
                Vector3 center = GS.U(start + Vector3.up * size.y * 0.5f);
                Quaternion rotation = GS.Yaw(midYaw);
                if (Physics.CheckBox(center, halfExtents, rotation, Layers.WorldMask, QueryTriggerInteraction.Ignore))
                {
                    return false;
                }
                Vector3 motion = GS.U(finish) - GS.U(start);
                float distance = motion.magnitude;
                if (distance > 0.0001f && Physics.BoxCast(center, halfExtents, motion / distance, rotation, distance, Layers.WorldMask, QueryTriggerInteraction.Ignore))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
