using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Статические прямоугольники города для маршрутов и обеих карт (игровое пространство).</summary>
    public sealed class MapLayout
    {
        public Rect Bounds = CityLayout.Bounds;
        public Rect PlayableBounds = CityLayout.PlayableBounds;
        public List<DistrictDef> Districts = CityLayout.Districts;
        public List<Rect> Parks = new List<Rect> { CityLayout.OriginalPark, CityLayout.NorthPark, CityLayout.SouthPark };
        public List<KeyValuePair<Vector3, float>> Fountains = new List<KeyValuePair<Vector3, float>>();
        public List<Rect> Roads = new List<Rect>();
        public List<Rect> Paths = new List<Rect>();
        public List<Rect> Obstacles = new List<Rect>();
        public List<MapBuilding> Buildings = new List<MapBuilding>();
        public List<CityPoint> Pickups = new List<CityPoint>();
        public List<CityPoint> Deliveries = new List<CityPoint>();
        public Vector3 Garage = new Vector3(-66f, 0f, 23f);
    }

    public sealed class MapBuilding
    {
        public string Id = "";
        public string Name;
        public Rect Rect;
        public Color Color;
        public float Height;
        public string Kind;
        public string District;
    }

    public sealed class RouteResult
    {
        public List<Vector3> Points = new List<Vector3>();
        public float Distance;
        public string Status = "idle";
        public string Hint = "";
        public bool WalkLast;
        public bool Airborne;
        public Vector3 Access;
    }

    /// <summary>
    /// Порт navigation_service.gd. Только подсказка маршрута: заказы и движение живут отдельно.
    /// Сетка A* с шагом 1 м для пешехода и 2 м для дорог; рёбра проверяются по прямоугольникам зданий.
    /// </summary>
    public sealed class NavigationService
    {
        sealed class RectangleIndex
        {
            const float BucketSize = 16f;
            public List<Rect> Rectangles = new List<Rect>();
            readonly Dictionary<long, List<int>> _buckets = new Dictionary<long, List<int>>();
            static readonly List<int> Empty = new List<int>();

            static long Key(int x, int y)
            {
                return ((long)x << 32) ^ (uint)y;
            }

            static int Cell(float value)
            {
                return Mathf.FloorToInt(value / BucketSize);
            }

            public void Configure(List<Rect> source)
            {
                Rectangles = source;
                _buckets.Clear();
                for (int index = 0; index < Rectangles.Count; index++)
                {
                    Rect box = Rectangles[index];
                    for (int y = Cell(box.yMin); y <= Cell(box.yMax); y++)
                    {
                        for (int x = Cell(box.xMin); x <= Cell(box.xMax); x++)
                        {
                            List<int> bucket;
                            long key = Key(x, y);
                            if (!_buckets.TryGetValue(key, out bucket))
                            {
                                bucket = new List<int>();
                                _buckets[key] = bucket;
                            }
                            bucket.Add(index);
                        }
                    }
                }
            }

            List<int> Bucket(int x, int y)
            {
                List<int> bucket;
                return _buckets.TryGetValue(Key(x, y), out bucket) ? bucket : Empty;
            }

            public bool Contains(Vector2 point)
            {
                foreach (int index in Bucket(Cell(point.x), Cell(point.y)))
                {
                    if (Rectangles[index].HasPoint(point))
                    {
                        return true;
                    }
                }
                return false;
            }

            public bool SegmentHits(Vector2 a, Vector2 b)
            {
                int firstX = Cell(Mathf.Min(a.x, b.x));
                int firstY = Cell(Mathf.Min(a.y, b.y));
                int lastX = Cell(Mathf.Max(a.x, b.x));
                int lastY = Cell(Mathf.Max(a.y, b.y));
                Vector2 direction = b - a;
                for (int y = firstY; y <= lastY; y++)
                {
                    for (int x = firstX; x <= lastX; x++)
                    {
                        foreach (int index in Bucket(x, y))
                        {
                            if (SegmentIntersects(a, direction, Rectangles[index]))
                            {
                                return true;
                            }
                        }
                    }
                }
                return false;
            }

            static bool SegmentIntersects(Vector2 a, Vector2 direction, Rect box)
            {
                float entry = 0f;
                float exit = 1f;
                for (int axis = 0; axis < 2; axis++)
                {
                    float d = axis == 0 ? direction.x : direction.y;
                    float p = axis == 0 ? a.x : a.y;
                    float min = axis == 0 ? box.xMin : box.yMin;
                    float max = axis == 0 ? box.xMax : box.yMax;
                    if (Mathf.Abs(d) < 0.00001f)
                    {
                        if (p < min || p > max)
                        {
                            return false;
                        }
                    }
                    else
                    {
                        float low = (min - p) / d;
                        float high = (max - p) / d;
                        entry = Mathf.Max(entry, Mathf.Min(low, high));
                        exit = Mathf.Min(exit, Mathf.Max(low, high));
                        if (entry > exit)
                        {
                            return false;
                        }
                    }
                }
                return true;
            }

            public List<Rect> Candidates(Vector2 a, Vector2 b)
            {
                var result = new List<Rect>();
                var visited = new HashSet<int>();
                for (int y = Cell(Mathf.Min(a.y, b.y)); y <= Cell(Mathf.Max(a.y, b.y)); y++)
                {
                    for (int x = Cell(Mathf.Min(a.x, b.x)); x <= Cell(Mathf.Max(a.x, b.x)); x++)
                    {
                        foreach (int index in Bucket(x, y))
                        {
                            if (visited.Add(index))
                            {
                                result.Add(Rectangles[index]);
                            }
                        }
                    }
                }
                return result;
            }
        }

        sealed class SafeGrid
        {
            public List<Rect> Blocks = new List<Rect>();
            public List<Rect> Roads = new List<Rect>();
            public bool RoadOnly;
            public Rect SafeBounds;
            public readonly RectangleIndex BlockIndex = new RectangleIndex();
            public readonly RectangleIndex RoadIndex = new RectangleIndex();
            public int Width;
            public int Height;
            public Vector2 CellSize;
            public Vector2 Offset;
            public bool[] Solid;
            public float[] Weight;

            public static Vector2 Interval(Vector2 a, Vector2 b, Rect box)
            {
                Vector2 direction = b - a;
                float first = 0f;
                float last = 1f;
                for (int axis = 0; axis < 2; axis++)
                {
                    float d = axis == 0 ? direction.x : direction.y;
                    float p = axis == 0 ? a.x : a.y;
                    float min = axis == 0 ? box.xMin : box.yMin;
                    float max = axis == 0 ? box.xMax : box.yMax;
                    if (Mathf.Abs(d) < 0.00001f)
                    {
                        if (p < min || p > max)
                        {
                            return new Vector2(1f, -1f);
                        }
                    }
                    else
                    {
                        float entry = (min - p) / d;
                        float exit = (max - p) / d;
                        first = Mathf.Max(first, Mathf.Min(entry, exit));
                        last = Mathf.Min(last, Mathf.Max(entry, exit));
                        if (first > last)
                        {
                            return new Vector2(1f, -1f);
                        }
                    }
                }
                return new Vector2(first, last);
            }

            public static bool Covered(Vector2 a, Vector2 b, List<Rect> areas)
            {
                var pieces = new List<Vector2>();
                foreach (Rect area in areas)
                {
                    Vector2 part = Interval(a, b, area);
                    if (part.x <= 0.00001f && part.y >= 0.99999f)
                    {
                        return true;
                    }
                    if (part.x <= part.y)
                    {
                        pieces.Add(part);
                    }
                }
                pieces.Sort((x, y) => x.x.CompareTo(y.x));
                float cursor = 0f;
                foreach (Vector2 part in pieces)
                {
                    if (part.x > cursor + 0.00001f)
                    {
                        return false;
                    }
                    cursor = Mathf.Max(cursor, part.y);
                    if (cursor >= 0.99999f)
                    {
                        return true;
                    }
                }
                return false;
            }

            public bool SegmentClear(Vector2 a, Vector2 b)
            {
                if (!SafeBounds.HasPoint(a) || !SafeBounds.HasPoint(b))
                {
                    return false;
                }
                return !BlockIndex.SegmentHits(a, b);
            }

            public bool Allowed(Vector2 a, Vector2 b)
            {
                return SegmentClear(a, b) && (!RoadOnly || Covered(a, b, RoadIndex.Candidates(a, b)));
            }

            public Vector2 Position(int x, int y)
            {
                return new Vector2(Offset.x + x * CellSize.x, Offset.y + y * CellSize.y);
            }

            public bool InRegion(int x, int y)
            {
                return x >= 0 && y >= 0 && x < Width && y < Height;
            }

            public bool IsSolid(int x, int y)
            {
                return !InRegion(x, y) || Solid[y * Width + x];
            }

            public RectInt CellRegion(Rect box, bool inclusiveEnd)
            {
                int firstX = Mathf.CeilToInt((box.xMin - Offset.x) / CellSize.x);
                int firstY = Mathf.CeilToInt((box.yMin - Offset.y) / CellSize.y);
                float epsilon = inclusiveEnd ? 0f : 0.00001f;
                int lastX = Mathf.FloorToInt((box.xMax - epsilon - Offset.x) / CellSize.x);
                int lastY = Mathf.FloorToInt((box.yMax - epsilon - Offset.y) / CellSize.y);
                int x0 = Mathf.Max(0, firstX);
                int y0 = Mathf.Max(0, firstY);
                int x1 = Mathf.Min(Width - 1, lastX);
                int y1 = Mathf.Min(Height - 1, lastY);
                if (x1 < x0 || y1 < y0)
                {
                    return new RectInt(0, 0, 0, 0);
                }
                return new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
            }

            public void FillSolid(RectInt region, bool solid)
            {
                for (int y = region.y; y < region.y + region.height; y++)
                {
                    for (int x = region.x; x < region.x + region.width; x++)
                    {
                        Solid[y * Width + x] = solid;
                    }
                }
            }

            public void FillWeight(RectInt region, float weight)
            {
                for (int y = region.y; y < region.y + region.height; y++)
                {
                    for (int x = region.x; x < region.x + region.width; x++)
                    {
                        Weight[y * Width + x] = weight;
                    }
                }
            }

            static readonly int[] DirX = { 1, -1, 0, 0, 1, 1, -1, -1 };
            static readonly int[] DirY = { 0, 0, 1, -1, 1, -1, 1, -1 };

            /// <summary>A*: как AStarGrid2D в режиме «диагональ только без препятствий».</summary>
            public List<Vector2Int> FindPath(Vector2Int from, Vector2Int to)
            {
                var result = new List<Vector2Int>();
                if (IsSolid(from.x, from.y) || IsSolid(to.x, to.y))
                {
                    return result;
                }
                int count = Width * Height;
                var cost = new float[count];
                var parent = new int[count];
                var closed = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    cost[i] = float.PositiveInfinity;
                    parent[i] = -1;
                }
                int start = from.y * Width + from.x;
                int goal = to.y * Width + to.x;
                Vector2 goalPosition = Position(to.x, to.y);
                var open = new MinHeap();
                cost[start] = 0f;
                open.Push(start, Vector2.Distance(Position(from.x, from.y), goalPosition));
                while (open.Count > 0)
                {
                    int current = open.Pop();
                    if (closed[current])
                    {
                        continue;
                    }
                    if (current == goal)
                    {
                        break;
                    }
                    closed[current] = true;
                    int cx = current % Width;
                    int cy = current / Width;
                    Vector2 a = Position(cx, cy);
                    for (int d = 0; d < 8; d++)
                    {
                        int nx = cx + DirX[d];
                        int ny = cy + DirY[d];
                        if (IsSolid(nx, ny))
                        {
                            continue;
                        }
                        if (d >= 4 && (IsSolid(cx + DirX[d], cy) || IsSolid(cx, cy + DirY[d])))
                        {
                            continue;
                        }
                        int next = ny * Width + nx;
                        if (closed[next])
                        {
                            continue;
                        }
                        Vector2 b = Position(nx, ny);
                        if (!Allowed(a, b))
                        {
                            continue;
                        }
                        float candidate = cost[current] + Vector2.Distance(a, b) * Weight[next];
                        if (candidate < cost[next])
                        {
                            cost[next] = candidate;
                            parent[next] = current;
                            open.Push(next, candidate + Vector2.Distance(b, goalPosition));
                        }
                    }
                }
                if (parent[goal] < 0 && goal != start)
                {
                    return result;
                }
                for (int node = goal; node >= 0; node = parent[node])
                {
                    result.Add(new Vector2Int(node % Width, node / Width));
                    if (node == start)
                    {
                        break;
                    }
                }
                result.Reverse();
                return result;
            }
        }

        sealed class MinHeap
        {
            readonly List<int> _items = new List<int>();
            readonly List<float> _keys = new List<float>();

            public int Count { get { return _items.Count; } }

            public void Push(int item, float key)
            {
                _items.Add(item);
                _keys.Add(key);
                int index = _items.Count - 1;
                while (index > 0)
                {
                    int parentIndex = (index - 1) / 2;
                    if (_keys[parentIndex] <= _keys[index])
                    {
                        break;
                    }
                    Swap(index, parentIndex);
                    index = parentIndex;
                }
            }

            public int Pop()
            {
                int result = _items[0];
                int last = _items.Count - 1;
                _items[0] = _items[last];
                _keys[0] = _keys[last];
                _items.RemoveAt(last);
                _keys.RemoveAt(last);
                int index = 0;
                while (true)
                {
                    int left = index * 2 + 1;
                    int right = left + 1;
                    int smallest = index;
                    if (left < _items.Count && _keys[left] < _keys[smallest])
                    {
                        smallest = left;
                    }
                    if (right < _items.Count && _keys[right] < _keys[smallest])
                    {
                        smallest = right;
                    }
                    if (smallest == index)
                    {
                        break;
                    }
                    Swap(index, smallest);
                    index = smallest;
                }
                return result;
            }

            void Swap(int a, int b)
            {
                int item = _items[a];
                _items[a] = _items[b];
                _items[b] = item;
                float key = _keys[a];
                _keys[a] = _keys[b];
                _keys[b] = key;
            }
        }

        MapLayout _layout;
        readonly Dictionary<string, SafeGrid> _profiles = new Dictionary<string, SafeGrid>();
        readonly RectangleIndex _roadIndex = new RectangleIndex();
        RouteResult _cached;
        string _key = "";
        string _mode = "";
        float _lastQuery = -10000f;

        public void Configure(MapLayout layout)
        {
            _layout = layout;
            _profiles.Clear();
            _roadIndex.Configure(new List<Rect>(layout.Roads));
            Clear();
        }

        public void Clear()
        {
            _cached = null;
            _key = "";
            _mode = "";
            _lastQuery = -10000f;
        }

        static Vector2 Xz(Vector3 point)
        {
            return new Vector2(point.x, point.z);
        }

        static Vector3 World(Vector2 point)
        {
            return new Vector3(point.x, 0f, point.y);
        }

        SafeGrid Profile(string mode)
        {
            SafeGrid cached;
            if (_profiles.TryGetValue(mode, out cached))
            {
                return cached;
            }
            var grid = new SafeGrid();
            Rect bounds = _layout.PlayableBounds;
            float clearance = mode == "car" ? 2.3f : (mode == "scooter" ? 0.65f : (mode == "bicycle" ? 0.5f : 0.4f));
            grid.SafeBounds = bounds.Grow(-clearance);
            grid.RoadOnly = mode == "car" || mode == "scooter";
            foreach (Rect obstacle in _layout.Obstacles)
            {
                grid.Blocks.Add(obstacle.Grow(clearance));
            }
            foreach (Rect road in _layout.Roads)
            {
                Rect inside = road.Grow(-clearance);
                if (inside.width > 0f && inside.height > 0f)
                {
                    grid.Roads.Add(inside);
                }
            }
            grid.BlockIndex.Configure(grid.Blocks);
            grid.RoadIndex.Configure(grid.Roads);
            // Подходы к дверям шириной 2 м: пешеходу нужна точность 1 м, дорогам хватает 2 м.
            float step = grid.RoadOnly && Mathf.Max(bounds.width, bounds.height) > 300f ? 2f : 1f;
            grid.Width = Mathf.Max(1, Mathf.CeilToInt(bounds.width / step));
            grid.Height = Mathf.Max(1, Mathf.CeilToInt(bounds.height / step));
            grid.CellSize = new Vector2(bounds.width / grid.Width, bounds.height / grid.Height);
            grid.Offset = bounds.position + grid.CellSize * 0.5f;
            grid.Solid = new bool[grid.Width * grid.Height];
            grid.Weight = new float[grid.Width * grid.Height];
            grid.FillWeight(new RectInt(0, 0, grid.Width, grid.Height), 1f);
            grid.FillSolid(new RectInt(0, 0, grid.Width, grid.Height), true);
            if (grid.RoadOnly)
            {
                foreach (Rect road in grid.Roads)
                {
                    Rect clipped = road.Intersection(grid.SafeBounds);
                    if (clipped.HasArea())
                    {
                        grid.FillSolid(grid.CellRegion(clipped, false), false);
                    }
                }
            }
            else
            {
                grid.FillSolid(grid.CellRegion(grid.SafeBounds, false), false);
                grid.FillWeight(new RectInt(0, 0, grid.Width, grid.Height), 3f);
                foreach (Rect path in _layout.Paths)
                {
                    grid.FillWeight(grid.CellRegion(path, false), 1f);
                }
                foreach (Rect road in _layout.Roads)
                {
                    grid.FillWeight(grid.CellRegion(road, false), 1.15f);
                }
            }
            foreach (Rect block in grid.Blocks)
            {
                grid.FillSolid(grid.CellRegion(block, true), true);
            }
            _profiles[mode] = grid;
            return grid;
        }

        Vector2Int Anchor(Vector2 point, SafeGrid grid, SafeGrid connector)
        {
            if (connector == null)
            {
                connector = grid;
            }
            bool roadPoint = _roadIndex.Contains(point);
            float limit = grid.RoadOnly ? 24f : 5f;
            Vector2 local = new Vector2((point.x - grid.Offset.x) / grid.CellSize.x, (point.y - grid.Offset.y) / grid.CellSize.y);
            var center = new Vector2Int(GS.RoundI(local.x), GS.RoundI(local.y));
            int radius = Mathf.CeilToInt(limit / Mathf.Min(grid.CellSize.x, grid.CellSize.y)) + 1;
            var best = new Vector2Int(-1, -1);
            float bestDistance = limit * limit;
            for (int y = Mathf.Max(0, center.y - radius); y < Mathf.Min(grid.Height, center.y + radius + 1); y++)
            {
                for (int x = Mathf.Max(0, center.x - radius); x < Mathf.Min(grid.Width, center.x + radius + 1); x++)
                {
                    if (grid.IsSolid(x, y))
                    {
                        continue;
                    }
                    Vector2 candidate = grid.Position(x, y);
                    float distance = (point - candidate).sqrMagnitude;
                    if (distance >= bestDistance || !connector.SegmentClear(point, candidate))
                    {
                        continue;
                    }
                    if (grid.RoadOnly && roadPoint && !SafeGrid.Covered(point, candidate, _roadIndex.Candidates(point, candidate)))
                    {
                        continue;
                    }
                    best = new Vector2Int(x, y);
                    bestDistance = distance;
                }
            }
            return best;
        }

        static RouteResult NoRoute()
        {
            return new RouteResult { Status = "no_route" };
        }

        public RouteResult Route(Vector3 start, Vector3 target, string mode)
        {
            Rect bounds = _layout != null ? _layout.PlayableBounds : new Rect();
            if (_layout == null || bounds.width <= 1f || bounds.height <= 1f || !GS.Finite(start) || !GS.Finite(target))
            {
                return NoRoute();
            }
            if (mode == "airplane")
            {
                // Воздушный курс — направление, а не обещание полёта без препятствий.
                var course = new RouteResult { Status = "ok", WalkLast = true, Airborne = true, Access = target, Distance = Vector3.Distance(start, target) };
                course.Points.Add(World(Xz(start)));
                course.Points.Add(World(Xz(target)));
                return course;
            }
            SafeGrid grid = Profile(mode);
            Vector2 a = Xz(start);
            Vector2 b = Xz(target);
            // Маршрут машины заканчивается на дороге; последний отрезок до двери — пешком.
            SafeGrid targetGrid = grid.RoadOnly && !_roadIndex.Contains(b) ? Profile("walking") : grid;
            if (!grid.SegmentClear(a, a) || !targetGrid.SegmentClear(b, b))
            {
                return NoRoute();
            }
            if (Vector2.Distance(a, b) < 0.1f)
            {
                var arrived = new RouteResult { Status = "arrived" };
                arrived.Points.Add(World(b));
                return arrived;
            }
            Vector2Int fromId = Anchor(a, grid, null);
            Vector2Int toId = Anchor(b, grid, targetGrid);
            if (fromId.x < 0 || toId.x < 0)
            {
                return NoRoute();
            }
            List<Vector2Int> ids = grid.FindPath(fromId, toId);
            if (ids.Count == 0)
            {
                return NoRoute();
            }
            var points = new List<Vector3> { World(a) };
            Vector2 previous = grid.Position(ids[0].x, ids[0].y);
            foreach (Vector2Int id in ids)
            {
                Vector2 point = grid.Position(id.x, id.y);
                if (!grid.Allowed(previous, point))
                {
                    return NoRoute();
                }
                Vector3 next = World(point);
                if (Vector3.Distance(points[points.Count - 1], next) > 0.01f)
                {
                    points.Add(next);
                }
                previous = point;
            }
            Vector3 access = World(grid.Position(toId.x, toId.y));
            if (Vector3.Distance(points[points.Count - 1], World(b)) > 0.01f)
            {
                points.Add(World(b));
            }
            points = Simplify(points, grid);
            bool walkLast = grid.RoadOnly && !SafeGrid.Covered(Xz(access), b, _roadIndex.Candidates(Xz(access), b));
            return new RouteResult { Points = points, Distance = Length(points), Status = "ok", WalkLast = walkLast, Access = access };
        }

        static List<Vector3> Simplify(List<Vector3> source, SafeGrid grid)
        {
            var result = new List<Vector3>();
            foreach (Vector3 point in source)
            {
                result.Add(point);
                while (result.Count >= 3)
                {
                    int last = result.Count - 1;
                    Vector2 a = Xz(result[last - 2]);
                    Vector2 b = Xz(result[last - 1]);
                    Vector2 c = Xz(result[last]);
                    Vector2 first = b - a;
                    Vector2 second = c - b;
                    if (Vector2.Dot(first, second) < 0f || Mathf.Abs(first.x * second.y - first.y * second.x) > 0.0001f)
                    {
                        break;
                    }
                    if (!grid.SegmentClear(a, c))
                    {
                        break;
                    }
                    if (grid.RoadOnly && !SafeGrid.Covered(a, c, grid.RoadIndex.Candidates(a, c)))
                    {
                        break;
                    }
                    result.RemoveAt(last - 1);
                }
            }
            return result;
        }

        static float Length(List<Vector3> points)
        {
            float distance = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                distance += Vector3.Distance(points[i - 1], points[i]);
            }
            return distance;
        }

        static void Projection(Vector3 position, List<Vector3> points, out float bestDistance, out int bestIndex, out Vector3 bestPoint)
        {
            bestDistance = float.PositiveInfinity;
            bestIndex = 0;
            bestPoint = position;
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector3 a = points[i];
                Vector3 delta = points[i + 1] - a;
                float progress = Mathf.Clamp01(Vector3.Dot(position - a, delta) / Mathf.Max(delta.sqrMagnitude, 0.00001f));
                Vector3 point = a + delta * progress;
                float distance = Vector3.Distance(position, point);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                    bestPoint = point;
                }
            }
        }

        public RouteResult Guidance(Vector3 position, Vector3 target, string key, string mode)
        {
            if (string.IsNullOrEmpty(key))
            {
                Clear();
                return new RouteResult { Status = "idle" };
            }
            if (mode == "airplane")
            {
                RouteResult course = Route(position, target, mode);
                if (course.Status == "no_route")
                {
                    course.Hint = "Нет воздушного курса";
                    return course;
                }
                bool nearby = Vector2.Distance(Xz(position), Xz(target)) <= 12f;
                course.Hint = nearby ? "Над адресом · посадка рядом, затем пешком" : "Воздушный курс · облетайте здания";
                return course;
            }
            position.y = 0f;
            target.y = 0f;
            float now = Time.realtimeSinceStartup * 1000f;
            bool changed = key != _key || mode != _mode;
            bool needsQuery = changed || _cached == null;
            List<Vector3> oldPoints = _cached != null ? _cached.Points : new List<Vector3>();
            if (oldPoints.Count > 1)
            {
                float oldDistance;
                int oldIndex;
                Vector3 oldNearest;
                Projection(position, oldPoints, out oldDistance, out oldIndex, out oldNearest);
                needsQuery = needsQuery || oldDistance > (mode == "car" || mode == "scooter" ? 6f : 3f);
                needsQuery = needsQuery || !Profile(mode).SegmentClear(Xz(position), Xz(oldNearest));
            }
            else if (_cached != null)
            {
                needsQuery = needsQuery || Vector3.Distance(position, target) > 0.5f;
            }
            if (needsQuery && (changed || now - _lastQuery >= 400f))
            {
                _cached = Route(position, target, mode);
                _key = key;
                _mode = mode;
                _lastQuery = now;
            }
            List<Vector3> points = _cached != null ? _cached.Points : new List<Vector3>();
            if (points.Count == 0)
            {
                return new RouteResult { Status = "no_route", Hint = "Путь не найден · выберите другую улицу" };
            }
            var trimmed = new List<Vector3> { position };
            if (points.Count > 1)
            {
                float nearestDistance;
                int nearestIndex;
                Vector3 nearestPoint;
                Projection(position, points, out nearestDistance, out nearestIndex, out nearestPoint);
                if (!Profile(mode).SegmentClear(Xz(position), Xz(nearestPoint)))
                {
                    return new RouteResult { Status = "recalculating", Hint = "Перестраиваем маршрут…" };
                }
                if (Vector3.Distance(position, nearestPoint) > 0.1f)
                {
                    trimmed.Add(nearestPoint);
                }
                for (int i = nearestIndex + 1; i < points.Count; i++)
                {
                    if (Vector3.Distance(trimmed[trimmed.Count - 1], points[i]) > 0.1f)
                    {
                        trimmed.Add(points[i]);
                    }
                }
            }
            string hint = TurnHint(trimmed);
            if (Vector3.Distance(position, target) <= 3f)
            {
                hint = mode == "car" || mode == "scooter" || mode == "bicycle" ? "Остановитесь · F — выйти, затем E" : "Вы у точки · E — действие";
            }
            else if (_cached.WalkLast)
            {
                hint += " · от дороги до входа — пешком";
            }
            return new RouteResult { Points = trimmed, Distance = Length(trimmed), Status = "ok", Hint = hint, WalkLast = _cached.WalkLast, Access = _cached.Access };
        }

        static string TurnHint(List<Vector3> points)
        {
            float distance = 0f;
            for (int i = 1; i < points.Count - 1; i++)
            {
                Vector2 first = Xz(points[i] - points[i - 1]);
                Vector2 second = Xz(points[i + 1] - points[i]);
                distance += first.magnitude;
                if (first.magnitude < 1.5f || second.magnitude < 1.5f)
                {
                    continue;
                }
                float angle = GS.AngleTo(first, second);
                if (Mathf.Abs(angle) >= 0.6f)
                {
                    return string.Format("Через {0} м — {1}", Mathf.Max(1, GS.RoundI(distance)), angle > 0f ? "направо" : "налево");
                }
            }
            return "Следуйте по выделенному маршруту";
        }
    }
}
