using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Security.Principal;
partial class Mavica
{
    static readonly object gate = new object();
    byte[] Fetch(string drive, int sector, byte[] fe, byte[] prefix)
    {
        lock (gate)
        {
            if (session.optical)
                CheckOptical(drive);
            using (var h = CreateFile(@"\\.\" + drive, 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid)
                    throw new System.ComponentModel.Win32Exception(
                        System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                var m = (Mavica)MemberwiseClone();
                m.handle = h;

                if (!m.Read(sector).SequenceEqual(fe))
                    throw new OperationCanceledException(Lang.T("ディスクが変わりました"));
                var full = m.Content(fe, int.MaxValue, session.bytes);
                if (!full.Take(prefix.Length).SequenceEqual(prefix))
                    throw new OperationCanceledException(Lang.T("画像が変わりました"));
                return full;
            }
        }
    }
    public static Mavica Browse(Action<string, byte[], int, Func<byte[]>> add, UsbSession connection)
    {
        string drive = connection.drive ?? Camera();
        if (drive == null)
            throw new IOException(
                Lang.T("カメラが見つかりません。カメラの設定で「USB接続（USB " +
                       "CONNECT）」を「通常（NORMAL）」にしてから、USBで接続してください。"));
        if (connection.optical)
            CheckOptical(drive);
        connection.drive = drive;
        var m = new Mavica { session = connection };
        using (m.handle = CreateFile(@"\\.\" + drive, 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (m.handle.IsInvalid)
                throw new System.ComponentModel.Win32Exception(
                    System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            m.DirectoryTree();
            m.driveName = drive;
            var errors = new List<string>();
            foreach (var pair in m.files.OrderBy(x => x.Value))
            {
                byte[] data = null, fe = null, head = null;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        lock (gate)
                        {
                            fe = m.Read(pair.Key);
                            head = m.Content(fe, 8192);
                            data = Exif.Thumbnail(head);
                            if (data == null)
                            {
                                head = m.Content(fe);
                                data = Exif.Thumbnail(head) ?? head;
                            }
                        }
                        break;
                    }
                    catch (IOException)
                    {
                        connection.Check();
                        if (!(connection.optical ? DiscPresent(drive) : Present(drive)))
                            throw new OperationCanceledException();
                        System.Threading.Thread.Sleep(500);
                    }
                    catch (System.ComponentModel.Win32Exception e)
                    {
                        if (connection.Disconnected(e) || e.NativeErrorCode == 5)
                            throw;
                        System.Threading.Thread.Sleep(500);
                    }
                }
                if (data == null)
                    errors.Add(pair.Value);
                else
                {
                    int sector = pair.Key;
                    m.snapshot[sector] = fe;
                    add(pair.Value, data, m.files.Count,
                        () => head.Length == BitConverter.ToInt64(fe, 56) ? head
                                                                          : m.Fetch(drive, sector, fe, head));
                }
            }
            if (errors.Count > 0)
                throw new IOException(string.Join(", ", errors));
            return m;
        }
    }
}
partial class Viewer : Form
{
    ListView grid = new ListView();
    ImageList thumbs = new ImageList();
    PictureBox preview = new PictureBox();
    Label info = new Label(), caption = new Label();
    NumericUpDown first = new NumericUpDown(), last = new NumericUpDown();
    FlowLayoutPanel bar = new FlowLayoutPanel(), bottom = new FlowLayoutPanel();
    string source = Lang.T("USB を読むかフォルダーを開いてください");

    static Color ink = Color.FromArgb(21, 30, 41), teal = Color.FromArgb(0, 109, 105);
    Button Btn(string text, Action click, bool accent = false)
    {
        var b = new Button { Text = text,
                             AutoSize = true,
                             Height = 36,
                             FlatStyle = FlatStyle.Flat,
                             BackColor = accent ? teal : Color.White,
                             ForeColor = accent ? Color.White : ink,
                             Cursor = Cursors.Hand,
                             Padding = new Padding(7, 1, 7, 1) };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (s, e) => click();
        return b;
    }
    Label TextBoxLabel(string s)
    {
        return new Label { Text = s, AutoSize = true, Margin = new Padding(8, 11, 8, 4),
                           ForeColor = Color.White };
    }
    public Viewer()
    {
        Text = "CD Mavica  |  Photo Viewer";
        Size = new Size(1220, 800);
        MinimumSize = new Size(980, 620);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Yu Gothic UI", 10);
        BackColor = ink;
        bar.Dock = DockStyle.Top;
        bar.Height = 60;
        bar.Padding = new Padding(12, 7, 0, 0);
        bar.Controls.AddRange(new Control[] { Btn(Lang.T("USB を読む"), Usb, true),
                                              Btn(Lang.T("フォルダー"), Open),
                                              Btn(Lang.T("◀ 前へ"), () => MoveBy(-1)),
                                              Btn(Lang.T("次へ ▶"), () => MoveBy(1)) });
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 60;
        bottom.Padding = bar.Padding;
        foreach (var n in new[] { first, last })
        {
            n.Minimum = 1;
            n.Maximum = 100000;
            n.Width = 70;
            n.Margin = new Padding(4, 9, 4, 0);
        }
        bottom.Controls.AddRange(
            new Control[] { TextBoxLabel(Lang.T("範囲")), first, TextBoxLabel(Lang.T("～")), last,
                            Btn(Lang.T("範囲を選択"), Range),
                            Btn(Lang.T("全選択"),
                                () =>
                                {
                                    foreach (ListViewItem i in grid.Items)
                                        i.Selected = true;
                                }),
                            Btn(Lang.T("選択分を保存"), Export, true),
                            Btn(Lang.T("全て保存"), () =>
                                                    {
                                                        foreach (ListViewItem i in grid.Items)
                                                            i.Selected = true;
                                                        Export();
                                                    }) });
        info.Dock = DockStyle.Bottom;
        info.Height = 32;
        info.ForeColor = Color.White;
        info.Padding = new Padding(14, 3, 0, 0);
        var split = new SplitContainer { Dock = DockStyle.Fill, Width = 1100, SplitterDistance = 560,
                                         SplitterWidth = 6 };
        thumbs.ImageSize = new Size(156, 117);
        thumbs.ColorDepth = ColorDepth.Depth32Bit;
        grid.LargeImageList = thumbs;
        grid.Dock = DockStyle.Fill;
        grid.HideSelection = false;
        grid.BorderStyle = BorderStyle.None;
        grid.SelectedIndexChanged += (s, e) => ShowPhoto();
        grid.DoubleClick += (s, e) => Full();
        grid.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
                Full();
        };
        preview.Dock = DockStyle.Fill;
        preview.SizeMode = PictureBoxSizeMode.Zoom;
        preview.BackColor = Color.FromArgb(12, 18, 25);
        preview.DoubleClick += (s, e) => Full();
        caption.Dock = DockStyle.Bottom;
        caption.Height = 40;
        caption.TextAlign = ContentAlignment.MiddleCenter;
        caption.ForeColor = Color.White;
        split.Panel1.Controls.Add(grid);
        split.Panel2.Controls.Add(preview);
        split.Panel2.Controls.Add(caption);
        Controls.Add(split);
        Controls.Add(info);
        Controls.Add(bottom);
        Controls.Add(bar);
        SetupOptical();
        SetupTransfers();
        SetupDeletion();
        SetupProgress();
        SetupLanguage();
        Shown += (s, e) =>
        {
            if (Environment.GetCommandLineArgs().Contains("--usb"))
                Usb();
            else
                Status();
        };
    }
    void ClearList()
    {
        generation++;
        disc = null;
        remove.Enabled = false;
        staged.Clear();
        grid.Items.Clear();
        thumbs.Images.Clear();
        if (preview.Image != null)
            preview.Image.Dispose();
        preview.Image = null;
        caption.Text = "";
        first.Value = last.Value = 1;
    }
    async Task LoadFolder(string dir)
    {
        monitor.Stop();
        if (link != null)
            link.lost = true;
        StopWorker();
        link = null;
        source = dir;
        ClearList();
        BeginJob(Lang.T("フォルダーを確認中…"));
        try
        {
            var paths = await Task.Run(() => MediaPaths(dir, false));
            await LoadPaths(paths, dir);
        }
        catch (Exception ex)
        {
            info.Text = Lang.T("フォルダー読み込み中断  ") + ex.Message;
        }
        finally
        {
            EndJob();
        }
    }
    static string[] MediaPaths(string dir, bool camera)
    {
        var files = Directory.GetFiles(dir).AsEnumerable();
        if (camera)
        {
            var subdirs = Directory.GetDirectories(dir).Where(
                d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0);
            files = files.Concat(subdirs.SelectMany(d => Directory.GetFiles(d)));
        }
        return files
            .Where(file => System.Text.RegularExpressions.Regex.IsMatch(
                       file, @"(?i)\.(jpe?g|gif|bmp|tiff?|mpg|mpeg|avi|wav|thm)$"))
            .OrderBy(x => x)
            .ToArray();
    }
    async Task LoadPaths(string[] paths, string dir)
    {
        int count = 0;
        foreach (string file in paths)
        {
            CheckLink();
            byte[] thumb = await Task.Run(
                () =>
                {
                    if (System.Text.RegularExpressions.Regex.IsMatch(file, @"(?i)\.(mpg|mpeg|avi|wav)$"))
                        return new byte[0];
                    byte[] head;
                    using (var f = new BinaryReader(File.OpenRead(file))) head = f.ReadBytes(8192);
                    byte[] small = Exif.Thumbnail(head);
                    if (small != null)
                        return small;
                    var full = File.ReadAllBytes(file);
                    return Exif.Thumbnail(full) ?? full;
                });
            CheckLink();
            Add(Path.GetFileName(file), thumb, () => File.ReadAllBytes(file));
            Report(Lang.T("サムネイル  ") + Path.GetFileName(file), ++count, paths.Length);
        }
        info.Text = count + Lang.T(" 件   ") + dir;
    }
    void Status()
    {
        if (busy)
            return;
        info.Text = String.Format(Lang.T("  {0} 件    /    {1} 件選択      {2}"), grid.Items.Count,
                                  grid.SelectedItems.Count, source);
    }
    void Add(string name, byte[] data, Func<byte[]> original)
    {
        using (var bmp = new Bitmap(156, 117))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(ink);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                try
                {
                    using (var im = Image.FromStream(new MemoryStream(data)))
                    {
                        float r = Math.Min(156f / im.Width, 117f / im.Height);
                        g.DrawImage(im, (156 - im.Width * r) / 2, (117 - im.Height * r) / 2, im.Width * r,
                                    im.Height * r);
                    }
                }
                catch
                {
                    g.DrawString(Path.GetExtension(name), Font, Brushes.White, 45, 40);
                }
            }
            thumbs.Images.Add(bmp);
        }
        var item = new ListViewItem((grid.Items.Count + 1) + "  " + name,
                                    grid.Items.Count) { Tag = new Lazy<byte[]>(original), Name = name };
        grid.Items.Add(item);
        last.Value = grid.Items.Count;
    }
    int generation;
    Task pending = Task.FromResult(0);
    void ShowPhoto()
    {
        pending = LoadPreview(++generation);
    }
    async Task LoadPreview(int id)
    {
        Status();
        if (grid.SelectedItems.Count == 0)
        {
            if (!busy)
                progress.Visible = false;
            if (preview.Image != null)
                preview.Image.Dispose();
            preview.Image = null;
            caption.Text = "";
            return;
        }
        var item = grid.SelectedItems[0];
        if (preview.Image != null)
            preview.Image.Dispose();
        preview.Image = null;
        caption.Text = item.Name + Lang.T("  読み込み中…");
        if (!busy)
            Report(caption.Text);
        try
        {
            byte[] bytes = await Task.Run(() => ((Lazy<byte[]>)item.Tag).Value);
            if (id != generation || IsDisposed)
                return;
            caption.Text = item.Name;
            using (var stream = new MemoryStream(bytes)) using (var image = Image.FromStream(stream))
            {
                preview.Image = new Bitmap(image);
                caption.Text += "    " + image.Width + " × " + image.Height;
            }
        }
        catch (Exception ex)
        {
            if (id == generation && !IsDisposed && !Lost(ex))
                caption.Text = item.Name + Lang.T("  表示できません");
        }
        finally
        {
            if (id == generation && !busy && !IsDisposed)
            {
                progress.Visible = false;
                Status();
            }
        }
    }
    void MoveBy(int d)
    {
        if (grid.Items.Count == 0)
            return;
        int i = grid.SelectedIndices.Count == 0 ? 0 : grid.SelectedIndices[0];
        grid.SelectedIndices.Clear();
        var item = grid.Items[Math.Max(0, Math.Min(grid.Items.Count - 1, i + d))];
        item.Selected = true;
        item.EnsureVisible();
    }
    async void Full()
    {
        if (busy)
            return;
        await pending;
        if (preview.Image == null || busy || IsDisposed)
            return;
        using (var f = new Form { WindowState = FormWindowState.Maximized, BackColor = Color.Black,
                                  Text = caption.Text, KeyPreview = true })
        {
            var view = new PictureBox { Dock = DockStyle.Fill, Image = new Bitmap(preview.Image),
                                        SizeMode = PictureBoxSizeMode.Zoom };
            f.Controls.Add(view);
            view.DoubleClick += (s, e) => f.Close();
            f.KeyDown += async (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                    f.Close();
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
                {
                    MoveBy(e.KeyCode == Keys.Left ? -1 : 1);
                    await pending;
                    if (f.IsDisposed)
                        return;
                    if (view.Image != null)
                        view.Image.Dispose();
                    view.Image = preview.Image == null ? null : new Bitmap(preview.Image);
                    f.Text = caption.Text;
                }
            };
            enlarged = f;
            f.ShowDialog();
            enlarged = null;
            if (view.Image != null)
                view.Image.Dispose();
        }
    }
    void Range()
    {
        if (first.Value > last.Value || last.Value > grid.Items.Count)
        {
            info.Text = Lang.T("一覧の番号で範囲を指定してください");
            return;
        }
        grid.BeginUpdate();
        grid.SelectedIndices.Clear();
        for (int i = (int)first.Value - 1; i < (int)last.Value; i++)
            grid.Items[i].Selected = true;
        grid.EndUpdate();
        grid.Items[(int)first.Value - 1].EnsureVisible();
        Status();
    }
    async void Open()
    {
        string path = Picker.Choose(Handle, Lang.T("フォルダーを開く"));
        if (path != null)
            await LoadFolder(path);
    }
    async void Export()
    {
        if (grid.SelectedItems.Count == 0)
        {
            info.Text = Lang.T("写真を選択してください");
            return;
        }
        string dir = Picker.Choose(Handle, Lang.T("保存先を選択"));
        if (dir == null)
            return;
        if (grid.SelectedItems.Count == 0 || busy)
            return;
        BeginJob(Lang.T("保存準備中…"));
        grid.Enabled = false;
        try
        {
            await WriteSelection(dir);
        }
        catch (Exception e)
        {
            if (!Lost(e))
                info.Text = Lang.T("保存中断  ") + saved + Lang.T(" 件保存済み  ") + e.Message;
        }
        finally
        {
            EndJob();
        }
    }
    async Task WriteSelection(string dir)
    {
        saved = 0;
        var items = grid.SelectedItems.Cast<ListViewItem>().ToArray();
        foreach (var item in items)
        {
            CheckLink();
            Report(Lang.T("保存中  ") + item.Name, saved, items.Length);
            byte[] bytes = await Task.Run(() => ((Lazy<byte[]>)item.Tag).Value);
            CheckLink();
            await Task.Run(() => SaveVerified(dir, item.Name, bytes));
            saved++;
            Report(Lang.T("照合済み  ") + item.Name, saved, items.Length);
        }
        info.Text = saved + Lang.T(" 件を保存・照合しました   ") + dir;
    }
    void Usb()
    {
        OpenDrive(null);
    }
    async void OpenDrive(string selected)
    {
        if (busy)
            return;
        bool elevated =
            new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        bool launching = false;
        if (link != null)
            link.lost = true;
        if (link == null || link.optical != (selected != null) || selected != null && link.drive != selected)
            StopWorker();
        var current = new UsbSession { drive = selected, optical = selected != null };
        link = current;
        current.bytes = (done, total) =>
        {
            if (!IsDisposed && IsHandleCreated && !current.lost)
                try
                {
                    BeginInvoke(new Action(() =>
                                           {
                                               if (current == link && !current.lost)
                                                   ByteProgress(done, total);
                                           }));
                }
                catch (InvalidOperationException)
                {
                }
        };
        current.report = text => Invoke(new Action(() =>
                                                   {
                                                       if (current == link)
                                                           Report(text);
                                                   }));
        source = selected ?? "USB";
        ClearList();
        BeginJob(current.optical ? (Lang.English ? "Reading disc…" : "ディスクを確認中…")
                                 : Lang.T("USB の目次を確認中…"));
        monitor.Start();
        grid.Enabled = false;
        Action<string, byte[], int, Func<byte[]>> add = (name, data, total, original) =>
            Invoke(new Action(() =>
                              {
                                  current.Check();
                                  Add(name, data, original);
                                  Report(Lang.T("サムネイル  ") + name, grid.Items.Count, total);
                              }));
        try
        {
            if (current.optical)
            {
                Mavica.CheckOptical(selected);

                current.Check();
                if (!await Task.Run(() => Mavica.DiscPresent(selected)))
                {
                    info.Text = Lang.English ? "Insert a disc and open the drive again."
                                             : "ディスクを入れて、もう一度ドライブを開いてください。";
                    monitor.Stop();
                    link = null;
                    StopWorker();
                    return;
                }
            }
            if (worker != null && !worker.Alive)
                StopWorker();
            if (worker == null)
            {
                Exception directError = null;
                try
                {
                    disc = await Task.Run(() => Mavica.Browse(add, current));
                }
                catch (Exception ex)
                {
                    directError = ex.GetBaseException();
                }
                if (directError != null)
                {
                    current.Check();
                    if (current.drive == null || grid.Items.Count != 0 || current.Disconnected(directError))
                        throw directError;

                    var native = directError as System.ComponentModel.Win32Exception;
                    if (elevated || !(directError is UnauthorizedAccessException ||
                                      native != null && native.NativeErrorCode == 5))
                        throw directError;
                    launching = true;
                    Report(Lang.English ? "Waiting for permission to start the drive worker…"
                                        : "ドライブ用プロセスの管理者確認を待っています…");
                    worker = await Task.Run(() => UsbWorker.Launch());
                    launching = false;
                }
            }
            if (worker != null)
            {
                current.Check();
                Report(current.optical ? selected + "  UDF…" : Lang.T("USB の目次を確認中…"));
                var client = worker;
                disc = await Task.Run(() => client.Browse(add, current));
            }
            current.Check();
            remove.Enabled = !current.optical;
            info.Text = (current.optical  ? selected + " · UDF   "
                         : worker == null ? "USB · UDF   "
                         : Lang.English   ? "USB · UDF · separate worker   "
                                          : "USB · UDF · 別プロセス   ") +
                        grid.Items.Count + Lang.T(" 件を読み込みました");
        }
        catch (Exception ex)
        {
            var native = ex.GetBaseException() as System.ComponentModel.Win32Exception;
            if (launching && native != null && native.NativeErrorCode == 1223)
            {
                info.Text = Lang.English
                                ? "Drive access cancelled. The viewer is still running."
                                : "ドライブの管理者確認がキャンセルされました。ビューアは引き続き使えます。";
            }
            else if (!Lost(ex))
                info.Text = (current.optical ? selected + "  " : Lang.T("USB 読み込み中断   ")) +
                            ex.GetBaseException().Message;
            if (grid.Items.Count == 0 && !current.lost)
            {
                monitor.Stop();
                link = null;
                StopWorker();
            }
        }
        finally
        {
            EndJob();
        }
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--usb-worker")
        {
            UsbWorker.Serve(args);
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var v = new Viewer())
        {
            Application.Run(v);
        }
    }
}
