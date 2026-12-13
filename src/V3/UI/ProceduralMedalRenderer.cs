using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace KeyMouseStats
{
    internal sealed class MedalGeometry : IDisposable
    {
        internal readonly GraphicsPath Outline, Pattern = new GraphicsPath(), Solid = new GraphicsPath(), Lines = new GraphicsPath();
        internal MedalGeometry(GraphicsPath outline) { Outline = outline; }
        public void Dispose() { Outline.Dispose(); Pattern.Dispose(); Solid.Dispose(); Lines.Dispose(); }
    }

    /// <summary>Only cache misses execute trigonometry or build paths. No images, fonts or theme resources.</summary>
    internal sealed class ProceduralMedalRenderer : IDisposable
    {
        internal const int LogicalSize = 120;
        private readonly object _gate = new object();
        private readonly Dictionary<string, Bitmap> _cache = new Dictionary<string, Bitmap>(StringComparer.Ordinal);
        private bool _disposed;
        internal long CacheHits { get; private set; }
        internal long CacheMisses { get; private set; }
        internal int CachedCount { get { lock (_gate) return _cache.Count; } }
        internal static readonly Color[] Materials = {
            Color.FromArgb(116,125,139), Color.FromArgb(197,133,86), Color.FromArgb(206,221,239), Color.FromArgb(246,201,104), Color.FromArgb(146,208,255) };

        internal Bitmap Get(ProceduralMedalSpec spec, MedalTier tier, float dpiScale)
        {
            dpiScale = Scale(dpiScale);
            string key = spec.Id + "|" + (int)tier + "|" + dpiScale.ToString("R", CultureInfo.InvariantCulture);
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException("ProceduralMedalRenderer");
                Bitmap bitmap;
                if (_cache.TryGetValue(key, out bitmap)) { CacheHits++; return bitmap; }
                bitmap = Render(spec, tier, dpiScale); CacheMisses++; _cache.Add(key, bitmap);
                return bitmap;
            }
        }
        internal void Warm(MedalHallSnapshot snapshot, float scale, Func<bool> cancelled)
        {
            foreach (MedalAchievement entry in snapshot.Entries)
            {
                if (cancelled != null && cancelled()) throw new OperationCanceledException();
                Get(entry.Spec, entry.Tier, scale);
            }
        }
        internal void Draw(Graphics g, MedalAchievement entry, RectangleF bounds, float scale)
        {
            if (!g.IsVisible(bounds)) return;
            lock (_gate)
            {
                Bitmap bitmap = Get(entry.Spec, entry.Tier, scale);
                Rectangle destination; float deviceScale; bool axisAligned;
                ThemePixelCopy.GetDestination(g, bounds, out destination, out deviceScale, out axisAligned);
                if (axisAligned && destination.Size == bitmap.Size) ThemePixelCopy.Draw(g, bitmap, destination.Location);
                else if (axisAligned)
                {
                    GraphicsState state = g.Save();
                    try
                    {
                        g.ResetTransform(); g.PageUnit = GraphicsUnit.Pixel; g.PageScale = 1;
                        g.PixelOffsetMode = PixelOffsetMode.None; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(bitmap, destination, 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
                    }
                    finally { g.Restore(state); }
                }
                else g.DrawImage(bitmap, bounds, new RectangleF(0, 0, bitmap.Width, bitmap.Height), GraphicsUnit.Pixel);
            }
        }
        private static float Scale(float s) { return float.IsNaN(s) || float.IsInfinity(s) ? 1 : Math.Max(.5f, Math.Min(4, s)); }

        internal static MedalGeometry CreateGeometry(ProceduralMedalSpec spec, MedalTier tier)
        {
            MedalGeometry geometry = new MedalGeometry(Outline(spec, tier));
            Pattern(geometry.Pattern, spec); Totem(geometry.Solid, geometry.Lines, spec.Index);
            return geometry;
        }

        internal static GraphicsPath Outline(ProceduralMedalSpec spec, MedalTier tier)
        {
            GraphicsPath path = new GraphicsPath();
            if (spec.Outline == MedalOutline.Shield)
            {
                path.StartFigure(); path.AddLine(-.62f,-.82f,.62f,-.82f);
                path.AddBezier(.62f,-.82f,.78f,-.82f,.83f,-.76f,.82f,-.59f);
                path.AddBezier(.82f,-.59f,.81f,.18f,.54f,.60f,0,.91f);
                path.AddBezier(0,.91f,-.54f,.60f,-.81f,.18f,-.82f,-.59f);
                path.AddBezier(-.82f,-.59f,-.83f,-.76f,-.78f,-.82f,-.62f,-.82f); path.CloseFigure();
            }
            else if (spec.Outline == MedalOutline.Polygon)
            {
                int k = spec.Teeth; PointF[] points = new PointF[k];
                for (int i = 0; i < k; i++) points[i] = Polar(.90, -Math.PI / 2 + Math.PI / k + i * Math.PI * 2 / k);
                double trim = Math.Max(.02, spec.Shape);
                for (int i = 0; i < k; i++)
                {
                    PointF v = points[i], a = Lerp(v, points[(i + k - 1) % k], trim), b = Lerp(v, points[(i + 1) % k], trim);
                    PointF next = Lerp(points[(i + 1) % k], v, trim);
                    path.AddBezier(a, Lerp(a,v,.67), Lerp(b,v,.67), b); path.AddLine(b,next);
                }
                path.CloseFigure();
            }
            else
            {
                const int count = 512; PointF[] points = new PointF[count];
                for (int i = 0; i < count; i++)
                {
                    double t = i * Math.PI * 2 / count - Math.PI / 2;
                    if (spec.Outline == MedalOutline.Superellipse)
                        points[i] = new PointF((float)(.82 * SignedPower(Math.Cos(t),2/spec.Shape)), (float)(.82 * SignedPower(Math.Sin(t),2/spec.Shape)));
                    else
                    {
                        int k = spec.Teeth + (tier == MedalTier.Diamond ? 2 : 0);
                        double r = .79 + spec.Amp1 * Math.Cos(k * (t + Math.PI / 2)) + spec.Amp2 * Math.Cos(2 * k * (t + Math.PI / 2));
                        points[i] = Polar(r, t);
                    }
                }
                path.AddPolygon(points);
            }
            return path;
        }
        private static double SignedPower(double x, double p) { return Math.Sign(x) * Math.Pow(Math.Abs(x), p); }
        private static PointF Polar(double r, double t) { return new PointF((float)(r*Math.Cos(t)), (float)(r*Math.Sin(t))); }
        private static PointF Lerp(PointF a, PointF b, double t) { return new PointF((float)(a.X+(b.X-a.X)*t), (float)(a.Y+(b.Y-a.Y)*t)); }
        private static void Line(GraphicsPath p, float x1, float y1, float x2, float y2) { p.StartFigure(); p.AddLine(x1,y1,x2,y2); }
        private static void Poly(GraphicsPath p, params float[] xy)
        {
            PointF[] points = new PointF[xy.Length/2]; for (int i=0;i<points.Length;i++) points[i]=new PointF(xy[i*2],xy[i*2+1]);
            p.StartFigure(); p.AddPolygon(points);
        }
        private static void Lines(GraphicsPath p, params float[] xy)
        {
            PointF[] points = new PointF[xy.Length/2]; for (int i=0;i<points.Length;i++) points[i]=new PointF(xy[i*2],xy[i*2+1]);
            p.StartFigure(); p.AddLines(points);
        }
        private static void Circle(GraphicsPath p, float x, float y, float r) { p.StartFigure(); p.AddEllipse(x-r,y-r,r*2,r*2); }
        private static void Arc(GraphicsPath p, float x, float y, float r, float start, float sweep)
        { p.StartFigure(); p.AddArc(x-r,y-r,r*2,r*2,start,sweep); }
        // 勋章在归一化坐标里画,半径只有 0.03~0.19;UiPrimitives.RoundedRect 的 0.5 阈值按像素定,
        // 拿它换掉会把所有圆角抹成直角,所以这里保留自己的路径拼装。
        private static void Round(GraphicsPath p, float x, float y, float w, float h, float r)
        {
            p.StartFigure(); p.AddArc(x,y,r*2,r*2,180,90); p.AddArc(x+w-r*2,y,r*2,r*2,270,90);
            p.AddArc(x+w-r*2,y+h-r*2,r*2,r*2,0,90); p.AddArc(x,y+h-r*2,r*2,r*2,90,90); p.CloseFigure();
        }
        private static void Curve(GraphicsPath p, int count, Func<double,PointF> point, double end, bool closed)
        {
            PointF[] values = new PointF[count+1]; for (int i=0;i<=count;i++) values[i]=point(end*i/count);
            p.StartFigure(); p.AddLines(values); if (closed) p.CloseFigure();
        }

        private static void Pattern(GraphicsPath p, ProceduralMedalSpec spec)
        {
            switch (spec.Pattern)
            {
                case MedalPattern.Rhodonea:
                    Curve(p,720,delegate(double t){return Polar(.66*Math.Cos(spec.PatternA/spec.PatternB*t),t);},Math.PI*2*spec.PatternB,true); break;
                case MedalPattern.Hypotrochoid:
                    double R=spec.PatternA,r=spec.PatternB,d=spec.PatternC, factor=.66/(R-r+d);
                    Curve(p,960,delegate(double t){return new PointF((float)(factor*((R-r)*Math.Cos(t)+d*Math.Cos((R-r)/r*t))),
                        (float)(factor*((R-r)*Math.Sin(t)-d*Math.Sin((R-r)/r*t))));},Math.PI*2*r,true); break;
                case MedalPattern.DialTicks:
                    Circle(p,0,0,.68f);
                    for(int i=0;i<(int)spec.PatternA;i++) { double t=i*Math.PI*2/spec.PatternA; PointF a=Polar(i%spec.MajorStep==0?.56:.62,t),b=Polar(.68,t); Line(p,a.X,a.Y,b.X,b.Y); }
                    break;
                case MedalPattern.ConcentricWave:
                    for(int i=0;i<(int)spec.PatternA;i++) Circle(p,0,0,.25f+i*(.43f/(float)Math.Max(1,spec.PatternA-1))); break;
                case MedalPattern.Grid:
                    for(int i=-7;i<=7;i++) { float t=i*.12f; Line(p,-.66f,t-.66f,.66f,t+.66f); } break;
                case MedalPattern.Speed:
                    for(int i=0;i<6;i++) { float y=.28f+i*.064f; Line(p,-.62f,y,.62f,y); Line(p,-.62f,-y,.62f,-y); } break;
                case MedalPattern.Track:
                    for(int i=0;i<4;i++) { Arc(p,0,0,.49f+i*.06f,15,145); Arc(p,0,0,.49f+i*.06f,195,145); } break;
                case MedalPattern.Shock:
                    for(int i=0;i<32;i++){double t=i*Math.PI/16;PointF a=Polar(.48,t),b=Polar(.72,t);Line(p,a.X,a.Y,b.X,b.Y);} break;
                case MedalPattern.Depth:
                    for(int i=0;i<11;i++) { double y=-.63+i*.105; Curve(p,64,delegate(double t){return new PointF((float)(-.64+t*1.28),(float)(y+.022*Math.Cos(t*10)));},1,false); } break;
                case MedalPattern.Stars:
                    for(int i=0;i<12;i++){PointF a=Polar(.38+.025*i,i*137.5*Math.PI/180);Circle(p,a.X,a.Y,.018f);} break;
                case MedalPattern.Dawn:
                    for(int i=0;i<=16;i++){double t=Math.PI+i*Math.PI/16;PointF a=Polar(.46,t),b=Polar(.69,t);Line(p,a.X,a.Y,b.X,b.Y);} break;
                case MedalPattern.Fireworks:
                    for(int k=0;k<3;k++) for(int i=0;i<24;i++){PointF a=Polar(.48+k*.085,i*Math.PI/12+k*.08);Circle(p,a.X,a.Y,.012f+k*.002f);} break;
                case MedalPattern.YinYang:
                    Curve(p,240,delegate(double t){return Polar(.05+.045*t,t);},Math.PI*4,false);
                    Curve(p,240,delegate(double t){PointF a=Polar(.05+.045*t,t);return new PointF(-a.X,-a.Y);},Math.PI*4,false); break;
                case MedalPattern.Fractal: Triangle(p,new PointF(0,-.68f),new PointF(-.61f,.40f),new PointF(.61f,.40f),3); break;
                case MedalPattern.Lissajous:
                    Curve(p,720,delegate(double t){return new PointF((float)(.62*Math.Sin(spec.PatternA*t+Math.PI/2)),(float)(.62*Math.Sin(spec.PatternB*t)));},Math.PI*2,true); break;
                case MedalPattern.Spiral:
                    Curve(p,720,delegate(double t){return Polar(.18+.50*t/(Math.PI*2*spec.PatternA),t);},Math.PI*2*spec.PatternA,false); break;
                case MedalPattern.PianoKeys:
                    for(int i=0;i<(int)spec.PatternA;i++)
                    {
                        double t=i*Math.PI*2/spec.PatternA,w=Math.PI/spec.PatternA*.55;float inner=i%7==2||i%7==6?.60f:.54f;
                        PointF a=Polar(inner,t-w),b=Polar(.69,t-w),c=Polar(.69,t+w),e=Polar(inner,t+w);Poly(p,a.X,a.Y,b.X,b.Y,c.X,c.Y,e.X,e.Y);
                    }
                    break;
                case MedalPattern.Clock:
                    Circle(p,0,0,.69f);Circle(p,0,0,.58f);
                    for(int i=0;i<(int)spec.PatternA;i++){double t=i*Math.PI*2/spec.PatternA;PointF a=Polar(i%3==0?.60:.63,t),b=Polar(.67,t);Line(p,a.X,a.Y,b.X,b.Y);}
                    break;
                case MedalPattern.DoubleRing:
                    Circle(p,-.07f,0,.58f);Circle(p,.07f,0,.58f);Circle(p,0,0,.68f); break;
            }
            // The grid's unbounded line equations are clipped mathematically as well as by the medal face.
            if (spec.Pattern == MedalPattern.Grid)
            {
                p.Reset();
                for(int i=-8;i<=8;i++)
                {
                    float intercept=i*.13f, lo=Math.Max(-.65f,-.65f-intercept), hi=Math.Min(.65f,.65f-intercept);
                    if(hi>lo)Line(p,lo,lo+intercept,hi,hi+intercept);
                }
            }
        }
        private static void Triangle(GraphicsPath p, PointF a, PointF b, PointF c, int depth)
        {
            p.StartFigure();p.AddPolygon(new[]{a,b,c}); if(depth<=0)return;
            PointF ab=Lerp(a,b,.5),bc=Lerp(b,c,.5),ca=Lerp(c,a,.5);
            Triangle(p,a,ab,ca,depth-1);Triangle(p,ab,b,bc,depth-1);Triangle(p,ca,bc,c,depth-1);
        }

        private static void Totem(GraphicsPath fill, GraphicsPath p, int id)
        {
            switch(id)
            {
                case 0: // Isometric cap and a raised cross stem.
                    Poly(fill,-.38f,-.19f,0,-.40f,.38f,-.19f,.38f,.18f,0,.38f,-.38f,.18f);
                    Poly(p,-.38f,-.19f,0,.02f,.38f,-.19f);Line(p,0,.02f,0,.38f);
                    Poly(p,-.20f,-.21f,0,-.32f,.20f,-.21f,0,-.10f);
                    Line(p,-.11f,-.22f,.11f,-.22f);Line(p,0,-.29f,0,-.14f);break;
                case 1:
                    Lines(p,-.48f,.04f,-.28f,.04f,-.19f,-.18f,-.06f,.24f,.07f,-.36f,.20f,.04f,.48f,.04f);
                    Circle(fill,0,0,.065f);Arc(p,0,0,.39f,225,90);break;
                case 2:
                    Arc(p,0,-.03f,.34f,40,250);Arc(p,0,-.03f,.21f,205,245);
                    Poly(fill,.05f,-.45f,.22f,-.34f,.04f,-.25f);Poly(fill,-.12f,.27f,-.28f,.16f,-.10f,.08f);break;
                case 3:
                    Round(p,-.35f,-.34f,.46f,.55f,.05f);Round(fill,-.10f,-.14f,.44f,.54f,.05f);
                    Round(p,-.23f,-.40f,.22f,.10f,.03f);Round(p,.01f,-.20f,.21f,.10f,.03f);
                    Arc(p,.01f,.16f,.09f,40,290);Arc(p,.16f,.16f,.09f,220,290);break;
                case 4:
                    Round(fill,-.46f,.08f,.92f,.23f,.06f);Line(p,-.30f,.20f,.30f,.20f);
                    Lines(p,-.22f,-.05f,0,-.26f,.22f,-.05f);Lines(p,-.18f,-.25f,0,-.43f,.18f,-.25f);break;
                case 5:
                    Poly(fill,-.34f,-.38f,.23f,-.38f,.36f,-.25f,.36f,.36f,-.34f,.36f);
                    Poly(p,-.19f,-.38f,.17f,-.38f,.17f,-.17f,-.19f,-.17f);Circle(p,0,.12f,.17f);
                    Circle(fill,0,.09f,.045f);Line(p,0,.10f,0,.22f);break;
                case 6:
                    Circle(p,.08f,-.04f,.31f);Circle(p,.08f,-.04f,.17f);Line(p,.08f,-.46f,.08f,.38f);Line(p,-.35f,-.04f,.49f,-.04f);
                    Poly(fill,-.32f,-.40f,-.25f,.37f,-.08f,.18f,.08f,.42f,.20f,.34f,.02f,.10f,.27f,.05f);break;
                case 7:
                    Round(fill,-.18f,-.29f,.36f,.58f,.12f);
                    for(int i=0;i<6;i++)Line(p,-.12f,-.20f+i*.08f,.12f,-.20f+i*.08f);
                    Poly(fill,-.12f,-.37f,0,-.52f,.12f,-.37f);Poly(fill,-.12f,.37f,.12f,.37f,0,.51f);break;
                case 8:
                    Curve(p,240,delegate(double t){return Polar(.045*Math.Exp(.17*t),t);},Math.PI*4,false);
                    Line(p,.20f,-.43f,.20f,.37f);Poly(p,.20f,-.43f,.48f,-.34f,.48f,-.10f,.20f,-.19f);
                    Poly(fill,.20f,-.43f,.34f,-.385f,.34f,-.265f,.20f,-.31f);Poly(fill,.34f,-.265f,.48f,-.22f,.48f,-.10f,.34f,-.145f);break;
                case 9:
                    Lines(p,-.49f,.36f,0,-.37f,.49f,.36f);Lines(p,-.34f,.36f,0,-.16f,.34f,.36f);
                    Poly(fill,0,-.46f,.105f,-.05f,0,.16f,-.105f,-.05f);Line(p,-.12f,.38f,.12f,.38f);break;
                case 10: // Bernoulli lemniscate, parametrized without a negative square root.
                    Curve(p,320,delegate(double t){double s=Math.Sin(t),den=1+s*s;return new PointF((float)(.45*Math.Cos(t)/den),(float)(.45*s*Math.Cos(t)/den-.08));},Math.PI*2,true);
                    Poly(p,-.17f,-.40f,.17f,-.40f,-.17f,.33f,.17f,.33f);break;
                case 11:
                    Circle(p,0,-.03f,.39f);Circle(p,0,-.03f,.32f);Circle(p,0,-.03f,.26f);
                    Lines(p,0,-.31f,0,-.03f,.22f,.105f);Circle(fill,0,-.03f,.055f);break;
                case 12:
                    Poly(p,0,-.42f,.37f,-.21f,.37f,.21f,0,.42f,-.37f,.21f,-.37f,-.21f);
                    Poly(p,0,-.25f,.22f,-.125f,.22f,.125f,0,.25f,-.22f,.125f,-.22f,-.125f);
                    Line(p,0,-.42f,.22f,-.125f);Line(p,.37f,.21f,0,.25f);Line(p,-.37f,.21f,-.22f,-.125f);
                    Poly(fill,.22f,-.125f,.37f,-.21f,.37f,.04f,.22f,.125f);break;
                case 13:
                    Poly(fill,0,-.43f,.27f,-.14f,0,.15f,-.27f,-.14f);Circle(p,0,-.14f,.10f);
                    for(int i=0;i<3;i++)Arc(p,0,.02f,.23f+i*.10f,30,120);break;
                case 14: // A crescent bounded by two circular arcs, with no background-colored erasure.
                    fill.StartFigure();fill.AddArc(-.36f,-.40f,.70f,.70f,60,280);fill.AddArc(-.14f,-.44f,.58f,.58f,270,-235);fill.CloseFigure();
                    Star(fill,.30f,-.23f,.13f);break;
                case 15:
                    Arc(p,0,.15f,.34f,180,180);Arc(p,0,.15f,.24f,180,180);Line(p,-.47f,.15f,.47f,.15f);
                    Line(p,-.30f,.27f,.30f,.27f);Line(p,-.19f,.36f,.19f,.36f);break;
                case 16:
                    Round(p,-.43f,-.34f,.86f,.68f,.06f);Line(p,-.43f,-.14f,.43f,-.14f);
                    Line(p,-.25f,-.44f,-.25f,-.25f);Line(p,.25f,-.44f,.25f,-.25f);
                    for(int i=1;i<7;i++)Line(p,-.385f+i*.11f,-.05f,-.385f+i*.11f,.27f);
                    Line(p,-.38f,.10f,.38f,.10f);Poly(fill,.17f,-.04f,.36f,-.04f,.36f,.25f,.17f,.25f);break;
                case 17:
                    Poly(p,-.37f,-.38f,.37f,-.38f,.37f,.36f,-.37f,.36f);
                    Line(p,-.37f,-.01f,.37f,-.01f);Line(p,0,-.38f,0,.36f);Line(p,-.37f,-.38f,.37f,.36f);Line(p,.37f,-.38f,-.37f,.36f);
                    Poly(fill,-.10f,-.11f,.10f,-.11f,.10f,.09f,-.10f,.09f);break;
                case 18:
                    Poly(fill,0,-.44f,.40f,-.11f,0,.40f,-.40f,-.11f);
                    Lines(p,-.40f,-.11f,0,.03f,.40f,-.11f);Line(p,0,-.44f,0,.40f);
                    Lines(p,-.40f,-.11f,-.16f,-.25f,.16f,-.25f,.40f,-.11f);Line(p,-.16f,-.25f,0,.40f);Line(p,.16f,-.25f,0,.40f);break;
                case 19:
                    Circle(p,-.04f,.04f,.31f);Circle(p,-.04f,.04f,.16f);Line(p,-.35f,.35f,.30f,-.30f);
                    Poly(fill,.16f,-.33f,.42f,-.43f,.32f,-.17f);Lines(p,-.34f,.15f,-.35f,.35f,-.15f,.34f);break;
                case 20:
                    Circle(p,0,.03f,.32f);Line(p,0,.03f,0,-.27f);Line(p,.045f,.03f,.045f,-.20f);Circle(fill,0,.03f,.045f);
                    Star(fill,0,-.48f,.12f);Line(p,-.41f,-.21f,-.48f,-.29f);Line(p,.41f,-.21f,.48f,-.29f);break;
                case 21:
                    Poly(p,-.45f,0,-.18f,-.26f,.08f,0,-.18f,.26f);Poly(p,-.08f,0,.18f,-.26f,.45f,0,.18f,.26f);
                    Poly(fill,-.45f,0,-.26f,-.08f,-.26f,.08f);Poly(fill,.45f,0,.26f,-.08f,.26f,.08f);break;
                case 22:
                    Circle(fill,0,.05f,.085f);Line(p,0,-.46f,0,-.12f);
                    Line(p,-.06f,-.40f,-.06f,-.18f);Line(p,.06f,-.40f,.06f,-.18f);
                    Arc(p,0,.05f,.23f,25,130);Arc(p,0,.05f,.37f,25,130);break;
                case 23:
                    Cube(p,0,-.03f,.42f);Cube(p,0,-.03f,.23f);
                    Poly(fill,0,-.45f,.36f,-.24f,.20f,-.15f,0,-.26f);break;
                default: TotemV35(fill,p,id);break;
            }
        }
        /// <summary>v3.5 扩容的 24 枚图腾（索引 24–47），同样只用直线、圆弧、多边形与参数曲线。</summary>
        private static void TotemV35(GraphicsPath fill, GraphicsPath p, int id)
        {
            switch(id)
            {
                case 24: // 百炼成钢：铁砧、锻锤与火星
                    Poly(fill,-.42f,.02f,.38f,.02f,.30f,.14f,.12f,.16f,.16f,.34f,-.20f,.34f,-.14f,.16f,-.32f,.14f);
                    Poly(p,-.34f,-.30f,-.20f,-.44f,-.06f,-.30f,-.20f,-.16f);Line(p,-.13f,-.23f,.16f,-.06f);
                    Line(p,.28f,-.08f,.40f,-.18f);Line(p,.32f,-.20f,.36f,-.34f);Line(p,.40f,-.04f,.48f,-.08f);break;
                case 25: // 双键交响：两枚键帽与组合加号
                    Round(p,-.44f,-.18f,.38f,.38f,.07f);Round(fill,.06f,-.18f,.38f,.38f,.07f);
                    Line(p,0,-.44f,0,-.28f);Line(p,-.08f,-.36f,.08f,-.36f);Arc(p,0,.20f,.28f,35,110);break;
                case 26: // 万词奔腾：展开的书页与流动字浪
                    Poly(p,-.44f,-.20f,0,-.10f,.44f,-.20f,.44f,.20f,0,.30f,-.44f,.20f);Line(p,0,-.10f,0,.30f);
                    Poly(fill,0,-.46f,.08f,-.32f,0,-.20f,-.08f,-.32f);
                    Curve(p,48,delegate(double t){return new PointF((float)(-.36+.30*t),(float)(.04+.05*Math.Sin(t*Math.PI*4)));},1,false);
                    Curve(p,48,delegate(double t){return new PointF((float)(.06+.30*t),(float)(.04-.05*Math.Sin(t*Math.PI*4)));},1,false);break;
                case 27: // 滚轮巡航：鼠标、滚轮与环形航线
                    Round(p,-.18f,-.36f,.36f,.66f,.17f);Round(fill,-.045f,-.26f,.09f,.18f,.04f);Line(p,-.18f,-.06f,.18f,-.06f);
                    Arc(p,0,-.02f,.44f,200,140);Poly(fill,.34f,-.24f,.48f,-.22f,.42f,-.10f);break;
                case 28: // 键鼠双修：键帽与鼠标并肩
                    Round(fill,-.46f,-.14f,.36f,.36f,.06f);Line(p,-.40f,.32f,-.16f,.32f);
                    Round(p,.08f,-.32f,.32f,.58f,.15f);Line(p,.24f,-.32f,.24f,-.12f);Line(p,-.06f,.04f,.04f,.04f);break;
                case 29: // 全年不辍：十二月之环围住的日历勾
                    for(int i=0;i<12;i++){PointF a=Polar(.38,i*Math.PI/6);Circle(fill,a.X,a.Y,.035f);}
                    Round(p,-.20f,-.20f,.40f,.40f,.05f);Line(p,-.20f,-.08f,.20f,-.08f);Lines(p,-.10f,.06f,-.02f,.13f,.12f,-.01f);break;
                case 30: // 心流深潜：逐级下潜的箭羽与气泡
                    Lines(p,-.30f,-.38f,0,-.24f,.30f,-.38f);Lines(p,-.25f,-.18f,0,-.05f,.25f,-.18f);Lines(p,-.20f,.02f,0,.13f,.20f,.02f);
                    Poly(fill,0,.20f,.10f,.34f,0,.44f,-.10f,.34f);Circle(p,.36f,-.04f,.05f);Circle(p,.42f,-.20f,.035f);break;
                case 31: // 疾风骤雨：闪电与斜雨
                    Poly(fill,.06f,-.46f,-.20f,.04f,-.02f,.04f,-.10f,.44f,.20f,-.08f,.02f,-.08f);
                    Line(p,-.40f,-.30f,-.46f,-.14f);Line(p,-.32f,-.04f,-.38f,.12f);Line(p,.34f,.02f,.28f,.18f);Line(p,.42f,-.28f,.36f,-.12f);break;
                case 32: // 稳如磐石：层层叠放的石块
                    fill.StartFigure();fill.AddEllipse(-.40f,.10f,.80f,.28f);
                    p.StartFigure();p.AddEllipse(-.30f,-.12f,.60f,.24f);p.StartFigure();p.AddEllipse(-.18f,-.32f,.36f,.20f);
                    Line(p,-.46f,.42f,.46f,.42f);break;
                case 33: // 碎片炼金：烧瓶与飞散的碎晶
                    Lines(p,-.08f,-.42f,-.08f,-.16f,-.30f,.30f,.30f,.30f,.08f,-.16f,.08f,-.42f);Line(p,-.14f,-.42f,.14f,-.42f);
                    Poly(fill,-.22f,.14f,.22f,.14f,.30f,.30f,-.30f,.30f);
                    Poly(fill,.30f,-.36f,.40f,-.30f,.32f,-.24f);Poly(fill,-.36f,-.30f,-.28f,-.38f,-.26f,-.26f);Poly(fill,.38f,0,.46f,.08f,.36f,.10f);break;
                case 34: // 长文狂热：长卷文稿与羽毛笔
                    Round(p,-.34f,-.40f,.50f,.80f,.06f);
                    for(int i=0;i<5;i++){float y=-.26f+i*.12f;Line(p,-.26f,y,i==4?-.04f:.08f,y);}
                    Poly(fill,.44f,-.46f,.18f,.10f,.12f,.16f,.32f,-.30f);break;
                case 35: // 黄金一小时：沙漏
                    Poly(p,-.28f,-.40f,.28f,-.40f,.04f,0,.28f,.40f,-.28f,.40f,-.04f,0);
                    Poly(fill,-.16f,-.28f,.16f,-.28f,0,-.06f);Poly(fill,-.20f,.36f,.20f,.36f,0,.16f);
                    Line(p,-.36f,-.40f,.36f,-.40f);Line(p,-.36f,.40f,.36f,.40f);break;
                case 36: // 子夜钟声：午夜铜钟与星
                    Lines(p,-.30f,.24f,-.24f,.14f,-.22f,-.14f,-.14f,-.30f,0,-.34f,.14f,-.30f,.22f,-.14f,.24f,.14f,.30f,.24f,-.30f,.24f);
                    Circle(fill,0,.32f,.06f);Line(p,0,-.34f,0,-.44f);Star(fill,.36f,-.34f,.09f);break;
                case 37: // 午间不休：正午骄阳与咖啡杯
                    Circle(fill,0,-.20f,.12f);
                    for(int i=0;i<8;i++){double t=i*Math.PI/4;Line(p,(float)(.18*Math.Cos(t)),(float)(-.20+.18*Math.Sin(t)),(float)(.25*Math.Cos(t)),(float)(-.20+.25*Math.Sin(t)));}
                    Round(p,-.24f,.10f,.38f,.30f,.06f);Arc(p,.18f,.24f,.08f,-90,180);Line(p,-.34f,.46f,.34f,.46f);break;
                case 38: // 黄昏余晖：落日、海平线与归鸟
                    fill.StartFigure();fill.AddArc(-.26f,-.20f,.52f,.52f,180,180);fill.CloseFigure();
                    Line(p,-.46f,.08f,.46f,.08f);Line(p,-.34f,.20f,.34f,.20f);Line(p,-.20f,.32f,.20f,.32f);
                    Lines(p,.18f,-.36f,.24f,-.31f,.30f,-.36f);Lines(p,.30f,-.26f,.34f,-.22f,.38f,-.26f);break;
                case 39: // 全天候制霸：24 刻度钟面与昼夜半球
                    Circle(p,0,0,.42f);
                    for(int i=0;i<24;i++){double t=i*Math.PI/12;PointF a=Polar(i%6==0?.30:.35,t),b=Polar(.42,t);Line(p,a.X,a.Y,b.X,b.Y);}
                    fill.StartFigure();fill.AddArc(-.18f,-.18f,.36f,.36f,90,180);fill.CloseFigure();Circle(p,0,0,.18f);break;
                case 40: // 周一克星：利剑与数字一
                    Line(p,-.40f,.40f,.12f,-.28f);Line(p,-.34f,.14f,-.14f,.32f);Lines(p,.12f,-.28f,.20f,-.42f,.06f,-.34f);
                    Poly(fill,.16f,-.10f,.26f,-.10f,.26f,.30f,.34f,.30f,.34f,.38f,.08f,.38f,.08f,.30f,.16f,.30f,.16f,.02f,.08f,.06f,.08f,-.02f);break;
                case 41: // 岁时坚守：节庆灯笼
                    fill.StartFigure();fill.AddEllipse(-.28f,-.24f,.56f,.48f);
                    Round(p,-.14f,-.34f,.28f,.10f,.03f);Round(p,-.14f,.24f,.28f,.10f,.03f);Line(p,0,-.34f,0,-.46f);
                    Line(p,0,-.24f,0,.24f);Line(p,0,.34f,0,.46f);Line(p,-.05f,.34f,-.08f,.44f);Line(p,.05f,.34f,.08f,.44f);break;
                case 42: // 早九冲锋：指向九点的钟与疾行线
                    Circle(p,-.06f,0,.34f);Line(p,-.06f,0,-.30f,0);Line(p,-.06f,0,-.06f,-.24f);Circle(fill,-.06f,0,.05f);
                    Line(p,.34f,-.16f,.48f,-.16f);Line(p,.36f,0,.48f,0);Line(p,.34f,.16f,.48f,.16f);break;
                case 43: // 夜读书生：烛火、书卷与星
                    Round(fill,-.36f,-.06f,.14f,.36f,.04f);Poly(p,-.29f,-.32f,-.24f,-.18f,-.29f,-.11f,-.34f,-.18f);
                    Poly(p,-.12f,-.10f,.16f,-.02f,.44f,-.10f,.44f,.30f,.16f,.38f,-.12f,.30f);Line(p,.16f,-.02f,.16f,.38f);
                    Star(fill,.30f,-.36f,.08f);break;
                case 44: // 全键钢琴家：黑白琴键
                    for(int i=0;i<6;i++){float x=-.42f+i*.14f;Poly(p,x,-.30f,x+.14f,-.30f,x+.14f,.30f,x,.30f);}
                    foreach(int i in new[]{0,1,3,4}){float x=-.42f+(i+1)*.14f-.04f;Poly(fill,x,-.30f,x+.08f,-.30f,x+.08f,.04f,x,.04f);}
                    break;
                case 45: // 侧键玩家：侧面按键与点击波纹
                    Round(p,-.20f,-.36f,.40f,.72f,.19f);Line(p,0,-.30f,0,-.14f);Line(p,-.20f,-.08f,.20f,-.08f);
                    Round(fill,-.30f,-.02f,.10f,.12f,.04f);Round(fill,-.30f,.14f,.10f,.12f,.04f);
                    Arc(p,.28f,-.28f,.10f,-60,120);Arc(p,.28f,-.28f,.18f,-60,120);break;
                case 46: // 双持平衡：天平
                    Line(p,0,-.38f,0,.30f);Line(p,-.40f,-.26f,.40f,-.26f);
                    Lines(p,-.48f,.02f,-.40f,-.26f,-.32f,.02f);Lines(p,.32f,.02f,.40f,-.26f,.48f,.02f);
                    Arc(p,-.40f,.02f,.08f,0,180);Arc(p,.40f,.02f,.08f,0,180);
                    Poly(fill,-.16f,.40f,.16f,.40f,0,.26f);Circle(fill,0,-.38f,.04f);break;
                case 47: // 秘境探索者：罗盘
                    Circle(p,0,0,.38f);Circle(p,0,0,.30f);Poly(fill,0,-.34f,.07f,0,0,.34f,-.07f,0);
                    Line(p,0,-.46f,0,-.38f);Line(p,.38f,0,.46f,0);Line(p,0,.38f,0,.46f);Line(p,-.46f,0,-.38f,0);Circle(p,0,0,.04f);break;
            }
        }
        private static void Cube(GraphicsPath p,float x,float y,float r)
        {
            float w=r*.866f;Poly(p,x,y-r,x+w,y-r*.5f,x+w,y+r*.5f,x,y+r,x-w,y+r*.5f,x-w,y-r*.5f);
            Lines(p,x-w,y-r*.5f,x,y,x+w,y-r*.5f);Line(p,x,y,x,y+r);
        }
        private static void Star(GraphicsPath p,float x,float y,float radius)
        {
            Curve(p,64,delegate(double t){return new PointF(x+(float)(radius*SignedPower(Math.Cos(t),4)),y+(float)(radius*SignedPower(Math.Sin(t),4)));},Math.PI*2,true);
        }
        private static GraphicsPath Scaled(GraphicsPath path,float scale,float dx,float dy)
        {
            GraphicsPath result=(GraphicsPath)path.Clone();using(Matrix matrix=new Matrix(scale,0,0,scale,dx,dy))result.Transform(matrix);return result;
        }
        private static Bitmap Render(ProceduralMedalSpec spec,MedalTier tier,float scale)
        {
            int pixels=(int)Math.Ceiling(LogicalSize*scale);Bitmap bitmap=new Bitmap(pixels,pixels,PixelFormat.Format32bppPArgb);
            try
            {
                using(Graphics g=Graphics.FromImage(bitmap))
                using(MedalGeometry geometry=CreateGeometry(spec,tier))
                {
                    g.Clear(Color.Transparent);g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    g.TranslateTransform(pixels/2f,pixels/2f);g.ScaleTransform(pixels*.49f,pixels*.49f);
                    Color metal=Materials[(int)tier],dark=tier==MedalTier.Iron?Color.FromArgb(39,45,55):Mix(metal,Color.FromArgb(14,19,31),.77);
                    Color light=tier==MedalTier.Iron?Color.FromArgb(102,112,128):Mix(metal,Color.White,.72);
                    using(GraphicsPath shadow=Scaled(geometry.Outline,1,.014f,.035f))using(SolidBrush b=new SolidBrush(Color.FromArgb(100,0,0,0)))g.FillPath(b,shadow);
                    using(LinearGradientBrush face=new LinearGradientBrush(new RectangleF(-1,-1,2,2),dark,metal,45))
                    {
                        ColorBlend blend=new ColorBlend();blend.Positions=new float[]{0,.22f,.42f,.53f,.72f,1};
                        blend.Colors=new[]{dark,Mix(metal,Color.White,.23),dark,metal,Mix(metal,light,.45),dark};
                        if(tier==MedalTier.Diamond)blend.Colors=new[]{Color.FromArgb(32,45,88),Color.FromArgb(99,186,228),Color.FromArgb(49,67,137),Color.FromArgb(164,133,228),Color.FromArgb(186,229,255),Color.FromArgb(56,57,117)};
                        face.InterpolationColors=blend;g.FillPath(face,geometry.Outline);
                    }
                    GraphicsState clip=g.Save();g.SetClip(geometry.Outline,CombineMode.Intersect);
                    // Deterministic 45-degree brushed metal; no random texture or animation invalidation.
                    using(Pen hair=new Pen(Color.FromArgb(tier==MedalTier.Iron?9:19,light),.004f))
                        for(int i=-100;i<=100;i++){float offset=i*.018f;g.DrawLine(hair,-1,offset-1,1,offset+1);}
                    if(tier>=MedalTier.Silver)
                    {
                        using(Pen patternShadow=new Pen(Color.FromArgb(100,dark),.018f))g.DrawPath(patternShadow,geometry.Pattern);
                        using(Pen patternLight=new Pen(Color.FromArgb(105,metal),.007f))g.DrawPath(patternLight,geometry.Pattern);
                    }
                    using(GraphicsPath field=Scaled(geometry.Outline,.78f,0,0))
                    using(SolidBrush tint=new SolidBrush(Color.FromArgb(tier==MedalTier.Iron?55:80,dark)))g.FillPath(tint,field);
                    g.Restore(clip);
                    using(Pen outer=new Pen(dark,.043f))g.DrawPath(outer,geometry.Outline);
                    using(GraphicsPath rim=Scaled(geometry.Outline,.967f,0,-.005f))using(Pen highlight=new Pen(light,tier==MedalTier.Iron?.010f:.016f))g.DrawPath(highlight,rim);
                    using(GraphicsPath inner=Scaled(geometry.Outline,.865f,0,0))
                    {
                        using(Pen bevel=new Pen(dark,.025f))g.DrawPath(bevel,inner);
                        if(tier>=MedalTier.Silver)using(GraphicsPath top=Scaled(inner,1,-.005f,-.012f))using(Pen high=new Pen(Color.FromArgb(160,light),.009f))g.DrawPath(high,top);
                    }
                    if(tier>=MedalTier.Gold)
                    {
                        using(SolidBrush pearl=new SolidBrush(light))
                            for(int i=0;i<64;i++){PointF pt=Polar(.728,i*Math.PI/32);if(geometry.Outline.IsVisible(pt))g.FillEllipse(pearl,pt.X-.009f,pt.Y-.009f,.018f,.018f);}
                    }
                    if(tier==MedalTier.Diamond && spec.Outline!=MedalOutline.HarmonicStar)
                        using(Pen ray=new Pen(Color.FromArgb(200,light),.011f))
                            for(int i=0;i<40;i++){double t=i*Math.PI/20;PointF a=Polar(.91,t),b=Polar(.965,t);g.DrawLine(ray,a,b);}
                    using(GraphicsPath raised=Scaled(geometry.Solid,1,0,.018f))using(SolidBrush shade=new SolidBrush(dark))g.FillPath(shade,raised);
                    using(LinearGradientBrush symbol=new LinearGradientBrush(new RectangleF(-.5f,-.5f,1,1),light,metal,45))g.FillPath(symbol,geometry.Solid);
                    using(Pen edge=new Pen(dark,.017f)){edge.LineJoin=LineJoin.Round;g.DrawPath(edge,geometry.Solid);}
                    using(Pen inset=new Pen(dark,.057f)){inset.LineJoin=LineJoin.Round;inset.StartCap=inset.EndCap=LineCap.Round;g.DrawPath(inset,geometry.Lines);}
                    using(Pen line=new Pen(tier==MedalTier.Iron?metal:light,.029f)){line.LineJoin=LineJoin.Round;line.StartCap=line.EndCap=LineCap.Round;g.DrawPath(line,geometry.Lines);}
                    for(int i=0;i<(int)tier;i++)
                        using(GraphicsPath star=new GraphicsPath())
                        {
                            Star(star,(i-((int)tier-1)/2f)*.16f,.60f,.055f);
                            using(SolidBrush recess=new SolidBrush(dark))g.FillPath(recess,star);
                            using(Pen bevel=new Pen(metal,.009f))g.DrawPath(bevel,star);
                        }
                }
                return bitmap;
            }
            catch { bitmap.Dispose();throw; }
        }
        private static Color Mix(Color a,Color b,double t)
        {return Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));}
        public void Dispose()
        {
            lock(_gate){if(_disposed)return;_disposed=true;foreach(Bitmap bitmap in _cache.Values)bitmap.Dispose();_cache.Clear();}
        }
    }
}
