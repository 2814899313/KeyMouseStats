using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace KeyMouseStats
{
    internal sealed partial class Dashboard
    {
        // The sidebar shows the eight NavOrder pages; this is a session-local overlay mode.
        internal static readonly RectangleF MedalLogoBounds = new RectangleF(20, 28, 32, 32);
        private bool _medalHall, _medalReading, _medalDragging;
        private int _medalClosed, _medalCabinet = -1, _medalHover = -1;
        private MedalFilter _medalFilter;
        private MedalHallSnapshot _medalSnapshot;
        private MedalAchievement[] _medalView = new MedalAchievement[0];
        private readonly List<RectangleF> _medalHits = new List<RectangleF>();
        private readonly List<MedalAchievement> _medalVisible = new List<MedalAchievement>();
        private ProceduralMedalRenderer _medalRenderer;
        private readonly MedalFlowHistoryReader _medalFlowReader = new MedalFlowHistoryReader();
        private readonly HanziHistoryReader _medalHanziReader = new HanziHistoryReader();
        private float _medalScroll, _medalMaxScroll, _medalDragOffset;
        private RectangleF _medalViewport, _medalTooltipRect, _medalScrollTrack, _medalScrollThumb;
        private DateTime _medalNextCheck;
        private string _medalStatus = "正在后台结算全历史荣誉…";
        private static readonly string[] MedalFilterNames = { "全部", "已解锁", "未解锁", "接近晋升" };

        private void ToggleMedalHall()
        {
            if (_medalHall) { LeaveMedalHall(); PrepareActivePage(false); return; }
            HideHealthHostsVisibleOnly();
            if (_detailVisual != null) CloseDetail();
            _medalHall = true; _hourlyMenuOpen = false; _chipFocus = -1;
            _hover = -1; _hoverDetail = ""; _medalHover = -1; _medalTooltipRect = RectangleF.Empty;
            _mouseMoveTimer.Stop(); _hoverMoveGate.Cancel(); _timelineDrag.EndDrag(0);
            if (_medalRenderer == null) _medalRenderer = new ProceduralMedalRenderer();
            ClearHoverCache(); _sceneCacheValid = false; RequestMedalData(true); Invalidate();
        }
        private void LeaveMedalHall()
        {
            _medalHall = false; _medalDragging = false; Capture = false;
            _medalHover = -1; _medalTooltipRect = RectangleF.Empty; _hoverDetail = ""; _hoverSignature = -1;
            _chipFocus = -1; _mouseMoveTimer.Stop(); _hoverMoveGate.Cancel();
            ClearHoverCache(); _sceneCacheValid = false; Invalidate();
        }
        private void NavigateFromMedal(TabId page, int rhythmView)
        {
            LeaveMedalHall();
            NavigateTo(page, rhythmView);
        }
        private bool HandleMedalKey(KeyEventArgs e)
        {
            if (!_medalHall) return false;
            if (e.KeyCode == Keys.Tab || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) return false;
            if (e.KeyCode == Keys.Escape) { LeaveMedalHall(); PrepareActivePage(false); }
            else if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9)
            {
                int view;
                TabId page = TabForDigit(e.KeyCode - Keys.D0, out view);
                NavigateFromMedal(page, view);
            }
            else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                int count = NavOrder.Length;
                NavigateFromMedal(NavOrder[(NavIndexOf(_tab) + (e.KeyCode == Keys.Right ? 1 : count - 1)) % count], -1);
            }
            else if (e.KeyCode == Keys.PageDown) ScrollMedals(_medalScroll + Math.Max(60, _medalViewport.Height - 30));
            else if (e.KeyCode == Keys.PageUp) ScrollMedals(_medalScroll - Math.Max(60, _medalViewport.Height - 30));
            else if (e.KeyCode == Keys.Home) ScrollMedals(0);
            else if (e.KeyCode == Keys.End) ScrollMedals(_medalMaxScroll);
            else if (e.Control && e.KeyCode == Keys.C) CopyText();
            return true;
        }
        private void HandleMedalClick(PointF point)
        {
            for (int i = 0; i < _tabRects.Length; i++) if (_tabRects[i].Contains(point)) { NavigateFromMedal(NavOrder[i], -1); return; }
            if (HandleThemeClick(point)) { ClearHoverCache(); Invalidate(); return; }
            int id;
            if (_chipLedger.TryHit(ToContent(point), out id)) { ApplyMedalChip(id); Invalidate(); }
        }
        private void ApplyMedalChip(int id)
        {
            if (id >= 800 && id <= 800 + MedalCatalog.Cabinets.Length) _medalCabinet = id - 801;
            else if (id >= 810 && id <= 813) _medalFilter = (MedalFilter)(id - 810);
            else return;
            RebuildMedalView(); _medalScroll = 0; _chipFocus = -1; ClearHoverCache(); _sceneCacheValid = false;
        }
        private void RebuildMedalView()
        {
            _medalView = _medalSnapshot == null ? new MedalAchievement[0] : _medalSnapshot.Select(_medalCabinet, _medalFilter);
            _medalHits.Clear(); _medalVisible.Clear(); _medalHover = -1; _hoverDetail = "";
            _medalTooltipRect = RectangleF.Empty; _hoverSignature = -1;
        }
        private void RequestMedalData(bool force)
        {
            if (!_medalHall || _medalReading || Interlocked.CompareExchange(ref _medalClosed, 0, 0) != 0 || !IsHandleCreated) return;
            if (!force && DateTime.UtcNow < _medalNextCheck) return;
            _medalNextCheck = DateTime.UtcNow.AddSeconds(30); _medalReading = true;
            MedalExploration.Mark("medal.hall"); MedalExploration.Flush();
            MedalEvaluationInput input = MedalEvaluationInput.Capture();
            MedalLedgerSnapshot ledger = MedalLedger.Load();
            HanziCollectionSnapshot existing = _hanziSnapshot;
            string rimePath = RimeTextStats.DefaultPath;
            string dbPath = null;
#if !CLEAN_EDITION
            dbPath = FlowBoard.Available ? MedalFlowHistoryReader.CurrentPath : null;
#endif
            float scale = _s; DateTime now = DateTime.Now;
            if (_medalRenderer == null) _medalRenderer = new ProceduralMedalRenderer();
            ProceduralMedalRenderer renderer = _medalRenderer;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Func<bool> cancelled = delegate { return Interlocked.CompareExchange(ref _medalClosed, 0, 0) != 0; };
                MedalHallSnapshot snapshot = null; string status = "全历史荣誉已同步";
                HanziCollectionSnapshot hanzi = existing;
                try
                {
                    try { hanzi = _medalHanziReader.Read(rimePath, now.Date, false, cancelled); }
                    catch (IOException) { status += " · Rime 记录暂不可用"; }
                    catch (UnauthorizedAccessException) { status += " · Rime 记录暂不可读"; }
                    MedalFlowHistory flow;
                    try { flow = _medalFlowReader.Read(dbPath, cancelled); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception) { flow = new MedalFlowHistory(); flow.Status = "分钟级记录暂不可读，专注成就等待同步"; }
                    snapshot = MedalEvaluationService.Evaluate(input, hanzi, flow, now, ledger);
                    renderer.Warm(snapshot, scale, cancelled);
                }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (Exception error) { status = "荣誉同步暂缓：" + error.Message; }
                if (cancelled()) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed || cancelled()) return;
                        _medalReading = false; _medalStatus = status;
                        if (snapshot != null)
                        {
                            MedalLedger.MergeAndSave(snapshot);
                            _medalSnapshot = snapshot;
                            // Publish the shared all-history projection for the Hanzi wall as well.
                            if (hanzi != null && !_hanziReading && !object.ReferenceEquals(hanzi, _hanziSnapshot))
                            { _hanziSnapshot = hanzi; RebuildHanziView(false); }
                            RebuildMedalView();
                        }
                        if (_medalHall) { ClearHoverCache(); _sceneCacheValid = false; Invalidate(); }
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        private void PaintMedalHall(Graphics g)
        {
            PaintMedalBanner(g);
            float x = Cx, cabinetY = Cy + 126;
            int cabinets = MedalCatalog.Cabinets.Length;
            for (int i = 0; i <= cabinets; i++)
            {
                float width = i == 0 ? 84 : Math.Max(74, Math.Min(94, (Cw - 120) / cabinets));
                PaintToggleChip(g, new RectangleF(x, cabinetY, width, 29), i == 0 ? "全部展柜" : MedalCatalog.Cabinets[i - 1], _medalCabinet == i - 1, 800 + i);
                x += width + 5;
            }
            x = Cx;
            for (int i = 0; i < 4; i++)
            {
                float width = i == 3 ? 90 : 72;
                PaintToggleChip(g, new RectangleF(x, cabinetY + 37, width, 28), MedalFilterNames[i], (int)_medalFilter == i, 810 + i); x += width + 6;
            }
            AppText(g, "灰铁  /  青铜 I  /  白银 II  /  鎏金 III  /  星钻 IV", _fAxis, FilterInkColor(),
                new RectangleF(x + 10, cabinetY + 42, Math.Max(1, Cw - (x - Cx) - 10), 22), true);
            _medalViewport = new RectangleF(Cx, cabinetY + 77, Cw - 17, Math.Max(28, PageBottom - cabinetY - 85));
            _medalHits.Clear(); _medalVisible.Clear();
            int columns = Math.Max(2, Math.Min(6, (int)((_medalViewport.Width + 12) / 190)));
            float widthCard = (_medalViewport.Width - (columns - 1) * 12) / columns;
            float total = 0;
            for (int cabinet = 0; cabinet < cabinets; cabinet++)
            {
                int count = 0; foreach (MedalAchievement entry in _medalView) if (entry.Spec.Cabinet == cabinet) count++;
                if (count > 0) total += 30 + (float)Math.Ceiling(count / (double)columns) * 200 + 10;
            }
            _medalMaxScroll = Math.Max(0, total - _medalViewport.Height); _medalScroll = Math.Min(_medalScroll, _medalMaxScroll);
            float y = _medalViewport.Y - _medalScroll;
            GraphicsState state = g.Save(); g.SetClip(_medalViewport, CombineMode.Intersect);
            for (int cabinet = 0; cabinet < cabinets; cabinet++)
            {
                int count = 0; foreach (MedalAchievement entry in _medalView) if (entry.Spec.Cabinet == cabinet) count++;
                if (count == 0) continue;
                AppText(g, (cabinet + 1).ToString("00") + "  " + MedalCatalog.Cabinets[cabinet] + "  ·  " + count + " 枚", _fH2, Ctext, new RectangleF(Cx + 2, y + 1, Cw - 30, 26), false);
                y += 30; int index = 0;
                foreach (MedalAchievement entry in _medalView)
                {
                    if (entry.Spec.Cabinet != cabinet) continue;
                    RectangleF card = new RectangleF(Cx + index % columns * (widthCard + 12), y + index / columns * 200, widthCard, 188); index++;
                    RectangleF hit = RectangleF.Intersect(card, _medalViewport);
                    if (hit.Width <= 0 || hit.Height <= 0) continue;
                    _medalHits.Add(hit); _medalVisible.Add(entry);
                    PaintMedalCard(g, entry, card, hit.Contains(MouseContent()));
                }
                y += (float)Math.Ceiling(count / (double)columns) * 200 + 10;
            }
            if (_medalView.Length == 0) AppText(g, _medalSnapshot == null ? _medalStatus : "暂无符合筛选的勋章", _fBody, Csub,
                new RectangleF(Cx + 18, _medalViewport.Top + 28, Cw - 50, 32), false);
            g.Restore(state);
            PaintMedalScrollbar(g);
            _medalHover = HitIndex(_medalHits, MouseContent());
            _hoverDetail = _medalHover >= 0 ? _medalVisible[_medalHover].Detail : "";
            PaintMedalTooltip(g);
        }

        private void PaintMedalBanner(Graphics g)
        {
            PaintCardBase(g, Cx, Cy, Cw, 112);
            int unlocked = _medalSnapshot == null ? 0 : _medalSnapshot.Unlocked, all = MedalCatalog.All.Length;
            using (Pen track = new Pen(Color.FromArgb(40, Csub), 5)) g.DrawEllipse(track, Cx + 19, Cy + 20, 72, 72);
            if (unlocked > 0) using (Pen progress = new Pen(Cblue, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(progress, Cx + 19, Cy + 20, 72, 72, -90, unlocked * 360f / all);
            HanziCenterText(g, (unlocked * 100.0 / all).ToString("0") + "%", _fNum2, Ctext, new RectangleF(Cx + 19, Cy + 33, 72, 28));
            HanziCenterText(g, "收集度", _fAxis, Csub, new RectangleF(Cx + 19, Cy + 64, 72, 18));
            AppText(g, "已点亮  " + unlocked + " / " + all, _fH2, Ctext, new RectangleF(Cx + 110, Cy + 24, 180, 26), false);
            AppText(g, "总星数  " + (_medalSnapshot == null ? 0 : _medalSnapshot.Stars) + " / " + MedalCatalog.MaxStars,
                _fSmall, Csub, new RectangleF(Cx + 110, Cy + 60, 180, 22), false);
            float recentX = Cx + 286, recentW = (Cw - 302) / 3;
            AppText(g, "最近获得", _fAxis, Csub, new RectangleF(recentX, Cy + 10, Cw - 310, 18), false);
            for (int i = 0; i < 3; i++)
            {
                float x = recentX + i * recentW;
                MedalAchievement entry = _medalSnapshot != null && i < _medalSnapshot.Recent.Length ? _medalSnapshot.Recent[i] : null;
                if (entry == null) { AppText(g, "—", _fSmall, Csub, new RectangleF(x + 12, Cy + 49, recentW - 10, 24), false); continue; }
                if (_medalRenderer != null) _medalRenderer.Draw(g, entry, new RectangleF(x + (recentW - 40) / 2, Cy + 26, 40, 40), _s);
                HanziCenterText(g, entry.Spec.Name, _fSmall, Ctext, new RectangleF(x + 2, Cy + 66, recentW - 4, 20));
                HanziCenterText(g, entry.LatestDate.Value.ToString("yyyy-MM-dd"), _fAxis, Csub, new RectangleF(x + 2, Cy + 86, recentW - 4, 18));
            }
        }
        private void PaintMedalCard(Graphics g, MedalAchievement entry, RectangleF rect, bool hover)
        {
            if (!g.IsVisible(rect)) return;
            Color surface = Color.FromArgb(255, Ccard);
            Color metal = HanziWallPalette.Readable(ProceduralMedalRenderer.Materials[(int)entry.Tier], surface);
            using (GraphicsPath path = RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 10))
            {
                using (SolidBrush b = new SolidBrush(hover ? ArtTheme.Mix(surface, metal, .08) : surface)) g.FillPath(b, path);
                using (Pen border = new Pen(hover ? metal : Cline, hover ? 1.3f : 1)) g.DrawPath(border, path);
            }
            if (_medalRenderer != null) _medalRenderer.Draw(g, entry, new RectangleF(rect.X + (rect.Width - 120) / 2, rect.Y, 120, 120), _s);
            HanziCenterText(g, entry.Spec.Name, _fH2, Ctext, new RectangleF(rect.X + 7, rect.Y + 118, rect.Width - 14, 23));
            HanziCenterText(g, MedalCatalog.TierNames[(int)entry.Tier], _fAxis, metal, new RectangleF(rect.X + 6, rect.Y + 143, rect.Width - 12, 17));
            float barY = rect.Y + 163;
            using (SolidBrush back = new SolidBrush(Color.FromArgb(38, Csub))) g.FillRectangle(back, rect.X + 18, barY, rect.Width - 36, 3);
            using (SolidBrush progress = new SolidBrush(metal)) g.FillRectangle(progress, rect.X + 18, barY, (rect.Width - 36) * (float)entry.Progress, 3);
            HanziCenterText(g, entry.ValueLabel, _fAxis, Csub, new RectangleF(rect.X + 6, rect.Y + 169, rect.Width - 12, 17));
        }
        private RectangleF MedalTooltipBounds(PointF point)
        {
            float w = Math.Min(392, Cw), h = Math.Min(340, PageBottom - Cy - 2);
            float x = point.X + 16, y = point.Y + 16;
            if (x + w > ContentRight) x = point.X - w - 12;
            if (y + h > PageBottom) y = point.Y - h - 12;
            return new RectangleF(Math.Max(Cx, Math.Min(ContentRight - w, x)), Math.Max(Cy, Math.Min(PageBottom - h, y)), w, h);
        }
        private void PaintMedalTooltip(Graphics g)
        {
            _medalTooltipRect = RectangleF.Empty;
            if (_medalHover < 0 || _medalHover >= _medalVisible.Count) return;
            MedalAchievement entry = _medalVisible[_medalHover]; RectangleF r = MedalTooltipBounds(MouseContent()); _medalTooltipRect = r;
            Color surface = Color.FromArgb(255, Ccard2), ink = HanziWallPalette.Readable(Ctext, surface), sub = HanziWallPalette.Readable(Csub, surface);
            Color accent = HanziWallPalette.Readable(ProceduralMedalRenderer.Materials[(int)entry.Tier], surface);
            using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, 10))
            {
                using (SolidBrush b = new SolidBrush(surface)) g.FillPath(b, path);
                using (Pen p = new Pen(accent, 1.2f)) g.DrawPath(p, path);
            }
            if (_medalRenderer != null) _medalRenderer.Draw(g, entry, new RectangleF(r.X + 7, r.Y + 1, 52, 52), _s);
            AppText(g, entry.Spec.Name + "  ·  " + MedalCatalog.TierNames[(int)entry.Tier], _fH2, ink, new RectangleF(r.X + 65, r.Y + 13, r.Width - 78, 26), false);
            MedalParagraph(g, entry.Spec.Flavor, _fSmall, sub, new RectangleF(r.X + 16, r.Y + 55, r.Width - 32, 37));
            MedalParagraph(g, entry.Spec.Condition, _fSmall, ink, new RectangleF(r.X + 16, r.Y + 96, r.Width - 32, 43));
            AppText(g, "当前 " + entry.ValueLabel, _fSmall, accent, new RectangleF(r.X + 16, r.Y + 141, r.Width - 32, 21), false);
            for (int t = 1; t <= 4; t++)
            {
                float y = r.Y + 172 + (t - 1) * 28;
                Color color = !entry.Spec.IsEgg && (int)entry.Tier >= t || entry.Spec.IsEgg && (int)entry.Tier == t ? accent : sub;
                using (SolidBrush dot = new SolidBrush(color)) g.FillEllipse(dot, r.X + 17, y + 7, 4, 4);
                AppText(g, MedalCatalog.TierNames[t], _fAxis, color, new RectangleF(r.X + 28, y, 75, 21), false);
                AppText(g, entry.Spec.TargetLabel(t), _fAxis, color, new RectangleF(r.X + 104, y, 96, 21), false);
                AppText(g, entry.DateLabel(t), _fAxis, color, new RectangleF(r.X + 200, y, r.Width - 216, 21), false);
            }
            MedalParagraph(g, entry.Evidence, _fAxis, sub, new RectangleF(r.X + 16, r.Y + 291, r.Width - 32, 40));
        }
        private static void MedalParagraph(Graphics g, string text, Font font, Color ink, RectangleF rect)
        {
            using (SolidBrush b = new SolidBrush(ink))
            using (StringFormat format = new StringFormat { Trimming = StringTrimming.None }) g.DrawString(text, font, b, rect, format);
        }

        private void ProcessMedalMouseMove(Point oldClient, Point newClient)
        {
            PointF oldPoint = ToContent(oldClient), point = ToContent(newClient), oldBase = ToBase(oldClient), nextBase = ToBase(newClient);
            int hover = HitIndex(_medalHits, point); bool clickable = MedalLogoBounds.Contains(nextBase) || Hit(_closeRect, nextBase) || Hit(_maxRect, nextBase);
            foreach (RectangleF tab in _tabRects) clickable |= tab.Contains(nextBase);
            foreach (RectangleF theme in _themeRects) clickable |= theme.Contains(nextBase);
            clickable |= _customThemeRect.Contains(nextBase);
            foreach (RectangleF chip in _chips) clickable |= chip.Contains(point);
            Cursor = clickable ? Cursors.Hand : Cursors.Default;
            _medalHover = hover; _hoverDetail = hover >= 0 ? _medalVisible[hover].Detail : "";
            Rectangle dirty = Rectangle.Empty;
            AddContentHits(ref dirty, _medalHits, oldPoint, point);
            if (!_medalTooltipRect.IsEmpty) AddContentRect(ref dirty, _medalTooltipRect);
            if (hover >= 0) AddContentRect(ref dirty, MedalTooltipBounds(point));
            AddContentHits(ref dirty, _chips, oldPoint, point);
            AddWindowHits(ref dirty, _tabRects, oldBase, nextBase); AddWindowHits(ref dirty, _themeRects, oldBase, nextBase);
            AddWindowHit(ref dirty, MedalLogoBounds, oldBase, nextBase); AddWindowHit(ref dirty, _closeRect, oldBase, nextBase);
            AddWindowHit(ref dirty, _maxRect, oldBase, nextBase); AddWindowHit(ref dirty, _customThemeRect, oldBase, nextBase);
            if (dirty.IsEmpty) return;
            dirty.Inflate(7, 7); dirty.Intersect(ClientRectangle);
            _hoverCacheDirty = _hoverCacheDirty.IsEmpty ? dirty : Rectangle.Union(_hoverCacheDirty, dirty);
            _hoverCacheFrame = true; Invalidate(dirty);
        }
        private void ScrollMedals(float offset)
        {
            float next = Math.Max(0, Math.Min(_medalMaxScroll, offset)); if (Math.Abs(next - _medalScroll) < .01f) return;
            _medalScroll = next; _medalHover = -1; _hoverDetail = ""; _medalTooltipRect = RectangleF.Empty;
            ClearHoverCache(); _sceneCacheValid = false; Invalidate();
        }
        private void PaintMedalScrollbar(Graphics g)
        {
            _medalScrollTrack = _medalScrollThumb = RectangleF.Empty; if (_medalMaxScroll <= 0) return;
            _medalScrollTrack = new RectangleF(ContentRight - 7, _medalViewport.Y, 5, _medalViewport.Height);
            float height = Math.Max(24, _medalViewport.Height * _medalViewport.Height / (_medalMaxScroll + _medalViewport.Height));
            _medalScrollThumb = new RectangleF(_medalScrollTrack.X, _medalScrollTrack.Y + (_medalScrollTrack.Height - height) * _medalScroll / _medalMaxScroll, 5, height);
            using (SolidBrush track = new SolidBrush(Color.FromArgb(25, Csub))) g.FillRectangle(track, _medalScrollTrack);
            using (GraphicsPath thumb = RoundedRect(_medalScrollThumb.X, _medalScrollThumb.Y, 5, height, 2.5f))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(_medalDragging ? 220 : 130, Csub))) g.FillPath(b, thumb);
        }
        private bool BeginMedalScroll(PointF point)
        {
            if (!_medalHall || _medalScrollTrack.IsEmpty) return false;
            RectangleF target = _medalScrollTrack; target.Inflate(5, 0); if (!target.Contains(point)) return false;
            _medalDragging = true; Capture = true;
            _medalDragOffset = _medalScrollThumb.Contains(point) ? point.Y - _medalScrollThumb.Y : _medalScrollThumb.Height / 2;
            DragMedalScroll(point); return true;
        }
        private void DragMedalScroll(PointF point)
        {
            float travel = _medalScrollTrack.Height - _medalScrollThumb.Height;
            if (travel > 0) ScrollMedals((point.Y - _medalScrollTrack.Y - _medalDragOffset) / travel * _medalMaxScroll);
        }
        private void DisposeMedalHall()
        {
            Interlocked.Exchange(ref _medalClosed, 1);
            if (_medalRenderer != null) { _medalRenderer.Dispose(); _medalRenderer = null; }
            // 只有产品进程在关窗时落盘；测试 / 预览进程的探索记录只留在内存。
            if (Store.PersistenceArmed) MedalExploration.Flush();
        }

        /// <summary>秘境探索者：记录当前可见功能的首次使用日。只改内存，绘制路径可安全调用。</summary>
        private void MarkExploration()
        {
            if (_medalHall) { MedalExploration.Mark("medal.hall"); return; }
            int slot = Array.IndexOf(NavOrder, _tab == TabId.Insights ? TabId.Hours : _tab);
            if (slot >= 0) MedalExploration.Mark(MedalExploration.Features[slot]);
            if (_tab == TabId.Text && _textPageMode == 1) MedalExploration.Mark("hanzi.wall");
            if (Store.ThemeId != 0 || !string.IsNullOrEmpty(Store.CustomThemeId)) MedalExploration.Mark("theme.switch");
        }
    }
}
