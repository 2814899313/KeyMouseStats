using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 自定义皮肤对话框的离屏渲染:同一个窗口分别按深色与浅色主题各出一张,
/// 用来确认它的配色确实取自 ArtTheme,而不是自己写死的那套深色值。
/// </summary>
internal static class CustomThemeDialogRender
{
    static int checks;
    static readonly List<string> failures = new List<string>();

    [STAThread]
    static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "kms-skin-dialog-render-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory("previews");
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Store.DataDirectory = root;
        Store.History.Clear();
        Store.Total = new Counters();
        Store.RollDay(DateTime.Today);
        try
        {
            Render(0, 1f, "midnight");
            Render(1, 1f, "cream");
            Render(4, 1f, "blueprint");
            Render(0, 1.5f, "midnight-150");
            Check(failures.Count == 0, "dialog rendered: " + string.Join(", ", failures.ToArray()));
            Console.WriteLine("CustomThemeDialogRender: " + checks + " checks; previews/skin-dialog-*.png written");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    static void Check(bool ok, string message)
    {
        checks++;
        if (!ok) throw new Exception(message);
    }

    static void Render(int themeId, float scale, string suffix)
    {
        Store.ThemeId = themeId;
        CustomThemeDialog.DpiScaleOverrideForTests = scale;
        try
        {
            using (CustomThemeDialog dialog = new CustomThemeDialog())
            {
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new Point(-32000, -32000);
                dialog.ShowInTaskbar = false;
                dialog.Show();
                Application.DoEvents();
                Application.DoEvents();
                Point clientOrigin = dialog.PointToScreen(Point.Empty);
                int offsetX = clientOrigin.X - dialog.Bounds.X;
                int offsetY = clientOrigin.Y - dialog.Bounds.Y;
                using (Bitmap window = new Bitmap(dialog.Width, dialog.Height))
                using (Bitmap bitmap = new Bitmap(dialog.ClientSize.Width, dialog.ClientSize.Height))
                {
                    dialog.DrawToBitmap(window, new Rectangle(0, 0, window.Width, window.Height));
                    using (Graphics g = Graphics.FromImage(bitmap))
                        g.DrawImage(window, new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                            new Rectangle(offsetX, offsetY, bitmap.Width, bitmap.Height), GraphicsUnit.Pixel);
                    bitmap.Save("previews/skin-dialog-" + suffix + ".png", ImageFormat.Png);
                }
                dialog.Close();
                Application.DoEvents();
            }
            checks++;
        }
        catch (Exception error)
        {
            failures.Add(suffix + ": " + error.Message);
        }
        finally
        {
            CustomThemeDialog.DpiScaleOverrideForTests = 0f;
        }
    }
}
