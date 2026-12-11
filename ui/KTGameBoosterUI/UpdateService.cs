using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace KTGameBooster
{
    internal sealed class UpdateCheckResult
    {
        public bool UpdateAvailable;
        public string Tag;
        public string ZipPath;
        public string Sha256;
        public string Message;
        public long ZipSize;
    }

    internal static class UpdateService
    {
        internal const string Repository = "KT-TWEAKS/kt-game-booster-public";
        internal const string CurrentTag = "v1.0-relaunch.12";
        internal const string ProductVersion = "1.0";
        internal static readonly string ZipName = "KTGameBooster-v" + ProductVersion + "-win-x64.zip";
        internal static readonly string ShaName = ZipName + ".sha256";
        private static readonly Regex ReleaseTag = new Regex(
            @"^v1\.0-relaunch\.(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private const int MaxReleaseIndexBytes = 2 * 1024 * 1024;
        private const int MaxZipBytes = 32 * 1024 * 1024;
        private const int MaxAppBytes = 64 * 1024 * 1024;
        private const int MaxSidecarBytes = 4096;
        private const int RequestTimeoutMs = 15000;
        private const string AppEntryName = "KTGameBooster.exe";

        internal static UpdateCheckResult CheckAndDownload()
        {
            string updateDir = null;
            try
            {
                var release = GetApiReleases().Where(x => x != null && !x.draft && ParseRevision(x.tag_name) >= 0)
                    .OrderByDescending(x => ParseRevision(x.tag_name)).FirstOrDefault();
                if (release == null || ParseRevision(release.tag_name) <= ParseRevision(CurrentTag))
                    return new UpdateCheckResult { Tag = CurrentTag, Message = "Atualizado · verificação automática pelo GitHub ligada" };

                var sidecar = FindAsset(release, ShaName, MaxSidecarBytes);
                string expected = ParseSidecarHash(Encoding.UTF8.GetString(ReadGitHub(AssetUri(release, sidecar), MaxSidecarBytes, sidecar.size)));
                var package = FindAsset(release, ZipName, MaxZipBytes);
                if (!string.IsNullOrEmpty(package.digest) &&
                    !package.digest.Equals("sha256:" + expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O SHA-256 da release não confere com o arquivo de verificação.");

                updateDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "KTGameBooster", "Updates", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(updateDir);
                string zip = Path.Combine(updateDir, ZipName);
                using (var output = new FileStream(zip, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    ReadGitHub(AssetUri(release, package), MaxZipBytes, package.size, output);
                string actual;
                using (var file = File.Open(zip, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    actual = ComputeSha256(file);
                    if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("O SHA-256 publicado não confere com o ZIP.");
                    file.Position = 0;
                    using (var archive = new ZipArchive(file, ZipArchiveMode.Read, true))
                        GetApplicationEntry(archive);
                }
                return new UpdateCheckResult
                {
                    UpdateAvailable = true, Tag = release.tag_name, ZipPath = zip, Sha256 = actual,
                    ZipSize = new FileInfo(zip).Length,
                    Message = "Atualização " + release.tag_name + " baixada e verificada"
                };
            }
            catch (WebException)
            {
                TryDeleteDirectory(updateDir);
                return Failure("Não foi possível consultar a atualização no GitHub. Tente novamente mais tarde.");
            }
            catch (Exception ex)
            {
                TryDeleteDirectory(updateDir);
                return Failure("Auto-update temporariamente indisponível: " + ex.Message);
            }
        }

        private sealed class GitHubRelease
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public GitHubAsset[] assets { get; set; }
        }

        private sealed class GitHubAsset
        {
            public string name { get; set; }
            public long size { get; set; }
            public string digest { get; set; }
        }

        private static GitHubRelease[] GetApiReleases()
        {
            var endpoint = new Uri("https://api.github.com/repos/" + Repository + "/releases?per_page=50");
            string json = Encoding.UTF8.GetString(ReadGitHub(endpoint, MaxReleaseIndexBytes, -1));
            return new JavaScriptSerializer().Deserialize<GitHubRelease[]>(json) ?? new GitHubRelease[0];
        }

        private static GitHubAsset FindAsset(GitHubRelease release, string name, int max)
        {
            var entries = (release.assets ?? new GitHubAsset[0]).Where(x =>
                x != null && name.Equals(x.name, StringComparison.Ordinal)).ToArray();
            if (entries.Length != 1 || entries[0].size <= 0 || entries[0].size > max)
                throw new InvalidDataException("Asset ausente ou com tamanho inválido: " + name);
            return entries[0];
        }

        private static Uri AssetUri(GitHubRelease release, GitHubAsset asset) =>
            new Uri("https://github.com/" + Repository + "/releases/download/" +
                Uri.EscapeDataString(release.tag_name) + "/" + Uri.EscapeDataString(asset.name));

        private static byte[] ReadGitHub(Uri uri, int maximum, long expectedSize)
        {
            using (var output = new MemoryStream())
            {
                ReadGitHub(uri, maximum, expectedSize, output);
                return output.ToArray();
            }
        }

        private static void ReadGitHub(Uri uri, int maximum, long expectedSize, Stream output)
        {
            for (int redirects = 0; redirects <= 4; redirects++)
            {
                if (!IsGitHubDownloadUri(uri)) throw new InvalidDataException("Origem de atualização inválida.");
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.AllowAutoRedirect = false;
                request.Timeout = RequestTimeoutMs;
                request.ReadWriteTimeout = RequestTimeoutMs;
                request.UserAgent = "KTGameBooster/" + ProductVersion;
                request.Accept = uri.IdnHost == "api.github.com" ? "application/vnd.github+json" : "application/octet-stream";
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                    {
                        string location = response.Headers[HttpResponseHeader.Location];
                        if (string.IsNullOrEmpty(location) || !Uri.TryCreate(uri, location, out uri))
                            throw new InvalidDataException("Redirecionamento de atualização inválido.");
                        continue;
                    }
                    if (status != 200 || response.ContentLength > maximum ||
                        (expectedSize >= 0 && response.ContentLength >= 0 && response.ContentLength != expectedSize))
                        throw new InvalidDataException("Resposta de atualização com tamanho inválido.");
                    using (var input = response.GetResponseStream())
                        CopyBounded(input, output, maximum, expectedSize, TimeSpan.FromSeconds(45));
                    return;
                }
            }
            throw new InvalidDataException("A atualização excedeu o limite de redirecionamentos.");
        }

        internal static bool IsGitHubDownloadUri(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
                !string.IsNullOrEmpty(uri.UserInfo)) return false;
            return uri.IdnHost == "api.github.com" || uri.IdnHost == "github.com" ||
                uri.IdnHost == "release-assets.githubusercontent.com" || uri.IdnHost == "objects.githubusercontent.com" ||
                uri.IdnHost == "github-releases.githubusercontent.com";
        }

        internal static string ParseSidecarHash(string text)
        {
            var match = Regex.Match((text ?? "").Trim().TrimStart('\uFEFF'),
                @"\A([0-9a-f]{64})(?:[ \t]+\*?" + Regex.Escape(ZipName) + @")?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) throw new InvalidDataException("Arquivo SHA-256 da atualização inválido.");
            return match.Groups[1].Value;
        }

        internal static void CopyBounded(Stream input, Stream output, long maximum, long expectedSize, TimeSpan? timeLimit = null)
        {
            if (input == null || maximum <= 0 || expectedSize > maximum) throw new InvalidDataException("Tamanho inválido.");
            var watch = timeLimit.HasValue ? Stopwatch.StartNew() : null;
            var buffer = new byte[81920];
            long count = 0;
            for (;;)
            {
                if (watch != null && watch.Elapsed > timeLimit.Value) throw new IOException("Tempo limite da atualização excedido.");
                int size = input.Read(buffer, 0, buffer.Length);
                if (size <= 0) break;
                count += size;
                if (count > maximum || (expectedSize >= 0 && count > expectedSize))
                    throw new InvalidDataException("O download excedeu o tamanho permitido.");
                output.Write(buffer, 0, size);
            }
            if (count == 0 || (expectedSize >= 0 && count != expectedSize))
                throw new InvalidDataException("Arquivo de atualização truncado ou vazio.");
        }

        internal static bool StartInstaller(UpdateCheckResult update, int oldPid, string targetDirectory)
        {
            if (update == null || !update.UpdateAvailable || !File.Exists(update.ZipPath)) return false;
            string currentExe = Process.GetCurrentProcess().MainModule.FileName;
            string updaterExe = Path.Combine(Path.GetTempPath(), "KTGameBooster-Updater-" + Guid.NewGuid().ToString("N") + ".exe");
            try
            {
                File.Copy(currentExe, updaterExe, false);
                var psi = new ProcessStartInfo
                {
                    FileName = updaterExe, UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
                    Arguments = JoinArguments("--apply-update", oldPid.ToString(), update.ZipPath,
                        Path.GetFullPath(targetDirectory), Path.GetFileName(currentExe), update.Sha256, update.Tag)
                };
                using (var launched = Process.Start(psi))
                {
                    if (launched != null) return true;
                }
                TryDeleteFile(updaterExe);
                return false;
            }
            catch
            {
                TryDeleteFile(updaterExe);
                throw;
            }
        }

        internal static bool TryRunApplyMode(string[] args)
        {
            if (args == null || args.Length == 0 || !args[0].Equals("--apply-update", StringComparison.OrdinalIgnoreCase)) return false;
            string helperExe = Process.GetCurrentProcess().MainModule.FileName;
            if (args.Length != 7 || !IsApplyHelper(helperExe)) return true;
            string target = null;
            string stage = null;
            try
            {
                target = Path.GetFullPath(args[3]);
                string exeName = args[4];
                string expectedSha = args[5];
                string tag = args[6];
                if (!int.TryParse(args[1], out int oldPid) || oldPid <= 0 ||
                    exeName != Path.GetFileName(exeName) || !exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    !Regex.IsMatch(expectedSha, @"\A[0-9a-f]{64}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                    ParseRevision(tag) <= ParseRevision(CurrentTag))
                    throw new InvalidDataException("Parâmetros de atualização inválidos.");
                string destination = Path.Combine(target, exeName);
                EnsureApplicationFile(destination);

                try
                {
                    using (var old = Process.GetProcessById(oldPid))
                        if (!old.WaitForExit(30000)) throw new InvalidOperationException("O aplicativo antigo não encerrou a tempo.");
                }
                catch (ArgumentException) { }

                stage = Path.Combine(target, ".kt-update-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                string candidate = Path.Combine(stage, AppEntryName);
                // Hash and extract from the same open, read-only file handle.
                using (var package = File.Open(args[2], FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (package.Length <= 0 || package.Length > MaxZipBytes ||
                        !ComputeSha256(package).Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Pacote de atualização ausente ou com SHA-256 inválido.");
                    package.Position = 0;
                    ExtractApplication(package, candidate);
                }

                // The executable being replaced must be the same build copied
                // into this helper. Refuse a changed destination, not just a
                // different filename in the install directory.
                using (var helper = File.OpenRead(helperExe))
                using (var installed = File.OpenRead(destination))
                {
                    if (helper.Length != installed.Length || !ComputeSha256(helper).Equals(
                        ComputeSha256(installed), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("O aplicativo de destino mudou desde o início da atualização.");
                }

                ReplaceApplication(candidate, destination, () =>
                {
                    using (var process = Process.Start(new ProcessStartInfo
                    {
                        FileName = destination, WorkingDirectory = target, UseShellExecute = false,
                        Arguments = Quote("--updated=" + tag)
                    }))
                    {
                        if (process == null) throw new InvalidOperationException("Não foi possível iniciar a nova versão.");
                    }
                });
                LogUpdate(target, "atualizado para " + tag);
            }
            catch (Exception ex)
            {
                LogUpdate(target, "falha: " + ex.Message);
            }
            finally
            {
                TryDeleteDirectory(stage);
                MoveFileEx(helperExe, null, 4);
            }
            return true;
        }

        private static bool IsApplyHelper(string path)
        {
            const string prefix = "KTGameBooster-Updater-";
            string file = Path.GetFileNameWithoutExtension(path);
            return file.StartsWith(prefix, StringComparison.Ordinal) &&
                Guid.TryParseExact(file.Substring(prefix.Length), "N", out _) &&
                Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                Path.GetDirectoryName(path).TrimEnd(Path.DirectorySeparatorChar)
                    .Equals(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }

        internal static void ExtractApplication(Stream package, string candidate)
        {
            using (var archive = new ZipArchive(package, ZipArchiveMode.Read, true))
            {
                var entry = GetApplicationEntry(archive);
                using (var input = entry.Open())
                using (var output = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    CopyBounded(input, output, MaxAppBytes, entry.Length);
                    output.Flush(true);
                }
            }
        }

        private static ZipArchiveEntry GetApplicationEntry(ZipArchive archive)
        {
            // The official package carries only the standalone EXE with embedded assets.
            if (archive.Entries.Count != 1 ||
                !archive.Entries[0].FullName.Equals(AppEntryName, StringComparison.Ordinal) ||
                archive.Entries[0].Length <= 0 || archive.Entries[0].Length > MaxAppBytes)
                throw new InvalidDataException("O ZIP deve conter apenas KTGameBooster.exe.");
            return archive.Entries[0];
        }

        private static void EnsureApplicationFile(string path)
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidDataException("Destino da atualização não é um aplicativo local regular.");
        }

        internal static void ReplaceApplication(string candidate, string destination, Action launch)
        {
            EnsureApplicationFile(destination);
            string previous = destination + ".previous";
            if (File.Exists(previous)) EnsureApplicationFile(previous);
            File.Replace(candidate, destination, previous, true);
            try
            {
                launch();
            }
            catch (Exception startError)
            {
                try { File.Replace(previous, destination, null, true); }
                catch (Exception restoreError)
                {
                    throw new IOException("Falha ao restaurar o aplicativo anterior. Backup mantido em " + previous,
                        new AggregateException(startError, restoreError));
                }
                throw;
            }
            // Retain one known prior build for manual recovery; Process.Start
            // success does not establish that the new UI is healthy.
        }

        private static void LogUpdate(string target, string message)
        {
            if (target == null) return;
            try { File.AppendAllText(Path.Combine(target, "kt-update.log"), DateTime.Now.ToString("s") + " " + message + Environment.NewLine); }
            catch { }
        }

        private static void TryDeleteFile(string path) { try { if (path != null) File.Delete(path); } catch { } }
        private static void TryDeleteDirectory(string path) { try { if (path != null) Directory.Delete(path, true); } catch { } }

        private static int ParseRevision(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return -1;
            var match = ReleaseTag.Match(tag.Trim());
            return match.Success && int.TryParse(match.Groups[1].Value, out int value) ? value : -1;
        }

        private static string ComputeSha256(Stream stream)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static string JoinArguments(params string[] args) => string.Join(" ", args.Select(Quote));

        private static string Quote(string value)
        {
            value = value ?? "";
            var result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"')
                {
                    result.Append('\\', slashes * 2 + 1).Append('"');
                    slashes = 0;
                    continue;
                }
                result.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            result.Append('\\', slashes * 2).Append('"');
            return result.ToString();
        }
        private static UpdateCheckResult Failure(string message) => new UpdateCheckResult { Message = message };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string destination, int flags);
    }
}
