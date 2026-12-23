using System;
using System.IO;
using System.Text;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Collections.Generic;
using System.Threading;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

partial class Mavica
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr sa, uint mode,
                                            uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint op, byte[] input, int len, byte[] output,
                                       int size, out int got, IntPtr overlap);
    SafeFileHandle handle;
    static int U(byte[] b, int i)
    {
        return BitConverter.ToInt32(b, i);
    }
    static int W(byte[] b, int i)
    {
        return BitConverter.ToUInt16(b, i);
    }
    static int BE(byte[] b, int i)
    {
        return System.Net.IPAddress.NetworkToHostOrder(U(b, i));
    }
    byte[] Command(byte op, int addr, int count, int size)
    {
        CheckUsb();
        byte[] hdr = new byte[56], result = new byte[96 + size];
        hdr[0] = 56;
        hdr[6] = 10;
        hdr[7] = 32;
        hdr[8] = 1;
        BitConverter.GetBytes(size).CopyTo(hdr, 12);
        hdr[16] = 30;
        hdr[24] = 96;
        hdr[32] = 56;
        hdr[36] = op;
        if (op == 82)
            hdr[37] = 1;
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(addr)).CopyTo(hdr, 38);
        hdr[43] = (byte)(count >> 8);
        hdr[44] = (byte)count;
        int got;
        if (!DeviceIoControl(handle, 0x4d004, hdr, 56, result, result.Length, out got, IntPtr.Zero))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        CheckUsb();
        if (got < 96 + (op == 82 ? 28 : size) || result[2] != 0)
            throw new IOException("SCSI " + addr + " " + BitConverter.ToString(result, 56, 14));
        byte[] data = new byte[size];
        Buffer.BlockCopy(result, 96, data, 0, size);
        return data;
    }
    byte[] Read(int sector, int n = 1)
    {
        if (sector < 0 || sector > 100000 || n < 1 || n > 16)
            throw new InvalidDataException();
        return Command(40, sector, n, 2048 * n);
    }
    // ECMA-167 3/7.2 and 4/7.2. CRC-CCITT, initial value zero.
    static void Tag(byte[] b, int p, int id)
    {
        if (p < 0 || p > b.Length - 16 || W(b, p) != id)
            throw new InvalidDataException(Lang.T("記述子が不正です。番号 ") + id);
        int sum = 0;
        for (int i = 0; i < 16; i++)
            if (i != 4)
                sum += b[p + i];
        int n = W(b, p + 10), crc = 0;
        if ((sum & 255) != b[p + 4] || n > b.Length - p - 16)
            throw new InvalidDataException(Lang.T("タグのチェックサムが一致しません。"));
        for (int i = p + 16; i < p + 16 + n; i++)
        {
            crc ^= b[i] << 8;
            for (int j = 0; j < 8; j++)
                crc = ((crc << 1) ^ ((crc & 32768) != 0 ? 0x1021 : 0)) & 65535;
        }
        if (crc != W(b, p + 8))
            throw new InvalidDataException(Lang.T("記述子の CRC が一致しません。番号 ") + id);
    }
    int partition, physical = -1, virt = -1, fsdBlock;
    // ECMA-167 part 3: AVDP, volume descriptor sequence and partition maps.
    void Volume()
    {
        byte[] anchor = Read(256);
        Tag(anchor, 0, 2);
        Exception error = null;
        foreach (int offset in new[] { 16, 24 })
        {
            try
            {
                int length = U(anchor, offset) / 2048, start = U(anchor, offset + 4);
                byte[] lvd = null, pd = null;
                for (int i = 0; i < Math.Min(length, 128); i++)
                {
                    byte[] b = Read(start + i);
                    int id = W(b, 0);
                    if (id == 8 || id == 0)
                        break;
                    if (id == 5)
                    {
                        Tag(b, 0, id);
                        pd = b;
                    }
                    if (id == 6)
                    {
                        Tag(b, 0, id);
                        lvd = b;
                    }
                }
                if (pd == null || lvd == null || U(lvd, 212) != 2048)
                    throw new InvalidDataException(Lang.T("ボリューム構成を認識できません。"));
                partition = U(pd, 188);
                physical = virt = -1;
                int p = 440, limit = checked(p + U(lvd, 264));
                if (limit > 2048)
                    throw new InvalidDataException(Lang.T("マップのサイズが不正です。"));
                for (int i = 0; i < U(lvd, 268) && p < limit; i++)
                {
                    int size = lvd[p + 1];
                    if (size < 2 || p + size > limit)
                        throw new InvalidDataException(Lang.T("パーティションマップが不正です。"));
                    if (lvd[p] == 1 && size == 6 && W(lvd, p + 4) == W(pd, 22))
                        physical = i;
                    if (lvd[p] == 2 && size == 64 && W(lvd, p + 38) == W(pd, 22) &&
                        Encoding.ASCII.GetString(lvd, p + 5, 22) == "*UDF Virtual Partition")
                        virt = i;
                    p += size;
                }
                if (physical < 0 || virt < 0 || W(lvd, 256) != virt)
                    throw new InvalidDataException(Lang.T("UDF 仮想パーティションがありません。"));
                fsdBlock = U(lvd, 252);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }
        throw new InvalidDataException(Lang.T("UDF ボリュームの読み込みに失敗しました。") + error.Message);
    }
    int Resolve(int block, int map)
    {
        if (map == virt)
            return Sector(block);
        if (map == physical && block >= 0)
            return checked(partition + block);
        throw new InvalidDataException(Lang.T("パーティション参照が不正です。"));
    }
    byte[] Content(byte[] fe, int limit = int.MaxValue, Action<int, int> onRead = null)
    {
        Tag(fe, 0, 261);
        if (W(fe, 0) != 261)
            throw new InvalidDataException(Lang.T("ファイルエントリが不正です。"));
        long len = BitConverter.ToInt64(fe, 56);
        if (len < 0 || len > 160000000)
            throw new InvalidDataException();
        int pos = checked(176 + U(fe, 168)), kind = fe[34] & 7, end = checked(pos + U(fe, 172));
        len = Math.Min(len, limit);
        byte[] data = new byte[(int)len];
        if (kind == 3)
        {
            Buffer.BlockCopy(fe, pos, data, 0, data.Length);
            return data;
        }
        if (kind > 1 || end > 2048)
            throw new InvalidDataException(Lang.T("割り当て情報が不正です。"));
        int dest = 0;
        for (; pos < end && dest < len; pos += kind == 0 ? 8 : 16)
        {
            int remaining = Math.Min(U(fe, pos), data.Length - dest),
                sector = Resolve(U(fe, pos + 4), kind == 0 ? physical : W(fe, pos + 8));
            if (remaining < 0)
                throw new InvalidDataException();
            while (remaining > 0)
            {
                int n = Math.Min(16, (remaining + 2047) / 2048);
                byte[] part = Read(sector, n);
                int amount = Math.Min(remaining, part.Length);
                Buffer.BlockCopy(part, 0, data, dest, amount);
                dest += amount;
                remaining -= amount;
                sector += n;
                if (onRead != null)
                    onRead(dest, data.Length);
            }
        }
        if (dest != len)
            throw new IOException(Lang.T("記録領域をすべて読み取れませんでした。"));
        return data;
    }
    byte[] vat, vatEntry, track;
    int vatLba;
    int Sector(int id)
    {
        if (id < 0 || id >= (vat.Length - 36) / 4)
            throw new InvalidDataException(Lang.T("VAT インデックスが不正です。"));
        int value = U(vat, id * 4);
        if (value < 0)
            throw new InvalidDataException(Lang.T("未割り当ての領域です。"));
        return checked(partition + value);
    }
    // UDF 1.50 section 2.2.10: 32-byte EntityID and previous VAT pointer.
    bool AcceptTable(byte[] b, int lba, byte[] t)
    {
        if (W(b, 0) != 261 || b[27] != 0 || U(b, 12) != lba - partition)
            return false;
        try
        {
            byte[] table = Content(b);
            if (table.Length % 4 != 0 || table.Length < 40 ||
                Encoding.ASCII.GetString(table, table.Length - 35, 22) != "*UDF Virtual Alloc Tbl")
                return false;
            vat = table;
            vatLba = lba;
            vatEntry = b;
            track = t;
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
    // Some optical bridges report neither a valid NWA nor last recorded address.
    // Scan Sony variable packets and skip the seven link/run sectors after each VAT.
    bool ScanPackets(int start, byte[] t)
    {
        bool found = false;
        int at = start, misses = 0, reportAt = start, zeros = 0;
        while (at < 100000)
        {
            CheckUsb();
            if (at >= reportAt)
            {
                Phase((Lang.English ? "Searching for the latest UDF directory · sector "
                                    : "最新の UDF 目次を検索中 · セクター ") +
                      at);
                reportAt = at + 256;
            }
            int blocks = Math.Min(16, 100000 - at);
            byte[] data = null;
            while (blocks > 0)
            {
                try
                {
                    data = Read(at, blocks);
                    break;
                }
                catch (IOException)
                {
                    if (found && at == vatLba + 8 && blocks == 1)
                        return true;
                    if (found && blocks > 1)
                    {
                        blocks = 1;
                        continue;
                    }
                    blocks = blocks > 1 ? blocks / 2 : 0;
                }
            }
            if (data == null)
            {
                if (found || ++misses >= 8)
                    break;
                at++;
                continue;
            }
            misses = 0;
            int next = at + blocks;
            for (int i = 0; i < blocks; i++)
            {
                int offset = i * 2048;
                if (found && at + i == vatLba + 8 + zeros)
                {
                    bool blank = true;
                    for (int j = offset; j < offset + 2048; j++)
                        if (data[j] != 0)
                        {
                            blank = false;
                            break;
                        }
                    if (blank)
                    {
                        if (++zeros >= 32)
                            return true;
                    }
                    else
                        zeros = -1;
                }
                if (W(data, offset) != 261 || data[offset + 27] != 0)
                    continue;
                byte[] entry = new byte[2048];
                Buffer.BlockCopy(data, offset, entry, 0, 2048);
                if (AcceptTable(entry, at + i, t))
                {
                    found = true;
                    zeros = 0;
                    next = at + i + 8;
                    break;
                }
            }
            if (found && next == vatLba + 8)
                Phase((Lang.English ? "UDF directory found at sector " : "UDF 目次を検出 · セクター ") +
                      vatLba);
            at = next;
        }
        return found;
    }
    Dictionary<int, string> files = new Dictionary<int, string>();
    HashSet<int> seen = new HashSet<int>();
    void DirectoryTree()
    {
        FindTable();
        byte[] fsd = Read(Sector(fsdBlock));
        Tag(fsd, 0, 256);
        Walk(Resolve(U(fsd, 404), W(fsd, 408)), 0);
    }
    void Walk(int id, int depth)
    {
        if (!seen.Add(id) || depth > 8)
            return;
        byte[] b = Content(Read(id));
        for (int p = 0; p < b.Length;)
        {
            if (W(b, p) == 0)
            {
                p = (p / 2048 + 1) * 2048;
                continue;
            }
            Tag(b, p, 257);
            int flags = b[p + 18], n = b[p + 19], q = p + 38 + W(b, p + 36), child = U(b, p + 24);
            if ((flags & 12) == 0 && n > 1)
            {
                child = Resolve(child, W(b, p + 28));
                string name = (b[q] == 16 ? Encoding.BigEndianUnicode : Encoding.ASCII)
                                  .GetString(b, q + 1, n - 1)
                                  .ToUpperInvariant();
                if ((flags & 2) != 0)
                    Walk(child, depth + 1);
                else if (Regex.IsMatch(
                             name, @"\A[A-Z0-9_-]{1,32}\.(JPG|JPEG|TIF|TIFF|GIF|BMP|MPG|MPEG|AVI|THM|WAV)\z"))
                    files[child] = name;
            }
            p = (q + n + 3) & ~3;
        }
    }
    public static string Camera()
    {
        using (var search =
                   new ManagementObjectSearcher("SELECT Drive,MediaLoaded,Name FROM Win32_CDROMDrive WHERE " +
                                                "Name LIKE 'SONY DSC%'")) using (var rows = search.Get())
        {
            foreach (ManagementObject row in rows)
            {
                string drive = row["Drive"] as string;
                if (drive != null && Regex.IsMatch(drive, "^[A-Z]:$") && true.Equals(row["MediaLoaded"]))
                    return drive;
            }
        }
        return null;
    }
}
