using System.IO;

namespace PhoneMouse.Desktop;

internal sealed record UpdateEntry(Version Version, string Title, string Notes, bool IsNew = false);

internal static class UpdateHistory
{
    private static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneMouse");
    private static string PendingUpdatePath => Path.Combine(DirectoryPath, "pending-update-version.txt");
    private static string SeenVersionsPath => Path.Combine(DirectoryPath, "seen-update-versions.txt");

    internal static IReadOnlyList<UpdateEntry> Bundled { get; } =
    [
        new(new(1, 1, 1), "1.1.1",
            "• Windows版の起動演出を追加。中央のネズミ型アイコンが扇形に揺れ、スマホ画面の隙間へズームしてQR画面に切り替わります。\n" +
            "• スマホ画面上部のボタンを長押しして並べ替えできます。編集中も横にスワイプでき、完了で保存、キャンセルで前回の配置に戻し、リセットで初期配置に戻せます。\n" +
            "• スマホのブラウザとホーム画面用のアイコンを、Windows版と同じ白いネズミ型に統一しました。\n" +
            "• 接続履歴で、接続した時刻と切断・一時中断した時刻をセットで確認できます。"),
        new(new(1, 1, 0), "1.1", "• ホーム画面に接続履歴を追加。接続・一時中断・切断の時刻と理由を新しい順に確認できます。履歴カード右上のボタンから、広がるアニメーションで全体表示できます。履歴はPC内に最大100件保存され、アプリを更新しても残ります。\n• 接続後にPCからスマホ操作を一時停止・再開したり、切断してQRコードを発行し直したりできます。接続状況とWi-Fiの通信状態も表示します。\n• 更新後はメニューの赤い印とNEWでお知らせします。未確認の更新内容は赤枠で表示し、項目をクリックすると確認済みになります。\n• 時計横の通知領域メニューから設定を直接開けます。\n• アプリ・タスクバー・通知領域のアイコンを白縁付きのネズミに統一。通知領域のアイコンはWindowsの配色に合わせて切り替わります。\n• 接続解除やQR更新などのWindows通知にもアプリアイコンを表示します。"),
        new(new(1, 0, 7), "1.0.7", "• スマホ画面上部のボタン列を左にスワイプし、「写真を送る」を押します。写真を選んで「送信」を押します。受け取った写真を見るには、PCでエクスプローラーを開き、左側の「ダウンロード」をクリックします。その中にある「Phone-Mouse」フォルダーを開くと、写真が見つかります。\n• スマホからPCのカーソル位置に目印を表示。\n• PCのメニューに「更新内容」を追加。更新後の初回起動と、更新前の確認にも対応。\n• PCの各ページの右上に「ホームへ」を追加。\n• Wi-Fiマークに切断時の赤い斜線を追加し、接続中は通信状態に応じて線を減らす。\n• 右上の×で閉じると通知領域に隠れる動作に統一。"),
        new(new(1, 0, 6), "1.0.6", "• 通知領域からの終了処理に時間制限を追加。\n• 「×で完全に終了」設定を追加。"),
        new(new(1, 0, 5), "1.0.5", "• 感度を0.05〜8.00、0.01刻みで調整。\n• 全体の感度と、横・縦の個別調整を切り替え。\n• Phone-Mouse独自のカーソル加速を追加。"),
        new(new(1, 0, 4), "1.0.4", "• スマホの下の帯で、左スワイプはブラウザーの「戻る」、右スワイプは「進む」。\n• 点灯ボタンを削除。消灯後はパッドをなぞると画面を復帰できる。"),
        new(new(1, 0, 3), "1.0.3", "• スマホ上部の操作ボタン列を横スワイプに対応。\n• PCのロック、画面の消灯・点灯、横スクロールの試験機能を追加。\n• 点灯とブラウザーの横スクロールには動作しない環境があった。"),
        new(new(1, 0, 2), "1.0.2", "• 1.0.1からのアプリ内更新と、更新後の自動再起動を確認。"),
        new(new(1, 0, 1), "1.0.1", "• アプリ内更新と、QRコードの下のバージョン表示を追加。\n• Windows版の画面とアイコンを刷新し、ライト・ダークテーマ、自動起動、不具合報告を整備。\n• QRコードの接続案内、再接続、複数タブの扱い、切断時の表示を改善。\n• 単発タップの待ち時間をなくし、カーソル操作と長押しドラッグを改善。\n• 全選択・コピーを追加し、文字入力後にパッドへ戻りやすくした。"),
        new(new(1, 0, 0, 1), "1.0.0.1（初期公開版）", "• PC画面をウィンドウサイズに合わせて表示。\n• ブラウザーの「戻る・進む」を改善。"),
        new(new(1, 0, 0), "1.0.0", "• 初回公開。QRコードでスマホを接続し、タッチパッド、クリック、スクロール、文字入力でPCを操作。")
    ];

    internal static bool RecordLaunch(Version current)
    {
        var path = Path.Combine(DirectoryPath, "last-started-version.txt");
        Version? previousVersion = null;
        var updating = string.Equals(Environment.GetEnvironmentVariable("PHONEMOUSE_UPDATE_TARGET"),
            Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(path) && Version.TryParse(File.ReadAllText(path), out var previous))
            {
                if (current <= previous) return false;
                updating = true;
                previousVersion = previous;
            }
            Directory.CreateDirectory(DirectoryPath);
            if (updating)
                File.WriteAllText(PendingUpdatePath, (previousVersion ?? new Version(0, 0, 0)).ToString(3));
            File.WriteAllText(path, current.ToString(3));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Phone-Mouse update history: {0}", ex);
        }
        return updating;
    }

    internal static bool HasPendingUpdate()
    {
        try { return File.Exists(PendingUpdatePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static Version? ReadPendingUpdateFrom()
    {
        try { return Version.TryParse(File.ReadAllText(PendingUpdatePath), out var version) ? version : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static void MarkUpdateSeen()
    {
        try
        {
            if (File.Exists(PendingUpdatePath)) File.Delete(PendingUpdatePath);
            if (File.Exists(SeenVersionsPath)) File.Delete(SeenVersionsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Phone-Mouse update badge: {0}", ex);
        }
    }

    internal static HashSet<Version> ReadSeenVersions()
    {
        try
        {
            return File.Exists(SeenVersionsPath)
                ? File.ReadAllLines(SeenVersionsPath).Select(line => Version.TryParse(line, out var version) ? version : null)
                    .Where(version => version is not null).Select(version => version!).ToHashSet()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Phone-Mouse seen updates: {0}", ex);
            return [];
        }
    }

    internal static void MarkVersionSeen(Version version, IEnumerable<Version> seenVersions)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllLines(SeenVersionsPath, seenVersions.Append(version).Distinct().Select(item => item.ToString()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Phone-Mouse seen update: {0}", ex);
        }
    }

    internal static void SaveNotes(Version version, string notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return;
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(NotesPath(version), notes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Phone-Mouse update notes: {0}", ex);
        }
    }

    internal static string ReadNotes(Version version)
    {
        try
        {
            var path = NotesPath(version);
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private static string NotesPath(Version version) => Path.Combine(DirectoryPath, $"update-notes-{version.ToString(3)}.txt");
}
