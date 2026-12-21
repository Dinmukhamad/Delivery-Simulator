using System;
using System.Globalization;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// «Игровое» пространство совпадает с координатами Godot-версии: X — восток, Z — юг,
    /// север — это -Z. Все правила, навигация, карта и данные города работают в нём.
    /// В сцене Unity ось Z развёрнута: unity = (x, y, -z). Так север смотрит вперёд (+Z),
    /// а город не отражается зеркально, как было бы при прямом переносе чисел.
    /// </summary>
    public static class GS
    {
        public const float PI = Mathf.PI;
        public const float TAU = Mathf.PI * 2f;

        /// <summary>Игровая точка → точка сцены Unity (и обратно: преобразование симметрично).</summary>
        public static Vector3 U(Vector3 game)
        {
            return new Vector3(game.x, game.y, -game.z);
        }

        public static Vector3 U(float x, float y, float z)
        {
            return new Vector3(x, y, -z);
        }

        public static Vector3 G(Vector3 unity)
        {
            return new Vector3(unity.x, unity.y, -unity.z);
        }

        /// <summary>Поворот, заданный в осях Godot, переводит в оси сцены Unity.</summary>
        public static Quaternion U(Quaternion game)
        {
            return new Quaternion(-game.x, -game.y, game.z, game.w);
        }

        /// <summary>Угол поворота вокруг вертикали в Godot (радианы) → поворот Unity.</summary>
        public static Quaternion Yaw(float gameYaw)
        {
            return Quaternion.Euler(0f, -gameYaw * Mathf.Rad2Deg, 0f);
        }

        /// <summary>Поворот Unity → угол вокруг вертикали в смысле Godot (радианы, -PI..PI).</summary>
        public static float YawOf(Quaternion unityRotation)
        {
            Vector3 forward = unityRotation * Vector3.forward;
            // В Godot «вперёд» — это (-sin, 0, -cos); в Unity это (-sin, 0, cos).
            return Mathf.Atan2(-forward.x, forward.z);
        }

        /// <summary>Эйлеровы углы Godot (порядок YXZ, радианы) → локальный поворот Unity.</summary>
        public static Quaternion Euler(float x, float y, float z)
        {
            return Quaternion.Euler(-x * Mathf.Rad2Deg, -y * Mathf.Rad2Deg, z * Mathf.Rad2Deg);
        }

        /// <summary>Матрица преобразования в осях Godot (порядок YXZ) для расчётов в игровом пространстве.</summary>
        public static Matrix4x4 GameTRS(Vector3 position, Vector3 eulerRadians, Vector3 scale)
        {
            Quaternion rotation = Quaternion.AngleAxis(eulerRadians.y * Mathf.Rad2Deg, Vector3.up)
                * Quaternion.AngleAxis(eulerRadians.x * Mathf.Rad2Deg, Vector3.right)
                * Quaternion.AngleAxis(eulerRadians.z * Mathf.Rad2Deg, Vector3.forward);
            return Matrix4x4.TRS(position, rotation, scale);
        }

        static readonly Matrix4x4 Flip = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));

        /// <summary>Матрица игрового пространства → матрица сцены Unity.</summary>
        public static Matrix4x4 U(Matrix4x4 game)
        {
            return Flip * game * Flip;
        }

        public static Vector2 Flat(Vector3 game)
        {
            return new Vector2(game.x, game.z);
        }

        public static Vector3 World(Vector2 flat)
        {
            return new Vector3(flat.x, 0f, flat.y);
        }

        public static float FlatDistance(Vector3 a, Vector3 b)
        {
            return new Vector2(a.x - b.x, a.z - b.z).magnitude;
        }

        // --- Математика как в GDScript -------------------------------------------

        public static float MoveToward(float from, float to, float delta)
        {
            return Mathf.Abs(to - from) <= delta ? to : from + Mathf.Sign(to - from) * delta;
        }

        public static float AngleDifference(float from, float to)
        {
            float difference = (to - from) % TAU;
            return (2f * difference) % TAU - difference;
        }

        public static float LerpAngle(float from, float to, float weight)
        {
            return from + AngleDifference(from, to) * weight;
        }

        public static int PosMod(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        public static float Wrap(float angle)
        {
            return Mathf.Repeat(angle + PI, TAU) - PI;
        }

        public static float SignF(float value)
        {
            return value > 0f ? 1f : (value < 0f ? -1f : 0f);
        }

        public static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public static bool Finite(Vector3 value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z);
        }

        /// <summary>Угол от a к b, положительный — по часовой при взгляде сверху (как angle_to в Godot для XZ).</summary>
        public static float AngleTo(Vector2 a, Vector2 b)
        {
            return Mathf.Atan2(a.x * b.y - a.y * b.x, Vector2.Dot(a, b));
        }

        public static Vector2 Rotated(Vector2 v, float angle)
        {
            float c = Mathf.Cos(angle);
            float s = Mathf.Sin(angle);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        // --- Rect как Rect2 из Godot -----------------------------------------------

        public static Rect Grow(this Rect rect, float by)
        {
            return new Rect(rect.x - by, rect.y - by, rect.width + by * 2f, rect.height + by * 2f);
        }

        public static Rect Intersection(this Rect a, Rect b)
        {
            float xMin = Mathf.Max(a.xMin, b.xMin);
            float yMin = Mathf.Max(a.yMin, b.yMin);
            float xMax = Mathf.Min(a.xMax, b.xMax);
            float yMax = Mathf.Min(a.yMax, b.yMax);
            if (xMax <= xMin || yMax <= yMin)
            {
                return new Rect(0f, 0f, 0f, 0f);
            }
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        public static bool HasArea(this Rect rect)
        {
            return rect.width > 0f && rect.height > 0f;
        }

        public static bool HasPoint(this Rect rect, Vector2 point)
        {
            return point.x >= rect.xMin && point.y >= rect.yMin && point.x < rect.xMax && point.y < rect.yMax;
        }

        // --- Цвета -----------------------------------------------------------------

        public static Color Hex(string html)
        {
            Color color;
            if (TryHex(html, out color))
            {
                return color;
            }
            return Color.magenta;
        }

        public static bool TryHex(string html, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(html))
            {
                return false;
            }
            string text = html.StartsWith("#") ? html.Substring(1) : html;
            if (text.Length != 6 && text.Length != 8)
            {
                return false;
            }
            uint value;
            if (!uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
            {
                return false;
            }
            if (text.Length == 6)
            {
                color = new Color(((value >> 16) & 255) / 255f, ((value >> 8) & 255) / 255f, (value & 255) / 255f, 1f);
            }
            else
            {
                color = new Color(((value >> 24) & 255) / 255f, ((value >> 16) & 255) / 255f, ((value >> 8) & 255) / 255f, (value & 255) / 255f);
            }
            return true;
        }

        public static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        public static Color Darkened(Color color, float amount)
        {
            return new Color(color.r * (1f - amount), color.g * (1f - amount), color.b * (1f - amount), color.a);
        }

        // --- Форматирование ---------------------------------------------------------

        /// <summary>12345 → «12 345», как _amount в HUD Godot-версии.</summary>
        public static string Amount(long value)
        {
            string digits = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
            var builder = new System.Text.StringBuilder();
            if (value < 0)
            {
                builder.Append('-');
            }
            for (int index = 0; index < digits.Length; index++)
            {
                if (index > 0 && (digits.Length - index) % 3 == 0)
                {
                    builder.Append(' ');
                }
                builder.Append(digits[index]);
            }
            return builder.ToString();
        }

        public static string Time(float seconds)
        {
            if (seconds < 0f)
            {
                return "∞";
            }
            int remaining = Mathf.Max(0, Mathf.CeilToInt(seconds));
            return string.Format("{0:00}:{1:00}", remaining / 60, remaining % 60);
        }

        public static string F1(float value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static string F2(float value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static int RoundI(float value)
        {
            // Godot roundi округляет половину от нуля, Mathf.RoundToInt — к чётному.
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>Генератор случайных чисел с seed, как RandomNumberGenerator в Godot.</summary>
    public sealed class Rng
    {
        readonly System.Random _random;
        static readonly System.Random Shared = new System.Random();

        public Rng(int seed)
        {
            _random = new System.Random(seed);
        }

        public static Rng FromString(string salt)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in salt)
                {
                    hash ^= c;
                    hash *= 16777619;
                }
                return new Rng((int)hash);
            }
        }

        public float Randf()
        {
            return (float)_random.NextDouble();
        }

        public int RandiRange(int from, int to)
        {
            if (to < from)
            {
                int swap = from;
                from = to;
                to = swap;
            }
            return _random.Next(from, to + 1);
        }

        public float RandfRange(float from, float to)
        {
            return from + (to - from) * Randf();
        }

        // Глобальные randf/randi_range Godot.
        public static float GlobalRandf()
        {
            return (float)Shared.NextDouble();
        }

        public static int GlobalRange(int from, int to)
        {
            if (to < from)
            {
                int swap = from;
                from = to;
                to = swap;
            }
            return Shared.Next(from, to + 1);
        }

        public static int GlobalInt()
        {
            return Shared.Next();
        }

        public static T Pick<T>(System.Collections.Generic.IList<T> items)
        {
            return items[Shared.Next(items.Count)];
        }
    }
}
