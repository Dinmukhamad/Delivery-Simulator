using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Сборка иерархических моделей (курьер, транспорт) так же, как в player.gd/vehicle_controller.gd:
    /// все позиции и углы задаются в осях Godot и переводятся в оси Unity.
    /// </summary>
    public static class ModelKit
    {
        static readonly Dictionary<string, Mesh> RoundedCache = new Dictionary<string, Mesh>();

        public static Transform Node(Transform parent, string name, Vector3 gamePosition)
        {
            var go = new GameObject(name);
            go.layer = parent != null ? parent.gameObject.layer : 0;
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }
            go.transform.localPosition = GS.U(gamePosition);
            return go.transform;
        }

        public static void SetPosition(Transform node, Vector3 gamePosition)
        {
            node.localPosition = GS.U(gamePosition);
        }

        public static Vector3 GetPosition(Transform node)
        {
            return GS.G(node.localPosition);
        }

        public static void SetEuler(Transform node, Vector3 gameEuler)
        {
            node.localRotation = GS.Euler(gameEuler.x, gameEuler.y, gameEuler.z);
        }

        public static void SetScale(Transform node, Vector3 scale)
        {
            node.localScale = scale;
        }

        static Transform Part(Transform parent, string name, Mesh mesh, Material material, Vector3 origin, Vector3 scale, bool shadows = true)
        {
            Transform node = Node(parent, name, origin);
            node.localScale = scale;
            node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            return node;
        }

        public static Mesh Rounded(Vector3 size, float radius)
        {
            radius = Mathf.Clamp(radius, 0f, Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 0.5f);
            if (radius < 0.004f)
            {
                return null;
            }
            string key = size.x.ToString("F3") + "_" + size.y.ToString("F3") + "_" + size.z.ToString("F3") + "_" + radius.ToString("F3");
            Mesh mesh;
            if (!RoundedCache.TryGetValue(key, out mesh) || mesh == null)
            {
                mesh = MeshKit.RoundedBox(size, radius, 2);
                RoundedCache[key] = mesh;
            }
            return mesh;
        }

        /// <summary>Скруглённый блок, как _box(). radius &lt; 0 — 30% от наименьшей стороны.</summary>
        public static Transform Box(Transform parent, string name, Vector3 size, Vector3 origin, Material material, float radius = -1f)
        {
            float edge = radius >= 0f ? radius : Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 0.3f;
            Mesh rounded = Rounded(size, edge);
            if (rounded != null)
            {
                return Part(parent, name, rounded, material, origin, Vector3.one);
            }
            return Part(parent, name, MeshKit.UnitBox(), material, origin, size);
        }

        public static Transform Ellipsoid(Transform parent, string name, Vector3 size, Vector3 origin, Material material)
        {
            return Part(parent, name, MeshKit.Sphere(), material, origin, size);
        }

        public static Transform Capsule(Transform parent, string name, Vector3 size, Vector3 origin, Material material)
        {
            return Part(parent, name, MeshKit.Capsule(), material, origin, new Vector3(size.x, size.y * 0.5f, size.z));
        }

        public static Transform Cylinder(Transform parent, string name, float radius, float height, Vector3 origin, Material material, int segments = 12)
        {
            return Part(parent, name, MeshKit.Cylinder(radius, radius, height, segments), material, origin, Vector3.one);
        }

        public static Transform Torus(Transform parent, string name, float inner, float outer, int rings, int segments, Vector3 origin, Material material)
        {
            return Part(parent, name, MeshKit.Torus(inner, outer, rings, segments), material, origin, Vector3.one);
        }

        /// <summary>Труба между двумя точками (порт _tube/_place_tube).</summary>
        public static Transform Tube(Transform parent, string name, Vector3 start, Vector3 end, float radius, Material material, int segments = 12)
        {
            Transform node = Part(parent, name, MeshKit.Cylinder(radius, radius, 1f, segments), material, Vector3.zero, Vector3.one);
            PlaceTube(node, start, end);
            return node;
        }

        public static void PlaceTube(Transform node, Vector3 start, Vector3 end)
        {
            Vector3 difference = end - start;
            float length = difference.magnitude;
            node.localPosition = GS.U((start + end) * 0.5f);
            if (length > 0.001f)
            {
                node.localRotation = GS.U(Quaternion.FromToRotation(Vector3.up, difference / length));
                node.localScale = new Vector3(1f, length, 1f);
            }
        }

        public static Material Paint(Color color, float metallic = 0f, float roughness = 0.85f)
        {
            return Mats.NewLit(color, roughness, metallic);
        }

        public static Material Lamp(Color color)
        {
            Material material = Mats.NewEmissive(color, 0.9f);
            return material;
        }

        public static void SetVisible(Transform node, bool visible)
        {
            if (node != null && node.gameObject.activeSelf != visible)
            {
                node.gameObject.SetActive(visible);
            }
        }

        public static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;
            foreach (Transform child in root.transform)
            {
                SetLayerRecursively(child.gameObject, layer);
            }
        }
    }

    /// <summary>Одежда и рюкзак курьера: материалы-каналы и четыре варианта рюкзака (как в player.gd).</summary>
    public sealed class OutfitRig
    {
        public static readonly Color[][] IdentityColors =
        {
            new[] { GS.Hex("246cdb"), GS.Hex("164293"), GS.Hex("428ae4") },
            new[] { GS.Hex("168c83"), GS.Hex("0d5958"), GS.Hex("35b3a2") },
            new[] { GS.Hex("d89524"), GS.Hex("946019"), GS.Hex("edb24e") },
            new[] { GS.Hex("8558cb"), GS.Hex("51368b"), GS.Hex("aa7de4") },
        };

        public readonly Dictionary<string, Material> Outfit = new Dictionary<string, Material>();
        public Material BagColor;
        public Material BagTrim;
        public readonly Dictionary<string, Transform> Variants = new Dictionary<string, Transform>();
        public readonly List<Transform> Straps = new List<Transform>();
        string _key = "";

        public OutfitRig()
        {
            Outfit["jacket"] = ModelKit.Paint(IdentityColors[0][0]);
            Outfit["dark"] = ModelKit.Paint(IdentityColors[0][1]);
            Outfit["light"] = ModelKit.Paint(IdentityColors[0][2]);
            Outfit["cap"] = ModelKit.Paint(IdentityColors[0][0]);
            Outfit["pants"] = ModelKit.Paint(GS.Hex("213044"));
            BagColor = ModelKit.Paint(GS.Hex("164293"));
            BagTrim = ModelKit.Paint(GS.Hex("246cdb"));
        }

        public void Apply(Appearance raw)
        {
            Appearance appearance = CosmeticCatalog.Normalize(raw);
            string key = appearance.Key;
            if (key == _key)
            {
                return;
            }
            _key = key;
            Dictionary<string, string> palette = CosmeticCatalog.OutfitPalette(appearance.Outfit);
            foreach (KeyValuePair<string, Material> channel in Outfit)
            {
                string html;
                Color color;
                if (palette.TryGetValue(channel.Key, out html) && GS.TryHex(html, out color))
                {
                    channel.Value.color = color;
                }
            }
            Dictionary<string, string> bag = CosmeticCatalog.BackpackPalette(appearance.Backpack);
            string value;
            Color parsed;
            if (bag.TryGetValue("color", out value) && GS.TryHex(value, out parsed))
            {
                BagColor.color = parsed;
            }
            if (bag.TryGetValue("trim", out value) && GS.TryHex(value, out parsed))
            {
                BagTrim.color = parsed;
            }
            string style;
            if (!bag.TryGetValue("style", out style))
            {
                style = "classic";
            }
            foreach (KeyValuePair<string, Transform> variant in Variants)
            {
                ModelKit.SetVisible(variant.Value, variant.Key == style);
            }
            foreach (Transform strap in Straps)
            {
                ModelKit.SetVisible(strap, style != "messenger");
            }
        }

        /// <summary>Порт _build_backpack_variants(): classic, compact (уменьшенная копия), rolltop, messenger.</summary>
        public void BuildBackpacks(Transform parent, Vector3 center, Vector3 fit, Material badge, Material cream)
        {
            Transform variants = ModelKit.Node(parent, "BackpackVariants", Vector3.zero);
            foreach (string style in new[] { "classic", "compact" })
            {
                Transform group = Group(variants, style == "classic" ? "BackpackClassic" : "BackpackCompact", center, fit);
                if (style == "compact")
                {
                    group.localScale = Vector3.Scale(fit, new Vector3(0.79f, 0.74f, 0.82f));
                    ModelKit.SetPosition(group, center + new Vector3(0f, -0.025f, -0.015f));
                }
                Vector3 o = new Vector3(0f, 1.26f, 0.31f);
                ModelKit.Box(group, "DeliveryBackpack", new Vector3(0.53f, 0.57f, 0.26f), Vector3.zero, BagColor, 0.065f);
                ModelKit.Box(group, "BackpackFlap", new Vector3(0.465f, 0.155f, 0.035f), new Vector3(0f, 1.415f, 0.443f) - o, BagTrim, 0.025f);
                ModelKit.Box(group, "BackpackStripe", new Vector3(0.425f, 0.055f, 0.012f), new Vector3(0f, 1.294f, 0.447f) - o, badge, 0.011f);
                ModelKit.Box(group, "BackpackPocket", new Vector3(0.425f, 0.19f, 0.063f), new Vector3(0f, 1.148f, 0.448f) - o, BagTrim, 0.037f);
                ModelKit.Box(group, "BackpackPocketZip", new Vector3(0.34f, 0.015f, 0.012f), new Vector3(0f, 1.214f, 0.484f) - o, cream);
                ModelKit.Box(group, "BackpackZipPull", new Vector3(0.015f, 0.04f, 0.013f), new Vector3(0.13f, 1.199f, 0.495f) - o, badge);
                ModelKit.Box(group, "BackpackParcelBadge", new Vector3(0.08f, 0.063f, 0.012f), new Vector3(0f, 1.145f, 0.486f) - o, badge, 0.013f);
                ModelKit.Box(group, "BackpackParcelTape", new Vector3(0.012f, 0.05f, 0.009f), new Vector3(0f, 1.145f, 0.496f) - o, cream);
                foreach (float side in new[] { -1f, 1f })
                {
                    ModelKit.Box(group, "BackpackSeam", new Vector3(0.012f, 0.31f, 0.011f), new Vector3(side * 0.221f, 1.297f, 0.433f) - o, BagTrim);
                    ModelKit.Box(group, "BackpackSidePocket", new Vector3(0.07f, 0.19f, 0.15f), new Vector3(side * 0.262f, 1.135f, 0.3f) - o, BagTrim, 0.028f);
                }
                ModelKit.Box(group, "BackpackHandle", new Vector3(0.12f, 0.034f, 0.052f), new Vector3(0f, 1.568f, 0.3f) - o, BagColor, 0.015f);
                Variants[style] = group;
            }

            Transform rolltop = Group(variants, "BackpackRolltop", center, fit);
            ModelKit.Box(rolltop, "DeliveryBackpack", new Vector3(0.43f, 0.65f, 0.25f), new Vector3(0f, 0.03f, 0f), BagColor, 0.065f);
            ModelKit.Box(rolltop, "RolltopFold", new Vector3(0.435f, 0.12f, 0.25f), new Vector3(0f, 0.338f, 0f), BagTrim, 0.034f);
            ModelKit.Ellipsoid(rolltop, "RolltopRoll", new Vector3(0.48f, 0.105f, 0.13f), new Vector3(0f, 0.412f, 0f), BagColor);
            ModelKit.Box(rolltop, "RolltopClosure", new Vector3(0.035f, 0.29f, 0.023f), new Vector3(0f, 0.245f, 0.139f), BagColor, 0.008f);
            ModelKit.Box(rolltop, "RolltopBuckle", new Vector3(0.066f, 0.052f, 0.032f), new Vector3(0f, 0.133f, 0.151f), badge, 0.012f);
            ModelKit.Box(rolltop, "RolltopPocket", new Vector3(0.35f, 0.21f, 0.058f), new Vector3(0f, -0.151f, 0.139f), BagTrim, 0.027f);
            ModelKit.Box(rolltop, "RolltopPocketZip", new Vector3(0.28f, 0.013f, 0.016f), new Vector3(0f, -0.064f, 0.174f), cream, 0.004f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(rolltop, "RolltopSidePocket", new Vector3(0.064f, 0.23f, 0.13f), new Vector3(side * 0.219f, -0.132f, 0f), BagTrim, 0.018f);
            }
            ModelKit.Box(rolltop, "RolltopStripe", new Vector3(0.26f, 0.029f, 0.016f), new Vector3(0f, -0.171f, 0.177f), badge, 0.005f);
            Variants["rolltop"] = rolltop;

            Transform messenger = Group(variants, "BackpackMessenger", center, fit);
            Transform body = ModelKit.Node(messenger, "MessengerBody", new Vector3(0.19f, -0.115f, 0.02f));
            ModelKit.SetEuler(body, new Vector3(0f, 0f, 0.1f));
            ModelKit.Box(body, "DeliveryBackpack", new Vector3(0.57f, 0.35f, 0.2f), Vector3.zero, BagColor, 0.055f);
            ModelKit.Box(body, "MessengerFlap", new Vector3(0.525f, 0.22f, 0.035f), new Vector3(0f, 0.055f, 0.107f), BagTrim, 0.034f);
            ModelKit.Box(body, "MessengerStripe", new Vector3(0.39f, 0.029f, 0.016f), new Vector3(0f, 0.018f, 0.132f), badge, 0.008f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(body, "MessengerClosure", new Vector3(0.033f, 0.16f, 0.02f), new Vector3(side * 0.163f, -0.074f, 0.127f), BagColor, 0.005f);
                ModelKit.Box(body, "MessengerBuckle", new Vector3(0.061f, 0.045f, 0.027f), new Vector3(side * 0.163f, -0.05f, 0.141f), badge, 0.009f);
            }
            Transform front = ModelKit.Box(messenger, "CrossbodyFrontStrap", new Vector3(0.064f, 0.75f, 0.025f), new Vector3(0f, 0.045f, -0.537f), BagColor, 0.012f);
            ModelKit.SetEuler(front, new Vector3(0f, 0f, -0.52f));
            Transform rear = ModelKit.Box(messenger, "CrossbodyRearStrap", new Vector3(0.063f, 0.7f, 0.025f), new Vector3(0f, 0.052f, -0.077f), BagColor, 0.012f);
            ModelKit.SetEuler(rear, new Vector3(0f, 0f, 0.52f));
            Variants["messenger"] = messenger;
            foreach (KeyValuePair<string, Transform> variant in Variants)
            {
                ModelKit.SetVisible(variant.Value, variant.Key == "classic");
            }
        }

        static Transform Group(Transform parent, string name, Vector3 center, Vector3 fit)
        {
            Transform group = ModelKit.Node(parent, name, center);
            group.localScale = fit;
            return group;
        }
    }
}
