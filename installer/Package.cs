using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using CatInWindows;

namespace CatDeskPackaging
{
    internal sealed class Location
    {
        internal const string Product = "小猫桌宠";
        internal const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CatDesk";
        internal readonly string DefaultRoot, Menu, DesktopLink, RecordFile, UninstallKey, ExitEvent;
        internal readonly StartupShortcut Startup;
        internal string Root, PendingRoot;
        internal bool DesktopShortcut;

        internal Location(string sandbox)
        {
            string local = sandbox ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programs = sandbox != null ? Path.Combine(sandbox, "menu") : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string desktop = sandbox != null ? Path.Combine(sandbox, "desktop") : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            DefaultRoot = Path.GetFullPath(Path.Combine(local, "Programs", "CatDesk"));
            Menu = Path.GetFullPath(Path.Combine(programs, Product));
            DesktopLink = String.IsNullOrEmpty(desktop) ? null : Path.Combine(desktop, Product + ".lnk");
            Startup = sandbox == null ? StartupShortcut.ForCurrentUser(Product) :
                new StartupShortcut(Path.Combine(sandbox, "startup"), Product);
            RecordFile = Path.Combine(local, "CatInWindows", "installation.txt");
            string testId = sandbox == null ? null : Guid.NewGuid().ToString("N");
            UninstallKey = sandbox == null ? RegistryKey : @"Software\CatDesk-Test-" + testId;
            ExitEvent = sandbox == null ? @"Local\CatDesk.Exit" : @"Local\CatDesk.Test.Exit." + testId;
            Reload();
        }

        internal static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        internal static string InstallPath(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new IOException("请选择或输入安装位置。");
            path = Environment.ExpandEnvironmentVariables(path.Trim()).Replace('/', '\\');
            string drive = Path.GetPathRoot(path);
            if (String.IsNullOrEmpty(drive) || drive == "\\" || drive.EndsWith(":") ||
                path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
                throw new IOException(@"请输入完整的安装文件夹路径，例如 D:\应用\CatDesk。");
            string full = Path.GetFullPath(path).TrimEnd('\\');
            if (Same(full, drive.TrimEnd('\\'))) throw new IOException("请选择磁盘中的文件夹作为安装位置。");
            return full;
        }

        internal void Reload()
        {
            Root = DefaultRoot;
            DesktopShortcut = DesktopLink != null;
            PendingRoot = null;
            if (!File.Exists(RecordFile))
            {
                Root = Package.RootFromStartMenu(Menu) ?? DefaultRoot;
                return;
            }
            string[] lines = File.ReadAllLines(RecordFile);
            if ((lines.Length != 2 && lines.Length != 3) || (lines[1] != "0" && lines[1] != "1"))
                throw new IOException("无法读取小猫桌宠的安装位置记录。");
            Root = InstallPath(lines[0]);
            DesktopShortcut = lines[1] == "1";
            if (lines.Length == 3) PendingRoot = InstallPath(lines[2]);
            if (PendingRoot != null && Overlap(Root, PendingRoot)) throw new IOException("新旧安装目录记录重叠。");
        }

        internal static bool Overlap(string a, string b)
        {
            return Same(a, b) || a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) ||
                b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
        }

        internal void Remember(string root, bool desktop, string pending)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RecordFile));
            WriteAtomic(RecordFile, root + "\n" + (desktop ? "1" : "0") + (pending == null ? "" : "\n" + pending));
            Root = root;
            DesktopShortcut = desktop;
            PendingRoot = pending;
        }

        internal static void WriteAtomic(string path, string text)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".new";
            try
            {
                File.WriteAllText(temporary, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal sealed class Package
    {
        private const string OwnerFile = ".catdesk-owner";
        private const string Inventory = ".catdesk-files";
        private const string Owner = "CatDesk.PerUser.Package.1";
        private const string KeepExistingFolder = Owner + ".KeepFolder";
        private readonly Location where;
        internal bool RegistrationRestricted { get; private set; }
        internal Package(Location location) { where = location; }

        private static bool Owned(string folder)
        {
            if (!Directory.Exists(folder)) return false;
            NoLink(folder);
            string mark = Path.Combine(folder, OwnerFile);
            if (!File.Exists(mark)) return false;
            NoLink(mark);
            string value = File.ReadAllText(mark);
            return value == Owner || value == KeepExistingFolder;
        }

        private static void Claim(string folder, bool keepFolder = false)
        {
            Directory.CreateDirectory(folder);
            NoLink(folder);
            if (Owned(folder)) return;
            if (Directory.GetFileSystemEntries(folder).Length != 0)
                throw new IOException("目标文件夹已有其他内容，无法安全写入。");
            File.WriteAllText(Path.Combine(folder, OwnerFile), keepFolder ? KeepExistingFolder : Owner, Encoding.ASCII);
        }

        private static void NoLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装路径包含不受支持的链接。");
        }

        private static void CheckAncestors(string root)
        {
            for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
                if (dir.Exists) NoLink(dir.FullName);
        }

        private static string Inside(string folder, string relative)
        {
            if (String.IsNullOrWhiteSpace(relative) || relative.IndexOf(':') >= 0 || Path.IsPathRooted(relative))
                throw new InvalidDataException("安装文件名无效。");
            relative = relative.Replace('/', Path.DirectorySeparatorChar);
            foreach (string part in relative.Split(Path.DirectorySeparatorChar))
                if (part.Length == 0 || part == "." || part == "..") throw new InvalidDataException("安装文件路径无效。");
            string full = Path.GetFullPath(Path.Combine(folder, relative));
            if (!full.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("文件超出安装目录。");
            string next = full;
            while (!String.Equals(next, folder, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(next) || Directory.Exists(next)) NoLink(next);
                next = Path.GetDirectoryName(next);
            }
            return full;
        }

        private static bool IsRelease(string name)
        {
            if (name == null || name.Length != 18 || !name.StartsWith("v-", StringComparison.Ordinal)) return false;
            for (int i = 2; i < name.Length; i++) if ("0123456789abcdef".IndexOf(name[i]) < 0) return false;
            return true;
        }

        private static string Active(string root)
        {
            string path = Inside(root, "active.txt");
            if (!File.Exists(path)) return null;
            NoLink(path);
            string name = File.ReadAllText(path);
            if (!IsRelease(name)) throw new IOException("当前安装记录无效。");
            return name;
        }

        internal string Install(Stream payload)
        {
            return Install(payload, where.Root, where.DesktopShortcut);
        }

        internal string Install(Stream payload, string selectedRoot, bool desktop)
        {
            return Install(payload, selectedRoot, desktop, null);
        }

        internal string Install(Stream payload, string selectedRoot, bool desktop, bool? autoStart)
        {
            where.Reload();
            FinishMove();
            string root = Location.InstallPath(selectedRoot);
            CheckAncestors(root);
            if (Location.Same(root, Path.GetDirectoryName(where.RecordFile)) || Location.Same(root, where.Menu) ||
                (where.DesktopLink != null && Location.Same(root, Path.GetDirectoryName(where.DesktopLink))) ||
                (where.Startup.FileName != null && Location.Same(root, Path.GetDirectoryName(where.Startup.FileName))))
                throw new IOException(@"请选择独立的程序文件夹，例如 D:\应用\CatDesk。");
            string oldRoot = where.Root;
            CheckAncestors(oldRoot);
            string previous = Owned(oldRoot) ? Active(oldRoot) : null;
            bool moving = previous != null && !Location.Same(oldRoot, root);
            if (moving && Location.Overlap(oldRoot, root)) throw new IOException("新旧安装文件夹不能互相包含。");
            bool owned = Owned(root);
            string priorAtTarget = owned ? Active(root) : null;
            if (priorAtTarget != null && !Location.Same(root, oldRoot))
                throw new IOException("所选文件夹已有另一份小猫桌宠，请选择新文件夹。");
            bool hadDesktop = DesktopBelongsTo(oldRoot);
            CheckDesktop(desktop, oldRoot, root);
            string hash;
            using (SHA256 sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(payload)).Replace("-", "").ToLowerInvariant();
            payload.Position = 0;
            string release = "v-" + hash.Substring(0, 16);
            bool rootExisted = Directory.Exists(root);
            string stage = Inside(root, "stage-" + Guid.NewGuid().ToString("N"));
            string version = Inside(root, release);
            Claim(root, rootExisted);
            string backup = null;
            bool installed = false;
            try
            {
                Claim(stage);
                Expand(payload, stage);
                CheckPayload(stage);
                if (moving) StopInstalled(oldRoot);
                StopInstalled(root);
                if (Directory.Exists(version))
                {
                    if (!Owned(version)) throw new IOException("版本目录包含其他文件。");
                    // The release name is the hash of this exact payload. Its fresh inventory
                    // can restore a missing one without adding any user-created files.
                    string inventory = Inside(version, Inventory);
                    if (!File.Exists(inventory)) File.Copy(Inside(stage, Inventory), inventory);
                    backup = Inside(root, "stage-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(version, backup);
                }
                Directory.Move(stage, version);
                string previousStartupTarget = null;
                bool startupChanged = false;
                try
                {
                    CreateShell(root, release, desktop, oldRoot);
                    Location.WriteAtomic(Inside(root, "active.txt"), release);
                    startupChanged = where.Startup.Apply(autoStart, Path.Combine(version, "CatDesk.exe"), out previousStartupTarget);
                    where.Remember(root, desktop, moving ? oldRoot : null);
                    installed = true;
                }
                finally
                {
                    if (!installed)
                    {
                        try
                        {
                            RemoveRelease(version);
                            if (backup != null && Directory.Exists(backup)) { Directory.Move(backup, version); backup = null; }
                            if (priorAtTarget != null) Location.WriteAtomic(Inside(root, "active.txt"), priorAtTarget);
                            else File.Delete(Inside(root, "active.txt"));
                            if (previous != null) CreateShell(oldRoot, previous, hadDesktop, root);
                            else RemoveShell(root);
                        }
                        finally
                        {
                            if (startupChanged) where.Startup.Set(previousStartupTarget != null, previousStartupTarget);
                        }
                    }
                }
                CleanupOthers(root, release);
                FinishMove();
                return Path.Combine(version, "CatDesk.exe");
            }
            finally
            {
                TryRemoveRelease(stage);
                if (backup != null && Directory.Exists(backup))
                {
                    if (!Directory.Exists(version)) Directory.Move(backup, version);
                    else if (installed) TryRemoveRelease(backup);
                }
                if (!installed && !owned) RemoveEmptyRoot(root, rootExisted);
            }
        }

        private static void CheckPayload(string stage)
        {
            if (!File.Exists(Path.Combine(stage, "CatDesk.exe")) || !File.Exists(Path.Combine(stage, "Uninstall.exe")) ||
                !File.Exists(Path.Combine(stage, "assets", "cat.ico")))
                throw new InvalidDataException("安装包缺少桌宠程序或图标。");
            string folder = Path.Combine(stage, "assets", "gifs");
            string[] clips = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.gif") : new string[0];
            Array.Sort(clips, StringComparer.Ordinal);
            if (clips.Length != CatInWindows.InteractionClips.Dizzy) throw new InvalidDataException("安装包缺少桌宠动作。");
            for (int i = 0; i < clips.Length; i++)
            {
                string prefix = (i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                if (!Path.GetFileName(clips[i]).StartsWith(prefix, StringComparison.Ordinal) || new FileInfo(clips[i]).Length == 0)
                    throw new InvalidDataException("安装包中的桌宠动作编号不完整。");
            }
            for (int id = CatInWindows.InteractionClips.Dizzy + 1; id <= CatInWindows.InteractionClips.LastClip; id++)
            {
                string relative = CatInWindows.InteractionClips.AssetPath(id);
                var clip = new FileInfo(Path.Combine(folder, relative));
                if (!clip.Exists || clip.Length == 0)
                    throw new InvalidDataException("安装包缺少目光动画 " + relative);
            }
        }

        private static void Expand(Stream payload, string destination)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = new ZipArchive(payload, ZipArchiveMode.Read, true))
            using (var inventory = new StreamWriter(Path.Combine(destination, Inventory), false, new UTF8Encoding(false)))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string name = entry.FullName;
                    if (name != "CatDesk.exe" && name != "Uninstall.exe" && !name.StartsWith("assets/", StringComparison.Ordinal))
                        throw new InvalidDataException("安装包包含未识别的文件。");
                    string path = Inside(destination, name);
                    if (!seen.Add(path)) throw new InvalidDataException("安装包存在重复文件。");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    inventory.WriteLine(name);
                    inventory.Flush();
                    using (var input = entry.Open())
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        input.CopyTo(output);
                }
            }
        }

        private static string PetShortcutRoot(string file)
        {
            if (!File.Exists(file)) return null;
            string target = null;
            try
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return null;
                target = WindowsShortcut.Read(file).Target;
            }
            catch (IOException) { return null; }
            if (String.IsNullOrEmpty(target) || !Location.Same(Path.GetFileName(target), "CatDesk.exe")) return null;
            string folder = Path.GetDirectoryName(target);
            return !String.IsNullOrEmpty(folder) && IsRelease(Path.GetFileName(folder)) ? Path.GetDirectoryName(folder) : null;
        }

        internal static string RootFromStartMenu(string menu)
        {
            string root = PetShortcutRoot(Path.Combine(menu, Location.Product + ".lnk"));
            return root != null && Owned(root) && Active(root) != null ? root : null;
        }

        private bool DesktopBelongsTo(string root) { return Location.Same(PetShortcutRoot(where.DesktopLink), root); }

        private void CheckDesktop(bool requested, string root, string previousRoot)
        {
            if (!requested) return;
            if (where.DesktopLink == null) throw new IOException("无法找到当前用户的桌面，可以取消创建桌面快捷方式。");
            if (File.Exists(where.DesktopLink) && !DesktopBelongsTo(root) && !DesktopBelongsTo(previousRoot))
                throw new IOException("桌面已有其他同名快捷方式。请先将它重命名，或取消勾选「创建桌面快捷方式」。");
        }

        private void CreateShell(string root, string name, bool desktop, string previousRoot)
        {
            string folder = Inside(root, name);
            string exe = Inside(folder, "CatDesk.exe");
            string remove = Inside(folder, "Uninstall.exe");
            Directory.CreateDirectory(where.Menu);
            NoLink(where.Menu);
            WindowsShortcut.Write(Path.Combine(where.Menu, Location.Product + ".lnk"), exe, "", Location.Product);
            WindowsShortcut.Write(Path.Combine(where.Menu, "卸载" + Location.Product + ".lnk"), remove, "--uninstall", Location.Product);
            if (desktop)
            {
                CheckDesktop(true, root, previousRoot);
                Directory.CreateDirectory(Path.GetDirectoryName(where.DesktopLink));
                WindowsShortcut.Write(where.DesktopLink, exe, "", Location.Product);
            }
            else if (DesktopBelongsTo(root) || DesktopBelongsTo(previousRoot)) File.Delete(where.DesktopLink);
            RegistrationRestricted = !TryRegistration(delegate
            {
                using (var key = Registry.CurrentUser.CreateSubKey(where.UninstallKey))
                {
                    key.SetValue("InstallLocation", root);
                    key.SetValue("UninstallString", "\"" + remove + "\" --uninstall");
                    key.SetValue("DisplayName", Location.Product);
                    key.SetValue("Publisher", "CatDesk");
                    key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                    key.SetValue("DisplayIcon", "\"" + exe + "\",0");
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            });
            if (RegistrationRestricted) RemoveRegistration(root);
        }

        // Only access restrictions specific to the optional Windows Settings listing
        // are recoverable. Shortcut, payload and other Registry errors still propagate.
        internal static bool TryRegistration(Action task)
        {
            try { task(); return true; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        private void RemoveRegistration(string root)
        {
            TryRegistration(delegate
            {
                using (var key = Registry.CurrentUser.OpenSubKey(where.UninstallKey, false))
                {
                    if (key == null || !String.Equals(key.GetValue("InstallLocation") as string, root,
                        StringComparison.OrdinalIgnoreCase)) return;
                }
                Registry.CurrentUser.DeleteSubKey(where.UninstallKey, false);
            });
        }

        private void RemoveShell(string root)
        {
            if (DesktopBelongsTo(root)) File.Delete(where.DesktopLink);
            if (Directory.Exists(where.Menu))
            {
                NoLink(where.Menu);
                File.Delete(Inside(where.Menu, Location.Product + ".lnk"));
                File.Delete(Inside(where.Menu, "卸载" + Location.Product + ".lnk"));
                EmptyDirectory(where.Menu);
            }
            RemoveRegistration(root);
        }

        private void FinishMove()
        {
            string old = where.PendingRoot;
            if (old == null) return;
            try
            {
                if (!Directory.Exists(Path.GetPathRoot(old))) throw new IOException("请连接原安装位置所在的磁盘。");
                if (Owned(old)) RemoveInstalledFiles(old);
            }
            catch (IOException e) { throw new IOException("新安装位置已保存，旧位置尚未清理。请解除文件占用后重试。\n" + e.Message, e); }
            where.Remember(where.Root, where.DesktopShortcut, null);
        }

        internal void Uninstall() { Uninstall(where.Root); }

        internal void Uninstall(string originalRoot)
        {
            where.Reload();
            string root = Location.InstallPath(originalRoot);
            if (!Location.Same(root, where.Root) && (File.Exists(where.RecordFile) || (Owned(where.Root) && Active(where.Root) != null)))
                throw new IOException("安装位置已经更改，请从开始菜单打开当前版本的卸载程序。");
            if (!Owned(root)) throw new IOException("未找到属于小猫桌宠的安装目录。");
            FinishMove();
            RemoveInstalledFiles(root, true);
            RemoveShell(root);
            if (File.Exists(where.RecordFile)) File.Delete(where.RecordFile);
            EmptyDirectory(Path.GetDirectoryName(where.RecordFile));
            where.Reload();
        }

        private void RemoveInstalledFiles(string root, bool uninstalling = false)
        {
            CheckAncestors(root);
            StopInstalled(root);
            if (uninstalling) where.Startup.Set(false, null);
            foreach (string path in Directory.GetDirectories(root, "v-*"))
                if (IsRelease(Path.GetFileName(path)) && Owned(path)) RemoveRelease(path);
            CleanupOthers(root, null);
            File.Delete(Inside(root, "active.txt"));
            RemoveEmptyRoot(root, false);
        }

        private static void RemoveEmptyRoot(string root, bool keepFolder)
        {
            if (Owned(root) && Directory.GetFileSystemEntries(root).Length == 1)
            {
                string mark = Inside(root, OwnerFile);
                keepFolder |= File.ReadAllText(mark) == KeepExistingFolder;
                File.Delete(mark);
                if (!keepFolder) EmptyDirectory(root);
            }
        }

        private void StopInstalled(string root)
        {
            var running = new List<Process>();
            try
            {
                foreach (Process p in Process.GetProcessesByName("CatDesk"))
                {
                    bool matches = false;
                    try
                    {
                        string dir = Path.GetDirectoryName(p.MainModule.FileName);
                        matches = String.Equals(Path.GetDirectoryName(dir), root, StringComparison.OrdinalIgnoreCase) &&
                            IsRelease(Path.GetFileName(dir)) && Owned(dir);
                    }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (InvalidOperationException) { }
                    if (matches) running.Add(p); else p.Dispose();
                }
                if (running.Count == 0) return;
                EventWaitHandle signal;
                if (EventWaitHandle.TryOpenExisting(where.ExitEvent, out signal))
                    using (signal) signal.Set();
                foreach (var process in running)
                    if (!process.WaitForExit(4000)) throw new IOException("请先从系统托盘退出小猫桌宠，再重试。");
            }
            finally { foreach (Process p in running) p.Dispose(); }
        }

        private static void CleanupOthers(string root, string keep)
        {
            foreach (string dir in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(dir);
                if ((IsRelease(name) || name.StartsWith("stage-", StringComparison.Ordinal)) && name != keep)
                    TryRemoveRelease(dir);
            }
        }

        private static void TryRemoveRelease(string path)
        {
            try { RemoveRelease(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void RemoveRelease(string dir)
        {
            if (!Owned(dir)) return;
            string manifest = Inside(dir, Inventory);
            if (IsRelease(Path.GetFileName(dir)) && !File.Exists(manifest))
                throw new IOException("安装文件清单缺失，请在原位置重新运行安装程序修复后再卸载。");
            if (File.Exists(manifest))
            {
                var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var entries = new List<string>(File.ReadAllLines(manifest));
                // Keep the uninstall entry point available when a locked file blocks removal.
                if (entries.Remove("Uninstall.exe")) entries.Add("Uninstall.exe");
                foreach (string name in entries)
                {
                    string path = Inside(dir, name);
                    if (File.Exists(path)) File.Delete(path);
                    string parent = Path.GetDirectoryName(path);
                    while (!String.Equals(parent, dir, StringComparison.OrdinalIgnoreCase))
                    { directories.Add(parent); parent = Path.GetDirectoryName(parent); }
                }
                var ordered = new List<string>(directories);
                ordered.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
                foreach (var child in ordered) EmptyDirectory(child);
                File.Delete(manifest);
            }
            File.Delete(Inside(dir, OwnerFile));
            EmptyDirectory(dir);
        }

        private static void EmptyDirectory(string path)
        {
            if (Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length == 0)
                Directory.Delete(path, false);
        }
    }
}
