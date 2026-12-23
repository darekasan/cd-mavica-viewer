using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Management;
using System.Runtime.InteropServices;

partial class Mavica
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetDriveType(string path);
    public static bool IsOptical(string drive)
    {
        return drive != null && drive.Length == 2 && drive[0] >= 'A' && drive[0] <= 'Z' && drive[1] == ':' &&
               GetDriveType(drive + "\\") == 5;
    }
    public static bool DiscPresent(string drive)
    {
        if (!IsOptical(drive))
            return false;
        using (var query = new ManagementObjectSearcher(
                   "SELECT Drive,MediaLoaded FROM Win32_CDROMDrive")) using (var rows = query.Get())
        {
            foreach (ManagementObject row in rows)
                if (drive == row["Drive"] as string)
                    return true.Equals(row["MediaLoaded"]);
        }
        return false;
    }
    internal static void CheckOptical(string drive)
    {
        if (!IsOptical(drive))
            throw new IOException(Lang.English ? "The optical drive is unavailable."
                                               : "光学ドライブが見つかりません。");
    }
}
partial class Viewer
{
    Button opticalButton;
    void SetupOptical()
    {
        opticalButton = Btn(Lang.T("光学ドライブ ▾"), DriveMenu);
        bar.Controls.Add(opticalButton);
        bar.Controls.SetChildIndex(opticalButton, 1);
    }
    void DriveMenu()
    {
        var menu = new ContextMenuStrip { Font = Font };
        foreach (string root in Environment.GetLogicalDrives())
        {
            string drive = root.Substring(0, 2);
            if (!Mavica.IsOptical(drive))
                continue;
            menu.Items.Add(drive + (Lang.English ? "   Read UDF" : "   UDF を読む"), null,
                           (s, e) => OpenDrive(drive));
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(Lang.English ? "No optical drives found" : "光学ドライブが見つかりません")
                .Enabled = false;

        menu.Closed += (s, e) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(opticalButton, 0, opticalButton.Height);
    }
}
