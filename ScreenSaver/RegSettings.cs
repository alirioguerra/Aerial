using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.IO;

namespace Aerial
{
    public class RegSettings
    {
        readonly string keyAddress = @"SOFTWARE\AerialScreenSaver";
        [Obsolete("Replaced with MultiMonitorMode")]
        private bool DifferentMoviesOnDual = false;
        [Obsolete("Replaced with MultiMonitorMode")]
        private bool MultiscreenDisabled = true;
        public MultiMonitorModeEnum MultiMonitorMode = RegSettings.MultiMonitorModeEnum.MainOnly;
        public bool UseTimeOfDay = true;
        public bool CacheVideos = true;
        public bool Prefer4K = true;
        public string CacheLocation = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aerial");
        public string ChosenMovies = "";
        public string JsonURL = AerialGlobalVars.appleVideosURI;

#pragma warning disable 0618
        public RegSettings()
        {
            RegistryKey key = Registry.CurrentUser.OpenSubKey(keyAddress);
            if (key != null)
            {
                DifferentMoviesOnDual = bool.Parse(key.GetValue("DifferentMoviesOnDual") as string ?? "True");
                MultiscreenDisabled = bool.Parse(key.GetValue("MultiscreenDisabled") as string ?? "True");

                if (!Enum.TryParse(key.GetValue("MultiMonitorMode") as string, out MultiMonitorMode))
                {
                    MultiMonitorMode =
                        MultiscreenDisabled ? MultiMonitorModeEnum.MainOnly
                        : DifferentMoviesOnDual ? MultiMonitorModeEnum.DifferentVideos : MultiMonitorModeEnum.SameOnEach;
                }

                UseTimeOfDay = bool.Parse(key.GetValue("UseTimeOfDay") as string ?? "True");
                CacheVideos = bool.Parse(key.GetValue("CacheVideos") as string ?? "True");
                Prefer4K = bool.Parse(key.GetValue("Prefer4K") as string ?? "True");
                CacheLocation = key.GetValue("CacheLocation") as string;
                ChosenMovies = (key.GetValue("ChosenMovies") as string ?? "");
                JsonURL = key.GetValue("JsonURL") as string ?? AerialGlobalVars.appleVideosURI;
                if (IsLegacyVideoSource(JsonURL))
                    JsonURL = AerialGlobalVars.appleVideosURI;

                if (JsonURL.IndexOf("res=4k", StringComparison.OrdinalIgnoreCase) >= 0)
                    Prefer4K = true;
            }
        }

        private static bool IsLegacyVideoSource(string url)
        {
            if (string.IsNullOrEmpty(url))
                return true;
            return url.IndexOf("a1.phobos.apple.com", StringComparison.OrdinalIgnoreCase) >= 0
                || url.IndexOf("execute-api.us-east-1.amazonaws.com", StringComparison.OrdinalIgnoreCase) >= 0
                || url.IndexOf("Aerials/2x/entries.json", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void SaveSettings()
        {
            RegistryKey key = Registry.CurrentUser.CreateSubKey(keyAddress);

            key.SetValue("MultiMonitorMode", MultiMonitorMode);
            key.SetValue("UseTimeOfDay", UseTimeOfDay);
            key.SetValue("CacheVideos", CacheVideos);
            key.SetValue("Prefer4K", Prefer4K);
            key.SetValue("CacheLocation", CacheLocation);
            key.SetValue("ChosenMovies", ChosenMovies);
            key.SetValue("JsonURL", JsonURL);

            key.DeleteValue("DifferentMoviesOnDual", false);
            key.DeleteValue("MultiscreenDisabled", false);
            key.DeleteValue("UseCustomVideo", false);
            key.DeleteValue("CustomVideoUrl", false);
        }
#pragma warning restore 0618

        public enum MultiMonitorModeEnum
        {
            [Description("Show on Main Screen only")]
            MainOnly = 0,
            [Description("Show same video on each screen")]
            SameOnEach = 1,
            [Description("Show different video on each screen")]
            DifferentVideos = 5,
            [Description("Span single video across all screens")]
            SpanAll = 10,
        }
    }
}
