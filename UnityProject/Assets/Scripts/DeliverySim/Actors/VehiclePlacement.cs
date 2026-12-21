using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Где поставить транспорт и куда высадить курьера — порт vehicle_placement.gd.</summary>
    public static class VehiclePlacement
    {
        public static readonly Vector3 GaragePosition = new Vector3(-66f, 0f, 10f);
        public const float GarageDistance = 5f;
        public const float MaxFlightAltitude = 60f;
        public const float FloorClearance = 0.65f;

        public static bool CanUseGarage(Vector3 position)
        {
            if (!GS.Finite(position) || Vector3.Distance(position, GaragePosition) > GarageDistance)
            {
                return false;
            }
            return HasLineOfSight(position, GaragePosition);
        }

        /// <summary>Свободное место рядом с origin (порт find_spawn). null — места нет.</summary>
        public static Vector3? FindSpawn(Vector3 origin, float yaw, List<Vector3> blocked, VehicleDef definition)
        {
            if (!GS.Finite(origin) || !GS.Finite(yaw))
            {
                return null;
            }
            float width = definition != null ? definition.CollisionWidth : 0.8f;
            float length = definition != null ? definition.CollisionLength : 2.2f;
            float clearance = Mathf.Max(1.6f, new Vector2(width, length).magnitude * 0.5f + 0.45f);
            float[] distances = { 2.2f, 3.2f, 4.2f, 5.2f, 6.5f, 8f };
            float[] offsets = { Mathf.PI / 2f, -Mathf.PI / 2f, 0f, Mathf.PI, Mathf.PI / 4f, -Mathf.PI / 4f, Mathf.PI * 0.75f, -Mathf.PI * 0.75f };
            foreach (float searchDistance in distances)
            {
                foreach (float offset in offsets)
                {
                    float angle = yaw + offset;
                    float footprint = Mathf.Abs(Mathf.Sin(offset)) * width * 0.5f + Mathf.Abs(Mathf.Cos(offset)) * length * 0.5f;
                    float distance = Mathf.Max(searchDistance, footprint + 0.85f);
                    Vector3 candidate = origin + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * distance;
                    Vector3? ground = GroundedPosition(candidate);
                    if (!ground.HasValue)
                    {
                        continue;
                    }
                    Vector3 position = ground.Value;
                    if (VehicleIsFree(position, yaw, definition) && HasLineOfSight(origin, position) && ClearOf(position, blocked, clearance))
                    {
                        return position;
                    }
                }
            }
            return null;
        }

        /// <summary>Точка высадки рядом с транспортом (порт find_exit). Только у земли — никаких телепортов с высоты.</summary>
        public static Vector3? FindExit(Vector3 position, float yaw, List<Vector3> blocked, VehicleDef definition)
        {
            if (!GS.Finite(position) || !GS.Finite(yaw) || !IsNearFloor(position))
            {
                return null;
            }
            float width = definition != null ? definition.CollisionWidth : 0.8f;
            float length = definition != null ? definition.CollisionLength : 2.2f;
            foreach (float offset in new[] { Mathf.PI / 2f, -Mathf.PI / 2f, Mathf.PI })
            {
                float angle = yaw + offset;
                float distance = Mathf.Max(1.8f, (Mathf.Approximately(offset, Mathf.PI) ? length : width) * 0.5f + 0.85f);
                Vector3 candidate = position + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * distance;
                Vector3? ground = GroundedPosition(candidate);
                if (!ground.HasValue)
                {
                    continue;
                }
                Vector3 feet = ground.Value;
                if (CourierIsFree(feet) && HasLineOfSight(position, feet) && ClearOf(feet, blocked, 0.9f))
                {
                    return feet;
                }
            }
            return null;
        }

        public static bool IsNearFloor(Vector3 position)
        {
            if (!GS.Finite(position) || position.y < -0.01f || position.y > FloorClearance)
            {
                return false;
            }
            Vector3? ground = GroundedPosition(position);
            if (!ground.HasValue)
            {
                return false;
            }
            return Mathf.Abs(position.y - (ground.Value.y - 0.1f)) <= FloorClearance;
        }

        public static Vector3? GroundedPosition(Vector3 candidate)
        {
            if (!GS.Finite(candidate))
            {
                return null;
            }
            RaycastHit hit;
            Vector3 from = GS.U(new Vector3(candidate.x, 2f, candidate.z));
            if (!Physics.Raycast(from, Vector3.down, out hit, 3f, Layers.SolidMask, QueryTriggerInteraction.Ignore))
            {
                return null;
            }
            if (hit.point.y > 0.6f || hit.normal.y < 0.8f)
            {
                return null;
            }
            Vector3 feet = GS.G(hit.point) + Vector3.up * 0.1f;
            return InsideBounds(feet, 6f) ? (Vector3?)feet : null;
        }

        public static bool VehicleIsFree(Vector3 position, float yaw, VehicleDef definition)
        {
            bool airplane = definition != null && definition.IsAirplane;
            float maximumHeight = airplane ? Mathf.Min(MaxFlightAltitude, definition.MaxAltitude) : 6f;
            if (!InsideBounds(position, maximumHeight) || !GS.Finite(yaw) || position.y < -0.01f)
            {
                return false;
            }
            Vector3 size = definition != null ? definition.CollisionSize : new Vector3(0.8f, 1.65f, 2.2f);
            Vector3 center = GS.U(position + Vector3.up * (size.y * 0.5f + 0.02f));
            return !Physics.CheckBox(center, size * 0.5f, GS.Yaw(yaw), Layers.WorldMask, QueryTriggerInteraction.Ignore);
        }

        public static bool CourierIsFree(Vector3 position)
        {
            if (!InsideBounds(position, 6f) || position.y < -0.01f)
            {
                return false;
            }
            Vector3 bottom = GS.U(position + Vector3.up * (1.03f - 1f + 0.36f + 0.02f));
            Vector3 top = GS.U(position + Vector3.up * (1.03f + 1f - 0.36f));
            return !Physics.CheckCapsule(bottom, top, 0.36f, Layers.WorldMask, QueryTriggerInteraction.Ignore);
        }

        public static bool HasLineOfSight(Vector3 from, Vector3 to)
        {
            if (!GS.Finite(from) || !GS.Finite(to))
            {
                return false;
            }
            if ((from - to).sqrMagnitude < 1e-6f)
            {
                return true;
            }
            return !Physics.Linecast(GS.U(from + Vector3.up), GS.U(to + Vector3.up), Layers.WorldMask, QueryTriggerInteraction.Ignore);
        }

        static bool ClearOf(Vector3 position, List<Vector3> blocked, float minimum)
        {
            if (blocked == null)
            {
                return true;
            }
            foreach (Vector3 other in blocked)
            {
                if (Vector3.Distance(position, other) < minimum)
                {
                    return false;
                }
            }
            return true;
        }

        static bool InsideBounds(Vector3 position, float maximumHeight)
        {
            return GS.Finite(position) && CityLayout.ContainsPosition(position) && position.y >= -1f && position.y <= maximumHeight;
        }
    }
}
