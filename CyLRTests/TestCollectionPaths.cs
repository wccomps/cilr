using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CyLR;
using Xunit;

namespace CyLRTests
{
    public sealed class TestCollectionPaths : IDisposable
    {
        private readonly TempFolder folder = new TempFolder();

        public void Dispose()
        {
            folder.Dispose();
        }

        private List<string> GetPaths(string config, Logger logger = null)
        {
            var arguments = new Arguments(new[] { "-c", folder.Write("config/custom.txt", config) });
            var paths = CollectionPaths.GetPaths(arguments, new List<string>(), false, logger ?? TempFolder.QuietLogger(),
                null, new[] { folder.Combine("data") });
            paths.Sort(StringComparer.Ordinal);
            return paths;
        }

        [Fact]
        public void TestCustomCollectionPaths()
        {
            var expected = new[]
            {
                folder.Write("data/CyLR_Regex_test", ""),
                folder.Write("data/a/CyLR_glob_test", ""),
                folder.Write("data/a/b/CyLR_test.file", "")
            };
            folder.Write("data/unrelated", "");

            var paths = GetPaths(
                "# comment\n\n" +
                $"glob\t**{Path.DirectorySeparatorChar}CyLR_glob_test\n" +
                $"static\t{expected[2].ToUpperInvariant()}\n" +
                $"regex\t^{Regex.Escape(folder.Path)}.*CyLR_[A-Za-z]{{5}}_test$\n");

            Assert.Equal(expected, paths);
        }

        [Fact]
        public void TestGlobBraces()
        {
            var expected = new[]
            {
                folder.Write("data/a1/x.db", ""),
                folder.Write("data/a1/x.db-wal", ""),
                folder.Write("data/a2/x.db", "")
            };
            folder.Write("data/a3/x.db", "");
            folder.Write("data/a1/x.db-shm", "");

            Assert.Equal(expected, GetPaths($"glob\t{folder.Combine("data", "a{1,2}", "x.db{,-wal}")}\n"));
        }

        [Theory]
        [InlineData("/a/*", "/a/*")]
        [InlineData("/{a,b}/c", "/a/c", "/b/c")]
        [InlineData("/a{1,2}{x,y}", "/a1x", "/a1y", "/a2x", "/a2y")]
        [InlineData("/{a,b{1,2}}/c", "/a/c", "/b1/c", "/b2/c")]
        [InlineData("/x.db{,-wal}", "/x.db", "/x.db-wal")]
        [InlineData(@"C:\{0AF1-22}\{a,b}", @"C:\{0AF1-22}\a", @"C:\{0AF1-22}\b")]
        [InlineData("/{x{a,b}}", "/{xa}", "/{xb}")]
        [InlineData("/{a,b", "/{a,b")]
        [InlineData("/a}b{", "/a}b{")]
        [InlineData("/[{]a,b}", "/[{]a,b}")]
        [InlineData("/{[,}],b}", "/[,}]", "/b")]
        [InlineData("/[{a,b}", "/[a", "/[b")]
        [InlineData("")]
        public void TestExpandBraces(string pattern, params string[] expected)
        {
            Assert.Equal(expected.DefaultIfEmpty(pattern), CollectionPaths.ExpandBraces(pattern));
        }

        [Fact]
        public void TestCustomCollectionPathsRegExFail()
        {
            folder.Write("data/CyLR_Regex_test", "");
            Assert.Empty(GetPaths("regex\tCyLR_[A-Za-z]{10}_test$\n"));
        }

        [Fact]
        public void TestCustomCollectionPathsForced()
        {
            folder.Write("data/unrelated", "");
            var missing = folder.Combine("data", "not_a_filename___");
            Assert.Equal(new[] { missing }, GetPaths($"force\t{missing}\nforce\t{missing}\n"));
        }

        [Fact]
        public void TestCustomCollectionPathsNoFormatType()
        {
            var file = folder.Write("data/file", "");
            Assert.Empty(GetPaths($"\t{file}\nforce {file}\n"));
        }

        [Fact]
        public void TestMissingCollectionFile()
        {
            var logger = TempFolder.QuietLogger();
            var arguments = new Arguments(new[] { "-c", folder.Combine("does_not_exist.txt") });
            Assert.Throws<FileNotFoundException>(
                () => CollectionPaths.GetPaths(arguments, new List<string>(), false, logger));
            logger.error("still works");
            logger.TearDown();
            logger.TearDown();
        }

        [Fact]
        public void TestBundledConfigIsUsedUnlessOverridden()
        {
            var bundledFile = folder.Write("data/bundled", "");
            var customFile = folder.Write("data/custom", "");
            var executable = folder.Write("cylr", "program");
            BundledConfig.Write(executable, folder.Combine("bundle"), $"static\t{bundledFile}\n", false);
            var bundle = BundledConfig.Read(folder.Combine("bundle"));
            var roots = new[] { folder.Combine("data") };

            Assert.Equal(new[] { bundledFile }, CollectionPaths.GetPaths(
                new Arguments(new string[0]), new List<string>(), false, TempFolder.QuietLogger(), bundle, roots));

            var custom = new Arguments(new[] { "-c", folder.Write("custom.txt", $"static\t{customFile}\n") });
            Assert.Equal(new[] { customFile }, CollectionPaths.GetPaths(
                custom, new List<string>(), false, TempFolder.QuietLogger(), bundle, roots));
        }

        [Fact]
        public void TestUnreadableFolderIsReported()
        {
            var logger = TempFolder.QuietLogger();
            Assert.Empty(GetPaths("regex\t.\n", logger));
            Assert.Contains("1 folders could not be read", logger.logMessages);
        }

        [Fact]
        public void TestFirmlinks()
        {
            var skipped = CollectionPaths.ParseFirmlinks(new[] { "/Users\tUsers", "/usr/local\tusr/local", "" });
            Assert.Equal(new[] { "/System/Volumes/Data/Users", "/System/Volumes/Data/usr/local" }, skipped.Order());
        }

        [Fact]
        public void TestMaxFileSize()
        {
            var small = folder.Write("data/small", "");
            var large = folder.Write("data/large", "");
            using (var stream = File.OpenWrite(large)) stream.SetLength((1 << 20) + 1);

            List<string> Collect(string type, string size) => CollectionPaths.GetPaths(
                new Arguments(new[] { "--max-size", size, "-c", folder.Write("custom.txt", $"{type}\t{small}\n{type}\t{large}\n") }),
                new List<string>(), false, TempFolder.QuietLogger(), null, new[] { folder.Combine("data") }).Order().ToList();

            Assert.Equal(new[] { small }, Collect("static", "1"));
            Assert.Equal(new[] { large, small }, Collect("static", "2"));
            Assert.Equal(new[] { large, small }, Collect("static", "0"));
            Assert.Equal(new[] { large, small }, Collect("force", "1"));
        }

        private static bool IsMatch(IEnumerable<string> patterns, string path)
        {
            return CollectionPaths.ParseGlobs(patterns.ToArray()).Any(glob => glob.IsMatch(path));
        }

        [Theory]
        [InlineData(@"C:\Users\jane")]
        [InlineData(@"C:\Users\José (Admin) & co")]
        public void TestWindowsUserPatterns(string profile)
        {
            foreach (var path in new[]
            {
                @"AppData\Local\Microsoft\Terminal Server Client\Cache\Cache0000.bin",
                @"AppData\Roaming\Microsoft\Windows\Recent\AutomaticDestinations\1.automaticDestinations-ms",
                @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\evil.lnk",
                @"AppData\Roaming\Microsoft\Windows\PowerShell\PSReadLine\ConsoleHost_history.txt",
                @"AppData\Local\Google\Chrome\User Data\Local State",
                @"AppData\Local\Google\Chrome\User Data\Default\History",
                @"AppData\Local\Microsoft\Edge\User Data\Profile 1\Network\Cookies-journal",
                @"AppData\Local\Packages\Microsoft.WindowsNotepad_8wekyb3d8bbwe\LocalState\TabState\1.bin",
                @"AppData\Local\Packages\Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe\LocalState\plum.sqlite-wal",
                @"AppData\Roaming\Microsoft\Sticky Notes\StickyNotes.snt",
                @"AppData\Roaming\Microsoft\Protect\S-1-5-21\key",
                @"Documents\PowerShell_transcript.HOST.txt",
                @"Documents\20261230\PowerShell_transcript.HOST.txt",
                @".ssh\id_ed25519",
                @".claude\history.jsonl",
                "NTUSER.DAT.LOG1",
                @"AppData\Local\Microsoft\TokenBroker\Cache\a.tbres",
                @"AppData\Roaming\Opera Software\Opera Stable\Default\History",
                @"AppData\Local\Packages\Claude_abc\LocalCache\Roaming\Claude\claude_desktop_config.json",
                @"Desktop\passwords.kdbx",
                ".git-credentials",
                @"AppData\Local\Packages\Microsoft.AAD.BrokerPlugin_cw5n1h2txyewy\LocalState\a\b.tbres",
                @"AppData\Local\Packages\a_b\SystemAppData\Helium\User.dat",
                @"AppData\Local\Temp\QuickAssist\EBWebView\Default\History",
                @"AppData\LocalLow\Microsoft\CryptnetUrlCache\MetaData\A",
                @"AppData\Local\Google\Chrome\User Data\Default\Sessions\Tabs_1",
                @"AppData\Local\Google\Chrome\User Data\Default\Secure Preferences",
                @"AppData\Local\Google\Chrome\User Data\Default\Account Web Data",
                @"AppData\Local\Google\Chrome\User Data\Default\Login Data For Account",
                @"AppData\Local\Google\Chrome\User Data\Default\DIPS",
                @"AppData\Local\Google\Chrome\User Data\Default\Favicons",
                @"AppData\Local\Google\Chrome\User Data\Default\Shortcuts",
                @"AppData\Local\Google\Chrome\User Data\Default\Top Sites",
                @"AppData\Local\Google\Chrome\User Data\Default\Visited Links",
                @"AppData\Local\Google\Chrome\User Data\Default\Media History",
                @"AppData\Local\Google\Chrome\User Data\Default\Network Action Predictor",
                @"AppData\Local\Google\Chrome\User Data\Default\DownloadMetadata",
                @"AppData\Local\Google\Chrome\User Data\Default\Extension Cookies",
                @"AppData\Local\Google\Chrome\User Data\Default\Network\Trust Tokens",
                @"AppData\Local\Google\Chrome\User Data\Default\WebStorage\QuotaManager",
                @"AppData\Local\Google\Chrome\User Data\Default\Sync Data\SyncData.sqlite3",
                @"AppData\Local\Google\Chrome\User Data\Default\Current Session",
                @"AppData\Local\Google\Chrome\User Data\Default\Local Extension Settings\abcdef\000003.log",
                @"AppData\Local\Google\Chrome\User Data\Snapshots\130.0.0.0\Default\History",
                @"AppData\Roaming\360se6\User Data\Default\History",
                @"AppData\Local\Palo Alto Networks\PrismaAccessBrowser\User Data Backup\Default\History",
                @"AppData\Local\Microsoft\Edge\User Data\Default\Collections\collectionsSQLite",
                @"AppData\Local\Microsoft\Edge\User Data\Default\WebAssistDatabase",
                @"AppData\Local\Packages\TheBrowserCompany.Arc_ttt1ap7aakyb4\LocalCache\Local\Arc\StorableSidebar.json",
                @"AppData\Roaming\Opera Software\Opera Stable\Default\Secure Preferences",
                @"AppData\Roaming\Opera Software\Opera Stable\Default\Sessions\Tabs_1",
                @"AppData\Roaming\Opera Software\Opera Stable\Default\Network\TransportSecurity",
                @"AppData\Roaming\Mozilla\Firefox\profiles.ini",
                @"AppData\Roaming\librewolf\Profiles\abc.default-release\places.sqlite",
                @"AppData\Roaming\Waterfox\Profiles\abc.default-release\places.sqlite",
                @"AppData\Roaming\zen\Profiles\abc.default\places.sqlite",
                @"AppData\Roaming\Floorp\Profiles\abc.default-release\places.sqlite",
                @"AppData\Roaming\Mullvad\MullvadBrowser\Profiles\abc.default-release\places.sqlite",
                @"AppData\Roaming\Moonchild Productions\Pale Moon\Profiles\abc.default\places.sqlite",
                @"AppData\Roaming\Moonchild Productions\Basilisk\Profiles\abc.default\places.sqlite",
                @"AppData\Roaming\Basilisk-Dev\Basilisk\Profiles\abc.default\places.sqlite",
                @"Desktop\Tor Browser\Browser\TorBrowser\Data\Browser\profile.default\places.sqlite",
                @"AppData\Local\Microsoft\Internet Explorer\Recovery\High\Active\a.dat",
                @"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\a.lnk",
                @"AppData\Local\Microsoft\Windows\History\History.IE5\index.dat",
                @"AppData\Local\Microsoft\Windows\INetCookies\a.cookie",
                @"AppData\Local\Packages\Microsoft.MicrosoftEdge_8wekyb3d8bbwe\AC\MicrosoftEdge\User\Default\DataStore\Data\nouser1\120712-0049\DBStore\spartan.edb",
                @"AppData\Local\Dropbox\instance1\sync.db-wal",
                @".vscode\cli\code_tunnel.json",
                @".azure\commands\a.log",
                @".cursor\mcp.json",
                @"AppData\Local\IconCache.db",
                @"AppData\Local\Microsoft\OneDrive\ListSync\Business1\settings\Microsoft.ListSync.db-wal",
                @"AppData\Local\Microsoft\OneDrive\settings\Business1\SyncEngineDatabase.db",
                @"AppData\Local\Microsoft\OneDrive\logs\Business1\a.odl",
                @"AppData\Local\Microsoft\Office\16.0\OfficeFileCache\0\a.FSD",
                @"AppData\Local\Microsoft\Office\16.0\TapCache\a",
                @"AppData\Local\Microsoft\Office\16.0\UsageMetricStore\FileActivityStoreV3\Word\a",
                @"AppData\Local\Microsoft\Office\16.0\aggmru\a\b.json",
                @"AppData\Local\Microsoft\Office\16.0\MruServiceCache\a\Word\b",
                @"AppData\Local\Microsoft\OneNote\16.0\cache\1.bin",
                @"AppData\Local\Microsoft\OneNote\16.0\Backup\a\b.one",
                @"AppData\Roaming\Microsoft\Outlook\VbaProject.OTM",
                @"AppData\Local\Microsoft\Windows\INetCache\Content.Outlook\AB12\a.docx",
                @"AppData\Local\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\WV2Profile_tfw\IndexedDB\https_teams.microsoft.com_0.indexeddb.leveldb\1.ldb",
                @"AppData\Roaming\Microsoft\Teams\IndexedDB\https_teams.microsoft.com_0.indexeddb.leveldb\1.ldb",
                @"AppData\Local\Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\Settings\settings.dat",
                @"AppData\Roaming\Notion\notion.db",
                @"AppData\Roaming\Granola\Local Storage\leveldb\1.ldb",
                @"AppData\Local\Google\DriveFS\123\metadata_sqlite_db",
                @"AppData\Local\Google\DriveFS\Logs\drive_fs.txt",
                @"AppData\Local\Microsoft\Windows\Notifications\wpndatabase.db-wal"
            })
            {
                Assert.True(IsMatch(CollectionPaths.WindowsUserPatterns(profile), $@"{profile}\{path}"), path);
            }
            Assert.False(IsMatch(CollectionPaths.WindowsUserPatterns(profile), $@"{profile}\Documents\report.docx"));
            Assert.False(IsMatch(CollectionPaths.WindowsUserPatterns(profile), $@"{profile}\.claude\projects\a\1.jsonl"));
            Assert.False(IsMatch(CollectionPaths.WindowsUserPatterns(profile), $@"{profile}\AppData\Local\Microsoft\Outlook\a.ost"));
            Assert.False(IsMatch(CollectionPaths.WindowsUserPatterns(profile), $@"{profile}\AppData\Local\Google\DriveFS\123\content_cache\d1\d2\3"));
            Assert.False(IsMatch(CollectionPaths.WindowsUserPatterns(profile), $@"{profile}\AppData\Roaming\Thunderbird\Profiles\abc.default\ImapMail\INBOX"));
        }

        [Theory]
        [InlineData(@"C:\Windows\Prefetch\A.pf")]
        [InlineData(@"C:\Windows\System32\winevt\Logs\Security.evtx")]
        [InlineData(@"C:\Windows\System32\Tasks\Microsoft\Windows\task")]
        [InlineData(@"C:\Windows\System32\sru\SRUDB.dat")]
        [InlineData(@"C:\Windows\System32\LogFiles\W3SVC2\u_ex.log")]
        [InlineData(@"C:\Windows\System32\config\DEFAULT.LOG1")]
        [InlineData(@"C:\Windows\appcompat\Programs\Amcache.hve")]
        [InlineData(@"C:\Windows\appcompat\pca\PcaAppLaunchDic.txt")]
        [InlineData(@"C:\Windows\inf\setupapi.dev.log")]
        [InlineData(@"C:\Windows\inf\setupapi.dev.20261230_101010.log")]
        [InlineData(@"C:\Windows.old\Windows\System32\config\SYSTEM.LOG2")]
        [InlineData(@"C:\Windows.old\Users\jane\AppData\Local\Microsoft\Windows\UsrClass.dat")]
        [InlineData(@"C:\inetpub\logs\LogFiles\W3SVC1\u_ex.log")]
        [InlineData(@"C:\$Recycle.Bin\S-1-5-21\$IABC.txt")]
        [InlineData(@"D:\$Recycle.Bin\S-1-5-21\$IABC.txt")]
        [InlineData(@"C:\System Volume Information\Syscache.hve")]
        [InlineData(@"C:\System Volume Information\Syscache.hve.LOG1")]
        [InlineData(@"C:\System Volume Information\{3808876b-c176-4e48-b7ae-04046e6cc752}")]
        [InlineData(@"D:\System Volume Information\{a1b2c3d4-e5f6-7890-abcd-ef1234567890}{3808876b-c176-4e48-b7ae-04046e6cc752}")]
        [InlineData(@"C:\System Volume Information\SPP\SppCbsHiveStore\{a1b2c3d4-e5f6-7890-abcd-ef1234567890}_0001")]
        [InlineData(@"C:\System Volume Information\IndexerVolumeGuid", false)]
        [InlineData(@"C:\ProgramData\Microsoft\Windows\WER\ReportArchive\a\Report.wer")]
        [InlineData(@"C:\ProgramData\ScreenConnect Client (1a2b)\user.config")]
        [InlineData(@"C:\Program Files (x86)\TeamViewer\Connections_incoming.txt")]
        [InlineData(@"C:\Windows\System32\config\RegBack\SYSTEM")]
        [InlineData(@"C:\Windows\Panther\unattend.xml")]
        [InlineData(@"C:\inetpub\wwwroot\app\shell.aspx")]
        [InlineData(@"C:\inetpub\wwwroot\web.config")]
        [InlineData(@"C:\Program Files\Microsoft SQL Server\MSSQL16.X\MSSQL\Log\ERRORLOG.1")]
        [InlineData(@"C:\Program Files (x86)\ScreenConnect Client (1a2b)\app.config")]
        [InlineData(@"C:\Program Files (x86)\ATERA Networks\AteraAgent\Packages\a\log.txt")]
        [InlineData(@"C:\ProgramData\Microsoft\IntuneManagementExtension\Logs\AgentExecutor.log")]
        [InlineData(@"C:\Windows\appcompat\AIDD\a.db")]
        [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Scans\mpenginedb.db-wal")]
        [InlineData(@"C:\ProgramData\Microsoft\Windows\CapabilityAccessManager\CapabilityAccessManager.db-wal")]
        [InlineData(@"C:\Windows\PSEXEC-HOST-1A2B3C4D.key")]
        [InlineData(@"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\Temporary ASP.NET Files\root\a\b\App_Web_c.dll")]
        [InlineData(@"D:\Program Files\Microsoft\Exchange Server\V15\Logging\ECP\Server\a.log")]
        [InlineData(@"C:\Windows\System32\LogFiles\IN2612.log")]
        [InlineData(@"C:\ProgramData\Tailscale\Logs\a.txt")]
        [InlineData(@"D:\tools\netscan.xml")]
        [InlineData(@"C:\ProgramData\Microsoft\Search\Data\Applications\Windows\Windows.edb")]
        [InlineData(@"C:\ProgramData\Microsoft\Search\Data\Applications\Windows\Windows.db-wal")]
        [InlineData(@"C:\Program Files\WindowsApps\a_1.0_x64__b\AppxManifest.xml")]
        [InlineData(@"C:\Windows\System32\kernel32.dll", false)]
        [InlineData(@"C:\Windows\NTDS\ntds.dit", false)]
        public void TestWindowsPatterns(string path, bool collected = true)
        {
            Assert.Equal(collected, IsMatch(CollectionPaths.WindowsPatterns(@"C:\Windows", @"C:\ProgramData", "C:"), path));
        }

        [Theory]
        [InlineData("/private/etc/sudoers")]
        [InlineData("/private/var/log/system.log")]
        [InlineData("/private/var/protected/xprotect/db/XPdb-wal")]
        [InlineData("/private/var/db/dslocal/nodes/Default/users/a.plist")]
        [InlineData("/private/var/db/com.apple.xpc.launchd/disabled.plist")]
        [InlineData("/Library/LaunchDaemons/a.plist")]
        [InlineData("/System/Library/LaunchDaemons/a.plist")]
        [InlineData("/Library/Bluetooth/com.apple.MobileBluetooth.ledevices.paired.db")]
        [InlineData("/System/Volumes/Data/.fseventsd/1")]
        [InlineData("/Volumes/USB/.fseventsd/1")]
        [InlineData("/Users/a/.zsh_history")]
        [InlineData("/Users/a/.zsh_sessions/1.history")]
        [InlineData("/private/var/root/.ssh/authorized_keys")]
        [InlineData("/Users/a/Library/Preferences/ByHost/com.apple.Bluetooth.1.plist")]
        [InlineData("/Users/a/Library/Containers/b/Data/Library/Preferences/b.plist")]
        [InlineData("/Users/a/Library/Application Support/Google/Chrome/Profile 1/History")]
        [InlineData("/Users/a/Library/Application Support/Google/Chrome/Default/Extensions/b/1/manifest.json")]
        [InlineData("/Users/a/Library/Application Support/Microsoft Edge/Default/Secure Preferences")]
        [InlineData("/Users/a/Library/Application Support/Microsoft Edge/Default/Account Web Data")]
        [InlineData("/Users/a/Library/Application Support/Microsoft Edge/Default/DIPS")]
        [InlineData("/Users/a/Library/Application Support/Microsoft Edge/Default/Extensions/b/1/manifest.json")]
        [InlineData("/Users/a/Library/Application Support/BraveSoftware/Brave-Browser/Default/Sessions/Tabs_1")]
        [InlineData("/Users/a/Library/Application Support/BraveSoftware/Brave-Browser/Default/Network/TransportSecurity")]
        [InlineData("/Users/a/Library/Application Support/Firefox/Profiles/b/places.sqlite-wal")]
        [InlineData("/Users/a/Library/Application Support/Firefox/profiles.ini")]
        [InlineData("/Users/a/Library/Application Support/Firefox/Profiles/b/bookmarkbackups/bookmarks.jsonlz4")]
        [InlineData("/Users/a/Library/Application Support/Firefox/Profiles/b/sessionstore-backups/recovery.jsonlz4")]
        [InlineData("/Users/a/Library/Application Support/Firefox/Profiles/b/compatibility.ini")]
        [InlineData("/Users/a/Library/Saved Application State/com.apple.Terminal.savedState/data.data")]
        [InlineData("/Users/a/Library/Saved Application State/com.apple.Terminal.savedState/window_1.data")]
        [InlineData("/private/var/root/Library/Saved Application State/com.apple.Terminal.savedState/windows.plist")]
        [InlineData("/private/var/db/diagnostics/timesync/0000000000000001.timesync")]
        [InlineData("/private/var/db/uuidtext/01/23456789ABCDEF")]
        [InlineData("/System/Library/CoreServices/SystemVersion.plist")]
        [InlineData("/System/Volumes/Preboot/1234/System/Library/CoreServices/AdminUserRecoveryInfo.plist")]
        [InlineData("/System/Volumes/Preboot/1234/CryptoUserInfo.plist")]
        [InlineData("/System/Library/ScriptingAdditions/a.osax/Contents/Info.plist")]
        [InlineData("/Library/ScriptingAdditions/a.osax/Contents/MacOS/a")]
        [InlineData("/Users/a/Library/ScriptingAdditions/b.osax")]
        [InlineData("/private/var/nobody/Library/LaunchAgents/com.evil.plist")]
        [InlineData("/private/var/nobody/Library/Saved Application State/com.apple.Terminal.savedState/data.data")]
        [InlineData("/private/var/db/powerlog/Library/BatteryLife/CurrentPowerlog.PLSQL")]
        [InlineData("/private/var/db/powerlog/Library/BatteryLife/Archives/powerlog_2026.PLSQL.gz")]
        [InlineData("/private/var/wireless/Library/Databases/DataUsage.sqlite-wal")]
        [InlineData("/Users/a/.Trash/deleted.txt")]
        [InlineData("/Volumes/USB/.Trashes/501/deleted.txt")]
        [InlineData("/Users/a/Library/Mail/V10/1234/INBOX.mbox/Messages/1.emlx")]
        [InlineData("/Users/a/Library/Containers/com.apple.mail/Data/Library/Mail/V10/MailData/Accounts.plist")]
        [InlineData("/Users/a/.local/share/powershell/PSReadLine/ConsoleHost_history.txt")]
        [InlineData("/Users/a/.config/fish/config.fish")]
        [InlineData("/Users/a/.config/github-copilot/hosts.json")]
        [InlineData("/Users/a/Library/Application Support/Code/User/settings.json")]
        [InlineData("/Users/a/Library/Application Support/Cursor/User/globalStorage/state.vscdb")]
        [InlineData("/Users/a/Library/Logs/Kiro/main.log")]
        [InlineData("/Users/a/.vscode-server/extensions/extensions.json")]
        [InlineData("/Users/a/Library/Application Support/Claude/local-agent-mode/session.jsonl")]
        [InlineData("/Users/a/Library/Logs/Claude/mcp.log")]
        [InlineData("/Users/a/Library/Application Support/goose/sessions.db")]
        [InlineData("/Users/a/.config/amp/settings.json")]
        [InlineData("/Users/a/.factory/auth.json")]
        [InlineData("/Users/a/.moltbot/config.json")]
        [InlineData("/Users/a/Library/Application Support/Google/Chrome/Default/File System/000/p/00/00000000")]
        [InlineData("/Users/a/Library/Caches/Google/Chrome/Default/Cache/Cache_Data/f_000001")]
        [InlineData("/Users/a/Library/Caches/BraveSoftware/Brave-Browser/Default/Cache/data_0")]
        [InlineData("/Users/a/Library/Caches/Microsoft Edge/Default/Cache/data_0")]
        [InlineData("/Users/a/Library/Caches/Firefox/Profiles/abc/cache2/entries/123")]
        [InlineData("/Users/a/Library/Caches/com.apple.Safari/Cache.db")]
        [InlineData("/Users/a/Library/Containers/com.apple.Safari/Data/Library/Caches/com.apple.Safari/fsCachedData/1")]
        [InlineData("/usr/local/a/b.plist")]
        [InlineData("/Users/a/Library/Application Support/b/c.plist")]
        [InlineData("/System/Volumes/Data/a/b.plist")]
        [InlineData("/private/var/db/oah/a/b.aot")]
        [InlineData("/private/var/folders/a/b/0/com.apple.notificationcenter/db2/db-wal")]
        [InlineData("/Library/Google/Chrome/NativeMessagingHosts/a.json")]
        [InlineData("/Users/a/Library/Application Support/Telegram Desktop/tdata/a/b")]
        [InlineData("/private/tmp/a/b/c")]
        [InlineData("/Users/Shared/.a/b")]
        [InlineData("/Users/a/Library/.hidden")]
        [InlineData("/Library/a/b")]
        [InlineData("/Library/Spotlight/a.mdimporter/Contents/MacOS/a")]
        [InlineData("/Users/a/Library/QuickLook/a.qlgenerator/Contents/MacOS/a")]
        [InlineData("/Users/a/Library/Caches/com.evil/Cache.db-wal")]
        [InlineData("/Users/a/Library/Mail/V10/MailData/Envelope Index-wal")]
        [InlineData("/private/var/containers/Data/ProtectedSystem/1-2/Data/Library/Application Support/com.apple.TCC/TCC.db")]
        [InlineData("/System/Volumes/Update/restore.log")]
        [InlineData("/Users/a/Library/Application Support/Claude/claude_desktop_config.json")]
        [InlineData("/Users/a/Library/Application Support/Google/DriveFS/1/metadata_sqlite_db")]
        [InlineData("/Users/a/Library/Preferences/com.apple.LaunchServices.QuarantineEventsV2")]
        [InlineData("/Users/a/Library/Mail/PersistenceInfo.plist")]
        [InlineData("/Library/Preferences/Xsan/.xsanrc")]
        [InlineData("/Library/Managed Installs/application_usage.sqlite")]
        [InlineData("/System/Library/Fonts/a.plist", false)]
        [InlineData("/Users/a/Library/CloudStorage/OneDrive-b/report.docx", false)]
        [InlineData("/Users/a/Library/Application Support/Claude/vm_bundles/a/b.img", false)]
        [InlineData("/Users/a/.openclaw/agents/a/sessions/1.jsonl", false)]
        [InlineData("/Users/a/Library/Saved Application State/com.apple.TextEdit.savedState/other.bin", false)]
        [InlineData("/private/var/db/diagnostics/Persist/1.tracev3")]
        public void TestMacPatterns(string path, bool collected = true)
        {
            Assert.Equal(collected, IsMatch(CollectionPaths.MacPatterns, path));
        }

        [Theory]
        [InlineData("/etc/shadow")]
        [InlineData("/etc/cron.d/a")]
        [InlineData("/etc/apt/sources.list.d/a.sources")]
        [InlineData("/etc/ssh/sshd_config.d/a.conf")]
        [InlineData("/etc/X11/a")]
        [InlineData("/run/log/journal/1/system.journal")]
        [InlineData("/usr/lib/systemd/system/a.service")]
        [InlineData("/run/systemd/generator.late/a.service")]
        [InlineData("/usr/lib/x86_64-linux-gnu/security/pam_unix.so")]
        [InlineData("/usr/lib/x86_64-linux-gnu/libnss_a.so.2")]
        [InlineData("/proc/12/environ")]
        [InlineData("/sys/devices/pci0000:00/0000:00:14.0/usb1/1-2/serial")]
        [InlineData("/var/lib/bluetooth/00:11/22:33/info")]
        [InlineData("/home/a/.cache/obexd/photo.jpg")]
        [InlineData("/home/a/.bash_profile")]
        [InlineData("/home/DOMAIN/a/.ssh/id_rsa")]
        [InlineData("/var/lib/jenkins/.ssh/id_rsa")]
        [InlineData("/root/.viminfo")]
        [InlineData("/home/a/.config/microsoft-edge/Profile 1/Network/Cookies")]
        [InlineData("/home/a/.config/google-chrome/Local State")]
        [InlineData("/home/a/.config/google-chrome/Default/Secure Preferences")]
        [InlineData("/home/a/.config/google-chrome/Default/Account Web Data")]
        [InlineData("/home/a/.config/google-chrome/Default/DIPS")]
        [InlineData("/home/a/.config/BraveSoftware/Brave-Browser/Default/Sessions/Tabs_1")]
        [InlineData("/home/a/.config/BraveSoftware/Brave-Browser/Default/Extensions/b/1/manifest.json")]
        [InlineData("/home/a/.config/BraveSoftware/Brave-Browser/Default/Local Extension Settings/b/000003.log")]
        [InlineData("/home/a/.config/BraveSoftware/Brave-Browser/Default/Network/TransportSecurity")]
        [InlineData("/home/a/snap/chromium/common/chromium/Default/History-journal")]
        [InlineData("/home/a/.mozilla/firefox/b.default-release/places.sqlite-wal")]
        [InlineData("/home/a/.config/mozilla/firefox/b/key4.db")]
        [InlineData("/root/.config/google-chrome/Default/History")]
        [InlineData("/root/.mozilla/firefox/b.default/places.sqlite")]
        [InlineData("/home/a/.config/google-chrome/Default/Affiliation Database")]
        [InlineData("/home/a/.config/microsoft-edge/Default/WebAssistDatabase")]
        [InlineData("/home/a/.config/google-chrome/Default/File System/000/p/00/00000000")]
        [InlineData("/home/a/.mozilla/firefox/b.default/downloads.rdf")]
        [InlineData("/home/a/.local/share/Steam/config/htmlcache/Default/History")]
        [InlineData("/home/a/.local/share/konqueror/konq_history")]
        [InlineData("/home/a/.kde/share/config/konquerorrc")]
        [InlineData("/home/a/.cache/google-chrome/Default/Cache/Cache_Data/f_000001")]
        [InlineData("/home/a/.var/app/com.brave.Browser/cache/BraveSoftware/Brave-Browser/Default/Cache/data_0")]
        [InlineData("/home/a/snap/chromium/common/chromium/Default/Cache/data_0")]
        [InlineData("/home/a/.rhosts")]
        [InlineData("/home/a/.mail_aliases")]
        [InlineData("/home/a/.login_conf")]
        [InlineData("/home/a/.ngrok2/ngrok.yml")]
        [InlineData("/home/a/.thunderbird/abc.default/ImapMail/INBOX")]
        [InlineData("/home/a/.nx/config/player.cfg")]
        [InlineData("/home/a/.claude.json.backup")]
        [InlineData("/home/a/.claude/projects/repo/1.jsonl")]
        [InlineData("/home/a/.codex/sessions/2026/1.jsonl")]
        [InlineData("/home/a/.local/share/opencode/opencode.db")]
        [InlineData("/home/a/.local/state/opencode/state.json")]
        [InlineData("/home/a/.local/share/Block/goose/sessions.db")]
        [InlineData("/home/a/.config/amp/settings.json")]
        [InlineData("/home/a/.config/github-copilot/hosts.json")]
        [InlineData("/home/a/.config/Code/User/globalStorage/github.copilot-chat/state.json")]
        [InlineData("/home/a/.config/Cursor/User/globalStorage/state.vscdb")]
        [InlineData("/home/a/.factory/auth.json")]
        [InlineData("/home/a/.moltbot/config.json")]
        [InlineData("/opt/app/.env")]
        [InlineData("/var/log/.hidden/a")]
        [InlineData("/var/lib/systemd/linger/a")]
        [InlineData("/usr/lib/python3/dist-packages/a.pth")]
        [InlineData("/home/a/src/.git/hooks/post-checkout")]
        [InlineData("/home/a/src/.claude/settings.local.json")]
        [InlineData("/home/a/src/AGENTS.md")]
        [InlineData("/home/a/.local/share/klipper/history3.sqlite-wal")]
        [InlineData("/sysroot/ostree/deploy/a/deploy/b.0/etc/passwd")]
        [InlineData("/opt/runner/.credentials_rsaparams")]
        [InlineData("/etc/alternatives/java", false)]
        [InlineData("/proc/kcore", false)]
        [InlineData("/proc/kmsg", false)]
        [InlineData("/proc/12/mem", false)]
        [InlineData("/usr/bin/ls", false)]
        public void TestLinuxPatterns(string path, bool collected = true)
        {
            Assert.Equal(collected, IsMatch(CollectionPaths.LinuxPatterns, path));
        }
    }
}
