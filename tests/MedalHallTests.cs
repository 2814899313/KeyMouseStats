using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KeyMouseStats;

internal static class MedalHallTests
{
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private static int _checks;
    private static object Field(object target,string name){return target.GetType().GetField(name,Private).GetValue(target);}
    private static void Set(object target,string name,object value){target.GetType().GetField(name,Private).SetValue(target,value);}
    private static object Call(object target,string name,params object[] args){return target.GetType().GetMethod(name,Private).Invoke(target,args);}
    private static void Check(bool value,string label){if(!value)throw new Exception(label);_checks++;}
    [STAThread] private static void Main(){Environment.ExitCode=KeyMouseStats.Tests.TestDiagnostics.Run("MedalHallTests",Run);}
    private static MedalHallSnapshot Fixture()
    {
        MedalAchievement[] entries=new MedalAchievement[MedalCatalog.All.Length];
        for(int i=0;i<entries.Length;i++)
        {
            ProceduralMedalSpec spec=MedalCatalog.All[i];DateTime?[] dates=new DateTime?[4];int tier=i%5;
            double value=spec.IsEgg?i%2: tier==0?0:spec.Thresholds[tier-1];
            if(spec.IsEgg){if(value>0)dates[(int)spec.EggTier-1]=new DateTime(2025,1,1).AddDays(i);}
            else for(int t=0;t<tier;t++)dates[t]=new DateTime(2025,1,1).AddDays(i+t);
            entries[i]=new MedalAchievement(spec,value,dates,"全历史合成证据，用于离线验证。");
        }
        return new MedalHallSnapshot(entries,new DateTime(2026,1,1));
    }
    private static void Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"MedalHallTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        Store.DataDirectory=dir;RimeTextStats.PathOverride=Path.Combine(dir,"missing.csv");Store.ThemeId=0;Motion.Live=false;
        try
        {
            using(Dashboard form=new Dashboard())
            using(Bitmap canvas=new Bitmap(1072,724,PixelFormat.Format32bppArgb))
            {
                form.ClientSize=canvas.Size;Set(form,"_s",1f);Call(form,"RebuildFonts");Set(form,"_medalClosed",1);Set(form,"_hanziClosed",1);
                Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                Check(((string[])Field(form,"_tabNames")).Length==9,"page titles stay indexed by the nine TabId values");
                Check(((string[])Field(form,"_tabNames"))[2]=="时间洞察","Hours(2) carries the merged time insight page");
                Check(((RectangleF[])Field(form,"_tabRects")).Length==8,"sidebar shows eight NavOrder pages");
                Point logo=new Point(36,44),outside=new Point(-100,-100);
                Call(form,"ProcessMouseMove",outside,logo);Check(form.Cursor==Cursors.Hand,"brand icon hand cursor");
                MouseEventArgs click=new MouseEventArgs(MouseButtons.Left,1,logo.X,logo.Y,0);
                Call(form,"OnMouseDown",click);Check(!(bool)Field(form,"_medalHall"),"logo mouse down does not drag or enter prematurely");
                Call(form,"OnMouseClick",click);Check((bool)Field(form,"_medalHall"),"actual logo click opens hall");
                MedalHallSnapshot snapshot=Fixture();Set(form,"_medalSnapshot",snapshot);Call(form,"RebuildMedalView");
                ProceduralMedalRenderer renderer=(ProceduralMedalRenderer)Field(form,"_medalRenderer");renderer.Warm(snapshot,1,null);
                Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                Check(((RectangleF)Field(form,"_exportRect")).IsEmpty,"no irrelevant export or extra exit button");
                Check(((string)Call(form,"FooterHint")).Contains("荣誉勋章馆"),"empty hover copies the current hall context");
                Check(form.Controls.Count==0,"hall creates no child controls");
                Call(form,"OnMouseClick",click);Check(!(bool)Field(form,"_medalHall"),"second logo click returns to previous page");
                Call(form,"OnMouseClick",click);KeyEventArgs esc=new KeyEventArgs(Keys.Escape);Call(form,"OnKeyDown",esc);
                Check(!(bool)Field(form,"_medalHall")&&!form.IsDisposed&&esc.Handled,"Escape returns without closing window");
                int[] nav={0,1,2,3,4,6,7,8};
                for(int i=0;i<nav.Length;i++)
                {
                    object previous=Field(form,"_tab");Call(form,"OnMouseClick",click);Call(form,"OnKeyDown",new KeyEventArgs(Keys.Escape));
                    Check(object.Equals(previous,Field(form,"_tab")),"Escape preserves current analysis page");
                    Call(form,"OnMouseClick",click);Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                    RectangleF tab=((RectangleF[])Field(form,"_tabRects"))[i];
                    Call(form,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,(int)tab.X+14,(int)tab.Y+14,0));
                    Check(!(bool)Field(form,"_medalHall")&&Convert.ToInt32(Field(form,"_tab"))==nav[i],"all eight sidebar routes leave hall");
                }
                // 数字键保留历史键位:3 与 6 都进时间洞察(6 直达活跃日历),7/8/9 仍是字符/日报/点击热区。
                int[] digit={0,1,2,3,4,2,6,7,8};
                for(int d=0;d<digit.Length;d++)
                {
                    Set(form,"_hourView",0);
                    Call(form,"OnMouseClick",click);Check((bool)Field(form,"_medalHall"),"hall reopens before digit "+(d+1));
                    Call(form,"OnKeyDown",new KeyEventArgs((Keys)((int)Keys.D1+d)));
                    Check(!(bool)Field(form,"_medalHall")&&Convert.ToInt32(Field(form,"_tab"))==digit[d],"numeric key "+(d+1)+" leaves hall to its page");
                    if(d==2)Check((int)Field(form,"_hourView")==0,"key 3 keeps the current time insight view");
                    if(d==5)Check((int)Field(form,"_hourView")==3,"key 6 opens time insight calendar view");
                }
                // 左右方向键在勋章馆里沿 8 项 NavOrder 循环,跳过 Insights(5) 别名。
                Set(form,"_tab",Enum.ToObject(typeof(Dashboard).GetNestedType("TabId",BindingFlags.NonPublic),4));
                Call(form,"OnMouseClick",click);Call(form,"OnKeyDown",new KeyEventArgs(Keys.Right));
                Check(!(bool)Field(form,"_medalHall")&&Convert.ToInt32(Field(form,"_tab"))==6,"Right from apps skips the insights alias");
                Call(form,"OnMouseClick",click);Call(form,"OnKeyDown",new KeyEventArgs(Keys.Left));
                Check(Convert.ToInt32(Field(form,"_tab"))==4,"Left from text returns to apps");
                Set(form,"_tab",Enum.ToObject(typeof(Dashboard).GetNestedType("TabId",BindingFlags.NonPublic),8));
                Call(form,"OnMouseClick",click);Call(form,"OnKeyDown",new KeyEventArgs(Keys.Right));
                Check(Convert.ToInt32(Field(form,"_tab"))==0,"Right from last page wraps to overview");
                Set(form,"_tab",Enum.ToObject(typeof(Dashboard).GetNestedType("TabId",BindingFlags.NonPublic),5));
                Call(form,"OnMouseClick",click);Call(form,"OnKeyDown",new KeyEventArgs(Keys.Right));
                Check(Convert.ToInt32(Field(form,"_tab"))==3,"legacy insights alias navigates from the hours slot");
                // 主题预览:勋章馆里点主题色点只换主题,不离开勋章馆、不改侧栏 8 项。
                Call(form,"OnMouseClick",click);Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                RectangleF dot=((RectangleF[])Field(form,"_themeRects"))[0];
                if(!dot.IsEmpty)
                {
                    Call(form,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,(int)(dot.X+dot.Width/2),(int)(dot.Y+dot.Height/2),0));
                    Check((bool)Field(form,"_medalHall"),"theme preview click keeps the hall open");
                    Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                    Check(((RectangleF[])Field(form,"_tabRects")).Length==8,"theme preview keeps eight sidebar rows");
                    Call(form,"OnMouseClick",click);
                }
                else Call(form,"OnMouseClick",click);
                Check(!(bool)Field(form,"_medalHall"),"hall closed before filter checks");
                Call(form,"OnMouseClick",click);Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                long misses=renderer.CacheMisses;
                Check(snapshot.Entries.Length==48,"hall fixture covers all 48 medals");
                foreach(int cabinet in new[]{0,1,2,3,-1})
                {
                    Call(form,"ApplyChip",801+cabinet);Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                    MedalAchievement[] view=(MedalAchievement[])Field(form,"_medalView");
                    Check(view.Length==(cabinet<0?48:12),"cabinet chip shows its twelve medals");
                    foreach(MedalAchievement e in view)Check(cabinet<0||e.Spec.Cabinet==cabinet,"cabinet filter");
                    if(cabinet==3){bool eggs=false;foreach(MedalAchievement e in view)eggs|=e.Spec.IsEgg;Check(eggs,"easter eggs live inside the themed cabinets");}
                }
                Call(form,"ApplyChip",801);Call(form,"ApplyChip",806);Check((int)Field(form,"_medalCabinet")==0,"retired cabinet chip ids are ignored");
                Call(form,"ApplyChip",800);Check((int)Field(form,"_medalCabinet")==-1,"all-cabinets chip restores the full hall");
                foreach(int filter in new[]{1,2,3,0})
                {
                    Call(form,"ApplyChip",810+filter);Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                    foreach(MedalAchievement e in (MedalAchievement[])Field(form,"_medalView"))Check(filter==0||filter==1&&e.Tier>MedalTier.Iron||filter==2&&e.Tier==MedalTier.Iron||filter==3&&e.NearPromotion,"state filter");
                }
                Call(form,"ScrollMedals",100000f);Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                bool last=false;foreach(MedalAchievement e in (List<MedalAchievement>)Field(form,"_medalVisible"))last|=e.Spec.Index==47;
                Check(last,"scroll reaches the last medal of the last cabinet");
                Check((float)Field(form,"_medalMaxScroll")>0,"48 medals need a scrollable hall");
                Call(form,"OnKeyDown",new KeyEventArgs(Keys.Home));Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));
                Check((float)Field(form,"_medalScroll")==0,"Home scroll returns to top");
                Check(renderer.CacheMisses==misses,"all filters and scroll use prewarmed bitmaps");
                VerifyHover(form,canvas,renderer,1);
                Call(form,"OnFormClosed",new FormClosedEventArgs(CloseReason.None));Check(Field(form,"_medalRenderer")==null,"closing releases medal bitmaps");
            }
            foreach(float scale in new[]{1f,1.5f,2f})
                using(Dashboard form=new Dashboard())
                using(Bitmap canvas=new Bitmap((int)(950*scale),(int)(620*scale),PixelFormat.Format32bppArgb))
                {
                    form.ClientSize=canvas.Size;Set(form,"_s",scale);Call(form,"RebuildFonts");Set(form,"_medalClosed",1);Set(form,"_hanziClosed",1);
                    Set(form,"_medalHall",true);Set(form,"_medalSnapshot",Fixture());Call(form,"RebuildMedalView");
                    ProceduralMedalRenderer renderer=new ProceduralMedalRenderer();Set(form,"_medalRenderer",renderer);renderer.Warm((MedalHallSnapshot)Field(form,"_medalSnapshot"),scale,null);
                    Store.ThemeId=scale==1.5f?1:0;Paint(form,canvas,new Rectangle(Point.Empty,canvas.Size));VerifyHover(form,canvas,renderer,scale);
                    Call(form,"OnFormClosed",new FormClosedEventArgs(CloseReason.None));
                }
        }
        finally
        {
            RimeTextStats.PathOverride=null;
            foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);
        }
        Console.WriteLine("MedalHallTests: "+_checks+" assertions passed");
    }
    private static void VerifyHover(Dashboard form,Bitmap canvas,ProceduralMedalRenderer renderer,float scale)
    {
        long misses=renderer.CacheMisses;Point old=new Point(-100,-100);Set(form,"_mouse",old);
        for(int step=0;step<8;step++)
        {
            List<RectangleF> hits=(List<RectangleF>)Field(form,"_medalHits");RectangleF hit=hits[step%hits.Count];
            Point next=new Point((int)((176+hit.X+hit.Width*.7f)*scale),(int)((64+hit.Y+Math.Min(48,hit.Height/2))*scale));
            Call(form,"ProcessMouseMove",old,next);
            Check((int)Field(form,"_medalHover")>=0,"leading hover immediately resolves medal");
            Rectangle dirty=(Rectangle)Field(form,"_hoverCacheDirty");
            Check(!dirty.IsEmpty&&dirty.Width*dirty.Height<canvas.Width*canvas.Height*.8,"hover requests local dirty area");
            Paint(form,canvas,dirty);RectangleF tooltip=(RectangleF)Field(form,"_medalTooltipRect");
            Check(tooltip.Height==340&&tooltip.Right<=856&&tooltip.Left>=24,"full four-tier timeline fits compact page");
            using(Bitmap full=new Bitmap(canvas.Width,canvas.Height,PixelFormat.Format32bppArgb))
            {
                Paint(form,full,new Rectangle(Point.Empty,canvas.Size));
                Rectangle compare=Rectangle.FromLTRB((int)(200*scale),(int)(158*scale),canvas.Width-(int)(20*scale),canvas.Height-(int)(80*scale));
                Check(SamePixels(canvas,full,compare),"local hover matches complete repaint, no ghosts at DPI "+scale);
            }
            Check(((string)Field(form,"_hoverDetail")).Contains("青铜 I")&&((string)Field(form,"_hoverDetail")).Contains("星钻 IV"),"complete four-tier immutable details");old=next;
        }
        Check(renderer.CacheMisses==misses,"hover performs zero repeated mathematical rendering");
        Call(form,"OnMouseLeave",EventArgs.Empty);Paint(form,canvas,(Rectangle)Field(form,"_hoverCacheDirty"));
        Check(((RectangleF)Field(form,"_medalTooltipRect")).IsEmpty,"leaving clears prior tooltip locally");
    }
    private static void Paint(Dashboard form,Bitmap canvas,Rectangle clip)
    {using(Graphics g=Graphics.FromImage(canvas)){g.SetClip(clip);Call(form,"OnPaint",new PaintEventArgs(g,clip));}}
    private static bool SamePixels(Bitmap a,Bitmap b,Rectangle r)
    {
        BitmapData x=a.LockBits(r,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb),y=b.LockBits(r,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{byte[] l=new byte[r.Width*4],right=new byte[r.Width*4];for(int row=0;row<r.Height;row++){Marshal.Copy(IntPtr.Add(x.Scan0,row*x.Stride),l,0,l.Length);Marshal.Copy(IntPtr.Add(y.Scan0,row*y.Stride),right,0,right.Length);for(int i=0;i<l.Length;i++)if(l[i]!=right[i]){Console.WriteLine("First pixel difference at "+(r.X+i/4)+","+(r.Y+row)+" channel="+(i%4)+" partial="+l[i]+" full="+right[i]);return false;}}return true;}
        finally{a.UnlockBits(x);b.UnlockBits(y);}
    }
}
