using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.ComponentModel;

partial class Mavica
{
    string driveName;
    Dictionary<int, byte[]> snapshot = new Dictionary<int, byte[]>();
    static void Require(bool valid, string reason)
    {
        if (!valid)
            throw new InvalidDataException(reason);
    }
    static void Put(byte[] b, int p, int value)
    {
        BitConverter.GetBytes(value).CopyTo(b, p);
    }
    static void Seal(byte[] b, int bytes)
    {
        int crc = 0;
        for (int i = 16; i < bytes; i++)
        {
            crc ^= b[i] << 8;
            for (int j = 0; j < 8; j++)
                crc = ((crc << 1) ^ ((crc & 32768) != 0 ? 0x1021 : 0)) & 65535;
        }
        BitConverter.GetBytes((ushort)crc).CopyTo(b, 8);
        BitConverter.GetBytes((ushort)(bytes - 16)).CopyTo(b, 10);
        b[4] = 0;
        int sum = 0;
        for (int i = 0; i < 16; i++)
            sum += b[i];
        b[4] = (byte)sum;
        Tag(b, 0, 261);
    }
    static void Embedded(byte[] b)
    {
        Tag(b, 0, 261);
        Require((b[34] & 7) == 3 && U(b, 168) == 0 && U(b, 172) == BitConverter.ToInt64(b, 56) &&
                    U(b, 172) > 0 && U(b, 172) <= 1872 &&
                    Encoding.ASCII.GetString(b, 129, 12) == "*Sony MVCUDF",
                Lang.T("非対応の Sony UDF エントリです。"));
    }
    // Build a fresh directory and VAT in one variable packet. No existing sector is rewritten.
    byte[] Plan(string[] names, Func<int, byte[]> read)
    {
        int next = BE(track, 12);
        Require(partition == 0 && next == vatLba + 8 && next > 0 && next < 99984 &&
                    (Suffix(names) || BE(track, 16) > 64) && (track[6] & 63) == 34 && (track[7] & 1) != 0 &&
                    (track[5] & 15) == 5,
                Lang.T("追記できる可変パケットのトラックではありません。"));
        Embedded(vatEntry);
        Require(U(vatEntry, 12) == vatLba && vatEntry[27] == 0 && vat.Length == U(vatEntry, 172),
                Lang.T("VAT が一致しません。"));
        var ids = new HashSet<int>();
        foreach (string name in names)
        {
            Require(System.Text.RegularExpressions.Regex.IsMatch(name, @"^DSC[0-9]{5}\.JPG$"),
                    Lang.T("単独の DSC 形式の JPEG のみ対応しています。"));
            int sector = files.Single(x => x.Value == name).Key;
            byte[] fe = read(sector);
            Tag(fe, 0, 261);
            Require(snapshot.ContainsKey(sector) && snapshot[sector].SequenceEqual(fe) && fe[27] == 5 &&
                        W(fe, 48) == 1 && (U(fe, 44) & 2) != 0 && Sector(U(fe, 12)) == sector,
                    Lang.T("保護された写真または別のディスクです。"));
            ids.Add(U(fe, 12));
        }
        Require(ids.Count > 0 && ids.Count == names.Length, Lang.T("選択が重複しています。"));
        int dirId = -1;
        byte[] directory = null;
        foreach (int address in seen)
        {
            byte[] d = read(address);
            byte[] list = Content(d);
            int keep = 0;
            for (int p = 0; p < list.Length;)
            {
                Tag(list, p, 257);
                int length = (38 + W(list, p + 36) + list[p + 19] + 3) & ~3;
                Require(length > 0 && p + length <= list.Length, Lang.T("ディレクトリの長さが不正です。"));
                if ((list[p + 18] & 14) == 0 && W(list, p + 28) == virt && ids.Contains(U(list, p + 24)))
                {
                    Require(directory == null, Lang.T("複数フォルダーは同時に削除できません。"));
                    Embedded(d);
                    int q = p + 38 + W(list, p + 36);
                    Require(list[q] == 16 && list[p + 19] == 25 &&
                                names.Contains(Encoding.BigEndianUnicode.GetString(list, q + 1, 24)),
                            Lang.T("ファイル識別子が一致しません。"));
                    ids.Remove(U(list, p + 24));
                    dirId = U(d, 12);
                    Require(Sector(dirId) == address, Lang.T("ディレクトリの位置が一致しません。"));
                }
                else
                {
                    Buffer.BlockCopy(list, p, list, keep, length);
                    keep += length;
                }
                p += length;
            }
            if (keep != list.Length)
            {
                directory = (byte[])d.Clone();
                Array.Clear(directory, 176, 1872);
                Buffer.BlockCopy(list, 0, directory, 176, keep);
                Put(directory, 56, keep);
                Put(directory, 172, keep);
                Seal(directory, 176 + keep);
            }
        }
        Require(directory != null && ids.Count == 0, Lang.T("削除対象の目次が見つかりません。"));
        byte[] tail = (byte[])vatEntry.Clone();
        Put(tail, 12, next + 15);
        Put(tail, 176 + 4 * dirId, next + 14);
        foreach (string name in names)
            Put(tail, 176 + 4 * U(snapshot[files.Single(x => x.Value == name).Key], 12), -1);
        Put(tail, 176 + vat.Length - 4, vatLba);
        BitConverter.GetBytes(checked(BitConverter.ToInt64(tail, 160) + 1)).CopyTo(tail, 160);
        Seal(tail, 176 + vat.Length);
        byte[] packet = new byte[16 * 2048];
        directory.CopyTo(packet, 14 * 2048);
        tail.CopyTo(packet, 15 * 2048);
        return packet;
    }
    byte[] PacketCommand(byte[] cmd, byte[] payload, int input)
    {
        CheckUsb();
        int bytes = payload == null ? input : payload.Length;
        byte[] hdr = new byte[96 + (payload == null ? 0 : bytes)], result = new byte[96 + bytes];
        hdr[0] = 56;
        hdr[6] = (byte)cmd.Length;
        hdr[7] = 32;
        hdr[8] = (byte)(payload != null ? 0 : input > 0 ? 1 : 2);
        Put(hdr, 12, bytes);
        Put(hdr, 16, cmd.Length == 12 ? 600 : 90);
        if (bytes != 0)
            hdr[24] = 96;
        hdr[32] = 56;
        cmd.CopyTo(hdr, 36);
        if (payload != null)
            payload.CopyTo(hdr, 96);
        int got;
        if (!DeviceIoControl(handle, 0x4d004, hdr, hdr.Length, result, result.Length, out got, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        CheckUsb();
        if (got < 56 || result[2] != 0 || U(result, 12) != bytes || got < 96 + input && input > 0)
            throw new IOException("SCSI " + cmd[0].ToString("X2") + " " +
                                  BitConverter.ToString(result, 56, 18));
        return result.Skip(96).ToArray();
    }
    byte[] Mode()
    {
        return PacketCommand(new byte[] { 90, 0, 5, 0, 0, 0, 0, 0, 60, 0 }, null, 60);
    }
    void SetMode(byte[] page)
    {
        byte[] data = (byte[])page.Clone();
        Array.Clear(data, 0, 8);
        PacketCommand(new byte[] { 85, 16, 0, 0, 0, 0, 0, 0, 60, 0 }, data, 0);
    }
    void Commit(byte[] packet)
    {
        int next = BE(track, 12);
        Phase(Lang.T("目次の書き込み準備中…"));
        byte[] old = Mode();
        Require(old[8] == 5 && old[9] == 50 && old[3] == 0 && old[7] == 0 && (old[10] & 31) == 0,
                Lang.T("書き込みモード非対応"));
        byte[] mode = (byte[])old.Clone();
        mode[11] = 0xc5;
        mode[12] = 10;
        mode[16] = 0x20;
        mode[52] = 0;
        mode[53] = 0;
        mode[54] = 8;
        mode[55] = 0;
        try
        {
            SetMode(mode);
            byte[] active = Mode();
            Require(active[11] == 0xc5 && active[12] == 10 && (active[10] & 31) == 0,
                    Lang.T("可変パケット設定失敗"));
            Require(Command(82, 255, 36, 36).SequenceEqual(track), Lang.T("トラック変更"));
            var cmd = new byte[] { 42, 0, 0, 0, 0, 0, 0, 0, 16, 0 };
            Put(cmd, 2, System.Net.IPAddress.HostToNetworkOrder(next));
            Phase(Lang.T("目次を書き込み中… USB を抜かないでください"));
            session.Writing();
            PacketCommand(cmd, packet, 0);
            PacketCommand(new byte[] { 53, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, null, 0);
            Require(Read(next, 16).SequenceEqual(packet), Lang.T("書き込み照合失敗"));
        }
        finally
        {
            if (session == null || !session.lost)
                SetMode(old);
        }
    }
    public int DeletePhotos(string[] names, Func<string, bool> confirm)
    {
        if ((session != null && session.optical) || (remoteSession != null && remoteSession.optical))
            throw new UnauthorizedAccessException();
        if (remote != null)
            return remote.Delete(remoteSession, names.Select(name => remoteNames.IndexOf(name)).ToArray(),
                                 confirm);
        lock (gate)
        {
            Require(Camera() == driveName, Lang.T("カメラを再読み込みしてください。"));
            var m = new Mavica { session = session };
            using (m.handle = CreateFile(@"\\.\" + driveName, 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                int got;
                if (m.handle.IsInvalid ||
                    !DeviceIoControl(m.handle, 0x90018, null, 0, null, 0, out got, IntPtr.Zero))
                    throw new IOException(
                        Lang.T("ドライブを排他ロックできません。ほかのアプリを閉じてください。"));
                byte[] disc = m.Command(81, 0, 56, 56);
                Require((disc[2] & 31) == 0x15 && disc[8] == 0x20, Lang.T("追記可能な CD-RW が必要です。"));
                m.DirectoryTree();
                Require(m.vatEntry.SequenceEqual(vatEntry) && m.track.SequenceEqual(track),
                        Lang.T("ディスクが変わりました。"));
                m.snapshot = snapshot;
                var packet = m.Plan(names, x => m.Read(x));
                // Refuse an update unless the old VAT and every remaining directory entry still match.
                Require(m.files.Count == files.Count &&
                            m.files.All(pair => files.ContainsKey(pair.Key) && files[pair.Key] == pair.Value),
                        Lang.T("一覧が変更されました。"));
                m.Phase(Lang.T("削除範囲と記録履歴を確認中…"));
                Tail plan = m.Suffix(names) ? m.TailPlan(names, packet) : null;
                string action =
                    plan == null
                        ? Lang.T("途中の写真を目次から外します。空き容量は戻りません。")
                        : Lang.T("末尾を物理消去します。回復予定 ") + (plan.blocks / 512.0).ToString("F2") +
                              Lang.T(" MiB。") +
                              (plan.hidden > 0 ? Lang.T("以前削除した ") + plan.hidden +
                                                     Lang.T(" 件の記録も消去範囲に含まれます。")
                                               : "") +
                              (plan.replacement != null ? Lang.T("目次の再書き込みが必要です。失敗時は以前" +
                                                                 "の削除状態が失われるおそれがあります。")
                                                        : "");
                Phase(Lang.T("削除の確認待ち…"));
                CheckUsb();
                if (!confirm(action))
                    return -1;
                CheckUsb();
                if (plan == null)
                    m.Commit(packet);
                else
                    m.Trim(plan);
                m.Phase(Lang.T("更新後の目次と空き容量を照合中…"));
                var verify = new Mavica { handle = m.handle, session = session };
                verify.DirectoryTree();
                int recovered = BE(verify.track, 16) - BE(track, 16);
                if (plan != null)
                    Require(recovered > 0 && BE(verify.track, 12) == BE(track, 12) - plan.blocks,
                            Lang.T("空き容量の回復を確認できません。"));
                Require(verify.files.Values.OrderBy(x => x).SequenceEqual(
                            files.Values.Except(names).OrderBy(x => x)),
                        Lang.T("最新目次の照合失敗"));
                return plan == null ? 0 : recovered;
            }
        }
    }
}
partial class Viewer
{
    Mavica disc;
    Button remove;
    bool deleting;
    void SetupDeletion()
    {
        remove = Btn(Lang.T("CD-RW から削除"), DeleteSelected);
        remove.Enabled = false;
        remove.ForeColor = System.Drawing.Color.DarkRed;
        bar.Controls.Add(remove);
        bar.AutoScroll = true;
        grid.KeyDown += (s, e) =>
        {
            if (e.KeyData == Keys.Delete && remove.Enabled)
                DeleteSelected();
        };
        FormClosing += (s, e) =>
        {
            if (deleting)
                e.Cancel = true;
        };
    }
    async void DeleteSelected()
    {
        if (busy || disc == null || !remove.Enabled || transferring || deleting)
            return;
        var names = grid.SelectedItems.Cast<ListViewItem>().Select(x => x.Name).ToArray();
        if (names.Length == 0)
        {
            info.Text = Lang.T("削除する写真を選択してください");
            return;
        }
        string msg =
            Lang.T("カメラの CD-RW から ") + names.Length + Lang.T(" 枚を削除しますか？\n\n") +
            string.Join("\n", names.Take(10)) +
            (names.Length > 10 ? Lang.T("\nほか ") + (names.Length - 10) + Lang.T(" 枚") : "") +
            Lang.T("\n\n実験機能です。実機での書き込みは未検証です。失敗するとほかの写真も読めなくなるおそ" +
                   "れがあります。全データをバックアップしたテスト用ディスクでのみ使用してください。\n\n取" +
                   "り消しはできません。書き込み中は電源と USB を切らないでください。");

        deleting = true;
        BeginJob(Lang.T("ディスク確認中…"));
        grid.Enabled = false;
        info.Text = Lang.T("CD-RW を確認・更新中です。USB を抜かないでください。");
        int gain = -2;
        try
        {
            gain = await Task.Run(
                () => disc.DeletePhotos(names, action => (bool)Invoke(new Func<bool>(
                                                   () => ConfirmDelete(action + "\n\n" + msg)))));
        }
        catch (Exception ex)
        {
            Lost(ex);
            bool uncertain = link != null && link.writing;
            if (uncertain)
                link.lost = true;
            MessageBox.Show(
                this,
                (uncertain ? Lang.T("更新結果は不明です。再試行せず、カメラでディスクを確認してください。")
                           : Lang.T("削除を中止しました。")) +
                    "\n" + ex.GetBaseException().Message,
                "CD-RW");
        }
        finally
        {
            deleting = false;
            if (gain >= 0 && link != null)
                link.writing = false;
            EndJob();
            remove.Enabled = gain == -1 && disc != null;
            if (remove.Enabled)
                Status();
        }
        if (gain >= 0 && link != null)
        {
            MessageBox.Show(
                this, Lang.T("削除後の目次を照合しました。") +
                          (gain > 0 ? Lang.T(" 回復容量 ") + (gain / 512.0).ToString("F2") + " MiB" : ""));
            Usb();
        }
    }
}
