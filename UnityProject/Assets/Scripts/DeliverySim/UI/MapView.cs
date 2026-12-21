using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Мини-карта и большая карта города — порт класса MapView из hud.gd.
    /// Мини-карта держит курьера в центре и поворачивается по взгляду камеры, большая показывает весь город, север сверху.
    /// </summary>
    public sealed class MapView
    {
        static readonly Color[] PeerColors = { GS.Hex("e88062"), GS.Hex("658ed1"), GS.Hex("ae78b3"), GS.Hex("82a962") };

        const float MiniSpan = 200f;
        const float FuzzyRadius = 45f;
        static readonly Color PaperColor = GS.Hex("fffaf0");
        static readonly Color InkColor = GS.Hex("243b3a");
        static readonly Color PickupColor = GS.Hex("e0a93e");
        static readonly Color DeliveryColor = GS.Hex("247b72");
        static readonly Color GarageColor = GS.Hex("3f6b8a");
        static readonly Color RouteColor = GS.Hex("1f8f84");
        static readonly Color WalkColor = GS.Hex("dca438");
        static readonly Color Frame = GS.Hex("eae9dc");

        public bool Large;
        public bool RotateWithPlayer = true;
        public MapLayout Layout;
        float _displayYaw;
        Rect _area;
        Vector3 _player;
        HudModel _model;
        readonly List<KeyValuePair<Vector2, string>> _captions = new List<KeyValuePair<Vector2, string>>();
        readonly List<Color> _captionColors = new List<Color>();

        bool Rotating { get { return !Large && RotateWithPlayer; } }
        float Angle { get { return Rotating ? _displayYaw : 0f; } }

        Rect WorldBounds { get { return Layout != null ? Layout.Bounds : new Rect(-258f, -258f, 516f, 516f); } }

        Rect ViewBounds()
        {
            Rect bounds = WorldBounds;
            if (Large)
            {
                return bounds;
            }
            Vector2 span = Vector2.one * MiniSpan;
            Vector2 origin = new Vector2(_player.x, _player.z) - span * 0.5f;
            if (!Rotating)
            {
                span = new Vector2(Mathf.Min(MiniSpan, bounds.width), Mathf.Min(MiniSpan, bounds.height));
                origin = new Vector2(_player.x, _player.z) - span * 0.5f;
                origin.x = Mathf.Clamp(origin.x, bounds.xMin, bounds.xMax - span.x);
                origin.y = Mathf.Clamp(origin.y, bounds.yMin, bounds.yMax - span.y);
            }
            return new Rect(origin, span);
        }

        Rect CullBounds()
        {
            Rect view = ViewBounds();
            return Rotating ? view.Grow(view.width * 0.21f) : view;
        }

        Rect MapRect()
        {
            float padding = Large ? 20f : 7f;
            float side = Mathf.Max(1f, Mathf.Min(_area.width, _area.height) - padding * 2f);
            return new Rect(_area.x + (_area.width - side) * 0.5f, _area.y + (_area.height - side) * 0.5f, side, side);
        }

        float PixelsPerMeter { get { return MapRect().width / ViewBounds().width; } }

        Vector2 Point(Vector3 position)
        {
            Rect bounds = ViewBounds();
            Vector2 uv = new Vector2((position.x - bounds.x) / bounds.width, (position.z - bounds.y) / bounds.height);
            Rect area = MapRect();
            return area.position + Vector2.Scale(area.size, uv);
        }

        Vector2 Rotate(Vector2 point)
        {
            if (!Rotating)
            {
                return point;
            }
            Vector2 center = MapRect().center;
            return center + GS.Rotated(point - center, Angle);
        }

        Vector2 ScreenPoint(Vector3 position)
        {
            return Rotate(Point(position));
        }

        bool Visible(Vector3 position)
        {
            return MapRect().Grow(2f).HasPoint(ScreenPoint(position));
        }

        void PaintRect(Rect worldRect, Color color)
        {
            Rect visible = worldRect.Intersection(CullBounds());
            if (!visible.HasArea())
            {
                return;
            }
            Vector2 a = Point(new Vector3(visible.xMin, 0f, visible.yMin));
            Vector2 b = Point(new Vector3(visible.xMax, 0f, visible.yMin));
            Vector2 c = Point(new Vector3(visible.xMax, 0f, visible.yMax));
            Vector2 d = Point(new Vector3(visible.xMin, 0f, visible.yMax));
            Painter.Quad(Rotate(a), Rotate(b), Rotate(c), Rotate(d), color);
        }

        void OutlineRect(Rect worldRect, Color color, float width)
        {
            Rect visible = worldRect.Intersection(CullBounds());
            if (!visible.HasArea())
            {
                return;
            }
            Vector2 a = Rotate(Point(new Vector3(visible.xMin, 0f, visible.yMin)));
            Vector2 b = Rotate(Point(new Vector3(visible.xMax, 0f, visible.yMin)));
            Vector2 c = Rotate(Point(new Vector3(visible.xMax, 0f, visible.yMax)));
            Vector2 d = Rotate(Point(new Vector3(visible.xMin, 0f, visible.yMax)));
            Painter.Line(a, b, color, width);
            Painter.Line(b, c, color, width);
            Painter.Line(c, d, color, width);
            Painter.Line(d, a, color, width);
        }

        public string CurrentDistrict(Vector3 position)
        {
            if (Layout != null)
            {
                foreach (DistrictDef district in Layout.Districts)
                {
                    if (district.Rect.HasPoint(new Vector2(position.x, position.z)))
                    {
                        return district.Name;
                    }
                }
            }
            return "Город";
        }

        // --- Значки ---------------------------------------------------------------------------

        static void IconPickup(Vector2 point, float scale)
        {
            Painter.Circle(point, 5f * scale, PaperColor, 16);
            Painter.Circle(point, 3.9f * scale, PickupColor, 16);
            float box = 2f * scale;
            Painter.Rect(new Rect(point.x - box, point.y - box * 0.8f, box * 2f, box * 1.6f), PaperColor);
        }

        static void IconAddress(Vector2 point, float scale)
        {
            float s = 3.2f * scale;
            var house = new[] { point + new Vector2(-s, s), point + new Vector2(-s, -s * 0.2f), point + new Vector2(0f, -s * 1.2f), point + new Vector2(s, -s * 0.2f), point + new Vector2(s, s) };
            Painter.Polygon(house, GS.Hex("8b9c87"));
            for (int index = 0; index < house.Length; index++)
            {
                Painter.Line(house[index], house[(index + 1) % house.Length], PaperColor, 1f);
            }
        }

        static void IconGarage(Vector2 point, float scale)
        {
            float s = 6f * scale;
            Painter.Rect(new Rect(point.x - s, point.y - s, s * 2f, s * 2f), PaperColor);
            Painter.Rect(new Rect(point.x - s * 0.8f, point.y - s * 0.8f, s * 1.6f, s * 1.6f), GarageColor);
            for (int row = 0; row < 3; row++)
            {
                float y = point.y - s * 0.25f + row * s * 0.35f;
                Painter.Line(new Vector2(point.x - s * 0.5f, y), new Vector2(point.x + s * 0.5f, y), PaperColor, 1f);
            }
            Painter.Polygon(new[] { point + new Vector2(-s * 0.8f, -s * 0.45f), point + new Vector2(0f, -s * 0.8f), point + new Vector2(s * 0.8f, -s * 0.45f) }, PaperColor);
        }

        static void IconPin(Vector2 point, Color color, float scale)
        {
            float r = 6.5f * scale;
            Vector2 head = point - new Vector2(0f, r * 1.7f);
            Painter.Polygon(new[] { point, head + new Vector2(-r * 0.8f, r * 0.55f), head + new Vector2(r * 0.8f, r * 0.55f) }, PaperColor);
            Painter.Circle(head, r + 1.5f, PaperColor);
            Painter.Polygon(new[] { point + new Vector2(0f, -2f), head + new Vector2(-r * 0.65f, r * 0.5f), head + new Vector2(r * 0.65f, r * 0.5f) }, color);
            Painter.Circle(head, r, color);
            Painter.Circle(head, r * 0.4f, PaperColor);
        }

        void FuzzyTarget(Vector2 point)
        {
            float radius = FuzzyRadius * PixelsPerMeter;
            Painter.Circle(point, radius, GS.WithAlpha(DeliveryColor, 0.16f), 32);
            const int segments = 28;
            for (int index = 0; index < segments; index += 2)
            {
                float a = GS.TAU * index / segments;
                float b = GS.TAU * (index + 1) / segments;
                Painter.Line(point + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, point + new Vector2(Mathf.Cos(b), Mathf.Sin(b)) * radius, DeliveryColor, 2f);
            }
            Painter.Circle(point, Large ? 12f : 9f, PaperColor);
            Caption(point, "?", DeliveryColor, true);
        }

        static void AirplaneMarker(Vector2 center, float yaw, float radius, Color color)
        {
            Vector2 forward = new Vector2(-Mathf.Sin(yaw), -Mathf.Cos(yaw));
            Vector2 right = GS.Rotated(forward, Mathf.PI * 0.5f);
            Vector2[] shape =
            {
                new Vector2(0, 1.3f), new Vector2(0.2f, 0.3f), new Vector2(1.2f, -0.15f), new Vector2(1.2f, -0.45f), new Vector2(0.18f, -0.15f), new Vector2(0.15f, -0.85f),
                new Vector2(0.55f, -1f), new Vector2(0.55f, -1.2f), new Vector2(0, -1.05f), new Vector2(-0.55f, -1.2f), new Vector2(-0.55f, -1f), new Vector2(-0.15f, -0.85f),
                new Vector2(-0.18f, -0.15f), new Vector2(-1.2f, -0.45f), new Vector2(-1.2f, -0.15f), new Vector2(-0.2f, 0.3f),
            };
            var points = new Vector2[shape.Length];
            for (int index = 0; index < shape.Length; index++)
            {
                points[index] = center + (right * shape[index].x + forward * shape[index].y) * radius;
            }
            Painter.Fan(center, points, color);
        }

        static void CourierMarker(Vector2 center, float yaw, float radius, Color color)
        {
            Vector2 forward = new Vector2(-Mathf.Sin(yaw), -Mathf.Cos(yaw));
            Painter.Circle(center, radius * 1.25f, PaperColor);
            Vector2 tip = center + forward * radius * 1.1f;
            Vector2 left = center + GS.Rotated(forward, 2.5f) * radius;
            Vector2 back = center - forward * radius * 0.35f;
            Vector2 right = center + GS.Rotated(forward, -2.5f) * radius;
            Painter.Polygon(new[] { tip, left, back }, color);
            Painter.Polygon(new[] { tip, back, right }, color);
        }

        void Arrow(Vector2 a, Vector2 b, Color color)
        {
            Vector2 direction = (b - a).normalized;
            Vector2 tip = Vector2.Lerp(a, b, 0.6f);
            float length = Large ? 6f : 4.5f;
            Painter.Line(tip, tip - GS.Rotated(direction, 0.55f) * length, color, 2f);
            Painter.Line(tip, tip - GS.Rotated(direction, -0.55f) * length, color, 2f);
        }

        void Caption(Vector2 point, string text, Color color, bool center = false)
        {
            _captions.Add(new KeyValuePair<Vector2, string>(point, text));
            _captionColors.Add(color);
        }

        void DrawRoute(RouteResult route)
        {
            List<Vector3> points = route.Points;
            for (int index = 1; index < points.Count; index++)
            {
                Vector2 a = ScreenPoint(points[index - 1]);
                Vector2 b = ScreenPoint(points[index]);
                bool walking = route.WalkLast && index == points.Count - 1;
                Color color = walking ? WalkColor : RouteColor;
                Painter.Line(a, b, PaperColor, Large ? 8f : 7f);
                Painter.Circle(a, (Large ? 8f : 7f) * 0.5f, PaperColor, 10);
                if (walking)
                {
                    int segments = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 10f));
                    for (int dash = 0; dash < segments; dash++)
                    {
                        float start = (float)dash / segments;
                        float end = Mathf.Min(1f, (dash + 0.6f) / segments);
                        Painter.Line(Vector2.Lerp(a, b, start), Vector2.Lerp(a, b, end), color, Large ? 4.5f : 4f);
                    }
                }
                else
                {
                    Painter.Line(a, b, color, Large ? 4.5f : 4f);
                }
                if (Vector2.Distance(a, b) > 16f)
                {
                    Arrow(a, b, PaperColor);
                }
            }
        }

        void DrawEventDistrict(DistrictEventRules.Snapshot snapshot)
        {
            if (snapshot == null || snapshot.Phase != "active" || Layout == null)
            {
                return;
            }
            foreach (DistrictDef district in Layout.Districts)
            {
                if (district.Id != snapshot.DistrictId)
                {
                    continue;
                }
                PaintRect(district.Rect, new Color(1f, 0.59f, 0.19f, 0.10f));
                OutlineRect(district.Rect, GS.Hex("c16d2a"), Large ? 3f : 1.5f);
            }
        }

        void DrawTarget()
        {
            Color color = _model.TargetPicked ? DeliveryColor : PickupColor;
            Vector2 point = ScreenPoint(_model.TargetPosition);
            if (_model.TargetFuzzy)
            {
                if (MapRect().Grow(FuzzyRadius * PixelsPerMeter).HasPoint(point))
                {
                    FuzzyTarget(point);
                    if (Large)
                    {
                        Caption(point + new Vector2(FuzzyRadius * PixelsPerMeter, 0f), "Где-то здесь", InkColor);
                    }
                    if (Visible(_model.TargetPosition))
                    {
                        return;
                    }
                }
            }
            else if (Visible(_model.TargetPosition))
            {
                IconPin(point, color, Large ? 1.35f : 1.1f);
                if (Large)
                {
                    Caption(point - new Vector2(0f, 24f), _model.TargetPicked ? "Доставка" : "Получение", InkColor);
                }
                return;
            }
            if (Large)
            {
                return;
            }
            // Цель за краем мини-карты: стрелка на границе в её сторону.
            Rect area = MapRect().Grow(-10f);
            Vector2 center = MapRect().center;
            Vector2 direction = (point - center).normalized;
            if (direction == Vector2.zero)
            {
                return;
            }
            float reach = float.PositiveInfinity;
            if (Mathf.Abs(direction.x) > 0.0001f)
            {
                reach = Mathf.Min(reach, ((direction.x > 0f ? area.xMax : area.xMin) - center.x) / direction.x);
            }
            if (Mathf.Abs(direction.y) > 0.0001f)
            {
                reach = Mathf.Min(reach, ((direction.y > 0f ? area.yMax : area.yMin) - center.y) / direction.y);
            }
            Vector2 edge = center + direction * reach;
            Painter.Circle(edge, 8f, PaperColor);
            Painter.Polygon(new[] { edge + direction * 7f, edge + GS.Rotated(direction, 2.4f) * 6f, edge + GS.Rotated(direction, -2.4f) * 6f }, color);
        }

        void DrawCompass()
        {
            Rect area = MapRect();
            if (!Rotating)
            {
                Caption(new Vector2(area.xMax - 22f, area.yMin + 10f), "N ↑", GS.Hex("526454"));
                return;
            }
            Vector2 center = new Vector2(area.xMax - 15f, area.yMin + 15f);
            Vector2 north = GS.Rotated(new Vector2(0f, -1f), Angle);
            Painter.Circle(center, 11f, GS.WithAlpha(PaperColor, 0.95f));
            Painter.Arc(center, 11f, GS.Hex("a9b2a1"), 1f);
            Painter.Polygon(new[] { center + north * 9f, center + GS.Rotated(north, 2.6f) * 5f, center + GS.Rotated(north, -2.6f) * 5f }, GS.Hex("c25446"));
            Painter.Polygon(new[] { center - north * 9f, center + GS.Rotated(north, 2.6f) * 5f, center + GS.Rotated(north, -2.6f) * 5f }, GS.Hex("a9b2a1"));
            Vector2 letter = center + north * 16f;
            if (area.Grow(-4f).HasPoint(letter))
            {
                Caption(letter, "N", GS.Hex("c25446"));
            }
        }

        void DrawScale()
        {
            Rect area = MapRect();
            float meters = Large ? 100f : 50f;
            float width = meters * PixelsPerMeter;
            Vector2 start = new Vector2(area.xMin + 9f, area.yMax - 9f);
            Painter.Rect(new Rect(start.x - 4f, start.y - 16f, width + 8f, 22f), GS.WithAlpha(PaperColor, 0.9f));
            Color ink = GS.Hex("526454");
            Painter.Line(start, start + new Vector2(width, 0f), ink, 2f);
            Painter.Line(start - new Vector2(0f, 3f), start + new Vector2(0f, 3f), ink, 1f);
            Painter.Line(start + new Vector2(width, -3f), start + new Vector2(width, 3f), ink, 1f);
            Caption(start + new Vector2(14f, -10f), (int)meters + " м", ink);
        }

        /// <summary>Рисует карту в прямоугольнике area (координаты интерфейса).</summary>
        public void Draw(Rect area, HudModel model)
        {
            _area = area;
            _model = model;
            _player = model.PlayerPosition;
            _displayYaw = GS.LerpAngle(_displayYaw, model.MapHeading, 0.25f);
            _captions.Clear();
            _captionColors.Clear();
            if (Painter.Begin(area))
            {
                Painter.Rect(area, Frame);
                Rect map = MapRect();
                if (Rotating)
                {
                    PaintRect(CullBounds(), GS.Hex("d9dccb"));
                }
                PaintRect(WorldBounds, GS.Hex("b9d1a2"));
                if (Layout != null)
                {
                    foreach (DistrictDef district in Layout.Districts)
                    {
                        PaintRect(district.Rect, Color.Lerp(district.Color, GS.Hex("dfe5d1"), 0.55f));
                    }
                    foreach (Rect park in Layout.Parks)
                    {
                        PaintRect(park, GS.Hex("89b67b"));
                    }
                    foreach (Rect path in Layout.Paths)
                    {
                        PaintRect(path, GS.Hex("e5dac0"));
                    }
                    foreach (Rect road in Layout.Roads)
                    {
                        PaintRect(road, GS.Hex("f8f5ea"));
                    }
                    Rect cull = CullBounds();
                    foreach (MapBuilding building in Layout.Buildings)
                    {
                        if (!building.Rect.Overlaps(cull))
                        {
                            continue;
                        }
                        PaintRect(building.Rect, Color.Lerp(building.Color, GS.Hex("c6c5b5"), 0.6f));
                        OutlineRect(building.Rect, GS.Hex("a9b2a1"), 1f);
                    }
                    foreach (KeyValuePair<Vector3, float> fountain in Layout.Fountains)
                    {
                        if (cull.HasPoint(new Vector2(fountain.Key.x, fountain.Key.z)))
                        {
                            Painter.Circle(ScreenPoint(fountain.Key), fountain.Value * PixelsPerMeter, GS.Hex("69bdca"), 20);
                        }
                    }
                }
                DrawEventDistrict(model.DistrictEvent);
                if (model.HasTarget)
                {
                    DrawRoute(model.Navigation);
                }
                if (!Large)
                {
                    // Рамка поверх повёрнутого слоя: ровный край мини-карты.
                    Painter.Rect(new Rect(area.x, area.y, area.width, map.y - area.y), Frame);
                    Painter.Rect(new Rect(area.x, map.yMax, area.width, area.yMax - map.yMax), Frame);
                    Painter.Rect(new Rect(area.x, map.y, map.x - area.x, map.height), Frame);
                    Painter.Rect(new Rect(map.xMax, map.y, area.xMax - map.xMax, map.height), Frame);
                }
                if (Layout != null)
                {
                    if (Large)
                    {
                        foreach (CityPoint delivery in Layout.Deliveries)
                        {
                            if (Visible(delivery.Position))
                            {
                                IconAddress(ScreenPoint(delivery.Position), 1f);
                            }
                        }
                    }
                    foreach (CityPoint pickup in Layout.Pickups)
                    {
                        if (Visible(pickup.Position))
                        {
                            IconPickup(ScreenPoint(pickup.Position), Large ? 1.2f : 0.85f);
                        }
                    }
                    if (Visible(Layout.Garage))
                    {
                        IconGarage(ScreenPoint(Layout.Garage), Large ? 1.1f : 0.8f);
                        if (Large)
                        {
                            Caption(ScreenPoint(Layout.Garage) + new Vector2(0f, 14f), "Гараж", GarageColor);
                        }
                    }
                }
                if (model.HasTarget)
                {
                    DrawTarget();
                }
                foreach (OtherPlayer peer in model.OtherPlayers)
                {
                    if (!peer.Connected || !Visible(peer.Position))
                    {
                        continue;
                    }
                    Vector2 point = ScreenPoint(peer.Position);
                    Color color = PeerColors[GS.PosMod(peer.Id, PeerColors.Length)];
                    float peerYaw = peer.Yaw - Angle;
                    if (peer.ActiveVehicle == "airplane")
                    {
                        AirplaneMarker(point, peerYaw, Large ? 7f : 5f, PaperColor);
                        AirplaneMarker(point, peerYaw, Large ? 5f : 3.5f, color);
                    }
                    else
                    {
                        CourierMarker(point, peerYaw, Large ? 5.5f : 4f, color);
                    }
                    if (Large)
                    {
                        Caption(point + new Vector2(0f, 14f), peer.Name.Length > 16 ? peer.Name.Substring(0, 16) : peer.Name, InkColor);
                    }
                }
                Vector2 player = ScreenPoint(model.PlayerPosition);
                float yaw = model.PlayerYaw - Angle;
                if (model.ActiveVehicle == "airplane")
                {
                    AirplaneMarker(player, yaw, Large ? 10f : 8f, PaperColor);
                    AirplaneMarker(player, yaw, Large ? 8f : 6f, GS.Hex("195b57"));
                }
                else
                {
                    CourierMarker(player, yaw, Large ? 7.5f : 6.5f, GS.Hex("195b57"));
                }
                if (!Large)
                {
                    Painter.Rect(new Rect(map.x, map.y, map.width, 18f), GS.WithAlpha(PaperColor, 0.88f));
                }
                DrawCompass();
                DrawScale();
                Painter.End();
            }
            // Подписи — обычным текстом интерфейса поверх карты.
            GUI.BeginClip(area);
            if (!Large)
            {
                Rect map = MapRect();
                UiKit.Label(new Rect(map.x - area.x + 5f, map.y - area.y + 2f, map.width - 36f, 16f), CurrentDistrict(model.PlayerPosition), 10, GS.Hex("435b57"), TextAnchor.UpperLeft, false);
            }
            if (Large && Layout != null)
            {
                foreach (DistrictDef district in Layout.Districts)
                {
                    Vector2 point = Point(new Vector3(district.Rect.center.x, 0f, district.Rect.center.y));
                    Rect label = new Rect(point.x - area.x - 80f, point.y - area.y - 9f, 160f, 18f);
                    UiKit.Label(new Rect(label.x + 1f, label.y + 1f, label.width, label.height), district.Name.ToUpperInvariant(), 11, GS.WithAlpha(PaperColor, 0.8f), TextAnchor.MiddleCenter, false, true);
                    UiKit.Label(label, district.Name.ToUpperInvariant(), 11, GS.Hex("526454"), TextAnchor.MiddleCenter, false, true);
                }
            }
            for (int index = 0; index < _captions.Count; index++)
            {
                Vector2 point = _captions[index].Key - area.position;
                string text = _captions[index].Value;
                int size = text == "?" ? (Large ? 18 : 13) : (Large ? 12 : 10);
                UiKit.Label(new Rect(point.x - 60f, point.y - 9f, 120f, 18f), text, size, _captionColors[index], TextAnchor.MiddleCenter, false, true);
            }
            GUI.EndClip();
        }
    }
}
