using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Оформление интерфейса (IMGUI): палитра hud.gd, скруглённые панели, кнопки.
    /// Весь интерфейс рисуется в «виртуальных» координатах 1280×720 и масштабируется под окно.
    /// </summary>
    public static class UiKit
    {
        public static readonly Color Ink = GS.Hex("243b3a");
        public static readonly Color Muted = GS.Hex("73817c");
        public static readonly Color Cream = GS.Hex("fffaf0");
        public static readonly Color Paper = GS.Hex("eee8d9");
        public static readonly Color Teal = GS.Hex("247b72");
        public static readonly Color Gold = GS.Hex("e8b653");
        public static readonly Color EventOrange = GS.Hex("ad571f");
        public static readonly Color EventPaper = GS.Hex("fff0d9");
        public static readonly Color Danger = GS.Hex("b54a3c");

        public const float BaseWidth = 1280f;
        public const float BaseHeight = 720f;

        static Font _font;
        static readonly Dictionary<string, GUIStyle> Styles = new Dictionary<string, GUIStyle>();
        public static System.Action Click;

        public static float Scale { get; private set; }
        public static float Width { get { return Screen.width / Scale; } }
        public static float Height { get { return Screen.height / Scale; } }

        public static void Begin()
        {
            Scale = Mathf.Max(0.5f, Mathf.Min(Screen.width / BaseWidth, Screen.height / BaseHeight));
            GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
            if (_font == null)
            {
                _font = Fonts.Main;
            }
        }

        /// <summary>Скруглённая панель цвета color.</summary>
        public static void Panel(Rect rect, Color color, bool small = false)
        {
            if (Event.current.type != EventType.Repaint || rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }
            float radius = Mathf.Min(small ? 10f : 18f, Mathf.Min(rect.width, rect.height) * 0.5f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, radius);
        }

        public static void Outline(Rect rect, Color color, float width, bool small = false)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }
            float radius = Mathf.Min(small ? 10f : 18f, Mathf.Min(rect.width, rect.height) * 0.5f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, width, radius);
        }

        public static void Shadowed(Rect rect, Color color)
        {
            Panel(new Rect(rect.x, rect.y + 4f, rect.width, rect.height), new Color(0f, 0f, 0f, 0.16f));
            Panel(rect, color);
        }

        public static void Dim(float alpha = 0.45f)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }
            Color previous = GUI.color;
            GUI.color = new Color(0.08f, 0.13f, 0.13f, alpha);
            GUI.DrawTexture(new Rect(0f, 0f, Width, Height), Texture2D.whiteTexture);
            GUI.color = previous;
        }

        static GUIStyle Style(string key, int size)
        {
            GUIStyle style;
            if (!Styles.TryGetValue(key + size, out style))
            {
                style = new GUIStyle(GUI.skin.label);
                style.font = _font;
                style.fontSize = size;
                style.richText = false;
                style.padding = new RectOffset(0, 0, 0, 0);
                style.margin = new RectOffset(0, 0, 0, 0);
                Styles[key + size] = style;
            }
            return style;
        }

        public static GUIStyle Text(int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft, bool wrap = true, bool bold = false)
        {
            GUIStyle style = Style(bold ? "bold" : "text", size);
            style.normal.textColor = color;
            style.alignment = anchor;
            style.wordWrap = wrap;
            style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            return style;
        }

        public static void Label(Rect rect, string text, int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft, bool wrap = true, bool bold = false)
        {
            GUI.Label(rect, text ?? "", Text(size, color, anchor, wrap, bold));
        }

        public static float TextHeight(string text, int size, float width, bool bold = false)
        {
            return Text(size, Ink, TextAnchor.UpperLeft, true, bold).CalcHeight(new GUIContent(text ?? ""), width);
        }

        public static float TextWidth(string text, int size, bool bold = false)
        {
            return Text(size, Ink, TextAnchor.UpperLeft, false, bold).CalcSize(new GUIContent(text ?? "")).x;
        }

        /// <summary>Кнопка в стиле hud.gd. secondary — светлая с рамкой.</summary>
        public static bool Button(Rect rect, string text, bool secondary = false, bool enabled = true, int size = 17)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            Color fill = secondary ? (hover ? GS.Hex("e4dccb") : Paper) : (hover ? GS.Hex("2d9083") : Teal);
            if (!enabled)
            {
                fill = GS.Hex("d7d2c5");
            }
            Panel(rect, fill, true);
            Label(rect, text, size, enabled ? (secondary ? Ink : Cream) : Muted, TextAnchor.MiddleCenter, false, true);
            if (!enabled)
            {
                return false;
            }
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                e.Use();
                if (Click != null)
                {
                    Click();
                }
                return true;
            }
            return false;
        }

        /// <summary>Круглая метка с номером слота (быстрый выбор заказа).</summary>
        public static void NumberBadge(Rect rect, string text)
        {
            if (Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, Ink, 0f, rect.width * 0.5f);
            }
            Label(rect, text, 13, Cream, TextAnchor.MiddleCenter, false, true);
        }

        public static void Bar(Rect rect, float fraction, Color fill, Color back)
        {
            Panel(rect, back, true);
            if (fraction > 0.001f)
            {
                Panel(new Rect(rect.x, rect.y, Mathf.Max(rect.height, rect.width * Mathf.Clamp01(fraction)), rect.height), fill, true);
            }
        }

        public static Rect Centered(float width, float height)
        {
            width = Mathf.Min(width, Width - 24f);
            height = Mathf.Min(height, Height - 24f);
            return new Rect((Width - width) * 0.5f, (Height - height) * 0.5f, width, height);
        }

        public static string TextField(Rect rect, string value, int maxLength, string controlName)
        {
            Panel(rect, Cream, true);
            GUIStyle style = Text(17, Ink, TextAnchor.MiddleLeft, false);
            var field = new GUIStyle(style);
            field.padding = new RectOffset(12, 12, 4, 4);
            field.normal.background = null;
            field.focused.background = null;
            field.focused.textColor = Ink;
            field.hover.textColor = Ink;
            GUI.SetNextControlName(controlName);
            return GUI.TextField(rect, value ?? "", maxLength, field);
        }
    }

    /// <summary>Рисование фигур через GL в пикселях экрана — для мини-карты, прицела и иллюстраций.</summary>
    public static class Painter
    {
        static Material _material;
        static Rect _clip;
        static float _scale = 1f;

        static Material Material
        {
            get
            {
                if (_material == null)
                {
                    Shader shader = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Sprites/Default");
                    _material = new Material(shader);
                    _material.hideFlags = HideFlags.HideAndDontSave;
                    _material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    _material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    _material.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                    _material.SetInt("_ZWrite", 0);
                    _material.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                }
                return _material;
            }
        }

        /// <summary>Начать рисование в области rect (координаты интерфейса). Всё за её пределами обрезается.</summary>
        public static bool Begin(Rect rect)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return false;
            }
            _scale = UiKit.Scale;
            _clip = rect;
            float px = rect.x * _scale;
            float py = rect.y * _scale;
            float pw = rect.width * _scale;
            float ph = rect.height * _scale;
            GL.PushMatrix();
            Material.SetPass(0);
            GL.Viewport(new Rect(px, Screen.height - py - ph, pw, ph));
            GL.LoadPixelMatrix(rect.x, rect.xMax, rect.yMax, rect.y);
            return true;
        }

        public static void End()
        {
            GL.Viewport(new Rect(0f, 0f, Screen.width, Screen.height));
            GL.PopMatrix();
        }

        public static void Rect(Rect rect, Color color)
        {
            GL.Begin(GL.QUADS);
            GL.Color(color);
            GL.Vertex3(rect.xMin, rect.yMin, 0f);
            GL.Vertex3(rect.xMax, rect.yMin, 0f);
            GL.Vertex3(rect.xMax, rect.yMax, 0f);
            GL.Vertex3(rect.xMin, rect.yMax, 0f);
            GL.End();
        }

        public static void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            GL.Begin(GL.QUADS);
            GL.Color(color);
            GL.Vertex3(a.x, a.y, 0f);
            GL.Vertex3(b.x, b.y, 0f);
            GL.Vertex3(c.x, c.y, 0f);
            GL.Vertex3(d.x, d.y, 0f);
            GL.End();
        }

        public static void RectOutline(Rect rect, Color color, float width)
        {
            Rect(new Rect(rect.xMin, rect.yMin, rect.width, width), color);
            Rect(new Rect(rect.xMin, rect.yMax - width, rect.width, width), color);
            Rect(new Rect(rect.xMin, rect.yMin, width, rect.height), color);
            Rect(new Rect(rect.xMax - width, rect.yMin, width, rect.height), color);
        }

        public static void Line(Vector2 a, Vector2 b, Color color, float width)
        {
            Vector2 direction = b - a;
            float length = direction.magnitude;
            if (length < 0.0001f)
            {
                return;
            }
            Vector2 normal = new Vector2(-direction.y, direction.x) / length * (width * 0.5f);
            Quad(a + normal, b + normal, b - normal, a - normal, color);
        }

        public static void Polygon(IList<Vector2> points, Color color)
        {
            if (points.Count < 3)
            {
                return;
            }
            GL.Begin(GL.TRIANGLES);
            GL.Color(color);
            for (int index = 1; index < points.Count - 1; index++)
            {
                GL.Vertex3(points[0].x, points[0].y, 0f);
                GL.Vertex3(points[index].x, points[index].y, 0f);
                GL.Vertex3(points[index + 1].x, points[index + 1].y, 0f);
            }
            GL.End();
        }

        /// <summary>Невыпуклый многоугольник вокруг центра (иконка самолёта): веер из центра.</summary>
        public static void Fan(Vector2 center, IList<Vector2> points, Color color)
        {
            GL.Begin(GL.TRIANGLES);
            GL.Color(color);
            for (int index = 0; index < points.Count; index++)
            {
                Vector2 a = points[index];
                Vector2 b = points[(index + 1) % points.Count];
                GL.Vertex3(center.x, center.y, 0f);
                GL.Vertex3(a.x, a.y, 0f);
                GL.Vertex3(b.x, b.y, 0f);
            }
            GL.End();
        }

        public static void Circle(Vector2 center, float radius, Color color, int segments = 24)
        {
            GL.Begin(GL.TRIANGLES);
            GL.Color(color);
            for (int index = 0; index < segments; index++)
            {
                float a = GS.TAU * index / segments;
                float b = GS.TAU * (index + 1) / segments;
                GL.Vertex3(center.x, center.y, 0f);
                GL.Vertex3(center.x + Mathf.Cos(a) * radius, center.y + Mathf.Sin(a) * radius, 0f);
                GL.Vertex3(center.x + Mathf.Cos(b) * radius, center.y + Mathf.Sin(b) * radius, 0f);
            }
            GL.End();
        }

        public static void Arc(Vector2 center, float radius, Color color, float width, int segments = 24)
        {
            for (int index = 0; index < segments; index++)
            {
                float a = GS.TAU * index / segments;
                float b = GS.TAU * (index + 1) / segments;
                Line(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, center + new Vector2(Mathf.Cos(b), Mathf.Sin(b)) * radius, color, width);
            }
        }
    }
}
