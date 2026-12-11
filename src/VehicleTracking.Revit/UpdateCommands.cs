using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace VehicleTracking.Revit
{
    /// <summary>Ribbon button: check GitHub for a newer version now.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class CheckForUpdatesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            Updater.ReleaseInfo latest;
            try { latest = Task.Run(Updater.GetLatestAsync).GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                TaskDialog.Show(Common.Title, $"Could not reach GitHub to check for updates.\n\n{Flatten(ex)}\n\nRepository: {Updater.Repo}");
                return Result.Failed;
            }
            Updater.LastCheckUtc = DateTime.UtcNow;

            if (latest == null)
            {
                TaskDialog.Show(Common.Title, $"No published release was found.\n\nInstalled version: {Updater.CurrentVersion}\nRepository: {Updater.Repo}\n\n" +
                                              "(The repository must be public and have a release with the add-in package attached.)");
                return Result.Succeeded;
            }
            if (!Updater.IsNewer(latest))
            {
                TaskDialog.Show(Common.Title, $"Vehicle Tracking is up to date.\n\nInstalled: {Updater.CurrentVersion}\nLatest: {latest.Version} ({latest.Published:d MMM yyyy})");
                return Result.Succeeded;
            }
            UpdatePrompt.Show(latest, automatic: false);
            return Result.Succeeded;
        }

        internal static string Flatten(Exception ex)
        {
            while (ex is AggregateException a && a.InnerException != null) ex = a.InnerException;
            return ex.InnerException != null ? ex.Message + " " + ex.InnerException.Message : ex.Message;
        }
    }

    /// <summary>Background check at Revit start (at most once a day) and the "new version" dialog.</summary>
    public static class UpdatePrompt
    {
        static Task<Updater.ReleaseInfo> _pending;

        public static void StartBackgroundCheck(UIControlledApplication app)
        {
            try
            {
                if (!Updater.AutoCheckEnabled) return;
                if (DateTime.UtcNow - Updater.LastCheckUtc < TimeSpan.FromHours(20)) return;
                _pending = Task.Run(Updater.GetLatestAsync);
                app.Idling += OnIdling;
            }
            catch { /* never block Revit start-up */ }
        }

        static void OnIdling(object sender, IdlingEventArgs e)
        {
            if (_pending == null || !_pending.IsCompleted) return;
            var task = _pending;
            _pending = null;
            try { ((UIApplication)sender).Idling -= OnIdling; } catch { }
            if (task.IsFaulted || task.IsCanceled) return;   // offline: try again next start
            Updater.LastCheckUtc = DateTime.UtcNow;
            var r = task.Result;
            if (!Updater.IsNewer(r) || Updater.SkippedVersion == r.Version.ToString()) return;
            try { Show(r, automatic: true); } catch { }
        }

        public static void Show(Updater.ReleaseInfo r, bool automatic)
        {
            var td = new TaskDialog(Common.Title)
            {
                MainInstruction = $"Vehicle Tracking {r.Version} is available",
                MainContent = $"You have {Updater.CurrentVersion}. Released {r.Published:d MMM yyyy}.",
                ExpandedContent = Notes(r.Notes),
                CommonButtons = TaskDialogCommonButtons.Close,
            };
            bool machine = Updater.IsMachineWide;
            if (machine)
                td.FooterText = "This PC has a machine-wide install managed by IT. Ask IT to deploy the new version.";
            else if (r.ZipUrl != null)
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Install now",
                    "Downloads and installs for your Windows account (no admin rights). Takes effect when Revit restarts; your work is not interrupted.");
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "View release page", "Opens the release on GitHub in your browser.");
            if (automatic) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Skip this version", "Don't remind me about " + r.Version + ".");

            switch (td.Show())
            {
                case TaskDialogResult.CommandLink1: Install(r); break;
                case TaskDialogResult.CommandLink2: Open(r.PageUrl); break;
                case TaskDialogResult.CommandLink3: Updater.SkippedVersion = r.Version.ToString(); break;
            }
        }

        static void Install(Updater.ReleaseInfo r)
        {
            try
            {
                Task.Run(() => Updater.DownloadAndInstallAsync(r)).GetAwaiter().GetResult();
                Updater.SkippedVersion = null;
                TaskDialog.Show(Common.Title, $"Vehicle Tracking {r.Version} is installed.\n\nClose and restart Revit to use it " +
                                              "(other open Revit versions pick it up at their next start too).");
            }
            catch (Exception ex)
            {
                var td = new TaskDialog(Common.Title)
                {
                    MainInstruction = "The update could not be installed",
                    MainContent = CheckForUpdatesCommand.Flatten(ex),
                    CommonButtons = TaskDialogCommonButtons.Close,
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Download it manually", "Opens the release page; run Install.cmd from the zip.");
                if (td.Show() == TaskDialogResult.CommandLink1) Open(r.PageUrl);
            }
        }

        static string Notes(string md)
        {
            if (string.IsNullOrWhiteSpace(md)) return null;
            var lines = md.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).Take(20).ToList();
            return "What's new:\n" + string.Join("\n", lines);
        }

        static void Open(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
