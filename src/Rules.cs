using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CClear
{
    enum Risk { Suggested, Review, View }

    sealed class Rule
    {
        public string Root, Title, Note, Kind;
        public Risk Risk;
        public int Days;
        public string[] Blockers;
        public string Package;
        public Func<string, bool> Match;
        public bool Accepts(FileInfo file, DateTime now)
        {
            return Risk != Risk.View && file.Length > 0 &&
                (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System |
                FileAttributes.ReadOnly | FileAttributes.Offline | FileAttributes.Encrypted)) == 0 &&
                file.LastWriteTimeUtc <= now.AddDays(-Days) &&
                file.CreationTimeUtc <= now.AddDays(-Days) &&
                (Match == null || Match(file.Name));
        }
    }

    // Every cleanup root is registered by the program. Reports and UI text never supply paths.
    sealed class Catalog
    {
        readonly Dictionary<string, Rule> roots = new Dictionary<string, Rule>(StringComparer.OrdinalIgnoreCase);
        readonly string local, roaming, low, drive;
        public Catalog(string drive, string local, string roaming, string low)
        {
            this.drive = drive;
            this.local = local;
            this.roaming = roaming;
            this.low = low;
            Nvidia();
            SystemFiles();
            Apps();
        }

        public static Catalog Current()
        {
            return new Catalog(@"C:\", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow"));
        }

        void Add(string parent, string relative, string title, string kind, string note,
            Risk risk = Risk.Suggested, int days = 0, string processes = "", Func<string, bool> match = null)
        {
            if (String.IsNullOrEmpty(parent) || !parent.StartsWith(drive, StringComparison.OrdinalIgnoreCase)) return;
            string path = Path.GetFullPath(Path.Combine(parent, relative));
            if (path.Length <= drive.Length || !path.StartsWith(drive, StringComparison.OrdinalIgnoreCase)) return;
            roots[path] = new Rule { Root = path, Title = title, Kind = kind, Risk = risk, Days = days,
                Note = note, Blockers = processes.Split(new[]{'|'}, StringSplitOptions.RemoveEmptyEntries), Match = match };
        }

        static bool Log(string name) { return name.EndsWith(".log", StringComparison.OrdinalIgnoreCase); }
        static bool Dump(string name) { return name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase); }
        static bool Temp(string name) { return name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase); }

        void Nvidia()
        {
            const string vendor = @"ProgramData\NVIDIA Corporation\";
            const string installer = "NVIDIA app|NVIDIA Web Helper|NVIDIA GeForce Experience|setup|NVIDIA Installer|NVIDIA Installer2|NvInstaller";
            const string ota = vendor + @"NVIDIA app\UpdateFramework\ota-artifacts";
            const string impact = "包含下载包和解压文件。请先确认安装已完成并退出 NVIDIA App，删除后若要安装需重新下载。";
            Add(drive, ota, "NVIDIA 其他安装数据", "GPU", "未识别版本的更新数据，暂时保留。", Risk.View);
            otaPath = Path.Combine(drive, ota);
            installerNames = installer.Split('|');
            Add(drive, vendor + "Downloader", "GeForce Experience 下载包", "GPU", impact, Risk.Review, 0, installer);
            Add(drive, @"NVIDIA\DisplayDriver", "NVIDIA 显卡驱动解压文件", "GPU", impact, Risk.Review, 0, installer);
            const string shader = "用于加快游戏和图形渲染。请退出游戏后清理，首次加载需重新编译，可能短暂卡顿。";
            Add(local, @"NVIDIA\DXCache", "NVIDIA DirectX 着色器", "GPU", shader, Risk.Review);
            Add(low, @"NVIDIA\DXCache", "NVIDIA DirectX 着色器 · LocalLow", "GPU", shader, Risk.Review);
            Add(local, @"NVIDIA\GLCache", "NVIDIA OpenGL 着色器", "GPU", shader, Risk.Review);
            Add(drive, vendor + "NV_Cache", "NVIDIA 共享着色器", "GPU", shader, Risk.Review);
            Add(local, @"NVIDIA Corporation\NV_Cache", "NVIDIA 用户着色器", "GPU", shader, Risk.Review);
            Add(local, "D3DSCache", "DirectX 着色器", "System", shader, Risk.Review);
            foreach (string name in new[]{"FrameViewSDK", "NvTelemetry"})
                Add(drive, vendor + name, "NVIDIA " + name + " 日志", "GPU",
                    "仅匹配 30 天前的 .log 文件，保留配置和数据库。", Risk.Suggested, 30, "", Log);
            Add(drive, @"ProgramData\NVIDIA\NGX", "NVIDIA NGX 组件", "GPU", "AI 模型和运行组件，建议保留。", Risk.View);
        }

        void SystemFiles()
        {
            const string tempNote = "仅匹配创建和修改均已超过 7 天的 .tmp 文件。请先保存工作并退出相关应用。";
            Add(local, "Temp", "用户临时文件", "System", tempNote, Risk.Suggested, 7, "", Temp);
            Add(drive, @"Windows\Temp", "系统临时文件", "System", tempNote, Risk.Review, 7, "setup|msiexec", Temp);
            const string old = "仅匹配 30 天前的 .log 文件。若在排查安装或运行故障，请保留日志。";
            Add(drive, @"Windows\Logs", "Windows 维护日志", "System", old, Risk.Review, 30, "", Log);
            Add(drive, @"inetpub\logs\LogFiles", "IIS 访问日志", "System", old, Risk.Review, 30, "", Log);
            const string dump = "故障排查用的内存快照，仅匹配 7 天前的 .dmp 文件，仍需诊断时请保留。";
            Add(local, "CrashDumps", "应用崩溃转储", "System", dump, Risk.Review, 7, "", Dump);
            Add(drive, @"Windows\Minidump", "蓝屏小型转储", "System", dump, Risk.Review, 7, "", Dump);
            Add(drive, @"ProgramData\Microsoft\Windows\WER\ReportArchive", "归档错误报告", "System",
                "仅匹配 30 天前的 .wer 报告。请确认无需排查故障。", Risk.Review, 30, "",
                n => n.EndsWith(".wer", StringComparison.OrdinalIgnoreCase));
            Add(local, @"Microsoft\Windows\Explorer", "资源管理器缩略图", "System",
                "只选取缩略图数据库。打开文件夹时会重新生成，正在使用的数据库会跳过。", Risk.Review, 0, "",
                n => n.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
            Add(drive, @"Windows\WinSxS", "Windows 组件存储", "System", "系统组件与备份，部分文件与系统目录共享空间。由 Windows 管理。", Risk.View);
            Add(drive, @"Windows\System32\DriverStore", "Windows 驱动仓库", "System", "包含显卡及其他设备驱动和回滚文件，保留整个仓库。", Risk.View);
            Add(drive, @"Windows\Installer", "安装程序与补丁", "System", "应用修复、更新和卸载需要这些文件。", Risk.View);
            Add(drive, @"Windows\SoftwareDistribution\Download", "Windows 更新下载", "System", "可能有待安装的系统更新。请通过 Windows 存储设置处理。", Risk.View);
            Add(drive, @"ProgramData\Package Cache", "安装程序缓存", "System", "可能用于修复或卸载已安装软件，建议保留。", Risk.View);
            Add(drive, @"Windows.old", "旧系统备份", "System", "包含系统回退文件和可能需要的个人数据，请在存储设置中处理。", Risk.View);
            Add(drive, @"$Recycle.Bin", "C 盘回收站", "System", "可能包含仍需恢复的文件，请在回收站中自行核对。", Risk.View);
            Add(drive, @"Program Files\WindowsApps", "商店应用", "App", "已安装的应用与共享依赖。请通过设置管理应用。", Risk.View);
        }

        void Apps()
        {
            const string update = "更新程序下载的安装文件。确认软件已更新并退出后可清理，需要时会重新下载。";
            Add(local, @"Google\GoogleUpdater\crx_cache", "Google 更新缓存", "Browser", update, Risk.Review, 0, "chrome|updater|GoogleUpdate");
            Add(roaming, @"Tencent\xwechat\update", "微信更新包", "App", update, Risk.Review, 0, "Weixin|WeChat|WeChatUpdate|WeixinUpdate");
            Add(local, "mihomo-party-updater", "Clash Party 安装包", "App", update, Risk.Review, 0, "mihomo-party|Clash Party|installer",
                n => n.Equals("installer.exe", StringComparison.OrdinalIgnoreCase));
            Add(local, @"JianyingPro\User Data\Cache", "剪映预览缓存", "App", "用于加速视频预览，请保存草稿并退出剪映。清理后需要重新生成预览。", Risk.Review, 0, "JianyingPro|CapCut");
            Add(local, @"JianyingPro\User Data\ComponentStore", "剪映功能组件", "App", "包含 AI 运算组件，建议保留。", Risk.View);
            Add(local, @"FortniteGame\Saved\PersistentDownloadDir\ias", "Fortnite 下载缓存", "Game",
                "仅匹配 ias.cache.* 文件。退出游戏和启动器后再清理，游戏可能需要重新下载资源。", Risk.Review, 0,
                "FortniteClient-Win64-Shipping|FortniteLauncher|EpicGamesLauncher", n => n.StartsWith("ias.cache.", StringComparison.OrdinalIgnoreCase));
            Add(local, @"FortniteGame\Saved\Demos", "Fortnite 本地回放", "Game", "游戏录像可能无法找回，请在游戏内管理。", Risk.View);
            const string log = "只清理 14 天前的 .log 文件，排查故障时可保留。";
            Add(local, @"FortniteGame\Saved\Logs", "Fortnite 日志", "Game", log, Risk.Suggested, 14, "FortniteClient-Win64-Shipping", Log);
            Add(roaming, @"Tencent\xwechat\log", "微信日志", "App", log, Risk.Suggested, 14, "Weixin|WeChat", Log);
            Add(local, @"JianyingPro\User Data\Log", "剪映日志", "App", log, Risk.Suggested, 14, "JianyingPro", Log);
            Add(local, @"EpicGamesLauncher\Saved\Logs", "Epic 启动器日志", "Game", log, Risk.Suggested, 14, "EpicGamesLauncher", Log);
            const string pkg = "包管理器的下载缓存。请在依赖安装完成后清理，下次使用可能需要联网。";
            Add(local, @"pip\cache", "pip 下载缓存", "Dev", pkg, Risk.Review, 0, "pip|python");
            Add(local, @"npm-cache\_cacache", "npm 下载缓存", "Dev", pkg, Risk.Review, 0, "node");
            Add(roaming, @"npm-cache\_cacache", "npm 旧版缓存", "Dev", pkg, Risk.Review, 0, "node");
            Add(local, @"NuGet\v3-cache", "NuGet HTTP 缓存", "Dev", pkg, Risk.Review, 0, "devenv|nuget|dotnet");
            Add(local, @"NuGet\plugins-cache", "NuGet 插件缓存", "Dev", pkg, Risk.Review, 0, "devenv|nuget|dotnet");
        }

        string otaPath;
        string[] installerNames;
        readonly Dictionary<string,string> versions = new Dictionary<string,string>();
        readonly Regex otaFolder = new Regex(@"^(grd|crd|nvapp)\\(?:post-processing\\)?([0-9a-f]{32})$", RegexOptions.IgnoreCase);
        static readonly Regex driverName = new Regex(@"^(\d{3,4}\.\d{2})-.*win.*\.exe$",RegexOptions.IgnoreCase);
        static readonly Regex appName = new Regex(@"^NvidiaAppSetup.*?_(\d+\.\d+\.\d+\.\d+)_.*\.exe$",RegexOptions.IgnoreCase);

        public void PackageName(Rule rule, string name)
        {
            if (!name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) return;
            Match m = rule.Package.StartsWith("nvapp") ? appName.Match(name) : driverName.Match(name);
            if (m.Success) versions[rule.Package]=m.Groups[1].Value;
        }

        static string InstalledDriver()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (key == null) return "";
                    foreach (var sub in key.GetSubKeyNames())
                    {
                        if (!sub.StartsWith("NVIDIA",StringComparison.OrdinalIgnoreCase) &&
                            !sub.EndsWith("_Display.Driver",StringComparison.OrdinalIgnoreCase)) continue;
                        using (var program=key.OpenSubKey(sub))
                        {
                            if (program == null) continue;
                            string name=program.GetValue("DisplayName","").ToString();
                            if (name.StartsWith("NVIDIA 图形驱动程序") || name.StartsWith("NVIDIA Graphics Driver"))
                                return program.GetValue("DisplayVersion","").ToString();
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException) {}
            catch (System.Security.SecurityException) {}
            catch (IOException) {}
            return "";
        }

        public void LabelPackages(IEnumerable<Group> groups)
        {
            string installed=InstalledDriver();
            foreach (var g in groups)
            {
                Rule rule=g.Rule;
                if (rule.Package==null) continue;
                bool app=rule.Package.StartsWith("nvapp");
                string version;
                bool known=versions.TryGetValue(rule.Package,out version);
                string label=app ? "NVIDIA App" : (rule.Package.StartsWith("crd") ? "NVIDIA Studio 驱动" : "NVIDIA 游戏驱动");
                rule.Title=label+" "+(known ? version : rule.Package.Substring(rule.Package.Length-8))+" 安装缓存";
                string prefix=app || installed=="" ? "" : "系统登记驱动 "+installed+"。";
                rule.Note=prefix+"仅在无需安装此版本时清理，之后可能需要重新下载。";
                if (!known) { rule.Risk=Risk.View; rule.Note="未能确认安装包版本，已保留。"; }
            }
        }

        public Rule At(string path)
        {
            Rule rule;
            if (roots.TryGetValue(path, out rule)) return rule;
            if (path.StartsWith(otaPath+"\\", StringComparison.OrdinalIgnoreCase))
            {
                Match m = otaFolder.Match(path.Substring(otaPath.Length+1));
                if (!m.Success) return null;
                string id = (m.Groups[1].Value + "/" + m.Groups[2].Value).ToLowerInvariant();
                return new Rule { Title = id, Package=id, Root=path, Risk=Risk.Review, Kind="GPU", Blockers=installerNames };
            }
            // Match only known profile layouts, without enumerating a second time.
            if (String.IsNullOrEmpty(local) || !path.StartsWith(local + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            var elements = path.Substring(local.Length + 1).Split('\\');
            if (elements.Length < 4 || elements.Length > 5) return null;
            string key = elements[0] + "\\" + elements[1] + "\\" + elements[2];
            string name = null, process = null;
            if (key == @"Mozilla\Firefox\Profiles" && elements.Length == 5 && elements[4] == "cache2")
            { name = "Firefox"; process = "firefox"; }
            if (key == @"Google\Chrome\User Data" || key == @"Microsoft\Edge\User Data")
            {
                if (elements.Length == 5 && elements[3] != "Default" &&
                    !System.Text.RegularExpressions.Regex.IsMatch(elements[3], @"^Profile [0-9]+$")) return null;
                string folder = elements[elements.Length - 1];
                if (folder != "Cache" && folder != "Code Cache" && folder != "GPUCache" &&
                    folder != "ShaderCache" && folder != "GrShaderCache" && folder != "GraphiteDawnCache") return null;
                name = elements[0] == "Google" ? "Chrome" : "Edge";
                process = elements[0] == "Google" ? "chrome" : "msedge";
            }
            if (name == null) return null;
            return new Rule { Title = name + " 浏览器缓存", Kind = "Browser", Risk = Risk.Suggested, Root = path,
                Note = "网页、脚本或图形缓存，访问时重新生成。退出浏览器后清理，保留书签、密码和离线站点数据。",
                Blockers = new[]{process} };
        }
    }
}
