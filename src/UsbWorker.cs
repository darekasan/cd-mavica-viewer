using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

// One connection for one viewer. The viewer owns the server and the device worker
// connects with identification only. No paths, sector addresses or SCSI packets
// are accepted from the viewer. Requests use indices in the current disc listing.
sealed class UsbWorker : IDisposable
{
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int id);
    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name,
                                                 ref int length);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);
    enum Op : byte
    {
        List = 1,
        Original,
        Delete,
        Item,
        End,
        Bytes,
        Phase,
        Confirm,
        Result,
        Failed,
        Drive,
        Writing,
        Data
    }
    readonly PipeStream pipe;
    readonly BinaryReader r;
    readonly BinaryWriter w;
    readonly object sync = new object();
    volatile bool closed;
    internal int workerId;
    internal bool elevated;
    UsbWorker(PipeStream stream)
    {
        pipe = stream;
        r = new BinaryReader(pipe);
        w = new BinaryWriter(pipe);
    }
    public void Dispose()
    {
        closed = true;
        pipe.Dispose();
    }
    public bool Alive
    {
        get {
            return !closed && pipe.IsConnected;
        }
    }
    static void Peer(int expected, int actual)
    {
        if (expected <= 0 || expected != actual)
            throw new UnauthorizedAccessException();
        IntPtr h = OpenProcess(0x1000, false, actual);
        if (h == IntPtr.Zero)
            throw new UnauthorizedAccessException();
        try
        {
            var path = new StringBuilder(32768);
            int n = path.Capacity;
            if (!QueryFullProcessImageName(h, 0, path, ref n) ||
                !String.Equals(path.ToString(), Application.ExecutablePath,
                               StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException();
        }
        finally
        {
            CloseHandle(h);
        }
    }
    public static UsbWorker Launch()
    {
        string name = "CDMavica-" + Guid.NewGuid().ToString("N");
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl,
                                             AccessControlType.Allow));
        acl.AddAccessRule(
            new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                               PipeAccessRights.ReadWrite, AccessControlType.Allow));
        var host = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                                             PipeOptions.Asynchronous, 65536, 65536, acl);
        try
        {
            var connect = host.BeginWaitForConnection(null, null);
            string args = "--usb-worker " + name + " " + Process.GetCurrentProcess().Id;
            using (var proc = Process.Start(new ProcessStartInfo(Application.ExecutablePath, args) {
                Verb = "runas", UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory,
                WindowStyle = ProcessWindowStyle.Hidden
            }))
            {
                if (proc == null)
                    throw new IOException();
                for (int i = 0; !connect.AsyncWaitHandle.WaitOne(100); i++)
                    if (proc.HasExited || i >= 149)
                        throw new IOException(Lang.English ? "USB worker did not connect."
                                                           : "USB プロセスに接続できませんでした。");
                host.EndWaitForConnection(connect);
                int id;
                if (!GetNamedPipeClientProcessId(host.SafePipeHandle, out id))
                    throw new UnauthorizedAccessException();
                Peer(proc.Id, id);
            }
            var connected = new UsbWorker(host);
            int pid;
            if (!GetNamedPipeClientProcessId(host.SafePipeHandle, out pid))
                throw new UnauthorizedAccessException();
            connected.workerId = pid;
            connected.elevated = connected.r.ReadBoolean();
            if (!connected.elevated)
                throw new UnauthorizedAccessException();
            return connected;
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }
    public static void Serve(string[] args)
    {
        try
        {
            int parent;
            if (args.Length != 3 || !Int32.TryParse(args[2], out parent) ||
                !System.Text.RegularExpressions.Regex.IsMatch(args[1], @"\ACDMavica-[a-f0-9]{32}\z"))
                return;
            using (var client = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.None,
                                                          TokenImpersonationLevel.Identification))
            {
                client.Connect(10000);
                int id;
                if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out id))
                    return;
                Peer(parent, id);
                using (var owner = Process.GetProcessById(parent)) using (var worker = new UsbWorker(client))
                {
                    owner.EnableRaisingEvents = true;
                    owner.Exited += (s, e) =>
                    {
                        worker.ownerGone = true;
                        var link = worker.active;
                        if (link != null)
                            link.lost = true;
                    };
                    worker.Run();
                }
            }
        }
        catch (Exception)
        {
            Environment.ExitCode = 1;
        }
    }
    void Send(Op op)
    {
        w.Write((byte)op);
    }
    void Blob(byte[] bytes)
    {
        w.Write(bytes.Length);
        w.Write(bytes);
    }
    byte[] Blob()
    {
        int n = r.ReadInt32();
        if (n < 0 || n > 160000000)
            throw new InvalidDataException();
        byte[] data = r.ReadBytes(n);
        if (data.Length != n)
            throw new EndOfStreamException();
        return data;
    }
    volatile UsbSession active;
    volatile bool ownerGone;
    void Run()
    {
        w.Write(
            new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator));
        var originals = new List<Func<byte[]>>();
        var names = new List<string>();
        Mavica camera = null;
        UsbSession usb = null;
        for (;;)
        {
            Op op = (Op)r.ReadByte();
            Lang.English = r.ReadBoolean();
            try
            {
                if (op == Op.List)
                {
                    camera = null;
                    originals.Clear();
                    names.Clear();
                    byte unit = r.ReadByte();
                    if (unit > 26)
                        return;
                    string selected = unit == 0 ? Mavica.Camera() : ((char)('A' + unit - 1)).ToString() + ":";
                    if (unit != 0)
                        Mavica.CheckOptical(selected);
                    usb = new UsbSession { drive = selected, optical = unit != 0 };
                    active = usb;
                    if (ownerGone)
                        return;
                    if (usb.drive == null)
                        throw new IOException(
                            Lang.T("カメラが見つかりません。カメラの設定で「USB接続（USB " +
                                   "CONNECT）」を「通常（NORMAL）」にしてから、USBで接続してください。"));
                    Send(Op.Drive);
                    w.Write(usb.drive);
                    usb.bytes = (done, total) =>
                    {
                        Send(Op.Bytes);
                        w.Write(done);
                        w.Write(total);
                    };
                    usb.report = text =>
                    {
                        Send(Op.Phase);
                        w.Write(text);
                    };
                    usb.onWrite = () =>
                    {
                        Send(Op.Writing);
                        w.Flush();
                    };
                    camera = Mavica.Browse(
                        (name, data, total, get) =>
                        {
                            originals.Add(get);
                            names.Add(name);
                            Send(Op.Item);
                            w.Write(name);
                            w.Write(total);
                            Blob(data);
                        },
                        usb);
                    Send(Op.End);
                }
                else if (op == Op.Original)
                {
                    int id = r.ReadInt32();
                    if (id < 0 || id >= originals.Count)
                        throw new InvalidDataException();
                    byte[] bytes = originals[id]();
                    Send(Op.Data);
                    Blob(bytes);
                }
                else if (op == Op.Delete && camera != null && !usb.optical)
                {
                    int count = r.ReadInt32();
                    if (count <= 0 || count > names.Count)
                        throw new InvalidDataException();
                    var ids = new HashSet<int>();
                    for (int i = 0; i < count; i++)
                    {
                        int id = r.ReadInt32();
                        if (id < 0 || id >= names.Count || !ids.Add(id))
                            throw new InvalidDataException();
                    }
                    int result =
                        camera.DeletePhotos(ids.Select(i => names[i]).ToArray(), action =>
                                                                                 {
                                                                                     Send(Op.Confirm);
                                                                                     w.Write(action);
                                                                                     w.Flush();
                                                                                     return r.ReadBoolean();
                                                                                 });
                    if (result >= 0)
                    {
                        camera = null;
                        originals.Clear();
                        names.Clear();
                    }
                    Send(Op.Result);
                    w.Write(result);
                }
                else
                    return;
            }
            catch (Exception ex)
            {
                if (op == Op.Delete)
                {
                    camera = null;
                    originals.Clear();
                    names.Clear();
                }
                Send(Op.Failed);
                w.Write(usb != null && usb.Disconnected(ex.GetBaseException()));
                w.Write(ex.GetBaseException().Message);
            }
            w.Flush();
        }
    }
    void Request(Op op, UsbSession session)
    {
        session.Check();
        Send(op);
        w.Write(Lang.English);
    }
    Op Next(UsbSession session)
    {
        for (;;)
        {
            Op op = (Op)r.ReadByte();
            if (op == Op.Bytes)
            {
                int done = r.ReadInt32(), total = r.ReadInt32();
                if (session.bytes != null)
                    session.bytes(done, total);
            }
            else if (op == Op.Phase)
            {
                string text = r.ReadString();
                if (session.report != null)
                    session.report(text);
            }
            else if (op == Op.Writing)
                session.writing = true;
            else if (op == Op.Failed)
            {
                bool detached = r.ReadBoolean();
                string error = r.ReadString();
                if (detached)
                {
                    session.lost = true;
                    throw new OperationCanceledException(error);
                }
                throw new IOException(error);
            }
            else
                return op;
        }
    }
    int listing;
    public Mavica Browse(Action<string, byte[], int, Func<byte[]>> add, UsbSession session)
    {
        lock (sync)
        {
            Request(Op.List, session);
            w.Write((byte)(session.optical ? session.drive[0] - 65 + 1 : 0));
            int version = ++listing;
            var names = new List<string>();
            for (;;)
            {
                Op op = Next(session);
                if (op == Op.Drive)
                {
                    session.drive = r.ReadString();
                    continue;
                }
                if (op == Op.End)
                    return new Mavica { remote = this, remoteNames = names, remoteSession = session };
                if (op != Op.Item)
                    throw new InvalidDataException();
                string name = r.ReadString();
                int total = r.ReadInt32();
                byte[] thumb = Blob();
                int id = names.Count;
                names.Add(name);
                add(name, thumb, total, () => Original(session, version, id));
            }
        }
    }
    byte[] Original(UsbSession session, int version, int index)
    {
        lock (sync)
        {
            if (version != listing)
                throw new OperationCanceledException();
            Request(Op.Original, session);
            w.Write(index);
            if (Next(session) != Op.Data)
                throw new InvalidDataException();
            return Blob();
        }
    }
    public int Delete(UsbSession session, int[] ids, Func<string, bool> confirm)
    {
        lock (sync)
        {
            Request(Op.Delete, session);
            w.Write(ids.Length);
            foreach (int id in ids)
                w.Write(id);
            Op op = Next(session);
            if (op == Op.Confirm)
            {
                string text = r.ReadString();
                bool yes = !session.lost && confirm(text);
                w.Write(yes && !session.lost);
                op = Next(session);
            }
            if (op != Op.Result)
                throw new InvalidDataException();
            return r.ReadInt32();
        }
    }
}
partial class Mavica
{
    internal UsbWorker remote;
    internal List<string> remoteNames;
    internal UsbSession remoteSession;
}
partial class Viewer
{
    UsbWorker worker;
    void StopWorker()
    {
        var old = worker;
        worker = null;
        if (old != null)
            old.Dispose();
    }
}
