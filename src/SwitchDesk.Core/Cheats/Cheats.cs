using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SwitchDesk.Core;

public sealed record CheatEntry(string FileName, string Path, string BuildId, bool Enabled, long Size, int SectionCount)
{
    public string StateText => Enabled ? "启用" : "停用";
    public string Capability => Path.EndsWith(".cheat", StringComparison.OrdinalIgnoreCase) ||
        Path.EndsWith(".cheat.off", StringComparison.OrdinalIgnoreCase) ? "cheats.write.v1" : "cheats.text.v1";
    public bool BelongsTo(string? title) => ContentCatalog.ValidId(title) && PathSafety.IsCheatFile(Path) &&
        Path.Equals($"/atmosphere/contents/{title}/cheats/{FileName}", StringComparison.OrdinalIgnoreCase);
}

public sealed record CheatSection(string Name, string[] CodeLines)
{
    public bool IsMaster { get; init; }
}

/// <summary>
/// Atmosphère 金手指管理。写入标准 .txt 文件，仍可浏览与管理旧 .cheat 文件。
/// 仅操作固定路径形状的文件，Atmosphère 的其他内容依旧保持保护。
/// </summary>
public static class CheatManager
{
    public const long MaximumBytes = 1024 * 1024;
    public const int MaximumOrdinarySections = 127;
    private static readonly Regex Identity = new(@"\b(?<kind>T(?:itle)?ID|B(?:uild)?ID)\s*[:=]\s*(?<id>[a-f0-9]{16})\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private const string CheatRoot = "/atmosphere/contents/";

    public static string CheatPath(string titleId, string buildId, bool enabled = true)
    {
        RequireTitleId(titleId); RequireBuildId(buildId);
        return $"{CheatRoot}{titleId.ToUpperInvariant()}/cheats/{buildId.ToLowerInvariant()}.txt{(enabled ? "" : ".off")}";
    }
    public static void RequireTitleId(string titleId)
    { if (!ContentCatalog.ValidId(titleId)) throw new InvalidDataException("游戏 TitleID 应为 16 位十六进制"); }
    public static void RequireBuildId(string buildId)
    { if (!ContentCatalog.ValidId(buildId)) throw new InvalidDataException("金手指构建 ID 应为 16 位十六进制"); }

    internal static void CheckIdentity(string text, string titleId, string buildId)
    {
        foreach (Match match in Identity.Matches(text))
        {
            var expected = char.ToUpperInvariant(match.Groups["kind"].Value[0]) == 'T' ? titleId : buildId;
            if (!match.Groups["id"].Value.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("金手指内容标注的游戏或构建编号与目标不符");
        }
    }

    internal static CheatSection[] ReadSections(byte[] content, string? titleId = null, string? buildId = null)
    {
        if (content.LongLength is 0 or > MaximumBytes) throw new InvalidDataException("金手指文件大小无效");
        try
        {
            var text = new UTF8Encoding(false, true).GetString(content);
            if (titleId != null && buildId != null) CheckIdentity(text, titleId, buildId);
            return Parse(text);
        }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("金手指文件应为 UTF-8 文本", ex); }
    }

    /// <summary>解析普通 [名称] 与主代码 {名称}；空白不结束小节，接受 BOM 与导入说明注释。</summary>
    public static CheatSection[] Parse(string text, long sizeBudget = MaximumBytes)
    {
        text = text.TrimStart('\uFEFF');
        if (Encoding.UTF8.GetByteCount(text) > sizeBudget) throw new InvalidDataException("金手指文件超过解析预算");
        var sections = new List<CheatSection>();
        string? name = null; var codes = new List<string>(); var master = false;
        foreach (var raw in text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#') || line.StartsWith(';')) continue;
            if ((line.StartsWith('[') && line.EndsWith(']')) || (line.StartsWith('{') && line.EndsWith('}')))
            {
                AppendSection(sections, name, codes, master); codes.Clear();
                master = line[0] == '{';
                name = line[1..^1].Trim();
                if (name.Length == 0 || name.Length > 120 || name.Any(char.IsControl) || name.IndexOfAny(['[', ']', '{', '}']) >= 0) throw new InvalidDataException("金手指小节名称无效");
            }
            else
            {
                var commentAt = line.IndexOfAny(['#', ';']);
                var code = (commentAt >= 0 ? line[..commentAt] : line).Trim();
                if (code.Length == 0) continue;
                if (!IsValidCodeLine(code)) throw new InvalidDataException("金手指代码行无效：" + code[..Math.Min(code.Length, 48)]);
                codes.Add(code);
            }
        }
        AppendSection(sections, name, codes, master);
        if (sections.Count == 0) throw new InvalidDataException("金手指文件没有可识别的小节");
        return [.. sections];
    }
    private static void AppendSection(List<CheatSection> sections, string? name, List<string> codes, bool master)
    {
        if (name != null || codes.Count > 0)
        {
            if (!master && name != null && codes.Count == 0 && Identity.IsMatch(name)) return;
            if (name == null || codes.Count == 0) throw new InvalidDataException("金手指小节缺少名称或代码");
            if (master && sections.Any(s => s.IsMaster)) throw new InvalidDataException("金手指文件只能包含一个主代码小节");
            sections.Add(new(name, [.. codes]) { IsMaster = master });
        }
    }
    /// <summary>检查每行 1 至 4 个 32 位十六进制字；不执行或推断指令效果。</summary>
    private static bool IsValidCodeLine(string line)
    {
        var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return tokens.Length is >= 1 and <= 4 && tokens.All(token => token.Length == 8 && token.All(Uri.IsHexDigit));
    }

    public static async Task<CheatEntry[]> ListAsync(DeviceClient client, string titleId, CancellationToken ct = default)
    {
        RequireTitleId(titleId);
        var directory = $"{CheatRoot}{titleId.ToUpperInvariant()}/cheats";
        var state = await client.QueryAsync<JsonElement>("fs.stat", new { path = directory }, ct);
        if (!state.GetProperty("exists").GetBoolean()) return [];
        if (!state.GetProperty("isDirectory").GetBoolean()) throw new InvalidDataException("金手指路径被文件占用：" + directory);
        var entries = await client.QueryAsync<RemoteEntry[]>("fs.list", new { path = directory }, ct);
        var result = new List<CheatEntry>();
        foreach (var entry in entries.Where(e => !e.IsDirectory && PathSafety.IsCheatFile(directory + "/" + e.Name)))
        {
            result.Add(new(entry.Name, directory + "/" + entry.Name, entry.Name[..16].ToLowerInvariant(), !entry.Name.EndsWith(".off", StringComparison.OrdinalIgnoreCase), entry.Size, 0));
        }
        return [.. result.OrderBy(e => e.BuildId, StringComparer.Ordinal)];
    }

    public static async Task InstallAsync(DeviceClient client, string titleId, string buildId, byte[] content, IProgress<TransferProgress>? progress, CancellationToken ct = default)
    {
        var item = new CheatImport(titleId, buildId, "", true, ReadSections(content, titleId, buildId));
        await item.UploadAsync(client, progress, ct);
    }

    public static async Task SetEnabledAsync(DeviceClient client, string path, bool enable, CancellationToken ct = default)
    {
        if (!PathSafety.IsCheatFile(path)) throw new InvalidDataException("只能切换金手指文件");
        var disabled = path.EndsWith(".off", StringComparison.OrdinalIgnoreCase);
        if (enable == !disabled) return; // 已是目标状态
        var target = enable ? path[..^4] : path + ".off";
        await RequireMissingAsync(client, target, ct);
        await client.CallAsync("fs.rename", new { path, target }, ct);
    }
    public static async Task DeleteAsync(DeviceClient client, string path, CancellationToken ct = default)
    {
        if (!PathSafety.IsCheatFile(path)) throw new InvalidDataException("只能删除金手指文件");
        await client.CallAsync("fs.delete", new { path }, ct);
    }

    internal static byte[] CanonicalText(CheatSection[] sections)
    {
        // dmnt accepts whitespace, [ordinary] and {master} names, and hex words.
        // Input-only BOM/comments must never be copied to its parser unchanged.
        var lines = sections.SelectMany(section => new[] { (section.IsMaster ? "{" : "[") + section.Name + (section.IsMaster ? "}" : "]") }
            .Concat(section.CodeLines.Select(code => string.Join(' ', code.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)))));
        var bytes = System.Text.Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n");
        if (bytes.LongLength > MaximumBytes) throw new InvalidDataException("规范化后的金手指文件超过写入预算");
        return bytes;
    }
    private static async Task RequireMissingAsync(DeviceClient client, string path, CancellationToken ct)
    {
        var state = await client.QueryAsync<JsonElement>("fs.stat", new { path }, ct);
        if (state.GetProperty("exists").GetBoolean()) throw new IOException("已保留主机上的同名文件或目录：" + path);
    }
    internal static async Task UploadAsync(DeviceClient client, string path, byte[] content, string stage, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        if (!PathSafety.IsCheatFile(path)) throw new InvalidDataException("无效的金手指目标");
        var enabled = path.EndsWith(".off", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
        await RequireMissingAsync(client, enabled, ct);
        await RequireMissingAsync(client, enabled + ".off", ct);
        // 设备端不会自动创建父目录：按严格形状补建 /atmosphere/contents/<title>[/cheats]。
        var segments = path.Split('/');
        var titleDirectory = $"/atmosphere/contents/{segments[3]}";
        await EnsureDirectoryAsync(client, titleDirectory, ct);
        await EnsureDirectoryAsync(client, titleDirectory + "/cheats", ct);
        var open = await client.QueryAsync<JsonElement>("fs.write.open", new { path, size = content.Length }, ct);
        var handle = open.GetProperty("handle").GetString()!;
        try
        {
            long offset = 0;
            while (offset < content.Length)
            {
                var count = Math.Min(Wire.ChunkSize, content.Length - offset);
                await client.CallAsync("write.chunk", new { handle, path = "", offset }, ct, upload: content.AsSpan((int)offset, (int)count).ToArray());
                offset += count; progress?.Report(new(offset, content.Length, stage));
            }
            await client.CallAsync("fs.write.commit", new { handle }, ct);
        }
        finally { await Transfers.CloseAsync(client, handle); }
        var read = await client.QueryAsync<JsonElement>("fs.read.open", new { path }, ct);
        var verifyHandle = read.GetProperty("handle").GetString()!;
        try
        {
            if (read.GetProperty("size").GetInt64() != content.Length) throw new IOException("金手指写入后长度不一致：" + path);
            using var copy = new MemoryStream(content.Length);
            await Transfers.ReadToAsync(client, verifyHandle, "", content.Length, copy, null, null, ct);
            if (!copy.GetBuffer().AsSpan(0, content.Length).SequenceEqual(content)) throw new IOException("金手指写入后内容不一致：" + path);
        }
        finally { await Transfers.CloseAsync(client, verifyHandle); }
    }
    private static async Task EnsureDirectoryAsync(DeviceClient client, string path, CancellationToken ct)
    {
        PathSafety.DemandWritable(path, allowCheatFiles: true);
        var entry = await client.QueryAsync<JsonElement>("fs.stat", new { path }, ct);
        if (entry.GetProperty("exists").GetBoolean())
        {
            if (!entry.GetProperty("isDirectory").GetBoolean()) throw new IOException("目标名称已被文件使用：" + path);
            return;
        }
        await client.CallAsync("fs.mkdir", new { path }, ct);
    }
}
