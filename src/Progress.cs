using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.ComponentModel;
using System.Windows.Forms;
using System.Runtime.InteropServices;

sealed class UsbSession
{
    public volatile string drive;
    public bool optical;
    public volatile bool lost;
    public volatile bool writing;
    public Action onWrite;
    public void Writing()
    {
        writing = true;
        if (onWrite != null)
            onWrite();
    }
    public Action<string> report;
    public Action<int, int> bytes;
    public void Check()
    {
        if (lost)
            throw new OperationCanceledException(Lang.T("USB が切断されました。"));
    }
    public bool Disconnected(Exception e)
    {
        var w = e as Win32Exception;
        return lost || e is OperationCanceledException ||
               (w != null &&
                new[] { 2, 3, 6, 15, 21, 55, 433, 995, 1112, 1167, 1617 }.Contains(w.NativeErrorCode));
    }
}
partial class Mavica
{
    UsbSession session;
    void CheckUsb()
    {
        if (session != null)
            session.Check();
    }
    void Phase(string label)
    {
        CheckUsb();
        if (session != null && session.report != null)
            session.report(label);
    }
    public static bool Present(string drive)
    {
        return Camera() == drive;
    }
}
partial class Viewer
{
    readonly ProgressBar progress =
        new ProgressBar { Dock = DockStyle.Bottom, Height = 9, Visible = false, Maximum = 1000 };
    readonly Timer monitor = new Timer { Interval = 1500 };
    UsbSession link;
    bool checking, busy;
    int saved;
    Form enlarged;
    [DllImport("kernel32.dll")]
    static extern uint GetLogicalDrives();
    void SetupProgress()
    {
        Controls.Add(progress);
        progress.BringToFront();
        splitProgress();
        monitor.Tick += async (s, e) =>
        {
            var current = link;
            if (current == null || current.lost || current.drive == null || checking)
                return;
            if (worker != null && !worker.Alive)
            {
                Detach(current);
                return;
            }
            uint drives = GetLogicalDrives();
            if (drives != 0 && (drives & (1u << (current.drive[0] - 'A'))) == 0)
            {
                Detach(current);
                return;
            }
            if (busy || !pending.IsCompleted)
                return;
            checking = true;
            try
            {
                bool present = await Task.Run(() => current.optical ? Mavica.DiscPresent(current.drive)
                                                                    : Mavica.Present(current.drive));
                if (!IsDisposed && !busy && !present && current == link)
                    Detach(current);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
            finally
            {
                checking = false;
            }
        };
        FormClosing += (s, e) =>
        {
            if (busy)
            {
                e.Cancel = true;
                return;
            }
            if (link != null)
                link.lost = true;
        };
        FormClosed += (s, e) =>
        {
            monitor.Dispose();
            StopWorker();
        };
    }
    void splitProgress()
    {
        // Fill panel must be laid out after the docked progress strip.
        foreach (Control c in Controls)
            if (c is SplitContainer)
            {
                c.BringToFront();
                break;
            }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x219 && m.WParam.ToInt64() == 0x8004 && m.LParam != IntPtr.Zero && link != null &&
            link.drive != null && Marshal.ReadInt32(m.LParam) >= 16 && Marshal.ReadInt32(m.LParam, 4) == 2)
        {
            int mask = Marshal.ReadInt32(m.LParam, 12);
            if ((mask & (1 << (link.drive[0] - 'A'))) != 0)
            {
                var current = link;
                current.lost = true;
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke(new Action(() => Detach(current)));
            }
        }
        base.WndProc(ref m);
    }
    void Report(string text, int done = 0, int total = 0)
    {
        if (IsDisposed || link != null && link.lost)
            return;
        jobTotal = total;
        jobDone = done;
        progress.Visible = true;
        progress.Style = total > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
        if (total > 0)
            progress.Value = (int)Math.Min(1000, 1000L * done / total);
        info.Text = total > 0
                        ? String.Format("{0}   {1} / {2}   ({3}%)", text, done, total, 100L * done / total)
                        : text;
    }
    void BeginJob(string text)
    {
        busy = true;
        saved = 0;
        bar.Enabled = bottom.Enabled = false;
        Report(text);
    }
    void EndJob()
    {
        busy = false;
        progress.Visible = false;
        bar.Enabled = bottom.Enabled = grid.Enabled = true;
        if (link != null && link.lost)
            Detach(link);
    }
    void Detach(UsbSession current)
    {
        if (current == null || current != link || IsDisposed)
            return;
        current.lost = true;
        monitor.Stop();
        remove.Enabled = false;
        generation++;
        if (enlarged != null && !enlarged.IsDisposed)
            enlarged.Close();
        if (!busy)
        {
            StopWorker();
            link = null;
            ClearList();
            source = current.optical ? current.drive : Lang.T("USB 未接続");
            progress.Visible = false;
            bottom.Enabled = false;
        }
        int completed = saved;
        if (current.optical)
        {
            info.Text = current.drive +
                        (Lang.English ? "  Disc removed. Insert a disc and reopen the drive."
                                      : "  ディスクが取り外されました。入れ直してドライブを開いてください。");
            return;
        }
        info.Text = current.writing
                        ? Lang.T("更新結果は不明です。再試行せずカメラでディスクを確認してください。")
                        : Lang.T("USB が切断されました。") +
                              (completed > 0 ? completed + Lang.T(" 件は保存済みです。") : "") +
                              (busy ? Lang.T("処理の終了を待っています…")
                                    : Lang.T("再接続後に「USB を読む」を押してください。"));
    }
    void ByteProgress(int done, int total)
    {
        if (total <= 0 || !progress.Visible || deleting)
            return;
        if (!busy)
        {
            progress.Style = ProgressBarStyle.Continuous;
            progress.Value = (int)(1000L * done / total);
            info.Text = Lang.T("原寸画像を読み込み中   ") + (100L * done / total) + "%";
        }
        else if (jobTotal > 0)
        {
            progress.Value = Math.Min(1000, (int)((1000L * jobDone + 1000L * done / total) / jobTotal));
        }
    }
    int jobTotal, jobDone;
    void CheckLink()
    {
        if (link != null)
            link.Check();
    }
    bool Lost(Exception e)
    {
        if (link == null || (!link.Disconnected(e.GetBaseException()) && (worker == null || worker.Alive)))
            return false;
        Detach(link);
        return true;
    }
    static void SaveVerified(string dir, string name, byte[] bytes)
    {
        string path = Path.Combine(dir, name);
        for (int n = 2; File.Exists(path); n++)
        {
            if (File.ReadAllBytes(path).SequenceEqual(bytes))
                return;
            path =
                Path.Combine(dir, Path.GetFileNameWithoutExtension(name) + "_" + n + Path.GetExtension(name));
        }
        string temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".part");
        bool created = false;
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                created = true;
                f.Write(bytes, 0, bytes.Length);
            }
            if (!File.ReadAllBytes(temp).SequenceEqual(bytes))
                throw new IOException(Lang.T("保存内容の照合に失敗しました。"));
            File.Move(temp, path);
            created = false;
        }
        finally
        {
            if (created)
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }
        }
    }
}
