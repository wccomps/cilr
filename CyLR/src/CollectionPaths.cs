using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using Microsoft.Win32;
using DotNet.Globbing;
using System.Text.RegularExpressions;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("CyLRTests")]
namespace CyLR
{
    /// <summary>
    /// Class to handle functionality around file system scanning, pattern
    /// compilation, and providing targets to attempt collection.
    /// </summary>
    internal static class CollectionPaths
    {

        /// <summary>
        /// Method used to apply default and user specified patterns to files
        /// identified on the system.
        ///
        /// All paths and patterns are case insensitive. 
        /// </summary>
        /// <param name="arguments">User arguments provided at execution.</param>
        /// <param name="additionalPaths">Additional collection targets from the command line.</param>
        /// <param name="Usnjrnl">Whether or not to collect the $J.</param>
        /// <param name="logger">A logging object.</param>
        /// <param name="bundled">Config to use if none is given in the arguments, or null.</param>
        /// <param name="roots">Folders to scan, or null for the whole system.</param>
        /// <returns>
        /// List of distinct files to attempt collection of from a system. 
        /// This list is filtered by the default and custom patterns.
        /// </returns>
        public static List<string> GetPaths(Arguments arguments, List<string> additionalPaths, bool Usnjrnl, Logger logger,
            BundledConfig bundled = null, IEnumerable<string> roots = null)
        {
            // Init with additional paths provided as a parameter
            // Only supports static paths.
            var staticPaths = new List<string>(additionalPaths);

            // Init vars for glob, regex, and paths to collect
            var globPaths = new List<Glob>();
            var regexPaths = new List<Regex>();
            var collectionPaths = new List<string>();

            // Enable case insensitivity
            GlobOptions.Default.Evaluation.CaseInsensitive = true; 

            // Init base paths to scan for files and folders
            var basePaths = new List<string>();

            // Get listing of drives to scan based on platform
            if (roots != null)
            {
                basePaths.AddRange(roots);
            }
            else if (Platform.IsUnixLike())
            {
                basePaths.Add("/");  // Scan the entire root.
            } 
            else 
            {
                logger.debug("Enumerating volumes on system");
                DriveInfo[] allDrives = DriveInfo.GetDrives();
                foreach (DriveInfo d in allDrives)
                {
                    basePaths.Add(d.Name.ToString());
                }
                logger.debug(String.Format("Identified volumes: {0}", String.Join(", ", basePaths)));
            }


            // Load information from the CollectionFilePath if present and availble
            var customFileGiven = arguments.CollectionFilePath != ".";
            if (customFileGiven || bundled != null)
            {
                if (!customFileGiven || File.Exists(arguments.CollectionFilePath))
                {
                    logger.info(customFileGiven ? $"Using collection paths from {arguments.CollectionFilePath}" : "Using the collection paths bundled with this executable");
                    using (TextReader sr = customFileGiven ? new StreamReader(arguments.CollectionFilePath) : new StringReader(bundled.Config)){
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            // Skip lines starting with comment
                            if (line.StartsWith("#"))
                            {
                                continue;
                            }

                            // Skip blank lines
                            if (line.Length == 0)
                            {
                                continue;
                            }

                            // Skip paths without tab separator and report to user
                            if (! line.Contains("\t")){
                                logger.warn(String.Format("Excluding invalid path format \"{0}\"", line));
                                continue;
                            }

                            // Split into config components. Requires a definition and path, delimited by a tab
                            string[] pathParts = line.Split('\t');

                            var pathDef = pathParts[0].ToLower();
                            var pathData = Environment.ExpandEnvironmentVariables(pathParts[1]);

                            // Append the path to the proper list based on the definition
                            switch (pathDef)
                            {
                                case "static":
                                    staticPaths.Add(pathData);
                                    break;
                                case "glob":
                                    globPaths.AddRange(ParseGlobs(pathData));
                                    break;
                                case "regex":
                                    regexPaths.Add(new Regex(pathData));
                                    break;
                                case "force":
                                    collectionPaths.Add(pathData);
                                    break;
                                case "option":  // Handled by Arguments
                                    break;
                                default:
                                    logger.warn(String.Format("Excluding invalid path format \"{0}\"", line));
                                    break;
                            }
                        }
                    }
                }
                // Handle conditions where the file is not present.
                else
                {
                    logger.error(String.Format("Error: Could not find file: {0}",  arguments.CollectionFilePath));
                    throw new FileNotFoundException("Custom collection path file not found.", arguments.CollectionFilePath);
                }
            }

            // Load information provided at the command line as additional paths
            if (arguments.CollectionFiles != null)
            {
                logger.debug("Adding command line specified files");
                staticPaths.AddRange(arguments.CollectionFiles);
            }

            bool hasMacOSFolders = (Directory.Exists("/private") 
                && Directory.Exists("/Applications")
                && Directory.Exists("/Users"));

            if (customFileGiven ? arguments.CollectDefaults : bundled == null || bundled.CollectDefaults)
            {
                logger.debug("Enumerating patterns for default artifact collection");
                //This section will attempt to collect files or folder locations under each users profile by pulling their ProfilePath from the registry and adding it in front.
                //Add "defaultPaths.Add($@"{user.ProfilePath}" without the quotes in front of the file / path to be collected in each users profile.
                if (!Platform.IsUnixLike())
                {
                    logger.info("Windows platform detected");
                    // Define default paths
                    string systemRoot = Environment.ExpandEnvironmentVariables("%SYSTEMROOT%");
                    string programData = Environment.ExpandEnvironmentVariables("%PROGRAMDATA%");
                    string systemDrive = Environment.ExpandEnvironmentVariables("%SystemDrive%");
                    globPaths.AddRange(ParseGlobs(WindowsPatterns(systemRoot, programData, systemDrive)));

                    if (arguments.Installer)
                    {
                        globPaths.Add(Glob.Parse(systemRoot + @"\Installer\**"));
                    }

                    staticPaths.Add(@"%SYSTEMROOT%\SchedLgU.Txt");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\drivers\etc\hosts");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SAM");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SYSTEM");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SOFTWARE");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SECURITY");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SAM.LOG1");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SYSTEM.LOG1");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SOFTWARE.LOG1");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SECURITY.LOG1");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SAM.LOG2");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SYSTEM.LOG2");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SOFTWARE.LOG2");
                    staticPaths.Add(@"%SYSTEMROOT%\System32\config\SECURITY.LOG2");


                    // Send static filesystem artifacts to collectionPaths directly
                    foreach (var drive in GetNtfsDrives().Append(systemDrive).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        collectionPaths.Add(drive + @"\$LogFile");
                        collectionPaths.Add(drive + @"\$MFT");
                    }
                    // Add USN if enabled
                    if (Usnjrnl)
                    {
                        collectionPaths.Add(@"%SystemDrive%\$Extend\$UsnJrnl:$J");
                    }
    
                    // Expand envars for all staticPaths.
                    staticPaths = staticPaths.Select(Environment.ExpandEnvironmentVariables).ToList();
                    collectionPaths = collectionPaths.Select(Environment.ExpandEnvironmentVariables).ToList();
    
                    // Add user specific paths to static list.
                    var users = FindUsers().ToList();
                    // The first also finds profiles no longer in the registry, the second is SYSTEM in 32-bit programs
                    var profiles = new[] { systemDrive + @"\Users\*", systemRoot + @"\SysWOW64\config\systemprofile" }
                        .Concat(users.Select(user => user.ProfilePath)
                            .Where(path => !string.Equals(Path.GetDirectoryName(path), systemDrive + @"\Users", StringComparison.OrdinalIgnoreCase)));
                    globPaths.AddRange(profiles.SelectMany(profile => ParseGlobs(WindowsUserPatterns(profile))));
                    foreach (var user in users)
                    {

                        staticPaths.Add($@"{user.ProfilePath}\NTUSER.DAT");
                        staticPaths.Add($@"{user.ProfilePath}\NTUSER.DAT.LOG1");
                        staticPaths.Add($@"{user.ProfilePath}\NTUSER.DAT.LOG2");
                        staticPaths.Add($@"{user.ProfilePath}\AppData\Local\Microsoft\Windows\UsrClass.dat");
                        staticPaths.Add($@"{user.ProfilePath}\AppData\Local\Microsoft\Windows\UsrClass.dat.LOG1");
                        staticPaths.Add($@"{user.ProfilePath}\AppData\Local\Microsoft\Windows\UsrClass.dat.LOG2");
                    }
                }
                // Handle macOS platforms
                else if (Platform.IsUnixLike() && hasMacOSFolders)
                {
                    logger.info("macOS platform detected");
                    globPaths.AddRange(ParseGlobs(MacPatterns));
                } 
                // Handle Linux platforms
                else if (Platform.IsUnixLike())
                {
                    logger.info("Linux platform detected");

                    // Define default paths to collect
                    var defaultPaths = new List<string> 
                    {
                        // Super user
                        "/root/.ssh/config",
                        "/root/.ssh/known_hosts",
                        "/root/.ssh/authorized_keys",
                        "/root/.selected_editor",
                        "/root/.viminfo",
                        "/root/.lesshist",
                        "/root/.profile",
                        "/root/.selected_editor",

                        // Boot
                        "/boot/grub/grub.cfg",
                        "/boot/grub2/grub.cfg",

                        // Sys
                        "/sys/firmware/acpi/tables/DSDT",

                        // var
                        "/var/spool/anacron/cron.daily",
                        "/var/spool/anacron/cron.hourly",
                        "/var/spool/anacron/cron.weekly",
                        "/var/spool/anacron/cron.monthly",
                    };
                    staticPaths.AddRange(defaultPaths);

                    // Expand envars for all staticPaths.
                    staticPaths = staticPaths.Select(Environment.ExpandEnvironmentVariables).ToList();

                    globPaths.AddRange(ParseGlobs(LinuxPatterns));
                } 
                else 
                {
                    logger.error("Unsupported platform");
                    throw new PlatformNotSupportedException();
                }
            }

            var staticPathSet = new HashSet<string>(staticPaths, StringComparer.OrdinalIgnoreCase);

            // Get file system listing to populate collection paths
            logger.debug("Enumerating file systems and matching patterns");
            var num_paths_scanned = 0;
            void Collect(FileInfo file)
            {
                var size = GetSize(file);
                if (size > arguments.MaxFileSize)
                {
                    logger.warn($"Skipping '{file}', its {size >> 20} MB exceed --max-size");
                    return;
                }
                collectionPaths.Add(file.ToString());
            }
            var unreadable = 0;
            var skipped = roots == null ? GetFirmlinkTargets() : new HashSet<string>();
            foreach (var basePath in basePaths)
            {
                logger.debug(String.Format("Enumerating volume: {0}", basePath));
                foreach (var entry in WalkTree(basePath, skipped, () => unreadable++, logger))
                {
                    num_paths_scanned++;
                    // Convert to string for ease of comparison
                    var entryStr = entry.ToString();

                    // If found in the staticPaths list, add to the collection
                    if (staticPathSet.Contains(entryStr)){
                        Collect(entry);
                        continue;
                    }

                    // If not found in the static list, evaluate glob first
                    // as it is more efficient than regex
                    bool globFound = false;
                    foreach (var globPattern in globPaths)
                    {
                        try
                        {
                            globFound = globPattern.IsMatch(entryStr);
                        }
                        catch (System.Exception)
                        {
                            logger.error("Unknown globbing error encountered. Please report.");
                            throw;
                        }
                        if (globFound)
                        {
                            Collect(entry);
                            break; 
                        }
                    }

                    if (globFound)
                        continue;

                    // Lastly evaluate regex
                    bool regexFound = false;
                    foreach (var regexPattern in regexPaths)
                    {
                        try
                        {
                            regexFound = regexPattern.IsMatch(entryStr);
                        }
                        catch (System.Exception)
                        {
                            logger.error("Unknown regex error encountered. Please report.");
                            throw;
                        }
                        if (regexFound)
                        {
                            Collect(entry);
                            break;
                        }
                    }
    
                    if (regexFound)
                    {
                        continue;
                    }
                }
            }


            // Remove empty strings from custom paths
            if (collectionPaths.Any()){
                collectionPaths.RemoveAll(x => string.IsNullOrEmpty(x));
                collectionPaths = collectionPaths.Distinct(Platform.PathComparer).ToList();
            }
            if (unreadable > 0)
            {
                logger.warn($"{unreadable} folders could not be read, the collection may be incomplete.");
                if (OperatingSystem.IsMacOS())
                {
                    logger.warn("Folders reported as 'Operation not permitted' are blocked by macOS even for root. Give Full Disk Access to CILR and to the application or management agent starting it. System Integrity Protection keeps some folders unreadable regardless.");
                }
            }
            logger.info(String.Format("Scanned {0} paths", num_paths_scanned));
            logger.info(String.Format("Found {0} paths to collect", collectionPaths.Count));

            // Return paths to collect
            return collectionPaths;
        }

        internal static string[] WindowsPatterns(string systemRoot, string programData, string systemDrive)
        {
            return new[]
            {
                systemRoot + @"\{Tasks,Prefetch,SysWOW64\Tasks}\**",
                systemRoot + @"\System32\{sru,Tasks,GroupPolicy,dhcp,dns}\**",
                systemRoot + @"\System32\{winevt\Logs,wbem\Repository,wbem\AutoRecover,Microsoft\Protect}\**",
                systemRoot + @"\System32\config\{DEFAULT*,DRIVERS*,RegBack\**,TxR\**}",
                systemRoot + @"\System32\{WDI\LogFiles\StartupInfo\*,inetsrv\config\*.config,WindowsPowerShell\v1.0\*profile.ps1}",
                systemRoot + @"\{Panther,System32\Sysprep}\**\*unattend*.xml",
                systemRoot + @"\System32\LogFiles\{W3SVC*,HTTPERR,Firewall,SUM}\**",
                systemRoot + @"\appcompat\{Programs,pca,AIDD}\**",
                systemRoot + @"\inf\setupapi*.log",
                systemRoot + @"\SYSVOL\domain\Policies\**",
                systemDrive + @"\inetpub\logs\LogFiles\**",
                systemDrive + @"\inetpub\wwwroot\**\{*.as?x,web.config}",
                @"*:\$Recycle.Bin\**\$I*",
                @"*:\System Volume Information\{Syscache.hve*,*{3808876b-c176-4e48-b7ae-04046e6cc752},SPP\**}",

                // Kept after an upgrade
                systemDrive + @"\Windows.old\Windows\inf\setupapi*.log",
                systemDrive + @"\Windows.old\Windows\System32\config\{SAM,SECURITY,SOFTWARE,SYSTEM,DEFAULT}*",
                systemDrive + @"\Windows.old\Windows\System32\winevt\Logs\**",
                systemDrive + @"\Windows.old\Users\*\{NTUSER.DAT*,AppData\Local\Microsoft\Windows\UsrClass.dat*}",

                programData + @"\Microsoft\Windows\Start Menu\Programs\Startup\**",
                programData + @"\Microsoft\Windows\WER\**\*.wer",
                programData + @"\Microsoft\Windows Defender\{Support,Quarantine,Scans\History}\**",
                programData + @"\Microsoft\Windows Defender\Scans\mpenginedb.db*",
                programData + @"\Microsoft\Windows\{CapabilityAccessManager\*.db*,AppRepository\StateRepository-*.srd*,Hyper-V\data.vmcx}",
                programData + @"\Microsoft\Event Viewer\ExternalLogs\**",
                programData + @"\Microsoft\Search\Data\Applications\Windows\*",
                systemRoot + @"\{PSEXEC-*.key,Logs\MeasuredBoot\*.log,Setup\Scripts\*.cmd,System32\spool\prtprocs\x64\*.dll}",
                systemRoot + @"\System32\config\systemprofile\AppData\Local\Microsoft\Windows\CloudAPCache\**",
                systemRoot + @"\ServiceProfiles\LocalService\AppData\Local\Microsoft\Ngc\**",
                programData + @"\Microsoft\{Network\Downloader,Crypto,Wlansvc,Group Policy\History,IntuneManagementExtension\Logs}\**",
                systemDrive + @"\Program Files\PowerShell\*\*profile.ps1",
                systemDrive + @"\Program Files\WindowsApps\*\AppxManifest.xml",
                systemDrive + @"\Program Files*\Microsoft SQL Server\*\MSSQL\Log\ERRORLOG*",
                systemDrive + @"\Program Files\Microsoft\Exchange Server\V15\FrontEnd\HttpProxy\**\*.aspx",
                systemDrive + @"\Program Files\Microsoft Azure AD Sync\Data\**\ADSync*.?df",

                // Remote access
                programData + @"\{ssh,AnyDesk,ScreenConnect*,LogMeIn,ZohoMeeting\log,TightVNC\Server\Logs}\**",
                programData + @"\{JWrapper-Remote Access\**\*.log,RealVNC-Service\*.log*,Splashtop\Temp\log\*}",
                systemDrive + @"\Program Files*\TeamViewer\*.{log,txt}",
                systemDrive + @"\Program Files*\ScreenConnect*\{*.config,App_Data\*}",
                systemDrive + @"\Program Files*\Splashtop\Splashtop Remote\Server\log\*",
                systemDrive + @"\Program Files*\ATERA Networks\AteraAgent\Packages\*\log.txt",
                systemRoot + @"\Action1\*.log",
                programData + @"\{Tailscale\{Logs\**,server-state.conf*},netbird\*.{log,json}}",

                // Servers and products
                @"*:\Program Files\Microsoft\Exchange Server\V*\Logging\{ECP\Server,OABGeneratorLog,CmdletInfra\Powershell-Proxy\Http}\*",
                systemRoot + @"\Microsoft.NET\Framework*\v*\Temporary ASP.NET Files\**\{App_Web_*.dll,*.compiled}",
                @"*:\Program Files\Common Files\microsoft shared\Web Server Extensions\*\TEMPLATE\LAYOUTS\*.{aspx,js}",
                @"*:\Program Files\Update Services\LogFiles\*.log",
                systemRoot + @"\{System32\LogFiles\IN*.log,WID\Data\RaAcctDb*,AD FS\*.config}",
                @"*:\Program Files*\ScreenConnect\App_Extensions\**\*.{ashx,aspx}",
                @"*:\**\netscan.{xml,lic}",
            };
        }

        internal static string[] WindowsUserPatterns(string profile)
        {
            return new[]
            {
                profile + @"\AppData\Roaming\Microsoft\Windows\{Recent,Start Menu\Programs\Startup,PowerShell\PSReadLine}\**",
                profile + @"\{NTUSER.DAT*,AppData\Local\Microsoft\Windows\UsrClass.dat*}",
                profile + @"\AppData\Local\Microsoft\Windows\{WebCache,Explorer}\**",
                profile + @"\AppData\Local\Microsoft\Windows\Notifications\*.db*",
                profile + @"\AppData\Local\Microsoft\Windows\WER\**\*.wer",
                profile + @"\AppData\Local\ConnectedDevicesPlatform\**",
                profile + @"\AppData\Local\Microsoft\Terminal Server Client\Cache\**",
                profile + @"\AppData\Local\Microsoft\CLR_*\UsageLogs\*",
                profile + @"\AppData\Local\Microsoft\OneDrive\{logs,settings}\**",
                profile + @"\AppData\Local\Microsoft\Windows Terminal\*",
                profile + @"\AppData\Local\Packages\Microsoft.{WindowsNotepad,WindowsTerminal}*\LocalState\**",
                profile + @"\AppData\Local\Packages\Microsoft.MicrosoftStickyNotes*\LocalState\plum.sqlite*",
                profile + @"\AppData\Roaming\Microsoft\Sticky*Notes\*",
                profile + @"\AppData\Roaming\Microsoft\Office\Recent\**",
                profile + @"\Documents\**\PowerShell_transcript*",
                profile + @"\Documents\*PowerShell\*profile.ps1",
                profile + @"\AppData\LocalLow\Microsoft\CryptnetUrlCache\{MetaData,Content}\*",
                profile + @"\AppData\Local\{IconCache.db,Diagnostics\**,ElevatedDiagnostics\**,Temp\OneNote\**}",
                profile + @"\AppData\Local\Microsoft\Windows\{Clipboard\{Pinned,HistoryData}\**,Notifications\wpnidm\*}",
                profile + @"\AppData\Local\Microsoft\Windows\PowerShell\{StartupProfileData-*,ModuleAnalysisCache}",
                profile + @"\AppData\Local\Packages\*\SystemAppData\Helium\*.dat*",
                profile + @"\AppData\Local\Packages\*\Settings\settings.dat*",
                profile + @"\AppData\Local\Packages\MicrosoftWindows.Client.CBS_*\LocalState\Search\AppsIndex.db*",
                profile + @"\AppData\Local\Packages\Microsoft.ScreenSketch_*\TempState\Snips\*",
                profile + @"\AppData\Local\Packages\Microsoft.DesktopAppInstaller_*\LocalState\DiagOutputDir\*",
                profile + @"\AppData\Local\Packages\Microsoft.RemoteDesktop_*\LocalState\{RemoteDesktopData,Logs}\**",
                profile + @"\AppData\Local\Packages\Microsoft.YourPhone_*\LocalCache\{DeviceMetadataStorage.json,Indexed\**\*.db*}",
                profile + @"\AppData\Local\wslc\*.{yaml,json}",

                // Applications
                profile + @"\AppData\Local\Microsoft\OneDrive\ListSync\Business*\settings\*.db*",
                profile + @"\AppData\Local\{Microsoft\Office,Packages\Microsoft.Office.*}\**\{OfficeFileCache,TapCache,FileActivityStoreV3,aggmru,MruServiceCache,BackstageInAppNavCache}\**",
                profile + @"\AppData\Local\{Microsoft\OneNote,Packages\Microsoft.Office.OneNote_*\{LocalCache,LocalState}}\**",
                profile + @"\AppData\{Roaming\Microsoft\Outlook\*,Local\Microsoft\Outlook\RoamCache\**,Local\Microsoft\Olk\Attachments\**}",
                profile + @"\AppData\Local\Microsoft\Windows\INetCache\Content.{Outlook,MSO,Word}\**",
                profile + @"\AppData\Local\Packages\MSTeams_*\LocalCache\Microsoft\MSTeams\{Logs,EBWebView\**\{IndexedDB,Local Storage,Session Storage}}\**",
                profile + @"\AppData\Local\Packages\MSTeams_*\LocalCache\Microsoft\MSTeams\EBWebView\**\Cookies*",
                profile + @"\AppData\Roaming\Microsoft\Teams\{*,{IndexedDB,Local Storage,Session Storage,logs}\**,Network\Cookies*}",
                // Most Electron apps, including AI note takers
                profile + @"\AppData\Roaming\{*\{IndexedDB,Local Storage,Session Storage,logs}\**,{Granola,Notion,Krisp}\*}",
                profile + @"\AppData\Local\Microsoft\{Olk\**\UserSettings.json,Power Automate Desktop\Console\Workspace\**}",
                profile + @"\AppData\Local\{Google\DriveFS\{**\*{sqlite,.db}*,Logs\**},Dropbox\{info.json,instance*\*.db*},Box\Box\{logs,data}\**}",
                profile + @"\AppData\Roaming\Signal\{config.json,Local State,sql\db.sqlite*}",
                profile + @"\AppData\Roaming\{Zoom\data\**\*.{db,enksdb}*,Slack\storage\**,discord\Local?Storage\leveldb\*}",
                profile + @"\AppData\Roaming\Notepad++\{session.xml,backup\*}",

                // Browsers
                profile + @"\AppData\{Local,Roaming}\**\User Data*\**\{History,Cookies,Login Data,Web Data,Account Web Data,Bookmarks,Local State,Preferences,Secure Preferences,Favicons,Shortcuts,Top Sites,Visited Links,Media History,Network Action Predictor,DownloadMetadata,DIPS,Extension Cookies,Trust Tokens,QuotaManager,SyncData.sqlite3}*",
                profile + @"\AppData\{Local,Roaming}\**\User Data*\**\{Current Session,Current Tabs,Last Session,Last Tabs}",
                profile + @"\AppData\{Local,Roaming}\**\User Data*\**\Extensions\*\*\manifest.json",
                profile + @"\AppData\{Local,Roaming}\**\User Data*\**\{Sessions\*,Local Extension Settings\**,Network\{TransportSecurity,Network Persistent State,Reporting and NEL}*}",
                profile + @"\AppData\{Local,Roaming}\**\User Data*\**\IndexedDB\https_{chatgpt.com,claude.ai,gemini.google.com}_0.indexeddb.leveldb\*",
                profile + @"\AppData\Local\Microsoft\Edge*\User Data\**\Collections\collectionsSQLite*",
                profile + @"\AppData\Local\Microsoft\Edge*\User Data\**\WebAssistDatabase*",
                profile + @"\AppData\Local\Packages\TheBrowserCompany.Arc_*\LocalCache\Local\Arc\{Storable*.json,com*.plist}",
                profile + @"\AppData\Local\Temp\QuickAssist\EBWebView\Default\{History*,Secure Preferences,Network Action Predictor*,Network\DIPS*,Session Storage\*}",
                profile + @"\AppData\Roaming\Opera Software\**\{History,Cookies,Login Data,Web Data,Account Web Data,Bookmarks,Local State,Preferences,Secure Preferences,Favicons,Shortcuts,Top Sites,Visited Links,Media History,Network Action Predictor,DIPS,Extension Cookies,Trust Tokens,QuotaManager,SyncData.sqlite3}*",
                profile + @"\AppData\Roaming\Opera Software\**\{Sessions\*,Extensions\*\*\manifest.json,Local Extension Settings\**,Network\{TransportSecurity,Network Persistent State,Reporting and NEL}*}",
                profile + @"\AppData\Roaming\{Mozilla\Firefox,librewolf,Waterfox,zen,Floorp,Mullvad\MullvadBrowser,Moonchild Productions\Pale Moon,Moonchild Productions\Basilisk,Basilisk-Dev\Basilisk}\{profiles.ini,installs.ini,Profiles\**}",
                profile + @"\**\TorBrowser\Data\Browser\**",
                profile + @"\AppData\{Local,Roaming}\Microsoft\Internet Explorer\**",
                profile + @"\AppData\Local\Microsoft\Windows\{History,Cookies,IEDownloadHistory,INetCookies}\**",
                profile + @"\AppData\Local\Packages\Microsoft.MicrosoftEdge_*\AC\MicrosoftEdge\**",

                // Credentials
                profile + @"\AppData\*\Microsoft\{Credentials,Vault,Protect,Crypto}\**",
                profile + @"\AppData\Local\Microsoft\{TokenBroker,IdentityCache}\**",
                profile + @"\AppData\Local\Packages\Microsoft.AAD.BrokerPlugin_*\LocalState\**",
                profile + @"\.azure\commands\*",
                profile + @"\AppData\Local\Microsoft\Remote Desktop Connection Manager\*",
                profile + @"\AppData\Roaming\{gcloud,GitHub CLI,KeePass,Bitwarden}\*",
                profile + @"\AppData\Local\Packages\8bitSolutionsLLC.bitwardendesktop_*\LocalCache\Roaming\Bitwarden\*",
                profile + @"\{.ssh,.aws,.azure,.kube,.docker}\*",
                profile + @"\{.*,**\*.kdbx,Documents\**\*.rdg}",

                // Remote access
                profile + @"\AppData\Roaming\{AnyDesk,RustDesk,TeamViewer,rclone,FileZilla,mRemoteNG}\**",
                profile + @"\{AppData\Roaming\WinSCP.ini,.config\rclone\*,Documents\ConnectWiseControl\**,AppData\Local\ZohoMeeting\log\**}",
                profile + @"\{.vscode\cli,.vscode-cli}\*.{json,log}",
                profile + @"\{.cloudflared\*,.ngrok2\ngrok.yml,AppData\Local\ngrok\ngrok.yml,AppData\Local\Temp\Tailscale\*.log}",
                profile + @"\AppData\Local\Temp\*.megatools.cache",

                // AI agents
                profile + @"\{.claude\*,.codex\*,AppData\Local\Claude\Logs\*}",
                profile + @"\AppData\{Roaming,Local\Packages\*Claude_*\LocalCache\Roaming}\Claude\*.json",
                profile + @"\{.cursor\{*.json,rules\**},.copilot\{*.json,hooks\**,logs\**},.gemini\*.json,.config\opencode\*,.local\share\opencode\auth.json}",
                profile + @"\{.lmstudio\{conversations,server-logs}\**,.ollama\{history,logs\*},AppData\Local\Ollama\*.log}",
                profile + @"\.openclaw\{*,cron\**,skills\**,credentials\**,devices\**,identity\**}",
            };
        }

        internal static readonly string[] MacPatterns =
        {
            // System
            "/private/etc/**",
            "/private/var/{log,at,audit,protected/xprotect,networkd/db,spool/cups}/**",
            "/private/var/db/{dslocal,lockdown,biome,CoreDuet,SystemPolicyConfiguration,com.apple.backgroundtaskmanagement,oah,dhcpclient,RemoteManagement,analyticsd,ManagedConfigurationFiles,SystemKeys,emondClients}/**",
            "/private/var/db/{SystemKey,auth.db*,volinfo.database,diagnostics/*.log,diagnostics/**/*.tracev3,diagnostics/timesync/**,uuidtext/**}",
            "/private/var/folders/*/*/*/{com.apple.notificationcenter/db2/db*,com.apple.ScreenTimeAgent/Store/**}",
            "/private/var/folders/*/*/C/com.apple.QuickLook.thumbnailcache/{index.sqlite,cloudthumbnails.db}*",
            // Per-user TCC.db from macOS 27
            "/private/var/containers/Data/ProtectedSystem/*/Data/Library/Application Support/com.apple.TCC/**",
            "/System/Volumes/{Update/restore.log,Preboot/*/cryptex1/current/SystemVersion.plist}",
            "/System/Library/CoreServices/SystemVersion.plist",
            "/System/Volumes/Preboot/**/{AdminUserRecoveryInfo,CryptoUserInfo}.plist",
            "/private/var/db/powerlog/Library/BatteryLife/{CurrentPowerlog.PLSQL*,Archives/*.PLSQL.gz}",
            "/private/var/wireless/Library/Databases/DataUsage.sqlite*",
            "{/System,,/Users/*,/private/var/*}/Library/ScriptingAdditions/**",
            "/{opt/homebrew,usr/local}/Cellar/*/*/INSTALL_RECEIPT.json",
            // All but the sealed part of /System
            "{,/[!sS]*/**,/System/Volumes/Data/**}/*.plist",
            "/private/var/run/{utmpx,resolv.conf}",
            "/private/{tmp,var/tmp,tftpboot}/**",
            "/Library/{.*,*/*,*/*/.*,Application Support/*/*}",
            "/Library/Application Support/{JAMF/tmp/*,JAMF/usage_reports/**,ClaudeCode/**}",
            "/Users/Shared/{*,*/*,.*/**}",
            "/Library/{Security/SecurityAgentPlugins,Scripts/Folder Action Scripts}/**",
            "**/NativeMessagingHosts/*",
            "{,/Users/*,/private/var/root}/Library/{PreferencePanes,Spotlight,QuickLook,Screen Savers,ColorPickers,Audio/Plug-Ins/HAL}/**",
            "/usr/local/{etc/periodic/**,bin/amstoold}",
            "/{private/var/install/*,Library/Apple/usr/libexec/finish_demo_restore}",
            "/Applications/*.app/Contents/{PlugIns/*.docktileplugin/**,MacOS/.*}",
            "{/System,}/Library/{LaunchAgents,LaunchDaemons,StartupItems}/**",
            "/Library/{Bluetooth,Keychains,Logs,Managed Preferences,PrivilegedHelperTools}/**",
            "/Library/Application Support/com.apple.TCC/**",
            "{,/System/Volumes/Data,/Volumes/*}/.fseventsd/**",

            // Users
            "/{Users/*,private/var/root}/.*",
            "/{Users/*,private/var/root}/{.zsh_sessions,.bash_sessions,.ssh,.aws}/**",
            "/{Users/*,private/var/root}/{.azure,.kube,.docker,.claude,.codex}/*",
            "/{Users/*,private/var/root}/.config/{fish,gh,gcloud,rclone}/*",
            "/{Users/*,private/var/root}/Library/{Biome,Cookies,Keychains,LaunchAgents,Logs,Safari,Shortcuts,Calendars,HTTPStorages}/**",
            "/private/var/*/Library/LaunchAgents/**",
            "/{Users/*,private/var/*}/Library/Saved Application State/**/{data.data,windows.plist,window_*.data}",
            "/{Users/*,private/var/root}/.Trash/**",
            "/Volumes/*/.Trashes/**",
            "/{Users/*,private/var/root}/Library/Containers/com.apple.Safari/Data/Library/{Cookies,Safari}/**",
            "/{Users/*,private/var/root}/Library/{Messages/chat.db*,Updates/**,Scripts/Folder Action Scripts/**}",
            "/{Users/*,private/var/root}/Library/Group Containers/{group.com.apple.usernoted/db2/db*,group.com.apple.notes/NoteStore.sqlite*,group.com.apple.spotlight/*}",
            "/{Users/*,private/var/root}/Library/Daemon Containers/*/Data/AgentSessionKit/*.sqlite*",
            "/{Users/*,private/var/root}/{.local/*,.local/share/fish/*,.githooks/*,.kiro/settings/*,.cursor/*,.Trash/.DS_Store,.vim/plugin/**}",
            "/{Users/*,private/var/root}/Library/Application Support/{com.apple.TCC,com.apple.sharedfilelist,com.apple.backgroundtaskmanagementagent,com.apple.spotlight*,com.apple.ScreenTimeAgent,Knowledge,.*}/**",
            "/{Users/*,private/var/root}/Library/{Application Support,Containers/com.bitwarden.desktop/Data/Library/Application Support}/Bitwarden/*",
            "/{Users/*,private/var/root}/Library/Application Support/{Telegram Desktop/tdata/{*,*/*},*/User/globalStorage/state.vscdb*}",

            // Common places to stage malware
            "/{Users/*,private/var/root}/Library/{*,Services/*,Google/*,Metadata/*,Caches/*,Caches/GameKit/*,com.apple.*/*,Fonts/*.app/**,Preferences/**}",
            "/{Users/*,private/var/root}/Library/{Containers/*/*,Containers/*/Data/Library/*,Caches/com.apple.*/*.app/**}",
            "/{Users/*,private/var/root}/Library/Application Support/{*,*/.*,*/*.sh,com.apple.*/*.app/**,Google/GoogleUpdate.app/**}",
            "/{Users/*,private/var/root}/{Public/**,.cache/{.*,com.apple.*}/**,.config/{.*,*/*.json},.local/bin/**,.local/share/*/.config/**}",

            // Activity and accounts
            "/{Users/*,private/var/root}/Library/{Accounts/Accounts*.sqlite*,PersonalizationPortrait/PPSQLDatabase.db*,Assistant/SiriAnalytics.db*}",
            "/{Users/*,private/var/root}/Library/IntelligencePlatform/{graph.db*,ontology.db*,Artifacts/internal/views.db*}",
            "/{Users/*,private/var/root}/Library/Group Containers/group.com.apple.calendar/Calendar.sqlitedb*",
            "/{Users/*,private/var/root}/Library/Containers/com.apple.{corerecents.recentsd/Data/Library/Recents/Recents*,Maps/Data/Maps/MapsSync_0.0.1*}",
            "/{Users/*,private/var/root}/Library/Containers/com.apple.{TextEdit/Data/Library/Autosave Information,Stickies/Data/Library/Stickies}/**",
            "/{Users/*,private/var/root}/Library/Application Support/{com.apple.akd/*.db*,CallHistoryDB/**,FaceTime/FaceTime.sqlite3*}",
            "/{Users/*,private/var/root}/Library/Mail/**",
            "/{Users/*,private/var/root}/Library/Containers/com.apple.mail/Data/Library/Mail/**",
            "/{Users/*,private/var/root}/Library/{Caches/*/Cache.db*,**/ResourceLoadStatistics/observations.db*}",

            // Applications
            "/{Users/*,private/var/root}/Library/Application Support/{FileProvider/*/database/db*,CloudDocs/session/db/*.db*,OneDrive/**}",
            "/{Users/*,private/var/root}/Library/Application Support/Google/DriveFS/{**/*.db*,*/metadata_sqlite_db*,Logs/*}",
            "/{Users/*,private/var/root}/Library/Caches/com.apple.CloudTelemetry/**/cache.db*",
            "/{Users/*,private/var/root}/Library/Containers/com.microsoft.OneDrive-mac/Data/Library/Logs/**",
            "/{Users/*,private/var/root}/Library/Group Containers/group.net.whatsapp.WhatsApp.shared/*.sqlite*",
            "/{Users/*,private/var/root}/Library/Application Support/{Signal/{config.json,sql/db.sqlite*},{Slack,discord}/Local Storage/leveldb/**,Slack/storage/**}",
            "/{Users/*,private/var/root}/Library/Containers/com.tinyspeck.slackmacgap/Data/Library/Application Support/Slack/storage/**",
            "/{Users/*,private/var/root}/{.anydesk/**,.anydesk_ad_*/**,.iterm2/*.json,.local/share/atuin/history.db*}",
            "/{Users/*,private/var/root}/Library/Application Support/iTerm2/{DynamicProfiles,SavedState,Scripts}/**",

            // Shells & IDEs
            "/{Users/*,private/var/root}/.local/share/{powershell/PSReadLine,xonsh,elvish,ion}/**",
            "/{Users/*,private/var/root}/.config/{powershell,fish,elvish,ion,oil,filezilla,goose,github-copilot,tigervnc}/**",
            "/{Users/*,private/var/root}/Library/Application Support/{Code/User,Cursor/{User,logs},Kiro/{User,logs}}/**",
            "/{Users/*,private/var/root}/Library/Logs/Kiro/**",
            "/{Users/*,private/var/root}/{.vscode-server/{data/{logs,Machine,User}/**,extensions/extensions.json},.vscode-insiders/extensions/extensions.json}",

            // AI agents
            "/{Users/*,private/var/root}/Library/Application Support/{Claude/*.json*,Claude/Claude Extensions/*/manifest.json,Claude/Claude Extensions Settings/*,Claude-3p/*.json,*/User/mcp.json}",
            "/{Users/*,private/var/root}/Library/Application Support/Claude/**/{*.{jsonl,json,md,yaml,yml,toml,ldb,log,old,pem,db,sqlite,sqlite3,audit-key},*-{journal,wal},LOG*,MANIFEST*,Cookies*,Local State,Preferences,Trust Tokens*,ant-did,Network Persistent State,vmIP}",
            "/{Users/*,private/var/root}/Library/Logs/Claude/**",
            "/{Users/*,private/var/root}/Library/Application Support/goose/**",
            "/{Users/*,private/var/root}/Library/Application Support/{Claude,Codex}/**/{IndexedDB,Local Storage,Session Storage,WebStorage}/**",
            "/{Users/*,private/var/root}/{.ollama/{history,logs/*},.lmstudio/{conversations,server-logs}/**,Library/Application Support/Ollama/db.sqlite*}",
            "/{Users/*,private/var/root}/{.openclaw/{*,cron/**,skills/**,credentials/**,devices/**,identity/**},.hermes/{*.json,*.yaml,logs/*},.local/share/opencode/auth.json}",
            "/{Users/*,private/var/root}/{.gemini/*.json,.copilot/{*.json,hooks/**,logs/**},.config/opencode/*,.config/container/config.toml}",
            "/{Users/*,private/var/root}/{.config/claude,.config/amp,.local/share/amp,.config/manicode*,.factory,.local/share/kilo,.config/kilo,.kimi,.pi,.qwen,.clawdbot,.moltbot,.moldbot}/**",

            // Browsers
            "/{Users/*,private/var/root}/Library/Application Support/**/{History,Cookies,Login Data,Web Data,Account Web Data,Bookmarks,Local State,Preferences,Secure Preferences,Favicons,Shortcuts,Top Sites,Visited Links,Media History,Network Action Predictor,DIPS,Extension Cookies,Trust Tokens,QuotaManager,SyncData.sqlite3}*",
            "/{Users/*,private/var/root}/Library/Application Support/**/{Sessions/*,Extensions/*/*/manifest.json,Local Extension Settings/**,Network/{TransportSecurity,Network Persistent State,Reporting and NEL}*}",
            "**/Library/*Support/Google/Chrome/*/{*,Extensions/**}",
            "**/{places,downloads}.sqlite*",
            "/{Users/*,private/var/root}/Library/Application Support/Firefox/{profiles.ini,installs.ini,Profiles/**}",
            "/{Users/*,private/var/root}/Library/Application Support/{Google/Chrome,Chromium,BraveSoftware/Brave-Browser,Microsoft Edge,*Opera,Vivaldi}/**/File System/**",
            "/{Users/*,private/var/root}/Library/Caches/{Google/Chrome,Chromium,BraveSoftware/Brave-Browser,Microsoft Edge,Firefox,com.operasoftware.Opera,com.apple.Safari,Vivaldi}/**",
            "/{Users/*,private/var/root}/Library/Containers/com.apple.Safari/Data/Library/Caches/com.apple.Safari/**",
        };

        internal static readonly string[] LinuxPatterns =
        {
            // Links in /etc/alternatives lead to large programs
            "/etc/{*,[!a]*/**,a[!l]*/**}",

            // Logs and logins
            "/{var,run}/log/**",
            "/run/utmp",
            "/run/systemd/{sessions,users}/*",
            "/var/lib/{lastlog,wtmpdb}/*",

            // Persistence
            "/var/spool/{at,cron,anacron}/**",
            "/{usr/lib,usr/local/lib,run,lib}/systemd/{system,user,transient,portables,system.attached,*generator*,system-sleep,system-shutdown}/**",
            "/run/user/*/systemd/{transient,generator*}/**",
            "/{usr/lib,usr/local/lib,run,lib}/{modprobe.d,modules-load.d,tmpfiles.d,udev/rules.d,userdb,credstore*,systemd/resolve/static.d}/**",
            "/{usr/lib,lib}/udev/*",
            "/run/credentials/**",
            "/var/lib/systemd/{linger,home,timers,pstore}/**",
            "/var/lib/systemd/credential.secret",
            "/var/lib/capsules/*/.config/**",
            "/usr/share/{dbus-1,polkit-1}/**",
            "/usr/lib/NetworkManager/dispatcher.d/**",
            "/usr/lib*/**/{pam_*,libnss_*,ld-*,.*}.so*",
            "/usr/{bin,share}/.*/**",
            "/usr/lib/{**/dnf-plugins,yum-plugins,dracut}/**",
            "/**/{site,dist}-packages/*.pth",
            "/**/{site,user}customize.py",
            "/**/.git/hooks/*",

            // Processes, kernel and network
            "/proc/*/{cmdline,environ,maps,status,stat,stack}",
            "/proc/1/net/{tcp,udp,unix,arp}*",
            "/proc/{modules,mounts}",
            "/proc/sys/kernel/{tainted,core_pattern,modprobe}",
            "/proc/sys/fs/binfmt_misc/*",
            "/run/*.{pid,lock}",
            "/sys/fs/pstore/*",
            "/sys/kernel/security/{tpm0/binary_bios_measurements,integrity/ima/*_runtime_measurements}",
            "/boot/{**/grub.cfg,loader/entries/*,efi/EFI/**/*.efi}",

            // Devices
            "/run/{udev/data,udisks2}/*",
            "/proc/bus/input/devices",
            "/sys/devices/**/usb*/**/{idVendor,idProduct,serial,manufacturer,product}",
            "/var/lib/{bluetooth,udisks2,upower}/**",
            "/{home/**,root}/.cache/obexd/**",

            // Packages
            "/var/lib/dpkg/{status,info/*.{preinst,postinst,md5sums}}",
            "/{var/lib/rpm,usr/lib/sysimage/rpm,usr/lib/sysimage/libdnf5}/**",
            "/var/lib/dnf/history.sqlite*",
            "/{lib,usr/lib}/apk/db/installed",
            "/var/lib/pacman/local/*/{desc,install,mtree}",
            "/var/lib/snapd/{state.json,sequence/*}",
            "/{var/lib,home/**/.local/share}/flatpak/overrides/*",
            "/{,sysroot/}ostree/deploy/*/deploy/{*.origin,*/etc/**}",

            // Services
            "/var/lib/{NetworkManager,cloud,tailscale,dhcp,dhclient,samba/private,sss/db,sss/secrets,polkit-1}/**",
            "/run/cloud-init/*.log",
            "/var/lib/{amazon/ssm,waagent/custom-script/download,waagent/run-command/download,GuestConfig/*_logs}/**",
            "/var/lib/google_osconfig_agent/*.state",
            "/var/opt/{azcmagent/log/*,microsoft/scx/tmp/**}",
            "/var/lib/{postgresql,pgsql}/.*history*",
            "/var/lib/zerotier-one/*.conf",
            "/var/www/**/*.{php,phtml,phar,cgi,pl}",
            "/{var/lib/tomcat*/webapps/**/*.{war,jsp},var/cache/tomcat*/Catalina/**}",
            "/var/cache/cups/**",
            "/{tmp,var/tmp,dev/shm}/**",

            // Containers
            "/var/lib/docker/{containers/*/*.json,image/*/repositories.json,image/*/layerdb/mounts/*/*}",
            "/run/containerd/io.containerd.runtime.v2.task/*/*/config.json",
            "/var/lib/containerd/io.containerd.metadata.v1.bolt/meta.db",
            "/{var/lib,home/**/.local/share}/containers/storage/overlay-containers/*/userdata/config.json",
            "/run/user/*/containers/auth.json",
            "/var/lib/kubelet/{config.yaml,pki/**,pods/*/volumes/kubernetes.io~projected/**}",
            "/var/lib/rancher/{*/server/manifests/**,*/agent/pod-manifests/**,k3s/server/token}",

            // Secrets and planted agent instructions
            "/**/{.env*,wp-config.php,.htpasswd,*.keytab,*.tfstate,*.kdbx}",
            "/**/{.credentials,.credentials_rsaparams,.runner,_diag/Runner_*,_diag/Worker_*}",
            "/**/.{claude,gemini,cursor,vscode}/{settings*.json,tasks.json,mcp.json,*.js,*.mjs,rules/*}",
            "/**/{.mcp.json,.cursorrules,.windsurfrules,AGENTS.md,CLAUDE.md,copilot-instructions.md}",

            // Users
            "/{home/**,root,var/lib/*,srv/**,opt/**}/.ssh/*",
            "/{home/**,root}/.{bash,zsh,zprofile,zlogin,profile,less,netrc,pgpass,gitconfig,git-credentials,vault-token,x,tmux.conf,forward,dbshell,anydesk}*",
            "/{home/**,root}/{.*history*,.*rc,.*_logout,.viminfo,.selected_editor,.wget-hsts,.rhosts,.mail_aliases,.login,.login_conf}",
            "/home/*/.identity",
            "/{home/**,root}/.config/{systemd,autostart*,fish,gh,rclone,ngrok,goose}/**",
            "/{home/**,root}/.config/{git/config,krdpserverrc}",
            "/{home/**,root}/{.config/gcloud,.azure,.kube,.docker}/*",
            "/{home/**,root}/{.aws,.gnupg,.anydesk,.vnc,.cloudflared,.vim/plugin,.ngrok2,.dropbox,.googleearth,.jenkins,.SynologyDrive,.steam,.ViberPC,.thunderbird,.thinlinc,.nx/config,.aspera/connect,.cloudflare-warp,cloudflare-warp}/**",
            "/{home/**,root}/.local/share/{fish/fish_history*,powershell/PSReadLine/*}",
            "/{home/**,root}/.local/{state/lesshst,share/{systemd,dbus-1,logs/RustDesk}/**}",
            "/{home/**,root}/.mongodb/mongosh/mongosh_repl_history",
            "/{home/**,root}/.npm/{_logs/*,_cacache/index-v5/**}",
            "/{home/**,root}/.cargo/{.crates.toml,.crates2.json,config.toml,credentials.toml}",
            "/home/**/{.vscode-server/data/logs/**,.vscode*/extensions/extensions.json}",
            "/opt/screenconnect-*/**/*.log",

            // Desktop
            "/{home/**,root}/.local/share/{keyrings,kwalletd,klipper,gnome-shell,gnome-remote-desktop,RecentDocuments,gvfs-metadata,Trash/info}/**",
            "/{home/**,root}/.local/share/kactivitymanagerd/resources/database*",
            "/home/**/{recently-used.xbel,.zoom/logs/*}",

            // AI agents
            "/{home/**,root}/{.claude.json{,.backup},.lmstudio/{conversations,server-logs,credentials}/**,.ollama/{history,logs/*}}",
            "/{home/**,root}/{.claude,.codex,.factory,.kimi,.kiro,.pi,.qwen,.clawdbot,.moltbot,.moldbot}/**",
            "/{home/**,root}/.openclaw/{*,cron/**,subagents/*,workspace/**/*.md,skills/**,credentials/**,devices/**,identity/**}",
            "/{home/**,root}/.hermes/{*.json,*.yaml,logs/*}",
            "/{home/**,root}/.copilot/{*.json,hooks/**,logs/**}",
            "/{home/**,root}/.local/{share/{opencode,goose,Block/goose,amp,kilo},state/opencode}/**",
            "/{home/**,root}/.config/{claude,amp,manicode*,kilo,github-copilot,opencode}/**",
            "/{home/**,root}/.config/{Code/User/{workspaceStorage/*/chatSessions/*,globalStorage/{emptyWindowChatSessions,transferredChatSessions,github.copilot-chat}/**},Cursor/{User,logs}/**}",

            // Browsers
            "/{home/**,root}/{.config,snap,.var/app}/**/{History,Cookies,Login Data,Web Data,Account Web Data,Bookmarks,Local State,Shortcuts,Top,Visited,Preferences,Secure Preferences,DIPS,Favicons,Media History,Network Action Predictor,Trust Tokens,QuotaManager,SyncData.sqlite3,Affiliation Database,WebAssistDatabase}*",
            "/{home/**,root}/{.config,snap,.var/app}/**/{Sessions/*,Extensions/*/*/manifest.json,Local Extension Settings/**,File System/**,Network/{TransportSecurity,Network Persistent State,Reporting and NEL}*}",
            "/{home/*,root}/.config/google-chrome/*/{Last*,Extensions/**}",
            "/{home/**,root}/**/firefox/*/**/{*.sqlite*,*.json,*.jsonlz4,*.txt,*.db*,prefs.js,downloads.rdf}",
            "/{home/**,root}/.local/share/Steam/config/htmlcache/**/{History,Cookies,Login Data,Web Data,Bookmarks,Preferences,SecurePreferences,Favicons,Shortcuts,Top Sites,Visited Links,Media History,Network Action Predictor,Network Persistent State,Reporting and NEL,DownloadMetadata,Extension Cookies,Trust Tokens,QuotaManager,SyncData.sqlite3}*",
            "/{home/**,root}/.local/share/Steam/config/htmlcache/{Extensions,File System,Sessions}/**",
            "/{home/**,root}/.local/share/konqueror/**",
            "/{home/**,root}/.kde/share/{apps/{konqueror,kcookiejar}/**,config/konquerorrc}",
            "/{home/**,root}/.cache/{BraveSoftware/Brave-Browser,google-chrome,microsoft-edge,mozilla/firefox,opera,vivaldi,kioexec,konqueror}/**",
            "/{home/**,root}/{.var/app/*/cache,snap/*/common/.cache}/{BraveSoftware/Brave-Browser,google-chrome,chromium,microsoft-edge,mozilla/firefox,opera,vivaldi}/**",
            "/{home/**,root}/snap/chromium/common/chromium/Default/Cache/**",
        };

        private static long GetSize(FileInfo file)
        {
            try
            {
                return ((file.ResolveLinkTarget(true) ?? file) as FileInfo)?.Length ?? 0;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return 0;
            }
        }

        internal static IEnumerable<Glob> ParseGlobs(params string[] patterns)
        {
            return patterns.SelectMany(ExpandBraces).Select(Glob.Parse);
        }

        /// <summary>Drives such as C: which have an $MFT.</summary>
        [SupportedOSPlatform("windows")]
        private static IEnumerable<string> GetNtfsDrives()
        {
            return DriveInfo.GetDrives()
                .Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady && drive.DriveFormat == "NTFS")
                .Select(drive => drive.Name.TrimEnd('\\'));
        }

        /// <summary>Expands {a,b} as a shell does. Braces without a comma, such as GUIDs, are kept.</summary>
        internal static IEnumerable<string> ExpandBraces(string pattern)
        {
            for (var start = 0; start < pattern.Length; start++)
            {
                start = SkipCharacterList(pattern, start);
                if (pattern[start] != '{') continue;

                var separators = new List<int> { start };
                var depth = 0;
                for (var i = start; i < pattern.Length; i++)
                {
                    i = SkipCharacterList(pattern, i);
                    if (pattern[i] == '{') depth++;
                    else if (pattern[i] == ',' && depth == 1) separators.Add(i);
                    else if (pattern[i] == '}' && --depth == 0)
                    {
                        if (separators.Count == 1) break;
                        separators.Add(i);
                        return separators.Zip(separators.Skip(1), (from, to) =>
                                pattern[..start] + pattern[(from + 1)..to] + pattern[(i + 1)..])
                            .SelectMany(ExpandBraces);
                    }
                }
            }
            return new[] { pattern };
        }

        /// <summary>Returns the end of a [...] list starting at index, or index if there is none.</summary>
        private static int SkipCharacterList(string pattern, int index)
        {
            return pattern[index] == '[' ? Math.Max(index, pattern.IndexOf(']', index)) : index;
        }

        /// <summary>
        /// Method used to enumerate files recursively from a location on a drive.
        /// </summary>
        /// <param name="basePath">A string value containing the root to walk recursively.</param>
        /// <param name="skipped">Folders to leave out.</param>
        /// <param name="onUnreadable">Called for each folder that could not be read.</param>
        /// <param name="logger">A logging object.</param>
        /// <returns>
        /// Yields an <c>IEnumerable</c> containing <c>FileInfo</c> records for each
        /// file found within the path.
        /// </returns>
        private static IEnumerable<FileInfo> WalkTree(string basePath, ISet<string> skipped, Action onUnreadable, Logger logger)
        {
            var dirStack = new Stack<DirectoryInfo>();
            dirStack.Push(new DirectoryInfo(basePath));

            while (dirStack.Count > 0)
            {
                var dir = dirStack.Pop();
                var files = new List<FileInfo>();
                try
                {
                    foreach (var entry in dir.EnumerateFileSystemInfos())
                    {
                        if (entry is FileInfo file)
                        {
                            files.Add(file);
                        }
                        else if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && !skipped.Contains(entry.FullName))
                        {
                            dirStack.Push((DirectoryInfo)entry);
                        }
                    }
                }
                catch (Exception e)
                {
                    logger.warn($"Unable to read folder {dir}: {(e.InnerException ?? e).Message}");
                    onUnreadable();
                }

                foreach (var f in files)
                {
                    yield return f;
                }
            }
        }

        /// <summary>macOS folders that also appear under /, skipped to avoid duplicates.</summary>
        private static HashSet<string> GetFirmlinkTargets()
        {
            const string firmlinks = "/usr/share/firmlinks";
            if (!OperatingSystem.IsMacOS() || !File.Exists(firmlinks))
            {
                return new HashSet<string>();
            }
            return ParseFirmlinks(File.ReadLines(firmlinks));
        }

        internal static HashSet<string> ParseFirmlinks(IEnumerable<string> lines)
        {
            return lines.Select(line => line.Split('\t'))
                .Where(parts => parts.Length == 2 && parts[1].Length > 0)
                .Select(parts => "/System/Volumes/Data/" + parts[1])
                .ToHashSet();
        }

        /// <summary>
        /// Method to enumerate user profiles on a Windows system.
        /// </summary>
        /// <returns>
        /// Yields an <c>IEnumerable</c> containing <c>UserProfile</c> records for each
        /// account identified on the system.
        /// </returns>
        [SupportedOSPlatform("windows")]
        public static IEnumerable<UserProfile> FindUsers()
        {
            var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
            foreach (string name in key.GetSubKeyNames())
            {
                var path = $@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{name}";
                var profile = Registry.GetValue(path, "FullProfile", string.Empty);
                if (profile != null)
                {
                    var result = new UserProfile
                    {
                        UserKey = name,
                        Path = $@"{path}\ProfileImagePath",
                        ProfilePath = Registry.GetValue(path, "ProfileImagePath", null) as string,
                        FullProfile = Registry.GetValue(path, "FullProfile", 0) as int? ?? 0
                    };
                    if (result.FullProfile != -1 && !string.IsNullOrEmpty(result.ProfilePath)) yield return result;
                }
            }
        }

        internal class UserProfile
        {
            public string UserKey { get; set; }
            public string Path { get; set; }
            public string ProfilePath { get; set; }
            public int FullProfile { get; set; }
        }
    }
}