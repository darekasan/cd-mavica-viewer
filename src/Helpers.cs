using System;
using System.IO;
using System.Runtime.InteropServices;

static class Exif
{
    // APP1 / TIFF IFD0 -> IFD1, JPEGInterchangeFormat and Length
    public static byte[] Thumbnail(byte[] b)
    {
        if (b.Length < 12 || b[0] != 255 || b[1] != 216)
            return null;
        try
        {
            checked
            {
                for (int p = 2; p + 4 <= b.Length && b[p] == 255;)
                {
                    int marker = b[p + 1], length = b[p + 2] * 256 + b[p + 3];
                    if (marker == 218 || marker == 217 || length < 2)
                        return null;
                    int t = p + 10, end = p + 2 + length;
                    p = end;
                    if (marker != 225 || end > b.Length || t + 8 > end ||
                        BitConverter.ToUInt32(b, t - 6) != 0x66697845)
                        continue;
                    bool le = b[t] == 73;
                    if (b[t] != b[t + 1] || (!le && b[t] != 77))
                        continue;
                    Func<int, int> w = i => le ? b[i] + 256 * b[i + 1] : 256 * b[i] + b[i + 1];
                    Func<int, int> u = i => le ? w(i) + 65536 * w(i + 2) : 65536 * w(i) + w(i + 2);
                    if (w(t + 2) != 42)
                        continue;
                    int d = t + u(t + 4), next = d + 2 + 12 * w(d);
                    if (next + 4 > end || u(next) == 0)
                        continue;
                    d = t + u(next);
                    int count = w(d), start = 0, size = 0;
                    if (d + 2 + 12 * count > end)
                        continue;
                    for (int i = d + 2; i < d + 2 + 12 * count; i += 12)
                    {
                        if (w(i + 2) != 4 || u(i + 4) != 1)
                            continue;
                        if (w(i) == 513)
                            start = t + u(i + 8);
                        if (w(i) == 514)
                            size = u(i + 8);
                    }
                    if (start < t || size < 4 || start + size > end || b[start] != 255 || b[start + 1] != 216)
                        continue;
                    var jpg = new byte[size];
                    Buffer.BlockCopy(b, start, jpg, 0, size);
                    return jpg;
                }
            }
        }
        catch (IndexOutOfRangeException)
        {
        }
        catch (OverflowException)
        {
        }
        return null;
    }
}
static class Picker
{
    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Dialog
    {
        [PreserveSig]
        int Show(IntPtr owner);
        void SetFileTypes();
        void SetFileTypeIndex();
        void GetFileTypeIndex();
        void Advise();
        void Unadvise();
        void SetOptions(uint flags);
        void GetOptions(out uint flags);
        void SetDefaultFolder();
        void SetFolder();
        void GetFolder();
        void GetCurrentSelection();
        void SetFileName();
        void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel();
        void GetResult(out Item item);
    }
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Item
    {
        void BindToHandler();
        void GetParent();
        void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    }
    public static string Choose(IntPtr owner, string title)
    {
        var d = (Dialog)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7")));
        Item item = null;
        try
        {
            uint flags;
            d.GetOptions(out flags);
            d.SetOptions(flags | 0x20 | 0x40 | 0x800);
            d.SetTitle(title);
            d.SetOkButtonLabel(title);
            int hr = d.Show(owner);
            if (hr == unchecked((int)0x800704C7))
                return null;
            Marshal.ThrowExceptionForHR(hr);
            d.GetResult(out item);
            string path;
            item.GetDisplayName(0x80058000, out path);
            return path;
        }
        finally
        {
            if (item != null)
                Marshal.ReleaseComObject(item);
            Marshal.ReleaseComObject(d);
        }
    }
}
