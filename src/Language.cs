using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;
using System.Drawing;

static class Lang
{
    static readonly string settings =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "CD-Mavica-Viewer", "language.txt");
    static readonly Dictionary<string, string> strings = new Dictionary<string, string> {
        { "光学ドライブ ▾", "Disc drive ▾" },
        { "ディスクが変わりました", "The disc has changed." },
        { "画像が変わりました", "The image has changed." },
        { "カメラが見つかりません。カメラの設定で「USB接続（USB " +
          "CONNECT）」を「通常（NORMAL）」にしてから、USBで接続してください。",
          "Camera not found. Set USB CONNECT to NORMAL in the camera settings, then connect the camera via " +
          "USB." },
        { "USB を読むかフォルダーを開いてください", "Read from USB or open a folder to begin." },
        { "USB を読む", "Read USB" },
        { "フォルダー", "Folder" },
        { "◀ 前へ", "◀ Previous" },
        { "次へ ▶", "Next ▶" },
        { "範囲", "Range" },
        { "～", "to" },
        { "範囲を選択", "Select range" },
        { "全選択", "Select all" },
        { "選択分を保存", "Save selected" },
        { "全て保存", "Save all" },
        { "フォルダーを確認中…", "Scanning folder…" },
        { "サムネイル  ", "Thumbnail  " },
        { " 件   ", " items   " },
        { "フォルダー読み込み中断  ", "Folder scan stopped.  " },
        { "  {0} 件    /    {1} 件選択      {2}", "  {0} items    /    {1} selected      {2}" },
        { "  読み込み中…", "  Loading…" },
        { "  表示できません", "  Preview unavailable" },
        { "一覧の番号で範囲を指定してください", "Enter a valid range using the numbers in the list." },
        { "フォルダーを開く", "Open folder" },
        { "写真を選択してください", "Select photos first." },
        { "保存先を選択", "Choose destination" },
        { "保存準備中…", "Preparing to save…" },
        { "保存中断  ", "Save interrupted.  " },
        { " 件保存済み  ", " saved.  " },
        { "保存中  ", "Saving  " },
        { "照合済み  ", "Verified  " },
        { " 件を保存・照合しました   ", " saved and verified in  " },
        { "USB の目次を確認中…", "Reading USB disc directory…" },
        { " 件を読み込みました", " items loaded" },
        { "USB 読み込み中断   ", "USB read interrupted.  " },
        { "追記できる可変パケットのトラックではありません。",
          "This track does not support appending variable packets." },
        { "単独の DSC 形式の JPEG のみ対応しています。", "Only individual DSC JPEG files are supported." },
        { "保護された写真または別のディスクです。", "The photo is protected or the disc has changed." },
        { "選択が重複しています。", "The selection contains duplicates." },
        { "複数フォルダーは同時に削除できません。", "Select files from one folder at a time." },
        { "削除対象の目次が見つかりません。", "Could not locate the selected directory entries." },
        { "目次の書き込み準備中…", "Preparing to write the directory…" },
        { "書き込みモード非対応", "Unsupported write mode." },
        { "可変パケット設定失敗", "Could not set variable packet mode." },
        { "トラック変更", "The track has changed." },
        { "目次を書き込み中… USB を抜かないでください", "Writing the directory… Keep USB connected." },
        { "書き込み照合失敗", "Write verification failed." },
        { "カメラを再読み込みしてください。", "Read the camera again." },
        { "ドライブを排他ロックできません。ほかのアプリを閉じてください。",
          "Cannot lock the drive. Close other apps using it." },
        { "追記可能な CD-RW が必要です。", "An appendable CD-RW is required." },
        { "ディスクが変わりました。", "The disc has changed." },
        { "一覧が変更されました。", "The file list has changed." },
        { "削除範囲と記録履歴を確認中…", "Checking the selection and recording history…" },
        { "途中の写真を目次から外します。空き容量は戻りません。",
          "The selected photos will be removed from the directory. No space will be reclaimed." },
        { "末尾を物理消去します。回復予定 ",
          "The end of the track will be physically erased. Estimated space to reclaim: " },
        { "以前削除した ", "The area also contains " },
        { " 件の記録も消去範囲に含まれます。", " previously deleted entries. " },
        { "目次の再書き込みが必要です。失敗時は以前の削除状態が失われるおそれがあります。",
          "The directory must be rewritten. If this fails, previously deleted photos may reappear." },
        { "削除の確認待ち…", "Waiting for confirmation…" },
        { "更新後の目次と空き容量を照合中…", "Verifying the updated directory and free space…" },
        { "空き容量の回復を確認できません。", "Could not verify the reclaimed space." },
        { "最新目次の照合失敗", "Directory verification failed." },
        { "CD-RW から削除", "Delete from CD-RW" },
        { "削除する写真を選択してください", "Select photos to delete." },
        { "カメラの CD-RW から ", "Delete the selected photos from the camera’s CD-RW?  (" },
        { " 枚を削除しますか？\n\n", " selected)\n\n" },
        { "\nほか ", "\nPlus " },
        { " 枚", " more" },
        { "\n\n実験機能です。実機での書き込みは未検証です。失敗するとほかの写真も読めなくなるおそれがありま" +
          "す。全データをバックアップしたテスト用ディスクでのみ使用してください。\n\n取り消しはできません。" +
          "書き込み中は電源と USB を切らないでください。",
          "\n\nExperimental feature. Writing to the camera has not been tested. Failure could make other " +
          "photos unreadable. Use only a test disc with a full backup.\n\nThis cannot be undone. Keep the " +
          "camera powered on and USB connected." },
        { "ディスク確認中…", "Checking disc…" },
        { "CD-RW を確認・更新中です。USB を抜かないでください。",
          "Checking and updating the CD-RW. Keep USB connected." },
        { "CD-RW の削除確認", "Confirm CD-RW deletion" },
        { "更新結果は不明です。再試行せず、カメラでディスクを確認してください。",
          "The update result is unknown. Do not retry. Check the disc in the camera." },
        { "削除を中止しました。", "Deletion stopped." },
        { "削除後の目次を照合しました。", "Updated directory verified." },
        { " 回復容量 ", " Space reclaimed: " },
        { "画像の記録範囲が不明です。", "Cannot determine where the image is stored." },
        { "分割された画像です。", "Fragmented images are unsupported." },
        { "末尾から連続する写真を選択してください。",
          "Select consecutive photos ending with the newest one." },
        { "同じトラック内の直前の目次を確認できません。",
          "Cannot verify the previous directory on this track." },
        { "過去の VAT の位置が不正です。", "Invalid previous VAT location." },
        { "VAT 形式が一致しません。", "VAT formats do not match." },
        { "目次の履歴を確認できません。", "Cannot verify the directory history." },
        { "VAT 範囲外", "VAT address out of range." },
        { "別の変更があります。", "Other changes were detected." },
        { "選択外のデータが末尾にあります。", "The end of the track contains unselected data." },
        { "削除履歴が不明です。", "Cannot verify deletion history." },
        { "撮影パケット境界を確認できません。", "Cannot verify the recording packet boundary." },
        { "別の記録が含まれているため中止しました。",
          "Stopped because the range includes another recording." },
        { "消去位置が不正です。", "Invalid erase position." },
        { "残す写真の位置が変わりました。", "A photo to keep has moved." },
        { "別のフォルダーが含まれます。", "The erase range includes another folder." },
        { "以前のディレクトリが不正です。", "Invalid previous directory." },
        { "以前のディレクトリが一致しません。", "The previous directory does not match." },
        { "保持する管理情報が消去範囲にあります。", "The erase range contains metadata that must be kept." },
        { "回復できる容量がありません。", "No space can be reclaimed." },
        { "末尾を消去中… 電源と USB を切らないでください",
          "Erasing the track end… Keep power and USB connected." },
        { "消去後の追記位置を確認中…", "Checking the next writable address…" },
        { "消去後の追記位置を確認できません。", "Cannot verify the next writable address." },
        { "コピー準備中…", "Preparing to copy…" },
        { "原寸データを準備中  ", "Preparing original  " },
        { "準備完了", "Ready" },
        { "準備完了。もう一度ドラッグしてください", "Ready. Drag again to transfer." },
        { "ドラッグをキャンセルしました", "Drag cancelled." },
        { " 件を渡しました", " transferred" },
        { " 件をコピーしました。貼り付け先で Ctrl+V", " copied. Press Ctrl+V to paste." },
        { "コピーできませんでした  ", "Copy failed.  " },
        { "コピー  Ctrl+C", "Copy  Ctrl+C" },
        { "USB が切断されました。", "USB disconnected. " },
        { "USB 未接続", "USB disconnected" },
        { "更新結果は不明です。再試行せずカメラでディスクを確認してください。",
          "The update result is unknown. Do not retry. Check the disc in the camera." },
        { " 件は保存済みです。", " already saved. " },
        { "処理の終了を待っています…", "Waiting for the operation to finish…" },
        { "再接続後に「USB を読む」を押してください。", "Reconnect and select Read USB." },
        { "原寸画像を読み込み中   ", "Loading original   " },
        { "保存内容の照合に失敗しました。", "Saved file verification failed." },
        { " MiB。", " MiB. " },
        { "記述子が不正です。番号 ", "Descriptor " },
        { "タグのチェックサムが一致しません。", "Tag checksum" },
        { "記述子の CRC が一致しません。番号 ", "Descriptor CRC " },
        { "ボリューム構成を認識できません。", "Volume layout" },
        { "マップのサイズが不正です。", "Map size" },
        { "パーティションマップが不正です。", "Partition map" },
        { "UDF 仮想パーティションがありません。", "Expected UDF virtual partition" },
        { "UDF ボリュームの読み込みに失敗しました。", "UDF volume: " },
        { "パーティション参照が不正です。", "Partition reference" },
        { "ファイルエントリが不正です。", "File entry" },
        { "割り当て情報が不正です。", "Allocation" },
        { "記録領域をすべて読み取れませんでした。", "Incomplete extents" },
        { "VAT インデックスが不正です。", "VAT index" },
        { "未割り当ての領域です。", "Unallocated" },
        { "最新の UDF 1.50 VAT が見つかりません。", "No current UDF 1.50 VAT" },
        { "非対応の Sony UDF エントリです。", "Unsupported Sony UDF entry" },
        { "VAT が一致しません。", "VAT mismatch" },
        { "ディレクトリの長さが不正です。", "Directory length" },
        { "ファイル識別子が一致しません。", "FID mismatch" },
        { "ディレクトリの位置が一致しません。", "Directory mapping" },
        { "論理ブロックアドレスが不正です。", "Invalid LBA" },
    };
    internal static volatile bool English = Initial();
    static bool Initial()
    {
        try
        {
            string saved = File.ReadAllText(settings).Trim();
            if (saved == "en" || saved == "ja")
                return saved == "en";
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ja";
    }
    internal static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            File.WriteAllText(settings, English ? "en" : "ja");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
    public static string T(string japanese)
    {
        string value;
        return English && strings.TryGetValue(japanese, out value) ? value : japanese;
    }
    public static string Translate(string label)
    {
        if (English)
            return T(label);
        foreach (var pair in strings)
            if (pair.Value == label)
                return pair.Key;
        return label;
    }
}
partial class Viewer
{
    readonly ComboBox language =
        new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 112,
                       Margin = new Padding(6, 7, 12, 0), AccessibleName = "Language / 言語" };
    void SetupLanguage()
    {
        language.Items.AddRange(new object[] { "日本語", "English" });
        language.SelectedIndex = Lang.English ? 1 : 0;
        bar.Controls.Add(language);
        bar.Controls.SetChildIndex(language, 0);
        bar.WrapContents = bottom.WrapContents = false;
        bar.AutoScroll = bottom.AutoScroll = true;
        language.SelectedIndexChanged += (s, e) => SwitchLanguage(language.SelectedIndex == 1, true);
    }
    void SwitchLanguage(bool english, bool save)
    {
        Lang.English = english;
        if (save)
            Lang.Save();
        foreach (var panel in new[] { bar, bottom })
        {
            panel.SuspendLayout();
            foreach (Control c in panel.Controls)
                if (c is Button || c is Label)
                    c.Text = Lang.Translate(c.Text);
            panel.ResumeLayout(true);
        }
        source = Lang.Translate(source);
        if (grid.SelectedItems.Count > 0 && preview.Image == null && pending.IsCompleted)
            caption.Text = grid.SelectedItems[0].Name + Lang.T("  表示できません");
        Status();
    }
    bool ConfirmDelete(string message)
    {
        using (var dialog = new Form {
            Text = Lang.T("CD-RW の削除確認"), Font = Font, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            ClientSize = new Size(610, Math.Min(590, Screen.FromControl(this).WorkingArea.Height - 90))
        })
        {
            var body = new TextBox { Multiline = true,
                                     ReadOnly = true,
                                     BorderStyle = BorderStyle.None,
                                     ScrollBars = ScrollBars.Vertical,
                                     BackColor = SystemColors.Control,
                                     Dock = DockStyle.Fill,
                                     TabStop = false,
                                     Text = message.Replace("\n", Environment.NewLine) };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50,
                                                FlowDirection = FlowDirection.RightToLeft };
            var cancel = new Button { Text = Lang.English ? "Cancel" : "キャンセル",
                                      DialogResult = DialogResult.Cancel, AutoSize = true, Height = 36,
                                      MinimumSize = new Size(110, 36) };
            var yes = new Button { Text = Lang.English ? "Delete from CD-RW" : "CD-RW から削除",
                                   DialogResult = DialogResult.Yes, ForeColor = Color.DarkRed,
                                   AutoSize = true, MinimumSize = new Size(144, 36) };
            actions.Controls.AddRange(new Control[] { cancel, yes });
            dialog.Padding = new Padding(20, 18, 20, 8);
            dialog.Controls.Add(body);
            dialog.Controls.Add(actions);
            dialog.AcceptButton = cancel;
            dialog.CancelButton = cancel;
            dialog.ActiveControl = cancel;
            return dialog.ShowDialog(this) == DialogResult.Yes;
        }
    }
}
