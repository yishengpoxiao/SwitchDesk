using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using SwitchDesk.Core;

namespace SwitchDesk.Tests;
internal static partial class Program
{
    private static async Task CheatImportTestsAsync()
    {
        const string a = "0100000000000000", b = "0100AAAA00010000";
        const string build = "0123456789ABCDEF", other = "1123456789ABCDEF";
        const string code = "[Fixture]\n20000000\n";
        const string map = """{"0100000000000000":{"0":"1123456789ABCDEF","65536":"0123456789ABCDEF","latest":0}}""";
        const string db = """
            {"0123456789ABCDEF":{"label":"[Fixture TID=0100000000000000]\n\n","a":"{Master}\n20000000\n","b":"[Fixture]\n20000000\n","c":"[Second]\n20000000\n"},
             "1123456789ABCDEF":{"b":"[Other]\n20000000\n"},"attribution":{"readme.txt":"not code"}}
            """;
        static GameTitle Game(string id) => new(id, "Fixture", "Publisher", "5.0", "已安装",
            [new(id, "Base", 0, "SdCard", 1), new(id[..13] + "800", "Update", 65536, "SdCard", 1), new(id, "DLC", 999999, "SdCard", 1)]);
        static HttpClient Catalog(string versions = map, string cheats = db) => new(new FixtureHttp(request =>
        {
            Assert(request.RequestUri!.GetLeftPart(UriPartial.Authority) == "https://raw.githubusercontent.com");
            var text = request.RequestUri.AbsolutePath switch
            {
                "/HamletDuFromage/switch-cheats-db/master/versions.json" => versions,
                "/HamletDuFromage/switch-cheats-db/master/cheats/0100000000000000.json" => cheats,
                _ => throw new Exception("Unexpected catalog request")
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(text) };
        }));
        var dir = Directory.CreateDirectory(Path.Combine(root, "cheat-imports")).FullName;
        async Task<string> Make(string name, string body = code)
        {
            var path = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, body);
            return path;
        }

        await Test("downloaded cheats use the same review and recheck as the library, default off, reject changed bytes", async () =>
        {
            var file = await Make($"download/{build}.txt");
            var bytes = Encoding.UTF8.GetBytes(code);
            var entry = new ResourceEntry("Fixture", ResourceKind.Cheat, $"https://fixture.invalid/{build}.txt", $"{build}.txt")
                { TitleId = a, BuildId = build };
            var receipt = new ResourceDownload(entry, file, bytes.Length, Fingerprints.Of(bytes), false, DateTimeOffset.UtcNow);
            var plan = await CheatImports.FromDownloadAsync(receipt, default);
            Assert(!plan.Files.Single().Enabled && plan.Files[0].Sections.Single() == "Fixture");
            await File.WriteAllTextAsync(file, code.Replace("20000000", "20000001"));
            await Throws<InvalidDataException>(() => CheatImports.FromDownloadAsync(receipt, default));
            await Throws<InvalidDataException>(() => CheatImports.FromDownloadAsync(receipt with { Entry = entry with { BuildId = other } }, default));
            await using var peer = new Peer { Titles = [Game(a)] };
            await using var client = await peer.ConnectAsync();
            Assert(await CheatImports.ApplyAsync(client, Peer.Info, peer.Titles, plan.Files, null, default) == 1);
            Assert((await CheatManager.ListAsync(client, a)).Single().Path == CheatManager.CheatPath(a, build, false));
        });
        await Test("community lookup matches exact numeric version, ignores DLC, labels, attribution and latest", async () =>
        {
            using var http = Catalog();
            Assert(CheatImports.ContentVersion(Game(a) with { Components = [] }) == null);
            var plan = await CheatCatalog.FindAsync(http, a, CheatImports.ContentVersion(Game(a)), null, default);
            var item = plan.Files.Single();
            Assert(!plan.PreviewOnly && item.BuildId == build && !item.Enabled && item.Sections.Count == 3);
            Assert(item.Path == CheatManager.CheatPath(a, build, false));
            var selected = item.SelectSections([false, true, false]);
            Assert(selected.MasterIndex == 0 && selected.Sections.Count == 2);
            await using var peer = new Peer { Titles = [Game(a)] };
            await using var client = await peer.ConnectAsync();
            Assert(await CheatImports.ApplyAsync(client, Peer.Info, peer.Titles, [selected], null, default) == 1);
            Assert(Encoding.UTF8.GetString(peer.SdFiles[item.Path]) == "{Master}\n20000000\n" + code);
            Assert(peer.ActiveHandleCount == 0);
        });
        await Test("unknown version only previews, explicit Build ID filters, exact misses never fall back", async () =>
        {
            using var http = Catalog();
            var unknown = await CheatCatalog.FindAsync(http, a, 800, null, default);
            Assert(unknown.PreviewOnly && unknown.Files.Length == 2);
            await using var peer = new Peer { Titles = [Game(a)] };
            await using var client = await peer.ConnectAsync();
            await Throws<InvalidDataException>(() => CheatImports.ApplyAsync(client, Peer.Info, peer.Titles,
                [unknown.Files[0].SelectSections([true, true, false])], null, default));
            Assert(peer.SdFiles.Count == 0);
            var manual = await CheatCatalog.FindAsync(http, a, 800, other.ToLowerInvariant(), default);
            Assert(!manual.PreviewOnly && manual.Files.Single().BuildId == other);
            Assert((await CheatCatalog.FindAsync(http, a, 0, "AAAAAAAAAAAAAAAA", default)).Files.Length == 0);
            using var badVersion = Catalog("broken");
            Assert((await CheatCatalog.FindAsync(badVersion, a, 0, null, default)).PreviewOnly);
        });
        await Test("community lookup rejects duplicates, unsafe IDs, invalid code, oversized and partial responses", async () =>
        {
            using var duplicate = Catalog(cheats: """{"0123456789abcdef":{},"0123456789ABCDEF":{}}""");
            await Throws<InvalidDataException>(() => CheatCatalog.FindAsync(duplicate, a, null, null, default));
            await Throws<InvalidDataException>(() => CheatCatalog.FindAsync(duplicate, "../", null, build, default));
            using var invalid = Catalog(cheats: """{"0123456789abcdef":{"a":"[x]\nbad"}}""");
            Assert((await CheatCatalog.FindAsync(invalid, a, null, build, default)).Skipped.Length == 1);
            foreach (var partial in new[] { true, false })
            {
                using var http = new HttpClient(new FixtureHttp(_ =>
                {
                    var response = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StringContent(db) };
                    if (!partial) response.Content.Headers.ContentLength = 20 * 1024 * 1024;
                    return response;
                }));
                await Throws<InvalidDataException>(() => CheatCatalog.FindAsync(http, a, null, null, default));
            }
        });
        await Test("multi-title pack maps each title, keeps off and uploads only reviewed bytes", async () =>
        {
            var first = await Make($"pack/atmosphere/contents/{a}/cheats/{build}.txt");
            await Make($"pack/titles/{b.ToLowerInvariant()}/cheats/{other}.CHEAT.OFF");
            await Make($"pack/contents/0100000000030000/cheats/{other}.txt");
            await Make($"pack/contents/bad/cheats/{other}.txt");
            await Make($"pack/nonsense/{other}.txt");
            var plan = await CheatImports.ScanAsync([Path.Combine(dir, "pack")], a, [a,b]);
            Assert(plan.Files.Length == 2 && plan.Skipped.Length == 3);
            await File.WriteAllTextAsync(first, "[Changed]\n20000000\n");
            await using var peer = new Peer { Titles = [Game(a), Game(b)] };
            await using var client = await peer.ConnectAsync();
            Assert(await CheatImports.ApplyAsync(client, Peer.Info, peer.Titles, plan.Files, null, default) == 2);
            Assert(Encoding.UTF8.GetString(peer.SdFiles[CheatManager.CheatPath(a, build)]) == code);
            Assert(peer.SdFiles.ContainsKey(CheatManager.CheatPath(b, other, false)) && peer.SdFiles.Count == 2);
            var again = await CheatImports.ExcludeExistingAsync(client, plan, default);
            Assert(again.Files.Length == 0 && again.Skipped.Length == 5);
            await Throws<IOException>(() => CheatImports.ApplyAsync(client, Peer.Info, peer.Titles, plan.Files, null, default));
        });
        await Test("flat and single file imports validate source identity, encoding, budget and cancellation", async () =>
        {
            var flat = await Make($"flat/cheats/{build}.txt");
            var manual = await Make("plain/custom.txt");
            var foreign = await Make($"other/{b}/cheats/{build}.txt");
            var labeled = await Make($"other/示例游戏 [{b}]/cheats/{other}.txt");
            Assert((await CheatImports.ScanAsync([labeled], a, [a,b])).Files.Single().TitleId == b);
            var ambiguous = await Make($"other/[{a}][{b}]/cheats/{other}.txt");
            Assert((await CheatImports.ScanAsync([ambiguous], a, [a,b])).Files.Length == 0);
            Assert((await CheatImports.ScanAsync([Path.Combine(dir, "flat")], a, [a])).Files.Single().TitleId == a);
            Assert((await CheatImports.ScanAsync([manual], a, [a], build)).Files.Single().BuildId == build);
            Assert((await CheatImports.ScanAsync([flat, foreign], a, [a,b], other)).Files.Length == 0);
            Assert((await CheatImports.ScanAsync([foreign], a, [a])).Files.Length == 0);
            await File.WriteAllBytesAsync(flat, [91, 255, 93, 10, .. Encoding.UTF8.GetBytes("20000000")]);
            Assert((await CheatImports.ScanAsync([flat], a, [a])).Skipped.Length == 1);
            await File.WriteAllBytesAsync(flat, new byte[CheatManager.MaximumBytes + 1]);
            Assert((await CheatImports.ScanAsync([flat], a, [a])).Skipped.Length == 1);
            await Throws<OperationCanceledException>(() => CheatImports.ScanAsync([dir], a, [a], null, new(true)));
        });
        await Test("declared cheat identities, section word budget and excessive section selection are checked", async () =>
        {
            var bad = await Make($"identity/{build}.txt", $"[Fixture TID={b} BID={build}]\n" + code);
            Assert((await CheatImports.ScanAsync([bad], a, [a,b])).Skipped.Length == 1);
            await File.WriteAllTextAsync(bad, $"[Fixture TID={a} BID={build}]\n" + code);
            Assert((await CheatImports.ScanAsync([bad], a, [a])).Files.Single().Sections.Count == 1);
            await File.WriteAllTextAsync(bad, "[Long]\n" + string.Concat(Enumerable.Repeat("20000000\n", 257)));
            Assert((await CheatImports.ScanAsync([bad], a, [a])).Skipped.Length == 1);
            await File.WriteAllTextAsync(bad, string.Concat(Enumerable.Repeat(code, 128)));
            var item = (await CheatImports.ScanAsync([bad], a, [a])).Files.Single();
            await using var peer = new Peer { Titles = [Game(a)] };
            await using var client = await peer.ConnectAsync();
            await Throws<InvalidDataException>(() => CheatImports.ApplyAsync(client, Peer.Info, peer.Titles, [item], null, default));
            Assert(peer.SdFiles.Count == 0);
            var limited = item.SelectSections(Enumerable.Range(0, 128).Select(i => i < 127).ToArray());
            Assert(await CheatImports.ApplyAsync(client, Peer.Info, peer.Titles, [limited], null, default) == 1);
        });
        await Test("duplicate txt, legacy and off files never compete for one target", async () =>
        {
            var txt = await Make($"duplicate/{build}.txt");
            var legacy = await Make($"duplicate/{build}.cheat.off");
            var plan = await CheatImports.ScanAsync([txt, legacy], a, [a]);
            Assert(plan.Files.Length == 0 && plan.Skipped.Length == 1);
        });
        await Test("changed device, missing capability or changed game block the entire reviewed batch", async () =>
        {
            var plan = await CheatImports.ScanAsync([await Make($"review/{build}.txt")], a, [a]);
            await using var peer = new Peer { Titles = [Game(a)] };
            await using var client = await peer.ConnectAsync();
            Task Apply() => CheatImports.ApplyAsync(client, Peer.Info, [Game(a)], plan.Files, null, default);
            foreach (var bad in new[] { Peer.Info with { DeviceId = "other" }, Peer.Info with { ApplicationMode = false },
                Peer.Info with { Environment = "other" }, Peer.Info with { Capabilities = ["files"] } })
            {
                peer.DeviceOverride = bad;
                await Throws<IOException>(Apply);
            }
            peer.DeviceOverride = null;
            peer.Titles = [Game(a) with { Components = [new(a, "Base", 0, "SdCard", 3)] }];
            await Throws<IOException>(Apply);
            peer.Titles = [];
            await Throws<IOException>(Apply);
            Assert(peer.WriteOperations == 0 && peer.SdFiles.Count == 0 && peer.SdDirectories.Count == 2);
        });
        await Test("cheat operations reject arbitrary files and preserve both states on collisions", async () =>
        {
            await using var peer = new Peer();
            await using var client = await peer.ConnectAsync();
            var path = CheatManager.CheatPath(a, build);
            Assert(!PathSafety.IsCheatFile("x" + path) && !PathSafety.IsCheatDirectory("x" + Path.GetDirectoryName(path)!.Replace('\\', '/')));
            await Throws<InvalidDataException>(() => CheatManager.DeleteAsync(client, "/incoming/file"));
            await Throws<InvalidDataException>(() => CheatManager.SetEnabledAsync(client, "/incoming/file", false));
            peer.SdFiles[path + ".off"] = [1];
            await Throws<IOException>(() => CheatManager.InstallAsync(client, a, build, Encoding.UTF8.GetBytes(code), null));
            peer.SdFiles[path] = [2];
            await Throws<IOException>(() => CheatManager.SetEnabledAsync(client, path, false));
            Assert(peer.SdFiles[path + ".off"][0] == 1 && peer.SdFiles[path][0] == 2);
        });
        await Test("cheat readback failure is not reported as success and releases handles", async () =>
        {
            await using var peer = new Peer { FailRead = true };
            await using var client = await peer.ConnectAsync();
            await Throws<IOException>(() => CheatManager.InstallAsync(client, a, build, Encoding.UTF8.GetBytes(code), null));
            Assert(peer.SdFiles.Count == 1 && peer.ActiveHandleCount == 0);
        });
        await Test("safe name truncation cannot create a reserved device alias", () => Sync(() =>
        {
            Assert(PathSafety.SafeName("CONsole", 3) == "_ON");
            Assert(PathSafety.SafeName("COM1file", maximumUtf8Bytes: 4) == "_OM1");
        }));
        await Test("recursive USB upload validates protected subdirectories before creating them", async () =>
        {
            var local = Directory.CreateDirectory(Path.Combine(dir, "switch"));
            local.CreateSubdirectory("SwitchDesk");
            await using var peer = new Peer();
            await using var client = await peer.ConnectAsync();
            await Throws<DeviceException>(() => Transfers.UploadTreeAsync(client, local.FullName, "/switch", null, default));
            Assert(!peer.SdDirectories.Contains("/switch/SwitchDesk"));
        });
    }
}
