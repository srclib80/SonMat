using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace SonMat.App
{
    /// <summary>UI Toolkit 런타임 구성 도우미. 시안(844×390 가로) 단위 그대로 쓴다.</summary>
    public static class Ui
    {
        // ---- 색 (시안 팔레트) ----
        public static readonly Color Ink = Hex("#F2F8FB");
        public static readonly Color Sub = Hex("#B9D3DE");
        public static readonly Color Soft = Hex("#CFE3EC");
        public static readonly Color Faint = Hex("#8FAAB7");
        public static readonly Color Line = Hex("#3E6378");
        public static readonly Color Deep = Hex("#06263A");
        public static readonly Color Panel = Hex("#082F47");
        public static readonly Color Field = Hex("#0D3B57");
        public static readonly Color Stage = Hex("#0E4A6B");
        public static readonly Color StageFloor = Hex("#1A5878");
        public static readonly Color Track = Hex("#123F5A");
        public static readonly Color Coral = Hex("#FF8A5B");
        public static readonly Color CoralInk = Hex("#2A1206");
        public static readonly Color Mint = Hex("#7BE0A0");
        public static readonly Color Amber = Hex("#FFB347");
        public static readonly Color AmberInk = Hex("#2A1606");
        public static readonly Color Link = Hex("#9FE3F0");
        public static readonly Color CamBlack = Hex("#0B0F12");
        public static readonly Color Glass = new(4 / 255f, 22 / 255f, 36 / 255f, 0.72f);
        public static readonly Color GlassBorder = new(1f, 1f, 1f, 0.14f);

        public static Color Hex(string h) { ColorUtility.TryParseHtmlString(h, out var c); return c; }
        public static Color A(Color c, float a) { c.a = a; return c; }

        // ---- 글꼴 ----
        static StyleFontDefinition regular, bold;

        public static void LoadFonts()
        {
            var r = Resources.Load<Font>("Fonts/NotoSansKR-Regular");
            var b = Resources.Load<Font>("Fonts/NotoSansKR-Bold");
            if (r == null || b == null) Debug.LogWarning("[SonMat] 한글 글꼴을 찾지 못함 (Resources/Fonts)");
            regular = new StyleFontDefinition(FontDefinition.FromFont(r));
            bold = new StyleFontDefinition(FontDefinition.FromFont(b != null ? b : r));
        }

        public static StyleFontDefinition Regular => regular;

        // ---- 요소 생성 ----
        public static VisualElement Box(VisualElement parent = null, string name = null)
        {
            var e = new VisualElement { name = name };
            parent?.Add(e);
            return e;
        }

        public static Label Text(VisualElement parent, string text, float size, Color color, bool isBold = false)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.unityFontDefinition = isBold ? bold : regular;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            l.style.flexShrink = 0;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            parent?.Add(l);
            return l;
        }

        public static void SetBold(this Label l, bool isBold) => l.style.unityFontDefinition = isBold ? bold : regular;

        public static Button Btn(VisualElement parent, Action onClick)
        {
            var b = new Button(onClick) { text = "" };
            b.ClearClassList(); // 기본 테마 버튼 모양 제거
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.paddingLeft = b.style.paddingRight = b.style.paddingTop = b.style.paddingBottom = 0;
            b.style.borderLeftWidth = b.style.borderRightWidth = b.style.borderTopWidth = b.style.borderBottomWidth = 0;
            b.style.backgroundColor = Color.clear;
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            b.style.flexShrink = 0;
            parent?.Add(b);
            return b;
        }

        /// <summary>시안의 큰 버튼 (다시 찍기 / 수조에 넣기).</summary>
        public static Button BigButton(VisualElement parent, string text, bool primary, Action onClick)
        {
            var b = Btn(parent, onClick).H(48).R(14);
            if (primary) { b.Bg(Coral).Grow(); Text(b, text, 16, CoralInk, true); }
            else { b.Bd(1, Line).P(0, 18); Text(b, text, 14, Ink); }
            return b;
        }

        public static VisualElement Spacer(VisualElement parent, float px)
        {
            var s = Box(parent);
            s.style.width = px; s.style.height = px; s.style.flexShrink = 0;
            s.pickingMode = PickingMode.Ignore;
            return s;
        }

        // ---- 스타일 체이닝 ----
        public static T Abs<T>(this T e, float l = float.NaN, float t = float.NaN, float r = float.NaN, float b = float.NaN) where T : VisualElement
        {
            e.style.position = Position.Absolute;
            if (!float.IsNaN(l)) e.style.left = l;
            if (!float.IsNaN(t)) e.style.top = t;
            if (!float.IsNaN(r)) e.style.right = r;
            if (!float.IsNaN(b)) e.style.bottom = b;
            return e;
        }

        public static T Fill<T>(this T e) where T : VisualElement => e.Abs(0, 0, 0, 0);
        public static T W<T>(this T e, float w) where T : VisualElement { e.style.width = w; return e; }
        public static T WPct<T>(this T e, float pct) where T : VisualElement { e.style.width = new Length(pct, LengthUnit.Percent); return e; }
        public static T H<T>(this T e, float h) where T : VisualElement { e.style.height = h; return e; }
        public static T Size<T>(this T e, float w, float h) where T : VisualElement { e.style.width = w; e.style.height = h; return e; }
        public static T Bg<T>(this T e, Color c) where T : VisualElement { e.style.backgroundColor = c; return e; }
        public static T Grow<T>(this T e, float g = 1) where T : VisualElement { e.style.flexGrow = g; e.style.flexShrink = 1; return e; }
        public static T NoShrink<T>(this T e) where T : VisualElement { e.style.flexShrink = 0; return e; }
        public static T Ignore<T>(this T e) where T : VisualElement { e.pickingMode = PickingMode.Ignore; return e; }

        public static T R<T>(this T e, float r) where T : VisualElement
        {
            e.style.borderTopLeftRadius = e.style.borderTopRightRadius = e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = r;
            return e;
        }

        /// <summary>알약/원 모양: 실제 크기의 절반을 반경으로 (반경이 너무 크면 타원으로 그려진다).</summary>
        public static T Round<T>(this T e) where T : VisualElement
        {
            e.RegisterCallback<GeometryChangedEvent>(ev =>
            {
                float r = Mathf.Min(ev.newRect.width, ev.newRect.height) * 0.5f;
                if (r > 0) e.R(r);
            });
            return e;
        }

        public static T Bd<T>(this T e, float w, Color c) where T : VisualElement
        {
            e.style.borderLeftWidth = e.style.borderRightWidth = e.style.borderTopWidth = e.style.borderBottomWidth = w;
            e.style.borderLeftColor = e.style.borderRightColor = e.style.borderTopColor = e.style.borderBottomColor = c;
            return e;
        }

        public static T P<T>(this T e, float v, float h) where T : VisualElement
        {
            e.style.paddingTop = e.style.paddingBottom = v;
            e.style.paddingLeft = e.style.paddingRight = h;
            return e;
        }

        public static T P<T>(this T e, float t, float r, float b, float l) where T : VisualElement
        {
            e.style.paddingTop = t; e.style.paddingRight = r; e.style.paddingBottom = b; e.style.paddingLeft = l;
            return e;
        }

        public static T Row<T>(this T e, Align align = Align.Center) where T : VisualElement
        {
            e.style.flexDirection = FlexDirection.Row;
            e.style.alignItems = align;
            return e;
        }

        public static T Col<T>(this T e) where T : VisualElement
        {
            e.style.flexDirection = FlexDirection.Column;
            return e;
        }

        public static T Center<T>(this T e) where T : VisualElement
        {
            e.style.alignItems = Align.Center;
            e.style.justifyContent = Justify.Center;
            return e;
        }

        public static T Show<T>(this T e, bool visible) where T : VisualElement
        {
            e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            return e;
        }

        /// <summary>둥근 반투명 알약 (시안의 상단 로고·힌트).</summary>
        public static VisualElement Pill(VisualElement parent, Color bg, float v = 8, float h = 14)
        {
            var p = Box(parent).Row().Round().Bg(bg).P(v, h);
            p.style.flexShrink = 0;
            return p;
        }

        public static Image Picture(VisualElement parent, Texture tex, ScaleMode mode)
        {
            var img = new Image { image = tex, scaleMode = mode, pickingMode = PickingMode.Ignore };
            parent?.Add(img);
            return img;
        }

        /// <summary>TextField 를 시안 입력칸 모양으로.</summary>
        public static TextField TextInput(VisualElement parent, string value, bool password = false)
        {
            var tf = new TextField { value = value ?? "", isPasswordField = password };
            tf.style.marginLeft = tf.style.marginRight = tf.style.marginTop = tf.style.marginBottom = 0;
            tf.style.unityFontDefinition = regular;
            var input = tf.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.Bg(Field).Bd(1, Line).R(10).P(8, 12);
                input.style.color = Ink;
                input.style.fontSize = 14;
                input.style.unityFontDefinition = regular;
                input.style.minHeight = 40;
            }
            tf.textSelection.cursorColor = Ink;
            tf.textSelection.selectionColor = A(Link, 0.4f);
            parent?.Add(tf);
            return tf;
        }
    }

    /// <summary>시안 SVG 아이콘을 Painter2D 로 그린다 (24×24 좌표계).</summary>
    public class Icon : VisualElement
    {
        public enum Kind { Fish, List, Camera, Close, Back, Album, Check, Warn, Minus, Plus, Gear, Hand, Frame, Shop, Trash, Flip, Coral, Chevron, Pin, Wave, Food, Sound, SoundOff }

        readonly Kind kind;
        Color color;
        readonly float stroke;

        public Icon(Kind kind, float size, Color color, float stroke = 2f)
        {
            this.kind = kind; this.color = color; this.stroke = stroke;
            style.width = size; style.height = size; style.flexShrink = 0;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void SetColor(Color c) { color = c; MarkDirtyRepaint(); }

        void Draw(MeshGenerationContext mgc)
        {
            float s = contentRect.width / 24f;
            Vector2 V(float x, float y) => new(x * s, y * s);
            var p = mgc.painter2D;
            p.strokeColor = color;
            p.fillColor = color;
            p.lineWidth = stroke * s;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            void Line(params float[] xy)
            {
                p.BeginPath();
                p.MoveTo(V(xy[0], xy[1]));
                for (int i = 2; i < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                p.Stroke();
            }
            void Poly(params float[] xy)
            {
                p.BeginPath();
                p.MoveTo(V(xy[0], xy[1]));
                for (int i = 2; i < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                p.ClosePath();
                p.Stroke();
            }
            void Circle(float cx, float cy, float r, bool fill = false)
            {
                p.BeginPath();
                p.Arc(V(cx, cy), r * s, Angle.Degrees(0), Angle.Degrees(360));
                p.ClosePath();
                if (fill) p.Fill(); else p.Stroke();
            }

            switch (kind)
            {
                case Kind.Fish:
                    p.BeginPath();
                    p.MoveTo(V(3, 12));
                    p.BezierCurveTo(V(6, 7.5f), V(10, 6), V(14, 6));
                    p.BezierCurveTo(V(17, 6), V(19.5f, 8), V(21, 12));
                    p.BezierCurveTo(V(19.5f, 16), V(17, 18), V(14, 18));
                    p.BezierCurveTo(V(10, 18), V(6, 16.5f), V(3, 12));
                    p.ClosePath();
                    p.Stroke();
                    Line(3, 12, 1, 8);
                    Line(3, 12, 1, 16);
                    Circle(16.5f, 10.5f, 1f, true);
                    break;
                case Kind.List:
                    Line(8, 6, 21, 6); Line(8, 12, 21, 12); Line(8, 18, 21, 18);
                    Circle(3.5f, 6, 1.2f, true); Circle(3.5f, 12, 1.2f, true); Circle(3.5f, 18, 1.2f, true);
                    break;
                case Kind.Camera:
                    Poly(4, 8, 7, 8, 9, 5, 15, 5, 17, 8, 20, 8, 21, 9, 21, 19, 20, 20, 4, 20, 3, 19, 3, 9);
                    Circle(12, 13.5f, 3.5f);
                    break;
                case Kind.Close:
                    Line(6, 6, 18, 18); Line(18, 6, 6, 18);
                    break;
                case Kind.Back:
                    Line(15, 5, 8, 12, 15, 19);
                    break;
                case Kind.Album:
                    Poly(4, 5, 20, 5, 21, 6, 21, 18, 20, 19, 4, 19, 3, 18, 3, 6);
                    Circle(8.5f, 9.5f, 1.5f);
                    Line(21, 15, 16, 10, 5, 19);
                    break;
                case Kind.Check:
                    Line(5, 12.5f, 10, 17, 19, 7);
                    break;
                case Kind.Warn:
                    Poly(12, 3.5f, 21.5f, 20, 2.5f, 20);
                    Line(12, 9.5f, 12, 14);
                    Circle(12, 17, 0.6f, true);
                    break;
                case Kind.Minus:
                    Line(5, 12, 19, 12);
                    break;
                case Kind.Plus:
                    Line(5, 12, 19, 12); Line(12, 5, 12, 19);
                    break;
                case Kind.Gear:
                    Circle(12, 12, 3.2f);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * Mathf.PI / 4f;
                        Line(12 + Mathf.Cos(a) * 6.5f, 12 + Mathf.Sin(a) * 6.5f, 12 + Mathf.Cos(a) * 9f, 12 + Mathf.Sin(a) * 9f);
                    }
                    break;
                case Kind.Hand:
                    Line(7, 12, 7, 6); Line(10, 11, 10, 4); Line(13, 11, 13, 5); Line(16, 12, 16, 7);
                    p.BeginPath();
                    p.MoveTo(V(7, 12));
                    p.BezierCurveTo(V(7, 18), V(9, 21), V(12, 21));
                    p.BezierCurveTo(V(16, 21), V(18, 18), V(18, 14));
                    p.LineTo(V(16, 12));
                    p.Stroke();
                    break;
                case Kind.Frame:
                    Line(3, 8, 3, 3, 8, 3); Line(16, 3, 21, 3, 21, 8); Line(21, 16, 21, 21, 16, 21); Line(8, 21, 3, 21, 3, 16);
                    break;
                case Kind.Shop: // 쇼핑백
                    Poly(5, 8, 19, 8, 20, 20, 4, 20);
                    p.BeginPath();
                    p.MoveTo(V(9, 10));
                    p.LineTo(V(9, 6.5f));
                    p.BezierCurveTo(V(9, 4.5f), V(10.3f, 3.5f), V(12, 3.5f));
                    p.BezierCurveTo(V(13.7f, 3.5f), V(15, 4.5f), V(15, 6.5f));
                    p.LineTo(V(15, 10));
                    p.Stroke();
                    break;
                case Kind.Trash:
                    Line(4, 7, 20, 7); Line(9.5f, 7, 10, 4, 14, 4, 14.5f, 7);
                    Poly(6, 7, 18, 7, 17, 20, 7, 20);
                    Line(10, 11, 10, 16.5f); Line(14, 11, 14, 16.5f);
                    break;
                case Kind.Flip: // 좌우 뒤집기
                    Line(12, 3, 12, 21);
                    Poly(9, 7, 9, 17, 3, 17);
                    Poly(15, 7, 15, 17, 21, 17);
                    break;
                case Kind.Chevron: // 오른쪽 꺾쇠 (접기)
                    Line(9, 5, 16, 12, 9, 19);
                    break;
                case Kind.Pin: // 위치 핀
                    p.BeginPath();
                    p.MoveTo(V(12, 21.5f));
                    p.BezierCurveTo(V(7, 15.5f), V(5, 12.5f), V(5, 9.5f));
                    p.BezierCurveTo(V(5, 5.5f), V(8.2f, 2.5f), V(12, 2.5f));
                    p.BezierCurveTo(V(15.8f, 2.5f), V(19, 5.5f), V(19, 9.5f));
                    p.BezierCurveTo(V(19, 12.5f), V(17, 15.5f), V(12, 21.5f));
                    p.ClosePath();
                    p.Stroke();
                    Circle(12, 9.5f, 2.6f);
                    break;
                case Kind.Wave: // 물결 (물때)
                    for (int k = 0; k < 2; k++)
                    {
                        float y = 9 + k * 6;
                        p.BeginPath();
                        p.MoveTo(V(2, y));
                        p.BezierCurveTo(V(5, y - 3.5f), V(7, y - 3.5f), V(9.5f, y));
                        p.BezierCurveTo(V(12, y + 3.5f), V(14, y + 3.5f), V(16.5f, y));
                        p.BezierCurveTo(V(18.5f, y - 3f), V(20.5f, y - 3f), V(22, y - 0.5f));
                        p.Stroke();
                    }
                    break;
                case Kind.Food: // 기울인 사료통에서 알갱이가 떨어진다
                    Poly(11, 2.5f, 20.5f, 7.5f, 16.5f, 15f, 7, 10);
                    Line(9, 6.2f, 18.5f, 11.2f);
                    Circle(5, 14.5f, 1.4f, true); Circle(8.5f, 18, 1.4f, true); Circle(4, 20.5f, 1.4f, true);
                    break;
                case Kind.Sound:
                case Kind.SoundOff:
                    Poly(3, 9, 7, 9, 12, 4.5f, 12, 19.5f, 7, 15, 3, 15);
                    if (kind == Kind.Sound)
                    {
                        p.BeginPath(); p.Arc(V(12, 12), 4.5f * s, Angle.Degrees(-40), Angle.Degrees(40)); p.Stroke();
                        p.BeginPath(); p.Arc(V(12, 12), 8.5f * s, Angle.Degrees(-45), Angle.Degrees(45)); p.Stroke();
                    }
                    else { Line(16, 9, 22, 15); Line(22, 9, 16, 15); }
                    break;
                case Kind.Coral: // 가지산호
                    Line(12, 21, 12, 9); Line(12, 15, 7, 10, 7, 5); Line(12, 13, 17, 8, 17, 4);
                    Line(7, 10, 4, 8); Line(17, 8, 20, 6); Line(12, 9, 10, 5); Line(12, 9, 14, 6);
                    Line(6, 21, 18, 21);
                    break;
            }
        }
    }

    /// <summary>촬영 가이드 틀: 네 모서리 꺾쇠 + 옅은 물고기 윤곽.</summary>
    public class GuideFrame : VisualElement
    {
        public GuideFrame()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            var p = mgc.painter2D;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            p.strokeColor = Color.white;
            p.lineWidth = 4;
            float c = 28;
            void L(Vector2 a, Vector2 b, Vector2 d) { p.BeginPath(); p.MoveTo(a); p.LineTo(b); p.LineTo(d); p.Stroke(); }
            L(new(r.xMin, r.yMin + c), new(r.xMin, r.yMin), new(r.xMin + c, r.yMin));
            L(new(r.xMax - c, r.yMin), new(r.xMax, r.yMin), new(r.xMax, r.yMin + c));
            L(new(r.xMax, r.yMax - c), new(r.xMax, r.yMax), new(r.xMax - c, r.yMax));
            L(new(r.xMin + c, r.yMax), new(r.xMin, r.yMax), new(r.xMin, r.yMax - c));

            // 물고기 윤곽 (머리 오른쪽)
            p.strokeColor = new Color(1, 1, 1, 0.35f);
            p.lineWidth = 2;
            float w = r.width * 0.78f, h = r.height * 0.42f;
            float x0 = r.center.x - w * 0.5f, cy = r.center.y;
            Vector2 V(float u, float v) => new(x0 + u * w, cy + v * h);
            p.BeginPath();
            p.MoveTo(V(0.12f, 0));
            p.BezierCurveTo(V(0.3f, -0.5f), V(0.65f, -0.55f), V(0.85f, -0.3f));
            p.BezierCurveTo(V(0.95f, -0.15f), V(1f, 0f), V(1f, 0f));
            p.BezierCurveTo(V(1f, 0f), V(0.95f, 0.18f), V(0.85f, 0.3f));
            p.BezierCurveTo(V(0.65f, 0.5f), V(0.3f, 0.45f), V(0.12f, 0));
            p.LineTo(V(0f, -0.4f));
            p.LineTo(V(0f, 0.4f));
            p.LineTo(V(0.12f, 0));
            p.Stroke();
        }
    }
}
