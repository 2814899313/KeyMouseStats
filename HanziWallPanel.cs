using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace KeyMouseStats
{
    internal sealed partial class Dashboard
    {
        // Session-local mode/filter state; no new persistence writes or changes to stats.txt.
        private int _textPageMode, _hanziVolume;
        private HanziCollectionFilter _hanziFilter;
        private HanziCollectionSort _hanziSort;
        private string _hanziQuery = "", _hanziStatus = "正在后台读取全部 Rime 历史…";
        private HanziCollectionSnapshot _hanziSnapshot;
        private HanziCollectionView _hanziView;
        private HanziWallLayout _hanziLayout;
        private HanziHistoryReader _hanziReader;
        private HanziWallRenderer _hanziRenderer;
        private HanziCollectionSnapshot _hanziRendererSnapshot;
        private readonly List<HanziAchievement> _hanziVisible = new List<HanziAchievement>(256);
        private bool _hanziReading, _hanziForcePending, _hanziDragging;
        private int _hanziClosed;
        private float _hanziScroll, _hanziDragOffset;
        private DateTime _hanziNextCheck;
        private RectangleF _hanziScrollTrack, _hanziScrollThumb, _hanziSortRect, _hanziSearchRect;
        private ContextMenuStrip _hanziSortMenu, _hanziSearchMenu;
        private Font _fHanziHero;
        private static readonly string[] TextPageModeNames = { "数据图表", "汉字成就墙" };
        private static readonly string[] HanziFilterNames = { "全部", "已点亮", "未解锁", "今日新亮", "鎏金及以上" };
        private static readonly string[] HanziSortNames = { "字频序", "累计次数降序", "首次点亮时间" };
        private static readonly string[] HanziBadgeNames = { "一 · 日常基石", "二 · 进阶词汇", "三 · 通用高阶", "四 · 珍稀专属" };

        /// <summary>Called only by page preparation/timers, never by painting or mouse movement.</summary>
        private void RequestHanziData(bool force)
        {
            if (Interlocked.CompareExchange(ref _hanziClosed, 0, 0) != 0 || !IsHandleCreated) return;
            if (_hanziReading) { _hanziForcePending |= force; return; }
            if (!force && DateTime.Now < _hanziNextCheck) return;
            _hanziNextCheck = DateTime.Now.AddSeconds(1);
            _hanziReading = true;
            string path = RimeTextStats.DefaultPath;
            DateTime today = DateTime.Today;
            if (_hanziReader == null) _hanziReader = new HanziHistoryReader();
            HanziHistoryReader reader = _hanziReader;
            ThreadPool.QueueUserWorkItem(delegate
            {
                HanziCollectionSnapshot snapshot = null;
                string status;
                try
                {
                    snapshot = reader.Read(path, today, force, delegate { return Interlocked.CompareExchange(ref _hanziClosed, 0, 0) != 0; });
                    status = "全历史已同步 · 旧版及当日 Rime 记录 · 仅本地只读";
                }
                catch (OperationCanceledException) { return; }
                catch (FileNotFoundException) { status = "未找到 commit_log.csv · 图鉴等待 Rime 上屏记录"; }
                catch (DirectoryNotFoundException) { status = "未找到 Rime 日志目录 · 图鉴等待上屏记录"; }
                catch (Exception error) { status = "历史同步失败：" + error.Message; }
                if (snapshot == null && _hanziSnapshot == null) snapshot = HanziCollectionSnapshot.Build(null, today);
                if (Interlocked.CompareExchange(ref _hanziClosed, 0, 0) != 0) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed || Interlocked.CompareExchange(ref _hanziClosed, 0, 0) != 0) return;
                        _hanziReading = false;
                        bool changed = !object.ReferenceEquals(snapshot, _hanziSnapshot) && snapshot != null;
                        bool statusChanged = !string.Equals(status, _hanziStatus, StringComparison.Ordinal);
                        _hanziStatus = status;
                        if (changed) { _hanziSnapshot = snapshot; RebuildHanziView(false); }
                        if ((changed || statusChanged) && _tab == TabId.Text && _textPageMode == 1)
                        {
                            ClearHoverCache(); Invalidate();
                        }
                        if (_hanziForcePending) { _hanziForcePending = false; RequestHanziData(true); }
                    });
                }
                catch (InvalidOperationException) { } // window closed between worker completion and publication
            });
        }

        private void RebuildHanziView(bool resetScroll)
        {
            if (resetScroll) _hanziScroll = 0;
            if (_hanziSnapshot != null)
                _hanziView = new HanziCollectionView(_hanziSnapshot, _hanziVolume, _hanziFilter, _hanziSort, _hanziQuery);
            _hanziLayout = null;
            ClearHanziHover();
        }

        private void ClearHanziHover()
        {
            _hanziVisible.Clear(); _textBars.Clear(); _textBarKeys.Clear();
            _textHoverGeometryDirty = true;
            _textHoverKind = _textHoverIndex = -1; _textHoverText = "";
            _textTooltipRect = RectangleF.Empty; _hoverSignature = -1; _hoverDetail = "";
        }

        private bool ApplyHanziChip(int id)
        {
            if (id == 450 || id == 451)
            {
                if (_textPageMode == id - 450) return true;
                _textPageMode = id - 450; _hanziDragging = false; Capture = false;
                ClearHanziHover(); ClearHoverCache(); PrepareTextPage();
                return true;
            }
            if (id >= 452 && id <= 456) { _hanziFilter = (HanziCollectionFilter)(id - 452); RebuildHanziView(true); return true; }
            if (id >= 460 && id <= 463)
            {
                int volume = id - 459;
                _hanziVolume = _hanziVolume == volume ? 0 : volume;
                RebuildHanziView(true); return true;
            }
            if (id == 464) { _hanziVolume = 0; RebuildHanziView(true); return true; }
            if (id == 465) { ShowHanziSortMenu(); return true; }
            if (id == 466) { ShowHanziSearchMenu(); return true; }
            return false;
        }

        private Point HanziMenuAnchor(RectangleF rect)
        {
            return PointToScreen(new Point((int)((rect.Left + ContentX) * _s), (int)((rect.Bottom + ContentY) * _s)));
        }

        private void ShowHanziSortMenu()
        {
            ContextMenuStrip menu = PreparePopup(ref _hanziSortMenu);
            for (int i = 0; i < HanziSortNames.Length; i++)
            {
                HanziCollectionSort sort = (HanziCollectionSort)i;
                ToolStripMenuItem item = new ToolStripMenuItem(HanziSortNames[i]);
                item.Checked = _hanziSort == sort;
                item.Click += delegate { _hanziSort = sort; RebuildHanziView(true); ClearHoverCache(); Invalidate(); };
                menu.Items.Add(item);
            }
            menu.Show(this, PointToClient(HanziMenuAnchor(_hanziSortRect)));
        }

        private void ShowHanziSearchMenu()
        {
            ContextMenuStrip menu = PreparePopup(ref _hanziSearchMenu);
            menu.Items.Add(new ToolStripLabel("输入汉字或词句，筛出其中的字"));
            ToolStripTextBox input = new ToolStripTextBox();
            input.AutoSize = false; input.Width = 240; input.MaxLength = 32;
            input.TextBox.ImeMode = ImeMode.On; input.Text = _hanziQuery;
            input.TextChanged += delegate { _hanziQuery = input.Text.Trim(); RebuildHanziView(true); ClearHoverCache(); Invalidate(); };
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { menu.Close(); e.Handled = e.SuppressKeyPress = true; }
            };
            menu.Items.Add(input);
            ToolStripMenuItem clear = new ToolStripMenuItem("清除检索");
            clear.Click += delegate { input.Text = ""; };
            menu.Items.Add(clear);
            menu.Show(this, PointToClient(HanziMenuAnchor(_hanziSearchRect)));
            input.Focus(); input.SelectAll();
        }

        private void PaintTextPageModes(Graphics g)
        {
            PaintSegmentGroup(g, Cx, Cy - 44, 248, TextPageModeNames, new[] { 450, 451 }, _textPageMode, false);
        }

        private void EnsureHanziRenderer()
        {
            float scale = LayoutFrame.Sanitize(_s);
            if (_hanziRenderer != null && _hanziRenderer.Scale == scale
                && _hanziRenderer.Palette.Surface.ToArgb() == Color.FromArgb(255, Ccard).ToArgb()
                && _hanziRenderer.Palette.Accent.ToArgb() == Color.FromArgb(255, Cblue).ToArgb()
                && _hanziRenderer.Palette.Text.ToArgb() == Color.FromArgb(255, Ctext).ToArgb()
                && object.ReferenceEquals(_hanziRendererSnapshot, _hanziSnapshot)) return;
            if (_hanziRenderer != null) _hanziRenderer.Dispose();
            _hanziRenderer = new HanziWallRenderer(new HanziWallPalette(Ccard, Ctext, Cblue), scale);
            _hanziRendererSnapshot = _hanziSnapshot;
        }

        private void PaintHanziWall(Graphics g)
        {
            AppText(g, "活字印章图鉴 · 全历史收藏", _fSmall, FilterInkColor(), new RectangleF(Cx + 266, Cy - 44, Cw - 266, 32), false);
            EnsureHanziRenderer();
            PaintHanziBanner(g);
            float x = Cx, filterY = Cy + 140;
            for (int i = 0; i < HanziFilterNames.Length; i++)
            {
                float width = i == 0 ? 46 : i == 4 ? 94 : i == 3 ? 82 : 70;
                PaintToggleChip(g, new RectangleF(x, filterY, width, 30), HanziFilterNames[i], (int)_hanziFilter == i, 452 + i);
                x += width + 5;
            }
            float sortWidth = 132, searchWidth = Math.Max(82, Math.Min(148, Cw - (x - Cx) - sortWidth - 12));
            _hanziSearchRect = new RectangleF(Cx + Cw - searchWidth, filterY, searchWidth, 30);
            _hanziSortRect = new RectangleF(_hanziSearchRect.Left - 6 - sortWidth, filterY, sortWidth, 30);
            PaintToggleChip(g, _hanziSortRect, HanziSortNames[(int)_hanziSort] + " ▾", false, 465);
            PaintToggleChip(g, _hanziSearchRect, _hanziQuery.Length == 0 ? "检索汉字 ▾" : "检索：" + _hanziQuery, _hanziQuery.Length > 0, 466);

            float top = Cy + 184, bottom = PageBottom - 28;
            RectangleF wall = new RectangleF(Cx, top, Cw, Math.Max(40, bottom - top));
            using (GraphicsPath path = RoundedRect(wall.X, wall.Y, wall.Width, wall.Height, 10))
            {
                using (SolidBrush plate = new SolidBrush(_hanziRenderer.Palette.Surface)) g.FillPath(plate, path);
                using (Pen border = new Pen(Cline)) g.DrawPath(border, path);
            }
            RectangleF viewport = new RectangleF(wall.X + 14, wall.Y + 10, Math.Max(38, wall.Width - 42), Math.Max(1, wall.Height - 20));
            _hanziVisible.Clear(); _hanziRenderer.BeginFrame();
            if (_hanziView != null)
            {
                if (_hanziLayout == null || !object.ReferenceEquals(_hanziLayout.View, _hanziView)
                    || _hanziLayout.Viewport != viewport || _hanziLayout.Scroll != _hanziScroll)
                    _hanziLayout = new HanziWallLayout(_hanziView, viewport, _hanziScroll);
                _hanziScroll = _hanziLayout.Scroll;
                GraphicsState state = g.Save();
                g.SetClip(viewport, CombineMode.Intersect);
                PointF mouse = MouseContent();
                for (int section = 0; section < _hanziView.Sections.Length; section++)
                {
                    HanziCollectionSection group = _hanziView.Sections[section];
                    float headerY = viewport.Y + _hanziLayout.SectionTops[section] - _hanziScroll;
                    if (headerY + HanziWallLayout.HeaderHeight > viewport.Top && headerY < viewport.Bottom)
                    {
                        AppText(g, HanziAchievementCatalog.VolumeNames[group.Volume - 1] + "  ·  "
                            + HanziAchievementCatalog.VolumeRanges[group.Volume - 1], _fSmall, Ctext,
                            new RectangleF(viewport.X, headerY, viewport.Width - 70, 22), false);
                        AppText(g, group.Entries.Length.ToString(CultureInfo.InvariantCulture) + " 字", _fAxis, Csub,
                            new RectangleF(viewport.Right - 68, headerY, 68, 22), true);
                    }
                    int first, end; _hanziLayout.VisibleRange(section, out first, out end);
                    for (int i = first; i < end; i++)
                    {
                        RectangleF cell = _hanziLayout.CellRect(section, i);
                        RectangleF hit = RectangleF.Intersect(cell, viewport);
                        if (hit.Width <= 0 || hit.Height <= 0) continue;
                        HanziAchievement entry = group.Entries[i];
                        int localIndex = _hanziVisible.Count;
                        _hanziVisible.Add(entry); AddTextHit(hit, 8, localIndex);
                        _hanziRenderer.Draw(g, entry, cell, hit.Contains(mouse));
                    }
                }
                g.Restore(state);
                if (_hanziView.Count == 0) AppText(g, "没有符合筛选的汉字 · 可切回“全部”或清除检索", _fSmall, Csub,
                    new RectangleF(viewport.X + 12, viewport.Y + 35, viewport.Width - 24, 30), false);
                PaintHanziScrollbar(g, wall);
            }
            else AppText(g, _hanziStatus, _fBody, Csub, new RectangleF(viewport.X + 12, viewport.Y + 35, viewport.Width - 24, 30), false);

            AppText(g, "凹槽 0   素银 1–9   青铜 10–99   鎏金 100–499   晶钻 500+", _fAxis, FilterInkColor(),
                new RectangleF(Cx + 2, PageBottom - 23, Cw - 220, 18), false);
            AppText(g, (_hanziView == null ? "" : "筛出 " + _hanziView.Count.ToString(CultureInfo.InvariantCulture) + " 字 · ") + "滚轮 / PgUp·Dn", _fAxis, FilterInkColor(),
                new RectangleF(Cx + Cw - 230, PageBottom - 23, 230, 18), true);
        }

        private void PaintHanziBanner(Graphics g)
        {
            float y = Cy + 8, leftW = 202, rightW = 198;
            PaintCardBase(g, Cx, y, Cw, 118);
            float ringX = Cx + 16, ringY = y + 20;
            using (Pen track = new Pen(Color.FromArgb(35, Csub), 5)) g.DrawEllipse(track, ringX, ringY, 76, 76);
            HanziCollectionSnapshot snapshot = _hanziSnapshot;
            if (snapshot != null && snapshot.CommonUnlocked > 0)
                using (Pen progress = new Pen(Cblue, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(progress, ringX, ringY, 76, 76, -90, (float)(360.0 * snapshot.CommonUnlocked / 3500));
            HanziCenterText(g, snapshot == null ? "…" : snapshot.Unlocked.ToString(CultureInfo.InvariantCulture), _fNum2, Ctext,
                new RectangleF(ringX + 2, ringY + 17, 72, 26));
            HanziCenterText(g, "点亮汉字", _fAxis, Csub, new RectangleF(ringX, ringY + 45, 76, 18));
            AppText(g, snapshot == null ? "初窥门径" : snapshot.Title, _fH2, Ctext, new RectangleF(Cx + 106, y + 27, 94, 25), false);
            AppText(g, "常用 " + (snapshot == null ? "0" : snapshot.CommonUnlocked.ToString(CultureInfo.InvariantCulture)) + " / 3500", _fAxis, Csub,
                new RectangleF(Cx + 106, y + 55, 96, 19), false);
            PaintToggleChip(g, new RectangleF(Cx + 106, y + 79, 78, 26), "全部卷", _hanziVolume == 0, 464);
            float middleX = Cx + leftW + 8, middleW = Cw - leftW - rightW - 28, badgeW = (middleW - 8) / 2;
            PointF mouse = MouseContent();
            for (int i = 0; i < 4; i++)
            {
                RectangleF badge = new RectangleF(middleX + i % 2 * (badgeW + 8), y + 12 + i / 2 * 49, badgeW, 43);
                using (GraphicsPath path = RoundedRect(badge.X, badge.Y, badge.Width, badge.Height, 7))
                {
                    using (SolidBrush fill = new SolidBrush(ArtTheme.Mix(Ccard, Cblue, _hanziVolume == i + 1 ? 0.18 : badge.Contains(mouse) ? 0.12 : 0.05))) g.FillPath(fill, path);
                    using (Pen edge = new Pen(_hanziVolume == i + 1 ? Cblue : Cline)) g.DrawPath(edge, path);
                }
                _chipLedger.Add(460 + i, badge);
                AppText(g, HanziBadgeNames[i], _fAxis, Ctext, new RectangleF(badge.X + 9, badge.Y + 3, badge.Width - 18, 17), false);
                AppText(g, snapshot == null ? "等待统计" : snapshot.Volumes[i].Label, _fAxis, Csub,
                    new RectangleF(badge.X + 9, badge.Y + 21, badge.Width - 18, 17), false);
            }
            float rightX = Cx + Cw - rightW;
            AppText(g, "今日新解锁", _fSmall, Csub, new RectangleF(rightX, y + 13, rightW - 12, 18), false);
            RectangleF today = new RectangleF(rightX, y + 36, rightW - 14, 27);
            PaintToggleChip(g, today, snapshot == null ? "+0 字" : snapshot.NewTodayLabel, _hanziFilter == HanziCollectionFilter.NewToday, 455);
            AppText(g, "本命高频字  " + (snapshot == null || snapshot.Favorite == null ? "待点亮" : snapshot.Favorite.Glyph + " · " + snapshot.Favorite.CountLabel + " 次"),
                _fSmall, Ctext, new RectangleF(rightX, y + 77, rightW - 12, 24), false);
        }

        private void PaintHanziScrollbar(Graphics g, RectangleF wall)
        {
            _hanziScrollTrack = _hanziScrollThumb = RectangleF.Empty;
            if (_hanziLayout == null || _hanziLayout.MaxScroll <= 0) return;
            _hanziScrollTrack = new RectangleF(wall.Right - 15, wall.Y + 12, 6, wall.Height - 24);
            float thumbH = Math.Max(26, _hanziScrollTrack.Height * _hanziLayout.Viewport.Height / _hanziLayout.TotalHeight);
            _hanziScrollThumb = new RectangleF(_hanziScrollTrack.X, _hanziScrollTrack.Y
                + (_hanziScrollTrack.Height - thumbH) * _hanziScroll / _hanziLayout.MaxScroll, 6, thumbH);
            using (SolidBrush track = new SolidBrush(Color.FromArgb(25, Csub))) g.FillRectangle(track, _hanziScrollTrack);
            using (GraphicsPath thumb = RoundedRect(_hanziScrollThumb.X, _hanziScrollThumb.Y, 6, thumbH, 3))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(_hanziDragging ? 210 : 120, Csub))) g.FillPath(fill, thumb);
        }

        private bool ScrollHanzi(float offset)
        {
            if (_hanziLayout == null) return false;
            float next = Math.Max(0, Math.Min(_hanziLayout.MaxScroll, offset));
            if (Math.Abs(next - _hanziScroll) < 0.01f) return false;
            _hanziScroll = next; ClearHanziHover(); ClearHoverCache();
            Invalidate(); return true;
        }

        private bool BeginHanziScroll(PointF point)
        {
            if (_tab != TabId.Text || _textPageMode != 1 || _hanziLayout == null || _hanziScrollTrack.IsEmpty) return false;
            RectangleF target = _hanziScrollTrack; target.Inflate(5, 0);
            if (!target.Contains(point)) return false;
            _hanziDragging = true; Capture = true;
            _hanziDragOffset = _hanziScrollThumb.Contains(point) ? point.Y - _hanziScrollThumb.Top : _hanziScrollThumb.Height / 2;
            DragHanziScroll(point); return true;
        }

        private void DragHanziScroll(PointF point)
        {
            float travel = _hanziScrollTrack.Height - _hanziScrollThumb.Height;
            if (_hanziLayout != null && travel > 0)
                ScrollHanzi((point.Y - _hanziScrollTrack.Y - _hanziDragOffset) / travel * _hanziLayout.MaxScroll);
        }

        private bool HandleHanziKey(KeyEventArgs e)
        {
            if (_tab != TabId.Text || _textPageMode != 1) return false;
            if (e.Control && e.KeyCode == Keys.F) { ShowHanziSearchMenu(); return true; }
            if (_hanziLayout == null) return false;
            float page = Math.Max(46, _hanziLayout.Viewport.Height - 46);
            if (e.KeyCode == Keys.PageDown) { ScrollHanzi(_hanziScroll + page); return true; }
            if (e.KeyCode == Keys.PageUp) { ScrollHanzi(_hanziScroll - page); return true; }
            if (e.KeyCode == Keys.Home) { ScrollHanzi(0); return true; }
            if (e.KeyCode == Keys.End) { ScrollHanzi(_hanziLayout.MaxScroll); return true; }
            return false;
        }

        private RectangleF HanziTooltipBounds(PointF point)
        {
            float width = Math.Min(292, Cw), height = Math.Min(216, PageBottom - Cy - 4);
            float x = point.X + 16, y = point.Y + 18;
            if (x + width > Cx + Cw) x = point.X - width - 12;
            if (y + height > PageBottom) y = point.Y - height - 12;
            return new RectangleF(Math.Max(Cx, Math.Min(Cx + Cw - width, x)),
                Math.Max(Cy + 4, Math.Min(PageBottom - height, y)), width, height);
        }

        private HanziAchievement HoveredHanzi()
        {
            return _textHoverKind == 8 && _textHoverIndex >= 0 && _textHoverIndex < _hanziVisible.Count
                ? _hanziVisible[_textHoverIndex] : null;
        }

        private void PaintHanziTooltip(Graphics g)
        {
            _textTooltipRect = RectangleF.Empty;
            HanziAchievement entry = HoveredHanzi();
            if (entry == null) return;
            RectangleF rect = HanziTooltipBounds(MouseContent()); _textTooltipRect = rect;
            Color surface = Color.FromArgb(255, Ccard2);
            Color ink = HanziWallPalette.Readable(Ctext, surface), sub = HanziWallPalette.Readable(Csub, surface);
            Color accent = HanziWallPalette.Readable(entry.Level >= HanziForgeLevel.Gold ? _hanziRenderer.Palette.Gold : Cblue, surface);
            using (GraphicsPath path = RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 9))
            {
                using (SolidBrush fill = new SolidBrush(surface)) g.FillPath(fill, path);
                using (Pen border = new Pen(accent)) g.DrawPath(border, path);
            }
            if (_fHanziHero == null) _fHanziHero = new Font("Microsoft YaHei UI", 36, FontStyle.Bold, GraphicsUnit.Pixel);
            HanziCenterText(g, entry.Glyph, _fHanziHero, ink, new RectangleF(rect.X + 12, rect.Y + 8, 58, 57));
            AppText(g, HanziAchievementCatalog.LevelNames[(int)entry.Level], _fH2, accent,
                new RectangleF(rect.X + 80, rect.Y + 12, rect.Width - 92, 25), false);
            AppText(g, HanziAchievementCatalog.VolumeNames[entry.Volume - 1], _fAxis, sub,
                new RectangleF(rect.X + 80, rect.Y + 40, rect.Width - 92, 20), false);
            AppText(g, "累计 " + entry.Count.ToString("N0", CultureInfo.InvariantCulture) + " 次    今日 +" + entry.TodayCount.ToString("N0", CultureInfo.InvariantCulture),
                _fSmall, ink, new RectangleF(rect.X + 16, rect.Y + 76, rect.Width - 32, 21), false);
            AppText(g, "锻造晋升历程", _fSmall, sub, new RectangleF(rect.X + 16, rect.Y + 103, rect.Width - 32, 18), false);
            float columnWidth = (rect.Width - 40) / 2;
            PaintHanziForgeDate(g, entry.SilverLabel, entry.SilverDate, HanziForgeLevel.Silver, surface,
                new RectangleF(rect.X + 16, rect.Y + 125, columnWidth, 20));
            PaintHanziForgeDate(g, entry.BronzeLabel, entry.BronzeDate, HanziForgeLevel.Bronze, surface,
                new RectangleF(rect.X + 24 + columnWidth, rect.Y + 125, columnWidth, 20));
            PaintHanziForgeDate(g, entry.GoldLabel, entry.GoldDate, HanziForgeLevel.Gold, surface,
                new RectangleF(rect.X + 16, rect.Y + 149, columnWidth, 20));
            PaintHanziForgeDate(g, entry.DiamondLabel, entry.DiamondDate, HanziForgeLevel.Diamond, surface,
                new RectangleF(rect.X + 24 + columnWidth, rect.Y + 149, columnWidth, 20));
            AppText(g, "最高频搭配  " + (entry.Phrase.Length == 0 ? "暂无词组记录" : entry.Phrase + " · " + entry.PhraseCount.ToString("N0", CultureInfo.InvariantCulture) + " 次"),
                _fSmall, sub, new RectangleF(rect.X + 16, rect.Y + 181, rect.Width - 32, 22), false);
        }

        private void PaintHanziForgeDate(Graphics g, string label, DateTime? date, HanziForgeLevel level,
            Color surface, RectangleF bounds)
        {
            Color ink = date.HasValue ? HanziWallPalette.Readable(_hanziRenderer.Palette.Material[(int)level], surface)
                : ArtTheme.Mix(surface, Color.Gray, 0.65);
            AppText(g, label, _fSmall, ink, bounds, false);
        }

        private static void HanziCenterText(Graphics g, string text, Font font, Color color, RectangleF rect)
        {
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, font, brush, rect, format);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_medalDragging && !Capture) { _medalDragging = false; Invalidate(); }
            if (_hanziDragging && !Capture) { _hanziDragging = false; Invalidate(); }
        }

        private void DisposeHanziWall()
        {
            Interlocked.Exchange(ref _hanziClosed, 1);
            if (_hanziRenderer != null) { _hanziRenderer.Dispose(); _hanziRenderer = null; }
            if (_hanziSearchMenu != null) _hanziSearchMenu.Dispose();
            if (_hanziSortMenu != null) _hanziSortMenu.Dispose();
            if (_fHanziHero != null) { _fHanziHero.Dispose(); _fHanziHero = null; }
        }
    }
}
