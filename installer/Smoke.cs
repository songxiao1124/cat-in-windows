using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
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
                    using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(variation);
                for (int i=1; i<=16; i++)
                    using (var w = new StreamWriter(zip.CreateEntry("assets/gifs/" + i.ToString("00") + ".gif").Open())) w.Write(variation);
            }
            result.Position = 0;
            return result;
        }

        static void Check(bool passed, string message) { if (!passed) throw new InvalidOperationException(message); }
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
                foreach (var testClip in Directory.GetFiles(Path.Combine(oldRoot, "assets", "gifs"))) File.Delete(testClip);
                Directory.Delete(Path.Combine(oldRoot, "assets", "gifs"));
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
                    var approved = Directory.GetFiles(args[2], "*.gif");
                    Check(approved.Length == 16 && Directory.GetFiles(clipDir, "*.gif").Length == 16, "16 installed GIFs");
                    foreach (string source in approved)
                        using (var expected = File.OpenRead(source))
                        using (var actual = File.OpenRead(Path.Combine(clipDir, Path.GetFileName(source))))
                        using (var h = System.Security.Cryptography.SHA256.Create())
                            Check(BitConverter.ToString(h.ComputeHash(expected)) == BitConverter.ToString(h.ComputeHash(actual)), "approved GIF: " + Path.GetFileName(source));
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
                Console.WriteLine("PASS: isolated per-user install, running legacy upgrade, 16 exact GIFs, Start menu shortcuts, same-version repair, uninstall and reinstall with user files.");
                Console.WriteLine(restricted ? "PASS: actual restricted-HKCU install/uninstall fallback." : "PASS: isolated HKCU registration and removal.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
        }
    }
}
