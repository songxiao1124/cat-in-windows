using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace CatDeskPackaging
{
    internal sealed class Location
    {
        internal const string Product = "小猫桌宠";
        internal const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CatDesk";
        internal readonly string Root, Menu, UninstallKey, ExitEvent;

        internal Location(string sandbox)
        {
            string local = sandbox ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programs = sandbox != null ? Path.Combine(sandbox, "menu") : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            Root = Path.GetFullPath(Path.Combine(local, "Programs", "CatDesk"));
            Menu = Path.GetFullPath(Path.Combine(programs, Product));
            string testId = sandbox == null ? null : Guid.NewGuid().ToString("N");
            UninstallKey = sandbox == null ? RegistryKey : @"Software\CatDesk-Test-" + testId;
            ExitEvent = sandbox == null ? @"Local\CatDesk.Exit" : @"Local\CatDesk.Test.Exit." + testId;
        }
    }

    internal sealed class Package
    {
        private const string OwnerFile = ".catdesk-owner";
        private const string Inventory = ".catdesk-files";
        private const string Owner = "CatDesk.PerUser.Package.1";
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
            return File.ReadAllText(mark) == Owner;
        }

        private static void Claim(string folder)
        {
            Directory.CreateDirectory(folder);
            NoLink(folder);
            if (Owned(folder)) return;
            if (Directory.GetFileSystemEntries(folder).Length != 0)
                throw new IOException("目标文件夹已有其他内容，无法安全写入。");
            File.WriteAllText(Path.Combine(folder, OwnerFile), Owner, Encoding.ASCII);
        }

        private static void NoLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装路径包含不受支持的链接。");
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

        private string Active()
        {
            string path = Path.Combine(where.Root, "active.txt");
            if (!File.Exists(path)) return null;
            NoLink(path);
            string name = File.ReadAllText(path);
            if (!IsRelease(name)) throw new IOException("当前安装记录无效。");
            return name;
        }

        private string Release(string name) { return Inside(where.Root, name); }

        internal string Install(Stream payload)
        {
            Claim(where.Root);
            string previous = Active();
            string hash;
            using (SHA256 sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(payload)).Replace("-", "").ToLowerInvariant();
            payload.Position = 0;
            string release = "v-" + hash.Substring(0, 16);
            string stage = Inside(where.Root, "stage-" + Guid.NewGuid().ToString("N"));
            string version = Release(release);
            string backup = null;
            bool installed = false;
            try
            {
                Claim(stage);
                Expand(payload, stage);
                CheckPayload(stage);
                StopInstalled();
                if (Directory.Exists(version))
                {
                    if (!Owned(version)) throw new IOException("版本目录包含其他文件。");
                    backup = Inside(where.Root, "stage-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(version, backup);
                }
                Directory.Move(stage, version);
                try
                {
                    CreateShell(release);
                    WriteActive(release);
                    installed = true;
                }
                finally
                {
                    if (!installed)
                    {
                        RemoveRelease(version);
                        if (backup != null && Directory.Exists(backup)) { Directory.Move(backup, version); backup = null; }
                        if (previous != null) CreateShell(previous);
                        else RemoveShell();
                    }
                }
                CleanupOthers(release);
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
            if (clips.Length != 16) throw new InvalidDataException("安装包缺少桌宠动作。");
            for (int i = 0; i < clips.Length; i++)
            {
                string prefix = (i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                if (!Path.GetFileName(clips[i]).StartsWith(prefix, StringComparison.Ordinal) || new FileInfo(clips[i]).Length == 0)
                    throw new InvalidDataException("安装包中的桌宠动作编号不完整。");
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

        private void WriteActive(string name)
        {
            string current = Inside(where.Root, "active.txt");
            string next = Inside(where.Root, "active-" + Guid.NewGuid().ToString("N") + ".new");
            try
            {
                File.WriteAllText(next, name, new UTF8Encoding(false));
                if (File.Exists(current)) File.Replace(next, current, null);
                else File.Move(next, current);
            }
            finally { if (File.Exists(next)) File.Delete(next); }
        }

        private void CreateShell(string name)
        {
            string folder = Release(name);
            string exe = Inside(folder, "CatDesk.exe");
            string remove = Inside(folder, "Uninstall.exe");
            Directory.CreateDirectory(where.Menu);
            NoLink(where.Menu);
            Shortcut(Path.Combine(where.Menu, Location.Product + ".lnk"), exe, "");
            Shortcut(Path.Combine(where.Menu, "卸载" + Location.Product + ".lnk"), remove, "--uninstall");
            RegistrationRestricted = !TryRegistration(delegate
            {
                using (var key = Registry.CurrentUser.CreateSubKey(where.UninstallKey))
                {
                    key.SetValue("InstallLocation", where.Root);
                    key.SetValue("UninstallString", "\"" + remove + "\" --uninstall");
                    key.SetValue("DisplayName", Location.Product);
                    key.SetValue("Publisher", "CatDesk");
                    key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                    key.SetValue("DisplayIcon", "\"" + exe + "\",0");
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            });
            if (RegistrationRestricted) RemoveRegistration();
        }

        // Only access restrictions specific to the optional Windows Settings listing
        // are recoverable. Shortcut, payload and other Registry errors still propagate.
        internal static bool TryRegistration(Action task)
        {
            try { task(); return true; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        private void RemoveRegistration()
        {
            TryRegistration(delegate
            {
                using (var key = Registry.CurrentUser.OpenSubKey(where.UninstallKey, false))
                {
                    if (key == null || !String.Equals(key.GetValue("InstallLocation") as string, where.Root,
                        StringComparison.OrdinalIgnoreCase)) return;
                }
                Registry.CurrentUser.DeleteSubKey(where.UninstallKey, false);
            });
        }

        private static void Shortcut(string file, string target, string arguments)
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            object link = null;
            try
            {
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { file });
                Set(link, "TargetPath", target);
                Set(link, "Arguments", arguments);
                Set(link, "WorkingDirectory", Path.GetDirectoryName(target));
                Set(link, "Description", Location.Product);
                link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject(link);
                Marshal.FinalReleaseComObject(shell);
            }
        }

        private static void Set(object obj, string property, string value)
        {
            obj.GetType().InvokeMember(property, BindingFlags.SetProperty, null, obj, new object[] { value });
        }

        private void RemoveShell()
        {
            if (Directory.Exists(where.Menu))
            {
                NoLink(where.Menu);
                File.Delete(Inside(where.Menu, Location.Product + ".lnk"));
                File.Delete(Inside(where.Menu, "卸载" + Location.Product + ".lnk"));
                EmptyDirectory(where.Menu);
            }
            RemoveRegistration();
        }

        internal void Uninstall()
        {
            if (!Owned(where.Root)) throw new IOException("未找到属于小猫桌宠的安装目录。");
            StopInstalled();
            foreach (var path in Directory.GetDirectories(where.Root, "v-*"))
                if (IsRelease(Path.GetFileName(path)) && Owned(path)) RemoveRelease(path);
            CleanupOthers(null);
            RemoveShell();
            File.Delete(Inside(where.Root, "active.txt"));
            if (Directory.GetFileSystemEntries(where.Root).Length == 1)
            {
                File.Delete(Inside(where.Root, OwnerFile));
                EmptyDirectory(where.Root);
            }
        }

        private void StopInstalled()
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
                        matches = String.Equals(Path.GetDirectoryName(dir), where.Root, StringComparison.OrdinalIgnoreCase) &&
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

        private void CleanupOthers(string keep)
        {
            foreach (string dir in Directory.GetDirectories(where.Root))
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
