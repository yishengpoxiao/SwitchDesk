using System.Security.Cryptography;
using System.Text.Json;

namespace SwitchDesk.Core;

public static class Transfers
{
    public static async Task UploadTreeAsync(DeviceClient client, string local, string remote,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        PathSafety.DemandWritable(remote);
        if (!Directory.Exists(local)) { await UploadAsync(client, local, remote, progress, ct); return; }
        async Task EnsureDirectory(string path)
        {
            PathSafety.DemandWritable(path);
            var entry = await client.QueryAsync<JsonElement>("fs.stat", new { path }, ct);
            if (entry.GetProperty("exists").GetBoolean()) { if (!entry.GetProperty("isDirectory").GetBoolean()) throw new IOException("目标名称已被文件使用：" + path); }
            else await client.CallAsync("fs.mkdir", new { path }, ct);
        }
        await EnsureDirectory(remote);
        foreach (var entry in Directory.EnumerateFileSystemEntries(local, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
        {
            ct.ThrowIfCancellationRequested(); var relative = PathSafety.Relative(Path.GetRelativePath(local, entry).Replace(Path.DirectorySeparatorChar, '/'));
            var target = remote.TrimEnd('/') + '/' + relative;
            if (Directory.Exists(entry)) await EnsureDirectory(target); else await UploadAsync(client, entry, target, progress, ct);
        }
    }
    public static async Task DownloadTreeAsync(DeviceClient client, string remote, string local,
        IProgress<TransferProgress>? progress, CancellationToken ct, int depth = 0)
    {
        remote = PathSafety.Remote(remote);
        var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(local));
        if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("目标名称已存在：" + local);
        var stage = Path.Combine(Path.GetDirectoryName(destination)!, ".switchdesk-" + Guid.NewGuid().ToString("N") + ".partial");
        Directory.CreateDirectory(stage);
        try
        {
            await DownloadDirectoryContentsAsync(client, remote, stage, progress, ct, depth);
            ct.ThrowIfCancellationRequested();
            Directory.Move(stage, destination);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); }
    }

    private static async Task DownloadDirectoryContentsAsync(DeviceClient client, string remote, string local,
        IProgress<TransferProgress>? progress, CancellationToken ct, int depth)
    {
        if (depth > 64) throw new IOException("目录层级过深");
        var entries = await client.QueryAsync<RemoteEntry[]>("fs.list", new { path = remote }, ct);
        foreach (var item in entries)
        {
            ct.ThrowIfCancellationRequested(); PathSafety.Relative(item.Name);
            if (item.Name.Contains('/')) throw new InvalidDataException("主机返回了无效文件名");
            var expected = remote.TrimEnd('/') + '/' + item.Name;
            if (item.Path != expected) throw new InvalidDataException("主机返回了目录之外的文件");
            var destination = PathSafety.Child(local, item.Name);
            if (item.IsDirectory)
            {
                if (Directory.Exists(destination)) throw new InvalidDataException("主机返回了重复目录：" + item.Name);
                Directory.CreateDirectory(destination);
                await DownloadDirectoryContentsAsync(client, item.Path, destination, progress, ct, depth + 1);
            }
            else await DownloadAsync(client, item.Path, destination, progress, ct);
        }
    }
    public static async Task ReadToAsync(DeviceClient client, string handle, string path, long size, Stream target,
        IncrementalHash? hash, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        if (size < 0) throw new InvalidDataException("无效的文件大小");
        long offset = 0;
        while (offset < size)
        {
            var count = (int)Math.Min(Wire.ChunkSize, size - offset);
            var reply = await client.CallAsync("read.chunk", new { handle, path, offset, length = count }, ct);
            var bytes = reply.Binary ?? throw new InvalidDataException("文件响应缺少数据");
            if (bytes.Length != count) throw new EndOfStreamException("主机文件长度在读取期间发生变化");
            await target.WriteAsync(bytes, ct); hash?.AppendData(bytes); offset += bytes.Length;
            progress?.Report(new(offset, size, path));
        }
    }
    public static async Task WriteFromAsync(DeviceClient client, string handle, string path, Stream source,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var buffer = new byte[Wire.ChunkSize]; long offset = 0;
        while (true)
        {
            var count = await source.ReadAsync(buffer, ct); if (count == 0) break;
            await client.CallAsync("write.chunk", new { handle, path, offset }, ct, upload: buffer.AsSpan(0, count).ToArray());
            offset += count; progress?.Report(new(offset, source.CanSeek ? source.Length : 0, path));
        }
    }
    public static async Task CloseAsync(DeviceClient client, string handle)
    {
        if (!client.IsBroken)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await client.CallAsync("handle.close", new { handle }, timeout.Token); }
            catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
        }
    }
    public static async Task DownloadAsync(DeviceClient client, string remotePath, string destination,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        PathSafety.Remote(remotePath);
        if (File.Exists(destination)) throw new IOException("目标文件已存在，请选择其他名称");
        // The final name may already be at the filesystem's component limit.
        var partial = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, ".switchdesk-" + Guid.NewGuid().ToString("N") + ".partial");
        var open = await client.QueryAsync<JsonElement>("fs.read.open", new { path = remotePath }, ct);
        var handle = open.GetProperty("handle").GetString()!;
        try
        {
            if (!open.TryGetProperty("size", out var length) || length.ValueKind != JsonValueKind.Number || !length.TryGetInt64(out var size) || size < 0)
                throw new InvalidDataException("主机返回的文件长度无效");
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, Wire.ChunkSize, true))
            { await ReadToAsync(client, handle, "", size, file, null, progress, ct); await file.FlushAsync(ct); }
            File.Move(partial, destination);
        }
        finally { await CloseAsync(client, handle); if (File.Exists(partial)) File.Delete(partial); }
    }
    public static async Task UploadAsync(DeviceClient client, string sourcePath, string remotePath,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        PathSafety.DemandWritable(remotePath);
        await using var file = File.OpenRead(sourcePath);
        var open = await client.QueryAsync<JsonElement>("fs.write.open", new { path = remotePath, size = file.Length }, ct);
        var handle = open.GetProperty("handle").GetString()!;
        try
        {
            await WriteFromAsync(client, handle, "", file, progress, ct);
            await client.CallAsync("fs.write.commit", new { handle }, ct);
        }
        finally { await CloseAsync(client, handle); }
    }
    public static async Task ExportGameAsync(DeviceClient client, DeviceInfo device, GameTitle game,
        TitleComponent component, string directory, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, $"{PathSafety.SafeName(game.Name)} [{component.TitleId}][v{component.Version}][{component.Kind}].nsp");
        var sidecar = destination + ".switchdesk.json";
        if (File.Exists(destination) || File.Exists(sidecar)) throw new IOException("该组件的导出文件或清单已存在");
        var open = await client.QueryAsync<JsonElement>("titles.export.open", new { titleId = component.TitleId, component.Version, component.Storage }, ct);
        var handle = open.GetProperty("handle").GetString()!;
        var partial = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        var metaPartial = sidecar + "." + Guid.NewGuid().ToString("N") + ".partial";
        bool metadataPublished = false, contentPublished = false;
        try
        {
            if (File.Exists(destination)) throw new IOException("该组件的导出文件已存在");
            var size = open.GetProperty("size").GetInt64(); using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, Wire.ChunkSize, true))
            { await ReadToAsync(client, handle, "", size, file, hash, progress, ct); await file.FlushAsync(ct); }
            var manifest = new GameManifest(1, device.DeviceId, device.Environment, game.TitleId, game.Name, component,
                Convert.ToHexString(hash.GetHashAndReset()), size, DateTimeOffset.UtcNow);
            await File.WriteAllTextAsync(metaPartial, JsonSerializer.Serialize(manifest, Wire.Json), ct);
            ct.ThrowIfCancellationRequested();
            File.Move(metaPartial, sidecar); metadataPublished = true;
            File.Move(partial, destination); contentPublished = true;
        }
        finally
        {
            await CloseAsync(client, handle);
            if (File.Exists(partial)) File.Delete(partial);
            if (File.Exists(metaPartial)) File.Delete(metaPartial);
            if (metadataPublished && !contentPublished) File.Delete(sidecar);
        }
    }
    public static async Task<PackageInfo> InspectAsync(DeviceClient client, string path, CancellationToken ct)
    {
        await using var source = File.OpenRead(path);
        return (await client.CallAsync("package.inspect", new { name = Path.GetFileName(path), size = source.Length }, ct, source: source))
            .Result.Deserialize<PackageInfo>(Wire.Json)!;
    }
    public static async Task<InstallResult> InstallAsync(DeviceClient client, string path, string storage,
        IProgress<TransferProgress>? progress, CancellationToken ct, string? expectedSha256 = null, long? expectedLength = null,
        NcaHashPolicy policy = NcaHashPolicy.Strict, NcaSignaturePolicy signaturePolicy = NcaSignaturePolicy.Strict)
    {
        if (!Enum.IsDefined(policy)) throw new InvalidDataException("不支持此 NCA 摘要处理策略");
        if (!Enum.IsDefined(signaturePolicy)) throw new InvalidDataException("不支持此 NCA 头签名处理策略");
        await using var source = File.OpenRead(path);
        if (expectedLength.HasValue && source.Length != expectedLength.Value)
            throw new InvalidDataException("安装文件长度与已确认的下载记录不符");
        if (expectedSha256 != null)
        {
            if (!Fingerprints.Valid(expectedSha256) || !Fingerprints.Equal(Convert.ToHexString(await SHA256.HashDataAsync(source, ct)), expectedSha256))
                throw new InvalidDataException("安装文件内容与已确认的下载记录不符");
            source.Position = 0;
        }
        if (policy == NcaHashPolicy.Warn || signaturePolicy == NcaSignaturePolicy.Warn)
        {
            var info = await client.QueryAsync<DeviceInfo>("device.info", ct: ct);
            if (policy == NcaHashPolicy.Warn && !info.Capabilities.Contains("install.hash-warning.v1", StringComparer.Ordinal))
                throw new DeviceException("CompanionUpgradeRequired", "当前 Switch 配套不支持转换包兼容安装，请更新配套 NRO 后重新连接并识别清单");
            if (signaturePolicy == NcaSignaturePolicy.Warn && !info.Capabilities.Contains("install.signature-warning.v1", StringComparer.Ordinal))
                throw new DeviceException("CompanionUpgradeRequired", "当前 Switch 配套不支持 NCA 头签名兼容安装，请更新配套 NRO 后重新连接并识别清单");
        }
        var reply = await client.CallAsync("titles.install", new { name = Path.GetFileName(path), size = source.Length, storage,
            ncaHashPolicy = policy == NcaHashPolicy.Warn ? "warn" : "strict",
            ncaSignaturePolicy = signaturePolicy == NcaSignaturePolicy.Warn ? "warn" : "strict" }, ct, source: source, progress: progress);
        return InstallResult.Read(reply.Result, policy, signaturePolicy);
    }
}
