using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CosmoPlayer
{
    /// <summary>
    /// Updates the program in place from this project's GitHub releases.
    ///
    /// Only one source is ever used: the latest release of cosmolabs-kr/Wallpaper, its file
    /// CosmoMediaPlayerPro-App.zip. The download is checked against the SHA-256 value GitHub
    /// reports for that file, unpacked into a folder beside the program, and checked again
    /// (it must contain the program, and the program inside must carry the release's version
    /// and be newer than this one). Only then are the files exchanged: each existing file is
    /// renamed aside (Windows allows that for files in use), the new one moved in. If anything
    /// fails on the way, the renamed files are put back. The files set aside are deleted the
    /// next time the program starts.
    /// </summary>
    internal static class SelfUpdate
    {
        private const string LatestRelease = "https://api.github.com/repos/cosmolabs-kr/Wallpaper/releases/latest";
        private const string DownloadPrefix = "https://github.com/cosmolabs-kr/Wallpaper/releases/download/";
        private const string PackageName = "CosmoMediaPlayerPro-App.zip";
        private const string OldSuffix = ".cosmo-old";
        private const long MaxBytes = 200L * 1024 * 1024;

        private static int busy;

        public static string InstallDir => AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        private static string StageDir => Path.Combine(InstallDir, "_update");

        /// <summary>"1.4.2", "v1.4.2" or "1.4.2+abc" as a version; 0.0.0 when it is none of these.</summary>
        public static Version Parse(string text)
        {
            var m = Regex.Match(text ?? "", @"(\d+)\.(\d+)\.(\d+)");
            return m.Success
                ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value))
                : new Version(0, 0, 0);
        }

        public static Version Current => Parse(Application.ProductVersion);

        /// <summary>
        /// First thing at start-up: when this copy was started by an update ("--after pid"), wait for
        /// the earlier copy to end; then remove what an earlier update left behind.
        /// </summary>
        public static void OnStart(string[] args)
        {
            try
            {
                int i = Array.FindIndex(args, a => string.Equals(a, "--after", StringComparison.OrdinalIgnoreCase));
                if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int pid))
                {
                    try { using (var earlier = Process.GetProcessById(pid)) earlier.WaitForExit(15000); }
                    catch (ArgumentException) { /* already gone */ }
                    Log.Write("started after an update (version " + Current + ")");
                }
                foreach (string old in Directory.EnumerateFiles(InstallDir, "*" + OldSuffix, SearchOption.AllDirectories))
                    try { File.Delete(old); } catch { /* still in use: next time */ }
                if (Directory.Exists(StageDir)) try { Directory.Delete(StageDir, true); } catch { /* next time */ }
            }
            catch (Exception ex) { Log.Write("update clean-up: " + ex.Message); }
        }

        /// <summary>Set once the new files are in place: Main starts the new copy when this one has closed.</summary>
        public static bool RestartPending;

        /// <summary>
        /// Called at the very end of Main, after the window has closed and the single-instance lock is
        /// released: starts the updated program. (Started any earlier, it would find this copy still
        /// holding the lock and quit.)
        /// </summary>
        public static void StartSuccessor()
        {
            if (!RestartPending) return;
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(InstallDir, "CosmoPlayer.exe"), RestartArguments())
                    { UseShellExecute = false, WorkingDirectory = InstallDir });
                Log.Write("update: started the new version");
            }
            catch (Exception ex) { Log.Write("update: installed, but the new version could not be started: " + ex.Message); }
        }

        /// <summary>The command line for the copy that takes over: the same options, plus "--after pid".</summary>
        public static string RestartArguments()
        {
            var kept = new List<string>();
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--after", StringComparison.OrdinalIgnoreCase)) { i++; continue; }
                kept.Add(args[i].IndexOf(' ') >= 0 ? "\"" + args[i] + "\"" : args[i]);
            }
            kept.Add("--after");
            kept.Add(Process.GetCurrentProcess().Id.ToString());
            return string.Join(" ", kept);
        }

        /// <summary>
        /// Downloads, checks and installs the latest release. Returns null when the files have been
        /// exchanged (the caller restarts the program), otherwise the reason nothing was changed.
        /// </summary>
        public static async Task<string> Apply()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return "an update is already running";
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("CosmoPlayer/" + Current);

                    // 1. What is the latest release, and where is its file?
                    string json;
                    using (var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease))
                    {
                        request.Headers.Accept.ParseAdd("application/vnd.github+json");
                        using (var response = await http.SendAsync(request).ConfigureAwait(false))
                        {
                            response.EnsureSuccessStatusCode();
                            json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        }
                    }
                    var release = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(json) as Dictionary<string, object>;
                    if (release == null) return "unexpected answer from GitHub";
                    string tag = release.TryGetValue("tag_name", out object t) ? t as string : null;
                    Version latest = Parse(tag);
                    if (latest <= Current) return "no newer version (latest is " + tag + ")";

                    string url = null, digest = null;
                    long size = 0;
                    if (release.TryGetValue("assets", out object list) && list is object[] assets)
                    {
                        foreach (object item in assets)
                        {
                            var asset = item as Dictionary<string, object>;
                            if (asset == null || !asset.TryGetValue("name", out object name) || (name as string) != PackageName) continue;
                            url = asset.TryGetValue("browser_download_url", out object u) ? u as string : null;
                            digest = asset.TryGetValue("digest", out object d) ? d as string : null;
                            size = asset.TryGetValue("size", out object s) ? Convert.ToInt64(s) : 0;
                        }
                    }
                    if (url == null || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) return "release " + tag + " has no " + PackageName;
                    if (digest == null || !Regex.IsMatch(digest, "^sha256:[0-9a-fA-F]{64}$")) return "GitHub reports no checksum for the file";
                    if (size <= 0 || size > MaxBytes) return "unexpected file size " + size;

                    // 2. Download it beside the program (this also shows whether the folder can be written to).
                    if (Directory.Exists(StageDir)) Directory.Delete(StageDir, true);
                    Directory.CreateDirectory(StageDir);
                    string zip = Path.Combine(StageDir, "package.zip");
                    using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        using (var from = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var to = File.Create(zip))
                            await from.CopyToAsync(to).ConfigureAwait(false);
                    }
                    if (new FileInfo(zip).Length != size) return "the download is incomplete";
                    string hash;
                    using (var sha = SHA256.Create())
                    using (var file = File.OpenRead(zip))
                        hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                    if (!string.Equals("sha256:" + hash, digest, StringComparison.OrdinalIgnoreCase)) return "the download does not match GitHub's checksum";

                    // 3. Unpack and check what is inside.
                    string stage = Path.Combine(StageDir, "new");
                    List<string> files = Extract(zip, stage);
                    string newProgram = Path.Combine(stage, "CosmoPlayer.exe");
                    if (!File.Exists(newProgram) || !File.Exists(Path.Combine(stage, "web", "index.html"))) return "the package is not this program";
                    Version packaged = Parse(FileVersionInfo.GetVersionInfo(newProgram).ProductVersion);
                    if (packaged != latest || packaged <= Current) return "the package holds version " + packaged + ", not " + tag;

                    // 4. Exchange the files.
                    Swap(stage, files);
                    Log.Write("update: " + files.Count + " files of " + tag + " are in place");
                    return null;
                }
            }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
            finally
            {
                try { if (Directory.Exists(StageDir)) Directory.Delete(StageDir, true); } catch { /* removed at the next start */ }
                Interlocked.Exchange(ref busy, 0);
            }
        }

        /// <summary>Unpacks the zip into the folder and returns the files' relative paths.</summary>
        private static List<string> Extract(string zip, string folder)
        {
            var written = new List<string>();
            string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            using (ZipArchive archive = ZipFile.OpenRead(zip))
            {
                // Names may use backslashes (zips made by PowerShell do). Folders have no entry of their own to keep.
                var entries = archive.Entries
                    .Select(e => new { Entry = e, Name = e.FullName.Replace('\\', '/') })
                    .Where(x => !x.Name.EndsWith("/") && x.Name.Length > 0)
                    .ToList();
                if (entries.Count == 0) throw new InvalidDataException("the package is empty");
                // The release zip holds one folder with everything in it: that level is dropped.
                string top = null;
                int cut = entries[0].Name.IndexOf('/');
                if (cut > 0)
                {
                    string first = entries[0].Name.Substring(0, cut + 1);
                    if (entries.All(x => x.Name.StartsWith(first, StringComparison.Ordinal))) top = first;
                }
                foreach (var x in entries)
                {
                    string relative = (top != null ? x.Name.Substring(top.Length) : x.Name).Replace('/', Path.DirectorySeparatorChar);
                    if (relative.Length == 0) continue;
                    string full = Path.GetFullPath(Path.Combine(folder, relative));
                    if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("unsafe path in the package: " + x.Name);
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    x.Entry.ExtractToFile(full, true);
                    written.Add(relative);
                }
            }
            return written;
        }

        /// <summary>Moves the new files into the program's folder; on any failure everything is put back.</summary>
        private static void Swap(string stage, List<string> files)
        {
            var setAside = new List<Tuple<string, string>>();     // (file, where it was moved to)
            var placed = new List<string>();
            try
            {
                foreach (string relative in files)
                {
                    string from = Path.Combine(stage, relative), to = Path.Combine(InstallDir, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    if (File.Exists(to))
                    {
                        string aside = to + OldSuffix;
                        if (File.Exists(aside)) File.Delete(aside);
                        File.Move(to, aside);
                        setAside.Add(Tuple.Create(to, aside));
                    }
                    File.Move(from, to);
                    placed.Add(to);
                }
            }
            catch
            {
                foreach (string file in placed) try { File.Delete(file); } catch { /* best effort */ }
                foreach (var pair in setAside) try { if (!File.Exists(pair.Item1)) File.Move(pair.Item2, pair.Item1); } catch { /* best effort */ }
                throw;
            }
        }
    }
}

namespace CosmoPlayer
{
    internal sealed partial class MainForm
    {
        private bool updating;

        /// <summary>
        /// Asked for by the page: when its update setting is "automatic" and it has seen a newer
        /// release, or when the update notice is clicked. Installs it and restarts; on any problem
        /// nothing is changed and the page is told, so it can offer the release page instead.
        /// </summary>
        private async void StartUpdate()
        {
            if (updating) return;
            if (IsHosted) { Post("{\"t\":\"updatefailed\"}"); return; }    // inside another program's window: not ours to restart
            updating = true;
            Post("{\"t\":\"updating\"}");
            Log.Write("update: started from version " + SelfUpdate.Current);
            string problem = await Task.Run(() => SelfUpdate.Apply());
            if (IsDisposed) return;
            if (problem != null)
            {
                Log.Write("update: not installed - " + problem);
                updating = false;
                Post("{\"t\":\"updatefailed\"}");
                return;
            }
            // The new files are in place. Close; Main starts the new version once this one is gone.
            Log.Write("update: closing to restart");
            SelfUpdate.RestartPending = true;
            Close();
        }
    }
}
