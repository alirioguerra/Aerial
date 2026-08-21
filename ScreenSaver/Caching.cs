using System.IO;
using System;
using System.Threading.Tasks;
using System.Net;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.Collections.Concurrent;

namespace Aerial
{
    public class Caching
    {
        public static string TempFolder = "";
        public static string CacheFolder = new RegSettings().CacheLocation;

        public static int DelayAmount = 1000 * 2;
        public static int NumOfCurrentDownloads = 0;

        public static int QueueTotal = 0;
        public static int QueueCompleted = 0;
        public static int QueueFailed = 0;
        public static int QueueSkipped = 0;
        public static string CurrentFileName = "";
        public static long CurrentBytes = 0;
        public static long CurrentTotalBytes = 0;
        public static string LastError = "";
        public static bool IsBatchRunning = false;

        static readonly object downloadGate = new object();
        static readonly HashSet<string> activeDownloads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentQueue<string> downloadQueue = new ConcurrentQueue<string>();
        static int workersRunning = 0;
        const int MaxWorkers = 2;

        internal static void Setup()
        {
            if (string.IsNullOrWhiteSpace(CacheFolder))
            {
                CacheFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aerial");
            }
            TempFolder = Path.Combine(CacheFolder, "temp");

            Directory.CreateDirectory(CacheFolder);
            Directory.CreateDirectory(TempFolder);

            foreach (var file in Directory.CreateDirectory(TempFolder).GetFiles())
            {
                try { file.Delete(); } catch { }
            }
        }

        internal static bool IsHit(string url)
        {
            if (string.IsNullOrEmpty(url))
                return false;
            if (File.Exists(url))
                return true;
            try
            {
                string filename = Path.GetFileName(new Uri(url).LocalPath);
                var path = Path.Combine(CacheFolder, filename);
                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsCaching(string url)
        {
            if (string.IsNullOrEmpty(url) || File.Exists(url))
                return false;
            try
            {
                string filename = Path.GetFileName(new Uri(url).LocalPath);
                lock (downloadGate)
                {
                    return activeDownloads.Contains(filename) || File.Exists(Path.Combine(TempFolder, filename));
                }
            }
            catch
            {
                return false;
            }
        }

        internal static string Get(string url)
        {
            if (File.Exists(url))
                return url;
            string filename = Path.GetFileName(new Uri(url).LocalPath);
            return Path.Combine(CacheFolder, filename);
        }

        public static string EnsureLocal(string url)
        {
            if (string.IsNullOrEmpty(url))
                return null;

            if (File.Exists(url))
                return url;

            if (IsHit(url))
                return Get(url);

            return DownloadToCache(url);
        }

        public static int CountCached(IEnumerable<string> urls)
        {
            int n = 0;
            foreach (var url in urls)
            {
                if (IsHit(url))
                    n++;
            }
            return n;
        }

        public static void EnqueueAll(IEnumerable<string> urls)
        {
            var pending = new List<string>();
            foreach (var url in urls)
            {
                if (string.IsNullOrEmpty(url))
                    continue;
                if (IsHit(url))
                {
                    Interlocked.Increment(ref QueueSkipped);
                    continue;
                }
                pending.Add(url);
            }

            Interlocked.Add(ref QueueTotal, pending.Count);
            IsBatchRunning = true;
            LastError = "";

            foreach (var url in pending)
                downloadQueue.Enqueue(url);

            StartWorkers();
        }

        public static void ResetProgress()
        {
            QueueTotal = 0;
            QueueCompleted = 0;
            QueueFailed = 0;
            QueueSkipped = 0;
            CurrentFileName = "";
            CurrentBytes = 0;
            CurrentTotalBytes = 0;
            LastError = "";
        }

        static void StartWorkers()
        {
            while (workersRunning < MaxWorkers)
            {
                if (Interlocked.Increment(ref workersRunning) > MaxWorkers)
                {
                    Interlocked.Decrement(ref workersRunning);
                    break;
                }

                Task.Factory.StartNew(WorkerLoop, TaskCreationOptions.LongRunning);
            }
        }

        static void WorkerLoop()
        {
            try
            {
                string url;
                while (downloadQueue.TryDequeue(out url))
                {
                    if (IsHit(url))
                    {
                        Interlocked.Increment(ref QueueCompleted);
                        continue;
                    }

                    if (!HasEnoughSpace())
                    {
                        LastError = "Not enough free disk space (need > 1 GB).";
                        Interlocked.Increment(ref QueueFailed);
                        continue;
                    }

                    var result = DownloadToCache(url);
                    if (result != null)
                        Interlocked.Increment(ref QueueCompleted);
                    else
                        Interlocked.Increment(ref QueueFailed);
                }
            }
            finally
            {
                Interlocked.Decrement(ref workersRunning);
                if (workersRunning == 0 && downloadQueue.IsEmpty)
                {
                    IsBatchRunning = false;
                    CurrentFileName = "";
                    CurrentBytes = 0;
                    CurrentTotalBytes = 0;
                }
                else if (!downloadQueue.IsEmpty)
                {
                    StartWorkers();
                }
            }
        }

        public static string DownloadToCache(string url)
        {
            if (string.IsNullOrEmpty(url))
                return null;

            if (!HasEnoughSpace())
            {
                LastError = "Not enough free disk space (need > 1 GB).";
                return null;
            }

            string filename = Path.GetFileName(new Uri(url).LocalPath);
            string tempFullPath = Path.Combine(TempFolder, filename);
            string cacheFullPath = Path.Combine(CacheFolder, filename);

            lock (downloadGate)
            {
                if (activeDownloads.Contains(filename))
                    return null;
                activeDownloads.Add(filename);
            }

            DownloadStart();
            CurrentFileName = filename;
            CurrentBytes = 0;
            CurrentTotalBytes = 0;

            try
            {
                Directory.CreateDirectory(TempFolder);
                Directory.CreateDirectory(CacheFolder);

                if (File.Exists(tempFullPath))
                    File.Delete(tempFullPath);

                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.UserAgent = "AerialScreenSaver/1.0";
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                request.Timeout = 1000 * 60 * 30;
                request.ReadWriteTimeout = 1000 * 60 * 30;

                using (var response = (HttpWebResponse)request.GetResponse())
                using (var input = response.GetResponseStream())
                using (var output = new FileStream(tempFullPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    CurrentTotalBytes = response.ContentLength > 0 ? response.ContentLength : 0;
                    var buffer = new byte[81920];
                    int read;
                    long written = 0;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        written += read;
                        CurrentBytes = written;
                    }
                }

                if (File.Exists(cacheFullPath))
                    File.Delete(cacheFullPath);
                File.Move(tempFullPath, cacheFullPath);
                return cacheFullPath;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Trace.WriteLine("DownloadToCache failed: " + ex);
                try { if (File.Exists(tempFullPath)) File.Delete(tempFullPath); } catch { }
                return null;
            }
            finally
            {
                lock (downloadGate)
                {
                    activeDownloads.Remove(filename);
                }
                DownloadEnd();
            }
        }

        internal static void StartDelayedCache(string url)
        {
            if (string.IsNullOrEmpty(url) || !HasEnoughSpace() || IsHit(url) || IsCaching(url))
                return;

            Task.Factory.StartNew(() => DownloadToCache(url));
        }

        internal static async void UpdateCachePath(string oldCacheDirectory, string cacheLocation)
        {
            if (oldCacheDirectory == cacheLocation) return;
            CacheFolder = cacheLocation;

            var currentCacheSpace = GetDirectorySize(oldCacheDirectory);
            if (currentCacheSpace < CacheSpace() - (1000 * 1000 * 1000))
            {
                foreach (var f in Directory.GetFiles(oldCacheDirectory))
                {
                    var newfile = Path.Combine(cacheLocation, Path.GetFileName(f));
                    if (!File.Exists(newfile))
                        await Task.Factory.StartNew(() => File.Move(f, newfile));
                }
            }

            DeleteCache(oldCacheDirectory);

            try
            {
                await Task.Factory.StartNew(() => Directory.Delete(oldCacheDirectory, true));
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        public static void DeleteCache(string folder = null)
        {
            if (folder == null) folder = CacheFolder;
            if (!Directory.Exists(folder))
                return;

            foreach (var f in Directory.GetFiles(folder))
            {
                try
                {
                    var name = Path.GetFileName(f);
                    if (string.Equals(name, "entries.json", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".entries.json", StringComparison.OrdinalIgnoreCase))
                        continue;

                    File.Delete(f);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("DeleteCache: " + ex.Message);
                }
            }

            var temp = Path.Combine(folder, "temp");
            if (Directory.Exists(temp))
            {
                foreach (var f in Directory.GetFiles(temp))
                {
                    try { File.Delete(f); }
                    catch (Exception ex) { Trace.WriteLine("DeleteCache temp: " + ex.Message); }
                }
            }
        }

        public static long CacheSpace()
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (CacheFolder.StartsWith(drive.Name, StringComparison.OrdinalIgnoreCase))
                    return drive.TotalFreeSpace;
            }
            return 0;
        }

        public static long GetDirectorySize(string path = null)
        {
            if (path == null) path = CacheFolder;
            long size = 0;
            if (!Directory.Exists(path))
                return 0;

            try
            {
                foreach (string name in Directory.GetFiles(path, "*.*", SearchOption.AllDirectories))
                {
                    try
                    {
                        var info = new FileInfo(name);
                        if (info.Exists)
                            size += info.Length;
                    }
                    catch (FileNotFoundException) { }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("GetDirectorySize: " + ex.Message);
            }

            return size;
        }

        private static bool HasEnoughSpace()
        {
            return CacheSpace() > 1000000000;
        }

        public static string TryHit(string url)
        {
            if (IsHit(url))
                return Get(url);
            return url;
        }

        private static void DownloadStart()
        {
            Interlocked.Increment(ref NumOfCurrentDownloads);
        }

        private static void DownloadEnd()
        {
            Interlocked.Decrement(ref NumOfCurrentDownloads);
        }
    }
}
