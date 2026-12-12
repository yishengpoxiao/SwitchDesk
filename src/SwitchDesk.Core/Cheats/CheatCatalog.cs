using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace SwitchDesk.Core;

/// <summary>The community version map is a hint, never a measurement of the console's executable.</summary>
public static class CheatCatalog
{
    public const string Source = "HamletDuFromage/switch-cheats-db";
    private const int MaxResponse = 12 * 1024 * 1024;

    public static async Task<CheatPlan> FindAsync(HttpClient http, string titleId, uint? version, string? buildId, CancellationToken ct)
    {
        CheatManager.RequireTitleId(titleId);
        titleId = titleId.ToUpperInvariant();
        if (buildId != null) CheatManager.RequireBuildId(buildId);
        var summary = "未找到当前版本映射，仅供预览。请在游戏详情填写实际 Build ID 后重查。";
        if (buildId != null) summary = "按手动指定的 Build ID 筛选 · " + buildId.ToUpperInvariant();
        else if (version != null)
        {
            try
            {
                using var map = await FetchAsync(http, "versions.json", ct);
                if (map != null && map.RootElement.TryGetProperty(titleId, out var versions) &&
                    versions.ValueKind == JsonValueKind.Object &&
                    versions.TryGetProperty(version.Value.ToString(CultureInfo.InvariantCulture), out var id) &&
                    id.ValueKind == JsonValueKind.String && ContentCatalog.ValidId(id.GetString()))
                {
                    buildId = id.GetString();
                    summary = $"社区版本表推测 v{version} 对应 {buildId}。请核对实际 Build ID。";
                }
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidDataException)
            { summary = "版本表暂不可用，仅供预览。请在游戏详情填写实际 Build ID 后重查。"; }
        }
        using var data = await FetchAsync(http, $"cheats/{titleId}.json", ct);
        if (data == null) return new([], [], $"社区库暂无游戏 {titleId} 的金手指。可改用本地导入。");
        var files = new List<CheatImport>();
        var skipped = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in data.RootElement.EnumerateObject())
        {
            ct.ThrowIfCancellationRequested();
            // Per-game files also contain a separate collection of credit/readme files.
            if (item.NameEquals("attribution")) continue;
            if (!ContentCatalog.ValidId(item.Name) || !seen.Add(item.Name) || seen.Count > 256)
                throw new InvalidDataException("社区库的构建编号无效、重复或数量过多");
            if (buildId != null && !item.Name.Equals(buildId, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var sections = ReadBuild(item.Value, titleId, item.Name, ct);
                files.Add(new(titleId, item.Name, Source, false, sections, previewOnly: buildId == null));
            }
            catch (InvalidDataException ex) { skipped.Add(item.Name + " · " + ex.Message); }
        }
        if (files.Count == 0 && skipped.Count == 0)
            summary += " 该版本没有可导入的记录。";
        return new(files.ToArray(), skipped.ToArray(), summary);
    }

    private static CheatSection[] ReadBuild(JsonElement value, string titleId, string buildId, CancellationToken ct)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("不是已知的金手指格式");
        var text = new StringBuilder();
        foreach (var section in value.EnumerateObject())
        {
            ct.ThrowIfCancellationRequested();
            if (section.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("金手指小节缺少文本");
            var body = section.Value.GetString()!.Trim();
            CheatManager.CheckIdentity(body, titleId, buildId);
            // The database includes standalone game/version labels as empty blocks.
            if (body.Length == 0 || (body.StartsWith('[') && body.EndsWith(']') && !body.Contains('\n') && !body.Contains('\r'))) continue;
            if (text.Length + body.Length + 1 > CheatManager.MaximumBytes) throw new InvalidDataException("该构建的文本超过 1 MiB");
            text.Append(body).Append('\n');
        }
        return CheatManager.Parse(text.ToString());
    }

    private static async Task<JsonDocument?> FetchAsync(HttpClient http, string path, CancellationToken ct)
    {
        var uri = new Uri($"https://raw.githubusercontent.com/{Source}/master/{path}");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("SwitchDesk/0.3");
        request.Headers.AcceptEncoding.ParseAdd("identity");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            ResourceIndex.DemandResponse(response, uri);
            var length = response.Content.Headers.ContentLength;
            if (length > MaxResponse) throw new InvalidDataException("社区库响应超过 12 MiB");
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var bounded = new LimitReadStream(input, MaxResponse);
            var doc = await JsonDocument.ParseAsync(bounded, new() { MaxDepth = 6 }, timeout.Token);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || (length != null && bounded.Position != length))
            {
                doc.Dispose();
                throw new InvalidDataException("社区库响应格式错误或传输不完整");
            }
            return doc;
        }
        catch (JsonException ex) { throw new InvalidDataException("社区库返回的数据不是有效的 JSON", ex); }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new IOException("查询社区库超时，请重试或使用本地导入", ex); }
        catch (HttpRequestException ex) { throw new IOException("暂时无法连接 GitHub 社区库，请重试或使用本地导入", ex); }
    }
}
