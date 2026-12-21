using System;
using System.Collections.Generic;
using System.Globalization;

namespace DeliverySim
{
    /// <summary>Безопасное чтение значений из словарей, разобранных из JSON.</summary>
    public static class Cfg
    {
        public static readonly Dictionary<string, object> EmptyDict = new Dictionary<string, object>();
        public static readonly List<object> EmptyList = new List<object>();

        public static object Get(Dictionary<string, object> source, string key)
        {
            object value;
            if (source != null && source.TryGetValue(key, out value))
            {
                return value;
            }
            return null;
        }

        public static bool IsNumber(object value)
        {
            if (value is double || value is float || value is int || value is long)
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return !double.IsNaN(number) && !double.IsInfinity(number);
            }
            return false;
        }

        public static double Num(object value, double fallback)
        {
            return IsNumber(value) ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : fallback;
        }

        public static float F(Dictionary<string, object> source, string key, float fallback)
        {
            return (float)Num(Get(source, key), fallback);
        }

        public static int I(Dictionary<string, object> source, string key, int fallback)
        {
            object value = Get(source, key);
            return IsNumber(value) ? (int)Math.Floor(Convert.ToDouble(value, CultureInfo.InvariantCulture)) : fallback;
        }

        public static string S(Dictionary<string, object> source, string key, string fallback)
        {
            object value = Get(source, key);
            return value is string ? (string)value : fallback;
        }

        public static bool B(Dictionary<string, object> source, string key, bool fallback)
        {
            object value = Get(source, key);
            return value is bool ? (bool)value : fallback;
        }

        public static Dictionary<string, object> D(Dictionary<string, object> source, string key)
        {
            return Get(source, key) as Dictionary<string, object> ?? EmptyDict;
        }

        public static List<object> L(Dictionary<string, object> source, string key)
        {
            return Get(source, key) as List<object> ?? EmptyList;
        }

        public static List<string> Strings(Dictionary<string, object> source, string key)
        {
            var result = new List<string>();
            foreach (object value in L(source, key))
            {
                if (value is string)
                {
                    result.Add((string)value);
                }
            }
            return result;
        }

        public static string Str(object value)
        {
            if (value == null)
            {
                return "";
            }
            if (value is double)
            {
                double number = (double)value;
                if (Math.Abs(number - Math.Round(number)) < 1e-9)
                {
                    return ((long)Math.Round(number)).ToString(CultureInfo.InvariantCulture);
                }
                return number.ToString(CultureInfo.InvariantCulture);
            }
            return value.ToString();
        }

        /// <summary>Ключи словаря в отсортированном порядке, как keys().sort() в GDScript.</summary>
        public static List<string> SortedKeys(Dictionary<string, object> source)
        {
            var keys = new List<string>(source.Keys);
            keys.Sort(string.CompareOrdinal);
            return keys;
        }
    }
}
