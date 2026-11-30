using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 字符页 hover 空间索引、已发布几何及提示缓存回归。
/// 全部输入为内存合成数据;不调用 Dashboard.OnLoad / Program.Main,不读取真实 Rime 日志。
/// </summary>
internal static class TextHoverPerfTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _checks;

    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        _checks++;
    }

    private static object Field(object target, string name)
    {
        return target.GetType().GetField(name, Private).GetValue(target);
    }

    private static void Set(object target, string name, object value)
    {
        target.GetType().GetField(name, Private).SetValue(target, value);
    }

    private static object Call(object target, string name, params object[] args)
    {
        return target.GetType().GetMethod(name, Private).Invoke(target, args);
    }

    [STAThread]
    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("TextHoverPerfTests", Run);
    }

    private static void Run()
    {
        SpatialIndexMatchesLinearScan();
        using (Dashboard form = new Dashboard())
        {
            form.ClientSize = new Size(1072, 724);
            Set(form, "_s", 1f);
            GeometryIsPublishedAtomically(form);
            TooltipCacheTracksTextSnapshot(form);
            TooltipRectTracksPaintedBounds(form);
            typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form,
                new object[] { new FormClosedEventArgs(CloseReason.None) });
        }
        Console.WriteLine("TextHoverPerfTests: " + _checks + " assertions passed");
    }

    private static void SpatialIndexMatchesLinearScan()
    {
        Type indexType = typeof(Dashboard).GetNestedType("TextHoverSpatialIndex", BindingFlags.NonPublic);
        Check(indexType != null, "text-local spatial index exists");
        object index = Activator.CreateInstance(indexType, true);
        MethodInfo build = indexType.GetMethod("Build", Private);
        MethodInfo hit = indexType.GetMethod("Hit", Private);
        Random random = new Random(1729);
        List<RectangleF> rectangles = new List<RectangleF>();
        for (int i = 0; i < 400; i++)
        {
            float x = random.Next(-500, 1800);
            float y = random.Next(-300, 900);
            float w = random.Next(4, 220);
            float h = random.Next(4, 150);
            rectangles.Add(new RectangleF(x, y, w, h));
        }
        // Containment and insertion order must survive overlap and negative coordinates.
        rectangles.Add(new RectangleF(-64, -64, 128, 128));
        rectangles.Add(new RectangleF(-20, -20, 40, 40));
        build.Invoke(index, new object[] { rectangles });

        for (int i = 0; i < 6000; i++)
        {
            PointF point = new PointF(random.Next(-600, 1900) + 0.25f, random.Next(-400, 1000) + 0.75f);
            Check(Convert.ToInt32(hit.Invoke(index, new object[] { point, false })) == LinearHit(rectangles, point, false),
                "indexed first-hit matches original ordered scan");
            Check(Convert.ToInt32(hit.Invoke(index, new object[] { point, true })) == LinearHit(rectangles, point, true),
                "indexed last-hit matches reverse ordered scan");
        }
        Check(Convert.ToInt32(hit.Invoke(index, new object[] { new PointF(float.NaN, 0), false })) == -1,
            "non-finite point misses safely");
    }

    private static int LinearHit(IList<RectangleF> rectangles, PointF point, bool lastWins)
    {
        if (lastWins)
        {
            for (int i = rectangles.Count - 1; i >= 0; i--)
                if (rectangles[i].Contains(point)) return i;
        }
        else
        {
            for (int i = 0; i < rectangles.Count; i++)
                if (rectangles[i].Contains(point)) return i;
        }
        return -1;
    }

    private static void GeometryIsPublishedAtomically(Dashboard form)
    {
        RimeSlice slice = new RimeSlice();
        Set(form, "_rimeSlice", slice);
        Set(form, "_rimeSliceRange", 1);
        Call(form, "BeginTextHoverGeometry");
        Call(form, "AddTextHit", new RectangleF(10, 20, 90, 35), 7, 0);
        Set(form, "_mouse", new Point(176 + 20, 64 + 28));

        Call(form, "UpdateTextHover", false);
        Check(Convert.ToInt32(Field(form, "_textHoverKind")) == -1,
            "nested update cannot observe half-built text geometry");

        Call(form, "CompleteTextHoverGeometry");
        Call(form, "UpdateTextHover", false);
        Check(Convert.ToInt32(Field(form, "_textHoverKind")) == 7
            && Convert.ToInt32(Field(form, "_textHoverIndex")) == 0,
            "published geometry hits its registered target");
    }

    private static void TooltipCacheTracksTextSnapshot(Dashboard form)
    {
        RimeSlice slice = new RimeSlice();
        slice.Chars = 90000;
        for (int i = 0; i < 80; i++)
        {
            RimeAppSummary app = new RimeAppSummary();
            app.Path = @"C:\Synthetic\app" + i.ToString("000") + ".exe";
            app.Chars = 90000 - i;
            app.Commits = 1000 + i;
            app.Hanzi = 80000 - i;
            app.CharCounts[0x4E2D] = 100 - i;
            app.PhraseCounts["键盘统计"] = 20 + i;
            app.PhraseCounts["统计窗口"] = 10 + i;
            slice.Apps[app.Path] = app;
        }

        Set(form, "_rimeSlice", slice);
        Set(form, "_rimeStats", null);
        Set(form, "_textRange", 2);
        Set(form, "_textChart", 0);
        Set(form, "_textWordMode", 0);
        Set(form, "_textWordTab", 2);
        Set(form, "_textCharFilter", 0);
        Set(form, "_textBlurRecent", false);
        Set(form, "_textHoverCacheSlice", null);
        Set(form, "_textHoverAppTooltips", null);
        ((Dictionary<int, string>)Field(form, "_textHoverTooltipCache")).Clear();

        string first = (string)Call(form, "TextHoverText", 5, 0);
        string[] appTooltips = (string[])Field(form, "_textHoverAppTooltips");
        Check(first.Length > 0 && appTooltips != null && appTooltips.Length == 5,
            "synthetic app tooltip prepares one capped TopApps snapshot");
        bool sameText = true;
        Stopwatch watch = Stopwatch.StartNew();
        for (int i = 0; i < 20000; i++)
        {
            string repeated = (string)Call(form, "TextHoverText", 5, 0);
            if (!object.ReferenceEquals(first, repeated)) sameText = false;
        }
        watch.Stop();
        Check(sameText, "same app target reuses cached tooltip text");
        Check(object.ReferenceEquals(appTooltips, Field(form, "_textHoverAppTooltips")),
            "same target does not rerun TopApps / PickPhrases ordering");
        Check(((Dictionary<int, string>)Field(form, "_textHoverTooltipCache")).Count == 1,
            "one stable target has one cache entry");
        Console.WriteLine("Text hover cache: same synthetic app target n=20000 wall="
            + watch.Elapsed.TotalMilliseconds.ToString("0.000") + " ms");

        Set(form, "_textWordTab", 1);
        Call(form, "TextHoverText", 5, 0);
        Check(!object.ReferenceEquals(appTooltips, Field(form, "_textHoverAppTooltips")),
            "subview change rebuilds tooltip snapshot");
        string[] subviewTooltips = (string[])Field(form, "_textHoverAppTooltips");

        Set(form, "_textRange", 3);
        Call(form, "TextHoverText", 5, 0);
        Check(!object.ReferenceEquals(subviewTooltips, Field(form, "_textHoverAppTooltips")),
            "range change rebuilds tooltip snapshot");
        string[] rangeTooltips = (string[])Field(form, "_textHoverAppTooltips");

        Set(form, "_textCharFilter", 1);
        Call(form, "TextHoverText", 5, 0);
        Check(!object.ReferenceEquals(rangeTooltips, Field(form, "_textHoverAppTooltips")),
            "filter change rebuilds tooltip snapshot");
        string[] filterTooltips = (string[])Field(form, "_textHoverAppTooltips");

        RimeSlice replacement = new RimeSlice();
        replacement.Chars = slice.Chars;
        replacement.Apps.Add("replacement.exe", new RimeAppSummary { Path = "replacement.exe", Chars = 1 });
        Set(form, "_rimeSlice", replacement);
        Call(form, "TextHoverText", 5, 0);
        Check(!object.ReferenceEquals(filterTooltips, Field(form, "_textHoverAppTooltips")),
            "replacement RimeSlice object invalidates tooltip snapshot");
        Set(form, "_rimeSlice", slice);

        List<string> labels = (List<string>)Field(form, "_textTopLabels");
        List<long> values = (List<long>)Field(form, "_textTopValues");
        labels.Clear(); values.Clear(); labels.Add("键盘"); values.Add(12);
        Call(form, "CommitTextTopSnapshot");
        string oldTop = (string)Call(form, "TextHoverText", 4, 0);
        labels[0] = "鼠标"; values[0] = 24;
        Call(form, "CommitTextTopSnapshot");
        string newTop = (string)Call(form, "TextHoverText", 4, 0);
        Check(oldTop != newTop && newTop.IndexOf("鼠标", StringComparison.Ordinal) >= 0,
            "top data version invalidates cached grid tooltip");
    }

    private static void TooltipRectTracksPaintedBounds(Dashboard form)
    {
        Set(form, "_fSmall", new Font("Segoe UI", 11, FontStyle.Regular, GraphicsUnit.Pixel));
        Set(form, "_mouse", new Point(176 + 100, 64 + 100));
        Set(form, "_textHoverText", "synthetic tooltip content");
        using (Bitmap bitmap = new Bitmap(1072, 724))
        using (Graphics graphics = Graphics.FromImage(bitmap))
            Call(form, "PaintTextTooltip", graphics);
        RectangleF rect = (RectangleF)Field(form, "_textTooltipRect");
        Check(!rect.IsEmpty && rect.Width > 0 && rect.Height > 0,
            "paint stores actual tooltip bounds in content coordinates");

        Set(form, "_textHoverText", "");
        using (Bitmap bitmap = new Bitmap(1072, 724))
        using (Graphics graphics = Graphics.FromImage(bitmap))
            Call(form, "PaintTextTooltip", graphics);
        Check(((RectangleF)Field(form, "_textTooltipRect")).IsEmpty,
            "no tooltip clears its recorded bounds");
    }
}
