using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Загружает JSON-конфиги из Assets/Resources/Data (те же файлы, что в Godot-версии).</summary>
    public static class GameData
    {
        static readonly Dictionary<string, Dictionary<string, object>> Cache = new Dictionary<string, Dictionary<string, object>>();

        public static Dictionary<string, object> Load(string name)
        {
            Dictionary<string, object> cached;
            if (Cache.TryGetValue(name, out cached))
            {
                return cached;
            }
            var asset = Resources.Load<TextAsset>("Data/" + name);
            Dictionary<string, object> parsed = asset != null ? MiniJson.ParseObject(asset.text) : null;
            if (parsed == null)
            {
                Debug.LogWarning("DeliverySim: не удалось прочитать Resources/Data/" + name + ".json, используются значения по умолчанию.");
                parsed = new Dictionary<string, object>();
            }
            Cache[name] = parsed;
            return parsed;
        }

        public static Dictionary<string, object> Balance { get { return Load("balance"); } }
    }
}
