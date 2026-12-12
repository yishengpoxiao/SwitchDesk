using System.IO;
using System.Net.Http;
using System.Windows;
using Microsoft.Win32;
using SwitchDesk.Core;

namespace SwitchDesk.App;

public partial class MainWindow
{
    private async Task RefreshCheatsAsync(string titleId, CancellationToken ct)
    {
        var (peer, _) = RequireDevice("files");
        var entries = await CheatManager.ListAsync(peer, titleId, ct);
        await Dispatcher.InvokeAsync(() =>
        {
            if (client != peer) return;
            if (vm.Library.Selected?.TitleId?.Equals(titleId, StringComparison.OrdinalIgnoreCase) != true)
            {
                if (DetailsTabs.SelectedIndex == 3 && vm.Library.Selected?.TitleId != null) _ = Guard(CheatRefreshAsync);
                return;
            }
            vm.Cheats.Clear();
            foreach (var entry in entries) vm.Cheats.Add(entry);
        });
    }

    private async Task CheatRefreshAsync()
    {
        var titleId = vm.Library.Selected?.TitleId ?? throw new IOException("请选择已读取的主机游戏");
        await RunJob("读取金手指", async (_, ct) => { await RefreshCheatsAsync(titleId, ct); return true; });
    }

    private async Task PickCheatFilesAsync()
    {
        var picker = new OpenFileDialog { Title = "选择金手指文件", Multiselect = true, Filter = "金手指|*.txt;*.cheat;*.txt.off;*.cheat.off" };
        if (picker.ShowDialog(this) == true) await ReviewCheatsAsync(picker.FileNames);
    }

    private async Task PickCheatFolderAsync()
    {
        var picker = new OpenFolderDialog { Title = "选择金手指目录或包含多个游戏的合集" };
        if (picker.ShowDialog(this) == true) await ReviewCheatsAsync([picker.FolderName]);
    }

    private async void OnCheatDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && vm.Commands["CheatFiles"].CanExecute(null))
            await Guard(() => ReviewCheatsAsync(paths));
    }

    private async Task ReviewCheatsAsync(string[]? paths)
    {
        var title = vm.Library.Selected?.TitleId ?? throw new IOException("请选择已识别的游戏");
        var version = CheatImports.ContentVersion(vm.Library.Selected.Console);
        var build = string.IsNullOrWhiteSpace(CheatBuild.Text) ? null : CheatBuild.Text.Trim();
        if (build != null) CheatManager.RequireBuildId(build);
        var games = titles;
        var identity = device;
        var connection = client;
        var writable = vm.Online && !ManagementPaused && connection?.IsBroken == false && identity?.ApplicationMode == true &&
            identity.Capabilities.Contains("cheats.text.v1") && version.HasValue;
        var online = paths == null;
        var plan = await RunJob(online ? "查找社区金手指" : "扫描本地金手指", async (_, ct) =>
        {
            if (paths == null)
            {
                using var http = new HttpClient(new SocketsHttpHandler
                {
                    AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10)
                });
                return await CheatCatalog.FindAsync(http, title, version, build, ct);
            }
            var known = games.Where(g => CheatImports.ContentVersion(g).HasValue).Select(g => g.TitleId).Append(title);
            return await CheatImports.ScanAsync(paths, title, known, build, ct);
        });
        if (vm.Library.Selected?.TitleId != title || CheatImports.ContentVersion(vm.Library.Selected.Console) != version)
            throw new IOException("已切换游戏或版本，请重新查找");
        await ConfirmCheatsAsync(plan, games, title, writable ? identity : null, connection, online ? CheatCatalog.Source : null);
    }

    private async Task ConfirmCheatsAsync(CheatPlan plan, GameTitle[] games, string title, DeviceInfo? identity,
        DeviceClient? connection, string? source)
    {
        var writable = identity != null && connection != null && !plan.PreviewOnly;
        if (writable)
        {
            if (client != connection) throw new IOException("主机连接已变化，请重新确认");
            plan = await RunJob("检查 SD 卡金手指", (_, ct) => CheatImports.ExcludeExistingAsync(connection!, plan, ct));
            if (client != connection) throw new IOException("主机连接已变化，请重新确认");
        }
        var review = new CheatReviewWindow(plan, games, title, identity, source) { Owner = this };
        if (review.ShowDialog() != true || !writable) return;
        var selected = review.SelectedFiles;
        var installed = await RunJob("导入金手指", async (job, ct) =>
        {
            var (peer, _) = RequireDevice("cheats.text.v1");
            if (peer != connection) throw new IOException("主机已重新连接，请重新确认");
            var count = await CheatImports.ApplyAsync(peer, identity!, games, selected, Progress(job), ct);
            if (vm.Library.Selected?.TitleId is { } selectedTitle && selected.Any(file =>
                file.TitleId.Equals(selectedTitle, StringComparison.OrdinalIgnoreCase)))
                await RefreshCheatsAsync(selectedTitle, ct);
            return count;
        });
        vm.Notify($"已导入并复核 {installed} 份金手指" + (selected.All(f => !f.Enabled) ? " · 当前停用，核对后可启用" : ""));
    }

    private Task CheatToggleAsync() => ChangeCheatAsync(false);
    private Task CheatDeleteAsync() => ChangeCheatAsync(true);

    private async Task ChangeCheatAsync(bool delete)
    {
        var entry = CheatsList.SelectedItem as CheatEntry ?? throw new IOException("请选择金手指文件");
        var titleId = vm.Library.Selected?.TitleId ?? throw new IOException("请选择已读取的主机游戏");
        if (!entry.BelongsTo(titleId)) throw new IOException("所选金手指与游戏不符，请刷新列表");
        var (connection, identity) = RequireDevice(entry.Capability);
        if (delete && !Dialogs.Confirm(this, "删除金手指", "将删除 " + entry.Path, "删除")) return;
        var action = delete ? "删除" : entry.Enabled ? "停用" : "启用";
        await RunJob(action + "金手指", async (_, ct) =>
        {
            var (peer, current) = RequireDevice(entry.Capability);
            if (peer != connection || !current.ApplicationMode || current.DeviceId != identity.DeviceId || current.Environment != identity.Environment)
                throw new IOException("主机连接或环境已变化");
            if (delete) await CheatManager.DeleteAsync(peer, entry.Path, ct);
            else await CheatManager.SetEnabledAsync(peer, entry.Path, !entry.Enabled, ct);
            await RefreshCheatsAsync(titleId, ct);
            return true;
        });
        vm.Notify("金手指已" + action);
    }
}
