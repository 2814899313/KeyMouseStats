using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>Offline synthetic preview only. Never invokes Program.Main, hooks, Store.Load or real logs.</summary>
internal static class MedalHallRender
{
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private static void Set(object target,string name,object value){target.GetType().GetField(name,Private).SetValue(target,value);}
    private static object Field(object target,string name){return target.GetType().GetField(name,Private).GetValue(target);}
    private static object Call(object target,string name,params object[] args){return target.GetType().GetMethod(name,Private).Invoke(target,args);}
    [STAThread] private static void Main(){Environment.ExitCode=KeyMouseStats.Tests.TestDiagnostics.Run("MedalHallRender",Run);}
    private static void Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"MedalHallRender-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        Store.DataDirectory=dir;RimeTextStats.PathOverride=Path.Combine(dir,"missing.csv");Motion.Live=false;
        string output=Path.Combine("artifacts","medal-verify","previews");Directory.CreateDirectory(output);
        try
        {
            int count=MedalCatalog.All.Length;MedalAchievement[] entries=new MedalAchievement[count];
            for(int i=0;i<count;i++)
            {
                ProceduralMedalSpec spec=MedalCatalog.All[i];int tier=(i+2)%5;DateTime?[] dates=new DateTime?[4];
                double value=spec.IsEgg?i%2: tier==0?spec.Thresholds[0]*.85:spec.Thresholds[tier-1]*1.05;
                if(spec.IsEgg){if(value>0)dates[(int)spec.EggTier-1]=new DateTime(2026,1,1).AddDays(i);}
                else for(int t=0;t<tier;t++)dates[t]=new DateTime(2025,5,1).AddDays(i*8+t*3);
                entries[i]=new MedalAchievement(spec,value,dates,"全历史合成夹具 · 首次达成日期均来自测试数据");
            }
            MedalHallSnapshot snapshot=new MedalHallSnapshot(entries,new DateTime(2026,12,1));
            using(Dashboard form=new Dashboard())
            {
                Set(form,"_medalClosed",1);Set(form,"_hanziClosed",1);Set(form,"_medalHall",true);Set(form,"_medalSnapshot",snapshot);
                Set(form,"_medalStatus","全历史合成夹具 · 仅供离线预览");Call(form,"RebuildFonts");Call(form,"RebuildMedalView");
                ProceduralMedalRenderer renderer=new ProceduralMedalRenderer();Set(form,"_medalRenderer",renderer);
                Store.ThemeId=0;Render(form,output,"hall-dark",new Size(1072,724),1,false);
                Render(form,output,"hall-dark-timeline",new Size(1072,724),1,true);
                Store.ThemeId=1;Render(form,output,"hall-light-timeline",new Size(1072,724),1,true);
                Render(form,output,"hall-compact-timeline",new Size(950,620),1,true);
                Store.ThemeId=0;Render(form,output,"hall-dpi150-timeline",new Size(1608,1086),1.5f,true);
                Render(form,output,"hall-wide",new Size(1600,1000),1,false);
                Call(form,"ApplyMedalChip",804);Render(form,output,"hall-gear",new Size(1072,724),1,false);
                Call(form,"ScrollMedals",100000f);Render(form,output,"hall-gear-bottom",new Size(1072,724),1,false);
                Call(form,"ApplyMedalChip",800);Call(form,"ApplyMedalChip",812);Render(form,output,"hall-locked",new Size(1072,724),1,false);
                Call(form,"OnFormClosed",new FormClosedEventArgs(CloseReason.None));
            }
            using(ProceduralMedalRenderer renderer=new ProceduralMedalRenderer())
            using(Font font=new Font("Microsoft YaHei UI",12,FontStyle.Regular,GraphicsUnit.Pixel))
                for(int tier=0;tier<5;tier++)
                    using(Bitmap atlas=new Bitmap(1360,1104,PixelFormat.Format32bppArgb))
                    using(Graphics g=Graphics.FromImage(atlas))
                    {
                        g.Clear(Color.FromArgb(19,25,37));g.SmoothingMode=SmoothingMode.AntiAlias;
                        for(int i=0;i<count;i++)
                        {
                            int x=i%8*170,y=i/8*184;
                            Bitmap medal=renderer.Get(MedalCatalog.All[i],(MedalTier)tier,1.5f);
                            g.DrawImage(medal,new Rectangle(x+25,y+6,120,120));
                            using(SolidBrush ink=new SolidBrush(Color.FromArgb(224,229,238)))
                            using(StringFormat center=new StringFormat{Alignment=StringAlignment.Center})
                            {
                                g.DrawString(MedalCatalog.All[i].Name,font,ink,new RectangleF(x,y+130,170,22),center);
                                g.DrawString(MedalCatalog.TierNames[tier],font,ink,new RectangleF(x,y+154,170,22),center);
                            }
                        }
                        atlas.Save(Path.Combine(output,"atlas-tier-"+tier+".png"),ImageFormat.Png);
                    }
            Console.WriteLine("MedalHallRender: 14 synthetic previews ("+count+" medals) in "+Path.GetFullPath(output));
        }
        finally{RimeTextStats.PathOverride=null;foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
    }
    private static void Render(Dashboard form,string output,string name,Size size,float scale,bool tooltip)
    {
        form.ClientSize=size;Set(form,"_s",scale);Set(form,"_mouse",new Point(-100,-100));Call(form,"ClearHoverCache");
        ProceduralMedalRenderer renderer=(ProceduralMedalRenderer)Field(form,"_medalRenderer");renderer.Warm((MedalHallSnapshot)Field(form,"_medalSnapshot"),scale,null);
        using(Bitmap canvas=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb))
        using(Graphics g=Graphics.FromImage(canvas))
        {
            Call(form,"OnPaint",new PaintEventArgs(g,new Rectangle(Point.Empty,size)));
            if(tooltip)
            {
                System.Collections.Generic.List<RectangleF> hits=(System.Collections.Generic.List<RectangleF>)Field(form,"_medalHits");
                RectangleF hit=hits[Math.Min(2,hits.Count-1)];Set(form,"_mouse",new Point((int)((176+hit.X+hit.Width/2)*scale),(int)((64+hit.Y+50)*scale)));
                Call(form,"OnPaint",new PaintEventArgs(g,new Rectangle(Point.Empty,size)));
            }
            canvas.Save(Path.Combine(output,name+".png"),ImageFormat.Png);
        }
    }
}
