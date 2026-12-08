using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace CatInWindows
{
    internal sealed class StartupShortcut
    {
        internal const string Argument = "--startup";
        internal const string InstallationMutex = @"Local\CatDesk.Installation";
        internal const string UnavailableMessage = "无法访问当前用户的启动快捷方式，或启动文件夹中有其他同名文件。";
        internal readonly string FileName;
        private readonly string description;

        internal StartupShortcut(string folder, string title)
        {
            FileName = String.IsNullOrEmpty(folder) ? null : Path.Combine(folder, title + ".lnk");
            description = title + " · 开机自启";
        }

        internal static StartupShortcut ForCurrentUser(string title)
        {
            return new StartupShortcut(Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                Environment.SpecialFolderOption.DoNotVerify), title);
        }

        // A missing shortcut means off. A foreign or unreadable entry is left alone.
        internal bool TryRead(out string target)
        {
            target = null;
            try { return Read(out target); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        private bool Read(out string target)
        {
            target = null;
            if (FileName == null) return false;
            try
            {
                var attributes = File.GetAttributes(FileName);
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return false;
                var link = WindowsShortcut.Read(FileName);
                if (link.Description != description || link.Arguments != Argument || String.IsNullOrEmpty(link.Target)) return false;
                target = link.Target;
                return true;
            }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
        }

        // A null choice keeps the current setting and retargets an enabled entry on upgrade.
        internal bool Apply(bool? enabled, string executable, out string previousTarget)
        {
            if (!Read(out previousTarget))
            {
                if (enabled == true) throw new IOException(UnavailableMessage);
                return false;
            }
            string target = (enabled ?? (previousTarget != null)) ? Path.GetFullPath(executable) : null;
            if (String.Equals(previousTarget, target, StringComparison.OrdinalIgnoreCase)) return false;
            if (target == null)
            {
                File.Delete(FileName);
                return true;
            }

            string directory = Path.GetDirectoryName(FileName);
            Directory.CreateDirectory(directory);
            string stem = "CatDesk-" + Guid.NewGuid().ToString("N");
            // An interrupted write must not leave a second launchable shortcut in Startup.
            string temporary = Path.Combine(Path.GetTempPath(), stem + ".lnk");
            string staged = Path.Combine(directory, stem + ".tmp");
            try
            {
                WindowsShortcut.Write(temporary, target, Argument, description);
                File.Copy(temporary, staged);
                if (previousTarget == null) File.Move(staged, FileName);
                else File.Replace(staged, FileName, null);
            }
            finally
            {
                DiscardTemporary(staged);
                DiscardTemporary(temporary);
            }
            return true;
        }

        internal void Set(bool enabled, string executable)
        {
            string previous;
            Apply(enabled, executable, out previous);
        }

        private static void DiscardTemporary(string file)
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed class WindowsShortcut
    {
        internal readonly string Target, Arguments, Description;

        private WindowsShortcut(object link)
        {
            Target = Get(link, "TargetPath");
            Arguments = Get(link, "Arguments");
            Description = Get(link, "Description");
        }

        internal static WindowsShortcut Read(string file)
        {
            WindowsShortcut result = null;
            WithLink(file, delegate(object link) { result = new WindowsShortcut(link); });
            return result;
        }

        internal static void Write(string file, string target, string arguments, string description)
        {
            WithLink(file, delegate(object link)
            {
                Set(link, "TargetPath", target);
                Set(link, "Arguments", arguments);
                Set(link, "WorkingDirectory", Path.GetDirectoryName(target));
                Set(link, "Description", description);
                link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            });
        }

        private static string Get(object link, string name)
        {
            return (string)link.GetType().InvokeMember(name, BindingFlags.GetProperty, null, link, null);
        }

        private static void Set(object link, string name, string value)
        {
            link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, new object[] { value });
        }

        private static void WithLink(string file, Action<object> visit)
        {
            object shell = null, link = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { file });
                visit(link);
            }
            catch (COMException ex) { throw new IOException("无法访问 Windows 快捷方式。", ex); }
            catch (TargetInvocationException ex) { throw new IOException("无法访问 Windows 快捷方式。", ex.GetBaseException()); }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject(link);
                if (shell != null) Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}
