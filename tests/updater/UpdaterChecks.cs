using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using KTGameBooster;

internal static class UpdaterChecks
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Expect<T>(Action operation) where T : Exception
    {
        try { operation(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static MemoryStream Package(string filename, byte[] payload)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        using (var entry = zip.CreateEntry(filename).Open())
            entry.Write(payload, 0, payload.Length);
        stream.Position = 0;
        return stream;
    }

    private static string FileSha(string path)
    {
        using (var input = File.OpenRead(path))
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "");
    }

    private static void Run(string root, string packageDir)
    {
        string hash = new string('A', 64);
        Assert(UpdateService.ParseSidecarHash(hash + "  " + UpdateService.ZipName + "\r\n") == hash,
            "Official checksum sidecar format not accepted");
        Assert(UpdateService.ParseSidecarHash(hash) == hash, "Plain legacy SHA-256 format not accepted");
        Expect<InvalidDataException>(() => UpdateService.ParseSidecarHash("checksum pending"));
        Assert(UpdateService.IsGitHubDownloadUri(new Uri("https://github.com/KT-TWEAKS/kt-game-booster-public/releases")),
            "GitHub origin not accepted");
        Assert(UpdateService.IsGitHubDownloadUri(new Uri("https://release-assets.githubusercontent.com/")),
            "GitHub release asset origin not accepted");
        Assert(!UpdateService.IsGitHubDownloadUri(new Uri("https://example.org/")), "Unrelated origin accepted");

        using (var input = new MemoryStream(new byte[] { 1, 2, 3 }))
        using (var output = new MemoryStream())
        {
            UpdateService.CopyBounded(input, output, 4, 3);
            Assert(output.Length == 3, "Bounded copy changed payload length");
            input.Position = 0;
            Expect<InvalidDataException>(() => UpdateService.CopyBounded(input, Stream.Null, 4, 4));
        }

        string installed = Path.Combine(root, "Installed.exe");
        string candidate = Path.Combine(root, "Verified.tmp");
        string config = Path.Combine(root, "gamemode.toml");
        string profiles = Path.Combine(root, "profiles");
        Directory.CreateDirectory(profiles);
        string profile = Path.Combine(profiles, "custom.toml");
        File.WriteAllText(installed, "old build");
        File.WriteAllText(config, "existing settings");
        File.WriteAllText(profile, "existing profile");

        using (var missing = Package("README.txt", Encoding.UTF8.GetBytes("not an update")))
            Expect<InvalidDataException>(() => UpdateService.ExtractApplication(missing, candidate));
        Assert(!File.Exists(candidate), "Unsupported package wrote a candidate");
        using (var valid = Package("KTGameBooster.exe", Encoding.UTF8.GetBytes("new build")))
            UpdateService.ExtractApplication(valid, candidate);
        Expect<ApplicationException>(() => UpdateService.ReplaceApplication(candidate, installed,
            () => { throw new ApplicationException("simulated process start failure"); }));
        Assert(File.ReadAllText(installed) == "old build", "Could not roll back previous executable");
        File.WriteAllText(candidate, "new build");
        UpdateService.ReplaceApplication(candidate, installed,
            () => Assert(File.ReadAllText(installed) == "new build", "Candidate was not installed before launch"));
        Assert(File.ReadAllText(installed) == "new build", "Replacement did not complete");
        Assert(File.ReadAllText(installed + ".previous") == "old build", "Manual rollback backup was not kept");
        Assert(File.ReadAllText(config) == "existing settings" && File.ReadAllText(profile) == "existing profile",
            "Replacement changed user configuration");

        string engine = Path.Combine(root, "embedded-engine.dll");
        var sample = Encoding.UTF8.GetBytes("inert embedded fixture");
        File.WriteAllText(engine, "prior fixture");
        using (var source = new MemoryStream(sample))
        using (var verified = EmbeddedEngineFile.OpenVerified(engine, source))
        {
            Assert(verified.Length == sample.Length, "Engine handle is not the verified file");
            Expect<IOException>(() => { using (File.OpenWrite(engine)) { } });
        }
        Assert(File.ReadAllBytes(engine).SequenceEqual(sample), "Embedded engine was not replaced");
        using (var source = new MemoryStream(sample))
        using (var verified = EmbeddedEngineFile.OpenVerified(engine, source))
            Assert(verified.ReadByte() == sample[0], "Already matching engine cannot be opened");
        Expect<InvalidDataException>(() => EmbeddedEngineFile.OpenVerified(engine, null));
        Assert(!Directory.GetFiles(root, "*.engine-*").Any(), "Engine extraction left a staging file");

        if (!string.IsNullOrEmpty(packageDir))
        {
            string zip = Path.Combine(packageDir, UpdateService.ZipName);
            string sidecar = Path.Combine(packageDir, UpdateService.ShaName);
            Assert(UpdateService.ParseSidecarHash(File.ReadAllText(sidecar)).Equals(FileSha(zip),
                StringComparison.OrdinalIgnoreCase), "Built ZIP and SHA-256 sidecar disagree");
            using (var input = File.OpenRead(zip)) UpdateService.ExtractApplication(input, candidate);
            string standalone = Path.Combine(packageDir, Path.GetFileNameWithoutExtension(UpdateService.ZipName) + ".exe");
            Assert(FileSha(standalone).Equals(FileSha(candidate), StringComparison.OrdinalIgnoreCase),
                "ZIP does not carry the same standalone executable");
            // Official CI-built module only, with the exact same dependency search
            // and file sharing as WPF startup; do not call any optimization APIs.
            string builtEngine = Path.GetFullPath(Path.Combine(packageDir, "..", "release", "ktengine.dll"));
            using (var releaseResource = File.OpenRead(builtEngine))
            using (var pinned = EmbeddedEngineFile.OpenVerified(builtEngine, releaseResource))
                Assert(EmbeddedEngineFile.PinVerifiedModule(builtEngine) != IntPtr.Zero, "Built engine did not load");
        }
    }

    private static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "KTUpdaterChecks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Run(root, args.Length == 1 ? args[0] : null);
            Console.WriteLine("Updater checks passed: bounds, sidecar, supported package, rollback, config preservation.");
            return 0;
        }
        finally { Directory.Delete(root, true); }
    }
}
