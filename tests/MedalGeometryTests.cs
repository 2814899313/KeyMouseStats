using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using KeyMouseStats;

internal static class MedalGeometryTests
{
    private static int _checks;
    private static void Check(bool value,string label){if(!value)throw new Exception(label);_checks++;}
    private static void Main(){Environment.ExitCode=KeyMouseStats.Tests.TestDiagnostics.Run("MedalGeometryTests",Run);}
    private static void Run()
    {
        HashSet<string> symbols=new HashSet<string>();
        foreach(ProceduralMedalSpec spec in MedalCatalog.All)
            for(int tier=0;tier<5;tier++)using(MedalGeometry geometry=ProceduralMedalRenderer.CreateGeometry(spec,(MedalTier)tier))
            {
                Validate(geometry.Outline,spec.Id+" outline");Validate(geometry.Pattern,spec.Id+" pattern");
                Validate(geometry.Solid,spec.Id+" symbol fill");Validate(geometry.Lines,spec.Id+" symbol lines");
                Check(geometry.Outline.PointCount>=12,"closed nondegenerate contour");
                Check(geometry.Outline.IsVisible(0,0),"contour encloses center");
                if(tier==0){string key=geometry.Solid.PointCount+":"+geometry.Lines.PointCount+":"+geometry.Lines.GetBounds();Check(symbols.Add(key),"each medal has a distinct totem");}
                Check(geometry.Pattern.PointCount>0&&geometry.Lines.PointCount+geometry.Solid.PointCount>0,spec.Id+" draws a pattern and a totem");
            }
        HashSet<MedalPattern> used=new HashSet<MedalPattern>();foreach(ProceduralMedalSpec spec in MedalCatalog.All)used.Add(spec.Pattern);
        foreach(MedalPattern pattern in Enum.GetValues(typeof(MedalPattern)))Check(used.Contains(pattern),"every parametric pattern is used: "+pattern);
        using(ProceduralMedalRenderer cache=new ProceduralMedalRenderer())
        {
            foreach(float dpi in new[]{1f,1.5f,2f})
                foreach(ProceduralMedalSpec spec in MedalCatalog.All)
                    for(int tier=0;tier<5;tier++)
                    {
                        Bitmap bitmap=cache.Get(spec,(MedalTier)tier,dpi);
                        Check(bitmap.PixelFormat==PixelFormat.Format32bppPArgb,"premultiplied cache format");
                        Check(bitmap.Width==(int)Math.Ceiling(120*dpi),"physical DPI raster size");
                        Check(bitmap.GetPixel(0,0).A==0,"transparent unbounded corners");
                        Check(bitmap.GetPixel(bitmap.Width/2,bitmap.Height/2).A>0,"nonempty rendered medal");
                        Check(object.ReferenceEquals(bitmap,cache.Get(spec,(MedalTier)tier,dpi)),"identity cache hit");
                    }
            Check(MedalCatalog.All.Length==48,"geometry covers all 48 medals");
            long misses=cache.CacheMisses;
            for(int repeat=0;repeat<30;repeat++)foreach(ProceduralMedalSpec spec in MedalCatalog.All)cache.Get(spec,MedalTier.Gold,1);
            Check(cache.CacheMisses==misses && cache.CachedCount==MedalCatalog.All.Length*15,"scroll and hover cause zero geometry recalculation");
            Check(cache.CacheHits>=MedalCatalog.All.Length*45,"warm repeated access hit rate is 100 percent");
            Check(object.ReferenceEquals(cache.Get(MedalCatalog.All[0],MedalTier.Iron,float.NaN),cache.Get(MedalCatalog.All[0],MedalTier.Iron,1)),"invalid DPI sanitized");
        }
        ProceduralMedalRenderer disposed=new ProceduralMedalRenderer();disposed.Get(MedalCatalog.All[0],MedalTier.Bronze,1);disposed.Dispose();disposed.Dispose();
        Check(disposed.CachedCount==0,"dispose releases all bitmaps");
        bool throws=false;try{disposed.Get(MedalCatalog.All[0],MedalTier.Bronze,1);}catch(ObjectDisposedException){throws=true;}
        Check(throws,"disposed renderer cannot resurrect resources");
        Console.WriteLine("MedalGeometryTests: "+_checks+" assertions passed");
    }
    private static void Validate(GraphicsPath path,string label)
    {
        if(path.PointCount==0)return;
        foreach(PointF p in path.PathPoints)
            Check(!float.IsNaN(p.X)&&!float.IsInfinity(p.X)&&!float.IsNaN(p.Y)&&!float.IsInfinity(p.Y)
                &&Math.Abs(p.X)<=1.001f&&Math.Abs(p.Y)<=1.001f,label+" has finite normalized coordinates");
    }
}
