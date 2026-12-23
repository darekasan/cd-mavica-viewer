using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
partial class Mavica
{
    // Latency hint only. Every optical drive can use the Sony packet scanner.
    bool SlowTrackQuery()
    {
        if (handle == null)
            return false;
        int got;
        var descriptor = new byte[1024];
        if (!DeviceIoControl(handle, 0x2d1400, new byte[12], 12, descriptor, descriptor.Length, out got,
                             IntPtr.Zero) ||
            got < 36)
            return false;
        int offset = U(descriptor, 16);
        return offset >= 36 && offset < got &&
               Encoding.ASCII.GetString(descriptor, offset, got - offset)
                       .IndexOf("WH12LS38", StringComparison.OrdinalIgnoreCase) >= 0;
    }
    // Only embedded VATs can be checked without following arbitrary allocation extents.
    bool SonyTable(byte[] fe, int sector)
    {
        long length = BitConverter.ToInt64(fe, 56);
        int extra = U(fe, 168);
        return (fe[34] & 7) == 3 && extra >= 0 && extra <= 1872 && length >= 40 && length <= 1872 - extra &&
               Encoding.ASCII.GetString(fe, 129, 12) == "*Sony MVCUDF" && AcceptTable(fe, sector, null);
    }
    bool LinkedTo(int anchor)
    {
        var newest = vat;
        var entry = vatEntry;
        int last = vatLba;
        try
        {
            while (true)
            {
                int prev = U(vat, vat.Length - 4);
                if (prev == anchor)
                    return true;
                if (prev < anchor || prev >= vatLba || !SonyTable(Read(prev), prev))
                    return false;
            }
        }
        finally
        {
            vat = newest;
            vatEntry = entry;
            vatLba = last;
        }
    }
    static bool BlankPacket(byte[] data)
    {
        foreach (byte b in data)
            if (b != 0)
                return false;
        return true;
    }
    bool JumpPackets()
    {
        int pos = vatLba + 8, stride = 256;
        while (pos < 100000)
        {
            CheckUsb();
            int start = vatLba + 8;
            int n = Math.Min(16, 100000 - pos);
            byte[] data;
            // A transfer crossing the link blocks may fail even if its first sector is valid.
            while (true)
            {
                try
                {
                    data = Read(pos, n);
                    break;
                }
                catch (IOException)
                {
                    if (n == 1 || pos == start + stride)
                        throw;
                    n /= 2;
                }
            }
            if (BlankPacket(data))
            {
                // A blank landing after a jump never establishes the recording boundary.
                return pos == start && stride == 512 && n == 16 && BlankPacket(Read(pos + 16, 16));
            }
            int anchor = vatLba;
            for (int i = 0; i < n; i++)
            {
                int offset = i * 2048;
                if (W(data, offset) != 261 || data[offset + 27] != 0)
                    continue;
                var fe = new byte[2048];
                Buffer.BlockCopy(data, offset, fe, 0, 2048);
                if (!SonyTable(fe, pos + i))
                    continue;
                if (!LinkedTo(anchor))
                    return false;
                Phase((Lang.English ? "UDF directory found at sector " : "UDF 目次を検出 · セクター ") +
                      vatLba);
                break;
            }
            if (vatLba != anchor)
            {
                pos = vatLba + 8;
                stride = 512;
                continue;
            }
            // Sony JPEG packets start with two auxiliary sectors. Scan edits sequentially.
            if (pos == start && n >= 3 && data[4096] == 255 && data[4097] == 216 && data[4098] == 255)
                pos += stride;
            else
                pos += n;
        }
        return false;
    }
    bool ScanSonyTrack()
    {
        int initial = vatLba;
        var table = vat;
        var entry = vatEntry;
        try
        {
            if (JumpPackets())
                return true;
        }
        catch (IOException)
        {
        }
        catch (InvalidDataException)
        {
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            if (session != null && session.Disconnected(e))
                throw;
        }
        vatLba = initial;
        vat = table;
        vatEntry = entry;
        track = null;
        Phase(Lang.English ? "Retrying with sequential search…" : "先頭から順番に再検索中…");
        return ScanPackets(initial + 8, null);
    }
    bool QuickTrack()
    {
        try
        {
            var d = Command(81, 0, 34, 34);
            int number = d[6];
            if (number < 2 || number > 99 || (d[2] & 3) != 1)
                return false;
            var p = Command(82, number - 1, 36, 36);
            if (p[2] != number - 1 || p[3] != d[4] || (p[6] & 15) != 2)
                return false;
            // Sony CD packet track layout: previous extent, two run-out blocks,
            // 150-block pause, then a three-sector packet ending in the initial VAT.
            long baseLba = (long)BE(p, 8) + BE(p, 24) + 152;
            if (baseLba < 1 || baseLba > 99960)
                return false;
            int start = (int)baseLba;
            return TrySonyStart(start);
        }
        catch (IOException)
        {
            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            if (!CanRetryTrack(e))
                throw;
            return false;
        }
    }
    bool TrySonyStart(int start)
    {
        try
        {
            if (start < 0 || start >= 99990)
                return false;
            var first = Read(start + 2);
            if (!AcceptTable(first, start + 2, null) ||
                Encoding.ASCII.GetString(first, 129, 12) != "*Sony MVCUDF")
                return false;
            Phase(Lang.English ? "Checking the recording boundary…" : "記録済み領域の末尾を確認中…");
            // The validated VAT ends the opening packet. Move past the seven link/run blocks.
            return ScanSonyTrack();
        }
        catch (IOException)
        {
            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            if (!CanRetryTrack(e))
                throw;
            return false;
        }
    }
    bool CanRetryTrack(System.ComponentModel.Win32Exception e)
    {
        return session != null && session.optical && !session.Disconnected(e) && e.NativeErrorCode != 5;
    }
    bool SearchTail(byte[] t, int start, long last)
    {
        if (last < start || last >= 100000)
            return false;
        for (int i = 0; i < 48 && last - i >= start; i++)
        {
            int lba = (int)last - i;
            try
            {
                if (AcceptTable(Read(lba), lba, t))
                    return true;
            }
            catch (IOException)
            {
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                if (!CanRetryTrack(e))
                    throw;
                return false;
            }
        }
        return false;
    }
    void FindTable()
    {
        Volume();
        bool optical = session != null && session.optical;
        bool triedEstimate = optical && SlowTrackQuery();
        if (triedEstimate && QuickTrack())
            return;
        byte[] t;
        try
        {
            t = Command(82, 255, 36, 36);
        }
        catch (IOException)
        {
            if (optical && !triedEstimate && QuickTrack())
                return;
            throw;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            if (CanRetryTrack(e) && !triedEstimate && QuickTrack())
                return;
            throw;
        }
        int start = BE(t, 8), next = BE(t, 12), recorded = BE(t, 28);
        if (start >= 0 && start < 100000)
        {
            bool nwa = (t[7] & 1) != 0 && next > start && next <= 100000;
            bool lra =
                (t[7] & 2) != 0 && recorded >= start && recorded < 100000 && ((t[0] << 8) + t[1]) >= 30;
            long sizeEnd = (long)start + BE(t, 24) - 1;
            if (!optical)
            {
                // Preserve the camera's original track selection for deletion and recovery.
                long last = (t[7] & 1) != 0 && next > start        ? next - 1
                            : (t[7] & 2) != 0 && recorded >= start ? recorded
                                                                   : sizeEnd;
                if (SearchTail(t, start, last))
                    return;
            }
            else
            {
                if (nwa && SearchTail(t, start, next - 1))
                    return;
                if (lra && (!nwa || recorded != next - 1) && SearchTail(t, start, recorded))
                    return;
                // Track size can mean allocated capacity on an open packet track.
                if (TrySonyStart(start))
                    return;
                if (!triedEstimate && QuickTrack())
                    return;
                if (!nwa && !lra && SearchTail(t, start, sizeEnd))
                    return;
                if (ScanPackets(start, t))
                    return;
            }
        }
        else if (optical && !triedEstimate && QuickTrack())
            return;
        throw new InvalidDataException(Lang.T("最新の UDF 1.50 VAT が見つかりません。"));
    }
}
