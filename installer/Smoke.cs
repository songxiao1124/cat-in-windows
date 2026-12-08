using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace CatDeskPackaging
{
    internal static class Smoke
    {
        private static MemoryStream Fixture(string variation)
        {
            var result = new MemoryStream();
            using (var zip = new ZipArchive(result, ZipArchiveMode.Create, true))
            {
                foreach (string name in new[] { "CatDesk.exe", "Uninstall.exe", "assets/cat.ico" })
                    WriteFixtureEntry(zip, name, variation);
                for (int i = 1; i <= CatInWindows.InteractionClips.LastClip; i++)
                {
                    string name = i <= CatInWindows.InteractionClips.Dizzy ? i.ToString("00") + ".gif" :
                        CatInWindows.InteractionClips.AssetPath(i);
                    WriteFixtureEntry(zip, "assets/gifs/" + name, variation);
                }
            }
            result.Position = 0;
            return result;
        }

        private static void WriteFixtureEntry(ZipArchive zip, string name, string contents)
        {
            var entry = zip.CreateEntry(name);
            // Reinstalling the same fixture must yield the same payload hash.
            entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using (var writer = new StreamWriter(entry.Open())) writer.Write(contents);
        }

        static void Check(bool passed, string message) { if (!passed) throw new InvalidOperationException(message); }

        private static void CheckLink(string file, string target, string arguments)
        {
            Check(File.Exists(file), "missing shortcut " + file);
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            object link = null;
            try
            {
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { file });
                Func<string, string> get = p => (string)link.GetType().InvokeMember(p, BindingFlags.GetProperty, null, link, null);
                Check(Location.Same(get("TargetPath"), target) && Location.Same(get("WorkingDirectory"), Path.GetDirectoryName(target)) &&
                    get("Arguments") == arguments, "wrong shortcut target or arguments: " + file);
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject(link);
                Marshal.FinalReleaseComObject(shell);
            }
        }

        private static void CheckInstallOptions(string sandbox)
        {
            var loc = new Location(sandbox);
            var package = new Package(loc);
            string first = Path.Combine(sandbox, "自选 安装", "桌宠");
            string second = Path.Combine(sandbox, "另一个位置", "CatDesk");
            string menu = Path.Combine(loc.Menu, Location.Product + ".lnk");
            string uninstall = Path.Combine(loc.Menu, "卸载" + Location.Product + ".lnk");
            string exe;
            using (var data = Fixture("custom")) exe = package.Install(data, first, false);
            Check(Location.Same(Path.GetDirectoryName(Path.GetDirectoryName(exe)), first) && !Directory.Exists(loc.DefaultRoot), "custom install path");
            var reopened = new Location(sandbox);
            Check(Location.Same(reopened.Root, first) && !reopened.DesktopShortcut && !File.Exists(loc.DesktopLink), "remember desktop opt-out");
            CheckLink(menu, exe, "");
            using (var data = Fixture("custom")) package.Install(data, first, true);
            CheckLink(loc.DesktopLink, exe, "");
            Check(new Location(sandbox).DesktopShortcut, "remember desktop opt-in");

            string unrelated = Path.Combine(sandbox, "occupied");
            Directory.CreateDirectory(unrelated);
            File.WriteAllText(Path.Combine(unrelated, "user.txt"), "keep");
            bool refused = false;
            try { using (var data = Fixture("other")) package.Install(data, unrelated, true); }
            catch (IOException) { refused = true; }
            Check(refused && File.Exists(exe) && File.ReadAllText(Path.Combine(unrelated, "user.txt")) == "keep", "protect unrelated destination");
            CheckLink(loc.DesktopLink, exe, "");

            string oldFile = Path.Combine(first, "user.txt");
            File.WriteAllText(oldFile, "keep");
            string prefs = Path.Combine(Path.GetDirectoryName(loc.RecordFile), "pet-window.ini");
            File.WriteAllText(prefs, "preferences");
            string oldGif = Directory.GetFiles(Path.Combine(Path.GetDirectoryName(exe), "assets", "gifs"), "*.gif")[0];
            bool pending = false;
            using (File.Open(oldGif, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { using (var data = Fixture("moved")) package.Install(data, second, true); }
                catch (IOException) { pending = true; }
                var interrupted = new Location(sandbox);
                Check(pending && Location.Same(interrupted.Root, second) && Location.Same(interrupted.PendingRoot, first), "retryable move cleanup");
            }
            using (var data = Fixture("moved")) exe = package.Install(data, second, true);
            Check(loc.PendingRoot == null && !File.Exists(Path.Combine(first, "active.txt")) && Directory.GetDirectories(first, "v-*").Length == 0, "old managed files removed");
            Check(File.ReadAllText(oldFile) == "keep" && File.ReadAllText(prefs) == "preferences", "move retains user files");
            CheckLink(menu, exe, "");
            CheckLink(loc.DesktopLink, exe, "");
            CheckLink(uninstall, Path.Combine(Path.GetDirectoryName(exe), "Uninstall.exe"), "--uninstall");
            bool stale = false;
            try { package.Uninstall(first); } catch (IOException) { stale = true; }
            Check(stale && File.Exists(exe), "stale uninstaller cannot remove current installation");
            using (var data = Fixture("moved")) package.Install(data, second, false);
            Check(!File.Exists(loc.DesktopLink) && !new Location(sandbox).DesktopShortcut, "remove optional desktop shortcut on update");

            File.Copy(uninstall, loc.DesktopLink);
            bool conflict = false;
            try { using (var data = Fixture("moved")) package.Install(data, second, true); } catch (IOException) { conflict = true; }
            Check(conflict && File.Exists(exe), "do not overwrite an unrelated shortcut");
            CheckLink(loc.DesktopLink, Path.Combine(Path.GetDirectoryName(exe), "Uninstall.exe"), "--uninstall");
            package.Uninstall(second);
            Check(File.Exists(loc.DesktopLink) && !Directory.Exists(second) && !File.Exists(loc.RecordFile) && !Directory.Exists(loc.Menu), "uninstall only managed entries");
            Check(File.ReadAllText(prefs) == "preferences", "uninstall retains window preferences");
            File.Delete(loc.DesktopLink);

            using (var data = Fixture("fresh")) exe = package.Install(data, first, true);
            string inventory = Path.Combine(Path.GetDirectoryName(exe), ".catdesk-files");
            File.Delete(inventory);
            bool damaged = false;
            try { package.Uninstall(first); } catch (IOException) { damaged = true; }
            Check(damaged && File.Exists(exe) && File.Exists(uninstall) && File.Exists(loc.DesktopLink), "missing inventory retains uninstall entry");
            using (var data = Fixture("fresh")) package.Install(data, first, true);
            File.Delete(loc.RecordFile);
            Check(Location.Same(new Location(sandbox).Root, first), "recover custom path from start menu");
            package.Uninstall(first);
            Check(!File.Exists(exe) && !File.Exists(loc.DesktopLink) && !Directory.Exists(loc.Menu) &&
                Directory.GetDirectories(first).Length == 0 && File.ReadAllText(oldFile) == "keep", "uninstall from original location after record loss");
            string existingFolder = Directory.CreateDirectory(Path.Combine(sandbox, "existing empty folder")).FullName;
            using (var data = Fixture("empty folder")) package.Install(data, existingFolder, false);
            package.Uninstall(existingFolder);
            Check(Directory.Exists(existingFolder) && Directory.GetFileSystemEntries(existingFolder).Length == 0, "retain pre-existing destination folder");
            Console.WriteLine("PASS: custom paths, repeated setup, desktop options and targets, relocation, locked-file retry, protected user files, inventory repair and uninstall.");
        }

        private static void CheckStartupOptions(string sandbox)
        {
            var loc = new Location(sandbox);
            var package = new Package(loc);
            string first = Path.Combine(sandbox, "自选 位置", "CatDesk");
            string moved = Path.Combine(sandbox, "迁移后", "CatDesk");
            string exe, target;
            Check(loc.Startup.TryRead(out target) && target == null, "auto-start initially off");
            using (var data = Fixture("first")) exe = package.Install(data, first, false);
            Check(!File.Exists(loc.Startup.FileName), "ordinary install leaves startup alone");
            using (var data = Fixture("enabled")) exe = package.Install(data, first, false, true);
            CheckLink(loc.Startup.FileName, exe, "--startup");
            Check(!File.Exists(loc.DesktopLink), "startup independent of desktop shortcut");
            var tray = new CatInWindows.StartupShortcut(Path.GetDirectoryName(loc.Startup.FileName), Location.Product);
            Check(tray.TryRead(out target) && Location.Same(target, exe), "tray sees install choice");
            tray.Set(false, exe);
            using (var data = Fixture("off")) exe = package.Install(data, first, true);
            Check(!File.Exists(loc.Startup.FileName) && File.Exists(loc.DesktopLink), "update preserves most recent tray opt-out");

            tray.Set(true, exe);
            using (var data = Fixture("moved")) exe = package.Install(data, moved, false);
            CheckLink(loc.Startup.FileName, exe, "--startup");
            Check(!Directory.Exists(first), "relocation retired previous executable");
            bool rolledBack = false;
            using (File.Open(loc.RecordFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { using (var data = Fixture("failed update")) package.Install(data, moved, false, false); }
                catch (IOException) { rolledBack = true; }
            }
            Check(rolledBack && File.Exists(exe), "failed install retained previous version");
            CheckLink(loc.Startup.FileName, exe, "--startup");

            using (var data = Fixture("disabled")) exe = package.Install(data, moved, true, false);
            Check(!File.Exists(loc.Startup.FileName), "installer can disable startup");
            File.Copy(loc.DesktopLink, loc.Startup.FileName);
            Check(!tray.TryRead(out target), "unrelated shortcut treated as unavailable");
            bool conflict = false;
            try { using (var data = Fixture("conflict")) package.Install(data, moved, true, true); }
            catch (IOException) { conflict = true; }
            Check(conflict && File.Exists(exe), "foreign startup shortcut survives failed opt-in");
            CheckLink(loc.Startup.FileName, exe, "");
            package.Uninstall(moved);
            Check(File.Exists(loc.Startup.FileName), "uninstall preserves foreign shortcut");
            File.Delete(loc.Startup.FileName);
            using (var data = Fixture("fresh")) package.Install(data, first, false, true);
            package.Uninstall(first);
            Check(!File.Exists(loc.Startup.FileName), "uninstall removes managed startup shortcut");
            Console.WriteLine("PASS: opt-in startup, shared tray/installer state, relocation, rollback, foreign links and uninstall cleanup.");
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2 && args[0] == "--fixture-running")
                {
                    using (var exit = EventWaitHandle.OpenExisting(args[1]))
                    using (var ready = EventWaitHandle.OpenExisting(args[1] + ".ready"))
                    { ready.Set(); return exit.WaitOne(30000) ? 0 : 1; }
                }
                string sandbox = Path.Combine(Path.GetFullPath(args[0]), "sandbox-" + Guid.NewGuid().ToString("N"));
                var loc = new Location(sandbox);
                var package = new Package(loc);
                string fixtureExe;
                using (var first = Fixture("fixture one")) fixtureExe = package.Install(first);
                Check(File.ReadAllText(fixtureExe) == "fixture one", "fixture install");
                Check(new FileInfo(Path.Combine(loc.Menu, Location.Product + ".lnk")).Length > 20, "start shortcut");
                Check(new FileInfo(Path.Combine(loc.Menu, "卸载" + Location.Product + ".lnk")).Length > 20, "uninstall shortcut");
                bool restricted = package.RegistrationRestricted;
                if (!restricted)
                    using (var key = Registry.CurrentUser.OpenSubKey(loc.UninstallKey, false))
                        Check(key != null && (key.GetValue("InstallLocation") as string) == loc.Root, "Windows uninstall registration");
                Check(!Package.TryRegistration(delegate { throw new UnauthorizedAccessException(); }), "registry permission fallback");
                Check(!Package.TryRegistration(delegate { throw new System.Security.SecurityException(); }), "registry policy fallback");
                bool ioPropagated = false;
                try { Package.TryRegistration(delegate { throw new IOException("test"); }); }
                catch (IOException) { ioPropagated = true; }
                Check(ioPropagated, "unrelated failures must propagate");
                using (var second = Fixture("fixture two")) fixtureExe = package.Install(second);
                Check(File.ReadAllText(fixtureExe) == "fixture two" && Directory.GetDirectories(loc.Root, "v-*").Length == 1, "fixture upgrade");
                // Model a running 1.0 release using its original static-art layout and inventory.
                string oldRoot = Path.GetDirectoryName(fixtureExe);
                string fixtureGifs = Path.Combine(oldRoot, "assets", "gifs");
                foreach (var testClip in Directory.GetFiles(fixtureGifs, "*.gif", SearchOption.AllDirectories)) File.Delete(testClip);
                foreach (var subdir in Directory.GetDirectories(fixtureGifs)) Directory.Delete(subdir);
                Directory.Delete(fixtureGifs);
                File.WriteAllText(Path.Combine(oldRoot, "assets", "cat.png"), "old cat");
                File.WriteAllLines(Path.Combine(oldRoot, ".catdesk-files"), new[] { "CatDesk.exe", "Uninstall.exe", "assets/cat.ico", "assets/cat.png" });
                File.Copy(Assembly.GetExecutingAssembly().Location, fixtureExe, true);
                string final;
                using (var embedded = Assembly.LoadFile(Path.GetFullPath(args[1])).GetManifestResourceStream("payload.zip"))
                {
                    using (var exit = new EventWaitHandle(false, EventResetMode.AutoReset, loc.ExitEvent))
                    using (var ready = new EventWaitHandle(false, EventResetMode.AutoReset, loc.ExitEvent + ".ready"))
                    using (var oldPet = Process.Start(new ProcessStartInfo(fixtureExe, "--fixture-running " + loc.ExitEvent)
                        { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        try
                        {
                            Check(ready.WaitOne(15000), "running legacy fixture");
                            final = package.Install(embedded);
                            Check(oldPet.WaitForExit(2000) && oldPet.ExitCode == 0 && !Directory.Exists(oldRoot), "graceful upgrade and legacy cleanup");
                        }
                        finally { exit.Set(); oldPet.WaitForExit(3000); }
                    }
                    Check(File.Exists(final) && new FileInfo(final).Length > 4096, "production executable");
                    string clipDir = Path.Combine(Path.GetDirectoryName(final), "assets", "gifs");
                    var installed = Directory.GetFiles(clipDir, "*.gif", SearchOption.AllDirectories);
                    Check(installed.Length == CatInWindows.InteractionClips.LastClip, "installed animation count");
                    foreach (string target in installed)
                    {
                        string relative = target.Substring(clipDir.Length + 1);
                        string source = Path.Combine(args[2], relative);
                        using (var expected = File.OpenRead(source))
                        using (var actual = File.OpenRead(target))
                        using (var h = System.Security.Cryptography.SHA256.Create())
                            Check(BitConverter.ToString(h.ComputeHash(expected)) == BitConverter.ToString(h.ComputeHash(actual)), "approved GIF: " + relative);
                    }
                    File.WriteAllText(final, "broken");
                    embedded.Position = 0;
                    string repaired = package.Install(embedded);
                    Check(final == repaired && new FileInfo(final).Length > 4096, "repair");
                    embedded.Position = 0;
                    using (var z = new ZipArchive(embedded, ZipArchiveMode.Read, true))
                    {
                        foreach (var ent in z.Entries)
                            using (var input = ent.Open())
                            using (var output = File.OpenRead(Path.Combine(Path.GetDirectoryName(final), ent.FullName)))
                            using (var h = System.Security.Cryptography.SHA256.Create())
                                Check(BitConverter.ToString(h.ComputeHash(input)) == BitConverter.ToString(h.ComputeHash(output)), "installed bytes: " + ent.FullName);
                    }
                }
                string stray = Path.Combine(loc.Root, "user-file.txt");
                File.WriteAllText(stray,"preserve");
                package.Uninstall();
                if (!restricted)
                    using (var key = Registry.CurrentUser.OpenSubKey(loc.UninstallKey, false)) Check(key == null, "registration cleanup");
                Check(!File.Exists(final) && !Directory.Exists(loc.Menu) && File.ReadAllText(stray) == "preserve", "uninstall / preserve unmanaged file");
                using (var fresh = Fixture("fixture reinstall")) package.Install(fresh);
                Check(File.ReadAllText(stray) == "preserve", "reinstall with unrelated files");
                File.Delete(stray);
                package.Uninstall();
                Check(!Directory.Exists(loc.Root), "clean removal");
                CheckInstallOptions(Path.Combine(sandbox, "install-options"));
                CheckStartupOptions(Path.Combine(sandbox, "startup-options"));
                Console.WriteLine("PASS: isolated per-user install, running legacy upgrade, exact animation payload, Start menu shortcuts, same-version repair, uninstall and reinstall with user files.");
                Console.WriteLine(restricted ? "PASS: actual restricted-HKCU install/uninstall fallback." : "PASS: isolated HKCU registration and removal.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
        }
    }
}
