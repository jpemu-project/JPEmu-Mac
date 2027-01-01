// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using JPEmuRenamer.Models;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Emulation;

/// <summary>
/// プレイ設定の3つの層（全体・機種・ゲーム）と、その保存方法をまとめたもの。
/// 設定画面とプレイ画面が同じものを参照し、変更はその場で保存・反映する。
/// </summary>
public sealed class PlayContext
{
    public PlayContext(AppSettings app, SystemConfig? system, string? gameKey, string? gameTitle, Action saveApp)
    {
        App = app;
        System = system;
        GameKey = gameKey;
        GameTitle = gameTitle;
        SaveApp = saveApp;
        Game = gameKey != null ? SharedGame(gameKey) : null;
    }

    // いま使っているゲームごとの設定。遊ぶ画面とメイン画面の両方で同じゲームの設定を変えても、
    // 片方の古い中身で上書きして消えないように、同じゲームなら同じものを渡す
    private static readonly Dictionary<string, WeakReference<GameOverrides>> Games = new(StringComparer.OrdinalIgnoreCase);

    private static GameOverrides SharedGame(string gameKey)
    {
        var id = Storage.DataDir + "|" + gameKey;
        var fresh = Storage.LoadGame(gameKey);
        lock (Games)
        {
            var live = Games.TryGetValue(id, out var w) && w.TryGetTarget(out var g) ? g : null;
            // 読めなかったものは配らない（次に開いたときに読み直す）
            if (fresh.LoadFailed) return live ?? fresh;
            if (live == null)
            {
                foreach (var old in Games.Where(kv => !kv.Value.TryGetTarget(out _)).Select(kv => kv.Key).ToList()) Games.Remove(old);
                Games[id] = new(fresh);
                return fresh;
            }
            // 変えたらすぐ保存するので、ふつうは同じ中身。ファイルのほうが変わっていたら（同期や復元など）、そちらに合わせる
            if (!Storage.SameGame(live, fresh))
            {
                live.Play = fresh.Play;
                live.Cheats = fresh.Cheats;
            }
            return live;
        }
    }

    public AppSettings App { get; }
    /// <summary>機種（保存されている設定そのもの。複製ではない）</summary>
    public SystemConfig? System { get; }
    public string? GameKey { get; }
    public string? GameTitle { get; }
    public GameOverrides? Game { get; }
    private Action SaveApp { get; }

    public string CoreName => System != null ? CoreCatalog.CoreNameFor(System) : "";

    /// <summary>"Global" / "System" / "Game" の層</summary>
    public PlaySettings Layer(string scope) => scope switch
    {
        "Game" when Game != null => Game.Play,
        "System" when System != null => System.Play,
        _ => App.Play
    };

    /// <summary>指定した層より下の層だけを重ねた値（上書きしていないときに表示する値）</summary>
    public PlaySettings Inherited(string scope) => scope switch
    {
        "Game" => PlaySettings.Resolve(App.Play, System?.Play),
        "System" => PlaySettings.Resolve(App.Play),
        _ => PlaySettings.Defaults()
    };

    public PlaySettings Resolve() => PlaySettings.Resolve(App.Play, System?.Play, Game?.Play);

    public string BiosDir => BiosCatalog.DirOf(App);

    public void Save()
    {
        SaveApp();
        if (GameKey == null || Game == null) return;
        // 読めなかったゲームの設定は、上書きしないように保存しない。変えた内容が残らないことは知らせる
        if (Game.LoadFailed && !Game.IsEmpty && !warned)
        {
            warned = true;
            Warn(Loc.T("GameSettingsLocked"));
        }
        Storage.SaveGame(GameKey, Game);
    }

    private bool warned;
    /// <summary>保存できないことを知らせる方法</summary>
    public Action<string> Warn { get; set; } = m =>
        Ui.MessageBox.Show(m, "JPEmu Renamer", Ui.MessageBoxButton.OK, Ui.MessageBoxImage.Warning);
}
