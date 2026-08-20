using System;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using Aerial;
using System.Diagnostics;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScreenSaver
{
    public partial class SettingsForm : Form
    {
        public SettingsForm()
        {
            InitializeComponent();
            
            LoadSettings();
            
            //timer to update the number of current downloads every second
            var myTimer = new Timer();
            myTimer.Tick += new EventHandler(updateNumCurrDownloads);
            myTimer.Interval = 1 * 1000; //1 second
            myTimer.Start();
        }

        /// <summary>
        /// Load display text from the Registry
        /// </summary>
        private void LoadSettings()
        {
            var settings = new RegSettings();
            //chkDifferentMonitorMovies.Checked = settings.DifferentMoviesOnDual;
            chkUseTimeOfDay.Checked = settings.UseTimeOfDay;
            //chkMultiscreenDisabled.Checked = settings.MultiscreenDisabled;
            chkCacheVideos.Checked = settings.CacheVideos;
            cbMultiScreenMode.DataBindEnum(settings.MultiMonitorMode);

            if (settings.CacheLocation == null || settings.CacheLocation == "")
            {
                txtCacheFolderPath.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aerial").ToString();
            }
            else
            {
                txtCacheFolderPath.Text = settings.CacheLocation;
            }

            if (String.IsNullOrEmpty(settings.JsonURL))
            {
                changeVideoSourceText.Text = AerialGlobalVars.appleVideosURI;
            } else
            {
                changeVideoSourceText.Text = settings.JsonURL;
            }
            
            changeCacheLocationButton.Enabled = settings.CacheVideos;

            ShowSpace();

            try
            {
                PopulateChosenVideoGroup();
            }
            catch (Exception)
            {
            }

            InitPlayer();
        }

        private void InitPlayer()
        {
            this.player.enableContextMenu = false;
            this.player.settings.autoStart = true;
            this.player.settings.enableErrorDialogs = true;
            this.player.stretchToFit = true;
            this.player.uiMode = "none";
        }


        private void PopulateChosenVideoGroup()
        {
            var movies = AerialContext.GetAllMovies();
            movies.Sort();
            if (movies.Count == 0) return; // error

            AddHumanNumbers(movies);

            var selected = new RegSettings().ChosenMovies.Split(';').ToList();
            tvChosen.BuildTree(movies, selected);
        }

        private void tvChosen_AfterSelect(object sender, TreeViewEventArgs e)
        {
            Trace.WriteLine("Selected tree element " + e.Node.FullPath);
            if (cbLivePreview.Checked && e.Node.FullPath.Contains("\\"))
            {
                string url = tvChosen.GetUrl(e.Node.FullPath);
                if (Caching.IsHit(url))
                {
                    player.URL = Caching.Get(url);
                }
                else
                {
                    Task.Factory.StartNew(() => Caching.EnsureLocal(url))
                        .ContinueWith(t =>
                        {
                            var localPath = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                            if (IsDisposed || !IsHandleCreated || string.IsNullOrEmpty(localPath))
                                return;
                            BeginInvoke(new Action(() =>
                            {
                                if (!IsDisposed && File.Exists(localPath))
                                    player.URL = localPath;
                            }));
                        });
                }
            }
        }

        private static void AddHumanNumbers(List<Asset> movies)
        {
            int n = 1;
            for (int i = 1; i < movies.Count; i++)
            {
                if (movies[i - 1].ShortName() == movies[i].ShortName())
                {
                    movies[i - 1].numeric = n;
                    n++;
                    movies[i].numeric = n;
                }
                else
                {
                    if (n != 1)
                    {
                        movies[i - 1].numeric = n;
                        n = 1;
                        movies[i].numeric = n;
                    }
                    else
                    {
                        movies[i - 1].numeric = 0;
                        movies[i].numeric = n;
                    }
                }
            }
            if (movies.Count > 0 && movies.Last().numeric == 1) movies.Last().numeric = 0;
        }

        void HideChosenVideoGroup()
        {
            // while developing
            tabs.TabPages.Remove(tabAbout);
            grpChosenVideos.Hide();
        }

        private void updateNumCurrDownloads(object sender, EventArgs e)
        {
            ShowSpace();

            int done = Caching.QueueCompleted + Caching.QueueFailed + Caching.QueueSkipped;
            int total = Caching.QueueTotal + Caching.QueueSkipped;
            if (total < done)
                total = done;

            if (Caching.IsBatchRunning || Caching.NumOfCurrentDownloads > 0)
            {
                fullDownloadBtn.Enabled = false;
                var file = Caching.CurrentFileName;
                if (string.IsNullOrEmpty(file))
                    file = "...";

                string sizePart = "";
                if (Caching.CurrentTotalBytes > 0)
                {
                    sizePart = string.Format(" ({0:0.0}/{1:0.0} MB)",
                        Caching.CurrentBytes / 1024.0 / 1024.0,
                        Caching.CurrentTotalBytes / 1024.0 / 1024.0);
                    downloadProgressBar.Style = ProgressBarStyle.Continuous;
                    downloadProgressBar.Maximum = 100;
                    downloadProgressBar.Value = Math.Max(0, Math.Min(100,
                        (int)(Caching.CurrentBytes * 100 / Caching.CurrentTotalBytes)));
                }
                else if (Caching.CurrentBytes > 0)
                {
                    sizePart = string.Format(" ({0:0.0} MB)", Caching.CurrentBytes / 1024.0 / 1024.0);
                    downloadProgressBar.Style = ProgressBarStyle.Marquee;
                }
                else
                {
                    downloadProgressBar.Style = ProgressBarStyle.Marquee;
                }

                numOfCurrDown_lbl.Text = string.Format(
                    "Downloading {0}/{1}: {2}{3}\nOK: {4}  Failed: {5}  Cached: {6}",
                    Caching.QueueCompleted + Caching.QueueFailed + 1,
                    Math.Max(Caching.QueueTotal, 1),
                    file,
                    sizePart,
                    Caching.QueueCompleted,
                    Caching.QueueFailed,
                    Caching.QueueSkipped);
            }
            else if (Caching.QueueTotal > 0 || Caching.QueueSkipped > 0)
            {
                fullDownloadBtn.Enabled = true;
                downloadProgressBar.Style = ProgressBarStyle.Continuous;
                downloadProgressBar.Maximum = 100;
                int processed = Caching.QueueCompleted + Caching.QueueFailed;
                int denom = Math.Max(Caching.QueueTotal, 1);
                downloadProgressBar.Value = Math.Max(0, Math.Min(100, processed * 100 / denom));
                numOfCurrDown_lbl.Text = string.Format(
                    "Finished. OK: {0}  Failed: {1}  Already cached: {2}{3}",
                    Caching.QueueCompleted,
                    Caching.QueueFailed,
                    Caching.QueueSkipped,
                    string.IsNullOrEmpty(Caching.LastError) ? "" : "\nLast error: " + Caching.LastError);
            }
            else
            {
                fullDownloadBtn.Enabled = true;
                downloadProgressBar.Style = ProgressBarStyle.Continuous;
                downloadProgressBar.Value = 0;
                numOfCurrDown_lbl.Text = "Download status: idle";
            }
        }

        private void ShowSpace()
        {
            var cacheSize = NativeMethods.GetExplorerFileSize(Caching.GetDirectorySize());
            lblCacheSize.Text = "Current Cache Size: " + cacheSize;

            var cacheFree = NativeMethods.GetExplorerFileSize(Caching.CacheSpace());
            lblFreeSpace.Text = "Free Space Available on drive: " + cacheFree;

        }

        /// <summary>
        /// Save text into the Registry.
        /// </summary>
        private void SaveSettings()
        {
            var settings = new RegSettings();
            settings.MultiMonitorMode = (RegSettings.MultiMonitorModeEnum)cbMultiScreenMode.SelectedValue;
            settings.UseTimeOfDay = chkUseTimeOfDay.Checked;
            settings.CacheVideos = chkCacheVideos.Checked;

            string oldCacheDirectory = settings.CacheLocation;
            settings.CacheLocation = txtCacheFolderPath.Text;
            settings.JsonURL = changeVideoSourceText.Text;

            settings.ChosenMovies = tvChosen.ConcatChosenEntities();

            settings.SaveSettings();

            Caching.UpdateCachePath(oldCacheDirectory, settings.CacheLocation);
        }


        private void okButton_Click(object sender, EventArgs e)
        {
            SaveSettings();
            Close();
        }

        private void cancelButton_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void changeCacheLocationButton_Click(object sender, EventArgs e)
        {
            folderBrowserDialog.SelectedPath = txtCacheFolderPath.Text;
            DialogResult result = folderBrowserDialog.ShowDialog();
            if (result == DialogResult.OK)
            {
                txtCacheFolderPath.Text = folderBrowserDialog.SelectedPath;
            }
            ShowSpace();
        }

        private void chkCacheVideos_CheckedChanged(object sender, EventArgs e)
        {
            changeCacheLocationButton.Enabled = chkCacheVideos.Checked;
        }

        private void SettingsForm_Load(object sender, EventArgs e)
        {
            this.lblVersion.Text = "Current Version " + AssemblyVersion.ExecutingAssemblyVersion + " (" + AssemblyVersion.CompileDate.ToShortDateString() + ")";
        }

        private void lblVersion_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            ProcessStartInfo sInfo = new ProcessStartInfo(getLatestReleaseURI());
            Process.Start(sInfo);
        }

        private void btnOpenCache_Click(object sender, EventArgs e)
        {
            Process.Start(Caching.CacheFolder);
        }

        private void btnPurgeCache_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("Are you sure you want to delete all cached files?", "Delete Cache?") == DialogResult.OK)
            {
                Caching.DeleteCache();
            }
            ShowSpace();
        }


        private void timerDiskUpdate_Tick(object sender, EventArgs e)
        {
            ShowSpace();
        }

        private string getLatestReleaseURI()
        {
            string releaseData = "";

            using (WebClient w = new WebClient())
            {
                w.Headers.Add("User-Agent: Other");  //github will give a 403 if we don't define the user agent
                try
                {
                    releaseData = w.DownloadString(AerialGlobalVars.githubLatestReleaseDetails);
                } catch (WebException)
                {
                    //if we have an error reading the release data, just use the standard URL for all releases (AKA do nothing here)
                }
            }
            var deserializedData = new JavaScriptSerializer().Deserialize<dynamic>(releaseData);

            string githubURL = "";

            if (String.IsNullOrEmpty(releaseData))
            {
                githubURL = AerialGlobalVars.githubAllReleases; //URL for all releases
            } else
            {
                githubURL = deserializedData["html_url"];
            }

            return githubURL;
        }

        private void videoSourceResetButton_Click(object sender, EventArgs e)
        {
            changeVideoSourceText.Text = AerialGlobalVars.appleVideosURI;
        }

        private void SetToFourK_btn_Click(object sender, EventArgs e)
        {
            changeVideoSourceText.Text = AerialGlobalVars.applefourKVideoURI;
        }

        private void fullDownloadBtn_Click(object sender, EventArgs e)
        {
            if (Caching.IsBatchRunning)
                return;

            var movies = AerialContext.GetAllMovies();
            if (movies == null || movies.Count == 0)
            {
                MessageBox.Show("No videos found to download. Check the video source JSON.", "Download",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var urls = movies.Select(m => m.url).Where(u => !string.IsNullOrEmpty(u)).Distinct().ToList();
            var already = Caching.CountCached(urls);
            var pending = urls.Count - already;
            var cacheFree = NativeMethods.GetExplorerFileSize(Caching.CacheSpace());

            if (pending <= 0)
            {
                MessageBox.Show("All " + urls.Count + " videos are already cached.", "Download",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (MessageBox.Show(
                    "Download " + pending + " video(s)? (" + already + " already cached)\n" +
                    "This may use several GB. Free space: " + cacheFree,
                    "Download?",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            chkCacheVideos.Checked = true;
            Caching.ResetProgress();
            Caching.EnqueueAll(urls);
            fullDownloadBtn.Enabled = false;
            downloadProgressBar.Style = ProgressBarStyle.Marquee;
            numOfCurrDown_lbl.Text = "Starting download of " + pending + " video(s)...";
            tabs.SelectedTab = tabCache;
        }
    }
}
