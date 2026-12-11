using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

#pragma warning disable CS0649 // fields set by the JSON serializer
namespace VehicleTracking.Revit
{
    /// <summary>
    /// Checks GitHub Releases for a newer version and installs it per user (no admin rights) with the package's install.ps1.
    /// Release convention (made by .github/workflows/release.yml): tag "v1.6.0", asset "VehicleTracking-1.6.0-team.zip"
    /// and, optionally, "VehicleTracking-1.6.0-team.zip.sha256".
    /// </summary>
    public static class Updater
    {
        /// <summary>Default GitHub repository ("owner/name"); override with &lt;UpdateRepo&gt; in VehicleTracking.settings.xml.</summary>
        public const string DefaultRepo = "samuelooi/revit-vehicle-tracking";

        public static Version CurrentVersion
        {
            get
            {
                var info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                return TryParse(info) ?? Assembly.GetExecutingAssembly().GetName().Version;
            }
        }

        static XElement Settings()
        {
            try
            {
                string f = Path.Combine(App.AssemblyDir, "VehicleTracking.settings.xml");
                return File.Exists(f) ? XDocument.Load(f).Root : null;
            }
            catch { return null; }
        }

        /// <summary>Env VEHICLETRACKING_UPDATE_REPO, then &lt;UpdateRepo&gt; in the settings file, then the default.</summary>
        public static string Repo
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("VEHICLETRACKING_UPDATE_REPO");
                if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
                string s = Settings()?.Element("UpdateRepo")?.Value;
                return string.IsNullOrWhiteSpace(s) ? DefaultRepo : s.Trim();
            }
        }

        /// <summary>&lt;CheckForUpdates&gt;false&lt;/CheckForUpdates&gt; turns off the automatic check at Revit start.</summary>
        public static bool AutoCheckEnabled =>
            !string.Equals(Settings()?.Element("CheckForUpdates")?.Value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);

        /// <summary>A machine-wide install (ProgramData) is managed by IT, so it is not updated from inside Revit.</summary>
        public static bool IsMachineWide =>
            App.AssemblyDir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), StringComparison.OrdinalIgnoreCase);

        public class ReleaseInfo
        {
            public Version Version;
            public string Tag, Name, Notes, PageUrl, ZipUrl, ZipName, ShaUrl;
            public DateTime Published;
        }

        // ----------------------------------------------------------------- GitHub

        [DataContract] class GhRelease
        {
            [DataMember(Name = "tag_name")] public string TagName;
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "body")] public string Body;
            [DataMember(Name = "html_url")] public string HtmlUrl;
            [DataMember(Name = "draft")] public bool Draft;
            [DataMember(Name = "prerelease")] public bool Prerelease;
            [DataMember(Name = "published_at")] public string PublishedAt;
            [DataMember(Name = "assets")] public List<GhAsset> Assets;
        }

        [DataContract] class GhAsset
        {
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "browser_download_url")] public string Url;
        }

        static HttpClient _http;
        static HttpClient Http
        {
            get
            {
                if (_http != null) return _http;
#if NETFRAMEWORK
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
                var h = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                h.DefaultRequestHeaders.UserAgent.ParseAdd("VehicleTracking-Revit/" + CurrentVersion);
                h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                return _http = h;
            }
        }

        /// <summary>The latest published release, or null if the repository has none. Throws on network errors.</summary>
        public static async Task<ReleaseInfo> GetLatestAsync()
        {
            string url = $"https://api.github.com/repos/{Repo}/releases/latest";
            using (var resp = await Http.GetAsync(url).ConfigureAwait(false))
            {
                if (resp.StatusCode == HttpStatusCode.NotFound) return null; // no releases yet, or the repo is private
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                return Parse(bytes);
            }
        }

        /// <summary>Reads a GitHub "release" JSON document (null for drafts, pre-releases and tags that are not versions).</summary>
        public static ReleaseInfo Parse(byte[] json)
        {
            GhRelease r;
            using (var ms = new MemoryStream(json))
                r = (GhRelease)new DataContractJsonSerializer(typeof(GhRelease)).ReadObject(ms);
            if (r == null || r.Draft || r.Prerelease) return null;
            var v = TryParse(r.TagName);
            if (v == null) return null;
            var zip = r.Assets?.FirstOrDefault(a => a.Name.EndsWith("-team.zip", StringComparison.OrdinalIgnoreCase))
                      ?? r.Assets?.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            var sha = zip == null ? null : r.Assets.FirstOrDefault(a => a.Name.Equals(zip.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
            DateTime.TryParse(r.PublishedAt, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal, out var pub);
            return new ReleaseInfo
            {
                Version = v, Tag = r.TagName, Name = string.IsNullOrWhiteSpace(r.Name) ? r.TagName : r.Name,
                Notes = r.Body ?? "", PageUrl = r.HtmlUrl, ZipUrl = zip?.Url, ZipName = zip?.Name, ShaUrl = sha?.Url,
                Published = pub,
            };
        }

        static Version TryParse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().TrimStart('v', 'V');
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut > 0) s = s.Substring(0, cut);
            if (!Version.TryParse(s, out var v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); // compare major.minor.patch only
        }

        public static bool IsNewer(ReleaseInfo r) => r != null && r.Version > Norm(CurrentVersion);
        static Version Norm(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        // ----------------------------------------------------------------- install

        /// <summary>Downloads the release package, checks its SHA-256 (if published) and runs install.ps1 for this user.</summary>
        public static async Task<string> DownloadAndInstallAsync(ReleaseInfo r)
        {
            if (r.ZipUrl == null) throw new InvalidOperationException("The release has no package (.zip) attached.");
            string work = Path.Combine(Path.GetTempPath(), "VehicleTracking-update", r.Version.ToString());
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            string zipPath = Path.Combine(work, r.ZipName);

            var data = await Http.GetByteArrayAsync(r.ZipUrl).ConfigureAwait(false);
            if (r.ShaUrl != null)
            {
                string expected = (await Http.GetStringAsync(r.ShaUrl).ConfigureAwait(false)).Trim().Split(' ', '\t', '\r', '\n')[0];
                string actual;
                using (var sha = SHA256.Create()) actual = string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The download is damaged (checksum mismatch). Nothing was installed.");
            }
            File.WriteAllBytes(zipPath, data);

            string extract = Path.Combine(work, "pkg");
            ZipFile.ExtractToDirectory(zipPath, extract);
            string script = Directory.GetFiles(extract, "install.ps1", SearchOption.AllDirectories).FirstOrDefault()
                            ?? throw new InvalidOperationException("install.ps1 was not found in the package.");

            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"",
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(script),
            };
            using (var p = Process.Start(psi))
            {
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                await Task.Run(() => p.WaitForExit(180000)).ConfigureAwait(false);
                if (!p.HasExited) { try { p.Kill(); } catch { } throw new TimeoutException("The installer did not finish within 3 minutes."); }
                string log = (await outTask.ConfigureAwait(false)) + (await errTask.ConfigureAwait(false));
                File.WriteAllText(Path.Combine(work, "install.log"), log, Encoding.UTF8);
                if (p.ExitCode != 0) throw new InvalidOperationException("The installer reported an error:\n" + Tail(log));
                return log;
            }
        }

        static string Tail(string s, int lines = 8) => string.Join("\n", (s ?? "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).Reverse().Take(lines).Reverse());

        // ----------------------------------------------------------------- state (last check, skipped version)

        static string StatePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VehicleTracking", "update.xml");

        public static DateTime LastCheckUtc
        {
            get => DateTime.TryParse(State("LastCheckUtc"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.MinValue;
            set => SetState("LastCheckUtc", value.ToString("o"));
        }

        public static string SkippedVersion
        {
            get => State("SkippedVersion");
            set => SetState("SkippedVersion", value ?? "");
        }

        static string State(string key)
        {
            try { return File.Exists(StatePath) ? XDocument.Load(StatePath).Root?.Element(key)?.Value : null; }
            catch { return null; }
        }

        static void SetState(string key, string value)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
                var doc = File.Exists(StatePath) ? XDocument.Load(StatePath) : new XDocument(new XElement("Update"));
                doc.Root.SetElementValue(key, value);
                doc.Save(StatePath);
            }
            catch { /* not important */ }
        }
    }
}
