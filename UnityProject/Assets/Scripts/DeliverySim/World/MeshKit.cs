using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Процедурные меши вместо BoxMesh/CylinderMesh/SphereMesh/TorusMesh из Godot.
    /// Все фигуры симметричны по Z, поэтому их можно использовать без отражения.
    /// </summary>
    public static class MeshKit
    {
        static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        sealed class Builder
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<int> Triangles = new List<int>();

            public int Add(Vector3 position, Vector3 normal)
            {
                Vertices.Add(position);
                Normals.Add(normal);
                return Vertices.Count - 1;
            }

            /// <summary>Треугольник с проверкой обхода: лицевая сторона смотрит по outward.</summary>
            public void Tri(int a, int b, int c, Vector3 outward)
            {
                Vector3 normal = Vector3.Cross(Vertices[b] - Vertices[a], Vertices[c] - Vertices[a]);
                if (Vector3.Dot(normal, outward) < 0f)
                {
                    Triangles.Add(a);
                    Triangles.Add(c);
                    Triangles.Add(b);
                }
                else
                {
                    Triangles.Add(a);
                    Triangles.Add(b);
                    Triangles.Add(c);
                }
            }

            public void Quad(int a, int b, int c, int d, Vector3 outward)
            {
                Tri(a, b, c, outward);
                Tri(a, c, d, outward);
            }

            public Mesh Build(string name)
            {
                var mesh = new Mesh { name = name };
                if (Vertices.Count > 65000)
                {
                    mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                }
                mesh.SetVertices(Vertices);
                mesh.SetNormals(Normals);
                mesh.SetTriangles(Triangles, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        static Mesh Cached(string key, System.Func<Mesh> create)
        {
            Mesh mesh;
            if (!Cache.TryGetValue(key, out mesh) || mesh == null)
            {
                mesh = create();
                Cache[key] = mesh;
            }
            return mesh;
        }

        /// <summary>Единичный куб (1×1×1), масштабируется матрицей.</summary>
        public static Mesh UnitBox()
        {
            return Cached("unit_box", () =>
            {
                var b = new Builder();
                Vector3[] normals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
                foreach (Vector3 n in normals)
                {
                    Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
                    Vector3 v = Vector3.Cross(n, u);
                    Vector3 c = n * 0.5f;
                    int i0 = b.Add(c - u * 0.5f - v * 0.5f, n);
                    int i1 = b.Add(c + u * 0.5f - v * 0.5f, n);
                    int i2 = b.Add(c + u * 0.5f + v * 0.5f, n);
                    int i3 = b.Add(c - u * 0.5f + v * 0.5f, n);
                    b.Quad(i0, i1, i2, i3, n);
                }
                return b.Build("Box");
            });
        }

        /// <summary>Скруглённый параллелепипед — порт rounded_geometry.gd.</summary>
        public static Mesh RoundedBox(Vector3 size, float radius, int segments)
        {
            Vector3 dimensions = new Vector3(Mathf.Max(size.x, 0.001f), Mathf.Max(size.y, 0.001f), Mathf.Max(size.z, 0.001f));
            Vector3 half = dimensions * 0.5f;
            float bevel = Mathf.Clamp(radius, 0.0001f, Mathf.Min(half.x, Mathf.Min(half.y, half.z)) * 0.98f);
            int steps = Mathf.Clamp(segments, 1, 6);
            string key = string.Format("rbox_{0:F3}_{1:F3}_{2:F3}_{3:F3}_{4}", dimensions.x, dimensions.y, dimensions.z, bevel, steps);
            return Cached(key, () =>
            {
                Vector3 core = half - Vector3.one * bevel;
                var b = new Builder();
                var faces = new[]
                {
                    new { N = Vector3.right, U = Vector3.forward, V = Vector3.up, D = half.x, HU = half.z, HV = half.y },
                    new { N = Vector3.left, U = Vector3.forward, V = Vector3.up, D = half.x, HU = half.z, HV = half.y },
                    new { N = Vector3.up, U = Vector3.right, V = Vector3.forward, D = half.y, HU = half.x, HV = half.z },
                    new { N = Vector3.down, U = Vector3.right, V = Vector3.forward, D = half.y, HU = half.x, HV = half.z },
                    new { N = Vector3.forward, U = Vector3.right, V = Vector3.up, D = half.z, HU = half.x, HV = half.y },
                    new { N = Vector3.back, U = Vector3.right, V = Vector3.up, D = half.z, HU = half.x, HV = half.y },
                };
                foreach (var face in faces)
                {
                    List<float> us = Coordinates(face.HU, bevel, steps);
                    List<float> vs = Coordinates(face.HV, bevel, steps);
                    Vector3 origin = face.N * face.D;
                    var grid = new int[us.Count, vs.Count];
                    for (int iu = 0; iu < us.Count; iu++)
                    {
                        for (int iv = 0; iv < vs.Count; iv++)
                        {
                            Vector3 point = origin + face.U * us[iu] + face.V * vs[iv];
                            Vector3 closest = new Vector3(Mathf.Clamp(point.x, -core.x, core.x), Mathf.Clamp(point.y, -core.y, core.y), Mathf.Clamp(point.z, -core.z, core.z));
                            Vector3 outward = (point - closest).normalized;
                            if (outward.sqrMagnitude < 0.5f)
                            {
                                outward = face.N;
                            }
                            grid[iu, iv] = b.Add(closest + outward * bevel, outward);
                        }
                    }
                    for (int iu = 0; iu < us.Count - 1; iu++)
                    {
                        for (int iv = 0; iv < vs.Count - 1; iv++)
                        {
                            int a = grid[iu, iv];
                            int c = grid[iu + 1, iv + 1];
                            Vector3 outward = (b.Normals[a] + b.Normals[c]).normalized;
                            b.Quad(a, grid[iu + 1, iv], c, grid[iu, iv + 1], outward.sqrMagnitude > 0.1f ? outward : face.N);
                        }
                    }
                }
                return b.Build("RoundedBox");
            });
        }

        static List<float> Coordinates(float halfExtent, float bevel, int steps)
        {
            var values = new List<float>();
            for (int index = 0; index <= steps; index++)
            {
                values.Add(-halfExtent + bevel * index / steps);
            }
            for (int index = 0; index <= steps; index++)
            {
                values.Add(halfExtent - bevel + bevel * index / steps);
            }
            return values;
        }

        /// <summary>Цилиндр/конус высотой height вдоль Y, центр в нуле.</summary>
        public static Mesh Cylinder(float topRadius, float bottomRadius, float height, int segments)
        {
            string key = string.Format("cyl_{0:F3}_{1:F3}_{2:F3}_{3}", topRadius, bottomRadius, height, segments);
            return Cached(key, () =>
            {
                var b = new Builder();
                float half = height * 0.5f;
                float slope = (bottomRadius - topRadius) / Mathf.Max(height, 0.0001f);
                for (int i = 0; i < segments; i++)
                {
                    float a0 = GS.TAU * i / segments;
                    float a1 = GS.TAU * (i + 1) / segments;
                    Vector3 d0 = new Vector3(Mathf.Sin(a0), 0f, Mathf.Cos(a0));
                    Vector3 d1 = new Vector3(Mathf.Sin(a1), 0f, Mathf.Cos(a1));
                    Vector3 n0 = (d0 + Vector3.up * slope).normalized;
                    Vector3 n1 = (d1 + Vector3.up * slope).normalized;
                    int t0 = b.Add(d0 * topRadius + Vector3.up * half, n0);
                    int t1 = b.Add(d1 * topRadius + Vector3.up * half, n1);
                    int b0 = b.Add(d0 * bottomRadius - Vector3.up * half, n0);
                    int b1 = b.Add(d1 * bottomRadius - Vector3.up * half, n1);
                    Vector3 outward = (d0 + d1).normalized;
                    if (topRadius > 0.0001f)
                    {
                        b.Tri(t0, b0, t1, outward);
                    }
                    if (bottomRadius > 0.0001f)
                    {
                        b.Tri(t1, b0, b1, outward);
                    }
                    if (topRadius > 0.0001f)
                    {
                        int c = b.Add(Vector3.up * half, Vector3.up);
                        int e0 = b.Add(d0 * topRadius + Vector3.up * half, Vector3.up);
                        int e1 = b.Add(d1 * topRadius + Vector3.up * half, Vector3.up);
                        b.Tri(c, e0, e1, Vector3.up);
                    }
                    if (bottomRadius > 0.0001f)
                    {
                        int c = b.Add(-Vector3.up * half, Vector3.down);
                        int e0 = b.Add(d0 * bottomRadius - Vector3.up * half, Vector3.down);
                        int e1 = b.Add(d1 * bottomRadius - Vector3.up * half, Vector3.down);
                        b.Tri(c, e0, e1, Vector3.down);
                    }
                }
                return b.Build("Cylinder");
            });
        }

        /// <summary>Сфера диаметром 1 (radius 0.5), как SphereMesh 16×8 в Godot.</summary>
        public static Mesh Sphere()
        {
            return Cached("sphere", () =>
            {
                var b = new Builder();
                const int radial = 16;
                const int rings = 8;
                var index = new int[radial + 1, rings + 1];
                for (int r = 0; r <= rings; r++)
                {
                    float v = (float)r / rings;
                    float phi = v * Mathf.PI;
                    for (int s = 0; s <= radial; s++)
                    {
                        float theta = GS.TAU * s / radial;
                        Vector3 normal = new Vector3(Mathf.Sin(phi) * Mathf.Sin(theta), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Cos(theta));
                        index[s, r] = b.Add(normal * 0.5f, normal);
                    }
                }
                for (int r = 0; r < rings; r++)
                {
                    for (int s = 0; s < radial; s++)
                    {
                        Vector3 outward = (b.Normals[index[s, r]] + b.Normals[index[s + 1, r + 1]]).normalized;
                        if (r == 0)
                        {
                            b.Tri(index[s, r], index[s, r + 1], index[s + 1, r + 1], b.Normals[index[s, r + 1]] + Vector3.up);
                        }
                        else if (r == rings - 1)
                        {
                            b.Tri(index[s, r], index[s, r + 1], index[s + 1, r], b.Normals[index[s, r]] + Vector3.down);
                        }
                        else
                        {
                            b.Quad(index[s, r], index[s, r + 1], index[s + 1, r + 1], index[s + 1, r], outward);
                        }
                    }
                }
                return b.Build("Sphere");
            });
        }

        /// <summary>Капсула радиусом 0.5 и высотой 2 (вместе с полусферами), как CapsuleMesh в Godot.</summary>
        public static Mesh Capsule()
        {
            return Cached("capsule", () =>
            {
                var b = new Builder();
                const int radial = 16;
                const int capRings = 4;
                var rows = new List<KeyValuePair<float, float>>();
                for (int r = 0; r <= capRings; r++)
                {
                    float phi = (float)r / capRings * Mathf.PI * 0.5f;
                    rows.Add(new KeyValuePair<float, float>(0.5f + Mathf.Cos(phi) * 0.5f, Mathf.Sin(phi) * 0.5f));
                }
                for (int r = capRings; r >= 0; r--)
                {
                    float phi = (float)r / capRings * Mathf.PI * 0.5f;
                    rows.Add(new KeyValuePair<float, float>(-0.5f - Mathf.Cos(phi) * 0.5f, Mathf.Sin(phi) * 0.5f));
                }
                var index = new int[radial + 1, rows.Count];
                for (int r = 0; r < rows.Count; r++)
                {
                    float y = rows[r].Key;
                    float radius = rows[r].Value;
                    float centerY = y >= 0f ? 0.5f : -0.5f;
                    for (int s = 0; s <= radial; s++)
                    {
                        float theta = GS.TAU * s / radial;
                        Vector3 position = new Vector3(Mathf.Sin(theta) * radius, y, Mathf.Cos(theta) * radius);
                        Vector3 normal = (position - new Vector3(0f, centerY, 0f)).normalized;
                        if (normal.sqrMagnitude < 0.5f)
                        {
                            normal = new Vector3(Mathf.Sin(theta), 0f, Mathf.Cos(theta));
                        }
                        index[s, r] = b.Add(position, normal);
                    }
                }
                for (int r = 0; r < rows.Count - 1; r++)
                {
                    for (int s = 0; s < radial; s++)
                    {
                        Vector3 outward = b.Normals[index[s, r]] + b.Normals[index[s + 1, r + 1]];
                        if (outward.sqrMagnitude < 0.01f)
                        {
                            outward = new Vector3(b.Vertices[index[s, r + 1]].x, 0f, b.Vertices[index[s, r + 1]].z);
                        }
                        b.Quad(index[s, r], index[s, r + 1], index[s + 1, r + 1], index[s + 1, r], outward);
                    }
                }
                return b.Build("Capsule");
            });
        }

        /// <summary>Тор в плоскости XZ, как TorusMesh в Godot.</summary>
        public static Mesh Torus(float innerRadius, float outerRadius, int rings, int ringSegments)
        {
            string key = string.Format("torus_{0:F3}_{1:F3}_{2}_{3}", innerRadius, outerRadius, rings, ringSegments);
            return Cached(key, () =>
            {
                var b = new Builder();
                float tube = (outerRadius - innerRadius) * 0.5f;
                float center = innerRadius + tube;
                var index = new int[rings + 1, ringSegments + 1];
                for (int i = 0; i <= rings; i++)
                {
                    float a = GS.TAU * i / rings;
                    Vector3 direction = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    for (int j = 0; j <= ringSegments; j++)
                    {
                        float t = GS.TAU * j / ringSegments;
                        Vector3 normal = direction * Mathf.Cos(t) + Vector3.up * Mathf.Sin(t);
                        index[i, j] = b.Add(direction * center + normal * tube, normal);
                    }
                }
                for (int i = 0; i < rings; i++)
                {
                    for (int j = 0; j < ringSegments; j++)
                    {
                        Vector3 outward = b.Normals[index[i, j]] + b.Normals[index[i + 1, j + 1]];
                        b.Quad(index[i, j], index[i + 1, j], index[i + 1, j + 1], index[i, j + 1], outward);
                    }
                }
                return b.Build("Torus");
            });
        }

        /// <summary>Двускатная крыша домика из house() в world.gd (координаты Godot, переведённые в Unity).</summary>
        public static Mesh HouseRoof()
        {
            return Cached("house_roof", () =>
            {
                var b = new Builder();
                Vector3[] points =
                {
                    new Vector3(-6f, 6.4f, -8f), new Vector3(6f, 6.4f, -8f), new Vector3(0f, 9.5f, -8f),
                    new Vector3(6f, 6.4f, 8f), new Vector3(-6f, 6.4f, 8f), new Vector3(0f, 9.5f, 8f),
                    new Vector3(-6f, 6.4f, 8f), new Vector3(-6f, 6.4f, -8f), new Vector3(0f, 9.5f, -8f),
                    new Vector3(-6f, 6.4f, 8f), new Vector3(0f, 9.5f, -8f), new Vector3(0f, 9.5f, 8f),
                    new Vector3(6f, 6.4f, -8f), new Vector3(6f, 6.4f, 8f), new Vector3(0f, 9.5f, 8f),
                    new Vector3(6f, 6.4f, -8f), new Vector3(0f, 9.5f, 8f), new Vector3(0f, 9.5f, -8f),
                };
                Vector3 interior = new Vector3(0f, 7.2f, 0f);
                for (int i = 0; i < points.Length; i += 3)
                {
                    Vector3 a = points[i];
                    Vector3 c1 = points[i + 1];
                    Vector3 c2 = points[i + 2];
                    Vector3 middle = (a + c1 + c2) / 3f;
                    Vector3 outward = middle - interior;
                    if (Mathf.Abs(middle.z) > 7.9f)
                    {
                        outward = new Vector3(0f, 0f, Mathf.Sign(middle.z));
                    }
                    else
                    {
                        outward = new Vector3(outward.x, Mathf.Abs(outward.x) * 6f / 3.1f, 0f);
                    }
                    Vector3 normal = Vector3.Cross(c1 - a, c2 - a).normalized;
                    if (Vector3.Dot(normal, outward) < 0f)
                    {
                        normal = -normal;
                    }
                    int ia = b.Add(a, normal);
                    int ib = b.Add(c1, normal);
                    int ic = b.Add(c2, normal);
                    b.Tri(ia, ib, ic, outward);
                }
                return b.Build("HouseRoof");
            });
        }
    }
}
