using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

namespace KTGameBooster
{
    public partial class App : Application
    {
        internal static bool SafeMode { get; private set; }

        internal static void SetSafeMode(bool enabled)
        {
            SafeMode = enabled;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            if (UpdateService.TryRunApplyMode(e.Args))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                base.OnStartup(e);
                Shutdown(0);
                return;
            }
            base.OnStartup(e);
            SafeMode = e.Args != null && Array.Exists(e.Args,
                a => string.Equals(a, "--safe-mode", StringComparison.OrdinalIgnoreCase));

            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);

            DispatcherUnhandledException += (s, args) =>
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kt-ui.log"),
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] DISPATCHER\n" +
                        args.Exception + "\n\n");
                }
                catch { }
                args.Handled = true;
            };

            if (!LoadEmbeddedEngine())
            {
                MessageBox.Show("Não foi possível verificar e carregar o motor do Game Booster. Nenhuma otimização foi aplicada. Consulte kt-ui.log.",
                    "KT Game Booster", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }
            ExtractBundledData();

            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }

        private static bool LoadEmbeddedEngine()
        {
            try
            {
                string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ktengine.dll"));
                var asm = Assembly.GetExecutingAssembly();
                using (var resource = asm.GetManifestResourceStream("KTGameBooster.Engine.ktengine.dll"))
                using (var verified = EmbeddedEngineFile.OpenVerified(path, resource))
                {
                    // Keep the verified file open without write/delete sharing until
                    // Windows pins this exact module. Resolve dependencies locally or
                    // in System32 instead of consulting the working directory/PATH.
                    const uint SearchDllLoadDir = 0x00000100;
                    const uint SearchSystem32 = 0x00000800;
                    if (LoadLibraryExW(path, IntPtr.Zero, SearchDllLoadDir | SearchSystem32) == IntPtr.Zero)
                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }
                return true;
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kt-ui.log"),
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] ENGINE VERIFICATION\n{ex}\n\n");
                }
                catch { }
                return false;
            }
        }

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string filename, IntPtr file, uint flags);

        private static void ExtractBundledData()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                var asm = Assembly.GetExecutingAssembly();
                foreach (string name in asm.GetManifestResourceNames())
                {
                    string fileName;
                    if (name.StartsWith("KTGameBooster.Config.", StringComparison.Ordinal))
                        fileName = name.Substring("KTGameBooster.Config.".Length);
                    else if (name.StartsWith("KTGameBooster.Profiles.", StringComparison.Ordinal))
                        fileName = "profiles\\" + name.Substring("KTGameBooster.Profiles.".Length);
                    else
                        continue;

                    string dst = Path.Combine(baseDir, fileName);
                    if (File.Exists(dst)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    using (var s = asm.GetManifestResourceStream(name))
                    using (var fs = File.Create(dst))
                        s.CopyTo(fs);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kt-ui.log"),
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] BUNDLED DATA EXTRACTION\n{ex}\n\n");
                }
                catch { }
            }
        }
    }
}
