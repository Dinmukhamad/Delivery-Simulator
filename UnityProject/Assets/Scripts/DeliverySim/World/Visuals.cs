using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Номера слоёв физики. Имена слоям не нужны — Unity работает с индексами.</summary>
    public static class Layers
    {
        public const int World = 0;
        public const int Player = 8;
        public const int Vehicle = 9;
        public const int Ground = 10;
        public const int Preview = 11;

        public const int WorldMask = 1 << World;
        public const int GroundMask = 1 << Ground;
        public const int SolidMask = WorldMask | GroundMask;
    }

    /// <summary>Общие материалы. Освещённые — на Standard через Resources/Materials/DeliveryLit.</summary>
    public static class Mats
    {
        static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();
        static Material _litBase;
        static Shader _unlit;
        static Shader _text;

        static Material LitBase
        {
            get
            {
                if (_litBase == null)
                {
                    _litBase = Resources.Load<Material>("Materials/DeliveryLit");
                    if (_litBase == null)
                    {
                        Shader standard = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
                        _litBase = new Material(standard);
                    }
                }
                return _litBase;
            }
        }

        /// <summary>Освещённый материал. roughness как в Godot: 0.88 — почти матовый.</summary>
        public static Material Lit(Color color, float roughness = 0.88f, float metallic = 0f)
        {
            string key = "lit_" + ColorUtility.ToHtmlStringRGBA(color) + "_" + roughness.ToString("F2") + "_" + metallic.ToString("F2");
            Material material;
            if (Cache.TryGetValue(key, out material))
            {
                return material;
            }
            material = NewLit(color, roughness, metallic);
            Cache[key] = material;
            return material;
        }

        /// <summary>Отдельный экземпляр, цвет которого можно менять (одежда, краска транспорта).</summary>
        public static Material NewLit(Color color, float roughness = 0.88f, float metallic = 0f)
        {
            var material = new Material(LitBase);
            material.color = color;
            material.SetFloat("_Glossiness", Mathf.Clamp01(1f - roughness));
            material.SetFloat("_Metallic", metallic);
            material.SetColor("_EmissionColor", Color.black);
            return material;
        }

        public static Material NewEmissive(Color color, float energy)
        {
            Material material = NewLit(color, 0.45f, 0f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            material.SetColor("_EmissionColor", color * energy);
            return material;
        }

        public static void SetEmission(Material material, Color color, float energy)
        {
            material.SetColor("_EmissionColor", color * energy);
        }

        public static Material Unlit(Color color, bool transparent = false, bool doubleSided = false)
        {
            string key = "unlit_" + ColorUtility.ToHtmlStringRGBA(color) + transparent + doubleSided;
            Material material;
            if (Cache.TryGetValue(key, out material))
            {
                return material;
            }
            if (_unlit == null)
            {
                _unlit = Shader.Find("DeliverySim/UnlitColor") ?? Shader.Find("Unlit/Color");
            }
            material = new Material(_unlit);
            material.color = color;
            if (material.HasProperty("_ZWrite"))
            {
                material.SetFloat("_ZWrite", transparent ? 0f : 1f);
                material.SetFloat("_Cull", doubleSided ? 0f : 2f);
            }
            material.renderQueue = transparent ? 3000 : 2000;
            Cache[key] = material;
            return material;
        }

        public static Material Text(Font font)
        {
            string key = "text_" + font.GetInstanceID();
            Material material;
            if (Cache.TryGetValue(key, out material))
            {
                return material;
            }
            if (_text == null)
            {
                _text = Shader.Find("DeliverySim/Text3D");
            }
            if (_text == null)
            {
                material = font.material;
            }
            else
            {
                material = new Material(_text);
                material.mainTexture = font.material.mainTexture;
                Material captured = material;
                Font.textureRebuilt += rebuilt =>
                {
                    if (rebuilt == font && captured != null)
                    {
                        captured.mainTexture = font.material.mainTexture;
                    }
                };
            }
            material.renderQueue = 3100;
            Cache[key] = material;
            return material;
        }
    }

    /// <summary>Шрифты: системный шрифт с кириллицей, запасной — встроенный в Unity.</summary>
    public static class Fonts
    {
        static Font _main;

        public static Font Main
        {
            get
            {
                if (_main == null)
                {
                    try
                    {
                        _main = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Helvetica Neue", "Arial", "Liberation Sans", "DejaVu Sans", "Noto Sans", "Arial Unicode MS" }, 32);
                    }
                    catch (System.Exception)
                    {
                        _main = null;
                    }
                    if (_main == null)
                    {
                        _main = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                    }
                }
                return _main;
            }
        }
    }

    /// <summary>Подпись в мире — аналог Label3D. Тень даёт читаемость вместо обводки.</summary>
    public sealed class WorldLabel : MonoBehaviour
    {
        public bool Billboard = true;
        public float VisibilityRange;
        TextMesh _text;
        TextMesh _shadow;
        MeshRenderer _textRenderer;
        MeshRenderer _shadowRenderer;

        public static readonly List<WorldLabel> All = new List<WorldLabel>();

        public static WorldLabel Create(Transform parent, string title, Vector3 unityPosition, Quaternion unityRotation, float worldHeight, Color color, Color outline, bool billboard, float visibilityRange)
        {
            var root = new GameObject("Label");
            root.transform.SetParent(parent, false);
            root.transform.position = unityPosition;
            root.transform.rotation = unityRotation;
            var label = root.AddComponent<WorldLabel>();
            label.Billboard = billboard;
            label.VisibilityRange = visibilityRange;
            float characterSize = worldHeight * 10f / 64f;
            label._shadow = MakeText(root.transform, "Shadow", title, outline, characterSize, new Vector3(characterSize * 0.18f, -characterSize * 0.18f, 0.02f), out label._shadowRenderer);
            label._text = MakeText(root.transform, "Text", title, color, characterSize, Vector3.zero, out label._textRenderer);
            return label;
        }

        static TextMesh MakeText(Transform parent, string name, string title, Color color, float characterSize, Vector3 offset, out MeshRenderer renderer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = offset;
            var text = go.AddComponent<TextMesh>();
            text.font = Fonts.Main;
            text.fontSize = 64;
            text.characterSize = characterSize;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.text = title;
            text.color = color;
            renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = Mats.Text(Fonts.Main);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return text;
        }

        public string Text
        {
            get { return _text != null ? _text.text : ""; }
            set
            {
                if (_text != null && _text.text != value)
                {
                    _text.text = value;
                    _shadow.text = value;
                }
            }
        }

        public void SetColor(Color color)
        {
            if (_text != null)
            {
                _text.color = color;
            }
        }

        void OnEnable()
        {
            All.Add(this);
        }

        void OnDisable()
        {
            All.Remove(this);
        }

        void LateUpdate()
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                return;
            }
            if (VisibilityRange > 0f)
            {
                bool visible = (camera.transform.position - transform.position).sqrMagnitude <= VisibilityRange * VisibilityRange;
                if (_textRenderer.enabled != visible)
                {
                    _textRenderer.enabled = visible;
                    _shadowRenderer.enabled = visible;
                }
                if (!visible)
                {
                    return;
                }
            }
            if (Billboard)
            {
                transform.rotation = camera.transform.rotation;
            }
        }
    }

    /// <summary>
    /// Собирает статичные детали города в общие меши по материалу и клетке 40 м —
    /// замена MultiMesh-пакетам из world.gd. Матрицы задаются в игровом пространстве.
    /// </summary>
    public sealed class StaticBatcher
    {
        sealed class Bucket
        {
            public Material Material;
            public bool Shadows;
            public readonly List<CombineInstance> Instances = new List<CombineInstance>();
            public int Vertices;
        }

        readonly Dictionary<string, Bucket> _buckets = new Dictionary<string, Bucket>();
        readonly Transform _root;

        public StaticBatcher(Transform root)
        {
            _root = root;
        }

        public void Add(Mesh mesh, Material material, Matrix4x4 gameMatrix, bool castShadows = true)
        {
            Matrix4x4 unity = GS.U(gameMatrix);
            Vector3 origin = unity.GetColumn(3);
            int cellX = Mathf.FloorToInt(origin.x / 40f);
            int cellZ = Mathf.FloorToInt(origin.z / 40f);
            string key = material.GetInstanceID() + "_" + castShadows + "_" + cellX + "_" + cellZ;
            Bucket bucket;
            if (!_buckets.TryGetValue(key, out bucket) || bucket.Vertices + mesh.vertexCount > 1000000)
            {
                if (bucket != null)
                {
                    key += "_" + _buckets.Count;
                }
                bucket = new Bucket { Material = material, Shadows = castShadows };
                _buckets[key] = bucket;
            }
            bucket.Instances.Add(new CombineInstance { mesh = mesh, transform = unity });
            bucket.Vertices += mesh.vertexCount;
        }

        public void Build()
        {
            foreach (KeyValuePair<string, Bucket> pair in _buckets)
            {
                Bucket bucket = pair.Value;
                var go = new GameObject("StaticDetailsBatch");
                go.transform.SetParent(_root, false);
                go.isStatic = true;
                var mesh = new Mesh { name = "CityBatch" };
                if (bucket.Vertices > 65000)
                {
                    mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                }
                mesh.CombineMeshes(bucket.Instances.ToArray(), true, true);
                mesh.RecalculateBounds();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = bucket.Material;
                renderer.shadowCastingMode = bucket.Shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            _buckets.Clear();
        }
    }
}
