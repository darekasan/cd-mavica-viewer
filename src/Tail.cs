using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

partial class Mavica
{
    // Sony variable packets: seven link/run blocks follow the previous VAT.
    // Require both the VAT chain and the JPEG allocation descriptor to agree.
    sealed class Tail
    {
        public int first, blocks, hidden;
        public byte[] replacement, previous;
    }
    bool Suffix(string[] names)
    {
        return names.Length > 0 && files.OrderByDescending(x => x.Key)
                                       .Take(names.Length)
                                       .Select(x => x.Value)
                                       .OrderBy(x => x)
                                       .SequenceEqual(names.OrderBy(x => x));
    }
    void CheckExtent(byte[] fe, int boundary)
    {
        Tag(fe, 0, 261);
        Require(fe[27] == 5 && (fe[34] & 7) == 1 && U(fe, 168) == 0 && W(fe, 184) == physical &&
                    U(fe, 176) > 0 && U(fe, 176) == BitConverter.ToInt64(fe, 56) && U(fe, 180) >= 0 &&
                    U(fe, 180) + (U(fe, 176) + 2047L) / 2048 <= boundary,
                Lang.T("画像の記録範囲が不明です。"));
        for (int i = 192; i < 176 + U(fe, 172); i += 16)
            Require(U(fe, i) == 0, Lang.T("分割された画像です。"));
    }
    Tail TailPlan(string[] names, byte[] packet)
    {
        Require(Suffix(names), Lang.T("末尾から連続する写真を選択してください。"));
        int dirId = U(packet, 14 * 2048 + 12), start = BE(track, 8), next = BE(track, 12);
        int oldest = files.Where(x => names.Contains(x.Value)).Min(x => x.Key);
        int cursor = vatLba;
        byte[] map = vat, prior = null, priorMap = null;
        var pending = new HashSet<int>(files.Where(x => names.Contains(x.Value)).Select(x => x.Key));
        int cut = 0, hidden = 0;
        while (pending.Count > 0)
        {
            int prev = U(map, map.Length - 4);
            Require(prev >= start && prev < cursor - 8,
                    Lang.T("同じトラック内の直前の目次を確認できません。"));
            prior = Read(prev);
            Embedded(prior);
            Require(prior[27] == 0 && U(prior, 12) == prev, Lang.T("過去の VAT の位置が不正です。"));
            priorMap = Content(prior);
            Require(priorMap.Length >= 40 && priorMap.Length % 4 == 0 &&
                        priorMap.Skip(priorMap.Length - 36)
                            .Take(32)
                            .SequenceEqual(vat.Skip(vat.Length - 36).Take(32)),
                    Lang.T("VAT 形式が一致しません。"));
            cut = prev + 8;
            int count = (map.Length - 36) / 4, oldCount = (priorMap.Length - 36) / 4;
            Require(dirId >= 0 && dirId < oldCount && oldCount <= count,
                    Lang.T("目次の履歴を確認できません。"));
            int removedId = -1;
            for (int j = 0; j < count; j++)
            {
                int addr = U(map, j * 4);
                if (j == dirId || addr == -1)
                    continue;
                Require(addr >= 0 && addr < cursor, Lang.T("VAT 範囲外"));
                if (addr < cut)
                    Require(j < oldCount && U(priorMap, j * 4) == addr, Lang.T("別の変更があります。"));
                else
                {
                    Require(addr == cursor - 1, Lang.T("選択外のデータが末尾にあります。"));
                    if (!pending.Contains(addr))
                    {
                        Require(removedId < 0 && j * 4 < vat.Length - 36 && U(vat, j * 4) == -1 &&
                                    !files.ContainsKey(addr),
                                Lang.T("選択外のデータが末尾にあります。"));
                        removedId = j;
                    }
                }
            }
            if (removedId >= 0 || pending.Remove(cursor - 1))
            {
                byte[] fe;
                if (removedId >= 0)
                {
                    fe = Read(cursor - 1);
                    Require(U(fe, 12) == removedId && W(fe, 48) == 1 &&
                                System.Text.Encoding.ASCII.GetString(fe, 129, 12) == "*Sony MVCUDF",
                            Lang.T("削除履歴が不明です。"));
                    hidden++;
                }
                else
                    fe = snapshot[cursor - 1];
                CheckExtent(fe, cursor - 2);
                Require(U(fe, 180) == cut + 2 && U(fe, 180) + (U(fe, 176) + 2047L) / 2048 == cursor - 2 &&
                            U(map, 4 * dirId) == cursor - 2 && U(map, 4 * U(fe, 12)) == cursor - 1,
                        Lang.T("撮影パケット境界を確認できません。"));
                // The two packet prefix blocks may contain Sony data. Validate the boundary via both adjacent
                // VATs and the extent.
            }
            else
            {
                Require(cursor - prev == 23 && U(map, dirId * 4) == cursor - 1 && Read(cut).All(x => x == 0),
                        Lang.T("別の記録が含まれているため中止しました。"));
            }
            cursor = prev;
            map = priorMap;
        }
        Require(cut > start && cut < oldest && cut < next, Lang.T("消去位置が不正です。"));
        foreach (var f in files.Where(x => !names.Contains(x.Value)))
        {
            byte[] fe = Read(f.Key);
            Require(f.Key < cut && fe.SequenceEqual(snapshot[f.Key]),
                    Lang.T("残す写真の位置が変わりました。"));
            CheckExtent(fe, cut);
        }
        foreach (int address in seen)
            if (address != Sector(dirId))
            {
                var d = Read(address);
                Embedded(d);
                Require(address < cut, Lang.T("別のフォルダーが含まれます。"));
            }
        int oldDir = U(priorMap, dirId * 4);
        Require(oldDir >= 0 && oldDir < cursor, Lang.T("以前のディレクトリが不正です。"));
        byte[] oldEntry = Read(oldDir);
        Embedded(oldEntry);
        Require(oldEntry[27] == 4 && U(oldEntry, 12) == dirId, Lang.T("以前のディレクトリが一致しません。"));
        byte[] expected = packet.Skip(14 * 2048).Take(2048).ToArray();
        byte[] tail = packet.Skip(15 * 2048).ToArray();
        bool rewrite = !Content(oldEntry).SequenceEqual(Content(expected));
        for (int j = 0; j < (vat.Length - 36) / 4; j++)
        {
            if (j == dirId)
                continue;
            int addr = U(tail, 176 + j * 4);
            int old = (j * 4 < priorMap.Length - 36) ? U(priorMap, j * 4) : -1;
            Require(addr == -1 || (addr >= 0 && addr < cut && addr == old),
                    Lang.T("保持する管理情報が消去範囲にあります。"));
            if (addr != old)
                rewrite = true;
        }
        if (rewrite)
        {
            Put(tail, 12, cut + 15);
            Put(tail, 176 + dirId * 4, cut + 14);
            Put(tail, 176 + vat.Length - 4, cursor);
            Seal(tail, 176 + vat.Length);
            tail.CopyTo(packet, 15 * 2048);
        }
        int gain = next - cut - (rewrite ? 23 : 0);
        Require(gain > 0, Lang.T("回復できる容量がありません。"));
        return new Tail { hidden = hidden, first = cut, blocks = gain, previous = prior,
                          replacement = rewrite ? packet : null };
    }
    // MMC BLANK(12), type 100b only. Never retry, blank a whole disc or close a session.
    static byte[] BlankCommand(int lba)
    {
        Require(lba > 0 && lba < 100000, Lang.T("論理ブロックアドレスが不正です。"));
        var cdb = new byte[12];
        cdb[0] = 0xa1;
        cdb[1] = 4;
        Put(cdb, 2, System.Net.IPAddress.HostToNetworkOrder(lba));
        return cdb;
    }
    void Trim(Tail plan)
    {
        Require(Command(82, 255, 36, 36).SequenceEqual(track) && Read(vatLba).SequenceEqual(vatEntry) &&
                    Read(plan.first - 8).SequenceEqual(plan.previous),
                Lang.T("ディスクが変わりました。"));
        Phase(Lang.T("末尾を消去中… 電源と USB を切らないでください"));
        session.Writing();
        PacketCommand(BlankCommand(plan.first), null, 0);
        Phase(Lang.T("消去後の追記位置を確認中…"));
        var back = new Mavica { handle = handle, session = session };
        back.FindTable();
        Require(BE(back.track, 8) == BE(track, 8) && back.track[2] == track[2] &&
                    BE(back.track, 12) == plan.first && back.vatEntry.SequenceEqual(plan.previous),
                Lang.T("消去後の追記位置を確認できません。"));
        if (plan.replacement != null)
            back.Commit(plan.replacement);
    }
}
