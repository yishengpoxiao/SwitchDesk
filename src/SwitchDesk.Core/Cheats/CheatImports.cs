namespace SwitchDesk.Core;

/// <summary>Keep exactly the bytes reviewed by the user. Never reopen a source file after confirmation.</summary>
public sealed class CheatImport
{
    private readonly byte[] content;
    public string TitleId { get; }
    public string BuildId { get; }
    public string Source { get; }
    public bool Enabled { get; }
    internal bool PreviewOnly { get; }
    public string Path => CheatManager.CheatPath(TitleId, BuildId, Enabled);
    public IReadOnlyList<string> Sections { get; }
    public int MasterIndex { get; }
    public int OrdinaryCount => Sections.Count - (MasterIndex < 0 ? 0 : 1);

    internal CheatImport(string titleId, string buildId, string source, bool enabled, CheatSection[] sections, bool previewOnly = false)
    {
        CheatManager.RequireTitleId(titleId);
        CheatManager.RequireBuildId(buildId);
        TitleId = titleId.ToUpperInvariant();
        BuildId = buildId.ToUpperInvariant();
        Source = source;
        Enabled = enabled;
        PreviewOnly = previewOnly;
        Sections = sections.Select(s => (s.IsMaster ? "主代码 · " : "") + s.Name).ToArray();
        MasterIndex = Array.FindIndex(sections, s => s.IsMaster);
        // dmnt reserves one entry for the master and stores up to 0x100 words per entry.
        if (sections.Any(s => s.CodeLines.Sum(line => line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Length) > 256))
            throw new InvalidDataException("单个金手指小节超过 256 个指令字，请检查来源文件");
        content = CheatManager.CanonicalText(sections);
    }

    public CheatImport SelectSections(IReadOnlyList<bool> selected)
    {
        if (selected.Count != Sections.Count || !selected.Any(v => v)) throw new InvalidDataException("请选择金手指小节");
        var sections = CheatManager.ReadSections(content).Where((s, i) => s.IsMaster || selected[i]).ToArray();
        return new(TitleId, BuildId, Source, Enabled, sections, PreviewOnly);
    }

    internal void ValidateForUpload()
    {
        if (PreviewOnly) throw new InvalidDataException("版本未经核对，仅可预览");
        if (OrdinaryCount > CheatManager.MaximumOrdinarySections) throw new InvalidDataException("每份文件最多保留 127 个普通小节");
    }

    internal Task UploadAsync(DeviceClient client, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        ValidateForUpload();
        return CheatManager.UploadAsync(client, Path, content, "导入金手指 · " + BuildId, progress, ct);
    }
}

public sealed record CheatPlan(CheatImport[] Files, string[] Skipped, string Summary)
{
    public bool PreviewOnly => Files.Any(f => f.PreviewOnly);
}

public static class CheatImports
{
    private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
    private const int MaxEntries = 50000;
    private const int MaxFiles = 256;
    private const long MaxBytes = 16 * 1024 * 1024;

    public static uint? ContentVersion(GameTitle? game) =>
        game != null && game.Components.Any(c => c.Kind == "Base" && IgnoreCase.Equals(c.TitleId, game.TitleId))
            ? game.Components.Where(c => c.Kind is "Base" or "Update").Max(c => c.Version)
            : null;

    public static async Task<CheatPlan> FromDownloadAsync(ResourceDownload download, CancellationToken ct)
    {
        var entry = download.Entry;
        if (entry.Kind != ResourceKind.Cheat || !ContentCatalog.ValidId(entry.TitleId) || !ContentCatalog.ValidId(entry.BuildId))
            throw new InvalidDataException("金手指需要明确的 TitleID 与 BuildID");
        var fileBuild = Path.GetFileNameWithoutExtension(entry.FileName);
        if (ContentCatalog.ValidId(fileBuild) && !IgnoreCase.Equals(fileBuild, entry.BuildId))
            throw new InvalidDataException("金手指文件名中的 BuildID 与目标构建不一致");
        var bytes = await ResourceDownloads.ReadVerifiedAsync(download, ct);
        var item = new CheatImport(entry.TitleId!, entry.BuildId!, entry.FileName, false,
            CheatManager.ReadSections(bytes, entry.TitleId, entry.BuildId));
        var verification = download.ExpectedVerified ? "下载时已匹配来源摘要" : "来源未提供预期摘要，仅核对了下载后的文件";
        return new([item], [], $"{entry.Name} · {verification}。请核对 Build ID，导入后默认停用。");
    }

    public static async Task<CheatPlan> ScanAsync(string[] inputs, string selectedTitle, IEnumerable<string> knownTitles,
        string? buildId = null, CancellationToken ct = default)
    {
        CheatManager.RequireTitleId(selectedTitle);
        if (buildId != null) CheatManager.RequireBuildId(buildId);
        var known = knownTitles.ToHashSet(IgnoreCase);
        var files = new List<CheatImport>();
        var skipped = new List<string>();
        long total = 0;
        int visited = 0, ignored = 0;
        foreach (var input in inputs)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(input);
            var attributes = File.GetAttributes(full);
            if (attributes.HasFlag(FileAttributes.ReparsePoint)) { skipped.Add(Path.GetFileName(full) + " · 跳过链接"); continue; }
            var folder = attributes.HasFlag(FileAttributes.Directory);
            var paths = folder ? Directory.EnumerateFileSystemEntries(full, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true, MaxRecursionDepth = 12, AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false
            }) : new[] { full };
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                if (++visited > MaxEntries) throw new InvalidDataException("目录条目过多，请选择更小的金手指文件夹");
                var name = folder ? Path.GetRelativePath(full, path) : Path.GetFileName(path);
                var file = new FileInfo(path);
                if ((file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) continue;
                var enabled = !file.Name.EndsWith(".off", StringComparison.OrdinalIgnoreCase);
                var original = enabled ? file.Name : file.Name[..^4];
                var ext = Path.GetExtension(original);
                if (!IgnoreCase.Equals(ext, ".txt") && !IgnoreCase.Equals(ext, ".cheat")) { ignored++; continue; }
                var id = Path.GetFileNameWithoutExtension(original);
                if (!ContentCatalog.ValidId(id))
                {
                    if (!folder && inputs.Length == 1 && buildId != null && !IgnoreCase.Equals(id, "toggles")) id = buildId;
                    else { skipped.Add(name + " · 缺少 16 位 Build ID"); continue; }
                }
                var title = ResolveTitle(file.Directory!, folder ? full : null, selectedTitle);
                if (title == null || !known.Contains(title)) { skipped.Add(name + " · 未识别目录或游戏不在主机清单中"); continue; }
                if (buildId != null && (!IgnoreCase.Equals(title, selectedTitle) || !IgnoreCase.Equals(id, buildId)))
                { skipped.Add(name + " · 与指定的游戏或 Build ID 不符"); continue; }
                if (file.Length is 0 or > CheatManager.MaximumBytes) { skipped.Add(name + " · 空文件或超过 1 MiB"); continue; }
                await using var stream = file.OpenRead();
                var size = stream.Length;
                if (size is 0 or > CheatManager.MaximumBytes) throw new InvalidDataException("扫描期间文件大小变化，请重试");
                if ((total += size) > MaxBytes || files.Count >= MaxFiles)
                    throw new InvalidDataException("单批最多 256 份、16 MiB，请分批导入");
                var bytes = new byte[size];
                await stream.ReadExactlyAsync(bytes, ct);
                try { files.Add(new(title, id, name, enabled, CheatManager.ReadSections(bytes, title, id))); }
                catch (InvalidDataException ex) { skipped.Add(name + " · " + ex.Message); }
            }
        }

        var unique = new List<CheatImport>();
        foreach (var group in files.GroupBy(f => (f.TitleId, f.BuildId)))
        {
            if (group.Count() == 1) unique.Add(group.First());
            else skipped.Add($"{group.Key.TitleId} / {group.Key.BuildId} · {group.Count()} 份指向同一构建，已全部跳过");
        }
        return new([.. unique], [.. skipped], $"本地扫描 · 已忽略 {ignored} 个其他文件。请核对游戏与 Build ID，.off 文件会保持停用。");
    }

    // Recognize <title>/cheats/<build>, <title>/<build> and a flat selection.
    // Never assign an unknown nested package to the currently highlighted game.
    private static string? ResolveTitle(DirectoryInfo directory, string? root, string selected)
    {
        var cheats = IgnoreCase.Equals(directory.Name, "cheats");
        var owner = cheats ? directory.Parent : directory;
        if (owner == null) return null;
        if (ContentCatalog.ValidId(owner.Name)) return owner.Name;
        var labels = owner.Name.Split(['[', ']', '(', ')', ' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Where(ContentCatalog.ValidId).Distinct(IgnoreCase).ToArray();
        if (labels.Length != 0) return labels.Length == 1 ? labels[0] : null;
        if (owner.Parent != null && ContentCatalog.ValidId(owner.Parent.Name)) return null;
        if ((owner.Name.Length is >= 14 and <= 18 && owner.Name.Count(Uri.IsHexDigit) >= 14) ||
            IgnoreCase.Equals(owner.Parent?.Name, "contents") ||
            IgnoreCase.Equals(owner.Parent?.Name, "titles") || IgnoreCase.Equals(owner.Name, "contents") ||
            IgnoreCase.Equals(owner.Name, "titles")) return null;
        if (root == null || IgnoreCase.Equals(directory.FullName, Path.TrimEndingDirectorySeparator(root)) ||
            IgnoreCase.Equals(owner.FullName, Path.TrimEndingDirectorySeparator(root))) return selected;
        return null;
    }

    public static async Task<CheatPlan> ExcludeExistingAsync(DeviceClient client, CheatPlan plan, CancellationToken ct)
    {
        var skipped = plan.Skipped.ToList();
        var remaining = new List<CheatImport>();
        foreach (var group in plan.Files.GroupBy(f => f.TitleId))
        {
            var existing = await CheatManager.ListAsync(client, group.Key, ct);
            foreach (var file in group)
            {
                if (existing.Any(e => IgnoreCase.Equals(e.BuildId, file.BuildId))) skipped.Add(file.Path + " · SD 卡已有该构建，保留原文件");
                else remaining.Add(file);
            }
        }
        return plan with { Files = [.. remaining], Skipped = [.. skipped] };
    }

    public static async Task<int> ApplyAsync(DeviceClient client, DeviceInfo expected, GameTitle[] reviewedGames,
        CheatImport[] files, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        if (files.Length == 0 || files.DistinctBy(f => (f.TitleId, f.BuildId)).Count() != files.Length)
            throw new InvalidDataException("没有选中文件或存在重复目标");
        foreach (var file in files) file.ValidateForUpload();
        var device = await client.QueryAsync<DeviceInfo>("device.info", ct: ct);
        if (!device.ApplicationMode || !device.Capabilities.Contains("cheats.text.v1") ||
            device.DeviceId != expected.DeviceId || device.Environment != expected.Environment)
            throw new IOException("主机、环境或金手指写入能力已变化，请重新连接并确认");
        var current = await client.QueryAsync<GameTitle[]>("titles.list", ct: ct);
        foreach (var title in files.Select(f => f.TitleId).Distinct())
        {
            var game = reviewedGames.SingleOrDefault(g => IgnoreCase.Equals(g.TitleId, title));
            var live = current.SingleOrDefault(g => IgnoreCase.Equals(g.TitleId, title));
            if (ContentVersion(game) is not { } version || ContentVersion(live) != version)
                throw new IOException($"游戏 {title} 的本体或更新版本发生变化，请刷新后重新确认");
        }
        var checkedPlan = await ExcludeExistingAsync(client, new(files, [], ""), ct);
        if (checkedPlan.Skipped.Length != 0) throw new IOException(checkedPlan.Skipped[0]);
        var completed = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try { await file.UploadAsync(client, progress, ct); completed++; }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            { throw new IOException($"已复核 {completed}/{files.Length} 份，当前文件请刷新检查 · {file.Path} · {ex.Message}", ex); }
        }
        return completed;
    }
}
