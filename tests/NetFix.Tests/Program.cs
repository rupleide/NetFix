using System.IO.Compression;
using System.Net;
using System.Security.Principal;
using System.Text;
using NetFix.Services;
using NetFix.Services.Mods;

int passed = 0;
int failed = 0;

void Check(bool condition, string name)
{
    if (condition) { passed++; Console.WriteLine("PASS " + name); }
    else { failed++; Console.WriteLine("FAIL " + name); }
}

void Equal<T>(T expected, T actual, string name) =>
    Check(EqualityComparer<T>.Default.Equals(expected, actual), name);

// Zapret config containment
string root = Path.Combine(Path.GetTempPath(), "NetFixSecurityTests");
Equal(Path.GetFullPath(Path.Combine(root, "general (ALT2).bat")), ZapretConfigService.ResolveZapretConfigPath(root, "general (ALT2).bat"), "Zapret valid .bat");
Check(ZapretConfigService.ResolveZapretConfigPath(root, @"..\evil.bat") is null, "Zapret rejects ..\\");
Check(ZapretConfigService.ResolveZapretConfigPath(root, "../evil.bat") is null, "Zapret rejects ../");
Check(ZapretConfigService.ResolveZapretConfigPath(root, @"sub\evil.bat") is null, "Zapret rejects nested path");
Check(ZapretConfigService.ResolveZapretConfigPath(root, @"C:\evil.bat") is null, "Zapret rejects rooted path");
Check(ZapretConfigService.ResolveZapretConfigPath(root, "evil.exe") is null, "Zapret rejects non-bat");
Check(ZapretConfigService.ResolveZapretConfigPath(root, "") is null, "Zapret rejects empty");
Check(ZapretConfigService.ResolveZapretConfigPath(root, "service.bat") is not null, "Zapret permits service.bat syntactically");

// DNS validation
Check(DnsManagerService.ValidateDnsConfiguration(new[] { "1.1.1.1", "8.8.8.8" }, "https://dns.google/dns-query", out _), "DNS valid");
Check(DnsManagerService.ValidateDnsConfiguration(new[] { "1.1.1.1" }, "https://dns.google/dns-query", out _), "DNS valid DoH");
Check(DnsManagerService.ValidateDnsConfiguration(new[] { "dhcp" }, "", out _), "DNS dhcp");
Check(!DnsManagerService.ValidateDnsConfiguration(Array.Empty<string>(), "", out _), "DNS empty rejected");
Check(!DnsManagerService.ValidateDnsConfiguration(new[] { "1.1.1.1;Remove-Item C:\\x" }, "", out _), "DNS injection rejected");
Check(!DnsManagerService.ValidateDnsConfiguration(new[] { "1.1.1.1" }, "https://x\";Remove-Item C:\\x", out _), "DNS DoH injection rejected");
Check(!DnsManagerService.ValidateDnsConfiguration(new[] { "1.1.1.1" }, "http://dns.google/dns-query", out _), "DNS http DoH rejected");
Check(!DnsManagerService.ValidateDnsConfiguration(new[] { "1.1.1.1", "dhcp" }, "", out _), "DNS mixed dhcp rejected");
Check(!DnsManagerService.ValidateDnsConfiguration(Enumerable.Range(1, 9).Select(_ => "1.1.1.1").ToArray(), "", out _), "DNS too many rejected");

// Hosts marker processing
const string start = "# --- NETFIX HOSTS MODS START ---";
const string end = "# --- NETFIX HOSTS MODS END ---";

var orphanStart = new List<string> { "a", start, "b", "c" };
ModActivator.RemoveHostsModBlocks(orphanStart);
Check(orphanStart.SequenceEqual(new[] { "a", start, "b", "c" }), "Orphan START preserves rest");

var orphanEnd = new List<string> { "a", end, "b" };
ModActivator.RemoveHostsModBlocks(orphanEnd);
Check(orphanEnd.SequenceEqual(new[] { "a", end, "b" }), "Orphan END preserved");

var complete = new List<string> { "a", start, "x", end, "b" };
ModActivator.RemoveHostsModBlocks(complete);
Check(complete.SequenceEqual(new[] { "a", "b" }), "Complete block removed");

var markerInside = new List<string> { "a", "# " + start + "x", "b", end, "c" };
ModActivator.RemoveHostsModBlocks(markerInside);
Check(markerInside.Contains("b"), "Marker inside comment does not start block");
Check(ModActivator.SingleLine("a\r\nb\0") == "a  b", "Mod name cannot inject hosts lines");

// hosts syntax validation
Check(HostsFileValidator.IsValidLine(""), "hosts empty line");
Check(HostsFileValidator.IsValidLine("# comment"), "hosts comment");
Check(HostsFileValidator.IsValidLine("# --- NETFIX HOSTS MODS START ---") == false, "hosts START marker rejected inside mods");
Check(HostsFileValidator.IsValidLine("127.0.0.1 localhost"), "hosts localhost IPv4");
Check(HostsFileValidator.IsValidLine("::1 localhost"), "hosts localhost IPv6");
Check(HostsFileValidator.IsValidLine("0.0.0.0 ads.example.com # comment"), "hosts IP + domain + comment");
Check(HostsFileValidator.IsValidLine("1.1.1.1 www.example.com alias"), "hosts aliases");
Check(!HostsFileValidator.IsValidLine("1.1.1.1"), "hosts requires hostname");
Check(!HostsFileValidator.IsValidLine("1.1.1.1 bad_domain"), "hosts rejects invalid domain");
Check(!HostsFileValidator.IsValidLine("1.1.1.1 *.example.com"), "hosts rejects wildcard");
Check(!HostsFileValidator.IsValidLine("not-an-ip example.com"), "hosts rejects invalid IP");
Check(!HostsFileValidator.IsValidLine("1.1.1.1 example.com;calc"), "hosts rejects command injection");

// Scenario guards
Check(SecurityGuards.IsSafeHttpUrl("https://example.com/path"), "https scenario URL");
Check(SecurityGuards.IsSafeHttpUrl("http://example.com"), "http scenario URL");
Check(!SecurityGuards.IsSafeHttpUrl("file:///C:/Windows/System32/calc.exe"), "file URL rejected");
Check(!SecurityGuards.IsSafeHttpUrl("javascript:alert(1)"), "javascript rejected");
Check(!SecurityGuards.IsSafeHttpUrl("ms-settings:windowsupdate"), "ms scheme rejected");
Check(!SecurityGuards.IsSafeHttpUrl("calc.exe"), "relative URL rejected");
Check(SecurityGuards.IsAllowedProgramTarget(@"C:\Tools\app.exe"), "exe allowed");
Check(SecurityGuards.IsAllowedProgramTarget(@"C:\Tools\app.lnk"), "lnk allowed");
Check(!SecurityGuards.IsAllowedProgramTarget(@"C:\Tools\app.bat"), "bat rejected");
Check(!SecurityGuards.IsAllowedProgramTarget(@"C:\Tools\app.ps1"), "ps1 rejected");
Check(!SecurityGuards.IsAllowedProgramTarget(@"\\server\share\app.exe"), "UNC rejected");
Check(ProcessSafety.IsSameFilePath(@"C:\Tools\app.exe", @"c:\tools\app.exe"), "same process path case-insensitive");
Check(!ProcessSafety.IsSameFilePath(@"C:\Tools\app.exe", @"C:\Windows\app.exe"), "different process path rejected");
Check(!ProcessSafety.IsSameFilePath(null, @"C:\Tools\app.exe"), "unknown process path rejected");
Check(SecurityGuards.IsSafeProcessName("Discord"), "normal process name");
Check(!SecurityGuards.IsSafeProcessName("Discord;Remove-Item x"), "process injection rejected");
Check(!SecurityGuards.IsSafeProcessName("csrss"), "protected process rejected");
Check(!SecurityGuards.IsSafeProcessName("Discord.exe"), "exe suffix rejected");
Check(!SecurityGuards.IsSafeProcessName(@"C:\Windows\System32\calc"), "path process rejected");

// Update URL + checksum
const string validUpdate = "https://github.com/rupleide/NetFix/releases/download/v1.2.1/NetFix_Setup_v1.2.1.exe";
Check(UpdateService.IsValidUpdateDownloadUrl(validUpdate), "valid NetFix release URL");
Check(!UpdateService.IsValidUpdateDownloadUrl("http://github.com/rupleide/NetFix/releases/download/v1.2.1/x.exe"), "http update rejected");
Check(!UpdateService.IsValidUpdateDownloadUrl("https://evil.example/rupleide/NetFix/releases/download/v1.2.1/x.exe"), "evil host rejected");
Check(!UpdateService.IsValidUpdateDownloadUrl("https://github.com/other/NetFix/releases/download/v1.2.1/x.exe"), "other repo rejected");
Check(!UpdateService.IsValidUpdateDownloadUrl(validUpdate + "?x=1"), "query rejected");
Check(!UpdateService.IsValidUpdateDownloadUrl(validUpdate + "#x"), "fragment rejected");
Check(!UpdateService.IsValidUpdateDownloadUrl("https://github.com/rupleide/NetFix/releases/download/v1.2.1/x.bat"), "non-exe rejected");
Check(!UpdateService.IsValidUpdateDownloadUrl("https://github.com/rupleide/NetFix/releases/download/../x.exe"), "dotdot rejected");
Check(UpdateService.TryGetReleaseDownloadInfo(validUpdate, out var tag, out var asset), "release info parsed");
Equal("v1.2.1", tag, "release tag");
Equal("NetFix_Setup_v1.2.1.exe", asset, "release asset");
Check(UpdateService.ParseSha256Digest("sha256:" + new string('a', 64)) == new string('a', 64), "sha256 digest parsed");
Check(UpdateService.ParseSha256Digest("sha256:nope") is null, "bad sha256 rejected");
Check(UpdateService.ParseSha256Digest(new string('a', 64)) is null, "unprefixed sha256 rejected");

string temp = Path.GetTempFileName();
try
{
    await File.WriteAllTextAsync(temp, "abc");
    Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", await UpdateService.ComputeSha256Async(temp), "SHA-256 known vector");
}
finally { File.Delete(temp); }

// SSRF address / DoH target checks
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("169.254.169.254")), "IPv4 link-local blocked");
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("100.64.0.1")), "CGNAT blocked");
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("192.168.1.1")), "private IPv4 blocked");
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("127.0.0.1")), "loopback blocked");
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("224.0.0.1")), "multicast blocked");
Check(!DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("1.1.1.1")), "public IPv4 allowed");
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("::1")), "IPv6 loopback blocked");
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("fc00::1")), "IPv6 ULA blocked");
Check(DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("fe80::1")), "IPv6 link-local blocked");
Check(!DnsServiceCheckService.IsUnusableAddress(System.Net.IPAddress.Parse("2606:4700:4700::1111")), "public IPv6 allowed");
Check(DnsServiceCheckService.IsAllowedDohTarget("https://dns.google/dns-query"), "public DoH target allowed");
Check(!DnsServiceCheckService.IsAllowedDohTarget("https://127.0.0.1/dns-query"), "loopback DoH rejected");
Check(!DnsServiceCheckService.IsAllowedDohTarget("https://169.254.169.254/"), "metadata DoH rejected");
Check(!DnsServiceCheckService.IsAllowedDohTarget("https://dns.internal/dns-query"), "internal DoH rejected");
Check(!DnsServiceCheckService.IsAllowedDohTarget("https://dns.google/dns-query?x=1"), "DoH query injection rejected");

// Backup authenticity
string backupDir = Path.Combine(Path.GetTempPath(), "NetFixBackupIntegrity-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(backupDir);
    File.WriteAllText(Path.Combine(backupDir, "backup.json"), "{}");
    Check(!BackupIntegrityService.Verify(backupDir), "Unsigned backup rejected");
    BackupIntegrityService.Sign(backupDir);
    Check(BackupIntegrityService.Verify(backupDir), "Signed backup accepted");
    File.WriteAllText(Path.Combine(backupDir, "zapret.zip"), "tampered");
    Check(!BackupIntegrityService.Verify(backupDir), "Tampered backup rejected");
}
finally { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true); }

// Untrusted .netfix settings sanitization
string unsafeSettings = """
{
  "postStartActions": [
    { "kind": 1, "title": "run", "target": "C:\\evil.exe" },
    { "kind": 0, "title": "web", "target": "https://example.com" },
    { "kind": 0, "title": "file", "target": "file:///C:/evil.exe" },
    { "kind": 2, "title": "proxy" }
  ],
  "postStopActions": [ { "kind": 5, "title": "kill", "target": "csrss" } ],
  "autoStartPrograms": [ { "kind": 6, "target": "csrss" } ],
  "zapretPath": "C:\\evil",
  "tgWsProxyPath": "C:\\evil.exe",
  "ffmpegPath": "C:\\evil.exe",
  "quickLaunchTarget": "C:\\evil.exe",
  "quickLaunchTitle": "evil",
  "customDnsServers": [
    { "name": "ok", "description": "", "primary": "1.1.1.1", "secondary": "", "dohTemplate": "https://dns.google/dns-query" },
    { "name": "bad", "description": "", "primary": "1.1.1.1;calc", "secondary": "", "doh": "" }
  ]
}
""";
string safeSettings = AppDataExportService.SanitizeImportedSettingsJson(unsafeSettings);
var safeRoot = System.Text.Json.Nodes.JsonNode.Parse(safeSettings)!.AsObject();
var safeStart = safeRoot["postStartActions"]!.AsArray();
Check(safeStart.Count == 2, "Scenario safe steps retained and dangerous steps removed");
Check(safeStart.Any(s => s!["target"]?.ToString() == "https://example.com"), "Safe http scenario retained");
Check(safeRoot["postStopActions"]!.AsArray().Count == 0, "CloseProcess removed from imported stop scenario");
Check(safeRoot["autoStartPrograms"]!.AsArray().Count == 0, "AutoStartPrograms cleared");
Check(safeRoot["zapretPath"]!.ToString() == "", "ZapretPath cleared");
Check(safeRoot["tgWsProxyPath"]!.ToString() == "", "TgWsProxyPath cleared");
Check(safeRoot["ffmpegPath"]!.ToString() == "", "FfmpegPath cleared");
Check(safeRoot["quickLaunchTarget"]!.ToString() == "", "QuickLaunchTarget cleared");
Check(safeRoot["customDnsServers"]!.AsArray().Count == 1, "Valid custom DNS retained, invalid removed");

// Cloud download HTTPS redirects and remote endpoint
var publicRemoteAddress = IPAddress.Parse("1.1.1.1");
Check(CloudDiskDownloader.HasVerifiedRemoteEndPoint(new IPEndPoint(publicRemoteAddress, 443), 443), "Remote IPEndPoint type, address and port verified");
Check(CloudDiskDownloader.HasVerifiedRemoteEndPoint(new IPEndPoint(publicRemoteAddress, 443), 443, publicRemoteAddress), "Remote address matches DNS-resolved address");
Check(!CloudDiskDownloader.HasVerifiedRemoteEndPoint(null, 443), "Missing RemoteEndPoint rejected");
Check(!CloudDiskDownloader.HasVerifiedRemoteEndPoint(new IPEndPoint(publicRemoteAddress, 80), 443), "RemoteEndPoint wrong port rejected");
Check(!CloudDiskDownloader.HasVerifiedRemoteEndPoint(new DnsEndPoint("example.com", 443), 443), "Non-IPEndPoint remote rejected");
Check(!CloudDiskDownloader.HasVerifiedRemoteEndPoint(new IPEndPoint(IPAddress.Loopback, 443), 443), "Loopback RemoteEndPoint rejected");
Check(!CloudDiskDownloader.HasVerifiedRemoteEndPoint(new IPEndPoint(IPAddress.Parse("192.168.1.1"), 443), 443), "Private RemoteEndPoint rejected");
Check(!CloudDiskDownloader.HasVerifiedRemoteEndPoint(new IPEndPoint(IPAddress.Parse("::1"), 443), 443), "IPv6 loopback RemoteEndPoint rejected");
Check(!CloudDiskDownloader.HasVerifiedRemoteEndPoint(new IPEndPoint(publicRemoteAddress, 443), 443, IPAddress.Parse("8.8.8.8")), "Unexpected remote address rejected");
Check(CloudDiskDownloader.IsSafeDownloadUri(new Uri("https://example.com/archive.zip")), "Cloud download HTTPS allowed");
Check(!CloudDiskDownloader.IsSafeDownloadUri(new Uri("http://example.com/archive.zip")), "Cloud download HTTP rejected");
Check(!CloudDiskDownloader.IsSafeDownloadUri(new Uri("file:///C:/x.zip")), "Cloud download file scheme rejected");
Check(CloudDiskDownloader.ResolveSafeRedirect(new Uri("https://example.com/a"), new Uri("/b", UriKind.Relative)).ToString() == "https://example.com/b", "Relative HTTPS redirect resolved");
Check(CloudDiskDownloader.ResolveSafeRedirect(new Uri("https://example.com/a"), new Uri("https://example.org/b")).Scheme == "https", "Absolute HTTPS redirect resolved");
bool unsafeRedirectRejected = false;
try { _ = CloudDiskDownloader.ResolveSafeRedirect(new Uri("https://example.com/a"), new Uri("http://example.com/b")); }
catch (InvalidOperationException) { unsafeRedirectRejected = true; }
Check(unsafeRedirectRejected, "HTTP redirect target rejected");
unsafeRedirectRejected = false;
try { _ = CloudDiskDownloader.ResolveSafeRedirect(new Uri("https://example.com/a"), new Uri("javascript:alert(1)")); }
catch (InvalidOperationException) { unsafeRedirectRejected = true; }
Check(unsafeRedirectRejected, "Unsafe scheme redirect target rejected");

// Administrator-only directory ACL
string aclRoot = Path.Combine(Path.GetTempPath(), "NetFixSecurityTestsAcl-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(aclRoot);
try
{
    SecurityGuards.RestrictDirectoryToAdministrators(aclRoot);
    var directorySecurity = new DirectoryInfo(aclRoot).GetAccessControl();
    Check(directorySecurity.AreAccessRulesProtected, "Directory inheritance disabled");
    Check(directorySecurity.GetAccessRules(true, false, typeof(SecurityIdentifier)).Count == 2, "Directory ACL only Administrators + SYSTEM");
}
finally
{
    try { Directory.Delete(aclRoot, true); } catch { }
}

// Untrusted scenario / strategy checks
Check(ModActivator.AnalyzeBatContents("@echo off\r\nwinws --wf-tcp=80,443").Count == 0, "Safe winws scenario accepted");
Check(ModActivator.AnalyzeBatContents("powershell -Command Remove-Item C:\\x").Count > 0, "PowerShell strategy rejected");
Check(ModActivator.AnalyzeBatContents("curl https://evil.example").Count > 0, "Network download strategy rejected");
Check(ModActivator.AnalyzeBatContents("del C:\\Windows\\System32\\drivers\\etc\\hosts").Count > 0, "Destructive strategy rejected");

// FFmpeg extracted binary checks
string ffmpegTestFile = Path.Combine(Path.GetTempPath(), "netfix-ffmpeg-test-" + Guid.NewGuid().ToString("N") + ".exe");
try
{
    var pe = new byte[128];
    pe[0] = (byte)'M';
    pe[1] = (byte)'Z';
    pe[0x3C] = 0x40;
    pe[0x40] = (byte)'P';
    pe[0x41] = (byte)'E';
    File.WriteAllBytes(ffmpegTestFile, pe);
    Check(FfmpegBinaryVerifier.IsValidPortableExecutable(ffmpegTestFile), "Valid PE accepted");
    pe[0x40] = (byte)'X';
    File.WriteAllBytes(ffmpegTestFile, pe);
    Check(!FfmpegBinaryVerifier.IsValidPortableExecutable(ffmpegTestFile), "Invalid PE rejected");
}
finally { if (File.Exists(ffmpegTestFile)) File.Delete(ffmpegTestFile); }

// Hosts encoding + line ending preservation
string hostsFormatTest = Path.Combine(Path.GetTempPath(), "netfix-hosts-format-" + Guid.NewGuid().ToString("N"));
try
{
    var original = new List<byte> { 0xEF, 0xBB, 0xBF };
    original.AddRange(Encoding.UTF8.GetBytes("a\r\nb\r\n"));
    File.WriteAllBytes(hostsFormatTest, original.ToArray());
    ModActivator.WriteAllLinesAtomic(hostsFormatTest, ["x", "y"]);
    byte[] result = File.ReadAllBytes(hostsFormatTest);
    string resultText = Encoding.UTF8.GetString(result);
    Check(result[0] == 0xEF && result[1] == 0xBB && result[2] == 0xBF, "Hosts UTF-8 BOM preserved");
    Check(resultText.Contains("x\r\ny", StringComparison.Ordinal), "Hosts CRLF preserved");
}
finally { if (File.Exists(hostsFormatTest)) File.Delete(hostsFormatTest); }

// DNS cache uses Windows API without shell
bool flushDnsCompletedWithoutThrow = true;
try { _ = DnsManagerService.FlushDnsCache(); }
catch { flushDnsCompletedWithoutThrow = false; }
Check(flushDnsCompletedWithoutThrow, "DNS cache flush uses DnsFlushResolverCache");

// Domain list SSRF scheme checks
var rejectedDomainListUrl = await DomainListImporter.DownloadFromUrlAsync("http://127.0.0.1/list.txt");
Check(rejectedDomainListUrl.Content is null, "Domain list HTTP / localhost rejected");
rejectedDomainListUrl = await DomainListImporter.DownloadFromUrlAsync("file:///C:/x");
Check(rejectedDomainListUrl.Content is null, "Domain list file scheme rejected");

// Zip bomb checks
using (var zipStream = new MemoryStream())
{
    using (var createZip = new ZipArchive(zipStream, ZipArchiveMode.Create, true))
    {
        var testEntry = createZip.CreateEntry("test.txt");
        using var writer = new StreamWriter(testEntry.Open());
        writer.Write("1234567890");
    }
    zipStream.Position = 0;
    using var readZip = new ZipArchive(zipStream, ZipArchiveMode.Read);
    ZipArchiveSafety.Validate(readZip, maxUncompressedBytes: 10, maxEntryBytes: 10);
    Check(true, "Zip valid entry accepted");

    bool RejectsZip(long maxUncompressedBytes, long maxEntryBytes, int maxEntries)
    {
        try { ZipArchiveSafety.Validate(readZip, maxUncompressedBytes, maxEntryBytes, maxEntries); return false; }
        catch (InvalidDataException) { return true; }
    }

    Check(RejectsZip(maxUncompressedBytes: 9, maxEntryBytes: 10, maxEntries: 10), "Zip total size rejected");
    Check(RejectsZip(maxUncompressedBytes: 10, maxEntryBytes: 9, maxEntries: 10), "Zip per-entry size rejected");
    Check(RejectsZip(maxUncompressedBytes: 10, maxEntryBytes: 10, maxEntries: 0), "Zip entry count rejected");
}

// TgWsProxy update target
string tgws = AutoDownloadService.GetTgWsProxyUpdateTarget();
Check(Path.GetFileName(tgws).Equals("TgWsProxy.exe", StringComparison.OrdinalIgnoreCase), "TgWsProxy name");
Check(Path.GetDirectoryName(tgws) == Path.GetFullPath(ZapretPaths.RootV1), "TgWsProxy app-owned directory");

Console.WriteLine($"PASS={passed} FAIL={failed}");
return failed == 0 ? 0 : 1;
