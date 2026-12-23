using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Generic;

partial class Viewer
{
    readonly Dictionary<ListViewItem, string> staged = new Dictionary<ListViewItem, string>();
    bool transferring;
    static readonly string cache = Path.Combine(Path.GetTempPath(), "CD-Mavica-Viewer");
    static void CleanOldCopies()
    {
        try
        {
            if (!Directory.Exists(cache) || (File.GetAttributes(cache) & FileAttributes.ReparsePoint) != 0)
                return;
            foreach (string dir in Directory.GetDirectories(cache))
            {
                Guid id;
                if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out id) ||
                    (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0 ||
                    Directory.GetLastWriteTimeUtc(dir) > DateTime.UtcNow.AddDays(-1))
                    continue;
                string[] files = Directory.GetFiles(dir);
                string marker = Path.Combine(dir, ".mavica-copy");
                if (files.Length != 2 || !File.Exists(marker))
                    continue;
                string name = File.ReadAllText(marker);
                if (name.Length == 0 || name != Path.GetFileName(name) || name == "." || name == "..")
                    continue;
                var file = Path.Combine(dir, name);
                if (!File.Exists(file))
                    continue;
                File.Delete(file);
                File.Delete(marker);
                Directory.Delete(dir, false);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
    string Stage(ListViewItem item)
    {
        byte[] bytes = ((Lazy<byte[]>)item.Tag).Value;
        string path;
        if (staged.TryGetValue(item, out path) && File.Exists(path) &&
            File.ReadAllBytes(path).SequenceEqual(bytes))
        {
            Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(path), DateTime.UtcNow);
            return path;
        }
        string dir = Path.Combine(cache, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        path = Path.Combine(dir, Path.GetFileName(item.Name));
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            output.Write(bytes, 0, bytes.Length);
        File.WriteAllText(Path.Combine(dir, ".mavica-copy"), Path.GetFileName(path));
        staged[item] = path;
        return path;
    }
    static DataObject Payload(string[] paths, bool paste)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, true, paths);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)));
        if (paste && paths.Length == 1)
        {
            try
            {
                using (var image = Image.FromFile(paths[0]))
                {
                    var png = new MemoryStream();
                    image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                    png.Position = 0;
                    data.SetData("PNG", false, png);
                    data.SetImage(new Bitmap(image));
                }
            }
            catch (OutOfMemoryException)
            {
            }
            catch (ArgumentException)
            {
            }
        }
        return data;
    }
    async void Transfer(bool drag)
    {
        if (transferring || !bottom.Enabled)
            return;
        var items = grid.SelectedItems.Cast<ListViewItem>().ToArray();
        if (items.Length == 0)
        {
            info.Text = Lang.T("写真を選択してください");
            return;
        }
        transferring = true;
        BeginJob(Lang.T("コピー準備中…"));
        try
        {
            var paths = new List<string>();
            foreach (var item in items)
            {
                CheckLink();
                Report(Lang.T("原寸データを準備中  ") + item.Name, paths.Count, items.Length);
                paths.Add(await Task.Run(() => Stage(item)));
                CheckLink();
                Report(Lang.T("準備完了"), paths.Count, items.Length);
            }
            if (IsDisposed)
                return;
            if (drag && (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                info.Text = Lang.T("準備完了。もう一度ドラッグしてください");
                return;
            }
            var data = Payload(paths.ToArray(), !drag);
            if (drag)
            {
                var effect = grid.DoDragDrop(data, DragDropEffects.Copy);
                info.Text = effect == DragDropEffects.None ? Lang.T("ドラッグをキャンセルしました")
                                                           : items.Length + Lang.T(" 件を渡しました");
            }
            else
            {
                try
                {
                    Clipboard.SetDataObject(data, true, 5, 100);
                }
                finally
                {
                    var image = data.GetData(DataFormats.Bitmap, false) as Image;
                    if (image != null)
                        image.Dispose();
                }
                info.Text = items.Length + Lang.T(" 件をコピーしました。貼り付け先で Ctrl+V");
            }
        }
        catch (Exception ex)
        {
            if (!Lost(ex))
                info.Text = Lang.T("コピーできませんでした  ") + ex.Message;
        }
        finally
        {
            transferring = false;
            EndJob();
        }
    }
    void SetupTransfers()
    {
        CleanOldCopies();
        bar.Controls.Add(Btn(Lang.T("コピー  Ctrl+C"), () => Transfer(false)));
        grid.ItemDrag += (s, e) =>
        {
            if (e.Button == MouseButtons.Left)
                Transfer(true);
        };
        grid.KeyDown += (s, e) =>
        {
            if (e.KeyData == (Keys.Control | Keys.C))
            {
                e.SuppressKeyPress = true;
                Transfer(false);
            }
        };
        Point start = Point.Empty;
        preview.MouseDown += (s, e) =>
        {
            if (e.Button == MouseButtons.Left)
                start = e.Location;
        };
        preview.MouseMove += (s, e) =>
        {
            if (e.Button != MouseButtons.Left || start.IsEmpty || preview.Image == null)
                return;
            if (Math.Abs(e.X - start.X) < SystemInformation.DragSize.Width &&
                Math.Abs(e.Y - start.Y) < SystemInformation.DragSize.Height)
                return;
            start = Point.Empty;
            Transfer(true);
        };
    }
}
