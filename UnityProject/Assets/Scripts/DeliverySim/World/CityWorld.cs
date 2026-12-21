using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Порт world.gd: процедурный город 516×516 м. Координаты и размеры взяты из Godot-версии без изменений;
    /// построение идёт в игровом пространстве, а StaticBatcher переводит всё в оси сцены Unity.
    /// </summary>
    public sealed class CityWorld : MonoBehaviour
    {
        public static readonly Color Grass = GS.Hex("9ac47a");
        public static readonly Color RoadColor = GS.Hex("535f6c");
        public static readonly Color Sidewalk = GS.Hex("e9dfc7");
        public static readonly Color Cream = GS.Hex("fff0d1");
        public static readonly Color Teal = GS.Hex("39a9a6");
        public static readonly Color Orange = GS.Hex("f5a353");
        public static readonly Color Dark = GS.Hex("284653");

        public readonly List<CityPoint> PickupPoints = new List<CityPoint>();
        public readonly List<CityPoint> DeliveryPoints = new List<CityPoint>();
        public readonly Vector3 SpawnPosition = new Vector3(-23f, 0.15f, 4f);
        public readonly MapLayout Layout = new MapLayout();
        public Light Sun;

        readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();
        readonly Dictionary<Material, string> _materialKeys = new Dictionary<Material, string>();
        StaticBatcher _batcher;
        Transform _colliders;
        Transform _labels;
        bool _extensionWindows;
        readonly List<CityPoint> _extensionPickups = new List<CityPoint>();
        readonly List<CityPoint> _extensionDeliveries = new List<CityPoint>();

        GameObject _objective;
        Transform _objectiveRing;
        float _elapsed;

        static readonly Matrix4x4 Root = Matrix4x4.identity;

        public void Build()
        {
            _batcher = new StaticBatcher(transform);
            _colliders = new GameObject("Colliders").transform;
            _colliders.SetParent(transform, false);
            _labels = new GameObject("Labels").transform;
            _labels.SetParent(transform, false);
            MakeLighting();
            MakeGroundAndRoads();
            MakeCity();
            MakeExpandedCity();
            MakePark();
            MakeLargeParks();
            MakeStreetDetails();
            MakeDeliveryPoints();
            _batcher.Build();
            Layout.Pickups = PickupPoints;
            Layout.Deliveries = DeliveryPoints;
        }

        void Update()
        {
            _elapsed += Time.deltaTime;
            if (_objectiveRing != null)
            {
                _objectiveRing.localRotation = Quaternion.Euler(0f, -_elapsed * 0.8f * Mathf.Rad2Deg, 0f) * Quaternion.Euler(0f, 0f, 180f);
                Vector3 position = _objectiveRing.localPosition;
                position.y = 5.2f + Mathf.Sin(_elapsed * 2f) * 0.18f;
                _objectiveRing.localPosition = position;
            }
        }

        // --- Цель заказа ---------------------------------------------------------

        public void SetObjective(Vector3 position, string title, Color color)
        {
            ClearObjective();
            _objective = new GameObject("CurrentDeliveryObjective");
            _objective.transform.SetParent(transform, false);
            _objective.transform.position = GS.U(position);
            Material beam = Mats.Unlit(GS.WithAlpha(color, 0.16f), true, true);
            Part(_objective.transform, MeshKit.Cylinder(0.5f, 0.5f, 16f, 12), beam, new Vector3(0f, 8f, 0f), Quaternion.identity, Vector3.one, false);
            Material marker = Mats.Unlit(color);
            var ring = new GameObject("Pointer");
            ring.transform.SetParent(_objective.transform, false);
            ring.transform.localPosition = new Vector3(0f, 5.2f, 0f);
            _objectiveRing = ring.transform;
            Part(ring.transform, MeshKit.Cylinder(0f, 0.8f, 1f, 4), marker, Vector3.zero, Quaternion.identity, Vector3.one, false);
            Part(_objective.transform, MeshKit.Torus(0.9f, 1.08f, 16, 8), marker, new Vector3(0f, 0.1f, 0f), Quaternion.identity, Vector3.one, false);
            WorldLabel.Create(_objective.transform, title, GS.U(position + new Vector3(0f, 6.5f, 0f)), Quaternion.identity, 0.018f * 52f, color, Dark, true, 0f);
        }

        public void ClearObjective()
        {
            if (_objective != null)
            {
                Destroy(_objective);
            }
            _objective = null;
            _objectiveRing = null;
        }

        static void Part(Transform parent, Mesh mesh, Material material, Vector3 localPosition, Quaternion localRotation, Vector3 scale, bool shadows)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // --- Свет ------------------------------------------------------------------

        void MakeLighting()
        {
            var sunObject = new GameObject("AfternoonSun");
            sunObject.transform.SetParent(transform, false);
            sunObject.transform.rotation = GS.Euler(-48f * Mathf.Deg2Rad, -35f * Mathf.Deg2Rad, 0f);
            Sun = sunObject.AddComponent<Light>();
            Sun.type = LightType.Directional;
            Sun.color = GS.Hex("fff0d2");
            Sun.intensity = 1.05f;
            Sun.shadows = LightShadows.Soft;
            Sun.shadowStrength = 0.75f;
            RenderSettings.sun = Sun;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = GS.Hex("c7ddeb") * 0.85f;
            RenderSettings.ambientEquatorColor = GS.Hex("e1ecda") * 0.7f;
            RenderSettings.ambientGroundColor = GS.Hex("79986b") * 0.55f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = GS.Hex("e1ecda");
            RenderSettings.fogStartDistance = 150f;
            RenderSettings.fogEndDistance = 260f;
            QualitySettings.shadowDistance = 110f;
            if (RenderSettings.skybox != null && RenderSettings.skybox.shader != null && RenderSettings.skybox.shader.name == "Skybox/Procedural")
            {
                var sky = new Material(RenderSettings.skybox);
                sky.SetColor("_SkyTint", GS.Hex("78c5e9"));
                sky.SetColor("_GroundColor", GS.Hex("79986b"));
                sky.SetFloat("_AtmosphereThickness", 0.8f);
                sky.SetFloat("_Exposure", 1.15f);
                sky.SetFloat("_SunSize", 0.03f);
                RenderSettings.skybox = sky;
            }
        }

        // --- Материалы и примитивы (порт _material/_box/_rounded_box/_cylinder/_sphere) ---

        Material M(string key, Color color)
        {
            Material material;
            if (_materials.TryGetValue(key, out material))
            {
                return material;
            }
            material = Mats.NewLit(color);
            _materials[key] = material;
            _materialKeys[material] = key;
            return material;
        }

        static Rect Footprint(Matrix4x4 m, Vector3 dimensions)
        {
            Vector3 half = dimensions * 0.5f;
            float ex = Mathf.Abs(m.m00) * half.x + Mathf.Abs(m.m01) * half.y + Mathf.Abs(m.m02) * half.z;
            float ez = Mathf.Abs(m.m20) * half.x + Mathf.Abs(m.m21) * half.y + Mathf.Abs(m.m22) * half.z;
            Vector3 origin = m.GetColumn(3);
            return new Rect(origin.x - ex, origin.z - ez, ex * 2f, ez * 2f);
        }

        static Matrix4x4 At(Matrix4x4 parent, Vector3 location, Vector3 euler)
        {
            return parent * GS.GameTRS(location, euler, Vector3.one);
        }

        void Box(Matrix4x4 parent, Vector3 location, Vector3 dimensions, Material material, bool solid = false, float radius = -1f, Vector3 euler = default(Vector3), bool shadows = true)
        {
            Matrix4x4 placed = At(parent, location, Vector3.zero);
            Rect footprint = Footprint(placed, dimensions);
            string key;
            _materialKeys.TryGetValue(material, out key);
            if (key == "road")
            {
                Layout.Roads.Add(footprint);
            }
            else if (key == "sidewalk" || key == "park_path" || key == "door_path" || key == "forecourt")
            {
                Layout.Paths.Add(footprint);
            }
            if (solid && dimensions.y > 1f)
            {
                Layout.Obstacles.Add(footprint);
            }
            if (solid)
            {
                AddCollider(placed.GetColumn(3), dimensions, Layers.World);
            }
            Matrix4x4 rotated = At(parent, location, euler);
            bool rounded = radius >= 0.1f && Mathf.Min(dimensions.x, Mathf.Min(dimensions.y, dimensions.z)) >= 0.6f;
            if (rounded)
            {
                _batcher.Add(MeshKit.RoundedBox(dimensions, radius, 2), material, rotated, shadows);
            }
            else
            {
                _batcher.Add(MeshKit.UnitBox(), material, rotated * Matrix4x4.Scale(dimensions), shadows);
            }
        }

        void RBox(Matrix4x4 parent, Vector3 location, Vector3 dimensions, Material material, float radius = 0.1f, bool solid = false, Vector3 euler = default(Vector3), bool shadows = true)
        {
            Box(parent, location, dimensions, material, solid, radius, euler, shadows);
        }

        void Cyl(Matrix4x4 parent, Vector3 location, float top, float bottom, float height, Material material, int segments = 8, Vector3 euler = default(Vector3))
        {
            _batcher.Add(MeshKit.Cylinder(top, bottom, height, segments), material, At(parent, location, euler));
        }

        void Sphere(Matrix4x4 parent, Vector3 location, Vector3 dimensions, Material material)
        {
            _batcher.Add(MeshKit.Sphere(), material, At(parent, location, Vector3.zero) * Matrix4x4.Scale(dimensions));
        }

        void Torus(Vector3 location, float inner, float outer, int rings, int segments, Material material)
        {
            _batcher.Add(MeshKit.Torus(inner, outer, rings, segments), material, Matrix4x4.Translate(location), false);
        }

        void AddCollider(Vector3 center, Vector3 size, int layer)
        {
            var go = new GameObject("Collider");
            go.layer = layer;
            go.isStatic = true;
            go.transform.SetParent(_colliders, false);
            go.transform.position = GS.U(center);
            go.AddComponent<BoxCollider>().size = size;
        }

        void StaticBox(Vector3 location, Vector3 dimensions)
        {
            Layout.Obstacles.Add(Footprint(Matrix4x4.Translate(location), dimensions));
            AddCollider(location, dimensions, Layers.World);
        }

        void Label(Matrix4x4 parent, string title, Vector3 location, float pixelSize, Color color, int fontSize, float visibility = 0f)
        {
            Vector3 world = At(parent, location, Vector3.zero).GetColumn(3);
            WorldLabel.Create(_labels, title, GS.U(world), Quaternion.identity, pixelSize * fontSize, color, Dark, true, visibility);
        }

        void FacadeLabel(Matrix4x4 parent, string title, Vector3 location, float pixelSize, Color color, int fontSize)
        {
            Matrix4x4 placed = At(parent, location, new Vector3(0f, Mathf.PI, 0f));
            Quaternion rotation = GS.U(placed.rotation);
            WorldLabel.Create(_labels, title, GS.U((Vector3)placed.GetColumn(3)), rotation, pixelSize * fontSize, color, Dark, false, 120f);
        }

        // --- Земля, дороги, ограждение ---------------------------------------------------

        void MakeGroundAndRoads()
        {
            Material grass = M("grass", Grass);
            _batcher.Add(MeshKit.UnitBox(), grass, Matrix4x4.TRS(new Vector3(0f, -0.3f, 0f), Quaternion.identity, new Vector3(CityLayout.SIZE, 0.6f, CityLayout.SIZE)));
            AddCollider(new Vector3(0f, -0.3f, 0f), new Vector3(CityLayout.SIZE, 0.6f, CityLayout.SIZE), Layers.Ground);
            Material pavement = M("sidewalk", Sidewalk);
            Material asphalt = M("road", RoadColor);
            Material markings = M("road_markings", Cream);
            // Двадцать исходных зданий остаются; периметр улиц на ±84 м, чтобы не пересекать старые дома.
            foreach (float axis in CityLayout.RoadAxes)
            {
                foreach (bool vertical in new[] { true, false })
                {
                    foreach (Vector2 segment in RoadSegments(axis, vertical))
                    {
                        float length = segment.y - segment.x;
                        float midpoint = (segment.x + segment.y) * 0.5f;
                        Vector3 location = vertical ? new Vector3(axis, 0.013f, midpoint) : new Vector3(midpoint, 0.013f, axis);
                        Vector3 size = vertical ? new Vector3(14f, 0.025f, length) : new Vector3(length, 0.025f, 14f);
                        Box(Root, location, size, pavement, false, -1f, default(Vector3), false);
                    }
                }
            }
            foreach (float axis in CityLayout.RoadAxes)
            {
                foreach (bool vertical in new[] { true, false })
                {
                    foreach (Vector2 segment in RoadSegments(axis, vertical))
                    {
                        float length = segment.y - segment.x;
                        float midpoint = (segment.x + segment.y) * 0.5f;
                        Vector3 location = vertical ? new Vector3(axis, 0.035f, midpoint) : new Vector3(midpoint, 0.037f, axis);
                        Vector3 size = vertical ? new Vector3(9f, 0.03f, length) : new Vector3(length, 0.03f, 9f);
                        Box(Root, location, size, asphalt, false, -1f, default(Vector3), false);
                        for (int dash = -31; dash < 32; dash++)
                        {
                            float along = dash * 8f;
                            if (along < segment.x + 2f || along > segment.y - 2f || AtJunction(along))
                            {
                                continue;
                            }
                            location = vertical ? new Vector3(axis, 0.066f, along) : new Vector3(along, 0.068f, axis);
                            size = vertical ? new Vector3(0.16f, 0.025f, 3.2f) : new Vector3(3.2f, 0.025f, 0.16f);
                            Box(Root, location, size, markings, false, -1f, default(Vector3), false);
                        }
                    }
                }
            }
            foreach (float jx in CityLayout.RoadAxes)
            {
                foreach (float jz in CityLayout.RoadAxes)
                {
                    if (!IsRoad(new Vector2(jx, jz)))
                    {
                        continue;
                    }
                    for (int stripe = 0; stripe < 5; stripe++)
                    {
                        float sx = jx - 3.4f + stripe * 1.7f;
                        if (IsRoad(new Vector2(sx, jz + 7.5f)))
                        {
                            Box(Root, new Vector3(sx, 0.075f, jz + 7.5f), new Vector3(0.75f, 0.025f, 2.2f), markings, false, -1f, default(Vector3), false);
                        }
                    }
                }
            }
            Material hedge = M("boundary_hedge", GS.Hex("5b945d"));
            foreach (int axisIndex in new[] { 0, 1 })
            {
                foreach (float sign in new[] { -1f, 1f })
                {
                    Vector3 location = axisIndex == 0 ? new Vector3(sign * 257.1f, 0.8f, 0f) : new Vector3(0f, 0.8f, sign * 257.1f);
                    Vector3 dimensions = axisIndex == 0 ? new Vector3(1.6f, 1.6f, CityLayout.SIZE) : new Vector3(CityLayout.SIZE, 1.6f, 1.6f);
                    RBox(Root, location, dimensions, hedge, 0.45f);
                    Vector3 wall = axisIndex == 0 ? new Vector3(1.6f, 7f, CityLayout.SIZE) : new Vector3(CityLayout.SIZE, 7f, 1.6f);
                    StaticBox(location + new Vector3(0f, 2.7f, 0f), wall);
                }
            }
        }

        static List<Vector2> RoadSegments(float axis, bool vertical)
        {
            var result = new List<Vector2> { new Vector2(-256.5f, 256.5f) };
            // Внутренние улицы заканчиваются у периметра больших парков.
            foreach (Rect gap in new[] { new Rect(-240, -240, 156, 156), new Rect(84, 120, 156, 120) })
            {
                float acrossMin = vertical ? gap.xMin : gap.yMin;
                float acrossMax = vertical ? gap.xMax : gap.yMax;
                if (axis <= acrossMin || axis >= acrossMax)
                {
                    continue;
                }
                float gapMin = vertical ? gap.yMin : gap.xMin;
                float gapMax = vertical ? gap.yMax : gap.xMax;
                var next = new List<Vector2>();
                foreach (Vector2 segment in result)
                {
                    if (gapMax <= segment.x || gapMin >= segment.y)
                    {
                        next.Add(segment);
                        continue;
                    }
                    if (gapMin > segment.x)
                    {
                        next.Add(new Vector2(segment.x, gapMin));
                    }
                    if (gapMax < segment.y)
                    {
                        next.Add(new Vector2(gapMax, segment.y));
                    }
                }
                result = next;
            }
            return result;
        }

        static bool AtJunction(float along)
        {
            foreach (float axis in CityLayout.RoadAxes)
            {
                if (Mathf.Abs(along - axis) < 7f)
                {
                    return true;
                }
            }
            return false;
        }

        bool IsRoad(Vector2 flat)
        {
            foreach (Rect rect in Layout.Roads)
            {
                if (rect.HasPoint(flat))
                {
                    return true;
                }
            }
            return false;
        }

        // --- Расширенный город ------------------------------------------------------------

        void MakeExpandedCity()
        {
            _extensionWindows = true;
            foreach (BuildingDef definition in CityLayout.ExtensionBuildings())
            {
                Vector3 location = definition.Position;
                Vector3 dimensions = definition.Size;
                string kind = definition.Kind;
                string name = definition.Name;
                if (kind == "house")
                {
                    House(name, location, definition.Color);
                }
                else if (kind == "shop")
                {
                    Shop(name, location, dimensions, definition.Color, definition.Sign, definition.District != "industrial" ? Teal : Orange);
                }
                else
                {
                    Matrix4x4 building = BuildingNode(name, location, dimensions, definition.Color, false, kind == "warehouse");
                    if (kind == "warehouse")
                    {
                        RollerDoor(building, new Vector3(-3.8f, 2.05f, -dimensions.z * 0.5f - 0.03f), 9f, 4f);
                        Door(building, new Vector3(8f, 0f, -dimensions.z * 0.5f - 0.03f), true);
                        FacadeLabel(building, name, new Vector3(0f, dimensions.y - 1.6f, -dimensions.z * 0.5f - 0.4f), 0.010f, Cream, 42);
                        foreach (float px in new[] { -10f, -8.5f })
                        {
                            Parcel(location + new Vector3(px, 0f, -dimensions.z * 0.5f - 2.3f));
                        }
                        RBox(building, new Vector3(dimensions.x * 0.35f, dimensions.y + 0.7f, 0f), new Vector3(2.3f, 1.4f, 3.5f), M("warehouse_ac", GS.Hex("8d9da5")), 0.12f);
                    }
                    else if (kind == "apartment")
                    {
                        int floorsLimit = Mathf.Min(4, Mathf.Max(2, (int)(dimensions.y / 4f)));
                        for (int balconyFloor = 1; balconyFloor < floorsLimit; balconyFloor++)
                        {
                            foreach (float side in new[] { -1f, 1f })
                            {
                                Balcony(building, new Vector3(side * 7.5f, 3.9f + (balconyFloor - 1) * 3.8f, -dimensions.z * 0.5f - 0.3f));
                            }
                        }
                        string[] slices = definition.Id.Split('_');
                        FacadeLabel(building, "№ " + (slices.Length > 1 ? slices[1] : ""), new Vector3(3.5f, 2f, -dimensions.z * 0.5f - 0.3f), 0.010f, Cream, 42);
                        Bin(location + new Vector3(dimensions.x * 0.5f - 1.5f, 0f, -dimensions.z * 0.5f - 1.3f), true);
                    }
                    else if (kind == "office")
                    {
                        OfficeCrown(building, dimensions, name);
                    }
                    else
                    {
                        FacadeLabel(building, name, new Vector3(0f, dimensions.y - 1.3f, -dimensions.z * 0.5f - 0.35f), 0.010f, Dark, 42);
                        foreach (float postX in new[] { -dimensions.x * 0.40f, dimensions.x * 0.40f })
                        {
                            RBox(building, new Vector3(postX, 2.2f, -dimensions.z * 0.5f - 0.12f), new Vector3(0.5f, 4.2f, 0.5f), M("civic_columns", Cream), 0.12f);
                        }
                    }
                }
                // Контуры и районы зданий берутся из построенной геометрии.
                if (Layout.Buildings.Count > 0)
                {
                    MapBuilding last = Layout.Buildings[Layout.Buildings.Count - 1];
                    last.Id = definition.Id;
                    last.Kind = kind;
                    last.District = definition.District;
                    last.Height = dimensions.y;
                }
                float front = -dimensions.z * 0.5f - 3f;
                Vector3 point = location + new Vector3(0f, 0f, front);
                float connection = NearestRoadAxis(point.z);
                float pathLength = Mathf.Abs(point.z - connection);
                if (pathLength > 0.01f)
                {
                    Box(Root, new Vector3(point.x, 0.025f, (point.z + connection) * 0.5f), new Vector3(2.8f, 0.03f, pathLength), M("door_path", GS.Hex("d9caae")), false, -1f, default(Vector3), false);
                }
                Box(Root, location + new Vector3(0f, 0.025f, -dimensions.z * 0.5f - 1.8f), new Vector3(Mathf.Min(18f, dimensions.x), 0.03f, 3.6f), M("forecourt", GS.Hex("ead4ac")), false, -1f, default(Vector3), false);
                if (definition.Pickup)
                {
                    Vector3 pickup = point + new Vector3(definition.Delivery ? -4f : 0f, 0f, 0f);
                    _extensionPickups.Add(new CityPoint { Id = "pickup_" + definition.Id, Name = name, Position = pickup, DistrictId = definition.District });
                }
                if (definition.Delivery)
                {
                    Vector3 delivery = point + new Vector3(definition.Pickup ? 4f : 0f, 0f, 0f);
                    string deliveryName = kind == "house" ? "Дом на Садовой " + name.Replace("House ", "") : name;
                    _extensionDeliveries.Add(new CityPoint { Id = "delivery_" + definition.Id, Name = deliveryName, Position = delivery, DistrictId = definition.District });
                }
            }
            _extensionWindows = false;
            MakeDistrictForecourts();
            MakeExtendedStreetDetails();
        }

        void OfficeCrown(Matrix4x4 building, Vector3 dimensions, string title)
        {
            Material trim = M("office_trim", GS.Hex("536d7a"));
            int bands = Mathf.Min(8, Mathf.Max(2, (int)(dimensions.y / 4f)));
            for (int band = 1; band < bands; band++)
            {
                float y = band * dimensions.y / bands;
                RBox(building, new Vector3(0f, y, -dimensions.z * 0.5f - 0.05f), new Vector3(dimensions.x + 0.18f, 0.18f, 0.25f), trim, 0.04f);
                RBox(building, new Vector3(0f, y, dimensions.z * 0.5f + 0.05f), new Vector3(dimensions.x + 0.18f, 0.18f, 0.25f), trim, 0.04f);
            }
            RBox(building, new Vector3(0f, 3.6f, -dimensions.z * 0.5f - 1.2f), new Vector3(6.5f, 0.25f, 2.9f), M("office_canopy", Teal), 0.11f, false, default(Vector3), false);
            FacadeLabel(building, title, new Vector3(0f, dimensions.y - 1.8f, -dimensions.z * 0.5f - 0.35f), 0.014f, Dark, 48);
            RBox(building, new Vector3(0f, dimensions.y + 0.9f, 0f), new Vector3(dimensions.x * 0.45f, 1.5f, dimensions.z * 0.4f), M("office_roof", GS.Hex("788e99")), 0.18f);
            Cyl(building, new Vector3(0f, dimensions.y + 3.8f, 0f), 0.07f, 0.1f, 5f, M("metal", Dark), 12);
            foreach (float postX in new[] { -2.7f, 2.7f })
            {
                Cyl(building, new Vector3(postX, 1.7f, -dimensions.z * 0.5f - 2.2f), 0.07f, 0.08f, 3.4f, M("metal", Dark), 12);
            }
        }

        void ExtensionWindow(Matrix4x4 parent, Vector3 location, float width, float height, float yaw, int variation)
        {
            // На фасадах новых районов меньше деталей; исходные подробные окна остаются.
            Matrix4x4 window = At(parent, location, new Vector3(0f, yaw, 0f));
            Box(window, new Vector3(0f, 0f, -0.08f), new Vector3(width + 0.26f, height + 0.26f, 0.18f), M("window_frame", Cream));
            Box(window, new Vector3(0f, 0f, -0.19f), new Vector3(width, height, 0.045f), variation != 4 ? M("district_glass_False", GS.Hex("7baebe")) : M("district_glass_True", GS.Hex("dbcda9")));
            Box(window, new Vector3(0f, 0f, -0.23f), new Vector3(0.07f, height, 0.035f), M("window_frame", Cream));
        }

        static float NearestRoadAxis(float value)
        {
            float nearest = 0f;
            float best = float.PositiveInfinity;
            foreach (float axis in CityLayout.RoadAxes)
            {
                if (Mathf.Abs(value - axis) < best)
                {
                    nearest = axis;
                    best = Mathf.Abs(value - axis);
                }
            }
            return nearest;
        }

        void AddPointDistrict(CityPoint point)
        {
            if (string.IsNullOrEmpty(point.DistrictId))
            {
                point.DistrictId = CityLayout.DistrictId(point.Position);
            }
            point.DistrictName = CityLayout.DistrictName(point.Position);
        }

        void MakeDistrictForecourts()
        {
            ParkingLot(new Vector3(-180, 0, -20), new Vector2(28, 26), 3);
            ParkingLot(new Vector3(140, 0, -180), new Vector2(28, 26), 2);
            ParkingLot(new Vector3(220, 0, -140), new Vector2(28, 26), 1);
            ParkingLot(new Vector3(220, 0, -60), new Vector2(26, 26), 2);
            Plaza(new Vector3(20, 0, -180), new Vector2(28, 28), true);
            Plaza(new Vector3(-20, 0, -140), new Vector2(28, 28), false);
            Plaza(new Vector3(140, 0, -20), new Vector2(28, 28), false);
            Plaza(new Vector3(180, 0, 20), new Vector2(28, 28), true);
            foreach (Vector3 courtyard in new[] { new Vector3(-20, 0, 140), new Vector3(-180, 0, 180), new Vector3(-60, 0, 180), new Vector3(-220, 0, 220), new Vector3(-102, 0, 220) })
            {
                Plaza(courtyard, new Vector2(24, 22), false);
                Tree(courtyard + new Vector3(-8, 0, 5), 1.15f, 0);
                Tree(courtyard + new Vector3(8, 0, 5), 1.05f, 1);
            }
            foreach (Vector3 yard in new[] { new Vector3(140, 0, -180), new Vector3(220, 0, -140), new Vector3(102, 0, -102) })
            {
                for (int index = 0; index < 2; index++)
                {
                    Vector3 container = yard + new Vector3(-7f + index * 14f, 1.5f, 5f);
                    RBox(Root, container, new Vector3(5.5f, 3f, 10f), M("container_" + index, index == 0 ? Teal : GS.Hex("b27a5c")), 0.13f, true);
                    for (int rib = 0; rib < 7; rib++)
                    {
                        Box(Root, container + new Vector3(-2.4f + rib * 0.8f, 0f, -5.02f), new Vector3(0.07f, 2.8f, 0.045f), M("container_ribs", GS.Hex("d2c6b3")));
                    }
                }
            }
            Label(Root, "ДЕЛОВОЙ ЦЕНТР", new Vector3(-180, 3, -84), 0.016f, Dark, 56);
            Label(Root, "СЕВЕРНЫЙ РАЙОН", new Vector3(-20, 3, -240), 0.016f, Dark, 56);
            Label(Root, "ЛОГИСТИЧЕСКИЙ РАЙОН", new Vector3(180, 3, -240), 0.016f, Dark, 56);
            Label(Root, "ЖИЛЫЕ КВАРТАЛЫ", new Vector3(-100, 3, 84), 0.016f, Dark, 56);
        }

        void ParkingLot(Vector3 location, Vector2 dimensions, int carCount)
        {
            Box(Root, location + new Vector3(0f, 0.035f, 0f), new Vector3(dimensions.x, 0.035f, dimensions.y), M("parking_asphalt", GS.Hex("69747a")), false, -1f, default(Vector3), false);
            for (int bay = 0; bay < 6; bay++)
            {
                Box(Root, location + new Vector3(-12f + bay * 4.8f, 0.07f, -4f), new Vector3(0.12f, 0.025f, 8f), M("parking_lines", Cream), false, -1f, default(Vector3), false);
            }
            for (int index = 0; index < carCount; index++)
            {
                ParkedVan(location + new Vector3(-8f + index * 7f, 0f, -4f), index);
            }
            Lamp(location + new Vector3(12, 0, 10));
            Bin(location + new Vector3(-12, 0, 10), true);
        }

        void ParkedVan(Vector3 location, int variation)
        {
            string[] colors = { "d3ad86", "84aeb7", "c8b9ca" };
            Material paint = M("parked_car_" + (variation % 3), GS.Hex(colors[variation % 3]));
            RBox(Root, location + new Vector3(0f, 0.9f, 0f), new Vector3(2.1f, 1.35f, 4.4f), paint, 0.27f, true);
            RBox(Root, location + new Vector3(0f, 1.8f, 0.2f), new Vector3(1.8f, 0.85f, 2.6f), paint, 0.22f);
            Box(Root, location + new Vector3(0f, 1.83f, -1.15f), new Vector3(1.6f, 0.59f, 0.05f), M("car_window", GS.Hex("6e99a8")));
            foreach (float side in new[] { -1f, 1f })
            {
                foreach (float axle in new[] { -1.35f, 1.35f })
                {
                    Cyl(Root, location + new Vector3(side * 1.05f, 0.48f, axle), 0.39f, 0.39f, 0.22f, M("car_tyre", Dark), 12, new Vector3(0f, 0f, Mathf.PI / 2f));
                }
                Box(Root, location + new Vector3(side * 0.66f, 0.97f, -2.23f), new Vector3(0.43f, 0.25f, 0.06f), M("car_light", Cream));
            }
        }

        void Plaza(Vector3 location, Vector2 dimensions, bool fountain)
        {
            Box(Root, location + new Vector3(0f, 0.025f, 0f), new Vector3(dimensions.x, 0.03f, dimensions.y), M("forecourt", GS.Hex("ead4ac")), false, -1f, default(Vector3), false);
            foreach (float side in new[] { -1f, 1f })
            {
                Bench(location + new Vector3(side * 8f, 0f, 4f), -side * Mathf.PI / 2f);
                Planter(location + new Vector3(side * 10f, 0f, -8f), 0.9f, true);
            }
            if (fountain)
            {
                SmallFountain(location, 3.6f);
            }
            else
            {
                Cyl(Root, location + new Vector3(0f, 0.1f, 0f), 2.8f, 2.8f, 0.12f, M("plaza_circle", Cream), 16);
            }
        }

        void SmallFountain(Vector3 location, float radius)
        {
            Layout.Fountains.Add(new KeyValuePair<Vector3, float>(location, radius));
            Cyl(Root, location + new Vector3(0f, 0.12f, 0f), radius, radius, 0.18f, M("fountain_rim", Cream), 20);
            Cyl(Root, location + new Vector3(0f, 0.23f, 0f), radius - 0.4f, radius - 0.4f, 0.06f, M("water", GS.Hex("69bdca")), 20);
            Cyl(Root, location + new Vector3(0f, 0.7f, 0f), 0.75f, 1f, 1f, M("fountain_stone", GS.Hex("cdd5ce")), 12);
            Cyl(Root, location + new Vector3(0f, 1.22f, 0f), 1.6f, 1f, 0.22f, M("fountain_stone", GS.Hex("cdd5ce")), 16);
        }

        void MakeLargeParks()
        {
            Material path = M("park_path", GS.Hex("dfcfaa"));
            Box(Root, new Vector3(-160, 0.025f, -160), new Vector3(146, 0.03f, 5), path, false, -1f, default(Vector3), false);
            Box(Root, new Vector3(-160, 0.026f, -160), new Vector3(5, 0.03f, 146), path, false, -1f, default(Vector3), false);
            Box(Root, new Vector3(-160, 0.027f, -222), new Vector3(146, 0.03f, 4), path, false, -1f, default(Vector3), false);
            Box(Root, new Vector3(-222, 0.028f, -160), new Vector3(4, 0.03f, 146), path, false, -1f, default(Vector3), false);
            Box(Root, new Vector3(160, 0.025f, 180), new Vector3(146, 0.03f, 5), path, false, -1f, default(Vector3), false);
            Box(Root, new Vector3(160, 0.026f, 180), new Vector3(5, 0.03f, 106), path, false, -1f, default(Vector3), false);
            Box(Root, new Vector3(160, 0.027f, 130), new Vector3(146, 0.03f, 4), path, false, -1f, default(Vector3), false);
            SmallFountain(new Vector3(-160, 0, -160), 6f);
            SmallFountain(new Vector3(160, 0, 180), 5f);
            foreach (Vector3 location in new[] { new Vector3(-160, 0, -160), new Vector3(160, 0, 180) })
            {
                foreach (Vector3 corner in new[] { new Vector3(-12, 0, -8), new Vector3(12, 0, -8), new Vector3(-12, 0, 8), new Vector3(12, 0, 8) })
                {
                    Bench(location + corner, corner.z < 0f ? 0f : Mathf.PI);
                    Bin(location + corner + new Vector3(2, 0, 0), true);
                }
            }
            // Ряды деревьев — декорация без коллайдеров.
            for (int row = 0; row < 5; row++)
            {
                for (int column = 0; column < 5; column++)
                {
                    Vector3 location = new Vector3(-224f + column * 31f, 0f, -220f + row * 30f);
                    if (Mathf.Abs(location.x + 160f) < 11f || Mathf.Abs(location.z + 160f) < 11f)
                    {
                        continue;
                    }
                    if (location.x > -115f && location.z < -210f)
                    {
                        continue;
                    }
                    Tree(location, 1f + ((column + row) % 3) * 0.12f, (column + row) % 2);
                }
            }
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 5; column++)
                {
                    Vector3 location = new Vector3(96f + column * 31f, 0f, 146f + row * 35f);
                    if (Mathf.Abs(location.x - 160f) < 12f || Mathf.Abs(location.z - 180f) < 11f || (column == 0 && row == 0))
                    {
                        continue;
                    }
                    Tree(location, 1.05f + (column % 3) * 0.1f, (column + row) % 2);
                }
            }
            MakeParkTreeClusters();
            Label(Root, "ГОРОДСКОЙ ПАРК", new Vector3(-160, 3, -87), 0.018f, Dark, 54);
            Label(Root, "ПАРК «ЛЕСНОЙ»", new Vector3(160, 3, 127), 0.018f, Dark, 54);
            Box(Root, new Vector3(210, 0.04f, 146), new Vector3(24, 0.03f, 15), M("court", GS.Hex("afbfaa")), false, -1f, default(Vector3), false);
            Material courtLines = M("court_lines", Cream);
            foreach (float side in new[] { -1f, 1f })
            {
                Box(Root, new Vector3(210f + side * 10f, 0.07f, 146f), new Vector3(0.12f, 0.025f, 13f), courtLines, false, -1f, default(Vector3), false);
                Box(Root, new Vector3(210f, 0.07f, 146f + side * 6.5f), new Vector3(20f, 0.025f, 0.12f), courtLines, false, -1f, default(Vector3), false);
            }
            Box(Root, new Vector3(210, 0.07f, 146), new Vector3(0.12f, 0.025f, 13f), courtLines, false, -1f, default(Vector3), false);
        }

        void MakeParkTreeClusters()
        {
            float[][] north =
            {
                new float[] { -211, -208 }, new float[] { -197, -208 }, new float[] { -183, -208 }, new float[] { -147, -208 }, new float[] { -133, -208 }, new float[] { -119, -208 }, new float[] { -105, -208 },
                new float[] { -211, -194 }, new float[] { -197, -194 }, new float[] { -183, -194 }, new float[] { -147, -194 }, new float[] { -119, -194 }, new float[] { -105, -194 },
                new float[] { -211, -180 }, new float[] { -197, -180 }, new float[] { -183, -180 }, new float[] { -147, -180 }, new float[] { -133, -180 }, new float[] { -119, -180 }, new float[] { -105, -180 },
                new float[] { -211, -144 }, new float[] { -197, -144 }, new float[] { -183, -144 }, new float[] { -133, -144 }, new float[] { -119, -144 }, new float[] { -105, -144 },
                new float[] { -211, -130 }, new float[] { -183, -130 }, new float[] { -147, -130 }, new float[] { -119, -130 }, new float[] { -105, -130 },
                new float[] { -197, -116 }, new float[] { -183, -116 }, new float[] { -147, -116 }, new float[] { -133, -116 }, new float[] { -119, -116 }, new float[] { -105, -116 },
                new float[] { -183, -102 }, new float[] { -147, -102 }, new float[] { -119, -102 }, new float[] { -105, -102 },
            };
            float[][] south =
            {
                new float[] { 124, 140 }, new float[] { 138, 140 }, new float[] { 180, 140 },
                new float[] { 96, 154 }, new float[] { 110, 154 }, new float[] { 124, 154 }, new float[] { 138, 154 }, new float[] { 180, 154 },
                new float[] { 96, 166 }, new float[] { 110, 166 }, new float[] { 124, 166 }, new float[] { 138, 166 }, new float[] { 180, 166 }, new float[] { 194, 166 }, new float[] { 208, 166 }, new float[] { 222, 166 },
                new float[] { 96, 196 }, new float[] { 110, 196 }, new float[] { 124, 196 }, new float[] { 138, 196 }, new float[] { 180, 196 }, new float[] { 194, 196 }, new float[] { 208, 196 }, new float[] { 222, 196 },
                new float[] { 96, 208 }, new float[] { 110, 208 }, new float[] { 124, 208 }, new float[] { 138, 208 }, new float[] { 180, 208 }, new float[] { 194, 208 }, new float[] { 208, 208 }, new float[] { 222, 208 },
                new float[] { 96, 222 }, new float[] { 110, 222 }, new float[] { 124, 222 }, new float[] { 138, 222 }, new float[] { 180, 222 }, new float[] { 194, 222 }, new float[] { 208, 222 }, new float[] { 222, 222 },
            };
            for (int index = 0; index < north.Length; index++)
            {
                Tree(new Vector3(north[index][0], 0f, north[index][1]), 0.90f + (index % 4) * 0.09f, index % 2);
            }
            for (int index = 0; index < south.Length; index++)
            {
                Tree(new Vector3(south[index][0], 0f, south[index][1]), 0.92f + (index % 4) * 0.08f, (index + 1) % 2);
            }
        }

        void MakeExtendedStreetDetails()
        {
            foreach (float axis in CityLayout.RoadAxes)
            {
                foreach (float along in new[] { -220f, -180f, -140f, -102f, 102f, 140f, 180f, 220f })
                {
                    if (IsRoad(new Vector2(axis, along)))
                    {
                        Lamp(new Vector3(axis - 6f, 0f, along));
                        if ((int)Mathf.Abs(axis) % 80 == 0)
                        {
                            Tree(new Vector3(axis + 6f, 0f, along + 8f), 0.6f, 1);
                        }
                    }
                }
            }
            foreach (Vector3 sign in new[] { new Vector3(-84, 0, -6), new Vector3(-6, 0, -84), new Vector3(90, 0, -120), new Vector3(-6, 0, 84), new Vector3(-84, 0, -240), new Vector3(84, 0, 120) })
            {
                Cyl(Root, sign + new Vector3(0f, 1.4f, 0f), 0.075f, 0.075f, 2.8f, M("metal", Dark), 12);
                RBox(Root, sign + new Vector3(0f, 2.3f, 0f), new Vector3(2.5f, 0.7f, 0.13f), M("direction_sign", Teal), 0.08f);
            }
        }

        // --- Исходный центр города --------------------------------------------------------

        void MakeCity()
        {
            Matrix4x4 center = BuildingNode("Delivery Center", new Vector3(-23, 0, 23), new Vector3(25, 8, 18), Orange, false, true);
            RollerDoor(center, new Vector3(-5.7f, 2.05f, -9.03f), 8f, 4f);
            Door(center, new Vector3(7f, 0f, -9.03f), true);
            foreach (float wx in new[] { -8.6f, -2.9f, 2.9f, 8.6f })
            {
                Window(center, new Vector3(wx, 5.1f, -9.02f), 2.55f, 1.35f, 0f, false, 0);
            }
            RBox(center, new Vector3(0f, 6.85f, -9.18f), new Vector3(18f, 1.05f, 0.32f), M("center_sign", Dark), 0.12f);
            FacadeLabel(center, "DELIVERY CENTER", new Vector3(0f, 6.85f, -9.36f), 0.014f, Cream, 54);
            foreach (float pillarX in new[] { -11.8f, 11.8f })
            {
                RBox(center, new Vector3(pillarX, 3.2f, -9.06f), new Vector3(0.42f, 6.1f, 0.3f), M("warehouse_trim", Cream), 0.08f);
            }
            Box(Root, new Vector3(-23f, 0.025f, 10f), new Vector3(25f, 0.03f, 8f), M("forecourt", GS.Hex("ead4ac")), false, -1f, default(Vector3), false);
            Parcel(new Vector3(-32.5f, 0f, 11f));
            Parcel(new Vector3(-30.7f, 0f, 11.5f));
            Parcel(new Vector3(-32.5f, 0.9f, 11f));
            Planter(new Vector3(-12f, 0f, 12.1f), 0.8f, true);
            Bin(new Vector3(-34f, 0f, 18f), false);
            Matrix4x4 garage = BuildingNode("Garage", new Vector3(-66, 0, 23), new Vector3(22, 6.5f, 18), Teal, false, true);
            RollerDoor(garage, new Vector3(0f, 2.05f, -9.03f), 14f, 4f);
            foreach (float wx in new[] { -8.9f, 8.9f })
            {
                Window(garage, new Vector3(wx, 2.8f, -9.02f), 1.1f, 1.5f, 0f, false, 0);
            }
            RBox(garage, new Vector3(0f, 5.3f, -9.2f), new Vector3(8f, 0.95f, 0.35f), M("garage_sign", Dark), 0.12f);
            FacadeLabel(garage, "GARAGE", new Vector3(0f, 5.3f, -9.39f), 0.014f, Cream, 54);
            Bin(new Vector3(-76.2f, 0f, 12.8f), true);
            Label(Root, "Гараж — E: купить и выбрать транспорт", new Vector3(-66f, 2f, 8.5f), 0.009f, Dark, 40);

            Shop("Кофейня «Утро»", new Vector3(-66, 0, -21), new Vector3(21, 8, 17), GS.Hex("edb579"), "COFFEE", Teal);
            Shop("Пекарня «Крошка»", new Vector3(-22, 0, -22), new Vector3(25, 9, 17), GS.Hex("df916c"), "BAKERY", GS.Hex("f7d071"));
            Shop("Городской маркет", new Vector3(22, 0, -21), new Vector3(25, 8, 18), GS.Hex("79b7ad"), "MARKET", Orange);
            BuildingNode("City Offices", new Vector3(66, 0, -21), new Vector3(23, 20, 20), GS.Hex("a3bbc9"), false, false);
            Shop("Цветочная лавка", new Vector3(-72, 0, -66), new Vector3(12, 7, 15), GS.Hex("e1b7aa"), "FLOWERS", Teal);
            Shop("Аптека", new Vector3(-54, 0, -66), new Vector3(12, 8, 15), GS.Hex("adc7a0"), "PHARMACY", GS.Hex("edcb70"));
            Shop("Книжный дом", new Vector3(-22, 0, -66), new Vector3(24, 12, 17), GS.Hex("d2b28d"), "BOOKS", GS.Hex("d77958"));
            BuildingNode("Design Studio", new Vector3(22, 0, -66), new Vector3(24, 15, 17), GS.Hex("8fc0bf"), false, false);
            Label(Root, "DOWNTOWN", new Vector3(-22f, 1.6f, -48f), 0.018f, Dark, 52);

            House("House 01", new Vector3(12, 0, 23), GS.Hex("f0c484"));
            House("House 02", new Vector3(29, 0, 23), GS.Hex("b3c6a1"));
            House("House 03", new Vector3(55, 0, 23), GS.Hex("eab6a0"));
            House("House 04", new Vector3(74, 0, 23), GS.Hex("a5c5d0"));
            House("House 05", new Vector3(-66, 0, 65), GS.Hex("efbc83"));
            House("House 06", new Vector3(-28, 0, 65), GS.Hex("b2cbb5"));
            House("House 07", new Vector3(-12, 0, 65), GS.Hex("d9b4a0"));
            House("House 08", new Vector3(12, 0, 65), GS.Hex("efcd91"));
            House("House 09", new Vector3(29, 0, 65), GS.Hex("a9c7c1"));
            House("House 10", new Vector3(66, 0, 65), GS.Hex("e4b3a3"));
            Label(Root, "RESIDENTIAL AREA", new Vector3(22f, 1.6f, 48f), 0.017f, Dark, 50);
        }

        void MakePark()
        {
            Layout.Fountains.Add(new KeyValuePair<Vector3, float>(new Vector3(64f, 0f, -65f), 5.3f));
            Material sand = M("park_path", GS.Hex("dfcfaa"));
            Box(Root, new Vector3(65f, 0.025f, -65f), new Vector3(34f, 0.03f, 4f), sand, false, -1f, default(Vector3), false);
            Box(Root, new Vector3(64f, 0.026f, -65f), new Vector3(4f, 0.03f, 34f), sand, false, -1f, default(Vector3), false);
            Cyl(Root, new Vector3(64f, 0.04f, -65f), 5.3f, 5.3f, 0.05f, M("fountain_rim", Cream), 16);
            Cyl(Root, new Vector3(64f, 0.09f, -65f), 4.5f, 4.5f, 0.06f, M("water", GS.Hex("69bdca")), 16);
            Cyl(Root, new Vector3(64f, 0.42f, -65f), 0.8f, 1.05f, 0.6f, M("fountain_stone", GS.Hex("cdd5ce")), 8);
            Cyl(Root, new Vector3(64f, 0.86f, -65f), 1.8f, 1f, 0.3f, M("fountain_stone", GS.Hex("cdd5ce")), 12);
            Cyl(Root, new Vector3(64f, 1.06f, -65f), 1.45f, 1.45f, 0.06f, M("water", GS.Hex("69bdca")), 12);
            foreach (Vector3 tree in new[] { new Vector3(51, 0, -77), new Vector3(58, 0, -79), new Vector3(73, 0, -77), new Vector3(79, 0, -71), new Vector3(52, 0, -54), new Vector3(58, 0, -51), new Vector3(75, 0, -53), new Vector3(79, 0, -60) })
            {
                Tree(tree, 0.9f, 0);
            }
            Bench(new Vector3(57, 0, -70), 0f);
            Bench(new Vector3(72, 0, -59), Mathf.PI);
            Bench(new Vector3(57, 0, -59), Mathf.PI / 2f);
            Label(Root, "CITY PARK", new Vector3(65f, 2.5f, -47f), 0.023f, Dark, 54);
            for (int flower = 0; flower < 12; flower++)
            {
                Vector3 position = new Vector3(49.5f + (flower % 3) * 0.55f, 0.45f, -57f + (flower / 3) * 0.55f);
                Cyl(Root, position, 0.23f, 0.15f, 0.18f, M("flowers_" + (flower % 2), flower % 2 == 0 ? GS.Hex("e7887e") : GS.Hex("f8cf69")), 5);
            }
        }

        void MakeStreetDetails()
        {
            foreach (float street in new[] { -40f, 0f, 40f })
            {
                foreach (float along in new[] { -79f, -54f, -13f, 16f, 55f, 79f })
                {
                    Tree(new Vector3(street + 6f, 0f, along), 0.58f, 1);
                }
                foreach (float along in new[] { -62f, -21f, 22f, 65f })
                {
                    Lamp(new Vector3(street - 6f, 0f, along));
                }
            }
            foreach (Vector3 sign in new[] { new Vector3(-6, 0, -8), new Vector3(34, 0, 32), new Vector3(-46, 0, 48) })
            {
                Cyl(Root, sign + new Vector3(0f, 1.3f, 0f), 0.065f, 0.065f, 2.6f, M("metal", Dark), 12);
                RBox(Root, sign + new Vector3(0f, 2.1f, 0f), new Vector3(1.65f, 0.65f, 0.1f), M("direction_sign", Teal), 0.045f);
            }
            Material lines = M("parking_lines", Cream);
            for (int bay = 0; bay < 5; bay++)
            {
                Box(Root, new Vector3(-77f + bay * 5f, 0.065f, 7.8f), new Vector3(0.13f, 0.025f, 4.5f), lines, false, -1f, default(Vector3), false);
            }
            Bench(new Vector3(-8.5f, 0f, 59f), Mathf.PI / 2f);
            Bench(new Vector3(48f, 0f, 68f), Mathf.PI / 2f);
            foreach (Vector3 bin in new[] { new Vector3(-7.8f, 0, -18), new Vector3(7.6f, 0, 21), new Vector3(48f, 0, -56), new Vector3(34, 0, 64) })
            {
                Bin(bin, true);
            }
            foreach (Vector3 house in new[] { new Vector3(12, 0, 23), new Vector3(29, 0, 23), new Vector3(55, 0, 23), new Vector3(74, 0, 23), new Vector3(-66, 0, 65), new Vector3(-28, 0, 65), new Vector3(-12, 0, 65), new Vector3(12, 0, 65), new Vector3(29, 0, 65), new Vector3(66, 0, 65) })
            {
                Box(Root, house + new Vector3(0f, 0.05f, -11f), new Vector3(2f, 0.06f, 8f), M("door_path", GS.Hex("d9caae")), false, -1f, default(Vector3), false);
                RBox(Root, house + new Vector3(4f, 0.4f, -10f), new Vector3(2f, 0.8f, 1f), M("hedge", GS.Hex("679966")), 0.32f);
            }
        }

        void MakeDeliveryPoints()
        {
            PickupPoints.Add(new CityPoint { Id = "warehouse", Name = "Delivery Center", Position = new Vector3(-23, 0, 10) });
            PickupPoints.Add(new CityPoint { Id = "coffee", Name = "Кофейня «Утро»", Position = new Vector3(-66, 0, -32) });
            PickupPoints.Add(new CityPoint { Id = "bakery", Name = "Пекарня «Крошка»", Position = new Vector3(-22, 0, -33) });
            PickupPoints.Add(new CityPoint { Id = "market", Name = "Городской маркет", Position = new Vector3(22, 0, -33) });
            string[][] deliveries =
            {
                new[] { "house_01", "Дом 1", "12", "10" }, new[] { "house_02", "Дом 2", "29", "10" }, new[] { "house_03", "Дом 3", "55", "10" },
                new[] { "house_04", "Дом 4", "74", "10" }, new[] { "house_05", "Дом 5", "-66", "53" }, new[] { "house_06", "Дом 6", "-28", "53" },
                new[] { "house_07", "Дом 7", "-12", "53" }, new[] { "house_08", "Дом 8", "12", "53" }, new[] { "house_09", "Дом 9", "29", "53" },
                new[] { "house_10", "Дом 10", "66", "53" }, new[] { "offices", "Городские офисы", "66", "-34" }, new[] { "studio", "Дизайн-студия", "22", "-78" },
            };
            foreach (string[] entry in deliveries)
            {
                DeliveryPoints.Add(new CityPoint
                {
                    Id = entry[0], Name = entry[1],
                    Position = new Vector3(float.Parse(entry[2], System.Globalization.CultureInfo.InvariantCulture), 0f, float.Parse(entry[3], System.Globalization.CultureInfo.InvariantCulture)),
                });
            }
            PickupPoints.AddRange(_extensionPickups);
            DeliveryPoints.AddRange(_extensionDeliveries);
            foreach (CityPoint point in PickupPoints)
            {
                AddPointDistrict(point);
                PointMarker(point.Position, point.Name, true);
            }
            foreach (CityPoint point in DeliveryPoints)
            {
                AddPointDistrict(point);
                PointMarker(point.Position, point.Name, false);
            }
        }

        // --- Здания --------------------------------------------------------------------------

        Matrix4x4 BuildingNode(string name, Vector3 location, Vector3 dimensions, Color color, bool pitchedRoof, bool plainFront)
        {
            Matrix4x4 building = Matrix4x4.Translate(location);
            Layout.Buildings.Add(new MapBuilding
            {
                Name = name,
                Rect = new Rect(location.x - dimensions.x * 0.5f, location.z - dimensions.z * 0.5f, dimensions.x, dimensions.z),
                Color = color,
                Height = dimensions.y,
                Kind = pitchedRoof ? "house" : "core",
                District = CityLayout.DistrictId(location),
            });
            RBox(building, new Vector3(0f, dimensions.y / 2f, 0f), dimensions, M("wall_" + ColorUtility.ToHtmlStringRGB(color), color), 0.42f, true);
            Material foundation = M("foundation", GS.Hex("d9cfb8"));
            RBox(building, new Vector3(0f, 0.3f, 0f), new Vector3(dimensions.x + 0.35f, 0.6f, dimensions.z + 0.35f), foundation, 0.18f);
            RBox(building, new Vector3(0f, dimensions.y - 0.24f, 0f), new Vector3(dimensions.x + 0.25f, 0.38f, dimensions.z + 0.25f), M("cornice", Cream), 0.14f);
            if (!pitchedRoof)
            {
                RBox(building, new Vector3(0f, dimensions.y + 0.15f, 0f), new Vector3(dimensions.x + 0.6f, 0.35f, dimensions.z + 0.6f), M("flat_roof", GS.Hex("677c82")), 0.16f);
                RoofVent(building, new Vector3(-dimensions.x * 0.25f, dimensions.y + 0.65f, 1f));
            }
            int floors = Mathf.Min(8, Mathf.Max(1, (int)(dimensions.y / 3.2f)));
            int columns = Mathf.Max(2, (int)(dimensions.x / 4.6f));
            int sideColumns = Mathf.Max(2, (int)(dimensions.z / 5f));
            for (int floor = 0; floor < floors; floor++)
            {
                float floorStep = _extensionWindows && !pitchedRoof ? (dimensions.y - 3.4f) / Mathf.Max(floors - 1, 1) : (pitchedRoof ? 3f : 3.25f);
                float windowY = 2.2f + floor * floorStep;
                for (int index = 0; index < columns; index++)
                {
                    float windowX = -dimensions.x / 2f + (index + 0.5f) * dimensions.x / columns;
                    int variation = (index + floor * 2) % 5;
                    if (!plainFront && !(floor == 0 && Mathf.Abs(windowX) < 1.9f))
                    {
                        Window(building, new Vector3(windowX, windowY, -dimensions.z / 2f - 0.02f), 1.65f, 1.7f, 0f, pitchedRoof && floor == 0, variation);
                    }
                    Window(building, new Vector3(-windowX, windowY, dimensions.z / 2f + 0.02f), 1.65f, 1.7f, Mathf.PI, false, variation);
                }
                for (int side = 0; side < sideColumns; side++)
                {
                    float windowZ = -dimensions.z / 2f + (side + 0.5f) * dimensions.z / sideColumns;
                    foreach (float s in new[] { -1f, 1f })
                    {
                        Window(building, new Vector3(s * (dimensions.x / 2f + 0.02f), windowY, windowZ), 1.65f, 1.7f, -s * Mathf.PI / 2f, false, (side + floor) % 5);
                    }
                }
            }
            if (!plainFront)
            {
                Door(building, new Vector3(0f, 0f, -dimensions.z / 2f - 0.02f), !pitchedRoof);
                RBox(building, new Vector3(0f, 0.17f, -dimensions.z / 2f - 0.7f), new Vector3(3f, 0.34f, 1.6f), foundation, 0.1f);
            }
            return building;
        }

        void House(string name, Vector3 location, Color color)
        {
            Matrix4x4 house = BuildingNode(name, location, new Vector3(11f, 6.4f, 15f), color, true, false);
            Material roof = M("tile_roof", GS.Hex("b67559"));
            _batcher.Add(MeshKit.HouseRoof(), roof, house);
            RBox(house, new Vector3(2.7f, 8.2f, 3f), new Vector3(1.2f, 3f, 1.2f), M("chimney", GS.Hex("986d5c")), 0.12f);
            RBox(house, new Vector3(2.7f, 9.75f, 3f), new Vector3(1.5f, 0.23f, 1.5f), M("chimney_cap", Cream), 0.1f);
            for (int brick = 0; brick < 4; brick++)
            {
                Box(house, new Vector3(2.7f, 7.4f + brick * 0.52f, 2.38f), new Vector3(1.2f, 0.035f, 0.018f), M("chimney_grout", GS.Hex("bd947c")));
            }
            foreach (float side in new[] { -1f, 1f })
            {
                RBox(house, new Vector3(side * 3f, 7.95f, -8.03f), new Vector3(6.75f, 0.17f, 0.2f), M("gable_trim", Cream), 0.07f, false, new Vector3(0f, 0f, -side * Mathf.Atan2(3.1f, 6f)));
            }
            RBox(house, new Vector3(0f, 9.5f, 0f), new Vector3(0.32f, 0.25f, 16.15f), roof, 0.11f);
            RBox(house, new Vector3(2f, 1.75f, -7.73f), new Vector3(0.82f, 0.5f, 0.12f), M("number_plate", Dark), 0.08f);
            FacadeLabel(house, name.Replace("House ", "№ "), new Vector3(2f, 1.75f, -7.8f), 0.007f, Cream, 36);
            RBox(house, new Vector3(0f, 3.18f, -8.03f), new Vector3(2.9f, 0.18f, 1.4f), M("door_canopy", GS.Hex("699c99")), 0.09f, false, new Vector3(7f * Mathf.Deg2Rad, 0f, 0f));
            foreach (float postX in new[] { -1.22f, 1.22f })
            {
                Cyl(house, new Vector3(postX, 1.5f, -8.45f), 0.06f, 0.06f, 3f, M("porch_posts", Cream), 12);
            }
            Mailbox(house, new Vector3(-2f, 0f, -8.5f));
            Planter(location + new Vector3(4.2f, 0f, -8.9f), 0.58f, true);
            int number;
            if (int.TryParse(name.Substring(name.Length - 2), out number) && number % 2 == 0)
            {
                Balcony(house, new Vector3(-2.75f, 4.45f, -7.76f));
            }
        }

        void Shop(string name, Vector3 location, Vector3 dimensions, Color color, string sign, Color awning)
        {
            Matrix4x4 shop = BuildingNode(name, location, dimensions, color, false, true);
            float front = -dimensions.z / 2f;
            Material awningMaterial = M("awning_" + ColorUtility.ToHtmlStringRGB(awning), awning);
            RBox(shop, new Vector3(0f, 5f, front - 0.3f), new Vector3(dimensions.x - 1.4f, 1.05f, 0.4f), M("shop_sign_" + ColorUtility.ToHtmlStringRGB(awning), awning), 0.14f);
            FacadeLabel(shop, sign, new Vector3(0f, 5f, front - 0.52f), 0.012f, Cream, 54);
            Vector3 tilt = new Vector3(8f * Mathf.Deg2Rad, 0f, 0f);
            RBox(shop, new Vector3(0f, 3.6f, front - 1f), new Vector3(dimensions.x - 1.4f, 0.22f, 2.1f), awningMaterial, 0.1f, false, tilt);
            for (int stripe = 0; stripe < (int)((dimensions.x - 1.4f) / 2f); stripe++)
            {
                RBox(shop, new Vector3(-dimensions.x / 2f + 1.9f + stripe * 2f, 3.61f, front - 1f), new Vector3(0.85f, 0.24f, 2.1f), M("awning_white", Cream), 0.08f, false, tilt);
            }
            RBox(shop, new Vector3(0f, 3.32f, front - 2f), new Vector3(dimensions.x - 1.4f, 0.4f, 0.16f), awningMaterial, 0.07f);
            Window(shop, new Vector3(-dimensions.x * 0.26f, 1.8f, front - 0.02f), Mathf.Min(4.3f, dimensions.x * 0.3f), 2.4f, 0f, false, 0);
            Window(shop, new Vector3(dimensions.x * 0.26f, 1.8f, front - 0.02f), Mathf.Min(4.3f, dimensions.x * 0.3f), 2.4f, 0f, false, 0);
            Door(shop, new Vector3(0f, 0f, front - 0.02f), true);
            if (dimensions.y >= 8f)
            {
                int columns = Mathf.Max(2, (int)(dimensions.x / 4.8f));
                for (int index = 0; index < columns; index++)
                {
                    Window(shop, new Vector3(-dimensions.x / 2f + (index + 0.5f) * dimensions.x / columns, 6.65f, front - 0.02f), 1.6f, 1.3f, 0f, false, index % 5);
                }
            }
            Planter(location + new Vector3(-dimensions.x / 2f + 0.4f, 0f, front - 1.3f), 0.55f, sign != "FLOWERS");
            Planter(location + new Vector3(dimensions.x / 2f - 0.4f, 0f, front - 1.3f), 0.55f, true);
            if (sign == "COFFEE" || sign == "BAKERY")
            {
                CafeTable(location + new Vector3(-dimensions.x * 0.38f, 0f, front - 3.4f));
            }
            if (sign == "FLOWERS")
            {
                Planter(location + new Vector3(3.4f, 0f, front - 2.6f), 0.66f, false);
            }
        }

        void Window(Matrix4x4 parent, Vector3 location, float width, float height, float yaw, bool shutters, int variation)
        {
            if (_extensionWindows && !shutters)
            {
                ExtensionWindow(parent, location, width, height, yaw, variation);
                return;
            }
            Matrix4x4 window = At(parent, location, new Vector3(0f, yaw, 0f));
            Material frame = M("window_frame", Cream);
            Box(window, new Vector3(0f, 0f, -0.09f), new Vector3(width + 0.3f, height + 0.3f, 0.2f), frame);
            Material glass = variation != 4 ? M("glass_False", GS.Hex("72a6b5")) : M("glass_True", GS.Hex("d4c49e"));
            Box(window, new Vector3(0f, 0f, -0.205f), new Vector3(width, height, 0.055f), glass);
            Box(window, new Vector3(0f, 0f, -0.25f), new Vector3(0.085f, height, 0.055f), frame);
            Box(window, new Vector3(0f, height * 0.02f, -0.25f), new Vector3(width, 0.085f, 0.055f), frame);
            Box(window, new Vector3(0f, -height / 2f - 0.15f, -0.16f), new Vector3(width + 0.5f, 0.15f, 0.49f), frame);
            Box(window, new Vector3(-width * 0.24f, height * 0.24f, -0.244f), new Vector3(0.07f, height * 0.31f, 0.017f), M("glass_glint", GS.Hex("b6d7d8")), false, -1f, new Vector3(0f, 0f, -22f * Mathf.Deg2Rad));
            if (shutters)
            {
                Material shutter = M("shutters", GS.Hex("598f88"));
                foreach (float side in new[] { -1f, 1f })
                {
                    float sx = side * (width / 2f + 0.39f);
                    Box(window, new Vector3(sx, 0f, -0.12f), new Vector3(0.44f, height + 0.1f, 0.17f), shutter);
                    for (int slat = 0; slat < 5; slat++)
                    {
                        Box(window, new Vector3(sx, -height * 0.33f + slat * height * 0.16f, -0.22f), new Vector3(0.32f, 0.055f, 0.025f), M("shutter_slats", GS.Hex("91b5a4")));
                    }
                }
            }
        }

        void Door(Matrix4x4 parent, Vector3 location, bool glazed)
        {
            Matrix4x4 door = At(parent, location, Vector3.zero);
            Box(door, new Vector3(0f, 1.48f, -0.08f), new Vector3(2.1f, 3.04f, 0.22f), M("door_surround", Cream));
            Box(door, new Vector3(0f, 1.45f, -0.215f), new Vector3(1.76f, 2.85f, 0.1f), M("door", Dark));
            if (glazed)
            {
                Box(door, new Vector3(0f, 1.86f, -0.285f), new Vector3(1.43f, 1.63f, 0.04f), M("glass_False", GS.Hex("72a6b5")));
                Box(door, new Vector3(0f, 1.86f, -0.315f), new Vector3(0.07f, 1.63f, 0.04f), M("door_surround", Cream));
            }
            else
            {
                Box(door, new Vector3(0f, 2.07f, -0.285f), new Vector3(1.3f, 0.89f, 0.04f), M("door_panel", GS.Hex("50737a")));
                Box(door, new Vector3(0f, 0.71f, -0.285f), new Vector3(1.3f, 0.94f, 0.04f), M("door_panel", GS.Hex("50737a")));
            }
            Sphere(door, new Vector3(0.59f, 1.22f, -0.36f), new Vector3(0.14f, 0.14f, 0.14f), M("door_brass", GS.Hex("d6b470")));
        }

        void RollerDoor(Matrix4x4 parent, Vector3 location, float width, float height)
        {
            Box(parent, location + new Vector3(0f, 0f, -0.07f), new Vector3(width + 0.45f, height + 0.25f, 0.25f), M("loading_door_surround", Cream));
            Box(parent, location + new Vector3(0f, 0f, -0.225f), new Vector3(width, height, 0.1f), M("loading_door", GS.Hex("577784")));
            for (int slat = 0; slat < 8; slat++)
            {
                Box(parent, location + new Vector3(0f, -height * 0.43f + slat * height * 0.12f, -0.295f), new Vector3(width - 0.16f, 0.065f, 0.03f), M("loading_door_slats", GS.Hex("9bb1b7")));
            }
            for (int pane = 0; pane < 4; pane++)
            {
                Window(parent, location + new Vector3(-width * 0.35f + pane * width * 0.23f, height * 0.26f, -0.31f), width * 0.16f, 0.48f, 0f, false, 0);
            }
            Box(parent, location + new Vector3(0f, -height * 0.33f, -0.33f), new Vector3(0.88f, 0.12f, 0.13f), M("door_brass", GS.Hex("d6b470")));
        }

        void RoofVent(Matrix4x4 parent, Vector3 location)
        {
            RBox(parent, location, new Vector3(2f, 1f, 2f), M("roof_vents", GS.Hex("d0d9d5")), 0.16f);
            Box(parent, location + new Vector3(0f, 0.54f, 0f), new Vector3(2.17f, 0.16f, 2.17f), M("vent_cap", GS.Hex("819499")));
            for (int slat = 0; slat < 4; slat++)
            {
                Box(parent, location + new Vector3(0f, -0.28f + slat * 0.18f, -1.016f), new Vector3(1.45f, 0.07f, 0.03f), M("vent_grille", Dark));
            }
        }

        void Mailbox(Matrix4x4 parent, Vector3 location)
        {
            Cyl(parent, location + new Vector3(0f, 0.55f, 0f), 0.045f, 0.045f, 1.1f, M("mailbox_post", Dark), 12);
            Box(parent, location + new Vector3(0f, 1.1f, 0f), new Vector3(0.7f, 0.46f, 0.5f), M("mailbox", GS.Hex("dc9474")));
            Box(parent, location + new Vector3(0f, 1.16f, -0.256f), new Vector3(0.4f, 0.035f, 0.022f), M("mailbox_slot", Dark));
            Box(parent, location + new Vector3(0.39f, 1.34f, 0.03f), new Vector3(0.11f, 0.29f, 0.035f), M("mail_flag", Cream));
        }

        void Balcony(Matrix4x4 parent, Vector3 location)
        {
            Box(parent, location + new Vector3(0f, 0f, -0.38f), new Vector3(2.8f, 0.18f, 1.05f), M("balcony_floor", Cream));
            Box(parent, location + new Vector3(0f, 0.9f, -0.86f), new Vector3(2.75f, 0.11f, 0.11f), M("balcony_rail", Dark));
            for (int bar = 0; bar < 7; bar++)
            {
                Cyl(parent, location + new Vector3(-1.3f + bar * 0.43f, 0.48f, -0.86f), 0.025f, 0.025f, 0.84f, M("balcony_rail", Dark), 6);
            }
            foreach (float side in new[] { -1f, 1f })
            {
                Box(parent, location + new Vector3(side * 1.31f, 0.9f, -0.37f), new Vector3(0.11f, 0.11f, 1.04f), M("balcony_rail", Dark));
            }
        }

        void Planter(Vector3 location, float radius, bool leafy)
        {
            Cyl(Root, location + new Vector3(0f, 0.3f, 0f), radius, radius * 0.76f, 0.6f, M("terracotta", GS.Hex("bf8364")), 16);
            Cyl(Root, location + new Vector3(0f, 0.59f, 0f), radius * 1.05f, radius * 1.05f, 0.13f, M("pot_rim", GS.Hex("d49b77")), 16);
            Cyl(Root, location + new Vector3(0f, 0.67f, 0f), radius * 0.86f, radius * 0.86f, 0.03f, M("soil", GS.Hex("665347")), 16);
            if (leafy)
            {
                Sphere(Root, location + new Vector3(0f, 0.96f, 0f), new Vector3(radius * 1.6f, radius * 1.1f, radius * 1.6f), M("topiary", GS.Hex("71a170")));
            }
            else
            {
                for (int flower = 0; flower < 5; flower++)
                {
                    float angle = GS.TAU * flower / 5f;
                    Vector3 offset = new Vector3(Mathf.Cos(angle) * radius * 0.5f, 0.86f, Mathf.Sin(angle) * radius * 0.5f);
                    Cyl(Root, location + offset, 0.025f, 0.025f, 0.35f, M("flower_stems", GS.Hex("6b9262")), 6);
                    Sphere(Root, location + offset + new Vector3(0f, 0.19f, 0f), new Vector3(0.28f, 0.19f, 0.28f), M("flower_heads", GS.Hex("e39c96")));
                }
            }
        }

        void Bin(Vector3 location, bool recycling)
        {
            RBox(Root, location + new Vector3(0f, 0.57f, 0f), new Vector3(0.76f, 1.14f, 0.72f), M("bin_" + recycling, recycling ? Teal : Dark), 0.15f);
            Box(Root, location + new Vector3(0f, 1.18f, 0f), new Vector3(0.88f, 0.17f, 0.84f), M("bin_lid", GS.Hex("416770")));
            Box(Root, location + new Vector3(0f, 0.86f, -0.367f), new Vector3(0.43f, 0.15f, 0.035f), M("bin_slot", GS.Hex("213b43")));
            Box(Root, location + new Vector3(0f, 0.42f, -0.378f), new Vector3(0.25f, 0.31f, 0.027f), M("bin_label", Cream));
        }

        void CafeTable(Vector3 location)
        {
            Cyl(Root, location + new Vector3(0f, 0.79f, 0f), 0.62f, 0.62f, 0.12f, M("cafe_table", GS.Hex("c5a07a")), 20);
            Cyl(Root, location + new Vector3(0f, 0.38f, 0f), 0.055f, 0.08f, 0.76f, M("metal", Dark), 12);
            Cyl(Root, location + new Vector3(0f, 0.06f, 0f), 0.35f, 0.35f, 0.08f, M("metal", Dark), 16);
            foreach (float side in new[] { -1f, 1f })
            {
                Cyl(Root, location + new Vector3(side * 0.92f, 0.47f, 0f), 0.3f, 0.3f, 0.1f, M("cafe_seat", Teal), 16);
                Cyl(Root, location + new Vector3(side * 0.92f, 0.23f, 0f), 0.055f, 0.1f, 0.43f, M("metal", Dark), 12);
            }
            Cyl(Root, location + new Vector3(0.14f, 0.93f, 0f), 0.075f, 0.07f, 0.17f, M("coffee_cup", Cream), 12);
        }

        void PointMarker(Vector3 location, string title, bool pickup)
        {
            Color color = pickup ? Orange : Teal;
            Torus(location + new Vector3(0f, 0.1f, 0f), 0.66f, 0.82f, 20, 8, M("point_ring_" + pickup, color));
            Cyl(Root, location + new Vector3(1.1f, 0.65f, 0f), 0.07f, 0.07f, 1.3f, M("metal", Dark), 12);
            Box(Root, location + new Vector3(1.1f, 1.4f, 0f), new Vector3(0.65f, 0.5f, 0.14f), M("point_sign_" + pickup, color));
            Label(Root, title, location + new Vector3(0f, 2.4f, 0f), 0.009f, Cream, 40, 80f);
        }

        void Tree(Vector3 location, float scale, int type)
        {
            Material trunk = M("tree_trunk", GS.Hex("8f7961"));
            Cyl(Root, location + new Vector3(0f, 1.4f * scale, 0f), 0.26f * scale, 0.36f * scale, 2.8f * scale, trunk, 8);
            if (type == 0)
            {
                Sphere(Root, location + new Vector3(-0.65f, 3.3f, 0f) * scale, Vector3.one * 3.8f * scale, M("leaves_light", GS.Hex("70ab65")));
                Sphere(Root, location + new Vector3(1f, 3.5f, 0.3f) * scale, Vector3.one * 3.5f * scale, M("leaves_dark", GS.Hex("5a965c")));
                Sphere(Root, location + new Vector3(0.1f, 4.8f, -0.15f) * scale, Vector3.one * 3.6f * scale, M("leaves_light", GS.Hex("70ab65")));
            }
            else
            {
                Sphere(Root, location + new Vector3(0f, 3.6f * scale, 0f), new Vector3(4.6f, 4.5f, 4.3f) * scale, M("leaves_round", GS.Hex("72a962")));
                Cyl(Root, location + new Vector3(0f, 0.09f, 0f), 0.68f * scale, 0.68f * scale, 0.14f, M("tree_pit", GS.Hex("d3bf9e")), 16);
            }
        }

        void Lamp(Vector3 location)
        {
            Cyl(Root, location + new Vector3(0f, 2.5f, 0f), 0.085f, 0.11f, 5f, M("metal", Dark), 8);
            Cyl(Root, location + new Vector3(0f, 0.3f, 0f), 0.2f, 0.24f, 0.6f, M("metal", Dark), 8);
            Box(Root, location + new Vector3(0.35f, 4.8f, 0f), new Vector3(0.8f, 0.14f, 0.2f), M("metal", Dark));
            Box(Root, location + new Vector3(0.65f, 4.7f, 0f), new Vector3(0.65f, 0.23f, 0.5f), M("lamp_case", Dark));
            Box(Root, location + new Vector3(0.65f, 4.59f, 0f), new Vector3(0.5f, 0.07f, 0.37f), M("lamp", Cream));
        }

        void Bench(Vector3 location, float yaw)
        {
            Matrix4x4 bench = GS.GameTRS(location, new Vector3(0f, yaw, 0f), Vector3.one);
            Material wood = M("bench_wood", GS.Hex("b88b5d"));
            for (int slat = 0; slat < 3; slat++)
            {
                Box(bench, new Vector3(0f, 0.58f, -0.26f + slat * 0.25f), new Vector3(2.4f, 0.15f, 0.2f), wood);
                Box(bench, new Vector3(0f, 0.82f + slat * 0.22f, 0.35f), new Vector3(2.4f, 0.17f, 0.13f), wood);
            }
            foreach (float footX in new[] { -0.8f, 0.8f })
            {
                Box(bench, new Vector3(footX, 0.26f, 0f), new Vector3(0.14f, 0.52f, 0.6f), M("metal", Dark));
                Box(bench, new Vector3(footX, 0.8f, 0.03f), new Vector3(0.11f, 0.14f, 0.83f), M("metal", Dark));
            }
        }

        void Parcel(Vector3 location)
        {
            Box(Root, location + new Vector3(0f, 0.42f, 0f), new Vector3(1.1f, 0.84f, 0.9f), M("parcel", GS.Hex("c49b68")));
            Box(Root, location + new Vector3(0f, 0.85f, 0f), new Vector3(0.17f, 0.02f, 0.92f), M("parcel_tape", GS.Hex("ead1a2")));
            Box(Root, location + new Vector3(0.23f, 0.5f, -0.455f), new Vector3(0.3f, 0.24f, 0.015f), M("parcel_label", Cream));
        }
    }
}
