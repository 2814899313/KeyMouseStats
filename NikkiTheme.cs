using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace KeyMouseStats
{
    // A theme owns its original artwork for its entire active lifetime. No cross-theme LRU.
    internal static class ThemeAssets
    {
        private static readonly Dictionary<int,string[]> Catalog=new Dictionary<int,string[]>{
            {5,new[]{"NikkiEmotes","NikkiDream","NikkiPoseTrend","NikkiPoseHours","NikkiPoseKeys","NikkiPoseApps","NikkiPoseInsights","NikkiText","NikkiDay","NikkiHeat"}},
            {6,new[]{"HaloIcons","HaloOverview","HaloTrend","HaloHours","HaloKeys","HaloApps","HaloInsights","HaloText","HaloDay","HaloHeat"}},
            {7,new[]{"ResidentIcons","ResidentOverview","ResidentTrend","ResidentHours","ResidentKeys","ResidentApps","ResidentInsights","ResidentText","ResidentDay","ResidentHeat"}},
            {8,new[]{"MinecraftIcons","MinecraftOverview","MinecraftTrend","MinecraftHours","MinecraftKeys","MinecraftApps","MinecraftInsights","MinecraftText","MinecraftDay","MinecraftHeat"}},
            {9,new[]{"BalatroIcons","BalatroBackgrounds","BalatroText","BalatroDay","BalatroHeat"}},
            {10,new[]{"WuxiaUi","WuxiaWidget","WuxiaBackgrounds","WuxiaText","WuxiaDay","WuxiaHeat"}},
            {11,new[]{"EuroTruckIcons","EuroTruckWidget","EuroTruckOverview","EuroTruckTrend","EuroTruckHours","EuroTruckKeys","EuroTruckApps","EuroTruckInsights","EuroTruckText","EuroTruckDay","EuroTruckHeat"}},
            {2,new[]{"OriIcons","OriKeyOrnaments","OriWidget","OriReport","OriOverview","OriTrend","OriHours","OriKeys","OriApps","OriInsights","OriText","OriDay","OriHeat"}},
            {12,new[]{"GujianIcons","GujianKeyOrnaments","GujianWidget","GujianReport","GujianOverview","GujianTrend","GujianHours","GujianKeys","GujianApps","GujianInsights","GujianText","GujianDay","GujianHeat"}}
        };
        internal static string[] ForTheme(int id){string[] names;return Catalog.TryGetValue(id,out names)?(string[])names.Clone():new string[0];}
    }
    internal static class ThemeImages
    {
        private sealed class Request{internal string Name;internal int Generation;}
        private static readonly object Gate=new object();
        private static readonly Dictionary<string,Image> Ready=new Dictionary<string,Image>(),Completed=new Dictionary<string,Image>();
        private static readonly HashSet<string> Pending=new HashSet<string>(),Failed=new HashSet<string>();
        private static readonly Queue<Request> Requests=new Queue<Request>();
        private static int theme=-1,generation;private static long bytes,reserved;private static bool running;
        internal const long Budget=96L*1024*1024;
        internal static int Revision,DecodeCount;
        internal static long ResidentBytes{get{return bytes;}}
        internal static long AllocatedBytes{get{lock(Gate)return reserved;}}
        internal static int Generation{get{EnsureTheme();return generation;}}
        internal static bool Loading{get{lock(Gate)return Pending.Count>0;}}
        // Called only by the UI thread, so a published bitmap cannot be disposed while being painted.
        internal static void EnsureTheme()
        {
            int next=ArtTheme.Validate(Store.ThemeId);if(theme==next)return;
            lock(Gate)
            {
                generation++;theme=next;foreach(Image image in Ready.Values)image.Dispose();Ready.Clear();
                foreach(Image image in Completed.Values)if(image!=null)image.Dispose();Completed.Clear();Pending.Clear();Failed.Clear();Requests.Clear();bytes=reserved=0;
                foreach(string name in ThemeAssets.ForTheme(theme)){if(!Pending.Add(name))continue;Requests.Enqueue(new Request{Name=name,Generation=generation});}
                if(Requests.Count>0&&!running){running=true;System.Threading.ThreadPool.QueueUserWorkItem(delegate{Decode();});}
                System.Threading.Interlocked.Increment(ref Revision);
            }
        }
        internal static Image Get(string name)
        {
            EnsureTheme();
            lock(Gate)
            {
                // Publish every completion, not only the image the current page happens to request.
                foreach(KeyValuePair<string,Image> pair in Completed){Pending.Remove(pair.Key);if(pair.Value==null)Failed.Add(pair.Key);else{Ready[pair.Key]=pair.Value;bytes+=(long)pair.Value.Width*pair.Value.Height*4;}}
                Completed.Clear();
            }
            Image result;return Ready.TryGetValue(name,out result)?result:null;
        }
        private static void Decode()
        {
            for(;;)
            {
                Request job;lock(Gate){if(Requests.Count==0){running=false;return;}job=Requests.Dequeue();}
                Image result=null;long size=0;bool reservation=false;
                try
                {
                    using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(job.Name))
                    if(stream!=null)using(Image original=Image.FromStream(stream))
                    {
                        size=(long)original.Width*original.Height*4;
                        lock(Gate){if(job.Generation==generation&&size<=Budget-reserved){reserved+=size;reservation=true;}}
                        if(reservation){result=new Bitmap(original);System.Threading.Interlocked.Increment(ref DecodeCount);}
                    }
                }
                catch(Exception error)
                {
                    if(!(error is ArgumentException||error is OutOfMemoryException||error is System.Runtime.InteropServices.ExternalException||error is IOException))throw;
                    Program.LogFailure("Theme image "+job.Name,error);
                }
                lock(Gate)
                {
                    if(job.Generation!=generation){if(result!=null)result.Dispose();continue;}
                    if(reservation&&result==null)reserved-=size;
                    Completed[job.Name]=result;System.Threading.Interlocked.Increment(ref Revision);
                }
            }
        }
    }
    /// <summary>Copies an already baked device-pixel surface without consulting bitmap DPI metadata.</summary>
    internal static class ThemePixelCopy
    {
        internal static void Draw(Graphics g, Bitmap bitmap, Point destination)
        {
            GraphicsState state = g.Save();
            try
            {
                g.ResetTransform();
                g.PageUnit = GraphicsUnit.Pixel;
                g.PageScale = 1f;
                Rectangle target = new Rectangle(destination, bitmap.Size);
                RectangleF visible = RectangleF.Intersect(g.VisibleClipBounds, target);
                if (visible.Width <= 0f || visible.Height <= 0f) return;
                // Round outward so fractional clip edges cannot leave a one-pixel seam. The actual
                // Graphics clip stays intact, including holes, rounded shapes and disjoint regions.
                Rectangle copy = Rectangle.Intersect(target, Rectangle.FromLTRB(
                    (int)Math.Floor(visible.Left), (int)Math.Floor(visible.Top),
                    (int)Math.Ceiling(visible.Right), (int)Math.Ceiling(visible.Bottom)));
                if (copy.Width <= 0 || copy.Height <= 0) return;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.None;
                g.DrawImage(bitmap, copy, copy.X - target.X, copy.Y - target.Y,
                    copy.Width, copy.Height, GraphicsUnit.Pixel);
            }
            finally { g.Restore(state); }
        }

        internal static void GetDestination(Graphics g, RectangleF bounds, out Rectangle destination,
            out float scaleX, out bool axisAligned)
        {
            PointF[] corners = { bounds.Location, new PointF(bounds.Right, bounds.Top),
                new PointF(bounds.Left, bounds.Bottom), new PointF(bounds.Right, bounds.Bottom) };
            // TransformPoints includes the rasterizer's half-pixel offset in HighQuality mode.
            // Cache destinations describe pixel boundaries, so exclude that offset from rounding.
            PixelOffsetMode pixelOffset = g.PixelOffsetMode;
            try
            {
                g.PixelOffsetMode = PixelOffsetMode.None;
                g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, corners);
            }
            finally { g.PixelOffsetMode = pixelOffset; }
            float xx = corners[1].X - corners[0].X, xy = corners[1].Y - corners[0].Y;
            float yx = corners[2].X - corners[0].X, yy = corners[2].Y - corners[0].Y;
            float width = (float)Math.Sqrt(xx * xx + xy * xy);
            float height = (float)Math.Sqrt(yx * yx + yy * yy);
            scaleX = bounds.Width > 0f ? width / bounds.Width : 1f;
            axisAligned = xx > 0f && yy > 0f && Math.Abs(xy) < 0.001f && Math.Abs(yx) < 0.001f;
            if (axisAligned)
            {
                // Match the established destination rounding exactly. Rounding X and width
                // independently can shift the far edge by one pixel at fractional transforms.
                destination = Rectangle.Round(RectangleF.FromLTRB(
                    corners[0].X, corners[0].Y, corners[3].X, corners[3].Y));
            }
            else
            {
                float left = Math.Min(Math.Min(corners[0].X, corners[1].X), Math.Min(corners[2].X, corners[3].X));
                float top = Math.Min(Math.Min(corners[0].Y, corners[1].Y), Math.Min(corners[2].Y, corners[3].Y));
                float right = Math.Max(Math.Max(corners[0].X, corners[1].X), Math.Max(corners[2].X, corners[3].X));
                float bottom = Math.Max(Math.Max(corners[0].Y, corners[1].Y), Math.Max(corners[2].Y, corners[3].Y));
                destination = Rectangle.Round(RectangleF.FromLTRB(left, top, right, bottom));
            }
        }
    }

    internal static class NikkiArt
    {
        public static bool Active { get { return Store.ThemeId == 5; } }
        private static Image Artwork { get { return Load("NikkiDream"); } }
        private static Image Emotes { get { return Load("NikkiEmotes"); } }
        private static readonly string[] PageResources = { "NikkiDream", "NikkiPoseTrend", "NikkiPoseHours", "NikkiPoseKeys", "NikkiPoseApps", "NikkiPoseInsights", "NikkiText", "NikkiDay", "NikkiHeat" };
        public static bool HasPageArtwork(int page)
        {
            if(page<0 || page>=PageResources.Length)return false;
            if(page==0)return HasArtwork;
            return Load(PageResources[page])!=null;
        }
        public static void DrawPage(Graphics g,int page,RectangleF bounds)
        {
            if(!Active)return;
            if(page==0){Draw(g,bounds,.65f);return;}
            if(!HasPageArtwork(page))return;
            Image art=Load(PageResources[page]);
            DrawCached(g,art,WuxiaArt.Cover(new Rectangle(0,0,art.Width,art.Height),bounds),bounds,.92f,"page-background-"+page);
        }
        private static readonly Dictionary<string,Bitmap> Cache=new Dictionary<string,Bitmap>();
        private static readonly Queue<string> CacheOrder=new Queue<string>();
        private static long _cacheBytes;
        internal static int CacheBuilds;
        private static int cacheGeneration=-1,sourceSequence;
        private sealed class SourceIdentity{internal int Id;}
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image,SourceIdentity> SourceIds=new System.Runtime.CompilerServices.ConditionalWeakTable<Image,SourceIdentity>();
        private static Bitmap background;private static string backgroundKey;
        internal static long ScaledBytes{get{return _cacheBytes+(background==null?0:(long)background.Width*background.Height*4);}}
        internal static void SyncTheme(){ResetScaledTheme();}
        private static void ResetScaledTheme()
        {
            int current=ThemeImages.Generation;if(cacheGeneration==current)return;cacheGeneration=current;
            foreach(Bitmap item in Cache.Values)item.Dispose();Cache.Clear();CacheOrder.Clear();_cacheBytes=0;
            if(background!=null)background.Dispose();background=null;backgroundKey=null;
        }
        internal static Image Load(string name)
        {
            return ThemeImages.Get(name);
        }
        public static bool HasArtwork { get { return Artwork!=null; } }
        public static bool HasEmotes { get { return Emotes!=null; } }
        public static void Draw(Graphics g, RectangleF bounds, float opacity)
        {
            if(!Active || Artwork==null) return;
            DrawCached(g,Artwork,new Rectangle(0,0,Artwork.Width,Artwork.Height),bounds,opacity,"background");
        }
        public static void Sticker(Graphics g,int index,RectangleF bounds)
        {
            if(!Active || Emotes==null)return;
            index=Math.Max(0,Math.Min(5,index));
            DrawCached(g,Emotes,new Rectangle(index%3*Emotes.Width/3,index/3*Emotes.Height/2,Emotes.Width/3,Emotes.Height/2),bounds,1,"emote"+index);
        }
        // Pre-scale and premultiply alpha once per device size, then blit without a scaling transform.
        // Bounded cache: resize/DPI changes cannot retain unbounded full-window bitmaps.
        internal static void DrawCached(Graphics g,Image image,Rectangle source,RectangleF bounds,float opacity,string name)
        {
            ResetScaledTheme();
            if(bounds.Width<=0f||bounds.Height<=0f||!g.IsVisible(bounds))return;
            Rectangle destination;float scaleX;bool axisAligned;
            ThemePixelCopy.GetDestination(g,bounds,out destination,out scaleX,out axisAligned);
            if(destination.Width<=0||destination.Height<=0)return;
            if(!axisAligned || (long)destination.Width*destination.Height*4>36*1024*1024 || (destination.Width<400||destination.Height<200)&&(long)destination.Width*destination.Height*4>4*1024*1024)
            {
                using(ImageAttributes attributes=new ImageAttributes())
                {ColorMatrix alpha=new ColorMatrix();alpha.Matrix33=opacity;attributes.SetColorMatrix(alpha);g.DrawImage(image,Rectangle.Round(bounds),source.X,source.Y,source.Width,source.Height,GraphicsUnit.Pixel,attributes);}
                return;
            }
            int identity=SourceIds.GetValue(image,delegate(Image sourceImage){return new SourceIdentity{Id=++sourceSequence};}).Id;
            string key=identity+":"+source+":"+name+":"+destination.Width+":"+destination.Height+":"+opacity.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
            bool large=destination.Width>=400&&destination.Height>=200;
            Bitmap cached;
            if(large?(cached=backgroundKey==key?background:null)==null:!Cache.TryGetValue(key,out cached))
            {
                long bytes=(long)destination.Width*destination.Height*4;
                while(!large && CacheOrder.Count>0 && (_cacheBytes+bytes>4*1024*1024 || Cache.Count>=128))
                { string old=CacheOrder.Dequeue();Bitmap bitmap=Cache[old];_cacheBytes-=(long)bitmap.Width*bitmap.Height*4;Cache.Remove(old);bitmap.Dispose(); }
                cached=new Bitmap(destination.Width,destination.Height,PixelFormat.Format32bppPArgb);
                using(Graphics buffer=Graphics.FromImage(cached))
                using(ImageAttributes attributes=new ImageAttributes())
                {
                    buffer.CompositingMode=CompositingMode.SourceCopy;buffer.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    ColorMatrix alpha=new ColorMatrix();alpha.Matrix33=opacity;attributes.SetColorMatrix(alpha);
                    buffer.DrawImage(image,new Rectangle(0,0,cached.Width,cached.Height),source.X,source.Y,source.Width,source.Height,GraphicsUnit.Pixel,attributes);
                }
                if(large){if(background!=null)background.Dispose();background=cached;backgroundKey=key;}
                else {Cache[key]=cached;CacheOrder.Enqueue(key);_cacheBytes+=bytes;}CacheBuilds++;
            }
            ThemePixelCopy.Draw(g,cached,destination.Location);
        }
        public static void Star(Graphics g,float x,float y,float radius,Color color)
        {
            PointF[] points={new PointF(x,y-radius),new PointF(x+radius*.24f,y-radius*.24f),new PointF(x+radius,y),new PointF(x+radius*.24f,y+radius*.24f),new PointF(x,y+radius),new PointF(x-radius*.24f,y+radius*.24f),new PointF(x-radius,y),new PointF(x-radius*.24f,y-radius*.24f)};
            using(SolidBrush brush=new SolidBrush(color))g.FillPolygon(brush,points);
        }
        public static void Menu(ContextMenuStrip menu)
        {
            if (menu == null) return;
            menu.Renderer = new ThemedContextMenuRenderer();
            menu.Padding = new Padding(4, 6, 4, 6);
            menu.Opening += delegate
            {
                menu.BackColor = ArtTheme.Current.Card;
                menu.ForeColor = ArtTheme.Current.Text;
                foreach(ToolStripItem item in menu.Items) item.ForeColor = menu.ForeColor;
            };
            menu.Opened += delegate { ThemedContextMenuRenderer.ApplyRoundedRegion(menu); };
            menu.Resize += delegate { if (menu.Visible) ThemedContextMenuRenderer.ApplyRoundedRegion(menu); };
        }
    }
    internal sealed class NikkiMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return ArtTheme.Current.Card; } }
        public override Color ImageMarginGradientBegin { get { return ArtTheme.Current.Raised; } }
        public override Color ImageMarginGradientMiddle { get { return ArtTheme.Current.Raised; } }
        public override Color ImageMarginGradientEnd { get { return ArtTheme.Current.Raised; } }
        public override Color MenuItemSelected { get { return ArtTheme.Mix(ArtTheme.Current.Card,ArtTheme.Current.Accent,.22); } }
        public override Color MenuItemBorder { get { return ArtTheme.Current.Line; } }
        public override Color MenuBorder { get { return ArtTheme.Current.Line; } }
        public override Color SeparatorDark { get { return ArtTheme.Current.Line; } }
        public override Color SeparatorLight { get { return ArtTheme.Current.Card; } }
    }
    internal sealed class NikkiNotice : ThemedDialog
    {
        public NikkiNotice(string text,string caption,MessageBoxButtons buttons)
        {
            Text=caption;Font=new Font("Microsoft YaHei UI",9f);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(520,245);StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=false;MaximizeBox=false;ShowInTaskbar=false;
            TextBox content=new TextBox { Text=text,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None,Location=new Point(24,28),Size=new Size(472,145) };
            Controls.Add(content);
            Button accept=new Button { Text=buttons==MessageBoxButtons.YesNo?"确定清空":"确定",DialogResult=buttons==MessageBoxButtons.YesNo?DialogResult.Yes:DialogResult.OK,Location=new Point(280,196),Size=new Size(100,30) };
            Controls.Add(accept);
            if(buttons==MessageBoxButtons.YesNo)
            {
                Button cancel=new Button {Text="取消",DialogResult=DialogResult.No,Location=new Point(396,196),Size=new Size(100,30)};
                Controls.Add(cancel);CancelButton=cancel;AcceptButton=cancel;
            }
            else {accept.Location=new Point(396,196);AcceptButton=accept;CancelButton=accept;}
        }
    }
    internal static class ThemeMessage
    {
        public static DialogResult Show(string text,string caption,MessageBoxButtons buttons,MessageBoxIcon icon)
        { return Show(null,text,caption,buttons,icon); }
        public static DialogResult Show(IWin32Window owner,string text,string caption="键鼠统计",MessageBoxButtons buttons=MessageBoxButtons.OK,MessageBoxIcon icon=MessageBoxIcon.Information)
        {
            if(!ThemeArt.Active || (buttons!=MessageBoxButtons.OK && buttons!=MessageBoxButtons.YesNo))return MessageBox.Show(owner,text,caption,buttons,icon);
            using(NikkiNotice notice=new NikkiNotice(text,caption,buttons)) return notice.ShowDialog(owner);
        }
    }
    internal class ThemedDialog : Form
    {
        private bool _styled;
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if(ThemeArt.Active && !_styled) { _styled=true; Style(this); }
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if(ThemeArt.Active)
            {
                // Quiet corner emotes replace the repeated full-window illustration in dialogs.
                int emote=this is SessionDetails||this is ActivitySettings?3:this is AppCategoryDialog?4:5;
                float size=Math.Min(56,ClientSize.Height*.35f);
                RectangleF corner=new RectangleF(16,ClientSize.Height-size-4,size,size);
                if(this is SessionDetails)corner=new RectangleF(ClientSize.Width-80,0,68,68);
                if(this is StatisticsReport)corner=new RectangleF(ClientSize.Width-38,0,32,32);
                ThemeArt.Sticker(e.Graphics,emote,corner);
            }
        }
        protected static void Style(Control control)
        {
            ArtTheme theme=ArtTheme.Current;
            control.BackColor=control is Form?theme.Background:theme.Card;control.ForeColor=theme.Text;
            Button button=control as Button;
            if(button!=null)
            {
                button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderColor=GujianArt.Active?theme.Orange:OriArt.Active?theme.Cyan:WuxiaArt.Active?theme.Orange:theme.Line;
                button.FlatAppearance.BorderSize=WuxiaArt.Active?1:1;
                button.FlatAppearance.MouseOverBackColor=ArtTheme.Mix(theme.Card,GujianArt.Active?theme.Cyan:OriArt.Active?theme.Cyan:WuxiaArt.Active?theme.Green:theme.Accent,.18);
                button.FlatAppearance.MouseDownBackColor=ArtTheme.Mix(theme.Card,GujianArt.Active?theme.Orange:OriArt.Active?theme.Purple:WuxiaArt.Active?theme.Red:theme.Accent,.30);
                button.BackColor=theme.Raised;button.UseVisualStyleBackColor=false;
            }
            ComboBox combo=control as ComboBox;if(combo!=null)combo.FlatStyle=FlatStyle.Flat;
            DateTimePicker date=control as DateTimePicker;
            if(date!=null) { date.CalendarMonthBackground=theme.Card;date.CalendarForeColor=theme.Text;date.CalendarTitleBackColor=theme.Raised;date.CalendarTitleForeColor=theme.Text;date.CalendarTrailingForeColor=theme.Muted; }
            Label label=control as Label;if(label!=null)label.BackColor=Color.Transparent;
            ListView list=control as ListView;
            if(list!=null)
            {
                list.BorderStyle=BorderStyle.FixedSingle;list.GridLines=false;list.OwnerDraw=true;
                list.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs args)
                {
                    using(SolidBrush brush=new SolidBrush(theme.Raised))args.Graphics.FillRectangle(brush,args.Bounds);
                    Rectangle bounds=args.Bounds;bounds.Inflate(-8,0);
                    TextRenderer.DrawText(args.Graphics,args.Header.Text,list.Font,bounds,theme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                };
                list.DrawItem+=delegate(object sender,DrawListViewItemEventArgs args) { if(list.View!=View.Details)args.DrawDefault=true; };
                list.DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs args)
                {
                    Color fill=args.Item.Selected?ArtTheme.Mix(theme.Card,theme.Accent,.27):args.ItemIndex%2==0?theme.Card:theme.Background;
                    if(list is ReportList&&!args.Item.Selected)fill=args.ItemIndex%2==0?theme.Card:ArtTheme.Mix(theme.Card,theme.Text,.055);
                    ReportList report=list as ReportList;bool hover=report!=null&&report.Hovered==args.ItemIndex;
                    if(hover)fill=ArtTheme.Mix(theme.Card,theme.Accent,.18);
                    using(SolidBrush brush=new SolidBrush(fill))args.Graphics.FillRectangle(brush,args.Bounds);
                    Rectangle bounds=args.Bounds;bounds.Inflate(-8,0);
                    TextRenderer.DrawText(args.Graphics,args.SubItem.Text,list.Font,bounds,theme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                    if(hover&&args.ColumnIndex==0)using(Pen line=new Pen(theme.Accent,2))args.Graphics.DrawLine(line,bounds.Left,bounds.Bottom-3,bounds.Right,bounds.Bottom-3);
                    if(args.Item.Focused && args.ColumnIndex==0)args.DrawFocusRectangle(args.Bounds);
                };
            }
            TabControl tabs=control as TabControl;
            if(tabs!=null)
            {
                tabs.Padding=new Point(12,7);
                tabs.DrawMode=TabDrawMode.OwnerDrawFixed;
                tabs.DrawItem+=delegate(object sender,DrawItemEventArgs args)
                {
                    using(SolidBrush brush=new SolidBrush(args.Index==tabs.SelectedIndex?theme.Raised:theme.Background))args.Graphics.FillRectangle(brush,args.Bounds);
                    TextRenderer.DrawText(args.Graphics,tabs.TabPages[args.Index].Text,tabs.Font,args.Bounds,theme.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                };
            }
            foreach(Control child in control.Controls)Style(child);
        }
    }
}



